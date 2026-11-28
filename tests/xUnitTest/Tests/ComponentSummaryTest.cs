// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>The per-declaration component summaries (SPEC 15.2.3, 15.3.5; docs/dev/DECISIONS.md BU-22): Owned of a nominal instance read
/// through its declaration's summary, never by instantiating storage; a projection family's or a limit's located Unsupported_Kd at its
/// stored Type. Rows follow the component-summary prototype's cases (draft/Sketches/A5 Step 2/ComponentSummaryPrototype.md), the Owned
/// column and Transferable's (SPEC 15.2.4, the G124 T0 prototype), each Transferable row with its Owned answer unchanged.</summary>
public class ComponentSummaryTest
{
    private const string SiteNodes = "contract Tree\n    associate Child is Tree\ncontract OTree: Tree, Owned\n    Self.(Tree).Child is OTree\nstruct TreeNode<T>\n    T is Tree\n    let v: T\n    let kids: Array<TreeNode<T.(Tree).Child>>\n";

    private const string SiteCells = "struct Plain\n    let x: i32\nstruct OnlyCopy<T>\n    T is Copy\nfunc two<A, B>(a: A) -> ()\n    A is Owned\n    ()\n";

    private const string SiteContract = "struct Plain\n    let x: i32\ncontract V\n    associate A is Owned\n    associate B is Copy\n";

    private const string OwnerPair = "contract Has\n    associate Out\nstruct EP<s/T>\n    s is owner\n    T is Has\n    let v: s/T\n";

    private const string ManyWide = "contract Many\n    associate A1 is Deep\nstruct Wide<T>\n    T is Many\n";

    private const string InspectWide = "func inspect<U>(x: Wide<U>)\n    U is Many and Owned\n    need(x@move)\n";

    private const string Prelude =
        "struct Item\n    let x: i32\nopen struct Base\n    let x: i32\nstruct Box<T>\n    let value: T\nstruct Holder\n    let item: rc/Item\n" +
        "struct Phantom<T>\nenum Msg\n    A(i32)\n    B(rc/Item)\nstruct Hook\n    let next: Option<obj/Hook>\n    let call: () -> ()\n" +
        "struct Node<T> {a}\n    let value: ref/T during a\n    let next: Option<rc/Node<T>{n}>\n        origin n.a == a\n" +
        "struct Linked<T>\n    let value: T\n    let next: Option<rc/Linked<T>>\nstruct Nest<T>\n    let value: T\n    let more: Array<Nest<(T, T)>>\n" +
        "struct Nest15<T>\n    let value: T\n    let next: Option<rc/Nest15<(T, T)>>\nstruct Chain<T>\n    let next: Option<obj/Chain<(T, T)>>\n" +
        "struct NodeFix<T>\n    let next: Option<obj/NodeFix<(i32, i32)>>\n" +
        "struct Ping<T>\n    let p: Option<obj/Pong<(T, i32)>>\nstruct Pong<T>\n    let q: Option<obj/Ping<Option<T>>>\n    let v: T\n" +
        "struct D1<T>\n    let d: D2<(T, T)>\nstruct D2<T>\n    let d: D3<(T, T)>\nstruct D3<T>\n    let d: D4<(T, T)>\nstruct D4<T>\n    let d: D5<(T, T)>\n" +
        "struct D5<T>\n    let d: D6<(T, T)>\nstruct D6<T>\n    let v: T\n" +
        "open struct Opn<T>\n    let v: T\nstruct Grow<T>\n    T is ObjectPayload\n    let o: obj/T\n    let g: Option<obj/Grow<Opn<T>>>\n" +
        "contract Has\n    associate Out\ncontract OHas: Has, Owned\n    Self.(Has).Out is Owned\n" +
        "struct Cfg\n    Self is Has\n    associate Has.Out is i32\n    let x: i32\n" +
        "struct Pair2<X>\n    let a: X\n    let b: X\n    Self is Has when X is Has\n        associate Has.Out is X.(Has).Out\n" +
        "struct PHold<T>\n    T is Has\n    let v: T.(Has).Out\nstruct Fold<T>\n    T is Has\n    let v: T.(Has).Out\n    let f: Option<obj/Fold<Pair2<T>>>\n" +
        "contract Tree\n    associate Child is Tree\ncontract OTree: Tree, Owned\n    Self.(Tree).Child is OTree\n" +
        "struct TreeNode<T>\n    T is Tree\n    let v: T\n    let kids: Array<TreeNode<T.(Tree).Child>>\n" +
        "contract Marker\n    associate M\n" +
        "struct TreeM<T>\n    T is Tree\n    Self is Marker\n    associate Marker.M is i32\n    let v: T\n    let kids: Array<TreeM<T.(Tree).Child>>\n" +
        "contract RHas\n    associate Out is RHas\n" +
        "struct P2<X>\n    let a: X\n    Self is RHas when X is RHas\n        associate RHas.Out is X.(RHas).Out.(RHas).Out\n" +
        "struct FoldR<T>\n    T is RHas\n    let v: T.(RHas).Out\n    let f: Option<obj/FoldR<P2<T>>>\n" +
        "contract Seq\n    associate Next is Seq\n    associate Elem\n" +
        "struct Walk<T>\n    T is Seq\n    let e: T.(Seq).Elem\n    let n: Option<obj/Walk<T.(Seq).Next>>\n" +
        "struct Owner<s/T>\n    s is owner\n    T is Has\n    let v: T.(Has).Out\nstruct Whole<s/T>\n    s is owner\n    T is Has\n    let e: Owner<s/T>\n";

    private const string Need = "func need<T>(x: T)\n    T is Owned\n    ()\n";

    // Transferable's object layers (SPEC 15.2.4): HoldObj's obj/T, a raw Field outside the exception, a Contract refining Transferable,
    // and E1-E6, a chain of six declarations each holding the previous one, so E6's layer is E1's mapped five times.
    private const string Layered =
        "struct HoldObj<T>\n    T is ObjectPayload\n    let o: Option<obj/T>\nstruct RawBox\n    let p: raw/i32\ncontract Portable: Transferable\n" +
        "struct E1<T>\n    T is ObjectPayload\n    let o: Option<obj/T>\nstruct E2<T>\n    T is ObjectPayload\n    let e: E1<T>\n" +
        "struct E3<T>\n    T is ObjectPayload\n    let e: E2<T>\nstruct E4<T>\n    T is ObjectPayload\n    let e: E3<T>\n" +
        "struct E5<T>\n    T is ObjectPayload\n    let e: E4<T>\nstruct E6<T>\n    T is ObjectPayload\n    let e: E5<T>\n";

