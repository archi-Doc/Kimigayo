// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public class AssociatedFormationTest
{
    private const string Nested = "contract C\n    associate Item{origin a, origin b} is ref{b}/ref{a}/i32\nstruct S\n    Self is C\n";

    // SPEC 15.3.7: the published condition `a outlives b` of the result S.Item{a, b} is a premise of f and an obligation of its calls,
    // so f is valid with or without a clause (it was a definition obligation, and f was rejected without `a outlives b`).
    [Theory]
    [InlineData("origin a outlives b")]
    [InlineData("")]
    [InlineData("origin b outlives a")]
    public void FixedTypePublishesNestedFormationConditions(string relation)
    {
        var source = Nested + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n    " + relation + "\n    $abort(\"unused\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.7: a call proves the published condition for its substituted result. An argument that pins b to d at an invariant
    // position leaves `c outlives d`, which g does not prove: one wellFormed record at the call. A call that leaves b free is valid.
    [Fact]
    public void ACallProvesThePublishedFormationCondition()
    {
        var callee = Nested + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32, keep: uniq/ref{b}/i32) -> S.Item{a, b}\n    $abort(\"unused\")\n";
        var source = callee + "func g(x: ref{origin c}/i32, y: ref{origin d}/i32, keep: uniq/ref{d}/i32) -> i32\n    let r = f(x, y, keep)\n    return 0\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "requires c outlives d, which is not proven", "wellFormed"), (error.Code, error.Label, error.Reason![3].Value));
        Assert.Equal("f(x, y, keep)", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.True(DiagnosticCorpus.Check(source.Replace("    let r = f(x, y, keep)", "    origin c outlives d\n    let r = f(x, y, keep)", StringComparison.Ordinal)).Accepted);
        Assert.True(DiagnosticCorpus.Check(Nested + "func h(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n    $abort(\"unused\")\nfunc k(x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n    let r = h(x, y)\n    return 0\npublic func main() => ()\n").Accepted);
    }

    [Fact]
    public void WellFormedInputProvesApplicationDomain()
    {
        var source = Nested + "func f(x: ref{origin b}/ref{origin a}/i32) -> S.Item{a, b} => x\nlet value = 7\nlet slot = value@ref\nlet result = f(slot@ref)\nrequire result == 7 else => $abort(\"nested\")\nConsole.writeLine(\"nested\")";
        ScalarEmissionTest.EmitFixture("AssociatedFormationNested", source, "nested\n");
    }

    [Fact]
    public void ImplementationCannotStrengthenFormation()
    {
        const string source = "contract C\n    associate Item{origin a, origin b}\nstruct S\n    Self is C\n    associate C.Item{origin a, origin b} is ref{b}/ref{a}/i32";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
    }

    // SPEC 8.5: only a requirement may end with a formation Type; a specification fixes its Type, and a formation Type
    // elsewhere is an invalid Constraint, not an implementation limit. It is one failed requirement, so the formation's own check, whose
    // input is BindSpecification's record at the same clause, adds no record (rule W; R7-E2 E2-5a, probe f1; R7-E5 c2-decl).
    [Fact]
    public void FormationTypesOutsideRequirementsAreInvalid()
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item{origin a}\nstruct S\n    Self is C\n    associate C.Item{origin a} is i32 for ref{a}/Self");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidConstraint_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidAssociatedType_Kd && x.Node.ToString().StartsWith("associate", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "ref{step}/i32")]
    [InlineData(" is Copy", "ref{step}/i32")]
    [InlineData("", "uniq{step}/i32")]
    public void FormationTypeDoesNotFixTheAssociatedType(string capability, string formation)
    {
        var source = "contract C\n    associate Item{origin step}" + capability + " for " + formation + "\nstruct S\n    Self is C\n    associate C.Item{_} is i32\nfunc f() -> S.Item{static} => 42";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.2.3, 8.5.4 (PLAN G2264): a borrow of `T.(J).X` says nothing of OwnedOrigins(T), which `T.(It).Y{b}` needs; one of T does.
    [Theory]
    [InlineData("tslot-form-i", "contract J\n    associate X\ncontract It\n    associate Y{origin source} for ref{source}/Self\nfunc f<T>(t: ref{origin b}/T.(J).X, z: ref{b}/i32) -> i32\n    T is J\n    T is It\n    let w: Option<T.(It).Y{b}> = .None\n    return 0\n", "UnprovenOriginRelation_Kd: let w: Option<T.(It).Y{b}> = .None")] // the use proves the substituted formation (SPEC 8.5.4): the one failure, recorded as the unproven relation at the same site (O-757 C1; DECISIONS Q13, moved; owner O-877)
    [InlineData("tslot-form-c-v", "contract It\n    associate Y{origin source} for ref{source}/Self\nfunc f<T>(t: ref{origin b}/T, z: ref{b}/i32) -> i32\n    T is It\n    let w: Option<T.(It).Y{b}> = .None\n    return 0\n", "")]
    public void ABorrowOfAProjectionFormsNothingOfItsSubject(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 8.5.4, 15.2.3, 15.6.1 (PLAN G2215; DECISIONS R7-M561): a header's associated formation asks what its Type stores, by the one stored
    // walk: a held Function Type's fixed Origins alone, a pair input's slot in its own case, and an unresolved projection's atom alone.
    [Theory]
    [InlineData("R-dir-v", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref/i32) -> i32>.View{z}>) -> i32\n    return 0\n", "")]
    [InlineData("R-dir-i", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref{b}/i32) -> i32>.View{z}>) -> i32\n    return 0\n", "InvalidOriginBinding_Kd: func u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref{b}/i32) -> i32>.View{z}>) -> i32")]
    [InlineData("R-mix-v", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref/i32, ref{z}/i32) -> i32>.View{z}>) -> i32\n    return 0\n", "")]
    [InlineData("R-mix-i", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref/i32, ref{b}/i32) -> i32>.View{z}>) -> i32\n    return 0\n", "InvalidOriginBinding_Kd: func u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref/i32, ref{b}/i32) -> i32>.View{z}>) -> i32")]
    [InlineData("R-mix-o-v", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref/i32, ref{b}/i32) -> i32>.View{z}>) -> i32\n    origin b outlives z\n    return 0\n", "")]
    [InlineData("R-psl-v", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u<s/T>(t: s/T, x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(s/i32) -> i32>.View{z}>) -> i32\n    s is owner or ref\n    return 0\n", "")]
    [InlineData("R-psl-i", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u<s/T>(t: s/T, x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(s{b}/i32) -> i32>.View{z}>) -> i32\n    s is owner or ref\n    return 0\n", "InvalidOriginBinding_Kd: func u<s/T>(t: s/T, x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(s{b}/i32) -> i32>.View{z}>) -> i32")]
    [InlineData("R-fld-v", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nstruct Box<U>\n    public let v: U\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<Box<(ref/i32) -> i32>>.View{z}>) -> i32\n    return 0\n", "")]
    [InlineData("R-fld-i", "contract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nstruct Box<U>\n    public let v: U\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<Box<(ref{b}/i32) -> i32>>.View{z}>) -> i32\n    return 0\n", "InvalidOriginBinding_Kd: func u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<Box<(ref{b}/i32) -> i32>>.View{z}>) -> i32")]
    [InlineData("X-dir-v", "contract Fx<E>\n    associate View{origin a} is ref{a}/E\nstruct FS<T>\n    Self is Fx<T>\n    var t: T\nfunc u(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<(ref/i32) -> i32>.View{z}>) -> i32\n    return 0\n", "")]
    [InlineData("R-prj-v", "contract K\n    associate X{origin a}\ncontract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u<T>(p: ref{origin z}/T.(K).X{b}, y: ref{origin b}/i32, v: Option<FS<T.(K).X{b}>.View{z}>) -> i32\n    T is K\n    return 0\n", "")]
    [InlineData("R-prj-i", "contract K\n    associate X{origin a}\ncontract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u<T>(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<T.(K).X{b}>.View{z}>) -> i32\n    T is K\n    return 0\n", "InvalidOriginBinding_Kd: func u<T>(x: ref{origin z}/i32, y: ref{origin b}/i32, v: Option<FS<T.(K).X{b}>.View{z}>) -> i32")]
    [InlineData("R-prjs-v", "contract K\n    associate X{origin a}\ncontract Fm<E>\n    associate View{origin a} for ref{a}/E\nstruct FS<T>\n    Self is Fm<T>\n    associate View{_} is i32\n    var t: T\nfunc u<T>(p: ref{origin z}/T, y: ref{origin b}/i32, v: Option<FS<T.(K).X{b}>.View{z}>) -> i32\n    T is K\n    origin b outlives z\n    return 0\n", "")]
    public void AHeadersFormationAsksWhatItsTypeStores(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.2.3, 9.7.1 (PLAN G2646): the arguments that a Contract's reference inherits are arguments of its premise, in its own reference
    // (`G<T>.L` by its name in G<T>) as in another's: OwnedOrigins(X) outlives o, so OwnedOrigins(T) does; a reference at another Type says nothing of it.
    [Theory]
    [InlineData("X is L", "")]
    [InlineData("X is G<T>.L", "")]
    [InlineData("X is G<i32>.L", "UnprovenOriginRelation_Kd: let v: Option<ref{o}/T> = .None")]
    public void AnOwnReferencesInheritedArgumentsAreItsPremises(string premise, string records)
        => CompilationTestHelper.AssertRecordsAtLines(premise, "struct G<T>\n    public contract L\n        associate View{origin a} is ref{a}/T\n    public func lent<X>(t: ref{origin o}/X) -> i32\n        " + premise + "\n        let v: Option<ref{o}/T> = .None\n        return 0\npublic func main() => ()\n", records);

    [Theory]
    [InlineData("origin a outlives b", true)]
    [InlineData("", false)]
    public void FormationTypePublishesNestedConditions(string relation, bool valid)
    {
        var source = "contract C\n    associate Item{origin a, origin b} for ref{b}/ref{a}/i32\nstruct S\n    Self is C\n    associate C.Item{_, _} is i32\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n    " + relation + "\n    return 42";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    private const string Peek = "public struct Node\n    public let n: i32\ncontract Peek\n    associate Item{origin a}\n";

    // SPEC 23.1.2, 15.3.3, 15.4.4: an identity whose explicit specification does not bind is neither specified nor inferred; the
    // conformance's completeness and a use's Constraint rest on that specification (F20), while another missing identity still
    // reports.
    [Theory]
    [InlineData(Peek + "struct Holder\n    Self is Peek\n    associate Peek.Item{origin a} is objref{a}/Node\n", new[] { DiagnosticCode.Unsupported_Kd })]
    [InlineData("contract Peek\n    associate Item{origin a}\nstruct Holder\n    Self is Peek\n    associate Peek.Item{origin a} is ref{a}/((i32) -> i32)\n", new[] { DiagnosticCode.Unsupported_Kd })]
    [InlineData(Peek + "struct Holder\n    Self is Peek\n    associate Peek.Item{origin a} is objref{a}/Node\n    public init() => ()\nfunc use<T>(x: ref/T) -> i32\n    T is Peek\n    return 1\nlet h = Holder.init()\nlet n = use(h@ref)\n", new[] { DiagnosticCode.Unsupported_Kd })]
    [InlineData("contract Source\n    associate Element\nstruct S\n    Self is Source\n    associate Source.Element is ref/i32\n", new[] { DiagnosticCode.MissingOriginBinding_Kd })]
    [InlineData(Peek + "    associate Other{origin b}\nstruct Holder\n    Self is Peek\n    associate Peek.Item{origin a} is objref{a}/Node\n", new[] { DiagnosticCode.InvalidAssociatedType_Kd, DiagnosticCode.Unsupported_Kd })]
    public void AFailedSpecificationIsTheConformancePrerequisite(string source, DiagnosticCode[] codes)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(codes.Order(), c.Binding.Issues.Select(static x => x.Code).Order());
    }
}
