// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.3.2 (Contract refinement), 8.2.3: a declaration's premises are what its clauses write and all that they supply, however many
// Contracts away. What a body names, and where it names it, adds nothing; nor does the order of clauses or of definitions.
public sealed partial class RecursiveContractTest
{
    private const string Suppliers = "contract Holder\n    associate Item\ncontract Holds<V>: Holder\n    Self.(Holder).Item is V\ncontract Shelf\n    associate Part is Holder\n" +
        "contract Shelved<A>: Shelf\n    Self.(Shelf).Part is Holds<A>\n";

    private const string FarSides = "contract Holder\n    associate Item\ncontract HoldsInt: Holder\n    Self.(Holder).Item is i32\ncontract HoldsText: Holder\n    Self.(Holder).Item is string\n" +
        "contract Shelf\n    associate Part\ncontract IntShelf: Shelf\n    Self.(Shelf).Part is HoldsInt\ncontract TextShelf: Shelf\n    Self.(Shelf).Part is HoldsText\n";

    private const string KeyedSides = "contract Look<K>\n    associate Out\n    func look(self: ref/Self, k: ref/K) -> i32\ncontract ByName<K>: Look<K>\n    Self.(Look<K>).Out is string\n" +
        "contract ByRank<K>: Look<K>\n    Self.(Look<K>).Out is i32\ncontract Shelf\n    associate Index\ncontract Named<K>: Shelf\n    Self.(Shelf).Index is ByName<K>\n" +
        "contract Ranked<K>: Shelf\n    Self.(Shelf).Index is ByRank<K>\nfunc name<I, K>(i: ref/I, k: ref/K) -> i32\n    I is ByName<K>\n    return i.look(k)\n" +
        "func rank<I, K>(i: ref/I, k: ref/K) -> i32\n    I is ByRank<K>\n    return i.look(k)\n";

    private const string Peers = "contract Maker<Z>\n    associate Item\ncontract MakesInt<Z>\n    Z is Maker<Self>\n    Z.(Maker<Self>).Item is i32\ncontract MakesText<Z>\n    Z is Maker<Self>\n    Z.(Maker<Self>).Item is string\n";

    private const string Nested = "contract Node\n    associate Next\n    associate Head\ncontract Node1: Node\n    Self.(Node).Next is Node\n    Self.(Node).Head is Option<Self.(Node).Next.(Node).Head>\n" +
        "contract Node2: Node\n    Self.(Node).Next is Node1\n    Self.(Node).Head is Option<Self.(Node).Next.(Node).Head>\n" +
        "contract Node3: Node\n    Self.(Node).Next is Node2\n    Self.(Node).Head is Option<Self.(Node).Next.(Node).Head>\n" +
        "contract Node4: Node\n    Self.(Node).Next is Node3\n    Self.(Node).Head is Option<Self.(Node).Next.(Node).Head>\n";

    // -v rows are valid, -i rows not. supplied: three Contracts away. mate: the Contract stands at the identical U. put: `Item is A` and, by Holds, `is B`,
    // whether the body names the member before or after (never: contract-first-v below). unfold: one identity a step (-i: an Option fewer).
    [Theory]
    [InlineData("supplied-v", "contract G\ncontract G1<E>: G\ncontract Q<A>\n    A is G1<Self>\ncontract R\n    associate A is Q<Self>\ncontract P\n    associate B is R\nfunc need<X>() -> i32\n    X is G\n    return 0\nfunc f<T>() -> i32\n    T is P\n    return need<T.(P).B>()\n", "")]
    [InlineData("supplied-i", "contract G\ncontract G1<E>: G\ncontract Q<A>\n    associate Z\ncontract R\n    associate A is Q<Self>\ncontract P\n    associate B is R\nfunc need<X>() -> i32\n    X is G\n    return 0\nfunc f<T>() -> i32\n    T is P\n    return need<T.(P).B>()\n", "UnprovenConstraint_Kd: return need<T.(P).B>()")]
    [InlineData("mate-v", "contract Tree\n    associate N is Owned\ncontract P\n    associate X\nfunc f<T, U>(b: ref/i32) -> i32\n    T is P\n    U is Tree\n    T.(P).X is U\n    let w: Option<ref{b}/T.(P).X.(Tree).N> = .None\n    return 0\n", "")]
    [InlineData("put-named-before-v", Suppliers + "func put<T, A, B>(v: B) -> A\n    T is Shelved<B>\n    T.(Shelf).Part.(Holder).Item is A\n    let u: Option<T.(Shelf).Part.(Holds<B>).Item> = .None\n    return v@move\n", "")]
    [InlineData("put-named-after-v", Suppliers + "func put<T, A, B>(k: uniq/A, v: B) -> ()\n    T is Shelved<B>\n    T.(Shelf).Part.(Holder).Item is A\n    k@follow = v@move\n    let u: Option<T.(Shelf).Part.(Holds<B>).Item> = .None\n", "")]
    [InlineData("put-i", Suppliers + "func put<T, A, B>(v: B) -> A\n    T is Shelved<B>\n    return v@move\n", "TypeMismatch_Kd: return v@move")]
    [InlineData("unfold-v", Nested + "func f<T>(x: ref/T.(Node).Head) -> ref/Option<Option<Option<Option<T.(Node).Next.(Node).Next.(Node).Next.(Node).Next.(Node).Head>>>>\n    T is Node4\n    return x\n", "")]
    [InlineData("unfold-i", Nested + "func f<T>(x: ref/T.(Node).Head) -> ref/Option<Option<Option<T.(Node).Next.(Node).Next.(Node).Next.(Node).Next.(Node).Head>>>\n    T is Node4\n    return x\n", "TypeMismatch_Kd: return x")]
    public void AUseReadsEveryPremiseThatTheClausesSupply(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, source + "public func main() => ()\n", records);

