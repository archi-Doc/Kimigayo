// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 8.3.2, 8.3.4: what a declaration's readers find in premises that stand two Contracts away.
public partial class TypeIdentityTest
{
    // E1 says `s is ref`, E2 `s is owner`, each through an associated Type; both leave s no Semantics.
    private const string FarSets = "contract Rd<s/U>\n    associate P\n    s is ref\ncontract Ow<s/U>\n    associate Q\n    s is owner\ncontract E1<s/U>\n    associate X is Rd<s/U>\ncontract E2<s/U>\n    associate Y is Ow<s/U>\n" +
        "func need<r/W>(x: r/W) -> i32\n    r is ref\n    return 0\nfunc needUniq<r/W>(x: r/W) -> i32\n    r is uniq\n    return 0\n";

    private const string NamedRd = "ref/T.(E1<s/U>).X.(Rd<s/U>).P";
    private const string NamedOw = "ref/V.(E2<s/U>).Y.(Ow<s/U>).Q";
    private const string EmptySet = "    T is E1<s/U>\n    V is E2<s/U>\n";

    private const string FarFlags = "contract Flag\ncontract Yes<X>\n    associate P\n    X is Flag\ncontract FarYes<X>\n    associate N is Yes<X>\ncontract No<X>\n    X is not Flag\ncontract FarNo<X>\n    associate N is No<X>\n" +
        "func needFlag<K>(k: ref/K) -> i32\n    K is Flag\n    return 0\nfunc f<A, T, V>(a: ref/A, y: ref/T.(FarYes<A>).N.(Yes<A>).P, v: ref/V) -> i32\n    T is FarYes<A>\n    V is FarNo<A>\n";

    private const string Levels = "contract L0\ncontract L1: L0\n    associate X0 is L0\n    associate Y0 is L0\n    associate Z0 is L0\ncontract L2: L0\n    associate X is L1\n    associate Y is L1\n    associate Z is L1\n" +
        "func f<T>(t: ref/T) -> i32\n    T is L2\n    return 0\n";

    private const string FarOwned = "contract H\n    associate Y\ncontract Holds: H\n    Self.(H).Y is Owned\ncontract Lends: H\n    Self.(H).Y is not Owned\ncontract Far\n    associate X is H\ncontract FarHolds: Far\n    Self.(Far).X is Holds\ncontract FarLends: Far\n    Self.(Far).X is Lends\n";

    private const string FarPayload = "contract H\n    associate Y\ncontract Payload: H\n    Self.(H).Y is ObjectPayload\ncontract NoPayload: H\n    Self.(H).Y is not ObjectPayload\ncontract Far\n    associate X is H\ncontract K1: Far\n    Self.(Far).X is Payload\ncontract K2: Far\n    Self.(Far).X is NoPayload\n" +
        "func needOwner<s/U>(x: ref/s/U) -> i32\n    s is owner\n    return 0\n";

    private const string FarIdentity = "contract Flag\ncontract H\n    associate Y\ncontract Int: H\n    Self.(H).Y is i32\ncontract Same<Q>: H\n    Self.(H).Y is Q\ncontract Far\n    associate X is H\ncontract K1: Far\n    Self.(Far).X is Int\ncontract K2<Q>: Far\n    Self.(Far).X is Same<Q>\n" +
        "func needNoFlag<Z>(z: ref/Z) -> i32\n    Z is not Flag\n    return 0\n";

