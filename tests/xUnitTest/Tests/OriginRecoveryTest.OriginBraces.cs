// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class OriginRecoveryTest
{
    [Theory]
    [InlineData("ref{}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{own}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{static, static}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{static}{static}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{static}/i32 during b", "ExpectedSyntax_Kd")]
    [InlineData("ref{x: static}/i32", "MisplacedSyntax_Kd")]
    [InlineData("owner{static}/i32", "BorrowOriginSemantics_Kd")]
    [InlineData("View<i32>{static, source: static}", "MisplacedSyntax_Kd")]
    [InlineData("View<i32>{origin}", "ExpectedSyntax_Kd")]
    public void MalformedBracesEstablishNoTypeAndKeepIndependentErrors(string type, string code)
        => this.MalformedAnnotationsEstablishNoTypeAndKeepIndependentErrors(type, code);

    // SPEC 23.1.2: a Type before a token that its place does not take, or with a list that is cut or refused, keeps the records of the names it writes.
    // `own` and `_` name no Origin, so the syntax record alone stands at them.
    [Theory]
    [InlineData("Y 5", "UnresolvedBinding_Kd 2:11 Y | ExpectedSyntax_Kd 2:13 5")]
    [InlineData("Y{a} 5", "UnresolvedBinding_Kd 2:11 Y{a} | MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:16 5")]
    [InlineData("V{a} 5", "MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:16 5")]
    [InlineData("V{static} 5", "ExpectedSyntax_Kd 2:21 5")]
    [InlineData("Option<Y{a} 5>", "UnresolvedBinding_Kd 2:18 Y{a} | MissingOriginBinding_Kd 2:20 a | ExpectedSyntax_Kd 2:23 5")]
    [InlineData("Option<Y>{a} 5", "UnresolvedBinding_Kd 2:18 Y | MissingOriginBinding_Kd 2:21 a | ExpectedSyntax_Kd 2:24 5")]
    [InlineData("Y{a b}", "UnresolvedBinding_Kd 2:11 Y{a b} | MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:15 b")]
    [InlineData("Y{own}", "UnresolvedBinding_Kd 2:11 Y{own} | ExpectedSyntax_Kd 2:13 own")]
    [InlineData("V{own, a b}", "MissingOriginBinding_Kd 2:18 a | ExpectedSyntax_Kd 2:20 b")]
    [InlineData("Y{s: a, b}", "UnresolvedBinding_Kd 2:11 Y{s: a, b} | MissingOriginBinding_Kd 2:16 a | ExpectedSyntax_Kd 2:19 b | MissingOriginBinding_Kd 2:19 b")]
    [InlineData("ref{a b}/Y", "MissingOriginBinding_Kd 2:15 a | ExpectedSyntax_Kd 2:17 b | UnresolvedBinding_Kd 2:20 Y")]
    [InlineData("ref{a, b}/i32", "MissingOriginBinding_Kd 2:15 a | DuplicateBorrowOrigin_Kd 2:18 b | MissingOriginBinding_Kd 2:18 b")]
    public void ATypeBesideARejectedPartKeepsTheRecordsOfItsNames(string type, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("struct V {origin s}\nfunc f(v: " + type + ") => ()\npublic func main() => ()\n")));

    // Beside a list that the text cuts, or braces refused on a layer above it, a Type's name has no omitted slot of its own; the names in them bind.
    [Theory]
    [InlineData("P<i32>{static b}", "ExpectedSyntax_Kd b")]
    [InlineData("P<i32>{a b}", "MissingOriginBinding_Kd a, ExpectedSyntax_Kd b")]
    [InlineData("owner{nope}/P<i32>", "BorrowOriginSemantics_Kd {nope}, MissingOriginBinding_Kd nope")]
    public void ARejectedListLeavesNoOmittedSlot(string type, string records)
        => Assert.Equal(records, string.Join(", ", DiagnosticCorpus.LocatedRecords("struct P<T> {origin s}\n    public let r: ref{s}/T\nstruct S\n    public let x: " + type + "\npublic func main() => ()\n").Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2].Split(',')[0]}")));

    // SPEC 23.1.2: a stored Type (a Field's, a payload's, a base), a specification's right-hand side, an alias's target and a literal's header form over an
    // entry that failed, so a slot that the list omits where none may be has its own record, and a literal has none for what its header gives it. With every
    // other slot written, the entry's record stands alone.
    [Theory]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\nstruct F\n    public let p: P{s: nosuch}", "MissingOriginBinding_Kd 5:19 P{s: nosuch} | MissingOriginBinding_Kd 5:24 nosuch, the Type, which writes no Origin header")]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\nstruct F\n    public let p: P{s: nosuch, t: static}", "MissingOriginBinding_Kd 5:24 nosuch, the Type, which writes no Origin header")]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\nstruct F {origin q}\n    public let p: P{s: q.zz}", "MissingOriginBinding_Kd 5:19 P{s: q.zz} | InvalidOriginBinding_Kd 5:24 q.zz")]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\nstruct F\n    public let p: obj/P{s: nosuch}", "MissingOriginBinding_Kd 5:23 P{s: nosuch} | MissingOriginBinding_Kd 5:28 nosuch, the Type, which writes no Origin header")]
    [InlineData("struct V {origin s}\n    Self is Copy\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct S {origin q}\n    public let x: V{nosuch}\n        get() -> V{q} => storage\n    public init(x: V{q}) => self.x = x", "MissingOriginBinding_Kd 6:21 nosuch, the Origin header")]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\nenum F\n    A(P{s: nosuch})\n    B", "MissingOriginBinding_Kd 5:7 P{s: nosuch} | MissingOriginBinding_Kd 5:12 nosuch, the Type, which writes no Origin header")]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\nenum F\n    A(P{s: nosuch, t: static})\n    B", "MissingOriginBinding_Kd 5:12 nosuch, the Type, which writes no Origin header")]
    [InlineData("open struct B {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\n    public init(x: ref{s}/i32, y: ref{t}/i32)\n        self.x = x\n        self.y = y\nstruct D : B{s: nosuch}\n    public init(x: ref{static}/i32) : base(x, x) => ()", "MissingOriginBinding_Kd 7:12 B{s: nosuch} | MissingOriginBinding_Kd 7:17 nosuch, the Type, which writes no Origin header")]
    [InlineData("open struct B {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\n    public init(x: ref{s}/i32, y: ref{t}/i32)\n        self.x = x\n        self.y = y\nstruct D : B{s: nosuch, t: static}\n    public init(x: ref{static}/i32) : base(x, x) => ()", "MissingOriginBinding_Kd 7:17 nosuch, the Type, which writes no Origin header")]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\ncontract C\n    associate Item\nstruct S\n    Self is C\n    associate Item is P{s: nosuch}", "MissingOriginBinding_Kd 8:23 P{s: nosuch} | MissingOriginBinding_Kd 8:28 nosuch")]
    [InlineData("struct P {origin s, origin t}\n    public let x: ref{s}/i32\n    public let y: ref{t}/i32\ncontract C\n    associate Item\nstruct S\n    Self is C\n    associate Item is P{s: nosuch, t: static}", "MissingOriginBinding_Kd 8:28 nosuch")]
    [InlineData("alias H => Outer<i32>{s: nosuch}.Helpers\nstruct Outer<T> {origin s, origin t}\n    public group Helpers\n        public func identity(value: T) -> T => value@move", "InvalidOriginBinding_Kd 1:1 alias | MissingOriginBinding_Kd 1:26 nosuch")]
    [InlineData("alias H => Outer<i32>{s: nosuch, t: static}.Helpers\nstruct Outer<T> {origin s, origin t}\n    public group Helpers\n        public func identity(value: T) -> T => value@move", "MissingOriginBinding_Kd 1:26 nosuch")]
    [InlineData("func f(q: ref/i32) -> i32\n    let e = func [] () -> Option<ref{nosuch}/i32> => .None\n    return 0", "MissingOriginBinding_Kd 2:38 nosuch")]
    [InlineData("func f(q: ref/i32) -> i32\n    let e = func [] () -> Option<ref{q and nosuch}/i32> => .None\n    return 0", "MissingOriginBinding_Kd 2:44 nosuch")]
    [InlineData("func f(q: ref/i32) -> i32\n    let e = func [] () -> Option<ref{static}/i32> => .None\n    return 0", "")]
    public void AFailedEntryRestsAndItsTypeForms(string program, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    // SPEC 11.3, 23.1.2: an accessor's Type beside its Property's. Where one of them rests on a failed entry their Origins are not compared; two Types that
    // differ in more than their Origins, at any depth, are a mismatch of their own.
    [Theory]
    [InlineData("let x: V{nosuch}\n        get() -> i32 => 0", "MissingOriginBinding_Kd 8:21 | TypeMismatch_Kd 9:9")]
    [InlineData("var x: V{nosuch}\n        get\n        set(value: i32) -> () => ()", "MissingOriginBinding_Kd 8:21 | TypeMismatch_Kd 10:9")]
    [InlineData("computed x: Option<V{q}>\n        get() -> Option<V{p}> => .None", "TypeMismatch_Kd 9:9")]
    [InlineData("let x: Option<V{nosuch}>\n        get() -> Option<i32> => .None", "MissingOriginBinding_Kd 8:28 | TypeMismatch_Kd 9:9")]
    [InlineData("var x: V{nosuch}\n        get\n        set(value: V{q}) -> () => ()", "MissingOriginBinding_Kd 8:21")]
    [InlineData("computed x: Option<V{nosuch}>\n        get() -> Option<V{q}> => .None", "MissingOriginBinding_Kd 8:33")]
    [InlineData("let x: V{q}\n        get() -> V{nosuch} => storage", "MissingOriginBinding_Kd 9:20")]
    [InlineData("let x: V{nosuch}\n        get() -> V{nosuch} => storage", "MissingOriginBinding_Kd 8:21 | MissingOriginBinding_Kd 9:20")]
    [InlineData("let x: Option<V{q}>\n        get() -> Option<V{p}> => .None", "TypeMismatch_Kd 9:9")]
    [InlineData("computed x: Option<ref/i32>\n        get(self: ref{origin a}/Self) -> Option<ref{origin r}/i32>\n            origin r == nosuch\n            return .None", "MissingOriginBinding_Kd 10:25")]
    [InlineData("computed x: Option<ref/i32>\n        get(self: ref{origin a}/Self) -> Option<ref{origin r}/i32>\n            origin r == a\n            return .None", "")]
    [InlineData("computed x: (V{q}, V{q})\n        get(self: ref{origin a}/Self) -> (V{p}, V{origin r})\n            origin r == nosuch\n            return $abort(\"no\")", "TypeMismatch_Kd 9:9 | MissingOriginBinding_Kd 10:25")]
    [InlineData("computed x: (V{q}, V{q})\n        get(self: ref{origin a}/Self) -> (V{q}, V{origin r})\n            origin r == nosuch\n            return $abort(\"no\")", "MissingOriginBinding_Kd 10:25")]
    public void AnAccessorsTypeIsComparedButForAnOriginThatRests(string property, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("struct V {origin s}\n    Self is Copy\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct S {origin q, origin p}\n    public let a: ref{q}/i32\n    public let b: ref{p}/i32\n    public " + property + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ').Take(2)))));

    // SPEC 15.3.4, 23.1.2: an entry in a nested header, or in a local that such a header names, is bound before the value that it reads has a Type; its
    // failure there is no record, and the binding at the statement decides.
    [Theory]
    [InlineData("func f() -> i32\n    let xs: Array<i32> = [1, 2]\n    var total: i32 = 0\n    for item in xs\n        func h(v: ref{item}/i32) -> i32 => v@follow\n        total = total + h(item)\n    return total")]
    [InlineData("func f() -> i32\n    let xs: Array<i32> = [1, 2]\n    var total: i32 = 0\n    for item in xs\n        let r: ref{item}/i32 = item\n        func h(v: ref{r}/i32) -> i32 => v@follow\n        total = total + h(r)\n    return total")]
    public void AnEntryBoundBeforeItsValueIsDecidedAtTheStatement(string program)
        => Assert.Empty(DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n"));
}
