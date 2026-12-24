// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class BaseInputFormationBindingTest
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalizedBaseCannotHideInvalidQualifier(bool reverseOrder)
    {
        const string middle = "open struct Middle: Source<string>.(Origin).Item\n";
        const string child = "struct S: Middle\n    Self is C\n";
        var c = MinimalEmissionTest.Analyze(Prefix + "contract C\n" + (reverseOrder ? child + middle : middle + child));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingState.Invalid, Type(c).StateOf());
        Assert.False(Definition(c).IsVerified);
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Equal(BindingState.Invalid, Type(restored).StateOf());
        Assert.False(Definition(restored).IsVerified);
    }

    [Theory]
    [InlineData("Source<string>.(Origin).Item", false)]
    [InlineData("(Source<string>.(Origin).Item, i32)", false)]
    [InlineData("[2 of Source<string>.(Origin).Item]", false)]
    [InlineData("Source<i32>.(Origin).Item", true)]
    [InlineData("(Source<i32>.(Origin).Item, i32)", true)]
    [InlineData("[2 of Source<i32>.(Origin).Item]", true)]
    public void NestedBaseProjectionArgumentsRetainValidity(string argument, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "open struct Generic<T>\ncontract C\nstruct S: Generic<" + argument + ">\n    Self is C");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(valid, Definition(c).IsVerified);
    }

    [Theory]
    [InlineData("struct S: Source<i32>.(Origin).Item\n    Self is C")]
    [InlineData("struct S<U>: Source<U>.(Origin).Item\n    U is i32\n    Self is C")]
    public void ValidBaseInputsUseDeclarationEvidence(string declaration)
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "contract C\n" + declaration);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Definition(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.True(Definition(restored).IsVerified);
    }

    [Fact]
    public void ReplacingBaseQualifierRestoresSameCertificate()
    {
        const string source = Prefix + "contract C\nstruct S: Source<i32>.(Origin).Item\n    Self is C";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        var definition = Definition(c);
        var structure = Type(c);
        var original = structure.Bases[0];
        var donor = MinimalEmissionTest.Analyze(source.Replace("Source<i32>", "Source<string>", StringComparison.Ordinal));
        var replacement = Type(donor).Bases[0];
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(structure, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.False(definition.IsVerified);
        Assert.True(KotoHelper.Replace(structure, replacement, original));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(definition, Definition(c));
        Assert.True(definition.IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBaseInputChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "contract C\nstruct S: Source<i32>.(Origin).Item\n    Self is C");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Base input formation failed.");
            }
        }));
    }

    // SPEC 9.4.2, 9.5, 9.6 (R7-N2d, R7-D2 d3; DECISIONS Q38): a run of the declarations learns a base written as a projection, and they run
    // again with it, so a name reads it wherever it stands. j4, rj10, nt33 and nt34 were rejected before; the others are guards.
    [Theory]
    [InlineData("contract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Middle\nopen struct Middle\n    public func m(self) -> i32 => 1\n    protected func pm(self) -> i32 => 1\n    protected struct N\n        public init() => ()\n    public init() => ()\ncontract K<T>\nstruct D: Source.(HasBase).Parent\n    Self is K<D.N>\n    public init(): base() => ()")]
    [InlineData("contract HasBase\n    associate Parent\ncontract HasItem\n    associate Item\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Middle\nopen struct Middle\n    Self is HasItem\n    associate HasItem.Item is i32\n    public struct N\n    public init() => ()\ncontract K<T>\ncontract K2<T>\nstruct D: Source.(HasBase).Parent\n    Self is K<D.N>\n    Self is K2<D.(HasItem).Item>\n    public init(): base() => ()")]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q\n    public struct N\n    public init() => ()\nstruct T: Source.(HasBase).Parent\n    Self is K<Self.N>\n    public init(): base() => ()")]
    [InlineData("contract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q\n    public open struct N\n        public init() => ()\n    public init() => ()\nstruct T: Source.(HasBase).Parent\n    public init(): base() => ()\nstruct S2\n    Self is HasBase\n    associate HasBase.Parent is T.N\nstruct V: S2.(HasBase).Parent\n    public init(): base() => ()")]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q\n    public init() => ()\nopen struct B\n    public struct Inner\n    public init() => ()\nstruct T: Source.(HasBase).Parent\n    public init(): base() => ()\n    public struct U: B\n        public init(): base() => ()\nstruct W\n    Self is K<T.U.Inner>")]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        Self is K<Q.N>\n        public init(): base() => ()\nstruct S2\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct M: S2.(HasBase).Parent\n    public open struct X\n        public init() => ()\n    public init(): base() => ()\nstruct S3\n    Self is HasBase\n    associate HasBase.Parent is M.X\nstruct V: S3.(HasBase).Parent\n    public init(): base() => ()")]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q<i32>\nopen struct Q<X>: R\n    protected open struct N\n        public init() => ()\n    public var x: X\n    public init(x: X) => self.x = x@move\nopen struct R\n    private open struct N\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        Self is K<Q<i32>.N>\n        public init(): base(1) => ()")]
    public void AProjectedBaseIsReadOnceItIsBound(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.5.1, 8.5.2, 8.6.1, 9.4.2, 9.5, 9.6 (DECISIONS Q38, the owner's O-1166 (A)): the run that stands read every base as it is, so a
    // program and its declarations in the reverse order have the same records. The bases of two structs that name each other's; a clause
    // bound inside another struct's clause, whose Name stops at that struct's inherited one, projected or by name; bases that the runs
    // correct one after the other, the second's line naming the first's nested Type or its inherited conformance; a generic source and an associated Type written in the implementation; a chain, each line's Name found in the base before it.
    // PLAN G3268: the heir's inherited conformances (two associated Types of one Name in place of one; a specification without its
    // Contract) and an inferred comparison's written parts (x's Type is Q.N.Z), both read by the run before until now.
    [Theory]
    [InlineData("contract HasBase\n    associate Parent\nstruct S1\n    Self is HasBase\n    associate HasBase.Parent is T2.N\nstruct S2\n    Self is HasBase\n    associate HasBase.Parent is T1.M\nopen struct T1: S1.(HasBase).Parent\n    public open struct M\n        public init() => ()\n    public init(): base() => ()\nopen struct T2: S2.(HasBase).Parent\n    public open struct N\n        public init() => ()\n    public init(): base() => ()")]
    [InlineData(Rx4Contracts + ThroughW + "open struct Q\n    public struct W2\n    public init() => ()\nstruct S<T>\n    Self is HasBase\n    associate HasBase.Parent is Q\nstruct D: S<D.U.X>.(HasBase).Parent\n" + ThroughU)]
    [InlineData(Rx4Contracts + ThroughW + "open struct Q\n    public struct W\n    public init() => ()\nstruct S<T>\n    Self is HasBase\n    associate HasBase.Parent is Q\nstruct D: S<D.U.X>.(HasBase).Parent\n" + ThroughU, "QualificationRequired_Kd")]
    [InlineData(ThroughW + "open struct Q<T>\n    public struct W2\n    public init() => ()\nstruct D: Q<D.U.X>\n" + ThroughU)]
    [InlineData(ThroughW + "open struct Q<T>\n    public struct W\n    public init() => ()\nstruct D: Q<D.U.X>\n" + ThroughU, "QualificationRequired_Kd")]
    [InlineData(Moved + "        struct V: S3.(HasBase).Parent\n            public init(): base() => ()")]
    [InlineData(Moved + MovedV + "        struct S4\n            Self is HasBase\n            associate HasBase.Parent is V.Z\n        struct X: S4.(HasBase).Parent\n            public init(): base() => ()\n            func g(self) -> i32 => self.z()")]
    [InlineData(Moved + MovedV + "        struct X: V.(HasNext).Next\n            public init(): base() => ()\n            func g(self) -> i32 => self.a()")]
    [InlineData(Moved + MovedV + "        struct X: V.(HasNext).Next\n            public init(): base() => ()\n            func g(self) -> i32 => self.b()", "UnresolvedBinding_Kd")]
    [InlineData(Rx4Contracts + "open struct Middle<X>\n    public struct N\n    public init() => ()\nstruct Source<T>\n    Self is HasBase\n    associate HasBase.Parent is Middle<T>\nstruct D: Source<i32>.(HasBase).Parent\n    Self is K<D.N>\n    public init(): base() => ()")]
    [InlineData("contract K<T>\n" + Maker + "struct Source\n    Self is Maker\n    associate Made is Q\n    public func make(self: ref/Self) -> Q => Q.init()\nstruct D: Source.Made\n    Self is K<D.N>\n    public init(): base() => ()")]
    [InlineData(Rx4Contracts + "open struct Q\n    public open struct N1\n        public open struct N2\n            public init() => ()\n        public init() => ()\n    public init() => ()\nstruct S0\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct A: S0.(HasBase).Parent\n    public init(): base() => ()\nstruct S1\n    Self is HasBase\n    associate HasBase.Parent is A.N1\nopen struct B: S1.(HasBase).Parent\n    public init(): base() => ()\nstruct S2\n    Self is HasBase\n    associate HasBase.Parent is B.N2\nstruct E: S2.(HasBase).Parent\n    public init(): base() => ()")]
    [InlineData(Items + "    public init(): base() => ()\nstruct W\n    Self is C3\n    associate C3.Thing is D.Item")]
    [InlineData(Items + "    Self is C1\n    associate C1.Item is i64\n    public init(): base() => ()\nstruct W\n    Self is C3\n    associate C3.Thing is D.Item", "AmbiguousBinding_Kd")]
    [InlineData(Items + "    Self is C1\n    associate Item is i64\n    public init(): base() => ()", "AmbiguousBinding_Kd", "AssociatedTypeInferenceFailed_Kd")]
    [InlineData(Moved + Compared + "            public func f(self: ref/Self, x: ref/Q.N.Z) -> i32 => 0")]
    [InlineData(Moved + Compared + "            public func f(self: ref/Self, x: ref/R.N.Z) -> i32 => 0", "MissingContractImplementation_Kd", "MissingContractImplementation_Kd")]
    public void AProjectedBaseReadsTheSameInEveryOrder(string source, params string[] codes)
    {
        Assert.Equal(codes, Codes(source));
        Assert.Equal(codes, Codes(string.Join('\n', Regex.Split(source.TrimEnd('\n'), "\n(?! )").Reverse())));

        static IEnumerable<string> Codes(string source) => DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n").Select(static x => x.Split(' ')[0]).Order();
    }

    // A base that the runs do not settle is one located limit at its clause: one that inference determines (SPEC 8.5.5), and one that moves
    // twice (X's line names V1.Z and V2.Z: V1's base is corrected once T1's is known, V2's two runs later, once T2's is). Both are valid.
    [Theory]
    [InlineData(Maker + "struct Source\n    Self is Maker\n    public func make(self: ref/Self) -> Q => Q.init()\nstruct D: Source.(Maker).Made\n    public init(): base() => ()", "Unsupported_Kd 10:11 Source.(Maker).Made")]
    [InlineData(MovedTwice, "Unsupported_Kd 55:27 SX.(HasBase).Parent")]
    public void ABaseThatTheRunsDoNotSettleIsALocatedLimit(string source, string record)
        => Assert.Equal([record], DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n"));

    // SPEC 9.5, 9.6, 18.2 (the owner's O-1171 (A)): an alias whose target lies in a struct's base that another alias gives, of the document,
    // of another one or a default. That base is found without the target's alias, and opening the alias must leave the answer: valid alone,
    // through two documents and through a chain of two bases, invalid where the opened members change it (a second Q; in stage 5 before a
    // default alias's; two answers that the aliases' order would choose from). Those with Unsupported_Kd are PLAN G3287's, a cycle due, but the
    // last thirteen, of which five are invalid by O-1171 (A), a cycle due there too: access, the constant, the two whose alias gives T's base
    // and the one whose alias moves with W and gives it. No base moves once an alias has answered a lookup of the declarations with a target
    // that an earlier run did not give, and E.H moves D's (valid). One that only a body uses stops no
    // correction (V's base moves once T's is known; Late.G gives one() alone), here or in another document. The next three are the ways by
    // which a base rests on such an answer: a line (Other's, an unrelated struct's, so the program is valid), access (T's base gives it Q's
    // Kn in place of R's: 9.4.2) and a constant's initializer (Kc.n is Names.m, then G.m). In the
    // three after them the base that moves is T's, which a plain clause names (Names.Oq, then G.Oq), and none that a projection gives: with
    // the alias opened in the second run and in the third, and valid without it. In the last four W's plain clause moves from Other.K to
    // Plain.K once T's base is known. No run misses the alias R.T.W.G, which moves with W: T's base rests on its answer; valid without it;
    // Z's alone does, so the program is valid; and valid beside an unrelated alias that the first run misses (Late.G).
    [Theory]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedD + One, "", "")]
    [InlineData("alias D.G\n" + One, "alias Names\n" + Opened + OpenedD, "")]
    [InlineData("alias D.G\n" + Opened + OpenedD + One, "", "Names")]
    [InlineData(Opened + OpenedD + One, "", "Names D.G")]
    [InlineData("alias E.H\nalias D.G\nalias Names\n" + Opened + OpenedR + OpenedD + OpenedE + One, "", "")]
    [InlineData("alias D.G\n" + OpenedE, "alias E.H\nalias Names\n" + Opened + OpenedR + OpenedD, "")]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedQ + OpenedD + One, "", "", DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedQ + "        public init() => ()\nopen struct E: Q\n    public init(): base() => ()\nstruct D: E\n    public init(): base() => ()\n" + One, "", "", DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData("alias D.G\n" + OpenedE, "alias E.H\nalias Names\n" + Opened + OpenedR + "                    public open struct Q\n                        public init() => ()\n" + OpenedD, "", DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData("alias D.G\n" + Opened + OpenedQ + OpenedD + One, "", "Names", DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias D.G\nalias E.H\n" + Opened + OpenedR + "        public init() => ()\n    public open struct R\n        public group H\n            public open struct Q\n                public group G\n                public init() => ()\n" + OpenedD + OpenedE, "", "Names", DiagnosticCode.Unsupported_Kd, DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias D.G\n" + Rx4Contracts + Rx4Source + Opened + ProjectedD + One, "", "Names")]
    [InlineData("alias D.G\nalias Names\n" + Rx4Contracts + Opened + "            public struct Source\n                public init() => ()\n        public init() => ()\n    public struct Source\n        Self is HasBase\n        associate HasBase.Parent is Q\nstruct D: Source.(HasBase).Parent\n    public init(): base() => ()\n" + One, "", "", DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData("alias D.G\n" + Opened + OpenedHeir + OpenedD + One, "", "Names", DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias D.G\n" + Rx4Contracts + Rx4Source + Opened + OpenedHeir + ProjectedD + One, "", "Names", DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias D.G\nalias E.H\n" + "group Names\n    public open struct Q\n        public init() => ()\n    public open struct P\n        public group H\n            public open struct Q\n                public group G\n                    public func one() -> i32 => 1\n                public init() => ()\n" + OpenedD + "struct E: P\n    public init(): base() => ()\n" + One, "", "Names", DiagnosticCode.UnresolvedBinding_Kd, DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias Late.G\n" + Moved + MovedV + MovedU + LateD + One, "", "")]
    [InlineData("alias Late.G\n" + One, Moved + MovedV + MovedU + LateD, "")]
    [InlineData("alias Late.G\n" + Moved + MovedV + MovedU + LateD + "        public open struct Oq\n            public init() => ()\nstruct Other: Oq\n    public init(): base() => ()\n" + One, "", "", DiagnosticCode.Unsupported_Kd, DiagnosticCode.InvalidConstraint_Kd, DiagnosticCode.InvalidConstraint_Kd, DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("alias R.T.W.G\n" + Rx4Contracts + PlainG + "            public open struct Oq: Q\n                public init(): base() => ()\n" + BoxP + "open struct Q: R\n    protected group Kn\n        public let n: isize = 3\n    public init(): base() => ()\nopen struct R\n    private group Kn\n        public let n: isize = 2\n    public init() => ()\n    internal open struct T: Oq\n        public init(): base() => ()\n        internal struct S3\n            Self is HasBase\n            associate HasBase.Parent is Box<[Q.Kn.n of i32]>\n        internal open struct U: S3.(HasBase).Parent\n            public init(): base() => ()\n        internal struct S4\n            Self is HasBase\n            associate HasBase.Parent is U.K\n        internal struct W: S4.(HasBase).Parent\n            public init(): base() => ()\n" + One, "", "", DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias W.G\n" + Rx4Contracts + "group Names\n    public let m: isize = 2\n" + PlainG + "            public let m: isize = 3\n" + BoxP + "group Kc\n    public let n: isize = m\nstruct S3\n    Self is HasBase\n    associate HasBase.Parent is Box<[Kc.n of i32]>\nopen struct U: S3.(HasBase).Parent\n    public init(): base() => ()\nstruct S4\n    Self is HasBase\n    associate HasBase.Parent is U.K\nstruct W: S4.(HasBase).Parent\n    public init(): base() => ()\n" + One, "", "Names", DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias R.T.W.G\n" + PlainOq + "        public group G\n            public func one() -> i32 => 1\n            public open struct Oq: Q\n                public init(): base() => ()\n" + PlainQ + One, "", "Names", DiagnosticCode.Unsupported_Kd, DiagnosticCode.InvalidConstraint_Kd, DiagnosticCode.InvalidConstraint_Kd, DiagnosticCode.InvalidConstraint_Kd)]
    [InlineData("alias R.T.W.K2.G\n" + PlainOq + DeepG + PlainQ + One, "", "Names", DiagnosticCode.Unsupported_Kd, DiagnosticCode.InvalidConstraint_Kd, DiagnosticCode.InvalidConstraint_Kd, DiagnosticCode.InvalidConstraint_Kd)]
    [InlineData(PlainOq + DeepG + PlainQ + "public func main() => ()\n", "", "Names")]
    [InlineData("alias R.T.W.G\n" + PlainG + "            public open struct Oq: Q\n                public init(): base() => ()\n" + OtherG + OtherR + "Oq\n" + OtherW + NamesOq + One, "", "Names", DiagnosticCode.Unsupported_Kd, DiagnosticCode.Unsupported_Kd)]
    [InlineData(PlainG + "            public open struct Oq: Q\n                public init(): base() => ()\n" + OtherG + OtherR + "Oq\n" + OtherW + NamesOq + "public func main() => ()\n", "", "Names")]
    [InlineData("alias R.T.W.G\n" + PlainG + Oz + OtherG + Oz + OtherR + "Oq\n" + OtherW + NamesOq + "struct Z: Oz\n    public init(): base() => ()\n" + One, "", "Names", DiagnosticCode.Unsupported_Kd, DiagnosticCode.Unsupported_Kd)]
    [InlineData("alias Late.G\n" + Rx4Contracts + Rx4Source + PlainG + OtherG + OtherR + "Source.(HasBase).Parent\n" + OtherW + LateD + "        public open struct Oq\n            public init() => ()\nstruct Z: Oq\n    public init(): base() => ()\n" + One, "", "", DiagnosticCode.Unsupported_Kd)]
    public void AnAliasTargetReadsTheBaseThatAnotherAliasGives(string source, string other, string defaultAliases, params DiagnosticCode[] codes)
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.Alias = defaultAliases.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Main.kimi", source));
        c.Kotonoha.AddSource(new SourceDocument("Other.kimi", other));
        Assert.Equal(codes.Length == 0, c.Bind().IsComplete);
        Assert.Equal(codes.Order(), c.Binding.Issues.Select(static x => x.Code).Order());
    }

    // DECISIONS Q38: a learned base is the object that the next run's binding gives, whatever its arguments (a Type made anew in each run would
    // be corrected in a third and refused in a fourth), so the declarations run twice.
    [Theory]
    [InlineData("ref/i32 during static")]
    [InlineData("[3 of i32]")]
    [InlineData("(i32, Option<string>)")]
    [InlineData("(ref/i32) -> i32")]
    [InlineData("Option<(ref/i32, i32) -> (i32, i32)>")]
    [InlineData("Option<T>")]
    public void ABaseIsLearnedOnceWhateverItsArguments(string argument)
        => Assert.Equal(2, Runs(Rx4Contracts + "open struct Holder<X>\n    public struct N\n    public init() => ()\nstruct Source<T>\n    Self is HasBase\n    associate HasBase.Parent is Holder<" +
            argument + ">\nstruct D<T>: Source<T>.(HasBase).Parent\n    Self is K<D<T>.N>\n    public init(): base() => ()"));

    // DECISIONS Q38: a base is corrected in a run that learns the next one: T's, V's and X's in four runs.
    [Fact]
    public void ACorrectedBaseTakesNoRunOfItsOwn()
        => Assert.Equal(4, Runs(Moved + MovedV + "        struct S4\n            Self is HasBase\n            associate HasBase.Parent is V.Z\n        struct X: S4.(HasBase).Parent\n            public init(): base() => ()"));

    // DECISIONS Q38: a chain of n projected bases, each line's Name found in the base before it, is learned one base a run: n + 1 runs.
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public void AChainOfProjectedBasesRunsOnceForEach(int bases)
    {
        var chain = string.Concat(Enumerable.Range(0, bases).Select(static i =>
            $"struct S{i}\n    Self is HasBase\n    associate HasBase.Parent is {(i == 0 ? "Q" : $"T{i - 1}.N{i}")}\nopen struct T{i}: S{i}.(HasBase).Parent\n    public init(): base() => ()\n"));
        var nested = string.Concat(Enumerable.Range(1, bases).Select(static i => $"{Indent(i)}public open struct N{i}\n")) +
            string.Concat(Enumerable.Range(0, bases + 1).Reverse().Select(static i => $"{Indent(i + 1)}public init() => ()\n"));
        Assert.Equal(bases + 1, Runs(Rx4Contracts + "open struct Q\n" + nested + chain));

        static string Indent(int level) => new(' ', level * 4);
    }

    // SPEC 9.4.2 (R7-N2d): T derives from Q through its projected base, so Q's own protected N is reached, not R's private one, which was
    // selected before: in T's own Constraint (rx1) and in a struct nested in T (rx1b).
    [Theory]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        Self is K<Q.N>\n        public init(): base() => ()", "T")]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        public init(): base() => ()\n        struct U\n            Self is K<Q.N>", "U")]
    public void AConstraintThroughAProjectedBaseSelectsTheNearDeclaration(string source, string owner)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var clause = Assert.IsType<IsKoto>(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == owner).ConstraintNodes.Single());
        var argument = Assert.IsType<GenericsKoto>(clause.Right).TypeArguments.Single();
        Assert.Equal("Q", ((DeclarationContainerKoto)argument.TypeOf()!.Symbol!.Scope.Owner).Name);
    }

    // R7-N2d: j4's first Bind runs its declarations twice; its warm Bind starts from the known bases, runs once and allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmBindAfterASecondRunAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(J4);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The second run failed.");
            }
        }));
    }

    // PLAN G2426 (M's C-4; SPEC 15.3.2): j4's first Bind runs its declarations twice (LearnBases), and the completed run
    // publishes the formations before every body as one run does: e1-i's local, which a nested header demands, owes Zs's formation
    // (UnprovenOriginRelation_Kd at its annotation, the check's own record; dev accepted it).
    [Fact]
    public void ADeclarationRerunPublishesTheFormationsBeforeTheBodies()
    {
        Assert.Equal(2, Runs(J4 + "\n" + EarlyLocal));
        var records = DiagnosticCorpus.LocatedRecords(J4 + "\n" + EarlyLocal + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)));
        Assert.Equal(["UnprovenOriginRelation_Kd 20:12"], records);
    }

    // PLAN G949 S1-r1a (s1r1-design 1.3, v2 and v3): j4's Bind after an edit restarts. Its second run has a counter value of its own, one
    // past the first run's, and knows what that run learned (StartRuns once per Bind, so the runs end); the work counters are the last run's,
    // equal to a warm Bind's one run. A restart that kept the first run's counter, or a work counter zeroed once per Bind, fails here; one
    // that ran StartRuns again would restart without end (review-r1a N3: a hang, not a failed assertion).
    [Fact]
    public void ARestartStartsARunOfItsOwnWithinItsBind()
    {
        var c = MinimalEmissionTest.Analyze(J4);
        c.Binding.Invalidate(); // An edit: the next Bind starts from no known base.
        var counter = Counter(c);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(counter + 2, Counter(c));
        var work = Work(c);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(counter + 3, Counter(c));
        Assert.Equal(work, Work(c));

        static (int, int, int, int, int, int) Work(Compilation c)
            => (c.Binding.BaseLayerWork, c.Binding.SignatureWalkWork, c.Binding.MemberWalkWork, c.Binding.InheritedConformanceWork,
                c.Binding.InheritedPremiseWork, c.Binding.SourceCheckWork);
    }

    // R7-N2d: the invalid twins keep their own records; nt46's known base moves after its correction, so its clause is outside the implemented subset.
    [Theory]
    [InlineData("contract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        public init(): base() => ()\n        struct U: Q.N\n            public init() => ()\n            func g(self) -> i32 => self.far()", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("contract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Other\nopen struct Other\n    public init() => ()\nopen struct Q: R\n    protected open struct N\n        public func near(self) -> i32 => 1\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Source.(HasBase).Parent\n        public init(): base() => ()\n        struct U: Q.N\n            public init() => ()\n            func g(self) -> i32 => self.near()", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("contract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q\n    public open struct N\n        public init() => ()\n    public init() => ()\nstruct T: Source.(HasBase).Parent\n    public init(): base() => ()\nstruct S2\n    Self is HasBase\n    associate HasBase.Parent is T.Nope\nstruct V: S2.(HasBase).Parent\n    public init(): base() => ()", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("contract K<T>\nstruct D: Nope\n    Self is K<D.N>", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q\n    public init() => ()\nstruct T: Source.(HasBase).Parent\n    Self is K<T.Nope>\n    public init(): base() => ()", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData(Paradox, DiagnosticCode.Unsupported_Kd)]
    public void AProjectedBaseKeepsItsInvalidTwinsRecords(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
    }

    // R7-N2d: a Bind's records are a function of the source and the mode. A later Bind of nt46 starts from its last run's
    // bases, so each Bind of the unchanged program, a Provisional one between, reports what a fresh Compilation reports. They alternated.
    [Fact]
    public void EveryBindAfterASecondRunReportsWhatAFreshBindReports()
    {
        var fresh = Records(MinimalEmissionTest.Analyze(Paradox));
        var c = MinimalEmissionTest.Analyze(Paradox);
        Assert.Equal(fresh, Records(c));
        for (var i = 0; i < 6; i++)
        {
            if (i == 4)
            {
                c.Binding.Bind(BindingMode.Provisional);
            }

            Assert.False(c.Bind().IsComplete);
            Assert.Equal(fresh, Records(c));
        }
    }

    // PLAN G578 rx4 (SPEC 9.5): a value name's lookup reads a projected base as a Type name's does, so the layer
    // that stops it is found in the run that knows the base: a length constant in a conformance declaration (rx4; written before
    // its base's declarations), through `Source.Parent`, in a nested struct (stage 3), in a member's Constraint, in an associated
    // specification, under a generic base and at the second layer. Each was accepted, selecting G.n; each valid twin (Q declares m)
    // selects G.n, and a later Bind of the unchanged program reports what the first reported.
    [Theory]
    [InlineData(Rx4Contracts + Rx4Source + Rx4Q + Rx4G + Rx4T)]
    [InlineData(Rx4Contracts + Rx4G + Rx4T + Rx4Q + Rx4Source)]
    [InlineData(Rx4Contracts + Rx4Source + Rx4Q + Rx4G + "    struct T: Source.Parent\n        Self is K<[n of i32]>\n        public init(): base() => ()\n")]
    [InlineData(Rx4Contracts + Rx4Source + Rx4Q + Rx4G + "    struct T: Source.(HasBase).Parent\n        public init(): base() => ()\n        struct U\n            Self is K<[n of i32]>\n")]
    [InlineData(Rx4Contracts + Rx4Source + Rx4Q + Rx4G + "    struct T: Source.(HasBase).Parent\n        public init(): base() => ()\n        func h<X>(self, x: ref/X) -> i32\n            X is K<[n of i32]>\n            return 1\n")]
    [InlineData("contract HasItem\n    associate Item\n" + Rx4Contracts + Rx4Source + Rx4Q + Rx4G + "    struct T: Source.(HasBase).Parent\n        Self is HasItem\n        associate HasItem.Item is [n of i32]\n        public init(): base() => ()\n")]
    [InlineData(Rx4Contracts + "struct Source<A>\n    Self is HasBase\n    associate HasBase.Parent is Q\n" + Rx4Q + Rx4G + "    struct T<A>: Source<A>.(HasBase).Parent\n        Self is K<[n of i32]>\n        public init(): base() => ()\n")]
    [InlineData(Rx4Contracts + "struct Source\n    Self is HasBase\n    associate HasBase.Parent is Mid\nstruct Source2\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Mid: Source2.(HasBase).Parent\n    public init(): base() => ()\n" + Rx4Q + Rx4G + Rx4T)]
    public void AValueNameStopsAtAProjectedBasesLayer(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Single(c.Binding.Issues, static x => x.Code == DiagnosticCode.QualificationRequired_Kd);
        var fresh = Records(c);
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(fresh, Records(c));
        var valid = MinimalEmissionTest.Analyze(source.Replace("public let n: isize = 3", "public let m: isize = 3"));
        Assert.True(valid.Binding.Result.IsComplete, MinimalEmissionTest.Describe(valid));
    }

    // R7-N2d: j4, whose first Bind runs its declarations twice.
    internal const string J4 = "contract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Middle\nopen struct Middle\n    public func m(self) -> i32 => 1\n    protected func pm(self) -> i32 => 1\n    protected struct N\n        public init() => ()\n    public init() => ()\ncontract K<T>\nstruct D: Source.(HasBase).Parent\n    Self is K<D.N>\n    public init(): base() => ()";

    private const string EarlyLocal = "struct Zs<T> {s}\n    public let d: ref/T during static\n    public let v: ref/i32 during s\nfunc f(o: ref/i32) -> i32\n" +
        "    var w: Option<Zs<ref/i32 during o>{k}> = .None\n    func inner(y: Option<ref/i32 during k.s>) -> i32 => 0\n    return 0";

    private const string Rx4Contracts = "contract K<T>\ncontract HasBase\n    associate Parent\n";

    private const string Rx4Source = "struct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\n";

    private const string Rx4Q = "open struct Q\n    public let n: isize = 3\n    public init() => ()\n";

    private const string Rx4G = "group G\n    public let n: isize = 2\n";

    private const string Rx4T = "    struct T: Source.(HasBase).Parent\n        Self is K<[n of i32]>\n        public init(): base() => ()\n";

    private const string ThroughW = "open struct W\n    public open struct X\n        public init() => ()\n    public init() => ()\n";

    private const string ThroughU = "    public init(): base() => ()\n    public struct U: W\n        public init(): base() => ()";

    private const string Maker = "contract Maker\n    associate Made\n    func make(self: ref/Self) -> Self.Made\nopen struct Q\n    public struct N\n    public init() => ()\n";

    private const string Items = Rx4Contracts + "contract C1\n    associate Item\ncontract C2\n    associate Item\ncontract C3\n    associate Thing\n" + Rx4Source +
        "open struct Q\n    Self is C2\n    associate C2.Item is i32\n    public init() => ()\nstruct D: Source.(HasBase).Parent\n";

    // Q.N is R's private N for T until T's base is known, then Q's own, so a base that names it moves.
    private const string Moved = Rx4Contracts + "contract HasNext\n    associate Next\nopen struct A\n    public func a(self) -> i32 => 1\n    public init() => ()\nopen struct B\n    public func b(self) -> i32 => 2\n    public init() => ()\n" + Rx4Source +
        "open struct Q: R\n    protected open struct N\n        Self is HasNext\n        associate HasNext.Next is A\n        public open struct Z\n            public func z(self) -> i32 => 1\n            public init() => ()\n        public init() => ()\n    public init(): base() => ()\n" +
        "open struct R\n    private open struct N\n        Self is HasNext\n        associate HasNext.Next is B\n        public open struct Z\n            public init() => ()\n        public init() => ()\n    public init() => ()\n" +
        "    open struct T: Source.(HasBase).Parent\n        public init(): base() => ()\n        struct S3\n            Self is HasBase\n            associate HasBase.Parent is Q.N\n";

    private const string MovedV = "        open struct V: S3.(HasBase).Parent\n            public init(): base() => ()\n";

    private const string MovedU = "        struct U: V.(HasNext).Next\n            public init(): base() => ()\n            func g(self) -> i32 => self.a()\n";

    private const string LateD = "struct LateSrc\n    Self is HasBase\n    associate HasBase.Parent is LateP\nstruct Late: LateSrc.(HasBase).Parent\n    public init(): base() => ()\nopen struct LateP\n    public init() => ()\n    public group G\n        public func one() -> i32 => 1\n";

    private const string PlainG = "open struct Plain\n    public init() => ()\n    public open struct K\n        public init() => ()\n        public group G\n            public func one() -> i32 => 1\n";

    private const string BoxP = "open struct Box<X>: Plain\n    public init(): base() => ()\n";

    private const string PlainOq = "contract HasBase\n    associate Parent\ngroup Names\n    public open struct Oq: R\n        public init(): base() => ()\nopen struct Plain\n    public init() => ()\n    public open struct K\n        public init() => ()\n";

    private const string DeepG = "        public struct SK\n            Self is HasBase\n            associate HasBase.Parent is R.T.W.KP\n        public open struct KP\n            public init() => ()\n            public group G\n                public func one() -> i32 => 1\n                public open struct Oq: Q\n                    public init(): base() => ()\n        public open struct K2: SK.(HasBase).Parent\n            public init(): base() => ()\n";

    private const string PlainQ = "open struct Q: R\n    protected open struct N: Plain\n        public init(): base() => ()\n    public init(): base() => ()\nopen struct R\n    private open struct N: Plain\n        public init(): base() => ()\n    public init() => ()\n    internal open struct T: Oq\n        public init(): base() => ()\n        internal struct S4\n            Self is HasBase\n            associate HasBase.Parent is Q.N.K\n        internal struct W: S4.(HasBase).Parent\n            public init(): base() => ()\n";

    private const string OtherG = "open struct Other\n    public init() => ()\n    public open struct K\n        public init() => ()\n        public group G\n            public func two() -> i32 => 2\n";

    private const string OtherR = "open struct Q: R\n    protected open struct N: Plain\n        public init(): base() => ()\n    public init(): base() => ()\nopen struct R\n    private open struct N: Other\n        public init(): base() => ()\n    public init() => ()\n    internal open struct T: ";

    private const string OtherW = "        public init(): base() => ()\n        internal struct W: Q.N.K\n            public init(): base() => ()\n";

    private const string NamesOq = "group Names\n    public open struct Oq: Q\n        public init(): base() => ()\n";

    private const string Oz = "            public open struct Oz\n                public init() => ()\n";

    private const string MovedTwice = "contract HasBase\n    associate Parent\nstruct SC1\n    Self is HasBase\n    associate HasBase.Parent is K1\nopen struct C1: SC1.(HasBase).Parent\n    public init(): base() => ()\nstruct SC2\n    Self is HasBase\n    associate HasBase.Parent is C1.K2\nopen struct C2: SC2.(HasBase).Parent\n    public init(): base() => ()\nstruct S2\n    Self is HasBase\n    associate HasBase.Parent is C2.Q2\nopen struct K1\n    public open struct K2\n        public open struct Q2: R2\n            protected open struct N\n                public open struct Z\n                    public init() => ()\n                public init() => ()\n            public init(): base() => ()\n        public init() => ()\n    public init() => ()\nopen struct R2\n    private open struct N\n        public open struct Z\n            public init() => ()\n        public init() => ()\n" +
        "    public init() => ()\n    open struct T2: S2.(HasBase).Parent\n        public init(): base() => ()\n        open struct R1\n            private open struct N\n                public open struct Z\n                    public init() => ()\n                public init() => ()\n            public init() => ()\n            open struct T1: S1.(HasBase).Parent\n                public init(): base() => ()\n                struct U1\n                    Self is HasBase\n                    associate HasBase.Parent is Q1.N\n                open struct V1: U1.(HasBase).Parent\n                    public init(): base() => ()\n                struct U2\n                    Self is HasBase\n                    associate HasBase.Parent is K1.K2.Q2.N\n                open struct V2: U2.(HasBase).Parent\n                    public init(): base() => ()\n                struct SX\n                    Self is HasBase\n                    associate HasBase.Parent is Pair<V1.Z, V2.Z>\n                struct X: SX.(HasBase).Parent\n                    public init(): base() => ()\n        open struct Q1: R1\n            protected open struct N\n                public open struct Z\n                    public init() => ()\n                public init() => ()\n            public init(): base() => ()\n        struct S1\n            Self is HasBase\n            associate HasBase.Parent is Q1\nopen struct Pair<A, B>\n    public init() => ()";

    private const string Compared = MovedV + "        contract Con\n            associate Item\n            func f(self: ref/Self, x: ref/V.Z) -> Item\n        struct I\n            Self is Con\n";

    private const string Opened = "group Names\n    public open struct Q\n        public group G\n            public func one() -> i32 => 1\n";

    private const string OpenedQ = "            public open struct Q\n                public init() => ()\n";

    private const string OpenedHeir = "            public open struct Q: Names.Q\n                public init(): base() => ()\n";

    private const string ProjectedD = "        public init() => ()\nstruct D: Source.(HasBase).Parent\n    public init(): base() => ()\n";

    private const string OpenedR = "            public open struct R\n                public init() => ()\n                public group H\n                    public func two() -> i32 => 2\n";

    private const string OpenedD = "        public init() => ()\nstruct D: Q\n    public init(): base() => ()\n";

    private const string OpenedE = "struct E: R\n    public init(): base() => ()\n";

    private const string One = "public func main() -> ()\n    let x = one()\n";

    private const string Paradox = "contract HasBase\n    associate Parent\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N: Q\n        public init(): base() => ()\n    public init() => ()\n    struct T: T.S.(HasBase).Parent\n        public init(): base() => ()\n        struct S\n            Self is HasBase\n            associate HasBase.Parent is Q.N";

    private const string Prefix = "open struct Base\ncontract Origin\n    associate Item\nstruct Source<T>\n    T is i32\n    Self is Origin\n    associate Origin.Item is Base\n";

    // The runs of a program's first Bind: an edit makes the next Bind start from no known base.
    internal static int Runs(Compilation c)
    {
        c.Binding.Invalidate();
        var counter = Counter(c);
        c.Bind();
        return (int)(Counter(c) - counter);
    }

    private static ulong Counter(Compilation c) => (ulong)typeof(Binding).GetField("storageVersion", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;

    private static int Runs(string source) => Runs(MinimalEmissionTest.Analyze(source));

    private static StructKoto Type(Compilation c)
        => Assert.IsType<StructKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S"));

    private static BoundConformance Definition(Compilation c)
    {
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "C");
        return Assert.IsType<BoundConformance>(c.Binding.GetConformanceDefinition(Type(c).TypeOf()!, contract.SymbolOf()!));
    }

    private static string Records(Compilation c) => string.Join(" | ", c.Binding.Issues.Select(static x => $"{x.Code}@{x.Node.Akind}:{x.Node.Span}").Order());
}
