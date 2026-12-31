// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public sealed partial class OriginSyntaxDiagnosticTest
{
    // SPEC 3.3.2, 15.3.1: malformed braces, or braces that their place does not take, are one record at the marked syntax ('§' pairs).
    [Theory]
    [InlineData("Slice<T>{§}§", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("ref{§}§/T", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{§,§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Pair{a: §}§", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{§_§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin§}§", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin §_§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin §static§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{a §b§}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Slice<T>{a §=§ x}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Slice<T>{a §=>§ x}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Pair{x, §b§: y}", "MisplacedSyntax_Kd", "Unexpected Origin slot Name")]
    [InlineData("Pair{b: y, §x§}", "ExpectedSyntax_Kd", "Expected Origin slot Name")]
    [InlineData("Pair{b: y, §x§, z}", "ExpectedSyntax_Kd", "Expected Origin slot Name")]
    [InlineData("Slice<T>{(a and §origin§)}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin §origin§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("raw{§_§}/T", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("ref{a, §b§}/T", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("raw{a, §b§}/T", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("ref{§x: a§}/T", "MisplacedSyntax_Kd", "Unexpected Origin slot Name")]
    [InlineData("owner§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("obj§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("rc§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("arc§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("ref{a}§{b}§/T", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("Slice<T>{a}§{b}§", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("ref{a}/T §during§ b", "ExpectedSyntax_Kd", null)]
    [InlineData("Slice<T>{a} §during§ b", "ExpectedSyntax_Kd", null)]
    [InlineData("(T)§{a}§", "OriginBracesTarget_Kd", null)]
    [InlineData("(T, U)§{a}§", "OriginBracesTarget_Kd", null)]
    [InlineData("[2 of T]§{a}§", "OriginBracesTarget_Kd", null)]
    [InlineData("(ref{a}/T)§{b}§", "OriginBracesTarget_Kd", null)]
    [InlineData("Slice<T>{a}§/§U", "ExpectedSyntax_Kd", null)]
    [InlineData("A.B{a}§/§U", "ExpectedSyntax_Kd", null)]
    [InlineData("i32{a}§/§U", "ExpectedSyntax_Kd", null)]
    [InlineData("Outer{§_§}.In", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Outer{origin§}§.In{b}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Outer{a}.In{b §c§}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Outer{a}§{b}§.In", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("Outer{a}§<§T>.In", "ExpectedSyntax_Kd", null)]
    [InlineData("A{a}.B{b}§/§U", "ExpectedSyntax_Kd", null)]
    [InlineData("s{§$§}/T", "ExpectedSyntax_Kd", "Expected Name")]
    public void MalformedBracesAreOneRecord(string type, string code, string? message)
        => OneRecord("func f(x: " + type + ") => ()", code, message);

    // SPEC 15.3.2, 15.3.4, F.8 OriginHeader: the header of a struct, an enum or a callable signature holds `origin` declarations alone; any other entry is one
    // record, whatever stands beside it. A Contract and a group read none.
    [Theory]
    [InlineData("struct S {§}§", "Expected Name")]
    [InlineData("struct S {origin§}§", "Expected Name")]
    [InlineData("struct S {origin §_§}", "Expected Name")]
    [InlineData("struct S {origin §static§}", "Expected Name")]
    [InlineData("struct S {origin §origin§}", "Expected Name")]
    [InlineData("struct S {origin a, §b§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§a§, origin b}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§a§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§a§, b}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§owns§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§origins§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("enum E {§a§}\n    None", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§static§, origin a}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§_§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§_§, _, origin a}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§a.b§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§a and b§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§x: origin a§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {§a: b§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("enum E {origin a, §b§}\n    None", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S {origin a §b§}", "Expected '}'")]
    [InlineData("struct S {origin a§:§ b}", "Expected '}'")]
    [InlineData("contract K §{§origin a}", null)]
    [InlineData("struct §{§origin a}", "Expected Name")]
    [InlineData("func f {§}§ (x: i32) => ()", "Expected Name")]
    [InlineData("func f {§a§} (x: ref/ref{a}/i32) => ()", "Expected Origin declaration 'origin Name'")]
    [InlineData("func f {origin a, §b§} (x: ref/ref{a}/i32) => ()", "Expected Origin declaration 'origin Name'")]
    [InlineData("func f {§static§} (x: i32) => ()", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S\n    public init {§_§} (x: i32) => ()", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S\n    public computed n: i32\n        get {§a§} (self: ref/Self) => 0", "Expected Origin declaration 'origin Name'")]
    [InlineData("let f = func [] {§a§} (x: ref/ref{a}/i32) => ()", "Expected Origin declaration 'origin Name'")]
    [InlineData("func f(g: {§a§} (ref/ref{a}/i32) -> ()) => ()", "Expected Origin declaration 'origin Name'")]
    [InlineData("func f(g: {origin a, §b§} (ref/ref{a}/i32) -> ()) => ()", "Expected Origin declaration 'origin Name'")]
    public void HeaderBracesAreOneRecord(string marked, string? message) => OneRecord(marked, "ExpectedSyntax_Kd", message);

    // SPEC F.5, F.6, F.8, F.9: no word and no parentheses after a Type give an Origin, and no group with an Origin heads a path: what stands there is
    // any other text, whose record is the place's own. `during` and `from` are Names (2.5).
    [Theory]
    [InlineData("func f(x: ref/i32 §during§ a) => ()")]
    [InlineData("func f(x: ref/i32 §from§ a) => ()")]
    [InlineData("func f(x: ref/i32 §zuring§ a) => ()")]
    [InlineData("func f(x: ref/i32? §during§ a) => ()")]
    [InlineData("func f(x: raw/i32 §during§ self) => ()")]
    [InlineData("func f(x: Slice<T> §during§ s) => ()")]
    [InlineData("func f(x: (ref/i32 §during§ a, i32)) => ()")]
    [InlineData("func f(x: [2 of ref/i32 §during§ a]) => ()")]
    [InlineData("func f(x: Option<ref/i32 §during§ a>) => ()")]
    [InlineData("func f(x: (ref/i32 §during§ a) -> i32) => ()")]
    [InlineData("func f(x: ref/i32) -> ref/i32 §during§ x\n    return x")]
    [InlineData("struct S\n    let r: ref/i32 §during§ a")]
    [InlineData("struct S: B §during§ a")]
    [InlineData("contract D: C §during§ a")]
    [InlineData("alias Outer §during§ static")]
    [InlineData("func f(x: ref/i32)\n    let y = x@ref/i32 §during§ x")]
    [InlineData("func f(x: ref/i32) -> i32 => (Outer §during§ x).helper()")]
    [InlineData("func f(x: ref/i32)\n    let y: ref/i32 = x\n    during §x§\n    return")]
    [InlineData("func f(x: C.X§(§a)) => ()")]
    [InlineData("func f(x: T.(C).X§(§a)) => ()")]
    [InlineData("contract C\n    associate X§(§a)")]
    [InlineData("func f<T>(x: T)\n    T is C§(§a)\n    return")]
    [InlineData("struct S: B§(§a)")]
    [InlineData("struct S<U>\n    Self is X§(§a) when U is Copy")]
    [InlineData("func f(x: (Outer{a})§.§In) => ()")]
    [InlineData("func f(x: i32)\n    let y = x@((Outer{a})§.§In)")]
    public void TheOldNotationIsAnyOtherText(string marked) => OneRecord(marked, "ExpectedSyntax_Kd", null);

    // The parentheses stand where the item's `is` is expected; its requirement is read from them, as from any other text there.
    [Theory]
    [InlineData("contract C\n    associate X§(§a) is Copy")]
    [InlineData("struct S\n    associate C.X§(§a) is i32")]
    [InlineData("struct S<T>\n    T.(C).X§(§a) is Copy")]
    public void ParenthesesBeforeIsAreAnyOtherText(string marked)
    {
        var errors = Parse(marked.Replace("§", string.Empty, StringComparison.Ordinal)).Diagnostics.Finalize(rejected: true).Diagnostics;
        Assert.All(errors, static x => Assert.Equal("ExpectedSyntax_Kd", x.Code));
        Assert.Contains(errors, x => x.Span!.Value == new SourceSpan(marked.IndexOf('§', StringComparison.Ordinal), 1));
    }

    // SPEC F.6.1: an alias takes no body, whatever its lines are: one record for the block.
    [Theory]
    [InlineData("alias Outer§\n    a outlives b\n    b outlives a§\nfunc f() => ()", "MisplacedSyntax_Kd")]
    public void AnAliasTakesNoBody(string marked, string code)
        => Assert.Equal(code, Assert.Single(Parse(marked.Replace("§", string.Empty, StringComparison.Ordinal)).Diagnostics.Finalize(rejected: true).Diagnostics).Code);

    // SPEC 15.3.4, F.8: `origin` names no Origin in a relation either, also in parentheses.
    [Theory]
    [InlineData("a outlives §origin§")]
    [InlineData("§origin§ outlives a")]
    [InlineData("(§origin§) outlives a")]
    [InlineData("a outlives (§origin§ and a)")]
    [InlineData("a outlives a.§origin§")]
    public void ARelationNamesNoOriginOrigin(string clause) => OneRecord("func f(x: ref{origin a}/i32)\n    " + clause + "\n    return", "ExpectedSyntax_Kd", "Expected Name");

    // SPEC 15.3.3, 23.1.2, F.3.2: `outlives` alone makes a line an Origin clause. A line with another operator is what it is anywhere: a statement in a body, and
    // no item of a struct, a requirement or an associated Type. No Name of it is an Origin there, and an independent failure is reported beside it.
    [Theory]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    a == b\n    return 0\nfunc g(z: ref/i32) -> i32 => f(z, z)", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:10 b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> i32\n    (a and b) == c\n    return 0", "UnresolvedBinding_Kd 2:6 a | UnresolvedBinding_Kd 2:12 b | UnresolvedBinding_Kd 2:18 c")]
    [InlineData("func f(x: ref{origin a}/i32) -> i32\n    a == static\n    return 0", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:10 static")]
    [InlineData("struct S {origin a, origin b}\n    a == b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32", "ExpectedSyntax_Kd 2:5 a")]
    [InlineData("contract K<X>\nstruct S {origin a}\n    Self is K<ref{origin r}/i32>\n    r == a\n    public let v: ref{a}/i32", "ExpectedSyntax_Kd 4:5 r")]
    [InlineData("contract C\n    func f(self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n        a == b", "ExpectedSyntax_Kd 3:9 a")]
    [InlineData("contract C\n    associate Item{origin a, origin b}\n        a == b", "AttachedOriginRelation_Kd 3:9 a")]
    [InlineData("struct S\n    let v: i32\n    public computed p: i32\n        get(self: ref{origin a}/Self)\n            a == static\n            return self.v", "UnresolvedBinding_Kd 5:13 a | UnresolvedBinding_Kd 5:18 static")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    a == b\n    b == a\n    return 0", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:10 b | UnresolvedBinding_Kd 3:5 b | UnresolvedBinding_Kd 3:10 a")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    a == b\n    let n: i32 = true\n    return n", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:10 b | TypeMismatch_Kd 3:18 true")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    a > b\n    ()", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:9 b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    a = b\n    ()", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:9 b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    a != b\n    ()", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:10 b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    a < b\n    ()", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:9 b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    a <= b\n    ()", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:10 b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    a >= b\n    ()", "UnresolvedBinding_Kd 2:5 a | UnresolvedBinding_Kd 2:10 b")]
    public void ALineWithoutOutlivesIsNoRelation(string program, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    // SPEC F.7, F.8, 19.1, 23.1.2: under a required accessor and an associated Type stand Origin clauses alone. Each other item is one record: a directive with what it
    // selects, a line of a body, a Constraint, an effect item and a broken clause; in excluded syntax too (19.4). The clauses beside it hold: the witness needs the first.
    [Theory]
    [InlineData("self outlives o", "")]
    [InlineData("", "IncompatibleContractImplementation_Kd 6:9 Self is Cell, ")]
    [InlineData("self outlives o\n                #if debug\n                    o outlives self", "AttachedOriginRelation_Kd 6:17 #")]
    [InlineData("#if true\n                o outlives self\n                self outlives o", "AttachedOriginRelation_Kd 5:17 #")]
    [InlineData("#switch\n                    #case true\n                        o outlives self\n                self outlives o", "AttachedOriginRelation_Kd 5:17 #")]
    [InlineData("self outlives o\n                o outlive self\n                return self.v@ref", "AttachedOriginRelation_Kd 6:17 o | AttachedOriginRelation_Kd 7:17 return")]
    [InlineData("self outlives o\n                Self is Copy\n                effect confined", "AttachedOriginRelation_Kd 6:17 Self | AttachedOriginRelation_Kd 7:17 effect")]
    public void ARequiredAccessorTakesOriginClausesAlone(string items, string records)
        => this.ALineWithoutOutlivesIsNoRelation(
            "struct Outer {origin o}\n    public contract Cell\n        property item: ref{o}/i32\n            get()\n" + (items.Length == 0 ? string.Empty : "                " + items + "\n") + "    public struct Held\n        Self is Cell\n        let v: i32\n        public init(v: i32) => self.v = v\n        public computed item: ref{self}/i32\n            get() => self.v@ref",
            records);

    [Theory]
    [InlineData("contract Source\n    associate Item{origin a, origin b}\n        #if debug\n            a outlives b\n        b outlives a\n    func other(self) -> i32", "AttachedOriginRelation_Kd 3:9 #")]
    [InlineData("contract Source\n    #if false\n        property item: ref{self}/i32\n            get()\n                #if true\n                    static outlives self", "AttachedOriginRelation_Kd 5:17 #, excluded in this Compilation")]
    public void ADirectiveSelectsNoOriginClauseOfAnAttachedList(string program, string records) => this.ALineWithoutOutlivesIsNoRelation(program, records);

    // SPEC F.10.1, 7.5, 23.1.2: where a clause may stand, a line that begins as one and has another Name in place of `outlives` is one record, no Name of it is judged and
    // the region goes on: a Constraint and a clause behind it keep their places, and what needs the relation is reported.
    // The line alone is no body that falls through. A clause with `origin` in front of it, the spelling before Q-1713, is such a line. A Property takes no clause, so
    // below it the one behind the line is misplaced.
    [Theory]
    [InlineData("func pick<T>(a: ref/T, b: ref/T, c: ref/T) -> ref{a}/T\n    b outlive a\n    T is Copy\n    c outlives b\n    return c", "ExpectedSyntax_Kd 2:7 outlive | UnprovenOriginRelation_Kd 5:12 c")]
    [InlineData("func pick<T>(a: ref/T, b: ref/T) -> ref{a}/T\n    T iss Copy\n    b outlives a\n    return b", "ExpectedSyntax_Kd 2:7 iss")]
    [InlineData("func f(a: i32) -> i32\n    retrun a", "ExpectedSyntax_Kd 2:12 a")]
    [InlineData("func pick(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    origin b outlives a\n    return b", "ExpectedSyntax_Kd 2:12 b | UnprovenOriginRelation_Kd 3:12 b")]
    [InlineData("struct S {origin a, origin b}\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32", "ExpectedSyntax_Kd 2:5 origin")]
    [InlineData("struct Ends {origin a, origin b}\n    a outlive b\n    public let first: ref{a}/i32\n    public let last: ref{b}/i32\n    public init(first: ref{a}/i32, last: ref{b}/i32)\n        self.first = first\n        self.last = last\n    public func both(self: ref/Self) -> ref{b}/i32 => self.first", "ExpectedSyntax_Kd 2:5 a | UnprovenOriginRelation_Kd 8:55 self.first")]
    [InlineData("contract Picks\n    func pick(self: ref/Self, a: ref/i32, b: ref/i32) -> ref{a}/i32\n        b outlive a", "ExpectedSyntax_Kd 3:9 b")]
    [InlineData("struct Cell {origin x, origin y}\n    x outlives y\n    let v: ref{x}/i32\n    computed w: ref{y}/i32\n        x outlive y\n        x outlives y\n        get(self: ref/Self) => self.v", "ExpectedSyntax_Kd 5:9 x | MisplacedSyntax_Kd 6:9 x outlives y")]
    public void ABrokenClauseIsOneRecord(string program, string records) => this.ALineWithoutOutlivesIsNoRelation(program, records);

    // SPEC 11.1, 15.3.3: a clause below a Property is misplaced behind an accessor too, behind one with an unavailable modifier and behind a line that is no accessor.
    [Theory]
    [InlineData("        abstract get => 1\n        a outlives b", "UnavailableFeature_Kd 6:9 abstract | MisplacedSyntax_Kd 7:9 a outlives b")]
    [InlineData("        get(self: ref/Self) => self.x\n        a outlive b\n        a outlives b", "ExpectedSyntax_Kd 7:9 a | MisplacedSyntax_Kd 8:9 a outlives b")]
    public void AClauseBehindAnAccessorIsMisplaced(string accessors, string records)
        => this.ALineWithoutOutlivesIsNoRelation("struct S {origin a, origin b}\n    a outlives b\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public computed y: ref{b}/i32\n" + accessors, records);

    // SPEC F.10.1, 23.1.2: a line that is no Origin expression is a statement: its tree stays and is judged, and the Name behind it is one record.
    [Theory]
    [InlineData("struct D\n    public let v: i32\n    public init(v: i32) => self.v = v\n    drop => ()\nfunc take(d: D) -> () => ()\nfunc go(x: i32) -> () => ()\nfunc f(c: bool)\n    if c\n        missing(1)\n    else => go(1) bar", "UnresolvedBinding_Kd 9:9 missing | ExpectedSyntax_Kd 10:19 bar")]
    [InlineData("struct P\n    public let v: i32\n    public init(v: i32)\n        self.v = v foo", "ExpectedSyntax_Kd 4:20 foo")]
    public void AStatementKeepsItsRecordsBeforeAName(string program, string records) => this.ALineWithoutOutlivesIsNoRelation(program, records);

    // SPEC F.4.6, 15.3.3: a deeper line that begins with "." goes on with either side of a clause.
    [Theory]
    [InlineData("    b\n        .source outlives a\n", "")]
    [InlineData("    a outlives b\n        .source\n", "UnprovenOriginRelation_Kd 7:12 b.value")]
    public void AClauseGoesOnInADeeperLine(string clause, string records)
        => this.ALineWithoutOutlivesIsNoRelation("struct V {origin source}\n    public let value: ref{source}/i32\n    public func run(self: ref/Self) -> () => ()\nfunc pick(a: ref/i32, b: V) -> ref{a}/i32\n" + clause + "    return b.value", records);

    // SPEC 8.5.4, F.6.2: an associated Type's declaration is a header too; its specification also holds `_`.
    [Theory]
    [InlineData("contract C\n    associate X{§}§", "Expected Name")]
    [InlineData("contract C\n    associate X{§step§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("contract C\n    associate X{§step§, b}", "Expected Origin declaration 'origin Name'")]
    [InlineData("contract C\n    associate X{§step§} is Copy", "Expected Origin declaration 'origin Name'")]
    [InlineData("contract C\n    associate X{§_§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("contract C\n    associate X{§_§} is Copy", "Expected Origin declaration 'origin Name'")]
    [InlineData("contract C\n    associate X{origin a, §b§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("contract C\n    associate X{§s: origin a§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("contract C\n    associate X{origin§}§", "Expected Name")]
    [InlineData("contract C\n    associate X{origin a, §a.b§}", "Expected Origin declaration 'origin Name'")]
    [InlineData("struct S\n    associate C.X{§}§ is i32", "Expected Name")]
    [InlineData("struct S\n    associate C.X{§step§} is i32", "Expected Name")]
    [InlineData("struct S\n    associate C.X{§s: step§} is i32", "Expected Name")]
    [InlineData("struct S\n    associate X{_, §a§} is i32", "Expected Name")]
    [InlineData("struct S\n    associate (C).X{§s: _§} is i32", "Expected Name")]
    [InlineData("contract D: C\n    associate C.X{§step§} is i32", "Expected Name")]
    public void FamilyBracesAreOneRecord(string marked, string message) => OneRecord(marked, "ExpectedSyntax_Kd", message);

    // SPEC F.6.1, F.8: a header, a family's parameters and what a callable refuses are one list each, so a "{" after it is any other text there,
    // such as a body in braces.
    [Theory]
    [InlineData("struct S {origin a} §{§\n    public let v: i32\n    public let w: i32\n}")]
    [InlineData("struct S {origin a} §{§}")]
    [InlineData("struct S {origin a}§{§b}")]
    [InlineData("contract C\n    associate X{origin a}§{§origin b}")]
    public void AHeaderIsOneList(string marked) => OneRecord(marked, "ExpectedSyntax_Kd", null);

    // SPEC F.9.1: braces in an expression are a segment's, before "."; a path's Name alone takes them.
    [Theory]
    [InlineData("C{§}§.init(r)", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("C{origin§}§.init(r)", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("C{§_§}.init(r)", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("C{r §s§}.init(r)", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("C{r}§{r}§.init(r)", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("f(x)§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("x[0]§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("1§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("(C)§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("x@follow§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("C§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("C§{§r} + 1", "ExpectedSyntax_Kd", null)]
    [InlineData("g§{§r}(1)", "ExpectedSyntax_Kd", null)]
    [InlineData("f(x)§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("a + C§{§r} is T", "ExpectedSyntax_Kd", null)]
    [InlineData("x@i64?§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("b §{§ }", "ExpectedSyntax_Kd", null)]
    [InlineData("C.init§{§r}.x", "ExpectedSyntax_Kd", "Expected '('")]
    [InlineData("x@uniq§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("x@ref§{§r}?{r}", "ExpectedSyntax_Kd", null)]
    [InlineData("x@copy§{r}§.y", "OriginBracesTarget_Kd", null)]
    public void BracesInAnExpressionAreOneRecord(string expression, string code, string? message)
        => OneRecord("func f(r: ref/i32)\n    let z = " + expression, code, message);

    // A block in braces, as other languages write it, holds no Origins: the record stays at its "{", as C{r} before anything but "." has it.
    [Theory]
    [InlineData("if a §{§ return 1 }")]
    [InlineData("if a §{§ if a { if a { return 1 } } }")]
    [InlineData("if C§{§r}")]
    [InlineData("if a@move §{§ return 1 }")]
    [InlineData("while a@copy §{§ return 1 }")]
    [InlineData("for i in a@ref §{§ return 1 }")]
    [InlineData("match a@uniq §{§ true => 1 }")]
    [InlineData("if x is T §{§ return 1 }")]
    [InlineData("while a §{§ return 1 }")]
    [InlineData("for i in 0..3 §{§ return 1 }")]
    [InlineData("match a §{§ true => 1 }")]
    [InlineData("T§{§r} is Copy")]
    [InlineData("a.b§{§r} = 1")]
    public void BracesThatHoldABlockAreNoOrigins(string item)
        => OneRecord("func f<T>(r: ref/i32)\n    " + item + "\n    return 0", "ExpectedSyntax_Kd", null);

    // What follows a list is looked up once for each "{" that an expression reaches, so a line of nested ones is read in linear time (a
    // quadratic reading of these does not end).
    [Theory]
    [InlineData("if a { ", "a", " }")]
    [InlineData("b { ", "b", " }")]
    [InlineData("C{", "r", "}.x")]
    public void NestedBracesAreOneRecordInLinearTime(string open, string inner, string close)
    {
        const int depth = 100_000;
        var source = "func f(r: ref/i32)\n    " + string.Concat(Enumerable.Repeat(open, depth)) + inner + string.Concat(Enumerable.Repeat(close, depth));
        Assert.Equal("ExpectedSyntax_Kd", Assert.Single(Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics).Code);
    }

    // SPEC 13.5.1, 13.6.4, F.5, F.6.2: the places whose Name takes no braces.
    [Theory]
    [InlineData("let z = x@§ref{r}/i32§", "MisplacedSyntax_Kd")]
    [InlineData("let z = x@C{r}.In§(§1)", "MisplacedSyntax_Kd")]
    [InlineData("let z = x is §C{r}§.In", "MisplacedSyntax_Kd")]
    [InlineData("let z = x is C.In§{§r}", "ExpectedSyntax_Kd")]
    [InlineData("let z = x is §C{r}§.In and a", "MisplacedSyntax_Kd")]
    [InlineData("let z = match x\n        C§{§r}.E.Some(let v) => 1\n        _ => 0", "ExpectedSyntax_Kd")]
    [InlineData("let z = match x\n        E<i32>§{§r}.Some(let v) => 1\n        _ => 0", "ExpectedSyntax_Kd")]
    [InlineData("let z = match x\n        E.Some§{§r}(let v) => 1\n        _ => 0", "ExpectedSyntax_Kd")]
    public void APlaceWithoutOriginsTakesNoBraces(string item, string code)
        => OneRecord("func f(r: ref/i32)\n    " + item, code, null);

    [Theory]
    [InlineData("contract P: C\n    effect C.take§{§a} confined")]
    [InlineData("contract P: C\n    effect O{origin§}§.C.take confined")]
    public void AnEffectItemKeepsItsBracesToItsSegments(string marked) => OneRecord(marked, "ExpectedSyntax_Kd", null);

    [Theory]
    [InlineData("owner{}/T", "BorrowOriginSemantics_Kd ExpectedSyntax_Kd")] // The Semantics and the list fail independently.
    [InlineData("(T){a b}", "OriginBracesTarget_Kd ExpectedSyntax_Kd")]
    [InlineData("(Outer during a).In", "ExpectedSyntax_Kd ExpectedSyntax_Kd")] // The word, and the path of a group.
    [InlineData("(ref{a, b}/T, Slice<T>{}, ref{a}{b}/T)", "DuplicateBorrowOrigin_Kd ExpectedSyntax_Kd DuplicateBorrowOrigin_Kd")]
    public void IndependentFailuresOfBracesEachReport(string type, string codes)
        => Assert.Equal(codes, string.Join(' ', Parse("func f(x: " + type + ") => ()").Diagnostics.Finalize(rejected: true).Diagnostics.Select(static x => x.Code)));

    private static void OneRecord(string marked, string code, string? message)
    {
        var start = marked.IndexOf('§', StringComparison.Ordinal);
        var error = Assert.Single(Parse(marked.Replace("§", string.Empty, StringComparison.Ordinal)).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal((code, new SourceSpan(start, marked.LastIndexOf('§') - start - 1)), (error.Code, error.Span!.Value));
        Assert.StartsWith(message ?? string.Empty, error.Message, StringComparison.Ordinal);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.False(string.IsNullOrWhiteSpace(error.Label));
    }
}
