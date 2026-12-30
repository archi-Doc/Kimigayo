// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// Named conditions (SPEC 14.10): where `as` names a term, the scope of its name, and the records of both. ControlFlowRevisionParseTest has
// their trees and the syntax corpus (tests/diagnostics/syntax.json) the misplaced forms.
public sealed class NamedConditionTest
{
    private const string Find = "func find(id: i32) -> Option<i32> => if id > 0 => .Some(id) else => .None\n";
    private const string Pets = "open struct Animal\n    public var legs: i32 = 4\nstruct Dog : Animal\n    public var age: i32 = 1\n    public init(age: i32) => self.age = age\n";

    // SPEC 14.10.1, 14.11, 9.3: a name is visible in the later terms of its condition and in the Body of an `if`'s clause or a `while`, or
    // behind its `require`; not in its own operand, an `else`, a later clause or a failure body, where an outer name is seen. Each invalid
    // row has its valid counterpart above it.
    [Theory]
    [InlineData("func f() -> i32\n    if find(1) as n and find(n + 1) as m and m > n => return m\n    return 0")]
    [InlineData("func f(n: i32) -> i32\n    if find(n) as n => return n\n    return 0")]
    [InlineData("func f() -> i32\n    if find(n) as n => return n\n    return 0", "UnresolvedBinding_Kd: n")]
    [InlineData("func f(n: i32) -> i32\n    if find(1) as n => return n\n    else => return n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    else => return n", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    else if n > 3 => return 3\n    return 0", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    return n", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    var i = 3\n    while i > 0 and find(i) as n\n        i -= n\n    return i")]
    [InlineData("func f() -> i32\n    while find(1) as n => return n\n    return n", "UnresolvedBinding_Kd: n")]
    [InlineData("func f(x: i32) -> i32\n    if find(1) as n == x => return n\n    return 0", "MisplacedSyntax_Kd: as", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    require not false and find(1) as n else => return 0\n    return n")]
    [InlineData("func f(n: i32) -> i32\n    do\n        require find(n) as n else => return n\n        return n")]
    [InlineData("func f() -> i32\n    require find(1) as n\n    else\n        let g = func () -> i32 => n\n        return g()\n    return n", "UnresolvedBinding_Kd: n")]
    public void ANameIsSeenWhereItsTermHolds(string declarations, params string[] records)
        => Assert.Equal(records, Records(Find + declarations));

    // SPEC 14.10.1, 9.3: the names of one condition are distinct, its Body cannot redeclare them and a `require`'s join the block; a nested
    // block, another clause and another condition may take the name anew.
    [Theory]
    [InlineData("func f() -> i32\n    if find(1) as n and find(2) as m => return n + m\n    return 0")]
    [InlineData("func f() -> i32\n    if find(1) as n and find(2) as n => return n\n    return 0", "DuplicateBinding_Kd: as n")]
    [InlineData("func f() -> i32\n    if find(1) as n\n        if n > 0\n            let n = 3\n            return n\n        else if find(2) as n => return n\n        return n\n    else\n        let n = 4\n        return n")]
    [InlineData("func f() -> i32\n    if find(1) as n\n        let n = 3\n        return n\n    return 0", "DuplicateBinding_Kd: n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    if find(2) as n => return n\n    while find(3) as n => return n\n    return 0")]
    [InlineData("func f() -> i32\n    require find(1) as n else => return 0\n    require find(2) as m else => return 0\n    return n + m")]
    [InlineData("func f() -> i32\n    require find(1) as n else => return 0\n    require find(2) as n else => return 0\n    return n", "DuplicateBinding_Kd: as n")]
    [InlineData("func f() -> i32\n    require find(1) as n else => return 0\n    let n = 3\n    return n", "DuplicateBinding_Kd: n")]
    [InlineData("func f(n: i32) -> i32\n    require find(n) as n else => return 0\n    return n", "DuplicateBinding_Kd: as n")]
    public void ANameIsDeclaredOnceInItsScope(string declarations, params string[] records)
        => Assert.Equal(records, Records(Find + declarations));

    // SPEC 23.1.2: a term's operand and the uses beside its name are checked, and a use of the name rests on the term.
    [Theory]
    [InlineData("func f() -> i32\n    if missing(1) as n => return n + 1\n    return 0", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n + missing\n    return 0", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f(p: objref/Animal) -> i32\n    if p as dog: objref/Dog and dog.age > 2 => return dog.age\n    return p.legs")]
    public void ATermsPartsAreCheckedOnTheirOwn(string declarations, params string[] records)
        => Assert.Equal(records, Records(Find + Pets + declarations));

    // SPEC 14.10.1, 23.1.2: a misplaced `as` is one record, whatever another language's cast writes after it. A term that an `or`, a `not` or
    // parentheses misplace in a condition still declares its name, once for each condition; one anywhere else is a value and declares none, so
    // two casts to one Type repeat nothing.
    [Theory]
    [InlineData("func f(x: i32) -> i64\n    let n = x as i64\n    return n", 1)]
    [InlineData("func f(p: objref/Animal, q: objref/Animal)\n    let a = p as Dog\n    let b = q as Dog", 2)]
    [InlineData("func f(p: objref/Animal)\n    let dog = p as dog: objref/Dog", 1)]
    [InlineData("func f(o: Option<i32>) => _ = o as Option<i64>", 1)]
    [InlineData("func f(x: i32, y: i32) -> i64 => (x as i64) + (y as i64)", 2)]
    [InlineData("func f() -> i32\n    if (find(1) as n) => return n\n    if not (find(2) as n) or n > 2 => return 0\n    while (find(3) as n) => return n\n    return 0", 3)]
    [InlineData("func f(x: i32) -> i32\n    if find(1) as n == x => return 1\n    return 0", 1)]
    [InlineData("func f(p: objref/Animal, q: objref/Animal) -> i32\n    if (p as Dog).age > 1 and (q as Dog).age > 2 => return 1\n    return 0", 2)]
    [InlineData("func f(p: objref/Animal, q: objref/Animal) -> i32\n    require (p as Dog).age > 1 else => return 0\n    require (q as Dog).age > 2 else => return 0\n    return 1", 2)]
    [InlineData("func f(ready: bool) -> i32\n    require find(1) as n and find(2) as m or ready else => return 0\n    return n + m", 2)]
    public void AMisplacedTermIsOneRecord(string declarations, int count)
        => Assert.Equal(Enumerable.Repeat("MisplacedSyntax_Kd: as", count), Records(Find + Pets + declarations));

    // SPEC 14.10.1: a condition that names a term has a scope, which goes with the name when the condition is edited, and comes with it.
    [Fact]
    public void AnEditedConditionTakesItsNameAlong()
    {
        const string Named = Find + "func f() -> i32\n    if true and find(1) as n => return n\n    return 0";
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare("x86_64-pc-windows-msvc"));
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, Named);
        var plain = ParseTestHelper.ParseSuccess(Named.Replace("find(1) as n", "true", StringComparison.Ordinal));
        for (var i = 0; i < 2; i++)
        {
            c.Bind();
            Assert.Equal([DiagnosticCode.Unsupported_Kd], c.Binding.Issues.Select(static x => x.Code));
            var condition = Condition(c.Kotonoha.RootKoto);
            var (term, bare) = (condition.Right, Condition(plain.RootKoto).Right);
            ParseTestHelper.Detach(bare, new CodeBlockKoto(bare.CodeContext));
            Assert.True(KotoHelper.Replace(condition, term, bare));
            c.Bind();
            Assert.Equal([DiagnosticCode.UnresolvedBinding_Kd], c.Binding.Issues.Select(static x => x.Code));
            Assert.True(KotoHelper.Replace(condition, bare, term));
            plain = ParseTestHelper.ParseSuccess(Named.Replace("find(1) as n", "true", StringComparison.Ordinal));
        }

        static BinaryKoto Condition(Koto root) => Assert.IsType<BinaryKoto>(Assert.Single(KotoTree.Walk(root).OfType<IfKoto>(), static x => x.Branches[0].Condition is BinaryKoto { Akind: KotoKind.And }).Branches[0].Condition);
    }

    // The records beside the limit that a well placed term still is, one at the term.
    private static string[] Records(string declarations)
    {
        var records = RawPointerSyntaxTest.Records(declarations);
        var limits = records.Where(static x => x.StartsWith("Unsupported_Kd: ", StringComparison.Ordinal)).ToArray();
        Assert.All(limits, static x => Assert.Contains(" as ", x, StringComparison.Ordinal));
        Assert.Equal(limits.Distinct(StringComparer.Ordinal), limits);
        return [.. records.Where(x => !limits.Contains(x, StringComparer.Ordinal))];
    }
}
