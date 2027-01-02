// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public partial class AssociatedInferenceTest
{
    private const string InferredHeaderFails = """
        contract Z
            func z(self: ref/Self) -> i32
        struct Box<T is Z>
            public init() => ()
        contract C
            associate Item
            func get(self: ref/Self) -> Self.(C).Item
        struct S
            Self is C
            public init() => ()
            public func get(self: ref/Self) -> i32 => 1
            public func use(self: ref/Self, b: ref/Box<Self.(C).Item>) -> i32 => 1
        func f(s: ref/S, b: ref/Box<i32>) -> i32 => s.use(b)
        func g(s: ref/S, b: ref/Box<i32>) -> i32 => s.use(b)
        """;

    private const string InferredHeaderHolds = """
        contract Z
            func z(self: ref/Self) -> i32
        struct X
            Self is Z
            public init() => ()
            public func z(self: ref/Self) -> i32 => 1
        struct Box<T is Z>
            public init() => ()
        contract C
            associate Item
            func get(self: ref/Self) -> Self.(C).Item
        struct S
            Self is C
            public init() => ()
            public func get(self: ref/Self) -> X => X.init()
            public func use(self: ref/Self, b: ref/Box<Self.(C).Item>) -> i32 => 1
        func f(s: ref/S, b: ref/Box<X>) -> i32 => s.use(b)
        func g(s: ref/S, b: ref/Box<X>) -> i32 => s.use(b)
        """;

    private const string PqContracts = "contract P\n    associate X\n    associate Z\n    func x(self: ref/Self) -> Self.X\n    func z(self: ref/Self) -> Self.Z\ncontract Q\n    associate Y\n    associate W\n    func y(self: ref/Self) -> Self.Y\n    func w(self: ref/Self) -> Self.W\n";

    private const string PaFirstField = "struct PA\n    Self is P\n    public func x(self: ref/Self) -> PB.(Q).Y => 0\n    public func z(self: ref/Self) -> i32 => 0\n";

    private const string PbFirstField = "struct PB\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> PA.(P).Z => 0\n";

    // PLAN G949 S1-b2 C4: PA infers P.X from PB's Q.Y and PB infers Q.W from PA<i32>'s P.Z; PA's conformance is conditional, so it registers
    // after PB's although PA is declared first.
    private const string Mutual = PqContracts +
        "struct PA<T>\n    public init() => ()\n    Self is P when T is Copy\n        public func x(self: ref/Self) -> PB.(Q).Y => 0\n        public func z(self: ref/Self) -> i32 => 0\n" +
        "struct PB\n    public init() => ()\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> PA<i32>.(P).Z => 0\n";

    private const string MutualUses = "func use(a: ref/PA<i32>, b: ref/PB) -> ()\n    let x: i64 = a.x()\n    let z: i32 = a.z()\n    let y: i64 = b.y()\n    let w: i32 = b.w()\n    ()\n()";

    private const string MutualMismatch = "func use(a: ref/PA<i32>, b: ref/PB) -> ()\n    let x: bool = a.x()\n    let z: bool = a.z()\n    let y: bool = b.y()\n    let w: bool = b.w()\n    ()\n()";

    private const string MismatchRecords = "NoApplicableOverload_Kd: let x: bool = a.x() | NoApplicableOverload_Kd: let z: bool = a.z() | " +
        "NoApplicableOverload_Kd: let y: bool = b.y() | NoApplicableOverload_Kd: let w: bool = b.w()";

    // Each binding of Twice names both of its source's, and Hold stores one of them (PLAN G4422).
    private const string TwiceContracts = "contract Two\n    associate A\n    associate B\nstruct Twice<S is Two>\n    Self is Two\n    associate Two.A is (S.(Two).A, S.(Two).B)\n" +
        "    associate Two.B is (S.(Two).B, S.(Two).A)\nstruct Hold<S is Two>\n    public let a: S.(Two).A\n";

    private const string Through = TwiceContracts + "contract Src\n    associate Item\n    func get(self: ref/Self) -> Self.(Src).Item\n" +
        "struct Box<T is Src>\n    Self is Two\n    associate Two.A is (T.(Src).Item, One.(Src).Item, T.(Src).Item)\n    associate Two.B is T.(Src).Item\n" +
        "struct Last\n    Self is Src\n    public func get(self: ref/Self) -> Twice<Box<One>>.(Two).A => $abort(\"get\")\nstruct One\n    Self is Src\n    public func get(self: ref/Self) -> i32 => 1\n";

    private const string Between = TwiceContracts + PqContracts + PaFirstField + "struct At<T is P>\n    Self is Two\n    associate Two.A is T.(P).X\n    associate Two.B is T.(P).Z\n" +
        "struct PB\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> (At<PA>.(Two).B, PA.(P).Z, At<PA>.(Two).B) => $abort(\"w\")\n";

    // SPEC 8.5.5's evidence per position: D's `pair` gives i32 and E's X, E's `a` gives D's X (PairE) or i32 (PairFixedE); a row adds P's requirement.
    private const string PairContracts = "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract P\n    associate X\n";

    private const string PairD = "struct D\n    Self is P\n    public func pair(self: ref/Self) -> (i32, E.(C).X) => $abort(\"pair\")\n";

    private const string PairFunctionD = "struct D\n    Self is P\n    public func pair(self: ref/Self) -> (i32) -> E.(C).X => $abort(\"pair\")\n";

    private const string PairReadD = "struct D\n    Self is P\n    public func pair(self: ref/Self) -> E.(C).X => $abort(\"pair\")\n";

    private const string PairSharedD = "struct D\n    Self is P\n    public func pair(self: ref/Self) -> (Option<E.(C).X>, Option<E.(C).X>) => $abort(\"pair\")\n";

    private const string PairE = "struct E\n    Self is C\n    public func a(self: ref/Self) -> D.(P).X => $abort(\"a\")\n";

    private const string PairFixedE = "struct E\n    Self is C\n    public func a(self: ref/Self) -> i32 => 0\n";

    private const string AltContracts = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\n";

    private const string AltD = "struct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => 0\n";

    private const string AltE = "struct E\n    Self is EC\n    public func w(self: ref/Self) -> D.(DC).X => 0\n";

    private const string ChainContracts = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\n";

    private const string ChainA = "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\n";

    private const string ChainB = "struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(HA).Item => 0\n";

    private const string InferredBase = "open struct B0<X>\n    public func get(self: ref/Self) -> i32 => 1\n";

    private const string MergedIter = "contract HasItem\n    associate Item\nstruct SrcI\n    Self is HasItem\n    associate HasItem.Item is i32\n    public init() => ()\ncontract Iter<T>\n    associate Tag\n    func tag(self: ref/Self) -> Self.Tag\ncontract Q<U, V>: Iter<U>, Iter<V>\n";

    // PLAN G375: a signature completed by associated inference is judged complete; its clause fails or holds as written.
    [Theory]
    [InlineData(InferredHeaderFails, "2*NoApplicableOverload_Kd 3*UnsatisfiedConstraint_Kd")]
    [InlineData(InferredHeaderHolds, "clean")]
    public void ASignatureCompletedByInferenceIsJudgedComplete(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 8.6, 8.6.3, 23.1.2 (R7-N6; G1141-B2): an ancestor path verified inside its root's check judges its own requirements, so after Q's
    // own failed inference of `Other`, C's missing `f` at the same clause is reported too (r2; lost before, Q13 class 4: an independent
    // record regained). Its twins, whose ancestors' failures are inferences of their own (r1: C's `Item`; r3: C's `Item` beside D's
    // `Other`), keep their records. `=> value` without @move is each `take`'s and `read`'s own TransferRequired_Kd.
    [Theory]
    [InlineData("r1", "contract C\n    associate Item\n    func read<T>(value: T) -> Self.Item\ncontract Q: C\n    associate Other\n    func take<T>(value: T) -> Self.Other\nstruct S\n    Self is Q\n    public func read<U>(value: U) -> U => value\n    public func take<U>(value: U) -> U => value\n", "2*AssociatedTypeInferenceFailed_Kd 2*TransferRequired_Kd")]
    [InlineData("r2", "contract C\n    func f() -> i32\ncontract Q: C\n    associate Other\n    func take<T>(value: T) -> Self.Other\nstruct S\n    Self is Q\n    public func take<U>(value: U) -> U => value\n", "1*AssociatedTypeInferenceFailed_Kd 1*MissingContractImplementation_Kd 1*TransferRequired_Kd")]
    [InlineData("r3", "contract C\n    associate Item\n    func read<T>(value: T) -> Self.Item\ncontract D\n    associate Other\n    func take<T>(value: T) -> Self.Other\ncontract Q: C, D\nstruct S\n    Self is Q\n    public func read<U>(value: U) -> U => value\n    public func take<U>(value: U) -> U => value\n", "2*AssociatedTypeInferenceFailed_Kd 2*TransferRequired_Kd")]
    public void AnAncestorInsideItsRootsCheckReportsItsOwnRequirements(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {DiagnosticCorpus.RecordProfile(program + "\npublic func main() => ()\n", "Application")}");

    // SPEC 8.5.5, 23.1.2 (rule W; R7-E5 c2-decl, twin ic2 labelled from SPEC first): P's Item is inferred from C's requirement `read`, so the
    // P conformance reads the C path's evidence; C's path fails (`other` is not implemented) and invalidates it, and the consumer's use rests
    // on the source's use (RestOnPart): only the source's record (before: the consumer's own UnprovenConstraint_Kd, a dependent record).
    [Fact]
    public void AnInvalidatedInferenceConsumerRestsOnItsSource()
        => Assert.Equal("1*MissingContractImplementation_Kd", DiagnosticCorpus.RecordProfile("contract P\n    associate Item\ncontract C: P\n    func read() -> Self.Item\n    func other() -> i32\nstruct S\n    Self is C\n    Self is P\n    public func read() -> i32 => 1\npublic func main() => ()\n"));

    // SPEC 8.3.2, 8.6.1, 9.7.3, 23.1.2 (PLAN Q-1724): the header of S's `w` waits for E's value, which has no source, so it binds inside the check of
    // `S is W`. Its other part is read there as a header's is before the checks: its Type (D<B>'s X is the i32 that W asks for), while the
    // condition that its use owes, and whether a nested Type is an associated one too, are judged behind the headers, each with its own record.
    [Theory]
    [InlineData("value", "D<B>.(Q).X", "MissingContractImplementation_Kd: Self is Q")]
    [InlineData("condition", "D<N>.(Q).X", "MissingContractImplementation_Kd: Self is Q | UnsatisfiedConstraint_Kd: public func w(self: ref/Self, x: D<N>.(Q).X) -> E.(Q).X => $abort(\"w\")")]
    [InlineData("ambiguous", "D<B>.X", "AmbiguousBinding_Kd: public func w(self: ref/Self, x: D<B>.X) -> E.(Q).X => $abort(\"w\") | MissingContractImplementation_Kd: Self is Q | MissingContractImplementation_Kd: Self is W")]
    public void AHeaderThatBindsLateIsReadAsEveryHeader(string form, string part, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, "contract K\n    func k(self: ref/Self) -> i32\ncontract Q\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => 1\nstruct N\nstruct D<T>\n    Self is Q when T is K\n        public func a(self: ref/Self) -> i32 => 1\n    public struct X\nstruct E\n    Self is Q\ncontract W\n    func w(self: ref/Self, x: i32) -> i32\nstruct S\n    Self is W\n    public func w(self: ref/Self, x: " + part + ") -> E.(Q).X => $abort(\"w\")\npublic func main() => ()\n", records);

    // SPEC 8.4.3, 8.5.1, 8.5.5 (G1554): V2 is MyNum entails Addable<V2>, the identity MyNum's `Addable<Self>` names at V2
    // (ConformanceInstance), so its Output is inferred from `added` (t1) or specified unqualified (t2), and a qualifier naming no
    // conformance of V2 is the qualifier's one record while Output is still inferred (t6; t6b's `mis` keeps its own record at its
    // return). Each valid row was rejected (AssociatedTypeInferenceFailed_Kd, ArithmeticSelection_Kd, InvalidArithmeticConformance_Kd);
    // t6's and t6b's AssociatedTypeInferenceFailed_Kd and the operator's ArithmeticSelection_Kd were false (Q13 corrections).
    [Theory]
    [InlineData("t1-inf", "")]
    [InlineData("t2-unq", "    associate Output is V2\n")]
    public void AnImpliedIdentitysAssociatedTypeIsTheConformingTypes(string form, string specification)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1554]", ImpliedV2(specification, string.Empty), string.Empty);

    [Theory]
    [InlineData("t6-badq", "", "InvalidAssociatedType_Kd 4:15 Addable<i32>.Output is V2")]
    [InlineData("t6b-inferred", "func mis(a: ref/V2, b: ref/V2) -> i64\n    return a + b\n", "InvalidAssociatedType_Kd 4:15 Addable<i32>.Output is V2 | TypeMismatch_Kd 13:12 a + b")]
    public void AQualifierNamingNoConformanceIsItsOneRecord(string form, string tail, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {string.Join(" | ", DiagnosticCorpus.LocatedRecords(ImpliedV2("    associate Addable<i32>.Output is V2\n", tail)))}");

    [Theory]
    [InlineData("Self.Item", "i32", "42", "i32")]
    [InlineData("Self.Item", "f32", "1.0", "f32")]
    [InlineData("Option<Self.Item>", "Option<i32>", "Option<i32>.None", "i32")]
    [InlineData("(Self.Item, bool)", "(i32, bool)", "(42, true)", "i32")]
    [InlineData("[2 of Self.Item]", "[2 of i32]", "[1, 2]", "i32")]
    [InlineData("Self.Item", "()", "()", "()")]
    [InlineData("Self.Item", "(i32, bool)", "(42, true)", "Tuple")]
    public void DeclaredResultSuppliesCompleteType(string required, string actual, string body, string inferred)
    {
        var c = Bound($"contract C\n    associate Item\n    func read() -> {required}\nstruct S\n    Self is C\n    public func read() -> {actual} => {body}");
        Assert.Equal(inferred, Assert.Single(Definition(c).AssociatedTypes).Value.Name);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData("struct S<T>")]
    [InlineData("enum S<T>")]
    public void GenericDefinitionsRetainTheirTypeParameter(string declaration)
    {
        var c = Bound("contract C\n    associate Item\n    func read(value: Self) -> Self.Item\n" + declaration + "\n    Self is C\n" + (declaration.StartsWith("enum", StringComparison.Ordinal) ? "    Empty\n" : string.Empty) + "    public func read(value: Self) -> T => $abort(\"unused\")");
        Assert.Equal(BoundTypeKind.Parameter, Assert.Single(Definition(c).AssociatedTypes).Value.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("    associate C.Item is Copy\n")]
    [InlineData("    associate C.Item is i32\n")]
    public void ExplicitAndCapabilityOnlySpecificationsShareTheMapping(string specification)
    {
        var c = Bound("contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n" + specification + "    public func read() -> i32 => 1");
        Assert.Equal("i32", Assert.Single(Definition(c).AssociatedTypes).Value.Name);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(" and P", "")]
    [InlineData(" and P", "contract L: P\ncontract R: P\n")]
    public void RedundantParentSharesEvidenceWithoutRequiringAChildCertificate(string direct, string diamond)
    {
        var parents = diamond.Length == 0 ? "P" : "L, R";
        var c = Bound("contract P\n    associate Item\n" + diamond + "contract C: " + parents + "\n    func read() -> Self.Item\nstruct S\n    Self is C" + direct + "\n    public func read() -> i32 => 1");
        Assert.Equal("i32", Assert.Single(Definition(c).AssociatedTypes).Value.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameNominalUnitNeverChainsInference(bool reverse)
    {
        var clauses = reverse ? "    Self is D\n    Self is C" : "    Self is C\n    Self is D";
        var source = "contract C\n    associate Item\n    func read() -> Self.Item\ncontract D\n    associate Output\n    func make() -> Self.Output\nstruct S\n" + clauses + "\n    public func read() -> i32 => 1\n    public func make() -> Self.(C).Item => 1";
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
        Assert.False(c.Bind().IsComplete);
        Assert.True(Definition(c).IsVerified);
        Assert.False(Definition(c, "D").IsVerified);
        Bound(source.Replace("    public func read()", "    associate C.Item is i32\n    public func read()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentExternalTypeValuesDoNotDependOnDeclarationOrder(bool reverse)
    {
        const string contract = "contract C\n    associate Item\n    func read() -> Self.Item\n";
        const string origin = "struct Origin\n    Self is C\n    public func read() -> i32 => 1\n";
        const string consumer = "struct S\n    Self is C\n    public func read() -> Origin.(C).Item => 1\n";
        var c = Bound(contract + (reverse ? consumer + origin : origin + consumer));
        Assert.Equal("i32", Assert.Single(Definition(c).AssociatedTypes).Value.Name);
    }

    [Fact]
    public void NominalMutualReferencesNeedNoConformanceCycle()
    {
        Bound("contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> Other => Other.init()\nstruct Other\n    Self is C\n    public func read() -> S => S.init()");
    }

    [Theory]
    [InlineData("func read(value: Self.Item) -> Self.Item", "public func read(value: i32) -> i32 => value")]
    [InlineData("func read<T>(value: T) -> Self.Item", "public func read<U>(value: U) -> U => value")]
    [InlineData("func read(self: ref/Self) -> Self.Item", "public func read(self: ref/Self) -> ref/Self => self")]
    [InlineData("func read() -> Self.Item\n    func other() -> Self.Item", "public func read() -> i32 => 1\n    public func other() -> f32 => 1.0")]
    [InlineData("func read() -> Option<Self.Item>", "public func read() -> i32 => 1")]
    [InlineData("func read() -> (i32) -> Self.Item", "public func read() -> (i32) -> i32 => $abort(\"unused\")")]
    [InlineData("property item: Self.Item has get", "public let item: i32 = 1")]
    public void ExcludedEvidenceCannotCertifyAConformance(string requirement, string implementation)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Item\n    " + requirement + "\nstruct S\n    Self is C\n    " + implementation);
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c).IsVerified);
        Assert.False(c.Bind().IsComplete);
    }

    [Fact]
    public void OmittedResultIsUnitWithoutBodyInference()
    {
        var c = Bound("contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() => 123");
        Assert.Same(BoundType.Unit, Assert.Single(Definition(c).AssociatedTypes).Value);
    }

    [Fact]
    public void IteratorUsesThePublishedFamilyEquality()
    {
        var c = Bound("struct S\n    Self is Iterator\n    public func next(self: uniq/Self) -> Option<i32> => Option<i32>.None");
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var definition = c.Binding.GetConformanceDefinition(type.TypeOf()!, c.Library.Iterator)!;
        Assert.Contains(definition.AssociatedTypes, x => x.Key.Symbol.Name == "Item" && x.Value.Name == "i32");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OuterOriginsArePreservedWithOrWithoutExplicitSpecification(bool explicitBinding)
    {
        var source = "struct S {origin source}\n    contract C\n        associate Item\n        func read(self: ref/Self) -> Self.Item\n    Self is C\n" +
            (explicitBinding ? "    associate C.Item is ref{source}/i32\n" : string.Empty) +
            "    let value: ref{source}/i32\n    public func read(self: ref/Self) -> ref{source}/i32 => self.value";
        var c = Bound(source);
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var contract = type.NestedContainers.Single(x => x.Name == "C");
        var bound = Assert.Single(c.Binding.GetConformanceDefinition(type.TypeOf()!, Assert.Single(type.ConstraintNodes).ConstraintOf()!.Contract!)!.AssociatedTypes).Value;
        Assert.Equal(SemanticsKind.Ref, bound.Semantics);
        Assert.Same(type, bound.Origin!.Binder);
    }

    [Fact]
    public void AWholeFunctionTypeKeepsItsOwnBinders()
    {
        var c = Bound("contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> (ref/i32) -> ref/i32 => $abort(\"unused\")");
        Assert.Equal(BoundTypeKind.Function, Assert.Single(Definition(c).AssociatedTypes).Value.Kind);
    }

    [Theory]
    [InlineData("Copy", true)]
    [InlineData("Owned", false)]
    public void ConditionalChildEvidenceNeedsItsPremisesAtTheParent(string condition, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("contract P\n    associate Item\ncontract C: P\n    func read() -> Self.Item\nstruct S<T is Copy>\n    Self is P\n    Self is C when T is " + condition + "\n    public func read() -> i32 => 1");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    // SPEC 8.5.5, 8.8.2 (PLAN G695): inference identifies a requirement's implementation with the path's Self normalized in its
    // conformance scope, as verification does, under an identity condition: declared on the Type or found in its base, E is i32; where
    // the condition is refuted the use has no conformance, never a missing implementation. `Y is Copy` is the control.
    [Theory]
    [InlineData("open struct B1<Y>\n    Self is D when Y is Option<i32>\n    public func get(self: ref/Self) -> i32 => 1\n", "B1<Option<i32>>", "clean")]
    [InlineData(InferredBase + "open struct B1<Y> : B0<Y>\n    Self is D when Y is Option<i32>\n", "B1<Option<i32>>", "clean")]
    [InlineData(InferredBase + "open struct B1<Y> : B0<Y>\n    Self is D when Y is Option<i32>\n", "B1<i64>", "1*NoApplicableOverload_Kd")]
    [InlineData(InferredBase + "open struct B1<Y> : B0<Y>\n    Self is D when Y is Copy\n", "B1<i32>", "clean")]
    public void InferenceUnderAnIdentityConditionIdentifiesTheImplementation(string declarations, string use, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("contract D\n    associate E\n    func get(self: ref/Self) -> E\nfunc use<T is D>(value: ref/T)\n    ()\n" + declarations + "func t(v: ref/" + use + ") => use(v)\n"));

    [Fact]
    public void LaterInvalidEvidenceCannotCertifyARedundantParent()
    {
        var c = CompilationTestHelper.ParseSuccess("public contract P\n    associate Item\npublic contract C: P\n    func read() -> Self.Item\npublic struct S\n    Self is C and P\n    internal func read() -> i32 => 1");
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c, "P").IsVerified);
        Assert.All(Definition(c, "P").Paths, static x => Assert.False(x.IsVerified));
    }

    [Fact]
    public void EditingResultsInvalidatesEvidenceAndRecoversWithoutOldValues()
    {
        const string source = "contract C\n    associate Item\n    func read() -> Self.Item\n    func other() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> i32 => 1\n    public func other() -> i32 => 2";
        var c = Bound(source);
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var function = type.Members.OfType<FunctionKoto>().First(x => x.Name == "other");
        var original = function.ReturnType!;
        var donor = KotoTree.Walk(CompilationTestHelper.ParseSuccess("func other() -> f32 => 1.0").Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "other").ReturnType!;
        ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
        AssociatedInferenceMetrics? recovered = null;
        for (var i = 0; i < 3; i++)
        {
            Assert.True(KotoHelper.Replace(function, original, donor));
            Assert.False(c.Bind().IsComplete);
            Assert.False(Definition(c).IsVerified);
            Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.AssociatedTypeInferenceFailed_Kd);
            Assert.True(KotoHelper.Replace(function, donor, original));
            Assert.True(c.Bind().IsComplete, Describe(c));
            Assert.Equal("i32", Assert.Single(Definition(c).AssociatedTypes).Value.Name);
            if (recovered is { } retained)
            {
                Assert.Equal(retained, c.Binding.AssociatedMetrics);
            }

            recovered = c.Binding.AssociatedMetrics;
        }
    }

    // PLAN G3554 (SPEC 8.5.5, 8.3.2): a value completed through B's declared conformance rests on it. The edit that makes B's `Self is Flag`
    // `Self is Other` leaves the records of a fresh Bind of the edited text and no value, and the reverse edit brings the value back.
    [Fact]
    public void EditingAConditionsEvidenceTakesItsValueAndBringsItBack()
    {
        const string Flag = "    Self is Flag\n";
        const string Other = "    Self is Other\n";
        const string Source = UnjudgedHead + "contract Other\nstruct B\n" + Flag + "struct S<T is B>\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n";
        var c = Bound(Source);
        var fresh = CompilationTestHelper.ParseSuccess(Source.Replace(Flag, Other, StringComparison.Ordinal), "associated-inference.kimi");
        Assert.False(fresh.Bind().IsComplete);
        Assert.Contains(fresh.Binding.Issues, static x => x.Code == DiagnosticCode.AssociatedTypeInferenceFailed_Kd);
        var clause = Assert.Single(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "B").ConstraintNodes);
        var original = clause.Right;
        var replacement = Assert.Single(CompilationTestHelper.ParseSuccess("contract Other\nstruct R\n" + Other).Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "R").ConstraintNodes).Right;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("i32", Assert.Single(Definition(c).AssociatedTypes).Value.Name);
            Assert.True(KotoHelper.Replace(clause, original, replacement));
            Assert.False(c.Bind().IsComplete);
            Assert.Equal(Describe(fresh), Describe(c));
            Assert.Empty(Definition(c).AssociatedTypes);
            Assert.True(KotoHelper.Replace(clause, replacement, original));
            Assert.True(c.Bind().IsComplete, Describe(c));
        }

        Assert.Equal("i32", Assert.Single(Definition(c).AssociatedTypes).Value.Name);
    }

    [Fact]
    public void PublicDiagnosticsRetainTheCauseSourceAndIndependentError()
    {
        const string source = "contract C\n    associate Item\n    func read<T>(value: T) -> Self.Item\nstruct S\n    Self is C\n    public func read<U>(value: U) -> U => value\nlet wrong: i32 = true";
        var path = Path.GetFullPath("associated-inference.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics, static x => x.Code == "AssociatedTypeInferenceFailed_Kd");
        Assert.Contains(result.Diagnostics, static x => x.Code == "TypeMismatch_Kd");
        Assert.Contains(error.Reason!, static x => x.Name == "reason" && x.Value.Contains("outside the conformance scope", StringComparison.Ordinal));
        Assert.Contains(error.Related!, static x => x.Role == "result");
        Assert.Contains(error.Related!, static x => x.Role == "binder");
        Assert.Empty(error.Repairs ?? []);
        Assert.Contains("outside the conformance scope", System.Text.Json.JsonSerializer.Serialize(result));
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("outside the conformance scope", console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var records = DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Contains(records, static x => x.Code == "AssociatedTypeInferenceFailed_Kd");
        }
    }

    [Fact]
    public void HoverShowsVerifiedInferredBindingsAndTheirDeclarationSource()
    {
        const string source = "contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> i32 => 1";
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.CollectHover = true;
        c.Kotonoha.AddSource(new("associated-inference.kimi", source));
        Assert.True(c.Bind().IsComplete, Describe(c));
        var snapshot = HoverBuilder.Create(c);
        var document = Assert.Single(snapshot.Documents).Value;
        var entry = document.Entries[document.Find(source.IndexOf("struct S", StringComparison.Ordinal) + 7)];
        var rendered = HoverRenderer.Render(entry.Info, false, HoverPlacement.Canonical).Body!;
        Assert.Contains("Inferred associate C.Item is i32", rendered);
        Assert.Contains("source: read declared result", rendered);
        Assert.Single(Assert.Single(Definition(c).Paths).InferenceEvidence);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InferredAndExplicitMappingsExecuteThroughGenericCallsAndFunctionItems(bool explicitBinding)
    {
        var source = """
            contract C
                associate Item
                func read() -> Self.Item
            struct S
                Self is C
                SPECIFICATION
                public func read() -> i32 => 42
            func use<T is C>() -> i32
                T.(C).Item is i32
                return T.read()
            let item = S.read
            require item() == 42 else => $abort("item")
            require use<S>() == 42 else => $abort("generic")
            Console.writeLine("inference")
            """.Replace("SPECIFICATION", explicitBinding ? "associate C.Item is i32" : string.Empty, StringComparison.Ordinal);
        ScalarEmissionTest.EmitFixture("AssociatedInference" + (explicitBinding ? "Explicit" : "Inferred"), source, "inference\n");
    }

    [Theory]
    [InlineData("declarations", 12)]
    [InlineData("requirements", 12)]
    [InlineData("candidates", 12)]
    [InlineData("depth", 6)]
    [InlineData("shared", 6)]
    [InlineData("refinement", 12)]
    [InlineData("external", 12)]
    [InlineData("refused", 12)]
    [InlineData("views", 12)]
    [InlineData("unrelated", 12)]
    public void ScalingWorkloadsPreserveExplicitAndInferredOutcomes(string axis, int size)
    {
        foreach (var explicitBinding in new[] { false, true })
        {
            foreach (var program in Verification.AssociatedInferenceWorkloads.InThreeOrders(Verification.AssociatedInferenceWorkloads.Create(axis, size, explicitBinding)))
            {
                var c = CompilationTestHelper.ParseSuccess(program);
                Holds();
                var storage = c.Binding.AssociatedMetrics;
                for (var i = 0; i < 3; i++)
                {
                    Holds();
                    Assert.Equal(storage, c.Binding.AssociatedMetrics);
                }

                c.Kotonoha.AddSource(new("unrelated.kimi", "func unrelated() -> i32 => 1"));
                Holds();

                void Holds() => Assert.True(Verification.AssociatedInferenceWorkloads.Holds(c, axis, size, explicitBinding), Describe(c));
            }
        }
    }

    [Fact]
    public void KnownResultPortionsRetainOrdinaryOriginCompatibility()
    {
        Bound("struct S {origin longer, origin shorter}\n    longer outlives shorter\n    contract C\n        associate Item\n        func read() -> (Self.Item, ref{shorter}/i32)\n    Self is C\n    public func read() -> (i32, ref{longer}/i32) => $abort(\"unused\")");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ConflictingOriginsNeedAnExplicitCompatiblePublicType(bool explicitBinding, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("struct S {origin longer, origin shorter}\n    longer outlives shorter\n    contract C\n        associate Item\n        func read() -> Self.Item\n        func other() -> Self.Item\n    Self is C\n" +
            (explicitBinding ? "    associate C.Item is ref{shorter}/i32\n" : string.Empty) +
            "    public func read() -> ref{longer}/i32 => $abort(\"unused\")\n    public func other() -> ref{shorter}/i32 => $abort(\"unused\")");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Fact]
    public void OtherRequirementsCanMatchAfterCompletionWithoutSupplyingEvidence()
    {
        Bound("contract C\n    associate Item\n    func read() -> Self.Item\n    func consume(value: Self.Item)\nstruct S\n    Self is C\n    public func read() -> i32 => 1\n    public func consume(value: i32) => ()");
    }

    [Theory]
    [InlineData("ref/i32", "")]
    [InlineData("ref{a}/i32", "        a outlives static\n        static outlives a\n")]
    public void PartialResultsCompleteIndependentOriginsWithTheOrdinaryHeader(string result, string clause)
    {
        var c = Bound("contract C\n    associate Item\n    associate Other\n    func read() -> (Self.Item, Self.Other)\n    func other() -> Self.Other\nstruct S\n    Self is C\n    public func read" + (clause.Length == 0 ? string.Empty : " {origin a} ") + "() -> (" + result + ", Self.Other)\n" + clause + "        $abort(\"unused\")\n    public func other() -> i32 => 1");
        var item = Definition(c).AssociatedTypes.Single(x => x.Key.Symbol.Name == "Item").Value;
        Assert.Equal(SemanticsKind.Ref, item.Semantics);
        Assert.Same(BoundOrigin.Static, item.Origin);
    }

    [Theory]
    [InlineData("contract C\n    associate Item is Copy\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> string => \"x\"")]
    [InlineData("contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> Other.(C).Item => 1\nstruct Other\n    Self is C\n    public func read() -> S.(C).Item => 1")]
    [InlineData("contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> i32 => 1\n    public func read() -> f32 => 1.0")]
    public void CapabilitiesCyclesAndDuplicateDeclarationsRemainErrors(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c).IsVerified);
    }

    [Fact]
    public void Vec2InfersAllFourIndependentArithmeticOutputs()
    {
        const string source = """
            struct Vec2
                Self is Addable<Self> and Multipliable<f32> and LeftMultipliable<f32> and Negatable
                public let x: f32
                public let y: f32
                public init(x: f32, y: f32)
                    self.x = x
                    self.y = y
                drop => ()
                public func added(self: ref/Self, right: ref/Self) -> Self
                    return Self.init(self.x + right.x, self.y + right.y)
                public func multiplied(self: ref/Self, right: ref/f32) -> Self
                    return Self.init(self.x * right, self.y * right)
                public func multipliedFrom(left: ref/f32, self: ref/Self) -> Self
                    return self.multiplied(left)
                public func negated(self: ref/Self) -> Self
                    return Self.init(-self.x, -self.y)
            let value = Vec2.init(3.0, 4.0)
            let sum = value + value
            let right = value * 2.0
            let left = 2.0 * value
            let opposite = -value
            require sum.x == 6.0 and sum.y == 8.0 else => $abort("sum")
            require right.x == left.x and right.y == left.y else => $abort("directions")
            require opposite.x == -3.0 and opposite.y == -4.0 else => $abort("negation")
            Console.writeLine("vec2")
            """;
        ScalarEmissionTest.EmitFixture("AssociatedInferenceVec2", source, "vec2\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmInferenceAndRetainedWitnessesAllocateNothing()
    {
        var c = Bound("contract C\n    associate Item\n    func read() -> Option<Self.Item>\nstruct S\n    Self is C\n    public func read() -> Option<i32> => Option<i32>.None");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Inference lost its retained conformance.");
            }
        }));
    }

    // R7-E2 E2-5b: an inference hole's problem keeps its facts in the report's storage and one kept list (InferenceFacts), so a warm
    // rebind of a failing hole allocates nothing either.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AFailingInferenceHoleRebindsWithoutAllocation()
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item\n    func read<T>(value: T) -> Self.Item\nstruct S\n    Self is C\n    public func read<U>(value: U) -> U => value@move\n");
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.AssociatedTypeInferenceFailed_Kd);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.False(c.Binding.Result.IsComplete);
    }

    // PLAN G3554: a hole whose source is undecided (its condition asked again at the check) allocates nothing in a warm rebind either.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AnUndecidedInferenceHoleRebindsWithoutAllocation()
    {
        var c = MinimalEmissionTest.Analyze(UnjudgedHead + "struct D<T is B>\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is Copy\npublic func main() => ()\n");
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.False(c.Binding.Result.IsComplete);
    }

    // PLAN G3554: the conformances that an inference request checks (VerdictInRequest), an heir of two bases among them, keep their
    // verdicts and witness sets in pooled storage: a warm rebind allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AConditionProvenInARequestRebindsWithoutAllocation()
    {
        var c = Bound(UnjudgedHead + "struct D<T is H>\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nopen struct B\n    Self is Flag\nopen struct G: B\n    public let z: i32 = 0\nstruct H: G\n    public let y: i32 = 0\npublic func main() => ()\n");
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The condition lost its proof.");
            }
        }));
    }

    // O-639 (e) A1c: a Type with two direct paths and a key not one object (agree-held-w) has an agreement entry each pass, reused in place
    // with its Reads, states and joint head scopes: a warm rebind allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AHeldAgreementRebindsWithoutAllocation()
    {
        var c = Bound(AgreeHeldW);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The held agreement lost its proof.");
            }
        }));
    }

    // O-639 (e) A1b (design-a1b-align §6, C2): another inferring definition reads a held clause's binding through a projection (a1b-alg-rd:
    // Uu's Item through R2.(Qv<i32>).X), so R2's held clause, its reference entry and the pair's Type head are rebuilt each pass in pooled
    // storage (HeldClauses by HeldClauseCount, TypeHeads): a warm rebind allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AHeldClauseReadThroughAProjectionRebindsWithoutAllocation()
    {
        var c = Bound("contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract Qv<T>\n    associate X\n    func x(self: ref/Self) -> Self.X\n" +
            "contract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\nstruct Vv\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n" +
            "struct R2\n    Self is P1v<Vv.(HasItem).Item>\n    Self is P2v<i32>\n    associate X is i32\n    public func x(self: ref/Self) -> i32 => 0\n" +
            "struct Uu\n    Self is HasItem\n    public func item(self: ref/Self) -> R2.(Qv<i32>).X => 0\n()\n");
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The held clause lost its answer.");
            }
        }));
    }

    // O-639 (e) A3: two identities whose references may meet as written (a3-xref-o: It<A> and It<i32>) have agreement
    // entries each pass, read with their overlap (WrittenOverlap's scope, its memo and the pass list reused in place), and the verdict reads
    // the same overlap: a warm rebind allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ACrossReferenceAgreementRebindsWithoutAllocation()
    {
        var c = Bound("contract It<T>\n    associate X\ncontract J1<T>: It<T>\ncontract J2<T>: It<T>\nstruct S<A>\n    Self is J1<A> when A is Copy\n        associate It<A>.X is A\n" +
            "    Self is J2<i32> when A is Copy\n        associate It<i32>.X is i32\nfunc f<B is i32>(y: B) -> S<B>.(It<i32>).X\n    return y\n()\n");
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The cross agreement lost its proof.");
            }
        }));
    }

    // O-639 (e) AD (design §2.1, §7, C7): an inferring definition whose head has an identity premise (inf-id) compares a's and b's evidence
    // in its key head (HeadScope(path, key)), which the path keeps and resets in place (KeyHeads): a warm rebind allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AnInferenceComparedInItsHeadRebindsWithoutAllocation()
    {
        var c = Bound(AdInfId);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The head lost its identity premise.");
            }
        }));
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 8.5.5, 8.3.3 Finality: a value inferred for another definition is usable as soon as it is determined, so PA and PB complete each other in
    // every order of the definitions, of the requirements and of the implementations.
    [InlineData("C4", "pa-first", PqContracts + PaFirstField + PbFirstField, "")]

    // SPEC 8.5.5: evidence that needs a value of the current definition held pending supplies none, so D.X is a's i32, and E.W reads the determined D.X.
    [InlineData("C4", "alt-d", AltContracts + AltD + AltE, "")]

    // SPEC 8.5.5: B.Value is inferred from A.Item, so A.Other has no evidence although the graph is acyclic; the failure's resting records stay open. An
    // explicit A.Item is a frozen premise (chain-x).
    [InlineData("guard", "chain-a", ChainContracts + ChainA + ChainB, "AssociatedTypeInferenceFailed_Kd: Self is HA | ...")]
    [InlineData("guard", "chain-x", ChainContracts + "struct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\n" + ChainB, "")]

    // SPEC 8.5.5: a value depends on what stands at its own position alone, so D.X is i32 beside a sibling that reads E.X, itself D.X (sib); a
    // sibling that is a position to infer has E's own bool (sib-value), or no evidence where E.X is D.X, which stands (sib-own). A whole Tuple
    // or Function Type at the position keeps every dependency it holds: E's own i32 is usable (whole, function), D.X read through E.X is not
    // (whole-own, function-own). A result that is E.X alone is read as E's Type: Option<i32> has the position (read), an array none (read-none).
    [InlineData("guard", "sib", PairContracts + "    func pair(self: ref/Self) -> (Self.X, i32)\n" + PairD + PairE, "")]
    [InlineData("guard", "sib-value", PairContracts + "    associate Z\n    func pair(self: ref/Self) -> (Self.X, Self.Z)\n" + PairD + "struct E\n    Self is C\n    public func a(self: ref/Self) -> bool => $abort(\"a\")\n", "")]
    [InlineData("guard", "sib-own", PairContracts + "    associate Z\n    func pair(self: ref/Self) -> (Self.X, Self.Z)\n" + PairD + PairE, "AssociatedTypeInferenceFailed_Kd: Self is P")]
    [InlineData("guard", "whole", PairContracts + "    func pair(self: ref/Self) -> Self.X\n" + PairD + PairFixedE, "")]
    [InlineData("guard", "whole-own", PairContracts + "    func pair(self: ref/Self) -> Self.X\n" + PairD + PairE, "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is P")]
    [InlineData("guard", "function", PairContracts + "    func pair(self: ref/Self) -> Self.X\n" + PairFunctionD + PairFixedE, "")]
    [InlineData("guard", "function-own", PairContracts + "    func pair(self: ref/Self) -> Self.X\n" + PairFunctionD + PairE, "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is P")]
    [InlineData("guard", "read", PairContracts + "    func pair(self: ref/Self) -> Option<Self.X>\n" + PairReadD + "struct E\n    Self is C\n    public func a(self: ref/Self) -> Option<i32> => $abort(\"a\")\n", "")]
    [InlineData("guard", "read-none", PairContracts + "    func pair(self: ref/Self) -> Option<Self.X>\n" + PairReadD + "struct E\n    Self is C\n    public func a(self: ref/Self) -> [2 of i32] => $abort(\"a\")\n", "AssociatedTypeInferenceFailed_Kd: Self is P")]

    // SPEC 8.5.5: one part of the result at two positions, one Type to the compiler, is evidence at each by itself: for X and Z (shared), and for X
    // beside a fixed Option<i32> (shared-fixed). Where the part reads D.X, no position to infer has evidence (shared-own, shared-fixed-own).
    [InlineData("guard", "shared", PairContracts + "    associate Z\n    func pair(self: ref/Self) -> (Self.X, Self.Z)\n" + PairSharedD + PairFixedE, "")]
    [InlineData("guard", "shared-own", PairContracts + "    associate Z\n    func pair(self: ref/Self) -> (Self.X, Self.Z)\n" + PairSharedD + PairE, "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is P")]
    [InlineData("guard", "shared-fixed", PairContracts + "    func pair(self: ref/Self) -> (Self.X, Option<i32>)\n" + PairSharedD + PairFixedE, "")]
    [InlineData("guard", "shared-fixed-own", PairContracts + "    func pair(self: ref/Self) -> (Self.X, Option<i32>)\n" + PairSharedD + PairE, "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is P")]

    // SPEC 8.5.5, 8.2.3 (PLAN G4422): a binding to infer that one Type names through a chain of bindings, beside itself and twice, is the Type that its evidence gives at each place:
    // alone (through), and where two definitions infer from each other through a binding between them (between). Each right annotation is accepted, each wrong one has its record.
    [InlineData("guard", "through", Through + "func right(h: ref/Hold<Twice<Box<One>>>, x: ref/Last) -> i32\n    let y: ((i32, i32, i32), i32) = h.a\n    let z: ((i32, i32, i32), i32) = x.get()\n    return y.1\nfunc wrong(h: ref/Hold<Twice<Box<One>>>, x: ref/Last) -> i32\n    let y: ((i32, bool, i32), i32) = h.a\n    let z: ((i32, i32, bool), i32) = x.get()\n    return y.1\n", "TypeMismatch_Kd: let y: ((i32, bool, i32), i32) = h.a | NoApplicableOverload_Kd: let z: ((i32, i32, bool), i32) = x.get()")]
    [InlineData("guard", "between", Between + "func right(h: ref/Hold<Twice<At<PA>>>, b: ref/PB) -> i32\n    let y: (i64, i32) = h.a\n    let w: (i32, i32, i32) = b.w()\n    return w.1\nfunc wrong(h: ref/Hold<Twice<At<PA>>>, b: ref/PB) -> i32\n    let y: (i64, i64) = h.a\n    let w: (i32, i64, i32) = b.w()\n    return w.0\n", "TypeMismatch_Kd: let y: (i64, i64) = h.a | NoApplicableOverload_Kd: let w: (i32, i64, i32) = b.w()")]
    public void AssociatedValuesFollowTheirEvidenceInEveryOrder(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [{unit}]", program + "()", records);

    // R7-C4 (PLAN G172, G955): `mutual` is valid by SPEC 8.5.5 (each value is determined directly from a declared result: P.X = i64
    // from PB's y, Q.W = i32 from PA<i32>'s z) and accepted; until R7-C4 the batches rejected it as a Type-value cycle with conformance
    // records (D-732). `mutual-mismatch` is invalid only by its bool annotations of the inferred i64 and i32: one record at each.
    [Theory]
    [InlineData("mutual", Mutual + MutualUses, "")]
    [InlineData("mutual-mismatch", Mutual + MutualMismatch, MismatchRecords)]
    public void MutualDefinitionsInferFromTheirDeclaredResults(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 8.5.5, 8.4.3, 8.9.2 (PLAN G1384): under the premises the two Iter paths of `Q<U, V>: Iter<U>, Iter<V>` are one conformance, so one
    // declaration result infers its one Tag, whether both arguments are projections (i0) or one is the Type the other's premise names (i4);
    // the inferred Type is bool (i0w).
    [Theory]
    [InlineData("i0", MergedIter + "struct B<S is HasItem, R is HasItem>\n    S.(HasItem).Item is i32\n    R.(HasItem).Item is i32\n    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    public func tag(self: ref/Self) -> bool => true\nfunc f(a: ref/B<SrcI, SrcI>) -> ()\n    let t: B<SrcI, SrcI>.(Iter<i32>).Tag = true\n    return\n", "")]
    [InlineData("i4", MergedIter + "struct B<S is HasItem>\n    S.(HasItem).Item is i32\n    Self is Q<i32, S.(HasItem).Item>\n    public func tag(self: ref/Self) -> bool => true\nfunc f(a: ref/B<SrcI>) -> ()\n    let t: B<SrcI>.(Iter<i32>).Tag = true\n    return\n", "")]
    [InlineData("i0w", MergedIter + "struct B<S is HasItem, R is HasItem>\n    S.(HasItem).Item is i32\n    R.(HasItem).Item is i32\n    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    public func tag(self: ref/Self) -> bool => true\nfunc f(a: ref/B<SrcI, SrcI>) -> ()\n    let t: B<SrcI, SrcI>.(Iter<i32>).Tag = 1\n    return\n", "TypeMismatch_Kd: let t: B<SrcI, SrcI>.(Iter<i32>).Tag = 1")]
    public void AMergedConformanceInfersItsOneAssociatedType(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 8.5.5 Completion (PLAN G1384): two declaration results of differing Types for the merged conformance's one Tag are a conflict.
    // R7-N6 (SPEC 8.6, 23.1.2; Q13, a record added on a rejected program): the conformance's walk continues past its first identity, so
    // each of Q's two requirement paths to Tag records its own conflict.
    [Fact]
    public void AMergedConformancesDifferingResultsConflict()
    {
        var records = CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(MergedIter.Replace("-> Self.Tag\n", "-> Self.Tag\n    func tag2(self: ref/Self) -> Self.Tag\n", StringComparison.Ordinal) +
            "struct B<S is HasItem, R is HasItem>\n    S.(HasItem).Item is i32\n    R.(HasItem).Item is i32\n    Self is Q<S.(HasItem).Item, R.(HasItem).Item>\n    public func tag(self: ref/Self) -> bool => true\n    public func tag2(self: ref/Self) -> i64 => 0\n()"));
        Assert.Equal(
            [(nameof(DiagnosticCode.AssociatedTypeInferenceFailed_Kd), "Iter<S.Item>.Tag: declaration results supply conflicting complete Types"),
                (nameof(DiagnosticCode.AssociatedTypeInferenceFailed_Kd), "Iter<R.Item>.Tag: declaration results supply conflicting complete Types")],
            records.Select(static x => (x.Code, x.Label)));
    }

    // R7-N6 (SPEC 8.3.3 Limits, 8.5.4, 23.1.2): in a ring whose component reaches its limit at R0, each Ri's own InvalidAssociatedType
    // for P{a}, never inferred and unspecified, stays beside the one AnalysisLimit; R1-R8's limit rests and the results' InvalidConstraint
    // records rest on reported failures (rule W, DECISIONS Q13: -48 InvalidConstraint_Kd). The controls report the limit alone.
    [Theory]
    [InlineData("t-s3", "    associate P{origin a}\n", "", "1*AnalysisLimit_Kd 9*InvalidAssociatedType_Kd")]
    [InlineData("t-s3c", "", "", "1*AnalysisLimit_Kd")]
    [InlineData("t-s3v", "    associate P{origin a}\n", "    associate RC.P{origin a} is View{a}\n", "1*AnalysisLimit_Kd")]
    public void AConformancesOwnRecordStaysBesideItsComponentsLimit(string form, string contract, string conformance, string records)
        => Assert.Equal(form + ": " + records, form + ": " + DiagnosticCorpus.RecordProfile(Ring(contract, conformance), "Application"));

    // R7-N6 (SPEC 8.5.4, 15.3.3, 23.1.2): B's absence rests on its failed specification (its rest's own input), and Item{a}'s own record,
    // which reads nothing of B's specification, stays direct beside it (t-s4m); without Item{a} only the name's record stands.
    [Theory]
    [InlineData("t-s4mc", "", "UnresolvedBinding_Kd: associate K.B is [2 of Missing]")]
    [InlineData("t-s4m", "    associate Item{origin a}\n", "InvalidAssociatedType_Kd: Self is K | UnresolvedBinding_Kd: associate K.B is [2 of Missing]")]
    public void AnOwnRecordStaysBesideARestOnAFailedSpecification(string form, string identity, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, "contract K\n" + identity + "    associate B\nstruct S\n    Self is K\n    associate K.B is [2 of Missing]\n()", records);

    // R7-N6 (SPEC 8.5.5, 8.6.3, 23.1.2; design §1a): Item's failed specification keeps put's own Missing (t-k7); get's parameter
    // over the failed Item rests on it (t-k7g: PLAN G3496, once a specification that binds nothing is known to give no Type), and so does
    // its result, as the identity verdict does (t-k10, B's ruling on F1's review C3).
    // An explicit Item over put and a parameter is valid (t-k7v).
    [Theory]
    [InlineData("t-k10", "    func get(self: ref/Self) -> Self.Item\n", "    associate K.Item is Missing\n    public func get(self: ref/Self) -> i32 => 1\n", "UnresolvedBinding_Kd: associate K.Item is Missing")]
    [InlineData("t-k7", "    func get(self: ref/Self, x: Self.Item) -> i32\n    func put(self: ref/Self) -> i32\n", "    associate K.Item is Missing\n    public func get(self: ref/Self, x: i32) -> i32 => 1\n", "MissingContractImplementation_Kd: Self is K | UnresolvedBinding_Kd: associate K.Item is Missing")]
    [InlineData("t-k7g", "    func get(self: ref/Self, x: Self.Item) -> i32\n", "    associate K.Item is Missing\n    public func get(self: ref/Self, x: i32) -> i32 => 1\n", "UnresolvedBinding_Kd: associate K.Item is Missing")]
    [InlineData("t-k7v", "    func get(self: ref/Self, x: Self.Item) -> i32\n    func put(self: ref/Self) -> i32\n", "    associate K.Item is i32\n    public func get(self: ref/Self, x: i32) -> i32 => 1\n    public func put(self: ref/Self) -> i32 => 2\n", "")]
    public void WitnessesOverAFailedSpecificationKeepTheirIndependentRecords(string form, string requirements, string members, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, "contract K\n    associate Item\n" + requirements + "struct S\n    Self is K\n" + members + "public func main() => ()\n", records);

    // R7-N6 (SPEC 8.5.1, 23.1.2; F's N6-7): Outer's binding compares Number's specification with the Contract's `Option<Inner>`, Inner
    // inferred as i32. Another Type is the conformance's own InvalidAssociatedType_Kd, relating the requirement and the specification
    // (dev: fact-less); `Option<i32>` is valid. SPEC 8.5.1's example, whose Inner is not inferred, is VerifiedSpecExampleTest's row.
    [Theory]
    [InlineData("i64", "InvalidAssociatedType_Kd(requirement, specification)")]
    [InlineData("Option<i32>", "")]
    public void AnOuterSpecificationIsJudgedAgainstItsInferredInner(string outer, string records)
    {
        var result = DiagnosticCorpus.Check(
            "contract Wrapped\n    associate Inner\n    associate Outer is Option<Inner>\n    func inner(self: ref/Self) -> Self.Inner\nstruct Number\n    Self is Wrapped\n" +
            "    associate Wrapped.Outer is " + outer + "\n    public func inner(self: ref/Self) -> i32 => 0\npublic func main() => ()");
        Assert.Equal(outer + ": " + records, outer + ": " + string.Join(" | ", result.Diagnostics.Select(static x => x.Code + "(" + string.Join(", ", x.Related?.Select(static r => r.Role) ?? []) + ")")));
    }

    // The ring R0..R8: each conforms to RC through the next one's X and Y (design R7-N6 §2, t-s3).
    private static string Ring(string contract, string conformance)
        => "struct View {origin source}\n    public let value: ref{source}/i32\ncontract RC\n    associate X\n    associate Y\n" + contract +
            "    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\n" +
            string.Concat(Enumerable.Range(0, 9).Select(i => $"struct R{i}\n    Self is RC\n{conformance}    public func a(self: ref/Self) -> R{(i + 1) % 9}.(RC).X => $abort(\"a\")\n" +
                $"    public func b(self: ref/Self) -> R{(i + 1) % 9}.(RC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> R{(i + 1) % 9}.(RC).X => $abort(\"d\")\n")) +
            "public func main() => ()\n";

    // G1554's V2: MyNum refines Addable<Self>, `specification` in V2, `use` adds two V2s, then `tail`.
    private static string ImpliedV2(string specification, string tail)
        => "contract MyNum: Addable<Self>\nstruct V2\n    Self is MyNum\n" + specification + "    public let x: i32\n    public init(x: i32)\n        self.x = x\n" +
            "    public func added(self: ref/Self, right: ref/V2) -> V2\n        return V2.init(self.x + right.x)\nfunc use(a: ref/V2, b: ref/V2) -> V2\n    return a + b\n" + tail +
            "public func main() => ()\n";

    private static Compilation Bound(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source, "associated-inference.kimi");
        Assert.True(c.Bind().IsComplete, Describe(c));
        return c;
    }

    private static BoundConformance Definition(Compilation c, string contractName = "C")
    {
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == contractName);
        return c.Binding.GetConformanceDefinition(type.TypeOf()!, contract.SymbolOf()!)!;
    }

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