    // SPEC 8.2.3 (Premise errors): one Type that is i32 and string is the declaration's Error at any distance, nothing asking; what a Contract's own
    // clauses cause is that Contract's alone. In the -v rows two parameters stand between: K<N> and K<R>, and T's Item for A and for B, are one only
    // where a premise makes N and R, A and B one (-i). 8.9.2 compares the paths of one declaration, not two premises, and three Types meet peers-v's.
    [Theory]
    [InlineData("sides-i", FarSides + "func f<T>(n: i32) -> i32\n    T is IntShelf\n    T is TextShelf\n    return n\n", "InvalidConstraint_Kd: func f<T>(n: i32) -> i32")]
    [InlineData("contract-i", FarSides + "contract Case\n    associate Top is IntShelf\n    Self.(Case).Top is TextShelf\nfunc f<T>(n: i32) -> i32\n    T is Case\n    return n\n", "InvalidConstraint_Kd: contract Case")]
    [InlineData("keys-v", KeyedSides + "func both<S, N, R>(s: ref/S, i: ref/S.(Shelf).Index, n: ref/N, r: ref/R) -> i32\n    S is Named<N>\n    S is Ranked<R>\n    return name(i, n) + rank(i, r)\n", "")]
    [InlineData("keys-i", KeyedSides + "func both<S, N, R>(s: ref/S, n: ref/N, r: ref/R) -> i32\n    N is R\n    S is Named<N>\n    S is Ranked<R>\n    return 0\n", "InvalidConstraint_Kd: func both<S, N, R>(s: ref/S, n: ref/N, r: ref/R) -> i32")]
    [InlineData("peers-v", Peers + "func f<T, A, B>(n: i32) -> i32\n    A is MakesInt<T>\n    B is MakesText<T>\n    return n\n", "")]
    [InlineData("peers-contract-v", Peers + "contract Pair<A, B>\n    A is MakesInt<Self>\n    B is MakesText<Self>\n", "")]
    [InlineData("peers-i", Peers + "func f<T, A, B>(n: i32) -> i32\n    A is B\n    A is MakesInt<T>\n    B is MakesText<T>\n    return n\n", "InvalidConstraint_Kd: func f<T, A, B>(n: i32) -> i32")]
    [InlineData("peers-met-v", Peers + "struct Left\n    public init() => ()\n    Self is MakesInt<Top>\nstruct Right\n    public init() => ()\n    Self is MakesText<Top>\nstruct Top\n    public init() => ()\n    Self is Maker<Left>\n    associate Maker<Left>.Item is i32\n    Self is Maker<Right>\n    associate Maker<Right>.Item is string\nfunc f<T, A, B>(n: i32) -> i32\n    A is MakesInt<T>\n    B is MakesText<T>\n    return n\nfunc g() -> i32 => f<Top, Left, Right>(3)\n", "")]
    public void ADeclarationIsRefusedForTheTypesThatItsPremisesMakeOne(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, source + "public func main() => ()\n", records);

    // SPEC 8.2.3 ("the side, order, direction or spelling of premises"), 8.3.3: neither the order of the clauses nor that of the definitions changes a
    // verdict or a record.
    [Theory]
    [InlineData("contract-first-v", Suppliers + "func put<T, A, B>(v: B) -> A\n    T is Shelved<B>\n    T.(Shelf).Part.(Holder).Item is A\n    return v@move\n", "")]
    [InlineData("identity-first-v", Suppliers + "func put<T, A, B>(v: B) -> A\n    T.(Shelf).Part.(Holder).Item is A\n    T is Shelved<B>\n    return v@move\n", "")]
    [InlineData("contract-first-i", FarSides + "contract Marker\nfunc f<T>(n: i32) -> i32\n    T is IntShelf\n    T.(Shelf).Part.(Holder).Item is Marker\n    return n\n", "InvalidConstraint_Kd: func f<T>(n: i32) -> i32")]
    [InlineData("marker-first-i", FarSides + "contract Marker\nfunc f<T>(n: i32) -> i32\n    T.(Shelf).Part.(Holder).Item is Marker\n    T is IntShelf\n    return n\n", "InvalidConstraint_Kd: func f<T>(n: i32) -> i32")]
    public void NoOrderOfClausesOrDefinitionsChangesTheVerdict(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(row, source + "public func main() => ()\n", records);
}