    // The probes of prep §3.2 (artifacts/units/g124-t0/probes.txt), their `//` labels moved to the rows: Lay2 and Fwd2 passing its own
    // pair whole (sPair2), the object layer kinds (sLayerKinds), the three cases of the layer mapping (sLayerResolve, sPair3,
    // sPairUnformed), the shared site (Fwd8), a family's finite layers (aFamily2) and the exception by identity (eExempt, eExempt2, eUser).
    private const string SPair2 = """
        struct Item
            public var value: i32 = 7
        open struct Base
            public var value: i32 = 0
        struct Lay2<s/T>
            T is ObjectPayload
            let o: Option<obj/T>
        struct Fwd2<r/U>
            U is ObjectPayload
            let l: Lay2<r/U>
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/Lay2<Item>, b: ref/Lay2<Base>, c: ref/Fwd2<Item>, d: ref/Fwd2<Base>) -> ()
            need(a)
            need(b)
            need(c)
            need(d)
        func needO<V>(v: ref/V)
            V is Owned
            ()
        func use2(c: ref/Fwd2<Item>) -> ()
            needO(c)
        """;

    private const string SLayerKinds = """
        struct Item
            public var value: i32 = 7
        open struct Base
            public var value: i32 = 0
        func need2<V>(v: V)
            V is Transferable
            ()
        func use1(a: objref/Item, b: objref/Base, c: objuniq/Item, d: objuniq/Base) -> ()
            need2(a)
            need2(b)
            need2(c@move)
            need2(d@move)
        func use2(e: ref/[2 of rc/Item], f: ref/[2 of i32]) -> ()
            need2(e)
            need2(f)
        """;

    private const string SLayerResolve = """
        struct Item
            public var value: i32 = 7
        open struct Base
            public var value: i32 = 0
        contract Has
            associate Out
        struct CfgI
            Self is Has
            associate Has.Out is Item
        struct CfgB
            Self is Has
            associate Has.Out is Base
        struct Lay3<T>
            T is Has
            T.(Has).Out is ObjectPayload
            let o: Option<obj/T.(Has).Out>
        struct UseI
            let l: Lay3<CfgI>
        struct UseB
            let l: Lay3<CfgB>
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/UseI, b: ref/UseB, c: ref/Lay3<CfgI>, d: ref/Lay3<CfgB>) -> ()
            need(a)
            need(b)
            need(c)
            need(d)
        func needO<V>(v: ref/V)
            V is Owned
            ()
        func use2(a: ref/UseI, b: ref/UseB) -> ()
            needO(a)
            needO(b)
        """;

    // The Middle's ruling 3 (m-ruling-proto-q.md): a concrete-rooted projection resolving to a formal under an obj layer, Lay3's layer
    // mapped at Wrap<U> (SPEC 8.7.3: the formal's only evidence is a premise; SPEC 15.2.4: Res<Base>'s obj/Base is a base-object view).
    private const string SLayerFormal = """
        struct Item
            public var value: i32 = 7
        open struct Base
            public var value: i32 = 0
        contract Has
            associate Out
        struct Wrap<X>
            Self is Has
            associate Has.Out is X
        struct Lay3<T>
            T is Has
            T.(Has).Out is ObjectPayload
            let o: Option<obj/T.(Has).Out>
        struct Res<U>
            U is ObjectPayload
            let l: Lay3<Wrap<U>>
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/Res<Item>, b: ref/Res<Base>) -> ()
            need(a)
            need(b)
        func needO<V>(v: ref/V)
            V is Owned
            ()
        func use2(a: ref/Res<Item>, b: ref/Res<Base>) -> ()
            needO(a)
            needO(b)
        """;

    private const string SPair3 = """
        struct Item
            public var value: i32 = 7
        open struct Base
            public var value: i32 = 0
        contract Has
            associate Out
        struct CfgI
            Self is Has
            associate Has.Out is Item
        struct CfgB
            Self is Has
            associate Has.Out is Base
        struct Lay2<s/T>
            T is ObjectPayload
            let o: Option<obj/T>
        struct Fwd3<U>
            U is Has
            U.(Has).Out is ObjectPayload
            let l: Lay2<U.(Has).Out>
        struct Fwd4<r/U>
            U is ObjectPayload
            let l: Lay2<U>
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/Fwd3<CfgI>, b: ref/Fwd3<CfgB>, c: ref/Fwd4<Item>, d: ref/Fwd4<Base>) -> ()
            need(a)
            need(b)
            need(c)
            need(d)
        func needO<V>(v: ref/V)
            V is Owned
            ()
        func use2(a: ref/Fwd3<CfgB>, c: ref/Fwd4<Base>) -> ()
            needO(a)
            needO(c)
        """;

    private const string SPairUnformed = """
        struct Item
            public var value: i32 = 7
        contract Has
            associate Out
        struct CfgI
            Self is Has
            associate Has.Out is Item
        struct Lay2<s/T>
            T is ObjectPayload
            let o: Option<obj/T>
        struct Fwd5<U>
            U is Has
            let l: Lay2<U.(Has).Out>
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/Fwd5<CfgI>) -> ()
            need(a)
        func needO<V>(v: ref/V)
            V is Owned
            ()
        func use2(a: ref/Fwd5<CfgI>) -> ()
            needO(a)
        """;

    private const string Fwd8 = """
        struct Item
            public var value: i32 = 7
        contract Has
            associate Out
        struct CfgI
            Self is Has
            associate Has.Out is Item
        struct Lay4<s/T>
            T is ObjectPayload
            T is Has
            T.(Has).Out is ObjectPayload
            let o: Option<obj/T.(Has).Out>
        struct Fwd8<r/U>
            U is ObjectPayload
            U is Has
            U.(Has).Out is ObjectPayload
            let l: Lay4<U>
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/Fwd8<CfgI>) -> ()
            need(a)
        func needO<V>(v: ref/V)
            V is Owned
            ()
        func use2(a: ref/Fwd8<CfgI>) -> ()
            needO(a)
        """;