    // SPEC 8.3.3 Limits: the premises of a scope are what its clauses state, a conjunction by its parts, what their Contracts state in turn, a Contract's own
    // `Self is C`, and those of its enclosing scopes, each once; a Type that two spellings name counts by each. What an arithmetic Contract entails is none.
    [Theory]
    [InlineData("Room", 3, "contract Named\ncontract Shelf\n    associate Item is Named\nstruct Room<T>\n    T is Shelf and Named\n    public init() => ()\n    func find<U>(u: ref/U) -> i32\n        U is Shelf\n        T is Shelf\n        return 0\n")]
    [InlineData("find", 5, "contract Named\ncontract Shelf\n    associate Item is Named\nstruct Room<T>\n    T is Shelf and Named\n    public init() => ()\n    func find<U>(u: ref/U) -> i32\n        U is Shelf\n        T is Shelf\n        return 0\n")]
    [InlineData("f", 17, Levels)]
    [InlineData("L2", 17, Levels)]
    [InlineData("f", 5, "contract Named\ncontract Lender\n    associate View{origin a} is Named\nfunc f<T, U>(t: ref/T) -> i32\n    T is U\n    T is Lender\n    U is Lender\n    return 0\n")]
    [InlineData("f", 3, "contract Named\ncontract Lender\n    associate View{origin a} is Named\nfunc f<T, U>(t: ref/T) -> i32\n    T is U\n    T is Lender\n    return 0\n")]
    [InlineData("f", 1, "func f<T, R>(t: ref/T) -> i32\n    T is Addable<R>\n    return 0\n")]
    public void EachPremiseOfAScopeCountsOnce(string declaration, int count, string source)
    {
        var c = MinimalEmissionTest.Analyze(source + "public func main() => ()\n");
        Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
        var node = KotoTree.Walk(c.Kotonoha.RootKoto).Single(x => x is FunctionKoto function ? function.Name == declaration : x is DeclarationContainerKoto container && container.Name == declaration);
        var premises = 0;
        for (var scope = c.Binding.ConstraintScope(node); scope is not null; scope = scope.Parent)
        {
            premises += scope.Constraints?.Premises ?? 0;
        }

        Assert.Equal(count, premises);
    }

    // The set of a pair is what every available premise leaves. Where it is empty, whatever asks for s has the Error, also what one premise states word for
    // word, and so has the clause on s that the declaration writes; where nothing asks, a value of s/U is
    // moved like any other, also by an adaptation that stands outside the scope of the second premise, and a projection's own `(Rd<s/U>)` asks nothing (8.5.2).
    // The rows -x are Errors too that nothing tells (docs/UNSETTLED_CODE.md): the first premise leaves one Semantics, so the second reads `s/U` as that Type
    // (13.5.5; DECISIONS Q170), as its written-out twin does, and what a distant premise states of a written Type is not refuted. Nothing can call them.
    [Theory]
    [InlineData("need-v", "func f<s/U, T>(x: s/U, t: ref/T) -> i32\n    T is E1<s/U>\n    return need(x@move)\n", "")]
    [InlineData("copy-v", "func f<s/U, T>(x: s/U, t: ref/T) -> (s/U, s/U)\n    T is E1<s/U>\n    return (x, x)\n", "")]
    [InlineData("idle-v", "func f<s/U, T, V>(x: s/U, t: ref/T, v: ref/V) -> s/U\n" + EmptySet + "    let y = x@move\n    return y@move\n", "")]
    [InlineData("named-v", "func f<s/U, T, V>(x: s/U, p: " + NamedRd + ", q: " + NamedOw + ") -> s/U\n" + EmptySet + "    let y = x@move\n    return y@move\n", "")]
    [InlineData("inner-v", "func f<s/U, T>(x: s/U, p: " + NamedRd + ") -> i32\n    T is E1<s/U>\n    var z = x@move\n    let y = z@s\n    func g<V>(q: " + NamedOw + ") -> i32\n        V is E2<s/U>\n        return 1\n    _ = y@move\n    return 1\n", "")]
    [InlineData("need-x", "func f<s/U, T, V>(x: s/U, t: ref/T, v: ref/V) -> i32\n" + EmptySet + "    return need(x@move)\n", "")]
    [InlineData("other-i", "func f<s/U, T, V>(x: s/U, t: ref/T, v: ref/V) -> i32\n" + EmptySet + "    return needUniq(x@move)\n", "NoApplicableOverload_Kd: return needUniq(x@move)")] // `ref/U`, as the first premise leaves it
    [InlineData("union-x", "func f<t/A, s/U, T, V>(x: t/(s/U), p: ref/T, q: ref/V) -> i32\n    t is owner or ref\n" + EmptySet + "    return need(x@move)\n", "")]
    [InlineData("union-v", "func f<t/A, s/U, T>(x: t/(s/U), p: ref/T) -> i32\n    t is owner or ref\n    T is E1<s/U>\n    return need(x@move)\n", "")]
    [InlineData("written-x", "func f<s/U, V>(x: s/U, v: ref/V) -> i32\n    s is ref\n    V is E2<s/U>\n    return 1\n", "")]
    [InlineData("written-named-x", "contract Big<s/U>: Ow<s/U>\n    associate R\ncontract E3<s/U>\n    associate Z is Big<s/U>\nfunc f<s/U, V>(x: s/U, v: ref/V) -> i32\n    s is ref\n    V is E3<s/U>\n    let n: Option<ref/V.(E3<s/U>).Z.(Big<s/U>).R> = .None\n    return 1\n", "")]
    public void WhatAsksForAPairsSetReadsEveryPremise(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, FarSets + source + "public func main() => ()\n", records);

