// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public class AssociatedFormationTest
{
    private const string Nested = "contract C\n    associate Item(a, b) is ref/(ref/i32 during a) during b\nstruct S\n    Self is C\n";

    // SPEC 15.3.7: the published condition `a outlives b` of the result S.Item(a, b) is a premise of f and an obligation of its calls,
    // so f is valid with or without a clause (it was a definition obligation, and f was rejected without `a outlives b`).
    [Theory]
    [InlineData("origin a outlives b")]
    [InlineData("")]
    [InlineData("origin b outlives a")]
    public void FixedTypePublishesNestedFormationConditions(string relation)
    {
        var source = Nested + "func f(x: ref/i32 during a, y: ref/i32 during b) -> S.Item(a, b)\n    " + relation + "\n    $abort(\"unused\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.7: a call proves the published condition for its substituted result. An argument that pins b to d at an invariant
    // position leaves `c outlives d`, which g does not prove: one wellFormed record at the call. A call that leaves b free is valid.
    [Fact]
    public void ACallProvesThePublishedFormationCondition()
    {
        var callee = Nested + "func f(x: ref/i32 during a, y: ref/i32 during b, keep: uniq/(ref/i32 during b)) -> S.Item(a, b)\n    $abort(\"unused\")\n";
        var source = callee + "func g(x: ref/i32 during c, y: ref/i32 during d, keep: uniq/(ref/i32 during d)) -> i32\n    let r = f(x, y, keep)\n    return 0\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "requires c outlives d, which is not proven", "wellFormed"), (error.Code, error.Label, error.Reason![3].Value));
        Assert.Equal("f(x, y, keep)", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.True(DiagnosticCorpus.Check(source.Replace("    let r = f(x, y, keep)", "    origin c outlives d\n    let r = f(x, y, keep)", StringComparison.Ordinal)).Accepted);
        Assert.True(DiagnosticCorpus.Check(Nested + "func h(x: ref/i32 during a, y: ref/i32 during b) -> S.Item(a, b)\n    $abort(\"unused\")\nfunc k(x: ref/i32 during c, y: ref/i32 during d) -> i32\n    let r = h(x, y)\n    return 0\npublic func main() => ()\n").Accepted);
    }

    [Fact]
    public void WellFormedInputProvesApplicationDomain()
    {
        var source = Nested + "func f(x: ref/(ref/i32 during a) during b) -> S.Item(a, b) => x\nlet value = 7\nlet slot = value@ref\nlet result = f(slot@ref)\nrequire result == 7 else => $abort(\"nested\")\nConsole.writeLine(\"nested\")";
        ScalarEmissionTest.EmitFixture("AssociatedFormationNested", source, "nested\n");
    }

    [Fact]
    public void ImplementationCannotStrengthenFormation()
    {
        const string source = "contract C\n    associate Item(a, b)\nstruct S\n    Self is C\n    associate C.Item(a, b) is ref/(ref/i32 during a) during b";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
    }

    // SPEC 8.5: only a requirement may end with a formation Type; a specification fixes its Type, and a formation Type
    // elsewhere is an invalid Constraint, not an implementation limit. It is one failed requirement, so the formation's own check, whose
    // input is BindSpecification's record at the same clause, adds no record (rule W; R7-E2 E2-5a, probe f1; R7-E5 c2-decl).
    [Fact]
    public void FormationTypesOutsideRequirementsAreInvalid()
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item(a)\nstruct S\n    Self is C\n    associate C.Item(a) is i32 for ref/Self during a");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidConstraint_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidAssociatedType_Kd && x.Node.ToString().StartsWith("associate", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "ref/i32 during step")]
    [InlineData(" is Copy", "ref/i32 during step")]
    [InlineData("", "uniq/i32 during step")]
    public void FormationTypeDoesNotFixTheAssociatedType(string capability, string formation)
    {
        var source = "contract C\n    associate Item(step)" + capability + " for " + formation + "\nstruct S\n    Self is C\n    associate C.Item(a) is i32\nfunc f() -> S.Item(static) => 42";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.2.3, 8.5.4 (PLAN G2264): a borrow of `T.(J).X` says nothing of OwnedOrigins(T), which `T.(It).Y(b)` needs; one of T does.
    [Theory]
    [InlineData("tslot-form-i", "contract J\n    associate X\ncontract It\n    associate Y(source) for ref/Self during source\nfunc f<T>(t: ref/T.(J).X during b, z: ref/i32 during b) -> i32\n    T is J\n    T is It\n    let w: Option<T.(It).Y(b)> = .None\n    return 0\n", "UnprovenOriginRelation_Kd: let w: Option<T.(It).Y(b)> = .None")] // the use proves the substituted formation (SPEC 8.5.4): the one failure, recorded as the unproven relation at the same site (O-757 C1; DECISIONS Q13, moved; owner O-877)
    [InlineData("tslot-form-c-v", "contract It\n    associate Y(source) for ref/Self during source\nfunc f<T>(t: ref/T during b, z: ref/i32 during b) -> i32\n    T is It\n    let w: Option<T.(It).Y(b)> = .None\n    return 0\n", "")]
    public void ABorrowOfAProjectionFormsNothingOfItsSubject(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 8.5.4, 15.2.3, 15.6.1 (PLAN G2215; DECISIONS R7-M561): a header's associated formation asks what its Type stores, by the one stored
    // walk: a held Function Type's fixed Origins alone, a pair input's slot in its own case, and an unresolved projection's atom alone.
    [Theory]
    [InlineData("R-dir-v", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32) -> i32>.View(z)>) -> i32\n    return 0\n", "")]
    [InlineData("R-dir-i", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32 during b) -> i32>.View(z)>) -> i32\n    return 0\n", "InvalidOriginBinding_Kd: func u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32 during b) -> i32>.View(z)>) -> i32")]
    [InlineData("R-mix-v", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32, ref/i32 during z) -> i32>.View(z)>) -> i32\n    return 0\n", "")]
    [InlineData("R-mix-i", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32, ref/i32 during b) -> i32>.View(z)>) -> i32\n    return 0\n", "InvalidOriginBinding_Kd: func u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32, ref/i32 during b) -> i32>.View(z)>) -> i32")]
    [InlineData("R-mix-o-v", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32, ref/i32 during b) -> i32>.View(z)>) -> i32\n    origin b outlives z\n    return 0\n", "")]
    [InlineData("R-psl-v", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u<s/T>(t: s/T, x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(s/i32) -> i32>.View(z)>) -> i32\n    s is owner or ref\n    return 0\n", "")]
    [InlineData("R-psl-i", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u<s/T>(t: s/T, x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(s/i32 during b) -> i32>.View(z)>) -> i32\n    s is owner or ref\n    return 0\n", "InvalidOriginBinding_Kd: func u<s/T>(t: s/T, x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(s/i32 during b) -> i32>.View(z)>) -> i32")]
    [InlineData("R-fld-v", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nstruct Box<U>\n    public let v: U\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<Box<(ref/i32) -> i32>>.View(z)>) -> i32\n    return 0\n", "")]
    [InlineData("R-fld-i", "contract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nstruct Box<U>\n    public let v: U\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<Box<(ref/i32 during b) -> i32>>.View(z)>) -> i32\n    return 0\n", "InvalidOriginBinding_Kd: func u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<Box<(ref/i32 during b) -> i32>>.View(z)>) -> i32")]
    [InlineData("X-dir-v", "contract Fx<E>\n    associate View(a) is ref/E during a\nstruct FS<T>\n    Self is Fx<T>\n    var t: T\nfunc u(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<(ref/i32) -> i32>.View(z)>) -> i32\n    return 0\n", "")]
    [InlineData("R-prj-v", "contract K\n    associate X(a)\ncontract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u<T>(p: ref/T.(K).X(b) during z, y: ref/i32 during b, v: Option<FS<T.(K).X(b)>.View(z)>) -> i32\n    T is K\n    return 0\n", "")]
    [InlineData("R-prj-i", "contract K\n    associate X(a)\ncontract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u<T>(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<T.(K).X(b)>.View(z)>) -> i32\n    T is K\n    return 0\n", "InvalidOriginBinding_Kd: func u<T>(x: ref/i32 during z, y: ref/i32 during b, v: Option<FS<T.(K).X(b)>.View(z)>) -> i32")]
    [InlineData("R-prjs-v", "contract K\n    associate X(a)\ncontract Fm<E>\n    associate View(a) for ref/E during a\nstruct FS<T>\n    Self is Fm<T>\n    associate View(x) is i32\n    var t: T\nfunc u<T>(p: ref/T during z, y: ref/i32 during b, v: Option<FS<T.(K).X(b)>.View(z)>) -> i32\n    T is K\n    origin b outlives z\n    return 0\n", "")]
    public void AHeadersFormationAsksWhatItsTypeStores(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.2.3, 9.7.1 (PLAN G2646): the arguments that a Contract's reference inherits are arguments of its premise, in its own reference
    // (`G<T>.L` by its name in G<T>) as in another's: OwnedOrigins(X) outlives o, so OwnedOrigins(T) does; a reference at another Type says nothing of it.
    [Theory]
    [InlineData("X is L", "")]
    [InlineData("X is G<T>.L", "")]
    [InlineData("X is G<i32>.L", "UnprovenOriginRelation_Kd: let v: Option<ref/T during o> = .None")]
    public void AnOwnReferencesInheritedArgumentsAreItsPremises(string premise, string records)
        => CompilationTestHelper.AssertRecordsAtLines(premise, "struct G<T>\n    public contract L\n        associate View(a) is ref/T during a\n    public func lent<X>(t: ref/X during o) -> i32\n        " + premise + "\n        let v: Option<ref/T during o> = .None\n        return 0\npublic func main() => ()\n", records);

    [Theory]
    [InlineData("origin a outlives b", true)]
    [InlineData("", false)]
    public void FormationTypePublishesNestedConditions(string relation, bool valid)
    {
        var source = "contract C\n    associate Item(a, b) for ref/(ref/i32 during a) during b\nstruct S\n    Self is C\n    associate C.Item(x, y) is i32\nfunc f(x: ref/i32 during a, y: ref/i32 during b) -> S.Item(a, b)\n    " + relation + "\n    return 42";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    private const string Peek = "public struct Node\n    public let n: i32\ncontract Peek\n    associate Item(a)\n";

    // SPEC 23.1.2, 15.3.3, 15.4.4: an identity whose explicit specification does not bind is neither specified nor inferred; the
    // conformance's completeness and a use's Constraint rest on that specification (F20), while another missing identity still
    // reports.
    [Theory]
    [InlineData(Peek + "struct Holder\n    Self is Peek\n    associate Peek.Item(a) is objref/Node during a\n", new[] { DiagnosticCode.Unsupported_Kd })]
    [InlineData("contract Peek\n    associate Item(a)\nstruct Holder\n    Self is Peek\n    associate Peek.Item(a) is ref/((i32) -> i32) during a\n", new[] { DiagnosticCode.Unsupported_Kd })]
    [InlineData(Peek + "struct Holder\n    Self is Peek\n    associate Peek.Item(a) is objref/Node during a\n    public init() => ()\nfunc use<T>(x: ref/T) -> i32\n    T is Peek\n    return 1\nlet h = Holder.init()\nlet n = use(h@ref)\n", new[] { DiagnosticCode.Unsupported_Kd })]
    [InlineData("contract Source\n    associate Element\nstruct S\n    Self is Source\n    associate Source.Element is ref/i32\n", new[] { DiagnosticCode.MissingOriginBinding_Kd })]
    [InlineData(Peek + "    associate Other(b)\nstruct Holder\n    Self is Peek\n    associate Peek.Item(a) is objref/Node during a\n", new[] { DiagnosticCode.InvalidAssociatedType_Kd, DiagnosticCode.Unsupported_Kd })]
    public void AFailedSpecificationIsTheConformancePrerequisite(string source, DiagnosticCode[] codes)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(codes.Order(), c.Binding.Issues.Select(static x => x.Code).Order());
    }
}
