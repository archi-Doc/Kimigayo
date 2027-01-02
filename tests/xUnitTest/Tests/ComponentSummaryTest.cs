// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>The per-declaration component summaries (SPEC 15.2.3, 15.3.5; docs/dev/DECISIONS.md BU-22): Owned of a nominal instance read
/// through its declaration's summary, never by instantiating storage, and Transferable (SPEC 15.2.4; R7-M642) through the same; a projection
/// family's or a limit's located Unsupported_Kd at its stored Type. Rows follow the component-summary prototype's cases
/// (docs/archive/Sketches/A5 Step 2/ComponentSummaryPrototype.md).</summary>
public class ComponentSummaryTest
{
    // A stored projection past the summaries' bound of 64 steps: TreeNode's located limit.
    private const string Child5 = ".(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child";
    private const string Child65 = Child5 + Child5 + Child5 + Child5 + Child5 + Child5 + Child5 + Child5 + Child5 + Child5 + Child5 + Child5 + Child5;
    private const string Kids = "let kids: Array<T" + Child65 + ">";
    private const string Kids2 = "let kids2: Array<T" + Child65 + ">";
    private const string SiteNodes = "contract Tree[70]\n    associate Child is Tree\ncontract OTree[70]: Tree, Owned\n    Self.(Tree).Child is OTree\nstruct TreeNode<T is Tree>\n    let v: T\n    " + Kids + "\n";

    private const string SiteCells = "struct Plain\n    let x: i32\nstruct OnlyCopy<T is Copy>\nfunc two<A is Owned, B>(a: A) -> ()\n    ()\n";

    private const string SiteContract = "struct Plain\n    let x: i32\ncontract V\n    associate A is Owned\n    associate B is Copy\n";

    // G1585 (SPEC 8.3.3): Z's `Self is V` rests on the stored Type's limit alone; Y reads it through C, or through C2 beside an exact
    // refutation (K Plain); W reads Y through D.
    private const string LimitedZ = "struct Z<U is OTree>\n    Self is V\n    associate V.A is TreeNode<U>\n    associate V.B is i32\n";
    private const string YReadsZ = "contract C\n    associate X is V\nstruct Y<U is OTree>\n    Self is C\n    associate C.X is Z<U>\n";
    private const string Y2ReadsZ = "contract C2\n    associate X is V\n    associate K is Copy\nstruct Y<U is OTree>\n    Self is C2\n    associate C2.X is Z<U>\n    associate C2.K is Plain\n";
    private const string WReadsY = "contract D\n    associate Q is C\nstruct W<U is OTree>\n    Self is D\n    associate D.Q is Y<U>\n";

    // R7-M258 (SPEC 8.3.3, 8.6.1): Z's `Self is V2` rests on its ancestor V's limit alone; Y reads V2 (or the ancestor path V) beside an
    // exact refutation (K Plain). A refinement's ancestor conformance VA whose own answer is the limit, two ancestors deep (AncDeep),
    // beside a second ancestor VD with its own limit, TreeNode2's stored Type (AncTwo), and beside a missing implementation (AncItem).
    private const string AncV = "struct Plain\n    let x: i32\ncontract V\n    associate A is Owned\ncontract V2: V\n";
    private const string AncZ = "struct Z<U is OTree>\n    Self is V2\n    associate V.A is TreeNode<U>\n";
    private const string Y2ReadsV2 = "contract C2\n    associate X is V2\n    associate K is Copy\nstruct Y<U is OTree>\n    Self is C2\n    associate C2.X is Z<U>\n    associate C2.K is Plain\n";
    private const string AncDeep = "contract VA\n    associate A is Owned\ncontract VB: VA\n    associate B is Copy\ncontract WC: VB\nstruct Y<U is OTree>\n    Self is WC\n    associate VA.A is TreeNode<U>\n";
    private const string AncTwo = "struct TreeNode2<T is Tree>\n    let v: T\n    " + Kids2 + "\ncontract VA\n    associate A is Owned\ncontract VD\n    associate D is Owned\ncontract W2: VA, VD\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is W2\n    associate VA.A is TreeNode<U>\n    associate VD.D is TreeNode2<U>\n";
    private const string AncItem = "contract VA\n    associate A is Owned\ncontract WF: VA\n    func get(self: ref/Self) -> i32\nstruct Y<U is OTree>\n    Self is WF\n    associate VA.A is TreeNode<U>\n";

    private const string OwnerPair = "contract Has\n    associate Out\nstruct EP<s/T>\n    s is owner\n    T is Has\n    let v: s/T\n";

    // EP2 stores a projection of its pair target, which Owned's summary of a declaration storing EP2<A> maps through A (BU-22's option 2).
    private const string StoredPair = "contract Has\n    associate Out\nstruct EP2<s/T>\n    s is owner\n    T is Has\n    let v: T.(Has).Out\n";

    // The declarations of AnInstanceReadsWhatItsSourceNames: sources of an item, an adapter, a holder of a source and its item, a holder of an item below a binder's layer, a batch, and lenders of a view.
    private const string Sources =
        "struct Part\n    let id: i32\nfunc need<T is Owned>(x: ref/T) => ()\nfunc send<T is Transferable>(x: ref/T) => ()\ncontract Source\n    associate Item\nstruct Numbers\n    Self is Source\n" +
        "    associate Source.Item is i32\n    var at: i32\nstruct Handles\n    Self is Source\n    associate Source.Item is rc/Part\n    var at: i32\nstruct Shared\n    Self is Source\n    associate Source.Item is arc/Part\n" +
        "    var at: i32\nstruct Borrowed {origin o}\n    Self is Source\n    associate Source.Item is ref{o}/i32\n    var at: ref{o}/i32\nstruct Mapped<S is Source>\n    Self is Source\n" +
        "    associate Source.Item is Option<S.(Source).Item>\n    var inner: S\nstruct Peek<S is Source>\n    var source: S\n    var held: Option<S.(Source).Item>\nopen struct Loose\n    var id: i32\n" +
        "    public init() => self.id = 1\ncontract Has\n    associate Out\nstruct Small\n    Self is Has\n    associate Has.Out is Part\n    let v: i32\nstruct Wide\n    Self is Has\n    associate Has.Out is Loose\n" +
        "    let v: i32\nstruct Keeper<s/T, K is Has> {origin o}\n    K.(Has).Out is ObjectPayload\n    let out: Option<s{o}/K.(Has).Out>\n    let v: s/T\n" +
        "contract Batches: Source\n    associate Batch is Array<Self.(Source).Item> and Owned\nstruct Chunked<S is Source>\n    Self is Source\n    associate Source.Item is Option<Array<S.(Source).Item>>\n    let inner: S\n" +
        "contract Lend\n    associate View{origin a}\ncontract Texts: Lend\n    associate Lend.View{origin a} is ref{a}/string\nstruct Window<V is Lend> {origin o}\n    let view: Option<V.(Lend).View{o}>\n" +
        "struct Framed<V is Lend>\n    Self is Lend\n    associate Lend.View{origin a} is (V.(Lend).View{a}, i32)\n    let inner: V\nstruct Ring<V is Lend>\n    Self is Lend\n    associate Lend.View{origin a} is Chain<V>{a}\n    let inner: V\n" +
        "struct Chain<V is Lend> {origin a}\n    let one: Option<V.(Lend).View{a}>\n    let rest: Array<Ring<V>.(Lend).View{a}>\n";

    private const string ManyWide = "contract Many\n    associate A1 is Deep\nstruct Wide<T is Many>\n";

    private const string InspectWide = "func inspect<U is Many and Owned>(x: Wide<U>)\n    need(x@move)\n";

    private const string Prelude =
        "struct Item\n    let x: i32\nopen struct Base\n    let x: i32\nstruct Box<T>\n    let value: T\nstruct Holder\n    let item: rc/Item\n" +
        "struct Phantom<T>\nenum Msg\n    A(i32)\n    B(rc/Item)\nstruct Hook\n    let next: Option<obj/Hook>\n    let call: () -> ()\n" +
        "struct Node<T> {origin a}\n    let value: ref{a}/T\n    let next: Option<rc/Node<T>{a}>\n" +
        "struct Linked<T>\n    let value: T\n    let next: Option<rc/Linked<T>>\nstruct Nest<T>\n    let value: T\n    let more: Array<Nest<(T, T)>>\n" +
        "struct Nest15<T>\n    let value: T\n    let next: Option<rc/Nest15<(T, T)>>\nstruct Chain<T>\n    let next: Option<obj/Chain<(T, T)>>\n" +
        "struct NodeFix<T>\n    let next: Option<obj/NodeFix<(i32, i32)>>\n" +
        "struct Ping<T>\n    let p: Option<obj/Pong<(T, i32)>>\nstruct Pong<T>\n    let q: Option<obj/Ping<Option<T>>>\n    let v: T\n" +
        "struct D1<T>\n    let d: D2<(T, T)>\nstruct D2<T>\n    let d: D3<(T, T)>\nstruct D3<T>\n    let d: D4<(T, T)>\nstruct D4<T>\n    let d: D5<(T, T)>\n" +
        "struct D5<T>\n    let d: D6<(T, T)>\nstruct D6<T>\n    let v: T\n" +
        "open struct Opn<T>\n    let v: T\nstruct Grow<T is ObjectPayload>\n    let o: obj/T\n    let g: Option<obj/Grow<Opn<T>>>\n" +
        "contract Has\n    associate Out\ncontract OHas: Has, Owned\n    Self.(Has).Out is Owned\n" +
        "struct Cfg\n    Self is Has\n    associate Has.Out is i32\n    let x: i32\n" +
        "struct Pair2<X>\n    let a: X\n    let b: X\n    Self is Has when X is Has\n        associate Has.Out is X.(Has).Out\n" +
        "struct PHold<T is Has>\n    let v: T.(Has).Out\nstruct Fold<T is Has>\n    let v: T.(Has).Out\n    let f: Option<obj/Fold<Pair2<T>>>\n" +
        "contract Tree[70]\n    associate Child is Tree\ncontract OTree[70]: Tree, Owned\n    Self.(Tree).Child is OTree\n" +
        "struct TreeNode<T is Tree>\n    let v: T\n    " + Kids + "\n" +
        "contract Marker\n    associate M\n" +
        "struct TreeM<T is Tree>\n    Self is Marker\n    associate Marker.M is i32\n    let v: T\n    " + Kids + "\n" +
        "struct Owner<s/T>\n    s is owner\n    T is Has\n    let v: T.(Has).Out\nstruct Whole<s/T>\n    s is owner\n    T is Has\n    let e: Owner<s/T>\n";

    private const string Need = "func need<T is Owned>(x: T)\n    ()\n";

    // R7-C6 c's binding-node twins (design P'; ABindingNodeLeavesOptionTwoToItsReader): D's binding under `when X is ObjectPayload`, E's
    // reading it, and a capture through `need`.
    private const string ReaderPair = "contract Has\n    associate Out\ncontract K\n    associate B\n";

    private const string WhenBinding = "struct D<X is Has>\n    Self is K when X is ObjectPayload\n        associate K.B is EP2<X>\n    let x: X\nstruct PK<T is K>\n    let v: T.(K).B\n";

    private const string WhenReader = "struct E<W is Has>\n    Self is K when W is ObjectPayload\n        associate K.B is PK<D<W>>\n    let w: W\nstruct S<Y is Has and ObjectPayload>\n    let p: PK<E<Y>>\n";

    private const string NeedsS = "func need<T is Owned>(x: T) -> ()\n    return\nfunc inspect<U is Has and ObjectPayload and Owned>(s: S<U>) -> ()\n    U.(Has).Out is Owned\n    need(s@move)\n    return\n" +
        "public func main() -> ()\n    return\n";

    private const string OriginalPairs = "struct EP2<s/T>\n    T is Has\n    let v: T.(Has).Out\nstruct D<t/Z>\n    Z is Has\n    Self is K\n    associate K.B is EP2<t/Z>\n    let x: t/Z\n" +
        "struct PK<T is K>\n    let v: T.(K).B\nstruct E<u/V>\n    V is Has\n    Self is K\n    associate K.B is PK<D<u/V>>\n    let w: u/V\nstruct S<Y is Has and ObjectPayload>\n    let p: PK<E<Y>>\n";

