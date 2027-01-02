// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Numerics;
using Xunit;

namespace XunitTest;

/// <summary>What a text is taken apart into and put together from: the operations on a view (SPEC 22.9.5) and <c>Text.join</c>
/// (SPEC 22.9.2).</summary>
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

    // SPEC 22.9.5: split gives one part more than the text has occurrences of the separator, found from the start without overlap, the empty
    // ones included; U+00A9 ends with the byte that ends `é`, and is not in it.
    [Fact]
    public void SplitGivesThePartsBetweenTheSeparators()
    {
        const string Source = """
            func show(text: ref/string, separator: ref/string)
                let parts = Text.utf8(text).split(at: separator)
                Console.writeLine("\(parts.length) [\(Text.join(parts[..], with: "]["))]")
            show("12, 7,30", ",")
            show("", ",")
            show(",", ",")
            show(",a,,b,", ",")
            show("no separator", ",")
            show("aaaaa", "aa")
            show("a\r\nb\r\n\r\nc", "\r\n")
            show("東京、大阪、京都", "、")
            show("é", "\u(A9)")
            show("ab", "abc")
            show("ab", "ab")
            """;
        ScalarEmissionTest.EmitFixture(
            "Utf8TextSplit", Source, "3 [12][ 7][30]\n1 []\n2 [][]\n5 [][a][][b][]\n1 [no separator]\n3 [][][a]\n4 [a][b][][c]\n3 [東京][大阪][京都]\n1 [é]\n1 [ab]\n2 [][]\n");
    }

    // SPEC 22.9.5, 4.9.8: split allocates its Array alone, which grows from 4 parts of 16 bytes to 8.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("None", "", 1, 1, 64)]
    [InlineData("Four", "a,b,c,d", 4, 1, 64)]
    [InlineData("Five", "a,b,c,d,", 5, 2, 192)]
    public void SplitAllocatesItsArrayAlone(string name, string text, int parts, int allocations, int bytes)
        => NativeAllocationAudit.WriteFixture(
            "Utf8TextSplit" + name, "let text = \"" + text + "\"\nrequire Text.utf8(text).split(at: \",\").length == " + parts + " else => $abort(\"parts\")", allocations, allocations, bytes);

    // SPEC 22.9.5, 22.5.1: an empty separator Aborts at the call of split.
    [Fact]
    public void AnEmptySeparatorAbortsAtTheCall()
        => ScalarEmissionTest.EmitFixture("Utf8TextSplitEmpty", "let text = \"ab\"\n_ = Text.utf8(text).split(at: \"\")", string.Empty, 1, "Hello.kimi:2:5: abort KIMI_E_ABORT: Empty separator\n");

    // SPEC 22.9.5: join puts together what split takes apart.
    [Fact]
    public void JoinUndoesSplit()
    {
        const string Source = """
            for text in ["", ",", ",,", "a,b", ",a,,b,", "aaa", "東京、大阪", "a\r\nb\n"]
                for mark in [",", "a", "aa", "、", "\r\n", "\n"]
                    let parts = Text.utf8(text).split(at: mark)
                    require Text.join(parts[..], with: mark) == text else => $abort("law")
            """;
        ScalarEmissionTest.EmitFixture("Utf8TextLaw", Source, string.Empty);
    }

    // SPEC 22.9.5: trimmed takes off each of the 25 characters of the list at both ends and none within the text, and allocates nothing; the
    // characters beside them in Unicode's order, U+200B and U+FEFF among them, stay.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void TrimmedTakesOffTheWhiteSpaceOfTheList()
    {
        int[] spaces = [9, 10, 11, 12, 13, 0x20, 0x85, 0xA0, 0x1680, .. Enumerable.Range(0x2000, 11), 0x2028, 0x2029, 0x202F, 0x205F, 0x3000];
        int[] others = [8, 14, 0x21, 0x84, 0x86, 0x9F, 0xA1, 0x167F, 0x1681, 0x1FFF, 0x200B, 0x2027, 0x202A, 0x202E, 0x2030, 0x205E, 0x2060, 0x2FFF, 0x3001, 0xFEFF, 0x1F600];
        Assert.Equal(25, spaces.Length);
        var all = string.Concat(spaces.Select(Escape));
        var source = $$"""
            let spaced: [{{spaces.Length}} of string] = [{{string.Join(", ", spaces.Select(static x => $"\"{Escape(x)}é{Escape(x)}é{Escape(x)}{Escape(x)}\""))}}]
            let whole: [{{spaces.Length}} of string] = [{{string.Join(", ", spaces.Select(static x => $"\"é{Escape(x)}é\""))}}]
            for index in 0..{{spaces.Length}}
                require Text.utf8(spaced[index]).trimmed() == Text.utf8(whole[index]) else => $abort("space")
            let kept: [{{others.Length}} of string] = [{{string.Join(", ", others.Select(static x => $"\"{Escape(x)}a{Escape(x)}\""))}}]
            for text in kept
                require Text.utf8(text).trimmed() == Text.utf8(text) else => $abort("other")
            require Text.utf8("").trimmed().length == 0 and Text.utf8("{{all}}").trimmed().length == 0 else => $abort("empty")
            require Text.utf8("{{all}}a b{{all}}").trimmed() == Text.utf8("a b") else => $abort("all")
            """;
        NativeAllocationAudit.WriteFixture("Utf8TextTrimmed", source, 0, 0, 0);

        static string Escape(int scalar) => $"\\u({scalar:X})";
    }

    // SPEC 22.9.5: no other character of one to three bytes is white space: of all of them trimmed takes off 25.
    [Fact]
    public void TwentyFiveCharactersAreWhiteSpace()
    {
        const string Source = """
            func spaces(bytes: Slice<u8>) -> i32
                match Text.validateUtf8(bytes)
                    .Ok(let text) => return if text.trimmed().length == 0 => 1 else => 0
                    .Err(_) => return 0
            var bytes = [3 of 0@u8]
            var count = 0
            for first in 0..256
                bytes[0] = first@u8
                count += spaces(bytes[..1])
                for second in 128..192
                    bytes[1] = second@u8
                    count += spaces(bytes[..2])
                    for third in 128..192
                        bytes[2] = third@u8
                        count += spaces(bytes[..3])
            Console.writeLine("\(count)")
            """;
        ScalarEmissionTest.EmitFixture("Utf8TextWhiteSpace", Source, "25\n");
    }

    // SPEC 22.9.5: tryParse gives the lowest and the highest value of each integer Type and None for the numbers beside them, without an
    // allocation.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void TryParseReadsTheValuesOfEachIntegerType()
    {
        var source = Spelled;
        foreach (var (signed, bits, types) in new[] { (true, 8, "i8"), (false, 8, "u8"), (true, 16, "i16"), (false, 16, "u16"), (true, 32, "i32"), (false, 32, "u32"), (true, 64, "i64 isize"), (false, 64, "u64 usize"), (true, 128, "i128"), (false, 128, "u128") })
        {
            var (least, most) = signed ? (-BigInteger.Pow(2, bits - 1), BigInteger.Pow(2, bits - 1) - 1) : (BigInteger.Zero, BigInteger.Pow(2, bits) - 1);
            foreach (var type in types.Split(' '))
            {
                source += string.Create(CultureInfo.InvariantCulture, $"require spells<{type}>(\"{least}\", {least}) and spells<{type}>(\"{most}\", {most}) and spells<{type}>(\"+000{most}\", {most}) else => $abort(\"{type} within\")\n");
                source += string.Create(CultureInfo.InvariantCulture, $"require fails<{type}>(\"{least - 1}\") and fails<{type}>(\"{most + 1}\") and fails<{type}>(\"{most}0\") and fails<{type}>(\"{new string('9', 39)}\") else => $abort(\"{type} beyond\")\n");
            }
        }

        NativeAllocationAudit.WriteFixture("Utf8TextParsedRanges", source, 0, 0, 0);
    }

    // SPEC 22.9.5, 12.3.2: the whole text is an optional sign and then decimal digits; leading zeros are digits, and `-0` is zero in an
    // unsigned Type too.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void TryParseReadsASignAndDecimalDigitsAlone()
    {
        const string Source = Spelled + """
            require spells<i32>("0", 0) and spells<i32>("-0", 0) and spells<i32>("+5", 5) and spells<i32>("-5", -5) and spells<i32>("007", 7) else => $abort("signed")
            require spells<u8>("-0", 0) and spells<u8>("-000", 0) and spells<u8>("+0", 0) and fails<u8>("-1") else => $abort("unsigned")
            let others: [18 of string] = ["", "-", "+", " 1", "1 ", "1_0", "0x1", "1.0", "1e3", "--1", "+-1", "-+1", "1-", "a", "1a", "/", ":", "１"]
            for other in others
                require fails<i32>(other) and fails<u128>(other) else => $abort("other")
            let small: Option<u8> = Text.utf8("200").tryParse()
            require small as number else => $abort("expected")
            require number == 200 else => $abort("number")
            """;
        NativeAllocationAudit.WriteFixture("Utf8TextParsedForms", Source, 0, 0, 0);
    }

    private const string Spelled = """
        func spells<T is PrimitiveInteger>(text: ref/string, value: T) -> bool
            return if Text.utf8(text).tryParse<T>() as number => number == value else => false
        func fails<T is PrimitiveInteger>(text: ref/string) -> bool
            match Text.utf8(text).tryParse<T>()
                .Some(_) => return false
                .None => return true

        """;

    // SPEC 22.9.2: join formats each part once, in order, with the separator between each two; a part is a value or a borrow of one.
    [Fact]
    public void JoinFormatsEachPartOnceInOrder()
    {
        const string Source = """
            group State
                public var formatted: i32 = 0
            struct Point
                Self is Utf8Format
                let x: i32
                public init(x: i32) => self.x = x
                public func format(self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>
                    State.formatted += 1
                    return $tryWrite(writer, "(\(self.x), \(State.formatted))")
            let names = ["pear", "apple", ""]
            Console.writeLine("[\(Text.join(names[..0], with: ", "))]")
            Console.writeLine(Text.join(names[..1], with: ", "))
            Console.writeLine(Text.join(names[..], with: " and "))
            Console.writeLine(Text.join(names[..2], with: ""))
            Console.writeLine(Text.join([2, 4, 6][..], with: ", "))
            Console.writeLine(Text.join([Point.init(7), Point.init(8), Point.init(9)][..], with: "、"))
            var chosen: Array<ref/string> = []
            for name in names
                if name > "b" => chosen.append(name@ref)
            chosen.append(names[1]@ref)
            Console.writeLine(Text.join(chosen[..], with: "+"))
            let views = [Text.utf8(names[0]), Text.utf8(names[1])]
            Console.writeLine(Text.join(views[..], with: "; "))
            """;
        ScalarEmissionTest.EmitFixture("Utf8TextJoined", Source, "[]\npear\npear and apple and \npearapple\n2, 4, 6\n(7, 1)、(8, 2)、(9, 3)\npear+apple\npear; apple\n");
    }

    // SPEC 22.9.2, 22.9.4: no parts take no allocation; else the buffer starts with a byte for each part and the separators, which is all
    // that short parts need, and doubles.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("None", "0", "", 0, 0)]
    [InlineData("Short", "3", "2, 4, 6", 1, 9)]
    [InlineData("Long", "4", "2, 4, 6, 12345", 2, 36)]
    public void JoinAllocatesItsText(string name, string count, string text, int allocations, int bytes)
        => NativeAllocationAudit.WriteFixture(
            "Utf8TextJoin" + name, "let numbers: [4 of i32] = [2, 4, 6, 12345]\nrequire Text.join(numbers[.." + count + "], with: \", \") == \"" + text + "\" else => $abort(\"text\")", allocations, allocations, bytes);

    // SPEC 22.9.2, 22.5.1: a part whose format fails Aborts at the call of join, as at one of toString.
    [Fact]
    public void AFailedPartAbortsAtTheCall()
    {
        const string Source = """
            struct Silent
                Self is Utf8Format
                public init() => ()
                public func format(self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => .Err(BufferFull.init())
            let parts = [Silent.init(), Silent.init()]
            _ = Text.join(parts[..], with: ", ")
            """;
        ScalarEmissionTest.EmitFixture("Utf8TextJoinFailure", Source, string.Empty, 1, "Hello.kimi:6:5: abort KIMI_E_FORMAT: Formatting failed\n");
    }

    // SPEC 22.9.5, 15.4.2, 15.6.2: a part depends on the text alone, not on the separator, the Array or the view it was taken from, and a
    // joined text on nothing; while a part is used its text is neither destroyed, replaced nor moved, and a part of a text that a fixed array
    // holds (SPEC 22.9.3) keeps the exclusive Loan of the array.
    [Theory]
    [InlineData("separatorOk", "func fields(text: ref/string) -> Array<Text.Utf8Slice{text}>\n    let mark = Text.toString(\",\")\n    return Text.utf8(text).split(at: mark)\nlet text = \"a,b\"\n_ = fields(text)[1].length\n", "")]
    [InlineData("partOk", Parts + "var held = parts@move\nlet second = held[1]\nheld.clear()\n_ = second.trimmed().length\n", "")]
    [InlineData("joinedOk", "var joined = \"\"\ndo\n    let text = Text.toString(\"a,b\")\n    joined = Text.join(Text.utf8(text).split(at: \",\")[..], with: \"-\")\nConsole.writeLine(joined)\n", "")]
    [InlineData("replacedOk", Parts + "_ = parts[0].length\ntext = \"c\"\n", "")]
    [InlineData("replacedBad", Parts + "text = \"c\"\n_ = parts[0].length\n", "ComparisonLoanConflict_Kd: text = \"c\"")]
    [InlineData("trimmedBad", "var text = Text.toString(\" a \")\nlet word = Text.utf8(text).trimmed()\ntext = \"c\"\n_ = word.length\n", "ComparisonLoanConflict_Kd: text = \"c\"")]
    [InlineData("movedBad", Parts + "let other = text@move\n_ = parts[0].length\n", "ComparisonLoanConflict_Kd: let other = text@move")]
    [InlineData("endedBad", "var parts: Array<Text.Utf8Slice> = []\ndo\n    let text = Text.toString(\"a,b\")\n    parts = Text.utf8(text).split(at: \",\")\n_ = parts[0].length\n", "ComparisonLoanConflict_Kd: let text = Text.toString(\"a,b\")")]
    [InlineData("formattedOk", "var bytes = [8 of 0@u8]\nmatch Text.tryFormat(123, bytes@uniq)@move\n    .Ok(let text)\n        let part = text.split(at: \"2\")[1].trimmed()\n        _ = part.length\n        _ = bytes[0]\n    .Err(_) => ()\n", "")]
    [InlineData("formattedBad", "var bytes = [8 of 0@u8]\nmatch Text.tryFormat(123, bytes@uniq)@move\n    .Ok(let text)\n        let part = text.split(at: \"2\")[1].trimmed()\n        _ = bytes[0]\n        _ = part.length\n    .Err(_) => ()\n", "ComparisonLoanConflict_Kd: _ = bytes[0]")]
    [InlineData("returnedBad", "func fields(text: ref/string) -> Array<Text.Utf8Slice{text}>\n    let copy = Text.toString(text)\n    return Text.utf8(copy).split(at: \",\")\n_ = fields(\"a,b\").length\n", "UnsatisfiedOriginRelation_Kd: return Text.utf8(copy).split(at: \",\")")]
    public void PartsDependOnTheirTextAlone(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    private const string Parts = "var text = Text.toString(\"a,b\")\nlet parts = Text.utf8(text).split(at: \",\")\n";

    // SPEC 22.9.2: a part has a format, which a Tuple has not; SPEC 22.9.5: tryParse<T> needs its Type, named or expected, and an integer one.
    [Theory]
    [InlineData("tupleBad", "let pairs = [(1, 2), (3, 4)]\n_ = Text.join(pairs[..], with: \", \")", "NoApplicableOverload_Kd: _ = Text.join(pairs[..], with: \", \")")]
    [InlineData("floatBad", "_ = Text.utf8(\"1.5\").tryParse<f64>()", "NoApplicableOverload_Kd: _ = Text.utf8(\"1.5\").tryParse<f64>()")]
    [InlineData("unnamedBad", "let number = Text.utf8(\"1\").tryParse()", "UnboundTypeArgument_Kd: let number = Text.utf8(\"1\").tryParse()")]
    public void PartsAreFormattedAndNumbersAreIntegers(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);
}
