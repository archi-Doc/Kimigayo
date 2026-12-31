// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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
        const string middle = "open struct Generic<T>\nopen struct Middle: Generic<Source<string>.(Origin).Item>\n";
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
    [InlineData("open struct Generic<T>\nstruct S: Generic<Source<i32>.(Origin).Item>\n    Self is C")]
    [InlineData("open struct Generic<T>\nstruct S<U>: Generic<Source<U>.(Origin).Item>\n    U is i32\n    Self is C")]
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
        const string source = Prefix + "contract C\nopen struct Generic<T>\nstruct S: Generic<Source<i32>.(Origin).Item>\n    Self is C";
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
        var c = MinimalEmissionTest.Analyze(Prefix + "contract C\nopen struct Generic<T>\nstruct S: Generic<Source<i32>.(Origin).Item>\n    Self is C");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Base input formation failed.");
            }
        }));
    }

    // SPEC 6.2.2, 9.5: a base is a directly declared Type that the names of the clause's path, each with its arity, alone find: no inherited
    // member; the first name without a derivation, so a protected or private declaration behind an alias is skipped; a later name whatever
    // its access, whose failure is one record at the barred component. An argument is no part of the path: it takes a projection. A member read
    // behind a clause that gave no Type rests on that clause.
    [Theory]
    [InlineData("arity", "open struct Pair<A>\n    public open struct One\nopen struct Pair<A, B>\n    public open struct Two\nstruct D: Pair<i32>.One\nstruct E: Pair<i32, i32>.Two\n", "")]
    [InlineData("arity-i", "open struct Pair<A, B>\nstruct D: Pair<i32>\n", "InvalidTypeFormation_Kd: struct D: Pair<i32>")]
    [InlineData("inherited-i", "open struct Frame\n    public open struct Part\n        public open struct Knob\nopen struct Window : Frame\nstruct Lost : Window.Part.Knob\n", "InvalidTypeFormation_Kd: struct Lost : Window.Part.Knob")]
    [InlineData("missing-i", "open struct Frame\nopen struct Window : Frame\nstruct Lost : Window.Part\n", "UnresolvedBinding_Kd: struct Lost : Window.Part")]
    [InlineData("projection-in-argument", "contract Shape\n    associate Outline\nopen struct Frame\n    public open struct Part\nopen struct Window : Frame\nstruct Square\n    Self is Shape\n    associate Outline is Frame\nopen struct Shell<T>\nstruct Inset : Frame.Part\nstruct Boxed : Shell<Square.(Shape).Outline>\n", "")]
    [InlineData("barred-i", "open struct Q : R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct U : Q.N\n        public init() => ()\n        func g(self) -> i32 => self.far()\n", "InaccessibleBinding_Kd: struct U : Q.N")]
    [InlineData("barred", "open struct Q : R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct U : R.N\n        public init() => ()\n        func g(self) -> i32 => self.far()\n", "")]
    [InlineData("barred-before-last-i", "open struct Q : R\n    protected open struct N\n        public open struct K\n            public init() => ()\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public open struct K\n            public func far(self) -> i32 => 2\n            public init() => ()\n        public init() => ()\n    public init() => ()\n    struct U : Q.N.K\n        public init() => ()\n        func g(self) -> i32 => self.far()\n", "InaccessibleBinding_Kd: struct U : Q.N.K")]
    [InlineData("protected-skipped", "alias Q\nalias G\npublic open struct Q\n    protected open struct Node\npublic group G\n    public open struct Node\nstruct D : Node\n", "")]
    [InlineData("protected-of-heir-i", "alias Q\npublic open struct Q\n    protected open struct Node\nopen struct H : Q\n    protected struct D : Node\n", "UnresolvedBinding_Kd: protected struct D : Node")]
    [InlineData("protected-own-i", "alias Q\npublic open struct Q\n    protected open struct Node : Q\nstruct D : Node\n", "UnresolvedBinding_Kd: struct D : Node")]
    [InlineData("private-skipped", "alias Q\nalias P\ngroup Q\n    open struct N\ngroup P\n    public open struct N\nstruct D : N\n", "")]
    [InlineData("argument-opened", "alias P\nopen struct Q\n    public struct N\ngroup P\n    public struct N\nopen struct Shell<T>\nstruct O : Q\n    struct D : Shell<N>\n", "")]
    [InlineData("cycle-in-argument-i", "contract C\n    associate Item\nopen struct Shell<T>\nopen struct A : Shell<B.(C).Item>\n    Self is C\n    associate Item is i32\nopen struct B : A\n", "CyclicBinding_Kd: open struct A : Shell<B.(C).Item>")]
    [InlineData("unknown-i", "contract K<T>\nstruct D: Nope\n    Self is K<D.N>\n", "UnresolvedBinding_Kd: struct D: Nope | UnresolvedBinding_Kd: Self is K<D.N>")]
    [InlineData("nested-of-heir", "open struct Node\nopen struct Tree\n    public open struct Node\nstruct MyTree : Tree\n    public struct MyNode : Node\n", "")]
    [InlineData("short-projection-i", "contract Shape\n    associate Outline\nopen struct Frame\nstruct Square\n    Self is Shape\n    associate Outline is Frame\nstruct Drawn : Square.Outline\n", "InvalidTypeFormation_Kd: struct Drawn : Square.Outline")]
    [InlineData("read-behind-unknown-i", "open struct B: Nope\nopen struct C: B\nstruct D: C\ngroup Use\n    public let m: isize = D.G.k\n", "UnresolvedBinding_Kd: open struct B: Nope")]
    [InlineData("read-behind-arity-i", "open struct Pair<A, B>\n    public group G\n        public let k: isize = 3\nstruct D: Pair<i32>\ngroup Use\n    public let m: isize = D.G.k\n", "InvalidTypeFormation_Kd: struct D: Pair<i32>")]
    [InlineData("read-behind-argument-i", "open struct A<T>\n    public group G\n        public let k: isize = 1\nopen struct B: A<Missing>\nstruct D: B\ngroup Use\n    public let m: isize = D.G.k\n", "UnresolvedBinding_Kd: open struct B: A<Missing>")]
    public void ABaseIsFoundByTheNamesOfItsClause(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, program + "public func main() => ()\n", records);

    // SPEC 9.5: a clause bound inside another struct's clause: a Name in U's, W, is found without any base layer, so it is the outer W
    // whether or not D inherits a W from Q, whose clause reads D.U.X.
    [Theory]
    [InlineData(ThroughW + "open struct Q<T>\n    public struct W2\n    public init() => ()\nstruct D: Q<D.U.X>\n" + ThroughU)]
    [InlineData(ThroughW + "open struct Q<T>\n    public struct W\n    public init() => ()\nstruct D: Q<D.U.X>\n" + ThroughU)]
    public void AClauseBoundInsideAnotherIgnoresTheBases(string source)
        => CompilationTestHelper.AssertRecordsInEveryOrder(nameof(this.AClauseBoundInsideAnotherIgnoresTheBases), source + "\npublic func main() => ()\n", string.Empty);

    // SPEC 9.5, 9.6, 18.2.1 (the owner's O-1292; O-1171 (A) before): an alias's target is found by directly declared names alone, so a member
    // that a struct inherits is missing there, whatever opens the struct's base: an alias of the document, of another one or a default, or a
    // chain of two bases. It is one record at the path up to that member, and a use or a base clause that finds its Name only through the
    // alias rests on it. `inherited` lists each such path with the path of its declaration, which the second half writes in its place;
    // `records` is that program's. There the opened members take part in the lookup of the bases: two of one Name in stage 5 are ambiguous,
    // one stands before a default alias's (a second Q). The row without a path is the row before it without its alias.
    [Theory]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedD + One, "", "", "D.G Names.Q.G")]
    [InlineData("alias D.G\n" + One, "alias Names\n" + Opened + OpenedD, "", "D.G Names.Q.G")]
    [InlineData("alias D.G\n" + Opened + OpenedD + One, "", "Names", "D.G Names.Q.G")]
    [InlineData(Opened + OpenedD + One, "", "Names D.G", "D.G Names.Q.G")]
    [InlineData("alias E.H\nalias D.G\nalias Names\n" + Opened + OpenedR + OpenedD + OpenedE + One, "", "", "E.H Names.Q.G.R.H, D.G Names.Q.G")]
    [InlineData("alias D.G\n" + OpenedE, "alias E.H\nalias Names\n" + Opened + OpenedR + OpenedD, "", "E.H Names.Q.G.R.H, D.G Names.Q.G")]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedQ + OpenedD + One, "", "", "D.G Names.Q.G", "AmbiguousBinding_Kd Q")]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedQ + "        public init() => ()\nopen struct E: Q\n    public init(): base() => ()\nstruct D: E\n    public init(): base() => ()\n" + One, "", "", "D.G Names.Q.G", "AmbiguousBinding_Kd Q")]
    [InlineData("alias D.G\n" + OpenedE, "alias E.H\nalias Names\n" + Opened + OpenedR + "                    public open struct Q\n                        public init() => ()\n" + OpenedD, "", "E.H Names.Q.G.R.H, D.G Names.Q.G", "AmbiguousBinding_Kd Q")]
    [InlineData("alias D.G\n" + Opened + OpenedQ + OpenedD + One, "", "Names", "D.G Names.Q.G")]
    [InlineData("alias D.G\nalias E.H\n" + Opened + OpenedR + "        public init() => ()\n    public open struct R\n        public group H\n            public open struct Q\n                public group G\n                public init() => ()\n" + OpenedD + OpenedE, "", "Names", "D.G Names.Q.G, E.H Names.R.H")]
    [InlineData("alias D.G\n" + Opened + OpenedHeir + OpenedD + One, "", "Names", "D.G Names.Q.G")]
    [InlineData("alias D.G\nalias E.H\n" + "group Names\n    public open struct Q\n        public init() => ()\n    public open struct P\n        public group H\n            public open struct Q\n                public group G\n                    public func one() -> i32 => 1\n                public init() => ()\n" + OpenedD + "struct E: P\n    public init(): base() => ()\n" + One, "", "Names", "E.H Names.P.H, D.G Names.P.H.Q.G")]
    public void AnAliasTargetIsADeclaredMember(string source, string other, string defaultAliases, string inherited, params string[] records)
    {
        var paths = inherited.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(static x => x.Split(' ')).ToArray();
        Assert.Equal(paths.Select(static x => "UnresolvedBinding_Kd " + x[0]).Order(StringComparer.Ordinal), Bound(source, other, defaultAliases));
        Assert.Equal(records, Bound(Declared(source), Declared(other), Declared(defaultAliases)));

        string Declared(string text) => paths.Aggregate(text, static (x, path) => x.Replace(path[0], path[1], StringComparison.Ordinal));
    }

    // SPEC 9.5.1, 18.2.1: an alias's target is formed once, on demand or after the conformances are registered: its length may read a constant
    // through a base, whose argument may be a projection. A use that needs a target while it is formed closes a circle, which has its record
    // at that use; the length without a value has its own. A target that gives no Type has the one record: a clause that reads a Contract
    // through it rests on it, and another alias of its Name is a duplicate all the same (9.1); a named alias hides an opened name, whose alias
    // it never asks. A constant read for the length has the
    // answer that it has without the alias's circle: both paths of `Token.n` succeed by their names (SPEC 9.6).
    [Theory]
    [InlineData("own-member", "alias Family<[Limits.n of i32]>.H\ngroup Limits\n    public let n: isize = Outer.K.k\nstruct Outer: B\n    public group K\n        public let k: isize = 3\nstruct Family<T>\n    public group H\n        public open struct B\n            public let K: isize = 4\n", "")]
    [InlineData("projection-in-argument", "alias Family<[Limits.n of i32]>.H\ncontract C\n    associate Y\nopen struct Bz\nstruct O2\n    Self is C\n    associate Y is Bz\nopen struct Shell<T>\n    public group G\n        public let k: isize = 3\nstruct Outer: Shell<O2.(C).Y>\ngroup Limits\n    public let n: isize = Outer.G.k\nstruct Family<T>\n    public group H\n        public struct S\nstruct U\n    let s: S\n", "")]
    [InlineData("short-projection-in-argument", "alias Family<[Limits.n of i32]>.H\ncontract C\n    associate Y\nopen struct Bz\nstruct O2\n    Self is C\n    associate Y is Bz\nopen struct Shell<T>\n    public group G\n        public let k: isize = 3\nstruct Outer: Shell<O2.Y>\ngroup Limits\n    public let n: isize = Outer.G.k\nstruct Family<T>\n    public group H\n        public struct S\nstruct U\n    let s: S\n", "")]
    [InlineData("two-open-i", "alias Family<[Limits.n of i32]>.H\nalias Family<[3 of i32]>.H\ngroup Limits\n    public let n: isize = D.G.k\nstruct D: B\nstruct Family<T>\n    public group H\n        public let k: isize = 3\n        public open struct B\n            public group G\n                public let k: isize = 3\n", "CyclicBinding_Kd: struct D: B | InvalidTypeFormation_Kd: alias Family<[Limits.n of i32]>.H")]
    [InlineData("named-open-v", "alias H = Family<[3 of i32]>.H\nalias Family<[Limits.n of i32]>\ngroup Limits\n    public let n: isize = D.G.k\nstruct D: H.B\nstruct Family<T>\n    public group H\n        public let k: isize = 3\n        public open struct B\n            public group G\n                public let k: isize = 3\n", "")]
    [InlineData("two-named-i", "alias X = Family<[Limits.n of i32]>.H\nalias X = Family<[3 of i32]>.H\ngroup Limits\n    public let n: isize = D.G.k\nstruct D: X.B\nstruct Family<T>\n    public group H\n        public let k: isize = 3\n        public open struct B\n            public group G\n                public let k: isize = 3\n", "DuplicateBinding_Kd: alias X = Family<[3 of i32]>.H | InvalidTypeFormation_Kd: alias X = Family<[Limits.n of i32]>.H")]
    [InlineData("length-i", "alias Family<[Limits.n of i32]>.H\ngroup Limits\n    public let n: isize = E.G.m\nopen struct Base<T>\n    public group G\n        public let m: isize = 3\nstruct E: Base<[k of i32]>\nstruct Family<T>\n    public group H\n        public let k: isize = 3\n        public open struct B\n            public group G\n                public let k: isize = 3\n", "CyclicBinding_Kd: struct E: Base<[k of i32]> | InvalidTypeFormation_Kd: alias Family<[Limits.n of i32]>.H")]
    [InlineData("argument-two-i", "alias Family<[3 of i32]>.H\nalias Family<[Limits.n of i32]>.H\ngroup Limits\n    public let n: isize = E.G.m\nopen struct Base<T>\n    public group G\n        public let m: isize = 3\nstruct E: Base<B>\nstruct Family<T>\n    public group H\n        public let k: isize = 3\n        public open struct B\n            public group G\n                public let k: isize = 3\n", "CyclicBinding_Kd: struct E: Base<B> | InvalidTypeFormation_Kd: alias Family<[Limits.n of i32]>.H")]
    [InlineData("two-projections-i", "alias Family<[R.T.N.n of i32]>.H\ncontract C\n    associate Y\nstruct S\n    Self is C\n    associate Y is B\nstruct S2\n    Self is C\n    associate Y is B2\nstruct D: S2.(C).Y\nopen struct Q: R\n    protected group Kn\n        public let n: isize = D.G.k\nopen struct R\n    private group Kn\n        public let n: isize = 3\n    internal struct T: S.(C).Y\n        internal group N\n            public let n: isize = Q.Kn.n\nstruct Family<X>\n    public group H\n        public open struct B: Q\n        public open struct B2\n            public group G\n                public let k: isize = 3\n", "InvalidTypeFormation_Kd: internal struct T: S.(C).Y | InvalidTypeFormation_Kd: struct D: S2.(C).Y")]
    [InlineData("one-projection-i", "alias Family<[R.T.N.n of i32]>.H\ncontract C\n    associate Y\nstruct S2\n    Self is C\n    associate Y is B2\nstruct D: S2.(C).Y\nopen struct Q: R\n    protected group Kn\n        public let n: isize = D.G.k\nopen struct R\n    private group Kn\n        public let n: isize = 3\n    internal struct T: B\n        internal group N\n            public let n: isize = Q.Kn.n\nstruct Family<X>\n    public group H\n        public open struct B: Q\n        public open struct B2\n            public group G\n                public let k: isize = 3\n", "InvalidTypeFormation_Kd: alias Family<[R.T.N.n of i32]>.H | InvalidTypeFormation_Kd: struct D: S2.(C).Y")]
    [InlineData("clause-open-i", "alias Outer<Missing>.Hs\nstruct Outer<T>\n    public group Hs\n        public contract C\nstruct S\n    Self is C\nfunc f<T>(x: T) -> i32\n    T is C\n    return 1\n", "UnresolvedBinding_Kd: alias Outer<Missing>.Hs")]
    [InlineData("clause-named-i", "alias A = Outer<[(-1) of i32]>.Hs\nstruct Outer<T>\n    public group Hs\n        public contract C\nstruct S\n    Self is A.C\nfunc f<T>(x: T) -> i32\n    T is A.C\n    return 1\n", "InvalidTypeFormation_Kd: alias A = Outer<[(-1) of i32]>.Hs")]
    [InlineData("clause-argument-i", "alias Outer<Missing>.Hs\nstruct Outer<T>\n    public group Hs\n        public contract D<U>\nfunc f<T>(x: T) -> i32\n    T is D<i32>\n    return 1\n", "UnresolvedBinding_Kd: alias Outer<Missing>.Hs")]
    [InlineData("clause-conformance-i", "alias Outer<Missing>.Hs\nstruct Outer<T>\n    public group Hs\n        public contract D<U>\nstruct S\n    Self is D<i32>\n", "UnresolvedBinding_Kd: alias Outer<Missing>.Hs")]
    [InlineData("clause-when-i", "alias Outer.Hs\nstruct Outer<T>\n    public group Hs\n        public contract D<U>\ncontract E\nstruct Z<T>\n    Self is E when T is D<i32>\n", "InvalidTypeFormation_Kd: alias Outer.Hs")]
    [InlineData("clause-and-i", "alias Outer.Hs\nstruct Outer<T>\n    public group Hs\n        public contract D<U>\ncontract E\nfunc f<T>(x: T) -> i32\n    T is E and D<i32>\n    return 1\n", "InvalidTypeFormation_Kd: alias Outer.Hs")]
    [InlineData("both-paths-i", "alias Fv<[Q.n of i32]>.H\nstruct Fv<T>\n    public group H\n        public let Token: V = V.init()\nstruct V\n    public init() => ()\n    public let n: isize = 2\ngroup Token\n    public let n: isize = 4\ngroup Q\n    public let n: isize = Token.n\n", "AmbiguousBinding_Kd: public let n: isize = Token.n | InvalidTypeFormation_Kd: alias Fv<[Q.n of i32]>.H")]
    [InlineData("both-paths-control-i", "alias Fv<i32>.H\nstruct Fv<T>\n    public group H\n        public let Token: V = V.init()\nstruct V\n    public init() => ()\n    public let n: isize = 2\ngroup Token\n    public let n: isize = 4\ngroup Q\n    public let n: isize = Token.n\n", "AmbiguousBinding_Kd: public let n: isize = Token.n")]
    [InlineData("named-first-fails-i", "alias G = Outer<[Missing.n of i32]>.Hs\nalias G = Outer<[3 of i32]>.Hs\nstruct Outer<T>\n    public group Hs\n        public func one() -> i32 => 1\nfunc f() -> i32 => G.one()\n", "DuplicateBinding_Kd: alias G = Outer<[3 of i32]>.Hs | UnresolvedBinding_Kd: alias G = Outer<[Missing.n of i32]>.Hs")]
    [InlineData("named-second-fails-i", "alias G = Outer<[3 of i32]>.Hs\nalias G = Outer<[Missing.n of i32]>.Hs\nstruct Outer<T>\n    public group Hs\n        public func one() -> i32 => 1\nfunc f() -> i32 => G.one()\n", "DuplicateBinding_Kd: alias G = Outer<[Missing.n of i32]>.Hs | UnresolvedBinding_Kd: alias G = Outer<[Missing.n of i32]>.Hs")]
    [InlineData("named-three-i", "alias G = Outer<[Missing.n of i32]>.Hs\nalias G = Outer<[3 of i32]>.Hs\nalias G = Outer<[4 of i32]>.Hs\nstruct Outer<T>\n    public group Hs\n        public func one() -> i32 => 1\n", "DuplicateBinding_Kd: alias G = Outer<[3 of i32]>.Hs | DuplicateBinding_Kd: alias G = Outer<[4 of i32]>.Hs | UnresolvedBinding_Kd: alias G = Outer<[Missing.n of i32]>.Hs")]
    public void AnAliasIsFormedOnceItsLengthCanBeRead(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, program + "public func main() => ()\n", records);

    // SPEC 6.2.2, 23.1: a base named indirectly relates the declaration that it means and says how to name it. An inherited alias is such a declaration, whatever it
    // stands for (PLAN G4182).
    [Theory]
    [InlineData("contract Shape\n    associate Outline\nopen struct Frame\nstruct Square\n    Self is Shape\n    associate Outline is Frame\nstruct Drawn : Square.(Shape).Outline\n", "'Outline' is an associated Type; a base clause names its struct directly, never through a projection", "    associate Outline")]
    [InlineData("open struct Frame\n    public open struct Part\nopen struct Window : Frame\nstruct Lost : Window.Part\n", "'Part' is inherited here; a base clause names the struct where it is declared: Frame.Part", "    public open struct Part")]
    [InlineData("open struct Frame\n    public open struct Part\n    public alias Short = Part\nopen struct Window : Frame\nstruct Lost : Window.Short\n", "'Short' is inherited here; a base clause names the struct where it is declared: Frame.Short", "    public alias Short = Part")]
    [InlineData("open struct Sheet {origin o}\n    public group Gr\n        public open struct Own\n            public let text: ref{o}/i32\n            public init(text: ref{o}/i32) => self.text = text\n    public alias Mk = Gr.Own\n    public alias Lg = Gr\n    public alias Num = i32\nopen struct Heir {origin h} : Sheet{h}\nstruct P : Heir.Mk\n", "'Mk' is inherited here; a base clause names the struct where it is declared: Sheet.Mk", "    public alias Mk = Gr.Own")]
    [InlineData("open struct Sheet {origin o}\n    public group Gr\n        public open struct Own\n            public let text: ref{o}/i32\n            public init(text: ref{o}/i32) => self.text = text\n    public alias Mk = Gr.Own\n    public alias Lg = Gr\n    public alias Num = i32\nopen struct Heir {origin h} : Sheet{h}\nstruct P : Heir{static}.Mk\n", "'Mk' is inherited here; a base clause names the struct where it is declared: Sheet.Mk", "    public alias Mk = Gr.Own")]
    [InlineData("open struct Sheet {origin o}\n    public group Gr\n        public open struct Own\n            public let text: ref{o}/i32\n            public init(text: ref{o}/i32) => self.text = text\n    public alias Mk = Gr.Own\n    public alias Lg = Gr\n    public alias Num = i32\nopen struct Heir {origin h} : Sheet{h}\nstruct P : Heir.Lg.Own\n", "'Lg' is inherited here; a base clause names the struct where it is declared: Sheet.Lg", "    public alias Lg = Gr")]
    [InlineData("open struct Sheet {origin o}\n    public group Gr\n        public open struct Own\n            public let text: ref{o}/i32\n            public init(text: ref{o}/i32) => self.text = text\n    public alias Mk = Gr.Own\n    public alias Lg = Gr\n    public alias Num = i32\nopen struct Heir {origin h} : Sheet{h}\nstruct P {origin q} : Heir{q}.Lg.Own\n", "'Lg' is inherited here; a base clause names the struct where it is declared: Sheet.Lg", "    public alias Lg = Gr")]
    [InlineData("open struct Sheet {origin o}\n    public group Gr\n        public open struct Own\n            public let text: ref{o}/i32\n            public init(text: ref{o}/i32) => self.text = text\n    public alias Mk = Gr.Own\n    public alias Lg = Gr\n    public alias Num = i32\nopen struct Heir {origin h} : Sheet{h}\nstruct P : Heir.Num\n", "'Num' is inherited here; a base clause names the struct where it is declared: Sheet.Num", "    public alias Num = i32")]
    public void ABaseNamedIndirectlySaysHowToNameIt(string program, string note, string declaration)
    {
        var record = Assert.Single(CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(program + "public func main() => ()\n")));
        Assert.Equal(nameof(DiagnosticCode.InvalidTypeFormation_Kd), record.Code);
        Assert.Equal(note, record.Note);
        var start = Assert.Single(record.Related!).Span!.Value.Start;
        Assert.InRange(start, program.IndexOf(declaration, StringComparison.Ordinal), program.IndexOf(declaration, StringComparison.Ordinal) + declaration.Length);
    }

    // SPEC 9.5, 18.2.3: a configured default alias takes part in a base clause and in an alias's length as a source alias does: it gives the
    // Name that a protected declaration of an opened struct leaves free, and a circle through the Name it gives has its records. The
    // declarations in the reverse order have the same.
    [Theory]
    [InlineData("alias Q\n", "public open struct Q\n    protected open struct Node\ngroup Defaults\n    public open struct Node\nstruct D : Node\n")]
    [InlineData("alias Family<[Limits.n of i32]>.H\n", "group Limits\n    public let n: isize = q\ngroup Defaults\n    public let q: isize = 3\nstruct Family<T>\n    public group H\n        public let k: isize = 3\n")]
    [InlineData("alias Family<[Limits.n of i32]>.H\n", "group Limits\n    public let n: isize = k\ngroup Defaults\n    public let k: isize = 3\nstruct Family<T>\n    public group H\n        public let k: isize = 3\n", "CyclicBinding_Kd k", "InvalidTypeFormation_Kd Limits.n")]
    public void ADefaultAliasOpensItsNames(string alias, string declarations, params string[] records)
    {
        Assert.Equal(records, Bound(alias + declarations, string.Empty, "Defaults"));
        Assert.Equal(records, Bound(alias + string.Join('\n', Regex.Split(declarations.TrimEnd('\n'), "\n(?! )").Reverse()), string.Empty, "Defaults"));
    }

    // SPEC 9.4.2, 9.6: T derives from Q, so Q's own protected N is reached, not R's private one: in T's own Constraint (rx1) and in a
    // struct nested in T (rx1b).
    [Theory]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Q\n        Self is K<Q.N>\n        public init(): base() => ()", "T")]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Q\n        public init(): base() => ()\n        struct U\n            Self is K<Q.N>", "U")]
    public void AConstraintInADerivedStructSelectsTheNearDeclaration(string source, string owner)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var clause = Assert.IsType<IsKoto>(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == owner).ConstraintNodes.Single());
        var argument = Assert.IsType<GenericsKoto>(clause.Right).TypeArguments.Single();
        Assert.Equal("Q", ((DeclarationContainerKoto)argument.TypeOf()!.Symbol!.Scope.Owner).Name);
    }

    private const string ThroughW = "open struct W\n    public open struct X\n        public init() => ()\n    public init() => ()\n";

    private const string ThroughU = "    public init(): base() => ()\n    public struct U: W\n        public init(): base() => ()";

    private const string Maker = "contract Maker\n    associate Made\n    func make(self: ref/Self) -> Self.Made\nopen struct Q\n    public struct N\n    public init() => ()\n";

    private const string Oz = "            public open struct Oz\n                public init() => ()\n";

    private const string Opened = "group Names\n    public open struct Q\n        public group G\n            public func one() -> i32 => 1\n";

    private const string OpenedQ = "            public open struct Q\n                public init() => ()\n";

    private const string OpenedHeir = "            public open struct Q: Names.Q\n                public init(): base() => ()\n";

    private const string OpenedR = "            public open struct R\n                public init() => ()\n                public group H\n                    public func two() -> i32 => 2\n";

    private const string OpenedD = "        public init() => ()\nstruct D: Q\n    public init(): base() => ()\n";

    private const string OpenedE = "struct E: R\n    public init(): base() => ()\n";

    private const string One = "public func main() -> ()\n    let x = one()\n";

    private const string Prefix = "open struct Base\ncontract Origin\n    associate Item\nstruct Source<T>\n    T is i32\n    Self is Origin\n    associate Origin.Item is Base\n";

    // The records of two sources of a module with configured default aliases, each as its code and node, sorted.
    private static string[] Bound(string source, string other, string defaultAliases)
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.Alias = defaultAliases.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Main.kimi", source));
        c.Kotonoha.AddSource(new SourceDocument("Other.kimi", other));
        var complete = c.Bind().IsComplete;
        string[] found = [.. c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)];
        Assert.Equal(found.Length == 0, complete);
        return found;
    }

    private static StructKoto Type(Compilation c)
        => Assert.IsType<StructKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S"));

    private static BoundConformance Definition(Compilation c)
    {
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "C");
        return Assert.IsType<BoundConformance>(c.Binding.GetConformanceDefinition(Type(c).TypeOf()!, contract.SymbolOf()!));
    }
}
