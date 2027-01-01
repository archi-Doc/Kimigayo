// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Csp;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>A declaration's name and its part as the place of an edit (<see cref="DeclarationPlaces"/>; settled design 4.5): rule by rule, then over the stored
/// programs beside a second computation from the lexer's tokens and plain lines. All states are in memory.</summary>
public sealed class DeclarationPlacesTest
{
    private const string Whole = nameof(DeclarationPart.Whole); // A test's parameter cannot have an internal type.
    private const string Signature = nameof(DeclarationPart.Signature);
    private const string Body = nameof(DeclarationPart.Body);
    private const string Before = nameof(DeclarationPart.Before);
    private const string After = nameof(DeclarationPart.After);
    private const string End = nameof(DeclarationPart.End);
    private const string Boxes = "group A\n    struct Box\n        let x: i32\n        init() => a()\n    struct Box<T>\n        let x: T\n        init() => b()\n";
    private const string Totals = "struct S\n    func total(self) => 1\n    func total(self, x: ref/Array<T>,\n        y: (i32,\n            i32)) => 2\n    func total<length N>(self) => 3\n    init()\n        a()\n    init(x: i32) => ()\n";
    private const string Zeros = "func zero<T>() -> T => 0\nspecialize func zero<i32>() -> i32 => 1\nspecialize func zero<i64>() -> i64 => 2\n";
    private const string Switch = "#switch\n    #case linux\n        func f() => 1\n    #case _\n        func h() => 3\nfunc g() => 2\n";

