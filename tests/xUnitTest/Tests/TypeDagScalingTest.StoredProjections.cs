// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 15.3.5 stored projections, Fixed points (PLAN G1466 part 2; B1 §1.4, B-1, C1; F's D-f): a declaration's
/// stored-projection table holds its own rows and, at each Stored edge into a declaration, that declaration's rows mapped, cut where a
/// row has entered the table already (one cut row per edge site). Each row's recording or cutting is a step (StoredProjectionRowWork); at
/// three sizes, each double the one before, the tables hold exactly the rows the closure names and the steps per row grow within factor
/// 2, so the work is the output's, never extra.</summary>
public partial class TypeDagScalingTest
{
    private const string ChainContract = "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\n";

    // (i) One declaration with n recursive edges `Rec<I.(Chain).Next>`: its own row and one cut row per edge site.
    [Fact]
    public void RecursiveEdgesCutOneRowPerSite()
        => AssertRowsAreLinear([16, 32, 64], static n => ChainContract + Rec(n, "I.(Chain).Next"), static n => [("Rec", n + 1)]);

    // (ii) Recursion through a constructed argument `Rec<Box<I>>` (Box conforms when its argument does): one cut row per edge site.
    [Fact]
    public void RecursionThroughAConstructedArgumentCutsOneRowPerSite()
        => AssertRowsAreLinear(
            [16, 32, 64],
            static n => ChainContract + "struct Box<X>\n    let x: X\n    Self is Chain when X is Chain\n        associate Chain.Next is X\n" +
                "        associate Chain.Item(at) is ref/i32 during at\n\n" + Rec(n, "Box<I>"),
            static n => [("Rec", n + 1)]);

    // (iii) Mutual recursion over k declarations R_i<I> {k}, each storing R_(i+1 mod k)<I.(Chain).Next>: each table its own row, one row
    // of each other declaration, and the cut row at its edge, k + 1, so each table is linear in k.
    [Fact]
    public void MutualRecursionHoldsOneRowPerDeclaration()
        => AssertRowsAreLinear(
            [8, 16, 32],
            static k => ChainContract + string.Concat(Enumerable.Range(0, k).Select(i =>
                $"struct R{i}<I> {{k}}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n" +
                $"    let next: Option<rc/(R{(i + 1) % k}<I.(Chain).Next> during k)>\n\n")),
            static k => [.. Enumerable.Range(0, k).Select(i => ($"R{i}", k + 1))]);

    // (vi) (iii) through a Type argument naming its parameter twice, R_(i+1 mod k)<Duo<I, I>>: a row mapped around the ring is a DAG of
    // about k distinct parts and 2^k paths when it is cut; the cut's walk (TypeParametersIn, each visit a step) decides each part once
    // (DECISIONS BU-55), so the steps stay linear in the rows.
    [Fact]
    public void MutualRecursionThroughADuoArgumentIsLinearInItsRows()
        => AssertRowsAreLinear(
            [8, 16, 32],
            static k => ChainContract + "struct Duo<A, B>\n    let a: A\n    let b: B\n    Self is Chain when A is Chain\n        associate Chain.Next is A\n" +
                "        associate Chain.Item(at) is ref/i32 during at\n\n" + string.Concat(Enumerable.Range(0, k).Select(i =>
                $"struct R{i}<I> {{k}}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n" +
                $"    let next: Option<rc/(R{(i + 1) % k}<Duo<I, I>> during k)>\n\n")),
            static k => [.. Enumerable.Range(0, k).Select(i => ($"R{i}", k + 1))]);

    // (iv) A nesting chain D_i<T> {a_i}, each storing D_(i-1)<T> during a_i and `T.(F).P(a_i)` (F's D-f): D_i's table its own row and
    // every row of D_(i-1)'s, entered in distinct sets, i + 1, so n(n + 1)/2 in all, the closure B-1 names (Θ(n²) by design); the
    // steps stay linear in those rows.
    [Fact]
    public void ANestingChainIsLinearInItsRows()
        => AssertRowsAreLinear(
            [8, 16, 32],
            static n => "contract F\n    associate P(a)\n\n" + string.Concat(Enumerable.Range(0, n).Select(Nesting)),
            static n => [.. Enumerable.Range(0, n).Select(static i => ($"D{i}", i + 1))]);

    // (v) (iv)'s chain declared in reverse order: rows reach each table in waves, revisiting it once per wave, and each edge maps only the
    // rows past its cursor, so the steps stay linear in the same rows.
    [Fact]
    public void ANestingChainDeclaredInReverseIsLinearInItsRows()
        => AssertRowsAreLinear(
            [8, 16, 32],
            static n => "contract F\n    associate P(a)\n\n" + string.Concat(Enumerable.Range(0, n).Reverse().Select(Nesting)),
            static n => [.. Enumerable.Range(0, n).Select(static i => ($"D{i}", i + 1))]);

    // D_i<T> {a_i} of (iv), storing `T.(F).P(a_i)` and D_(i-1)<T> during a_i.
    private static string Nesting(int i)
        => $"struct D{i}<T> {{a{i}}}\n    T is F\n    let p: Option<T.(F).P(a{i})>\n" + (i == 0 ? string.Empty : $"    let d: D{i - 1}<T> during a{i}\n") + "\n";

    // `n` Fields of `Rec<I> {k}` storing `Rec<argument>`, beside its own row `I.(Chain).Item(k)`.
    private static string Rec(int n, string argument)
        => "struct Rec<I> {k}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n" +
            string.Concat(Enumerable.Range(0, n).Select(i => $"    let r{i}: Option<rc/(Rec<{argument}> during k)>\n"));

    // Each size binds, each named declaration's table holds its expected rows, and the steps per row grow within factor 2, judged as each
    // size binds (a size past the bound fails before a larger one runs).
    private static void AssertRowsAreLinear(int[] sizes, Func<int, string> program, Func<int, (string Declaration, int Rows)[]> expected)
    {
        var (rows, steps, text) = (new long[sizes.Length], new long[sizes.Length], string.Empty);
        for (var s = 0; s < sizes.Length; s++)
        {
            var c = CompilationTestHelper.BindSuccess(program(sizes[s]));
            var declarations = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().ToDictionary(static x => x.Name);
            foreach (var (declaration, count) in expected(sizes[s]))
            {
                Assert.Equal((declaration, count), (declaration, declarations[declaration].SymbolOf()!.Schema!.StoredProjections.Count));
            }

            rows[s] = declarations.Values.Sum(static x => (long)x.SymbolOf()!.Schema!.StoredProjections.Count);
            steps[s] = c.Binding.StoredProjectionRowWork;
            text += $"N {sizes[s]}: {rows[s]} rows, {steps[s]} steps; ";
            Assert.True(rows[0] > 0 && steps[0] > 0 && steps[s] * rows[0] <= 2 * steps[0] * rows[s], text);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(text);
    }
}
