// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// Whether an immutable static's stored Type is Transferable after the pass (TyCtxt.Transferable, SPEC 8.11.2, 15.2.4; G124 T0): the
// anchor's answers over the T group's shapes (artifacts/units/g124-t0/probes.txt), and EndProof's after-pass rule, which answers Error
// only over a recorded failure and Unknown for every other limit, publishing nothing.
public sealed partial class TyCtxtTest
{
    private const string TransferableStatics = """
        struct Item
            public var value: i32 = 7
        public open struct Base
            public var count: i32 = 0
        struct Cache<T>
            T is Owned
            public group S
                public let x: Option<T> = .None
        group Shared
            public let limit: i32 = 10
            public let name: string = "x"
            public let node: rc/Item = Kimi.Intrinsics.makeRc(Item.init())
            public let view: obj/Base = Base.init()@obj
            public let item: obj/Item = Item.init()@obj
            public let hook: () -> () = noop
            public let ints: Option<Array<i32>> = .None
            public let rcs: Option<Array<rc/Item>> = .None
            func noop() => ()
        """;

    private const string AfterPassSite =
        "contract Tree\n    associate Child is Tree\ncontract OTree: Tree, Owned, Transferable\n    Self.(Tree).Child is OTree\n" +
        "struct TreeNode<T>\n    T is Tree\n    let v: T\n    let kids: Array<TreeNode<T.(Tree).Child>>\n" +
        "struct Cache<T>\n    T is OTree\n    public group S\n        public let x: Option<TreeNode<T>> = .None\n";

    private const string AfterPassReentry =
        "contract Has2\n    associate Out\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n" +
        "    let v: T.(Has2).Out\nstruct S\n    let p: PH<W<i32>>\ngroup G\n    public let x: Option<S> = .None\n";

    private const string AfterPassLimit =
        "contract Bumps\n    func bump(self: uniq/Self) -> ()\nopen struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n" +
        "    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nstruct Box<T>\n    T is Bumps\n    var item: T\n" +
        "group G\n    public let x: Option<Box<Leaf>> = .None\n";

    // tScalar, tString, tRc, tBase, tFunction and tArray (SPEC 15.2.4: rc, a common Function Type and a base-object view refute; an
    // empty value exempts nothing); tGeneric's container anchor: Cache's `T is Owned` proves no Transferable, so its static is Unknown.
    [Theory]
    [InlineData("limit", ConstraintProof.Proven)]
    [InlineData("name", ConstraintProof.Proven)]
    [InlineData("node", ConstraintProof.Refuted)]
    [InlineData("view", ConstraintProof.Refuted)]
    [InlineData("item", ConstraintProof.Proven)]
    [InlineData("hook", ConstraintProof.Refuted)]
    [InlineData("ints", ConstraintProof.Proven)]
    [InlineData("rcs", ConstraintProof.Refuted)]
    [InlineData("x", ConstraintProof.Unknown)]
    public void AStaticIsTransferableByItsStoredType(string name, ConstraintProof expected)
    {
        var c = CompilationTestHelper.ParseSuccess(TransferableStatics);
        Assert.True(c.Bind().IsComplete, string.Join("\n", c.Binding.Issues.Select(static x => $"{x.Code}: {x.Node}")));
        Assert.Equal(expected, c.Types.Transferable(Static(c, name)));
    }

    // EndProof after the pass (prep §3.5, F C1): a summary site an in-pass judgment reached (each static's Owned check, SPEC 11.8) has
    // its located Unsupported_Kd at the stored Type, and the after-pass answer rests on it (RestsOnRecord over the site's Use): Error; a
    // summary resting on a stored Type whose conformance binding re-entered itself, which has its own record (SPEC 8.3.3, 6.2), answers
    // Error; so do a static whose declared Type failed (Q13 rule W: the dependent of its declaration's record) and a stored Type whose
    // instance rests on an inherited conformance limited by OCC-X, published at Leaf's base clause (SPEC 12.7, 23.1.1). No query adds a
    // record.
    [Theory]
    [InlineData(AfterPassSite, false, ConstraintProof.Error)]
    [InlineData(AfterPassReentry, false, ConstraintProof.Error)]
    [InlineData("group G\n    public let x: Missing = .None\n", false, ConstraintProof.Error)]
    [InlineData(AfterPassLimit, false, ConstraintProof.Error)]
    public void AnAfterPassAnswerRestsOnTheRecord(string source, bool complete, ConstraintProof expected)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        var bound = c.Bind().IsComplete;
        var issues = c.Binding.Issues.Select(static x => $"{x.Code}: {x.Node}").ToArray();
        Assert.True(complete == bound, string.Join("\n", issues));
        Assert.Equal(expected, c.Types.Transferable(Static(c, "x")));
        Assert.Equal(issues, c.Binding.Issues.Select(static x => $"{x.Code}: {x.Node}"));
    }

    // N4 (prep §4, M1): a warm rebind and A4's read of every static allocate nothing, the memo's new epoch included.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindAndItsTransferableReadsAllocateNothing()
    {
        var c = CompilationTestHelper.ParseSuccess(TransferableStatics);
        Assert.True(c.Bind().IsComplete);
        var statics = new[] { "limit", "name", "node", "view", "item", "hook", "ints", "rcs", "x" }.Select(x => Static(c, x)).ToArray();
        foreach (var symbol in statics)
        {
            _ = c.Types.Transferable(symbol);
        }

        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            foreach (var symbol in statics)
            {
                _ = c.Types.Transferable(symbol);
            }
        }));
    }

    private static BindingSymbol Static(Compilation c, string name)
        => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<PropertyKoto>().Single(x => x.NameKoto.IdentifierName == name).SymbolOf(c)!;
}
