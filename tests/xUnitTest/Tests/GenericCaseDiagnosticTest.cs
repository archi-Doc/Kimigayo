// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 8.15, 23.1.1, 23.1.2: a problem that only some Semantics cases of a generic definition find carries those cases as its
// `case` Reason fact, names them in its Note and relates the Semantics bindings it names; a problem every case finds shows no
// case; the cases of each definition are bounded before its parts are checked.
public sealed class GenericCaseDiagnosticTest
{
    // G1514's twins (AnInstanceFormedOverAPairSlotIsCheckedInEachCase, its invalid counterparts and
    // GenericStorageEmissionTest.APairSlotInstanceDropsItsFieldInEachCase): a non-Copy struct whose `drop` prints its id, a pair struct
    // without a `drop`, and a `main` calling `caller` in the owner case (T = Res) and in the uniq case.
    internal const string Res = "struct Res\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop\n        match self.id\n" +
        "            1 => Console.writeLine(\"Res 1 dropped\")\n            2 => Console.writeLine(\"Res 2 dropped\")\n" +
        "            3 => Console.writeLine(\"Res 3 dropped\")\n            4 => Console.writeLine(\"Res 4 dropped\")\n            _ => Console.writeLine(\"Res other dropped\")\n";

    internal const string Plain = "struct Plain<h/V>\n    h is owner or uniq\n    public var b: V\n    public init(b: V) => self.b = b@move\n";

    internal const string BothCasesMain = "public func main()\n    caller(Res.init(1), Res.init(2))\n    Console.writeLine(\"owner call done\")\n    var u = Res.init(4)\n" +
        "    caller(Res.init(3), u@uniq)\n    Console.writeLine(\"uniq call done\")\n";

    private const string Main = "public func main() -> ()\n    var n: i32 = 1\n    f(n, 9)\n";

    private const string Conflict = "func f<s/T>(value: s/T, x: T) -> ()\n    s is owner or uniq\n    T is Copy\n    var v = value@move\n    let local = v\n    v@follow = x\n    _ = local@follow\n" + Main;

    private const string Borrow = "borrow that created the loan";

    private const string Retained = "later use of the value retaining the conflicting loan";

    // A direct generic call's callees (ADirectCallPassesNoLoanWithoutARelationInAnyCase): `q: t/U` writable where t is uniq; `e` by value or borrowed.
    private const string Put = "func put<t/U>(e: (U, ref{origin w}/i32), q: t/U)\n    t is owner or uniq\n    U is Copy\n    return\n";

    private const string PutBorrowed = "func put<t/U>(e: ref/(U, ref{origin w}/i32), q: t/U)\n    t is owner or uniq\n    U is Copy\n    return\n";

    // A direct call and a destruction whose substitution binds a pair slot (ACallInTheCaseKeepsItsInstanceFormed).
    private const string Peek = "func peek<t/U>(value: t/U, seen: U = value@follow) -> U\n    t is owner or uniq\n    U is Copy\n    return seen\n";

    private const string FarContracts = "contract Rb<s/U>\n    associate P\n    s is ref or uniq\ncontract Ow<s/U>\n    associate Q\n    s is owner\ncontract E1<s/U>\n    associate X is Rb<s/U>\ncontract E2<s/U>\n    associate Y is Ow<s/U>\n";

    private const string FarParameters = "x: s/U, p: ref/T.(E1<s/U>).X.(Rb<s/U>).P, v: ref/V) -> i32\n    T is E1<s/U>\n";

    private const string FarUse = "let n: Option<ref/V.(E2<s/U>).Y.(Ow<s/U>).Q> = .None\n";

    private const string Holder = "struct Holder<h/V>\n    h is owner or uniq\n    public var b: V\n    public init(b: V) => self.b = b@move\n    drop => ()\n";

    private const string Outer = "struct Outer<k/W>\n    k is owner or uniq\n    public var inner: Holder<k/W>\n    public init(inner: Holder<k/W>) => self.inner = inner@move\n";

    private const string Mix = "struct Mix<h/V, W>\n    h is owner or uniq\n    public var b: V\n    public var w: W\n    public init(b: V, w: W)\n        self.b = b@move\n        self.w = w@move\n";

    private const string Pairs = Res + Holder + Plain + Outer + Mix;

    private const string EmptyMain = "public func main() => ()\n";

    // 33 nested tuples (ADeepContractInputIsReadInTheCallsCase): the part between them lies 34 entries down, past Binding's
    // StorageBound and HandedBound.
    private const string Open = "(i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, ";

    private const string Nest = Open + Open + Open;

    private const string Close = ")))))))))))))))))))))))))))))))))";