    // The same of a capability (8.3.2: evidence for both polarities is an Error where it is asked): by a call, by the formation of
    // `ref{static}/Y`, which asks that Y is Owned, and by a pair slot, which takes ObjectPayload for `owner`. closed-v: Q is i32 by two distant
    // identities, and i32 is no Flag.
    [Theory]
    [InlineData("flag-idle-v", FarFlags + "    return 1\n", "")]
    [InlineData("flag-i", FarFlags + "    return needFlag(a)\n", "InvalidConstraint_Kd: return needFlag(a)")]
    [InlineData("owned-v", FarOwned + "func f<T>(t: ref/T) -> i32\n    T is FarHolds\n    let r: Option<ref{static}/T.(Far).X.(H).Y> = .None\n    return 0\n", "")]
    [InlineData("owned-i", FarOwned + "func f<T>(t: ref/T) -> i32\n    T is FarHolds\n    T is FarLends\n    let r: Option<ref{static}/T.(Far).X.(H).Y> = .None\n    return 0\n", "*: let r: Option<ref{static}/T.(Far).X.(H).Y> = .None")]
    [InlineData("owned-named-i", FarOwned + "func f<T>(t: ref/T) -> i32\n    T is FarHolds\n    T is FarLends\n    let r: Option<ref{static}/T.(Far).X.(Holds).Y> = .None\n    return 0\n", "*: let r: Option<ref{static}/T.(Far).X.(Holds).Y> = .None")]
    [InlineData("payload-v", FarPayload + "func f<T>(x: ref/T.(Far).X.(H).Y) -> i32\n    T is K1\n    return needOwner(x)\n", "")]
    [InlineData("payload-i", FarPayload + "func f<T>(x: ref/T.(Far).X.(H).Y) -> i32\n    T is K1\n    T is K2\n    return needOwner(x)\n", "*: return needOwner(x)")]
    [InlineData("closed-v", FarIdentity + "func f<T, Q>(q: ref/Q) -> i32\n    T is K1\n    T is K2<Q>\n    return needNoFlag(q)\n", "")]
    [InlineData("closed-i", FarIdentity + "func f<T, Q>(q: ref/Q) -> i32\n    T is K2<Q>\n    return needNoFlag(q)\n", "UnprovenConstraint_Kd: return needNoFlag(q)")]
    public void WhatAsksForACapabilityReadsBothPolarities(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, source + "public func main() => ()\n", records);

