// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// What a whole-contract comparison's required result gives its requests: its published clauses, in the requirement's own terms.
public partial class CallOriginRelationTest
{
    private const string RequiredRf = "contract Lend\n    func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\nstruct Rf<T> {origin z}\n    public let d: ref{z}/T\n";

    private const string RequiredD = "struct D {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n";

    // SPEC 15.6.1, 15.6.4 step 3, 15.3.7, 8.6.1 (PLAN G2138's comparison half): a required function or getter assumes its result well
    // formed, so the required result's clauses, Rf's published Field condition `OwnedOrigins(T) outlives z` among them, are premises of
    // the comparison beside its layers, read in the requirement's own terms: the implementation that assumes the same of its own result
    // is compatible (-v), one whose result names `static` owes what they do not give (-i), at the result, below a
    // Tuple, with the requirement's own Type parameter, through a base's member, at a getter and a Property. A part the requirement writes
    // as Self.Item gives none, so item-v's verdict is the conformance's (8.6.1 para 3) and item-i's binding gives nothing; r-pub-same keeps
    // DECISIONS R7-M380's case (ruling 6: no premise in place of the conformance's). Labels from SPEC before any build's output:
    // `artifacts/units/o757/impl/c1/m/rf-read/labels.md` (G2228's rf-cf-v and rf-cf-i are OwnedOriginRoutes' rows). Fail first: result-v,
    // tuple-v and base-v were rejected.
    public static TheoryData<string, string, string> RequiredResultClauses => new()
    {
        { "result-v", RequiredPick("-> Option<Rf<T>{z}>", "-> Option<Rf<T>{z}>"), string.Empty },
        { "result-i", RequiredPick("-> Option<Rf<T>{z}>", "-> Option<Rf<T>{static}>"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "tuple-v", RequiredPick("-> Option<(Rf<T>{z}, i32)>", "-> Option<(Rf<T>{z}, i32)>"), string.Empty },
        { "tuple-i", RequiredPick("-> Option<(Rf<T>{z}, i32)>", "-> Option<(Rf<T>{static}, i32)>"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "own-v", RequiredOwn("z"), string.Empty },
        { "own-i", RequiredOwn("static"), "IncompatibleContractImplementation_Kd: Self is K" },
        { "base-v", RequiredBase("z"), string.Empty },
        { "base-i", RequiredBase("static"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "getter-v", RequiredGetter("    property value: Option<Rf<T>{self}> has get\n", "self"), string.Empty },
        { "getter-i", RequiredGetter("    property value: Option<Rf<T>{self}> has get\n", "static"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "property-v", RequiredGetter("    property value: Option<Rf<T>{self}>\n        get() -> Option<Rf<T>{self}>\n", "self"), string.Empty },
        { "property-i", RequiredGetter("    property value: Option<Rf<T>{self}>\n        get() -> Option<Rf<T>{self}>\n", "static"), "IncompatibleContractImplementation_Kd: Self is K<T>" },
        { "item-v", RequiredItem("a"), string.Empty },
        { "item-i", RequiredItem("b"), "IncompatibleContractImplementation_Kd: Self is K" },
        { "r-pub-same-v", RequiredD + "contract K\n    associate Item\n    func give(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Option<D{a: self, b: self}>\nstruct S {origin a, origin b}\n    Self is K\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public func give(self: ref/Self) -> Option<D{a: a, b: b}>\n        return .None\n    public func other(self: ref/Self) -> Option<D{a: a, b: b}>\n        return .None\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(RequiredResultClauses))]
    public void ARequiredResultsClausesArePremisesOfItsComparison(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    private static string RequiredPick(string required, string implemented)
        => RequiredRf + "contract K<T>\n    T is Lend\n    func pick(v: T, p: uniq/ref{origin z}/i32) " + required + "\nstruct M<T>\n    T is Lend\n    Self is K<T>\n    public init() => ()\n" +
            "    public func pick(v: T, p: uniq/ref{origin z}/i32) " + implemented + "\n        p@follow = v.lend(.None)\n        return .None\n";

    private static string RequiredOwn(string origin)
        => RequiredRf + "contract K\n    func pick<U>(v: U, p: uniq/ref{origin z}/i32) -> Option<Rf<U>{z}>\n        U is Lend\nstruct M\n    Self is K\n    public init() => ()\n" +
            "    public func pick<U>(v: U, p: uniq/ref{origin z}/i32) -> Option<Rf<U>{" + origin + "}>\n        U is Lend\n        p@follow = v.lend(.None)\n        return .None\n";

    private static string RequiredBase(string origin)
        => RequiredRf + "contract K<T>\n    T is Lend\n    func pick(v: T, p: uniq/ref{origin z}/i32) -> Option<Rf<T>{z}>\nopen struct B0<T>\n    T is Lend\n    public init() => ()\n" +
            "    public func pick(v: T, p: uniq/ref{origin z}/i32) -> Option<Rf<T>{" + origin + "}>\n        p@follow = v.lend(.None)\n        return .None\nstruct D0<T> : B0<T>\n    T is Lend\n    Self is K<T>\n    public init() : base() => ()\n";

    private static string RequiredGetter(string requirement, string origin)
        => RequiredRf + "contract K<T>\n    T is Lend\n" + requirement + "struct M<T>\n    T is Lend\n    Self is K<T>\n    public init() => ()\n" +
            "    public computed value: Option<Rf<T>{" + origin + "}>\n        get() -> Option<Rf<T>{" + origin + "}>\n            return .None\n";

    // The implementation's layer `ref/(ref/i32 during a) during b` needs a outlives b, which the Item binding's condition gives (`t.a == a`)
    // or not (`t.a == b`).
    private static string RequiredItem(string origin)
        => RequiredD + "contract K\n    associate Item\n    func give(self: ref/Self) -> (Self.Item, Option<ref{self}/ref{self}/i32>)\nstruct S {origin a, origin b}\n    Self is K\n" +
            "    associate K.Item is Option<D{a: " + origin + ", b: b}>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
            "    public func give(self: ref/Self) -> (Option<D{a: " + origin + ", b: b}>, Option<ref{b}/ref{a}/i32>)\n        return (.None, .None)\n";
}
