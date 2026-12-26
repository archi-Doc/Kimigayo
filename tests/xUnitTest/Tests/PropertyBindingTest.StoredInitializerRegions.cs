// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a stored Property's initializer may leave in its written Type: no region of the initializer's own body (SPEC 11.6, 15.3.2).</summary>
public partial class PropertyBindingTest
{
    private const string PayloadE = "enum E {a}\n    A(ref/i32 during a)\n    B\n";
    private const string MainUnit = "public func main() => ()\n";

    // SPEC 11.6, 15.3.2, 15.4.2: a stored Property's Type is written, so its initializer is an executable body with an expected Type: a region
    // that nothing in it determines is its own, and one that the Type names is fitted to it: a default value (which has no stored Type), an
    // annotation, and a `do` local whose region's value is `static` or the struct's own slot `a`, as `let` and as `var` (k-dovarrd-v was the
    // located Unsupported_Kd while the Type came from the initializer).
    [Theory]
    [InlineData(PayloadE + "func takeE(e: E) -> i32 => 0\nfunc f(n: i32 = takeE(E.B)) -> i32 => n\n" + MainUnit, "")] // r13-default-take-s
    [InlineData("struct H {a}\n    public let n: i32\n    public init(x: ref/i32 during a) => self.n = 1\nfunc takeH(h: H) -> i32 => 0\nfunc f(n: i32 = takeH(H.init($abort(\"x\")))) -> i32 => n\n" + MainUnit, "")] // r13b-default-take-fn-s
    [InlineData(PayloadE + "func f(e: E during static = E.B) -> i32 => 0\n" + MainUnit, "")] // p-def-ann-v
    [InlineData(PayloadE + "struct S {r}\n    public let e: E during r = E.B\n" + MainUnit, "")] // p-f-ann-slot-v
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d: O during static = label w: do\n        let t = O.init(p: Option<ref/i32 during static>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "")] // m-dost-v
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d: O during static = label w: do\n        let t = O.init(p: Option<ref/i32 during static>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32, z: ref/i32 during static) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "")] // w-dorefst-v
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S {a}\n    public let d: O during a = label w: do\n        let t = O.init(p: Option<ref/i32 during a>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(s: ref/S{q}) -> Option<ref/i32 during q.a> => s.d.p\n\n" + MainUnit, "")] // k-dovarsl-v
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d: O during static = label w: do\n        var t = O.init(p: Option<ref/i32 during static>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "")] // k-dovarrd-v
    [InlineData(PayloadE + "struct S\n    public var e: E during static = label w: do\n        let y: i32 = 7\n        exit to w E.A(y@ref)\n    public init() => ()\n" + MainUnit, "ComparisonLoanConflict_Kd 6:9; UnsatisfiedOriginRelation_Kd 7:23")] // b-init-do-i: the borrow of the block's own local
    [InlineData(PayloadE + "struct S\n    public var e: E during static = label w: do\n        let y: i32 = 7\n        exit to w if y == 7 => E.B else => .B\n    public init() => ()\n" + MainUnit, "")] // b-init-do-v
    public void AWrittenStoredTypeTakesItsInitializersRegions(string source, string records) => AssertRecordsAt(source, records);

    // SPEC 11.6, 15.6 (the route attacker's programs of c1b-3 commit L): a Field of a written Type `E during r` read through the instance
    // keeps the Loan that a write stored in it: the write of its source before the read is invalid, after it valid.
    [Theory]
    [InlineData(PayloadE + "struct S {r}\n    public var e: E during r = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "ComparisonLoanConflict_Kd 16:13")] // c-ann-var-local-i
    [InlineData(PayloadE + "struct S {r}\n    public var e: E during r = E.B\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    Console.writeLine(\"\\(peek(s@ref))\")\n", "")] // c-ann-var-local-v
    public void AWrittenFieldKeepsTheLoanAWriteStores(string source, string records) => AssertRecordsAt(source, records);

    private static void AssertRecordsAt(string source, string records)
    {
        var lines = source.Split('\n');
        Assert.Equal(
            records.Length == 0 ? [] : records.Split("; "),
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + Position(x.Span)));

        string Position(Kimi.Diagnostics.SourceSpan? span)
        {
            if (span is not { } value)
            {
                return string.Empty;
            }

            var line = 0;
            var start = 0;
            while (line < lines.Length && start + lines[line].Length < value.Start)
            {
                start += lines[line].Length + 1;
                line++;
            }

            return $" {line + 1}:{value.Start - start + 1}";
        }
    }
}