    private const string AFamily2 = """
        contract Tree
            Self is ObjectPayload
            associate Child is Tree
        contract STree: Tree, Transferable, Sealed
            Self.(Tree).Child is STree
        struct ONode<T>
            T is Tree
            let o: Option<obj/T>
            let kids: Array<ONode<T.(Tree).Child>>
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1<U>(x: ref/ONode<U>) -> ()
            U is STree
            need(x)
        func use2<U>(x: ref/ONode<U>) -> ()
            U is Tree and Transferable and Sealed
            need(x)
        """;

    private const string EExempt = """
        struct Item
            public var value: i32 = 7
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/ArrayIterator<i32>, b: ref/ArrayIterator<rc/Item>) -> ()
            need(a)
            need(b)
        func use2(a: ref/UniqSlice<i32>, b: ref/UniqSlice<rc/Item>) -> ()
            need(a)
            need(b)
        func use3(a: ref/Slice<i32>, b: ref/Slice<rc/Item>) -> ()
            need(a)
            need(b)
        func use4(a: ref/Dictionary<i32, i32>, b: ref/Dictionary<i32, rc/Item>) -> ()
            need(a)
            need(b)
        func use5(a: ref/DictionaryOwningIterator<i32, i32>, b: ref/DictionaryOwningIterator<i32, rc/Item>) -> ()
            need(a)
            need(b)
        """;

    private const string EExempt2 = """
        struct RawBox
            let p: raw/i32
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/RawBox, b: ref/Text.HeapBuffer) -> ()
            need(a)
            need(b)
        """;

    private const string EUser = """
        struct ArrayIterator<T>
            let p: raw/T
        func need<V>(v: ref/V)
            V is Transferable
            ()
        func use1(a: ref/ArrayIterator<i32>) -> ()
            need(a)
        """;

    // R7-C2e2 e2-5a's valid twin of an instance family beside a Proof (T is K, Wrap is K): no record (AnIndependentRecordBesideAnInstanceFamilyIsKept).
    private const string MixValid = "contract K\nstruct S2<U, V>\n    U is Owned\n    V is K\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T>\n    T is Owned\n    T is K\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V>(v: ref/V)\n    V is Owned\n    ()\nfunc use1(r: ref/R<Wrap<Wrap<i32>>>) -> ()\n    needOwned(r)\npublic func main() => ()\n";

    private const string Site = "Unsupported_Kd Array<TreeNode<T.(Tree).Child>>";

    // The prototype's id, the queried Type, its premises (U a Type parameter when they name it) and SPEC's Owned, with a projection
    // family's located U, read after a complete pass that recorded nothing, as Unknown (EndProof's after-pass rule, F C1). The Origin rows
    // name an input Origin `a` or prove `x.a == static`.
    [Theory]
    [InlineData("c1", "i32", "", ConstraintProof.Proven)]
    [InlineData("c2", "string", "", ConstraintProof.Proven)]
    [InlineData("c3", "rc/Item", "", ConstraintProof.Proven)]
    [InlineData("c5", "ref/i32 during static", "", ConstraintProof.Proven)]
    [InlineData("c6", "ref/i32 during a", "", ConstraintProof.Unknown)]
    [InlineData("c7", "arc/Holder", "", ConstraintProof.Proven)]
    [InlineData("c12", "raw/i32", "", ConstraintProof.Proven)]
    [InlineData("c18", "obj/Base", "", ConstraintProof.Proven)]
    [InlineData("c21", "obj/Holder", "", ConstraintProof.Proven)]
    [InlineData("c23", "Array<rc/Item>", "", ConstraintProof.Proven)]
    [InlineData("c24", "Dictionary<i32, rc/Item>", "", ConstraintProof.Proven)]
    [InlineData("c29", "[0 of rc/Item]", "", ConstraintProof.Proven)]
    [InlineData("c30", "Phantom<rc/Item>", "", ConstraintProof.Proven)]
    [InlineData("c31", "Phantom<ref/i32 during a>", "", ConstraintProof.Unknown)]
    [InlineData("c33", "Msg", "", ConstraintProof.Proven)]
    [InlineData("c34", "Hook", "", ConstraintProof.Proven)]
    [InlineData("c39", "Text.FixedBuffer during a", "", ConstraintProof.Refuted)]
    [InlineData("c40", "Box<Text.FixedBuffer during a>", "", ConstraintProof.Refuted)]
    [InlineData("c41", "Node<i32>", "origin x.a == static", ConstraintProof.Proven)]
    [InlineData("c42", "Node<i32>", "", ConstraintProof.Unknown)]
    [InlineData("r1", "Nest<i32>", "", ConstraintProof.Proven)]
    [InlineData("r1b", "Nest<Text.FixedBuffer during a>", "", ConstraintProof.Refuted)]
    [InlineData("r3", "Nest15<i32>", "", ConstraintProof.Proven)]
    [InlineData("r4", "Linked<i32>", "", ConstraintProof.Proven)]
    [InlineData("r5", "Chain<i32>", "", ConstraintProof.Proven)]
    [InlineData("r5b", "Chain<ref/i32 during a>", "", ConstraintProof.Unknown)]
    [InlineData("r6", "Chain<rc/Item>", "", ConstraintProof.Proven)]
    [InlineData("r7", "NodeFix<i32>", "", ConstraintProof.Proven)]
    [InlineData("r8", "Box<Box<i32>>", "", ConstraintProof.Proven)]
    [InlineData("r9", "Ping<i32>", "", ConstraintProof.Proven)]
    [InlineData("r10", "Ping<Text.FixedBuffer during a>", "", ConstraintProof.Refuted)]
    [InlineData("r11", "D1<Text.FixedBuffer during a>", "", ConstraintProof.Refuted)]
    [InlineData("r12", "Grow<Item>", "", ConstraintProof.Proven)]
    [InlineData("p1", "PHold<U>", "U is Has and Owned", ConstraintProof.Unknown)]
    [InlineData("p2", "PHold<U>", "U is OHas", ConstraintProof.Proven)]
    [InlineData("p5", "PHold<Cfg>", "", ConstraintProof.Proven)]
    [InlineData("p6", "Fold<U>", "U is OHas", ConstraintProof.Proven)]
    [InlineData("p6b", "Fold<U>", "U is Has and Owned", ConstraintProof.Unknown)] // Fold's summary keeps T.(Has).Out.
    [InlineData("p7", "Fold<Cfg>", "", ConstraintProof.Proven)]
    [InlineData("f1", "TreeNode<U>", "U is OTree", ConstraintProof.Unknown)]
    [InlineData("f2", "TreeNode<U>", "U is Tree and Owned", ConstraintProof.Unknown)]
    [InlineData("f5", "Walk<U>", "U is Seq and Owned", ConstraintProof.Unknown)]
    [InlineData("fa", "FoldR<U>", "U is RHas and Owned", ConstraintProof.Unknown)] // F-a: a conformance binding lengthens the projection.
    [InlineData("w1", "Whole<Cfg>", "", ConstraintProof.Proven)]
    public void OwnedFollowsTheDeclarationSummaries(string id, string type, string premises, ConstraintProof expected)
    {
        var generic = premises.Contains('U', StringComparison.Ordinal) ? "<U>" : string.Empty;
        var c = CompilationTestHelper.ParseSuccess(Prelude + $"func inspect{generic}(x: {type})\n    {(premises.Length == 0 ? "()" : premises + "\n    ()")}");
        Assert.True(c.Bind().IsComplete, id + ": " + Describe(c));
        var f = Function(c, "inspect");
        Assert.Equal(expected, c.Binding.ProveOwned(f.Parameters[0].Type.TypeOf()!, f));
    }

