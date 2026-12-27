// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 6.1.3, 9.7.2, 15.3.2, 15.6.1 (PLAN G3052): what the Type of a declaration nested in a struct or enum needs, in the terms of its
// use, each form with its twin (`_n`: without the relation, its records as `Code text`).
public partial class ResultPremiseTest
{
    private const string Taking = "func f(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n";

    // A container with a pair and no condition of its own: the nested Types' own rows name its pair layer's Origin.
    private const string PairContainer = "struct Duo<p/T> {origin b}\n" +
        "    public init() => ()\n" +
        "    public enum Nr\n" +
        "        A(ref{b}/(p/T))\n" +
        "        B\n" +
        "    public enum Nx<r/U>\n" +
        "        A(ref{b}/(p/T), ref{b}/(r/U))\n" +
        "        B\n" +
        "    public struct In\n" +
        "        public let item: ref{b}/(p/T)\n" +
        "        public init(item: ref{b}/(p/T)) => self.item = item\n" +
        "        public func take(self: ref/Self, other: ref{b}/(p/T)) -> i32 => 1\n" + Taking;

    // SPEC 8.1.1, 8.1.2 (DECISIONS R7-M153): a container's pair layer takes its Type argument's outer Origin at a nested Type too, whose
    // columns hold the inherited slot, so a nested Type's own condition over it is asked in the use's terms. An omitted Origin is solved.
    [Theory]
    [InlineData("annotated", "origin s outlives q\n    let z: Option<Duo<ref{s}/i32>{q}.Nr> = .None\n", "")]
    [InlineData("annotated_n", "let z: Option<Duo<ref{s}/i32>{q}.Nr> = .None\n", "UnprovenOriginRelation_Kd Option<Duo<ref{s}/i32>{q}.Nr>")]
    [InlineData("written", "origin s outlives q\n    let z = Option<Duo<ref{s}/i32>{q}.Nr>.None\n", "")]
    [InlineData("written_n", "let z = Option<Duo<ref{s}/i32>{q}.Nr>.None\n", "UnprovenOriginRelation_Kd Duo<ref{s}/i32>{q}.Nr")]
    [InlineData("stored", "origin s outlives q\n    let z = Option<Duo<ref{s}/i32>{q}.In>.None\n", "")]
    [InlineData("stored_n", "let z = Option<Duo<ref{s}/i32>{q}.In>.None\n", "UnprovenOriginRelation_Kd Duo<ref{s}/i32>{q}.In")]
    [InlineData("both", "origin s outlives q\n    let z = Option<Duo<ref{s}/i32>{q}.Nx<ref{s}/i32>>.None\n", "")]
    [InlineData("both_n", "let z = Option<Duo<ref{s}/i32>{q}.Nx<ref{s}/i32>>.None\n", "UnprovenOriginRelation_Kd Duo<ref{s}/i32>{q}.Nx<ref{s}/i32>")]
    [InlineData("value", "let z = Option<Duo<i32>{q}.Nr>.None\n", "")]
    [InlineData("inferred", "let z = Option<Duo<ref/i32>.Nr>.None\n", "")]
    [InlineData("constructed", "let k = y\n    let z = Duo<ref/i32>.In.init(k@ref)\n    let n = z.take(k@ref)\n", "")]
    public void ANestedTypesOwnConditionReadsItsContainersPair(string form, string local, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, PairContainer + "    " + local + "    return 1\n", records, null);
}
