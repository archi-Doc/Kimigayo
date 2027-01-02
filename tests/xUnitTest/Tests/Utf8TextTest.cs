// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>The operations on a view of a text (SPEC 22.9.5).</summary>
public class Utf8TextTest
{
    // SPEC 22.9.5, 13.4.1: two views are equal and ordered as the strings of their bytes are, by the operators and by a call over
    // Comparable, and no comparison allocates.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ViewsCompareAsTheirStringsDo()
    {
        const string Source = """
            func order<T is Comparable>(left: ref/T, right: ref/T) -> i32 => left.compare(right)
            let texts: [9 of string] = ["", "a", "a\0", "ab", "b", "é", "界", "a longer text, 1", "a longer text, 2"]
            for left in texts
                for right in texts
                    let a = Text.utf8(left)
                    let b = Text.utf8(right)
                    require (a == b) == (left == right) and (a != b) == (left != right) else => $abort("equality")
                    require (a < b) == (left < right) and (a >= b) == (left >= right) else => $abort("order")
                    require order(a, b) == order(left, right) else => $abort("call")
            """;
        NativeAllocationAudit.WriteFixture("Utf8TextCompared", Source, 0, 0, 0);
    }

    // SPEC 22.9.5, 4.9.3, 4.9.4: a view is a key, and a list of views can be sorted.
    [Fact]
    public void AViewIsAKeyAndIsSorted()
    {
        const string Source = """
            let line = "push"
            let other = "push"
            var counts: Dictionary<Text.Utf8Slice, i32> = [Text.utf8(line): 1]
            counts[Text.utf8(other)] += 1
            let words = ["pear", "apple", "fig"]
            var views: Array<Text.Utf8Slice> = []
            for word in words => views.append(Text.utf8(word))
            views.sort()
            Console.writeLine("\(counts.length) \(counts[Text.utf8(line)]) \(views[0]) \(views[1]) \(views[2])")
            """;
        ScalarEmissionTest.EmitFixture("Utf8TextKey", Source, "1 2 apple fig pear\n");
    }

    // SPEC 13.4, 22.9.5: a comparison takes two operands of one Type, so a view is compared with a view and not with a string. SPEC 15.6.2:
    // a stored key keeps its text lent.
    [Theory]
    [InlineData("viewOk", "let line = \"push\"\n_ = Text.utf8(line) == Text.utf8(\"push\")", "")]
    [InlineData("stringBad", "let line = \"push\"\n_ = Text.utf8(line) == \"push\"", "TypeMismatch_Kd: _ = Text.utf8(line) == \"push\"")]
    [InlineData("keyOk", Keyed + "_ = counts.length\n", "")]
    [InlineData("keyBad", Keyed + "_ = line@move\n_ = counts.length\n", "ComparisonLoanConflict_Kd: _ = line@move")]
    public void AViewIsComparedWithAViewAndKeepsItsText(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    private const string Keyed = "let line = Text.toString(\"push\")\nlet counts: Dictionary<Text.Utf8Slice, i32> = [Text.utf8(line): 1]\n";
}