    private const string DeferredRoute = "contract D\ncontract C\n    associate X\ncontract K\n    associate B\nstruct Box<A>\n    Self is C when A is D\n        associate C.X is A\n    let a: A\nstruct E<T is C>\n    let t: T.(C).X\n" +
        "struct Q<Z>\n    Self is K\n    associate K.B is E<Box<Z>>\n    let z: Z\nstruct PK<T is K>\n    let v: T.(K).B\nstruct S<V is D>\n    let p: PK<Q<V>>\nfunc need<T is Owned>(x: T) -> ()\n    return\n" +
        "func inspect<W is D and Owned>(s: S<W>) -> ()\n    need(s@move)\n    return\npublic func main() -> ()\n    return\n";

    // R7-C2e2 e2-5a's valid twin of an instance family beside a Proof (T is K, Wrap is K): no record (AnIndependentRecordBesideAnInstanceFamilyIsKept).
    private const string MixValid = "contract K\nstruct S2<U is Owned, V is K>\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T is Owned and K>\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V is Owned>(v: ref/V)\n    ()\nfunc use1(r: ref/R<Wrap<Wrap<i32>>>) -> ()\n    needOwned(r)\npublic func main() => ()\n";

    private const string Site = "Unsupported_Kd Array<T" + Child65 + ">";

    // SPEC 8.11.4 with 8.3.3 (R7-C5 CE): Pq's equation cuts the closure of T.(Pq).Up; NextN is N Next steps of Pq. Run is Runner's
    // requirement `run` and Y's implementation of it (OnUp its signature and premises), whose clause on T.(Pq).Up adds `effect confined`
    // (RunsY).
    private const string Pq = "contract Pq[80]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\n";
    private const string Next2 = ".(Pq).Next.(Pq).Next";
    private const string Next10 = Next2 + Next2 + Next2 + Next2 + Next2;
    private const string Next20 = Next10 + Next10;
    private const string Next40 = Next20 + Next20;
    private const string Next78 = Next40 + Next20 + Next10 + Next2 + Next2 + Next2 + Next2;
    private const string OnUp = "<T is Pq>(self: ref/Self, f: ref/T.(Pq).Up) -> i32\n        T.(Pq).Up is Callable<(i32) -> i32>\n";
    private const string Run = "run" + OnUp;
    private const string RunTU = "run<T is Pq, U>(self: ref/Self, f: ref/T.(Pq).Up, g: ref/U) -> i32\n";
    private const string Confined = "            effect confined\n";
    private const string RunsY = "    public func " + Run + Confined + "        return 1\n";

    // SPEC 8.3.3, IMPL A.4 (R7-C5 r3): D13<i32>.Item has height exactly H = 8,192, so HP's Contract-wide clause on D0<W.(HP).Item>.Item,
    // (D13<i32>.Item, i32), passes H inside W's verification; HeightW ends at HP.B's binding.
    private const string HeightW =
        "contract HasItem\n    associate Item\nstruct D0<T>\n    Self is HasItem\n    associate HasItem.Item is (T, i32)\n" +
        "struct D1<T>\n    Self is HasItem\n    associate HasItem.Item is D0<D0<T>.Item>.Item\nstruct D2<T>\n    Self is HasItem\n    associate HasItem.Item is D1<D1<T>.Item>.Item\n" +
        "struct D3<T>\n    Self is HasItem\n    associate HasItem.Item is D2<D2<T>.Item>.Item\nstruct D4<T>\n    Self is HasItem\n    associate HasItem.Item is D3<D3<T>.Item>.Item\n" +
        "struct D5<T>\n    Self is HasItem\n    associate HasItem.Item is D4<D4<T>.Item>.Item\nstruct D6<T>\n    Self is HasItem\n    associate HasItem.Item is D5<D5<T>.Item>.Item\n" +
        "struct D7<T>\n    Self is HasItem\n    associate HasItem.Item is D6<D6<T>.Item>.Item\nstruct D8<T>\n    Self is HasItem\n    associate HasItem.Item is D7<D7<T>.Item>.Item\n" +
        "struct D9<T>\n    Self is HasItem\n    associate HasItem.Item is D8<D8<T>.Item>.Item\nstruct D10<T>\n    Self is HasItem\n    associate HasItem.Item is D9<D9<T>.Item>.Item\n" +
        "struct D11<T>\n    Self is HasItem\n    associate HasItem.Item is D10<D10<T>.Item>.Item\nstruct D12<T>\n    Self is HasItem\n    associate HasItem.Item is D11<D11<T>.Item>.Item\n" +
        "struct D13<T>\n    Self is HasItem\n    associate HasItem.Item is D12<D12<T>.Item>.Item\n" +
        "contract HP\n    associate Item\n    associate B is Copy\n    D0<Self.(HP).Item>.Item is Copy\nstruct W\n    Self is HP\n    associate HP.Item is D13<i32>.Item\n    associate HP.B is ";

