// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ContainerFragmentBindingTest
{
    [Theory]
    [InlineData("group S\nstruct S")]
    [InlineData("struct S\ngroup S")]
    [InlineData("public group G\nprivate group G")]
    [InlineData("internal struct S\nstruct S")]
    [InlineData("open struct S\nstruct S")]
    [InlineData("struct S\nopen struct S")]
    [InlineData("contract C\ncontract C")]
    [InlineData("group C\ncontract C")]
    [InlineData("contract C\nrootgroup C")]
    [InlineData("struct G\nrootgroup G.Child")]
    [InlineData("rootgroup G.Child\nstruct G")]
    [InlineData("group G\npublic rootgroup G")]
    [InlineData("public rootgroup G\ngroup G")]
    [InlineData("rootgroup G\npublic group G\ngroup G")]
    [InlineData("enum E\n    A\nenum E\n    B")]
    [InlineData("open struct B\nstruct S: B\nstruct S: B")]
    [InlineData("open struct B\nopen struct C\nstruct S: B\nstruct S: C")]
    public void IncompatibleFragmentsAreDeclarationErrors(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Duplicate);
    }

    [Theory]
    [InlineData("group G\nprivate group G")]
    [InlineData("private struct S\nstruct S")]
    [InlineData("public group G\npublic group G")]
    [InlineData("open struct S\nopen struct S")]
    [InlineData("public rootgroup G\nrootgroup G")]
    [InlineData("rootgroup G\nrootgroup G")]
    public void MatchingHeadersMerge(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Single(c.Kotonoha.RootKoto.NestedContainers);
    }

    // SPEC 6.1.2, 8.2.1: one fragment supplies the shared Constraints and Origin clauses, by its header, its body or both; a count, so excluded
    // fragments give none (SPEC 19.4).
    [Theory]
    [InlineData("struct S<T is Comparable>\nstruct S<T>\n    public func one(self: ref/Self) -> i32 => 1", true)]
    [InlineData("struct S<T>\nstruct S<T is Copy>", true)]
    [InlineData("contract C\n    associate Item\nstruct S<T is C>\n    T.(C).Item is Copy\nstruct S<T>", true)]
    [InlineData("#if false\n    struct S<T is Copy>\n    struct S<T is Owned>", true)]
    [InlineData("struct S<T is Copy>\nstruct S<T is Copy>", false)]
    [InlineData("contract C\n    associate Item\nstruct S<T is C>\nstruct S<T>\n    T.(C).Item is Copy", false)]
    [InlineData("struct S<T> {origin a, origin b}\n    a outlives b\nstruct S<T is Copy and Owned> {origin a, origin b}", false)]
    [InlineData("struct S<T is Copy> {origin a, origin b}\nstruct S<T> {origin a, origin b}\n    a outlives b", false)]
    public void OneFragmentSuppliesTheConstraintsByHeaderOrBody(string source, bool valid)
        => Assert.Equal(valid ? [] : ["DuplicateTypeConstraintDefinition_Kd"], DiagnosticCorpus.Check(source + "\nConsole.writeLine(\"ok\")\n").Diagnostics.Select(static x => x.Code));

    // SPEC 6.1.2, 8.2.1: each clause resolves in its own document, so a misplaced one names the slot of its own fragment's header, and there it is accepted.
    [Theory]
    [InlineData("struct Box<T>\n    public let t: T\n    public init(t: T) => self.t = t@move", "alias Deep\ngroup Deep\n    public contract Small\nstruct Box<T>\n    T is Small\n    public func one(self: ref/Self) -> i32 => 1", false)]
    [InlineData("struct Box<T>\n    public let t: T\n    public init(t: T) => self.t = t@move", "alias Deep\ngroup Deep\n    public contract Small\nstruct Box<T is Small>\n    public func one(self: ref/Self) -> i32 => 1", true)]
    [InlineData("struct Box<T>\n    public func one(self: ref/Self) -> i32 => 1", "struct Box<T>\n    T is Owned\n    public let t: T\n    public init(t: T) => self.t = t@move", false)]
    public void AMisplacedConstraintNamesTheSlotOfItsOwnFragment(string first, string second, bool valid)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare("x86_64-pc-windows-msvc"));
        c.Kotonoha.AddSource(new SourceDocument("first.kimi", first + "\nConsole.writeLine(\"ok\")\n"));
        c.Kotonoha.AddSource(new SourceDocument("second.kimi", second));
        _ = c.Bind();
        var records = c.Diagnostics.Finalize(DiagnosticPartition.Input, DiagnosticPartition.Emission).Diagnostics;
        if (valid)
        {
            Assert.Empty(records);
            return;
        }

        var record = Assert.Single(records);
        Assert.Equal(nameof(DiagnosticCode.MisplacedSyntax_Kd), record.Code);
        var slot = Assert.Single(record.Related ?? []);
        Assert.Equal((record.Source, new SourceSpan(second.IndexOf("T>", StringComparison.Ordinal), 1)), (slot.Source, slot.Span));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OmittedBaseSharesTheSingleDefiningFragment(bool baseFirst)
    {
        const string Prefix = "open struct B\n    public func value() -> i32 => 7\n";
        var c = MinimalEmissionTest.Analyze(Prefix + (baseFirst ? "struct S: B\nstruct S\n" : "struct S\nstruct S: B\n") + "func use() -> i32 => S.value()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var derived = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        Assert.Single(derived.Bases);
        Assert.True(c.Bind().IsComplete);
    }

    // SPEC 6.1.1 (PLAN G3503): a group has the access that its fragments state, a `group` and a `rootgroup` with an access word; a `rootgroup`
    // without one states none, for the last group of its path as for the others: in one document and in two, in either order.
    [Theory]
    [InlineData("public group G\n", "public rootgroup G.Child\n    public struct Value\n")]
    [InlineData("public group G\n    public group Child\n", "rootgroup G.Child\n    public struct Value\n")]
    [InlineData("public group G\npublic rootgroup G.Child\n", "rootgroup G.Child\n    public struct Value\n")]
    public void ExplicitGroupControlsSynthesizedPathAccessibility(string stated, string path)
    {
        const string Use = "public group Api\n    public func use(x: G.Child.Value) => ()\n";
        string[][] programs = [[stated + path + Use], [path + stated + Use], [stated, path + Use], [path, stated + Use]];
        foreach (var documents in programs)
        {
            var c = Compilation.CreateForTest();
            Assert.True(c.Prepare(TargetProfile.Windows.Target));
            for (var i = 0; i < documents.Length; i++)
            {
                c.Kotonoha.AddSource(new SourceDocument($"{i}.kimi", documents[i]));
            }

            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            var group = c.Kotonoha.RootKoto.NestedContainers.Single(static x => x.Name == "G");
            Assert.Equal(ModifierKind.Public, group.Modifier);
            Assert.Equal(ModifierKind.Public, Assert.Single(group.NestedContainers).Modifier);
        }
    }

    // SPEC 6.1.1, 6.1.2: where no fragment states an access the group is private; a path without one still has its Attributes judged.
    [Theory]
    [InlineData("public group G\nrootgroup G.Child\n    public struct Value\npublic group Api\n    public func use(x: G.Child.Value) => ()", "InaccessibleBinding_Kd: public func use(x: G.Child.Value) => ()")]
    [InlineData("public group G\n#Test\nrootgroup G", "InvalidTestDefinition_Kd: #Test")]
    [InlineData("#Test\nrootgroup G\npublic group G", "InvalidTestDefinition_Kd: #Test")]
    public void APathWithoutAnAccessWordStatesNone(string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines("path", source + "\n()", records);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BaseUsesItsDefiningSourceEnvironmentAfterReload(bool baseFirst)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("types.kimi", "group Left\n    public open struct B\n        public func value() -> i32 => 7\ngroup Right\n    public open struct B\n        public func value() -> string => \"wrong\""));
        var withBase = new SourceDocument("base.kimi", "alias Left\nstruct S: B");
        var withoutBase = new SourceDocument("other.kimi", "alias Right\nstruct S\nfunc use() -> i32 => S.value()");
        c.Kotonoha.AddSource(baseFirst ? withBase : withoutBase);
        c.Kotonoha.AddSource(baseFirst ? withoutBase : withBase);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete, MinimalEmissionTest.Describe(restored));
        Assert.True(restored.Bind().IsComplete);
    }

    // SPEC 6.2.1 (DECISIONS R5-M176): a struct's Fields in two documents follow the documents' logical names, whatever order one
    // AddSources call gives them in (the SPEC example: a.kimi's Field first).
    [Fact]
    public void FieldsFollowTheLogicalDeclarationOrder()
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        var second = new SourceDocument("b.kimi", "struct Config\n    var second: i32 = 2");
        c.Kotonoha.AddSources([second, new SourceDocument("a.kimi", "struct Config\n    var first: i32 = 1")]);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var config = c.Kotonoha.RootKoto.NestedContainers.Single(static x => x.Name == "Config");
        Assert.Equal(["first", "second"], config.SymbolOf()!.Adt!.Fields.Select(static x => x.NameKoto.IdentifierName));
    }

    [Theory]
    [InlineData("public group G", "group G")]
    [InlineData("contract C", "contract C")]
    [InlineData("open struct B\nstruct S: B", "struct S: B")]
    public void ReloadRetainsConflictingFragmentDiagnostics(string first, string second)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("first.kimi", first));
        Assert.True(c.Bind().IsComplete);
        c.Kotonoha.AddSource(new SourceDocument("second.kimi", second));
        Assert.False(c.Bind().IsComplete);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Contains(restored.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Duplicate);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmMergedBindingAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("open struct B\n    public func value() -> i32 => 7\nstruct S: B\nstruct S\nfunc use() -> i32 => S.value()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Merged declaration Binding failed.");
            }
        }));
    }
}
