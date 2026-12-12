// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class Utf8TryWriteTest
{
    private const string Setup = "var bytes = [64 of 0@u8]\nvar buffer = Text.fixed(bytes@uniq)\nvar writer = Text.writer(buffer@uniq)\n";
    private const string Print = "match buffer.text()@move\n    .Ok(let text) => Console.writeLine(text)\n    .Err(_) => $abort(\"utf8\")\n";

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("Plain", "\"abc\"", "abc\n")]
    [InlineData("Empty", "\"\"", "\n")]
    [InlineData("Raw", "\"\"\"\\(42)\"\"\"", "\\(42)\n")]
    [InlineData("Embedded", "\"君=\\(42)!\\(true)\"", "君=42!true\n")]
    [InlineData("Unbounded", "\"\\(\"君\")=\\(Text.utf8(\"ab\"))\"", "君=ab\n")]
    public void RootWritesIntoExistingStorageWithoutAllocation(string name, string literal, string expected)
    {
        var source = Setup + "_ = $tryWrite(writer@uniq, " + literal + ")\n" + Print;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Analysis.IsVerified, string.Join("\n", c.Problems));
        NativeAllocationAudit.WriteFixture("Utf8TryWrite" + name, source, 0, 0, 0, expected);
    }

    // SPEC 22.10.1, 22.9.3, 22.10.5: after its first $tryWrite (failed on the fixed buffer, filling the heap buffer exactly), the adapter's
    // uses end, `clear` keeps the capacity and a new adapter writes from the start; neither buffer allocates for formatting (the Heap row
    // counts only Text.heap's own allocation).
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("Fixed", "var bytes = [4 of 0@u8]\nvar buffer = Text.fixed(bytes@uniq)", "ab\\(123)", false, 0, 0)]
    [InlineData("Heap", "var buffer = Text.heap(4)", "ab\\(12)", true, 1, 4)]
    public void AClearedBufferTakesANewAdapterWithoutAllocating(string name, string setup, string first, bool fits, int allocations, int bytes)
    {
        var source = setup + "\nvar writer = Text.writer(buffer@uniq)\nmatch $tryWrite(writer@uniq, \"" + first + "\")\n    .Ok(_) => " +
            (fits ? "()\n    .Err(_) => $abort(\"first\")" : "$abort(\"first\")\n    .Err(_) => ()") +
            "\nlet capacity = buffer.capacity\nbuffer.clear()\nrequire buffer.length == 0 and buffer.capacity == capacity else => $abort(\"clear\")\n" +
            "var next = Text.writer(buffer@uniq)\nmatch $tryWrite(next@uniq, \"\\(7)xyz\")\n    .Ok(_) => ()\n    .Err(_) => $abort(\"second\")\n" + Print;
        NativeAllocationAudit.WriteFixture("Utf8TryWriteCleared" + name, source, allocations, allocations, bytes, "7xyz\n");
    }

    // SPEC 22.10.1, 22.9.4: built-in formatting reserves the exact encoded length once, so a bool's body into a fixed buffer three
    // bytes long fails with BufferFull and commits nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ABoolLongerThanAFixedBufferCommitsNothing()
    {
        const string Source = """
            var bytes = [3 of 0@u8]
            var buffer = Text.fixed(bytes@uniq)
            var writer = Text.writer(buffer@uniq)
            match $tryWrite(writer@uniq, "\(true)")
                .Ok(_) => $abort("must fail")
                .Err(_) => ()
            require buffer.length == 0 else => $abort("committed")
            """;
        NativeAllocationAudit.WriteFixture("Utf8TryWriteBoolFull", Source, 0, 0, 0);
    }

    // SPEC 22.10.4, 15.1.5: the records keep their locations though the acquisition's Unit is a prepared input (DECISIONS R9-M37): a bare
    // writer's at the writer, a non-writer's at the $tryWrite.
    [Theory]
    [InlineData("writer", DiagnosticCode.ExclusiveBorrowRequired_Kd, "writer")]
    [InlineData("42", DiagnosticCode.TypeMismatch_Kd, "$tryWrite(42, \"x\")")]
    public void FirstOperandRequiresAnExclusiveWriter(string first, DiagnosticCode code, string at)
    {
        var c = MinimalEmissionTest.Analyze(Setup + "_ = $tryWrite(" + first + ", \"x\")");
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
        Assert.Contains((code.ToString(), at), CompilationTestHelper.BindingErrors(c).Select(static x => (x.Code, x.Text)));
    }

    // SPEC 22.10.4 (DECISIONS R7-M213, R9-M37): a $tryWrite's writer is each call's prepared input, no node: its writes and status take it
    // at position 0, of their pins' one Type (the writer's borrow), and its acquisition, `write<T>` at T = (), takes Unit at 1, its one
    // node the written writer.
    [Fact]
    public void ATryWritesWriterIsEachCallsPreparedInput()
    {
        var c = CompilationTestHelper.BindSuccess("func f(w: uniq/Utf8Writer) -> Result<(), BufferFull> => $tryWrite(w, \"a\\(1)\")\n");
        var root = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MacroKoto>().Single();
        var formatting = HirTables.PlanOf(root).Formatting!;
        InvocationKoto[] calls = [formatting.Acquisition!, .. formatting.Writes, formatting.Outcome];
        Assert.Equal([1, 0, 0, 0], calls.Select(x => c.Binding.CallOf(x)!.Prepared));
        Assert.Equal([1, 1, 1, 0], calls.Select(static x => x.ArgumentNodes.Count));
        Assert.Same(((InvocationKoto)root.Operand).ArgumentNodes[0], calls[0].ArgumentNodes[0]);
        Assert.All(calls, x => Assert.Null(c.Binding.CallOf(x)!.ArgumentOperations[c.Binding.CallOf(x)!.Prepared].Source));
        Assert.Same(BoundType.Unit, HirTables.CallStorage(calls[0])!.Pin!.Value.PreparedType);
        Assert.Single(calls[1..].Select(static x => HirTables.CallStorage(x)!.Pin!.Value.PreparedType).Distinct());
    }

    [Theory]
    [InlineData("buffer.length")]
    [InlineData("bytes[0]")]
    [InlineData("label read: do\n    _ = writer.status()\n    exit to read 1@i32\n")]
    public void RootBorrowIsActiveBeforeTheFirstEmbeddedExpression(string expression)
    {
        var c = MinimalEmissionTest.Analyze(Setup + "_ = $tryWrite(writer@uniq, \"\\(" + expression + ")\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void FailureSkipsLaterEvaluationAndRetainsTheWrittenPrefix()
    {
        const string Source = """
            func next() -> i32
                $abort("must not evaluate")
            var bytes = [3 of 0@u8]
            var buffer = Text.fixed(bytes@uniq)
            var writer = Text.writer(buffer@uniq)
            match $tryWrite(writer@uniq, "a\(1234)\(next())")
                .Ok(_) => $abort("expected full")
                .Err(_) => ()
            _ = $tryWrite(writer@uniq, "\(next())")
            """;
        NativeAllocationAudit.WriteFixture("Utf8TryWriteFailure", Source + "\n" + Print, 0, 0, 0, "a\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void BorrowedWriterAndUserFormatterReuseTheSameRoot()
    {
        const string Prefix = """
            struct Value
                Self is Utf8Format
                public init() => ()
                public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>
                    return $tryWrite(writer, "v=\(42)")
            func append<T>(writer: uniq/Utf8Writer, value: ref/T) -> Result<(), BufferFull>
                T is Utf8Format
                return $tryWrite(writer, "[\(value)]")
            """;
        NativeAllocationAudit.WriteFixture("Utf8TryWriteNested", Prefix + "\n" + Setup + "_ = append(writer@uniq, Value.init())\n" + Print, 0, 0, 0, "[v=42]\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void EmbeddedReturnTargetsTheOriginalFunction()
    {
        const string Source = """
            func append(writer: uniq/Utf8Writer) -> i32
                _ = $tryWrite(writer, "prefix\(do => return 7)suffix")
                return 9
            var bytes = [64 of 0@u8]
            var buffer = Text.fixed(bytes@uniq)
            var writer = Text.writer(buffer@uniq)
            require append(writer@uniq) == 7 else => $abort("return target")
            """;
        NativeAllocationAudit.WriteFixture("Utf8TryWriteReturn", Source + "\n" + Print, 0, 0, 0, "prefix\n");
    }

    [Fact]
    public void FirstOperandCanTransferControlWithoutAcquiringAWriter()
    {
        const string Source = """
            func run() -> i32
                _ = $tryWrite(do => return 7, "\(42)")
            require run() == 7 else => $abort("first operand")
            """;
        ScalarEmissionTest.EmitFixture("Utf8TryWriteFirstNever", Source, string.Empty);
    }

    [Fact]
    public void DirectWriteWarningIsIndependentOfDiscardWarning()
    {
        var c = MinimalEmissionTest.Analyze(Setup + "(writer@uniq).write(\"\\(42)\")");
        var warnings = CompilationTestHelper.BindingWarnings(c);
        Assert.Contains(warnings, x => x.Code == nameof(DiagnosticCode.OwningWriteArgument_Kd));
        Assert.Equal(2, warnings.Length);
    }

    // DIAGNOSTICS §4.3: a warning whose check rests on a Binding failure records nothing, so a write whose interpolated argument failed
    // has its failure and no owning write warning (HIR lint row 5).
    [Fact]
    public void AFailedWriteArgumentHasNoOwningWriteWarning()
    {
        var c = MinimalEmissionTest.Analyze(Setup + "(writer@uniq).write(\"\\(missing)\")");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.DoesNotContain(CompilationTestHelper.BindingWarnings(c), static x => x.Code == nameof(DiagnosticCode.OwningWriteArgument_Kd));
        Assert.Contains(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("Exit", "label work: do", "exit to work 7")]
    [InlineData("Yield", "label work: if true", "yield to work 7")]
    public void EmbeddedTransferKeepsItsEnclosingTarget(string name, string boundary, string transfer)
    {
        var source = Setup + "let value: i32 = " + boundary + "\n    _ = $tryWrite(writer@uniq, \"a\\(do => " + transfer + ")b\")\n    " + transfer +
            (name == "Yield" ? "\nelse => 9" : string.Empty) + "\nrequire value == 7 else => $abort(\"target\")\n" + Print;
        NativeAllocationAudit.WriteFixture("Utf8TryWrite" + name, source, 0, 0, 0, "a\n");
    }

    [Theory]
    [InlineData("let literal = \"x\"\n_ = $tryWrite(writer@uniq, literal)")]
    [InlineData("_ = $tryWrite(writer@uniq, (\"x\"))")]
    [InlineData("_ = $tryWrite(writer@uniq, \"x\",)")]
    public void SecondOperandMustBeLiteralSyntax(string use)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, Setup + use);
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == nameof(DiagnosticCode.ExpectedSyntax_Kd));
    }

    // A Never writer operand, which acquires no writer, still binds its writes (PLAN G410's invalid twin).
    [Theory]
    [InlineData("writer@uniq")]
    [InlineData("$abort(\"w\")")]
    public void DeadEmbeddedValuesStillRequireFormattingConformance(string first)
    {
        var c = MinimalEmissionTest.Analyze("struct Missing\n    public init() => ()\n" + Setup + "_ = $tryWrite(" + first + ", \"large\\(Missing.init())\")");
        Assert.False(c.Binding.Result.IsComplete);
    }

    // SPEC 15.6.4 (H3b T30, F15): the acquired writer keeps the direct Loans naming its own target past layer 1, so the MIR rejects this
    // valid program by the SPEC's letter (at the ends of `bytes` and `buffer` and at `buffer.text()`) and generation refuses it; the old
    // analysis accepted it, and the fixture's native audit ran it with no allocation ("acquire\n42true\n"). A refused program has no run
    // to audit, so the audit and the Allocation purpose wait with it. H5's (e) list (the owner, 2026-11-03, 「推奨どおり」, board O-1):
    // PLAN G148 (2), GXS adopted with its extension, restores the acceptance and re-points this test back to its zero-allocation audit.
    // Raw C plan B1b (SPEC 15.6, S2-h4): Utf8Writer's raw Fields (`destination`, `dispatch`) no longer untie, so the
    // records at the ends of `bytes` and `buffer` go; the program stays rejected at `buffer.text()` (a counted record difference, Q13).
    [Fact]
    public void BorrowedWriterExpressionEvaluatesOnce()
    {
        const string Prefix = """
            func acquire(writer: uniq/Utf8Writer) -> uniq/Utf8Writer{r} during writer
                origin r.target == writer.target
                Console.writeLine("acquire")
                return writer
            """;
        var source = Prefix + "\n" + Setup + "_ = $tryWrite(acquire(writer@uniq), \"\\(42)\\(true)\")\n" + Print;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        Assert.False(c.Accepts);
        MirTargetSide.Check(c, (DiagnosticCode.ComparisonLoanConflict_Kd, MirTargetSide.At("match buffer.text()", "buffer")));
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RootPreservesOuterPendingLiteralAndCapacityHint()
    {
        const string Source = """
            struct Value
                Self is Utf8Format
                public init() => ()
                public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>
                    return $tryWrite(writer, "x\(1@i8)")
            let value = Value.init()
            let text = "prefix\(value)tail"
            Console.writeLine(text)
            """;
        NativeAllocationAudit.WriteFixture("Utf8TryWriteHint", Source, 2, 2, 33, "prefixx1tail\n");
    }
}
