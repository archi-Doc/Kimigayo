// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>Recursive Contracts (SPEC 8.3.3; docs/dev/DECISIONS.md R7-M583), an error at each one's declaration, and what a Contract supplies
/// at depth (SPEC 8.3.2), over Contracts that go as deep as a row asks (<see cref="ContractChain"/>).</summary>
public sealed partial class RecursiveContractTest
{
    private const string Tree = "contract Tree[9]\n    associate Child is Tree\n";

    private const string Mutual = "contract A[9]\n    associate X is B\ncontract B[9]\n    associate Y is A\n";

    private const string Refinement = "contract Node\n    associate Child\ncontract Rec[9]: Node\n    Self.(Node).Child is Rec\n";

    private const string TwoStep = "contract B\n    associate Y\ncontract A[9]\n    associate X is B\n    Self.(A).X.(B).Y is A\n";

    private const string Forest = Tree + "contract Forest\n    associate Root is Tree\n";

    private const string Copies = "contract Tree[9]\n    associate Child is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\n";

    private const string Outers = "contract Holder\n    associate Item\ncontract CopyHolder: Holder\n    Self.(Holder).Item is Copy\ncontract Outer\n    associate Inner is Holder\ncontract CopyOuter: Outer\n    Self.(Outer).Inner is CopyHolder\n";

    private const string Walks = "contract Sink\n    func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>\n        effect confined\ncontract Tree[9]\n    associate Child is Tree\n    func child(self: ref/Self) -> Option<Self.Child>\n        effect confined\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup Trees\n    public func two<T>(node: T)\n        T is Tree\n        match node.child()\n            .Some(let next) => Trees.one(next@move)\n            .None => return\n    public func one<T>(node: T)\n        T is Tree[0]\n        match node.child()\n            .Some(let next) => return\n            .None => return\nstruct Holder<T>\n    T is CopyTree\n    Self is Sink\n    var node: T\n    public func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>\n";

    private const string Conditions = "contract D\ncontract C\n    associate X\nstruct Box<A>\n    Self is C when A is D\n    associate X is i32\ncontract K\n    associate Y\n";

    private const string Clauses = "    Self.(K).Y is M\n    Box<Self.(K).Y>.(C).X is Copy\nfunc needs<V>(v: ref/V)\n    V is D\n    ()\n";

    private const string IntTrees = "contract Tree[9]\n    associate Child is Tree\n    associate Value\ncontract IntTree[9]: Tree\n    Self.(Tree).Child is IntTree\n    Self.(Tree).Value is PrimitiveInteger\n";

    private const string IntTwice = "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Value) -> (T.(Tree).Child.(Tree).Value, T.(Tree).Child.(Tree).Value)\n        T is IntTree\n        return (value, value)\n";

    private const string BadChild = "contract Tree[9]\n    associate Child is Tree\ncontract Num\n    func n(self: ref/Self) -> i32\ncontract Show\n    func show(self: ref/Self) -> i32\ncontract Bad: Tree[0]\n    bool is PrimitiveInteger\nfunc needNum<U>(u: ref/U) -> i32\n    U is Num\n    return 0\nfunc needShow<U>(u: ref/U) -> i32\n    U is Show\n    return 0\nfunc probe<T>(t: ref/T, c: ref/T.(Tree).Child) -> i32\n    T is Tree\n    T.(Tree).Child is Bad\n";

    private const string Marks = "contract Mark\nfunc needMark<V>(v: ref/V)\n    V is Mark\n    ()\n";

    // R7-C2c2 c2-5a (G837, the Middle's C-304 R2, rebuilt from its text): MT's clause names MT's own parameter.
    private const string MarkArgs = MarkTree + "func needMark<V, W>(v: ref/V)\n    V is Mark<W>\n    ()\nfunc needMT<V, W>(v: ref/V)\n    V is MT[0]<W>\n    ()\n";

    private const string MarkTree = "contract Tree[9]\n    associate Child is Tree\ncontract Mark<A>\ncontract MT[9]<A>: Tree, Mark<A>\n    Self.(Tree).Child is MT<A>\n";

    // MT's requirement whose clause names MT's own reference, and a generic struct conforming to MT<i32> that implements it.
    private const string Put = "    func put<U>(self: ref/Self, u: ref/U) -> i32\n        U is MT<A>\n";

    private const string PutS = "struct S<T>\n    T is MT[8]<i32>\n    Self is MT<i32>\n    associate Tree.Child is T\n    public var tag: i32 = 0\n    public func put<U>(self: ref/Self, u: ref/U) -> i32\n";

    private const string Second = "contract MT2[9]<A, B>: Tree, Mark<B>\n    Self.(Tree).Child is MT2<A, B>\n";

    private const string SelfArg = "contract D<U>\ncontract C<A>\n    A is D<Self>\n";

    private const string Either = "contract E\ncontract D<U>\ncontract C<A>\n    A is E or D<Self>\n";

    private const string Both = "contract E\ncontract D<U>\ncontract C<A>\n    A is E and D<Self>\n";

    // G1418's rows: Q conforms to F<S> only.
    private const string QIsFs = "contract F<W>\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F<S>\n    public var tag: i32 = 0\n";

    // G1418's publication rows: D conforms to Sel<i32> only.
    private const string SelD = "contract Sel<T>\n    associate Item\nstruct D\n    Self is Sel<i32>\n    associate Sel<i32>.Item is i32\n";

    // G1418's Origin rows: D conforms to Sel<ref{static}/i32> only.
    private const string SelStatic = "contract Sel<T>\n    associate Item\nstruct D\n    Self is Sel<ref{static}/i32>\n    associate Sel<ref{static}/i32>.Item is i32\n";

    // G1418 r7's refinement rows: A's recovery clause fails by syntax, B's clause names nothing, and S conforms to L, which refines both.
    private const string TwoParents = "contract A\n    associate View{origin a, _} is ref{a}/i32\ncontract B\n    associate Item is Missing\nstruct S\n    Self is L\n";

    // c2-5a's B3 rows: Src.(HasItem).Item is a completed projection identical with i32 (SPEC 8.2.3).
    private const string SrcItem = "contract HasItem\n    associate Item\nstruct Src\n    Self is HasItem\n    associate HasItem.Item is i32\n    public var tag: i32 = 0\n";

    private const string KArgs = "contract K<A>\n    associate X\n";

    private const string KTwice = "group H\n    public func twice<T>(x: T.(K<i32>).X) -> (T.(K<i32>).X, T.(K<i32>).X)\n";

    // b1-r5's form (SPEC 6.1.1: a Container body does not see document-local functions, so the struct calls a group's function).
    private const string MarkHolder = "group N\n    public func needMark<V, W>(v: ref/V)\n        V is Mark<W>\n        ()\n" +
        "struct Holder<T>\n    T is MT<i32>\n    public var tag: i32 = 0\n    public func probe(self: ref/Self, c: ref/T.(Tree).Child)\n";

    private const string Swap = "contract P2[9]<A, B>: Tree, Mark<A>\n    Self.(Tree).Child is P2<B, A>\n";

    private const string Fixed = "contract MF[9]<A>: Tree, Mark<A>\n    Self.(Tree).Child is MF<i32>\n";

    private const string GTwice = "contract GTree<A>\n    associate Child\ngroup H\n    public func twice<T>(x: T.(GTree<i32>).Child) -> (T.(GTree<i32>).Child, T.(GTree<i32>).Child)\n";

    private const string NeedE = "contract E\nfunc needE<V>(v: ref/V)\n    V is E\n    ()\n";

    // R7-C2c2 c2-5b2's programs (artifacts/units/r7-c25b2/programs.py's): a recursive Contract whose one clause states V, with V's
    // accessors at depth 1, 2 and 3: a negated user Contract atom (NM), its positive twin (PM), none (NB), `not Copy` (NC), Contract
    // arguments (NA, also with a projection argument K), a negated identity atom (KS) and its positive twin (KP); and the callees.
    private const string NegatedMarks = "contract Marker\ncontract NM[9]\n    associate Next is NM\n    associate V\n    Self.(NM).V is not Marker\n    func near(self: ref/Self) -> ref/Self.(NM).V\n    func deep(self: ref/Self) -> ref/Self.(NM).Next.(NM).V\n    func deep3(self: ref/Self) -> ref/Self.(NM).Next.(NM).Next.(NM).V\n";

    private const string PositiveMarks = "contract Marker\ncontract PM[9]\n    associate Next is PM\n    associate V\n    Self.(PM).V is Marker\n    func near(self: ref/Self) -> ref/Self.(PM).V\n    func deep(self: ref/Self) -> ref/Self.(PM).Next.(PM).V\n    func deep3(self: ref/Self) -> ref/Self.(PM).Next.(PM).Next.(PM).V\n";

    private const string BareMarks = "contract Marker\ncontract NB[9]\n    associate Next is NB\n    associate V\n    func near(self: ref/Self) -> ref/Self.(NB).V\n    func deep(self: ref/Self) -> ref/Self.(NB).Next.(NB).V\n    func deep3(self: ref/Self) -> ref/Self.(NB).Next.(NB).Next.(NB).V\n";

    private const string NegatedCopies = "contract NC[9]\n    associate Next is NC\n    associate V\n    Self.(NC).V is not Copy\n    func near(self: ref/Self) -> ref/Self.(NC).V\n    func deep(self: ref/Self) -> ref/Self.(NC).Next.(NC).V\n    func deep3(self: ref/Self) -> ref/Self.(NC).Next.(NC).Next.(NC).V\n";

    private const string NegatedDs = "contract D<U>\ncontract NA[9]\n    associate Next is NA\n    associate V\n    Self.(NA).V is not D<i32>\n    func near(self: ref/Self) -> ref/Self.(NA).V\n    func deep(self: ref/Self) -> ref/Self.(NA).Next.(NA).V\n    func deep3(self: ref/Self) -> ref/Self.(NA).Next.(NA).Next.(NA).V\n";

    private const string NegatedDks = "contract D<U>\ncontract NA[9]\n    associate Next is NA\n    associate V\n    associate K\n    Self.(NA).V is not D<Self.(NA).K>\n    func near(self: ref/Self) -> ref/Self.(NA).V\n    func deep(self: ref/Self) -> ref/Self.(NA).Next.(NA).V\n    func deep3(self: ref/Self) -> ref/Self.(NA).Next.(NA).Next.(NA).V\n    func deepk(self: ref/Self) -> ref/Self.(NA).Next.(NA).K\n";

    private const string NegatedTexts = "contract KS[9]\n    associate Next is KS\n    associate V\n    Self.(KS).V is not string\n    func near(self: ref/Self) -> ref/Self.(KS).V\n    func deep(self: ref/Self) -> ref/Self.(KS).Next.(KS).V\n    func deep3(self: ref/Self) -> ref/Self.(KS).Next.(KS).Next.(KS).V\n";

    private const string PositiveTexts = "contract KP[9]\n    associate Next is KP\n    associate V\n    Self.(KP).V is string\n    func near(self: ref/Self) -> ref/Self.(KP).V\n    func deep(self: ref/Self) -> ref/Self.(KP).Next.(KP).V\n    func deep3(self: ref/Self) -> ref/Self.(KP).Next.(KP).Next.(KP).V\n";

    private const string NoMark = "func noMark<V>(v: ref/V) -> i32\n    V is not Marker\n    return 0\n";

    private const string NoTag = "func noTag<V>(v: ref/V) -> i32\n    V is not Tag\n    return 0\n";

    private const string NoCopy = "func noCopy<V>(v: ref/V) -> i32\n    V is not Copy\n    return 0\n";

    private const string NotText = "func notText<V>(v: ref/V) -> i32\n    V is not string\n    return 0\n";

    private const string NotI32 = "func notI32<V>(v: ref/V) -> i32\n    V is not i32\n    return 0\n";

    private const string NoD = "func noD<V>(v: ref/V) -> i32\n    V is not D<i32>\n    return 0\n";

    private const string NoD64 = "func noD64<V>(v: ref/V) -> i32\n    V is not D<i64>\n    return 0\n";

    private const string NoDw = "func noDW<V, W>(v: ref/V, w: ref/W) -> i32\n    V is not D<W>\n    return 0\n";

    // SPEC 10.1's `keep` pair: the first overload requires the Constraint and is strictly best (fewer defaults).
    private const string PickMark = "internal group One\n    internal func pickm<F>(f: ref/F) -> i32\n        F is Marker\n        return 1\ninternal group Two\n    internal func pickm<F>(f: ref/F, tag: i32 = 0) -> i32\n        return 2\n";

    private const string PickText = "internal group One\n    internal func pickt<F>(f: ref/F) -> i32\n        F is string\n        return 1\ninternal group Two\n    internal func pickt<F>(f: ref/F, tag: i32 = 0) -> i32\n        return 2\n";

    private const string Runner = "contract Runner\n    func run(self: ref/Self) -> i32\n";

    // PLAN G1407's programs (artifacts/units/g1406/programs.py, with r7-c25b2's helpers): a recursive Contract with `next` whose own
    // `Self` clause (`not ObjectPayload`, NP) or parent (Copy, CPA) states every link, or nothing does (NB0); V's conjunction
    // clauses, negated (NA2), positive (PA2) and nested (PA3), a disjunction (NOR2) and a negated conjunction (NNA2); and the callees.
    private const string NotPayloads = "contract NP[9]\n    associate Next is NP\n    Self is not ObjectPayload\n    func next(self: ref/Self) -> ref/Self.(NP).Next\n";

    private const string ParentCopies = "contract CPA[9]: Copy\n    associate Next is CPA\n    func next(self: ref/Self) -> ref/Self.(CPA).Next\n";

    private const string BareNexts = "contract NB0[9]\n    associate Next is NB0\n    func next(self: ref/Self) -> ref/Self.(NB0).Next\n";

    private const string NegatedConjuncts = "contract Marker\ncontract Tag\ncontract NA2[9]\n    associate Next is NA2\n    associate V\n    Self.(NA2).V is (not Marker) and (not Tag)\n    func near(self: ref/Self) -> ref/Self.(NA2).V\n    func deep(self: ref/Self) -> ref/Self.(NA2).Next.(NA2).V\n    func deep3(self: ref/Self) -> ref/Self.(NA2).Next.(NA2).Next.(NA2).V\n";

    private const string PositiveConjuncts = "contract Marker\ncontract Tag\ncontract PA2[9]\n    associate Next is PA2\n    associate V\n    Self.(PA2).V is Marker and Tag\n    func near(self: ref/Self) -> ref/Self.(PA2).V\n    func deep(self: ref/Self) -> ref/Self.(PA2).Next.(PA2).V\n    func deep3(self: ref/Self) -> ref/Self.(PA2).Next.(PA2).Next.(PA2).V\n";

    private const string NestedConjuncts = "contract Marker\ncontract Tag\ncontract Other\ncontract PA3[9]\n    associate Next is PA3\n    associate V\n    Self.(PA3).V is Marker and (Tag and Other)\n    func near(self: ref/Self) -> ref/Self.(PA3).V\n    func deep(self: ref/Self) -> ref/Self.(PA3).Next.(PA3).V\n    func deep3(self: ref/Self) -> ref/Self.(PA3).Next.(PA3).Next.(PA3).V\n";

    private const string NegatedDisjuncts = "contract Marker\ncontract Tag\ncontract NOR2[9]\n    associate Next is NOR2\n    associate V\n    Self.(NOR2).V is (not Marker) or (not Tag)\n    func near(self: ref/Self) -> ref/Self.(NOR2).V\n    func deep(self: ref/Self) -> ref/Self.(NOR2).Next.(NOR2).V\n    func deep3(self: ref/Self) -> ref/Self.(NOR2).Next.(NOR2).Next.(NOR2).V\n";

    private const string NegatedConjunction = "contract Marker\ncontract Tag\ncontract NNA2[9]\n    associate Next is NNA2\n    associate V\n    Self.(NNA2).V is not (Marker and Tag)\n    func near(self: ref/Self) -> ref/Self.(NNA2).V\n    func deep(self: ref/Self) -> ref/Self.(NNA2).Next.(NNA2).V\n    func deep3(self: ref/Self) -> ref/Self.(NNA2).Next.(NNA2).Next.(NNA2).V\n";

    // The review's twins (artifacts/units/g1406/review-twins.py, F's G1406-3 C1): an identity clause stating its own link (KI), and an
    // identity atom inside a conjunction (KC).
    private const string LinkIdentities = "contract Marker\ncontract KI[9]\n    associate Next is KI\n    associate X\n    Self.(KI).X is Self\n    Self.(KI).X is Marker\n    func next(self: ref/Self) -> ref/Self.(KI).Next\n";

    private const string ConjunctIdentities = "contract Marker\ncontract KC[9]\n    associate Next is KC\n    associate V\n    associate W\n    Self.(KC).V is Self.(KC).W and Copy\n    Self.(KC).W is Marker\n    func near(self: ref/Self) -> ref/Self.(KC).V\n    func deep(self: ref/Self) -> ref/Self.(KC).Next.(KC).V\n    func deep3(self: ref/Self) -> ref/Self.(KC).Next.(KC).Next.(KC).V\n";

    private const string NeedNotPayload = "func needNotOP<V>(v: ref/V) -> i32\n    V is not ObjectPayload\n    return 0\n";

    private const string NeedPayload = "func needOP<V>(v: ref/V) -> i32\n    V is ObjectPayload\n    return 0\n";

    private const string NeedCopy = "func needCopy<V>(v: ref/V) -> i32\n    V is Copy\n    return 0\n";

    private const string NeedMarker = "func needMark<V>(v: ref/V) -> i32\n    V is Marker\n    return 0\n";

    private const string NeedOther = "func needOther<V>(v: ref/V) -> i32\n    V is Other\n    return 0\n";

    // PLAN G1406's programs (artifacts/units/g1406/programs-u2.py, with r7-c25b2's helpers and its review's textOnly): KP's twin with
    // another associate W that no clause states (KP2), and the callees requiring string or i32.
    private const string OtherAssociates = "contract KP2[9]\n    associate Next is KP2\n    associate V\n    associate W\n    Self.(KP2).V is string\n    func deep(self: ref/Self) -> ref/Self.(KP2).Next.(KP2).V\n    func deepw(self: ref/Self) -> ref/Self.(KP2).Next.(KP2).W\n";

    private const string TextOnly = "func textOnly<V>(v: ref/V) -> i32\n    V is string\n    return 0\n";

    private const string Next = "    associate Next is Rc\n";

    private const string NeedI32 = "func needI32<V>(v: ref/V) -> i32\n    V is i32\n    return 0\n";

    // e2-7's programs (artifacts/units/r7-c2-next/design-p0.md R1.5 and review-p0.md's twins): a constructed member whose component is
    // a string two links up (the order pairs), a Contract argument at a sibling link, a cycle's mate, a requirement call over a
    // supplied identity, and a path equation to a deeper projection (SPEC 8.3.3).
    private const string IdentityOrders = "contract KA\n    associate V\n    Self.(KA).V is string\ncontract K\n    associate A is KA\n    associate X\n    associate Y\n    Self.(K).X is Option<Self.(K).A.(KA).V>\n    Self.(K).Y is Option<string>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func v(self: ref/Self) -> ref/Self.(K).A.(KA).V\n";

    // The request pair (G1406-8): X and Y are abstract; K's clauses make Option<X> the projection R and Option<Y> the projection S at the
    // link T.(K).A, where KA supplies R is S (SPEC 8.3.2), so X is Y by decomposition (8.2.3) and `T.(K).Y is Marker` proves X is Marker.
    private const string RequestOrders = "contract KA\n    associate R\n    associate S\n    Self.(KA).R is Self.(KA).S\ncontract Marker\ncontract K\n    associate A is KA\n    associate X\n    associate Y\n    Self.(K).A.(KA).R is Option<Self.(K).X>\n    Self.(K).A.(KA).S is Option<Self.(K).Y>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func p(self: ref/Self) -> ref/Self.(K).A.(KA).R\n";

    private const string SiblingArguments = "contract Two<E, F>\n    associate P\n    Self.(Two<E, F>).P is E\n    Self.(Two<E, F>).P is F\ncontract K\n    associate A\n    associate B\n    associate D\n    Self.(K).D is Two<Self.(K).A, Self.(K).B>\n";

    private const string SwappedArguments = "contract Two<E, F>\n    associate P\n    Self.(Two<E, F>).P is E\n    Self.(Two<E, F>).P is F\ncontract K\n    associate B\n    associate A\n    associate D\n    Self.(K).D is Two<Self.(K).A, Self.(K).B>\n";

    private const string TreeArguments = "contract Two<E, F>\n    associate P\n    Self.(Two<E, F>).P is E\n    Self.(Two<E, F>).P is F\ncontract Tree[9]\n    associate Child is Tree\n    associate A\n    associate B\n    associate D\n    Self.(Tree).D is Two<Self.(Tree).A, Self.(Tree).B>\n";

    private const string SwappedTreeArguments = "contract Two<E, F>\n    associate P\n    Self.(Two<E, F>).P is E\n    Self.(Two<E, F>).P is F\ncontract Tree[9]\n    associate Child is Tree\n    associate B\n    associate A\n    associate D\n    Self.(Tree).D is Two<Self.(Tree).A, Self.(Tree).B>\n";

    private const string CycleMates = "contract Mk[9]\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n";

    private const string ChainedTakes = "contract KR[9]\n    associate Next is KR\n    associate A\n    Self.(KR).A is string\n    func take(self: ref/Self, s: ref/string) -> i32\n";

    private const string PathEquation = "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\n";

    // The limited root's order pairs (review-rev1's B1, G1406-9 B1 (a)): Pq of stride 1 supplies P.(Pq).Up is P.Next^34.(Pq).Up with
    // P = T.(D).P, D's clause names the deep end (SPEC 8.2.3, 8.3.2), and g(t.p().far()) closes the root P.Next^34; the rows append
    // the clause's right side.
    private const string LimitedOrders = "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Up\n    func far(self: ref/Self) -> ref/Self.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next\ncontract D\n    associate P is Pq\n    Self.(D).P.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is ";

    private const string LimitedReaders = "\n    func p(self: ref/Self) -> ref/Self.(D).P\nfunc g<Y>(y: ref/Y) -> i32\n    Y is Pq[36]\n    return 0\n";

    // A cycle's mate beside a value two links further (review-rev1's N1 twins): T.Next^3.(Mk).Up is T.Next^2, T.Next^3.(Mk).V is string.
    private const string CycleValues = "contract Mk[9]\n    associate Next is Mk\n    associate Up\n    associate V\n    Self.(Mk).Next.(Mk).Up is Self\n    Self.(Mk).V is string\n    func d3v(self: ref/Self) -> ref/Self.(Mk).Next.(Mk).Next.(Mk).Next.(Mk).V\n    func up2(self: ref/Self) -> ref/Self.(Mk).Next.(Mk).Next.(Mk).Next.(Mk).Up\n";

    // The Middle's C-313 B1 views (c2-2): AT2 supplies `T.(Tree).Child is AT3`, whose identity clause makes `T.(Tree).Child.(Tree).Alias`
    // identical with `T.(Tree).Child.(Tree).Child`, an AT3 (SPEC 8.2.3), so it is Copy; the view has no identity premise, so it keeps rows.
    private const string Orders = OrdersHead + "    Self.(Tree).Alias is Self.(Tree).Child\n" + OrdersTail;

    private const string OrdersHead = "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\n    associate Other is Tree\n    associate Free\n" +
        "contract AT3[9]: Tree, Copy\n    Self.(Tree).Child is AT3\n";

    private const string OrdersTail = "contract AT2: Tree, Copy\n" +
        "    Self.(Tree).Child is AT3\nfunc needsTree<V>(v: ref/V)\n    V is Tree[0]\n    ()\nfunc needsCopy<V>(v: ref/V)\n    V is Copy\n    ()\n";

