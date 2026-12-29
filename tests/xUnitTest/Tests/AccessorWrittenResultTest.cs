// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>An accessor writes no result Type (SPEC 11.3, 11.4).</summary>
public class AccessorWrittenResultTest
{
    // A former arrow is one record, from the arrow to the end of its Type, or the arrow alone where no Type follows. The Type is dropped: the
    // accessor keeps its Property's Type, and its clauses, its body and the accessors after it are read. Each row: the program's records.
    [Theory]
    [InlineData("struct S\n    var n: i32 = 0\n    public computed p: i32\n        get() => self.n\n        set(value: i32) => self.n = value\n", "")]
    [InlineData("struct S\n    var n: i32 = 0\n    public computed p: i32\n        get() -> Missing => self.n\n        set(value: i32) -> () => self.n = value\n", "MisplacedSyntax_Kd 4:15 -> Missing | MisplacedSyntax_Kd 5:25 -> ()")]
    [InlineData("struct S\n    var n: i32 = 0\n    public computed p: i32\n        get() -> i32 => \"x\"\n        set(value: i32) -> () => self.n = \"y\"\n", "MisplacedSyntax_Kd 4:15 -> i32 | TypeMismatch_Kd 4:25 \"x\" | MisplacedSyntax_Kd 5:25 -> () | TypeMismatch_Kd 5:43 \"y\"")]
    [InlineData("struct S\n    public computed p: i32\n        get() ->\n            return 1\n", "MisplacedSyntax_Kd 3:15 ->")]
    [InlineData("struct S\n    var n: i32 = 0\n    public computed p: i32\n        get()\n            -> i32\n            return self.n\n        set(value: i32) => self.n = value\n", "MisplacedSyntax_Kd 5:13 -> i32")]
    [InlineData("struct S\n    public computed p: i32\n        get -> i32 => 1\n", "MissingSyntax_Kd 3:12  | MisplacedSyntax_Kd 3:13 -> i32")]
    [InlineData("struct S\n    public computed p: i32\n        get() -> => 1\n", "MisplacedSyntax_Kd 3:15 ->")]
    [InlineData("struct S\n    public computed p: (i32) -> i32\n        get() -> (i32) -> i32 => func (n) => n\n", "MisplacedSyntax_Kd 3:15 -> (i32) -> i32")]
    [InlineData("struct S\n    public var n: i32 = 0\n        get -> i32\n        private set\n    public init() => ()\n", "MisplacedSyntax_Kd 3:13 -> i32")]
    [InlineData("contract C\n    property p: i32\n        get() -> i32\n        set(value: i32) -> ()\n", "MisplacedSyntax_Kd 3:15 -> i32 | MisplacedSyntax_Kd 4:25 -> ()")]
    [InlineData("struct Two {origin a, origin b}\n    let x: ref{a}/i32\n    let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public computed first: ref{b}/i32\n        get() -> ref{b}/i32\n            a outlives b\n            return self.x\n", "MisplacedSyntax_Kd 8:15 -> ref{b}/i32")]
    public void AWrittenResultIsOneRecordAndDropped(string program, string records) => AssertRecords(program, records);

    // PLAN G3824: the getter's one result is its Property's Type, so no form of that Type is compared with a second text of it: a Function Type with
    // an omitted Origin, two Origins that the Type's clauses make one, and a Type that a Constraint identifies.
    [Theory]
    [InlineData("struct Button\n    public init() => ()\n    public computed handler: (ref/i32) -> i32\n        get() => func (n) => n@follow\n")]
    [InlineData("struct S {origin a, origin b}\n    a outlives b\n    b outlives a\n    public let f: ref{a}/i32\n    public let g: ref{b}/i32\n    public init(f: ref{a}/i32, g: ref{b}/i32)\n        self.f = f\n        self.g = g\n    public computed x: ref{a}/i32\n        get() => self.g\n")]
    [InlineData("contract Has\n    associate Item\nstruct W<T>\n    T is Has\n    T.(Has).Item is i32\n    let n: i32\n    public init(n: i32) => self.n = n\n    public computed x: T.(Has).Item\n        get() => self.n\n")]
    public void AGettersResultIsItsPropertysType(string program) => AssertRecords(program, string.Empty);

    // SPEC 11.3, 14.2.2, 14.9.2: a setter, and a getter whose header is Unit, written so or by a projection, discards what its body reads and completes with Unit;
    // an operand of `return` must fit Unit. A header that nothing makes Unit takes the value.
    [Theory]
    [InlineData("    public computed p: ()\n        get() => self.n\n", "")]
    [InlineData("    public computed p: ()\n        get()\n            return self.n\n", "TypeMismatch_Kd 10:20 self.n")]
    [InlineData("    public computed p: Nothing.(Has).Item\n        get() => self.n\n", "")]
    [InlineData("    public computed p: Nothing.(Has).Item\n        get()\n            return self.n\n", "TypeMismatch_Kd 10:20 self.n")]
    [InlineData("    public computed p: T.(Has).Item\n        get() => self.n\n", "TypeMismatch_Kd 9:18 self.n")]
    [InlineData("    public computed p: i32\n        get() => self.n\n        set(value: i32)\n            self.n = value\n            return 123\n", "TypeMismatch_Kd 12:20 123")]
    public void AUnitAccessorDiscardsAndReturnsNothing(string accessors, string records)
        => AssertRecords("contract Has\n    associate Item\nstruct Nothing\n    Self is Has\n    associate Has.Item is ()\nstruct S<T>\n    T is Has\n" + accessors + "    var n: i32\n    public init(n: i32) => self.n = n\n", records);

    private static void AssertRecords(string program, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "public func main() => ()\n")));
}
