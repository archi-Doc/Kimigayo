// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.5 with 8.15.2 (PLAN G2431): the fact of a contract is judged in each whole Semantics case of the pair binders in the
// declaration's scope, and one failing case is an error: a layer exclusive in one case only, an input that lends in some cases only.
public partial class OwnedDefaultTest
{
    // An owning raw layer behind an rc handle (k lends past a shared layer, its storage the payload's) and a Type that owns one beside a
    // borrow; Src names an associated Type.
    private const string CaseCells = "struct Q0\n    internal let cellar: raw/u8 during self\nstruct Cel {a}\n    internal let cellar: raw/u8 during self\n    internal let first: ref/i32 during a\n" +
        "contract Src\n    associate Item\n    func get(self: uniq/Self) -> Self.Item\n";

    // The re-scope's twins (gate155/rescope/p, rescope-attack/p): each I program refused in its failing case, each V twin accepted; the
    // binders in both orders, the layer written, through an identity and through an associated Type.
    [Theory]
    [InlineData("pos-ru-i", "func p<s/T>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, z: ref/(ref/i32 during a) during u) -> s/(ref/i32 during a) during u\n    s is ref or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd s/(ref/i32 during a) during u <- (rc/Q0, ref/i32 during static)")] // re-scope section 4: the layer is exclusive where s is uniq alone, and k alone lends it there
    [InlineData("pos-r-v", "func p<s/T>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, z: ref/(ref/i32 during a) during u) -> s/(ref/i32 during a) during u\n    s is ref\n    return $abort(\"x\")\n", "")] // its one case shows no exclusive layer
    [InlineData("k-ru-i", "func p<s/T>(k: s/(Cel during a) during u, t: ref/T during v) -> uniq/(ref/i32 during a) during u\n    s is ref or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- s/(Cel during a) during u")] // 15.5's `slot` where s is ref
    [InlineData("k-u-v", "func p<s/T>(k: s/(Cel during a) during u, t: ref/T during v) -> uniq/(ref/i32 during a) during u\n    s is uniq\n    return $abort(\"x\")\n", "")] // 15.5's slotUniq
    [InlineData("slot-pair-i", "func p<s/T>(k: (rc/Q0, ref/i32 during static), w: uniq/(s/T during b) during u) -> ()\n    s is ref or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(s/T during b) during u <- (rc/Q0, ref/i32 during static)")] // 15.5's `clear` where s is uniq
    [InlineData("slot-any-i", "func p<s/T>(k: (rc/Q0, ref/i32 during static), w: uniq/(s/T) during u) -> ()\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(s/T) during u <- (rc/Q0, ref/i32 during static)")] // no clause: all nine Semantics are admitted
    [InlineData("two-i", "func p<s/T, q/U>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, w1: s/(ref/i32 during a) during u, w2: q/(ref/i32 during a) during u, t2: ref/U during v) -> uniq/(ref/i32 during a) during u\n    s is owner or uniq\n    q is owner or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- (rc/Q0, ref/i32 during static)")] // where s and q are owner no input but k lends
    [InlineData("two-i-order", "func p<q/U, s/T>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, w2: q/(ref/i32 during a) during u, w1: s/(ref/i32 during a) during u, t2: ref/U during v) -> uniq/(ref/i32 during a) during u\n    q is owner or uniq\n    s is owner or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- (rc/Q0, ref/i32 during static)")] // the binders in the other order
    [InlineData("two-v", "func p<s/T, q/U>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, w1: s/(ref/i32 during a) during u, w2: q/(ref/i32 during a) during u, t2: ref/U during v, w: uniq/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u\n    s is owner or uniq\n    q is owner or uniq\n    return $abort(\"x\")\n", "")] // w lends in every case
    [InlineData("req-i", "contract Lends\n    func lend<s/T>(self: ref/Self, k: (rc/Q0, ref/i32 during static), t: ref/T during v, w: s/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u\n        s is owner or uniq\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- (rc/Q0, ref/i32 during static)")] // a requirement: where s is owner no input but k lends
    [InlineData("req-v", "contract Lends\n    func lend<s/T>(self: ref/Self, k: (rc/Q0, ref/i32 during static), t: ref/T during v, w: s/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u\n        s is uniq\n", "")] // w lends in its one case
    [InlineData("req-81-v", "contract Lends\n    func lend<s/T, q/U>(self: uniq/Self, x: ref/(s/T), y: ref/(q/U)) -> uniq/i32 during self\n", "")] // 81 cases, no body: the referent i32 is Owned, so no limit
    [InlineData("req-lim-v", "contract Lends<V>\n    func lend<s/T, q/U>(self: uniq/Self, x: ref/(s/T), y: ref/(q/U)) -> uniq/V during self\n", "Unsupported_Kd uniq/V during self <- ")] // the named price: 81 cases, no body, a referent not proven Owned (SPEC 23.1.1)
    [InlineData("ret-case-i", "func p<s/T>(k: (rc/Q0, ref/i32 during b), x: s/(ref/i32 during b) during a, t: ref/T during v, w: uniq/(s/i32 during a) during u, b2: ref/(ref/i32 during b) during u, z: ref/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u\n    s is owner or ref\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- (rc/Q0, ref/i32 during b)")] // C2: b outlives u in every case, so k is retained; where s is owner nothing but k lends
    [InlineData("ret-case-v", "func p<s/T>(k: (rc/Q0, ref/i32 during b), x: s/(ref/i32 during b) during a, t: ref/T during v, w: uniq/(s/i32 during a) during u, z: ref/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u\n    s is owner or ref\n    return $abort(\"x\")\n", "")] // C2: where s is owner the result keeps nothing of k (b outlives a only where s is ref)
    [InlineData("pos-slot-i", "struct Gi<s/T>\n    internal var item: Option<s/T>\nfunc p<s/T>(k: (rc/Q0, ref/i32 during static), t: ref/T during v) -> Gi<s/T>\n    s is ref or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd Gi<s/T> <- (rc/Q0, ref/i32 during static)")] // a struct's pair slot, kept as formed
    [InlineData("pos-slot-v", "struct Gi<s/T>\n    internal var item: Option<s/T>\nfunc p<s/T>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, x: Gi<s/T>) -> Gi<s/T>\n    s is ref or uniq\n    return $abort(\"x\")\n", "")] // x holds the same layer by value
    [InlineData("lend-share-i", "func p<s/T>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, w: s/(ref/i32 during a) during u, z: ref/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u\n    s is ref or uniq or owner\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- (rc/Q0, ref/i32 during static)")] // w lends where s is uniq and shares where s is ref
    [InlineData("id-pos-i", "func p<s/T, U>(k: (rc/Q0, ref/i32 during static), u: ref/U during v) -> Option<U>\n    U is s/T\n    s is ref or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd Option<U> <- (rc/Q0, ref/i32 during static)")] // the layer spelled through an identity premise
    [InlineData("id-item-i", "func p<I, s/T>(k: (rc/Q0, ref/i32 during static), it: ref/I during v) -> Option<I.Item>\n    I is Src\n    I.Item is s/T\n    s is ref or uniq\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd Option<I.Item> <- (rc/Q0, ref/i32 during static)")] // the layer spelled through an associated Type
    [InlineData("id-item-v", "func p<I, s/T>(k: (rc/Q0, ref/i32 during static), it: ref/I during v, x: I.Item) -> Option<I.Item>\n    I is Src\n    I.Item is s/T\n    s is ref or uniq\n    return $abort(\"x\")\n", "")] // x is I.Item itself
    [InlineData("enc-narrow-v", "struct G<s/T> {a, b}\n    s is owner or ref\n    origin a outlives b\n    internal let x: s/(ref/i32 during b) during a\n    internal let t: Option<T>\n    func p(k: (rc/Q0, ref/i32 during static), w: uniq/(ref/i32 during b) during u, z: ref/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u\n        s is ref\n        return $abort(\"x\")\n", "")] // C1: a member's one case, ref
    [InlineData("clo-recv-i", "func outer<s/T>(t: ref/T during v, k: s/(Cel during a) during u, z: ref/(ref/i32 during a) during u) -> i32\n    s is ref or uniq\n    var f = func [k] () -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n    return 0\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- func [k] () -> uniq/(ref/i32 during a) during u => $abort(\"x\")")] // a Closure's receiver in its case's Type (ClosureReceiverIn)
    [InlineData("clo-recv-v", "func outer<s/T>(t: ref/T during v, k: s/(Cel during a) during u, z: ref/(ref/i32 during a) during u) -> i32\n    s is uniq\n    var f = func [k] () -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n    return 0\n", "")] // where s is uniq the environment holds the exclusive borrow
    public void EverySemanticsCaseIsJudged(string form, string declaration, string record)
        => Assert.Equal((form, record), (form, SharedLendingRecords(CaseCells + declaration)));

    // SPEC 8.15, 23.1.2: a record of a layer that fails in some cases only names them (pos-ru-i: s = uniq), and its related declarations
    // the Semantics binding.
    [Fact]
    public void ALendingRecordOfSomeCasesNamesThem()
    {
        var c = MinimalEmissionTest.Analyze(CaseCells + "func p<s/T>(k: (rc/Q0, ref/i32 during static), t: ref/T during v, z: ref/(ref/i32 during a) during u) -> s/(ref/i32 during a) during u\n    s is ref or uniq\n    return $abort(\"x\")\npublic func main() => ()\n");
        var record = Assert.Single(CompilationTestHelper.BindingErrors(c));
        Assert.EndsWith("; found under the Semantics case s = uniq (SPEC 8.15)", record.Note);
    }
}