    // SPEC 8.5.3, 8.2.3: what a family's law gives (`associate Day{origin a} is Town<B>`, and what Town states of its own members) stands at each application, whichever name an identity gives an
    // argument or the first subject: `place`, what Town says of its Place; `clauses`, what f says; `town` and `argument`, the names in w's Type. As the twin without the family answers; w is no Slot<bool>.
    [Theory]
    [InlineData("own", "", "    T is Show<B>\n", "T.(Show<B>).Day{static}.(Town<B>)", "T.(Show<B>).Day{static}.(Town<B>).Place")]
    [InlineData("function", "", "    T is Show<B>\n    T.(Show<B>).Day{static}.(Town<B>).Place is X\n", "T.(Show<B>).Day{static}.(Town<B>)", "X")]
    [InlineData("function-first", "", "    X is T.(Show<B>).Day{static}.(Town<B>).Place\n    T is Show<B>\n", "T.(Show<B>).Day{static}.(Town<B>)", "X")]
    [InlineData("function-closed", "", "    T is Show<B>\n    T.(Show<B>).Day{static}.(Town<B>).Place is ref{static}/i32\n", "T.(Show<B>).Day{static}.(Town<B>)", "T.(Show<B>).Day{static}.(Town<B>).Place")]
    [InlineData("contract", "B", "    T is Show<B>\n", "T.(Show<B>).Day{static}.(Town<B>)", "B")]
    [InlineData("contract-closed", "Hold<B>", "    T is Show<B>\n", "T.(Show<B>).Day{static}.(Town<B>)", "Hold<B>")]
    [InlineData("both", "B", "    T is Show<B>\n    B is i32\n", "T.(Show<B>).Day{static}.(Town<B>)", "i32")]
    [InlineData("both-own", "B", "    B is Hold<i32>\n    T is Show<B>\n", "T.(Show<B>).Day{static}.(Town<B>)", "T.(Show<B>).Day{static}.(Town<B>).Place")]
    [InlineData("show", "B", "    T is Show<B>\n    B is i32\n", "T.(Show<i32>).Day{static}.(Town<i32>)", "B")]
    [InlineData("row", "B", "    T is Show<B>\n    B is X\n    X is i32\n", "T.(Show<B>).Day{static}.(Town<B>)", "i32")]
    [InlineData("row-turned", "B", "    X is i32\n    X is B\n    T is Show<B>\n", "T.(Show<B>).Day{static}.(Town<B>)", "X")]
    [InlineData("row-behind", "", "    B is Option<X>\n    T is Show<B>\n    T.(Show<B>).Day{static}.(Town<B>).Place is B\n    X is i32\n", "T.(Show<B>).Day{static}.(Town<B>)", "Option<i32>")]
    [InlineData("subject", "", "    T is Show<B>\n    T is X\n", "X.(Show<B>).Day{static}.(Town<B>)", "X.(Show<B>).Day{static}.(Town<B>).Place")]
    [InlineData("subject-first", "B", "    X is T\n    X is Show<B>\n", "T.(Show<B>).Day{static}.(Town<B>)", "B")]
    [InlineData("subject-projection", "B", "    T is Slot<T>\n    X is T.(Slot<T>).Own\n    X is Show<B>\n", "T.(Slot<T>).Own.(Show<B>).Day{static}.(Town<B>)", "B")]
    [InlineData("projection-subject", "", "    T is Slot<T>\n    T.(Slot<T>).Own is Show<B>\n    X is T.(Slot<T>).Own\n", "X.(Show<B>).Day{static}.(Town<B>)", "X.(Show<B>).Day{static}.(Town<B>).Place")]
    public void AFamilysLawStandsUnderEachNameOfAnApplication(string row, string place, string clauses, string town, string argument)
    {
        foreach (var (use, records) in new[] { ("let n: i32 = w.slot()", string.Empty), ("need(w@ref)", "UnprovenConstraint_Kd: need(w@ref)") })
        {
            var source = "struct Hold<X>\n    public var x: X\ncontract Slot<X>\n    associate Own\n    func slot(self: ref/Self) -> i32\nfunc need<Z>(z: ref/Z)\n    Z is Slot<bool>\n    ()\ncontract Wrap<X>\n    associate In is Slot<X>\n" +
                "contract Town<B>\n    associate Place\n    associate Cart is Wrap<Self.(Town<B>).Place>\n" + (place.Length == 0 ? place : $"    Self.(Town<B>).Place is {place}\n") + "contract Show<B>\n    associate Day{origin a} is Town<B>\n" +
                $"func f<T, B, X>(w: {town}.Cart.(Wrap<{argument}>).In)\n{clauses}    {use}\npublic func main() => ()\n";
            CompilationTestHelper.AssertRecordsAtLines(row, source, records);
            CompilationTestHelper.AssertRecordsAtLines(row + "-plain", source.Replace("Day{origin a}", "Day", StringComparison.Ordinal).Replace("Day{static}", "Day", StringComparison.Ordinal), records);
        }
    }

