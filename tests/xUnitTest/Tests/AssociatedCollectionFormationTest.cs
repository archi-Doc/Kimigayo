// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class AssociatedCollectionFormationTest
{
    // SPEC 15.3.7: the published element domain of the result S.Item(a, b) is a premise of f and an obligation of its calls
    // (AssociatedFormationTest.ACallProvesThePublishedFormationCondition), so f is valid with or without a clause.
    [Theory]
    [InlineData("origin a outlives b")]
    [InlineData("")]
    [InlineData("origin b outlives a")]
    public void SliceFamilyPublishesElementFormationDomain(string relation)
    {
        var source = "contract C\n    associate Item{origin a, origin b} is Slice<ref{a}/i32>{b}\nstruct S\n    Self is C\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n    " + relation + "\n    $abort(\"unused\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void SliceInputProvesItsElementFormationDomain()
    {
        const string source = "contract C\n    associate Item{origin a, origin b} is Slice<ref{a}/i32>{b}\nstruct S\n    Self is C\nfunc f(value: Slice<ref{origin a}/i32>{origin b}) -> S.Item{a, b} => value\nlet value = 7\nlet refs: [1 of ref/i32] = [value@ref]\nlet result = f(refs[..])\nrequire result[0] == 7 else => $abort(\"slice refs\")\nConsole.writeLine(\"slice refs\")";
        ScalarEmissionTest.EmitFixture("AssociatedCollectionSliceReferences", source, "slice refs\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SliceFamilyKeepsBackingLoan(bool conflict)
    {
        var source = "contract C\n    associate Item{origin a} is Slice<i32>{a}\nstruct S\n    Self is C\nfunc f(value: Slice<i32>{origin a}) -> S.Item{a} => value\nvar values: [2 of i32] = [7, 9]\nlet result = f(values[..])\n" + (conflict ? "values[0] = 11\n" : string.Empty) + "require result[1] == 9 else => $abort(\"slice\")\nConsole.writeLine(\"slice\")";
        Check("AssociatedCollectionSlice", source, "slice\n", conflict);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArrayFamilyKeepsElementLoan(bool conflict)
    {
        var source = "contract C\n    associate Item{origin a} is Array<ref{a}/i32>\nstruct S\n    Self is C\nfunc f(value: ref{origin a}/i32) -> S.Item{a}\n    var result: Array<ref{a}/i32> = []\n    result.append(value)\n    return result@move\nvar value = 7\nlet result = f(value@ref)\n" + (conflict ? "value = 9\n" : string.Empty) + "require result[0] == 7 else => $abort(\"array\")\nConsole.writeLine(\"array\")";
        Check("AssociatedCollectionArray", source, "array\n", conflict);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DictionaryFamilyKeepsValueLoan(bool conflict)
    {
        var source = "contract C\n    associate Item{origin a} is Dictionary<i32, ref{a}/i32>\nstruct S\n    Self is C\nfunc f(value: ref{origin a}/i32) -> S.Item{a}\n    var result: Dictionary<i32, ref{a}/i32> = [:]\n    _ = result.tryInsert(1, value)\n    return result@move\nvar value = 7\nlet result = f(value@ref)\n" + (conflict ? "value = 9\n" : string.Empty) + "require result[1] == 7 else => $abort(\"dictionary\")\nConsole.writeLine(\"dictionary\")";
        Check("AssociatedCollectionDictionary", source, "dictionary\n", conflict);
    }

    [Theory]
    [InlineData("Array<ref{a}/i32>")]
    [InlineData("Dictionary<i32, ref{a}/i32>")]
    [InlineData("Slice<i32>{a}")]
    public void BorrowedCollectionFormationRequiresContainedOrigins(string type)
    {
        foreach (var valid in new[] { false, true })
        {
            var source = "contract C\n    associate Item{origin a, origin b} for ref{b}/(" + type + ")\nstruct S\n    Self is C\n    associate Item{_, _} is i32\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n" + (valid ? "    origin a outlives b\n" : string.Empty) + "    return 42";
            var c = MinimalEmissionTest.Analyze(source);
            Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        }
    }

    private static void Check(string name, string source, string stdout, bool conflict)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(!conflict, c.Analysis.IsVerified);
        if (!conflict)
        {
            ScalarEmissionTest.EmitFixture(name, source, stdout);
        }
    }
}
