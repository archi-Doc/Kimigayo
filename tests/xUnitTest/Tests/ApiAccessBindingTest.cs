// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ApiAccessBindingTest
{
    [Theory]
    [InlineData("struct Hidden\npublic group Api\n    public func expose(value: Hidden) => ()")]
    [InlineData("struct Hidden\npublic group Api\n    public func expose() -> Hidden => loop => ()")]
    [InlineData("enum Hidden\n    A\npublic group Api\n    private func get() -> Hidden => .A\n    public func expose() -> Hidden => get()")]
    [InlineData("struct Hidden\npublic group Api\n    public func expose(value: ref/Hidden) => ()")]
    [InlineData("struct Hidden\npublic group Api\n    public func expose(value: (i32, [1 of Hidden])) => ()")]
    [InlineData("struct Hidden\npublic struct Box<T>\npublic group Api\n    public func expose(value: Box<Hidden>) => ()")]
    [InlineData("struct Hidden\npublic group Api\n    public func expose(value: (Hidden) -> ()) => ()")]
    [InlineData("contract Hidden\npublic group Api\n    public func expose<T>(value: T)\n        T is Hidden\n        ()")]
    [InlineData("struct Hidden\npublic group Api\n    public func expose<T>(value: T)\n        T is Hidden\n        ()")]
    [InlineData("public group Api\n    private struct Hidden\n    internal func expose(value: Hidden) => ()")]
    [InlineData("internal struct Hidden\npublic open struct Base\n    protected func expose(value: Hidden) => ()")]
    [InlineData("public group Api\n    private struct Hidden\n    public open struct Base\n        protected func expose(value: Hidden) => ()")]
    [InlineData("public group Api\n    private struct Hidden\n    public open struct Base\n        private protected func expose(value: Hidden) => ()")]
    [InlineData("struct Hidden\npublic func main(value: Hidden) => ()")] // The one root function that is public (SPEC 6.1.1).
    [InlineData("struct Hidden\npublic func main() -> Hidden => loop => ()")]
    [InlineData("contract Hidden\npublic func main<T>(value: T)\n    T is Hidden\n    ()")]
    [InlineData("public contract C\n    associate Item\nstruct Hidden\n    Self is C\n    associate C.Item is i32\npublic func main(value: Hidden.(C).Item) => ()")] // Its qualifier, though the Type is i32.
    public void PublicFunctionApisCannotExposeRestrictedTypes(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("struct Hidden\nfunc use(value: Hidden) => ()")]
    [InlineData("struct Hidden\ninternal func use(value: Hidden) => ()")]
    [InlineData("struct Hidden\ngroup Api\n    public func use(value: Hidden) => ()")]
    [InlineData("public group Api\n    private struct Hidden\n    private func use(value: Hidden) => ()")]
    [InlineData("public group Api\n    private struct Hidden\n    private group Inner\n        public func use(value: Hidden) => ()")]
    [InlineData("public func identity<T>(value: T) -> T => value@move")]
    [InlineData("public group Api\n    public func identity<T>(value: T) -> T => value@move")]
    [InlineData("enum Hidden\n    A\nfunc get() -> Hidden => .A\npublic func discard() => get()")]
    [InlineData("internal struct Hidden\npublic open struct Base\n    private protected func use(value: Hidden) => ()")]
    [InlineData("internal struct Hidden\ninternal open struct Base\n    protected func use(value: Hidden) => ()")]
    [InlineData("struct Hidden\npublic open struct Base\n    private func use(value: Hidden) => ()")]
    [InlineData("public group Api\n    private struct Hidden\n    public open struct Base\n        private func use(value: Hidden) => ()")]
    [InlineData("public struct Shown\npublic contract Seen\npublic func main<T>(value: ref/T, shown: Shown)\n    T is Seen\n    ()")]
    public void EffectiveContainersAndSymbolicParametersKeepValidApis(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("contract Hidden\npublic struct Api<T>\n    T is Hidden", false)]
    [InlineData("struct Hidden\npublic struct Api<T>\n    T is Hidden", false)]
    [InlineData("contract Hidden\npublic enum Api<T>\n    T is Hidden\n    Empty", false)]
    [InlineData("contract Hidden\nstruct Api<T>\n    T is Hidden", true)]
    [InlineData("contract Hidden\npublic struct Api\n    Self is Hidden", true)]
    [InlineData("public struct Api<T>\n    T is Copy", true)]
    public void GenericDeclarationConstraintsUseTheDeclarationDomain(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        if (!valid)
        {
            Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        }
    }

    // SPEC 9.4.4: a public Contract's associated specification is checked in the Contract's domain, also as a member of the Contract
    // (G683: no Constraint of it), through a named or a grouped selector.
    [Theory]
    [InlineData("contract Hidden\n    associate Element\npublic struct Source\n    Self is Hidden\n    associate Hidden.Element is i32\npublic contract C\n    associate Item\npublic contract D: C\n    associate C.Item is Source.(Hidden).Element", false)]
    [InlineData("contract Hidden\n    associate Element\npublic struct Source\n    Self is Hidden\n    associate Hidden.Element is i32\npublic contract C\n    associate Item\npublic contract D: C\n    associate (C).Item is Source.(Hidden).Element", false)]
    [InlineData("public contract Hidden\n    associate Element\npublic struct Source\n    Self is Hidden\n    associate Hidden.Element is i32\npublic contract C\n    associate Item\npublic contract D: C\n    associate C.Item is Source.(Hidden).Element", true)]
    public void AContractsAssociatedSpecificationUsesTheContractsDomain(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        if (!valid)
        {
            Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        }
    }

    [Theory]
    [InlineData("public", true)]
    [InlineData("internal", false)]
    public void ReloadRetainsDeclarationAccess(string access, bool valid)
    {
        var c = MinimalEmissionTest.Analyze($"{access} struct Value\npublic group Api\n    public func use(value: Value) => ()");
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        var restored = CompilationTestHelper.Reload(c);
        Assert.Equal(valid, restored.Bind().IsComplete);
        Assert.Equal(c.Binding.Issues.Select(x => x.Code), restored.Binding.Issues.Select(x => x.Code));
    }

    [Fact]
    public void RebindingRechecksReplacedFunctionDomains()
    {
        var c = MinimalEmissionTest.Analyze("internal struct Value\npublic group Api\n    public func use(value: Value) => ()");
        Assert.False(c.Binding.Result.IsComplete);
        var group = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api");
        var original = Assert.Single(group.Members.OfType<FunctionKoto>());
        var replacementSource = MinimalEmissionTest.Analyze("internal struct Value\npublic group Api\n    internal func use(value: Value) => ()");
        var replacement = Assert.Single(replacementSource.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api").Members.OfType<FunctionKoto>());
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(group, original, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 9.4.1, 9.4.2 (R7-N3a): a protected level is a union with Derived(C), so a domain inside a struct deriving from C, or one level
    // of the domain's chain with every atom inside the member's union, covers it: p2, ra3, rx1c, w1, w6-w8, rg1 were rejected before.
    [Theory]
    [InlineData("open struct X\n    protected open struct Y\n        public init() => ()\n    public init() => ()\nstruct D: X\n    public init() => ()\n    struct E: X.Y\n        public init() => ()")] // p2
    [InlineData("open struct X\n    protected struct Y\n        public func q(self) -> i32 => 1\n        public init() => ()\n    public init() => ()")] // ra3
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        public init(): base() => ()\n        func h<X>(self, x: ref/X) -> i32\n            X is K<Q.N>\n            return 1")] // rx1c
    [InlineData("public open struct S\n    protected struct Y\n        public init() => ()\n    protected func make() -> Y => Y.init()\n    public init() => ()")] // w1
    [InlineData("public struct S\n    private struct Y\n        public init() => ()\n    protected func make() -> Y => Y.init()\n    public init() => ()")] // w6
    [InlineData("public open struct C\n    protected struct Y\n        public init() => ()\n    public init() => ()\npublic open struct S: C\n    public init(): base() => ()\n    protected func make() -> C.Y => C.Y.init()")] // w7
    [InlineData("public open struct S\n    private protected struct Y\n        public init() => ()\n    private protected func make() -> Y => Y.init()\n    public init() => ()")] // w8
    [InlineData("open struct B<T>\n    protected struct N<U>\n        public init() => ()\n    public func m(self) -> i32 => 1\n    public init() => ()\nopen struct D<T>: B<T>\n    public init(): base() => ()\nstruct E<T>: D<B<T>>\n    public init(): base() => ()\n    protected func g(self, n: E<T>.N<i8>) -> i32 => self.m()")] // rg1
    [InlineData("public open struct C\n    private protected struct T\n        public init() => ()\n    public init() => ()\ninternal open struct S: C\n    public init(): base() => ()\n    protected func f(t: C.T) => ()")] // x1: T's two unions, each covered by another level of f's chain
    public void DerivedDomainsCoverProtectedLevels(string source)
    {
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 9.4.2, 9.4.6, 6.2.2 (R7-N3a): a domain no level of which lies in the member's union stays uncovered: the invalid twins keep
    // their record (w10, rx1d: a conformance's domain, the intersection of Access(T) and Access(C), is not inside the union of Q's
    // protected N).
    [Theory]
    [InlineData("public open struct S\n    private struct Y\n        public init() => ()\n    protected func make() -> Y => Y.init()\n    public init() => ()", "InaccessibleBinding_Kd", 4)] // w1c
    [InlineData("open struct X\n    protected struct Y\n        public init() => ()\n    public init() => ()\nstruct D: X\n    public init(): base() => ()\n    public func make() -> X.Y => X.Y.init()", "InaccessibleBinding_Kd", 7)] // w2c
    [InlineData("open struct X\n    protected open struct Y\n        public init() => ()\n    public init() => ()\nstruct D: X\n    public init(): base() => ()\n    public struct E: X.Y\n        public init() => ()", "InvalidTypeFormation_Kd", 7)] // w3
    [InlineData("public struct S\n    private struct Y\n        public init() => ()\n    public func make() -> Y => Y.init()\n    public init() => ()", "InaccessibleBinding_Kd", 4)] // w6c
    [InlineData("public open struct C\n    protected struct Y\n        public init() => ()\n    public init() => ()\npublic open struct S: C\n    public init(): base() => ()\n    protected internal func make() -> C.Y => C.Y.init()", "InaccessibleBinding_Kd", 7)] // w7c
    [InlineData("internal struct Secret\n    public init() => ()\npublic open struct S\n    protected func make() -> Secret => Secret.init()\n    public init() => ()", "InaccessibleBinding_Kd", 4)] // w8c
    [InlineData("contract K<T>\nopen struct Q\n    protected open struct N\n        public init() => ()\n    public init() => ()\nstruct T2\n    public init() => ()\n    func h<X>(self, x: ref/X) -> i32\n        X is K<Q.N>\n        return 1", "InaccessibleBinding_Kd", 9)] // w9c
    [InlineData("contract HasItem\n    associate Item\nopen struct Q\n    protected open struct N\n        public init() => ()\n    public init() => ()\nstruct T: Q\n    Self is HasItem\n    associate HasItem.Item is Q.N\n    public init(): base() => ()", "InaccessibleBinding_Kd", 8)] // w10
    [InlineData("contract HasItem\n    associate Item\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        Self is HasItem\n        associate HasItem.Item is Q.N\n        public init(): base() => ()", "InaccessibleBinding_Kd", 18)] // rx1d
    [InlineData("public open struct C\n    private protected struct T\n        public init() => ()\n    public init() => ()\npublic open struct S: C\n    public init(): base() => ()\n    protected func f(t: C.T) => ()", "InaccessibleBinding_Kd", 7)] // x1c
    public void UncoveredDomainsKeepTheirRecords(string source, string code, int line)
    {
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == code && source.AsSpan(0, x.Node.Span.Start).Count('\n') + 1 == line);
    }

    // SPEC 9.4.1, 9.4.3 (R7-N3b): a use is a point of Body(its Container), and Derived(C) of a struct that is not open is empty, so C's
    // protected member is inaccessible from D whatever D's clause names (b6; D: C is also rejected by SPEC 6.2.2). It was read as
    // reached through D's failed clause before.
    [Fact]
    public void ASealedStructHasNoDerivedDomain()
    {
        const string source = "struct C\n    public func c(self) -> i32 => 1\n    protected func pc(self) -> i32 => 1\nstruct D: C\n    public init() => ()\n    func g(self) -> i32 => self.pc() + self.c()";
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == "InaccessibleBinding_Kd" && source.AsSpan(0, x.Node.Span.Start).Count('\n') == 5);
    }

    // SPEC 6.2.2, 23.1.2 (PLAN G1141's y3): a sealed base is its clause's record, which stays (2:23); the heir's own record names its failed
    // clause as its input, so it is derived (G1141-in B1, G1141-13; DECISIONS Q13 class 4: InvalidTypeFormation_Kd at 2:8 -1). Its two
    // contradicting clauses are a failure of their own (SPEC 8.2.3), recorded as without the base clause.
    [Fact]
    public void AnHeirOfASealedBaseIsDerivedFromItsClausesRecord()
    {
        const string source = "public struct Base\npublic struct Api<T>: Base\n    T is i32\n    T is not i32\n\npublic func main() => ()\n";
        Assert.Equal(
            ["InvalidConstraint_Kd struct", "InvalidTypeFormation_Kd Base"],
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + " " + (x.Span is { } at ? source.Substring(at.Start, at.Length) : string.Empty)));
    }

    // SPEC 9.4.4, 8.3, 23.1.2 (R7-E2 E2-3b, the Front's y2): a struct's inaccessible constraint clause and its contradicting clauses are two
    // independent failed requirements, both reported: the clause is the cause of the owner's Access record alone, no input of the owner's
    // other failure (RecordAccessOwner). The twin without the inaccessible clause reports the contradiction alone. A contradiction in the
    // premises' classes stays beside a sealed base's record too (8.2.3).
    [Theory]
    [InlineData("internal contract Hidden\npublic struct Box<T>\n    T is Hidden\n    T is i32\n    T is not i32\n", "1*InaccessibleBinding_Kd 1*InvalidConstraint_Kd")]
    [InlineData("public struct Box<T>\n    T is i32\n    T is not i32\n", "1*InvalidConstraint_Kd")]
    [InlineData("public struct Base\npublic struct Box<T, U, V>: Base\n    T is U\n    U is V\n    T is not V\n", "1*InvalidConstraint_Kd 1*InvalidTypeFormation_Kd")] // the sealed base's own record
    public void AnOwnersOwnFailureStaysBesideItsInaccessibleClause(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source + "public func main() => ()\n", "Application"));

    // SPEC 9.4.4, 23.1.2: a declaration's requirements are part of its API signature, so a clause that names a less accessible Contract is
    // one failed requirement, recorded at the clause. Its owner (a struct, a conformance use whose associated binding exposes it, a
    // Contract) fails only because of it: the owner's record names the clause as its cause and is derived. The twin is valid.
    [Theory]
    [InlineData("internal contract Hidden\n    associate Item\npublic struct Source\n    Self is Hidden\n    associate Hidden.Item is i32\npublic struct S<T>\n    T is Source.(Hidden).Item\n    public init() => ()\n", "InaccessibleBinding_Kd 7:5 T is Source.(Hidden).Item, inaccessible declaration 'Hidden'")] // acc-384s
    [InlineData("public contract Hidden\n    associate Item\npublic struct Source\n    Self is Hidden\n    associate Hidden.Item is i32\npublic struct S<T>\n    T is Source.(Hidden).Item\n    public init() => ()\n", "")] // acc-384s' twin
    [InlineData("internal contract Hidden\n    associate Item\npublic struct Source\n    Self is Hidden\n    associate Hidden.Item is i32\npublic contract Export\n    associate Element\npublic struct S\n    Self is Export\n    associate Export.Element is Source.(Hidden).Item\n    public init() => ()\n", "InaccessibleBinding_Kd 10:15 Export.Element is Source.(Hidden).Item, inaccessible declaration 'Hidden'")] // acc-347
    [InlineData("internal contract Hidden\npublic contract K<T>\n    T is Hidden\n", "InaccessibleBinding_Kd 3:5 T is Hidden, inaccessible declaration 'Hidden'")] // acc-827
    public void AnInaccessibleClauseIsItsOwnersOneRecord(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));

    // SPEC 9.4.4, 23.1.2, 23.3 (R7-E2 E2-4a): a function's record is located at the part of its own signature that shows the inaccessible
    // Type and relates that Type's declaration (RecordAccess). Two parameters exposing two private Types are two failed requirements, two
    // records (a6: M1); one private Type at two parts is one requirement shown twice, a record per part (a1s: G, the grouping's choice);
    // one part naming two private Types is one record relating the first its query met (r4: G, first only). The twins are valid.
    [Theory]
    [InlineData("public group Api\n    struct H1\n    struct H2\n    public func f(value: H1, other: H2) -> () => ()\n", "InaccessibleBinding_Kd 4:26 H1, inaccessible declaration 'H1'|InaccessibleBinding_Kd 4:37 H2, inaccessible declaration 'H2'")] // a6
    [InlineData("public group Api\n    public struct H1\n    public struct H2\n    public func f(value: H1, other: H2) -> () => ()\n", "")] // a6t
    [InlineData("struct H\npublic contract C\n    func f(value: H) -> H\n", "InaccessibleBinding_Kd 3:19 H, inaccessible declaration 'H'|InaccessibleBinding_Kd 3:25 H, inaccessible declaration 'H'")] // a1s
    [InlineData("public group Api\n    struct H1\n    struct H2\n    public struct Pair<A, B>\n    public func f(value: Pair<H1, H2>) -> () => ()\n", "InaccessibleBinding_Kd 5:26 Pair<H1, H2>, inaccessible declaration 'H1'")] // r4
    [InlineData("public group Api\n    public struct H1\n    public struct H2\n    public struct Pair<A, B>\n    public func f(value: Pair<H1, H2>) -> () => ()\n", "")] // r4t
    public void EachExposingPartOfASignatureIsItsOwnRecord(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmApiAccessChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("public struct Box<T>\n    T is Copy\npublic group Api\n    public func use<T>(value: (Box<T>, T))\n        T is Copy\n        ()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("API accessibility Binding failed.");
            }
        }));
    }

    // A function's two exposing parts rebind without allocating: RecordAccess's facts are a stack span and its numbering walks the
    // subject's kept problems (RecordNumbered).
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void TwoExposingPartsRebindWithoutAllocation()
    {
        var c = MinimalEmissionTest.Analyze("public group Api\n    struct H1\n    struct H2\n    public func f(value: H1, other: H2) -> () => ()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.False(c.Binding.Result.IsComplete);
    }
}
