// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// What a whole-contract comparison's required result gives its requests: its published clauses, in the requirement's own terms.
public partial class CallOriginRelationTest
{
    private const string RequiredRf = "contract Lend\n    func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\nstruct Rf<T> {z}\n    public let d: ref/T during z\n";

    private const string RequiredD = "struct D {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n";

    // SPEC 15.6.1, 15.6.4 step 3, 15.3.7, 8.6.1 (PLAN G2138's comparison half): a required function or getter assumes its result well
    // formed, so the required result's clauses, Rf's published Field condition `OwnedOrigins(T) outlives z` among them, are premises of
    // the comparison beside its layers, read in the requirement's own terms: the implementation that assumes the same of its own result
    // is compatible (-v), one whose result names `static` owes what they do not give (-i), at the result, below a
    // Tuple, with the requirement's own Type parameter, through a base's member, at a getter and a Property. A part the requirement writes
    // as Self.Item gives none, so item-v's verdict is the conformance's (8.6.1 para 3) and item-i's binding gives nothing. Held: item-v is
    // valid, accepted while S's formation took its binding's condition; that is K's since O-833 (A), and a required function's stored
    // relations do not read it yet (ReadsConformingType; a named loss, O-678, PLAN G2242). r-pub-same keeps
    // DECISIONS R7-M380's case (ruling 6: no premise in place of the conformance's). Labels from SPEC before any build's output:
    // `artifacts/units/o757/impl/c1/m/rf-read/labels.md` (G2228's rf-cf-v and rf-cf-i are OwnedOriginRoutes' rows). Fail first: result-v,
    // tuple-v and base-v were rejected.
    public static TheoryData<string, string, string> RequiredResultClauses => new()
    {
        { "result-v", RequiredPick("-> Option<Rf<T> during z>", "-> Option<Rf<T> during z>"), string.Empty },
        { "result-i", RequiredPick("-> Option<Rf<T> during z>", "-> Option<Rf<T> during static>"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "tuple-v", RequiredPick("-> Option<(Rf<T> during z, i32)>", "-> Option<(Rf<T> during z, i32)>"), string.Empty },
        { "tuple-i", RequiredPick("-> Option<(Rf<T> during z, i32)>", "-> Option<(Rf<T> during static, i32)>"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "own-v", RequiredOwn("z"), string.Empty },
        { "own-i", RequiredOwn("static"), "IncompatibleContractImplementation_Kd: Self is K" },
        { "base-v", RequiredBase("z"), string.Empty },
        { "base-i", RequiredBase("static"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "getter-v", RequiredGetter("    property value: Option<Rf<T> during self> has get\n", "self"), string.Empty },
        { "getter-i", RequiredGetter("    property value: Option<Rf<T> during self> has get\n", "static"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "property-v", RequiredGetter("    property value: Option<Rf<T> during self>\n        get() -> Option<Rf<T> during self>\n", "self"), string.Empty },
        { "property-i", RequiredGetter("    property value: Option<Rf<T> during self>\n        get() -> Option<Rf<T> during self>\n", "static"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "item-v", RequiredItem("a"), "IncompatibleContractImplementation_Kd: Self is K" }, // Held
        { "item-i", RequiredItem("b"), "IncompatibleContractImplementation_Kd: Self is K" },
        { "r-pub-same-v", RequiredD + "contract K\n    associate Item\n    func give(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Option<D{t}>\n        origin t.a == self\n        origin t.b == self\nstruct S {a, b}\n    Self is K\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public func give(self: ref/Self) -> Option<D{r}>\n        origin r.a == a\n        origin r.b == b\n        return .None\n    public func other(self: ref/Self) -> Option<D{r}>\n        origin r.a == a\n        origin r.b == b\n        return .None\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(RequiredResultClauses))]
    public void ARequiredResultsClausesArePremisesOfItsComparison(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    private static string RequiredPick(string required, string implemented)
        => RequiredRf + "contract K<T>\n    T is Lend\n    func pick(v: T, p: uniq/(ref/i32 during z)) " + required + "\nstruct M<T>\n    T is Lend\n    Self is K<T>\n    public init() => ()\n" +
            "    public func pick(v: T, p: uniq/(ref/i32 during z)) " + implemented + "\n        p@follow = v.lend(.None)\n        return .None\n";

    private static string RequiredOwn(string origin)
        => RequiredRf + "contract K\n    func pick<U>(v: U, p: uniq/(ref/i32 during z)) -> Option<Rf<U> during z>\n        U is Lend\nstruct M\n    Self is K\n    public init() => ()\n" +
            "    public func pick<U>(v: U, p: uniq/(ref/i32 during z)) -> Option<Rf<U> during " + origin + ">\n        U is Lend\n        p@follow = v.lend(.None)\n        return .None\n";

    private static string RequiredBase(string origin)
        => RequiredRf + "contract K<T>\n    T is Lend\n    func pick(v: T, p: uniq/(ref/i32 during z)) -> Option<Rf<T> during z>\nopen struct B0<T>\n    T is Lend\n    public init() => ()\n" +
            "    public func pick(v: T, p: uniq/(ref/i32 during z)) -> Option<Rf<T> during " + origin + ">\n        p@follow = v.lend(.None)\n        return .None\nstruct D0<T> : B0<T>\n    T is Lend\n    Self is K<T>\n    public init() : base() => ()\n";

    private static string RequiredGetter(string requirement, string origin)
        => RequiredRf + "contract K<T>\n    T is Lend\n" + requirement + "struct M<T>\n    T is Lend\n    Self is K<T>\n    public init() => ()\n" +
            "    public computed value: Option<Rf<T> during " + origin + ">\n        get() -> Option<Rf<T> during " + origin + ">\n            return .None\n";

    // The implementation's layer `ref/(ref/i32 during a) during b` needs a outlives b, which the Item binding's condition gives (`t.a == a`)
    // or not (`t.a == b`).
    private static string RequiredItem(string origin)
        => RequiredD + "contract K\n    associate Item\n    func give(self: ref/Self) -> (Self.Item, Option<ref/(ref/i32 during self) during self>)\nstruct S {a, b}\n    Self is K\n" +
            "    associate K.Item is Option<D{t}>\n        origin t.a == " + origin + "\n        origin t.b == b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
            "    public func give(self: ref/Self) -> (Option<D{r}>, Option<ref/(ref/i32 during a) during b>)\n        origin r.a == " + origin + "\n        origin r.b == b\n        return (.None, .None)\n";
}
