// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class ConstraintBindingTest
{
    private const string NestedSubjects = "contract K\ncontract HasItem\n    associate Item\nstruct W<T>\n    public struct Inner\n        Self is K\n        Self is HasItem\n        associate HasItem.Item is i32\n        public init() => ()\n    public struct Mid\n        public struct Inner2\n            public init() => ()\nstruct N\n    public struct Inner\n        Self is K\n        public init() => ()\nstruct D<T>\n    Self is HasItem\n    associate HasItem.Item is T\n    public init() => ()\nstruct S<Z>\n";

    // Declarations a row adds after S: a nested generic B, and Containers with an Origin header for a BoundContainerQualifier.
    private const string BoundSubjects = "struct A\n    public struct B<U>\n        public struct C\n            Self is K\n            public init() => ()\nstruct Outer<T> {a}\n    public struct Cell\n        Self is K\n        public init() => ()\nstruct Plain {a}\n    public struct Cell\n        Self is K\n        public init() => ()\nstruct DO<T> {a}\n    Self is HasItem\n    associate HasItem.Item is T\n    public init() => ()\n";

    private const string LateClause = """
        contract Z
            func z(self: ref/Self) -> i32
        struct S
            i32 is Z
            public init() => ()
        contract D
            func n(self: ref/Self, s: ref/S) -> i32
        struct U
            Self is D
            public init() => ()
            public func n(self: ref/Self, s: ref/S) -> i32 => 1
        func use(u: ref/U, s: ref/S) -> i32 => u.n(s)
        """;

    private const string LateClauseValid = """
        contract Z
            func z(self: ref/Self) -> i32
        struct S
            public init() => ()
        contract D
            func n(self: ref/Self, s: ref/S) -> i32
        struct U
            Self is D
            public init() => ()
            public func n(self: ref/Self, s: ref/S) -> i32 => 1
        func use(u: ref/U, s: ref/S) -> i32 => u.n(s)
        """;

    private const string LateAfterItsReaders = """
        contract D
            func n(self: ref/Self, s: ref/S) -> i32
        struct U
            Self is D
            public init() => ()
            public func n(self: ref/Self, s: ref/S) -> i32 => 1
        func use1(u: ref/U, s: ref/S) -> i32 => u.n(s)
        func f(s: ref/S) -> i32 => 1
        func use2(s: ref/S) -> i32 => f(s)
        func use3(s: ref/S) -> i32 => f(s)
        struct S
            i32 is Z
            public init() => ()
        contract Z
            func z(self: ref/Self) -> i32
        """;

    private const string LateThroughAClosedClause = """
        contract Z
            func z(self: ref/Self) -> i32
        struct X
            i32 is Z
            public init() => ()
        struct Box<T>
            public init() => ()
        contract C
            func m(self: ref/Self, b: ref/Box<X>) -> i32
        struct U
            Self is C
            public init() => ()
            public func m(self: ref/Self, b: ref/Box<X>) -> i32 => 1
        struct W
            U is C
            public init() => ()
        func use(u: ref/U, b: ref/Box<X>, w: ref/W) -> i32 => u.m(b)
        """;

    private const string LateWithUses = """
        contract Z
            func z(self: ref/Self) -> i32
        struct S
            i32 is Z
            public init() => ()
            public func get(self: ref/Self) -> i32 => 1
        contract D
            func n(self: ref/Self, s: ref/S) -> S
        struct U
            Self is D
            public init() => ()
            public func n(self: ref/Self, s: ref/S) -> S => S.init()
        func use<T>(t: ref/T, s: ref/S) -> i32
            T is D
            return t.n(s).get()
        func use2(u: ref/U, s: ref/S) -> i32
            let f: (ref/U, ref/S) -> S = U.n
            return f(u, s).get() + u.n(s).get()
        """;

    private const string LateAssociated = """
        contract Z
            func z(self: ref/Self) -> i32
        contract C
            associate Item
            func get(self: ref/Self) -> Self.Item
        struct S
            i32 is Z
            public init() => ()
        struct H
            Self is C
            associate C.Item is S
            public init() => ()
            public func get(self: ref/Self) -> S => S.init()
        func read<T>(t: ref/T) -> T.Item
            T is C
            return t.get()
        func use(h: ref/H) -> S => read(h)
        """;

    private const string BoundRequirement = """
        contract Src<X>
            associate Item is Copy
        contract P<E>: Src<E>
            func read(self: ref/Self, v: ref/Box<Self.(Src<E>).Item>) -> i32
        struct Box<T>
            T is Copy
            public init() => ()
        struct S
            Self is P<i32>
            Self is P<string>
            associate Src<i32>.Item is i32
            associate Src<string>.Item is i64
            public init() => ()
            public func read(self: ref/Self, v: ref/Box<i32>) -> i32 => 1
            public func read(self: ref/Self, v: ref/Box<i64>) -> i32 => 2
        func via<T>(t: ref/T, b: ref/Box<T.(Src<i32>).Item>) -> i32
            T is P<i32>
            return t.read(b)
        func via2<T>(t: ref/T, b: ref/Box<T.(Src<string>).Item>) -> i32
            T is P<string>
            return t.read(b)
        """;

    private const string BoundRequirementNoPremise = """
        contract P<E>
            func read(self: ref/Self, v: ref/Box<E>) -> i32
        struct Box<T>
            T is Copy
            public init() => ()
        struct S
            Self is P<i32>
            Self is P<string>
            public init() => ()
            public func read(self: ref/Self, v: ref/Box<i32>) -> i32 => 1
            public func read(self: ref/Self, v: ref/Box<string>) -> i32 => 2
        func via<T>(t: ref/T, b: ref/Box<i32>) -> i32
            T is P<i32>
            return t.read(b)
        func via2<T>(t: ref/T, b: ref/Box<string>) -> i32
            T is P<string>
            return t.read(b)
        """;

    // An owner whose clause its formation decides (PLAN G354 (2)).
    private const string OwnedHolder = "struct H<T>\n    T is Owned\n    public let t: T\n    public init(t: T) => self.t = t@move\n";
    private const string CopyHolder = "struct K<T>\n    T is Copy\n    public let t: T\n";
    private const string CallableHolder = "struct H<F>\n    F is Callable<(ref/i32) -> i32>\n    public let f: F\n    public init(f: F) => self.f = f@move\n";

    // PLAN G671's requirements, each with a clause over the Contract's parameter T, and the group its calls are written in.
    private const string Put = "contract Put<T>\n    func put<U>(self: uniq/Self, u: U)\n        U is T\n";
    private const string PutPair = "contract Put<T>\n    func put<U>(self: uniq/Self, u: U)\n        U is (T, T)\n";
    private const string Make = "contract Make<T>\n    func make<U>(u: U) -> Self\n        U is T\n";
    private const string PutShown = "contract Show<T>\n    func show(self: ref/Self) -> T\ncontract Put<T>\n    func put<U>(self: uniq/Self, u: U)\n        U is Show<T>\n";
    private const string PutGet = Put + "contract Get<T>\n    func get<U>(self: ref/Self, u: U) -> T\n        U is T\n";
    private const string Run = "group M\n    public func run";

    // PLAN G2582's programs: a top-level `let` local w2 over the Borrow of `one`, and the statement printing the call's result.
    private const string W2 = "let one: i32 = 1\nlet w2 = one@ref\n";
    private const string RunsItem = "struct Rs<F, A>\n    F is Callable<(A) -> i32>\n    public let g: Option<F>\n    public init(f: F, x: A)\n        let n0 = f(x@move)\n        self.g = .None\n";
    private const string CalledTb = "struct Tb<F, A>\n    F is Callable<(A) -> i32>\n    public let g: Option<F>\n    public let a: Option<A>\n    public init()\n        self.g = .None\n        self.a = .None\n";
    private const string MarkedTb = "contract Mark\nstruct Tb<F, A>\n    Self is Mark\n    F is Callable<(A) -> i32>\n    public let g: Option<F>\n    public let a: Option<A>\n    public init()\n        self.g = .None\n        self.a = .None\n";
    private const string MarkWrap = "struct Wr<T>\n    T is Mark\n    public let t: Option<T>\n    public init() => self.t = .None\n";
    private const string PrintF = "public func main()\n    let one: i32 = 1\n    Console.writeLine(\"\\(f(one@ref))\")\n";
    private const string PrintW = "Console.writeLine(\"\\(w)\")\n";

    // The owner's O-44: a conformance reads no signature's formation, so a declaration that fails after the bodies keeps its own record and fails
    // no conformance naming it. LateAssociated's goes through the binding's own formation (R7-V5's S3). DECISIONS Q13 for the removed records.
    // PLAN G464 (SPEC 15.6.4 step 3, 8.2.3, 23.1.2; DECISIONS Q13, dependent): a call no longer forms its instantiated inputs, so a failed
    // declaration named only in a call's input gives the call no record (LateClause, LateAfterItsReaders, LateThroughAClosedClause); one
    // named in its result keeps its dependent record through the result's formation (LateWithUses, LateAssociated).
    [Theory]
    [InlineData(LateClause, "2*UnsatisfiedConstraint_Kd")]
    [InlineData(LateClauseValid, "clean")]
    [InlineData(LateAfterItsReaders, "2*UnsatisfiedConstraint_Kd")]
    [InlineData(LateThroughAClosedClause, "2*UnsatisfiedConstraint_Kd")]
    [InlineData(LateWithUses, "2*InvalidConstraint_Kd 2*UnsatisfiedConstraint_Kd")]
    [InlineData(LateAssociated, "1*InvalidConstraint_Kd 2*UnsatisfiedConstraint_Kd")] // R7-C3 C3-1b (F's C2 rulings 284 (3), 287; DECISIONS Q13, dependent): the user's record reads S's failed closed clause and rests (SPEC 23.1.2)
    public void ALateFailureStaysAtItsDeclaration(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // PLAN G375: a requirement's call is proven under its reference, not as its declaration, so it neither reads nor writes the kept Proven: `P<i32>`'s
    // call must not answer `P<string>`'s.
    [Theory]
    [InlineData(BoundRequirement, "clean")]
    [InlineData(BoundRequirementNoPremise, "1*NoApplicableOverload_Kd 1*UnprovenConstraint_Kd 2*UnsatisfiedConstraint_Kd")]
    public void ARequirementsCallIsOutsideTheKeptProven(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 8.6.4, 10.1 step 5 (PLAN G671): a requirement's clauses read the Contract's parameters at the reference the call goes through, as its
    // signature does, in the trial and in the selected call's obligation: under `C is Put<i32>`, put<U>'s `U is T` is `U is i32` (a direct,
    // explicit, structural, Type function, inherited, Contract-premise, premise-given, second-binding, nested and refined-with-arguments call).
    // The invalid twins keep dev's records, a second reference in scope included, except that the last names its failing clause (dev: `U is T`).
    [Theory]
    [InlineData(Put, "<C>(c: uniq/C)\n        C is Put<i32>\n        c.put(5)\n", "clean")]
    [InlineData(Put, "<C>(c: uniq/C)\n        C is Put<i32>\n        c.put<i32>(5)\n", "clean")]
    [InlineData(PutPair, "<C>(c: uniq/C)\n        C is Put<i32>\n        c.put((1, 2))\n", "clean")]
    [InlineData(Make, "<C>() -> C\n        C is Make<i32>\n        return C.make(5)\n", "clean")]
    [InlineData(Put + "contract Child: Put<i32>\n", "<C>(c: uniq/C)\n        C is Child\n        c.put(5)\n", "clean")]
    [InlineData(PutShown, "<C, W>(c: uniq/C, w: W)\n        C is Put<i32>\n        W is Show<i32>\n        c.put(w@move)\n", "clean")]
    [InlineData(Put, "<C, V>(c: uniq/C)\n        C is Put<V>\n        V is i32\n        c.put(5)\n", "clean")]
    [InlineData(Put, "<C>(c: uniq/C)\n        C is Put<i32>\n        C is Put<bool>\n        let x: i32 = 5\n        c.put(x)\n", "clean")]
    // P1i (PLAN G680, SPEC 10.2.1): U is bound only by the Literal's default, after selection, so the refuted clause is the call's record.
    [InlineData(Put, "<C>(c: uniq/C)\n        C is Put<bool>\n        c.put(5)\n", "UnsatisfiedConstraint_Kd@c.put(5) [subject=i32; member=put; constraint=U is T]")]
    [InlineData(Put, "<C, V>(c: uniq/C, v: V)\n        C is Put<V>\n        c.put(5)\n", "UnprovenConstraint_Kd@c.put(5) [subject=i32; member=put; constraint=U is T]")]
    [InlineData(PutShown, "<C, W>(c: uniq/C, w: W)\n        C is Put<i32>\n        W is Show<bool>\n        c.put(w@move)\n", "UnprovenConstraint_Kd@c.put(w@move) [subject=W; member=put; constraint=U is Show<T>]")]
    [InlineData(Put, "<C, D, V, W>(c: uniq/C, d: uniq/D, v: V, w: W)\n        C is Put<V>\n        D is Put<W>\n        c.put(w@move)\n", "UnprovenConstraint_Kd@c.put(w@move) [subject=W; member=put; constraint=U is T]")]
    [InlineData(Put + "contract Other<T>\n    func other(self: ref/Self)\n", "<C, V, W>(c: uniq/C, x: W)\n        C is Put<V>\n        C is Other<W>\n        c.put(x@move)\n", "UnprovenConstraint_Kd@c.put(x@move) [subject=W; member=put; constraint=U is T]")]
    [InlineData(PutGet, "<C, D, V>(c: uniq/C, d: ref/D, x: V)\n        C is Put<V>\n        D is Get<V>\n        c.put(d.get(x@move))\n", "clean")]
    [InlineData(
        PutGet,
        "<C, D, V, W>(c: uniq/C, d: ref/D, x: V)\n        C is Put<V>\n        D is Get<W>\n        c.put(d.get(x@move))\n",
        "UnprovenConstraint_Kd@c.put(d.get(x@move)) [subject=W; member=put; constraint=U is T] | UnprovenConstraint_Kd@d.get(x@move) [subject=V; member=get; constraint=U is T]")]
    [InlineData(Put + "contract Child<X>: Put<(X, X)>\n", "<C>(c: uniq/C, p: (i32, i32))\n        C is Child<i32>\n        c.put(p)\n", "clean")]
    [InlineData(Put + "contract Child<X>: Put<(X, X)>\n", "<C>(c: uniq/C, p: (i32, bool))\n        C is Child<i32>\n        c.put(p)\n", "NoApplicableOverload_Kd@c.put(p) [candidates=1]")]
    [InlineData(Put, "<C>(c: uniq/C)\n        C is Put<i32>\n        C is Put<bool>\n        c.put(5)\n", "AmbiguousBinding_Kd@c.put(5) [candidates=2]")]
    [InlineData(
        "contract Pair<T>\n    func pair<U, X>(self: uniq/Self, u: U, x: X)\n        U is T\n        X is (T, U)\n",
        "<C, V, W>(c: uniq/C, a: V, p: (V, W))\n        C is Pair<V>\n        c.pair(a@move, p@move)\n",
        "UnprovenConstraint_Kd@c.pair(a@move, p@move) [subject=(V, W); member=pair; constraint=X is (T, U)]")]
    public void ARequirementsClausesReadItsContractReference(string declarations, string run, string records)
    {
        var source = declarations + Run + run;
        var output = DiagnosticCorpus.Check(source, "Library");
        var actual = output.Diagnostics.Select(x => $"{x.Code}@{source.Substring(x.Span!.Value.Start, x.Span.Value.Length)} " +
            $"[{string.Join("; ", (x.Reason ?? []).Select(static y => $"{y.Name}={y.Value}"))}]");
        Assert.Equal((records == "clean", records), (output.Accepted, output.Diagnostics.Length == 0 ? "clean" : string.Join(" | ", actual)));
    }

    // R7-E2 E2-5b (C5 (a), the Front's k4; SPEC 8.3, 6.3.6): a synthesized constructor's clause is its structure's, so `K<string>.init()`
    // refutes it at the formation, whose record names no call, and the synthesized candidate is rejected by it: no clause record names the
    // constructor as its called declaration (a called declaration's name is read from the declaration, whatever it is: BindingTest's D-850
    // clause row). The formation's record is the same with `K<U>` in a generic function, where it is unproven.
    [Theory]
    [InlineData("func make() -> i32\n    let k = K<string>.init()\n", "UnsatisfiedConstraint_Kd", "K<string>")]
    [InlineData("func make<U>() -> i32\n    let k = K<U>.init()\n", "UnprovenConstraint_Kd", "K<U>")]
    public void ASynthesizedConstructorsClauseIsItsStructuresAtTheFormation(string function, string code, string formed)
    {
        var source = "struct K<T>\n    T is Copy\n    public let n: i32 = 0\n" + function + "    return 0\npublic func main() => ()\n";
        var records = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Contains(records, x => x.Code == code && source.Substring(x.Span!.Value.Start, x.Span.Value.Length) == formed && (x.Related ?? []).Length == 0);
        Assert.DoesNotContain(records, static x => (x.Related ?? []).Any(static r => r.Role == "declaration"));
    }

    // PLAN G375: a kept Proven is valid in its pass (Binding.DeclQuery), so an edit that fails the signature's Type is seen by the next pass's call.
    [Fact]
    public void NoKeptProvenCrossesAPass()
    {
        const string Valid = "contract C\n    func m(self: ref/Self) -> i32\nstruct S\n    Self is C\n    public init() => ()\n    public func m(self: ref/Self) -> i32 => 1\n" +
            "struct Box<T>\n    T is C\n    public init() => ()\nfunc take() -> Box<S>\n    return Box<S>.init()\nfunc use() -> i32\n    let b = take()\n    return 1";
        var failing = Valid.Replace("public func m(", "public func n(", StringComparison.Ordinal);
        var c = CompilationTestHelper.ParseSuccess(Valid);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Edit(failing, "m", "n");
        Assert.False(c.Bind().IsComplete);
        var fresh = CompilationTestHelper.ParseSuccess(failing);
        fresh.Bind();
        Assert.Equal(fresh.Binding.Issues.Select(static x => x.Code).Order(), c.Binding.Issues.Select(static x => x.Code).Order());
        Edit(Valid, "n", "m");
        Assert.True(c.Bind().IsComplete, Describe(c));

        void Edit(string source, string removed, string added)
        {
            var old = Implementation(c, removed);
            var donor = Implementation(CompilationTestHelper.ParseSuccess(source), added);
            ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
            Assert.True(KotoHelper.Replace(old.Parent!, old, donor));
        }

        static FunctionKoto Implementation(Compilation compilation, string name)
            => KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Parent is StructKoto && x.Name == name);
    }

    [Theory]
    [InlineData("T is i32", "i32", ConstraintProof.Proven)]
    [InlineData("T is not i32", "i32", ConstraintProof.Refuted)]
    [InlineData("T is not not i32", "i32", ConstraintProof.Proven)]
    [InlineData("T is (i32 and string)", "i32", ConstraintProof.Proven)]
    [InlineData("T is i32 and (string and bool)", "bool", ConstraintProof.Proven)]
    [InlineData("T is i32\n    T is string", "i32 and string", ConstraintProof.Proven)]
    [InlineData("T is i32", "i32 or string", ConstraintProof.Proven)]
    [InlineData("T is i32 or string", "i32 or string", ConstraintProof.Proven)]
    [InlineData("T is i32 or string", "i32", ConstraintProof.Unknown)]
    [InlineData("T is i32 or string\n    T is not i32", "string", ConstraintProof.Unknown)]
    [InlineData("T is not i32", "i32 and string", ConstraintProof.Refuted)]
    [InlineData("T is not i32\n    T is not string", "i32 or string", ConstraintProof.Refuted)]
    [InlineData("T is not i32", "i32 or string", ConstraintProof.Unknown)]
    [InlineData("T is not (i32 and string)", "not i32", ConstraintProof.Unknown)]
    [InlineData("T is i32\n    T is not i32", "bool", ConstraintProof.Error)]
    [InlineData("T is i32 and string\n    T is not string", "bool", ConstraintProof.Error)]
    [InlineData("T is i32", "i32 or Missing", ConstraintProof.Error)]
    [InlineData("T is not i32", "i32 and Missing", ConstraintProof.Refuted)] // SPEC 8.3.2 (O-711 (A)): the Refuted conjunct decides beside the Error one
    public void ProofUsesOnlySpecifiedRules(string assumptions, string query, ConstraintProof expected)
    {
        var c = Parse($"func context<T>(value: T)\n    {assumptions}\n    ()\nfunc query<T>(value: T)\n    T is {query}\n    ()");
        c.Bind();
        var context = Function(c, "context");
        var queryFunction = Function(c, "query");
        var proposition = ((IsKoto)queryFunction.TypeConstraints[0]).ConstraintOf()!;
        Assert.Equal(expected, c.Binding.Prove(proposition, queryFunction, [context.Parameters[0].Type.TypeOf()], context));
    }

    [Theory]
    [InlineData("i32", "1", true)]
    [InlineData("string", "1", false)]
    [InlineData("not string", "1", true)]
    [InlineData("i32 or string", "\"text\"", true)]
    [InlineData("i32 and string", "1", false)]
    public void CallsDischargeSubstitutedConstraints(string requirement, string argument, bool success)
    {
        var c = Parse($"func identity<T>(value: T) -> T\n    T is {requirement}\n    return value@move\nlet result = identity({argument})");
        Assert.Equal(success, c.Bind().IsComplete);
        if (!success)
        {
            // SPEC 10.2.1 (PLAN G680): the Literal binds T only by its default, after selection; the refuted clause is the call's record.
            Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnsatisfiedConstraint_Kd);
        }
    }

    [Theory]
    [InlineData("owner", true)]
    [InlineData("value", true)]
    [InlineData("owning", true)]
    [InlineData("ref", false)]
    [InlineData("borrow", false)]
    [InlineData("reference", false)]
    [InlineData("safe", false)]
    [InlineData("all", false)]
    public void SemanticsRequirementsUseTheSpecifiedClosedCategories(string requirement, bool success)
    {
        var c = Parse($"func f<s/T>(value: s/T)\n    s is {requirement}\n    ()\nf(1)");
        Assert.Equal(success, c.Bind().IsComplete);
    }

    [Fact]
    public void CallerAssumptionsProveCalleeConstraintsWithoutUsingCalleeAssumptions()
    {
        var c = Parse("func required<T>(value: T)\n    T is i32\n    ()\nfunc caller<U>(value: U)\n    U is i32\n    required(value)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var missing = Parse("func required<T>(value: T)\n    T is i32\n    ()\nfunc caller<T>(value: T)\n    required(value)");
        Assert.False(missing.Bind().IsComplete);
    }

    [Fact]
    public void ForwardedPairConstraintsRetainTargetProjectionIdentity()
    {
        var c = Parse("func required<s/T>(value: s/T)\n    T is i32\n    s is owning\n    ()\nfunc caller<r/U>(value: r/U)\n    U is i32\n    r is owning\n    required(value@move)");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void SemanticsCategoriesCannotBeShadowedInRequirementRole()
    {
        var c = Parse("struct owning\nfunc f<s/T>(value: s/T)\n    s is owning\n    ()\nf(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    // PLAN G704 (SPEC 3.1.3, 22.1, 9.5): `Never` is a Kimi declaration, so a requirement atom names it by ordinary lookup, as a Type position
    // does (dev: UnresolvedBinding_Kd in every Constraint region): bare, `Kimi.Never` (stage 4) and `::Kimi.Never`, and a nearer declaration
    // shadows it (a Type parameter, a group's contract). Invalid twins follow the valid rows, each rejected by its own rule.
    [Theory]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never\n    ()", "clean")]
    [InlineData("func f<T>(a: T) -> ()\n    T is not Never\n    ()", "clean")]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never and Copy\n    ()", "clean")]
    [InlineData("func f<T>(a: T) -> ()\n    T is (Never)\n    ()", "clean")]
    [InlineData("struct S<T>\n    T is Never\n    var v: i32", "clean")]
    [InlineData("enum E<T>\n    T is Never\n    A\n    B", "clean")]
    [InlineData("contract D\n    func d(self: ref/Self) -> string\nstruct S<T>\n    var v: i32\n    Self is D when T is Never\n        public func d(self: ref/Self) -> string => \"s\"", "clean")]
    [InlineData("struct Box<E>\n    var v: i32\n    public func same(self) -> ()\n        E is Never\n        ()", "clean")]
    [InlineData("contract C<X>\n    X is Never\n    associate A is Never\n    func g<U>(self: ref/Self, u: U) -> ()\n        U is Never", "clean")]
    [InlineData("contract C\n    associate A\nstruct S\n    Self is C\n    associate A is Never", "clean")]
    [InlineData("func g(a: Never) -> () => ()\nfunc f<T>(a: T) -> ()\n    T is Never\n    g(a@move)", "clean")]
    [InlineData("func f<Never, T>(a: T, b: Never) -> ()\n    T is Never\n    ()\nfunc use() -> () => f<i32, i32>(1, 2)", "clean")]
    [InlineData("func f<T>(a: T) -> ()\n    T is ::Kimi.Never\n    ()\nfunc k<T>(a: T) -> ()\n    T is Option<::Kimi.Never>\n    ()", "clean")]
    [InlineData("func f<T>(a: T) -> ()\n    T is Kimi.Never\n    ()", "clean")]
    [InlineData("group G\n    contract Never\n        func g(self: ref/Self) -> ()\n    func f<T>(a: T) -> ()\n        T is Never\n        ()", "clean")]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never\n    ()\nfunc use() -> () => f(1)", "1*UnsatisfiedConstraint_Kd")]
    [InlineData("func f<T>(a: ref/T) -> i32\n    T is Never\n    return a.v", "1*UnresolvedBinding_Kd")]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never<i32>\n    ()", "1*InvalidConstraint_Kd 1*InvalidTypeFormation_Kd")]
    [InlineData("func f<Never, T>(a: T, b: Never) -> ()\n    T is Never\n    ()\nfunc use() -> () => f<string, i32>(1, \"s\")", "1*NoApplicableOverload_Kd")]
    public void NeverInARequirementIsFoundByOrdinaryLookup(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // PLAN G567-a (the owner's O-249 Q2 (a)): SPEC 8.2.1: a subject whose path writes Type arguments is a Constraint subject only as an
    // associated-Type projection; a nested Type reached through Type arguments written on any segment of its path or inside a
    // BoundContainerQualifier, in any region that admits the subject, is none (InvalidConstraint_Kd at the clause; these were accepted,
    // and the clause's record is the only one: a5, s3use). A nested Type written without Type arguments (Inner, Self.Inner, N.Inner,
    // (Plain{o}).Cell) and every projection stay subjects.
    [Theory]
    [InlineData(NestedSubjects + "    W<Z>.Inner is K\n    public init() => ()", "1*InvalidConstraint_Kd")] // s1
    [InlineData(NestedSubjects + "    W<i32>.Inner is K\n    public init() => ()", "1*InvalidConstraint_Kd")] // t1, closed
    [InlineData(NestedSubjects + "    W<Z>.Mid.Inner2 is K\n    public init() => ()", "1*InvalidConstraint_Kd")] // t3
    [InlineData("contract K\nstruct W<T>\n    W<T>.Inner is K\n    public struct Inner\n        public init() => ()", "1*InvalidConstraint_Kd")] // t7, in W's own region
    [InlineData(NestedSubjects + "    W<Z>.Inner is W<i32>.Inner\n    public init() => ()\n    public func get(z: Z) -> i32 => z@move", "1*InvalidConstraint_Kd 1*TypeMismatch_Kd")] // s3: its subject record and the body's own
    [InlineData(NestedSubjects + "    (Outer<Z>{o}).Cell is K\n    public init() => ()\n" + BoundSubjects, "1*InvalidConstraint_Kd")] // a11, through a BoundContainerQualifier
    [InlineData(NestedSubjects + "    (Outer<i32>{o}).Cell is K\n    public init() => ()\n" + BoundSubjects, "1*InvalidConstraint_Kd")] // a18, closed
    [InlineData(NestedSubjects + "    A.B<Z>.C is K\n    public init() => ()\n" + BoundSubjects, "1*InvalidConstraint_Kd")] // a2, Type arguments on a middle segment
    [InlineData(NestedSubjects + "    public init() => ()\ncontract C2\n    W<Self>.Inner is K", "1*InvalidConstraint_Kd")] // a8, Contract-wide
    [InlineData(NestedSubjects + "    W<Z>.Inner is not K\n    public init() => ()", "1*InvalidConstraint_Kd")] // a5: the clause's record alone, none at S
    [InlineData(NestedSubjects + "    W<Z>.Inner is W<i32>.Inner\n    public init() => ()\nfunc use() => S<i64>.init()", "1*InvalidConstraint_Kd")] // s3use: the use rests on the clause
    [InlineData("contract K\nstruct W<T>\n    Inner is K\n    public struct Inner\n        public init() => ()", "2*InvalidConstraint_Kd")] // v1: O-344 (a), Inner declares no K
    [InlineData("contract K\nstruct W<T>\n    Self.Inner is K\n    public struct Inner\n        public init() => ()", "3*InvalidConstraint_Kd")] // v2: O-344 (a); the third record repeats a line: a duplicate pinned until its PLAN line (record selection, ruling 130) is fixed
    [InlineData(NestedSubjects + "    N.Inner is K\n    public init() => ()", "clean")] // v3
    [InlineData(NestedSubjects + "    D<i32>.Item is Copy\n    public init() => ()", "clean")] // p5, a projection whose value is known
    [InlineData(NestedSubjects + "    D<W<Z>.Inner>.Item is K\n    public init() => ()", "clean")] // p8
    [InlineData(NestedSubjects + "    (Plain{o}).Cell is K\n    public init() => ()\n" + BoundSubjects, "clean")] // g1, a qualifier binding Origins only
    [InlineData(NestedSubjects + "    (DO<Z>{o}).Item is K\n    public init() => ()\n" + BoundSubjects, "clean")] // g2, a projection through a BoundContainerQualifier
    public void ANestedTypeThroughWrittenTypeArgumentsIsNoSubject(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // PLAN G615 (the owner's O-141 (a)): invalid by SPEC 8.2.3 "Premise errors" (a Refuted identity between two premises). R7-C3a's identity
    // classes make the class a Conflict: one premise error at f in either order, and a body using both adds no record resting on it.
    // PLAN G1356 (B's ruling 7; SPEC 8.2.3, 23.1.2 rule W): so does every single-requirement operator decision over T, whose Error proof
    // read the conflict: the integer row (`%`), Negatable's `-`, a shift count and a non-composite comparison (fail-before: their own
    // InvalidConstraint_Kd at the operation).
    [Theory]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never\n    T is i32\n    ()")]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never\n    T is string\n    ()")]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never\n    T is Option<i32>\n    ()")]
    [InlineData("func f<T>(a: T) -> ()\n    T is Never\n    T is ()\n    ()")]
    [InlineData("func f<T>(a: T) -> i32\n    T is Never\n    T is i32\n    return a + 1")] // A body using both (review 1's g4r, c5; O-147 (c)).
    [InlineData("func f<T>(a: T) -> i32\n    T is i32\n    T is Never\n    return a + 1")]
    [InlineData("func f<T>(a: T) -> i32\n    T is Never\n    T is i32\n    return a % 1")]
    [InlineData("func f<T>(a: T) -> i32\n    T is Never\n    T is i32\n    return -a")]
    [InlineData("func f<T>(a: T) -> i32\n    T is Never\n    T is i32\n    return 1 << a")]
    [InlineData("func f<T>(a: T) -> bool\n    T is Never\n    T is i32\n    return a < a")]
    public void NeverWithAConflictingIdentityPremiseIsAPremiseError(string source)
        => Assert.Equal("1*InvalidConstraint_Kd", DiagnosticCorpus.RecordProfile(source));

    [Fact]
    public void PropositionIdentityPreservesOrigins()
    {
        var c = Parse("func query<T>(value: T)\n    T is ref/i32 during static\n    ()\nfunc context(value: ref/i32 during a) => ()");
        c.Bind();
        var query = Function(c, "query");
        var context = Function(c, "context");
        var constraint = ((IsKoto)query.TypeConstraints[0]).ConstraintOf()!;
        Assert.Equal(ConstraintProof.Unknown, c.Binding.Prove(constraint, query, [context.Parameters[0].Type.TypeOf()], context));
        Assert.Equal(ConstraintProof.Proven, c.Binding.Prove(constraint, query, [constraint.RequiredType], context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstraintApplicabilityIsIndependentOfDeclarationOrder(bool reverse)
    {
        const string a = "func f<T>(x: T) -> i32\n    T is string\n    return 0\n";
        const string b = "func f(x: i32) -> i32 => x\n";
        var c = Parse((reverse ? b + a : a + b) + "let result = f(1@i32)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single();
        Assert.Empty(((FunctionKoto)call.SymbolOf()!.Declaration).GenericArguments);
    }

    [Fact]
    public void GenericTypeUsesMustSatisfyInputConstraints()
    {
        var good = Parse("struct Box<T>\n    T is i32\n    let value: T\nfunc f(x: Box<i32>) => ()");
        Assert.True(good.Bind().IsComplete, Describe(good));
        var bad = Parse("struct Box<T>\n    T is i32\n    let value: T\nfunc f(x: Box<string>) => ()");
        Assert.False(bad.Bind().IsComplete);
        Assert.Contains(bad.Binding.Issues, x => x.Code == DiagnosticCode.UnsatisfiedConstraint_Kd);
    }

    [Fact]
    public void InvalidGenericTypeInARequirementPoisonsItsEvidence()
    {
        var c = Parse("struct Box<T>\n    T is i32\n    let value: T\nfunc f<U>(value: U)\n    U is i32 or Box<string>\n    ()");
        Assert.False(c.Bind().IsComplete);
        var function = Function(c, "f");
        Assert.Equal(ConstraintProof.Error, c.Binding.Prove(((IsKoto)function.TypeConstraints[0]).ConstraintOf()!, function));
    }

    [Fact]
    public void ConstraintsDoNotDistinguishSignatures()
    {
        var c = Parse("func f<T>(x: T)\n    T is i32\n    ()\nfunc f<U>(y: U)\n    U is string\n    ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(2, c.Binding.Issues.Count(x => x.Code == DiagnosticCode.DuplicateBinding_Kd));
    }

    [Fact]
    public void OuterSlotsAreNotAlphaRenamedAsFunctionSlots()
    {
        // The Signatures are distinct (no duplicate); the pair is rejected only by the parameter acquisition shape of SPEC 7.4,
        // because the outer slot T and the own slot V are different bindings that may take different Semantics.
        var c = Parse("struct Box<T>\n    func f<U>(x: T) => ()\n    func f<V>(x: V) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal([DiagnosticCode.ParameterShapeMismatch_Kd], c.Binding.Issues.Select(static x => x.Code));
    }

    [Theory]
    [InlineData("func f<s/T>(x: T)\n    s is valueborrow\n    ()")]
    [InlineData("struct Dog\nfunc f<T>(x: obj/T)\n    T is Dog\n    ()")]
    [InlineData("func f<s/T, U>(x: s/U)\n    s is owner\n    ()")]
    public void DefinitionRolesCanBeProvedFromValidatedInputs(string source)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.DoesNotContain(c.Binding.Obligations, x => x.Deadline == BindingDeadline.Definition);
    }

    [Fact]
    public void UnconstrainedTargetProjectionCannotPassDefinitionChecking()
    {
        var c = Parse("func f<s/T>(x: T) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenConstraint_Kd);
    }

    // SPEC 8.15: a composite clause that a caller's premises cannot prove reports the subject named by its operands.
    [Theory]
    [InlineData("s is ref or uniq", "s is borrow")]
    [InlineData("s is not owner and not obj", "s is owner or borrow")]
    public void CompositeClausesReportTheirSubjectAtTheCall(string required, string premise)
    {
        var source = $"func need<s/T>(value: ref/(s/T))\n    {required}\n    ()\nfunc outer<s/T>(value: ref/(s/T))\n    {premise}\n    need(value)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("UnprovenConstraint_Kd", error.Code);
        Assert.Equal("need(value)", error.Text);
        Assert.Contains($"requires {required}; this condition cannot be proven for s/T", error.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("func need<T>(value: ref/T)\n    T is Copy or Owned\n    ()\nfunc outer<T>(value: ref/T) => need(value)", "need(value)", "T is Copy or Owned", "T")]
    [InlineData("func need<T>(value: ref/T)\n    T is Copy and Owned\n    ()\nfunc outer<T>(value: ref/T) => need(value)", "need(value)", "T is Copy and Owned", "T")]
    [InlineData("func need<T>(value: ref/T)\n    T is not Copy\n    ()\nfunc outer<T>(value: ref/T) => need(value)", "need(value)", "T is not Copy", "T")]
    [InlineData("contract Describe\n    func describe(self: ref/Self) -> i64\nstruct Box<T>\n    var value: T\n    Self is Describe when T is Copy and Owned\n        public func describe(self: ref/Self) -> i64 => 1\nfunc outer<T>(b: ref/Box<T>) -> i64 => b.describe()", "b.describe()", "T is Copy and Owned", "T")]
    public void CompositeContractClausesReportTheirSubjectAtTheUse(string source, string use, string clause, string subject)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("UnprovenConstraint_Kd", error.Code);
        Assert.Equal(use, error.Text);
        Assert.Contains($"requires {clause}; this condition cannot be proven for {subject}", error.Note, StringComparison.Ordinal);
    }

    // SPEC 8.3, 10.5: a candidate refuted by a composite clause names the subject that its operands share.
    [Theory]
    [InlineData("func need<s/T>(value: ref/(s/T))\n    s is rc or arc\n    ()\nfunc outer<s/T>(value: ref/(s/T))\n    s is borrow\n    need(value)", "s is rc or arc", "s/T")]
    [InlineData("func need<T>(value: ref/T)\n    T is not Copy or Owned\n    ()\nlet x = 1\nneed(x)", "T is not Copy or Owned", "i32")]
    // SPEC 8.6: a refuted operand keeps its cause.
    [InlineData("contract Same\n    func same(self: ref/Self, other: ref/Self) -> bool\nopen struct Shape\n    Self is Same\n    public init() => ()\n    public func same(self: ref/Self, other: ref/Self) -> bool => true\nstruct Circle: Shape\n    public init() => ()\nfunc need<T>(value: ref/T)\n    T is Same and Owned\n    ()\nlet c = Circle.init()\nneed(c)", "T is Same and Owned", "Circle. The retained implementation Shape.same keeps Shape as Self")]
    public void RefutedCompositeCandidatesNameTheirSubject(string source, string clause, string subject)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("NoApplicableOverload_Kd", error.Code);
        Assert.Contains($"requires {clause}; this condition is refuted for {subject}", error.Note, StringComparison.Ordinal);
    }

    // SPEC 8.3, 23.1.2 (PLAN G354 (2)): a Type's formation publishes the clause fact it decides on, so a call or a Function Item that
    // rests on an owner's or an argument's formation names that clause (the first at the highest rank) and, for a Type argument's, the
    // declaration that states it (an id<K<string>> row was InternalInvariant_Kd before); a callee's signature, proven again at each use,
    // explains none while PLAN G375's sigref1 stays open (null Note).
    [Theory]
    [InlineData(OwnedHolder + "func use(x: ref/i32) -> i32\n    let h = H.init(t: x)\n    return 0", "UnprovenConstraint_Kd", "H.init(t: x)", "Call init requires T is Owned; this condition cannot be proven for ref/i32")] // G1278-A (Q13; F's G1278-4): the inferring construction is its Type's site; its Final record names the clause (BU-136)
    [InlineData(CallableHolder + "func use(g: (ref/i32 during static) -> i32) -> i32\n    let h = H.init(f: g@move)\n    return 0", "UnprovenConstraint_Kd", "g@move", "F is Callable<(ref/i32) -> i32> compares whole contracts and is not proven: the 1st parameter requires the omitted Origin of ref/i32 outlives static; its Origin part is judged from the premises alone (SPEC 8.10, 10.7, 15.6.1)")] // G572 U2a (Q13): the Callable record at its argument (U2a-2)
    [InlineData(OwnedHolder + "func mk<U>(u: U) -> H<U>\n    return H.init(t: u@move)\nfunc use(x: ref/i32) -> i32\n    let h = mk(u: x)\n    return 0", "UnprovenConstraint_Kd", "H.init(t: u@move)", "Call init requires T is Owned; this condition cannot be proven for U")] // G1278-A (Q13; F's G1278-4): the inferring construction is a site of its own and proves its own clause; mk's result carries H<U>
    [InlineData(CallableHolder + "func use(g: i32) -> i32\n    let h = H.init(f: g)\n    return 0", "NoApplicableOverload_Kd", "H.init(f: g)", "init requires F is Callable<(ref/i32) -> i32>; this condition is refuted for i32")]
    [InlineData(OwnedHolder + "func id<U>(u: U) -> i32 => 0\nfunc use() -> i32\n    let f = id<H<ref/i32>>\n    return 0", "UnprovenConstraint_Kd", "id<H<ref/i32>>", "Function Item id: H requires T is Owned; this condition cannot be proven for ref/i32")]
    [InlineData("struct H<T>\n    T is Copy\n    public let t: T\nstruct K<T>\n    T is Copy\n    public let t: T\nfunc id2<U, V>(u: U, v: V) -> i32 => 0\nfunc use() -> i32\n    let f = id2<H<string>, K<Array<i32>>>\n    return 0", "UnsatisfiedConstraint_Kd", "id2<H<string>, K<Array<i32>>>", "Function Item id2: H requires T is Copy; this condition is refuted for string")]
    [InlineData(CopyHolder + "func g<U>() -> i32 => 0\nfunc use() -> i32\n    return g<K<string>>()", "NoApplicableOverload_Kd", "g<K<string>>()", "g: K requires T is Copy; this condition is refuted for string")]
    [InlineData(CopyHolder + "func id<U>(u: i32) -> i32 => 0\nfunc use() -> i32\n    let f: (i32) -> i32 = id<K<string>>\n    return 0", "UnsatisfiedConstraint_Kd", "id<K<string>>", "Function Item id: K requires T is Copy; this condition is refuted for string")]
    [InlineData(OwnedHolder + "func mk<U>(h: ref/H<U>) -> i32 => 0\nfunc use(h: ref/H<i32>) -> i32\n    return mk(h: h)", "UnprovenConstraint_Kd", "H<U>", null)] // G572 U2a (Q13): the declaration's record; the call rests on it (sigref1)
    public void ATypeFormationExplainsTheUseThatRestsOnIt(string source, string code, string use, string? note)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Text == use);
        Assert.Equal(code, error.Code);
        Assert.Equal(note, error.Note);
    }

    // The valid twins of ATypeFormationExplainsTheUseThatRestsOnIt.
    [Theory]
    [InlineData(OwnedHolder + "func use(x: i32) -> i32\n    let h = H.init(t: x)\n    return 0")]
    [InlineData(CallableHolder + "func use(g: (ref/i32) -> i32) -> i32\n    let h = H.init(f: g@move)\n    return 0")]
    [InlineData(OwnedHolder + "func id<U>(u: U) -> i32 => 0\nfunc use() -> i32\n    let f = id<H<i32>>\n    return 0")]
    public void ATypeFormationThatHoldsLeavesTheUseValid(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues));
    }

    // SPEC 8.6.3, 23.1.2 (R7-V1c, PLAN G373): a written Type's failing clause is one record at its occurrence wherever the Type is
    // written (a parameter, a Function Type's result in a Field, a Field, a result, a local's annotation, a nested argument); two
    // occurrences are two records. A transparent wrapper and the Type it wraps are one occurrence: dev recorded the clause at both.
    // Parentheses are transparent (SPEC 8.3.1): `(Box<S>)`, `((Box<S>))` and a one-parameter Function Type's `(Box<S>) -> i32` are one
    // occurrence each, recorded at the Type they hold (dev: one record per layer). Records of the declarations that carry the Type (at
    // other spans) are not counted here.
    [Theory]
    [InlineData("func g(x: Box<S>) => ()", "7:11")]
    [InlineData("struct H\n    public var f: (i32) -> Box<S>", "8:28")]
    [InlineData("struct H\n    public var x: Box<S>", "8:19")]
    [InlineData("func g() -> Box<S> => $abort(\"no\")", "7:13")]
    [InlineData("func g()\n    let b: Option<Box<S>> = .None", "8:19")]
    [InlineData("func g(x: Array<Option<Box<S>>>) => ()", "7:24")]
    [InlineData("func g(x: Box<S>, y: Box<S>) => ()", "7:11 7:22")]
    [InlineData("func g(x: (Box<S>)) => ()", "7:12")]
    [InlineData("func g(x: ((Box<S>))) => ()", "7:13")]
    [InlineData("func g(f: (Box<S>) -> i32) => ()", "7:12")]
    [InlineData("struct H\n    public var f: (Box<S>) -> i32", "8:20")]
    [InlineData("func g(f: (Box<S>, i32) -> i32) => ()", "7:12")]
    [InlineData("func g(x: Array<Option<Box<K>>>) => ()", "")]
    [InlineData("func g(x: (Box<K>)) => ()", "")]
    [InlineData("struct H\n    public var f: (i32) -> Box<K>", "")]
    public void AWrittenTypesFailingClauseIsOneRecordAtItsOccurrence(string declaration, string occurrences)
    {
        var records = DiagnosticCorpus.LocatedRecords("contract C\nstruct Box<T>\n    T is C\nstruct S\nstruct K\n    Self is C\n" + declaration + "\npublic func main() => ()\n");
        Assert.Equal(occurrences, string.Join(' ', records.Select(static x => x.Split(' ', 4)).Where(static x => x.Length > 2 && x[2].TrimStart('(').StartsWith("Box<", StringComparison.Ordinal)).Select(static x => x[1])));
        Assert.All(records, static x => Assert.StartsWith("UnsatisfiedConstraint_Kd ", x, StringComparison.Ordinal));
    }

    // SPEC 8.6.3, 23.1.2 (PLAN G1278): a constructed Type with clauses is judged once, at its formation site; a node that carries it (a
    // Function at its result, a Field, a local or a parameter and their reads, a call result, an acquisition or a `let` at its expected
    // Type) is neither judged nor rested (Q13: their restating records are gone). Guards keep their independent records: a Type written
    // in an expression, a call's own clause (8.3.1), a literal and an acquisition that infer their Type (12.4, 10.8), a body's own
    // failure. `struct H`'s 8:12 is ValidateAccessor's (PLAN G1278-B); dictann's literal 8:33, a carrier still judged, is named open.
    [Theory]
    [InlineData("struct H\n    public var x: Box<S>", "UnsatisfiedConstraint_Kd 8:12 | UnsatisfiedConstraint_Kd 8:19")]
    [InlineData("func g() -> Box<S> => $abort(\"no\")", "UnsatisfiedConstraint_Kd 7:13")]
    [InlineData("func g()\n    let b: Option<Box<S>> = .None", "UnsatisfiedConstraint_Kd 8:19")]
    [InlineData("func g() -> Box<S> => $abort(\"no\")\nfunc h() -> i32\n    let v = g()\n    return v.nope", "NoApplicableOverload_Kd 9:13 | UnsatisfiedConstraint_Kd 7:13")]
    [InlineData("func g(b: Box<S>) -> i32\n    return b.nope", "UnresolvedBinding_Kd 8:12 | UnsatisfiedConstraint_Kd 7:11")]
    [InlineData("func g(p: Box<S>) -> i32\n    let b: Box<S> = p@move\n    return b.nope", "UnresolvedBinding_Kd 9:12 | UnsatisfiedConstraint_Kd 7:11 | UnsatisfiedConstraint_Kd 8:12")]
    [InlineData("func g(s: S)\n    let d: Dictionary<S, i32> = [s@move: 1]", "UnsatisfiedConstraint_Kd 8:12 | UnsatisfiedConstraint_Kd 8:33")]
    [InlineData("enum E<T>\n    T is C\n    A(T)\n    B\nfunc g()\n    let e: E<S> = .B", "UnsatisfiedConstraint_Kd 12:12")]
    [InlineData("func make<T>() -> T => $abort(\"no\")\nfunc g()\n    let o = make<Box<S>>()", "NoApplicableOverload_Kd 9:13 | UnsatisfiedConstraint_Kd 9:18")]
    [InlineData("func wrap<T>(x: T) -> Box<T>\n    T is C\n    return $abort(\"no\")\nfunc g(s: S)\n    let b = wrap(s@move)", "NoApplicableOverload_Kd 11:13")]
    [InlineData("func g(s: S)\n    let d = [s@move: 1]", "UnsatisfiedConstraint_Kd 8:13")]
    [InlineData("enum E<T>\n    T is C\n    A(T)\n    B\nfunc g(s: S)\n    let e = E.A(s@move)", "UnsatisfiedConstraint_Kd 12:13")]
    [InlineData("func g() -> Box<S> => 1", "TypeMismatch_Kd 7:23 | UnsatisfiedConstraint_Kd 7:13")]
    [InlineData("enum E<T>\n    T is C\n    A(T)\n    B\nfunc g()\n    let e: E<K> = .B", "")]
    public void AFormedTypeIsJudgedAtItsFormationSiteOnly(string declaration, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("contract C\nstruct Box<T>\n    T is C\nstruct S\nstruct K\n    Self is C\n" + declaration + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2))).Order(StringComparer.Ordinal)));

    // SPEC 23.1.2, 15.3.1 (R7-V1c, F's V1c ruling 3): the walk judges a written occurrence once, at the outermost layer of it whose Type is
    // formed. A wrapper whose `during` binds no slot (Box has none) forms no Type, so the occurrence is judged at the Type below it and
    // both independent failures are reported, the Origin's and `S is C`'s (ee393bf26 judged nothing there); with a slot the wrapper's
    // Type, its Origin arguments included, is judged and recorded at the Type node.
    [Theory]
    [InlineData("struct Box<T>\n    T is C", "InvalidOriginBinding_Kd 5:28 Box<S> during r | UnsatisfiedConstraint_Kd 5:28 Box<S>")]
    [InlineData("struct Box<T> {h}\n    T is C\n    public let w: ref/i32 during h", "UnsatisfiedConstraint_Kd 6:28 Box<S>")]
    public void AnOccurrenceIsJudgedAtItsOutermostFormedLayer(string box, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("contract C\n" + box + "\nstruct S\nfunc g(r: ref/i32, x: ref/(Box<S> during r)) -> i32 => 0\npublic func main() => ()\n").Order(StringComparer.Ordinal)));

    // SPEC 8.3.1, 23.1.2 (R7-V1c, F's V1c ruling 4): a layer whose formed Type is its operand's is that occurrence, by the Type it forms,
    // not by its syntax: an explicit `owner/` (a Type's own Semantics) over `Box<S>` is one occurrence, recorded at the Type it holds
    // (c75ca8729 and dev: `owner/Box<S>` and `Box<S>` both); `ref/` forms another Type, so `Box<S>` below it is its own occurrence.
    [Theory]
    [InlineData("func g(x: owner/Box<S>) => ()", "UnsatisfiedConstraint_Kd 7:17 Box<S>")]
    [InlineData("func g(x: owner/Box<K>) => ()", "")]
    [InlineData("func g(x: ref/Box<S>) => ()", "UnsatisfiedConstraint_Kd 7:15 Box<S>")]
    public void ALayerFormingItsOperandsTypeIsThatOccurrence(string declaration, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("contract C\nstruct Box<T>\n    T is C\nstruct S\nstruct K\n    Self is C\n" + declaration + "\npublic func main() => ()\n").Order(StringComparer.Ordinal)));

    // PLAN G464 (SPEC 23.1.2, 8.3, 15.3.4; the Front's C-535 t1, t1f, t2, t3): the layers over a failed written occurrence rest on it
    // (RestLayersOnType), and an outer occurrence's own failure, a borrow layer's relation and a nested result's relation stay
    // independent records (t1, t1f: `Box<string> is i32` and `() -> Box<string> is i32` are Refuted at the outer Box too; t2: the
    // Field's relation is H's published formation, recorded at its use beside them, t2-use); only a Field's record restating its
    // written occurrence goes (t3, DECISIONS Q13, rule W).
    [Theory]
    [InlineData("func f(b: Box<Box<string>>) -> i32 => 0\n", "2*UnsatisfiedConstraint_Kd")] // t1
    [InlineData("func f(b: Box<() -> Box<string>>) -> i32 => 0\n", "2*UnsatisfiedConstraint_Kd")] // t1f
    [InlineData("struct H {q}\n    public let g: ref/(Box<string>, ref/i32 during q) during static\n", "2*UnsatisfiedConstraint_Kd")] // t2: the Field's `q outlives static` is H's published formation, proven at each use (O-757 (A), ruling 9.1; SPEC 15.6.1 Published conditions), so the declaration's record goes (owner O-877 (4))
    [InlineData("struct H {q}\n    public let g: ref/(Box<string>, ref/i32 during q) during static\nfunc use(p: ref/i32) -> i32\n    let u: Option<H during p> = .None\n    return 0\n", "1*UnprovenOriginRelation_Kd 2*UnsatisfiedConstraint_Kd")] // t2-use: the use owes `p outlives static`, its own record beside the Field's two
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n\n    public init(x: ref/i32 during a) => self.x = x\nstruct H {q}\n    public let g: () -> (Box<string>, Option<T during q>)\n", "1*UnprovenOriginRelation_Kd 1*UnsatisfiedConstraint_Kd")] // t3
    public void ALayerOverAFailedOccurrenceKeepsTheIndependentRecords(string declaration, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("struct Box<T>\n    T is i32\n" + declaration));

    // SPEC 7.5: a member function may constrain its declaring Type's parameters (a conditional member).
    [Fact]
    public void AMemberFunctionCanConstrainItsDeclaringTypeParameter()
    {
        var c = Parse("struct Box<T>\n    func f<U>(x: U)\n        T is Equatable\n        ()");
        Assert.True(c.Bind().IsComplete, string.Join(", ", c.Binding.Issues));
    }

    [Fact]
    public void CompletedConcreteConformanceAbsenceCanBeRefuted()
    {
        // SPEC 8.3: absence is Refuted only after the closed conformance judgment completes; the
        // negative requirement lives at a use, since a Type declaration cannot negate a Self clause (SPEC 8.2).
        var c = Parse("contract C\nstruct S\n    Self is C\nstruct N\nfunc absent<T>(x: T)\n    T is not C\n    ()\nfunc use() => absent(N.init())");
        Assert.True(c.Bind().IsComplete);
        var s = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        Assert.Equal(ConstraintProof.Proven, c.Binding.Prove(s.ConstraintNodes[0].ConstraintOf()!, s));
    }

    // SPEC 8.3, 8.7.1: a primitive's conformances are fixed, so its absence from any other Contract is Refuted; a negative
    // requirement holds, and a call whose only candidate needs the conformance has no applicable overload, or, when only a Literal's
    // default binds the subject, the Constraint's record (SPEC 10.2.1). SPEC 3.1.3: Never
    // conforms to no Contract other than its intrinsic capabilities.
    [Theory]
    [InlineData("contract C\nfunc absent<T>(x: T)\n    T is not C\n    ()\nfunc use() => absent(1)", true, null)]
    [InlineData("contract C\nfunc present<T>(x: T)\n    T is C\n    ()\nfunc use() => present(1)", false, DiagnosticCode.UnsatisfiedConstraint_Kd)] // SPEC 10.2.1: refuted after the default (G680).
    [InlineData("func present<T>(x: T)\n    T is Iterable\n    ()\nfunc use() => present(\"text\")", false, DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func absent<T>(x: T)\n    T is not LendingIterator\n    ()\nfunc use() => absent(true)", true, null)]
    [InlineData("contract C\nfunc absent<T>(x: T)\n    T is not C\n    ()\nfunc use(n: Never) => absent<Never>(n)", true, null)]
    [InlineData("contract C\nfunc present<T>(x: T)\n    T is C\n    ()\nfunc use(n: Never) => present<Never>(n)", false, DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func present<T>(a: T, b: T)\n    T is Equatable\n    ()\nfunc use(n: Never) => present<Never>(n, n)", false, DiagnosticCode.NoApplicableOverload_Kd)]
    public void APrimitiveConformsOnlyToItsFixedContracts(string source, bool complete, DiagnosticCode? code)
    {
        var c = Parse(source);
        Assert.Equal(complete, c.Bind().IsComplete);
        if (code is { } expected)
        {
            Assert.Contains(c.Binding.Issues, x => x.Code == expected);
        }
    }

    [Fact]
    public void ANegatedSelfClauseOtherThanTheOptOutIsRejected()
    {
        var c = Parse("contract C\nstruct N\n    Self is not C");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidSelfClause_Kd);
    }

    [Fact]
    public void SameSpelledContractDoesNotAcquireIntrinsicCopyRules()
    {
        var c = Parse("contract Copy\nfunc f<T>(x: T)\n    T is Copy\n    ()\nf(1)");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node is InvocationKoto);
    }

    [Fact]
    public void ConstraintFactsAreRebuiltAfterSourceAppend()
    {
        var c = Parse("func f<T>(x: T)\n    T is Missing\n    ()");
        c.Bind();
        var clause = (IsKoto)Function(c, "f").TypeConstraints[0];
        Assert.Equal(ConstraintKind.Error, clause.ConstraintOf()!.Kind);
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "struct Missing");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(ConstraintKind.TypeIdentity, clause.ConstraintOf()!.Kind);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmConstraintPassesReusePropositionsAndFactStorage()
    {
        var c = Parse("func f<T>(x: T) -> T\n    T is i32 or string\n    return x@move\n" + string.Join('\n', Enumerable.Range(0, 128).Select(x => $"let x{x} = f({x})")));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        var proposition = ((IsKoto)Function(c, "f").TypeConstraints[0]).ConstraintOf();
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.Same(proposition, ((IsKoto)Function(c, "f").TypeConstraints[0]).ConstraintOf());
    }

    // SPEC 11.6 (DECISIONS BU-267; G1220-1 C9, C10): an inferred Property whose initializer's typing needs a fact (Copy, Owned, layout)
    // about a Type that contains it is CyclicBinding_Kd at its declaration: the request demands the headers of the stored Properties its
    // Type contains, through a field, a Case payload, a Tuple component, a fixed-array element, an unused Type argument, a base, a
    // conditional opt-in's premise under its own kind (c5, a5, k1, q2: SPEC 8.8.2) or Option, and through another inferred Property (p1,
    // p1r). e1-e3 were DECISIONS BU-136's `Entry` and `entry-i-two`, labelled valid (SPEC 11.6's own example: a corrected label, Q13). A
    // Type that does not contain it (n1, f1, f2, f7), a Type argument no premise names (v4, q1), a fact the leaf rule decides (f3, f4, n2,
    // c4's unconditional opt-in), an annotation (e1a, r1), a callee's own declaration check (f6) and a body's request (n3) demand nothing;
    // r2's annotated re-entry keeps its records. A Copy opt-in's proof and a Property reading the failed one record their own Unproven
    // (c1, c5, q2, x6: PLAN G1181's remainder, readers of the Type only), and so do readers beyond the opt-in's own struct, Holder's opt-in
    // through its Field (r3x-holder) and a call outside it (r3x-outer0), by NominalCopy's temporary arm (DECISIONS R7-M233's G2204 line).
    // O-639 (e) A4-2's accessor rule (a standard accessor's signature is its Property's Type, read, never copied; DECISIONS R7-M275)
    // removes p1r's fact-less UnprovenConstraint_Kd (G1181 narrowed; Q13).
    [Theory]
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Entry\n    var tag = Tags.tagOf<Entry>()\n", "CyclicBinding_Kd 6:5")] // e1
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Entry\n    var tag: i32 = Tags.tagOf<Entry>()\n", "")] // e1a
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func tagOf<T>(extra: i32 = 0) -> i64\n        return 0\nstruct Entry\n    var tag = Tags.tagOf<Entry>()\n", "CyclicBinding_Kd 8:5")] // e2
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Entry<T>\n    var tag = Tags.tagOf<Entry<T>>()\n    public let v: T\n", "CyclicBinding_Kd 6:5; UnprovenConstraint_Kd 6:15")] // e3
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Entry>()\n", "UnprovenConstraint_Kd 6:5; CyclicBinding_Kd 7:5; UnprovenConstraint_Kd 7:15")] // c1
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Tag<U>\n    Self is Copy\n    var n: i32 = 0\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Tag<Entry>>()\n", "")] // c4
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Tag<U>\n    Self is Copy when U is Copy\n    var n: i32 = 0\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Tag<Entry>>()\n", "UnprovenConstraint_Kd 15:5; CyclicBinding_Kd 16:5; UnprovenConstraint_Kd 16:15")] // c5
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Pair<A, B>\n    Self is Copy when A is Copy\n    var a: A\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Pair<i32, Entry>>()\n", "")] // v4
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Pair<A, B>\n    Self is Copy when A is Copy\n    var a: A\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Pair<Pair<i32, Entry>, i32>>()\n", "")] // q1
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Pair<A, B>\n    Self is Copy when A is Copy\n    var a: A\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Pair<Pair<Entry, i32>, i32>>()\n", "UnprovenConstraint_Kd 9:5; CyclicBinding_Kd 10:5; UnprovenConstraint_Kd 10:15")] // q2
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Tag<U>\n    Self is Copy when U is Owned\n    var n: i32 = 0\nstruct Entry\n    var tag = Tags.dupOf<Tag<Entry>>()\n", "CyclicBinding_Kd 9:5")] // a5
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Tag<U>\n    Self is Copy when U is Owned\n    var n: i32 = 0\nstruct Outer\n    var e: Entry\nstruct Entry\n    var tag = Tags.dupOf<Tag<Outer>>()\n", "CyclicBinding_Kd 11:5")] // k1
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Outer\n    var e: Entry\nstruct Entry\n    var tag = Tags.tagOf<Outer>()\n", "CyclicBinding_Kd 8:5")] // t1
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Box<U>\n    var u: U\nstruct Entry\n    var tag = Tags.tagOf<Box<Entry>>()\n", "CyclicBinding_Kd 8:5")] // t2
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Entry\n    var tag = G2.k\ngroup G2\n    public let k = Tags.tagOf<Entry>()\n", "CyclicBinding_Kd 6:5")] // p1
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\ngroup G2\n    public let k = Tags.tagOf<Entry>()\nstruct Entry\n    var tag = G2.k\n", "CyclicBinding_Kd 12:12")] // p1r
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nenum Wrap\n    One(Entry)\n    None\nstruct Entry\n    var tag = Tags.tagOf<Wrap>()\n", "CyclicBinding_Kd 15:5")] // x1
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Entry\n    var tag = Tags.tagOf<(Entry, i32)>()\n", "CyclicBinding_Kd 12:5")] // x2
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Entry\n    var tag = Tags.tagOf<[2 of Entry]>()\n", "CyclicBinding_Kd 12:5")] // x3
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Tag<U>\n    var n: i32 = 0\nstruct Entry\n    var tag = Tags.tagOf<Tag<Entry>>()\n", "CyclicBinding_Kd 14:5")] // x4
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nopen struct Base\n    var tag = Tags.tagOf<Derived>()\nstruct Derived : Base\n    var z: i32 = 0\n", "CyclicBinding_Kd 12:5")] // x5
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<(Entry, i32)>()\n", "UnprovenConstraint_Kd 12:5; CyclicBinding_Kd 13:5; UnprovenConstraint_Kd 13:15")] // x6
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Entry\n    var tag = Tags.tagOf<Entry?>()\n", "CyclicBinding_Kd 12:5")] // x7
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Other\n    var x: i32\nstruct Entry\n    var tag = Tags.tagOf<Other>()\n", "")] // n1
    [InlineData("group Tags\n    public func sealedOf<T>() -> i32\n        T is Sealed\n        return 0\nstruct Entry\n    var tag = Tags.sealedOf<Entry>()\n", "")] // n2
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\nstruct Entry\n    var tag = 0\n    public func make() -> i32\n        return Tags.tagOf<Entry>()\n", "")] // n3
    [InlineData("struct Holder<T>\n    T is Owned\n    var items: Array<T>\nstruct Entry\n    var h: Holder<Entry>\n", "")] // r1
    [InlineData("group G\n    public let n: [G.n of u8] = [0]\n", "CyclicBinding_Kd 2:12; InvalidTypeFormation_Kd 2:20")] // r2
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Other\n    var x = 0\nstruct Entry\n    var tag = Tags.tagOf<Other>()\n", "")] // f1
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct A\n    var a = Tags.tagOf<B>()\nstruct B\n    var b = Tags.tagOf<C>()\nstruct C\n    var c = 0\n", "")] // f2
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Entry\n    var tag = Tags.dupOf<raw/Entry>()\n", "")] // f3
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Entry\n    var tag = Tags.payOf<Entry>()\n", "")] // f4
    [InlineData("struct Holder<T>\n    T is Owned\n    var items: Array<T>\ngroup G2\n    public func f(h: Holder<Entry>? = .None) -> i32 => 0\nstruct Entry\n    var tag = G2.f()\n", "")] // f6
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Entry>()\nstruct Holder\n    Self is Copy\n    var e: Entry\n    var n: i32 = Tags.dupOf<Holder>()\n", "UnprovenConstraint_Kd 6:5; CyclicBinding_Kd 7:5; UnprovenConstraint_Kd 7:15; UnprovenConstraint_Kd 9:5")] // r3x-holder
    [InlineData("group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\nstruct Entry\n    Self is Copy\n    var tag = Tags.dupOf<Entry>()\nstruct Outer\n    Self is Copy\n    var e: Entry\nfunc f() -> i32 => Tags.dupOf<Entry>()\n", "UnprovenConstraint_Kd 6:5; CyclicBinding_Kd 7:5; UnprovenConstraint_Kd 7:15; UnprovenConstraint_Kd 9:5; UnprovenConstraint_Kd 11:20")] // r3x-outer0
    [InlineData("group Tags\n    public func tagOf<T>() -> i32\n        T is Owned\n        return 0\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n    public func payOf<T>() -> i32\n        T is ObjectPayload\n        return 0\nstruct Holder<T>\n    T is Owned\n    var items: Array<T>\nstruct Entry2\n    var h: Holder<Entry2>\nstruct Entry\n    var tag = Tags.tagOf<Entry2>()\n", "")] // f7
    public void AFactAboutATypeContainingAnInferredPropertyIsACycle(string source, string records)
    {
        var located = DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n");
        Assert.Equal(records, string.Join("; ", located.Select(static x => string.Join(' ', x.Split(' ', 3)[..2]))));
    }

    // SPEC 3.5.2 "only by opt-in", 10.1 (G1220-1 O2): Copy of a struct without a Copy declaration is Refuted from the declaration alone,
    // also while an inferred Property's header types its initializer, so the refuted candidate is inapplicable: c3 selects the fallback
    // (tag: i64; it was rejected, an acceptance mover), and c2's one candidate leaves the call's own record alone (no cycle: no Field read).
    [Theory]
    [InlineData("    public func dupOf<T>(extra: i32 = 0) -> i64\n        return 0\n", "")] // c3
    [InlineData("", "NoApplicableOverload_Kd 6:15 Tags.dupOf<Entry>()")] // c2
    public void ACopyRequestWithoutTheOptInIsRefutedByTheDeclaration(string fallback, string records)
    {
        var source = "group Tags\n    public func dupOf<T>() -> i32\n        T is Copy\n        return 0\n" + fallback + "struct Entry\n    var tag = Tags.dupOf<Entry>()\npublic func main() => ()\n";
        Assert.Equal(records, string.Join("; ", DiagnosticCorpus.LocatedRecords(source).Select(static x => x.Split(", ")[0])));
    }

    // SPEC 23.1.2, 14.6.2, 10.1 (DECISIONS: G572 U2a): a loop over a conditional IntoIterable whose condition no premise proves selects its
    // entry call under the rule, and that call's obligation fails after selection. The loop rests on its entry call, so the one fact is one
    // record at the loop (it was the loop's own record beside the call's).
    [Fact]
    public void ALoopRestsOnItsEntryCallsObligation()
    {
        var source = "struct Counter\n    Self is Iterator\n    associate Iterator.Item is i32\n    var n: i32 = 0\n    public func next(self: uniq/Self) -> Option<i32>\n        require self.n < 3 else => return .None\n        self.n += 1\n        return .Some(self.n)\nstruct Bag<T>\n    let value: T\n    Self is IntoIterable when T is Owned\n        associate IntoIterable.IteratorType is Counter\n        public func intoIterator(self: Self) -> Counter => Counter.init()\nfunc f<U>(b: Bag<U>) -> i32\n    var n: i32 = 0\n    for x in b@move => n += x\n    return n\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source, "Library").Diagnostics);
        Assert.Equal("UnprovenConstraint_Kd", error.Code);
    }

    // SPEC 8.5, 8.6.1, F.5 (G621): a requirement waits for the conformances by what its Types contain, except a conformance declaration,
    // which binds before they register. So a premise's Contract argument that names a declared Type's projection is resolved (k1-t7),
    // under every operator, and a qualified projection resolves in a conformance declaration too (q9: the qualifier's Contract is
    // searched). An unqualified projection over a declared Type in a conformance declaration takes its candidates from the conformance
    // table, which fills only at registration: an analysis limit, one located Unsupported_Kd (k9, u1), never a missing member. Each
    // invalid twin keeps dev's records (k2-u1n).
    [Theory]
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T is Sink<(Cursor during y).Item>\n    return 0\n", "")] // k1
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T.(Source).Item is Sink<(Cursor during y).Item>\n    return 0\n", "")] // k3
    [InlineData("struct Holder<T, V> {h}\n    origin s.at == h\n    T is Sink<(Cursor{s}).Item>\n    public let w: ref/i32 during s.at\n", "")] // k5
    [InlineData("struct Holder<T> {h}\n    T is Sink<(Cursor during h).Item>\n    public let w: ref/i32 during h\n", "")] // p2
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T.(Source).Item is not Zbox<(Cursor during y).Item>\n    return 0\n", "")] // t1
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T.(Source).Item is Zbox<(Cursor during y).Item> or Marker\n    return 0\n", "")] // t2
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T is Sink<(Cursor during y).Item> or Zbox<i32>\n    return 0\n", "")] // t3
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T is Source and Sink<(Cursor during y).Item>\n    return 0\n", "")] // t7
    [InlineData("struct Window {w}\n    Self is Sink<(Cursor during w).(Source).Item>\n    public let p: ref/i32 during w\n", "")] // q9
    [InlineData("struct Window {w}\n    Self is Sink<(Cursor during w).Item>\n    public let p: ref/i32 during w\n", "Unsupported_Kd@(Cursor during w).Item")] // k9
    [InlineData("struct W\n    Self is Sink<Src.Item>\n", "Unsupported_Kd@Src.Item")] // u1
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T is Sink<(Cursor during y).Nope>\n    return 0\n", "InvalidConstraint_Kd UnresolvedBinding_Kd@(Cursor during y).Nope")] // k2
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T.(Source).Item is Sink<(Cursor during y).Nope>\n    return 0\n", "InvalidConstraint_Kd UnresolvedBinding_Kd@(Cursor during y).Nope")] // k4 // R7-C3 C3-1b (F's C2 rulings 284 (3), 287; DECISIONS Q13, dependent): the subject's record resting on the unresolved name goes
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T is Sink<Nosuch>\n    return 0\n", "InvalidConstraint_Kd UnresolvedBinding_Kd@Nosuch")] // t6
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T.(Source).Item is not Zbox<(Cursor during y).Nope>\n    return 0\n", "InvalidConstraint_Kd InvalidConstraint_Kd@Zbox<(Cursor during y).Nope> UnresolvedBinding_Kd@(Cursor during y).Nope")] // n1 // R7-C3 C3-1b (F's C2 rulings 284 (3), 287; DECISIONS Q13, dependent): the subject's record resting on the unresolved name goes
    [InlineData("func peek<T>(value: ref/T, y: ref/i32) -> i32\n    T is Source\n    T.(Source).Item is Zbox<(Cursor during y).Nope> or Marker\n    return 0\n", "InvalidConstraint_Kd InvalidConstraint_Kd@Zbox<(Cursor during y).Nope> UnresolvedBinding_Kd@(Cursor during y).Nope")] // n2 // R7-C3 C3-1b (F's C2 rulings 284 (3), 287; DECISIONS Q13, dependent): the subject's record resting on the unresolved name goes
    [InlineData("struct Window {w}\n    Self is Sink<(Cursor during w).Nope>\n    public let p: ref/i32 during w\n", "UnresolvedBinding_Kd@(Cursor during w).Nope")] // k9n
    [InlineData("struct W\n    Self is Sink<Src.Nope>\n", "UnresolvedBinding_Kd@Src.Nope")] // u1n
    public void AProjectionInARequirementWaitsUnlessItsClauseDeclaresConformance(string declaration, string expected)
    {
        const string Prelude = "contract Source\n    associate Item\ncontract Marker\ncontract Sink<E>\nstruct Cursor {at}\n    Self is Source\n    associate Item is ref/i32 during at\nstruct Zbox<T>\nstruct Src\n    Self is Source\n    associate Item is i32\n";
        var records = ContextualCaptureTest.PublishedRecords(Prelude + declaration + "public func main() => ()\n");
        Assert.Equal(expected, string.Join(' ', records.Select(static x => x.Text is { } text && !text.Contains('\n') ? x.Code + "@" + text : x.Code)));
    }

    // SPEC 7.5, 8.4.2, 23.1.2 (G507): a body's leading Constraint Clause is a Constraint whatever its subject names, and one invalid subject
    // is one record: never one on a later premise, on the clause over a failed subject or on a valid requirement. Each valid twin has none.
    [Theory]
    [InlineData("func f<T, U>(value: ref/U)\n    Box<U>.(C).X is Copy\n    T is D\n    ()\n", "InvalidConstraint_Kd@Box<U>.(C).X is Copy")]
    [InlineData("func f<T, U>(value: ref/U)\n    U.(C).X is Copy\n    U is C\n    T is D\n    ()\n", "")]
    [InlineData("func f<T, U>(value: ref/U)\n    S.(C).X is Copy\n    T is D\n    ()\n", "InvalidConstraint_Kd@S.(C).X is Copy")]
    [InlineData("struct W<E>\n    public var item: i32\n    public func m(self)\n        Box<E>.(C).X is Copy\n        E is D\n        ()\n", "InvalidConstraint_Kd@Box<E>.(C).X is Copy")]
    [InlineData("struct W<E>\n    public var item: i32\n    public func m(self)\n        E is D\n        ()\n", "")]
    [InlineData("func f<U>(value: U)\n    value is D\n    U is Copy\n    ()\n", "UnresolvedBinding_Kd@value")]
    [InlineData("func f<U>(value: U)\n    U is D\n    U is Copy\n    ()\n", "")]
    [InlineData("func f<U>(value: U)\n    value is Nope\n    ()\n", "UnresolvedBinding_Kd@value UnresolvedBinding_Kd@Nope")]
    [InlineData("contract K\n    func g<U>()\n        Q is D\n", "UnresolvedBinding_Kd@Q")]
    [InlineData("contract K\n    func g<U>(v: U)\n        Box<U>.(C).X is Copy\n", "InvalidConstraint_Kd@Box<U>.(C).X is Copy")]
    [InlineData("contract K\n    func g<U>(v: U)\n        U.(C).X is Copy\n        U is C\n", "")]
    [InlineData("func f<U>()\n    U.Nope is D\n    ()\n", "UnresolvedBinding_Kd@U.Nope")]
    [InlineData("func f<U>(value: U)\n    U is C\n    U.(C).Nope is Copy\n    ()\n", "UnresolvedBinding_Kd@U.(C).Nope")]
    [InlineData("func f<U>(value: U)\n    U is C\n    U.(C).X is Copy\n    ()\n", "")]
    [InlineData("func f<U>(value: U)\n    Box<Nope>.(C).X is Copy\n    U is D\n    ()\n", "UnresolvedBinding_Kd@Nope")]
    [InlineData("struct W<U>\n    Box<Nope>.(C).X is Copy\n    U is D\n    public var item: i32\n", "UnresolvedBinding_Kd@Nope")]
    [InlineData("struct W<U>\n    Box<U>.(C).X is Copy\n    U is D\n    public var item: i32\n", "")]
    [InlineData("func f<U>(value: U)\n    S.(C).X is U.(C).X\n    ()\n", "InvalidConstraint_Kd@S.(C).X is U.(C).X UnprovenConstraint_Kd@U.(C).X")] // R7-C3 C3-1b (F's C2 rulings 284 (3), 287; DECISIONS Q13, code): `U.(C).X`'s input `U is C` is unproven, its own record (ruling 255)
    [InlineData("func f<U>(value: U)\n    S.(C).X is Box<U>.(C).X\n    ()\n", "InvalidConstraint_Kd@S.(C).X is Box<U>.(C).X InvalidConstraint_Kd@Box<U>.(C).X")]
    [InlineData("func f<U>(value: U)\n    (U, i32).(C).X is Copy\n    U is D\n    ()\n", "ExpectedSyntax_Kd@i32")] // G507: the expression parser's record (Q13)
    [InlineData("func f<U>(value: U)\n    ().(C).X is Copy\n    U is D\n    ()\n", "UnresolvedBinding_Kd@()")] // G507: Binding forms no Unit-head Type (Q13)
    public void OneInvalidSubjectIsOneRecord(string declaration, string expected)
    {
        const string Prelude = "contract D: Copy\ncontract C\n    associate X\nstruct Box<A>\n    Self is C when A is Copy\n    associate X is i32\nstruct S\n    Self is C\n    associate X is i32\n";
        var records = ContextualCaptureTest.PublishedRecords(Prelude + declaration + "public func main() => ()\n");
        Assert.Equal(expected, string.Join(' ', records.Select(static x => x.Text is { } text && !text.Contains('\n') ? x.Code + "@" + text : x.Code)));
    }

    // G621: the limit's early reads belong to one pass (Binding.ResetPass clears them, as it clears the other early reads), so every Bind
    // of k9, a Provisional one between, reports what a fresh Compilation reports.
    [Fact]
    public void EveryBindOfTheProjectionLimitReportsWhatAFreshBindReports()
    {
        const string Source = "contract Source\n    associate Item\ncontract Sink<E>\nstruct Cursor {at}\n    Self is Source\n    associate Item is ref/i32 during at\nstruct Window {w}\n    Self is Sink<(Cursor during w).Item>\n    public let p: ref/i32 during w\npublic func main() => ()\n";
        var fresh = Records(MinimalEmissionTest.Analyze(Source));
        Assert.Contains("Unsupported_Kd", fresh);
        var c = MinimalEmissionTest.Analyze(Source);
        for (var i = 0; i < 4; i++)
        {
            if (i == 2)
            {
                c.Binding.Bind(BindingMode.Provisional);
            }

            Assert.False(c.Bind().IsComplete);
            Assert.Equal(fresh, Records(c));
        }

        static string Records(Compilation c) => string.Join(" | ", c.Binding.Issues.Select(static x => $"{x.Code}@{x.Node.Akind}").Order());
    }

    // SPEC 15.6.5, 15.3.4, 8.2.3, 10.1 step 5 (PLAN G2582): a Constraint judgment opened at a node in the body its scope judges reads what
    // it judges there, as the call reads its evidence: a callee's clause naming a `let` local of the caller's body (w2), the owner, own
    // slot, result and occurrence Types it forms, each `let` region read as its value. So each V route's identity names one Origin on
    // both sides (accepted; UnprovenConstraint_Kd at the call before), whatever carries V: an Option, a bare slot, a Tuple, a nested
    // Option, a struct slot, a join, a generic body's nested callee, a nested callee over a parameter's value, a Contract argument, an
    // array literal beside a single part, a written occurrence, an expected owner or result, and a negation that now refutes and
    // selects the other candidate. Each I twin equates a finite Borrow Origin with a fixed one, which no reading equates: its record
    // stays at the call (not-only-i: the refuted negation leaves no candidate, Q13). The controls were accepted before and stay so: an
    // array literal's and an explicit Type argument's unread evidence (design §5 (e)), a join over a parameter's value, and a nested
    // function's own check (acc2-sigb-v, a control: its signature projection, which needs its premise `origin w2 outlives q`, is judged at
    // the function, a declaration node, which reads nothing). From ow-item-uniq-v on (accepted before, SPEC 8.6.3): a contract part (a
    // Function Type, a Closure, a body function's Item) keeps its own Origins, so the Type that holds it beside a part naming the same
    // `let` local h is never read before its clauses are substituted (an inferred owner, a written Type, a call's result, a declaring
    // Type), and a clause over such a Type reads none of it (its evidence rests on the instance's own clause or condition, in-occ and
    // cm-occ); each I twin names r, unrelated to h's value q. cj-occ is a conjunction (V refused before): each atom is decided alone, the
    // one over the contract part left as written and the other read.
    [Theory]
    [InlineData(W2 + "let w = pick(Option<ref/i32 during w2>.None)\nfunc pick<V>(v: Option<V>) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // top-opt-v
    [InlineData(W2 + "let w = pick(Option<ref/i32 during w2>.None)\nfunc pick<V>(v: Option<V>) -> i32\n    V is (ref/i32 during static)\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 3:9")] // top-opt-i
    [InlineData(W2 + "let w = pick(w2)\nfunc pick<V>(v: V) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // top-bare-v
    [InlineData(W2 + "let w = pick(w2)\nfunc pick<V>(v: V) -> i32\n    V is (ref/i32 during static)\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 3:9")] // top-bare-i
    [InlineData(W2 + "let w = pick((w2, 1))\nfunc pick<V>(t: (V, i32)) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // top-tup-v
    [InlineData(W2 + "let w = pick((w2, 1))\nfunc pick<V>(t: (V, i32)) -> i32\n    V is (ref/i32 during static)\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 3:9")] // top-tup-i
    [InlineData(W2 + "let w = pick(Option<Option<ref/i32 during w2>>.None)\nfunc pick<V>(v: Option<Option<V>>) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // top-nest-v
    [InlineData(W2 + "let w = pick(Option<Option<ref/i32 during w2>>.None)\nfunc pick<V>(v: Option<Option<V>>) -> i32\n    V is (ref/i32 during static)\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 3:9")] // top-nest-i
    [InlineData("struct Box<E>\n    public let e: E\n    public init(e: E) => self.e = e@move\nlet one: i32 = 1\nlet w2 = one@ref\nlet w = pick(Box<ref/i32 during w2>.init(w2))\nfunc pick<V>(b: Box<V>) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // top-box-v
    [InlineData("struct Box<E>\n    public let e: E\n    public init(e: E) => self.e = e@move\nlet one: i32 = 1\nlet w2 = one@ref\nlet w = pick(Box<ref/i32 during w2>.init(w2))\nfunc pick<V>(b: Box<V>) -> i32\n    V is (ref/i32 during static)\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 6:9")] // top-box-i
    [InlineData("let one: i32 = 1\nlet c: bool = true\nlet w2 = one@ref\nlet w = pick(if c => w2 else => w2)\nfunc pick<V>(v: V) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // top-join-v
    [InlineData("let one: i32 = 1\nlet c: bool = true\nlet w2 = one@ref\nlet w = pick(if c => w2 else => w2)\nfunc pick<V>(v: V) -> i32\n    V is (ref/i32 during static)\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 4:9")] // top-join-i
    [InlineData("func g<T>(t: T) -> i32\n    T is i32\n    let one: i32 = 1\n    let w2 = one@ref\n    func pick<V>(v: Option<V>) -> i32\n        V is (ref/i32 during w2)\n        return 0\n    return pick(Option<ref/i32 during w2>.None)\nlet k: i32 = 1\nConsole.writeLine(\"\\(g(k))\")\n", "")] // gen-opt-v
    [InlineData("func g<T>(t: T) -> i32\n    T is i32\n    let one: i32 = 1\n    let w2 = one@ref\n    func pick<V>(v: Option<V>) -> i32\n        V is (ref/i32 during static)\n        return 0\n    return pick(Option<ref/i32 during w2>.None)\nlet k: i32 = 1\nConsole.writeLine(\"\\(g(k))\")\n", "UnprovenConstraint_Kd 8:12")] // gen-opt-i
    [InlineData("func g(p: ref/i32) -> i32\n    let w2 = p\n    func pick<V>(v: Option<V>) -> i32\n        V is (ref/i32 during w2)\n        return 0\n    return pick(Option<ref/i32 during p>.None)\nlet one: i32 = 1\nConsole.writeLine(\"\\(g(one@ref))\")\n", "")] // fn-opt-v
    [InlineData("func g(p: ref/i32) -> i32\n    let q: i32 = 2\n    let w2 = q@ref\n    func pick<V>(v: Option<V>) -> i32\n        V is (ref/i32 during p)\n        return 0\n    return pick(Option<ref/i32 during w2>.None)\nlet one: i32 = 1\nConsole.writeLine(\"\\(g(one@ref))\")\n", "UnprovenConstraint_Kd 7:12")] // fn-opt-i
    [InlineData("contract Holds<A>\nstruct Box<E>\n    Self is Holds<E>\n    public let e: E\n    public init(e: E) => self.e = e@move\nlet one: i32 = 1\nlet w2 = one@ref\nlet w = pick(Box<ref/i32 during w2>.init(w2))\nfunc pick<V>(v: V) -> i32\n    V is Holds<ref/i32 during w2>\n    return 0\n" + PrintW, "")] // ctr-box-v
    [InlineData("contract Holds<A>\nstruct Box<E>\n    Self is Holds<E>\n    public let e: E\n    public init(e: E) => self.e = e@move\nlet one: i32 = 1\nlet w2 = one@ref\nlet w = pick(Box<ref/i32 during w2>.init(w2))\nfunc pick<V>(v: V) -> i32\n    V is Holds<ref/i32 during static>\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 8:9")] // ctr-box-i
    [InlineData(W2 + "let w = pick([w2, w2], w2)\nfunc pick<T, U>(a: Array<T>, b: U) -> i32\n    T is U\n    return 0\n" + PrintW, "")] // mix-arr-v
    [InlineData(W2 + "let w = pick([w2, w2], w2)\nfunc pick<T, U>(a: Array<T>, b: U) -> i32\n    T is U\n    T is (ref/i32 during static)\n    return 0\n" + PrintW, "UnprovenConstraint_Kd 3:9")] // mix-arr-i
    [InlineData("struct S<T> {h}\n    T is (ref/i32 during h)\n    public let t: T\n    public let r: ref/i32 during h\nfunc g(p: ref/i32) -> i32\n    let w2 = p\n    let s: Option<S<ref/i32 during w2> during w2> = .None\n    return 0\nlet one: i32 = 1\nConsole.writeLine(\"\\(g(one@ref))\")\n", "")] // occ-let-v
    [InlineData("struct S<T> {h}\n    T is (ref/i32 during h)\n    public let t: T\n    public let r: ref/i32 during h\nfunc g(p: ref/i32) -> i32\n    let q: i32 = 2\n    let w2 = q@ref\n    let s: Option<S<ref/i32 during w2> during p> = .None\n    return 0\nlet one: i32 = 1\nConsole.writeLine(\"\\(g(one@ref))\")\n", "UnprovenConstraint_Kd 8:19")] // occ-let-i
    [InlineData("struct P<A, B>\n    A is B\n    public let a: A\n    public let b: Option<B>\n    public init(a: A)\n        self.a = a@move\n        self.b = .None\nlet one: i32 = 1\nlet w2 = one@ref\nlet p: P<ref/i32 during w2, ref/i32 during w2> = P.init(w2)\nConsole.writeLine(\"\\(p.a@follow)\")\n", "")] // own-exp-v
    [InlineData("struct P<A, B>\n    A is B\n    public let a: A\n    public let b: Option<B>\n    public init(a: A)\n        self.a = a@move\n        self.b = .None\nlet one: i32 = 1\nlet w2 = one@ref\nlet p: P<ref/i32 during w2, ref/i32 during static> = P.init(w2)\nConsole.writeLine(\"\\(p.a@follow)\")\n", "UnprovenConstraint_Kd 10:8 | UnprovenConstraint_Kd 10:54")] // own-exp-i
    [InlineData("struct P<A, B>\n    A is B\n    public let a: A\n    public let b: Option<B>\n    public init(a: A)\n        self.a = a@move\n        self.b = .None\nfunc mk<A, B>(a: A) -> P<A, B>\n    A is B\n    return P<A, B>.init(a@move)\nlet one: i32 = 1\nlet w2 = one@ref\nlet p: P<ref/i32 during w2, ref/i32 during w2> = mk(w2)\nConsole.writeLine(\"\\(p.a@follow)\")\n", "")] // res-exp-v
    [InlineData("struct P<A, B>\n    A is B\n    public let a: A\n    public let b: Option<B>\n    public init(a: A)\n        self.a = a@move\n        self.b = .None\nfunc mk<A, B>(a: A) -> P<A, B>\n    A is B\n    return P<A, B>.init(a@move)\nlet one: i32 = 1\nlet w2 = one@ref\nlet p: P<ref/i32 during w2, ref/i32 during static> = mk(w2)\nConsole.writeLine(\"\\(p.a@follow)\")\n", "UnprovenConstraint_Kd 13:8 | UnprovenConstraint_Kd 13:54")] // res-exp-i
    [InlineData(W2 + "let w = pick(Option<ref/i32 during w2>.None)\nfunc pick<V>(v: Option<V>) -> i32\n    V is not (ref/i32 during w2)\n    return 1\nfunc pick<V>(v: Option<V>, tag: i32 = 0) -> i32 => 2\n" + PrintW, "")] // not-sel-v
    [InlineData(W2 + "let w = pick(Option<ref/i32 during w2>.None)\nfunc pick<V>(v: Option<V>) -> i32\n    V is not (ref/i32 during w2)\n    return 1\n" + PrintW, "NoApplicableOverload_Kd 3:9")] // not-only-i
    [InlineData(W2 + "let w = pick([w2, w2])\nfunc pick<V>(a: Array<V>) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // top-arr-v
    [InlineData(W2 + "let w = pick<ref/i32 during w2>(Option<ref/i32 during w2>.None)\nfunc pick<V>(v: Option<V>) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW, "")] // exp-opt-v
    [InlineData("func g(p: ref/i32) -> i32\n    let c: bool = true\n    let w2 = p\n    func pick<V>(v: V) -> i32\n        V is (ref/i32 during p)\n        return 0\n    return pick(if c => w2 else => w2)\nlet one: i32 = 1\nConsole.writeLine(\"\\(g(one@ref))\")\n", "")] // join-val-v
    [InlineData("contract C\n    associate Item\nstruct S<T> {h}\n    Self is C\n    associate Item is i32\n    public let d: ref/T during h\nfunc g(p: ref/i32) -> i32\n    let one: i32 = 1\n    let w2 = one@ref\n    func k(x: ref/i32 during q, c: (S<ref/i32 during w2> during q).Item) -> i32\n        origin w2 outlives q\n        return c\n    return k(w2, 1)\nlet n: i32 = 1\nConsole.writeLine(\"\\(g(n@ref))\")\n", "")] // acc2-sigb-v
    [InlineData(RunsItem + "func f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    var t: ref/i32 during h = q\n    func u(o: uniq/(ref/i32 during h)) -> i32 => 0\n    let s = Rs.init(u, t@uniq)\n    return 0\n" + PrintF, "")] // ow-item-uniq-v
    [InlineData(RunsItem + "func f(q: ref/i32) -> i32\n    return g(q, q)\nfunc g(q: ref/i32, r: ref/i32) -> i32\n    let h: ref/i32 = q\n    var t: ref/i32 during r = r\n    func u(o: uniq/(ref/i32 during h)) -> i32 => 0\n    let s = Rs.init(u, t@uniq)\n    return 0\n" + PrintF, "UnprovenConstraint_Kd 13:21")] // ow-item-uniq-i
    [InlineData(RunsItem + "func f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    var t: ref/i32 during h = q\n    let s = Rs.init(func [] (o: uniq/(ref/i32 during h)) -> i32 => 0, t@uniq)\n    return 0\n" + PrintF, "")] // ow-lit-uniq-v
    [InlineData(CalledTb + "func f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during h)>> = .None\n    return 0\n" + PrintF, "")] // oc-fty-uniq-v
    [InlineData(CalledTb + "func f(q: ref/i32) -> i32\n    return g(q, q)\nfunc g(q: ref/i32, r: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during r)>> = .None\n    return 0\n" + PrintF, "UnprovenConstraint_Kd 12:19")] // oc-fty-uniq-i
    [InlineData(CalledTb + "func mk<F, A>(f: F, x: A) -> Option<Tb<F, A>>\n    F is Callable<(A) -> i32>\n    return .None\nfunc f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    var t: ref/i32 during h = q\n    func u(o: uniq/(ref/i32 during h)) -> i32 => 0\n    let s = mk(u, t@uniq)\n    return 0\n" + PrintF, "")] // rs-item-uniq-v
    [InlineData(CalledTb + "func mk<F, A>(f: F, x: A) -> Option<Tb<F, A>>\n    F is Callable<(A) -> i32>\n    return .None\nfunc f(q: ref/i32) -> i32\n    return g(q, q)\nfunc g(q: ref/i32, r: ref/i32) -> i32\n    let h: ref/i32 = q\n    var t: ref/i32 during r = r\n    func u(o: uniq/(ref/i32 during h)) -> i32 => 0\n    let s = mk(u, t@uniq)\n    return 0\n" + PrintF, "UnprovenConstraint_Kd 17:16")] // rs-item-uniq-i
    [InlineData("contract Go\nstruct Tb<F, A>\n    public let g: Option<F>\n    public let a: Option<A>\n    public init()\n        self.g = .None\n        self.a = .None\n    Self is Go when F is Callable<(A) -> i32>\n        public func go(self: ref/Self) -> i32 => 0\nfunc f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during h)> = Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during h)>.init()\n    return e.go()\n" + PrintF, "")] // mc-fn-uniq-v
    [InlineData("contract Go\nstruct Tb<F, A>\n    public let g: Option<F>\n    public let a: Option<A>\n    public init()\n        self.g = .None\n        self.a = .None\n    Self is Go when F is Callable<(A) -> i32>\n        public func go(self: ref/Self) -> i32 => 0\nfunc f(q: ref/i32) -> i32\n    return g(q, q)\nfunc g(q: ref/i32, r: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during r)> = Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during r)>.init()\n    return e.go()\n" + PrintF, "UnprovenConstraint_Kd 15:12")] // mc-fn-uniq-i
    [InlineData(MarkedTb + MarkWrap + "func f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Wr<Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during h)>>> = .None\n    return 0\n" + PrintF, "")] // in-occ-uniq-v
    [InlineData(MarkedTb + MarkWrap + "func f(q: ref/i32) -> i32\n    return g(q, q)\nfunc g(q: ref/i32, r: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Wr<Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during r)>>> = .None\n    return 0\n" + PrintF, "UnprovenConstraint_Kd 18:19 | UnprovenConstraint_Kd 18:22")] // in-occ-uniq-i
    [InlineData("contract Mark\nstruct Tb<F, A>\n    public let g: Option<F>\n    public let a: Option<A>\n    public init()\n        self.g = .None\n        self.a = .None\n    Self is Mark when F is Callable<(A) -> i32>\n" + MarkWrap + "func f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Wr<Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during h)>>> = .None\n    return 0\n" + PrintF, "")] // cm-occ-uniq-v
    [InlineData("contract Mark\nstruct Tb<F, A>\n    public let g: Option<F>\n    public let a: Option<A>\n    public init()\n        self.g = .None\n        self.a = .None\n    Self is Mark when F is Callable<(A) -> i32>\n" + MarkWrap + "func f(q: ref/i32) -> i32\n    return g(q, q)\nfunc g(q: ref/i32, r: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Wr<Tb<(uniq/(ref/i32 during h)) -> i32, uniq/(ref/i32 during r)>>> = .None\n    return 0\n" + PrintF, "UnprovenConstraint_Kd 17:19")] // cm-occ-uniq-i
    [InlineData("struct Tw<F, A> {a}\n    F is Callable<(A) -> i32>\n    A is (ref/i32 during a)\n    public let g: Option<F>\n    public let b: Option<A>\n    public let c: Option<ref/i32 during a>\n    public init()\n        self.g = .None\n        self.b = .None\n        self.c = .None\nfunc f(q: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Tw<(ref/i32 during h) -> i32, ref/i32 during h> during h> = .None\n    return 0\n" + PrintF, "")] // cj-occ-v
    [InlineData("struct Tw<F, A> {a}\n    F is Callable<(A) -> i32>\n    A is (ref/i32 during a)\n    public let g: Option<F>\n    public let b: Option<A>\n    public let c: Option<ref/i32 during a>\n    public init()\n        self.g = .None\n        self.b = .None\n        self.c = .None\nfunc f(q: ref/i32) -> i32\n    return g(q, q)\nfunc g(q: ref/i32, r: ref/i32) -> i32\n    let h: ref/i32 = q\n    let e: Option<Tw<(ref/i32 during h) -> i32, ref/i32 during h> during r> = .None\n    return 0\n" + PrintF, "UnprovenConstraint_Kd 15:19")] // cj-occ-i
    public void AJudgmentAtAUseReadsItsBodysLetRegions(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source).Select(static x => string.Join(' ', x.Split(' ').Take(2)))));

    // PLAN G2582 (design §3, review C7): the precondition every route rests on: a callee's clause names the `let` local's region itself,
    // the object whose published value a use in the local's body reads (RegionValueAtUse).
    [Fact]
    public void ACalleesClauseNamesTheLetLocalsRegion()
    {
        var c = MinimalEmissionTest.Analyze(W2 + "let w = pick(Option<ref/i32 during w2>.None)\nfunc pick<V>(v: Option<V>) -> i32\n    V is (ref/i32 during w2)\n    return 0\n" + PrintW);
        var locals = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().ToArray();
        var region = locals.Single(static x => x.NameKoto.IdentifierName == "w2").NameKoto.TypeOf()!.Origin!;
        Assert.Same(region, HirTables.Constraint(Function(c, "pick").TypeConstraints.OfType<IsKoto>().Single())!.RequiredType!.Origin);
        var call = locals.Single(static x => x.NameKoto.IdentifierName == "w").InitializerKoto!;
        Assert.NotSame(region, c.Binding.RegionValueAtUse(region, call, BorrowPattern.None));
    }

    private static Compilation Parse(string source, bool allowParserErrors = false)
        => allowParserErrors ? CompilationTestHelper.Parse(source) : CompilationTestHelper.ParseSuccess(source);

    private static FunctionKoto Function(Compilation c, string name) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == name);

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
