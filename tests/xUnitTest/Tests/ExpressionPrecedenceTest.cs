// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ExpressionPrecedenceTest
{
    public static IEnumerable<object[]> ComparisonPairs()
    {
        string[] operators = ["<", "<=", ">", ">=", "==", "!="];
        foreach (var first in operators)
        {
            foreach (var second in operators)
            {
                yield return [first, second];
            }
        }
    }

    [Theory]
    [InlineData("flags & mask == 0", "(flags & mask) == 0")]
    [InlineData("0 == flags & mask", "0 == (flags & mask)")]
    [InlineData("flags ^ mask != 0", "(flags ^ mask) != 0")]
    [InlineData("flags | mask == expected", "(flags | mask) == expected")]
    [InlineData("a & b < c | d", "(a & b) < (c | d)")]
    [InlineData("a + b * c", "a + (b * c)")]
    [InlineData("a - b - c", "(a - b) - c")]
    [InlineData("a / b * c % d", "((a / b) * c) % d")]
    [InlineData("1 << n + 1", "1 << (n + 1)")]
    [InlineData("a + b << count", "(a + b) << count")]
    [InlineData("a << b >> c", "(a << b) >> c")]
    [InlineData("a & b << c", "a & (b << c)")]
    [InlineData("a & b + c", "a & (b + c)")]
    [InlineData("a | b ^ c & d", "a | (b ^ (c & d))")]
    [InlineData("a & b & c", "(a & b) & c")]
    [InlineData("a ^ b ^ c", "(a ^ b) ^ c")]
    [InlineData("a | b | c", "(a | b) | c")]
    [InlineData("not ready and flags & mask != 0", "(not ready) and ((flags & mask) != 0)")]
    [InlineData("a < b and b <= c or done", "((a < b) and (b <= c)) or done")]
    [InlineData("a or b and c", "a or (b and c)")]
    [InlineData("a and b and c", "(a and b) and c")]
    [InlineData("a or b or c", "(a or b) or c")]
    [InlineData("not not ready", "not (not ready)")]
    [InlineData("a + b@i64 * c", "a + ((b@i64) * c)")]
    [InlineData("-value@i64", "(-value)@i64")]
    [InlineData("-128@i8", "(-128)@i8")]
    [InlineData("+value@i64", "(+value)@i64")]
    [InlineData("*pointer@i64", "(*pointer)@i64")]
    [InlineData("not ready@bool", "(not ready)@bool")]
    [InlineData("value@i64@f64", "(value@i64)@f64")]
    [InlineData("value@i64 < limit", "(value@i64) < limit")]
    [InlineData("value@i64 <= limit", "(value@i64) <= limit")]
    [InlineData("value@i64 == limit", "(value@i64) == limit")]
    [InlineData("value@i64 >> shift", "(value@i64) >> shift")]
    [InlineData("value@T < limit", "(value@T) < limit")]
    [InlineData("value@T<limit", "(value@T) < limit")]
    [InlineData("value@T < other@T", "(value@T) < (other@T)")]
    [InlineData("value@Box<i32> < limit", "(value@Box<i32>) < limit")]
    [InlineData("value@A.B<i32> < limit", "(value@A.B<i32>) < limit")]
    [InlineData("value@A<B<C>> < limit", "(value@A<B<C>>) < limit")]
    [InlineData("value@ref/i32 < limit", "(value@ref/i32) < limit")]
    [InlineData("list@uniq.add(1).add(2)", "((list@uniq).add(1)).add(2)")]
    [InlineData("counter@uniq()", "(counter@uniq)()")]
    [InlineData("builder@move.finish()", "(builder@move).finish()")]
    [InlineData("values@ref[0]", "(values@ref)[0]")]
    [InlineData("holder@uniq.items.append(1)", "((holder@uniq).items).append(1)")]

    // SPEC F.9.4: a group or a fixed array after "@" is a DelimitedTarget, so its "." is the adapted value's PostfixSuffix (F.9.1), on a
    // chain line too (F.4.6); a BoundContainerQualifier is no target, and a projection target is grouped (F.5's notes).
    [InlineData("pair@(i32, u8).0", "(pair@(i32, u8)).0")]
    [InlineData("pair@(i32, u8)\n    .0", "(pair@(i32, u8)).0")]
    [InlineData("pair@ref/(i32, u8).0", "(pair@ref/(i32, u8)).0")]
    [InlineData("pair@(i32, u8).(C).Item", "(pair@(i32, u8)).(C).Item")]
    [InlineData("pair@().(C).Item", "(pair@()).(C).Item")]
    [InlineData("pair@(S{k}).Item", "(pair@(S{k})).Item")]
    [InlineData("pair@((i32, u8).(C).Item).0", "(pair@((i32, u8).(C).Item)).0")]
    [InlineData("items@[2 of i32].length", "(items@[2 of i32]).length")]
    [InlineData("items@[2 of i32]\n    .length", "(items@[2 of i32]).length")]
    [InlineData("items@ref/[2 of i32].length", "(items@ref/[2 of i32]).length")]
    [InlineData("items@[2 of i32].0", "(items@[2 of i32]).0")]
    [InlineData("try pending@move * 2", "(try (pending@move)) * 2")]
    [InlineData("try prepare() + 1", "(try prepare()) + 1")]
    [InlineData("try prepare().count", "try (prepare().count)")]
    [InlineData("try a * b", "(try a) * b")]
    [InlineData("try try nested@move", "try (try (nested@move))")]
    [InlineData("*pointer + offset", "(*pointer) + offset")]
    [InlineData("^count + offset", "(^count) + offset")]
    [InlineData("pointer@raw/i32 + offset", "(pointer@raw/i32) + offset")]
    [InlineData("make<A<B>>(x)[^1].value * -count@i64", "(make<A<B>>(x)[^1].value) * ((-count)@i64)")]
    [InlineData("start + 1..end - 1", "(start + 1)..(end - 1)")]
    [InlineData("start + 1..=end - 1", "(start + 1)..=(end - 1)")]
    [InlineData("start..end or flag", "start..(end or flag)")]
    [InlineData("start or flag..end", "(start or flag)..end")]
    [InlineData("..end + 1", "..(end + 1)")]
    [InlineData("..=end + 1", "..=(end + 1)")]
    [InlineData("values[start + 1..^1]", "values[(start + 1)..(^1)]")]
    [InlineData("target = flags & mask == 0", "target = ((flags & mask) == 0)")]
    [InlineData("target = start..end", "target = (start..end)")]
    [InlineData("a = b = c", "a = (b = c)")]
    [InlineData("a += b *= c", "a += (b *= c)")]
    [InlineData("a <<= b | c", "a <<= (b | c)")]
    [InlineData("a < b = c", "(a < b) = c")]
    [InlineData("return a + b * c", "return (a + (b * c))")]
    [InlineData("T is A and B", "(T is A) and B")]
    [InlineData("T is not A or B", "(T is not A) or B")]
    [InlineData("P or T is A and not B", "P or ((T is A) and (not B))")]
    [InlineData("(T is A) and flags & mask == 0", "(T is A) and ((flags & mask) == 0)")]
    [InlineData("if flags & mask == 0 => -value@i64\nelse => 0", "if (flags & mask) == 0 => (-value)@i64\nelse => 0")]
    public void GroupsExpressionsLikeExplicitParentheses(string expression, string grouped)
    {
        // These tests cover syntax; some combinations intentionally have no valid Type.
        var actual = ParseExpression(expression);
        var expected = Describe(ParseExpression(grouped));
        Assert.Equal(expected, Describe(actual));

        // Writing and reparsing must preserve the new interpretation as well.
        Assert.Equal(expected, Describe(ParseExpression(actual.ToString())));
    }

    [Theory]
    [MemberData(nameof(ComparisonPairs))]
    public void RejectsEveryUnparenthesizedComparisonPairAndRecovers(string first, string second)
    {
        var source = $"let result = a {first} b {second} c\nlet next = 42";
        var (body, diagnostics) = Parse(source);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ChainedComparison_Kd), diagnostic.Code);
        Assert.Equal(source.IndexOf($"b {second}", StringComparison.Ordinal) + 2, diagnostic.Span.Start);
        Assert.Equal(second.Length, diagnostic.Span.Length);
        Assert.Equal("next", Assert.IsType<FieldKoto>(body.Items[1]).NameKoto.IdentifierName);
    }

    [Theory]
    [InlineData("value is Dog == flag", "==")]
    [InlineData("value is not Dog != flag", "!=")]
    [InlineData("a == value is Dog", "is")]
    [InlineData("value is Dog is Cat", "is")]
    [InlineData("value is Dog < limit", "<")]
    public void RuntimeIsTestsAreNonAssociativeComparisons(string expression, string second)
    {
        var source = $"let result = {expression}\nlet next = 42";
        var (body, diagnostics) = Parse(source);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ChainedComparison_Kd), diagnostic.Code);
        Assert.Equal(source.LastIndexOf(second, StringComparison.Ordinal), diagnostic.Span.Start);
        Assert.Equal("next", Assert.IsType<FieldKoto>(body.Items[1]).NameKoto.IdentifierName);
    }

    [Fact]
    public void RequirementOperatorsSpanTheirOperands()
    {
        const string source = "func f<T>(x: T)\n    T is not (Copy and Owned or Copy)\n    ()";
        var requirement = ParseTestHelper.Unary(KotoKind.Not, Requirement(source));
        var disjunction = ParseTestHelper.Binary(KotoKind.Or, Assert.IsType<ParenthesizedKoto>(requirement.Operand).Operand);
        var conjunction = ParseTestHelper.Binary(KotoKind.And, disjunction.Left);
        Assert.Equal("not (Copy and Owned or Copy)", source.Substring(requirement.Span.Start, requirement.Span.Length));
        Assert.Equal("Copy and Owned or Copy", source.Substring(disjunction.Span.Start, disjunction.Span.Length));
        Assert.Equal("Copy and Owned", source.Substring(conjunction.Span.Start, conjunction.Span.Length));
    }

    // SPEC 8.2.2, F.6.2 (IsRequirement := "not" RequirementUnary | PositiveRequirement): an `and` or `or` after `is not` at its level is one
    // record at the requirement that offers both groupings, wherever a Constraint is written.
    [Theory]
    [InlineData("func f<T>(x: T)\n    T is {0}\n    ()", "not Copy or Owned", "(not Copy) or Owned", "not (Copy or Owned)")]
    [InlineData("func f<T>(x: T)\n    T is {0}\n    ()", "not Copy and Owned or Copy", "(not Copy) and Owned or Copy", "not (Copy and Owned or Copy)")]
    [InlineData("func f<T>(x: T)\n    T is {0}\n    ()", "not not Copy and (Owned or Copy)", "(not not Copy) and (Owned or Copy)", "not (not Copy and (Owned or Copy))")]
    [InlineData("func f<T>(x: T)\n    T is {0}\n    ()", "not (Copy) and Owned", "(not (Copy)) and Owned", "not ((Copy) and Owned)")]
    [InlineData("func f<s/T>(x: s/T)\n    s is {0}\n    ()", "not obj or rc", "(not obj) or rc", "not (obj or rc)")]
    [InlineData("struct S<T>\n    T is {0}\n    var x: T", "not Copy or Owned", "(not Copy) or Owned", "not (Copy or Owned)")]
    [InlineData("enum E<T>\n    T is {0}\n    A(T)", "not Copy or Owned", "(not Copy) or Owned", "not (Copy or Owned)")]
    [InlineData("contract C\n    associate Item is {0}", "not Copy or Owned", "(not Copy) or Owned", "not (Copy or Owned)")]
    [InlineData("contract C\n    func f<T>(self: ref/Self, x: T) -> i32\n        T is {0}", "not Copy or Owned", "(not Copy) or Owned", "not (Copy or Owned)")]
    [InlineData("#if false\n    struct S<T>\n        T is {0}\n        var x: T", "not Copy or Owned", "(not Copy) or Owned", "not (Copy or Owned)")]
    public void ANegatedRequirementTakesNoUngroupedCombination(string declaration, string requirement, string first, string whole)
    {
        var source = declaration.Replace("{0}", requirement, StringComparison.Ordinal) + "\n";
        var compilation = CompilationTestHelper.Parse(source);
        compilation.Bind();
        var diagnostic = Assert.Single(CompilationTestHelper.BindingErrors(compilation));
        Assert.Equal(nameof(DiagnosticCode.MisplacedSyntax_Kd), diagnostic.Code);
        Assert.Equal(requirement, diagnostic.Text);
        Assert.Equal([$"Replace '{requirement}' with '{first}'", $"Replace '{requirement}' with '{whole}'"], diagnostic.Repairs!.Select(static x => x.Title));
        foreach (var (repair, grouped) in diagnostic.Repairs!.Zip([first, whole]))
        {
            var repaired = repair.Edits.Reverse().Aggregate(source, static (text, x) => text.Insert(x.Span.Start, x.Text));
            Assert.Equal(declaration.Replace("{0}", grouped, StringComparison.Ordinal) + "\n", repaired);
            Assert.Empty(TestDiagnostics.Of(CompilationTestHelper.Parse(repaired)));
        }
    }

    // DIAGNOSTICS 4.3, SPEC 23.1.2: the requirement alone is the recovery, so its subject and each operand keep their own records (an unknown
    // Name or subject, a private Contract in a public signature), and nothing else rests on the guessed combination; a conformance
    // condition outside its production (`or`, `not`) likewise.
    [Theory]
    [InlineData("t11-names-a-i", "func put<T>(value: ref/T) -> i32\n    T is not Cat or Dgo\n    return 1\n", "MisplacedSyntax_Kd: T is not Cat or Dgo | UnresolvedBinding_Kd: T is not Cat or Dgo")]
    [InlineData("t11-names-c-i", "func put<T>(value: ref/T) -> i32\n    T is not Cta and not Dgo\n    return 1\n", "MisplacedSyntax_Kd: T is not Cta and not Dgo | UnresolvedBinding_Kd: T is not Cta and not Dgo")]
    [InlineData("t11-subject-i", "func put<T>(value: ref/T) -> i32\n    U is not Cat or Dog\n    return 1\n", "MisplacedSyntax_Kd: U is not Cat or Dog | UnresolvedBinding_Kd: U is not Cat or Dog")]
    [InlineData("t11-access-i", "public group Tools\n    public func put<T>(value: ref/T) -> i32\n        T is not Cat or Dog\n        return 1\n", "InaccessibleBinding_Kd: T is not Cat or Dog | MisplacedSyntax_Kd: T is not Cat or Dog")]
    [InlineData("g-assoc-names-i", "contract Holder\n    associate Item is not Cat and Dgo\n", "MisplacedSyntax_Kd: associate Item is not Cat and Dgo | UnresolvedBinding_Kd: associate Item is not Cat and Dgo")]
    [InlineData("w-or-names-i", "struct Box<T>\n    Self is Cat when T is Copy or Dgo\n", "ExpectedSyntax_Kd: Self is Cat when T is Copy or Dgo | UnresolvedBinding_Kd: Self is Cat when T is Copy or Dgo")]
    [InlineData("w-group-or-i", "struct Box<T>\n    Self is Cat when T is (Copy or Dog)\n", "ExpectedSyntax_Kd: Self is Cat when T is (Copy or Dog)")]
    [InlineData("w-closed-subject-i", "struct Box<T>\n    Self is Cat when i32 is Copy or Dog\n", "ExpectedSyntax_Kd: Self is Cat when i32 is Copy or Dog | InvalidConstraint_Kd: Self is Cat when i32 is Copy or Dog")]
    [InlineData("r5-self-contract-i", "contract Holder\n    Self is not Cat or Dog\n", "MisplacedSyntax_Kd: Self is not Cat or Dog")]
    [InlineData("p4-nested-ok-u", "struct Box<T>\n    public struct Inner\n    Inner is not Cat or Dog\n", "MisplacedSyntax_Kd: Inner is not Cat or Dog")]
    public void AnUngroupedRequirementsPartsKeepTheirOwnRecords(string form, string declaration, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, "contract Cat\ncontract Dog\n" + declaration + "public func main() => ()\n", records);

    // SPEC 7.5, 8.2.1, 23.1.2: a subject invalid on its own input keeps its record beside an ungrouped requirement, as beside the grouped
    // one; a subject whose verdict reads the requirement (a Contract's `Self`, a struct's nested Type, above) rests on the ungrouped one.
    [Theory]
    [InlineData("r4-closed-subject-i", "func f<T>(x: ref/T) -> i32\n    {0}\n    return 1\n", "i32")]
    [InlineData("r4-outer-subject-i", "func f<T>(x: ref/T) -> i32\n    func g<U>(y: ref/U) -> i32\n        {0}\n        return 1\n    return 1\n", "T")]
    [InlineData("r5-struct-func-i", "struct W\nfunc f<T>(x: ref/T) -> i32\n    {0}\n    return 1\n", "W")]
    [InlineData("r5-member-func-i", "struct W<T>\n    func f(self: ref/Self) -> i32\n        {0}\n        return 1\n", "string")]
    [InlineData("p4-cfself-s", "contract C\n    func f<T>(self: ref/Self, x: ref/T) -> i32\n        {0}\n", "Self")]
    [InlineData("p4-struct-s", "struct Box<U>\n    public struct Inner\nstruct W<T>\n    {0}\n", "Box<T>.Inner")]
    public void AnInvalidSubjectKeepsItsRecordBesideAnUngroupedRequirement(string form, string declaration, string subject)
    {
        foreach (var (clause, syntax) in new[] { ($"{subject} is not (Cat or Dog)", string.Empty), ($"{subject} is not Cat or Dog", $" | MisplacedSyntax_Kd: {subject} is not Cat or Dog") })
        {
            var source = "contract Cat\ncontract Dog\n" + declaration.Replace("{0}", clause, StringComparison.Ordinal) + "public func main() => ()\n";
            CompilationTestHelper.AssertBindingRecordsAtLines(form, source, $"InvalidConstraint_Kd: {clause}{syntax}");
        }
    }

    // The owner's O-1110 question 2 (SPEC 8.2.2, F.6.2): inside parentheses `not` binds first, so `(not Cat and Dog)` is `(not Cat) and Dog`.
    [Theory]
    [InlineData("t11-inner-turn-i", "(not Cat and Dog)", "put(r)", "NoApplicableOverload_Kd: return put(r)")]
    [InlineData("t11-inner-turn2-i", "Cat and (not Dog and Copy)", "put(r)", "NoApplicableOverload_Kd: return put(r)")]
    [InlineData("t11-inner-opens-v", "(not Copy or Owned)", "put(1)", "")]
    public void ANotInsideParenthesesTakesOneRequirement(string form, string requirement, string call, string records)
    {
        var program = "contract Cat\ncontract Dog\nstruct Rex\n    Self is Cat\n    public init() => ()\n" +
            $"func put<T>(value: ref/T) -> i32\n    T is {requirement}\n    return 1\nfunc use() -> i32\n    let r = Rex.init()\n    return {call}\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // One requirement after `is not`, a grouped combination, a `not` later in a combination, and F.6.2's precedence inside parentheses.
    [Theory]
    [InlineData("not Copy", "not Copy")]
    [InlineData("not not Copy", "not (not Copy)")]
    [InlineData("not (Copy or Owned)", "not ((Copy) or (Owned))")]
    [InlineData("(not Copy) or Owned", "((not Copy) or Owned)")]
    [InlineData("Owned and not Copy or Owned", "(Owned and (not Copy)) or Owned")]
    [InlineData("(not Copy or Owned)", "((not Copy) or Owned)")]
    public void GroupsRequirementsLikeExplicitParentheses(string requirement, string grouped)
        => Assert.Equal(Describe(Requirement($"func f<T>(x: T)\n    T is {grouped}\n    ()")), Describe(Requirement($"func f<T>(x: T)\n    T is {requirement}\n    ()")));

    [Fact]
    public void RuntimeIsTestKeepsAdjacentTypeArguments()
    {
        var test = Assert.IsType<IsKoto>(ParseExpression("value is Box<i32>"));
        Assert.IsType<GenericsKoto>(test.Right);
        Assert.Empty(Parse("let result = (value is Dog) == flag").Diagnostics);
    }

    [Theory]
    [MemberData(nameof(ComparisonPairs))]
    public void AllowsExplicitlyGroupedOrSeparateComparisons(string first, string second)
    {
        var source = $"""
            let left = (a {first} b) {second} c
            let right = a {first} (b {second} c)
            let conjunction = a {first} b and b {second} c
            let disjunction = a {first} b or b {second} c
            """;
        var (body, diagnostics) = Parse(source);

        Assert.Empty(diagnostics);
        Assert.Equal(4, body.Items.Count);
    }

    [Fact]
    public void AppliesPrecedenceInsideCompileTimeConditionsAndInterpolation()
    {
        var (body, diagnostics) = Parse("""
            #if true or 64 == 0 and false
            let selected = 1
            let message = "clear = \(flags & mask == 0)"
            """);

        Assert.Empty(diagnostics);
        Assert.Equal("selected", Assert.IsType<FieldKoto>(body.Items[0]).NameKoto.IdentifierName);

        var field = Assert.IsType<FieldKoto>(body.Items[1]);
        var text = Assert.IsType<InterpolatedStringKoto>(field.InitializerKoto);
        var embedded = ParseTestHelper.Binary(KotoKind.EqualsEquals, Assert.Single(text.Expressions));
        ParseTestHelper.Binary(KotoKind.Ampersand, embedded.Left);
    }

    [Fact]
    public void DistinguishesConversionBeforeAndAfterNegation()
    {
        var afterNegation = Assert.IsType<ConversionKoto>(ParseExpression("-value@i64"));
        ParseTestHelper.Unary(KotoKind.PrefixMinus, afterNegation.Left);

        var beforeNegation = ParseTestHelper.Unary(KotoKind.PrefixMinus, ParseExpression("-(value@i64)"));
        Assert.IsType<ConversionKoto>(Assert.IsType<ParenthesizedKoto>(beforeNegation.Operand).Operand);
    }

    // SPEC F.9.4 and 19.4: Adapted := Prefix ("@" (ClosedTarget PostfixSuffix* | OpenTarget))*. A form outside the production is one
    // grammar record at the marked token, the same in selected and excluded syntax; a suffix after an OpenTarget is read over the
    // adaptation (the grouping the repair writes), so a second suffix adds no record.
    [Theory]
    [InlineData("items@Array<i32>[0]", "[0]", "postfix suffix after an open adaptation target")]
    [InlineData("p@P(1)", "(1)", "postfix suffix after an open adaptation target")]
    [InlineData("p@P(1).v", "(1)", "postfix suffix after an open adaptation target")]
    [InlineData("p@ref/P[0]", "[0]", "postfix suffix after an open adaptation target")]
    [InlineData("p@Box<Box<i32>>(1)", "(1)", "postfix suffix after an open adaptation target")]
    [InlineData("p@P{k}.v", ".v", "postfix suffix after an open adaptation target")]
    [InlineData("x@i32?.foo", ".foo", "postfix suffix after an open adaptation target")]
    [InlineData("x@i32?\n    .foo", ".foo", "postfix suffix after an open adaptation target")]
    [InlineData("pair@(i32, u8)?.0", ".0", "postfix suffix after an open adaptation target")]
    [InlineData("a@[2 of i32]?[0]", "[0]", "postfix suffix after an open adaptation target")]
    [InlineData("p@P@follow", "@follow", "postfix suffix after an open adaptation target")]
    [InlineData("f(p@(P)@P(1))", "(1)", "postfix suffix after an open adaptation target")]

    // SPEC F.3.2, F.9.4: wrap and bits are keywords directly before "<", and the OpenTarget ends at its Type arguments.
    [InlineData("x@wrap<u8>.foo", ".foo", "postfix suffix after an open adaptation target")]
    [InlineData("x@bits<u32>.foo", ".foo", "postfix suffix after an open adaptation target")]
    [InlineData("x@wrap<u8>.(C).Item", ".(C)", "postfix suffix after an open adaptation target")]
    [InlineData("x@wrap<u8>(1)", "(1)", "postfix suffix after an open adaptation target")]
    [InlineData("x@bits<u32>[0]", "[0]", "postfix suffix after an open adaptation target")]

    // SPEC 13.5.1, F.5: a bound Container qualifier never heads the target's own path, through any grouping or Semantics prefix.
    [InlineData("x@((S{k}).Item)", "(S{k})", "bound Container qualifier in an adaptation target")]
    [InlineData("x@((S during z).Item)", "(S during z)", "bound Container qualifier in an adaptation target")]
    [InlineData("x@((S{k}).(K).Item)", "(S{k})", "bound Container qualifier in an adaptation target")]
    [InlineData("x@((S{k}).Item<i32>)", "(S{k})", "bound Container qualifier in an adaptation target")]
    [InlineData("x@(((S{k}).Item))", "(S{k})", "bound Container qualifier in an adaptation target")]
    [InlineData("x@ref/((S{k}).Item)", "(S{k})", "bound Container qualifier in an adaptation target")]
    [InlineData("x@(ref/(S{k}).Item)", "(S{k})", "bound Container qualifier in an adaptation target")]
    public void AnAdaptationOutsideItsGrammarIsOneRecordInEverySelection(string expression, string at, string phrase)
    {
        foreach (var excluded in (bool[])[false, true])
        {
            var source = (excluded ? "#if false\n    let result = " + expression.Replace("\n", "\n    ", StringComparison.Ordinal) : "let result = " + expression) + "\nlet next = 42";
            var diagnostic = Assert.Single(Parse(source).Diagnostics);
            Assert.Equal(nameof(DiagnosticCode.MisplacedSyntax_Kd), diagnostic.Code);
            Assert.Contains(phrase, diagnostic.Message, StringComparison.Ordinal);
            Assert.Equal(source.IndexOf(at, StringComparison.Ordinal), diagnostic.Span.Start);
        }
    }

    // SPEC F.9.4: "wrap" TypeArguments and "bits" TypeArguments end the target, so a "?" or a binding set after it is no part of it and
    // the statement ends there: one record at that token in selected and excluded syntax.
    [Theory]
    [InlineData("x@wrap<u8>?", "?")]
    [InlineData("x@bits<u32>?", "?")]
    [InlineData("x@wrap<u8>?.foo", "?")]
    [InlineData("x@wrap<u8>{k}", "{k}")]
    [InlineData("x@bits<u32>{k}", "{k}")]
    public void AConversionOperationTargetEndsAtItsTypeArguments(string expression, string at)
    {
        foreach (var source in (string[])["let result = " + expression + "\nlet next = 42", "#if false\n    let result = " + expression + "\nlet next = 42"])
        {
            var diagnostic = Assert.Single(Parse(source).Diagnostics);
            Assert.Equal(nameof(DiagnosticCode.ExpectedSyntax_Kd), diagnostic.Code);
            Assert.Contains("the end of the line", diagnostic.Message, StringComparison.Ordinal);
            Assert.Equal(source.IndexOf(at, StringComparison.Ordinal), diagnostic.Span.Start);
        }
    }

    // SPEC F.3.2: wrap and bits are keywords after "@" when directly followed by "<", adjacency alone, and F.9.3 makes that "<" always
    // begin Type arguments: a list without its ">" is the list's syntax error, never a comparison (PLAN G857's F5-1).
    [Theory]
    [InlineData("x@wrap<y", "\n", "MissingSyntax_Kd")]
    [InlineData("x@bits<y", "\n", "MissingSyntax_Kd")]
    [InlineData("g(x@wrap<y, 1)", ")", "ExpectedSyntax_Kd")]
    [InlineData("g(x@bits<y, 1)", ")", "ExpectedSyntax_Kd")]
    [InlineData("x@wrap<y == y", "==", "ExpectedSyntax_Kd")]
    [InlineData("(x@wrap<y)", ")", "ExpectedSyntax_Kd")]
    public void AWrapOrBitsKeywordAlwaysBeginsTypeArguments(string expression, string at, string code)
    {
        foreach (var excluded in (bool[])[false, true])
        {
            var source = (excluded ? "#if false\n    let result = " : "let result = ") + expression + "\nlet next = 42";
            var diagnostic = Assert.Single(Parse(source).Diagnostics);
            Assert.Equal(code, diagnostic.Code);
            var start = source.IndexOf("let result", StringComparison.Ordinal);
            Assert.Equal(source.IndexOf(at, start, StringComparison.Ordinal), diagnostic.Span.Start);
        }
    }

    // The valid twins: a ClosedTarget takes the value's suffixes, a grouped adaptation any suffix, an OpenTarget none, and "." continues
    // an open Type head (a PathSuffix); a second "@" follows any target.
    [Theory]
    [InlineData("(items@Array<i32>)[0]")]
    [InlineData("(p@P)(1)")]
    [InlineData("(pair@(i32, u8)?).0")]
    [InlineData("p@(P)(1)")]
    [InlineData("a@[2 of i32][0]")]
    [InlineData("a@(Array<i32>)[0]")]
    [InlineData("x@(S{k}).Item")] // F.9.4: (x@(S{k})).Item, a ClosedTarget and the value's selection.
    [InlineData("x@(i32?)[0]")]
    [InlineData("p@(P)@follow")]
    [InlineData("pair@ref/(i32, u8).0")]
    [InlineData("a@uniq[0]")]
    [InlineData("p@move(1)")]
    [InlineData("p@P.Item")]
    [InlineData("p@P{k}")]
    [InlineData("p@P@ref.v")]
    [InlineData("x@i32?@ref.foo")]
    [InlineData("x@i32? == y")]
    [InlineData("f(p@P)(1)")]
    [InlineData("a[x@isize]")]
    [InlineData("[x@i64, 1]")]
    [InlineData("x@wrap<u8>")]
    [InlineData("x@wrap<Wrapping<u8>> + 1")]
    [InlineData("x@bits<u32> == y")]
    [InlineData("(x@wrap<u8>).foo")]
    [InlineData("x@bits<u32>@ref.foo")]
    [InlineData("x@ref/wrap<u8>.foo")]
    [InlineData("x@(wrap<u8>).foo")]

    // SPEC F.3.2, F.9.3: not adjacent (a space or a comment), after "ref/", another word: a Name, and "<" follows F.9.3's three rules.
    [InlineData("x@wrap < y")]
    [InlineData("x@bits <y")]
    [InlineData("x@wrap/**/<y")]
    [InlineData("x@ref/wrap<y")]
    [InlineData("x@wrapper<y")]
    [InlineData("x@Box<y")]
    [InlineData("x@wrap<u8> < y")]
    [InlineData("g(x@wrap<u8> < y, 1)")]
    [InlineData("g(x@wrap < y, 1)")]

    // SPEC 13.5.1, F.5: another PathQualifier is grouped as a target, a plain path and a binding set are no qualifier, and a Type nested
    // in the target's Core (a Type argument, an Optional's payload, a Tuple or fixed array element, a Function Type's part) keeps the form.
    [InlineData("x@((i32, u8).(C).Item)")]
    [InlineData("x@(((i32) -> i32).(C).Item)")]
    [InlineData("x@([2 of i32].(C).Item)")]
    [InlineData("x@(S.Item)")]
    [InlineData("x@(S{k})")]
    [InlineData("x@Option<(S{k}).Item>")]
    [InlineData("x@((S{k}).Item)?")]
    [InlineData("x@((S{k}).Item, i32)")]
    [InlineData("x@[2 of (S{k}).Item]")]
    [InlineData("x@(((S{k}).Item) -> i32)")]
    public void AnAdaptationInsideItsGrammarHasNoRecordInEverySelection(string expression)
    {
        Assert.Empty(Parse("let result = " + expression + "\nlet next = 42").Diagnostics);
        Assert.Empty(Parse("#if false\n    let result = " + expression + "\nlet next = 42").Diagnostics);
    }

    // The requirement of the one Constraint of a function's source.
    private static Koto Requirement(string source)
    {
        var (body, diagnostics) = Parse(source);
        Assert.Empty(diagnostics);
        return Assert.IsType<IsKoto>(Assert.Single(body.Items.OfType<FunctionKoto>().Single().TypeConstraints)).Right;
    }

    private static Koto ParseExpression(string expression)
    {
        var (body, diagnostics) = Parse("let result = " + expression);
        Assert.True(diagnostics.Length == 0, string.Join(Environment.NewLine, diagnostics.Select(x => x.Message)));
        return Assert.IsType<FieldKoto>(Assert.Single(body.Items)).InitializerKoto!;
    }

    private static (CodeBlockKoto Body, TestDiagnostic[] Diagnostics) Parse(string source)
    {
        var compilation = Compilation.CreateForTest();
        var kotonoha = compilation.Kotonoha;
        kotonoha.CreateCodeContext().Parse(kotonoha.RootKoto, source);
        return (kotonoha.GeneratedFunction!.Body!, TestDiagnostics.Of(kotonoha));
    }

    private static string Describe(Koto koto)
    {
        if (koto is ParenthesizedKoto parentheses)
        {
            return Describe(parentheses.Operand);
        }

        var children = koto.Children().ToArray();
        return children.Length == 0
            ? $"{koto.Akind}:{koto}"
            : $"{koto.Akind}({string.Join(", ", children.Select(Describe))})";
    }
}