    // SPEC 8.2.3 (Cycles: no error): to know that Place is B the table reads In, whose own Contract is named by B; the walk comes to it once.
    [Fact]
    public void ALawWhosePartsNameItselfIsReadOnce()
    {
        const string Source = "struct Hold<X>\n    public var x: X\ncontract Wrap<X>\n    associate In\ncontract Town<B>\n    associate Place\n    associate Cart is Wrap<Self.(Town<B>).Place>\n    Self.(Town<B>).Place is B\n" +
            "    Self.(Town<B>).Cart.(Wrap<Self.(Town<B>).Place>).In is i32\n    Self.(Town<B>).Place is Hold<Self.(Town<B>).Cart.(Wrap<B>).In>\ncontract Show<B>\n    associate Day{origin a} is Town<B>\n" +
            "func f<T, B>(w: T.(Show<B>).Day{static}.(Town<B>).Cart.(Wrap<B>).In)\n    T is Show<B>\n    let n: i32 = w\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines("itself", Source, string.Empty);
    }

    // SPEC 8.1.1, 8.2.3: two premises of one name at two arguments, of which one holds a pair layer over what an application of a family is. To compare them the look-up asks the premises whether
    // that layer is its target, a request beside its own (InternalInvariant_Kd before). `T.(Key<i32>).Of is Has` says nothing of the other one.
    [Fact]
    public void ALookUpAsksWhatALayerIsBesideItsRows()
    {
        const string Source = "struct Box\n    public let v: i32\n    public init(v: i32) => self.v = v\ncontract Has\n    associate Element\nstruct Cv<s/W> {origin q}\n    Self is Has\n    associate Element is s{q}/Box\n    public init(k: ref{q}/i32) => ()\n" +
            "contract Lender\n    associate Lent{origin o}\ncontract Num: Lender\n    associate Lender.Lent{origin o} is ref{o}/i32\ncontract Key<X>\n    associate Of\nfunc need<Z>(z: ref/Z)\n    Z is Has\n    ()\n" +
            "func g<Y, T>(k: ref{origin c}/Y, z: ref/T.(Key<Cv<Y.Lent{c}>{origin d}.Element>).Of)\n    Y is Num\n    T is Key<Cv<Y.Lent{c}>{d}.Element>\n    T is Key<i32>\n    T.(Key<i32>).Of is Has\n    need(z)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines("layer", Source, "UnprovenConstraint_Kd: need(z)");
    }

    // SPEC 8.2.3: a class may name a constructed Type by a projection of it: C says that its E is the Type itself, so `W<T>.(C).E` is W<T>, also where W<T> is no C and D has the record.
    [Theory]
    [InlineData("struct W<A>\n    public var a: A\nstruct D<T>\n    Give<W<T>>.(Q).Z is C\n    public var t: T\n", "InvalidConstraint_Kd: struct D<T>")]
    [InlineData("struct D<U>\n    Give<Option<U>>.(Q).Z is PrimitiveInteger\n    public var n: i32\n", "InvalidConstraint_Kd: struct D<U>")]
    [InlineData("struct W<A>\n    Self is C\n    associate C.E is W<A>\n    public var a: A\nfunc need<Z>(z: ref/Z)\n    Z is C\n    ()\nfunc f<T, X>(x: ref/X.(C).E)\n    X is C\n    X is W<T>\n    need(x)\n", "")]
    public void ATypeThatItsOwnProjectionNamesIsReadToAnEnd(string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(records, "contract Q\n    associate Z\nstruct Give<A>\n    Self is Q\n    associate Q.Z is A\ncontract C\n    associate E is Self\n" + source + "public func main() => ()\n", records);
}