    // SPEC 15.2.4 (prep §4): Transferable through the same summaries, Owned beside it unchanged. rc, raw outside the exception, a common
    // Function Type and a base-object view refute, at any depth and in an empty value (c29); a borrow is Transferable whatever its Origin
    // (c6, c31, r5b); an object layer over a formal needs its target Sealed, which the premises give (l19) or leave Unknown (l18, Q1).
    [Theory]
    [InlineData("c1", "i32", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("c2", "string", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("c3", "rc/Item", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c5", "ref/i32 during static", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("c6", "ref/i32 during a", "", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("c7", "arc/Holder", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c12", "raw/i32", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c18", "obj/Base", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c20", "obj/Item", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("c21", "obj/Holder", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c23", "Array<rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c24", "Dictionary<i32, rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c29", "[0 of rc/Item]", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c30", "Phantom<rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c31", "Phantom<ref/i32 during a>", "", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("c33", "Msg", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c34", "Hook", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c39", "Text.FixedBuffer during a", "", ConstraintProof.Refuted, ConstraintProof.Refuted)]
    [InlineData("c40", "Box<Text.FixedBuffer during a>", "", ConstraintProof.Refuted, ConstraintProof.Refuted)]
    [InlineData("c41", "Node<i32>", "origin x.a == static", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("c42", "Node<i32>", "", ConstraintProof.Unknown, ConstraintProof.Refuted)]
    [InlineData("r1", "Nest<i32>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r3", "Nest15<i32>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("r4", "Linked<i32>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("r5", "Chain<i32>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r5b", "Chain<ref/i32 during a>", "", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("r6", "Chain<rc/Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("r9", "Ping<i32>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("r12", "Grow<Item>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("p5", "PHold<Cfg>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("w1", "Whole<Cfg>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("u2", "U", "U is Transferable", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("u4", "U", "U is not Transferable", ConstraintProof.Unknown, ConstraintProof.Refuted)]
    [InlineData("u6", "U", "U is Portable", ConstraintProof.Unknown, ConstraintProof.Proven)]
    [InlineData("l1", "HoldObj<Base>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("l2", "HoldObj<Item>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("l18", "HoldObj<U>", "U is ObjectPayload and Transferable and Owned", ConstraintProof.Proven, ConstraintProof.Unknown)]
    [InlineData("l19", "HoldObj<U>", "U is ObjectPayload and Transferable and Owned and Sealed", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("rb", "RawBox", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    [InlineData("e6", "E6<Item>", "", ConstraintProof.Proven, ConstraintProof.Proven)]
    [InlineData("e6b", "E6<Base>", "", ConstraintProof.Proven, ConstraintProof.Refuted)]
    public void TransferableFollowsTheDeclarationSummaries(string id, string type, string premises, ConstraintProof owned, ConstraintProof transferable)
    {
        var generic = premises.Contains('U', StringComparison.Ordinal) ? "<U>" : string.Empty;
        var c = CompilationTestHelper.ParseSuccess(Prelude + Layered + $"func inspect{generic}(x: {type})\n    {(premises.Length == 0 ? "()" : premises + "\n    ()")}");
        Assert.True(c.Bind().IsComplete, id + ": " + Describe(c));
        var f = Function(c, "inspect");
        var t = f.Parameters[0].Type.TypeOf()!;
        Assert.Equal((owned, transferable), (c.Binding.ProveOwned(t, f), c.Binding.ProveTransferable(t, c.Binding.ConstraintScope(f), f)));
    }

    // The probes' records (probes.txt's labels): a pair passed whole and its forwarding (sPair2, sPair3), each object layer kind
    // (sLayerKinds), a layer over a resolved projection (sLayerResolve; resolving to a formal, sLayerFormal), a shared site's one located Unsupported_Kd (Fwd8) and a
    // family's finite layers resting on its own (aFamily2), and the exception by declaration identity: the library's exempt declarations accept only Transferable elements (eExempt),
    // a user's raw Field and Text.HeapBuffer refute (eExempt2), and a user declaration of an exempt name is not exempt (eUser).
    [Theory]
    [InlineData("sPair2", SPair2, "NoApplicableOverload_Kd@16:5 | NoApplicableOverload_Kd@18:5")]
    [InlineData("sLayerKinds", SLayerKinds, "NoApplicableOverload_Kd@10:5 | NoApplicableOverload_Kd@12:5 | NoApplicableOverload_Kd@14:5")]
    [InlineData("sLayerResolve", SLayerResolve, "NoApplicableOverload_Kd@26:5 | NoApplicableOverload_Kd@28:5")]
    [InlineData("sLayerFormal", SLayerFormal, "NoApplicableOverload_Kd@22:5")]
    [InlineData("sPair3", SPair3, "NoApplicableOverload_Kd@28:5 | NoApplicableOverload_Kd@30:5")]
    [InlineData("Fwd8", Fwd8, "Unsupported_Kd@17:12")]
    [InlineData("aFamily2", AFamily2, "Unsupported_Kd@9:15")]
    [InlineData("eExempt", EExempt, "NoApplicableOverload_Kd@8:5 | NoApplicableOverload_Kd@11:5 | NoApplicableOverload_Kd@14:5 | NoApplicableOverload_Kd@17:5 | NoApplicableOverload_Kd@20:5")]
    [InlineData("eExempt2", EExempt2, "NoApplicableOverload_Kd@7:5 | NoApplicableOverload_Kd@8:5")]
    [InlineData("eUser", EUser, "NoApplicableOverload_Kd@7:5")]
    public void ATransferableProbeHasItsRecords(string id, string source, string expected)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete, id);
        Assert.Equal(expected, string.Join(" | ", Errors(c, source)));
    }

    // F N4 (prep §3.2): where a layer's mapping meets an unformed stored Type (sPairUnformed) or a shared site (Fwd8), Transferable
    // answers what Owned answers at the same use, both uses take the same records, and the others are the stored Type's.
    [Theory]
    [InlineData("sPairUnformed", SPairUnformed, 18, 23, "13:5 | 13:12")]
    [InlineData("Fwd8", Fwd8, 22, 27, "17:12")]
    public void TransferableAnswersAsOwnedAtAnUnformedOrSharedLayer(string id, string source, int need, int needO, string stored)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete, id);
        var errors = Errors(c, source);
        var f = Function(c, "use1");
        var t = f.Parameters[0].Type.TypeOf()!.Components[0];
        Assert.Equal(c.Binding.ProveOwned(t, f), c.Binding.ProveTransferable(t, c.Binding.ConstraintScope(f), f));
        Assert.Equal(At(need), At(needO));
        var others = errors.Where(x => !x.Contains($"@{need}:", StringComparison.Ordinal) && !x.Contains($"@{needO}:", StringComparison.Ordinal));
        Assert.Equal(stored, string.Join(" | ", others.Select(static x => x[(x.IndexOf('@') + 1)..])));

        string At(int line) => string.Join(" | ", errors.Where(x => x.Contains($"@{line}:", StringComparison.Ordinal)).Select(static x => x[..x.IndexOf('@')]));
    }

    // F5 (a): a requirement resting on a projection family reports one located Unsupported_Kd at the stored Type naming the family's
    // projection link, however many uses read it; each use's own record is derived from it (SPEC 23.1.2), never a Language error.
    [Fact]
    public void AFamilyRequirementRestsOnOneLocatedUnsupported()
    {
        var c = CompilationTestHelper.ParseSuccess(Prelude + Need +
            "func inspect<U>(a: TreeNode<U>)\n    U is OTree\n    need(a@move)\nfunc again<U>(a: TreeNode<U>)\n    U is Tree and Owned\n    need(a@move)");
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(("Unsupported_Kd", "Array<TreeNode<T.(Tree).Child>>"), (record.Code, record.Text));
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Where(static x => x.ToString() == "need(a@move)").ToArray();
        Assert.Equal(2, calls.Length);
        Assert.All(calls, x => Assert.Equal(BindingState.Unresolved, c.Semantics.StateOf(x))); // Each rests on the site (CompleteDependent): a derived record.
    }

    // The ruling on the limit's answer (DECISIONS BU-22): a candidate whose Constraint reads a family answers Error resting on the site,
    // so the call rests on it and selects no other candidate.
    [Fact]
    public void ACallSelectionReadingAFamilyRestsOnItsSite()
    {
        var c = CompilationTestHelper.ParseSuccess(Prelude +
            "func pick<T>(x: T, y: i32) -> i32\n    T is Owned\n    return 1\nfunc pick<T>(x: T, y: i64) -> i32\n    return 2\n" +
            "func inspect<U>(a: TreeNode<U>) -> i32\n    U is OTree\n    return pick(a@move, 1)");
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(("Unsupported_Kd", "Array<TreeNode<T.(Tree).Child>>"), (record.Code, record.Text));
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(static x => x.ToString().StartsWith("pick(", StringComparison.Ordinal));
        Assert.Equal(BindingState.Unresolved, c.Semantics.StateOf(call)); // It rests on the site and selects no candidate.
        Assert.Null(c.Semantics.CallOf(call));
    }

    // P < U < L < R < E (DECISIONS BU-22): a limit is a value of the proofs that combine it, the connectives, a clause list and a
    // candidate's applicability; only where the verdict is no longer combined and is L does it answer Error resting on the site, whose
    // one record a failing check takes (its own derived); an exact refutation or proof elsewhere decides. Readers that record their own
    // failure, such as a common Function conversion, rest on it too (SPEC 23.1.2). An unread family raises nothing.
    [Theory]
    [InlineData("a1", "func reject<T>(x: T)\n    T is not Owned\n    ()\nfunc inspect<U>(x: (TreeNode<U>, Text.FixedBuffer during a))\n    U is OTree\n    reject(x@move)", "")]
    [InlineData("a2", "func reject<T>(x: T)\n    T is not Owned\n    ()\nfunc inspect<U>(x: TreeNode<U>)\n    U is OTree\n    reject(x@move)", Site)]
    [InlineData("a3", Need + "func inspect<U>(x: (TreeNode<U>, Text.FixedBuffer during a))\n    U is OTree\n    need(x@move)", "NoApplicableOverload_Kd need(x@move)")]
    [InlineData("b1", "func pick<T>(x: T, y: i32) -> i32\n    T is Owned\n    return 1\nfunc pick<T>(x: T, y: i64) -> i32\n    return 2\nfunc inspect<U>(x: (TreeNode<U>, Text.FixedBuffer during a)) -> i32\n    U is OTree\n    return pick(x@move, 1)", "")]
    [InlineData("c1", "func need2<T>(x: T)\n    T is Owned and Copy\n    ()\nfunc inspect<U>(x: TreeNode<U>)\n    U is OTree\n    need2(x@move)", "NoApplicableOverload_Kd need2(x@move)")]
    [InlineData("c2", "func need3<T>(x: T)\n    T is Owned\n    T is Copy\n    ()\nfunc inspect<U>(x: TreeNode<U>)\n    U is OTree\n    need3(x@move)", "NoApplicableOverload_Kd need3(x@move)")]
    [InlineData("d1", "func needOr<T>(x: T)\n    T is Marker or Owned\n    ()\nfunc inspect<U>(x: TreeM<U>)\n    U is OTree\n    needOr(x@move)", "")]
    [InlineData("d2", "func needOr<T>(x: T)\n    T is Owned or Marker\n    ()\nfunc inspect<U>(x: TreeM<U>)\n    U is OTree\n    needOr(x@move)", "")]
    [InlineData("d4", "func needOr<T>(x: T)\n    T is Copy or Owned\n    ()\nfunc inspect<U>(x: TreeNode<U>)\n    U is OTree\n    needOr(x@move)", Site)]
    [InlineData("k1", Need + "func reject<T>(x: T)\n    T is not Owned\n    ()\nfunc inspect<U>(x: TreeNode<U>, y: (TreeNode<U>, Text.FixedBuffer during a))\n    U is OTree\n    reject(y@move)\n    need(x@move)", Site)]
    [InlineData("f1", "func identity<T>(value: T) -> T => value@move\nfunc inspect<U>(x: TreeNode<U>)\n    U is OTree\n    let f: (TreeNode<U>) -> TreeNode<U> = identity\n    ()", Site)]
    [InlineData("f2", "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    let f: () -> () = func [x@move] () => ()\n    ()", Site)]
    [InlineData("g1", "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    let y = x@move\n    ()", "")]
    [InlineData("h1", Need + "func inspect<U>(x: FoldR<U>)\n    U is RHas and Owned\n    need(x@move)", "Unsupported_Kd Option<obj/FoldR<P2<T>>>")]
    [InlineData("two", Need + "func inspect<U>(a: TreeNode<U>)\n    U is OTree\n    need(a@move)\nfunc again<U>(a: TreeNode<U>)\n    U is Tree and Owned\n    need(a@move)", Site)]
    public void ALimitIsSettledWhereItsVerdictIsNoLongerCombined(string id, string source, string records)
    {
        var c = CompilationTestHelper.ParseSuccess(Prelude + source);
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
        var c = CompilationTestHelper.ParseSuccess(Prelude + "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    let f: () -> () = func [x@move] () => ()\n    ()");
        var bound = c.Bind();
        var issues = c.Binding.Issues.Select(static x => x.Code).ToArray();
        Assert.Single(issues, static x => x == DiagnosticCode.Unsupported_Kd);
        var again = c.Binding.CheckBound();
        Assert.Equal(issues, c.Binding.Issues.Select(static x => x.Code));
        Assert.Equal(again.InvalidCount, bound.InvalidCount);
    }

    // SPEC 8.3.3 (DECISIONS BU-22): a conformance binding that uses itself at a deeper instance grows a proof without end, at the use
    // (the growth guard) and in a summary's walk (Error resting on the stored Type); the binding, which stores itself inline, has its own
    // record (SPEC 6.2, DECISIONS BU-128), and Binding ends. A deeper instance of a declaration reached through another conformance is no
    // such growth and stays exact.
    [Theory]
    [InlineData("n1", "func inspect(a: PH<W<i32>>)\n    need(a@move)", "PH<W<(X, X)>>", "Unknown")]
    [InlineData("n2", "struct S\n    let p: PH<W<i32>>\nfunc inspect(a: S)\n    need(a@move)", "PH<W<(X, X)>>", "Error")]
    [InlineData("x1", "struct S\n    let p: PH<W<i32>>\nfunc inspect(a: S)\n    need(a@move)", "PH<V<Option<X>>>", "Proven")]
    [InlineData("x2", "func inspect(a: PH<W<i32>>)\n    need(a@move)", "PH<V<Option<X>>>", "Proven")]
    public void AConformanceUsingItselfIsItsOwnRecord(string id, string use, string binding, string owned)
    {
        var c = CompilationTestHelper.ParseSuccess(Need + "contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\n" +
            "struct W<X>\n    Self is Has2\n    associate Has2.Out is " + binding + "\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\n" + use);
        var complete = c.Bind().IsComplete;
        c.Binding.ReportDiagnostics();
        var records = TestDiagnostics.Of(c).Select(static x => $"{x.Code} {x.Text}").ToArray();
        var f = Function(c, "inspect");
        Assert.Equal(owned, c.Binding.ProveOwned(f.Parameters[0].Type.TypeOf()!, f).ToString());
        Assert.True(complete == (owned == "Proven"), id);
        Assert.Equal(!complete, records.Contains("InvalidInlineLayout_Kd Has2.Out is " + binding));
        Assert.DoesNotContain(records, static x => x.StartsWith("Unsupported_Kd", StringComparison.Ordinal));
    }

    // SPEC 15.3.5 Fixed points, 8.3.3 Finality (R7-C2e2 e2-5a): an instance family. R<T> stores S<R<Wrap<T>>> and S needs its argument
    // Owned. The stored instance is formed once, in R's formals under R's premises, never at an instance of R, so nothing grows: the
    // declaration is valid, used or not, and Binding judges a use without a limit (an expansion a later phase cannot represent is that
    // phase's located Unsupported_Kd at the use). Without the Owned premise the stored Types' own formation is unproven (SPEC 15.2.3)
    // and Owned of an instance, which rests on it, is unproven at a use; a recursion that does not grow (S<R<T>>) is judged the same way.
    [Theory]
    [InlineData("rf3o", "struct R<T>\n    T is Owned\n    let next: Array<S<R<Wrap<T>>>>\n", true, "", 0)]
    [InlineData("rf3o-nouse", "struct R<T>\n    T is Owned\n    let next: Array<S<R<Wrap<T>>>>\n", false, "", 0)]
    [InlineData("rf4o", "struct R<T>\n    T is Owned\n    let next: Array<S<R<Wrap<T>>>>\n    let other: Array<S<R<Pair2<T>>>>\n", true, "", 0)]
    [InlineData("rf-mut-o", "struct R<T>\n    T is Owned\n    let next: Array<S<Q<Wrap<T>>>>\nstruct Q<U>\n    U is Owned\n    let back: Array<S<R<U>>>\n", true, "", 0)]
    [InlineData("rf3", "struct R<T>\n    let next: Array<S<R<Wrap<T>>>>\n", true, "", 3)]
    [InlineData("rf3-nouse", "struct R<T>\n    let next: Array<S<R<Wrap<T>>>>\n", false, "", 2)]
    [InlineData("regular", "struct R<T>\n    T is Owned\n    let next: Array<S<R<T>>>\n", true, "", 0)]
    [InlineData("regular-n", "struct R<T>\n    let next: Array<S<R<T>>>\n", true, "", 3)]
    public void AnInstanceFamilyIsFormedOnce(string id, string declarations, bool use, string limits, int unproven)
    {
        var c = CompilationTestHelper.ParseSuccess(Prelude + "struct S<U>\n    U is Owned\n    public var u: U\nstruct Wrap<A>\n    public var a: A\n" + declarations +
            "func needOwned<V>(v: ref/V)\n    V is Owned\n    ()\n" + (use ? "func use1(r: ref/R<i32>) -> ()\n    needOwned(r)\n" : string.Empty));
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
    [InlineData("g-mix-n", "contract K\nstruct S2<U, V>\n    U is Owned\n    V is K\n    public var u: U\nstruct Wrap<A>\n    public var a: A\nstruct R<T>\n    T is Owned\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V>(v: ref/V)\n    V is Owned\n    ()\nfunc use1(r: ref/R<i32>) -> ()\n    needOwned(r)\npublic func main() => ()\n", 10, 2, 15)]
    [InlineData("g-mix2-n", "contract K\nstruct S2<U, V>\n    U is Owned\n    V is K\n    public var u: U\nstruct Wrap<A>\n    public var a: A\nstruct R<T>\n    T is Owned\n    let next: Array<S2<R<Wrap<T>>, Wrap<T>>>\nfunc needOwned<V>(v: ref/V)\n    V is Owned\n    ()\nfunc use1(r: ref/R<i32>) -> ()\n    needOwned(r)\npublic func main() => ()\n", 10, 2, 15, "UnsatisfiedConstraint_Kd")] // O-344 (a): Wrap states no K, so `Wrap<T> is K` is Refuted
    [InlineData("g-mix3-n", "contract K\nstruct S2<U, V>\n    U is Owned\n    V is K\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T>\n    T is Owned\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V>(v: ref/V)\n    V is Owned\n    ()\npublic func main() => ()\n", 11, 2, 0)]
    [InlineData("g-mix3-use-n", "contract K\nstruct S2<U, V>\n    U is Owned\n    V is K\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T>\n    T is Owned\n    let next: Array<S2<R<Wrap<T>>, T>>\nfunc needOwned<V>(v: ref/V)\n    V is Owned\n    ()\nfunc use1(r: ref/R<i32>) -> ()\n    needOwned(r)\npublic func main() => ()\n", 11, 2, 16)]
    [InlineData("g-mix-ctl-n", "contract K\nstruct S2<U, V>\n    U is Owned\n    V is K\n    public var u: U\nstruct Wrap<A>\n    Self is K\n    public var a: A\nstruct R<T>\n    T is Owned\n    let next: Array<S2<Wrap<T>, T>>\nfunc needOwned<V>(v: ref/V)\n    V is Owned\n    ()\npublic func main() => ()\n", 11, 2, 0)]
    [InlineData("g-mix-ctl0-n", "contract K\nstruct S2<U, V>\n    U is Owned\n    V is K\n    public var u: U\nstruct Wrap<A>\n    public var a: A\nstruct R<T>\n    T is Owned\n    let next: Array<S2<Wrap<T>, T>>\nfunc needOwned<V>(v: ref/V)\n    V is Owned\n    ()\npublic func main() => ()\n", 10, 2, 0)]
    [InlineData("g-mix-r", MixValid, 12, 0, 17)]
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
        var declarations = "contract Deep: Owned\n    associate Next is Deep\ncontract Many\n    associate A1 is Deep\n    associate A2 is Deep\n" +
            $"struct Wide1<T>\n    T is Many\n    let field1: T.(Many).A1{next}\nstruct Wide2<T>\n    T is Many\n    let field2: T.(Many).A2{next}\n" + Need;
        Assert.Equal(Records("(Wide1<U>, Wide2<U>)"), Records("(Wide2<U>, Wide1<U>)"));
        Assert.Equal(["Unsupported_Kd T.(Many).A1" + next], Records("(Wide1<U>, Wide2<U>)"));

        string[] Records(string tuple)
        {
            var c = CompilationTestHelper.ParseSuccess(declarations + $"func inspect<U>(x: {tuple})\n    U is Many and Owned\n    need(x@move)\n");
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
        var source = new StringBuilder("contract Deep: Owned\n    associate Next is Deep\ncontract Many\n");
        for (var i = 1; i <= fields; i++)
        {
            source.Append("    associate A").Append(i).Append(" is Deep\n");
        }

        source.Append("struct Wide<T>\n    T is Many\n");
        for (var i = 1; i <= fields; i++)
        {
            source.Append("    let field").Append(i).Append(": T.(Many).A").Append(i).Append(string.Concat(Enumerable.Repeat(".(Deep).Next", steps - 1))).Append('\n');
        }

        var c = CompilationTestHelper.ParseSuccess(source + Need + "func inspect<U>(x: Wide<U>)\n    U is Many and Owned\n    need(x@move)");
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

    // Immutable after Bind and pooled: a warm rebind that solves the summaries again allocates nothing, a family's settled limit and
    // Transferable's mapped layers included.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("func f(a: Chain<i32>, b: Ping<i32>, c: Nest<i32>)\n    need(a@move)\n    need(b@move)\n    need(c@move)\nfunc g<U>(a: Fold<U>)\n    U is OHas\n    need(a@move)", true)]
    [InlineData("func f<U>(a: TreeNode<U>, b: Walk<U>)\n    U is OTree and Seq\n    need(a@move)\n    need(b@move)", false)]
    [InlineData("func needT<V>(v: V)\n    V is Transferable\n    ()\nfunc h(a: Chain<i32>, b: Ping<i32>, c: Grow<Item>)\n    needT(a@move)\n    needT(b@move)\n    need(c@move)", true)]
    public void AWarmRebindSolvesTheSummariesWithoutAllocating(string source, bool complete)
    {
        var c = CompilationTestHelper.ParseSuccess(Prelude + Need + source);
        Assert.Equal(complete, c.Binding.Bind(BindingMode.Final).IsComplete);
        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A unit other than
    // guard is the plan's unit that makes the row pass: the row is Explicit until that unit lands and removes the marker.
    [Theory]
    // SPEC 8.3.2, 8.3.3 Limits (DECISIONS BU-22): an exact refutation in another operand decides, for a call's check, a function reference and a
    // conformance's verification; alone, the limit stays the stored Type's located Unsupported_Kd (the n twins). g207-conf2 is the refutation without
    // the limit.
    [InlineData("guard", "g207-call", SiteNodes + SiteCells + "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    two<TreeNode<U>, OnlyCopy<Plain>>(x@move)\n", "UnsatisfiedConstraint_Kd: two<TreeNode<U>, OnlyCopy<Plain>>(x@move) | ...")]
    [InlineData("guard", "g207-calln", SiteNodes + SiteCells + "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    two<TreeNode<U>, OnlyCopy<i32>>(x@move)\n", "Unsupported_Kd: let kids: Array<TreeNode<T.(Tree).Child>>")]
    [InlineData("C5", "g207-ref", SiteNodes + SiteCells + "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    let f: (TreeNode<U>) -> () = two<TreeNode<U>, OnlyCopy<Plain>>\n    ()\n", "UnsatisfiedConstraint_Kd: let f: (TreeNode<U>) -> () = two<TreeNode<U>, OnlyCopy<Plain>>", Explicit = true)]
    [InlineData("guard", "g207-refn", SiteNodes + SiteCells + "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    let f: (TreeNode<U>) -> () = two<TreeNode<U>, OnlyCopy<i32>>\n    ()\n", "Unsupported_Kd: let kids: Array<TreeNode<T.(Tree).Child>>")]
    [InlineData("C5", "g207-conf", SiteNodes + SiteContract + "struct Y<U>\n    U is OTree\n    Self is V\n    associate V.A is TreeNode<U>\n    associate V.B is Plain\n", "UnsatisfiedConstraint_Kd: *", Explicit = true)]
    [InlineData("guard", "g207-conf2", SiteNodes + SiteContract + "struct Y<U>\n    U is OTree\n    Self is V\n    associate V.A is i32\n    associate V.B is Plain\n", "UnsatisfiedConstraint_Kd: *")]
    [InlineData("guard", "g207-confn", SiteNodes + SiteContract + "struct Y<U>\n    U is OTree\n    Self is V\n    associate V.A is TreeNode<U>\n    associate V.B is i32\n", "Unsupported_Kd: let kids: Array<TreeNode<T.(Tree).Child>>")]

    // SPEC 8.7.3, 8.1.1: a Proven ObjectPayload makes the Type an owner Type, so it fits `s is owner`; without the premise its Semantics is unknown.
    [InlineData("C6", "g201", OwnerPair + "struct DP<X>\n    X is Has and ObjectPayload\n    let e: EP<X>\n", "", Explicit = true)]
    [InlineData("guard", "g201n", OwnerPair + "struct DP<X>\n    X is Has\n    let e: EP<X>\n", "UnprovenConstraint_Kd: let e: EP<X>")]

    // SPEC 15.2.3, 8.3.2: `contract Deep: Owned` proves every step of a stored projection of the formal; without it the step is Unknown.
    [InlineData("C6", "g208-2", "contract Deep: Owned\n    associate Next is Deep\n" + ManyWide + "    let field1: T.(Many).A1.(Deep).Next\n" + Need + InspectWide, "")]
    [InlineData("C6", "g208-8", "contract Deep: Owned\n    associate Next is Deep\n" + ManyWide + "    let field1: T.(Many).A1.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next.(Deep).Next\n" + Need + InspectWide, "")]
    [InlineData("guard", "g208n", "contract Deep\n    associate Next is Deep\n" + ManyWide + "    let field1: T.(Many).A1.(Deep).Next\n" + Need + InspectWide, "UnprovenConstraint_Kd: need(x@move)")]
    public void LimitsAndStoredProjectionsHaveTheirVerdicts(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // A row's wildcards never admit a located Unsupported_Kd, which says the form is valid (SPEC 23.1.1); only an entry naming the code does.
    [Theory]
    [InlineData("*: let kids: Array<TreeNode<T.(Tree).Child>>", false)]
    [InlineData("*: * | ...", false)]
    [InlineData("Unsupported_Kd: * | ...", true)]
    public void AWildcardNeverAdmitsAnUnsupportedRecord(string records, bool admitted)
    {
        const string Program = SiteNodes + SiteCells + "func inspect<U>(x: TreeNode<U>)\n    U is OTree\n    two<TreeNode<U>, OnlyCopy<i32>>(x@move)\n()";
        Assert.Equal(admitted, Record.Exception(() => CompilationTestHelper.AssertRecordsAtLines("wildcard", Program, records)) is null);
    }

    private static FunctionKoto Function(Compilation c, string name) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(f => f.Name == name);

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));

    // A bound source's Error records as Code@line:column, in source order.
    private static string[] Errors(Compilation c, string source)
    {
        c.Binding.ReportDiagnostics();
        return TestDiagnostics.ErrorSites(c, source).Split(" | ");
    }
}