    private static readonly Kimigayo Service = Kimigayo.CreateSilent();
    private static readonly string Folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "kimi-names", "App"));

    // Whole lines are given whole lines, and the rest what is written; the same with each kind of line end, and with a byte order mark.
    [Theory]
    [InlineData("func f() => 1\nfunc g() => 2\nfunc h() => 3\n", "g", Whole, "func k() => 4", "func f() => 1\nfunc k() => 4\nfunc h() => 3\n")]
    [InlineData("func f() => 1\nfunc g() => 2\nfunc h() => 3\n", "g", Whole, "func k() => 4\n\n", "func f() => 1\nfunc k() => 4\n\nfunc h() => 3\n")]
    [InlineData("func f() => 1\nfunc g() => 2 // two /* */\nfunc h() => 3\n", "g", Whole, "", "func f() => 1\nfunc h() => 3\n")]
    [InlineData("func g() => 2 /* two */ // 2\n", "g", Whole, "x()", "x()\n")]
    [InlineData("a()\n\n/// g's\n\n#Test\nfunc g()\n    a()\n\n/// h's\nfunc h() => ()\n", "g", Whole, "", "a()\n\n\n/// h's\nfunc h() => ()\n")]
    [InlineData("func f() => 1\nfunc g() => 2", "g", Whole, "func k() => 3", "func f() => 1\nfunc k() => 3")]
    [InlineData("func f() => 1\nfunc g() => 2", "g", Whole, "", "func f() => 1\n")]
    [InlineData("#Test\nfunc g() => 2\n", "g", Signature, "func k()", "#Test\nfunc k() => 2\n")]
    [InlineData("struct S\n    public init(a: i32) : base(a)\n        self.a = a\n", "S.init", Signature, "init()", "struct S\n    init()\n        self.a = a\n")]
    [InlineData("contract C\n    property z: i32 has get, set\n    property y: i32 has get\n", "C.z", Signature, "property z: i32 has get", "contract C\n    property z: i32 has get\n    property y: i32 has get\n")]
    [InlineData("struct S\n    let x: i32 = 5\n        private get\n    let y: i32\n", "S.x", Signature, "let x: i32", "struct S\n    let x: i32\n        private get\n    let y: i32\n")]
    [InlineData("func first() -> Box<i32>=> b\n", "first", Signature, "func first()", "func first()=> b\n")]
    [InlineData("func first() -> Box<i32>=> b\n", "first", Body, "c", "func first() -> Box<i32>=> c\n")]
    [InlineData("func g() => 2\n", "g", Signature, "", " => 2\n")]
    [InlineData("func g() => 2\n", "g", Body, "", "func g() => \n")]
    [InlineData("struct S\n    init()\n        // why\n        a()\n        b() // b\n    let x: i32\n", "S.init", Body, "        c()", "struct S\n    init()\n        // why\n        c()\n    let x: i32\n")]
    [InlineData("struct S\n    init()\n        a()\n    let x: i32\n", "S.init", Body, "", "struct S\n    init()\n    let x: i32\n")]
    [InlineData("func sign(x: i32) -> i32 => if x < 0 => -1\nelse => 1\nfunc h() => 3\n", "sign", Body, "x", "func sign(x: i32) -> i32 => x\nfunc h() => 3\n")]
    [InlineData("struct S<T>\n    init(x: T)\n        T is Copy\n", "S.init", Body, "        T is Copy\n        a()", "struct S<T>\n    init(x: T)\n        T is Copy\n        a()\n")]
    [InlineData("struct S\n    let x: i32 = 5\n        private get\n    let y: i32\n", "S.x", Body, "        get", "struct S\n    let x: i32 = 5\n        get\n    let y: i32\n")]
    [InlineData("struct S\n    /// x's\n    let x: i32\n", "S", Body, "    let y: i32", "struct S\n    let y: i32\n")]
    [InlineData("func f()\n    a()", "f", Body, "    b()", "func f()\n    b()")]
    [InlineData("func f()\n    /* x */ a()\n    b()\n", "f", Body, "c()", "func f()\n    /* x */ c()\n")]
    [InlineData("/// g's\nfunc g() => 2\nfunc h() => 3\n", "g", Before, "func k() => 1", "func k() => 1\n/// g's\nfunc g() => 2\nfunc h() => 3\n")]
    [InlineData("// c\nfunc g() => 2\n", "g", Before, "func k() => 1\n", "// c\nfunc k() => 1\nfunc g() => 2\n")]
    [InlineData("func g() => 2\nfunc h() => 3\n", "g", After, "func k() => 1", "func g() => 2\nfunc k() => 1\nfunc h() => 3\n")]
    [InlineData("func g() => 2", "g", After, "func k() => 1", "func g() => 2\nfunc k() => 1")]
    [InlineData("func g() => 2", "g", Before, "func k() => 1", "func k() => 1\nfunc g() => 2")]
    [InlineData("struct S\n    let x: i32\n    // more\nfunc h() => 3\n", "S", End, "    let y: i32", "struct S\n    let x: i32\n    let y: i32\n    // more\nfunc h() => 3\n")]
    [InlineData("struct S\n    let x: i32", "S", End, "    let y: i32", "struct S\n    let x: i32\n    let y: i32")]
    [InlineData("func g()\n    a()\n", "g", Before, "", "func g()\n    a()\n")]
    [InlineData("func g()\n    a()", "g", After, "", "func g()\n    a()")]
    [InlineData("func g()\n    a()", "g", End, "", "func g()\n    a()")]

    // Which declaration a name means.
    [InlineData(Boxes, "A.Box.x", Signature, "!", "group A\n    struct Box\n        !\n        init() => a()\n    struct Box<T>\n        let x: T\n        init() => b()\n")]
    [InlineData(Boxes, "A.Box<T>.x", Signature, "!", "group A\n    struct Box\n        let x: i32\n        init() => a()\n    struct Box<T>\n        !\n        init() => b()\n")]
    [InlineData(Boxes, "A.Box", Whole, "", "group A\n    struct Box<T>\n        let x: T\n        init() => b()\n")]
    [InlineData(Boxes, "A.Box<T>", Body, "        let y: T", "group A\n    struct Box\n        let x: i32\n        init() => a()\n    struct Box<T>\n        let y: T\n")]
    [InlineData(Boxes, "A.Box.init()", Body, "!", "group A\n    struct Box\n        let x: i32\n        init() => !\n    struct Box<T>\n        let x: T\n        init() => b()\n")]
    [InlineData(Zeros, "zero<i64>", Body, "3", "func zero<T>() -> T => 0\nspecialize func zero<i32>() -> i32 => 1\nspecialize func zero<i64>() -> i64 => 3\n")]
    [InlineData(Zeros, "zero < i32 > ( )", Body, "3", "func zero<T>() -> T => 0\nspecialize func zero<i32>() -> i32 => 3\nspecialize func zero<i64>() -> i64 => 2\n")]
    [InlineData(Totals, "S.total(self)", Body, "!", "struct S\n    func total(self) => !\n    func total(self, x: ref/Array<T>,\n        y: (i32,\n            i32)) => 2\n    func total<length N>(self) => 3\n    init()\n        a()\n    init(x: i32) => ()\n")]
    [InlineData(Totals, " S .total(\n    self, ref / Array<T>, // x\n    (i32,i32) /* y */\n)", Body, "!", "struct S\n    func total(self) => 1\n    func total(self, x: ref/Array<T>,\n        y: (i32,\n            i32)) => !\n    func total<length N>(self) => 3\n    init()\n        a()\n    init(x: i32) => ()\n")]
    [InlineData(Totals, "S.total<length  N>", Body, "!", "struct S\n    func total(self) => 1\n    func total(self, x: ref/Array<T>,\n        y: (i32,\n            i32)) => 2\n    func total<length N>(self) => !\n    init()\n        a()\n    init(x: i32) => ()\n")]
    [InlineData(Totals, "S.init()", End, "        b()", "struct S\n    func total(self) => 1\n    func total(self, x: ref/Array<T>,\n        y: (i32,\n            i32)) => 2\n    func total<length N>(self) => 3\n    init()\n        a()\n        b()\n    init(x: i32) => ()\n")]
    [InlineData("struct Total\nfunc Total() => 1\n", "Total", Whole, "", "func Total() => 1\n")]
    [InlineData("struct Total\nfunc Total() => 1\n", "Total()", Whole, "", "struct Total\n")]
    [InlineData("rootgroup A.B\n    func f() => 1\n", "A.B.f", Body, "2", "rootgroup A.B\n    func f() => 2\n")]
    [InlineData("func main()\n    func step(x: i32) => 1\n    step(1)\n", "main.step", Body, "2", "func main()\n    func step(x: i32) => 2\n    step(1)\n")]
    [InlineData("struct S\n    associate P.C.Item{origin a} is ref{a}/i32\n", "S.P.C.Item", Signature, "!", "struct S\n    !\n")]
    [InlineData("contract C\n    associate Item{origin a} for ref{a}/Self\n        a outlives a\n", "C.Item", Body, "", "contract C\n    associate Item{origin a} for ref{a}/Self\n")]
    [InlineData("enum E\n    Red\n    Green(i32)\n", "E.Green", Whole, "    Blue", "enum E\n    Red\n    Blue\n")]
    [InlineData("alias Short = Text.View\nalias Long = Text.View\n", "Short", Whole, "", "alias Long = Text.View\n")]
    [InlineData("struct S\n    Self is C when i32 is Copy\n        func f() => 1\n", "S.f", Body, "2", "struct S\n    Self is C when i32 is Copy\n        func f() => 2\n")]
    [InlineData("struct S\n    drop => a()\n", "S.drop", Body, "b()", "struct S\n    drop => b()\n")]
    [InlineData("#if linux\n    func f() => 1\n#if windows\n    func e() => 1\n", "f", Body, "2", "#if linux\n    func f() => 2\n#if windows\n    func e() => 1\n")]

    // SPEC 19.1: an #if that controls the declaration alone stays above another text and goes with the declaration, at its level and with a block; before it stands what
    // is put before the declaration at its level.
    [InlineData("#if linux\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "func k() => 3", "#if linux\nfunc k() => 3\nfunc g() => 2\n")]
    [InlineData("#if linux\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "", "func g() => 2\n")]
    [InlineData("#if linux\nfunc f() => 1\nfunc g() => 2\n", "f", Before, "func k() => 3", "func k() => 3\n#if linux\nfunc f() => 1\nfunc g() => 2\n")]
    [InlineData("#if linux // l\n\n// why\n/// f's\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "func k() => 3", "#if linux // l\n\n// why\nfunc k() => 3\nfunc g() => 2\n")]
    [InlineData("#if linux\n// why\n/// f's\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "", "func g() => 2\n")]
    [InlineData("#Test\n#if linux\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "", "func g() => 2\n")]
    [InlineData("#if (os == \"linux\"\n    or os == \"macos\")\nfunc openFile() => 1\nfunc g() => 2\n", "openFile", Whole, "func openFile() => 9", "#if (os == \"linux\"\n    or os == \"macos\")\nfunc openFile() => 9\nfunc g() => 2\n")]
    [InlineData("#if linux\n/* Opens\n   a file. */\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "func f() => 9", "#if linux\n/* Opens\n   a file. */\nfunc f() => 9\nfunc g() => 2\n")]
    [InlineData("#Test\n#if windows\nfunc pathsJoin() => check(1)\nfunc g() => 2\n", "pathsJoin", Whole, "#Test\nfunc pathsJoin() => check(2)", "#if windows\n#Test\nfunc pathsJoin() => check(2)\nfunc g() => 2\n")]
    [InlineData("#Test\n#if windows // w\n// why\n#if debug\nfunc pathsJoin() => check(1)\nfunc g() => 2\n", "pathsJoin", Whole, "/// Joins.\n#Test\nfunc pathsJoin() => check(2)", "#if windows // w\n// why\n#if debug\n/// Joins.\n#Test\nfunc pathsJoin() => check(2)\nfunc g() => 2\n")]
    [InlineData("struct Header\n    #Offset(4)\n    #if windows\n    let length: i32\n    let kind: i32\n", "Header.length", Whole, "    #Offset(4)\n    let length: i64", "struct Header\n    #if windows\n    #Offset(4)\n    let length: i64\n    let kind: i32\n")]
    [InlineData("#if windows\n#Test\n#if debug\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "func f() => 9", "#if windows\n#if debug\nfunc f() => 9\nfunc g() => 2\n")]
    [InlineData("public #if linux\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "func f() => 9", "public #if linux\nfunc f() => 9\nfunc g() => 2\n")]
    [InlineData("struct S\n    /* c */ #if linux\n        let x: i32\n    let y: i32\n", "S.x", Whole, "", "struct S\n    let y: i32\n")]
    [InlineData("#if linux junk\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "func f() => 9", "#if linux junk\nfunc f() => 9\nfunc g() => 2\n")]
    [InlineData("func f() => 1\n\n/*\nfunc g() => 2\nfunc h() => 3\n", "f", Whole, "func f() => 9", "func f() => 9\n\n/*\nfunc g() => 2\nfunc h() => 3\n")]
    [InlineData("func f() => 1\n\n/*\nfunc g() => 2\nfunc h() => 3\n", "f", After, "func k() => 9", "func f() => 1\nfunc k() => 9\n\n/*\nfunc g() => 2\nfunc h() => 3\n")]
    [InlineData("struct S\n    let x: i32\n    /*\n    let y: i32\n    let z: i32\nfunc g() => 1\n", "S.x", Whole, "", "struct S\n    /*\n    let y: i32\n    let z: i32\nfunc g() => 1\n")]
    [InlineData("struct S\n    let x: i32\n    /*\n    let y: i32\nfunc g() => 1\n", "S", End, "    let w: i32", "struct S\n    let x: i32\n    let w: i32\n    /*\n    let y: i32\nfunc g() => 1\n")]
    [InlineData("#if linux\n    func f() => 1\nfunc g() => 2\n", "f", Whole, "    func k() => 3", "#if linux\n    func k() => 3\nfunc g() => 2\n")]
    [InlineData("#if linux\n    func f() => 1\nfunc g() => 2\n", "f", Whole, "", "func g() => 2\n")]
    [InlineData("#if linux\n    func f() => 1\nfunc g() => 2\n", "f", Before, "    func k() => 3", "#if linux\n    func k() => 3\n    func f() => 1\nfunc g() => 2\n")]
    [InlineData("group P\n    #if linux\n\n        // why\n        func f() => 1\n\n    func g() => 2\n", "P.f", Whole, " /* gone */ // f\n", "group P\n /* gone */ // f\n\n    func g() => 2\n")]
    [InlineData("#if linux\n    func e() => 0\n    func f() => 1\nfunc g() => 2\n", "f", Whole, "", "#if linux\n    func e() => 0\nfunc g() => 2\n")]
    [InlineData("#if linux\n    func e() => 0\n    func f() => 1\nfunc g() => 2\n", "e", Whole, "", "#if linux\n    func f() => 1\nfunc g() => 2\n")]
    [InlineData("#if linux\n    func f() => 1\n\n    // e's\n    func e() => 0\nfunc g() => 2\n", "f", Whole, "", "#if linux\n\n    // e's\n    func e() => 0\nfunc g() => 2\n")]
    [InlineData("#if linux\n    a()\n    func f() => 1\nfunc g() => 2\n", "f", Whole, "", "#if linux\n    a()\nfunc g() => 2\n")]
    [InlineData("#if linux\n    #if debug\n        func f() => 1\nfunc g() => 2\n", "f", Whole, "", "func g() => 2\n")]
    [InlineData("#if linux\n#if debug\n    func f() => 1\nfunc g() => 2\n", "f", Whole, "", "func g() => 2\n")]
    [InlineData("#if linux\n#if debug\nfunc f() => 1\nfunc g() => 2\n", "f", Whole, "", "func g() => 2\n")]
    [InlineData("#if linux\n    #if debug\n        func f() => 1\n    func e() => 0\nfunc g() => 2\n", "f", Whole, "", "#if linux\n    func e() => 0\nfunc g() => 2\n")]
    [InlineData("#if linux\n    func f() => 1\n", "f", Whole, "", "")]
    [InlineData("struct A\n    #if linux\nfunc f() => 1\n", "f", Whole, "", "struct A\n    #if linux\n")]
    [InlineData(Switch, "f", Whole, "", "#switch\n    #case linux\n    #case _\n        func h() => 3\nfunc g() => 2\n")]
    [InlineData(Switch, "h", Whole, "", "#switch\n    #case linux\n        func f() => 1\n    #case _\nfunc g() => 2\n")]

    // In a text with an Error what is not touched by it is a place as elsewhere, and a header that is a guess has its lines.
    [InlineData("struct Box\n    func total(self -> i32\n        return 1\n    func other(self) -> i32 => 1\n", "Box.total", Whole, "    let x: i32", "struct Box\n    let x: i32\n    func other(self) -> i32 => 1\n")]
    [InlineData("struct Box\n    func total(self -> i32\n        return 1\n    func other(self) -> i32 => 1\n", "Box.total", After, "    let x: i32", "struct Box\n    func total(self -> i32\n        return 1\n    let x: i32\n    func other(self) -> i32 => 1\n")]
    [InlineData("func f() => 1\n    /* a\n       b */\n    // c\nfunc g( => ()\n", "f", Whole, "", "    /* a\n       b */\n    // c\nfunc g( => ()\n")]
    [InlineData("func f(x: i32\n    return 1\nfunc h() -> i32 => 1\n", "h", Body, "2", "func f(x: i32\n    return 1\nfunc h() -> i32 => 2\n")]
    [InlineData("func name() -> string => \"Kimigayo\nfunc age() -> i32 => 3\n", "name", Whole, "func name() => 1", "func name() => 1\nfunc age() -> i32 => 3\n")]
    [InlineData("func bad() => \"n\nfunc sign(x: i32) -> i32 => if x < 0 => -1\nelse => 1\nfunc h() => 3\n", "sign", Whole, "", "func bad() => \"n\nfunc h() => 3\n")]
    [InlineData("func bad() => \"n\nfunc f(\n    x: i32\n) -> i32 => 1\nfunc h() => 3\n", "f", Body, "2", "func bad() => \"n\nfunc f(\n    x: i32\n) -> i32 => 2\nfunc h() => 3\n")]
    [InlineData("func bad() => \"n\nlet a = [\n    1\n]\nfunc h()\n    a()\n\n// c\n\n    b()\n", "h", Whole, "", "func bad() => \"n\nlet a = [\n    1\n]\n")]

    // A text without an Error is believed, whatever its lines look like: here a literal whose text has three quotation marks.
    [InlineData("func f() -> string => \"\"\"\"a \"\"\" b\nc\n\"\"\"\"\nfunc h() => 3\n", "f", Whole, "", "func h() => 3\n")]

    // SPEC F.4.1 to F.4.5: what may stand no deeper than a header within its declaration.
    [InlineData("func 5() => 0\nfunc f(x: (i32) -> i32 = func (x: i32) -> i32\n    x\n, y: i32) => 1\nfunc h() => 3\n", "f", Body, "2", "func 5() => 0\nfunc f(x: (i32) -> i32 = func (x: i32) -> i32\n    x\n, y: i32) => 2\nfunc h() => 3\n")]
    [InlineData("func 5() => 0\nfunc f(x: (i32) -> i32 = func (x: i32) -> i32\n    x\n! y: i32) => 1\nfunc h() => 3\n", "f", Body, "2", "func 5() => 0\nfunc f(x: (i32) -> i32 = func (x: i32) -> i32\n    x\n! y: i32) => 2\nfunc h() => 3\n")]
    [InlineData("func 5() => 0\nstruct S\n    let x: Box<\n        i32\n    >\n    let y: [2 of i32] = [\n        1,\n        2\n    ]\n    func f() => \"\\(match 1\n        _ => 3\n    )\"\n", "S.y", Whole, "", "func 5() => 0\nstruct S\n    let x: Box<\n        i32\n    >\n    func f() => \"\\(match 1\n        _ => 3\n    )\"\n")]
    [InlineData("func 5() => 0\nstruct S\n    let x: Box<\n        i32\n    >\n    func f() => \"\\(match 1\n        _ => 3\n    )\"\n    let y: i32\n", "S.f", Whole, "", "func 5() => 0\nstruct S\n    let x: Box<\n        i32\n    >\n    let y: i32\n")]
    [InlineData("func 5() => 0\nstruct S\n    let x: Box<\n        i32\n    >\n    let y: i32\n", "S.x", Whole, "", "func 5() => 0\nstruct S\n    let y: i32\n")]
    public void APartOfADeclarationIsReplaced(string text, string name, string part, string given, string expected)
    {
        foreach (var end in (string[])["\n", "\r\n", "\r"])
        {
            foreach (var mark in (string[])[string.Empty, "\uFEFF"])
            {
                var (session, state) = Lone(mark + text.Replace("\n", end, StringComparison.Ordinal));
                var (changes, candidate) = session.Prepare(state, [Named(state.Input, name, part, given)]);
                Assert.Equal([], changes.Failures.Select(static x => x.Reason));
                Assert.Equal(Shown(mark + expected.Replace("\n", text.Contains('\n', StringComparison.Ordinal) ? end : "\n", StringComparison.Ordinal)), Shown(Encoding.UTF8.GetString(candidate!.States[InputKey.File(state.Input)].Content!.GetBytes())));
            }
        }
    }

    // SPEC 19.1: a directive goes when the deletions of one call leave it nothing to control, however many they are and wherever they stand below it; else the next item
    // would become conditional without an Error. It is read as the parser reads it: with a Condition of several lines, and above comments of several lines.
    [Theory]
    [InlineData("struct Settings\n    let a: i32\n    #if debug\n        let traceLevel: i32\n        let traceFile: string\n    let z: i32\n", "Settings.traceLevel, Settings.traceFile", "struct Settings\n    let a: i32\n    let z: i32\n")]
    [InlineData("#if linux\n    func openUnix() => 1\n    func closeUnix() => 2\nfunc openFile() => 3\n", "closeUnix, openUnix", "func openFile() => 3\n")]
    [InlineData("enum Event\n    Start\n    #if debug\n        Trace(string)\n        Dump\n    Stop\n", "Event.Trace, Event.Dump", "enum Event\n    Start\n    Stop\n")]
    [InlineData("#if linux\n    #if debug\n        func a() => 1\n    #if release\n        func b() => 2\nfunc g() => 3\n", "a, b", "func g() => 3\n")]
    [InlineData("#if linux\n    func a() => 1\n    // b's\n    func b() => 2\n\n    func c() => 3\nfunc g() => 3\n", "a, c, b", "    // b's\n\nfunc g() => 3\n")]
    [InlineData("#if linux\n    func a() => 1\n    func b() => 2\n    func c() => 3\nfunc g() => 3\n", "a, c", "#if linux\n    func b() => 2\nfunc g() => 3\n")]
    [InlineData("#if linux\n    group L\n        func a() => 1\n        func b() => 2\nfunc g() => 3\n", "L.a, L.b", "#if linux\n    group L\nfunc g() => 3\n")]
    [InlineData("#if linux\n    func a() => 1\n#if debug\n    func b() => 2\nfunc g() => 3\n", "a, b", "func g() => 3\n")]
    [InlineData("#if (os == \"linux\"\n    or os == \"macos\")\n    func openFile() => 1\nfunc g() => 2\n", "openFile", "func g() => 2\n")]
    [InlineData("#if (os == \"linux\" or\n    os == \"macos\")\n    func openFile() => 1\nfunc g() => 2\n", "openFile", "func g() => 2\n")]
    [InlineData("#if linux\n    /* Opens a file\n       as Unix does. */\n    func openUnix() => 1\nfunc g() => 2\n", "openUnix", "func g() => 2\n")]
    [InlineData("#if linux\n    func openUnix() => 1\n    /* later:\n       closeUnix */\nfunc g() => 2\n", "openUnix", "    /* later:\n       closeUnix */\nfunc g() => 2\n")]
    [InlineData("/// Opens.\n#if linux\nfunc openFile() => 1\nfunc g() => 2\n", "openFile", "/// Opens.\nfunc g() => 2\n")]
    public void ADirectiveThatIsLeftNothingGoes(string text, string names, string expected)
    {
        var (session, state) = Lone(text);
        var (changes, candidate) = session.Prepare(state, [.. names.Split(", ").Select(x => Named(state.Input, x, Whole, string.Empty))]);
        Assert.Empty(changes.Failures);
        Assert.Equal(expected, candidate!.States[InputKey.File(state.Input)].Content!.Text);
    }

    // It is asked of the whole call: what another edit takes, leaves or puts below the directive counts, and what it puts behind the block only where it is deeper.
    [Fact]
    public void ADirectiveStaysForWhatTheCallLeavesIt()
    {
        var (session, state) = Lone("#if linux\n    // a's\n    func a() => 1\n    func b() => 2\nfunc g() => 3\n");
        var file = state.Input;
        Assert.Equal("func g() => 3\n", Made(Gone("a"), Named(file, "b", Whole, string.Empty, "    func b() => 2\n")));
        Assert.Equal("func g() => 3\n", Made(Gone("a"), new DocumentEdit.Replace(file, "    func b() => 2\n", string.Empty)));
        Assert.Equal("// gone\nfunc g() => 3\n", Made(Gone("a"), Named(file, "b", Whole, "// gone")));
        Assert.Equal("#if linux\n    // a's\n    func b() => 9\nfunc g() => 3\n", Made(Gone("a"), Named(file, "b", Whole, "    func b() => 9")));
        Assert.Equal("#if linux\n    // a's\n\n    func k() => 4\nfunc g() => 3\n", Made(Gone("a"), Gone("b"), Named(file, "b", After, "\n    func k() => 4")));
        Assert.Equal("#if linux\n    // a's\n    func k() => 4\nfunc g() => 3\n", Made(Gone("a"), Gone("b"), Named(file, "b", Before, "    func k() => 4")));
        Assert.Equal("func k() => 4\nfunc g() => 3\n", Made(Gone("a"), Gone("b"), Named(file, "g", Before, "func k() => 4")));
        Assert.Equal("func g() => 4\n", Made(Gone("a"), Gone("b"), Named(file, "g", Whole, "func g() => 4")));
        Assert.Equal("func k() => 4\n", Made(Gone("a"), new DocumentEdit.Replace(file, "    func b() => 2\nfunc g() => 3", "func k() => 4")));
        Assert.Equal("// A's\nfunc g() => 3\n", Made(Gone("a"), Gone("b"), new DocumentEdit.Replace(file, "    // a's\n", "// A's\n")));

        // One that the call edits itself is what the call makes of it; and a quotation alone takes what it quotes.
        Assert.Equal("func g() => 3\n", Made(new DocumentEdit.Replace(file, "#if linux\n    // a's\n", string.Empty), Gone("a"), Gone("b")));
        Assert.Equal("#if linux\n    // a's\n    func a() => 1\nfunc g() => 3\n", Made(new DocumentEdit.Replace(file, "    func b() => 2\n", string.Empty)));

        // At the level of the directive what stands behind its item is not below it.
        (session, state) = Lone("#if linux\nfunc a() => 1");
        Assert.Equal("\nfunc k() => 4", Made(Gone("a"), Named(file, "a", After, "func k() => 4")));

        DocumentEdit.Declared Gone(string name) => Named(file, name, Whole, string.Empty);

        string Made(params DocumentEdit[] edits)
        {
            var (changes, candidate) = session.Prepare(state, edits);
            return candidate?.States[InputKey.File(file)].Content!.Text ?? string.Join(", ", changes.Failures.Select(static x => $"{x.Edit} {x.Reason} {x.Other}"));
        }
    }

    // A name that means none or several fails with what it found: the line of each, and the shortest name that means it alone, or that none does.
    [Theory]
    [InlineData(Boxes, "A.Box.init", "SeveralDeclarations", "3:8 A.Box.init()", "6:8 A.Box<T>.init")]
    [InlineData("struct S\n    init() => a()\nstruct S<T>\n    init() => b()\n    init(x: T) => c()\n", "S<T>.init", "SeveralDeclarations", "3:4 S<T>.init()", "4:4 S.init(T)")]
    [InlineData(Totals, "S.total", "SeveralDeclarations", "1:9 S.total(self)", "2:9 S.total(self, ref/Array<T>, (i32, i32))", "5:9 S.total<length N>")]
    [InlineData(Totals, "S.init", "SeveralDeclarations", "6:4 S.init()", "8:4 S.init(i32)")]
    [InlineData(Zeros, "zero", "SeveralDeclarations", "0:5 zero<T>", "1:16 zero<i32>", "2:16 zero<i64>")]
    [InlineData(Zeros, "zero()", "SeveralDeclarations", "0:5 zero<T>", "1:16 zero<i32>", "2:16 zero<i64>")]
    [InlineData("func make() => 1\nfunc make<T>() => 2\n", "make", "SeveralDeclarations", "0:5 make()", "1:5 make<T>")]
    [InlineData("func t(x: i32) => 1\nfunc t<T>(x: T) => 2\nfunc t<T>(x: ref/Array<T>) => 3\nfunc t<U>(x: ref/Array<T>) => 4\nfunc t<U>(x: U) => 5\n", "t", "SeveralDeclarations", "0:5 t(i32)", "1:5 t(T)", "2:5 t<T>(ref/Array<T>)", "3:5 t<U>(ref/Array<T>)", "4:5 t(U)")]
    [InlineData("#if linux\nfunc f() => 1\n#if windows\nfunc f() => 2\n", "f", "SeveralDeclarations", "1:5 -", "3:5 -")]
    [InlineData("struct S\n    let a: i32\nstruct S\n    let b: i32\n", "S", "SeveralDeclarations", "0:7 -", "2:7 -")]
    [InlineData("group G\n    let T: i32 = 0\n    struct T\n", "G.T", "SeveralDeclarations", "1:8 -", "2:11 -")]
    [InlineData("struct S\n    Self is C when i32 is Copy\n        associate Item is i32\n    Self is D when i64 is Copy\n        associate Item is i64\n", "S.Item", "SeveralDeclarations", "2:18 -", "4:18 -")]
    [InlineData("func main()\n    if a\n        func step(x: i32) => 1\n    else\n        func step(x: i32) => 2\n", "main.step", "SeveralDeclarations", "2:13 -", "4:13 -")]
    [InlineData("rootgroup A.B\n    func f() => 1\ngroup A\n    group B\n        func g() => 2\n", "A.B", "SeveralDeclarations", "0:10 -", "3:10 -")]
    [InlineData(Totals, "total", "NoDeclaration")]
    [InlineData(Totals, "s.init()", "NoDeclaration")]
    [InlineData(Totals, "S.init(i64)", "NoDeclaration")]
    [InlineData(Totals, "S.init<i32>", "NoDeclaration")]
    [InlineData(Totals, "S.init()x", "NoDeclaration")]
    [InlineData(Totals, "S.ini", "NoDeclaration")]
    [InlineData(Totals, "S.", "NoDeclaration")]
    [InlineData(Totals, "S.total(self, ref/Array<T>, i32, i32)", "NoDeclaration")]
    [InlineData(Totals, "S.total<lengthN>", "NoDeclaration")]
    [InlineData(Totals, "", "NoDeclaration")]
    [InlineData("func main()\n    let step = 1\n", "main.step", "NoDeclaration")]

    // A text with an Error may have more than it gives: how many of its items have no name that is known.
    [InlineData("struct S\n    func total -> i32\n    pubic func f() => 1\n    func g() => 2\n", "S.total", "NoDeclaration 2 unread")]
    [InlineData("func f() -> string => \"n \\(g(1)\"\nfunc h() => print(\"x\")\nfunc k() => ()\n", "h", "NoDeclaration 1 unread")]

    // An item that could not be read and has the Name may be the one that is meant, where the name leaves a list out; the name that is then offered leaves none out.
    [InlineData("pubic func total(x: i32) -> i32 => x\nfunc total(x: i64) -> i64 => x\n", "total", "SeveralDeclarations 1 unread", "1:5 total(i64)", "0:11 -")]
    [InlineData("struct Box<T>\n    let x: i32\n    pubic init(x: i32)\n        self.x = x\n    init()\n        self.x = 0\n", "Box.init", "SeveralDeclarations 1 unread", "4:4 Box<T>.init()", "2:10 -")]
    [InlineData("struct Box<T>\n    pubic init(x: i32)\n    init()\n        a()\n", "Box<T>.init", "SeveralDeclarations 1 unread", "2:4 Box<T>.init()", "1:10 -")]
    [InlineData("func f(x: i32) => 1\nfunc f(x: i64) => 2\npubic func g() => f(1)\n", "f", "SeveralDeclarations 1 unread", "0:5 f(i32)", "1:5 f(i64)", "2:18 -")]
    public void ANameThatMeansNotOneDeclarationIsNoPlace(string text, string name, string expected, params string[] places)
    {
        var (session, state) = Lone(text);
        var failure = Assert.Single(session.Prepare(state, [Named(state.Input, name, Whole, "x")]).Changes.Failures);
        Assert.Equal(expected, string.Join(" ", [failure.Reason, .. failure.Search!.Gaps.Select(static x => $"{x.Unread} unread")]));
        Assert.Equal(places, failure.Places!.Select(static x => $"{x.Range.Start.Line}:{x.Range.Start.Character} {x.Name ?? "-"}"));
        Assert.Equal((name, 1, places.Length, 0), (failure.Name, failure.Search.Files, failure.Found, failure.Other));
        Assert.All(failure.Places!, x => Assert.Equal((state.Input, x.Range.Start.Line + 1, true), (x.File, x.Line.Line, x.InDocument || x.Name is null)));
    }

    // A part that is not there, or not surely there, is no place: with the line that shows it, and the parts that the declaration does give.
    [Theory]
    [InlineData("struct Box\n    func total(self -> i32\n        return 1\n    func other(self) -> i32 => 1\n", "Box.total", "PartGuessed 1:9", Signature, Body, End)]
    [InlineData("struct S\n    let x: i32\n", "S.x", "PartNotThere 1:8", Body, End)]
    [InlineData("func f() => 1\n", "f", "PartNotThere 0:5", End)]
    [InlineData("func f() => if a => 1\nelse => 2\n", "f", "PartNotThere 0:5", End)]
    [InlineData("struct S\n    func f() -> i32 => { 1 }\n    func g() => ()\n", "S.f", "EndUnsure 1:4", Whole, Signature, Body, After, End)]
    [InlineData("func f() => 1;\n", "f", "EndUnsure 0:0", Whole, Signature, Body, After, End)]
    [InlineData("func f() -> i32 =>\n\n    // the sum\n    1 + 2\nfunc g() => ()\n", "f", "EndUnsure 3:4", Whole, Signature, Body, After, End)]
    [InlineData("struct S\n    func f() =>\n        a()\n    func g() => ()\n", "S.f", "EndUnsure 2:8", Whole, Signature, Body, After, End)]
    [InlineData("func f() -> string => \"\"\"\n    abc\nfunc g() => ()\n", "f", "EndUnsure 1:4", Whole, Signature, Body, After, End)]
    [InlineData("struct S\n    /* c */ func y()\n        a()\n    let x: i32\n", "S.y", "StartShared 1:4", Whole, Before)]
    [InlineData("struct S\n    let x: i32 /* a\n    b */\n    let y: i32\n", "S.x", "EndUnsure 1:4", Whole, Signature, Body, After, End)]

    // SPEC F.4: a literal that is not closed takes the lines to the next quotation mark, and the next declaration with them.
    [InlineData("func f() -> string => \"n \\(g(1)\"\nfunc h() => print(\"x\")\nfunc k() => ()\n", "f", "EndUnsure 0:0", Whole, Signature, Body, After, End)]
    [InlineData("struct S\n    func f()\n        a(\"n \\(g(1)\")\n    func h() -> i32 => 1\n    func k() => print(\"x\", 2)\n", "S.f", "EndUnsure 3:4", Whole, Signature, Body, After, End)]

    // So does one of several lines, which ends where the next such literal begins; here its declaration has no Error, and the one behind it has. What looks like the text
    // of a literal or a comment is therefore not believed in a text with an Error, also where it is one.
    [InlineData("func f()\n    let a = \"\"\"abc\n\nfunc g() => print(\"\"\"x\"\"\")\nfunc h() => ()\n", "f", "EndUnsure 3:0", Whole, Signature, Body, After, End)]
    [InlineData("func f()\n    let a = \"\"\"abc\nfunc g() -> string => \"\"\"\nUsage: app\n\"\"\"\nfunc h() => ()\n", "f", "EndUnsure 2:0", Whole, Signature, Body, After, End)]
    [InlineData("func f()\n    let a = \"\"\"abc\n    b(\"n \\(g(1)\")\nfunc g() => print(\"x\")\nfunc h() => ()\n", "f", "EndUnsure 3:0", Whole, Signature, Body, After, End)]
    [InlineData("func f()\n    a(\"/*\", \"n \\(g(1)\")\nfunc g() => print(\"x\")\nfunc h() => ()\n", "f", "EndUnsure 2:0", Whole, Signature, Body, After, End)]
    [InlineData("func f()\n    a() // see \"\"\"\n    b(\"n \\(g(1)\")\nfunc g() => print(\"x\")\nfunc h() => ()\n", "f", "EndUnsure 3:0", Whole, Signature, Body, After, End)]
    [InlineData("func 5() => 0\nfunc usage() -> string => \"\"\"Usage: app\nhelp\n\"\"\"\nfunc h() => 3\n", "usage", "EndUnsure 2:0", Whole, Signature, Body, After, End)]
    [InlineData("func 5() => 0\nfunc f()\n    a()\n/* old\nb()\n*/\n    c()\nfunc h() => 3\n", "f", "EndUnsure 3:0", Whole, Signature, Body, After, End)]

    // What stands less deep is never taken for the declaration's in such a text, also where it would go on in something.
    [InlineData("func main()\n    if a\n        func step() => \"n \\(g(1)\"\n    else => print(\"x\")\n    b()\n", "main.step", "EndUnsure 2:8", Whole, Signature, Body, After, End)]
    [InlineData("func usage() -> string => \"\"\"Usage: app\nhelp\nfunc h() => 3\nfunc version() -> string => \"\"\"1.0\"\"\"\nfunc k() => 4\n", "usage", "EndUnsure 3:0", Whole, Signature, Body, After, End)]
    [InlineData("func usage() -> string => \"\"\"\nUsage: app\n\nfunc h() => 3\nfunc version() -> string => \"\"\"\n1.0\n\"\"\"\nfunc k() => 4\n", "usage", "EndUnsure 1:0", Whole, Signature, Body, After, End)]
    [InlineData("func run()\n    // all of src/*.kimi\n    let name = \"n \\(g(1)\"\nfunc h() => print(\"x\")\nfunc k() => ()\n", "run", "EndUnsure 3:0", Whole, Signature, Body, After, End)]
    public void APartThatIsNotSurelyThereIsNoPlace(string text, string name, string expected, params string[] refused)
    {
        var (session, state) = Lone(text);
        var given = Enum.GetNames<DeclarationPart>().Except(refused).ToArray();
        foreach (var part in refused)
        {
            var failure = Assert.Single(session.Prepare(state, [Named(state.Input, name, part, "x")]).Changes.Failures);
            Assert.Equal(expected, $"{failure.Reason} {failure.Places![0].Range.Start.Line}:{failure.Places[0].Range.Start.Character}");
            Assert.Equal((name, state.Input, 1), (failure.Name, failure.File, failure.Found));
            Assert.Equal(given, failure.Parts!.Select(static x => x.ToString()));
        }

        Assert.All(given, x => Assert.Empty(session.Prepare(state, [Named(state.Input, name, x, "x")]).Changes.Failures));
    }

    // A quotation within a part must stand there exactly once, wherever else it stands; the text takes its place as it is.
    [Theory]
    [InlineData("func f() => 1 + 1\nfunc g() => 1\n", "g", Body, "1", "2", "func f() => 1 + 1\nfunc g() => 2\n")]
    [InlineData("func f() => 1 + 1\nfunc g() => 1\n", "f", Whole, "+ 1\n", "", "func f() => 1 func g() => 1\n")]
    [InlineData("func f() => 1 + 1\nfunc g() => 1\n", "f", Body, "1", "2", "SeveralPlaces 2 in 0:12-0:17")]
    [InlineData("func f() => 1 + 1\nfunc g() => 1\n", "g", Signature, "1", "2", "NoPlace 0 in 1:0-1:8")]
    [InlineData("#if linux\n    func f() => 1\nfunc g() => 1\n", "f", Whole, "linux", "", "NoPlace 0 in 1:0-2:0")]
    [InlineData("func f() => 1 + 1\nfunc g() => 1\n", "f", Whole, "1\nfunc", "2", "NoPlace 0 in 0:0-1:0")]
    [InlineData("func f() => 1 + 1\nfunc g() => 1\n", "g", Whole, "1\nfunc", "2", "NoPlace 0 in 1:0-2:0")]

    // It takes what it quotes and nothing beside it, also where that is all of the declaration.
    [InlineData("// one\n#if linux\n    // two\n    func f() => 1\nfunc g() => 1\n", "f", Whole, "    func f() => 1\n", "", "// one\n#if linux\n    // two\nfunc g() => 1\n")]
    [InlineData("#if linux\nfunc f() => 1\nfunc g() => 1\n", "f", Whole, "f() => 1", "h() => 2", "#if linux\nfunc h() => 2\nfunc g() => 1\n")]
    public void AQuotationIsSoughtWithinAPart(string text, string name, string part, string quotation, string given, string expected)
    {
        var (session, state) = Lone(text);
        var (changes, candidate) = session.Prepare(state, [Named(state.Input, name, part, given, quotation)]);
        Assert.Empty(changes.LeftAbove);
        Assert.Equal(expected, changes.Failures is [var x] ? $"{x.Reason} {x.Found} in {Ranged(x.Searched!.Value)}" : candidate!.States[InputKey.File(state.Input)].Content!.Text);
    }

    // A name that writes every list is not in doubt, nor one whose last Name nothing unread has as a word.
    [Theory]
    [InlineData("pubic func total(x: i32) -> i32 => x\nfunc total(x: i64) -> i64 => x\n", "total(i64)", Body, "pubic func total(x: i32) -> i32 => x\nfunc total(x: i64) -> i64 => 3\n")]
    [InlineData("func f() => 1\npubic func g() => 2\n", "f", Body, "func f() => 3\npubic func g() => 2\n")]
    [InlineData("func f() => 1\npubic func off() => 2\n", "f", Body, "func f() => 3\npubic func off() => 2\n")]
    [InlineData("struct Box\n    let f: i32 = 1\npubic struct Box<T>\n    let f: i32 = 2\n", "Box.f", Whole, "struct Box\n3\npubic struct Box<T>\n    let f: i32 = 2\n")]
    public void ANameThatIsNotInDoubtGoesOn(string text, string name, string part, string expected)
    {
        var (session, state) = Lone(text);
        var (changes, candidate) = session.Prepare(state, [Named(state.Input, name, part, "3")]);
        Assert.Empty(changes.Failures);
        Assert.Equal(expected, candidate!.States[InputKey.File(state.Input)].Content!.Text);
    }

    // Edits by name go together as others do, all on the base: they overlap or not, and at one place the deeper text stands first, so that it is in what it was
    // meant for; else they stand in the order in which they are asked for.
    [Fact]
    public void EditsByNameGoTogether()
    {
        const string Text = "struct S\n    func m()\n        a()\nstruct N\n    let x: i32\n";
        var (session, state) = Lone(Text);
        DocumentEdit.Declared[] edits =
        [
            Named(state.Input, "S", After, "func s() => ()"),
            Named(state.Input, "N", Before, "func n() => ()"),
            Named(state.Input, "S", End, "    func e() => ()"),
            Named(state.Input, "S.m", End, "        b()"),
            Named(state.Input, "S.m", After, "    func l() => ()"),
        ];
        Assert.Equal("struct S\n    func m()\n        a()\n        b()\n    func e() => ()\n    func l() => ()\nfunc s() => ()\nfunc n() => ()\nstruct N\n    let x: i32\n", Made(edits));
        Assert.Equal("struct S\n    func m()\n        a()\n        b()\n    func l() => ()\n    func e() => ()\nfunc n() => ()\nfunc s() => ()\nstruct N\n    let x: i32\n", Made([.. edits.Reverse()]));
        Assert.Equal("func s() => ()\nstruct T\n    func k() => ()\nstruct N\n    let x: i32\n", Made(Named(state.Input, "S", Signature, "struct T"), Named(state.Input, "S", Before, "func s() => ()"), Named(state.Input, "S.m", Whole, "    func k() => ()")));
        Assert.Equal("2 Overlap 1", Made(Named(state.Input, "S", Body, string.Empty), Named(state.Input, "S.m", Whole, string.Empty)));
        Assert.Equal("2 Overlap 1", Made(Named(state.Input, "S", Whole, string.Empty), Named(state.Input, "S", Body, string.Empty)));
        Assert.Equal("2 NoDeclaration 0", Made(Named(state.Input, "S", Whole, string.Empty), Named(state.Input, "M", Body, string.Empty)));

        // At the end of a document without a line end each begins a line.
        (session, state) = Lone("struct S\n    let x: i32");
        Assert.Equal("struct S\n    let x: i32\n    let y: i32\nfunc s() => ()", Made(Named(state.Input, "S", After, "func s() => ()"), Named(state.Input, "S", End, "    let y: i32")));

        string Made(params DocumentEdit.Declared[] edits)
        {
            var (changes, candidate) = session.Prepare(state, edits);
            return candidate?.States[InputKey.File(state.Input)].Content!.Text ?? string.Join(", ", changes.Failures.Select(static x => $"{x.Edit} {x.Reason} {x.Other}"));
        }
    }

    // A line comment directly above a declaration is not part of it: it stays above what follows a deletion, above a new text and above one that is put before the
    // declaration, and is told; not where the edit begins elsewhere.
    [Theory]
    [InlineData("// one\n    // two\nfunc f() => 1\n", "f", Whole, "", "0:0-2:0")]
    [InlineData("a() // one\n/// far\n\n// near\n/// f's\nfunc f() => 1\n", "f", Whole, "", "3:0-4:0")]
    [InlineData("// one\n#if linux\n// two\nfunc f() => 1\n", "f", Whole, "// gone", "0:0-1:0")]
    [InlineData("// one\n#if linux\n    // two\n    func f() => 1\n", "f", Whole, "", "0:0-1:0")]
    [InlineData("#if linux\n    func e() => 0\n    // two\n    func f() => 1\n", "f", Whole, "", "2:0-3:0")]
    [InlineData("// one\n\nfunc f() => 1\n", "f", Whole, "", "")]
    [InlineData("// one\nfunc f() => 1\n", "f", Whole, "func g() => 1", "0:0-1:0")]
    [InlineData("// one\n/// f's\nfunc f() => 1\n", "f", Before, "func g() => 1", "0:0-1:0")]
    [InlineData("// one\n#if linux\n// two\nfunc f() => 1\n", "f", Before, "func g() => 1", "0:0-1:0")]
    [InlineData("// one\nfunc f() => 1\n", "f", After, "func g() => 1", "")]
    [InlineData("// one\nfunc f() => 1\n", "f", Body, "", "")]
    [InlineData("a() // one\nfunc f() => 1\n", "f", Whole, "", "")]

    // Nor are the directives before a whole that a new text replaces: they stay, and control only its first item.
    [InlineData("// one\n#if linux\n// two\nfunc f() => 1\n", "f", Whole, "func f() => h()\nfunc h() => 1", "#if 1:0-3:0")]
    [InlineData("#if linux\n#if debug // d\nfunc f() => 1\n", "f", Whole, "func g() => 1", "#if 0:0-2:0")]
    [InlineData("#Test\n#if linux\nfunc f() => 1\n", "f", Whole, "func g() => 1", "#if 1:0-2:0")]
    [InlineData("// one\n#Test\n#if linux\nfunc f() => 1\n", "f", Whole, "func g() => 1", "#if 2:0-3:0 0:0-1:0")]
    [InlineData("#if linux\n    func f() => 1\n", "f", Whole, "    func g() => 1", "")]
    [InlineData("#if linux\nfunc f() => 1\n", "f", Body, "2", "")]
    public void WhatStaysAboveAPlaceIsTold(string text, string name, string part, string given, string comment)
    {
        var (session, state) = Lone(text);
        var changes = session.Prepare(state, [new DocumentEdit.Delete(state.Input)]).Changes;
        Assert.Empty(changes.LeftAbove);
        changes = session.Prepare(state, [Named(state.Input, name, part, given)]).Changes;
        Assert.Equal(comment, string.Join(' ', changes.LeftAbove.Select(static x => $"{(x.Kind == LeftKind.Comment ? string.Empty : "#if ")}{Ranged(x.Place.Range)}")));
        Assert.All(changes.LeftAbove, x => Assert.Equal((1, state.Input, x.Place.Range.Start.Line + 1), (x.Edit, x.Place.File, x.Place.Line.Line)));
    }

    // Without a document a name is sought in all of the project's own sources, and where it stands says which one is edited.
    [Fact]
    public void WithoutADocumentEachSourceIsSearched()
    {
        var (session, state) = Project(
            "TestSources={\"sub/t.kimi\" \"sub/gone.kimi\" \"../out.kimi\"}",
            ("a.kimi", "group W\n    func a() => 1\n    func x(y: i32) => 1\ngroup V\n"),
            ("b.kimi", "group W\n    func b() => 2\n    func x() => 1\ngroup V\ngroup V\n"),
            ("sub/t.kimi", "group W\n    func t() => 3\n    func x() => 1\n"),
            ("../out.kimi", "func out() => 4\n"));
        session.Hold(state);
        foreach (var (name, file) in new[] { ("W.a", "a.kimi"), ("W.b", "b.kimi"), ("W.t", "sub/t.kimi"), ("W.x(i32)", "a.kimi") })
        {
            var (changes, candidate) = session.Prepare(state, [Named(state.Input, name, Body, "9")]);
            Assert.Equal(At(file), Assert.Single(changes.Changes).File);
            Assert.Contains("=> 9", candidate!.States[InputKey.File(At(file))].Content!.Text, StringComparison.Ordinal);
            Assert.Same(state, session.Prepare(candidate, [new DocumentEdit.Restore(At(file), state)]).Candidate);
        }

        Assert.Equal("SeveralDeclarations App.kimiproj 4: a.kimi 0 W!, b.kimi 0 W!, t.kimi 0 W!", Told(state.Input, "W"));
        Assert.Equal("SeveralDeclarations App.kimiproj 4: a.kimi 3 V!, b.kimi 3 -!, b.kimi 4 -!", Told(state.Input, "V"));
        Assert.Equal("SeveralDeclarations App.kimiproj 4: a.kimi 2 W.x(i32), b.kimi 2 W.x!, t.kimi 2 W.x!", Told(state.Input, "W.x"));
        Assert.Equal("SeveralDeclarations b.kimi 1: b.kimi 3 -!, b.kimi 4 -!", Told(At("B.kimi"), "V"));
        Assert.Equal("NoDeclaration App.kimiproj 4: ", Told(state.Input, "a"));
        Assert.Equal("NoDeclaration b.kimi 1: ", Told(At("b.kimi"), "W.a"));
        Assert.Equal("OutsideTheProject out.kimi", Told(state.Input, "out"));
        Assert.Equal("NotThere c.kimi", Told(At("c.kimi"), "W"));
        Assert.Equal("NoSource notes.txt", Told(At("notes.txt"), "W"));
        Assert.Equal("ProjectOrLockFile App.kimi.lock.json", Told(At("App.kimi.lock.json"), "W"));
        Assert.Equal("OutsideTheProject out.kimi", Told(At("../out.kimi"), "out"));

        // What could not be read in another document may be the one that is meant; where the document is named, that one is not searched.
        (session, state) = Project(string.Empty, ("a.kimi", "group W\n    func x(y: i32) => 1\n"), ("b.kimi", "group W\n    pubic func x(y: i64) => 2\n"));
        Assert.Equal("SeveralDeclarations App.kimiproj 2: a.kimi 1 W.x(i32), b.kimi 1 -", Told(state.Input, "W.x"));
        Assert.Empty(session.Prepare(state, [Named(At("a.kimi"), "W.x", Whole, "x")]).Changes.Failures);

        string Told(SourceIdentity file, string name)
        {
            var x = Assert.Single(session.Prepare(state, [Named(file, name, Whole, "x")]).Changes.Failures);
            return $"{x.Reason} {Path.GetFileName(x.File.Value)}{(x.Search is { } search ? $" {search.Files}: {string.Join(", ", x.Places!.Select(static x => $"{Path.GetFileName(x.File.Value)} {x.Range.Start.Line} {x.Name ?? "-"}{(x.InDocument ? "!" : string.Empty)}"))}" : string.Empty)}";
        }
    }

    // "None" says in which documents more may stand than was found; without the project's configuration nothing is searched.
    [Fact]
    public void ANameThatIsNotFoundTellsWhereItMayStillStand()
    {
        var (session, state) = Project(string.Empty, ("a.kimi", "func a() => 1\n"), ("b.kimi", "func b( => 1\nfunc 5() => 2\n"), ("c.kimi", "func c() => \"1\n"), ("d.kimi", "?"), ("e.kimi", "!"));
        var failure = Assert.Single(session.Prepare(state, [Named(state.Input, "f", Whole, "x")]).Changes.Failures);
        Assert.Equal((EditReason.NoDeclaration, 5, "b.kimi 1, c.kimi 0, d.kimi , e.kimi "), (failure.Reason, failure.Search!.Files, string.Join(", ", failure.Search.Gaps.Select(static x => $"{Path.GetFileName(x.File.Value)} {x.Unread}"))));
        Assert.Equal(EditReason.NotUtf8, Refused(session, state, At("d.kimi")));
        Assert.Equal(EditReason.NotRead, Refused(session, state, At("e.kimi")));
        (session, state) = Project("Targets={", ("a.kimi", "func f() => 1\n"));
        Assert.Equal(EditReason.ProjectNotLoaded, Refused(session, state, state.Input));
        (session, state) = Project("TestSources={\"a.kimi\" \"a.kimi\"}", ("a.kimi", "func f() => 1\n"));
        Assert.Equal(EditReason.ConfigurationRefused, Refused(session, state, state.Input));

        static EditReason Refused(Session session, Snapshot state, SourceIdentity file)
            => Assert.Single(session.Prepare(state, [Named(file, "f", Whole, "x")]).Changes.Failures).Reason;
    }

    // The list is made once for a content, which every state shares that has it.
    [Fact]
    public void TheListIsKeptWithItsContent()
    {
        var (session, state) = Project(string.Empty, ("a.kimi", "func a() => 1\n"), ("b.kimi", "func b() => 1\n"));
        var later = session.Prepare(state, [Named(state.Input, "a", Whole, string.Empty)]).Candidate!;
        var content = state.States[InputKey.File(At("b.kimi"))].Content!;
        Assert.Same(content, later.States[InputKey.File(At("b.kimi"))].Content);
        Assert.Same(content.Declarations(Service), content.Declarations(Service));
    }

    // SPEC 19.1, 19.3: whatever is deleted below a directive, nothing beside it is selected, or excluded, by that without an Error: with the directive at the item's
    // level, above a block, in another one, and with an arm of a #switch, which stays and then has no item.
    [Theory]
    [InlineData("#if linux\nfunc f() => 1\nfunc g() => 2\n", 2, 0, 0)]
    [InlineData("#if linux\n    func f() => 1\nfunc g() => 2\n", 1, 1, 0)]
    [InlineData("#if linux\n    func f() => 1\n    #if debug\n        func e() => 0\n    func d() => 0\nfunc g() => 2\n", 3, 1, 3)]
    [InlineData("#if windows\n    func f() => 1\n    func e() => 0\n#if linux\n    func f() => 2\nfunc g() => 2\n", 2, 0, 0)]
    [InlineData("struct S\n    #if linux\n        // why\n        #if debug\n            let x: i32\n\n    #if windows\n    #if debug\n        let y: i32\n    let z: i32\n", 2, 2, 0)]
    [InlineData(Switch, 3, 0, 0)]
    public void ADeletionLeavesItsNeighboursAsTheyAre(string text, int alone, int withADirective, int together)
    {
        var counts = new int[7];
        Assert.Empty(new Edited(text, counts).Differences);
        Assert.Equal((alone, withADirective, together), (counts[1], counts[2], counts[6]));
    }

    // Over every eighth stored program; the other ones by AllStoredPrograms.
    [Fact]
    public void StoredProgramsAreEditedByName() => Sweep(8);

    [Fact(Explicit = true)]
    public void AllStoredPrograms() => Sweep(1);

    internal static (Session Session, Snapshot State) Close(SourceIdentity input, Dictionary<SourceIdentity, string> files)
        => (new(input), Snapshot.Close(Service, input, key => key.Kind == InputKind.Listing ? new() { Names = [.. files.Keys.Where(x => InputKey.TryGetListing(x, out var listing) && listing == key).Select(static x => x.Value).Order(StringComparer.Ordinal)] } :
            !files.TryGetValue(key.Identity, out var text) ? DiskReader.Absent(key.Identity.Value) : text == "!" ? InputState.Unestablished(new(new UnauthorizedAccessException("denied"))) :
            new() { Content = text == "?" ? SourceContent.FromBytes([0xFF]) : SourceContent.FromText(text, false) }));

    private static void Sweep(int step)
    {
        var programs = WrittenDeclarationsTest.Programs().Where((_, i) => i % step == 0).ToArray();
        var counts = new int[7];
        var differences = programs.AsParallel().SelectMany(x => new Edited(x.Source, counts).Differences.Select(y => $"{x.Name}: {y}")).Order(StringComparer.Ordinal).ToArray();
        TestContext.Current.SendDiagnosticMessage($"{programs.Length} programs: {string.Join(", ", new[] { "named", "deleted", "deleted with a directive", "left with an Error", "names offered", "not sure", "deleted together" }.Zip(counts))}");
        Assert.True(differences.Length == 0, $"{differences.Length}\n{string.Join('\n', differences.Take(40))}");
        Assert.True(counts[0] > 3_000 / step && counts[1] > 1_500 / step && counts[2] > 0 && counts[4] > 100 / step && (counts[6] > 20 || step > 1), string.Join(", ", counts));
    }

    private static DocumentEdit.Declared Named(SourceIdentity file, string name, string part, string given, string? quotation = null) => new(file, name, Enum.Parse<DeclarationPart>(part), quotation, given);

    private static string Shown(string text) => text.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);

    private static string Ranged(SourceRange x) => $"{x.Start.Line}:{x.Start.Character}-{x.End.Line}:{x.End.Character}";

    private static SourceIdentity At(string file) => SourceIdentity.FromPath(Path.Combine(Folder, file));

    private static (Session Session, Snapshot State) Lone(string text) => Close(At("p.kimi"), new() { [At("p.kimi")] = text });

    // "?" is a document that is no UTF-8, "!" one that cannot be read.
    private static (Session Session, Snapshot State) Project(string settings, params (string File, string Text)[] sources)
        => Close(At("App.kimiproj"), new(sources.Select(static x => KeyValuePair.Create(At(x.File), x.Text))) { [At("App.kimiproj")] = $"OutputKind=\"Library\" {(settings.StartsWith("Targets", StringComparison.Ordinal) ? string.Empty : $"Targets={{\"{TargetProfile.Windows.Target}\"}} ")}{settings}" });

    // A text whose declarations are edited by their names, each in every way that keeps or changes the list by what it says; beside the same from the lexer's tokens,
    // from plain lines and from the containment of each record in each.
    private sealed class Edited
    {
        private readonly string source;
        private readonly int[] counts;
        private readonly Session session;
        private readonly Snapshot state;
        private readonly WrittenDeclarations written;
        private readonly (WrittenDeclaration Written, string[] Full, string[] Bare)[] named;
        private readonly string[][] selected;

        public Edited(string source, int[] counts)
        {
            (this.source, this.counts) = (source, counts);
            (this.session, this.state) = Lone(source);
            this.session.Hold(this.state);
            (this.written, this.named) = this.Read(source);
            this.selected = Selected(source);
            foreach (var x in this.named)
            {
                this.AskByName(x.Written, x.Full, x.Bare);
            }

            // Neighbors below one directive, in pairs and all together.
            foreach (var directive in this.written.Directives)
            {
                var below = this.named.Where(x => directive.ConditionEnd <= x.Written.Start && x.Written.End <= directive.End && this.named.Count(y => y.Full.SequenceEqual(x.Full)) == 1).ToArray();
                below = [.. below.Where(x => !below.Any(y => y.Written.Start < x.Written.Start && x.Written.End <= y.Written.End))];
                foreach (var some in below.Zip(below.Skip(1), static (x, y) => new[] { x, y }).Append(below).Where(static x => x.Length > 1))
                {
                    this.DeleteAll([.. some.Select(static x => x.Written)], [.. some.Select(static x => Written(x.Full, 0))]);
                }
            }
        }

        public List<string> Differences { get; } = [];

        // The text that the last edit made.
        private string Made { get; set; } = string.Empty;

        private static string[][] Selected(string source)
            => Array.ConvertAll<string, string[]>([TargetProfile.Windows.Target, "x86_64-unknown-linux-gnu"], target =>
            {
                var compilation = new Compilation(Service, new Project(Service));
                Assert.True(compilation.Prepare(target));
                compilation.Kotonoha.AddSource(new("p.kimi", source));
                return [.. KotoTree.Walk(compilation.Kotonoha.RootKoto).Select(x => x switch
                {
                    FunctionKoto { IsAnonymous: false, IsImplicitConstructor: false } function => function.Name,
                    PropertyKoto property => property.NameKoto.Span is var at ? source.Substring(at.Start, at.Length) : null,
                    AliasKoto alias => alias.Name,
                    DeclarationContainerKoto container => container.Name,
                    _ => null,
                }).Where(static x => x is { Length: > 0 } && x[0] != '<').Order(StringComparer.Ordinal)!];
            });

        // The words, and each other character of a token by itself: the lexer may read two as one.
        private static string[] Tokens(string text)
        {
            var compilation = new Compilation(Service, new Project(Service));
            var tokenizer = new Tokenizer(compilation.Diagnostics.GetOrAddCollection("names"), new SourceDocument("names", text));
            try
            {
                tokenizer.ReadAll();
                var tokens = new List<string>();
                foreach (var token in tokenizer.Tokens)
                {
                    var read = token.IsMissing ? string.Empty : text.Substring(token.Span.Start, token.Span.Length).Trim();
                    tokens.AddRange(read.Length != 0 && (char.IsLetterOrDigit(read[0]) || read[0] == '_') ? [read] : read.Select(static x => x.ToString()));
                }

                return [.. tokens];
            }
            finally
            {
                tokenizer.Dispose();
            }
        }

        // A name with other blanks than the source's, a line end among them.
        private static string Written(string[] tokens, int seed)
        {
            var random = new Random(seed);
            var text = new StringBuilder();
            foreach (var token in tokens)
            {
                var apart = text.Length != 0 && (char.IsLetterOrDigit(text[^1]) || text[^1] == '_') && (char.IsLetterOrDigit(token[0]) || token[0] == '_');
                text.Append(random.Next(8) switch { 0 => " ", 1 => "\n    ", _ when apart => " ", _ => string.Empty }).Append(token);
            }

            return text.ToString();
        }

        private (WrittenDeclarations Written, (WrittenDeclaration Written, string[] Full, string[] Bare)[] Named) Read(string text)
        {
            var written = WrittenDeclarations.Of(Service, new("p.kimi", text));
            return (written, [.. from x in written.Items where x.Name.Length != 0 let around = written.Items.Where(y => y.Name.Length != 0 && y.Start <= x.Start && x.End <= y.End && y.Header <= x.Header).OrderBy(static y => y.Header).ToArray() select (x, Joined(around, true), Joined(around, false))]);

            string[] Joined(WrittenDeclaration[] around, bool lists)
                => [.. around.SelectMany((x, i) => (string[])[.. i == 0 ? [] : new[] { "." }, .. Tokens(Of(x.Name)), .. lists ? List(x.Generics, "<", ">") : [], .. lists ? List(x.Parameters, "(", ")") : []])];

            string[] List(SourceSpan[]? entries, string open, string close) => entries is null ? [] : [open, .. entries.SelectMany((x, i) => (string[])[.. i == 0 ? [] : new[] { "," }, .. Tokens(Of(x))]), close];

            string Of(SourceSpan span) => text.Substring(span.Start, span.Length);
        }

        private void AskByName(WrittenDeclaration x, string[] full, string[] bare)
        {
            // The bare name: those without a list, else all; each name that is offered means the declaration at its place alone.
            var alike = this.named.Where(y => y.Bare.SequenceEqual(bare)).ToArray();
            var meant = alike.Any(y => y.Full.SequenceEqual(bare)) ? alike.Where(y => y.Full.SequenceEqual(bare)).ToArray() : alike;
            var unread = bare.SequenceEqual(meant[0].Full) ? 0 : this.written.Items.Count(y => y.Name.Length == 0 && Tokens(this.source[y.Header..y.End]).Contains(bare[^1]));
            var (place, failure) = this.Ask(Written(bare, x.Start), DeclarationPart.Signature, "x");
            this.Check(x, failure?.Reason is null or EditReason.EndUnsure or EditReason.PartGuessed ? meant.Length + unread == 1 : failure.Reason == EditReason.SeveralDeclarations && failure.Found == meant.Length + unread, $"the bare name means {failure?.Found ?? 1} for {meant.Length}");
            foreach (var offered in failure is { Reason: EditReason.SeveralDeclarations } ? failure.Places! : [])
            {
                var at = new SourceDocument("p.kimi", this.source).GetTextSpan(offered.Range);
                if (this.named.SingleOrDefault(y => y.Written.Name == at) is not { Written: not null } same)
                {
                    this.Check(x, offered.Name is null, "a name is offered for what could not be read");
                    continue;
                }

                this.Check(x, offered.Name is null == this.named.Count(y => y.Full.SequenceEqual(same.Full)) > 1, $"{offered.Name ?? "no name"} is offered");
                if (offered.Name is { } name)
                {
                    Interlocked.Increment(ref this.counts[4]);
                    (place, failure) = this.Ask(name, DeclarationPart.Signature, "x");
                    this.Check(x, failure is null ? place.Start == same.Written.Header && place.End == same.Written.SignatureEnd : failure.Reason is EditReason.EndUnsure or EditReason.PartGuessed && failure.Places![0].Range == offered.Range, $"{name} is offered and means another");
                }
            }

            if (this.named.Count(y => y.Full.SequenceEqual(full)) != 1)
            {
                return;
            }

            // Its own text changes nothing, in each part that it gives.
            Interlocked.Increment(ref this.counts[0]);
            var called = Written(full, x.Start + 1);
            var (first, behind) = (this.LineStart(x.Start), this.NextLine(x.End));
            (place, failure) = this.Ask(called, DeclarationPart.Whole, this.source[first..behind]);
            if (failure is not null)
            {
                Interlocked.Increment(ref this.counts[5]);
                this.Check(x, failure.Reason is EditReason.EndUnsure or EditReason.StartShared && !this.written.Complete, $"its whole is refused by {failure.Reason}");
                return;
            }

            this.Check(x, place.End == behind && place.Start >= first && this.IsOfDirectives(first, place.Start), "another whole");
            var body = this.LineStart(x.Body.Start);
            var lines = this.source[body..x.Body.Start].Trim().Length == 0;
            foreach (var (part, from, to) in new[] { (DeclarationPart.Whole, place.Start, place.End), (DeclarationPart.Signature, x.Header, x.SignatureEnd), (DeclarationPart.Body, lines ? body : x.Body.Start, lines ? behind : x.Body.End) })
            {
                var change = this.session.Prepare(this.state, [new DocumentEdit.Declared(this.state.Input, called, part, null, this.source[from..to])]);
                this.Check(x, ReferenceEquals(change.Candidate, this.state) || (part != DeclarationPart.Whole && (x.Guessed || x.Body.Length == 0)), $"its own {part} changes it");
            }

            this.Insert(x, called, DeclarationPart.Before, first);
            this.Insert(x, called, DeclarationPart.After, behind);
            this.Delete(x, called, first, behind);
        }

        // One more function is one more in the list, and all others are as they were.
        private void Insert(WrittenDeclaration x, string called, DeclarationPart part, int at)
        {
            var indent = new string(' ', x.Start - this.LineStart(x.Start));
            var (place, failure) = this.Ask(called, part, $"{indent}func added_1() => ()");
            this.Check(x, failure is null && place == new SourceSpan(at, 0), $"{part} stands elsewhere");
            var (written, named) = this.Read(this.Made);
            this.Check(x, named.Select(static x => string.Concat(x.Full)).Where(static x => !x.EndsWith("added_1()", StringComparison.Ordinal)).SequenceEqual(this.named.Select(static x => string.Concat(x.Full))) && written.Items.Count == this.written.Items.Count + 1, $"{part} changes another");
        }

        private void Delete(WrittenDeclaration x, string called, int first, int behind)
        {
            var (place, failure) = this.Ask(called, DeclarationPart.Whole, string.Empty);
            this.Check(x, failure is null && place.Start <= first && place.End == behind && this.IsOfDirectives(place.Start, first), "takes another line");
            Interlocked.Increment(ref this.counts[place.Start < first ? 2 : 1]);
            this.DeleteAll([x], [called]);
        }

        // What is deleted goes with what stands in it, and nothing else becomes selected, or is not any more, without an Error.
        private void DeleteAll(WrittenDeclaration[] all, string[] called)
        {
            var (changes, candidate) = this.session.Prepare(this.state, [.. called.Select(x => new DocumentEdit.Declared(this.state.Input, x, DeclarationPart.Whole, null, string.Empty))]);
            if (changes.Failures.Count != 0)
            {
                this.Check(all[0], all.Length > 1 && !this.written.Complete, "is not deleted");
                return;
            }

            Interlocked.Add(ref this.counts[6], all.Length > 1 ? 1 : 0);
            var made = candidate!.States[InputKey.File(this.state.Input)].Content!.Text!;
            var (written, named) = this.Read(made);
            if (!this.written.Complete || !written.Complete)
            {
                Interlocked.Increment(ref this.counts[3]);
                return;
            }

            var gone = this.named.Where(y => all.Any(x => x.Start <= y.Written.Start && y.Written.End <= x.End)).ToArray();
            this.Check(all[0], named.Select(static x => string.Concat(x.Full)).SequenceEqual(this.named.Except(gone).Select(static x => string.Concat(x.Full))), "its deletion changes the list otherwise");
            foreach (var (before, after) in this.selected.Zip(Selected(made)))
            {
                var left = before.ToList();
                this.Check(all[0], after.All(left.Remove), $"the deletion of {string.Join(", ", called)} selects another");
                var names = gone.SelectMany(y => this.source.Substring(y.Written.Name.Start, y.Written.Name.Length).Split('.')).Select(static x => x.Trim()).ToList();
                this.Check(all[0], left.TrueForAll(names.Remove), $"the deletion of {string.Join(", ", called)} excludes {string.Join(' ', left)}");
            }
        }

        private (SourceSpan Place, EditFailure? Failure) Ask(string name, DeclarationPart part, string given)
        {
            var (changes, candidate) = this.session.Prepare(this.state, [new DocumentEdit.Declared(this.state.Input, name, part, null, given)]);
            this.Made = candidate?.States[InputKey.File(this.state.Input)].Content!.Text ?? string.Empty;
            return changes.Failures is [var failure] ? (default, failure) : (changes.Changes[0].Edits is [var first, ..] edits ? SourceSpan.FromBounds(first.Start, edits[^1].End) : default, null);
        }

        // Whether the lines from one to in front of another are blank, comments or those of directives.
        private bool IsOfDirectives(int from, int to)
        {
            for (var line = from; line < to; line = this.NextLine(line))
            {
                if (this.source[line..this.NextLine(line)].Trim() is not ("" or ['/', '/', ..]) && !this.written.Directives.Any(x => this.LineStart(x.Start) <= line && line < x.ConditionEnd))
                {
                    return false;
                }
            }

            return true;
        }

        private int LineStart(int at) => this.source.LastIndexOfAny(['\r', '\n'], Math.Max(at - 1, 0), at == 0 ? 0 : at) + 1;

        private int NextLine(int at)
        {
            var end = this.source.IndexOfAny(['\r', '\n'], at);
            return end < 0 ? this.source.Length : end + (this.source.AsSpan(end).StartsWith("\r\n") ? 2 : 1);
        }

        private void Check(WrittenDeclaration x, bool holds, string difference)
        {
            if (!holds)
            {
                this.Differences.Add($"{this.source.Substring(x.Name.Start, x.Name.Length)} at {x.Header}: {difference}");
            }
        }
    }
}
