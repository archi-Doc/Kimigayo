// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>The premises of a Closure contract's call receiver (SPEC 15.6.4, 15.8.2, 15.6.1; PLAN G2022, G2021; DECISIONS R7-M324): its
/// environment as its body sees it, each held Closure's in turn, never the Closure Type a local opened into its own regions.</summary>
public sealed partial class RetentionTest
{
    // Holders of two related Origins (`==`, outlives, the converse) and one whose method returns its input during the receiver.
    private const string ReceiverHolders =
        "struct D {a, b}\n    Self is Copy\n    origin a == b\n" + HolderBody +
        "struct E {a, b}\n    Self is Copy\n    origin a outlives b\n" + HolderBody +
        "struct N {a, b}\n    Self is Copy\n    origin b outlives a\n" + HolderBody +
        "struct H {a}\n    Self is Copy\n    public let p: Option<ref/i32 during a>\n    public let v: i32\n    public init(p: Option<ref/i32 during a>, v: i32)\n" +
        "        self.p = p\n        self.v = v\n    public func pick(self: ref/Self during s, z: ref/i32 during a) -> ref/i32 during s => z\n";

    private const string HolderBody =
        "    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n" +
        "    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n";

    private const string OverD = "let t = D.init(p: .None, q: .None)\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    ";

    private const string OverH = "let h = H.init(p: .None, v: 1)\n    let k = func [h@ref] (z: ref/i32 during h.a) => h.pick(z)\n    ";

    // SPEC 15.6.4: the result keeps z (`1 Value`) wherever the environment's Type, as the body sees it, makes z's Origin outlive the result's:
    // by a captured holder's clause (`==`; a holder in a Tuple; one below a raw layer, whose regions no atom names), by a capture's borrow
    // layer with no clause (h.a outlives `h@ref`'s Origin, the result of `pick`), through a Closure the environment holds (`j` over k, by
    // value and over the borrow capture) and where a local that holds the Closure opened its Type again (a Tuple). A write follows the same
    // premises (`var s` keeps z, 15.8.2). N's converse clause keeps z too: `N.init(p: .None, q: .None)` leaves a with the one bound b, so t.a is read as
    // t.b, one Origin (15.3.6, No candidate; blind .85 to .94, 1225eh). The result keeps nothing of another argument (m).
    [Theory]
    [InlineData(OverD + "_ = k(y)", "result {0 Content, 1 Value}")]
    [InlineData(OverD + "let m = (k, 1)\n    _ = (m.0)(y)", "result {0 Content, 1 Value}")]
    [InlineData("let t = D.init(p: .None, q: .None)\n    let k = func [t] (z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => t.q\n    _ = k(y)", "result {0 Content, 1 Value}")]
    [InlineData(OverD + "let j = func [k] (z: ref/i32 during t.a) -> ref/i32 during t.b => k(z)\n    _ = j(y)", "result {0 Content, 1 Value} | result {0 Content, 1 Value}")]
    [InlineData("let t = D.init(p: .None, q: .None)\n    let s: ref/i32 during t.b = y\n    var k = func [t, var s] (z: ref/i32 during t.a) => s = z\n    k(y)", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("let x: i32 = 1\n    var d = E.init(p: .Some(x@ref), q: .Some(x@ref))\n    let g = (d, 1)\n    let k = func [g] (z: ref/i32 during d.a) -> ref/i32 during d.b => z\n    _ = k(x@ref)", "result {0 Content, 1 Value}")]
    [InlineData("var t = D.init(p: .None, q: .None)\n    let g = t@raw\n    let k = func [g] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    _ = k(y)", "result {1 Value}")]
    [InlineData(OverH + "_ = k(y)", "result {0 Content, 1 Value}")]
    [InlineData(OverH + "let j = func [k] (z: ref/i32 during h.a) => k(z)\n    _ = j(y)", "result {0 Content, 1 Value} | result {0 Content, 1 Value}")]
    [InlineData("let t = N.init(p: .None, q: .None)\n    let k = func [t] (z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => t.q\n    _ = k(y)", "result {0 Content, 1 Value}")]
    [InlineData("let t = N.init(p: .None, q: .None)\n    let k = func [t] (z: ref/i32 during t.a) -> Option<ref/i32 during t.b> => t.q\n    let j = func [k] (z: ref/i32 during t.a) => k(z)\n    _ = j(y)", "result {0 Content, 1 Value} | result {0 Content, 1 Value}")]
    [InlineData(OverD + "let j = func [k] (z: ref/i32 during t.a, m: ref/i32) -> ref/i32 during t.b => k(z)\n    _ = j(y, y)", "result {0 Content, 1 Value} | result {0 Content, 1 Value}")]
    public void AClosuresReceiverGivesItsEnvironmentsRelations(string body, string expected)
        => Assert.Equal(expected, string.Join(" | ", ValueCalls(Bind(ReceiverHolders + $"func f(y: ref/i32)\n    {body}\n"))));

    // A Closure contract states the premises of its environment alone (SPEC 15.6.4): no edge over no capture and over scalars, as a named
    // function's; for each captured holder one receiver edge per slot, its clause's two, and each slot's pair with its value, which is what its
    // row forms from D.init's regions (SPEC 15.3.6, No candidate): eight per holder, linear in the number of them, in one premise closure.
    // The Closure's own Type counts the fixed Origins of its call signature too, t0.a and t0.b, and a borrow of it needs them to outlive it
    // (SPEC 15.2.3, 15.6.1; DECISIONS R7-M595): one edge each, none for a scalar signature.
    [Fact]
    public void AClosureReceiversPremisesAreThoseOfItsEnvironment()
    {
        const string Scalars = "func pass(z: ref/i32) -> ref/i32 => z\nfunc f(y: ref/i32)\n    let n: i32 = 1\n    let k = ";
        Assert.Equal((1, 0), Work(Scalars + "pass\n"));
        Assert.Equal((1, 0), Work(Scalars + "func (z: ref/i32) -> ref/i32 => z\n"));
        Assert.Equal((1, 0), Work(Scalars + "func [n] (z: ref/i32) -> ref/i32 => z\n"));
        Assert.All([1, 2, 16], static size => Assert.Equal((1, (8 * size) + 2), Work(Over(size))));

        static string Over(int size)
        {
            var holders = string.Concat(Enumerable.Range(0, size).Select(static i => $"    let t{i} = D.init(p: .None, q: .None)\n"));
            var captures = string.Join(", ", Enumerable.Range(0, size).Select(static i => $"t{i}"));
            return ReceiverHolders + $"func f(y: ref/i32)\n{holders}    let k = func [{captures}] (z: ref/i32 during t0.a) -> ref/i32 during t0.b => z\n";
        }

        static (long Closures, long Edges) Work(string source)
        {
            var c = Bind(source + "    _ = k(y)\n");
            c.Types.ResetRetentions();
            var metrics = new OriginProofMetrics();
            c.Binding.OriginProofMetrics = metrics;
            Assert.Single(ValueCalls(c));
            return (metrics.Closures, metrics.Edges);
        }
    }
}
