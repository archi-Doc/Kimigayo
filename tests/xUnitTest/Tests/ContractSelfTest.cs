// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.4, 8.6.1: inside a Contract, Self is a dedicated Type parameter, distinct from every reference to the
/// Contract; every associated-Type projection names its receiver and the Contract reference that declares it.</summary>
public class ContractSelfTest
{
    private const string Generic = "contract D<U>\n    associate N\n";
    private const string Needs = "func needs<V, W>(v: ref/V)\n    V is D<W>\n    ()\n";
    private const string Clause = Generic + "contract C\n    associate X is D<Self>\n";
    private const string Ancestor = Generic + "contract C: D<Self>\n";
    private const string Concrete = "struct S\n    Self is C\n    associate C.X is XI\nstruct XI\n    Self is D<";
    private const string ConcreteN = ">\n    associate D<";
    private const string Refined = Generic + "contract C2<U>: D<U>\ncontract C\n";
    private const string Inner = Refined + "    func f<T>(value: T.(D<Self>).N) -> ()\n        T is C2<Self>\n";
    private const string Pair = "contract D2<U, W>\n    associate N\ncontract C2<U>: D2<Self, U>\ncontract C\n    func f<T>(value: T.(D2<T, ";

    private const string SelfCopy = "contract C<X>\n    Self is Copy\n    func get(self: ref/Self, x: X) -> i32\n";
    private const string CopyConformer = "struct S\n    Self is Copy\n    Self is C<i32>\n    public func get(self: ref/Self, x: i32) -> i32 => x\n";
    private const string UseC = "func use<T>(t: ref/T) -> i32\n    T is C<i32>\n    return t.get(1)\n";

    private const string Argument = "contract E\ncontract D<U>\n    U is E\n" +
        "contract C\n    associate Y is E\n    associate Z is E\n    associate X is D<Self.Y>\n";

    private const string Condition = "contract K\n    func k(self: ref/Self) -> i32\nstruct Need<T>\n    T is K\n    public let n: i32\n    public init(n: i32) => self.n = n\n" +
        "contract Mark2<E>\n    E is K\n";

    private const string Slots = "contract K\n    func k(self: ref/Self) -> i32\ncontract A<X, Y>\nstruct Need<T>\n    T is K\n    public let n: i32\nstruct NeedA<X, Y>\n    X is A<X, Y>\n    public let n: i32\n" +
        "contract D<U>: A<Self, U>\n    associate M is K\n    associate P\n    associate N\n    func f<V>(self: ref/Self, n: ref/";

    private const string Expansion = "contract F<W>\ncontract D<U>\n    associate N is F<U>\ncontract C\n    associate Y\n    associate X is D<Self.Y>\n" +
        "func needs<V, W>(v: ref/V)\n    V is F<W>\n    ()\nfunc probe<T>(value: ref/T.(C).X.(D<T.(C).Y>).N)\n    T is C\n    needs<T.(C).X.(D<T.(C).Y>).N, ";