    [Fact]
    public void AProblemOfOneCaseNamesTheCaseAndItsBinding()
    {
        var error = Assert.Single(DiagnosticCorpus.Check(Conflict).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), DiagnosticSeverity.Error, DiagnosticCategory.Language), (error.Code, error.Severity, error.Category));
        Assert.Equal(Conflict.IndexOf("v@follow = x", StringComparison.Ordinal), error.Span!.Value.Start);
        var fact = Assert.Single(error.Reason!);
        Assert.Equal(("case", "s = uniq"), (fact.Name, fact.Value));
        Assert.Contains("Found under the Semantics case s = uniq (SPEC 8.15)", error.Note, StringComparison.Ordinal);
        // Related locations are ordered by role name (DIAGNOSTICS.md §4.4). Since the MIR decides acceptance (R6-check H5), the record is
        // A5's: it relates the borrow that created the Loan and the later use that retains it (H3b T49, class 3).
        Assert.Collection(
            error.Related!,
            x => Assert.Equal(
                ("borrow", Conflict.IndexOf("local = v", StringComparison.Ordinal) + 8, "v", Borrow),
                (x.Role, x.Span!.Value.Start, Text(Conflict, x.Span), x.Label)),
            x => Assert.Equal(("declaration", "s/T", "the Semantics binding s"), (x.Role, Text(Conflict, x.Span), x.Label)),
            x => Assert.Equal(("loan", "local@follow", Retained), (x.Role, Text(Conflict, x.Span), x.Label)));
    }

    // DIAGNOSTICS "Semantics cases": a found set that is no product lists its cases, binders by `, ` and cases by `; ` (Binding's
    // Semantics-case renderer, DECISIONS BU-82); each binding it names is related.
    [Fact]
    public void ACaseSetThatIsNoProductListsItsCases()
    {
        var source = "func f<t/U, s/T>(value: s/t/U) -> ()\n    s is owner or uniq\n    t is owner or uniq\n    U is Copy\n    let local = value\n    _ = value\n" +
            "    _ = local\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        const string Cases = "t = owner, s = uniq; t = uniq, s = owner; t = uniq, s = uniq";
        Assert.Equal(("case", Cases), (Assert.Single(error.Reason!).Name, error.Reason![0].Value));
        Assert.Contains($"Found under the Semantics cases {Cases} (SPEC 8.15)", error.Note, StringComparison.Ordinal);
        Assert.Equal(["the Semantics binding t", "the Semantics binding s"], error.Related!.Where(static x => x.Role == "declaration").Select(static x => x.Label));
    }

    [Fact]
    public void AProblemOfEveryCaseShowsNoCase()
    {
        var source = "func f<s/T>(value: s/T, x: T) -> ()\n    s is owner or uniq\n    T is Copy\n    var m: i32 = 1\n    let r = m@uniq\n    m = 2\n    _ = r@follow\n    _ = value\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        Assert.Equal(source.IndexOf("m = 2", StringComparison.Ordinal), error.Span!.Value.Start);
        Assert.Null(error.Reason);
        Assert.DoesNotContain("Semantics case", error.Note ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal([("borrow", "m@uniq", Borrow), ("loan", "r@follow", Retained)], error.Related!.Select(x => (x.Role, Text(source, x.Span), x.Label)));
    }

    [Fact]
    public void TheCasesOfSeveralBindersAreFactored()
    {
        var source = "func f<s/T, t/U>(value: s/T, other: t/U, x: T) -> ()\n    s is owner or uniq\n    t is owner or uniq\n    T is Copy\n    U is Copy\n    var v = value@move\n    let local = v\n    v@follow = x\n    _ = local@follow\n    _ = other\n" +
            "public func main() -> ()\n    var n: i32 = 1\n    var m: i32 = 2\n    f(n, m, 9)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        var fact = Assert.Single(error.Reason!);
        Assert.Equal(("case", "s = uniq"), (fact.Name, fact.Value)); // t is found under both of its cases and is omitted.
        Assert.Collection(
            error.Related!,
            x => Assert.Equal(
                ("borrow", source.IndexOf("local = v", StringComparison.Ordinal) + 8, "v", Borrow),
                (x.Role, x.Span!.Value.Start, Text(source, x.Span), x.Label)),
            x => Assert.Equal(("declaration", "s/T", "the Semantics binding s"), (x.Role, Text(source, x.Span), x.Label)),
            x => Assert.Equal(("loan", "local@follow", Retained), (x.Role, Text(source, x.Span), x.Label)));
    }

    [Fact]
    public void ATransferRequiredInOneCaseKeepsItsTargetAndRepair()
    {
        var source = "func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    let local = value\n    _ = local@move\npublic func main() -> ()\n    var n: i32 = 1\n    f(n)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.TransferRequired_Kd), error.Code);
        Assert.Equal("value", Text(source, error.Span));
        Assert.Collection(
            error.Reason!,
            x => Assert.Equal(("target", "value"), (x.Name, x.Value)),
            x => Assert.Equal(("case", "s = owner"), (x.Name, x.Value)));
        Assert.Equal("value cannot be read as a Copy value", error.Label);
        Assert.Contains("s = owner", error.Note, StringComparison.Ordinal);
        Assert.Contains(error.Repairs!, x => x.Title.Contains("@move", StringComparison.Ordinal));
        var related = Assert.Single(error.Related!);
        Assert.Equal(("declaration", "s/T"), (related.Role, Text(source, related.Span)));
    }

    // SPEC 8.14, 8.15.2, 15.6.4 (DECISIONS Q34, superseding R4-M246's record; the direct-path twins D1, D1c, D2): the signature and the Type
    // arguments of a call alone say where Loans go. `put` relates `w` to no Origin of `q: t/U`, so its `y: s/T` carries nothing of `k` in either
    // case, also after a by-case Closure call (Exclusive only where s = uniq) and with `e` borrowed.
    [Theory]
    [InlineData(Put, "func d<s/T>(y: s/T, z: T)\n", "    let k: i32 = 0\n    put((z, k@ref), y)\n")]
    [InlineData(Put, "func d<s/T>(x: s/T, y: s/T, z: T)\n", "    var h = func [x] () -> ()\n        let local = x\n        _ = local\n    h()\n    let k: i32 = 0\n    put((z, k@ref), y)\n")]
    [InlineData(PutBorrowed, "func d<s/T>(y: s/T, z: T)\n", "    let k: i32 = 0\n    let pair = (z, k@ref)\n    put(pair@ref, y)\n")]
    public void ADirectCallPassesNoLoanWithoutARelationInAnyCase(string put, string header, string body)
        => Assert.Empty(DiagnosticCorpus.Check(put + header + "    s is owner or uniq\n    T is Copy\n" + body + "public func main() => ()\n").Diagnostics);

    // SPEC 8.14, 8.15.2, 16.3.1 (DECISIONS R4-M246, Z4-M; the twins 2e-A, H1, H2): a call's substitution is never read in a case, so a
    // pair slot keeps its binder's whole Type and its instance forms as Binding formed it; only the instance's Types are read in the case.
    // Valid: `peek(y)` with `y: T` where s admits only owner (`U = T`), and a `Holder<s/T>` read and destroyed in one case and in two.
    [Theory]
    [InlineData(Peek + "func caller<s/T>(y: T) -> T\n    s is owner\n    T is Copy\n    return peek(y)\n")]
    [InlineData(Holder + "func caller<s/T>(z: T) -> T\n    s is owner\n    T is Copy\n    let holder = Holder<s/T>.init(z)\n    return holder.b\n")]
    [InlineData(Holder + "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let holder = Holder<s/T>.init(z)\n    return holder.b\n")]
    public void ACallInTheCaseKeepsItsInstanceFormed(string source)
        => Assert.Empty(DiagnosticCorpus.Check(source + "public func main() => ()\n").Diagnostics);

    // SPEC 8.14, 8.15.2, 16.3.1, 16.3.2 (DECISIONS R4-M246; G1514's twins, labelled from SPEC before any run, CheckFaulted_Kd before): a
    // nominal instance formed over a pair slot is read in each case as Binding formed it: a struct, an enum, a Copy struct, a nested Field, a
    // call's result, a `ref/` parameter's referent, a Tuple's part, a Closure's capture, a stated local, a pair slot beside a plain one and a
    // pair struct with a `drop` of its own, each borrowed, read and destroyed. Every program is valid and accepted.
    [Theory]
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let w2 = w\n    _ = w2\n    let holder = Holder<s/T>.init(z)\n" +
        "    let r = holder@ref\n    _ = r.b\n    return holder.b\n" + EmptyMain)] // pairAcqBorrowOk
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let holder = Holder<s/T>.init(z)\n    let r = holder@ref\n    _ = r.b\n" +
        "    return holder.b\n" + EmptyMain)] // oneCaseBorrowOk
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let w2 = w\n    _ = w2\n    let plain = Plain<s/T>.init(z)\n" +
        "    let r = plain@ref\n    _ = r.b\n    return plain.b\n" + EmptyMain)] // plainPairAcqBorrowOk
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let w2 = w\n    _ = w2\n" +
        "    let outer = Outer<s/T>.init(Holder<s/T>.init(z))\n    let r = outer@ref\n    _ = r.inner.b\n    return outer.inner.b\n" + EmptyMain)] // outerPairAcqBorrowOk
    [InlineData(
        "func mk<k/W>(z: W, tag: k/W) -> Holder<k/W>\n    k is owner or uniq\n    return Holder<k/W>.init(z@move)\nfunc caller<s/T>(z: T, w: s/T) -> T\n" +
        "    s is owner or uniq\n    T is Copy\n    let holder = mk(z, w)\n    let r = holder@ref\n    _ = r.b\n    return holder.b\n" + EmptyMain)] // callResultBorrowOk
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let outer = Outer<s/T>.init(Holder<s/T>.init(z))\n    let r = outer@ref\n" +
        "    _ = r.inner.b\n    return outer.inner.b\n" + EmptyMain)] // outerOneCaseBorrowOk
    [InlineData(
        "func readH<s/T>(r: ref/Holder<s/T>) -> T\n    s is owner or uniq\n    T is Copy\n    return r.b\nfunc caller<s/T>(z: T) -> T\n    s is owner or uniq\n" +
        "    T is Copy\n    let holder = Holder<s/T>.init(z)\n    return readH(holder@ref)\n" + EmptyMain)] // refParamOk
    [InlineData(
        "enum Opt<h/V>\n    h is owner or uniq\n    Some(V)\n    None\nfunc caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n" +
        "    let o = Opt<s/T>.Some(z)\n    let r = o@ref\n    _ = r\n    return z\n" + EmptyMain)] // enumOk
    [InlineData(
        "struct Cp<h/V>\n    h is owner or uniq\n    V is Copy\n    Self is Copy\n    public var b: V\n    public init(b: V) => self.b = b\n" +
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let c = Cp<s/T>.init(z)\n    let r = c@ref\n    _ = r.b\n    let d = c\n" +
        "    return d.b\n" + EmptyMain)] // copyStructOk
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    let plain = Plain<s/T>.init(z@move)\n    let r = plain@ref\n    _ = r\n" +
        "    let m = plain@move\n    return m.b@move\n" + EmptyMain)] // plainOwnedOk
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let t = (Holder<s/T>.init(z), w)\n    let r = t@ref\n    _ = r\n" +
        "    return z\n" + EmptyMain)] // tupleOk
    [InlineData(
        "struct Loud<h/V>\n    h is owner or uniq\n    public var b: V\n    public init(b: V) => self.b = b@move\n" +
        "    drop => Console.writeLine(\"Loud dropped\")\nfunc caller<s/T>(z: T, w: s/T)\n    s is owner or uniq\n    let loud = Loud<s/T>.init(z@move)\n" + BothCasesMain)] // loudEndOk
    [InlineData(
        "struct Loud<h/V>\n    h is owner or uniq\n    public var b: V\n    public init(b: V) => self.b = b@move\n" +
        "    drop => Console.writeLine(\"Loud dropped\")\nfunc caller<s/T>(z: T, w: s/T)\n    s is owner or uniq\n    let loud = Loud<s/T>.init(z@move)\n" +
        "    Console.writeLine(\"caller ends\")\n" + BothCasesMain)] // loudDropOk
    [InlineData(
        "func caller<s/T>(z: T, w: s/T)\n    s is owner or uniq\n    let plain = Plain<s/T>.init(z@move)\n    Console.writeLine(\"caller ends\")\n" + BothCasesMain)] // plainOwnerDropOk
    [InlineData(
        "func caller<s/T>(z: T, w: s/T)\n    s is owner or uniq\n    let outer = Outer<s/T>.init(Holder<s/T>.init(z@move))\n" +
        "    Console.writeLine(\"caller ends\")\n" + BothCasesMain)] // outerOwnerDropOk
    [InlineData(
        "func caller<s/T>(z: T, w: s/T)\n    s is owner or uniq\n    let holder = Holder<s/T>.init(z@move)\n    Console.writeLine(\"caller ends\")\n" + BothCasesMain)] // holderOwnerDropOk
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let holder = Holder<s/T>.init(z)\n    let f = func [holder@move] () -> T\n" +
        "        return holder.b\n    return f()\n" + EmptyMain)] // closureHolderOk
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let mix = Mix<s/T, s/T>.init(z, w)\n    let r = mix@ref\n    _ = r.b\n" +
        "    return mix.b\n" + EmptyMain)] // mixBorrowOk
    [InlineData(
        "func caller<s/T>(z: T, z2: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    var holder: Holder<s/T> = Holder<s/T>.init(z)\n" +
        "    let r = holder@uniq\n    r.b = z2\n    return holder.b\n" + EmptyMain)] // statedUniqOk
    public void AnInstanceFormedOverAPairSlotIsCheckedInEachCase(string program)
        => Assert.Empty(DiagnosticCorpus.Check(Pairs + program).Diagnostics);

    // SPEC 15.5, 15.6.3, 15.6.4 (G1514's twins, CheckFaulted_Kd before): their invalid counterparts, a Move of such an instance or a read of it
    // while a Loan of it lives and is used after, or a read after its Move into a Closure, have their one record in every case.
    [Theory]
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let w2 = w\n    _ = w2\n    let holder = Holder<s/T>.init(z)\n" +
        "    let r = holder@ref\n    let m = holder@move\n    _ = r.b\n    return m.b\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "holder@move")] // heldMoveBad
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let plain = Plain<s/T>.init(z)\n    let r = plain@ref\n" +
        "    let m = plain@move\n    _ = r.b\n    return m.b\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "plain@move")] // plainHeldMoveBad
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let outer = Outer<s/T>.init(Holder<s/T>.init(z))\n    let r = outer@ref\n" +
        "    let m = outer@move\n    _ = r.inner.b\n    return m.inner.b\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "outer@move")] // outerHeldMoveBad
    [InlineData(
        "func mk<k/W>(z: W, tag: k/W) -> Holder<k/W>\n    k is owner or uniq\n    return Holder<k/W>.init(z@move)\nfunc caller<s/T>(z: T, w: s/T) -> T\n" +
        "    s is owner or uniq\n    T is Copy\n    let holder = mk(z, w)\n    let r = holder@ref\n    let m = holder@move\n    _ = r.b\n    return m.b\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "holder@move")] // callResultHeldMoveBad
    [InlineData(
        "func readH<s/T>(r: ref/Holder<s/T>) -> T\n    s is owner or uniq\n    T is Copy\n    return r.b\nfunc caller<s/T>(z: T) -> T\n    s is owner or uniq\n" +
        "    T is Copy\n    let holder = Holder<s/T>.init(z)\n    let r = holder@ref\n    let m = holder@move\n    return readH(r)\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "holder@move")] // refParamBad
    [InlineData(
        "enum Opt<h/V>\n    h is owner or uniq\n    Some(V)\n    None\nfunc caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n" +
        "    let o = Opt<s/T>.Some(z)\n    let r = o@ref\n    let m = o@move\n    _ = r\n    return z\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "o@move")] // enumHeldMoveBad
    [InlineData(
        "struct Cp<h/V>\n    h is owner or uniq\n    V is Copy\n    Self is Copy\n    public var b: V\n    public init(b: V) => self.b = b\n" +
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    var c = Cp<s/T>.init(z)\n    let r = c@ref\n    c = Cp<s/T>.init(z)\n" +
        "    _ = r.b\n    return c.b\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "c = Cp<s/T>.init(z)\n    _ = r.b")] // copyStructBad
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    let plain = Plain<s/T>.init(z@move)\n    let r = plain@ref\n    let m = plain@move\n" +
        "    _ = r\n    return m.b@move\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "plain@move")] // plainOwnedBad
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let t = (Holder<s/T>.init(z), w)\n    let r = t@ref\n" +
        "    let m = t@move\n    _ = r\n    return z\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "t@move")] // tupleBad
    [InlineData(
        "func caller<s/T>(z: T) -> T\n    s is owner or uniq\n    T is Copy\n    let holder = Holder<s/T>.init(z)\n    let f = func [holder@move] () -> T\n" +
        "        return holder.b\n    _ = holder.b\n    return f()\n" + EmptyMain,
        nameof(DiagnosticCode.MovedPlace_Kd),
        "holder.b\n    return f()")] // closureHolderBad
    [InlineData(
        "func caller<s/T>(z: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    let mix = Mix<s/T, s/T>.init(z, w)\n    let r = mix@ref\n" +
        "    let m = mix@move\n    _ = r.b\n    return m.b\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "mix@move")] // mixBorrowBad
    [InlineData(
        "func caller<s/T>(z: T, z2: T, w: s/T) -> T\n    s is owner or uniq\n    T is Copy\n    var holder: Holder<s/T> = Holder<s/T>.init(z)\n" +
        "    let r = holder@uniq\n    let x = holder.b\n    r.b = z2\n    return x\n" + EmptyMain,
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd),
        "holder.b")] // statedUniqBad
    public void AnInvalidUseOfAFormedPairSlotInstanceHasItsRecord(string program, string code, string at)
    {
        var source = Pairs + program;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, (int?)source.IndexOf(at, StringComparison.Ordinal)), (error.Code, error.Span?.Start));
    }

    // SPEC 8.15.2, 15.6.4, 23.1.1 (G1514's twins T1-T4, the Front's readings CI-F3): a call whose contract input ends 34 entries down and whose
    // result may carry a Loan, each call retention computed in the view its key holds. Every program is valid in each case; its permitted
    // outcomes are acceptance or the OwnershipDepthLimit_Kd record at the call (Resource), and the row asserts this compiler's. T1, a
    // recursive generic call, and T2, the same callee called from another binder's body: the limit, since f's declared `d` is a Kept
    // subject read in `[]` (the union), which can carry under uniq. T3, a BU-60 Closure's call: the limit, since its `Holder<s{p}/i64>`
    // part stays formed in every case (its `held` is [s]), so the Closure contract's depth walk reads it 34 entries down (PLAN G1514's open
    // issue of the formed instance's component readers). T4, a generic struct's method: accepted, its declaring Type's
    // part read in Instantiated's cases. caller<s/T>, a Closure capturing `h@ref` of a `Holder<s{p}/i64>` whose signature names no
    // pair binder: accepted, the environment read in each case (PLAN G1514: a nested Type's key holds the whole view).
    [Theory]
    [InlineData("func f<s/T>(w: s/T, d: " + Nest + "s{origin p}/i64" + Close + ", r: ref{origin q}/i32) -> ref{q}/i32\n    s is owner or uniq\n    T is Copy\n    return f(w, d@move, r)\n", "f(w, d@move, r)")]
    [InlineData(
        "func f<s/T>(w: s/T, d: " + Nest + "s{origin p}/i64" + Close + ", r: ref{origin q}/i32) -> ref{q}/i32\n    s is owner or uniq\n    T is Copy\n    return r\n" +
        "func g<u/U>(w: u/U, d: " + Nest + "u{origin p}/i64" + Close + ", r: ref{origin q}/i32) -> ref{q}/i32\n    u is owner or uniq\n    U is Copy\n    return f(w, d@move, r)\n",
        "f(w, d@move, r)")]
    [InlineData(
        "func caller<s/T>(w: s/T, d: " + Nest + "Holder<s{origin p}/i64>" + Close + ", x: ref/i32) -> i32\n    s is owner or uniq\n    T is Copy\n" +
        "    let c = func (e: " + Nest + "Holder<s{p}/i64>" + Close + ", q: ref/i32) -> ref{q}/i32 => q\n    return c(d@move, x)@follow\n",
        "c(d@move, x)")]
    [InlineData(
        "struct W<X>\n    public var x: X\n    public init(x: X) => self.x = x@move\n    public func pick(self: Self, r: ref{origin q}/i32) -> ref{q}/i32 => r\n" +
        "func caller<s/T>(w: s/T, v: W<" + Nest + "s{origin p}/i64" + Close + ">, r: ref{origin q}/i32) -> ref{q}/i32\n    s is owner or uniq\n    T is Copy\n    return v@move.pick(r)\n",
        null)]
    [InlineData(
        "func caller<s/T>(w: s/T, h: Holder<s{origin p}/i64>, x: ref/i32) -> i32\n    s is owner or uniq\n    T is Copy\n" +
        "    let c = func [h@ref] (q: ref/i32) -> ref{q}/i32 => q\n    return c(x)@follow\n",
        null)]
    public void ADeepContractInputIsReadInTheCallsCase(string program, string? limited)
    {
        var source = Holder + program + "public func main() => ()\n";
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        if (limited is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var error = Assert.Single(diagnostics);
        Assert.Equal((nameof(DiagnosticCode.OwnershipDepthLimit_Kd), DiagnosticCategory.Resource), (error.Code, error.Category));
        Assert.Equal(source.IndexOf(limited, StringComparison.Ordinal), error.Span!.Value.Start);
    }

    // The CLI shows the case in the Note and the binding among the related locations; the language server sends the record.
    [Fact]
    public void TheOutputsShowTheCase()
    {
        var output = DiagnosticCorpus.Check(Conflict);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(new(output.Diagnostics, output.Sources), string.Empty);
        Assert.Contains("Found under the Semantics case s = uniq (SPEC 8.15)", console.Text, StringComparison.Ordinal);
        Assert.Contains("declaration:", console.Text, StringComparison.Ordinal);
        Assert.Contains("the Semantics binding s", console.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCasesOfOneBodyAreBounded()
    {
        const string Within = "func f<a/A, b/B, c/C, d/D, e/E, g/G>(p: a/A, q: b/B, r: c/C, u: d/D, v: e/E, w: g/G) -> ()\n" +
            "    a is owner or uniq\n    b is owner or uniq\n    c is owner or uniq\n    d is owner or uniq\n    e is owner or uniq\n    g is owner or uniq\n    _ = p@move\n" +
            "public func main() -> ()\n    var n: i32 = 1\n    f(n, n@uniq, n, n, n, n)\n";
        var accepted = DiagnosticCorpus.Check(Within);
        Assert.DoesNotContain(accepted.Diagnostics, static x => x.Severity == DiagnosticSeverity.Error);

        const string Beyond = "func f<a/A, b/B, c/C, d/D, e/E, g/G, h/H>(p: a/A, q: b/B, r: c/C, u: d/D, v: e/E, w: g/G, y: h/H) -> ()\n" +
            "    a is owner or uniq\n    b is owner or uniq\n    c is owner or uniq\n    d is owner or uniq\n    e is owner or uniq\n    g is owner or uniq\n    h is owner or uniq\n    _ = p@move\n" +
            "public func main() -> ()\n    var n: i32 = 1\n    f(n, n@uniq, n, n, n, n, n)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(Beyond).Diagnostics, static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal((nameof(DiagnosticCode.OwnershipCaseLimit_Kd), DiagnosticCategory.Resource), (error.Code, error.Category));
        Assert.Contains("128 cases", error.Message, StringComparison.Ordinal);
        Assert.Contains("at most 64", error.Message, StringComparison.Ordinal);
        Assert.StartsWith("f<a/A", Text(Beyond, error.Span), StringComparison.Ordinal);
        Assert.Collection(
            error.Reason!,
            x => Assert.Equal(("cases", "128"), (x.Name, x.Value)),
            x => Assert.Equal(("limit", "64"), (x.Name, x.Value)));
    }

    // SPEC 8.15, 23.1.1: the bound counts every admitted Semantics of each binder, nine for an unconstrained one, of a definition with
    // parts: one unconstrained binder (9 cases) is within it, two (81) are beyond it, and a requirement without parts is never bounded.
    [Theory]
    [InlineData("func f<a/A>(p: a/A) -> ()\n    _ = p@move\npublic func main() -> ()\n    var n: i32 = 1\n    f(n)\n", null)]
    [InlineData("func f<a/A, b/B>(p: a/A, q: b/B) -> ()\n    _ = p@move\n    _ = q@move\npublic func main() -> ()\n    var n: i32 = 1\n    f(n, n)\n", "81")]
    [InlineData("contract C\n    func need<a/A, b/B, c/C, d/D, e/E, g/G, h/H>(self: ref/Self, p: a/A, q: b/B, r: c/C, u: d/D, v: e/E, w: g/G, y: h/H) -> ()\npublic func main() -> ()\n    ()\n", null)]
    public void TheBoundCountsTheCasesOfADefinitionWithParts(string source, string? cases)
    {
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        if (cases is null)
        {
            Assert.Empty(errors);
            return;
        }

        var error = Assert.Single(errors);
        Assert.Equal((nameof(DiagnosticCode.OwnershipCaseLimit_Kd), "cases", cases), (error.Code, error.Reason![0].Name, error.Reason[0].Value));
    }

    // SPEC 8.15, 23.1.1, 23.1.2: beyond the bound the definition's parts are still bound, so an independent error in its body is
    // reported, and its signature stays valid: a caller's independent error and a call its signature rejects are reported too.
    [Fact]
    public void ADefinitionBeyondTheBoundKeepsItsIndependentRecords()
    {
        const string Source = "func f<a/A, b/B>(p: a/A, q: b/B) -> ()\n    let x: i32 = \"text\"\n    _ = p@move\n" +
            "public func main() -> ()\n    var n: i32 = 1\n    let y: bool = 3\n    f(n)\n";
        Assert.Equal(
            [(nameof(DiagnosticCode.OwnershipCaseLimit_Kd), Source.IndexOf("f<a/A", StringComparison.Ordinal)), (nameof(DiagnosticCode.TypeMismatch_Kd), Source.IndexOf("\"text\"", StringComparison.Ordinal)),
                (nameof(DiagnosticCode.TypeMismatch_Kd), Source.IndexOf("= 3", StringComparison.Ordinal) + 2), (nameof(DiagnosticCode.NoApplicableOverload_Kd), Source.IndexOf("f(n)", StringComparison.Ordinal))],
            DiagnosticCorpus.Check(Source).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start)));
    }

    // SPEC 8.15, 23.1.1: each definition with parts is bounded on its own: a seven-binder struct's synthesized constructor (located at the
    // struct), initialized Field, computed Property and method have one record each.
    [Fact]
    public void EachDefinitionOfAContainerBeyondTheBoundHasItsRecord()
    {
        const string Source = "struct S<a/A, b/B, c/C, d/D, e/E, g/G, h/H>\n    a is owner or uniq\n    b is owner or uniq\n    c is owner or uniq\n    d is owner or uniq\n" +
            "    e is owner or uniq\n    g is owner or uniq\n    h is owner or uniq\n    var count: i32 = 1 + 2\n    computed size: i32\n" +
            "        get(self: ref/Self) => self.count + 1\n    func touch(self: ref/Self) -> i32 => self.count + 2\npublic func main() -> ()\n    ()\n";
        var errors = DiagnosticCorpus.Check(Source).Diagnostics;
        Assert.All(errors, static x => Assert.Equal((nameof(DiagnosticCode.OwnershipCaseLimit_Kd), "128"), (x.Code, x.Reason![0].Value)));
        Assert.Equal(
            [0, Source.IndexOf("var count", StringComparison.Ordinal), Source.IndexOf("computed size", StringComparison.Ordinal), Source.IndexOf("touch(", StringComparison.Ordinal)],
            errors.Select(static x => x.Span!.Value.Start));
    }

    // SPEC 8.3.4, 8.15.2, 23.1.2 (PLAN G750): where the premises empty a binder's set, a Semantics requirement read from
    // it (a case adaptation's rows, a pair layer's follow or a selection through it) is the emptying environment's Error and adds no record
    // of its own: in a conformance block member whose `when` premise empties D's set (also selecting `x.n` through the layer), in an
    // emptied struct's member and in a function whose own clauses empty its set. Only the environments' InvalidConstraint_Kd stay
    // (BU-161: a use of an Invalid environment keeps its record). Before, the struct member's and the function's `7@s` were verified in
    // all nine cases (TypeMismatch_Kd from a case the premises exclude) and the struct's init in some (UninitializedPlace_Kd).
    [Theory]
    [InlineData("    s is owner\n", "    Self is Copy when s is ref\n        public func put(x: s/i32) -> ()\n            _ = 7@s\n")]
    [InlineData("    s is owner\n", "    Self is Copy when s is ref\n        public func put(x: s/i32) -> i32\n            return x@follow\n")]
    [InlineData("    s is owner\n", "    Self is Copy when s is ref\n        public func put(x: s/i32) -> ()\n            let y = x@move@s\n            _ = y\n")]
    [InlineData("    s is owner\n", "    Self is Copy when s is ref\n        public func put(x: s/P) -> i32\n            return x.n\nstruct P\n    public var n: i32\n    public init(n: i32) => self.n = n\n")]
    [InlineData("    s is owner\n    s is ref\n", "    public func get(self: ref/Self, x: s/i32) -> ()\n        _ = 7@s\n")]
    [InlineData(null, "func one<s/T>(x: s/i32) -> ()\n    s is owner\n    s is ref\n    _ = 7@s\n")]
    public void ASetThatAdmitsNoCaseGivesItsRequirementsNoRecord(string? premises, string members)
    {
        var source = (premises is null ? string.Empty : "struct Cell<s/T>\n" + premises + "    public var v: s/T\n    public init(v: s/T) => self.v = v@move\n") +
            members + "public func main() => ()\n";
        Assert.Equal([nameof(DiagnosticCode.InvalidConstraint_Kd)], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code).Distinct());
    }

    // SPEC 8.2.3, 8.3.4, 8.15.2, 23.1.2 (PLAN G1740, Q-1666): premises that empty a set are the one Error of a definition, recorded once: at the clause where one
    // is stated or handed, else at the first judgment that queries the set (`z@s`). A use supplies nothing: a member of `V` brings no premise of its own,
    // so two sides that each stand two Contracts away and that nothing queries are no Error (Holder). No body of the emptied set gives a record of its
    // own (InternalInvariant_Kd before), nor does a member's signature, whose `self: ref/Self` read the emptied set as a Type without a slot
    // (UnsatisfiedOriginRelation_Kd before). A call whose candidate's own premises empty its set reads no misfit from it: the call rests on the
    // failed candidate, as `ks(u, o@move)`. Where the clause of the definition itself leaves one Semantics, `s/U` is that Type (13.5.5; DECISIONS Q170), so what a
    // distant premise says of the pair is said of a written Type and refutes nothing (the two `peek`): Errors that nothing tells, docs/UNSETTLED_CODE.md. Two arguments that give `s` two answers misfit without a premise too, and have their own record (Q-1822: `ks(u@move, o@move)`).
    [Theory]
    [InlineData("func f<s/U, T, V>(" + FarParameters + "    V is E2<s/U>\n    var z = x@move\n    let y = z@s\n    let g = func [y@move] () -> i32\n        " + FarUse + "        return 1\n    return g@move()\n", "1*InvalidConstraint_Kd")]
    [InlineData("func f<s/U, T, V>(" + FarParameters + "    V is E2<s/U>\n    func g(a: s/U) -> i32\n        var z = a@move\n        let y = z@s\n        _ = y@move\n        return 1\n    " + FarUse + "    return g(x@move)\n", "1*InvalidConstraint_Kd")]
    [InlineData("struct Holder<s/U, T>\n    T is E1<s/U>\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func g<V>(self: ref/Self, x: s/U, q: ref/V.(E2<s/U>).Y.(Ow<s/U>).Q, p: ref/T.(E1<s/U>).X.(Rb<s/U>).P) -> i32\n        V is E2<s/U>\n        return 1\n", "clean")]
    [InlineData("struct Box\n    public let v: i32\n    public init(v: i32) => self.v = v\nfunc ks<s/W>(m: s/W, n: s/Option<Box>) -> i32\n    s is owner\n    s is ref\n    return 0\nfunc call<t/U>(m: t/U, u: U, o: Option<Box>) -> i32\n    t is owner or ref\n    return ks(u@move, o@move)\n", "1*InvalidConstraint_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("struct Box\n    public let v: i32\n    public init(v: i32) => self.v = v\nfunc ks<s/W>(m: s/W, n: s/Option<Box>) -> i32\n    s is owner\n    s is ref\n    return 0\nfunc call(u: i32, o: Option<Box>) -> i32\n    return ks(u, o@move)\n", "1*InvalidConstraint_Kd")]
    [InlineData("contract Stored<s/U>\n    s is owner\ncontract Shelf<s/U>: Stored<s/U>\n    associate Slot\ncontract Store<s/U>\n    associate Main is Shelf<s/U>\nfunc peek<s/U, S>(x: s/U, store: ref/S) -> i32\n    s is ref\n    S is Store<s/U>\n    let slot: Option<ref/S.Main.Slot> = .None\n    let view = x@ref\n    _ = view\n    return 1\n", "clean")]
    [InlineData("contract Stored<s/U>\n    s is owner\ncontract Shelf<s/U>: Stored<s/U>\n    associate Slot\ncontract Store<s/U>\n    associate Main is Shelf<s/U>\nfunc peek<s/U, S>(x: s/U, store: ref/S) -> i32\n    s is ref\n    S is Store<s/U>\n    var count: i32 = 1\n    let view = count@s\n    let slot: Option<ref/S.Main.Slot> = .None\n    return view@follow\n", "clean")]
    [InlineData("contract Big<s/U>: Ow<s/U>\n    associate R\ncontract E3<s/U>\n    associate Z is Big<s/U>\nfunc f<s/U, T, V>(x: s/U, p: ref/T, v: ref/V) -> i32\n    T is E1<s/U>\n    s is ref or uniq\n    V is E3<s/U>\n    var z = x@move\n    let y = z@s\n    let n: Option<ref/V.(E3<s/U>).Z.(Big<s/U>).R> = .None\n    _ = y@move\n    return 1\n", "1*InvalidConstraint_Kd")]
    public void PremisesThatEmptyASetAreTheOneError(string source, string records)
    {
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(FarContracts + source));
    }

    private static string Text(string source, SourceSpan? span)
        => span is { } at ? source.Substring(at.Start, at.Length) : string.Empty;
}