    // The prototype's id, the queried Type, its premises (U a Type parameter when they name it) and SPEC's Owned and Transferable, with a
    // projection family's located U as Error (F5 (a)). The Origin rows name an input Origin `a` or prove `x.a == static`.
    [Theory]
    [InlineData("c1", "i32", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("c2", "string", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("c3", "rc/Item", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c5", "ref{static}/i32", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("c6", "ref/i32", "", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("c7", "arc/Holder", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c12", "raw/i32", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c18", "obj/Base", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c21", "obj/Holder", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c23", "Array<rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c24", "Dictionary<i32, rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c29", "[0 of rc/Item]", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c30", "Phantom<rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c31", "Phantom<ref/i32>", "", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("c33", "Msg", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c34", "Hook", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c39", "Text.FixedBuffer", "", ConstraintProof.Refuted, ConstraintProof.Refuted)]
    [InlineData("c40", "Box<Text.FixedBuffer>", "", ConstraintProof.Refuted, ConstraintProof.Refuted)]
    [InlineData("c41", "Node<i32>", "", ConstraintProof.Proven, ConstraintProof.Refuted, "x.a outlives static\n    static outlives x.a")]
    [InlineData("c42", "Node<i32>", "", ConstraintProof.Unknown, ConstraintProof.Refuted)]
    [InlineData("r1", "Nest<i32>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r1b", "Nest<Text.FixedBuffer>", "", ConstraintProof.Refuted, ConstraintProof.Refuted)]
    [InlineData("r3", "Nest15<i32>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("r4", "Linked<i32>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("r5", "Chain<i32>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r5b", "Chain<ref/i32>", "", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("r6", "Chain<rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("r7", "NodeFix<i32>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r8", "Box<Box<i32>>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r9", "Ping<i32>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r10", "Ping<Text.FixedBuffer>", "", ConstraintProof.Refuted, ConstraintProof.Refuted)]
    [InlineData("r11", "D1<Text.FixedBuffer>", "", ConstraintProof.Refuted, ConstraintProof.Refuted)]
    [InlineData("r12", "Grow<Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("p1", "PHold<U>", "U is Has and Owned", ConstraintProof.Unknown, ConstraintProof.Unknown)]
    [InlineData("p2", "PHold<U>", "U is OHas", ConstraintProof.Proven, ConstraintProof.Unknown)]
    [InlineData("p5", "PHold<Cfg>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("p6", "Fold<U>", "U is OHas", ConstraintProof.Proven, ConstraintProof.Unknown)]
    [InlineData("p6b", "Fold<U>", "U is Has and Owned", ConstraintProof.Unknown, ConstraintProof.Unknown)] // Fold's summary keeps T.(Has).Out.
    [InlineData("p7", "Fold<Cfg>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("f1", "TreeNode<U>", "U is OTree", ConstraintProof.Error, ConstraintProof.Error)]
    [InlineData("f2", "TreeNode<U>", "U is Tree and Owned", ConstraintProof.Error, ConstraintProof.Error)]
    [InlineData("w1", "Whole<Cfg>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    public void IntrinsicsFollowTheDeclarationSummaries(string id, string type, string slot, ConstraintProof owned, ConstraintProof transferable, string premises = "")
    {
        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(Prelude + $"func inspect{(slot.Length == 0 ? string.Empty : $"<{slot}>")}(x: {type})\n    {(premises.Length == 0 ? "()" : premises + "\n    ()")}"));
        Assert.True(c.Bind().IsComplete, id + ": " + Describe(c));
        var f = Function(c, "inspect");
        Assert.Equal(owned, c.Binding.ProveOwned(f.Parameters[0].Type.TypeOf()!, f));
        Assert.Equal(transferable, CompilationTestHelper.Transferable(Prelude, type, slot, premises));
    }

    // SPEC 15.2.4, 3.3.1, 8.15.2, 15.3.5 (DECISIONS R7-M642): what a declaration's storage leaves to its instance beside its formals'
    // Transferable: an object layer's `T is Sealed` (cell), through a binding of a constructed Type as well (item), and a binder's layer
    // `s/X`, whose Semantics the instance knows (lens; grow, where X grows without end; pick, stored by a binding, whose reader walks no
    // argument). An argument whose own Semantics is unknown leaves such a layer to no one: the located limit (fwd).
    [Theory]
    [InlineData("cell", "Cell<Item>", ConstraintProof.Proven)]
    [InlineData("cell-open", "Cell<Base>", ConstraintProof.Refuted)]
    [InlineData("left", "Left", ConstraintProof.Refuted)]
    [InlineData("item", "Keep<Q<Item>>", ConstraintProof.Proven)]
    [InlineData("item-open", "Keep<Q<Base>>", ConstraintProof.Refuted)]
    [InlineData("lens", "Lens<Item>", ConstraintProof.Proven)]
    [InlineData("lens-arc", "Lens<arc/Item>", ConstraintProof.Refuted)] // It stores arc/Base.
    [InlineData("grow", "GrowPair<Item, i32>", ConstraintProof.Proven)]
    [InlineData("grow-arc", "GrowPair<arc/Item, i32>", ConstraintProof.Refuted)] // It stores arc/Opn<i32>.
    [InlineData("pick", "Reads<PickQ<arc/Item>>", ConstraintProof.Proven)]
    [InlineData("pick-rc", "Reads<PickQ<rc/Item>>", ConstraintProof.Refuted)]
    [InlineData("fwd", "Fwd<i32>", ConstraintProof.Error)]
    public void TransferableAsksEveryLayerOfItsInstance(string id, string type, ConstraintProof expected)
    {
        const string Declarations = Prelude + "struct Cell<T is ObjectPayload>\n    let item: arc/T\nstruct Left\n    let right: Option<arc/Right>\nstruct Right\n    let left: Option<arc/Left>\n    let item: Option<rc/Item>\n" +
            "struct Q<T>\n    Self is Has\n    associate Has.Out is T\n    let q: i32\nstruct Keep<T is Has>\n    T.(Has).Out is ObjectPayload\n    let item: arc/T.(Has).Out\n" +
            "struct Lens<s/T>\n    s is owner or arc\n    T is ObjectPayload\n    let item: s/T\n    let below: s/Base\n" +
            "struct GrowPair<s/T, U>\n    s is owner or arc\n    T is ObjectPayload\n    let item: s/T\n    let top: s/Opn<U>\n    let next: Option<arc/GrowPair<s/T, Opn<U>>>\n" +
            "struct Pick<s/T>\n    s is owner or arc or rc\n    T is ObjectPayload\n    Self is Has\n    associate Has.Out is s/Item\n    let p: i32\n" +
            "contract K\n    associate B is Has\nstruct PickQ<s/T>\n    s is owner or arc or rc\n    T is ObjectPayload\n    Self is K\n    associate K.B is Pick<s/T>\n    let p: i32\nstruct Reads<T is K>\n    let v: Option<T.(K).B.(Has).Out>\n" +
            "struct Any<s/T> {origin a}\n    let b: s{a}/Base\nstruct Fwd<T> {origin a}\n    let x: Any<T>{a}\n";
        Assert.True(CompilationTestHelper.Transferable(Declarations, type) == expected, id);
    }

    // F5 (a): a requirement resting on a projection family reports one located Unsupported_Kd at the stored Type naming the family's
    // projection link, however many uses read it; each use's own record is derived from it (SPEC 23.1.2), never a Language error.
    [Fact]
    public void AFamilyRequirementRestsOnOneLocatedUnsupported()
    {
        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(Prelude + Need +
            "func inspect<U is OTree>(a: TreeNode<U>)\n    need(a@move)\nfunc again<U is Tree and Owned>(a: TreeNode<U>)\n    need(a@move)"));
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(("Unsupported_Kd", "Array<T" + Child65 + ">"), (record.Code, record.Text));
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Where(static x => x.ToString() == "need(a@move)").ToArray();
        Assert.Equal(2, calls.Length);
        Assert.All(calls, x => Assert.Equal(BindingState.Unresolved, c.Semantics.StateOf(x))); // Each rests on the site (CompleteDependent): a derived record.
    }

    // The ruling on the limit's answer (DECISIONS BU-22): a candidate whose Constraint reads a family answers Error resting on the site,
    // so the call rests on it and selects no other candidate.
    [Fact]
    public void ACallSelectionReadingAFamilyRestsOnItsSite()
    {
        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(Prelude +
            "func pick<T is Owned>(x: T, y: i32) -> i32\n    return 1\nfunc pick<T>(x: T, y: i64) -> i32\n    return 2\n" +
            "func inspect<U is OTree>(a: TreeNode<U>) -> i32\n    return pick(a@move, 1)"));
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(("Unsupported_Kd", "Array<T" + Child65 + ">"), (record.Code, record.Text));
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(static x => x.ToString().StartsWith("pick(", StringComparison.Ordinal));
        Assert.Equal(BindingState.Unresolved, c.Semantics.StateOf(call)); // It rests on the site and selects no candidate.
        Assert.Null(c.Semantics.CallOf(call));
    }

    // P < L < U < R (DECISIONS BU-22; PLAN G1930): a limit is a value of the proofs that combine it, the connectives, a clause list and a
    // candidate's applicability; only where the verdict is no longer combined and is L does it answer Error resting on the site, whose
    // one record a failing check takes (its own derived); an exact refutation or proof elsewhere decides. Readers that record their own
    // failure, such as a common Function conversion, rest on it too (SPEC 23.1.2). An unread family raises nothing. A mapping that forms no
    // Type under a binder's layer writes into no trial (u1, u2: the calls and the declarations in both orders): the limit has the stored
    // Type's one place whichever call walks the summary first.
    [Theory]
    [InlineData("a1", "func reject<T is not Owned>(x: T)\n    ()\nfunc inspect<U is OTree>(x: (TreeNode<U>, Text.FixedBuffer))\n    reject(x@move)", "")]
    [InlineData("a2", "func reject<T is not Owned>(x: T)\n    ()\nfunc inspect<U is OTree>(x: TreeNode<U>)\n    reject(x@move)", Site)]
    [InlineData("a3", Need + "func inspect<U is OTree>(x: (TreeNode<U>, Text.FixedBuffer))\n    need(x@move)", "NoApplicableOverload_Kd need(x@move)")]
    [InlineData("b1", "func pick<T is Owned>(x: T, y: i32) -> i32\n    return 1\nfunc pick<T>(x: T, y: i64) -> i32\n    return 2\nfunc inspect<U is OTree>(x: (TreeNode<U>, Text.FixedBuffer)) -> i32\n    return pick(x@move, 1)", "")]
    [InlineData("c1", "func need2<T is Owned and Copy>(x: T)\n    ()\nfunc inspect<U is OTree>(x: TreeNode<U>)\n    need2(x@move)", "NoApplicableOverload_Kd need2(x@move)")]
    [InlineData("c2", "func need3<T is Owned and Copy>(x: T)\n    ()\nfunc inspect<U is OTree>(x: TreeNode<U>)\n    need3(x@move)", "NoApplicableOverload_Kd need3(x@move)")]
    [InlineData("d1", "func needOr<T is Marker or Owned>(x: T)\n    ()\nfunc inspect<U is OTree>(x: TreeM<U>)\n    needOr(x@move)", "")]
    [InlineData("d2", "func needOr<T is Owned or Marker>(x: T)\n    ()\nfunc inspect<U is OTree>(x: TreeM<U>)\n    needOr(x@move)", "")]
    [InlineData("d4", "func needOr<T is Copy or Owned>(x: T)\n    ()\nfunc inspect<U is OTree>(x: TreeNode<U>)\n    needOr(x@move)", Site)]
    [InlineData("k1", Need + "func reject<T is not Owned>(x: T)\n    ()\nfunc inspect<U is OTree>(x: TreeNode<U>, y: (TreeNode<U>, Text.FixedBuffer))\n    reject(y@move)\n    need(x@move)", Site)]
    [InlineData("f1", "func identity<T>(value: T) -> T => value@move\nfunc inspect<U is OTree>(x: TreeNode<U>)\n    let f: (TreeNode<U>) -> TreeNode<U> = identity\n    ()", "")]
    [InlineData("f2", "func inspect<U is OTree>(x: TreeNode<U>)\n    let f: () -> () = func [x@move] () => ()\n    ()", Site)]
    [InlineData("g1", "func inspect<U is OTree>(x: TreeNode<U>)\n    let y = x@move\n    ()", "")]
    [InlineData("ot", "func need<T is Owned and Transferable>(x: T)\n    ()\nfunc inspect<U is OTree and Transferable>(x: TreeNode<U>)\n    need(x@move)", Site)]
    [InlineData("two", Need + "func inspect<U is OTree>(a: TreeNode<U>)\n    need(a@move)\nfunc again<U is Tree and Owned>(a: TreeNode<U>)\n    need(a@move)", Site)]
    [InlineData("u1", "func ask<T is Transferable>() -> i32\n    return 0\ncontract K\n    associate B\nstruct Q\n    Self is K\n    associate K.B is i32\nstruct Two<s/T, t/W>\n    s is owner or arc\n    T is ObjectPayload\n    let z: Option<s/Box<t{static}/Item>>\nstruct H<X is K>\n    let p: Two<arc/Item, X.(K).B>\nfunc q0() -> i32 => ask<H<Q>>()\nfunc q1() -> i32 => ask<H<Q>>()\nfunc q2() -> i32 => ask<Option<H<Q>>>()", "Unsupported_Kd Two<arc/Item, X.(K).B>")]
    [InlineData("u2", "func q2() -> i32 => ask<Option<H<Q>>>()\nfunc q1() -> i32 => ask<H<Q>>()\nfunc q0() -> i32 => ask<H<Q>>()\nstruct H<X is K>\n    let p: Two<arc/Item, X.(K).B>\nstruct Two<s/T, t/W>\n    s is owner or arc\n    T is ObjectPayload\n    let z: Option<s/Box<t{static}/Item>>\nstruct Q\n    Self is K\n    associate K.B is i32\ncontract K\n    associate B\nfunc ask<T is Transferable>() -> i32\n    return 0", "Unsupported_Kd Two<arc/Item, X.(K).B>")]
    public void ALimitIsSettledWhereItsVerdictIsNoLongerCombined(string id, string source, string records)
    {
        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(Prelude + source));
        var complete = c.Bind().IsComplete;
        c.Binding.ReportDiagnostics();
        Assert.Equal(records, string.Join(" | ", TestDiagnostics.Of(c).Select(static x => $"{x.Code} {x.Text}")));
        Assert.True(complete == (records.Length == 0), id);
    }

    // SPEC 23.1.1 (DECISIONS BU-76): a site a proof needed before Binding.Check's loop fails its Use in the prologue, and the loop
    // publishes and counts it once: Bind gives the issues and the count CheckBound gives on the same facts.
    [Fact]
    public void ASiteNeededBeforeTheLoopIsPublishedOnce()
    {
        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(Prelude + "func inspect<U is OTree>(x: TreeNode<U>)\n    let f: () -> () = func [x@move] () => ()\n    ()"));
        var bound = c.Bind();
        var issues = c.Binding.Issues.Select(static x => x.Code).ToArray();
        Assert.Single(issues, static x => x == DiagnosticCode.Unsupported_Kd);
        var again = c.Binding.CheckBound();
        Assert.Equal(issues, c.Binding.Issues.Select(static x => x.Code));
        Assert.Equal(again.InvalidCount, bound.InvalidCount);
    }

    // SPEC 15.2.3, 15.2.4, 8.3.2, 15.3.5 (PLAN G4267): what a source's conformance names is asked at an instance as the Type that it is there, so a premise that names it as a whole, a batch of
    // it or a view at the very Origin meets it, also where the binding comes back at the same subject, through a declaration's storage (`ring`) or a binding's own argument (`stage`), a longer one on the way that is not handed on (`menu`, `folder`) and a layer that a pair's target takes off (`pack`, `back`). An Owned source proves no Owned item, one that shows no Origin still refutes, and
    // below a binder's layer `rc` refutes and an object layer needs a complete payload.
    [Theory]
    [InlineData("peek-send-v", "func f(p: ref/Peek<Numbers>) => send(p)\n", "")]
    [InlineData("peek-send-i", "func f(p: ref/Peek<Handles>) => send(p)\n", "NoApplicableOverload_Kd")]
    [InlineData("mapped-send-i", "func f(p: ref/Peek<Mapped<Mapped<Handles>>>) => send(p)\n", "NoApplicableOverload_Kd")]
    [InlineData("generic-send-v", "func f<S is Source and Transferable>(p: ref/Peek<Mapped<S>>) -> ()\n    S.(Source).Item is Transferable\n    send(p)\n", "")]
    [InlineData("generic-send-i", "func f<S is Source and Transferable>(p: ref/Peek<Mapped<S>>) -> ()\n    send(p)\n", "UnprovenConstraint_Kd")]
    [InlineData("generic-need-v", "func f<S is Source and Owned>(p: ref/Peek<Mapped<S>>) -> ()\n    S.(Source).Item is Owned\n    need(p)\n", "")]
    [InlineData("generic-need-i", "func f<S is Source and Owned>(p: ref/Peek<Mapped<S>>) -> ()\n    need(p)\n", "UnprovenConstraint_Kd")]
    [InlineData("named-very-v", "func f<S is Source and Owned, R is Owned and Option<S.(Source).Item>>(p: ref/Peek<Mapped<S>>) => need(p)\n", "")]
    [InlineData("buffer-need-i", "struct Buffers {origin o}\n    Self is Source\n    associate Source.Item is Text.FixedBuffer{o}\n    var at: i32\nfunc f(p: ref/Peek<Mapped<Buffers{static}>>) => need(p)\n", "NoApplicableOverload_Kd")]
    [InlineData("batch-need-v", "func f<S is Batches and Owned>(p: ref/Peek<Chunked<S>>) => need(p)\n", "")]
    [InlineData("batch-need-i", "func f<S is Source and Owned>(p: ref/Peek<Chunked<S>>) => need(p)\n", "UnprovenConstraint_Kd")]
    [InlineData("view-need-v", "func f<V is Texts and Owned>(w: ref/Window<Framed<V>>{static}) => need(w)\n", "")]
    [InlineData("view-need-i", "func f<V is Lend and Owned>(w: ref/Window<Framed<V>>{static}) => need(w)\n", "UnprovenConstraint_Kd")]
    [InlineData("view-send-v", "func f<V is Lend and Transferable>(w: ref/Window<Framed<V>>) -> ()\n    V.(Lend).View{w.o} is Transferable\n    send(w)\n", "")]
    [InlineData("ring-need-v", "func f<V is Lend and Owned>(w: ref/Window<Ring<V>>{static}) -> ()\n    V.(Lend).View{static} is Owned\n    need(w)\n", "")]
    [InlineData("ring-need-i", "func f<V is Lend and Owned>(w: ref/Window<Ring<V>>{static}) => need(w)\n", "UnprovenConstraint_Kd")]
    [InlineData("stage-need-v", "struct Shelf<W is Lend, V is Lend> {origin a}\n    let shown: Array<W.(Lend).View{a}>\n    let one: Option<V.(Lend).View{a}>\nstruct Stage<V is Lend>\n    Self is Lend\n    associate Lend.View{origin a} is Shelf<Stage<V>, V>{a}\n    let inner: V\nfunc f<V is Lend and Owned>(w: ref/Window<Stage<V>>{static}) -> ()\n    V.(Lend).View{static} is Owned\n    need(w)\n", "")]
    [InlineData("menu-need-v", "struct Panel<W is Lend, V is Lend> {origin a}\n    let below: Array<W.(Lend).View{a}>\n    let item: Option<V.(Lend).View{a}>\nstruct Menu<V is Lend, From>\n    Self is Lend\n    associate Lend.View{origin a} is Panel<Menu<V, Option<V>>, V>{a}\n    let item: V\n    let from: From\nfunc f<V is Lend and Owned>(w: ref/Window<Menu<V, i32>>{static}) -> ()\n    V.(Lend).View{static} is Owned\n    need(w)\n", "")]
    [InlineData("menu-need-i", "struct Panel<W is Lend, V is Lend> {origin a}\n    let below: Array<W.(Lend).View{a}>\n    let item: Option<V.(Lend).View{a}>\nstruct Menu<V is Lend, From>\n    Self is Lend\n    associate Lend.View{origin a} is Panel<Menu<V, Option<V>>, V>{a}\n    let item: V\n    let from: From\nfunc f<V is Lend and Owned>(w: ref/Window<Menu<V, i32>>{static}) -> ()\n    need(w)\n", "UnprovenConstraint_Kd")]
    [InlineData("folder-need-v", "struct Panel<W is Lend, V is Lend> {origin a}\n    let below: Array<W.(Lend).View{a}>\n    let item: Option<V.(Lend).View{a}>\nstruct Folder<V is Lend>\n    Self is Lend\n    associate Lend.View{origin a} is Panel<File<Option<V>, V>, V>{a}\n    let item: V\nstruct File<From, V is Lend>\n    Self is Lend\n    associate Lend.View{origin a} is Panel<Folder<V>, V>{a}\n    let item: V\n    let from: From\nfunc f<V is Lend and Owned>(w: ref/Window<Folder<V>>{static}) -> ()\n    V.(Lend).View{static} is Owned\n    need(w)\n", "")]
    [InlineData("folder-need-i", "struct Panel<W is Lend, V is Lend> {origin a}\n    let below: Array<W.(Lend).View{a}>\n    let item: Option<V.(Lend).View{a}>\nstruct Folder<V is Lend>\n    Self is Lend\n    associate Lend.View{origin a} is Panel<File<Option<V>, V>, V>{a}\n    let item: V\nstruct File<From, V is Lend>\n    Self is Lend\n    associate Lend.View{origin a} is Panel<Folder<V>, V>{a}\n    let item: V\n    let from: From\nfunc f<V is Lend and Owned>(w: ref/Window<Folder<V>>{static}) -> ()\n    need(w)\n", "UnprovenConstraint_Kd")]
    [InlineData("pack-need-v", "contract Grp\n    associate Place\nstruct Hold<F is Grp>\n    public let next: Array<F.(Grp).Place>\nstruct Pack<s/K, A>\n    s is ref\n    K is Owned\n    Self is Grp\n    associate Grp.Place is Hold<Pack<ref{static}/K, ref{static}/K>>\n    let one: i32\nfunc f(n: ref/Hold<Pack<ref{static}/Part, i32>>) => need(n)\n", "")]
    [InlineData("back-need-v", "contract Grp\n    associate Place\nstruct Hold<F is Grp>\n    public let next: Array<F.(Grp).Place>\nstruct Turn<T is Owned>\n    Self is Grp\n    associate Grp.Place is Hold<Back<ref{static}/T>>\n    let one: i32\nstruct Back<s/K>\n    s is ref\n    K is Owned\n    Self is Grp\n    associate Grp.Place is Hold<Turn<K>>\n    let one: i32\nfunc f(n: ref/Hold<Back<ref{static}/Part>>) => need(n)\n", "")]
    [InlineData("layer-send-v", "func f(b: ref/Keeper<arc/Part, Small>{static}) => send(b)\n", "")]
    [InlineData("layer-send-i", "func f(b: ref/Keeper<rc/Part, Small>{static}) => send(b)\n", "NoApplicableOverload_Kd")]
    [InlineData("layer-open-send-i", "func f(b: ref/Keeper<arc/Part, Wide>{static}) => send(b)\n", "NoApplicableOverload_Kd")]
    [InlineData("layer-ref-send-v", "func f(x: ref/Part, b: ref/Keeper<ref{x}/Part, Wide>{x}) => send(b)\n", "")]
    [InlineData("sym-send-v", "func f<t/T>(b: ref/Keeper<t/T, Small>{static}) -> ()\n    t is arc or ref\n    T is ObjectPayload and Sealed and Transferable\n    send(b)\n", "")]
    [InlineData("sym-open-send-i", "func f<t/T>(b: ref/Keeper<t/T, Wide>{static}) -> ()\n    t is arc or ref\n    T is ObjectPayload and Sealed and Transferable\n    send(b)\n", "UnprovenConstraint_Kd")]
    [InlineData("sym-rc-send-i", "func f<t/T>(b: ref/Keeper<t/T, Small>{static}) -> ()\n    t is rc or ref\n    T is ObjectPayload and Sealed and Transferable\n    send(b)\n", "UnprovenConstraint_Kd")]
    public void AnInstanceReadsWhatItsSourceNames(string id, string program, string record)
        => Assert.Equal((id, record), (id, string.Join(" | ", CompilationTestHelper.RecordsAtLines(Sources + program + "()").Select(static x => x[..x.IndexOf(':', StringComparison.Ordinal)]))));

    // SPEC 8.3.3, 6.2 (DECISIONS BU-22, BU-128, R7-M233): a conformance binding that uses itself at a deeper instance grows a proof
    // without end at the use (the growth guard); the binding, which stores itself inline, has its own record, and a summary's walk reads
    // it as rejected (ProjectionOutcome.Failed): Error resting on that specification, never an expansion. A deeper instance of a
    // declaration reached through another conformance is a binding node read under its Subject and stays exact.
    [Theory]
    // O-639 (e) A4-2 (DECISIONS R7-M275, C4: a Failed specification publishes its rest to every reader): n1's Owned judgment reads W's
    // rejected binding as its limit, Error as n2's; no record moves (review-a4-2-r2 §3).
    [InlineData("n1", "func inspect(a: PH<W<i32>>)\n    need(a@move)", "PH<W<(X, X)>>", "Error")]
    [InlineData("n2", "struct S\n    let p: PH<W<i32>>\nfunc inspect(a: S)\n    need(a@move)", "PH<W<(X, X)>>", "Error")]
    [InlineData("x1", "struct S\n    let p: PH<W<i32>>\nfunc inspect(a: S)\n    need(a@move)", "PH<V<Option<X>>>", "Proven")]
    [InlineData("x2", "func inspect(a: PH<W<i32>>)\n    need(a@move)", "PH<V<Option<X>>>", "Proven")]
    public void AConformanceUsingItselfIsItsOwnRecord(string id, string use, string binding, string owned)
    {
        var c = CompilationTestHelper.ParseSuccess(Need + "contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\n" +
            "struct W<X>\n    Self is Has2\n    associate Has2.Out is " + binding + "\nstruct PH<T is Has2>\n    let v: T.(Has2).Out\n" + use);
        var complete = c.Bind().IsComplete;
        c.Binding.ReportDiagnostics();
        var records = TestDiagnostics.Of(c).Select(static x => $"{x.Code} {x.Text}").ToArray();
        var f = Function(c, "inspect");
        Assert.Equal(owned, c.Binding.ProveOwned(f.Parameters[0].Type.TypeOf()!, f).ToString());
        Assert.True(complete == (owned == "Proven"), id);
        Assert.Equal(!complete, records.Contains("InvalidInlineLayout_Kd Has2.Out is " + binding));
        Assert.DoesNotContain(records, static x => x.StartsWith("Unsupported_Kd", StringComparison.Ordinal));
    }

    // SPEC 8.2.3 Projections (revised (4)), 8.3.2, 8.9.1, 23.1.2 (O-639 (e) A4; DECISIONS R7-M233 as amended by A4, R7-C3 C3-1b; twins
    // `artifacts/units/o639-e/twins/a4`, labelled from SPEC before any run): Owned of W reads its field's projection through the route's
    // rows. A selected path's binding is the projection's Type whatever else that path fails, since the evidence never decides which Type a
    // projection is (SPEC 8.5.2, 8.2.3; owner O-1218 (A), PLAN G3496), so Owned of W is what its value proves, and each invalid program has
    // the records of the definition that fails: a4-inv (its missing `get`), a4-inv-inh (its Leaf clause, beside the path Leaf inherits from
    // Base) and a4-ord's colliding `K<T>` and `K<i32>`, which both bind Inner<i32>, in either clause order (a4-ord-r). A valid twin
    // (a4-inv-v) and a binding node read under its Subject (a4-node) are Proven too.
    [Theory]
    [InlineData("a4-inv", "contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\ncontract Mk\nstruct A\n    Self is Mk\nstruct Inner<T>\n    let t: T\nstruct S<T>\n    Self is C when T is Mk\n        associate C.Item is Inner<T>\nstruct W\n    let x: S<A>.(C).Item\n", "Proven", false)]
    [InlineData("a4-inv-v", "contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\ncontract Mk\nstruct A\n    Self is Mk\nstruct Inner<T>\n    let t: T\nstruct S<T>\n    Self is C when T is Mk\n        associate C.Item is Inner<T>\n    public func get(self: ref/Self) -> Inner<T> => $abort(\"x\")\nstruct W\n    let x: S<A>.(C).Item\n", "Proven", true)]
    [InlineData("a4-node", "contract Has\n    associate Out\ncontract K\n    associate B is Has\nstruct Src\n    Self is Has\n    associate Has.Out is i32\nstruct Q<Z is Has>\n    Self is K\n    associate K.B is Z\n    let z: Z\nstruct S<T is K>\n    let v: T.(K).B.(Has).Out\nstruct W\n    let s: S<Q<Src>>\n", "Proven", true)]
    [InlineData("a4-ord", "contract K<R>\n    associate X\n    func f(self: ref/Self, x: ref/R) -> Self.X\nstruct Inner<T>\n    let t: T\nstruct S<T>\n    Self is K<T>\n    associate K<T>.X is Inner<T>\n    Self is K<i32>\n    associate K<i32>.X is Inner<i32>\n    public func f(self: ref/Self, x: ref/i32) -> Inner<i32> => $abort(\"x\")\nstruct W\n    let x: S<i32>.(K<i32>).X\n", "Proven", false)]
    [InlineData("a4-ord-r", "contract K<R>\n    associate X\n    func f(self: ref/Self, x: ref/R) -> Self.X\nstruct Inner<T>\n    let t: T\nstruct S<T>\n    Self is K<i32>\n    associate K<i32>.X is Inner<i32>\n    Self is K<T>\n    associate K<T>.X is Inner<T>\n    public func f(self: ref/Self, x: ref/i32) -> Inner<i32> => $abort(\"x\")\nstruct W\n    let x: S<i32>.(K<i32>).X\n", "Proven", false)]
    [InlineData("a4-inv-inh", "contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nstruct Inner<T>\n    let t: T\nopen struct Base\n    Self is C\n    associate C.Item is Inner<i32>\n    public init() => ()\nstruct Leaf: Base\n    Self is C\n    associate C.Item is Inner<i32>\n    public func get(self: ref/Self) -> Inner<i32> => $abort(\"x\")\n    public init() => ()\nstruct W\n    let x: Leaf.(C).Item\n", "Proven", false)]
    public void OwnedReadsTheRoutesSelectedRow(string id, string program, string owned, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess(program + Need + "func inspect(w: W)\n    need(w@move)\n");
        Assert.True(c.Bind().IsComplete == valid, id);
        var f = Function(c, "inspect");
        Assert.Equal(owned, c.Binding.ProveOwned(f.Parameters[0].Type.TypeOf()!, f).ToString());
    }

    // SPEC 8.8.1, 8.8.2, 8.6.3, 8.7.3, 15.2.3 (DECISIONS R7-M233, design P'): a binding node's proofs read its path's D + P, and option 2 on
    // its own formal is decided by its reader at the Subject. r1p4 (V): D<t/Z> binds EP2<t/Z> and E<u/V> binds PK<D<u/V>>, each passing its
    // pair's original, so each node maps its part to its own formal's target untested and S decides at E<Y>, Y an owner Type: no record.
    // r1p, r1p2, r1p3 (V by SPEC): D's binding EP2<X> under `when X is ObjectPayload` is UnprovenConstraint_Kd where written (a Constraint on a pair's target reads no premise of its use),
    // a rejected binding its readers rest on, so the capture adds none. r4e (I): Q's specification E<Box<Z>> needs `Box<Z> is C`, Unknown
    // in Q (Z is not proven D there): its record. Q's node reads `Box<Z>.(C).X` as Box's head selects it (O-639 (e) A4: the route's row,
    // no longer a Deferred route), Z, so Owned of S<W> holds under `W is D and Owned` and need(s@move) adds no dependent record (DECISIONS
    // Q13: -1 on a rejected program; R7-M233's +1 withdrawn by A4).
    [Theory]
    [InlineData("r1p", ReaderPair + "struct EP2<s/T>\n    s is owner\n    T is Has\n    let v: T.(Has).Out\n" + WhenBinding + "struct S<Y is Has and ObjectPayload>\n    let p: PK<D<Y>>\n" + NeedsS, "UnprovenConstraint_Kd: associate K.B is EP2<X>")]
    [InlineData("r1p2", ReaderPair + "struct EP2<s/T>\n    s is owner\n    T is Has\n    let v: T.(Has).Out\n" + WhenBinding + WhenReader + NeedsS, "UnprovenConstraint_Kd: associate K.B is EP2<X>")]
    [InlineData("r1p3", ReaderPair + "struct EP2<s/T>\n    T is Has\n    let v: T.(Has).Out\n" + WhenBinding + WhenReader + NeedsS, "UnprovenConstraint_Kd: associate K.B is EP2<X>")]
    [InlineData("r1p4", ReaderPair + OriginalPairs + NeedsS, "")]
    [InlineData("r4e", DeferredRoute, "UnprovenConstraint_Kd: associate K.B is E<Box<Z>>")]
    public void ABindingNodeLeavesOptionTwoToItsReader(string id, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(id, program, records);

    // SPEC 15.3.5 Fixed points, 8.3.3 Finality (R7-C2e2 e2-5a): an instance family. R<T> stores S<R<Wrap<T>>> and S needs its argument
    // Owned. The stored instance is formed once, in R's formals under R's premises, never at an instance of R, so nothing grows: the
    // declaration is valid, used or not, and Binding judges a use without a limit (an expansion a later phase cannot represent is that
    // phase's located Unsupported_Kd at the use). Without the Owned premise the stored Types' own formation is unproven at the Field (SPEC
    // 15.2.3) and a use, which reads what R stores alone, adds no record; a recursion that does not grow (S<R<T>>) is judged the same way.
    [Theory]
    [InlineData("rf3o", "struct R<T is Owned>\n    let next: Array<S<R<Wrap<T>>>>\n", true, "", 0)]
    [InlineData("rf3o-nouse", "struct R<T is Owned>\n    let next: Array<S<R<Wrap<T>>>>\n", false, "", 0)]
    [InlineData("rf4o", "struct R<T is Owned>\n    let next: Array<S<R<Wrap<T>>>>\n    let other: Array<S<R<Pair2<T>>>>\n", true, "", 0)]
    [InlineData("rf-mut-o", "struct R<T is Owned>\n    let next: Array<S<Q<Wrap<T>>>>\nstruct Q<U is Owned>\n    let back: Array<S<R<U>>>\n", true, "", 0)]
    [InlineData("rf3", "struct R<T>\n    let next: Array<S<R<Wrap<T>>>>\n", true, "", 2)]
    [InlineData("rf3-nouse", "struct R<T>\n    let next: Array<S<R<Wrap<T>>>>\n", false, "", 2)]
    [InlineData("regular", "struct R<T is Owned>\n    let next: Array<S<R<T>>>\n", true, "", 0)]
    [InlineData("regular-n", "struct R<T>\n    let next: Array<S<R<T>>>\n", true, "", 2)]
    public void AnInstanceFamilyIsFormedOnce(string id, string declarations, bool use, string limits, int unproven)
    {
        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(Prelude + "struct S<U is Owned>\n    public var u: U\nstruct Wrap<A>\n    public var a: A\n" + declarations +
            "func needOwned<V is Owned>(v: ref/V)\n    ()\n" + (use ? "func use1(r: ref/R<i32>) -> ()\n    needOwned(r)\n" : string.Empty)));
        Assert.True(c.Bind().IsComplete == (limits.Length == 0 && unproven == 0), id);
        c.Binding.ReportDiagnostics();
        var records = TestDiagnostics.Of(c).ToArray();
        Assert.Equal(limits, string.Join(" | ", records.Where(static x => x.Code == "Unsupported_Kd").Select(static x => x.Text).Order(StringComparer.Ordinal)));
        Assert.Equal(unproven, records.Count(static x => x.Code == "UnprovenConstraint_Kd"));
        Assert.Equal(records.Length, records.Count(static x => x.Code is "Unsupported_Kd" or "UnprovenConstraint_Kd"));
    }

    // SPEC 23.1.2, 8.6.1 (R7-C2e2 e2-5a, the Middle's B3): one stored Type S2<R<Wrap<T>>, T> holds an instance family (U is Owned) and a
    // Proof that fails on its own (V is K without `T is K`, Unproven; or Wrap stating no K, Refuted over its declared head by the
    // owner's O-344 (a), UnsatisfiedConstraint_Kd). The failed Proof is an independent record at the
    // stored Type, kept beside the family, with a use or not, and in the controls without recursion; any other record is the use's,
    // resting on R's failed Field. The valid twin (T is K, Wrap is K) has no record: its use's instance is generated (R7-T1, the owner's
    // RQ12: the collector reads no storage verdict; before, the storage-nesting gap's located Unsupported_Kd at the use).
    [Theory]
    [InlineData("g-mix-n", "contract K\nstruct S2<U is Owned, V is K>\n    public var u: U\nstruct Wrap<A>\n    public var a: A\nstruct R<T is Owned>\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V is Owned>(v: ref/V)\n    ()\nfunc use1(r: ref/R<i32>) -> ()\n    needOwned(r)\npublic func main() => ()\n", 7, 2, 11)]
    [InlineData("g-mix2-n", "contract K\nstruct S2<U is Owned, V is K>\n    public var u: U\nstruct Wrap<A>\n    public var a: A\nstruct R<T is Owned>\n    let next: Array<S2<R<Wrap<T>>, Wrap<T>>>\nfunc needOwned<V is Owned>(v: ref/V)\n    ()\nfunc use1(r: ref/R<i32>) -> ()\n    needOwned(r)\npublic func main() => ()\n", 7, 2, 11, "UnsatisfiedConstraint_Kd")] // O-344 (a): Wrap states no K, so `Wrap<T> is K` is Refuted
    [InlineData("g-mix3-n", "contract K\nstruct S2<U is Owned, V is K>\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T is Owned>\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V is Owned>(v: ref/V)\n    ()\npublic func main() => ()\n", 8, 2, 0)]
    [InlineData("g-mix3-use-n", "contract K\nstruct S2<U is Owned, V is K>\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T is Owned>\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V is Owned>(v: ref/V)\n    ()\nfunc use1(r: ref/R<i32>) -> ()\n    needOwned(r)\npublic func main() => ()\n", 8, 2, 12)]
    [InlineData("g-mix-ctl-n", "contract K\nstruct S2<U is Owned, V is K>\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T is Owned>\n    let next: Array<S2<Wrap<T>, T>>\nfunc needOwned<V is Owned>(v: ref/V)\n    ()\npublic func main() => ()\n", 8, 2, 0)]
    [InlineData("g-mix-ctl0-n", "contract K\nstruct S2<U is Owned, V is K>\n    public var u: U\nstruct Wrap<A>\n    public var a: A\nstruct R<T is Owned>\n    let next: Array<S2<Wrap<T>, T>>\nfunc needOwned<V is Owned>(v: ref/V)\n    ()\npublic func main() => ()\n", 7, 2, 0)]
    [InlineData("g-mix-r", MixValid, 8, 0, 12)]
    public void AnIndependentRecordBesideAnInstanceFamilyIsKept(string id, string source, int stored, int unproven, int use, string code = "UnprovenConstraint_Kd")
    {
        var records = DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Line: source.AsSpan(0, x.Span!.Value.Start).Count('\n') + 1)).ToArray();
        Assert.Equal(unproven, records.Count(x => x == (code, stored)));
        Assert.All(records, x => Assert.True(x == (code, stored) || x.Line == use, $"{id}: {x.Code}@{x.Line}"));
        if (unproven == 0)
        {
            Assert.Empty(records);
        }
    }

    // R7-T1 (B's ruling 14, labelled V: SPEC 15.3.5, 8.6.1; IMPL 21.3.1; the Middle's RP17): the valid twin's use, needOwned over
    // R<Wrap<Wrap<i32>>>, whose storage passes Binding's bound behind Array, is generated and runs.
    [Fact]
    public void TheValidInstanceFamilyTwinExecutes() => ScalarEmissionTest.EmitFixture("ComponentSummaryMixValid", MixValid, string.Empty);

    // SPEC 8.3.3 Limits, 23.1.2 (R7-C2e2 e2-5a, DECISIONS BU-22): a work that reaches two located limits, a Tuple of two instances whose
    // summaries are each past the projection bound, rests on the least by key (the earlier stored Type), whichever Tuple order reads them
    // first (dev rested on the first one read, so the record moved with the order).
    [Fact]
    public void AWorkReachingTwoLimitsRestsOnTheLeastInEveryOrder()
    {
        var next = string.Concat(Enumerable.Repeat(".(Deep).Next", 64));
        var declarations = "contract Deep[70]: Owned\n    associate Next is Deep\ncontract Many\n    associate A1 is Deep\n    associate A2 is Deep\n" +
            $"struct Wide1<T is Many>\n    let field1: T.(Many).A1{next}\nstruct Wide2<T is Many>\n    let field2: T.(Many).A2{next}\n" + Need;
        Assert.Equal(Records("(Wide1<U>, Wide2<U>)"), Records("(Wide2<U>, Wide1<U>)"));
        Assert.Equal(["Unsupported_Kd T.(Many).A1" + next], Records("(Wide1<U>, Wide2<U>)"));

        string[] Records(string tuple)
        {
            var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(declarations + $"func inspect<U is Many and Owned>(x: {tuple})\n    need(x@move)\n"));
            Assert.False(c.Bind().IsComplete);
            c.Binding.ReportDiagnostics();
            return [.. TestDiagnostics.Of(c).Select(static x => x.Code + " " + x.Text)];
        }
    }

    // The closure of F5 (a) (DECISIONS BU-22): a projection of more than 64 steps (a conformance binding can lengthen a projection with
    // no projection link) makes its summary a site, which only yields the located Unsupported_Kd at its stored Type, never a verdict; a
    // shorter one is judged (each step is `Deep`, hence Owned, by SPEC 8.3.2's refinement row: R7-C2a1), and many short projections stay
    // exact.
    [Theory]
    [InlineData(64, 1, "Proven", "")]
    [InlineData(65, 1, "Error", "Unsupported_Kd")]
    [InlineData(1, 65, "Proven", "")]
    public void ProjectionsPastTheBoundAreASite(int steps, int fields, string owned, string record)
    {
        var source = new StringBuilder("contract Deep[70]: Owned\n    associate Next is Deep\ncontract Many\n");
        for (var i = 1; i <= fields; i++)
        {
            source.Append("    associate A").Append(i).Append(" is Deep\n");
        }

        source.Append("struct Wide<T is Many>\n");
        for (var i = 1; i <= fields; i++)
        {
            source.Append("    let field").Append(i).Append(": T.(Many).A").Append(i).Append(string.Concat(Enumerable.Repeat(".(Deep).Next", steps - 1))).Append('\n');
        }

        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(source + Need + "func inspect<U is Many and Owned>(x: Wide<U>)\n    need(x@move)"));
        Assert.Equal(record.Length == 0, c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var f = Function(c, "inspect");
        Assert.Equal(owned, c.Binding.ProveOwned(f.Parameters[0].Type.TypeOf()!, f).ToString());
        Assert.Equal(record, string.Join(" | ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // OQ-F5-3 (a), D5 (DECISIONS BU-22): Binding now accepts a value of a non-regular recursive Type where Owned is required, and check
    // meets the existing generation limits with it, as with any value of that Type (DECISIONS R5-M156): each call requesting an instance
    // over Chain<i32>, whose storage walk passes Binding's bound, is an instance (R7-T1, the owner's RQ12: the collector reads no storage
    // verdict; before, the storage-nesting gap, PLAN G128, PD30's (e) row), and the value's drop glue grows through its object handle,
    // Chain<(T, T)> at each step, so the collector stops it at the destroyed value after 16 generations (DECISIONS R5-M170); the
    // acceptance change adds no runtime form. Since the MIR decides acceptance (R6-check H5), A5's walk over the value meets its depth
    // bound at each call, a located OwnershipDepthLimit_Kd there (DECISIONS R4-M153), on this program that both sides reject (H3b). A value
    // moved into `need` is destroyed in need's instance, so the moved-out `c`'s Drop destroys nothing and asks no glue (PLAN G641); the
    // limit's record is where the value is destroyed: need's parameter, at `c`'s scope exit when it stays, at a local it is moved into.
    [Fact]
    public void ANewlyOwnedNonRegularValueMeetsTheGenerationLimits()
    {
        const string Chain = "struct Chain<T>\n    public let next: Option<obj/Chain<(T, T)>>\n    public init()\n        self.next = .None\n";
        var c = MinimalEmissionTest.Analyze(Chain + Need + "let c = Chain<i32>.init()\nneed(c@move)\nConsole.writeLine(\"chain\")");
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.Equal(
            "OwnershipDepthLimit_Kd Chain<i32>.init() | OwnershipDepthLimit_Kd need(c@move) | GenerationResourceLimit_Kd T",
            MinimalEmissionTest.Problems(c));
        var kept = MinimalEmissionTest.Analyze(Chain + "let c = Chain<i32>.init()\nConsole.writeLine(\"chain\")");
        Assert.True(kept.Binding.Result.IsComplete, Describe(kept));
        Assert.Equal(
            "OwnershipDepthLimit_Kd Chain<i32>.init() | GenerationResourceLimit_Kd let c = Chain<i32>.init()",
            MinimalEmissionTest.Problems(kept));
        var destroyed = MinimalEmissionTest.Analyze(Chain + "let c = Chain<i32>.init()\nlet d = c@move\nConsole.writeLine(\"chain\")");
        Assert.True(destroyed.Binding.Result.IsComplete, Describe(destroyed));
        Assert.Equal(
            "OwnershipDepthLimit_Kd Chain<i32>.init() | GenerationResourceLimit_Kd let d = c@move",
            MinimalEmissionTest.Problems(destroyed));
    }

    // Immutable after Bind and pooled: a warm rebind that solves the summaries again allocates nothing, a family's settled limit included.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("func f(a: Chain<i32>, b: Ping<i32>, c: Nest<i32>)\n    need(a@move)\n    need(b@move)\n    need(c@move)\nfunc g<U is OHas>(a: Fold<U>)\n    need(a@move)", true)]
    [InlineData("func f<U is OTree>(a: TreeNode<U>, b: TreeM<U>)\n    need(a@move)\n    need(b@move)", false)]
    public void AWarmRebindSolvesTheSummariesWithoutAllocating(string source, bool complete)
    {
        var c = CompilationTestHelper.ParseSuccess(ContractChain.Expand(Prelude + Need + source));
        Assert.Equal(complete, c.Binding.Bind(BindingMode.Final).IsComplete);
        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 8.3.2, 8.3.3 Limits (DECISIONS BU-22): an exact refutation in another operand decides, for a call's check, a function reference and a
    // conformance's verification; alone, the limit stays the stored Type's located Unsupported_Kd (the n twins). g207-conf2 is the refutation without
    // the limit.
    [InlineData("guard", "g207-call", SiteNodes + SiteCells + "func inspect<U is OTree>(x: TreeNode<U>)\n    two<TreeNode<U>, OnlyCopy<Plain>>(x@move)\n", "UnsatisfiedConstraint_Kd: two<TreeNode<U>, OnlyCopy<Plain>>(x@move) | ...")]
    [InlineData("guard", "g207-calln", SiteNodes + SiteCells + "func inspect<U is OTree>(x: TreeNode<U>)\n    two<TreeNode<U>, OnlyCopy<i32>>(x@move)\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g207-ref", SiteNodes + SiteCells + "func inspect<U is OTree>(x: TreeNode<U>)\n    let f: (TreeNode<U>) -> () = two<TreeNode<U>, OnlyCopy<Plain>>\n    ()\n", "UnsatisfiedConstraint_Kd: let f: (TreeNode<U>) -> () = two<TreeNode<U>, OnlyCopy<Plain>>")]
    [InlineData("guard", "g207-refn", SiteNodes + SiteCells + "func inspect<U is OTree>(x: TreeNode<U>)\n    let f: (TreeNode<U>) -> () = two<TreeNode<U>, OnlyCopy<i32>>\n    ()\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g207-conf", SiteNodes + SiteContract + "struct Y<U is OTree>\n    Self is V\n    associate V.A is TreeNode<U>\n    associate V.B is Plain\n", "UnsatisfiedConstraint_Kd: Self is V")]
    [InlineData("guard", "g207-conf2", SiteNodes + SiteContract + "struct Y<U is OTree>\n    Self is V\n    associate V.A is i32\n    associate V.B is Plain\n", "UnsatisfiedConstraint_Kd: *")]
    [InlineData("guard", "g207-confn", SiteNodes + SiteContract + "struct Y<U is OTree>\n    Self is V\n    associate V.A is TreeNode<U>\n    associate V.B is i32\n", "Unsupported_Kd: " + Kids)]

    // SPEC 8.3.2, 8.3.3 Limits, 8.6.1, 8.6.3, 8.8.2, 23.1.2 (R7-C5 r3; DECISIONS BU-22): a conformance's own parts are one judgment, so
    // their limits (the stored Type's located Unsupported_Kd) settle at its close, and an exact refutation in another part decides: through
    // an ancestor's verification (c5-anc-both, c5-anc-rev), a conditional's (c5-cond) and a requirement's compatibility (c5-eff); an
    // ancestor's Unknown stays the refinement's record (c5-anc-u). The ancestors' verifications are parts of the scope (R7-M258). An
    // intrinsic parent's conformance is the capability judgment (8.7.1) and records no limit of its own: the one limit is the refinement's, the
    // only record where nothing else fails (rev-own-v; rev-transferable-v, 15.2.4) and none beside a refutation (rev-own, rev-transferable).
    // Sealed reads no stored Type (8.7.2), so rev-sealed has no limit and rev-sealed-v is valid. An ancestor conformance that is no intrinsic
    // parent's is also its own judgment (8.6.1), whose limit is its record beside the refinement's
    // refutation (c5-anc-split, two ancestors deep c5-anc-deep, two ancestors each with its own limit c5-anc-two); alone, the limit's
    // (the -v rows; each ancestor's own in c5-anc-two-v). Beside a missing implementation the root fails in the pass's first run, before
    // its answers are verdicts, and is not verified again, so its ancestor's limit has no judgment: c5-anc-item is Explicit at its label
    // until PLAN G207 (b). A missing implementation is the conformance's own record (c5-item); a failed premise of the conforming scope
    // rests a verdict otherwise Proven (c5-prem2) and keeps an independent refutation (c5-prem). The V rows guard Proven. A Type over the
    // height limit formed in the verification is refused at once outside a capability work (RefuseHeight), so the site keeps the refusal's
    // own record, not the refutation (R7-M286's conjunction does not change it, run 12-11): c5-height is Explicit at its label until
    // Binding.TypeHeight's open issue (G1612); c5-height-v guards the limit. A part that is Unknown by itself decides before the limit
    // (8.3.3 Limits, PLAN G1930): c5-own, and c5-rest, whose `b` asks more than its requirement. Two limits are both said (c5-two, the second a
    // conformance's, PLAN G156: the program breaks no rule), and the limit decides over a part that rests on a failed input's Language record
    // alone (c5-rest-lim, PLAN G3496).
    [InlineData("guard", "c5-own", SiteNodes + SiteContract + "struct Y<U is OTree>\n    Self is V\n    associate V.A is TreeNode<U>\n    associate V.B is U\n", "UnprovenConstraint_Kd: Self is V")]
    [InlineData("guard", "c5-two", SiteNodes + "contract Bumps: ObjectPayload\n    func bump(self: objuniq/Self) -> ()\ncontract C2\n    associate A is Owned\n    associate X is Bumps\nstruct Y<U is OTree>\n    Self is C2\n    associate C2.A is TreeNode<U>\n    associate C2.X is Leaf\nopen struct Base\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: objuniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    Self is Bumps\n    public init() => ()\n", "Unsupported_Kd: " + Kids + " | Unsupported_Kd: Self is Bumps")]
    [InlineData("G3496", "c5-rest", SiteNodes + "contract IO\n    associate I\n    func i(self: ref/Self) -> Self.I\nstruct A\n    Self is IO\ncontract C\n    associate X\n    associate Z is Owned\n    func a(self: ref/Self) -> Self.X\n    func b<U>(self: ref/Self, u: ref/U) -> i32\nstruct D<W is OTree>\n    Self is C\n    associate C.X is i32\n    associate C.Z is TreeNode<W>\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n    public func b<U is Copy>(self: ref/Self, u: ref/U) -> i32\n        $abort(\"x\")\n", "MissingContractImplementation_Kd: Self is IO | UnprovenConstraint_Kd: Self is C")]
    [InlineData("G3496", "c5-rest-lim", SiteNodes + "contract IO\n    associate I\n    func i(self: ref/Self) -> Self.I\nstruct A\n    Self is IO\ncontract C\n    associate X\n    associate Z is Owned\n    func a(self: ref/Self) -> Self.X\n    func b<U>(self: ref/Self, u: ref/U) -> i32\nstruct D<W is OTree>\n    Self is C\n    associate C.X is i32\n    associate C.Z is TreeNode<W>\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n    public func b<U>(self: ref/Self, u: ref/U) -> i32\n        $abort(\"x\")\n", "Unsupported_Kd: " + Kids + " | MissingContractImplementation_Kd: Self is IO")]
    [InlineData("guard", "c5-anc-both", SiteNodes + SiteContract + "contract W: V\nstruct Y<U is OTree>\n    Self is W\n    associate V.A is TreeNode<U>\n    associate V.B is Plain\n", "UnsatisfiedConstraint_Kd: Self is W")]
    [InlineData("guard", "c5-anc-rev", SiteNodes + SiteContract + "contract VA\n    associate B is Copy\ncontract WB: VA\n    associate A is Owned\nstruct Y<U is OTree>\n    Self is WB\n    associate VA.B is Plain\n    associate WB.A is TreeNode<U>\n", "UnsatisfiedConstraint_Kd: Self is WB")]
    [InlineData("guard", "c5-anc-u", SiteContract + "contract W: V\nstruct Y<U>\n    Self is W\n    associate V.A is i32\n    associate V.B is U\n", "UnprovenConstraint_Kd: Self is W")]
    [InlineData("C5", "c5-anc-split", SiteNodes + SiteContract + "contract VA\n    associate A is Owned\ncontract WB: VA\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is WB\n    associate VA.A is TreeNode<U>\n    associate WB.B is Plain\n", "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is WB")]
    [InlineData("guard", "c5-anc-split-v", SiteNodes + SiteContract + "contract VA\n    associate A is Owned\ncontract WB: VA\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is WB\n    associate VA.A is TreeNode<U>\n    associate WB.B is i32\n", "Unsupported_Kd: " + Kids)]
    [InlineData("C5", "c5-anc-deep", SiteNodes + SiteContract + AncDeep + "    associate VB.B is Plain\n", "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is WC")]
    [InlineData("guard", "c5-anc-deep-v", SiteNodes + SiteContract + AncDeep + "    associate VB.B is i32\n", "Unsupported_Kd: " + Kids)]
    [InlineData("C5", "c5-anc-two", SiteNodes + SiteContract + AncTwo + "    associate W2.B is Plain\n", "Unsupported_Kd: " + Kids + " | Unsupported_Kd: " + Kids2 + " | UnsatisfiedConstraint_Kd: Self is W2")]
    [InlineData("C5", "c5-anc-two-v", SiteNodes + SiteContract + AncTwo + "    associate W2.B is i32\n", "Unsupported_Kd: " + Kids + " | Unsupported_Kd: " + Kids2)]
    [InlineData("G207", "c5-anc-item", SiteNodes + SiteContract + AncItem, "Unsupported_Kd: " + Kids + " | MissingContractImplementation_Kd: Self is WF", Explicit = true)]
    [InlineData("guard", "c5-anc-item-v", SiteNodes + SiteContract + AncItem + "    public func get(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "c5-anc-v", SiteNodes + SiteContract + "contract W: V\nstruct Y<U is OTree>\n    Self is W\n    associate V.A is i32\n    associate V.B is i32\n", "")]
    [InlineData("guard", "c5-cond", SiteNodes + SiteContract + "struct Y<U>\n    Self is V when U is OTree\n        associate V.A is TreeNode<U>\n        associate V.B is Plain\n", "UnsatisfiedConstraint_Kd: Self is V when U is OTree_70")]
    [InlineData("guard", "c5-cond-v", SiteNodes + SiteContract + "struct Y<U>\n    Self is V when U is OTree\n        associate V.A is i32\n        associate V.B is i32\n", "")]
    [InlineData("guard", "c5-v", SiteNodes + SiteContract + "struct Y<U is OTree>\n    Self is V\n    associate V.A is i32\n    associate V.B is i32\n", "")]
    [InlineData("guard", "c5-item-v", SiteNodes + SiteContract + "contract VF\n    associate A is Owned\n    func get(self: ref/Self) -> i32\nstruct Y<U is OTree>\n    Self is VF\n    associate VF.A is TreeNode<U>\n    public func get(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd: " + Kids)]
    [InlineData("C5", "rev-own", SiteNodes + SiteContract + "contract VO: Owned\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is VO\n    let n: TreeNode<U>\n    associate VO.B is Plain\n", "UnsatisfiedConstraint_Kd: Self is VO")]
    [InlineData("guard", "rev-own-v", SiteNodes + SiteContract + "contract VO: Owned\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is VO\n    let n: TreeNode<U>\n    associate VO.B is i32\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "rev-sealed", SiteNodes + SiteContract + "contract VO: Sealed\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is VO\n    let n: TreeNode<U>\n    associate VO.B is Plain\n", "UnsatisfiedConstraint_Kd: Self is VO")]
    [InlineData("guard", "rev-sealed-v", SiteNodes + SiteContract + "contract VO: Sealed\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is VO\n    let n: TreeNode<U>\n    associate VO.B is i32\n", "")]
    [InlineData("Q1687", "rev-transferable", SiteNodes + SiteContract + "contract VO: Transferable\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is VO\n    let n: TreeNode<U>\n    associate VO.B is Plain\n", "UnsatisfiedConstraint_Kd: Self is VO")]
    [InlineData("guard", "rev-transferable-v", SiteNodes + SiteContract + "contract VO: Transferable\n    associate B is Copy\nstruct Y<U is OTree>\n    Self is VO\n    let n: TreeNode<U>\n    associate VO.B is i32\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "c5-item", SiteNodes + SiteContract + "contract VF\n    associate A is Owned\n    func get(self: ref/Self) -> i32\nstruct Y<U is OTree>\n    Self is VF\n    associate VF.A is TreeNode<U>\n", "MissingContractImplementation_Kd: Self is VF")]
    [InlineData("guard", "c5-prem", SiteNodes + SiteContract + "struct Y<U is Option<U>>\n    Self is V\n    associate V.A is i32\n    associate V.B is Plain\n", "InvalidConstraint_Kd: struct Y<U is Option<U>> | UnsatisfiedConstraint_Kd: Self is V")]
    [InlineData("guard", "c5-prem2", SiteNodes + SiteContract + "struct Y<U is Option<U>>\n    Self is V\n    associate V.A is i32\n    associate V.B is i32\n", "InvalidConstraint_Kd: struct Y<U is Option<U>>")]
    [InlineData("G1612", "c5-height", SiteNodes + SiteContract + HeightW + "Plain\n", "UnsatisfiedConstraint_Kd: Self is HP", Explicit = true)]
    [InlineData("guard", "c5-height-v", SiteNodes + SiteContract + HeightW + "i32\n", "TypeHeightLimit_Kd: Self is HP")]

    // SPEC 8.7.3, 8.1.1: a Proven ObjectPayload makes the Type an owner Type, its own target (the owner row's `W` itself), so it fits `s is owner`
    // in a Field, a signature and a call's pair slot; a pair target under `t is owner` is one too; without the premise its Semantics is unknown.
    [InlineData("C6", "g201", OwnerPair + "struct DP<X is Has and ObjectPayload>\n    let e: EP<X>\n", "")]
    [InlineData("C6", "g201-param", OwnerPair + "func use<X is Has and ObjectPayload>(e: EP<X>)\n    ()\n", "")]
    [InlineData("C6", "g201-call", OwnerPair + "func take<s/T>(w: s/T, t: ref/T) -> ()\n    s is owner\n    T is Has\n    ()\nfunc use2<X is Has and ObjectPayload>(x: X, y: ref/X) -> ()\n    take(x@move, y)\n", "")]
    [InlineData("guard", "g201-pair", OwnerPair + "struct DQ<t/U>\n    t is owner\n    U is Has\n    let e: EP<U>\n", "")]
    [InlineData("guard", "g201n", OwnerPair + "struct DP<X is Has>\n    let e: EP<X>\n", "UnprovenConstraint_Kd: let e: EP<X>")]

    // SPEC 15.2.3, 8.7.2, 8.7.3, 8.1.1 owner row (DECISIONS BU-22's option 2 with R2-1's owner-known split, R7-C6 b): a pair argument its
    // premises prove owner (ObjectPayload, Sealed) is its own target, so Owned's summary maps a stored projection of the pair target exactly:
    // a formal asked from a call (c15) or first from D's assertion (c15d), a projection (c15p) and a pair target under `t is owner` (c13n);
    // an unproven mapped projection is the call's own record (c16). Where D's premises leave the outer Semantics unknown, D's Field is
    // rejected (c15w, c17), whoever asks Owned of D (c15mg, c15mng: a call inside D's member). c15mq4, asked by the
    // assertion itself, rests on the Field's record too (R7-E5 b2-sel; PLAN G1550).
    [InlineData("C6", "c15", StoredPair + Need + "struct DP2<X is Has and ObjectPayload>\n    let e: EP2<X>\nfunc inspect<U is Has and ObjectPayload and Owned>(d: DP2<U>)\n    U.(Has).Out is Owned\n    need(d@move)\n", "")]
    [InlineData("C6", "c15d", StoredPair + Need + "struct DP2<X is Has and ObjectPayload>\n    Self is Owned when X is Owned, X.(Has).Out is Owned\n    let e: EP2<X>\nfunc inspect<U is Has and ObjectPayload and Owned>(d: DP2<U>)\n    U.(Has).Out is Owned\n    need(d@move)\n", "")]
    [InlineData("C6", "c15s", StoredPair + Need + "struct DP2s<X is Has and Sealed>\n    let e: EP2<X>\nfunc inspects<U is Has and Sealed and Owned>(d: DP2s<U>)\n    U.(Has).Out is Owned\n    need(d@move)\n", "")]
    [InlineData("C6", "c15p", "contract Src\n    associate Item\n" + StoredPair + Need + "struct DP2p<X is Src>\n    X.(Src).Item is Has and ObjectPayload\n    let e: EP2<X.(Src).Item>\nfunc inspectp<U is Src and Owned>(d: DP2p<U>)\n    U.(Src).Item is Has and ObjectPayload and Owned\n    U.(Src).Item.(Has).Out is Owned\n    need(d@move)\n", "")]
    [InlineData("C6", "c13n", StoredPair + Need + "struct DQ2<t/U>\n    t is owner\n    U is Has\n    let e: EP2<U>\nfunc inspectq<V is Has and ObjectPayload and Owned>(d: DQ2<V>)\n    V.(Has).Out is Owned\n    need(d@move)\n", "")]
    [InlineData("C6", "c16", StoredPair + Need + "struct DP2<X is Has and ObjectPayload>\n    let e: EP2<X>\nfunc inspect<U is Has and ObjectPayload and Owned>(d: DP2<U>)\n    need(d@move)\n", "UnprovenConstraint_Kd: need(d@move)")]
    [InlineData("guard", "c15w", StoredPair + Need + "struct DP2w<X is Has>\n    Self is Owned when X is ObjectPayload and Owned, X.(Has).Out is Owned\n    let e: EP2<X>\nfunc inspectw<U is Has and ObjectPayload and Owned>(d: DP2w<U>)\n    U.(Has).Out is Owned\n    need(d@move)\n", "UnprovenConstraint_Kd: let e: EP2<X>")]
    [InlineData("guard", "c15mg", StoredPair + "group Kq\n    public func need<T is Owned>(x: T)\n        ()\nstruct DP2m<X is Has>\n    Self is Owned when X is ObjectPayload and Owned, X.(Has).Out is Owned\n    let e: EP2<X>\n    public func m(self: ref/Self, d: DP2m<X>) -> ()\n        X is ObjectPayload and Owned\n        X.(Has).Out is Owned\n        Kq.need(d@move)\n", "UnprovenConstraint_Kd: let e: EP2<X>")]
    [InlineData("guard", "c15mng", StoredPair + "group Kq\n    public func need<T is Owned>(x: T)\n        ()\nstruct DP2n<X is Has>\n    let e: EP2<X>\n    public func m(self: ref/Self, d: DP2n<X>) -> ()\n        X is ObjectPayload and Owned\n        X.(Has).Out is Owned\n        Kq.need(d@move)\n", "UnprovenConstraint_Kd: let e: EP2<X>")]
    [InlineData("guard", "c17", "contract Has\n    associate Out\n" + Need + "struct EP3<s/T>\n    T is Has\n    let v: T.(Has).Out\nstruct DP3<X is Has>\n    let e: EP3<X>\nfunc inspect3<U is Has>(d: DP3<U>)\n    U.(Has).Out is Owned\n    need(d@move)\n", "UnprovenConstraint_Kd: let e: EP3<X>")]
    [InlineData("guard", "c15mq4", StoredPair + "struct DP2m<X is Has>\n    Self is Owned when X is ObjectPayload and Owned, X.(Has).Out is Owned\n    let e: EP2<X>\n    public func m(self: ref/Self) -> () => ()\n", "UnprovenConstraint_Kd: let e: EP2<X>")]

    // SPEC 15.2.3, 8.3.2: `contract Deep: Owned` proves every step of a stored projection of the formal; without it the step is Unknown.
    [InlineData("C6", "g208-2", "contract Deep[70]: Owned\n    associate Next is Deep\n" + ManyWide + "    let field1: T.(Many).A1.(Deep).Next\n" + Need + InspectWide, "")]
    [InlineData("C6", "g208-8", "contract Deep[70]: Owned\n    associate Next is Deep\n" + ManyWide + "    let field1: T.(Many).A1.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next\n" + Need + InspectWide, "")]
    [InlineData("guard", "g208n", "contract Deep[70]\n    associate Next is Deep\n" + ManyWide + "    let field1: T.(Many).A1.(Deep).Next\n" + Need + InspectWide, "UnprovenConstraint_Kd: need(x@move)")]

    [InlineData("guard", "tw-veq80-inh", Pq + "contract Runner\n    func " + Run + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "open struct Y\n    Self is Runner\n    public init() => ()\n" + RunsY + "struct D: Y\n    public init() => ()\n", "")]
    [InlineData("guard", "rev-cfx-v", Pq + "contract Runner\n    func " + Run + Confined + "struct Y\n    Self is Runner\n" + RunsY, "")]
    [InlineData("guard", "rev-cfx-eq20", Pq + "contract Runner\n    func " + Run + "        T" + Next20 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n" + RunsY, "")]
    [InlineData("guard", "rev-cfx-eq40", Pq + "contract Runner\n    func " + Run + "        T" + Next40 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n" + RunsY, "")]
    [InlineData("guard", "ce-cfx-r", "contract Pq[80]\n    associate Next is Pq\n    associate Up\ncontract Runner\n    func " + Run + "struct Y\n    Self is Runner\n" + RunsY, "IncompatibleContractImplementation_Kd: Self is Runner")]

    // SPEC 8.3.2, 8.3.3 Limits and Finality, 23.1.1, 23.1.2 (G1585): a reader of a clause whose root's last verification rested on a limit
    // reads that limit, in either declaration order (-rev). Alone its failure is the limit's: g-nest-v, two steps down (g-two-v), through
    // the root's ancestor path (g-root-v), a Type use (g-use-v) and a Resource limit (g-nest-h); a disjunction with a Proven operand is Proven
    // (g-or-v). An exact refutation decides beside it, in the reader (g-indep-i) or in another declaration (g-sep-i), and beside an Error
    // reason of the read path, which is no L (g-ctx-i). Without a limit, a refuted root's reader may keep a dependent record (g-nest-r) and a
    // Proven root's is valid (g-nest-c). The root's limit includes its ancestors' (R7-M258): a reader of the root (g-anc-i) or of the ancestor
    // path (g-anc-i-ctx) reads it in either order (g-anc-i-rev), alone the limit's (g-anc-v); a declaration whose context failed after its
    // root's first completion requires no limit, and none is recorded (g-ctx-anc-i: a wildcard never admits one).
    [InlineData("guard", "g-nest-v", SiteNodes + SiteContract + LimitedZ + YReadsZ, "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-nest-v-rev", SiteNodes + SiteContract + YReadsZ + LimitedZ, "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-two-v", SiteNodes + SiteContract + LimitedZ + YReadsZ + WReadsY, "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-two-v-rev", SiteNodes + SiteContract + WReadsY + YReadsZ + LimitedZ, "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-root-v", SiteNodes + "contract V\n    associate A\ncontract V2: V\n    Self.(V).A is Owned\nstruct Z<U is OTree>\n    Self is V2\n    associate V.A is TreeNode<U>\n" + YReadsZ, "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-use-v", SiteNodes + SiteContract + LimitedZ + "struct H<T is V>\n    let t: i32\nstruct Y<U is OTree>\n    let h: H<Z<U>>\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-nest-h", HeightW + "i32\nstruct Pl\n    let x: i32\ncontract C\n    associate X is HP\nstruct Y\n    Self is C\n    associate C.X is W\n", "TypeHeightLimit_Kd: Self is HP")]
    [InlineData("guard", "g-or-v", SiteNodes + SiteContract + "contract W2\nstruct Z<U is OTree>\n    Self is V\n    Self is W2\n    associate V.A is TreeNode<U>\n    associate V.B is i32\ncontract C\n    associate X\n    Self.(C).X is V or W2\nstruct Y<U is OTree>\n    Self is C\n    associate C.X is Z<U>\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-indep-i", SiteNodes + SiteContract + LimitedZ + Y2ReadsZ, "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is C2")]
    [InlineData("guard", "g-indep-i-rev", SiteNodes + SiteContract + Y2ReadsZ + LimitedZ, "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is C2")]
    [InlineData("C5", "g-anc-i", SiteNodes + AncV + AncZ + Y2ReadsV2, "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is C2")]
    [InlineData("guard", "g-anc-i-rev", SiteNodes + AncV + Y2ReadsV2 + AncZ, "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is C2")]
    [InlineData("C5", "g-anc-i-ctx", SiteNodes + AncV + AncZ + Y2ReadsZ, "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is C2")]
    [InlineData("C5", "g-anc-v", SiteNodes + AncV + AncZ + "contract C2\n    associate X is V2\n    associate K is Copy\nstruct Y<U is OTree>\n    Self is C2\n    associate C2.X is Z<U>\n    associate C2.K is i32\n", "Unsupported_Kd: " + Kids)]
    [InlineData("guard", "g-ctx-anc-i", SiteNodes + AncV + "open struct Base<T is Copy>\n    public var count: i32 = 1\nstruct Z<U is OTree>: Base<Plain>\n    Self is V2\n    associate V.A is TreeNode<U>\n    public init() => ()\n" + Y2ReadsV2, "UnsatisfiedConstraint_Kd: struct Z<U is OTree_70>: Base<Plain> | ...")]
    [InlineData("guard", "g-sep-i", SiteNodes + SiteContract + LimitedZ + YReadsZ + "struct Q\n    Self is V\n    associate V.A is i32\n    associate V.B is Plain\n", "Unsupported_Kd: " + Kids + " | UnsatisfiedConstraint_Kd: Self is V")]
    // g-ctx-i: SPEC requires two records, the Unsat at Z's refuted base clause `Base<Plain>` (T = Plain is not Copy) and the Unsat at Y's
    // `Self is C2`, whose `K is Copy` (K = Plain) is refuted on its own (8.6.1). Z's root completes on the limit before its base fails, but Z
    // is then an invalid declaration, so `Z<U> is V` is Error in Z's own clause and in Y's read (8.3.1, 8.3.2): no L, and in C2's conjunction
    // that Error yields to the refutation (the owner's O-711 (A), PLAN G1928; before, InvalidConstraint_Kd, Q13 counted). Every other record
    // is implementation-defined (23.1.2); the base clause's pair of Unsat records is G1279's.
    [InlineData("guard", "g-ctx-i", SiteNodes + SiteContract + "open struct Base<T is Copy>\n    public var count: i32 = 1\nstruct Z<U is OTree>: Base<Plain>\n    Self is V\n    associate V.A is TreeNode<U>\n    associate V.B is i32\n    public init() => ()\n" + Y2ReadsZ, "UnsatisfiedConstraint_Kd: struct Z<U is OTree_70>: Base<Plain> | NoApplicableOverload_Kd: public init() => () | UnsatisfiedConstraint_Kd: Self is C2")]
    [InlineData("guard", "g-nest-r", SiteNodes + SiteContract + "struct Z<U is OTree>\n    Self is V\n    associate V.A is i32\n    associate V.B is Plain\n" + YReadsZ, "UnsatisfiedConstraint_Kd: Self is V | ...")]
    [InlineData("guard", "g-nest-c", SiteNodes + SiteContract + "struct Z<U is OTree>\n    Self is V\n    associate V.A is i32\n    associate V.B is i32\n" + YReadsZ, "")]
    public void LimitsAndStoredProjectionsHaveTheirVerdicts(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", ContractChain.Expand(program + "()"), records);

    // Rows of the theory above that take long, in a class, so a collection, of their own, which runs beside the others (LongestCollectionsFirst).
    public sealed class EffectBoundTests
    {
        [Theory]
        // SPEC 8.11.4, 8.3.3 Limits (R7-C5 CE; DECISIONS BU-22): the Callable effect bound is a proof part. Where the scope states no premise
        // with a covering receiver, an applying bound and a signature that can match, the miss is exact, with no limit read (rev-cfx,
        // rev-cfx-sig, rev-cfx-rcv: I); one that is stated is read at any depth, here 78 levels down, since the premises are one list that is
        // whole (DECISIONS Q104, Q-1666: tw-veq80, ce-b2-v with an abstract signature, c5-eff-v beside a Proven conjunct: V), and an exact refutation
        // elsewhere stands (c5-eff, I). rev-cfx-u is I by 8.2.3 (no premise relates U to T: ICI alone) and asserts that label, Explicit
        // until Binding.TypeIdentity publishes the fact that refutes U's class against T.(Pq).Up's past the cut (G1601): its ICI rested on
        // T.(Pq).Up's Limited reading, so C5-CE reports the limit's record alone by rule W. The V rows and ce-cfx-r (a complete closure) guard
        // Proven and Refuted.
        [InlineData("C5-CE", "rev-cfx", Pq + "contract Runner\n    func " + Run + "struct Y\n    Self is Runner\n" + RunsY, "IncompatibleContractImplementation_Kd: Self is Runner")]
        [InlineData("C5-CE", "rev-cfx-sig", Pq + "contract Runner\n    func " + RunTU + "        T.(Pq).Up is Callable<(i32) -> i32>\n        U is Callable<(i64) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n    public func " + RunTU + "        T.(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "        U is Callable<(i64) -> i32>\n" + Confined + "        return 1\n", "IncompatibleContractImplementation_Kd: Self is Runner")]
        [InlineData("C5-CE", "rev-cfx-rcv", Pq + "contract Runner\n    func " + RunTU + "        T.(Pq).Up is Callable<uniq, (i32) -> i32>\n        U is Callable<(i32) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n    public func " + RunTU + "        T.(Pq).Up is Callable<uniq, (i32) -> i32>\n" + Confined + "        U is Callable<(i32) -> i32>\n" + Confined + "        return 1\n", "IncompatibleContractImplementation_Kd: Self is Runner")]
        [InlineData("G1601", "rev-cfx-u", Pq + "contract Runner\n    func " + RunTU + "        T.(Pq).Up is Callable<(i32) -> i32>\n        U is Callable<(i32) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n    public func " + RunTU + "        T.(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "        U is Callable<(i32) -> i32>\n" + Confined + "        return 1\n", "IncompatibleContractImplementation_Kd: Self is Runner", Explicit = true)]
        [InlineData("C5-CE", "tw-veq80", Pq + "contract Runner\n    func " + Run + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n" + RunsY, "")]
        [InlineData("C5-CE", "ce-b2-v", Pq + "contract Runner\n    func run<T is Pq, S is Pq>(self: ref/Self, f: ref/T.(Pq).Up) -> i32\n        T.(Pq).Up is Callable<(S.(Pq).Up) -> i32>\n        T" + Next78 + ".(Pq).Up is Callable<(S" + Next78 + ".(Pq).Up) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n    public func run<T is Pq, S is Pq>(self: ref/Self, f: ref/T.(Pq).Up) -> i32\n        T.(Pq).Up is Callable<(S.(Pq).Up) -> i32>\n" + Confined + "        return 1\n", "")]
        [InlineData("C5-CE", "c5-eff-v", Pq + "contract Runner\n    associate B is Copy\n    func " + Run + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n    associate Runner.B is i32\n" + RunsY, "")]
        [InlineData("guard", "c5-eff", "struct Plain\n    let x: i32\n" + Pq + "contract Runner\n    associate B is Copy\n    func " + Run + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "struct Y\n    Self is Runner\n    associate Runner.B is Plain\n" + RunsY, "UnsatisfiedConstraint_Kd: Self is Runner")]

        // SPEC 8.3.3, 23.1.2 (R7-C5 r3; DECISIONS Q104, Q-1666): S's two paths read the same deep premise, Runner3's is proven, and Runner4's exact
        // refutation (B Plain) is its own record in either clause order. SPEC 8.6.2: D inherits what Y proves so (tw-veq80-inh).
        [InlineData("guard", "tw-two-c", "struct Plain\n    let x: i32\n" + Pq + "contract Runner3\n    associate B is Copy\n    func " + Run + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "contract Runner4\n    associate B is Copy\n    func walk" + OnUp + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "struct S\n    Self is Runner3\n    Self is Runner4\n    associate Runner3.B is i32\n    associate Runner4.B is Plain\n" + RunsY + "    public func walk" + OnUp + Confined + "        return 2\n", "UnsatisfiedConstraint_Kd: Self is Runner4")]
        [InlineData("guard", "tw-two-c2", "struct Plain\n    let x: i32\n" + Pq + "contract Runner3\n    associate B is Copy\n    func " + Run + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "contract Runner4\n    associate B is Copy\n    func walk" + OnUp + "        T" + Next78 + ".(Pq).Up is Callable<(i32) -> i32>\n" + Confined + "struct S\n    Self is Runner4\n    Self is Runner3\n    associate Runner3.B is i32\n    associate Runner4.B is Plain\n" + RunsY + "    public func walk" + OnUp + Confined + "        return 2\n", "UnsatisfiedConstraint_Kd: Self is Runner4")]
        public void LimitsAndStoredProjectionsHaveTheirVerdicts(string unit, string form, string program, string records)
            => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", ContractChain.Expand(program + "()"), records);
    }

    // A row's wildcards never admit a located Unsupported_Kd, which says the form is valid (SPEC 23.1.1); only an entry naming the code does.
    [Theory]
    [InlineData("*: " + Kids, false)]
    [InlineData("*: * | ...", false)]
    [InlineData("Unsupported_Kd: * | ...", true)]
    public void AWildcardNeverAdmitsAnUnsupportedRecord(string records, bool admitted)
    {
        const string Program = SiteNodes + SiteCells + "func inspect<U is OTree>(x: TreeNode<U>)\n    two<TreeNode<U>, OnlyCopy<i32>>(x@move)\n()";
        Assert.Equal(admitted, Record.Exception(() => CompilationTestHelper.AssertRecordsAtLines("wildcard", ContractChain.Expand(Program), records)) is null);
    }

    private static FunctionKoto Function(Compilation c, string name) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(f => f.Name == name);

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