    [Fact]
    public void SelfIsADedicatedParameterAndProjectionsNameTheirContract()
    {
        const string Source = "public contract Holder\n    associate Item\n    func take(self: ref/Self) -> Item\n" +
            "func read<H>(holder: ref/H) -> H.Item\n    H is Holder\n    H.Item is Copy\n    return holder.take()\nlet x = 1";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var holder = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Holder");
        var take = holder.Members.OfType<FunctionKoto>().Single();
        var self = take.Parameters[0].Type.TypeOf()!.Components[0];
        Assert.True(Binding.IsContractSelf(self));
        Assert.Equal(BoundTypeKind.Parameter, self.Kind);
        Assert.NotSame(holder.SymbolOf()!.Type, self);

        // Inside the Contract, Item is Self's Item declared by Holder; in a generic body, H's Item declared by Holder.
        Assert.Equal([self, holder.SymbolOf()!.Type!], take.ReturnType!.TypeOf()!.Components);
        var read = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "read");
        var projection = read.ReturnType!.TypeOf()!;
        Assert.Equal(BoundTypeKind.AssociatedProjection, projection.Kind);
        Assert.Same(read.GenericArguments[0].TypeOf(), projection.Components[0]);
        Assert.Same(holder.SymbolOf()!.Type, projection.Components[1]);
    }

    [Fact]
    public void AGenericContractNamesItsOwnParametersAndEachBoundReference()
    {
        const string Source = "func first<S>(items: ref/S) -> S.(Indexable<isize>).Element\n    S is Indexable<isize>\n    S.(Indexable<isize>).Element is Copy\n    return items[0]\nlet x = 1";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var indexable = c.Binding.Library.Indexable!;
        var index = ((ContractKoto)indexable.Declaration).Members.OfType<FunctionKoto>().Single();
        var element = index.ReturnType!.TypeOf(c)!.Components[0];

        // `Element` of the requirement is Self's Element declared by Indexable<Key>, the Contract applied to its own Key.
        Assert.True(Binding.IsContractSelf(element.Components[0]));
        Assert.Equal(BoundTypeKind.Constructed, element.Components[1].Kind);
        Assert.Same(((ContractKoto)indexable.Declaration).GenericParameterNodes[0].TypeOf(c), element.Components[1].Components[0]);

        var first = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "first");
        var projection = first.ReturnType!.TypeOf()!;
        Assert.Same(first.GenericArguments[0].TypeOf(), projection.Components[0]);
        Assert.Same(BoundType.ISize, projection.Components[1].Components[0]);
    }

    // SPEC 8.4: a Contract's Self inside a Contract reference's Type arguments is the conforming Type too (PLAN G180): in what a premise
    // `T is C` supplies through a clause, an ancestor and a refinement, in what an expansion of a supplied fact supplies, and in a concrete
    // conformance's verification. Each valid row (no code) has an invalid twin.
    [Theory]
    [InlineData(Clause + Needs + "func probe<T>(value: ref/T.(C).X)\n    T is C\n    needs<T.(C).X, T>(value)", "")]
    [InlineData(Clause + Needs + "func probe<T>(value: ref/T.(C).X)\n    T is C\n    needs<T.(C).X, i32>(value)", "UnprovenConstraint_Kd")]
    [InlineData(Argument + Needs + "func probe<T>(value: ref/T.(C).X)\n    T is C\n    needs<T.(C).X, T.(C).Y>(value)", "")]
    [InlineData(Argument + Needs + "func probe<T>(value: ref/T.(C).X)\n    T is C\n    needs<T.(C).X, T.(C).Z>(value)", "UnprovenConstraint_Kd")]
    [InlineData(Ancestor + "func probe<T>(value: T.(D<T>).N)\n    T is C\n    ()", "")]
    [InlineData(Ancestor + "func probe<T>(value: T.(D<i32>).N)\n    T is C\n    ()", "UnprovenConstraint_Kd")]
    [InlineData(Ancestor + Needs + "func probe<T>(value: ref/T)\n    T is C\n    needs<T, T>(value)", "")]
    [InlineData(Ancestor + Needs + "func probe<T>(value: ref/T)\n    T is C\n    needs<T, i32>(value)", "UnprovenConstraint_Kd")]
    [InlineData(Clause + "contract B: C\n" + Needs + "func probe<T>(value: ref/T.(C).X)\n    T is B\n    needs<T.(C).X, T>(value)", "")]
    [InlineData(Clause + "contract B: C\n" + Needs + "func probe<T>(value: ref/T.(C).X)\n    T is B\n    needs<T.(C).X, i32>(value)", "UnprovenConstraint_Kd")]
    [InlineData(Expansion + "T.(C).Y>(value)", "")]
    [InlineData(Expansion + "T>(value)", "UnprovenConstraint_Kd")]
    [InlineData(Clause + Concrete + "S" + ConcreteN + "S>.N is i32", "")]
    [InlineData(Clause + Concrete + "i32" + ConcreteN + "i32>.N is i32", "UnsatisfiedConstraint_Kd")]

    // Inside a Contract, `T is C2<Self>` supplies C2's ancestors with T for C2's Self only; the enclosing Contract's Self, an argument, stays
    // (SPEC 8.3.2's refinement row), for a parameter, a clause, an associated Type and an ancestor naming both, and in implementation matching.
    [InlineData(Inner, "")]
    [InlineData(Refined + "    func f<T>(value: T.(D<T>).N) -> ()\n        T is C2<Self>\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd")]
    [InlineData(Refined + "    func f<T>(value: T) -> ()\n        T is C2<Self>\n        T.(D<Self>).N is i32\n", "")]
    [InlineData(Refined + "    func f<T>(value: T) -> ()\n        T is C2<Self>\n        T.(D<T>).N is i32\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd")]
    [InlineData(Refined + "    associate X is C2<Self>\n    Self.X.(D<Self>).N is i32\n", "")]
    [InlineData(Refined + "    associate X is C2<Self>\n    Self.X.(D<Self.X>).N is i32\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd")]
    [InlineData(Pair + "Self>).N) -> ()\n        T is C2<Self>\n", "")]
    [InlineData(Pair + "T>).N) -> ()\n        T is C2<Self>\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd")]
    [InlineData(Inner + "struct S\n    Self is C\n    public func f<T>(value: T.(D<S>).N) -> ()\n        T is C2<S>\n        ()", "")]
    [InlineData(
        Inner + "struct S\n    Self is C\n    public func f<T>(value: T.(D<S>).N) -> ()\n        T is C2<i32>\n        ()",
        "UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd")]

    // Not G180: SPEC 8.3.2, `S is C` supplies C's ancestor `D<Self>` as `D<S>`; NamesReference reads it at S (G1554b, k-397s's rule), so
    // `needs<S, S>` is Proven. Its twin: S's only D ancestor is `D<S>`, and `S` is not `i32`.
    [InlineData("contract D<U>\ncontract C: D<Self>\nstruct S\n    Self is C\n" + Needs + "func probe(s: ref/S)\n    needs<S, S>(s)", "")]
    [InlineData(
        "contract D<U>\ncontract C: D<Self>\nstruct S\n    Self is C\n" + Needs + "func probe(s: ref/S)\n    needs<S, i32>(s)", "NoApplicableOverload_Kd")]
    public void ContractReferenceArgumentsNameTheConformingType(string source, string codes)
    {
        var c = MinimalEmissionTest.Analyze(source + "\nlet x = 1");
        Assert.Equal(codes, string.Join(" ", c.Binding.Issues.Select(static x => x.Code.ToString())));
    }

    // SPEC 6.1.4, 8.7.1 (PLAN G701): a Contract-wide `Self is X` is an implementation requirement of every conformer, never a reference
    // input condition. Forming `C<i32>` in a conformance, in a function's, a struct's or a requirement's clause or in a conditional
    // conformance proves nothing about Self, and a conformer that does not satisfy the clause fails at its conformance (the last row).
    [Theory]
    [InlineData("conformer", SelfCopy + CopyConformer, "")]
    [InlineData("function clause", SelfCopy + UseC, "")]
    [InlineData("conformer and clause", SelfCopy + CopyConformer + UseC, "")]
    [InlineData("not ObjectPayload", "contract C<X>\n    Self is not ObjectPayload\n    func get(self: ref/Self, x: X) -> i32\n" + UseC, "")]
    [InlineData("Owned", "contract C<X>\n    Self is Owned\n    func get(self: ref/Self, x: X) -> i32\n" + UseC, "")]
    [InlineData("struct clause", SelfCopy + "struct W<T>\n    T is C<i32>\n    public var n: i32 = 0\n", "")]
    [InlineData("requirement clause", SelfCopy + "contract K\n    func k<U>(self: ref/Self, u: ref/U) -> i32\n        U is C<i32>\n", "")]
    [InlineData(
        "conditional conformance",
        SelfCopy + "struct Box<T>\n    Self is Copy when T is Copy\n    Self is C<i32> when T is Copy\n    public var item: Option<T> = .None\n    public func get(self: ref/Self, x: i32) -> i32 => x\n",
        "")]
    [InlineData("non-Copy conformer", SelfCopy + "struct S\n    Self is C<i32>\n    public func get(self: ref/Self, x: i32) -> i32 => x\n", "UnsatisfiedConstraint_Kd: Self is C<i32>")]
    public void AContractWideSelfClauseBindsConformersNotReferences(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "let x = 1", records);

    // A row is (unit, form, program, records). Its verdict comes from SPEC, never from a build: records is empty for a valid program, which
    // also generates, and otherwise lists each expected Error as `Code: source line` (see CompilationTestHelper.AssertRecordsAtLines). unit
    // guard: the row runs today and must keep passing. Any other unit is the plan's unit that makes the row pass: the row is Explicit
    // until that unit lands and removes the marker. `dotnet xUnitTest.dll -class <class> -explicit on` runs all of them.
    [Theory]
    // SPEC 8.4, 8.3.2's refinement row: a Contract's Self in a reference's arguments is the conforming Type; D's clause on its argument gives T.(C).X no
    // `k` (stale3).
    [InlineData("guard", "stale0", "contract D<U>\n    associate N\ncontract C\n    associate X is D<i32>\nfunc needs<V, W>(v: ref/V)\n    V is D<W>\n    ()\nfunc probe<T>(value: ref/T.(C).X)\n    T is C\n    needs<T.(C).X, i32>(value)\n", "")]
    [InlineData("guard", "stale3", "contract K\n    func k(self: ref/Self) -> i32\ncontract D<U>\n    U is K\ncontract C: K\n    associate X is D<Self>\nfunc probe<T>(value: ref/T.(C).X) -> i32\n    T is C\n    return value.k()\n", "*: return value.k()")]

    // SPEC 8.3.3 Expanding recursion: D<U>'s reference to D passes U inside a projection's Contract argument, an expanding pass on a one-Contract
    // cycle, so D is a Language error whatever the limits, recorded at the Contract ("at each Contract on it"; F's G563C-6 C7); records of the
    // uses resting on it stay open. The same argument passed to a Contract that refers to none has no cycle (h6f), and a flat pass is a valid
    // recursive Contract (h6u).
    [InlineData("guard", "h6", "contract E\ncontract D<U>\n    U is E\n    associate N is D<Self.(D<U>).M>\n    associate M is E\ncontract C\n    associate X is D<Self.(C).Y>\n    associate Y is E\nfunc probe<T>(value: T.(C).X)\n    T is C\n    ()\n", "InvalidConstraint_Kd: contract D<U> | ...")]
    [InlineData("guard", "h6f", "contract E\ncontract F<W>\ncontract D<U>\n    U is E\n    associate N is F<Self.(D<U>).M>\n    associate M is E\ncontract C\n    associate X is D<Self.(C).Y>\n    associate Y is E\nfunc probe<T>(value: T.(C).X)\n    T is C\n    ()\n", "")]
    [InlineData("guard", "h6u", "contract E\ncontract D<U>\n    U is E\n    associate N is D<U>\n    associate M is E\ncontract C\n    associate X is D<Self.(C).Y>\n    associate Y is E\nfunc probe<T>(value: T.(C).X)\n    T is C\n    ()\n", "")]

    // SPEC 8.4, 8.3.2: `associate X is D<Self>` gives X's N `F<Self>`: G's input condition in cs1, and not NeedF's `F<Self.X>` (cs1need). A clause's
    // reference supplies its own input condition as a premise's does (the owner's O-784 (A)): cs1own, exp0.
    [InlineData("guard", "cs1", "contract F<W>\ncontract D<U>\n    associate N is F<U>\ncontract G<Z, W>\n    Z is F<W>\ncontract C\n    associate X is D<Self>\n    associate Q is G<Self.X.(D<Self>).N, Self>\n", "")]
    [InlineData("guard", "cs1own", "contract F<W>\ncontract D<U>\n    associate N is F<U>\ncontract G<Z, W>\n    Z is F<W>\ncontract C\n    associate X is D<Self>\n    associate Q is G<Self.X.(D<Self>).N, Self.X>\n", "")]
    [InlineData("guard", "cs1need", "contract F<W>\ncontract D<U>\n    associate N is F<U>\nstruct NeedF<Z, W>\n    Z is F<W>\ncontract C\n    associate X is D<Self>\n    func f(self: ref/Self, n: ref/NeedF<Self.X.(D<Self>).N, Self.X>)\n", "UnprovenConstraint_Kd: func f(self: ref/Self, n: ref/NeedF<Self.X.(D<Self>).N, Self.X>)")]
    [InlineData("guard", "exp0", "contract E\ncontract D<U>\n    U is E\ncontract C\n    associate Y\n    associate X is D<Self.Y>\n", "")]

    // SPEC 8.3.2: `T is C` supplies `T.(C).X is D<T.(C).Y>`, which supplies `T.(C).Y is E`; the expansion of a use's premise takes one step (R7-C2 c3-3).
    [InlineData("C2c3", "exp1", "contract E\n    func e(self: ref/Self) -> i32\ncontract D<U>\n    U is E\ncontract C\n    associate Y\n    associate X is D<Self.Y>\nfunc probe<T>(value: ref/T.(C).Y) -> i32\n    T is C\n    return value.e()\n", "", Explicit = true)]
    [InlineData("C2c3", "exp2", "contract E\ncontract D<U>\n    U is E\ncontract C\n    associate Y\n    associate X is D<Self.Y>\nfunc needs<V>(v: ref/V)\n    V is E\n    ()\nfunc probe<T>(value: ref/T.(C).Y)\n    T is C\n    needs<T.(C).Y>(value)\n", "", Explicit = true)]
    [InlineData("guard", "exp2bad", "contract E\ncontract D<U>\n    U is E\ncontract C\n    associate Y\n    associate Z\n    associate X is D<Self.Y>\nfunc needs<V>(v: ref/V)\n    V is E\n    ()\nfunc probe<T>(value: ref/T.(C).Z)\n    T is C\n    needs<T.(C).Z>(value)\n", "UnprovenConstraint_Kd: needs<T.(C).Z>(value)")]
    // exp2bad's root-name twin (SPEC 9.6 `::`, 8.6.3; PLAN G1278, G1278-A): the reference written as `::D<Self.Y>` supplies what the bare one does.
    [InlineData("guard", "exp2root", "contract E\ncontract D<U>\n    U is E\ncontract C\n    associate Y\n    associate Z\n    associate X is ::D<Self.Y>\nfunc needs<V>(v: ref/V)\n    V is E\n    ()\nfunc probe<T>(value: ref/T.(C).Z)\n    T is C\n    needs<T.(C).Z>(value)\n", "UnprovenConstraint_Kd: needs<T.(C).Z>(value)")]

    // SPEC 8.4, 8.6.1: a concrete Type's ancestor reference names that Type and `D<i32>` is none of its paths (SPEC 8.3.2 Closed world). v2 replaces the
    // NoApplicableOverload_Kd pin of the theory above when its unit lands.
    [InlineData("C3", "v2", "contract D<U>\ncontract C: D<Self>\nstruct S\n    Self is C\nfunc needs<V, W>(v: ref/V)\n    V is D<W>\n    ()\nfunc probe(s: ref/S)\n    needs<S, S>(s)\n", "", Explicit = true)]
    [InlineData("guard", "v2bad", "contract D<U>\ncontract C: D<Self>\nstruct S\n    Self is C\nfunc needs<V, W>(v: ref/V)\n    V is D<W>\n    ()\nfunc probe(s: ref/S)\n    needs<S, i32>(s)\n", "*: needs<S, i32>(s)")]
    [InlineData("C3", "v3", "contract D<U>\n    associate N\ncontract C: D<Self>\nstruct S\n    Self is C\n    associate D<S>.N is i32\n", "", Explicit = true)]
    [InlineData("guard", "v3bad", "contract D<U>\n    associate N\ncontract C: D<Self>\nstruct S\n    Self is C\n    associate D<i32>.N is i32\n", "AssociatedTypeInferenceFailed_Kd: Self is C | InvalidAssociatedType_Kd: associate D<i32>.N is i32")]
    public void ADeclarationsContractReferenceNamesItsConformingType(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 8.4, 8.3.2 (PLAN G402): what a premise in a Contract supplies through its reference's declaration names the conforming Type for that
    // declaration's Self and the arguments for its slots, each as the premise writes them: the enclosing Contract's Self in an argument stays that Contract's
    // (elem, req-of), and the slots that the subject names stay the enclosing Contract's (slot-*, whose premises are a requirement's, so D is not recursive).
    // An obligation is never such a premise (own-of).
    [Theory]
    [InlineData("elem-of", Condition + "contract Src: K\n    associate Elem is Mark2<Self>\n    func f(self: ref/Self) -> Need<Self.Elem>\n", "UnprovenConstraint_Kd: func f(self: ref/Self) -> Need<Self.Elem>")]
    [InlineData("elem", Condition + "contract Src\n    associate Elem is Mark2<Self>\n    func f(self: ref/Self) -> Need<Self>\n", "")]
    [InlineData("other", Condition + "contract Src\n    associate Other\n    associate Elem is Mark2<Self.Other>\n    func f(self: ref/Self) -> Need<Self.Other>\n", "")]
    [InlineData("anc", Condition + "contract Ch: Mark2<Self.Other>\n    associate Other\n    func f(self: ref/Self) -> Need<Self.Other>\n", "")]
    [InlineData("req-of", Condition + "contract Src: K\n    func f<V>(self: ref/Self, v: ref/V, n: ref/Need<V>) -> i32\n        V is Mark2<Self>\n", "UnprovenConstraint_Kd: func f<V>(self: ref/Self, v: ref/V, n: ref/Need<V>) -> i32")]
    [InlineData("req", Condition + "contract Src\n    associate Other\n    func f<V>(self: ref/Self, v: ref/V, n: ref/Need<Self.Other>) -> i32\n        V is Mark2<Self.Other>\n", "")]
    [InlineData("slot", Slots + "Need<V.(D<U>).N.(D<Self>).M>) -> i32\n        V is D<U>\n        V.(D<U>).N is D<Self>\n", "")]
    [InlineData("slot-of", Slots + "Need<V.(D<U>).N.(D<Self>).P>) -> i32\n        V is D<U>\n        V.(D<U>).N is D<Self>\n", "UnprovenConstraint_Kd: func f<V>(self: ref/Self, n: ref/Need<V.(D<U>).N.(D<Self>).P>) -> i32")]
    [InlineData("slot-anc", Slots + "NeedA<V.(D<U>).N, i32>) -> i32\n        V is D<U>\n        V.(D<U>).N is D<i32>\n", "")]
    [InlineData("slot-anc-of", Slots + "NeedA<V.(D<U>).N, i64>) -> i32\n        V is D<U>\n        V.(D<U>).N is D<i32>\n", "UnprovenConstraint_Kd: func f<V>(self: ref/Self, n: ref/NeedA<V.(D<U>).N, i64>) -> i32")]
    [InlineData("two", "contract D<U>\n    associate N\ncontract C2<U>\n    associate X is D<U>\ncontract C\n    func f<T>(value: ref/T.(C2<Self>).X.(D<Self>).N) -> ()\n        T is C2<Self>\n", "")]
    [InlineData("two-of", "contract D<U>\n    associate N\ncontract C2<U>\n    associate X is D<U>\ncontract C\n    func f<T>(value: ref/T.(C2<Self>).X.(D<T>).N) -> ()\n        T is C2<Self>\n", "UnprovenConstraint_Kd: func f<T>(value: ref/T.(C2<Self>).X.(D<T>).N) -> ()")]
    [InlineData("own-of", Condition + "struct XX<T>\n    Self is Mark2<T>\n", "UnprovenConstraint_Kd: Self is Mark2<T>")]
    [InlineData("own", Condition + "struct XX<T>\n    T is K\n    Self is Mark2<T>\n", "")]
    public void APremisesReferenceSuppliesEachImageAsWritten(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // An instantiated Contract reference is bound once and kept (boundContracts), so a warm rebind of the forms above allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(Expansion + "T.(C).Y>(value)")]
    [InlineData(Ancestor + Needs + "func probe<T>(value: ref/T)\n    T is C\n    needs<T, T>(value)")]
    [InlineData(Clause + Concrete + "S" + ConcreteN + "S>.N is i32")]
    public void WarmInstantiatedContractReferencesAllocateNothing(string source)
    {
        var c = MinimalEmissionTest.Analyze(source + "\nlet x = 1");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Instantiated Contract references failed.");
            }
        }));
    }
}
