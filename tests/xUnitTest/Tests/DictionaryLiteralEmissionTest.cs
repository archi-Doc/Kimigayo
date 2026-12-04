// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class DictionaryLiteralEmissionTest
{
    [Theory]
    [InlineData("Inferred", "let entries = [1: 10, 2: 20]\nif entries.length == 2 and entries[1] == 10 and entries[2] == 20 => Console.writeLine(\"ok\")")]
    [InlineData("Strings", "let entries: Dictionary<i32, string> = [1: \"first\", 2: \"second\"]\nConsole.writeLine(entries[1])\nConsole.writeLine(entries[2])", "first\nsecond\n")]
    [InlineData("Order", "func key(value: i32) -> i32\n    Console.writeLine(\"key\")\n    return value\nfunc value() -> i32\n    Console.writeLine(\"value\")\n    return 1\nlet entries = [key(1): value(), key(2): value()]", "key\nvalue\nkey\nvalue\n")]
    // PLAN G1123 (a): an empty value waits for the value Type its siblings form (SPEC 4.3.1).
    [InlineData("EmptyValue", "let w = [1: [2], 2: []]\nrequire w[1].length == 1 and w[2].length == 0 else => $abort(\"dict\")\nConsole.writeLine(\"ok\")")]
    public void NonemptyLiteralsConstructEntriesInOrder(string name, string source, string expected = "ok\n")
        => ScalarEmissionTest.EmitFixture("DictionaryLiteral" + name, source, expected);

    [Theory]
    [InlineData("Computed", "i32", "1", "1 + 0")]
    [InlineData("SignedZero", "f64", "0.0", "-0.0")]
    [InlineData("NaN", "f64", "0.0 / 0.0", "0.0 / 0.0")]
    [InlineData("Tuple", "(i32, i32)", "(1, 2)", "(1, 2)")]
    public void RuntimeDuplicatesAbortBeforeTheValueAndLaterEntries(string name, string type, string first, string second)
    {
        var source = "func value() -> i32\n    Console.writeLine(\"value\")\n    return 1\n" +
            "let entries: Dictionary<" + type + ", i32> = [" + first + ": value(), " + second + ": value()]\nConsole.writeLine(\"bad\")";
        var column = source.LastIndexOf(second + ": value()", StringComparison.Ordinal) - source.LastIndexOf('\n', source.IndexOf("let entries", StringComparison.Ordinal));
        ScalarEmissionTest.EmitFixture(
            "DictionaryLiteralDuplicate" + name,
            source,
            "value\n",
            1,
            "Hello.kimi:4:" + column + ": abort KIMI_E_DUPLICATE_KEY: Dictionary literal contains an equivalent key\n");
    }

    // SPEC 12.4.3: a later entry's key is compared with the stored keys, each stored key the receiver, before its value is evaluated; the
    // first entry makes no equality call, as no key is inserted before it (PLAN G442 U1).
    [Theory]
    [InlineData("DictionaryLiteralEqualityOrder", "[Key.init(1, 1): value(), Key.init(2, 2): value()]", "value\nequals\nvalue\n")]
    [InlineData("DictionaryLiteralFirstEntryEquality", "[Key.init(1, 1): value()]", "value\n")]
    public void StoredKeyIsTheEqualityReceiverBeforeValueAcquisition(string name, string literal, string expected)
    {
        const string source = """
            struct Key
                Self is Equatable
                public let code: i32
                public let tag: i32
                public init(code: i32, tag: i32)
                    self.code = code
                    self.tag = tag
                public func equals(self: ref/Self, other: ref/Self) -> bool
                    require self.tag == 1 else => $abort("receiver")
                    Console.writeLine("equals")
                    return self.code == other.code
            func value() -> i32
                Console.writeLine("value")
                return 1

            """;
        ScalarEmissionTest.EmitFixture(name, source + "let entries = " + literal, expected);
    }

    // SPEC 12.4.3 (PLAN G442 U1): MIR looks no first key up, so a one-entry literal reaches no findEntry, nor the key's equality through it;
    // a second entry's lookup does.
    [Theory]
    [InlineData("let entries = [(1, 2): \"one\"]", false)]
    [InlineData("let entries = [(1, 2): \"one\", (2, 3): \"two\"]", true)]
    public void OnlyALaterEntryLooksItsKeyUp(string source, bool looked)
    {
        var (sel, generated) = FunctionCodegenTest.GeneratedDefinitions(source);
        Assert.Equal(looked, Array.IndexOf(generated, sel.Library.GetSymbol(KimiDeclarationId.DictionaryStorageFindEntry)!.Declaration) >= 0);
    }

    [Fact]
    public void ValuesAndKeysAreDestroyedOnceInReverseEntryOrder()
    {
        const string source = """
            struct Item
                Self is Equatable
                public let name: string
                public init(name: string) => self.name = name@move
                public func equals(self: ref/Self, other: ref/Self) -> bool => self.name == other.name
                drop => Console.writeLine(self.name)
            let entries = [Item.init("key1"): Item.init("value1"), Item.init("key2"): Item.init("value2")]
            """;
        ScalarEmissionTest.EmitFixture("DictionaryLiteralCleanup", source, "value2\nkey2\nvalue1\nkey1\n");
    }

    [Theory]
    [InlineData("Key", "(label key: do\n        return\n        exit to key 2\n    ): Item.init(\"bad\")", "first\nafter\n")]
    [InlineData("Value", "2: (label value: do\n        return\n        exit to value Item.init(\"bad\")\n    )", "first\nafter\n")]
    public void AbruptAcquisitionDestroysThePartialDictionary(string name, string entry, string expected)
    {
        var source = "struct Item\n    public let name: string\n    public init(name: string) => self.name = name@move\n    drop => Console.writeLine(self.name)\n" +
            "func run()\n    let entries: Dictionary<i32, Item> = [1: Item.init(\"first\"), " + entry + "]\nrun()\nConsole.writeLine(\"after\")";
        ScalarEmissionTest.EmitFixture("DictionaryLiteralReturn" + name, source, expected);
    }

    [Fact]
    public void GenericLiteralUsesConcreteWitnessAndStoredResult()
    {
        const string source = """
            func make<K, V>(key: K, value: V) -> Dictionary<K, V>
                K is Equatable
                K is Owned
                V is Owned
                return [key@move: value@move]
            let entries = make((1, 2), "ok")
            Console.writeLine(entries[(1, 2)])
            """;
        ScalarEmissionTest.EmitFixture("DictionaryLiteralGeneric", source, "ok\n");
    }

    [Fact]
    public void AReturnFromTheValueDestroysTheAcquiredKeyBeforeEarlierEntries()
    {
        const string source = """
            struct Item
                Self is Equatable
                public let name: string
                public init(name: string) => self.name = name@move
                public func equals(self: ref/Self, other: ref/Self) -> bool => self.name == other.name
                drop => Console.writeLine(self.name)
            func run()
                let entries: Dictionary<Item, Item> = [Item.init("old key"): Item.init("old value"), Item.init("new key"): (label value: do
                    return
                    exit to value Item.init("bad")
                )]
            run()
            Console.writeLine("after")
            """;
        ScalarEmissionTest.EmitFixture("DictionaryLiteralReturnOwnedKey", source, "new key\nold value\nold key\nafter\n");
    }

    [Fact]
    public void AcquiredInputsCannotBeMovedAgainAfterConstruction()
    {
        var c = MinimalEmissionTest.Analyze("let value = \"owned\"\nlet entries = [1: value@move]\nlet again = value@move");
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Contains(c.Problems, static x => x.Code == DiagnosticCode.MovedPlace_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void DependentLiteralStorageUsesTheOrdinaryConstructionPath()
    {
        var c = MinimalEmissionTest.Analyze("let value = 1\nlet entries = [1: value@ref]");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void RebindingAndReloadKeepLiteralGenerationStable()
    {
        const string source = "let entries = [(1, 2): \"ok\", (2, 3): \"two\"]\nConsole.writeLine(entries[(1, 2)])";
        var c = MinimalEmissionTest.Analyze(source);

        // The library reach of the literal's duplicate check in the checked set (SPEC 12.4.3; DECISIONS R4-M13a, R5-M27, R5-M124): MIR looks
        // each key after the first up through findEntry and fails itself (KIMI_E_DUPLICATE_KEY).
        var (sel, generated) = FunctionCodegenTest.GeneratedDefinitions(source);
        Assert.Contains(sel.Library.GetSymbol(KimiDeclarationId.DictionaryStorageFindEntry)!.Declaration, generated);
        var original = CompilationTestHelper.WriteIr(c);
        var loaded = CompilationTestHelper.Reload(c);
        Assert.True(loaded.Bind().IsComplete);
        loaded.Binding.CheckStartup(OutputKind.Application);
        Assert.True(loaded.Analyze().IsVerified);
        Assert.Equal(original, CompilationTestHelper.WriteIr(loaded));
        Assert.True(c.Bind().IsComplete);
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.True(c.Analyze().IsVerified);
        Assert.Equal(original, CompilationTestHelper.WriteIr(c));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("Unit", "let entries = [(): ()]", 64)]
    [InlineData("Bool", "let entries = [true: false, false: true]", 96)]
    [InlineData("Integers", "let entries = [1: 10, 2: 20, 3: 30, 4: 40]", 96)]
    public void LiteralConstructionAllocatesOnlyTheEntryBuffer(string name, string source, long bytes)
        => NativeAllocationAudit.WriteFixture("DictionaryLiteralCost" + name, source, 1, 1, bytes);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmLiteralCompilationAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("let entries = [(1, 2): \"one\", (2, 3): \"two\"]");
        Assert.True(c.Bind().IsComplete);
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.True(c.Analyze().IsVerified);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete || !c.Binding.CheckStartup(OutputKind.Application).IsComplete || !c.Analyze().IsVerified || !c.Generate(TextWriter.Null))
            {
                throw new InvalidOperationException("Dictionary literal compilation failed.");
            }
        }));
    }
}