    // SPEC 8.3.3, Recursive Contracts (PLAN G2978, DECISIONS R7-M583; programs and labels: artifacts/units/g2978): a Contract that supplies,
    // directly, through its parents or through the Contracts it supplies, a Constraint that requires a Type to conform to it again is an
    // error at its declaration, one record at each such Contract, whatever uses it (a refiner or a user on no cycle rests). An identity, a
    // requirement under `or` or `not`, a requirement of a function and a struct's own conformance are no such Constraint (the V rows), and a
    // struct whose associated Type grows has no recursive Contract and keeps its own record (structgrow-i).
    [Theory]
    [InlineData("tree-use-i", "contract Tree\n    associate Child is Tree\n    func child(self: ref/Self) -> ref{self}/Self.Child\nstruct Node\n    Self is Tree\n    associate Tree.Child is Node\n    public init() => ()\n    public func child(self: ref/Self) -> ref{self}/Node => $abort(\"unused\")\nfunc walk<T>(t: ref/T) -> i32\n    T is Tree\n    return walk(t.child())\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Tree")]
    [InlineData("refiner-i", "contract Tree\n    associate Child is Tree\ncontract CopyTree: Tree, Copy\n    Self.(Tree).Child is CopyTree\ncontract Forest\n    associate Root is Tree\ncontract Sub: Tree\nfunc twice<T>(value: T.(Tree).Child) -> (T.(Tree).Child, T.(Tree).Child)\n    T is CopyTree\n    return (value, value)\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Tree | CyclicBinding_Kd: contract CopyTree: Tree, Copy")]
    [InlineData("mutual2-i", "contract A\n    associate N is B\ncontract B\n    associate M is A\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract A | CyclicBinding_Kd: contract B")]
    [InlineData("mutual3-i", "contract Leafy\ncontract A\n    associate N is B\ncontract B\n    associate N is C and Leafy\ncontract C: Leafy\n    associate N is A\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract A | CyclicBinding_Kd: contract B | CyclicBinding_Kd: contract C: Leafy")]
    [InlineData("parent-i", "contract Shrub\n    associate Child is Bonsai\ncontract Bonsai: Shrub\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Shrub | CyclicBinding_Kd: contract Bonsai: Shrub")]
    [InlineData("deep-i", "contract Inner\n    associate Y\ncontract A\n    associate X is Inner\n    Self.(A).X.(Inner).Y is A\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract A")]
    [InlineData("grow-i", "contract Nested<A>\n    associate Inner is Nested<Option<A>>\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Nested<A>")]
    [InlineData("window-i", "contract Window\n    Self.(Window).Next.(Window).Head is Option<Self.(Window).Head>\n    associate Next is Window\n    associate Head\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Window")]
    [InlineData("argself-i", "contract Peer<A>\n    A is Peer<A>\n    func meet(self: ref/Self, other: ref/A) -> i32\nstruct P\n    Self is Peer<P>\n    public init() => ()\n    public func meet(self: ref/Self, other: ref/P) -> i32 => 0\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Peer<A>")]
    [InlineData("fbound-i", "contract Node<E>\n    E is Edge<Self>\ncontract Edge<N>\n    N is Node<Self>\nstruct Place\n    Self is Node<Road>\n    public init() => ()\nstruct Road\n    Self is Edge<Place>\n    public init() => ()\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Node<E> | CyclicBinding_Kd: contract Edge<N>")]
    [InlineData("arggrow-i", "contract C<A>\n    A is C<A>\n    associate X\n    associate H\n    A.(C<A>).X is C<A.(C<A>).X>\n    A.(C<A>).H is Option<A.(C<A>).X.(C<A.(C<A>).X>).H>\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract C<A>")]
    [InlineData("wrap-i", "contract Tree\n    associate Child is Tree\nstruct Boxed<T>\n    T is Tree\n    Self is Tree\n    associate Tree.Child is T\n    public let value: T\n    public init(value: T) => self.value = value@move\npublic func main() => Console.writeLine(\"ok\")\n", "CyclicBinding_Kd: contract Tree")]
    [InlineData("structgrow-i", "contract C\n    associate X\nstruct G<A>\n    Self is C\n    associate C.X is Option<G<Option<A>>.(C).X>\n    public init() => ()\nfunc probe<T>(x: ref/G<T>.(C).X)\n    ()\npublic func main() => Console.writeLine(\"ok\")\n", "InvalidAssociatedType_Kd: Self is C")]
    [InlineData("self-v", "contract Linked\n    func next(self: ref/Self) -> Option<ref{self}/Self>\n    func same<U>(self: ref/Self, other: ref/U) -> bool\n        U is Linked\nstruct Link\n    Self is Linked\n    public init() => ()\n    public func next(self: ref/Self) -> Option<ref{self}/Self> => .None\n    public func same<U>(self: ref/Self, other: ref/U) -> bool\n        U is Linked\n        return false\nfunc ends<T>(t: ref/T) -> bool\n    T is Linked\n    return t.same(t)\npublic func main() -> ()\n    let link = Link.init()\n    _ = link.next()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("chain-v", "contract Leafy\n    func weight(self: ref/Self) -> i32\ncontract Branch\n    associate Leaf is Leafy\n    func leaf(self: ref/Self) -> ref{self}/Self.Leaf\ncontract Trunk\n    associate Limb is Branch\n    func limb(self: ref/Self) -> ref{self}/Self.Limb\nstruct Pine\n    Self is Leafy\n    public init() => ()\n    public func weight(self: ref/Self) -> i32 => 3\nstruct Bough\n    Self is Branch\n    associate Branch.Leaf is Pine\n    public let pine: Pine\n    public init() => self.pine = Pine.init()\n    public func leaf(self: ref/Self) -> ref{self}/Pine => self.pine@ref\nstruct Stem\n    Self is Trunk\n    associate Trunk.Limb is Bough\n    public let bough: Bough\n    public init() => self.bough = Bough.init()\n    public func limb(self: ref/Self) -> ref{self}/Bough => self.bough@ref\nfunc weigh<T>(t: ref/T) -> i32\n    T is Trunk\n    return t.limb().leaf().weight()\npublic func main() -> ()\n    let stem = Stem.init()\n    if weigh(stem@ref) == 3\n        Console.writeLine(\"ok\")\n", "")]
    [InlineData("or-v", "contract Leafy\ncontract Bush\n    associate Child is Bush or Leafy\nstruct Twig\n    Self is Leafy\n    public init() => ()\nstruct Shoot\n    Self is Bush\n    associate Bush.Child is Twig\n    public init() => ()\nfunc probe<T>(t: ref/T)\n    T is Bush\n    ()\npublic func main() -> ()\n    let shoot = Shoot.init()\n    probe(shoot@ref)\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("orgrow-v", "contract K<A>\n    associate X is K<Option<A>> or Copy\ncontract N<A>\n    associate Y is not N<Option<A>>\nstruct S\n    Self is K<i32>\n    Self is N<i32>\n    associate K<i32>.X is i32\n    associate N<i32>.Y is i32\n    public init() => ()\nfunc probe<T>(t: ref/T)\n    T is K<i32>\n    T is N<i32>\n    ()\npublic func main() -> ()\n    let s = S.init()\n    probe(s@ref)\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("arg-v", "contract D<U>\ncontract C\n    associate X is D<Self>\nstruct Mate\n    Self is D<Holder>\n    public init() => ()\nstruct Holder\n    Self is C\n    associate C.X is Mate\n    public init() => ()\nfunc probe<T>(t: ref/T)\n    T is C\n    ()\npublic func main() -> ()\n    let h = Holder.init()\n    probe(h@ref)\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("patheq-v", "contract PAB\n    associate A\ncontract PA\n    associate B is PAB\ncontract PBA\n    associate B\ncontract PB\n    associate A is PBA\ncontract Top\n    associate A is PA\n    associate B is PB\n    Self.(Top).A.(PA).B.(PAB).A is Self.(Top).B.(PB).A.(PBA).B\nstruct SAB\n    Self is PAB\n    associate PAB.A is i32\nstruct SA\n    Self is PA\n    associate PA.B is SAB\nstruct SBA\n    Self is PBA\n    associate PBA.B is i32\nstruct SB\n    Self is PB\n    associate PB.A is SBA\nstruct STop\n    Self is Top\n    associate Top.A is SA\n    associate Top.B is SB\n    public init() => ()\nfunc right<T>(x: ref/T.(Top).B.(PB).A.(PBA).B)\n    T is Top\n    ()\nfunc left<T>(x: ref/T.(Top).A.(PA).B.(PAB).A)\n    T is Top\n    right<T>(x)\npublic func main() -> ()\n    let n = 1\n    left<STop>(n@ref)\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("cond-v", "contract Leafy\n    associate Item\nstruct Plain\n    Self is Leafy\n    associate Leafy.Item is i32\n    public init() => ()\nstruct Wrap<T>\n    Self is Leafy when T is Leafy\n        associate Leafy.Item is T.(Leafy).Item\n    public let value: T\n    public init(value: T) => self.value = value@move\nfunc probe<T>(t: ref/T)\n    T is Leafy\n    ()\npublic func main() -> ()\n    let w = Wrap<Wrap<Plain>>.init(value: Wrap<Plain>.init(value: Plain.init()))\n    probe(w@ref)\n    Console.writeLine(\"ok\")\n", "")]
    // Each below ends: a recursive Contract whose own context another premise's error keeps (rfs), a chain read past the refused Constraint (rk-rec-i),
    // cycles of two lengths at one projection (period), and supplies that turned or grew at every step (get-1, b1-pq, grow-self).
    [InlineData("rfs-generic", "contract K<B>\n    associate Y\ncontract E<B>\n    associate W\n    associate N\n    Self.(E<B>).W is B\n    Self.(E<B>).N is E<(B, i32)>\nfunc f<X, T, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    X is E<T>\n    ()\nfunc g<X, T, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    X is E<T>\n    f(slot@follow@uniq, w, t@move, u@move, y@move)\npublic func main() => ()\n", "CyclicBinding_Kd: contract E<B>")]
    [InlineData("rfs-tree", "contract Tree\n    associate Child is Tree\n    associate Up\n    Self.(Tree).Up is i32\nfunc f<T>(x: ref/T.(Tree).Up) -> ref/i32\n    T is Tree\n    return x\npublic func main() => ()\n", "CyclicBinding_Kd: contract Tree")]
    [InlineData("rfs-full", "contract K<B>\n    associate Y\ncontract E<B>\n    associate W\n    associate N\n    Self.(E<B>).W is B\n    Self.(E<B>).N is E<(B, i32)>\nfunc f<X, T, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    X is E<T>\n    ()\nstruct SK {origin a}\n    Self is K<ref{static}/i32>\n    associate K<ref{static}/i32>.Y is ref{a}/i32\n    let q: ref{a}/i32\n    public init(q: ref{a}/i32) => self.q = q\nfunc st() -> ref{static}/i32 => $abort(\"x\")\nfunc inspect<E>(v: ref/E) => ()\nfunc g()\n    var x = 1\n    var y = 2\n    let z = 4\n    let w = SK.init(z@ref)\n    var h = x@ref\n    f(h@uniq, w@ref, st(), st(), y@ref)\n    y = 3\n    inspect(h@ref)\npublic func main() => ()\n", "CyclicBinding_Kd: contract E<B>")]
    [InlineData("rk-rec-i", "contract Marker\ncontract It\n    associate Next is Mid\ncontract Mid\n    associate Next is It\n    associate N\n    Self.(Mid).N is i32\nfunc f<T>() -> ()\n    T is It\n    T.(It).Next.(Mid).Next.(It).Next.(Mid).N is Marker\n    ()\npublic func main() => ()\n", "CyclicBinding_Kd: contract It | CyclicBinding_Kd: contract Mid")] // Q13, rule W (PLAN G3606): the subject is i32 only through the refused Constraint
    [InlineData("get-1", "contract Hold<H>\n    func get(self: ref/Self) -> i32\ncontract Node<A>\n    associate Next is Node<A>\n    associate Item\n    A is Hold<Self.(Node<A>).Item>\nfunc f<T, W>(w: ref/W) -> i32\n    T is Node<W>\n    return w.get()\npublic func main() => ()\n", "CyclicBinding_Kd: contract Node<A>")]
    [InlineData("period-23-1", "contract B0\n    associate X is B0\n    associate N\ncontract P2_0: B0\n    Self.(B0).X is P2_1\ncontract P2_1: B0\n    Self.(B0).X is P2_0\n    Self.(B0).N is i32\ncontract P3_0: B0\n    Self.(B0).X is P3_1\ncontract P3_1: B0\n    Self.(B0).X is P3_2\ncontract P3_2: B0\n    Self.(B0).X is P3_0\n    Self.(B0).N is string\nfunc f<T>() -> ()\n    T is P2_0\n    T is P3_0\n    ()\npublic func main() => ()\n", "CyclicBinding_Kd: contract B0 | CyclicBinding_Kd: contract P2_0: B0 | CyclicBinding_Kd: contract P2_1: B0 | CyclicBinding_Kd: contract P3_0: B0 | CyclicBinding_Kd: contract P3_1: B0 | CyclicBinding_Kd: contract P3_2: B0")]
    [InlineData("period-56-1", "contract B0\n    associate X is B0\n    associate N\ncontract P5_0: B0\n    Self.(B0).X is P5_1\ncontract P5_1: B0\n    Self.(B0).X is P5_2\ncontract P5_2: B0\n    Self.(B0).X is P5_3\ncontract P5_3: B0\n    Self.(B0).X is P5_4\ncontract P5_4: B0\n    Self.(B0).X is P5_0\n    Self.(B0).N is i32\ncontract P6_0: B0\n    Self.(B0).X is P6_1\ncontract P6_1: B0\n    Self.(B0).X is P6_2\ncontract P6_2: B0\n    Self.(B0).X is P6_3\ncontract P6_3: B0\n    Self.(B0).X is P6_4\ncontract P6_4: B0\n    Self.(B0).X is P6_5\ncontract P6_5: B0\n    Self.(B0).X is P6_0\n    Self.(B0).N is string\nfunc f<T>() -> ()\n    T is P5_0\n    T is P6_0\n    ()\npublic func main() => ()\n", "CyclicBinding_Kd: contract B0 | CyclicBinding_Kd: contract P5_0: B0 | CyclicBinding_Kd: contract P5_1: B0 | CyclicBinding_Kd: contract P5_2: B0 | CyclicBinding_Kd: contract P5_3: B0 | CyclicBinding_Kd: contract P5_4: B0 | CyclicBinding_Kd: contract P6_0: B0 | CyclicBinding_Kd: contract P6_1: B0 | CyclicBinding_Kd: contract P6_2: B0 | CyclicBinding_Kd: contract P6_3: B0 | CyclicBinding_Kd: contract P6_4: B0 | CyclicBinding_Kd: contract P6_5: B0")]
    [InlineData("b1-pq", "contract D<U>\n    U is C\ncontract C\n    associate Y\n    associate P is D<Self>\n    associate Q is D<Self.Y>\ncontract CC: C\n    Self.(C).Y is Copy\ngroup H\n    public func h<T>(t: T.(C).Y)\n        T is C\n        ()\ncontract Visit\n    func visit(self: ref/Self)\n        effect confined\nstruct W<U>\n    U is CC\n    Self is Visit\n    let node: U.(C).Y\n    public func visit(self: ref/Self)\n        H.h<U>(self.node)\n()\n", "CyclicBinding_Kd: contract D<U> | CyclicBinding_Kd: contract C")] // Q13, rule W (PLAN G3606): C keeps its context, so CC conforms to it
    [InlineData("grow-self-1", "contract G\ncontract D<E, B>\n    associate Q is R<Self, B>\n    Self.(D<E, B>).Q is Self\ncontract R<A, B>\n    A is D<Self, Option<B>>\nfunc needG<X>() -> i32\n    X is G\n    return 0\nfunc needR<X, A>() -> i32\n    X is R<A, i32>\n    return 0\nfunc f<T, W>() -> i32\n    T is D<W, i32>\n    return needG<T>()\npublic func main() => ()\n", "CyclicBinding_Kd: contract D<E, B> | CyclicBinding_Kd: contract R<A, B>")]
    [InlineData("grow-self-2", "contract G\ncontract D<E, B>\n    associate Q is R<Self, B>\n    Self.(D<E, B>).Q is Self\ncontract R<A, B>\n    A is D<Self, Option<B>>\nfunc needG<X>() -> i32\n    X is G\n    return 0\nfunc needR<X, A>() -> i32\n    X is R<A, i32>\n    return 0\nfunc f<T, W>() -> i32\n    T is D<W, i32>\n    return needR<T.(D<W, i32>).Q, T>()\npublic func main() => ()\n", "CyclicBinding_Kd: contract D<E, B> | CyclicBinding_Kd: contract R<A, B>")]
    public void ARecursiveContractIsItsDeclarationsError(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 8.3.3, 8.2.3, 23.1.2 (PLAN G3606): a recursive Contract that also makes a projection a Type over the next conformance's: each step of the
    // projection would be one Type larger, without end, for a reader that took what the refused Constraint says. It supplies nothing at any depth,
    // and the Contract keeps its context from its record on, so every question about the projection ends within the deadline, a Type has one form
    // in the whole pass (no InternalInvariant_Kd), and each use rests on the one record of each Contract on the cycle.
    [Theory]
    [InlineData("option", Next, "Option<Self.(Rc).Next.(Rc).Item>")]
    [InlineData("tuple", Next, "(Self.(Rc).Next.(Rc).Item, i32)")]
    [InlineData("array", Next, "[2 of Self.(Rc).Next.(Rc).Item]")]
    [InlineData("result", Next, "Result<Self.(Rc).Next.(Rc).Item, i32>")]
    [InlineData("struct", Next, "Cell<Self.(Rc).Next.(Rc).Item>")]
    [InlineData("itself", Next, "Self.(Rc).Next.(Rc).Item")]
    [InlineData("ring", "    associate Next is Sc\n", "Option<Self.(Rc).Next.(Sc).Item>", " | CyclicBinding_Kd: contract Sc")]
    public async Task AUseOfARecursiveContractEndsAndRestsOnItsRecord(string form, string next, string item, string more = "")
    {
        string[] uses =
        [
            "func f<W>(x: W.(Rc).Item) -> W.(Rc).Item\n    W is Rc\n    return x@move\n",
            "func f<W>(x: ref/W.(Rc).Next.(Peer).Item, y: ref/W.(Rc).Next)\n    W is Rc\n    ()\n",
            "func f<W>(x: W.(Rc).Item) -> (W.(Rc).Item, W.(Rc).Item)\n    W is Rc\n    W.(Rc).Item is Copy\n    return (x, x)\n",
            "struct Hold<W>\n    W is Rc\n    public let x: W.(Rc).Item\n    public init(x: W.(Rc).Item) => self.x = x@move\n",
            "struct Hold<W>\n    W is Rc\n    Self is Copy when W.(Rc).Item is Copy\n    public let x: W.(Rc).Item\n    public init(x: W.(Rc).Item) => self.x = x@move\n",
            "contract Use\n    func take<W>(self: ref/Self, x: W.(Rc).Item) -> i32\n        W is Rc\nstruct S\n    Self is Use\n    public init() => ()\n    public func take<W>(self: ref/Self, x: W.(Rc).Item) -> i32\n        W is Rc\n        return 1\n",
            "func f<W>(x: W.(Rc).Item)\n    W is Rc\n    ()\nfunc g<W>(x: W.(Rc).Item)\n    W is Rc\n    f<W>(x@move)\n",
        ];

        var contracts = "struct Cell<T>\n    Self is Copy when T is Copy\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
            $"contract Rc\n    associate Item\n{next}    Self.(Rc).Item is {item}\n" +
            (more.Length == 0 ? string.Empty : "contract Sc\n    associate Item\n    associate Next is Rc\n    Self.(Sc).Item is Option<Self.(Sc).Next.(Rc).Item>\n");
        var cancel = TestContext.Current.CancellationToken;
        var programs = uses.Select(x => contracts + x.Replace("(Peer)", more.Length == 0 ? "(Rc)" : "(Sc)", StringComparison.Ordinal) + "public func main() => ()\n").ToArray();
        var run = Task.Run(() => Assert.All(programs, x => CompilationTestHelper.AssertRecordsAtLines(form, x, "CyclicBinding_Kd: contract Rc" + more)), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        await run;
    }

    // SPEC 8.2.3, 23.1.2 (PLAN G3606, G3515): a recursive Contract with a second error of its own reports both, each once and at the Contract, and a use
    // reports what is its own: a type specified against an identity that the Contract states.
    [Theory]
    [InlineData("contradiction", "    associate Up\n    Self.(Rc).Up is i32\n    Self.(Rc).Up is bool\n", "struct Na<T>\n    T is Rc\n    public let a: T\n", " | InvalidConstraint_Kd: Self.(Rc).Up is bool")]
    [InlineData("capability", "    associate Up\n    Self.(Rc).Up is string\n    Self.(Rc).Up is Copy\n", "struct Na<T>\n    T is Rc\n    public let a: T\n", " | InvalidConstraint_Kd: contract Rc")]
    [InlineData("conformer", "    associate Up\n    Self.(Rc).Up is Option<Self.(Rc).Next>\n", "struct S\n    Self is Rc\n    associate Rc.Next is S\n    associate Rc.Up is Option<S>\n    public init() => ()\n", "")]
    [InlineData("other", "    associate Up\n    Self.(Rc).Up is Option<Self.(Rc).Next>\n", "struct S\n    Self is Rc\n    associate Rc.Next is S\n    associate Rc.Up is i32\n    public init() => ()\n", " | InvalidAssociatedType_Kd: Self is Rc")]
    public void ARecursiveContractKeepsItsOtherErrors(string form, string clauses, string use, string more)
        => CompilationTestHelper.AssertRecordsAtLines(form, "contract Rc\n    associate Next is Rc\n" + clauses + use + "public func main() => ()\n", "CyclicBinding_Kd: contract Rc" + more);

    // The check's tables are pooled: a warm rebind that walks a chain, two Contracts that supply each other and a set of three allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindThatWalksTheContractsAllocatesNothing()
    {
        var c = Bind(Copies + "func probe<T>(value: T.(Tree).Child)\n    T is CopyTree\n    ()\n");
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        var cyclic = MirBuildTest.Compile("contract A\n    associate X is B\ncontract B\n    associate Y is A\ncontract Tree\n    associate Child is Tree\npublic func main() => ()\n");
        Assert.False(cyclic.Binding.Result.IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => cyclic.Binding.Bind(BindingMode.Final)));
    }

    // A row is (unit, form, program, records). Its verdict comes from SPEC, never from a build: records is empty for a valid program, which
    // also generates, and otherwise lists each expected Error as `Code: source line` (see CompilationTestHelper.AssertRecordsAtLines). unit
    // guard: the row runs today and must keep passing. Any other marker names the unit or PLAN row that the row came with; an Explicit row
    // is Explicit until its PLAN row closes and its unit removes the marker. `dotnet xUnitTest.dll -class <class> -explicit on` runs all of them.
    [Theory]
    // SPEC 8.3.2, 8.5.3: `T is CopyTree` supplies Copy to every projection a query needs, however deep and whatever its spelling, in a non-recursive
    // Contract too; `T is Tree` supplies none, and a read that leaves its source initialized needs Copy (SPEC 8.15.1).
    [InlineData("guard", "value1", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child) -> (T.(Tree).Child, T.(Tree).Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2", "value2", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2", "value4", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2", "value8", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("guard", "value2n", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is Tree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "value2hint", Copies + "group H\n    public func twice<T>(hint: ref/T.(Tree).Child.(CopyTree).Child, value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("guard", "value2after", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child, hint: ref/T.(Tree).Child.(CopyTree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2", "nonrec", Outers + "func inspect<T>(value: T.(Outer).Inner.(Holder).Item) -> i32\n    T is CopyOuter\n    let a = value\n    let b = value\n    return 0\n", "")]
    [InlineData("guard", "nonrecn", Outers + "func inspect<T>(value: T.(Outer).Inner.(Holder).Item) -> i32\n    T is Outer\n    let a = value\n    let b = value\n    return 0\n", "TransferRequired_Kd: let a = value | TransferRequired_Kd: let b = value")]

    // SPEC 15.6.4: a widened effect conflicts as an unknown call does, even where the caller's premises would classify every effect it replaces.
    [InlineData("guard", "s5two", Walks + "        Trees.two(self.node)\n        return .Ok(())\n", "")]
    [InlineData("guard", "s5one", Walks + "        Trees.one(self.node)\n        return .Ok(())\n", "")]

    // SPEC 8.11.3, 8.3.2: the callee's own premises prove every destroyed Type Copy, whatever the projection's spelling.
    [InlineData("C2", "a4h", Copies + "group H\n    public func h<T>(t: T.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        ()\ncontract Visit\n    func visit(self: ref/Self)\n        effect confined\nstruct W<U>\n    U is CopyTree\n    U is Copy\n    U.(Tree).Child is U\n    Self is Visit\n    let node: U\n    public func visit(self: ref/Self)\n        H.h<U>(self.node)\n", "")]
    public void CopyReachesAProjectionWhateverItsSpelling(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", ContractChain.Expand(program + "()"), records);

    // DECISIONS R7-C2e2-1 at c2-2's merge (N3 of its merge review): o1's view has no identity premise, so its Tree request keeps the
    // view's entry; the Copy request extends, filing the facts again under its extended keys, so it reopens the entry as its own and
    // writes nothing into the Kept entry; `T.(Tree).Other`, asked last, forms the entry again. The pairs indexed over Orders' after each
    // request, exact: the Tree request forms the entry (24); the Copy request extends as its class's closure (R7-C2c2 c2-4b, DECISIONS
    // R4.13), from its root and again from its re-rooted root under the declaration's table, each walking round reopening the entry
    // before it files (74); the last request forms the entry again (84). Each publication's start forgets the Kept entries (R7-C2e2
    // e2-3a, ForgetKeptTables), so a Kept entry of the view is formed again at its next read, 10 pairs each: the capability phase's
    // first publication adds 10 to each program, the after-bodies one 10 where the last request left the entry Kept (the Tree requests;
    // the Copy request's own entry went when it returned, and Supply's rows reader forms it once more for a later `V is Copy`
    // proposition, R7-C2c2 c2-5b2, F's CC-25): 44, 94 and 104 (24, 74 and 84 without the forget). N3's observable: an
    // extension writing into the Kept entry leaves it Kept for the last request, which then indexes nothing (104 -> 84; reopening by the
    // table's finality did: a round with no rows builds a Final table).
    // R7-C2c2 c2-5c (F's CC-35): IndexNormalized files the reading of a Contract fact over a projection in a view with no identity
    // premise too (the per-fact domain; plan section 2's cost), so the view's entries index those readings beside AT2's facts: 24 more
    // pairs in each program, (44, 94, 104) -> (68, 118, 128).
    // R7-C2e2 e2-7 (G1406-49 (4), G1406-50; SPEC 8.2.3): the view's identity closure closes the probe's parts at its declaration, so
    // the three programs index alike, each term over Orders' own: the requests' pairs are the Tree request's, dev's 68, and the Copy
    // and the last request index nothing (dev's 50 and 10); one T(G) entry per view per serial (GroundsEntry), 8 more formations, 68
    // pairs and no reading; and each later round's re-filing of `own` under its table's keys alone (ExtendRound's FileByTable), 4 more
    // rounds filing 0, 1, 1 and 1 class-key pairs, 3: (68, 118, 128) -> (139, 139, 139). N3's observable becomes: no request extends
    // into the view's Kept entry (each extension is the closure's, in its own entry), so the Copy and the last request add nothing to
    // the Tree request's count. While FileByTable filed the view's facts again under their subjects (a second filing under one key),
    // those rounds filed 40, and the programs 176. G1406-55 S3 (G1406-49 (4)): a key's closure files each abstract member of its rows
    // under the key, so at serial 3 the request for T.(Tree).Child.(Tree).Alias, a member of T.Child.Child's rows (AT3's identity at
    // T.Child), reads that closure: it forms no T(G) entry of its own (10 pairs) and re-roots no more (IdentityRestarts 1 -> 0). The
    // T(G) entries are 7 formations, 58 pairs (serial 1: T, T.Child, T.Alias, T.Other, 7 each; serial 3: T.Child.Child, T.Child.Other
    // and T, 10 each), the requests' 68 and the class-key 3 unchanged: (139, 139, 139) -> (129, 129, 129).
    // PLAN G2588 (R7-M525): the probe, a root function, binds its header and Constraints after every step of the Container declarations,
    // after the capability phase's publication (PublishSourceStates' ForgetKeptTables), so nothing it forms is forgotten there and formed
    // again: dev's 98 pairs before that publication (its serial-1 T(G) entry formed once per root, four times, as nothing is Kept before
    // the proof gate, and its requests' entries) go; after it the probe's readings form once, Kept for its roots' closures (51 pairs in
    // its ranks' steps: 48 before the document-local cut and 3 between it and ValidateConformances' publication; 10 after that
    // publication, dev's 31). The cut (E27-BOUND (P)) forgets the header's filings before SettlePremiseFailures, so no reading keyed by
    // a closure the final publication forgets is formed again after it (without the cut 48 + 2 + 21). Traced by marker (ForgetKeptTables
    // and the cut; artifacts/units/g2588/land/phases-*.txt). The decisions are the same, and N3's observable holds:
    // (129, 129, 129) -> (61, 61, 61).
    // PLAN G2978 (SPEC 8.3.3): Orders' Contracts are finite chains, so the numbers above are history: (24, 24, 24), measured alike with this
    // text on the compiler before G2978 and after it. The observable is the same: the Copy and the last request add nothing.
    [Fact]
    public void AnExtensionReopensTheViewsKeptEntryAsItsOwn()
    {
        var probe = "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, o: ref/T.(Tree).Other)\n    T is AT2\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n";
        var orders = Work(Orders);
        var tree = Work(Orders + probe) - orders;
        probe += "    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n";
        var copy = Work(Orders + probe) - orders;
        probe += "    needsTree<T.(Tree).Other>(o)\n";
        Assert.Equal((24, 24, 24), (tree, copy, Work(Orders + probe) - orders));

        static int Work(string source) => Bind(source).Binding.ClosureIndexWork;
    }

    // G1406-17 (e2-7 R3.5 form (ii); SPEC 8.2.3's grounds include the identities `T is AT2` supplies at every depth): AT2's associate
    // bound `Self.(Tree).Child is AT3` reaches AT3's identity clause `Self.(Tree).Alias is Self.(Tree).Child`, so at T.Child, Alias is
    // Child and the probe returns r as its result (at3, valid). The counterpart: no Contract holds an identity clause (Orders without
    // AT3's), so Alias and Child are distinct associated Types and the return is a Type mismatch (none, invalid, SPEC 8.2.3).
    [Theory]
    [InlineData("at3", Orders, "")]
    [InlineData("none", OrdersHead + OrdersTail, "TypeMismatch_Kd: return r")]
    public void AContractsIdentityClauseIsAGroundThroughItsAssociatesBound(string row, string orders, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            row,
            ContractChain.Expand(orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias) -> ref/T.(Tree).Child.(Tree).Child\n    T is AT2\n    return r\npublic func main() => ()\n"),
            records);

    [Theory]
    // SPEC 8.3.2 (the refinement row), 8.3.3 (Finality): a Contract premise supplies each conformance its refinement clauses state, at any
    // depth, in any order of declarations and premises, through Contracts that supply each other, inside a Tuple or an Option, through an
    // identity the view's facts state and whatever the qualifiers. Unit C2a1's rows are the programs Enumerate newly accepts (and p30n,
    // whose records were the premise's and are now the read's); each has its invalid counterpart, which the same premises never prove.
    [InlineData("C2a1", "p01-declorder", "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        return (value, value)\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ncontract Tree[9]\n    associate Child is Tree\n", "")]
    [InlineData("C2a1", "p02-premorder", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child.(Tree).Child)\n        T is Tree\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p03-mutual", "contract A[9]\n    associate N is B\ncontract B[9]\n    associate M is A\ncontract CA[9]: A, Copy\n    Self.(A).N is CB\ncontract CB[9]: B, Copy\n    Self.(B).M is CA\ngroup H\n    public func twice<T>(value: T.(A).N.(B).M.(A).N) -> (T.(A).N.(B).M.(A).N, T.(A).N.(B).M.(A).N)\n        T is CA\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p06-shallowprem", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child.(Tree).Child)\n        T is Tree\n        T.(Tree).Child is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p08-identity", Copies + "group H\n    public func twice<T, U>(value: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        U is Tree\n        U.(Tree).Child is T.(Tree).Child\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p11-depthident", "contract Tree[9]\n    associate Child is Tree\n    associate Alias\n    Self.(Tree).Alias is Self.(Tree).Child\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Alias.(Tree).Child) -> (T.(Tree).Child.(Tree).Alias.(Tree).Child, T.(Tree).Child.(Tree).Alias.(Tree).Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p23-tuplecopy", Copies + "group H\n    public func twice<T>(value: (T.(Tree).Child.(Tree).Child, i32)) -> ((T.(Tree).Child.(Tree).Child, i32), (T.(Tree).Child.(Tree).Child, i32))\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p24-optioncopy", Copies + "group H\n    public func twice<T>(value: Option<T.(Tree).Child.(Tree).Child>) -> (Option<T.(Tree).Child.(Tree).Child>, Option<T.(Tree).Child.(Tree).Child>)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p25dr-deepident", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child) -> (T.(Tree).Child, T.(Tree).Child)\n        T is CopyTree\n        T.(Tree).Alias.(Tree).Alias.(Tree).Alias is T.(Tree).Child\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p25er-deeperdemand", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        T.(Tree).Alias.(Tree).Alias is T.(Tree).Child\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p27v-arithrec", "contract K[9]\n    associate Y is M\ncontract M[9]: K, Addable<Self>\n    Self.(K).Y.(Addable<Self.(K).Y>).Output is Copy\ngroup H\n    public func twice<T>(value: T.(K).Y.(Addable<T.(K).Y>).Output) -> (T.(K).Y.(Addable<T.(K).Y>).Output, T.(K).Y.(Addable<T.(K).Y>).Output)\n        T is M\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p27r-arithrec", "contract K\n    associate Y\ncontract M[9]: K, Addable<Self>\n    Self.(K).Y is M\n    Self.(K).Y.(Addable<Self.(K).Y>).Output is Copy\ngroup H\n    public func twice<T>(value: T.(K).Y.(Addable<T.(K).Y>).Output) -> (T.(K).Y.(Addable<T.(K).Y>).Output, T.(K).Y.(Addable<T.(K).Y>).Output)\n        T is M\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p29a-unqualified", Copies + "group H\n    public func twice<T>(value: T.Child.Child) -> (T.Child.Child, T.Child.Child)\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2a1", "p30-paramident", Copies + "group H\n    public func twice<T, U>(value: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        T is U\n        return (value, value)\n", "")]
    [InlineData("guard", "p03n-mutual", "contract A[9]\n    associate N is B\ncontract B[9]\n    associate M is A\ncontract CA[9]: A, Copy\n    Self.(A).N is CB\ncontract CB[9]: B\n    Self.(B).M is CA\ngroup H\n    public func twice<T>(value: T.(A).N.(B).M.(A).N) -> (T.(A).N.(B).M.(A).N, T.(A).N.(B).M.(A).N)\n        T is CA\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "p06n-deepprem", Copies + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is Tree\n        T.(Tree).Child.(Tree).Child.(Tree).Child is CopyTree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "p08n-identity", Copies + "group H\n    public func twice<T, U>(value: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        U is Tree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "p11n-depthident", "contract Tree[9]\n    associate Child is Tree\n    associate Alias\n    Self.(Tree).Alias is Self.(Tree).Child\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Alias.(Tree).Child) -> (T.(Tree).Child.(Tree).Alias.(Tree).Child, T.(Tree).Child.(Tree).Alias.(Tree).Child)\n        T is Tree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "p23n-tuplecopy", Copies + "group H\n    public func twice<T>(value: (T.(Tree).Child.(Tree).Child, i32)) -> ((T.(Tree).Child.(Tree).Child, i32), (T.(Tree).Child.(Tree).Child, i32))\n        T is Tree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "p24n-optioncopy", Copies + "group H\n    public func twice<T>(value: Option<T.(Tree).Child.(Tree).Child>) -> (Option<T.(Tree).Child.(Tree).Child>, Option<T.(Tree).Child.(Tree).Child>)\n        T is Tree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "p27rn-arithrec", "contract K\n    associate Y\ncontract M[9]: K, Addable<Self>\n    Self.(K).Y is M\n    Self.(K).Y.(Addable<Self.(K).Y>).Output is Copy\ngroup H\n    public func twice<T>(value: T.(K).Y) -> (T.(K).Y, T.(K).Y)\n        T is M\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "p29n-unqualified", Copies + "group H\n    public func twice<T>(value: T.Child.Child) -> (T.Child.Child, T.Child.Child)\n        T is Tree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("C2a1", "p30n-paramident", Copies + "group H\n    public func twice<T, U>(value: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n        T is Tree\n        T is U\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]

    // R7-C2a (design review 4, N2): a request drops the rows its preparation's demands left before its walk reads them. Normalizing the
    // Output premise under `T is U` asks whether U.(Tree).Child is a PrimitiveInteger (the built-in Addable's Output), and that demand
    // enumerates U and U.(Tree).Child from the written facts alone, which state T; kept, those empty rows would hide `U is CopyTree`
    // from the walk of U.(Tree).Child.(Tree).Child, whose rows come only through its prefixes' clauses.
    [InlineData("C2a1", "p33-prepmemo", Copies + "func needs<V>(v: ref/V)\n    V is CopyTree[0]\n    ()\nfunc probe<T, U>(value: ref/U.(Tree).Child.(Tree).Child)\n    T is CopyTree\n    T is U\n    T.(Tree).Child is Addable<T.(Tree).Child>\n    T.(Tree).Child.(Addable<T.(Tree).Child>).Output is Copy\n    needs<U.(Tree).Child.(Tree).Child>(value)\n", "")]
    [InlineData("C2a1", "p33n-prepmemo", Copies + "func needs<V>(v: ref/V)\n    V is CopyTree[0]\n    ()\nfunc probe<T, U>(value: ref/U.(Tree).Child.(Tree).Child)\n    T is Tree\n    T is U\n    T.(Tree).Child is Addable<T.(Tree).Child>\n    T.(Tree).Child.(Addable<T.(Tree).Child>).Output is Copy\n    needs<U.(Tree).Child.(Tree).Child>(value)\n", "UnprovenConstraint_Kd: needs<U.(Tree).Child.(Tree).Child>(value)")]

    // Accepted before Enumerate and still: an identity written from the supplied subject, a clause whose normalization asks a capability
    // of the link being enumerated (the walk demands nothing, so it is never re-entered), a parameter identity over a refining Contract.
    [InlineData("guard", "p25r-headbound", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child) -> (T.(Tree).Child, T.(Tree).Child)\n        T is CopyTree\n        T.(Tree).Alias.(Tree).Alias is T.(Tree).Child\n        return (value, value)\n", "")]
    [InlineData("guard", "p26-reentry", "contract K\n    associate Y is PrimitiveInteger\ncontract M: K\n    Self.(K).Y.(Addable<Self.(K).Y>).Output is Copy\ngroup H\n    public func twice<T>(value: T.(K).Y) -> (T.(K).Y, T.(K).Y)\n        T is M\n        return (value, value)\n", "")]
    [InlineData("guard", "p32b-leafcache", "contract D: Copy\ncontract C\n    associate X\nstruct Box<A>\n    Self is C when A is Copy\n    associate X is i32\ngroup H\n    public func twice<T, U>(value: U) -> (U, U)\n        T is D\n        T is U\n        return (value, value)\n", "")]

    // SPEC 8.2.3: identity is symmetric and replaces inside a subject, so a premise's supply (8.3.2) reaches every Type of its identity
    // class: a supplied subject (a fact's or a clause instance's) reached through an identity premise (unit C2c2 c2-1's rule).
    [InlineData("C2c2", "p08z-paramident", Copies + "group H\n    public func twice<T, U>(value: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n        U is T\n        T is CopyTree\n        return (value, value)\n", "")]
    [InlineData("C2c2", "p25-headbound", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child) -> (T.(Tree).Child, T.(Tree).Child)\n        T is CopyTree\n        T.(Tree).Child is T.(Tree).Alias.(Tree).Alias\n        return (value, value)\n", "")]
    [InlineData("C2c2", "p25a-headbound", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Alias.(Tree).Alias) -> (T.(Tree).Alias.(Tree).Alias, T.(Tree).Alias.(Tree).Alias)\n        T is CopyTree\n        T.(Tree).Child is T.(Tree).Alias.(Tree).Alias\n        return (value, value)\n", "")]
    [InlineData("C2c2", "p25d-deepident", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child) -> (T.(Tree).Child, T.(Tree).Child)\n        T is CopyTree\n        T.(Tree).Child is T.(Tree).Alias.(Tree).Alias.(Tree).Alias\n        return (value, value)\n", "")]
    [InlineData("C2c2", "p25e-deeperdemand", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is CopyTree\n        T.(Tree).Child is T.(Tree).Alias.(Tree).Alias\n        return (value, value)\n", "")]
    [InlineData("C2c2", "p28-unnormdemand", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\n    associate Other\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ngroup H\n    public func twice<T>(value: T.(Tree).Other.(Tree).Child) -> (T.(Tree).Other.(Tree).Child, T.(Tree).Other.(Tree).Child)\n        T is CopyTree\n        T.(Tree).Child is T.(Tree).Alias.(Tree).Alias\n        T.(Tree).Other is T.(Tree).Child\n        return (value, value)\n", "")]
    // R7-C2c2 (review 1, B1): a view holding a derived identity fact (T is K, K stating Self.(K).X is i32) has no Final identity table
    // (W6); the key is formed from the view's classes whatever their finality, so these stay accepted.
    [InlineData("C2c2", "nf1-nonfinal", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\n    associate Other\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ncontract K\n    associate X\n    Self.(K).X is i32\nfunc twice<T, U>(value: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n    U is T\n    T is CopyTree\n    T is K\n    return (value, value)\n", "")]
    [InlineData("guard", "nf2-nonfinal", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\n    associate Other\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ncontract K\n    associate X\n    Self.(K).X is i32\nfunc twice<T, U>(value: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n    T is U\n    T is CopyTree\n    T is K\n    return (value, value)\n", "")]
    [InlineData("C2c2", "nf3-nonfinal", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\n    associate Other\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\ncontract K\n    associate X\n    Self.(K).X is i32\nfunc twice<T>(value: T.(Tree).Alias.(Tree).Alias) -> (T.(Tree).Alias.(Tree).Alias, T.(Tree).Alias.(Tree).Alias)\n    T is CopyTree\n    T is K\n    T.(Tree).Child is T.(Tree).Alias.(Tree).Alias\n    return (value, value)\n", "")]
    // R7-C2c2 c2-2 (SPEC 8.2.3 grounds: the identity Constraints `T is MT` supplies apply at every depth): `T.(Tree).Child is MT`
    // supplies `T.(Tree).Child.(Tree).Alias is T.(Tree).Child.(Tree).Child`; the walk's identity rows join the request's classes.
    [InlineData("C2c22", "idd1-depth2", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MT[9]: Tree, Copy\n    Self.(Tree).Child is MT\n    Self.(Tree).Alias is Self.(Tree).Child\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Alias) -> (T.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Alias)\n        T is MT\n        return (value, value)\n", "")]
    [InlineData("C2c22", "idd2-depth3", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MT[9]: Tree, Copy\n    Self.(Tree).Child is MT\n    Self.(Tree).Alias is Self.(Tree).Child\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Alias) -> (T.(Tree).Child.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Child.(Tree).Alias)\n        T is MT\n        return (value, value)\n", "")]
    [InlineData("guard", "idd1n-depth2", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MT[9]: Tree, Copy\n    Self.(Tree).Child is MT\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Alias) -> (T.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Alias)\n        T is MT\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "idd2n-depth3", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MT[9]: Tree, Copy\n    Self.(Tree).Child is MT\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Alias) -> (T.(Tree).Child.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Child.(Tree).Alias)\n        T is MT\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    // SPEC 8.3.3: one answer whichever demand asks first (ord1, ord2), and the same record in both orders without the clause.
    [InlineData("C2c22", "ord1-aliasfirst", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc needsCopy<V>(v: ref/V)\n    V is Copy\n    ()\nfunc probe<T>(a: ref/T.(Tree).Child.(Tree).Alias, c: ref/T.(Tree).Child.(Tree).Child)\n    T is MTI\n    needsCopy<T.(Tree).Child.(Tree).Alias>(a)\n    needsCopy<T.(Tree).Child.(Tree).Child>(c)\n", "")]
    [InlineData("C2c22", "ord2-childfirst", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc needsCopy<V>(v: ref/V)\n    V is Copy\n    ()\nfunc probe<T>(a: ref/T.(Tree).Child.(Tree).Alias, c: ref/T.(Tree).Child.(Tree).Child)\n    T is MTI\n    needsCopy<T.(Tree).Child.(Tree).Child>(c)\n    needsCopy<T.(Tree).Child.(Tree).Alias>(a)\n", "")]
    [InlineData("guard", "ord1n-aliasfirst", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\nfunc needsCopy<V>(v: ref/V)\n    V is Copy\n    ()\nfunc probe<T>(a: ref/T.(Tree).Child.(Tree).Alias, c: ref/T.(Tree).Child.(Tree).Child)\n    T is MTI\n    needsCopy<T.(Tree).Child.(Tree).Alias>(a)\n    needsCopy<T.(Tree).Child.(Tree).Child>(c)\n", "UnprovenConstraint_Kd: needsCopy<T.(Tree).Child.(Tree).Alias>(a)")]
    [InlineData("guard", "ord2n-childfirst", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\nfunc needsCopy<V>(v: ref/V)\n    V is Copy\n    ()\nfunc probe<T>(a: ref/T.(Tree).Child.(Tree).Alias, c: ref/T.(Tree).Child.(Tree).Child)\n    T is MTI\n    needsCopy<T.(Tree).Child.(Tree).Child>(c)\n    needsCopy<T.(Tree).Child.(Tree).Alias>(a)\n", "UnprovenConstraint_Kd: needsCopy<T.(Tree).Child.(Tree).Alias>(a)")]
    // R7-C2c2 c2-2 (the Middle's C-313 B1; SPEC 8.3.3: the order of checks never changes the result): a kept row answers only where it
    // decides, so a request the rows do not refine and whose walk recorded an identity row extends as if nothing were kept. o1, o3, o4,
    // o8 and o10 ask the subject (or its link) first for a Contract its walk proves without extending; o2, o5 and o7 are the other order.
    [InlineData("C2c22", "o1-tree-copy", Orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n", "")]
    [InlineData("C2c22", "o2-copy-tree", Orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n", "")]
    [InlineData("C2c22", "o3-tree-dup", Orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n    let d = (value, value)\n", "")]
    [InlineData("C2c22", "o4-dup-tree", Orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    let d = (value, value)\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n", "")]
    [InlineData("C2c22", "o5-copy", Orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n", "")]
    [InlineData("C2c22", "o7-sig", Orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, s: ref/T.(Tree).Child.(Tree).Alias.(Tree).Child)\n    T is AT2\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n", "")]
    [InlineData("C2c22", "o8-deeper-first", Orders + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, s: ref/T.(Tree).Child.(Tree).Alias.(Tree).Child)\n    T is AT2\n    needsTree<T.(Tree).Child.(Tree).Alias.(Tree).Child>(s)\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n", "")]
    [InlineData("C2c22", "o10-final", Orders + "func probe<T, U>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    U is T\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n", "")]
    // Without AT3's identity clause the subject is only Tree (SPEC 8.3.1: a required Constraint succeeds only when Proven): the kept
    // Tree row never answers Copy (o1's invalid twin).
    [InlineData("C2c22", "o1-tree-copyn", OrdersHead + OrdersTail + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n", "UnprovenConstraint_Kd: needsCopy<T.(Tree).Child.(Tree).Alias>(r)")]
    // R7-C2c2 c2-3a: an identity row the walk records that does not reach the subject (AT3 states Other, not Alias) marks the kept
    // rows as extensible, and the extension proves nothing: the same record in both orders (the Extends entry's invalid twins).
    [InlineData("C2c23a", "o1n2-tree-copy", OrdersHead + "    Self.(Tree).Other is Self.(Tree).Child\n" + OrdersTail + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n", "UnprovenConstraint_Kd: needsCopy<T.(Tree).Child.(Tree).Alias>(r)")]
    [InlineData("C2c23a", "o2n2-copy-tree", OrdersHead + "    Self.(Tree).Other is Self.(Tree).Child\n" + OrdersTail + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Alias, value: T.(Tree).Child.(Tree).Alias)\n    T is AT2\n    needsCopy<T.(Tree).Child.(Tree).Alias>(r)\n    needsTree<T.(Tree).Child.(Tree).Alias>(r)\n", "UnprovenConstraint_Kd: needsCopy<T.(Tree).Child.(Tree).Alias>(r)")]
    // SPEC 8.2.3, 8.6.4: the identity clause at depth makes the subject an MT, so Named's `name` is its member: valid, since
    // name discovery reads Closure(scope) (R7-C2e2; it read the first walk's rows before and did not find the member); without the
    // clause it is no member.
    [InlineData("C2e2", "dm1-discovery-depth", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract Named\n    func name(self: ref/Self) -> i32\ncontract MT[9]: Tree, Named\n    Self.(Tree).Child is MT\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc probe<T>(v: ref/T.(Tree).Child.(Tree).Alias) -> i32\n    T is MT\n    return v.name()\n", "")]
    [InlineData("guard", "dm1n-discovery-depth", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract Named\n    func name(self: ref/Self) -> i32\ncontract MT[9]: Tree, Named\n    Self.(Tree).Child is MT\nfunc probe<T>(v: ref/T.(Tree).Child.(Tree).Alias) -> i32\n    T is MT\n    return v.name()\n", "UnresolvedBinding_Kd: return v.name()")]
    // The group review's twins (q1, q2 are idd1, idd2): premise order under `U is T`, mutual Contracts, demand order, a clause
    // joining a deeper Type to a shallower one (q6, eager at depth 1).
    [InlineData("C2c22", "q3a-premorder", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc twice<T, U>(value: U.(Tree).Child.(Tree).Alias) -> (U.(Tree).Child.(Tree).Alias, U.(Tree).Child.(Tree).Alias)\n    U is T\n    T is MTI\n    return (value, value)\n", "")]
    [InlineData("C2c22", "q3b-premorder", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc twice<T, U>(value: U.(Tree).Child.(Tree).Alias) -> (U.(Tree).Child.(Tree).Alias, U.(Tree).Child.(Tree).Alias)\n    T is MTI\n    U is T\n    return (value, value)\n", "")]
    [InlineData("guard", "q3an-premorder", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\nfunc twice<T, U>(value: U.(Tree).Child.(Tree).Alias) -> (U.(Tree).Child.(Tree).Alias, U.(Tree).Child.(Tree).Alias)\n    U is T\n    T is MTI\n    return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "q3bn-premorder", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\nfunc twice<T, U>(value: U.(Tree).Child.(Tree).Alias) -> (U.(Tree).Child.(Tree).Alias, U.(Tree).Child.(Tree).Alias)\n    T is MTI\n    U is T\n    return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("C2c22", "q4-mutual", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract A[9]: Tree, Copy\n    Self.(Tree).Child is B\ncontract B[9]: Tree, Copy\n    Self.(Tree).Child is A\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc twice<T>(value: T.(Tree).Child.(Tree).Alias) -> (T.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Alias)\n    T is A\n    return (value, value)\n", "")]
    [InlineData("guard", "q4n-mutual", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract A[9]: Tree, Copy\n    Self.(Tree).Child is B\ncontract B[9]: Tree, Copy\n    Self.(Tree).Child is A\nfunc twice<T>(value: T.(Tree).Child.(Tree).Alias) -> (T.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Alias)\n    T is A\n    return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("C2c22", "q5a-demands", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc both<T>(a: T.(Tree).Child.(Tree).Alias, b: T.(Tree).Child) -> (T.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Alias, T.(Tree).Child, T.(Tree).Child)\n    T is MTI\n    return (a, a, b, b)\n", "")]
    [InlineData("C2c22", "q5b-demands", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract MTI[9]: Tree, Copy\n    Self.(Tree).Child is MTI\n    Self.(Tree).Alias is Self.(Tree).Child\nfunc both<T>(a: T.(Tree).Child, b: T.(Tree).Child.(Tree).Alias) -> (T.(Tree).Child, T.(Tree).Child, T.(Tree).Child.(Tree).Alias, T.(Tree).Child.(Tree).Alias)\n    T is MTI\n    return (a, a, b, b)\n", "")]
    [InlineData("guard", "q6-shorter", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract M3[9]: Tree, Copy\n    Self.(Tree).Child is M3\n    Self.(Tree).Child.(Tree).Alias is Self.(Tree).Child\nfunc twice<T>(value: T.(Tree).Child.(Tree).Alias.(Tree).Child) -> (T.(Tree).Child.(Tree).Alias.(Tree).Child, T.(Tree).Child.(Tree).Alias.(Tree).Child)\n    T is M3\n    return (value, value)\n", "")]
    [InlineData("guard", "q6n-shorter", "contract Tree[9]\n    associate Child is Tree\n    associate Alias is Tree\ncontract M3[9]: Tree, Copy\n    Self.(Tree).Child is M3\nfunc twice<T>(value: T.(Tree).Child.(Tree).Alias.(Tree).Child) -> (T.(Tree).Child.(Tree).Alias.(Tree).Child, T.(Tree).Child.(Tree).Alias.(Tree).Child)\n    T is M3\n    return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    // The library Iterator states `LendingIterator.LentItem{_} is Item`: a view with an Iterator premise records identity rows.
    [InlineData("guard", "it1-iterator", "func twice<I>(source: uniq/I) -> (Option<I.Item>, Option<I.Item>)\n    I is Iterator\n    I.Item is Copy\n    let first = source.next()\n    return (first, first)\n", "")]
    [InlineData("guard", "it1n-iterator", "func twice<I>(source: uniq/I) -> (Option<I.Item>, Option<I.Item>)\n    I is Iterator\n    let first = source.next()\n    return (first, first)\n", "TransferRequired_Kd: return (first, first)")]

    // R7-C2c2 (review 1, the rule's wider instances): a parameter identical to a supplied projection, a conformance call, a transitive
    // identity and a Callable's projection; each invalid twin keeps its independent record, and the dependent ones went with their cause.
    [InlineData("C2c2", "id2-projident", Copies + "func twice<T, U>(value: U.(Tree).Child) -> (U.(Tree).Child, U.(Tree).Child)\n    T is CopyTree\n    U is T.(Tree).Child\n    return (value, value)\n", "")]
    [InlineData("C2c2", "id2n-projident", Copies + "func twice<T, U>(value: U.(Tree).Child) -> (U.(Tree).Child, U.(Tree).Child)\n    T is Tree\n    U is T.(Tree).Child\n    return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("C2c2", "id3-call", Copies + "func needsCopyTree<V>(v: ref/V)\n    V is CopyTree[0]\n    ()\nfunc probe<T, U>(x: ref/U.(Tree).Child)\n    U is T\n    T is CopyTree\n    needsCopyTree<U.(Tree).Child>(x)\n", "")]
    [InlineData("C2c2", "id3n-call", Copies + "func needsCopyTree<V>(v: ref/V)\n    V is CopyTree[0]\n    ()\nfunc probe<T, U>(x: ref/U.(Tree).Child)\n    U is T\n    T is Tree\n    needsCopyTree<U.(Tree).Child>(x)\n", "UnprovenConstraint_Kd: needsCopyTree<U.(Tree).Child>(x)")]
    [InlineData("C2c2", "id4-transitive", Copies + "func twice<T, U, W>(value: W.(Tree).Child) -> (W.(Tree).Child, W.(Tree).Child)\n    U is T\n    W is U\n    T is CopyTree\n    return (value, value)\n", "")]
    [InlineData("guard", "id4n-transitive", Copies + "func twice<T, U, W>(value: W.(Tree).Child) -> (W.(Tree).Child, W.(Tree).Child)\n    U is T\n    W is Tree\n    T is CopyTree\n    return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("C2c2", "kc1-callable", "contract H\n    associate F\n    Self.(H).F is Callable<(i32) -> i32>\nfunc probe<T, U>(f: ref/U.(H).F) -> i32\n    U is T\n    T is H\n    return f(1)\n", "")]
    [InlineData("C2c2", "kc1n-callable", "contract H\n    associate F\nfunc probe<T, U>(f: ref/U.(H).F) -> i32\n    U is T\n    T is H\n    return f(1)\n", "NotCallable_Kd: return f(1)")]
    // R7-C2c2 (RP17 review B1, ruling 15): a constructed member of a class (`i32`, a struct, `Option<U>`) is no key's: its conformance is
    // ResolveConformance's, so `T is Mark` never reaches `i32` or `Leaf`, and a premise that contradicts a Refuted one (SPEC 8.3.2's
    // closed world) stays its declaration's error; the consistent twins (the conformance holds) stay accepted.
    [InlineData("C2c2", "d09p-prim", Marks + "func f<T>(x: ref/i32)\n    T is i32\n    T is Mark\n    needMark<i32>(x)\n", "InvalidConstraint_Kd: func f<T>(x: ref/i32)")]
    [InlineData("C2c2", "d09q-priminf", Marks + "func f<T>(x: ref/i32)\n    T is i32\n    T is Mark\n    needMark(x)\n", "InvalidConstraint_Kd: func f<T>(x: ref/i32)")]
    // N9 (SPEC 8.2.3, 8.3.2): a premise against the closed-world refutation of a complete constructed Type its subject is identical
    // with is contradictory evidence, the premise's error at the declaration (as d09y's projection case on base), not the query's.
    [InlineData("C2c2", "d09t-paraminf", Marks + "func f<T>(y: ref/T)\n    T is i32\n    T is Mark\n    needMark(y)\n", "InvalidConstraint_Kd: func f<T>(y: ref/T)")]
    [InlineData("C2c2", "d09z-prim2", Marks + "func f<T, U>(x: ref/i32)\n    U is T\n    T is i32\n    U is Mark\n    needMark<i32>(x)\n", "InvalidConstraint_Kd: func f<T, U>(x: ref/i32)")]
    [InlineData("C2c2", "d09r-struct", Marks + "struct Leaf\n    public var v: i32\nfunc f<T>(x: ref/Leaf)\n    T is Leaf\n    T is Mark\n    needMark<Leaf>(x)\n", "InvalidConstraint_Kd: func f<T>(x: ref/Leaf)")]
    [InlineData("C2c2", "d09y-leafproj", Marks + "contract Holder\n    associate Item\nstruct Leaf\n    public var v: i32\nfunc f<T>(x: ref/Leaf)\n    T is Holder\n    T.(Holder).Item is Leaf\n    T.(Holder).Item is Mark\n    needMark<Leaf>(x)\n", "InvalidConstraint_Kd: func f<T>(x: ref/Leaf) <- T.(Holder).Item is Mark")] // R7-C3 (C2 rulings 245 (i), 273, 278; DECISIONS Q13): SPEC 8.2.3's "once"; the record's related premises are its Failed premises (`Item is Leaf` stays valid; the failed `Item is Mark` speaks to `Leaf is Mark`)
    [InlineData("C2c2", "d09y-noquery", Marks + "contract Holder\n    associate Item\nstruct Leaf\n    public var v: i32\nfunc f<T>(x: ref/Leaf)\n    T is Holder\n    T.(Holder).Item is Leaf\n    T.(Holder).Item is Mark\n    ()\n", "InvalidConstraint_Kd: func f<T>(x: ref/Leaf) <- T.(Holder).Item is Mark")] // R7-C3 (C2 rulings 245 (i), 273, 278; DECISIONS Q13): SPEC 8.2.3's "once"; the record's related premises are its Failed premises (`Item is Leaf` stays valid; the failed `Item is Mark` speaks to `Leaf is Mark`)
    [InlineData("C2c2", "d09-option", Marks + "func f<T, U>(x: ref/Option<U>)\n    T is Option<U>\n    T is Mark\n    needMark<Option<U>>(x)\n", "InvalidConstraint_Kd: func f<T, U>(x: ref/Option<U>)")] // O-344 (a): the premise's error
    [InlineData("C2c2", "d09d-optioninf", Marks + "func f<T, U>(y: ref/T)\n    T is Option<U>\n    T is Mark\n    needMark(y)\n", "InvalidConstraint_Kd: func f<T, U>(y: ref/T)")] // O-344 (a)
    // SPEC 8.2.3: `T is Copy` is evidence for the identical `Option<U>`, whose own Copy path is Unknown (not Refuted): valid; c2-4a
    // keys a constructed member to its class, so the premise reaches it (the Middle's R2-C1, its N7 with r2-c2 and r2-c7).
    [InlineData("c2-4", "d09c-optioncopy", "func f<T, U>(x: Option<U>) -> (Option<U>, Option<U>)\n    T is Option<U>\n    T is Copy\n    return (x, x)\n", "")]
    [InlineData("guard", "d09s-primcopy", "func f<T>(x: i32) -> (i32, i32)\n    T is i32\n    T is Copy\n    return (x, x)\n", "")]
    [InlineData("guard", "d09r-ok", Marks + "struct Leaf2\n    Self is Mark\n    public var v: i32\nfunc f<T>(x: ref/Leaf2)\n    T is Leaf2\n    T is Mark\n    needMark<Leaf2>(x)\n", "")]
    [InlineData("guard", "d09t-ok", Marks + "struct Leaf2\n    Self is Mark\n    public var v: i32\nfunc f<T>(y: ref/T)\n    T is Leaf2\n    T is Mark\n    needMark(y)\n", "")]
    [InlineData("guard", "d09y-ok", Marks + "contract Holder\n    associate Item\nstruct Leaf2\n    Self is Mark\n    public var v: i32\nfunc f<T>(x: ref/Leaf2)\n    T is Holder\n    T.(Holder).Item is Leaf2\n    T.(Holder).Item is Mark\n    needMark<Leaf2>(x)\n", "")]

    // SPEC 8.8, 8.3.2: `Self.(K).Y is M` supplies D to Box's condition whatever M's own state; its check ends today (ACheckOverAConditionalClauseEnds).
    [InlineData("guard", "p27c-condrec", Conditions + "contract M[9]: K, D\n" + Clauses + "func probe<T>(value: ref/T.(K).Y)\n    T is M\n    needs<T.(K).Y>(value)\n", "")]
    [InlineData("guard", "p31-prepdemand", Conditions + "contract M[9]: K, D\n" + Clauses + "func probe<T, W>(value: ref/T.(K).Y)\n    T is M\n    W is T\n    needs<T.(K).Y>(value)\n", "")]
    // SPEC 8.4.3, 8.7.1 (DECISIONS BU-152): a judged intrinsic parent is a requirement; IntTree's clause supplies PrimitiveInteger to a
    // projection two links up under `T is U` (the structural supply at depth and the boundary's reading); without the parent, unproven.
    [InlineData("C2a1", "tP1-intparent", "contract Tree[9]\n    associate Child is Tree\ncontract IntTree[9]: Tree, PrimitiveInteger\n    Self.(Tree).Child is IntTree\ncontract Tag\nfunc needs<V>(v: ref/V)\n    V is Tag\n    ()\nfunc needsPI<V>(v: ref/V)\n    V is PrimitiveInteger\n    ()\nfunc probe<T, U>(value: ref/U.(Tree).Child.(Tree).Child)\n    T is IntTree\n    T is U\n    needsPI<U.(Tree).Child.(Tree).Child>(value)\n", "")]
    [InlineData("C2a1", "tP1n-intparent", "contract Tree[9]\n    associate Child is Tree\ncontract IntTree[9]: Tree\n    Self.(Tree).Child is IntTree\ncontract Tag\nfunc needs<V>(v: ref/V)\n    V is Tag\n    ()\nfunc needsPI<V>(v: ref/V)\n    V is PrimitiveInteger\n    ()\nfunc probe<T, U>(value: ref/U.(Tree).Child.(Tree).Child)\n    T is IntTree\n    T is U\n    needsPI<U.(Tree).Child.(Tree).Child>(value)\n", "UnprovenConstraint_Kd: needsPI<U.(Tree).Child.(Tree).Child>(value)")]

    // SPEC 8.3.2, 8.7.4 (R7-C2b b1): Copy and Owned are PrimitiveInteger's refinement parents, so a PrimitiveInteger that refinement
    // supplies at any projection supplies both there: IntTree's Value one, two and three links up, under an enclosing struct's premise
    // (b1-r5), while IntTree waits for its closed clause's round (b1-r1), and PrimitiveInteger as a parent two links up (b1v6). The
    // invalid twins keep their records: a Value of a parentless Contract, Sealed (never supplied, 8.7.2), both polarities of Copy,
    // PTree without the parent, IntTree failed by a refuted closed clause (b1-r2), a struct conforming to a child of PrimitiveInteger
    // (b1-r12). A formation under a PrimitiveInteger premise reads its Copy (b1-r22). The supply also gives a value read at depth its
    // copy (b1-valueread, InternalInvariant_Kd before) and makes `not Copy` there contradictory evidence (b1-notcopy, accepted before).
    [InlineData("guard", "b1v0-depth1", IntTrees + "group H\n    public func twice<T>(value: T.(Tree).Value) -> (T.(Tree).Value, T.(Tree).Value)\n        T is IntTree\n        return (value, value)\n", "")]
    [InlineData("C2b", "b1v1-depth2", IntTrees + IntTwice, "")]
    [InlineData("C2b", "b1v2-depth3", IntTrees + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Value) -> (T.(Tree).Child.(Tree).Child.(Tree).Value, T.(Tree).Child.(Tree).Child.(Tree).Value)\n        T is IntTree\n        return (value, value)\n", "")]
    [InlineData("C2b", "b1v3-owned", IntTrees + "func needsOwned<V>(v: ref/V)\n    V is Owned\n    ()\nfunc probe<T>(value: ref/T.(Tree).Child.(Tree).Value)\n    T is IntTree\n    needsOwned<T.(Tree).Child.(Tree).Value>(value)\n", "")]
    [InlineData("guard", "b1v4-direct", "group H\n    public func twice<T>(value: T) -> (T, T)\n        T is PrimitiveInteger\n        return (value, value)\n", "")]
    [InlineData("guard", "b1v5-identity", "group H\n    public func twice<T, U>(value: U) -> (U, U)\n        T is PrimitiveInteger\n        U is T\n        return (value, value)\n", "")]
    [InlineData("C2b", "b1v6-intparent", "contract Tree[9]\n    associate Child is Tree\ncontract PTree[9]: Tree, PrimitiveInteger\n    Self.(Tree).Child is PTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is PTree\n        return (value, value)\n", "")]
    [InlineData("C2b", "b1-r1-pending", IntTrees + "    i32 is PrimitiveInteger\n" + IntTwice, "")]
    [InlineData("C2b", "b1-r5-enclosing", IntTrees + "struct Holder<T>\n    T is IntTree\n    public var tag: i32 = 0\n    public func twice(self: ref/Self, value: T.(Tree).Child.(Tree).Value) -> (T.(Tree).Child.(Tree).Value, T.(Tree).Child.(Tree).Value)\n        return (value, value)\n", "")]
    [InlineData("C2b", "b1-valueread-d2", IntTrees + "func probe<T>(r: ref/T.(Tree).Child.(Tree).Value) -> T.(Tree).Child.(Tree).Value\n    T is IntTree\n    return r\n", "")]
    [InlineData("C2b", "b1-notcopy-d2", IntTrees + "func probe<T>(value: T.(Tree).Child.(Tree).Value) -> i32\n    T is IntTree\n    T.(Tree).Child.(Tree).Value is not Copy\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(value: T.(Tree).Child.(Tree).Value) -> i32 <- T.(Tree).Child.(Tree).Value is not Copy")] // R7-C3 (C2 ruling 245 (i), Q13): SPEC 8.2.3's "once"; the premise clauses are the record's related premises
    [InlineData("guard", "b1-r22-formation", "struct Pair<X>\n    X is Copy\n    public var first: X\nfunc g<T, U>(u: ref/U)\n    T is PrimitiveInteger\n    U is Pair<T>\n    ()\n", "")]
    [InlineData("guard", "b1n1-marker", "contract Tree[9]\n    associate Child is Tree\n    associate Value\ncontract Marker\ncontract IntTree[9]: Tree\n    Self.(Tree).Child is IntTree\n    Self.(Tree).Value is Marker\n" + IntTwice, "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "b1n2-sealed", IntTrees + "func needsSealed<V>(v: ref/V)\n    V is Sealed\n    ()\nfunc probe<T>(value: ref/T.(Tree).Child.(Tree).Value)\n    T is IntTree\n    needsSealed<T.(Tree).Child.(Tree).Value>(value)\n", "UnprovenConstraint_Kd: needsSealed<T.(Tree).Child.(Tree).Value>(value)")]
    [InlineData("guard", "b1n3-notcopy", "group H\n    public func twice<T>(value: T) -> (T, T)\n        T is PrimitiveInteger\n        T is not Copy\n        return (value, value)\n", "InvalidConstraint_Kd: public func twice<T>(value: T) -> (T, T)")]
    // R7-C2c2 c2-5b2 (SPEC 8.3.2 Exact assumption and Negation; labelled from SPEC first, artifacts/units/r7-c25b2/labels.md): a negated
    // atom of any kind, a Contract one (nc2, nm2, nca2) or an identity (nts2), that a clause supplies two or more links up proves the
    // negated requirement, through `U is T` too, refutes an overload's Constraint (SPEC 10.1) and holds in a conformance's scope; a
    // written premise against it is contradictory evidence (nc2c to ncs2c, class 1). Its twins keep their verdicts: depth 1, another
    // Contract or reference, no clause, the positive clause, the use on T itself, a negated disjunction (8.3.1: no De Morgan), the
    // positive clause against a written negation, a Contract's own premises meeting, a Semantics atom (the admitted set decides, 8.3.4).
    // e2-7's closure (R7-C2e2) puts the identity at depth in the view's table, so nts2c-rev's written negation is contradictory evidence
    // (class 1) and nts2n-pos's use is refuted (10.1).
    // ncs2g's noMark is a group's (SPEC 6.1.1: a Container body never finds a root function; ncs2, a guard row, keeps that record).
    // twcall keeps b1-r2-failed's records with a name discovery before the copy (W6: a kept answer joins the limit its walk wrote).
    // p-res1 and p-res1r (F's CC-66 B1) keep `T is Show`'s own record in either order: the walk of `T.(Tree).Child` reads Bad's
    // failure, and the prefix link `T` it formed is not kept with that limit (W6: such a walk keeps its subject and key links alone).
    [InlineData("c2-5b2", "nc2", "contract NC[9]\n    associate Next is NC\n    associate V\n    Self.(NC).V is not Copy\n    func near(self: ref/Self) -> ref/Self.(NC).V\n    func deep(self: ref/Self) -> ref/Self.(NC).Next.(NC).V\nfunc noCopy<V>(v: ref/V) -> i32\n    V is not Copy\n    return 0\nfunc probe<T>(t: ref/T) -> i32\n    T is NC\n    let v = t.deep()\n    return noCopy(v)\n", "")]
    [InlineData("c2-5b2", "nc3", NegatedCopies + NoCopy + "func probe<T>(t: ref/T) -> i32\n    T is NC\n    let v = t.deep3()\n    return noCopy(v)\n", "")]
    [InlineData("c2-5b2", "nm2", NegatedMarks + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    let v = t.deep()\n    return noMark(v)\n", "")]
    [InlineData("c2-5b2", "nm3", NegatedMarks + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    let v = t.deep3()\n    return noMark(v)\n", "")]
    [InlineData("c2-5b2", "nm2i", NegatedMarks + NoMark + "func probe<T, U>(t: ref/U) -> i32\n    U is T\n    T is NM\n    let v = t.deep()\n    return noMark(v)\n", "")]
    [InlineData("c2-5b2", "nca2", NegatedDs + NoD + "func probe<T>(t: ref/T) -> i32\n    T is NA\n    let v = t.deep()\n    return noD(v)\n", "")]
    [InlineData("c2-5b2", "nca2p", NegatedDks + NoDw + "func probe<T>(t: ref/T) -> i32\n    T is NA\n    let v = t.deep()\n    let k = t.deepk()\n    return noDW(v, k)\n", "")]
    [InlineData("c2-5b2", "nts2", "contract KS[9]\n    associate Next is KS\n    associate Item\n    Self.(KS).Item is not string\n    func deep(self: ref/Self) -> ref/Self.(KS).Next.(KS).Item\nfunc notText<V>(v: ref/V) -> i32\n    V is not string\n    return 0\nfunc probe<T>(t: ref/T) -> i32\n    T is KS\n    let v = t.deep()\n    return notText(v)\n", "")]
    [InlineData("c2-5b2", "nts3", NegatedTexts + NotText + "func probe<T>(t: ref/T) -> i32\n    T is KS\n    let v = t.deep3()\n    return notText(v)\n", "")]
    [InlineData("c2-5b2", "nts2i", NegatedTexts + NotText + "func probe<T, U>(t: ref/U) -> i32\n    U is T\n    T is KS\n    let v = t.deep()\n    return notText(v)\n", "")]
    [InlineData("c2-5b2", "nmr2", "alias One\nalias Two\n" + NegatedMarks + PickMark + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    let v = t.deep()\n    return pickm(v)\n", "")]
    [InlineData("c2-5b2", "ntr2", "alias One\nalias Two\n" + NegatedTexts + PickText + "func probe<T>(t: ref/T) -> i32\n    T is KS\n    let v = t.deep()\n    return pickt(v)\n", "")]
    [InlineData("c2-5b2", "ncs2g", NegatedMarks + "group G\n    public func noMark<V>(v: ref/V) -> i32\n        V is not Marker\n        return 0\n" + Runner + "struct Box<T>\n    T is NM\n    Self is Runner\n    var value: T\n    public func run(self: ref/Self) -> i32\n        return 0\n    public func probe(self: ref/Self, t: ref/T) -> i32\n        let v = t.deep()\n        return G.noMark(v)\n", "")]
    [InlineData("c2-5b2", "nc2c", "contract Marker\ncontract NC[9]\n    associate Next is NC\n    associate V\n    Self.(NC).V is not Marker\n    func deep(self: ref/Self) -> ref/Self.(NC).Next.(NC).V\nfunc probe<T>(t: ref/T) -> i32\n    T is NC\n    T.(NC).Next.(NC).V is Marker\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("c2-5b2", "nm3c", NegatedMarks + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    T.(NM).Next.(NM).Next.(NM).V is Marker\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("c2-5b2", "ncp2c", NegatedCopies + "func probe<T>(t: ref/T) -> i32\n    T is NC\n    T.(NC).Next.(NC).V is Copy\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("c2-5b2", "nm2ci", NegatedMarks + "func probe<T, U>(t: ref/T) -> i32\n    T is NM\n    U is T\n    U.(NM).Next.(NM).V is Marker\n    return 0\n", "InvalidConstraint_Kd: func probe<T, U>(t: ref/T) -> i32")]
    [InlineData("c2-5b2", "nca2c", NegatedDs + "func probe<T>(t: ref/T) -> i32\n    T is NA\n    T.(NA).Next.(NA).V is D<i32>\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("c2-5b2", "ncs2c", NegatedMarks + Runner + "struct BoxC<T>\n    T is NM\n    T.(NM).Next.(NM).V is Marker\n    Self is Runner\n    var value: T\n    public func run(self: ref/Self) -> i32\n        return 0\n", "InvalidConstraint_Kd: struct BoxC<T> | ...")]
    [InlineData("c2-5b2", "nts2c", NegatedTexts + "func probe<T>(t: ref/T) -> i32\n    T is KS\n    T.(KS).Next.(KS).V is string\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("guard", "nc1", "contract NC[9]\n    associate Next is NC\n    associate V\n    Self.(NC).V is not Copy\n    func near(self: ref/Self) -> ref/Self.(NC).V\n    func deep(self: ref/Self) -> ref/Self.(NC).Next.(NC).V\nfunc noCopy<V>(v: ref/V) -> i32\n    V is not Copy\n    return 0\nfunc probe<T>(t: ref/T) -> i32\n    T is NC\n    let v = t.near()\n    return noCopy(v)\n", "")]
    [InlineData("guard", "nm1", NegatedMarks + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    let v = t.near()\n    return noMark(v)\n", "")]
    [InlineData("guard", "nts1", NegatedTexts + NotText + "func probe<T>(t: ref/T) -> i32\n    T is KS\n    let v = t.near()\n    return notText(v)\n", "")]
    [InlineData("guard", "nm2n-other", NegatedMarks + "contract Tag\n" + NoTag + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    let v = t.deep()\n    return noTag(v)\n", "UnprovenConstraint_Kd: return noTag(v)")]
    [InlineData("guard", "nm2n-bare", BareMarks + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NB\n    let v = t.deep()\n    return noMark(v)\n", "UnprovenConstraint_Kd: return noMark(v)")]
    [InlineData("guard", "nm2n-pos", PositiveMarks + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is PM\n    let v = t.deep()\n    return noMark(v)\n", "NoApplicableOverload_Kd: return noMark(v)")]
    [InlineData("guard", "nm0n-self", NegatedMarks + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    return noMark(t)\n", "UnprovenConstraint_Kd: return noMark(t)")]
    [InlineData("guard", "ncs2", NegatedMarks + NoMark + Runner + "struct Box<T>\n    T is NM\n    Self is Runner\n    var value: T\n    public func run(self: ref/Self) -> i32\n        return 0\n    public func probe(self: ref/Self, t: ref/T) -> i32\n        let v = t.deep()\n        return noMark(v)\n", "UnresolvedBinding_Kd: return noMark(v)")]
    [InlineData("guard", "nm2n-or", "contract Marker\ncontract Tag\ncontract NO[9]\n    associate Next is NO\n    associate V\n    Self.(NO).V is not (Marker or Tag)\n    func near(self: ref/Self) -> ref/Self.(NO).V\n    func deep(self: ref/Self) -> ref/Self.(NO).Next.(NO).V\n    func deep3(self: ref/Self) -> ref/Self.(NO).Next.(NO).Next.(NO).V\n" + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NO\n    let v = t.deep()\n    return noMark(v)\n", "UnprovenConstraint_Kd: return noMark(v)")]
    [InlineData("guard", "nca2n", NegatedDs + NoD64 + "func probe<T>(t: ref/T) -> i32\n    T is NA\n    let v = t.deep()\n    return noD64(v)\n", "UnprovenConstraint_Kd: return noD64(v)")]
    [InlineData("guard", "nts2n-other", NegatedTexts + NotI32 + "func probe<T>(t: ref/T) -> i32\n    T is KS\n    let v = t.deep()\n    return notI32(v)\n", "UnprovenConstraint_Kd: return notI32(v)")]
    [InlineData("e2-7", "nts2n-pos", PositiveTexts + NotText + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    let v = t.deep()\n    return notText(v)\n", "NoApplicableOverload_Kd: return notText(v)")]
    [InlineData("guard", "nm2c-rev", PositiveMarks + "func probe<T>(t: ref/T) -> i32\n    T is PM\n    T.(PM).Next.(PM).V is not Marker\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("e2-7", "nts2c-rev", PositiveTexts + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    T.(KP).Next.(KP).V is not string\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("Q-1753", "rkq-mark", "contract Marker\ncontract Q\n    associate Y\n    Self.(Q).Y is i32\ncontract K\n    associate X is Q\nfunc f<T>() -> ()\n    T is K\n    T.(K).X.(Q).Y is Marker\n    ()\n", "InvalidConstraint_Kd: func f<T>() -> ()")] // PLAN G3219: accepted before, INVALID (SPEC 8.3.2): the premise is `i32 is Marker`
    [InlineData("guard", "rkq-num", "contract Q\n    associate Y\n    Self.(Q).Y is i32\ncontract K\n    associate X is Q\nfunc f<T>() -> ()\n    T is K\n    T.(K).X.(Q).Y is PrimitiveInteger\n    ()\n", "")]
    [InlineData("Q-1753", "gp-join", "contract S1\n    func show(self: ref/Self) -> i32\ncontract S2\n    func show(self: ref/Self) -> i32\ncontract Q<A>\n    associate Z\ncontract J\n    associate R\ncontract H\n    associate Y\ncontract H0\n    associate X is H\ncontract A1: H\n    Self.(H).Y is Copy\ncontract K1: H0\n    Self.(H0).X is A1\ncontract A3: H\n    Self.(H).Y is i32\ncontract K3: H0\n    Self.(H0).X is A3\nfunc make<Z>() -> Z\n    return make<Z>()\ncontract K4<V>: Q<i32>, Q<V>\n    Self.(Q<i32>).Z is S1\n    Self.(Q<V>).Z is S2\ncontract KJ1: J\n    Self.(J).R is K1\ncontract KJ3: J\n    Self.(J).R is K3\ncontract KJ4: KJ1\n    Self.(J).R is K4<Self.(J).R.(H0).X.(A1).Y>\nfunc f<T>() -> i32\n    T is KJ4\n    T is KJ3\n    let x = make<T.(J).R.(Q<i32>).Z>()\n    return x.show()\n", "AmbiguousBinding_Kd: return x.show()")] // accepted before, INVALID (SPEC 8.6.4): KJ3 makes K4's V i32, so x has both `show`s
    [InlineData("guard", "gp-join-v", "contract S1\n    func show(self: ref/Self) -> i32\ncontract S2\n    func show(self: ref/Self) -> i32\ncontract Q<A>\n    associate Z\ncontract J\n    associate R\ncontract H\n    associate Y\ncontract H0\n    associate X is H\ncontract A1: H\n    Self.(H).Y is Copy\ncontract K1: H0\n    Self.(H0).X is A1\ncontract A3: H\n    Self.(H).Y is i32\ncontract K3: H0\n    Self.(H0).X is A3\nfunc make<Z>() -> Z\n    return make<Z>()\ncontract K4<V>: Q<i32>, Q<V>\n    Self.(Q<i32>).Z is S1\n    Self.(Q<V>).Z is S2\ncontract KJ1: J\n    Self.(J).R is K1\ncontract KJ3: J\n    Self.(J).R is K3\ncontract KJ4: KJ1\n    Self.(J).R is K4<Self.(J).R.(H0).X.(A1).Y>\nfunc f<T>() -> i32\n    T is KJ4\n    let x = make<T.(J).R.(Q<i32>).Z>()\n    return x.show()\n", "")]
    [InlineData("guard", "nh2c", "contract Marker\ncontract H2[1]\n    associate Next is H2\n    associate V\n    Self.(H2).V is Marker\n    Self.(H2).Next.(H2).V is not Marker\n    func near(self: ref/Self) -> ref/Self.(H2).V\n    func deep(self: ref/Self) -> ref/Self.(H2).Next.(H2).V\n    func deep3(self: ref/Self) -> ref/Self.(H2).Next.(H2).Next.(H2).V\n", "InvalidConstraint_Kd: contract H2_1: H2 | ...")]
    [InlineData("guard", "nmr2-pos", "alias One\nalias Two\n" + PositiveMarks + PickMark + "func probe<T>(t: ref/T) -> i32\n    T is PM\n    let v = t.deep()\n    return pickm(v)\n", "")]
    [InlineData("guard", "nmr2n-bare", "alias One\nalias Two\n" + BareMarks + PickMark + "func probe<T>(t: ref/T) -> i32\n    T is NB\n    let v = t.deep()\n    return pickm(v)\n", "UnprovenConstraint_Kd: return pickm(v)")]
    [InlineData("guard", "nmr2n-self", "alias One\nalias Two\n" + NegatedMarks + PickMark + "func probe<T>(t: ref/T) -> i32\n    T is NM\n    return pickm(t)\n", "UnprovenConstraint_Kd: return pickm(t)")]
    [InlineData("guard", "ntr2n-bare", "alias One\nalias Two\n" + BareMarks + PickText + "func probe<T>(t: ref/T) -> i32\n    T is NB\n    let v = t.deep()\n    return pickt(v)\n", "UnprovenConstraint_Kd: return pickt(v)")]
    [InlineData("guard", "ns0", "func probe<s/T>(value: s/T) -> i32\n    s is not object\n    return 0\n", "")]
    [InlineData("guard", "nsem-c", "contract NS[9]\n    associate Next is NS\n    associate V\n    Self.(NS).V is not object\n    func near(self: ref/Self) -> ref/Self.(NS).V\n    func deep(self: ref/Self) -> ref/Self.(NS).Next.(NS).V\n    func deep3(self: ref/Self) -> ref/Self.(NS).Next.(NS).Next.(NS).V\n", "UnresolvedBinding_Kd: Self.(NS).V is not object | ...")]
    [InlineData("guard", "b1n4-noparent", "contract Tree[9]\n    associate Child is Tree\ncontract PTree[9]: Tree\n    Self.(Tree).Child is PTree\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child) -> (T.(Tree).Child.(Tree).Child, T.(Tree).Child.(Tree).Child)\n        T is PTree\n        return (value, value)\n", "TransferRequired_Kd: return (value, value)")]
    [InlineData("guard", "b1-r2-failed", "contract Tree[1]\n    associate Child is Tree\n    associate Value\ncontract IntTree[1]: Tree\n    Self.(Tree).Child is IntTree\n    Self.(Tree).Value is PrimitiveInteger\n    bool is PrimitiveInteger\n" + IntTwice, "UnsatisfiedConstraint_Kd: bool is PrimitiveInteger")] // R7-C3 C3-1b (F's C2 rulings 288 (2), 290; DECISIONS Q13, code): `twice`'s premise `T is IntTree` names an invalid declaration (IntTree's closed `bool is PrimitiveInteger` is Refuted; SPEC 8.3.1, 8.2.3), as IntTree's own projections do (Q13, rule W; PLAN G3606): one record
    [InlineData("c2-5b2", "twcall", "contract Tree[1]\n    associate Child is Tree\n    associate Value\ncontract Num\n    func n(self: ref/Self) -> i32\ncontract IntTree[1]: Tree\n    Self.(Tree).Child is IntTree\n    Self.(Tree).Value is PrimitiveInteger\n    Self.(Tree).Value is Num\n    bool is PrimitiveInteger\ngroup H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Value) -> (T.(Tree).Child.(Tree).Value, T.(Tree).Child.(Tree).Value)\n        T is IntTree\n        let k = value.n()\n        return (value, value)\n", "UnsatisfiedConstraint_Kd: bool is PrimitiveInteger")] // Q13, rule W (PLAN G3606), 2 records: IntTree's projections read its own refuted declaration
    [InlineData("c2-5b2", "p-res1", BadChild + "    let a = needNum(c)\n    return needShow(t)\n", "UnsatisfiedConstraint_Kd: bool is PrimitiveInteger | UnprovenConstraint_Kd: return needShow(t)")]
    [InlineData("c2-5b2", "p-res1r", BadChild + "    let b = needShow(t)\n    return needNum(c)\n", "UnsatisfiedConstraint_Kd: bool is PrimitiveInteger | UnprovenConstraint_Kd: let b = needShow(t)")]
    // Guard rows (F's CC-29 (4), the Middle's C-570; CC-30 N7, N8, the review's Phase B): rd-other and rd-neg, a failed premise the
    // Copy walk does not read (another subject; a negation supplies only its atom's refutation), keep `TransferRequired_Kd` (rule W's
    // limit, SPEC 23.1.2); rv-nc2-need, a positive use the negated clause at depth refutes, is `NoApplicableOverload_Kd` (SPEC 8.3.2,
    // 10.1; dev `UnprovenConstraint_Kd`); rv-sp-field, a field's Type spelling, is accepted (dev rejects it).
    [InlineData("guard", "rd-other", "func dup<T, U>(value: ref/T, other: ref/U) -> T\n    U is Missing\n    return value@follow\n", "TransferRequired_Kd: return value@follow | UnresolvedBinding_Kd: U is Missing")]
    [InlineData("guard", "rd-neg", "func dup<T>(value: ref/T) -> T\n    T is not Missing\n    return value@follow\n", "TransferRequired_Kd: return value@follow | UnresolvedBinding_Kd: T is not Missing")]
    [InlineData("guard", "rv-nc2-need", NegatedCopies + "func needCopy<V>(v: ref/V) -> i32\n    V is Copy\n    return 0\nfunc probe<T>(t: ref/T) -> i32\n    T is NC\n    let v = t.deep()\n    return needCopy(v)\n", "NoApplicableOverload_Kd: return needCopy(v)")]
    [InlineData("guard", "rv-sp-field", NegatedMarks + NoMark + "struct Box<T>\n    T is NM\n    public var f: T.(NM).Next.(NM).V\nfunc probe<T>(b: ref/Box<T>) -> i32\n    T is NM\n    let v = b.f@ref\n    return noMark(v)\n", "")]
    [InlineData("guard", "b1-r12-userchild", "contract IntP: PrimitiveInteger\nstruct S\n    Self is IntP\n    public var tag: i32 = 0\n", "MissingContractImplementation_Kd: Self is IntP | UnsatisfiedConstraint_Kd: Self is IntP")] // u4-sub's form (S1, Q13): five MissingContractImplementation_Kd beside the kept UnsatisfiedConstraint_Kd (S's Copy and PrimitiveInteger, SPEC 23.1.2)

    // PLAN G1407 (U1; artifacts/units/g1406/plan.md section 3, labelled from SPEC first): a Contract row supplies at its link what a
    // premise supplies at its subject (SPEC 8.3.2, 8.2.3). Form A: a Contract's own `Self` clause or intrinsic
    // parent (8.7.1) holds at every link of its recursion, one and two links up; a written premise against it is contradictory evidence
    // (8.7.3, class 1); a positive use the negation refutes has no applicable overload (10.1); a bare Contract supplies nothing. Form B:
    // a conjunction clause at depth supplies each conjunct, nested ones too (8.3.1, 8.3.2 Conjunction); a disjunction supplies neither
    // side, and a negated conjunction no negated conjunct (no De Morgan). nop0 and pand1 are guards (the eager supply).
    [InlineData("g1407", "nop1", NotPayloads + NeedNotPayload + "func probe<T>(t: ref/T) -> i32\n    T is NP\n    let n = t.next()\n    return needNotOP(n)\n", "")]
    [InlineData("g1407", "nop2", NotPayloads + NeedNotPayload + "func probe<T>(t: ref/T) -> i32\n    T is NP\n    let n = t.next()\n    let m = n.next()\n    return needNotOP(m)\n", "")]
    [InlineData("g1407", "cp1a", ParentCopies + NeedCopy + "func probe<T>(t: ref/T) -> i32\n    T is CPA\n    let n = t.next()\n    return needCopy(n)\n", "")]
    [InlineData("guard", "nop0", NotPayloads + NeedNotPayload + "func probe<T>(t: ref/T) -> i32\n    T is NP\n    return needNotOP(t)\n", "")]
    [InlineData("g1407", "nop1c", NotPayloads + "func probe<T>(t: ref/T) -> i32\n    T is NP\n    T.(NP).Next is ObjectPayload\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("g1407", "cp1c", ParentCopies + "func probe<T>(t: ref/T) -> i32\n    T is CPA\n    T.(CPA).Next is not Copy\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("g1407", "nop2c", NotPayloads + "func probe<T>(t: ref/T) -> i32\n    T is NP\n    T.(NP).Next.(NP).Next is ObjectPayload\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("g1407", "nop1-pos", NotPayloads + NeedPayload + "func probe<T>(t: ref/T) -> i32\n    T is NP\n    let n = t.next()\n    return needOP(n)\n", "NoApplicableOverload_Kd: return needOP(n)")]
    [InlineData("guard", "nb1", BareNexts + NeedNotPayload + "func probe<T>(t: ref/T) -> i32\n    T is NB0\n    let n = t.next()\n    return needNotOP(n)\n", "UnprovenConstraint_Kd: return needNotOP(n)")]
    [InlineData("g1407", "nand2", NegatedConjuncts + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NA2\n    let v = t.deep()\n    return noMark(v)\n", "")]
    [InlineData("g1407", "pand2", PositiveConjuncts + NeedMarker + "func probe<T>(t: ref/T) -> i32\n    T is PA2\n    let v = t.deep()\n    return needMark(v)\n", "")]
    [InlineData("g1407", "nand2t", NegatedConjuncts + NoTag + "func probe<T>(t: ref/T) -> i32\n    T is NA2\n    let v = t.deep()\n    return noTag(v)\n", "")]
    [InlineData("g1407", "pand3n", NestedConjuncts + NeedOther + "func probe<T>(t: ref/T) -> i32\n    T is PA3\n    let v = t.deep()\n    return needOther(v)\n", "")]
    [InlineData("guard", "pand1", PositiveConjuncts + NeedMarker + "func probe<T>(t: ref/T) -> i32\n    T is PA2\n    let v = t.near()\n    return needMark(v)\n", "")]
    [InlineData("g1407", "nand2c", NegatedConjuncts + "func probe<T>(t: ref/T) -> i32\n    T is NA2\n    T.(NA2).Next.(NA2).V is Marker\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("g1407", "pand2c", PositiveConjuncts + "func probe<T>(t: ref/T) -> i32\n    T is PA2\n    T.(PA2).Next.(PA2).V is not Tag\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("g1407", "pand2-neg", PositiveConjuncts + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is PA2\n    let v = t.deep()\n    return noMark(v)\n", "NoApplicableOverload_Kd: return noMark(v)")]
    [InlineData("guard", "nor2", NegatedDisjuncts + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NOR2\n    let v = t.deep()\n    return noMark(v)\n", "UnprovenConstraint_Kd: return noMark(v)")]
    [InlineData("guard", "nnand2", NegatedConjunction + NoMark + "func probe<T>(t: ref/T) -> i32\n    T is NNA2\n    let v = t.deep()\n    return noMark(v)\n", "UnprovenConstraint_Kd: return noMark(v)")]
    // The review's twins (F's G1406-3 C1; fail-before: the review's base run on 3cbde9881). The link's own identity item is recorded in
    // the same intake: `Self.(KI).X is Self` with `Self.(KI).X is Marker` makes `T.(KI).Next` a Marker (f-idl1, 8.2.3 grounds), and a
    // written `T.(KI).Next is not Marker` is contradictory evidence (f-idl1c, 8.3.2); an identity atom inside a conjunction is recorded
    // per conjunct (f-idand2); a class mate's row read at the link supplies there as the link's own (h-nop1i, `U is T`; row (5)).
    [InlineData("g1407", "f-idl1", LinkIdentities + NeedMarker + "func probe<T>(t: ref/T) -> i32\n    T is KI\n    let n = t.next()\n    return needMark(n)\n", "")]
    [InlineData("g1407", "f-idl1c", LinkIdentities + "func probe<T>(t: ref/T) -> i32\n    T is KI\n    T.(KI).Next is not Marker\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("g1407", "f-idand2", ConjunctIdentities + NeedMarker + "func probe<T>(t: ref/T) -> i32\n    T is KC\n    let v = t.deep()\n    return needMark(v)\n", "")]
    [InlineData("g1407", "h-nop1i", NotPayloads + NeedNotPayload + "func probe<T, U>(t: ref/U) -> i32\n    U is T\n    T is NP\n    let n = t.next()\n    return needNotOP(n)\n", "")]

    // PLAN G1406 (U2; artifacts/units/g1406/plan.md section 3's form C, labelled from SPEC first): the identity judge reads a positive
    // identity clause at depth (SPEC 8.2.3: the grounds apply to every projection a query needs however deep; 8.3.2 Type identity).
    // `Self.(KP).V is string` makes V a string two and three links up and through `U is T` (rv-g-tpos2, tpos3, tpos2i), so the overload
    // requiring it is strictly best (rv-g-ntr2p, 10.1); a written negation of it is contradictory evidence (nts3c-rev, nts2ci-rev, class 1,
    // as nts2c-rev above), and a use requiring i32 is refuted (ti32-2, 10.1). rv-g-tpos1 (one link) and tw2 (an associate no clause
    // states: no evidence) are guards.
    [InlineData("g1406", "rv-g-tpos2", PositiveTexts + TextOnly + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    let v = t.deep()\n    return textOnly(v)\n", "")]
    [InlineData("g1406", "rv-g-ntr2p", "alias One\nalias Two\n" + PositiveTexts + PickText + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    let v = t.deep()\n    return pickt(v)\n", "")]
    [InlineData("g1406", "tpos3", PositiveTexts + TextOnly + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    let v = t.deep3()\n    return textOnly(v)\n", "")]
    [InlineData("g1406", "tpos2i", PositiveTexts + TextOnly + "func probe<T, U>(t: ref/U) -> i32\n    U is T\n    T is KP\n    let v = t.deep()\n    return textOnly(v)\n", "")]
    [InlineData("guard", "rv-g-tpos1", PositiveTexts + TextOnly + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    let v = t.near()\n    return textOnly(v)\n", "")]
    [InlineData("g1406", "nts3c-rev", PositiveTexts + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    T.(KP).Next.(KP).Next.(KP).V is not string\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]
    [InlineData("g1406", "nts2ci-rev", PositiveTexts + "func probe<T, U>(t: ref/T) -> i32\n    T is KP\n    U is T\n    U.(KP).Next.(KP).V is not string\n    return 0\n", "InvalidConstraint_Kd: func probe<T, U>(t: ref/T) -> i32")]
    [InlineData("g1406", "ti32-2", PositiveTexts + NeedI32 + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    let v = t.deep()\n    return needI32(v)\n", "NoApplicableOverload_Kd: return needI32(v)")]
    [InlineData("guard", "tw2", OtherAssociates + TextOnly + "func probe<T>(t: ref/T) -> i32\n    T is KP2\n    let w = t.deepw()\n    return textOnly(w)\n", "UnprovenConstraint_Kd: return textOnly(w)")]

    // e2-7 (R7-C2e2, the view's identity closure; design-p0.md R1.5, labelled from SPEC first). An identity the grounds supply at depth
    // conflicts with a written or a Contract's own clause (tconf2, tdec through decomposition, hc-use at HC's clause: SPEC 8.2.3,
    // 23.1.2); a let reads it (u2-let); the meaning does not depend on the order of checks (8.2.3), so each pair (ord, ordr through a
    // request, arg through a sibling link's Contract arguments, mk through a cycle's mate) is valid in either order; a premise's grounds
    // do not depend on the check asking (c4a, c4b); a refuted identity under a path equation rests on the limited closure, and the
    // mismatch resting on it is dependent (pqlet-i32, 8.3.3, 23.1.2). ordr-a, ordr-b, arg-a, mk-a, mk-b, c4a and c4b already hold on
    // the head (guards). hc-use's use keeps a counted independent NoApplicableOverload_Kd (Q13 class 4, G1406-50; 8.2.3 says "never
    // again at uses"): the candidate's result fit reads the premise error as its limit (IdentityPremiseErrorRead), but the selection
    // rejects on the fit's answer and its NoneApplicable record reads no limit (the PLAN open issue). ord-a, ord-b and arg-b are valid
    // and rejected before e2-7 and after it (Q13 class 3, G1406-8 Stop 4; G1406-60); R7-C2c3 accepts them (Q13 class 3, counted: arg-b
    // by K2's refinement row meeting J1's formed request, ord-a and ord-b by K4's walk of Dec(root) at a closure's root), so they are
    // guards. tdec is rejected at `func probe`, not at its
    // clause (Q13 class 4 against its label; G1406-60, G1406-61): its error group is formed by decomposing A's class, and the clause's
    // sides have no part in the group (PremiseErrorClause), so the record is the owner's; it stays Explicit until the unit of its PLAN
    // open issue (E27's row beside the class 3 row).
    [InlineData("e2-7", "tconf2", PositiveTexts + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    T.(KP).Next.(KP).V is i32\n    return 0\n", "InvalidConstraint_Kd: T.(KP).Next.(KP).V is i32")]
    [InlineData("e2-7", "tdec", "contract KS\n    associate V\n    Self.(KS).V is string\ncontract K\n    associate A\n    associate B\n    associate C is KS\n    Self.(K).A is Option<Self.(K).C.(KS).V>\n    Self.(K).B is Option<i32>\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    T.(K).A is T.(K).B\n    return 0\n", "InvalidConstraint_Kd: T.(K).A is T.(K).B", Explicit = true)]
    [InlineData("guard", "hc-use", "contract HC[9]\n    associate Next is HC\n    associate V\n    Self.(HC).V is string\n    Self.(HC).Next.(HC).V is i32\n    func deep(self: ref/Self) -> ref/Self.(HC).Next.(HC).V\nfunc probe<T>(t: ref/T) -> i32\n    T is HC\n    let s: ref/i32 = t.deep()\n    return 0\n", "InvalidConstraint_Kd: Self.(HC).Next.(HC).V is i32 | NoApplicableOverload_Kd: let s: ref/i32 = t.deep()")]
    [InlineData("e2-7", "u2-let", PositiveTexts + "func probe<T>(t: ref/T) -> i32\n    T is KP\n    let s: ref/string = t.deep()\n    return 0\n", "")]
    [InlineData("guard", "ord-a", IdentityOrders + "func probe<T>(t: ref/T) -> i32\n    T is K\n    let s: ref/string = t.v()\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ord-b", IdentityOrders + "func probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    let s: ref/string = t.v()\n    return 0\n", "")]
    [InlineData("guard", "ordr-a", RequestOrders + NeedMarker + "func probe<T>(t: ref/T) -> i32\n    T is K\n    T.(K).Y is Marker\n    let q: ref/T.(K).A.(KA).S = t.p()\n    return needMark(t.x())\n", "")]
    [InlineData("guard", "ordr-b", RequestOrders + NeedMarker + "func probe<T>(t: ref/T) -> i32\n    T is K\n    T.(K).Y is Marker\n    let m = needMark(t.x())\n    let q: ref/T.(K).A.(KA).S = t.p()\n    return m\n", "")]
    [InlineData("guard", "arg-a", SiblingArguments + "func probe<T>(t: ref/T, a: ref/T.(K).A) -> i32\n    T is K\n    let p: ref/T.(K).D.(Two<T.(K).A, T.(K).B>).P = a\n    let b: ref/T.(K).B = a\n    return 0\n", "")]
    [InlineData("guard", "arg-b", SiblingArguments + "func probe<T>(t: ref/T, a: ref/T.(K).A) -> i32\n    T is K\n    let b: ref/T.(K).B = a\n    let p: ref/T.(K).D.(Two<T.(K).A, T.(K).B>).P = a\n    return 0\n", "")]
    [InlineData("guard", "mk-a", CycleMates + "func probe<T>(a: ref/T.(Mk).Next.(Mk).Next.(Mk).Up, b: ref/T.(Mk).Next.(Mk).Up) -> i32\n    T is Mk\n    let x: ref/T.(Mk).Next = a\n    let y: ref/T = b\n    return 0\n", "")]
    // mk-b's bound (G1406-19; predicted on 5e before any run): each root closes once per publication within one budget,
    // PremiseClosureLimit rounds and re-rootings together that a re-rooting never resets, so the row stays accepted in about commit
    // 4's time (0.003 s); 5c restarted the rounds at each re-rooting (33 x 33 rounds) and did not finish in 10 minutes.
    [InlineData("guard", "mk-b", CycleMates + "func probe<T>(a: ref/T.(Mk).Next.(Mk).Next.(Mk).Up, b: ref/T.(Mk).Next.(Mk).Up) -> i32\n    T is Mk\n    let y: ref/T = b\n    let x: ref/T.(Mk).Next = a\n    return 0\n", "")]
    [InlineData("guard", "c4a", ChainedTakes + "func c4a<T>(n: ref/T.(KR).Next, x: ref/T.(KR).Next.(KR).A) -> i32\n    T is KR\n    return n.take(x)\n", "")]
    [InlineData("guard", "c4b", ChainedTakes + "func c4b<T>(n: ref/T.(KR).Next, x: ref/T.(KR).Next.(KR).A) -> i32\n    T is KR\n    let s: ref/string = x\n    return n.take(x)\n", "")]
    [InlineData("e2-7", "pqlet-i32", PathEquation + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let y: ref/i32 = x\n    return 0\n", "AnalysisLimit_Kd: let y: ref/i32 = x")]
    // G1406-60 N2 (G1406-55 S3's filing; SPEC 8.2.3, 8.3.3 Finality): a member of its key's closure rows (`T.Next^4.Up`, filed under
    // the key's closure where the key is asked first) asked before its key (s3-mk) or after it (s3-km) reads one identity: both accepted.
    [InlineData("guard", "s3-mk", PathEquation + "func f<T>(y: ref/T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up) -> i32\n    T is Pq\n    let k: ref/T.(Pq).Up = y\n    return 0\n", "")]
    [InlineData("guard", "s3-km", PathEquation + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let m: ref/T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up = x\n    return 0\n", "")]
    // R7-C2c3 (the landing plan's section 5; labelled from SPEC first in artifacts/units/r7-c2c3 p0, p4fix, beta and beta-rev). A pair's
    // meaning is a function of its declaration, never of spelling or the order of checks (SPEC 8.2.3; 8.3.3 Finality), so each row's
    // twin with two associates swapped (-sw) or its lets in the other order (-b) reads the same: arg's sibling links one and two holders
    // down (arg-t1, arg-t2) and its qualifier spelled with one argument (arg-sp, arg-rep-sw: 8.3.1, propositions by normalized Types);
    // ord's identity two constructors down (ord2), through an identity of two projections (ordp), three refinements deep (ord-deep)
    // and through a request (ordr2); SPEC 8.3.3's own Window (win-v, a valid declaration whose closure ends within the bound). The
    // invalid ones keep their records: an atom under `or` is no ground (ord-or, arg-or1), another declaration's premise supplies
    // nothing (ord-out), a fact that depends on its own judgment is no evidence (arg-circ), and a Type identical with a proper part of
    // itself is Refuted (win-i, 8.2.3 Decomposition). tdec-sw is rejected at `func probe`, as tdec is, with dev's record (no move: F's
    // C2C3-40 item 2; K5' left the landing, C2C3-42); the record's site is tdec's class 4 above.
    [InlineData("guard", "arg-b-sw", SwappedArguments + "func probe<T>(t: ref/T, a: ref/T.(K).A) -> i32\n    T is K\n    let b: ref/T.(K).B = a\n    let p: ref/T.(K).D.(Two<T.(K).A, T.(K).B>).P = a\n    return 0\n", "")]
    [InlineData("guard", "arg-a-sw", SwappedArguments + "func probe<T>(t: ref/T, a: ref/T.(K).A) -> i32\n    T is K\n    let p: ref/T.(K).D.(Two<T.(K).A, T.(K).B>).P = a\n    let b: ref/T.(K).B = a\n    return 0\n", "")]
    [InlineData("guard", "arg-t1", TreeArguments + "func probe<T>(t: ref/T, a: ref/T.(Tree).Child.(Tree).A) -> i32\n    T is Tree\n    let p: ref/T.(Tree).Child.(Tree).D.(Two<T.(Tree).Child.(Tree).A, T.(Tree).Child.(Tree).B>).P = a\n    let b: ref/T.(Tree).Child.(Tree).B = a\n    return 0\n", "")]
    [InlineData("guard", "arg-t1-sw", SwappedTreeArguments + "func probe<T>(t: ref/T, a: ref/T.(Tree).Child.(Tree).A) -> i32\n    T is Tree\n    let p: ref/T.(Tree).Child.(Tree).D.(Two<T.(Tree).Child.(Tree).A, T.(Tree).Child.(Tree).B>).P = a\n    let b: ref/T.(Tree).Child.(Tree).B = a\n    return 0\n", "")]
    [InlineData("guard", "arg-t1b", TreeArguments + "func probe<T>(t: ref/T, a: ref/T.(Tree).Child.(Tree).A) -> i32\n    T is Tree\n    let b: ref/T.(Tree).Child.(Tree).B = a\n    let p: ref/T.(Tree).Child.(Tree).D.(Two<T.(Tree).Child.(Tree).A, T.(Tree).Child.(Tree).B>).P = a\n    return 0\n", "")]
    [InlineData("guard", "arg-t1b-sw", SwappedTreeArguments + "func probe<T>(t: ref/T, a: ref/T.(Tree).Child.(Tree).A) -> i32\n    T is Tree\n    let b: ref/T.(Tree).Child.(Tree).B = a\n    let p: ref/T.(Tree).Child.(Tree).D.(Two<T.(Tree).Child.(Tree).A, T.(Tree).Child.(Tree).B>).P = a\n    return 0\n", "")]
    [InlineData("guard", "arg-t2", TreeArguments + "func probe<T>(t: ref/T, a: ref/T.(Tree).Child.(Tree).Child.(Tree).A) -> i32\n    T is Tree\n    let p: ref/T.(Tree).Child.(Tree).Child.(Tree).D.(Two<T.(Tree).Child.(Tree).Child.(Tree).A, T.(Tree).Child.(Tree).Child.(Tree).B>).P = a\n    let b: ref/T.(Tree).Child.(Tree).Child.(Tree).B = a\n    return 0\n", "")]
    [InlineData("guard", "arg-t2-sw", SwappedTreeArguments + "func probe<T>(t: ref/T, a: ref/T.(Tree).Child.(Tree).Child.(Tree).A) -> i32\n    T is Tree\n    let p: ref/T.(Tree).Child.(Tree).Child.(Tree).D.(Two<T.(Tree).Child.(Tree).Child.(Tree).A, T.(Tree).Child.(Tree).Child.(Tree).B>).P = a\n    let b: ref/T.(Tree).Child.(Tree).Child.(Tree).B = a\n    return 0\n", "")]
    [InlineData("guard", "arg-sp", SiblingArguments + "func probe<T>(t: ref/T, p: ref/T.(K).D.(Two<T.(K).A, T.(K).A>).P) -> i32\n    T is K\n    return 0\n", "")]
    [InlineData("guard", "arg-sp-sw", SwappedArguments + "func probe<T>(t: ref/T, p: ref/T.(K).D.(Two<T.(K).A, T.(K).A>).P) -> i32\n    T is K\n    return 0\n", "")]
    [InlineData("guard", "arg-rep-sw", "contract Two<E, F>\n    associate P\ncontract K\n    associate B\n    associate A\n    associate D\n    Self.(K).A is Self.(K).B\n    Self.(K).D is Two<Self.(K).A, Self.(K).A>\nfunc probe<T>(t: ref/T, p: ref/T.(K).D.(Two<T.(K).B, T.(K).B>).P) -> i32\n    T is K\n    return 0\n", "")]
    [InlineData("guard", "arg-circ", "contract Two<E, F>\n    associate P\n    Self.(Two<E, F>).P is E\n    Self.(Two<E, F>).P is F\ncontract K\n    associate A\n    associate B\n    associate D\n    Self.(K).D is Two<Self.(K).A, Self.(K).A>\nfunc probe<T>(t: ref/T, p: ref/T.(K).D.(Two<T.(K).B, T.(K).B>).P) -> i32\n    T is K\n    T.(K).D.(Two<T.(K).B, T.(K).B>).P is T.(K).A\n    return 0\n", "UnprovenConstraint_Kd: T.(K).D.(Two<T.(K).B, T.(K).B>).P is T.(K).A | UnprovenConstraint_Kd: func probe<T>(t: ref/T, p: ref/T.(K).D.(Two<T.(K).B, T.(K).B>).P) -> i32")]
    [InlineData("guard", "arg-or1", "contract Two<E, F>\n    associate P\ncontract K\n    associate A\n    associate B\n    associate D\n    Self.(K).D is Two<Self.(K).A, Self.(K).B>\nfunc probe<T>(t: ref/T, p: ref/T.(K).D.(Two<T.(K).A, T.(K).A>).P) -> i32\n    T is K\n    T.(K).D.(Two<T.(K).A, T.(K).B>).P is T.(K).A\n    T.(K).A is T.(K).B or i32\n    return 0\n", "UnprovenConstraint_Kd: func probe<T>(t: ref/T, p: ref/T.(K).D.(Two<T.(K).A, T.(K).A>).P) -> i32")]
    [InlineData("guard", "ord-a-sw", "contract KA\n    associate V\n    Self.(KA).V is string\ncontract K\n    associate A is KA\n    associate Y\n    associate X\n    Self.(K).X is Option<Self.(K).A.(KA).V>\n    Self.(K).Y is Option<string>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func v(self: ref/Self) -> ref/Self.(K).A.(KA).V\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let s: ref/string = t.v()\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ord-b-sw", "contract KA\n    associate V\n    Self.(KA).V is string\ncontract K\n    associate A is KA\n    associate Y\n    associate X\n    Self.(K).X is Option<Self.(K).A.(KA).V>\n    Self.(K).Y is Option<string>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func v(self: ref/Self) -> ref/Self.(K).A.(KA).V\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    let s: ref/string = t.v()\n    return 0\n", "")]
    [InlineData("guard", "ord2", "contract KA\n    associate V\n    Self.(KA).V is string\ncontract K\n    associate A is KA\n    associate X\n    associate Y\n    Self.(K).X is Option<Option<Self.(K).A.(KA).V>>\n    Self.(K).Y is Option<Option<string>>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func v(self: ref/Self) -> ref/Self.(K).A.(KA).V\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let s: ref/string = t.v()\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ord2-sw", "contract KA\n    associate V\n    Self.(KA).V is string\ncontract K\n    associate A is KA\n    associate Y\n    associate X\n    Self.(K).X is Option<Option<Self.(K).A.(KA).V>>\n    Self.(K).Y is Option<Option<string>>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func v(self: ref/Self) -> ref/Self.(K).A.(KA).V\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let s: ref/string = t.v()\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ordp", "contract KP\n    associate R\ncontract KC\n    associate P is KP\n    associate Q is KP\n    Self.(KC).P is Self.(KC).Q\ncontract K\n    associate C is KC\n    associate X\n    associate Y\n    Self.(K).X is Self.(K).C.(KC).P.(KP).R\n    Self.(K).Y is Self.(K).C.(KC).Q.(KP).R\n    func x(self: ref/Self) -> ref/Self.(K).X\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ordp-sw", "contract KP\n    associate R\ncontract KC\n    associate P is KP\n    associate Q is KP\n    Self.(KC).P is Self.(KC).Q\ncontract K\n    associate C is KC\n    associate Y\n    associate X\n    Self.(K).X is Self.(K).C.(KC).P.(KP).R\n    Self.(K).Y is Self.(K).C.(KC).Q.(KP).R\n    func x(self: ref/Self) -> ref/Self.(K).X\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ord-deep", "contract KA\n    associate V\n    Self.(KA).V is string\ncontract KB\n    associate A is KA\n    associate W\n    Self.(KB).W is Self.(KB).A.(KA).V\ncontract K\n    associate B is KB\n    associate X\n    associate Y\n    Self.(K).X is Option<Self.(K).B.(KB).W>\n    Self.(K).Y is Option<string>\n    func x(self: ref/Self) -> ref/Self.(K).X\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ord-deep-sw", "contract KA\n    associate V\n    Self.(KA).V is string\ncontract KB\n    associate A is KA\n    associate W\n    Self.(KB).W is Self.(KB).A.(KA).V\ncontract K\n    associate B is KB\n    associate Y\n    associate X\n    Self.(K).X is Option<Self.(K).B.(KB).W>\n    Self.(K).Y is Option<string>\n    func x(self: ref/Self) -> ref/Self.(K).X\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "")]
    [InlineData("guard", "ordr2", "contract KA\n    associate R\n    associate S\n    Self.(KA).R is Self.(KA).S\ncontract Marker\ncontract K\n    associate A is KA\n    associate X\n    associate Y\n    Self.(K).A.(KA).R is Option<Option<Self.(K).X>>\n    Self.(K).A.(KA).S is Option<Option<Self.(K).Y>>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func p(self: ref/Self) -> ref/Self.(K).A.(KA).R\nfunc needMark<V>(v: ref/V) -> i32\n    V is Marker\n    return 0\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    T.(K).Y is Marker\n    let q: ref/T.(K).A.(KA).S = t.p()\n    return needMark(t.x())\n", "")]
    [InlineData("guard", "ordr2-sw", "contract KA\n    associate R\n    associate S\n    Self.(KA).R is Self.(KA).S\ncontract Marker\ncontract K\n    associate A is KA\n    associate Y\n    associate X\n    Self.(K).A.(KA).R is Option<Option<Self.(K).X>>\n    Self.(K).A.(KA).S is Option<Option<Self.(K).Y>>\n    func x(self: ref/Self) -> ref/Self.(K).X\n    func p(self: ref/Self) -> ref/Self.(K).A.(KA).R\nfunc needMark<V>(v: ref/V) -> i32\n    V is Marker\n    return 0\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    T.(K).Y is Marker\n    let q: ref/T.(K).A.(KA).S = t.p()\n    return needMark(t.x())\n", "")]
    [InlineData("guard", "ord-or", "contract KA\n    associate V\n    Self.(KA).V is string or i32\ncontract K\n    associate A is KA\n    associate X\n    associate Y\n    Self.(K).X is Option<Self.(K).A.(KA).V>\n    Self.(K).Y is Option<string>\n    func x(self: ref/Self) -> ref/Self.(K).X\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "NoApplicableOverload_Kd: let y: ref/T.(K).Y = t.x()")]
    [InlineData("guard", "ord-out", "contract KA\n    associate V\ncontract K\n    associate A is KA\n    associate X\n    associate Y\n    Self.(K).X is Option<Self.(K).A.(KA).V>\n    Self.(K).Y is Option<string>\n    func x(self: ref/Self) -> ref/Self.(K).X\nfunc other<T>(t: ref/T) -> i32\n    T is K\n    T.(K).A.(KA).V is string\n    let y: ref/T.(K).Y = t.x()\n    return 0\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    let y: ref/T.(K).Y = t.x()\n    return 0\n", "NoApplicableOverload_Kd: let y: ref/T.(K).Y = t.x()")]
    [InlineData("guard", "win-v", "contract Window[9]\n    Self.(Window).Next.(Window).Head is Option<Self.(Window).Head>\n    associate Next is Window\n    associate Head\n    func nextHead(self: ref/Self) -> ref/Self.(Window).Next.(Window).Head\nfunc probe<T>(t: ref/T) -> i32\n    T is Window\n    let a: ref/Option<T.(Window).Head> = t.nextHead()\n    return 0\n", "")]
    [InlineData("guard", "win-i", "contract Window[9]\n    Self.(Window).Next.(Window).Head is Option<Self.(Window).Head>\n    associate Next is Window\n    associate Head\n    func next2Head(self: ref/Self) -> ref/Self.(Window).Next.(Window).Next.(Window).Head\nfunc probe<T>(t: ref/T) -> i32\n    T is Window\n    let a: ref/Option<T.(Window).Head> = t.next2Head()\n    return 0\n", "NoApplicableOverload_Kd: let a: ref/Option<T.(Window).Head> = t.next2Head()")]
    [InlineData("guard", "tdec-sw", "contract KS\n    associate V\n    Self.(KS).V is string\ncontract K\n    associate B\n    associate A\n    associate C is KS\n    Self.(K).A is Option<Self.(K).C.(KS).V>\n    Self.(K).B is Option<i32>\nfunc probe<T>(t: ref/T) -> i32\n    T is K\n    T.(K).A is T.(K).B\n    return 0\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) -> i32")]

    // SPEC 8.3.2 Contract refinement, 8.4.1, 8.4.3 (R7-C2c2 c2-5a; PLAN G402, G837, G849): `T is C<i32>` supplies C's own and
    // inherited Constraints with T for Self and i32 for C's parameter, at every projection a query needs: a clause naming the Contract's
    // parameter (x-args, MT), swapping two (x-swap), over an ancestor reference's projection (b-cargs, k-nonrec, contractargs, p05) or
    // over the parameter alone (x-carried). The invalid twins keep their records: an abstract projection's other Contract argument is
    // Unknown (8.3.2 Closed world). Programs rebuilt from the Middle's C-304 R2 and C-310 F3 texts (artifacts\units\r7-c25\labels.md).
    [InlineData("guard", "x-args0-v", MarkArgs + "func probe<T>(t: ref/T)\n    T is MT<i32>\n    needMark<T, i32>(t)\n", "")]
    [InlineData("guard", "x-args1-v", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child)\n    T is MT<i32>\n    needMark<T.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "x-args2-v", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MT<i32>\n    needMark<T.(Tree).Child.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "x-args3-v", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child.(Tree).Child)\n    T is MT<i32>\n    needMark<T.(Tree).Child.(Tree).Child.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "x-argsrow2-v", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MT<i32>\n    needMT<T.(Tree).Child.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "b-args-v", MarkArgs + MarkHolder + "        N.needMark<T.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "x-args1-n", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child)\n    T is MT<i32>\n    needMark<T.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-args2-n", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MT<i32>\n    needMark<T.(Tree).Child.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-args3-n", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child.(Tree).Child)\n    T is MT<i32>\n    needMark<T.(Tree).Child.(Tree).Child.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child.(Tree).Child.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-argsrow2-n", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MT<i32>\n    needMT<T.(Tree).Child.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMT<T.(Tree).Child.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-args1-nmt", MarkArgs + "func probe<T>(c: ref/T.(Tree).Child)\n    T is MT<i32>\n    needMT<T.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMT<T.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-args-noclause-n", "contract Tree[9]\n    associate Child is Tree\ncontract Mark<A>\ncontract MT<A>: Tree, Mark<A>\nfunc needMark<V, W>(v: ref/V)\n    V is Mark<W>\n    ()\nfunc probe<T>(c: ref/T.(Tree).Child)\n    T is MT<i32>\n    needMark<T.(Tree).Child, i32>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child, i32>(c)")]
    [InlineData("guard", "b-args-n", MarkArgs + MarkHolder + "        N.needMark<T.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: N.needMark<T.(Tree).Child, i64>(c)")]
    [InlineData("guard", "b-args-mixn", MarkArgs + MarkHolder + "        N.needMark<T.(Tree).Child, i32>(c)\n        N.needMark<T.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: N.needMark<T.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-swap0-v", MarkArgs + Swap + "func probe<T>(t: ref/T)\n    T is P2<i32, i64>\n    needMark<T, i32>(t)\n", "")]
    [InlineData("guard", "x-swap1-v", MarkArgs + Swap + "func probe<T>(c: ref/T.(Tree).Child)\n    T is P2<i32, i64>\n    needMark<T.(Tree).Child, i64>(c)\n", "")]
    [InlineData("guard", "x-swap2-v", MarkArgs + Swap + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is P2<i32, i64>\n    needMark<T.(Tree).Child.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "x-swap0-n", MarkArgs + Swap + "func probe<T>(t: ref/T)\n    T is P2<i32, i64>\n    needMark<T, i64>(t)\n", "UnprovenConstraint_Kd: needMark<T, i64>(t)")]
    [InlineData("guard", "x-swap1-n", MarkArgs + Swap + "func probe<T>(c: ref/T.(Tree).Child)\n    T is P2<i32, i64>\n    needMark<T.(Tree).Child, i32>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child, i32>(c)")]
    [InlineData("guard", "x-swap2-n", MarkArgs + Swap + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is P2<i32, i64>\n    needMark<T.(Tree).Child.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-fixed1-i32", MarkArgs + Fixed + "func probe<T>(c: ref/T.(Tree).Child)\n    T is MF<i32>\n    needMark<T.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "x-fixed2-i32", MarkArgs + Fixed + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MF<i32>\n    needMark<T.(Tree).Child.(Tree).Child, i32>(c)\n", "")]
    [InlineData("guard", "x-fixed1-i64", MarkArgs + Fixed + "func probe<T>(c: ref/T.(Tree).Child)\n    T is MF<i32>\n    needMark<T.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-fixed2-i64", MarkArgs + Fixed + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MF<i32>\n    needMark<T.(Tree).Child.(Tree).Child, i64>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child.(Tree).Child, i64>(c)")]
    [InlineData("guard", "x-argsplain2-v", "contract Tree[9]\n    associate Child is Tree\ncontract Plain\ncontract MP[9]<A>: Tree, Plain\n    Self.(Tree).Child is MP<A>\nfunc needPlain<V>(v: ref/V)\n    V is Plain\n    ()\nfunc probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MP<i32>\n    needPlain<T.(Tree).Child.(Tree).Child>(c)\n", "")]
    [InlineData("guard", "b-cargs-v", KArgs + "contract CK<A>: K<A>\n    Self.(K<A>).X is Copy\n", "")]
    [InlineData("guard", "b-cargs2-v", KArgs + "contract CK<A>: K<A>\n    Self.(K<A>).X is Copy\n" + KTwice + "        T is CK<i32>\n        return (x, x)\n", "")]
    [InlineData("guard", "k-nonrec", KArgs + "contract CK<A>: K<A>\n    Self.(K<A>).X is PrimitiveInteger\n" + KTwice + "        T is CK<i32>\n        return (x, x)\n", "")]
    [InlineData("guard", "k-nonrec-marker", "contract Marker\n" + KArgs + "contract CK<A>: K<A>\n    Self.(K<A>).X is Marker\nfunc needMarker<V>(v: ref/V)\n    V is Marker\n    ()\nfunc probe<T>(x: ref/T.(K<i32>).X)\n    T is CK<i32>\n    needMarker<T.(K<i32>).X>(x)\n", "")]
    [InlineData("guard", "contractargs-i32", "contract K[9]<A>\n    associate X\n    associate Child is K<A>\ncontract CK[9]<A>: K<A>\n    Self.(K<A>).Child is CK<A>\n    Self.(K<A>).X is PrimitiveInteger\ngroup H\n    public func twice<T>(x: T.(K<i32>).Child.(K<i32>).X) -> (T.(K<i32>).Child.(K<i32>).X, T.(K<i32>).Child.(K<i32>).X)\n        T is CK<i32>\n        return (x, x)\n", "")]
    [InlineData("guard", "contractargs-single", "contract K[9]<A>\n    associate X\n    associate Child is K<A>\ncontract CK[9]<A>: K<A>\n    Self.(K<A>).Child is CK<A>\n    Self.(K<A>).X is PrimitiveInteger\nfunc probe<T>(t: ref/T)\n    T is CK<i32>\n    ()\n", "")]
    [InlineData("guard", "b-cargs-n1", KArgs + "contract CK<A>: K<A>\n" + KTwice + "        T is CK<i32>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    [InlineData("guard", "b-cargs-n2", "contract Marker\n" + KArgs + "contract CK<A>: K<A>\n    Self.(K<A>).X is Marker\n" + KTwice + "        T is CK<i32>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    [InlineData("guard", "b-cargs-n3", KArgs + "contract CK<A>: K<A>\n    Self.(K<A>).X is Copy\n" + KTwice + "        T is K<i32>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    // SPEC 6.1.4 (R7-C2c2 c2-5a): forming `CK<S>` judges CK's reference input condition `A is E` and never its implementation
    // requirement `Self.(K<A>).X is Copy`; the twins' input condition fails at the clause. cc-n1's supplied `i32 is E` is refuted: 8.3.2's
    // Error at the premise, which the function's record relates (an-n1 likewise).
    [InlineData("guard", "cc-v1", "contract E\nstruct S\n    Self is E\n    public var n: i32 = 0\n" + KArgs + "contract CK<A>: K<A>\n    A is E\n    Self.(K<A>).X is Copy\nfunc probe<T>(t: ref/T)\n    T is CK<S>\n    ()\n", "")]
    [InlineData("guard", "cc-n1", "contract E\n" + KArgs + "contract CK<A>: K<A>\n    A is E\n    Self.(K<A>).X is Copy\nfunc probe<T>(t: ref/T)\n    T is CK<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is CK<i32>")]
    [InlineData("guard", "cc-n2", "contract E\ncontract D<U>\n    U is E\nfunc probe<T>(t: ref/T)\n    T is D<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is D<i32>")]
    // SPEC 6.1.4, 8.2.3 (PLAN G1260's e1t and e1): A's clauses all name its Self, so forming `A<U, i32>` judges none of them; the identity
    // they derive between P and Q is a supplied ground, here U is Option<i32>. In e1 that supply makes U identical with Option<U>: one
    // premise error at its clause and no second record at `A<U, U>`.
    [InlineData("guard", "e1t", "contract A<P, Q>\n    associate X\n    associate Y\n    Self.X is P\n    Self.Y is Option<Q>\n    Self.X is Self.Y\nfunc f<T, U>(value: T) -> i32\n    T is A<U, i32>\n    return 0\n", "")]
    [InlineData("guard", "e1", "contract A<P, Q>\n    associate X\n    associate Y\n    Self.X is P\n    Self.Y is Option<Q>\n    Self.X is Self.Y\nfunc f<T, U>(value: T) -> i32\n    T is A<U, U>\n    return 0\n", "InvalidConstraint_Kd: T is A<U, U>")]
    [InlineData("guard", "p05", "contract CT[9]<A>: GTree<A>, Copy\n    Self.(GTree<A>).Child is CT<A>\n" + GTwice + "        T is CT<i32>\n        return (x, x)\n", "")]
    [InlineData("guard", "p05-n1", "contract CT[9]<A>: GTree<A>\n    Self.(GTree<A>).Child is CT<A>\n" + GTwice + "        T is CT<i32>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    [InlineData("guard", "p05-n2", "contract CT[9]<A>: GTree<A>, Copy\n    Self.(GTree<A>).Child is CT<A>\n" + GTwice + "        T is GTree<i32>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    [InlineData("guard", "p05-n3", "contract CT<A>: GTree<A>, Copy\n    Self.(GTree<A>).Child is GTree<A>\n" + GTwice + "        T is CT<i32>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    [InlineData("guard", "x-carried-v", NeedE + "contract D<U>\n    U is E\nfunc probe<T, A>(t: ref/T, a: ref/A)\n    T is D<A>\n    needE<A>(a)\n", "")]
    [InlineData("guard", "x-carried-n1", NeedE + "contract D<U>\nfunc probe<T, A>(t: ref/T, a: ref/A)\n    T is D<A>\n    needE<A>(a)\n", "UnprovenConstraint_Kd: needE<A>(a)")]
    [InlineData("guard", "x-carried-n2", NeedE + "contract D<U>\n    U is E\nfunc probe<T, A>(t: ref/T, a: ref/A)\n    T is D<A>\n    needE<T>(t)\n", "UnprovenConstraint_Kd: needE<T>(t)")]
    [InlineData("guard", "x-carried-n3", NeedE + "contract D<U>\n    U is E\nfunc probe<T, A, B>(t: ref/T, a: ref/A, b: ref/B)\n    T is D<B>\n    needE<A>(a)\n", "UnprovenConstraint_Kd: needE<A>(a)")]
    // c2-5a's design review twins (artifacts\units\r7-c25\rv\twins.txt, labelled from SPEC; F's rulings CC-6, CC-10). The own reference
    // is instantiated wherever C's clauses are read through `C<X>`: a generic struct's conformance (gs), a requirement's premise (rq)
    // and call (rc), two parameters (m2), the formation's query (rf-n1: 8.3.2's Error for the supplied, refuted `i32 is R<i32>`).
    // Formation judges each condition by its role (6.1.4; 8.3.1's requirement precedence splits `and`, while `or` and `not` are one
    // condition): Self in a Contract argument (sa), a projection's (pa), a Tuple or Function Type (tf), a disjunction (or), a conjunction's
    // Self part only (an; an-n1 keeps its input condition's record). A premise's own supply proves its formation's input condition (rf-v1,
    // rf-n2, rf-n3, tf-n1: F's F-1 (a), x-carried-v's reading); a premise whose supply is refuted on a concrete Type is contradictory
    // evidence at the function (sa-v1, or-v1, an-v1: F-2 (a)); er-n1 loses only the record resting on its unresolved clause.
    [InlineData("guard", "gs-n1", MarkTree + "struct S<T>\n    T is MT[8]<i64>\n    Self is MT<i32>\n    associate Tree.Child is T\n    public var tag: i32 = 0\n", "*: Self is MT_9<i32> | ...")]
    [InlineData("guard", "gs-n2", MarkTree + "struct S<T>\n    T is Tree[8]\n    Self is MT<i32>\n    associate Tree.Child is T\n    public var tag: i32 = 0\n", "*: Self is MT_9<i32> | ...")]
    [InlineData("guard", "gs-n3", MarkTree + "contract MT3<B>: MT<B>\nstruct S<T>\n    T is MT[8]<i64>\n    Self is MT3<i32>\n    associate Tree.Child is T\n    public var tag: i32 = 0\n", "*: Self is MT3<i32> | ...")]
    [InlineData("guard", "rq-v1", MarkTree + Put + PutS + "        U is MT[8]<i32>\n        return 0\n", "")]
    [InlineData("guard", "rq-n1", MarkTree + Put + PutS + "        U is MT[8]<i64>\n        return 0\n", "*: Self is MT_9<i32> | ...")]
    [InlineData("guard", "rq-n2", MarkTree + Put + PutS + "        U is Mark<i64>\n        return 0\n", "*: Self is MT_9<i32> | ...")]
    [InlineData("guard", "rc-n1", MarkTree + Put + "func probe<T, U>(t: ref/T, u: ref/U) -> i32\n    T is MT<i32>\n    U is MT[8]<i64>\n    return t.put(u)\n", "UnprovenConstraint_Kd: return t.put(u)")]
    [InlineData("guard", "m2-v1", MarkArgs + Second + "func probe<T>(c: ref/T.(Tree).Child)\n    T is MT2<i32, i64>\n    needMark<T.(Tree).Child, i64>(c)\n", "")]
    [InlineData("guard", "m2-v2", MarkArgs + Second + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MT2<i32, i64>\n    needMark<T.(Tree).Child.(Tree).Child, i64>(c)\n", "")]
    [InlineData("guard", "m2-n1", MarkArgs + Second + "func probe<T>(c: ref/T.(Tree).Child)\n    T is MT2<i32, i64>\n    needMark<T.(Tree).Child, i32>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child, i32>(c)")]
    [InlineData("guard", "m2-n2", MarkArgs + Second + "func probe<T>(c: ref/T.(Tree).Child.(Tree).Child)\n    T is MT2<i32, i64>\n    needMark<T.(Tree).Child.(Tree).Child, i32>(c)\n", "UnprovenConstraint_Kd: needMark<T.(Tree).Child.(Tree).Child, i32>(c)")]
    [InlineData("guard", "rf-n1", "contract R[9]<A>\n    A is R<A>\nfunc probe<T>(t: ref/T)\n    T is R<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is R_9<i32>")]
    [InlineData("guard", "rf-v1", "contract R[9]<A>\n    A is R<A>\nfunc probe<T, U>(t: ref/T)\n    U is R<U>\n    T is R<U>\n    ()\n", "")]
    [InlineData("guard", "rf-n2", "contract R[9]<A>\n    A is R<A>\nfunc probe<T, U>(t: ref/T)\n    T is R<U>\n    ()\n", "")]
    [InlineData("guard", "rf-n3", "contract R2[9]<A, B>\n    B is R2<A, B>\nfunc probe<T, Y>(t: ref/T)\n    Y is R2<i64, Y>\n    T is R2<i32, Y>\n    ()\n", "")]
    [InlineData("guard", "sa-v1", SelfArg + "struct S\n    public var tag: i32 = 0\nfunc probe<T>(t: ref/T)\n    T is C<S>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T)")]
    [InlineData("guard", "sa-v2", SelfArg + "struct S\n    Self is D<W>\n    public var tag: i32 = 0\nstruct W\n    Self is C<S>\n    public var tag: i32 = 0\n", "")]
    [InlineData("guard", "sa-n1", SelfArg + "struct S\n    public var tag: i32 = 0\nstruct W\n    Self is C<S>\n    public var tag: i32 = 0\n", "UnsatisfiedConstraint_Kd: Self is C<S>")]
    [InlineData("guard", "pa-v1", KArgs + "contract C<A>\n    A is K<Self>\n    A.(K<Self>).X is Copy\ngroup H\n    public func twice<T, S>(x: S.(K<T>).X) -> (S.(K<T>).X, S.(K<T>).X)\n        T is C<S>\n        S is K<T>\n        return (x, x)\n", "")]
    [InlineData("guard", "pa-n1", KArgs + "contract C<A>\n    A is K<Self>\ngroup H\n    public func twice<T, S>(x: S.(K<T>).X) -> (S.(K<T>).X, S.(K<T>).X)\n        T is C<S>\n        S is K<T>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    [InlineData("guard", "pa-n2", KArgs + "contract C<A>\n    A is K<Self>\n    A.(K<Self>).X is Copy\ngroup H\n    public func twice<T, S>(x: S.(K<i32>).X) -> (S.(K<i32>).X, S.(K<i32>).X)\n        T is C<S>\n        S is K<i32>\n        return (x, x)\n", "TransferRequired_Kd: return (x, x)")]
    [InlineData("guard", "tf-v1", "contract Holder<P>\ncontract C<A>\n    A is Holder<(Self, i32)>\nfunc probe<T, S>(t: ref/T)\n    T is C<S>\n    ()\n", "")]
    [InlineData("guard", "tf-v2", "contract Holder<P>\ncontract C<A>\n    A is Holder<(Self) -> i32>\nfunc probe<T, S>(t: ref/T)\n    T is C<S>\n    ()\n", "")]
    [InlineData("guard", "tf-n1", "contract Holder<P>\ncontract C<A>\n    A is Holder<(A, i32)>\nfunc probe<T, S>(t: ref/T)\n    T is C<S>\n    ()\n", "")]
    [InlineData("guard", "or-v1", Either + "func probe<T>(t: ref/T)\n    T is C<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T)")]
    [InlineData("guard", "or-v2", Either + "func probe<T, S>(t: ref/T)\n    T is C<S>\n    ()\n", "")]
    [InlineData("guard", "an-v1", Both + "struct S\n    Self is E\n    public var tag: i32 = 0\nfunc probe<T>(t: ref/T)\n    T is C<S>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T)")]
    [InlineData("guard", "an-v2", Both + "func probe<T, S>(t: ref/T)\n    S is E\n    T is C<S>\n    ()\n", "")]
    [InlineData("guard", "an-n1", Both + "func probe<T>(t: ref/T)\n    T is C<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is C<i32>")]
    [InlineData("guard", "sc-n1", "contract D<U>\ncontract C\n    i32 is D<i64>\nfunc probe<T>(t: ref/T)\n    T is C\n    ()\n", "*: i32 is D<i64> | ...")]
    [InlineData("guard", "er-n1", KArgs + "contract C<A>: K<A>\n    Self.(K<A>).X is Missing\nfunc probe<T>(t: ref/T)\n    T is C<i32>\n    ()\n", "UnresolvedBinding_Kd: Self.(K<A>).X is Missing")]
    // B3: a Contract argument written as a completed projection is interpreted at the proof's intake, so the premise and its supply
    // meet the instantiated own reference; dev's collapsed reference read any `R<X>` and hid the gap.
    [InlineData("guard", "sr-alias-v", "contract R[9]<A>\n    A is R<A>\ncontract HasItem\n    associate Item\nstruct Src<V>\n    Self is HasItem\n    associate HasItem.Item is V\n    public var tag: i32 = 0\nfunc probe<T, U>(t: ref/T)\n    T is R<Src<U>.(HasItem).Item>\n    ()\n", "")]
    [InlineData("guard", "rc2-alias-v", MarkTree + Put + SrcItem + "func probe<T, U>(t: ref/T, u: ref/U) -> i32\n    T is MT<i32>\n    U is MT[8]<Src.(HasItem).Item>\n    return t.put(u)\n", "")]
    [InlineData("guard", "sr-alias-n", "contract R[9]<A>\n    A is R<A>\n" + SrcItem + "func probe<T>(t: ref/T)\n    T is R<Src.(HasItem).Item>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is R_9<Src.(HasItem).Item>")]
    [InlineData("guard", "gs2-alias-v", MarkTree + SrcItem + "struct S<T>\n    T is MT[8]<Src.(HasItem).Item>\n    Self is MT<i32>\n    associate Tree.Child is T\n    public var tag: i32 = 0\n", "")]
    [InlineData("guard", "gs2-alias-n", MarkTree + "contract HasItem\n    associate Item\nstruct Src\n    Self is HasItem\n    associate HasItem.Item is i64\n    public var tag: i32 = 0\nstruct S<T>\n    T is MT[8]<Src.(HasItem).Item>\n    Self is MT<i32>\n    associate Tree.Child is T\n    public var tag: i32 = 0\n", "*: Self is MT_9<i32> | ...")]
    // G1418 (SPEC 6.1.4, 8.3.1-8.3.3): a clause condition's role reads its inputs, a Contract argument's included. `Q is F<U>` in D or H
    // is an input condition: judged where `D<X>` or `H<X>` is formed, supplied by a premise `T is D<U>` and a premise of D's or H's own
    // definition, never a closed declaration obligation (V where it is Proven or supplied, I at the formation that refutes it or leaves
    // it Unknown). `or` and `not` are one condition; 8.3.1's `and` split gives each conjunct its role, so a closed conjunct stays the
    // declaration's obligation, never its own premise (mx-st-u). A closed obligation is judged at its declaration, and a use rests on
    // it (cp-n). A Contract whose own premise names it at a closed subject is recursive, an error at its declaration (ex-i, bl-cyc). A
    // declaration's premise refuted for every binding (sc-v2, st-x, both-v) waits on PLAN G1671.
    [InlineData("G1418", "cl-v1", QIsFs + "contract D<U>\n    Q is F<U>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "")]
    [InlineData("G1418", "cl-n1", QIsFs + "contract D<U>\n    Q is F<U>\nfunc probe<T>(t: ref/T)\n    T is D<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is D<i32>")]
    [InlineData("G1418", "or-v", QIsFs + "contract D<U>\n    Q is F<U> or F<i64>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "")]
    [InlineData("G1418", "or-n", QIsFs + "contract D<U>\n    Q is F<U> or F<i64>\nfunc probe<T>(t: ref/T)\n    T is D<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is D<i32>")]
    [InlineData("G1418", "not-v", QIsFs + "contract D<U>\n    Q is not F<U>\nfunc probe<T>(t: ref/T)\n    T is D<i32>\n    ()\n", "")]
    [InlineData("G1418", "not-n", QIsFs + "contract D<U>\n    Q is not F<U>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is D<S>")]
    [InlineData("G1418", "nest-v", "contract F<W>\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F<Option<S>>\n    public var tag: i32 = 0\ncontract D<U>\n    Q is F<Option<U>>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "")]
    [InlineData("G1418", "nest-n", "contract F<W>\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F<Option<S>>\n    public var tag: i32 = 0\ncontract D<U>\n    Q is F<Option<U>>\nfunc probe<T>(t: ref/T)\n    T is D<i32>\n    ()\n", "InvalidConstraint_Kd: func probe<T>(t: ref/T) <- T is D<i32>")]
    [InlineData("G1418", "mx-v", QIsFs + "contract D<U>\n    Q is F<U> and F<S>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "")]
    [InlineData("G1418", "mx-n", QIsFs + "contract D<U>\n    Q is F<U> and F<i64>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "UnsatisfiedConstraint_Kd: Q is F<U> and F<i64>")]
    [InlineData("G1418", "mx-st-n", QIsFs + "struct H<U>\n    Q is F<U> and F<i64>\n    public var tag: i32 = 0\n", "UnsatisfiedConstraint_Kd: Q is F<U> and F<i64>")]
    [InlineData("G1418", "mx-st-u", "contract F<W>\ncontract E\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F<S>\n    Self is E\n    Q is E\n    public var tag: i32 = 0\nstruct H<U>\n    Q is F<U> and E\n    public var tag: i32 = 0\n", "UnprovenConstraint_Kd: Self is E | UnprovenConstraint_Kd: Self is F<S>")]
    [InlineData("G1418", "st-v", QIsFs + "struct H<U>\n    Q is F<U>\n    public var tag: i32 = 0\nfunc probe(h: ref/H<S>)\n    ()\n", "")]
    [InlineData("G1418", "st-n", QIsFs + "struct H<U>\n    Q is F<U>\n    public var tag: i32 = 0\nfunc probe(h: ref/H<i32>)\n    ()\n", "UnsatisfiedConstraint_Kd: func probe(h: ref/H<i32>)")]
    [InlineData("G1418", "sp-v", QIsFs + "contract D<U>\n    Q is F<U>\nstruct H<U>\n    Q is F<U>\n    public var tag: i32 = 0\nfunc probe<T, U>(t: ref/T, h: ref/H<U>)\n    T is D<U>\n    ()\n", "")]
    [InlineData("G1418", "sp-n", QIsFs + "contract D<U>\n    Q is F<U>\nstruct H<U>\n    Q is F<U>\n    public var tag: i32 = 0\nfunc probe<T, U>(t: ref/T, h: ref/H<U>)\n    ()\n", "UnprovenConstraint_Kd: func probe<T, U>(t: ref/T, h: ref/H<U>)")]
    [InlineData("G1418", "sp-a", "contract E\ncontract D<A>\n    A is E\nstruct H<V>\n    V is E\n    public var tag: i32 = 0\nfunc probe<T, A>(t: ref/T, h: ref/H<A>)\n    T is D<A>\n    ()\n", "")]
    [InlineData("G1418", "as-v", QIsFs + "contract D<U>\n    associate X is F<U>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "")]
    [InlineData("G1418", "cl-body", QIsFs + "struct H<V>\n    Q is F<V>\n    public var tag: i32 = 0\ncontract D<U>\n    Q is F<U>\n    func get(self: ref/Self) -> H<U>\n", "")]
    [InlineData("G1418", "cl-body-n", QIsFs + "struct H<V>\n    Q is F<V>\n    public var tag: i32 = 0\ncontract D<U>\n    func get(self: ref/Self) -> H<U>\n", "UnprovenConstraint_Kd: func get(self: ref/Self) -> H<U>")]
    [InlineData("G1418", "cp-v", QIsFs + "contract K\n    associate X\nstruct Q2\n    Self is K\n    associate K.X is i32\n    public var tag: i32 = 0\ncontract D<U>\n    Q2.(K).X is Copy\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "")]
    [InlineData("G1418", "cp-n", QIsFs + "contract K\n    associate X\nstruct Q2\n    Self is K\n    associate K.X is i32\n    public var tag: i32 = 0\ncontract E\ncontract D<U>\n    Q2.(K).X is E\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "UnsatisfiedConstraint_Kd: Q2.(K).X is E")]
    [InlineData("G1418", "vo-v", QIsFs + "open struct Base<T, U>\n    public virtual func f(self: objref/Self) -> i32\n        T is F<U>\n        return 0\nstruct Derived<V>: Base<Q, V>\n    override func f(self: objref/Self) -> i32\n        return 0\n", "")]
    [InlineData("G1418", "km-h", "contract F<W>\n    associate Item\n    Self.(F<W>).Item is W\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F<S>\n    associate F<S>.Item is S\n    public var tag: i32 = 0\ncontract D<U>\n    Q is F<U>\nstruct H<U>\n    Q is F<U>\n    public var tag: i32 = 0\n    func get<T>(self: ref/Self, t: ref/T) -> i32\n        T is D<U>\n        return 0\n", "")]
    [InlineData("G1418", "both-u", "contract F<W>\ncontract F2<A, B>\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F2<S, S>\n    public var tag: i32 = 0\ncontract D<U>\n    Q is F2<Self, U>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "")]
    [InlineData("G1418", "both-u-i", "contract F<W>\ncontract F2<A, B>\nstruct S\n    public var tag: i32 = 0\nstruct Q\n    Self is F2<S, S>\n    public var tag: i32 = 0\ncontract D<U>\n    Q is F2<Self, U>\nstruct W\n    Self is D<S>\n    public var tag: i32 = 0\n", "UnsatisfiedConstraint_Kd: Self is D<S>")]
    [InlineData("G1418", "both-n", QIsFs + "contract F2<A, B>\ncontract D<U>\n    Q is F2<Self, U>\nstruct W\n    Self is D<S>\n    public var tag: i32 = 0\n", "InvalidConstraint_Kd: contract D<U> <- Q is F2<Self, U>")]
    [InlineData("G1671", "sc-v2", "contract D<U>\ncontract C\n    i32 is D<Self>\n", "", Explicit = true)]
    [InlineData("G1418", "ex-i", QIsFs + "contract D<U>\n    Q is D<Option<U>>\n", "CyclicBinding_Kd: contract D<U>")]
    [InlineData("G1418", "bl-cyc", "contract K\n    associate A\nstruct S\n    Self is K\n    associate K.A is S\ncontract D<U>\n    U is K\n    Q is D<U.(K).A>\nstruct Q\n    Self is D<S>\n", "CyclicBinding_Kd: contract D<U>")]
    [InlineData("G1671", "st-x", QIsFs + "contract D<U>\nstruct H<U>\n    Q is D<Option<U>>\n    public var tag: i32 = 0\n", "", Explicit = true)]
    [InlineData("G1671", "both-v", QIsFs + "contract F2<A, B>\ncontract D<U>\n    Q is F2<Self, U>\nfunc probe<T>(t: ref/T)\n    T is D<S>\n    ()\n", "", Explicit = true)]

    // G1418 r7 (SPEC 23.1.2, 8.7): a Contract's failed clause keeps dev's records where its Error premise is read, at the Contract, its
    // conformer and its use (failc-n, r7-cn, r7-cu). Through refinements one interned Error is the condition of each parent's failed
    // clause, and L's environment names the first parent written as its clause: L's record rests on A's syntax record in `L : A, B` and
    // stays in `L : B, A`, a dependent record either way (PLAN G1675: a per-supplier origin column).
    [InlineData("guard", "failc-n", "contract C\n    Self is Missing\nstruct S\n    Self is C\n", "InvalidConstraint_Kd: Self is Missing | UnresolvedBinding_Kd: Self is Missing")]
    [InlineData("guard", "r7-cn", "contract L<E>\n    associate View is Missing\nstruct S\n    Self is L<i32>\n", "AssociatedTypeInferenceFailed_Kd: Self is L<i32> | UnresolvedBinding_Kd: associate View is Missing")]
    [InlineData("guard", "r7-cu", "contract L<E>\n    associate View is Missing\nfunc use<T>(v: T) -> i32\n    T is L<i32>\n    return 0\n", "UnresolvedBinding_Kd: associate View is Missing")]
    [InlineData("G1418", "rc-two-anc", "contract L : A, B\n" + TwoParents, "AssociatedTypeInferenceFailed_Kd: Self is L | ExpectedSyntax_Kd: associate View{origin a, _} is ref{a}/i32 | UnresolvedBinding_Kd: associate Item is Missing")]
    [InlineData("G1418", "rc-two-anc-swap", "contract L : B, A\n" + TwoParents, "AssociatedTypeInferenceFailed_Kd: Self is L | ExpectedSyntax_Kd: associate View{origin a, _} is ref{a}/i32 | UnresolvedBinding_Kd: associate Item is Missing")]

    // G1418's publication (SPEC 6.1.4, 8.2.3, 8.5.2, 8.6.1): a struct's, enum's or Contract's input condition `D is Sel<U>` is a premise
    // of its definition. Its subject D names no input and its Contract reference names one (U, or the Origin a), so `D.(Sel<U>).Item`
    // names none of D's declared conformances (closed references; Contract arguments never decompose): a complete abstract Type whose
    // evidence is the premise, published at a Field, a case, a method's header, a specification and an inferred binding. A projection
    // whose binding inference determines stays pending until it does (gp-st), a Type identity in scope still names D's declared binding
    // (id-edge), a function's closed subject stays invalid (7.5, pend-fn), and without the premise no evidence exists (8.5.2, np-i).
    [InlineData("G1418", "s2f-v", "contract Sel<T>\n    associate Item{origin step}\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item{origin step} is uniq{step}/i32\n    associate Sel<i64>.Item{_} is i32\nstruct User<U> {origin a}\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item{a}>\nfunc hold(x: User<i64>{static}) => ()\n", "")]
    [InlineData("G1418", "pend-st", SelD + "struct User<U>\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item>\n", "")]
    [InlineData("G1418", "enum-v", SelD + "enum E<U>\n    D is Sel<U>\n    Some(D.(Sel<U>).Item)\n    None\nfunc hold(x: E<i32>) => ()\n", "")]
    [InlineData("G1418", "ct-v", SelD + "contract K<U>\n    D is Sel<U>\n    func get(self: ref/Self) -> D.(Sel<U>).Item\n", "")]
    [InlineData("G1418", "hdr-v", SelD + "struct User<U>\n    D is Sel<U>\n    public var tag: i32 = 0\n    public func take(self: ref/Self, x: D.(Sel<U>).Item) => ()\n    public func none(self: ref/Self) -> Option<D.(Sel<U>).Item> => .None\nfunc use(u: ref/User<i32>) => u.take(1)\n", "")]
    [InlineData("G1418", "spec-v", SelD + "contract Src\n    associate Element\nstruct G<U>\n    D is Sel<U>\n    Self is Src\n    associate Src.Element is D.(Sel<U>).Item\nfunc hold(x: G<i32>) => ()\n", "")]
    [InlineData("G1418", "inf-v", SelD + "contract Src\n    associate Element\n    func read(self: ref/Self) -> Option<Element>\nstruct User<U>\n    D is Sel<U>\n    Self is Src\n    public var tag: i32 = 0\n    public func read(self: ref/Self) -> Option<D.(Sel<U>).Item> => .None\nfunc hold(x: ref/User<i32>) => ()\n", "")]
    [InlineData("G1418", "gp-st", "contract Src\n    associate Element\n    func read(self: ref/Self) -> Element\nstruct B\n    Self is Src\n    associate Src.Element is i32 or i64\n    public func read(self: ref/Self) -> i64 => 0\nstruct H\n    let p: Option<B.(Src).Element>\nfunc hold(x: H) => ()\n", "")]
    [InlineData("G1418", "id-edge", "contract Sel<T>\n    associate Item\n    func first(self: ref/Self) -> Item\nstruct D\n    Self is Sel<i32>\n    public func first(self: ref/Self) -> i64 => 0\nfunc f<U>(y: D.(Sel<U>).Item) -> i64\n    U is i32\n    return y\n", "")]
    [InlineData("G1418", "pend-fn", SelD + "func f<U>(x: Option<D.(Sel<U>).Item>)\n    D is Sel<U>\n    ()\n", "InvalidConstraint_Kd: D is Sel<U> | UnprovenConstraint_Kd: func f<U>(x: Option<D.(Sel<U>).Item>)")]
    [InlineData("G1418", "np-i", SelD + "struct User<U>\n    let p: Option<D.(Sel<U>).Item>\n", "UnprovenConstraint_Kd: let p: Option<D.(Sel<U>).Item>")]

    // G1418's selection (SPEC 6.1.4, 8.2.3): a projection whose subject or Contract reference names an input, an Origin included, waits
    // for its substitution, so a stored Field is selected once the instance closes it: at `User{static}` (org-v) or where two
    // lines make q `static` (orgeq-v) it is D's binding, as at `User<i32>` (ts-v). A use whose condition D does not declare is the use's
    // error (ts-i), and without the premise there is no evidence (8.5.2, orgnp-i). In a body without Type parameters too an instance's
    // Types are erased (InstanceCollector.TypeOf), so User's constructor, whose own `a` stays open, lays out the Field as D's binding (orgctor-v).
    [InlineData("G1418", "org-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: Option<D.(Sel<ref{a}/i32>).Item>\nfunc hold(x: User{static}) => ()\n", "")]
    [InlineData("G1418", "orgeq-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: Option<D.(Sel<ref{a}/i32>).Item>\nfunc hold(x: User{origin q})\n    q outlives static\n    static outlives q\n    ()\n", "")]
    [InlineData("G1418", "orgctor-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: Option<D.(Sel<ref{a}/i32>).Item>\n    public init() => self.p = .None\nfunc hold(x: User{origin q}) -> i32\n    q outlives static\n    static outlives q\n    return match x.p\n        .Some(let n) => n\n        .None => 7\n", "")]
    [InlineData("G1418", "ts-v", SelD + "struct User<U>\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item>\nfunc hold(x: User<i32>) => ()\n", "")]
    [InlineData("G1418", "ts-i", SelD + "struct User<U>\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item>\nfunc hold(x: User<i64>) => ()\n", "UnsatisfiedConstraint_Kd: func hold(x: User<i64>) => ()")]
    [InlineData("G1418", "orgnp-i", SelStatic + "struct User {origin a}\n    let p: Option<D.(Sel<ref{a}/i32>).Item>\nfunc hold(x: User{static}) => ()\n", "UnprovenConstraint_Kd: let p: Option<D.(Sel<ref{a}/i32>).Item>")]

    // G1418's use proof (SPEC 6.1.4; 8.2.3: a struct without Type arguments is a constructed Type): a nominal instance's Origin-slot
    // input condition is proven at each written use. At `User{q}` it needs q == static, which no premise proves (org-i, nu-i;
    // par-i's per-call Origin, 15.3.4; ctori-i's result `User{r}`), a Proof-category record at the use; at `static` it is D's
    // declared conformance (nu-v), and a conformance generic over D's Origin selects at the definition (og-v). A `let` local's
    // omitted slot is read at the use as its value (15.3.6, 15.4.4): `x@move` makes it static (loc2-v) or q (loc2-i).
    [InlineData("G1418", "org-i", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: Option<D.(Sel<ref{a}/i32>).Item>\nfunc hold(x: User{origin q}) => ()\n", "UnprovenConstraint_Kd: func hold(x: User{origin q}) => ()")]
    [InlineData("G1418", "nu-i", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: i32\nfunc hold(x: User{origin q}) => ()\n", "UnprovenConstraint_Kd: func hold(x: User{origin q}) => ()")]
    [InlineData("G1418", "nu-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: i32\nfunc hold(x: User{static}) => ()\n", "")]
    [InlineData("G1418", "og-v", "contract Sel<T>\n    associate Item\nstruct D {origin b}\n    Self is Sel<ref{b}/i32>\n    associate Sel<ref{b}/i32>.Item is i32\nstruct User {origin a}\n    let p: Option<D{a}.(Sel<ref{a}/i32>).Item>\nfunc hold(x: User{origin q}) => ()\n", "")]
    [InlineData("G1418", "par-i", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: i32\nfunc keep(x: User) -> i32\n    return x.p\n", "UnprovenConstraint_Kd: func keep(x: User) -> i32")]
    [InlineData("G1418", "ctori-i", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let item: ref{a}/i32\n    public init(item: ref{a}/i32) => self.item = item\nfunc make(r: ref/i32) -> User{r}\n    return User.init(r)\n", "UnprovenConstraint_Kd: func make(r: ref/i32) -> User{r} | UnprovenConstraint_Kd: return User.init(r)")]
    [InlineData("G1418", "loc2-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: i32\nfunc keep(x: User{static}) -> i32\n    let y: User = x@move\n    return y.p\n", "")]
    [InlineData("G1418", "loc2-i", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: i32\nfunc keep(x: User{origin q}) -> i32\n    let y: User = x@move\n    return y.p\n", "UnprovenConstraint_Kd: func keep(x: User{origin q}) -> i32 | UnprovenConstraint_Kd: let y: User = x@move")]

    // PLAN G1418-B1 (SPEC 6.1.4, 15.3.4, 15.3.6): an occurrence that leaves to its body's inference an Origin slot its declaration's
    // input condition names (a construction qualifier's omitted slot) is judged before that Origin's solve, so its Unknown is the
    // located limit, Unsupported_Kd, not a Proof record. Each program is valid: the result or the fit makes `a` static, and the
    // condition is D's declared conformance (8.2.3). An expected result gives the slot (10.8.1: ctor2-v, ctort2-v); the Explicit rows wait for PLAN G1418-B1.
    [InlineData("G1418", "ctortr-v", SelStatic + "struct UserT<T> {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: T\n    public init(p: T)\n        self.p = p@move\nfunc keep(x: UserT<i32>{static}) -> i32\n    return x.p\nfunc run() -> i32\n    let u = UserT<i32>.init(1)\n    return keep(u@move)\n", "Unsupported_Kd: let u = UserT<i32>.init(1)")]
    [InlineData("G1418", "ctorr-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: i32\n    public init(p: i32) => self.p = p\nfunc keep(x: User{static}) -> i32\n    return x.p\nfunc run() -> i32\n    let u = User.init(1)\n    return keep(u@move)\n", "Unsupported_Kd: let u = User.init(1)")]
    [InlineData("G1418-B1", "ctor2-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: i32\n    public init(p: i32) => self.p = p\nfunc make() -> User{static}\n    return User.init(1)\n", "")]
    [InlineData("G1418-B1", "ctort2-v", SelStatic + "struct UserT<T> {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: T\n    public init(p: T)\n        self.p = p@move\nfunc make() -> UserT<i32>{static}\n    return UserT<i32>.init(1)\n", "")]
    [InlineData("G1418-B1", "ctorr-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: i32\n    public init(p: i32) => self.p = p\nfunc keep(x: User{static}) -> i32\n    return x.p\nfunc run() -> i32\n    let u = User.init(1)\n    return keep(u@move)\n", "", Explicit = true)]
    [InlineData("G1418-B1", "ctortr-v", SelStatic + "struct UserT<T> {origin a}\n    D is Sel<ref{a}/i32>\n    public let p: T\n    public init(p: T)\n        self.p = p@move\nfunc keep(x: UserT<i32>{static}) -> i32\n    return x.p\nfunc run() -> i32\n    let u = UserT<i32>.init(1)\n    return keep(u@move)\n", "", Explicit = true)]

    // PLAN G1418-O1 (SPEC 15.2.2, 15.6.5): `q outlives static` proves q == static, so the condition's reference is D's declared one
    // at the use (orgout-v) and in a generic body that a caller's own Origin reaches (orggen-v); one direction alone proves nothing (orgone-i).
    [InlineData("G1418", "orgout-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: Option<D.(Sel<ref{a}/i32>).Item>\nfunc hold(x: User{origin q})\n    q outlives static\n    ()\n", "")]
    [InlineData("G1418", "orggen-v", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: Option<D.(Sel<ref{a}/i32>).Item>\nfunc hold<Q>(x: User{origin q}, z: Q)\n    q outlives static\n    ()\nfunc call(x: User{origin r})\n    r outlives static\n    hold<i32>(x@move, 1)\n", "")]
    [InlineData("G1418", "orgone-i", SelStatic + "struct User {origin a}\n    D is Sel<ref{a}/i32>\n    let p: Option<D.(Sel<ref{a}/i32>).Item>\nfunc hold(x: User{origin q}, y: ref{origin r}/i32)\n    q outlives r\n    ()\n", "UnprovenConstraint_Kd: func hold(x: User{origin q}, y: ref{origin r}/i32)")]
    public void APremiseSuppliesItsRefinementsByDemand(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", ContractChain.Expand(program + "()"), records);

    // Rows of the theory above that take long, in a class, so a collection, of their own, which runs beside the others (LongestCollectionsFirst).
    public sealed class LimitedOrderTests
    {
        [Theory]
        // The re-review's twins (artifacts/units/r7-c2-next/review-rev1.md and rr1/, labelled from SPEC first; G1406-9). At a limited
        // root the reading is a function of the declaration, never of the order of checks (8.2.3, 8.3.3): ordl through a proof, ordf
        // through a form and a mismatch, each AnalysisLimit_Kd alone at its use in both orders, the mismatch resting on the limit
        // dependent (23.1.2); ordl-a and ordl-b already hold on the head (guards). R7-C2c3 Dec (K1; Q13, counted): ordl's limit moves to
        // `func f`, once in both orders: the declaration's own premise judgment (JudgeFacts, D's supplied `Inner` fact) reads its Limited
        // premise closure, the declaration that reaches it (8.3.3), and need(x) rests on that record (23.1.2). Q-1753 (Q13 class 3, counted):
        // ordl-a and ordl-b are accepted, valid as ordf-a: `Inner` stands 34 links from x's Type, and a kept reading says where it was formed. R7-C2c3 β (K4; Q13 class
        // 3, counted): ordf-a and ordf-b are accepted (valid, labelled before the run: Pq's stride 1 makes x's Type D's `string` at 34
        // links, 8.2.3), and ordf-i, their adversarial twin (invalid: the let wants i32), keeps its mismatch, never acceptance. An error
        // class the limited root's own rounds form before the limit stands (8.3.3): pqerr once at its clause, and pqerr-use's reader adds nothing (8.2.3, 23.1.2). A cycle's mate
        // and a deeper value in either order (mkv).
        [InlineData("guard", "ordl-a", "contract Inner\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\n" + LimitedOrders + "Inner" + LimitedReaders + "func f<T>(t: ref/T, x: ref/T.(D).P.(Pq).Up)\n    T is D\n    need(x)\n    let n = g(t.p().far())\n    return\n", "")]
        [InlineData("guard", "ordl-b", "contract Inner\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\n" + LimitedOrders + "Inner" + LimitedReaders + "func f<T>(t: ref/T, x: ref/T.(D).P.(Pq).Up)\n    T is D\n    let n = g(t.p().far())\n    need(x)\n    return\n", "")]
        [InlineData("e2-7", "ordf-a", LimitedOrders + "string" + LimitedReaders + "func f<T>(t: ref/T, x: ref/T.(D).P.(Pq).Up)\n    T is D\n    let s: ref/string = x\n    let n = g(t.p().far())\n    return\n", "")]
        [InlineData("e2-7", "ordf-b", LimitedOrders + "string" + LimitedReaders + "func f<T>(t: ref/T, x: ref/T.(D).P.(Pq).Up)\n    T is D\n    let n = g(t.p().far())\n    let s: ref/string = x\n    return\n", "")]
        [InlineData("guard", "ordf-i", LimitedOrders + "string" + LimitedReaders + "func f<T>(t: ref/T, x: ref/T.(D).P.(Pq).Up)\n    T is D\n    let s: ref/i32 = x\n    let n = g(t.p().far())\n    return\n", "TypeMismatch_Kd: let s: ref/i32 = x")]
        [InlineData("e2-7", "pqerr", PathEquation + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    T.(Pq).Up is string\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is i32\n    return 0\n", "InvalidConstraint_Kd: T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is i32")]
        [InlineData("e2-7", "pqerr-use", PathEquation + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    T.(Pq).Up is string\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is i32\n    let s: ref/i32 = x\n    return 0\n", "InvalidConstraint_Kd: T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is i32")]
        [InlineData("e2-7", "mkv-a", CycleValues + "func f<T>(t: ref/T) -> i32\n    T is Mk\n    let s: ref/string = t.d3v()\n    let k: ref/T.(Mk).Next.(Mk).Next = t.up2()\n    return 0\n", "")]
        [InlineData("e2-7", "mkv-b", CycleValues + "func f<T>(t: ref/T) -> i32\n    T is Mk\n    let k: ref/T.(Mk).Next.(Mk).Next = t.up2()\n    let s: ref/string = t.d3v()\n    return 0\n", "")]
        public void APremiseSuppliesItsRefinementsByDemand(string unit, string form, string program, string records)
            => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", ContractChain.Expand(program + "()"), records);
    }

    // R7-C2a a1's kept rows (SPEC 8.3.2, 8.3.3 Finality, 23.1.2): probe's two calls ask the rows of T in one view, so the second reads
    // what the first kept, and K's declaration state changes inside the capability epoch that kept them (the validation loop fails K
    // on its closed clause, on its ancestor or on a dependent clause's unresolved part). The loop clears the epoch and runs again, so
    // the records are those of rows walked afresh in either order of the calls: the failed Contract's own alone, each function whose
    // premise names it resting on it. A guard row, not a fail-before row: the records are the same without kept rows, and no
    // program with a kept row that differs from a fresh walk is known (ContractSolver's Kept rows gives the argument).
    [Theory]
    [InlineData("closed-k2k", "contract K\n    Missing is Copy\n", "    needsK2<T>(t)\n    needsK<T>(t)\n", "UnresolvedBinding_Kd: Missing is Copy")]
    [InlineData("closed-kk2", "contract K\n    Missing is Copy\n", "    needsK<T>(t)\n    needsK2<T>(t)\n", "UnresolvedBinding_Kd: Missing is Copy")]
    [InlineData("ancestor", "contract Bad\n    Missing is Copy\ncontract K: Bad\n", "    needsK2<T>(t)\n    needsK<T>(t)\n", "UnresolvedBinding_Kd: Missing is Copy")]
    [InlineData("dependent", "contract K\n    Self.Missing is Copy\n", "    needsK2<T>(t)\n    needsK<T>(t)\n", "UnresolvedBinding_Kd: Self.Missing is Copy")]
    [InlineData("valid-k2k", "contract K\n", "    needsK2<T>(t)\n    needsK<T>(t)\n", "")]
    [InlineData("valid-kk2", "contract K\n", "    needsK<T>(t)\n    needsK2<T>(t)\n", "")]
    public void ADeclarationStateChangedInsideAnEpochGivesTheRecordsOfEitherCallOrder(string form, string contract, string calls, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, contract + "    func k(self) -> i32\ncontract K2\n    func k2(self) -> i32\nfunc needsK<V>(v: ref/V)\n    V is K\n    ()\nfunc needsK2<V>(v: ref/V)\n    V is K2\n    ()\nfunc probe<T>(t: ref/T)\n    T is K\n    T is K2\n" + calls + "()", records);

    // R7-E2 E2-5a (probe c1, labelled from SPEC 8.3 and 23.1.2 first): refinement is acyclic, so the cycle is one failed requirement per
    // member the check fails; a Contract invalid only over its own cycle or a failed refinement rests on them and adds no record of its
    // own. A regression row for the record E2-5's first prototype published at `contract A`;
    // the twin without the cycle is valid.
    [Theory]
    [InlineData("c1", "contract A: B\ncontract B: A", "CyclicBinding_Kd: contract A: B")]
    [InlineData("c1t", "contract A: B\ncontract B", "")]
    [InlineData("ref3", "contract A: B\ncontract B: C\ncontract C: A", "CyclicBinding_Kd: contract A: B")]
    [InlineData("twice", "contract A: B, C\ncontract B: A\ncontract C: A", "CyclicBinding_Kd: contract A: B, C")]
    [InlineData("after", "contract A: A\ncontract B: A", "CyclicBinding_Kd: contract A: A")]
    [InlineData("diamond", "contract D: B, C\ncontract B: A\ncontract C: A\ncontract A\n    func a(self: ref/Self) -> i32\nstruct S\n    Self is D\n    public init() => ()\n    public func a(self: ref/Self) -> i32 => 1", "")]
    public void AContractOverItsOwnCycleAddsNoRecord(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", records);

    // R7-C2a: Enumerate's walk demands nothing, so a clause whose normalization proves a conformance condition over a taller projection
    // (Box<Self.(K).Y>.(C).X under `Self.(K).Y is M`) cannot continue it, and under a parameter identity the view's preparation
    // normalizes each fact once. Each check ends without an internal failure; an invalid twin is rejected.
    [Theory(Timeout = 60000)]
    [InlineData("p27c-condrec", "contract M[9]: K, D\n", "func probe<T>(value: ref/T.(K).Y)\n    T is M\n", false)]
    [InlineData("p27cn-condrec", "contract M[9]: K\n", "func probe<T>(value: ref/T.(K).Y)\n    T is M\n", true)]
    [InlineData("p31-prepdemand", "contract M[9]: K, D\n", "func probe<T, W>(value: ref/T.(K).Y)\n    T is M\n    W is T\n", false)]
    [InlineData("p31n-prepdemand", "contract M[9]: K\n", "func probe<T, W>(value: ref/T.(K).Y)\n    T is M\n    W is T\n", true)]
    public async Task ACheckOverAConditionalClauseEnds(string form, string contract, string probe, bool invalid)
    {
        var records = await Task.Run(() => CompilationTestHelper.RecordsAtLines(ContractChain.Expand(Conditions + contract + Clauses + probe + "    needs<T.(K).Y>(value)\n()")), TestContext.Current.CancellationToken);
        Assert.True(!records.Any(static x => x.StartsWith("InternalInvariant_Kd", StringComparison.Ordinal)) && (!invalid || records.Length != 0), $"{form}: [{string.Join(" | ", records)}]");
    }

    // SPEC 8.3.3 (R7-C2c3; PLAN G2978): an identity on the associate beside SPEC's Nested adds no record to the one of the recursion, whether
    // its argument grows (i) or not (v); a chain that grows to its last level is valid.
    [Theory]
    [InlineData("recursive-nested-i", "contract Nested<A>\n    associate Inner is Nested<Option<A>>\n    Self.(Nested<A>).Inner is Self\nfunc f<T>() -> ()\n    T is Nested<i32>\n    ()\n", "CyclicBinding_Kd: contract Nested<A>")]
    [InlineData("recursive-nested-flat-i", "contract Nested<A>\n    associate Inner is Nested<A>\n    Self.(Nested<A>).Inner is Self\nfunc f<T>() -> ()\n    T is Nested<i32>\n    ()\n", "CyclicBinding_Kd: contract Nested<A>")]
    [InlineData("chain-nested", "contract Nested[9]<A>\n    associate Inner is Nested<Option<A>>\n    Self.(Nested<A>).Inner is Self\nfunc f<T>() -> ()\n    T is Nested<i32>\n    ()\n", "")]
    public void AnIdentityOnAnExpandingAssociateAddsNoLimit(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ContractChain.Expand(program) + "public func main() => ()\n", records);

    // SPEC 8.3.3 Finality: neither the order of the premises nor the order of the declarations changes a result. Each row is one program
    // in two orders whose view is prepared under a parameter identity; normalizing a fact there asks a capability (o-capability: the
    // built-in Addable's Output asks whether its receiver is a PrimitiveInteger) or a conformance condition (o-condition, o-binding:
    // Box's `when`), each answered from the written facts alone. o-binding's clause stands in a struct region, since a body parses
    // a clause whose subject begins with a declared Type as an expression (PLAN G507); its condition and its consumer are each
    // answered through a refinement (E: D, Sub: Tag). The memo's clear after the preparation is p33-prepmemo's.
    [Theory]
    [InlineData(
        "o-capability",
        "contract K\n    associate Y is PrimitiveInteger\ncontract M: K\n    Self.(K).Y.(Addable<Self.(K).Y>).Output is Copy\ngroup H\n    public func twice<T, U>(value: U.(K).Y.(Addable<U.(K).Y>).Output) -> (U.(K).Y.(Addable<U.(K).Y>).Output, U.(K).Y.(Addable<U.(K).Y>).Output)\n        T is M\n        T is U\n        return (value, value)\n",
        "group H\n    public func twice<T, U>(value: U.(K).Y.(Addable<U.(K).Y>).Output) -> (U.(K).Y.(Addable<U.(K).Y>).Output, U.(K).Y.(Addable<U.(K).Y>).Output)\n        T is U\n        T is M\n        return (value, value)\ncontract M: K\n    Self.(K).Y.(Addable<Self.(K).Y>).Output is Copy\ncontract K\n    associate Y is PrimitiveInteger\n")]
    [InlineData(
        "o-condition",
        Conditions + "contract M[9]: K, D\n" + Clauses + "func probe<T, W>(value: ref/T.(K).Y)\n    T is M\n    W is T\n    needs<T.(K).Y>(value)\n",
        "func probe<T, W>(value: ref/T.(K).Y)\n    W is T\n    T is M\n    needs<T.(K).Y>(value)\ncontract M[9]: K, D\n" + Clauses + Conditions)]
    [InlineData(
        "o-binding",
        "contract Tag\ncontract Sub: Tag\ncontract D\ncontract E: D\ncontract C\n    associate X\nstruct Box<A>\n    Self is C when A is D\n    associate X is A\nstruct Need<V>\n    V is Tag\n    public var item: i32\nstruct W<T, U>\n    U is E\n    T is U\n    Box<T>.(C).X is Sub\n    public var need: Need<U>\n",
        "struct W<T, U>\n    Box<T>.(C).X is Sub\n    T is U\n    U is E\n    public var need: Need<U>\nstruct Need<V>\n    V is Tag\n    public var item: i32\nstruct Box<A>\n    Self is C when A is D\n    associate X is A\ncontract C\n    associate X\ncontract E: D\ncontract D\ncontract Sub: Tag\ncontract Tag\n")]
    public void TheOrderOfPremisesNeverChangesAResult(string form, string first, string second)
        => Assert.Equal(
            (form, string.Join(" | ", CompilationTestHelper.RecordsAtLines(ContractChain.Expand(first + "()")))),
            (form, string.Join(" | ", CompilationTestHelper.RecordsAtLines(ContractChain.Expand(second + "()")))));

    // Enumerate's tables are owned by a request and pooled: a warm rebind whose calls prove a conformance of a projection three links
    // up the premise's chain, and of one under a parameter identity (the view's preparation), allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindThatEnumeratesAllocatesNothing()
    {
        var c = Bind(Copies + "func needs<V>(v: ref/V)\n    V is CopyTree[0]\n    ()\n" +
            "func probe<T>(value: ref/T.(Tree).Child.(Tree).Child.(Tree).Child)\n    T is CopyTree\n    needs<T.(Tree).Child.(Tree).Child.(Tree).Child>(value)\n" +
            "func both<T, U>(value: ref/U.(Tree).Child.(Tree).Child)\n    T is CopyTree\n    T is U\n    needs<U.(Tree).Child.(Tree).Child>(value)\n");
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // PLAN G1407 (F's G1406-3 N3): the walk splits a conjunction clause at depth into its conjuncts over the pooled `conjuncts` run, so
    // a warm rebind whose calls prove a conjunct two and three links up the premise's chain allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindThatSplitsAConjunctionAtDepthAllocatesNothing()
    {
        var c = Bind(PositiveConjuncts + NeedMarker + "func probe<T>(t: ref/T) -> i32\n    T is PA2\n    let v = t.deep()\n    return needMark(v)\n" +
            "func probe3<T>(t: ref/T) -> i32\n    T is PA2\n    let v = t.deep3()\n    return needMark(v)\n");
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // R7-C2b b1: PrimitiveInteger's parents are rows of the walk, not tables: a warm rebind that copies IntTree's Value three links up
    // (b1v2) and proves it Owned there allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfASuppliedIntegerAllocatesNothing()
    {
        var c = Bind(IntTrees + "group H\n    public func twice<T>(value: T.(Tree).Child.(Tree).Child.(Tree).Value) -> (T.(Tree).Child.(Tree).Child.(Tree).Value, T.(Tree).Child.(Tree).Child.(Tree).Value)\n        T is IntTree\n        return (value, value)\n" +
            "func needsOwned<V>(v: ref/V)\n    V is Owned\n    ()\nfunc probe<T>(value: ref/T.(Tree).Child.(Tree).Child.(Tree).Value)\n    T is IntTree\n    needsOwned<T.(Tree).Child.(Tree).Child.(Tree).Value>(value)\n");
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // PremiseList's shape: functions of many premises under a parameter identity, whose requests read every fact of their view through
    // Reading; a warm rebind allocates nothing once the tables have their size.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfManyPremisesUnderAnIdentityAllocatesNothing()
    {
        var source = new System.Text.StringBuilder(Copies);
        for (var f = 0; f < 4; f++)
        {
            source.Append($"func list{f}<T0, T1, T2, T3, T4, T5, U>(v: T0.(Tree).Child, u: U) -> (T0.(Tree).Child, T0.(Tree).Child)\n");
            for (var i = 0; i < 6; i++)
            {
                source.Append($"    T{i} is CopyTree\n");
            }

            source.Append("    T0 is U\n    return (v, v)\n");
        }

        var c = Bind(source.ToString());
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    private static Compilation Bind(string source)
    {
        var c = MirBuildTest.Compile(ContractChain.Expand(source + "public func main() => ()\n"));
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        return c;
    }

    private static BindingSymbol Probe(Compilation c) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "probe").SymbolOf()!;
}
