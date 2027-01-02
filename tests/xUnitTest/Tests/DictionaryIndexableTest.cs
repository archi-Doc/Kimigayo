// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class DictionaryIndexableTest
{
    [Fact]
    public void SubscriptsSelectTheSameSourceEntries()
    {
        const string Source = "var values = [1: 42]\nvalues[1] = 43\nrequire values[1] == 43 else => $abort(\"value\")";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var (sel, generated) = FunctionCodegenTest.GeneratedDefinitions(Source);
        Assert.Contains(LibrarySource.Declaration(sel.Library, "Dictionary.index"), generated);
        Assert.Contains(sel.Library.GetSymbol(KimiDeclarationId.DictionaryIndexUniq)!.Declaration, generated);
        ScalarEmissionTest.WriteFixture("DictionaryIndexableSubscript", CompilationTestHelper.WriteIr(c), string.Empty);
    }

    // SPEC 4.7, 4.7.1: a Dictionary takes a key of its key Type, so a range literal is a Range key, not a slice; only the
    // concrete sequences read a range as a slice.
    [Fact]
    public void ARangeLiteralIsAKeyOfARangeKeyedDictionary()
    {
        const string Source = """
            var spans: Dictionary<Range<i32, i32>, string> = [1..2: "a"]
            let key: Range<i32, i32> = 1..2
            Console.writeLine(spans[key])
            spans[1..2] = "b"
            Console.writeLine(spans[1..2])
            """;
        ScalarEmissionTest.EmitFixture("DictionaryIndexableRangeKey", Source, "a\nb\n");
    }

    [Fact]
    public void ARangeLiteralSelectsAUserRangeIndexable()
    {
        const string Source = """
            struct Spans
                Self is Indexable<Range<i32, i32>>
                associate Element is i32
                var value: i32
                public init(value: i32) => self.value = value
                public func index(self, key: ref/Range<i32, i32>) -> ref{self}/i32 => self.value@ref
            let spans = Spans.init(7)
            let key: Range<i32, i32> = 1..2
            require spans[key] == 7 and spans[1..2] == 7 else => $abort("range key")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("DictionaryIndexableUserRangeKey", Source, "ok\n");
    }

    [Fact]
    public void AReplacedKeyRebuildsTheSynthesizedIndexCall()
    {
        // The synthesized index call is cached per index expression; after an edit replaces the key it must name the new key,
        // which is bound once, instead of the detached old one.
        const string Prefix = "var values = [1: 42, 2: 43]\nlet k: i32 = 1\nlet j: i32 = 2\n";
        var c = MinimalEmissionTest.Analyze(Prefix + "let r = values[k]");
        var index = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.IndexKoto>().Single();
        Assert.NotNull(c.Binding.IndexerCall(index, false));
        var replacement = KotoTree.Walk(MinimalEmissionTest.Analyze(Prefix + "let r = values[j]").Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.IndexKoto>().Single().Right;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(index, index.Right, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Same(replacement, c.Binding.IndexerCall(index, false)!.ArgumentNodes[0]);
        Assert.Equal(BindingState.Resolved, replacement.StateOf());
    }

    [Fact]
    public void DirectEntriesPreserveStoredKeysAndSourceLoans()
    {
        const string Source = """
            var values = [1: "before", 2: "second"]
            Console.writeLine(values.index(1))
            values.indexUniq(1)@follow = "after"
            let found = values.index(1)
            Console.writeLine(found)
            for (key, value) in values => Console.writeLine(value)
            """;
        ScalarEmissionTest.EmitFixture("DictionaryIndexableDirect", Source, "before\nafter\nafter\nsecond\n");
    }

    [Theory]
    [InlineData("Shared", "let result = values.index(9)", 14)]
    [InlineData("Exclusive", "values.indexUniq(9)@follow = 3", 1)]
    public void MissingKeysReportTheActualCallAfterEarlierSuccessfulCalls(string name, string access, int column)
    {
        const string Prefix = "var values = [1: 42]\nrequire values.index(1) == 42 else => $abort(\"existing\")\nvalues.indexUniq(1)@follow = 43\n";
        ScalarEmissionTest.EmitFixture("DictionaryIndexableMissing" + name, Prefix + access, string.Empty, 1, $"Hello.kimi:4:{column}: abort KIMI_E_MISSING_KEY: Dictionary key was not found\n");
    }

    [Fact]
    public void GenericMissingKeysReportTheIndexInsideTheGenericBody()
    {
        const string Source = """
            func read<D is Indexable<K>, K>(values: ref/D, key: ref/K) -> ref{values}/D.Element
                return values[key]@ref
            var values = [1: 42]
            require read(values, 1) == 42 else => $abort("existing")
            require read(values, 9) == 0 else => $abort("unreachable")
            """;
        ScalarEmissionTest.EmitFixture("DictionaryIndexableGenericMissing", Source, string.Empty, 1, "Hello.kimi:2:12: abort KIMI_E_MISSING_KEY: Dictionary key was not found\n");
    }

    [Theory]
    [InlineData("let view = values.index(1)\nvalues.clear()\nrequire view == 42 else => $abort(\"view\")")]
    [InlineData("let view = values.indexUniq(1)\nvalues.indexUniq(1)@follow = 3\nrequire view == 42 else => $abort(\"view\")")]
    public void ReturnedReferencesRetainTheReceiverLoan(string use)
    {
        var c = MinimalEmissionTest.Analyze("var values = [1: 42]\n" + use);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.Contains(c.Problems, issue => issue.Code.IsLoanConflict());
    }

    // SPEC 7.7.4, 10.7: a written index requirement is an ordinary function value whose result is the returned reference.
    [Fact]
    public void IndexIsAnOrdinaryFunctionValue()
    {
        const string Use = "var d: Dictionary<i32, i32> = [1: 5]\nlet k: i32 = 1\n";
        ScalarEmissionTest.EmitFixture("DictionaryIndexableFunctionValue", Use + "let f: (a: ref/Dictionary<i32, i32>, b: ref/i32) -> ref{a and b}/i32 = Dictionary<i32, i32>.index\nrequire f(d@ref, k@ref) == 5 else => $abort(\"f\")", string.Empty);
        var c = MinimalEmissionTest.Analyze(Use + "let g: (ref/Dictionary<i32, i32>, ref/i32) -> i32 = Dictionary<i32, i32>.index");
        Assert.Contains(c.Binding.Issues, x => x.Code == Kimi.DiagnosticCode.TypeMismatch_Kd);
    }

    [Fact]
    public void DictionaryPublishesPlacesThroughGenericIndexableConstraints()
    {
        const string Source = """
            func read<D is Indexable<K>, K>(values: ref/D, key: ref/K) -> ref{values}/D.Element
                return values[key]@ref
            func slot<D is UniqIndexable<K>, K>(values: uniq/D, key: ref/K) -> uniq{values}/D.Element
                return values[key]@uniq
            var values = [1: "before"]
            Console.writeLine(read(values, 1@i32))
            slot(values@uniq, 1)@follow = "after"
            Console.writeLine(read(values, 1@i32))
            """;
        ScalarEmissionTest.EmitFixture("DictionaryIndexableGeneric", Source, "before\nafter\n");
    }

    // SPEC 4.9.4: tryGetUniq lends the value of an equal key exclusively, a value that is not Copy too, gives None for an absent key and an
    // empty Dictionary, moves no entry and allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void TryGetUniqLendsTheStoredValue()
    {
        const string Source = """
            var counts = ["a": 1, "b": 2]
            if counts.tryGetUniq("a") as count => count@follow += 1
            if counts.tryGetUniq("b") as count => count@follow = 10
            if counts.tryGetUniq("c") as count => count@follow = 99
            match counts.tryGetUniq("a")
                .Some(let count) => count@follow += 5
                .None => $abort("a")
            require counts["a"] == 7 and counts["b"] == 10 and counts.length == 2 else => $abort("counts")
            for (key, _) in counts => Console.writeLine(key)
            var empty: Dictionary<i32, i32> = [:]
            if empty.tryGetUniq(1) as other => $abort("empty")
            var lines = [1: "first", 2: "second"]
            require lines.tryGetUniq(2) as line else => $abort("line")
            let old = line@follow@exchange("changed")
            Console.writeLine(old)
            Console.writeLine(lines[2])
            """;
        NativeAllocationAudit.WriteFixture("DictionaryIndexableTryGetUniq", Source, 2, 2, NativeAllocationAudit.Bound.Any, "a\nb\nsecond\nchanged\n");
    }

    // SPEC 4.9.4, 15.4.2, 15.6.2, 15.3.5: the value lends the whole Dictionary and not the key: while it is used nothing else reads, changes
    // or ends the Dictionary, a shorter borrow does not go into it, and a `let` has no value to lend exclusively.
    [Theory]
    [InlineData("keyOk", "func found(map: uniq/Dictionary<string, i32>) -> Option<uniq{map}/i32>\n    let key = Text.toString(\"a\")\n    return map.tryGetUniq(key)\n" + Counts + "if found(counts@uniq) as count => count@follow += 1\n_ = counts[\"a\"]\n", "")]
    [InlineData("againOk", Counts + First + "first@follow += 1\nrequire counts.tryGetUniq(\"b\") as second else => $abort(\"b\")\nsecond@follow += 1\n_ = counts[\"a\"]\n", "")]
    [InlineData("absentOk", Counts + "if counts.tryGetUniq(\"c\") as count => count@follow += 1\nelse => _ = counts.tryInsert(\"c\", 1)\n", "")]
    [InlineData("genericOk", "func put<K is Equatable, V is Copy>(map: uniq/Dictionary<K, V>, key: K, value: V)\n    if map.tryGetUniq(key) as old => old@follow = value\n    else => _ = map.tryInsert(key@move, value)\n" + Counts + "put(counts@uniq, \"a\", 2)\n", "")]
    [InlineData("twoBad", Counts + First + "require counts.tryGetUniq(\"b\") as second else => $abort(\"b\")\nfirst@follow = second@follow\n", "ComparisonLoanConflict_Kd: require counts.tryGetUniq(\"b\") as second else => $abort(\"b\")")]
    [InlineData("insertBad", Counts + First + "_ = counts.tryInsert(\"c\", 2)\nfirst@follow += 1\n", "ComparisonLoanConflict_Kd: _ = counts.tryInsert(\"c\", 2)")]
    [InlineData("readBad", Counts + First + "let now = counts[\"b\"]\nfirst@follow = now\n", "ComparisonLoanConflict_Kd: let now = counts[\"b\"]")]
    [InlineData("endedBad", "var spare: i32 = 0\nvar held: uniq/i32 = spare@uniq\ndo\n    var counts = [\"a\": 1]\n    if counts.tryGetUniq(\"a\") as first => held = first@move\nheld@follow += 1\n", "ComparisonLoanConflict_Kd: var counts = [\"a\": 1]")]
    [InlineData("shorterBad", "let long = Text.toString(\"long\")\nvar names: Dictionary<i32, ref/string> = [1: long@ref]\ndo\n    let short = Text.toString(\"short\")\n    if names.tryGetUniq(1) as name => name@follow = short@ref\nConsole.writeLine(names[1])\n", "ComparisonLoanConflict_Kd: let short = Text.toString(\"short\")")]
    [InlineData("letBad", "let counts = [\"a\": 1]\nif counts.tryGetUniq(\"a\") as first => first@follow += 1\n", "InvalidAssignment_Kd: if counts.tryGetUniq(\"a\") as first => first@follow += 1")]
    public void AValueOfTryGetUniqLendsTheWholeDictionary(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    private const string Counts = "var counts = [\"a\": 1, \"b\": 2]\n";
    private const string First = "require counts.tryGetUniq(\"a\") as first else => $abort(\"a\")\n";
}
