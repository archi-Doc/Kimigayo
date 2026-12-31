// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class ArithmeticContractTest(ITestOutputHelper output)
{
    private const string Source = """
        struct Counter
            Self is Addable<i32>
            Self is LeftSubtractable<i32>
            Self is Negatable
            associate Addable<i32>.Output is i32
            associate LeftSubtractable<i32>.Output is i32
            associate Negatable.Output is i32
            public let value: i32 = 40
            public func added(self: ref/Self, right: ref/i32) -> i32 => self.value + right
            public func subtractedFrom(left: ref/i32, self: ref/Self) -> i32 => left - self.value
            public func negated(self: ref/Self) -> i32 => -self.value
        func add<T>(left: ref/T, right: ref/i32) -> i32
            T is Addable<i32>
            T.(Addable<i32>).Output is i32
            return left.added(right)
        func subtract<T>(left: ref/i32, right: ref/T) -> i32
            T is LeftSubtractable<i32>
            T.(LeftSubtractable<i32>).Output is i32
            return T.subtractedFrom(left, right)
        func negate<T>(value: ref/T) -> i32
            T is Negatable
            T.(Negatable).Output is i32
            return value.negated()
        let value = Counter.init()
        require add(value, 2) == 42 else => $abort("sum")
        require subtract(100, value) == 60 else => $abort("direction")
        require negate(value) == -40 else => $abort("negation")
        require value.value == 40 else => $abort("shared")
        """;

    private const string LhsNote = "Every binding must give Lhs a built-in numeric Type";
    private const string RhsNote = "Every binding must give Rhs outer owner Semantics, excluding string";

    [Fact]
    public void RecognizedDeclarationsHaveOneOutputAndSharedRequirement()
    {
        var c = MinimalEmissionTest.Analyze("()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(
            "Addable Subtractable Multipliable Dividable RemainderProvider LeftAddable LeftSubtractable LeftMultipliable LeftDividable LeftRemainderProvider Negatable",
            string.Join(' ', Enum.GetValues<KimiDeclarationId>().Where(static x => KimiLibraryCatalog.IsArithmeticContract(x))));
        for (var id = KimiDeclarationId.Addable; id <= KimiDeclarationId.Negatable; id++)
        {
            var contract = c.Library.GetSymbol(id)!.Contract!;
            Assert.Equal("Output", Assert.Single(contract.AssociatedTypes).Symbol.Name);
            var function = (FunctionKoto)Assert.Single(contract.Requirements).Symbol.Declaration;
            Assert.All(function.Parameters, x => Assert.Equal(SemanticsKind.Ref, x.Type.TypeOf(c)!.Semantics));
            Assert.Equal(id == KimiDeclarationId.Negatable ? 1 : 2, function.Parameters.Count);
        }
    }

    [Fact]
    public void GenericCallsPreserveOrdinaryLeftAndUnaryWitnesses()
        => ScalarEmissionTest.EmitFixture("ArithmeticContractExplicitCalls", Source, string.Empty);

    // SPEC 13.3.3: the eligibility condition is a closed cause, explained by the Note alone (DECISIONS BU-111, amended by G478). No
    // source reaches NotUserProvider: every struct or enum Self has outer owner Semantics, and the library's Wrapping and Loan declare no
    // arithmetic conformance.
    [Theory]
    [InlineData("Addable<ref{a}/i32>", "ref", "RhsNotOwner", RhsNote)]
    [InlineData("Addable<raw/i32>", "raw/i32", "RhsNotOwner", RhsNote)]
    [InlineData("Addable<string>", "string", "RhsNotOwner", RhsNote)]
    [InlineData("LeftAddable<bool>", "bool", "LhsNotNumeric", LhsNote)]
    [InlineData("LeftAddable<char>", "char", "LhsNotNumeric", LhsNote)]
    [InlineData("LeftAddable<()>", "()", "LhsNotNumeric", LhsNote)]
    public void IneligibleCounterpartsAreLanguageErrorsAtTheConformance(string contract, string type, string cause, string note)
    {
        var source = "struct Bad {origin a}\n    Self is " + contract + "\n    associate Output is i32\n()";
        var result = DiagnosticCorpus.Check(source);
        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
        var error = Assert.Single(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidArithmeticConformance_Kd));
        Assert.False(result.Accepted);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Contains(type, error.Message, StringComparison.Ordinal);
        Assert.Equal(new[] { "type", "contract", "cause" }, error.Reason!.Select(static x => x.Name));
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, cause), error.Reason![2]);
        Assert.Null(error.Label);
        Assert.Equal(note, error.Note);
        Assert.Equal("Self is " + contract, source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal("contract", Assert.Single(error.Related!).Role);
        Assert.DoesNotContain(result.Diagnostics, static x => x.Category == DiagnosticCategory.Unsupported);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("T is Sealed", false)]
    [InlineData("T is Owned and not string", false)]
    [InlineData("T is Sealed and not string", true)]
    [InlineData("T is PrimitiveInteger", true)]
    public void GenericCounterpartEligibilityMustBeEstablishedAtTheDefinition(string premise, bool proven)
    {
        var source = "struct Box<T>\n" + (premise.Length != 0 ? "    " + premise + "\n" : string.Empty) +
            "    Self is Addable<T>\n    associate Output is i32\n    public func added(self: ref/Self, right: ref/T) -> i32 => 1\n()";
        var result = DiagnosticCorpus.Check(source);
        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
        Assert.Equal(proven, result.Accepted);
        Assert.Equal(!proven, result.Diagnostics.Any(static x => x.Code == nameof(DiagnosticCode.InvalidArithmeticConformance_Kd)));
    }

    // SPEC 13.3.3 under an identity premise (`T is U`): the record names the Type the conformance binds Rhs to, as the conformance
    // writes it (R7-E3 E3c-1: the argument of the Contract instance it states, the Instance at the Contract's declaration), with the
    // Contract's declaration related.
    [Fact]
    public void AnIdentityPremiseKeepsTheConformancesCounterpart()
    {
        const string Program = "struct Box<T, U>\n    T is U\n    Self is Addable<T>\n    associate Output is i32\n    public func added(self: ref/Self, right: ref/T) -> i32 => 1\n()";
        var result = DiagnosticCorpus.Check(Program);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.InvalidArithmeticConformance_Kd), error.Code);
        Assert.Equal(new[] { "T", "Addable", "RhsNotOwner" }, error.Reason!.Select(static x => x.Value));
        Assert.Equal("Self is Addable<T>", Program.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal("contract", Assert.Single(error.Related!).Role);
    }

    [Fact]
    public void ConditionalEligibilityDoesNotRestrictTheUnconstrainedType()
    {
        const string Program = "struct Box<T>\n    Self is Addable<T> when T is PrimitiveInteger\n    associate Output is i32\n    public func added(self: ref/Self, right: ref/T) -> i32 => 1\nlet value = Box<string>.init()\n()";
        var result = DiagnosticCorpus.Check(Program);
        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
        Assert.True(result.Accepted);
    }

    [Fact]
    public void OuterOwnerCounterpartsMayRetainExternalBorrows()
    {
        const string Program = "struct Box {origin a}\n    Self is Addable<(ref{a}/i32, i32)>\n    associate Output is i32\n    public func added(self: ref/Self, right: ref/(ref{a}/i32, i32)) -> i32 => 1\n()";
        var result = DiagnosticCorpus.Check(Program);
        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
        Assert.True(result.Accepted);
    }

    // SPEC 13.3.3, 8.6.1, 8.6.3, 23.1.2 (G1141-B2): the eligibility check folds its failure into the conformance's own check, which goes on
    // to judge its requirements (R7-N6), and of a duplicated conformance the first declaration is verified while the later one is its
    // group's record. So the first clause reports its eligibility and its missing `added` beside the later clause's DuplicateBinding_Kd
    // (dd1), an eligible duplicate its missing `added` (dd1d), and an ineligible single clause its missing `added` too (dd1s). Each was
    // rejected with only the Duplicate or the eligibility record (Q13 class 4: independent records regained).
    [Theory]
    [InlineData("dd1", "    Self is Addable<string>\n    Self is Addable<string>\n", "InvalidArithmeticConformance_Kd 2:5 Self is Addable<string>, arithmetic Contract declaration | MissingContractImplementation_Kd 2:5 Self is Addable<string>,  | DuplicateBinding_Kd 3:5 Self is Addable<string>, first declaration")]
    [InlineData("dd1d", "    Self is Addable<i32>\n    Self is Addable<i32>\n", "MissingContractImplementation_Kd 2:5 Self is Addable<i32>,  | DuplicateBinding_Kd 3:5 Self is Addable<i32>, first declaration")]
    [InlineData("dd1s", "    Self is Addable<string>\n", "InvalidArithmeticConformance_Kd 2:5 Self is Addable<string>, arithmetic Contract declaration | MissingContractImplementation_Kd 2:5 Self is Addable<string>, ")]
    public void AConformancesOwnRequirementsAreJudgedBesideItsEligibilityAndDuplicate(string form, string clauses, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {string.Join(" | ", DiagnosticCorpus.LocatedRecords("struct Bad\n" + clauses + "    associate Output is i32\n\npublic func main() => ()\n"))}");

    [Fact]
    public void EligibilityDiagnosticsRetainTheirCauseInCliAndLsp()
    {
        const string Program = "struct Bad\n    Self is Addable<string>\n    associate Output is i32\n()";
        var path = Path.GetFullPath("arithmetic-contract.kimi");
        var c = MinimalEmissionTest.Analyze(Program, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);

        // G1141-B2 (SPEC 8.6.3, 23.1.2): the eligibility failure folds into the conformance's check, so Bad's missing `added` is reported
        // beside it.
        Assert.Equal(new[] { nameof(DiagnosticCode.InvalidArithmeticConformance_Kd), nameof(DiagnosticCode.MissingContractImplementation_Kd) }, result.Diagnostics.Select(static x => x.Code));
        var error = result.Diagnostics[0];
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("arithmetic-contract.kimi:2:5", console.Text, StringComparison.Ordinal);
        Assert.Contains("excluding string", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity], x => x.Code == error.Code);
            Assert.Equal(error.Code, sent.Code);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains("excluding string", sent.Message, StringComparison.Ordinal);
            // Embedded compiler sources have no editor URI; both client modes retain their location as text.
            Assert.Null(sent.RelatedInformation);
            Assert.Contains("compiler://Kimi/", sent.Message, StringComparison.Ordinal);

            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void AnOrdinarySameNamedContractDoesNotGainArithmeticEligibilityRules()
    {
        const string Program = "contract Addable<Rhs>\nstruct Example\n    Self is Addable<string>\n()";
        var result = DiagnosticCorpus.Check(Program);
        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
        Assert.True(result.Accepted);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmConformanceAndExplicitCallsReuseTheirStorage()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }
}
