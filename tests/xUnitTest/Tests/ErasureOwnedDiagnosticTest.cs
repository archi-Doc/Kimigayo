// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using System.Text.Json;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.2.3, 7.7.4, 23.1: a common Function conversion whose signature matches and whose subject is not Owned fails a Constraint,
// never a Type: a Refuted proof (a capture that depends on a body-local Borrow) is UnsatisfiedConstraint_Kd and a proof still Unknown
// (a bound Type parameter) is UnprovenConstraint_Kd. The Reason names the subject, the member through which the Origin enters
// OwnedOrigins and, when one is displayable, that Origin, which is related at its syntax. These were TypeMismatch_Kd with a Note.
public class ErasureOwnedDiagnosticTest
{
    private const string HeldPair = "contract Has2\n    associate Out\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\n";

    private const string CaptureY = "    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n";

    private const string CaptureYV = "    func inspect(a: S<Y, V>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n";

    private const string MixedChain = "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\n";

    private const string MixedStore = "struct S<Z, V>\n    Z is Has2\n    V is Has2\n    Z is Owned\n    V is Owned\n    Z.(Has2).Out is Q<PH<V>>\n    V.(Has2).Out is Q<H<H<H<H<H<H<H<H<i32>>>>>>>>>\n    let p: PH<Z>\n";

    private const string Main = "public func main() -> ()\n";

    // A Closure Type through which each link names the last: pass's result has the expected signature (ref/F) -> i32 (Links).
    private const string Pass = "func pass<F, G>(f: ref/F, g: G) -> G\n    G is Callable<(ref/F) -> i32>\n    return g@move\n";

    private const string CaptureS = "    func inspect(a: S) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n";

    // R7-C6 c's later-step twins (DECISIONS R7-M233, N1'): PH reads `T.(Has2).Out.(M<U>).B`; Q binds M's B over M<i32> (closed) or M<X>.
    private const string LaterStep = "contract Has2\n    associate Out\ncontract M<A>\n    associate B\nstruct H<X>\n    let x: X\n" +
        "struct PH<T, U>\n    T is Has2\n    T.(Has2).Out is M<U>\n    let v: T.(Has2).Out.(M<U>).B\n";

    private const string QClosed = "struct Q<X>\n    Self is M<i32>\n    associate M<i32>.B is H<X>\n    let x: X\n";

    private const string QOpen = "struct Q<X>\n    Self is M<X>\n    associate M<X>.B is H<X>\n    let x: X\n";

    // mx3 (DECISIONS R7-M233): G binds A's X to M<C<G<(Z, Z)>>>, whose B's Y C reads at T.(A).X.(B).Y.
    private const string RootGrowth = "contract A\n    associate X\ncontract B\n    associate Y\n";

    private const string ReadsGrowth = "struct C<T>\n    T is A\n    T.(A).X is B\n    let v: T.(A).X.(B).Y\nstruct G<Z>\n    Self is A\n    associate A.X is M<C<G<(Z, Z)>>>\n    let z: Z\n" +
        "struct S\n    let c: C<G<i32>>\n";

    // mg (DECISIONS R7-M233): D binds K's B to (rc/)PH<E<H<X>>>, E binds Has2's Out to PK<D<H<Z>>>; S stores PK<D<i32>>.
    private const string Mg = "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct PK<T>\n    T is K\n    let v: T.(K).B\n" +
        "struct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct D<X>\n    Self is K\n    associate K.B is ";

    private const string MgTail = "PH<E<H<X>>>\n    let x: X\nstruct E<Z>\n    Self is Has2\n    associate Has2.Out is PK<D<H<Z>>>\n    let z: Z\nstruct S\n    let p: PK<D<i32>>\n";

    // A `Wrap` holding the address of a body-local borrow's pointee (`h`), the start of main.
    private const string AddressInWrap = "struct Wrap<E>\n    var value: E\n    public init(value: E) => self.value = value@move\nfunc takes(f: () -> ()) => ()\n" +
        "func g(f: () -> ()) => ()\n" + Main + "    var x = 1\n    var w = (0, x@ref)\n    var r = w.0@uniq\n    var h = Wrap.init(r@follow@raw@raw/u8)\n";

    // A join's arms are erased at the join's expected Type, each where it is bound, and a failing arm is its own record (SPEC 10.2,
    // 14.9.2, 23.1.2; DECISIONS BU-107).
    private const string Join = Main + "    require k(true) == 0 else => $abort(\"j\")\n\nfunc k(c: bool) -> i32\n";

    private const string Two = "UnsatisfiedConstraint_Kd func [r] () -> i32 => 0; UnsatisfiedConstraint_Kd func [r] () -> i32 => 1";

    // An input that gives `a outlives static` to its signature alone, and a literal that states it over a capture of a (PLAN G2245).
    private const string Told = "Option<ref/(ref/i32 during a) during static>";

    private const string OwnInput = "func [x] (p: " + Told + ") -> i32 => x@follow";

    // SPEC 7.7.4, 15.2.3 (dev's records, pinned for PLAN G148 (1)): a capture over a body atom is not Owned, and the erasure's Owned part
    // decides before independence is read: Unknown in a nested body where the atom is the enclosing body's (s2r, a borrow of the enclosing
    // Closure's entry `h`: a Closure literal awaits its call (10.5.1) and is judged at its value after selection). Label: originpub
    // labels-s.txt s2r (I). The rows whose atom the address in `h` stated (o1, o2, s2) went at raw C C1b-2b: an address states no Origin
    // and no raw Origin is an Owned Origin (S1-h39, S1-h40, S2-h22), so each was V (AnAddressAddsNoOwnedOrigin).
    [Theory]
    [InlineData("    let outer = func [h@move] () => g(func [h@ref] () => ())\n", "UnprovenConstraint_Kd func [h@ref] () => ()")]
    public void TheOwnedPartDecidesAnErasureOverABodyAtom(string tail, string expected)
    {
        var source = AddressInWrap + tail;
        var output = DiagnosticCorpus.Check(source);
        Assert.Equal(expected, string.Join("; ", output.Diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)}")));
    }

    // SPEC 15.2.3 (S2-h22), 5.4, 5.5 (S1-h39, S1-h40): OwnedOrigins are the outer Origin and the Semantics target, and an address, or a
    // pointer converted from one, states no Origin, so a value holding the address of a body-local borrow's pointee is Owned and erases to
    // a Function Type (o1's program; it was UnsatisfiedConstraint_Kd until raw C C1b-2b, class 1). A raw pointer may dangle (SPEC 5.1).
    [Fact]
    public void AnAddressAddsNoOwnedOrigin()
        => Assert.Empty(Records(AddressInWrap + "    let f: () -> () = func [h@move] () => ()\n    f()\n"));

    // SPEC 7.7.4, 15.2.3 (PLAN G148 (1), the Origin-atom borrows read while a body binds; G147 rulings 11, 36): a named Closure erased at
    // a call's applicability in a nested body, whose environment holds an enclosing body's Borrow atom (Owned Unknown there), is judged by
    // ReceiverIndependence while the bodies bind and keeps its Unproven record, not the located limit. The atom: a capture's borrow of the
    // enclosing Closure's entry (pm2rn: `h@ref`, under a Pattern binding of a bare Place Subject). pv3 and
    // pv4 (a Binding past a qualifying pair layer of an owned Subject or item) keep the record by the inherited Type argument `s/T`, not
    // proven Owned; their `h` is `Wrap<raw/u8>`, an atom-free Type (raw C C1b-2b's probe). Labels: originpub rvc\labels.txt pm2rn,
    // d1d3\labels.txt pv3, pv4 (I). The rows whose
    // atom only the address in `h` stated (s2ln, pm2mn, ap1, rc1, cp1, pl3) went at raw C C1b-2b: an address states no Origin and no raw
    // Origin is an Owned Origin (S1-h39, S1-h40, S2-h22), so each was V (AnAddressAddsNoOwnedOrigin).
    [Theory]
    [InlineData("    var o: Option<i32> = .Some(3)\n    match o\n        .Some(let m)\n            var h = Wrap.init(m@follow@raw@raw/u8)\n            let outer = func [h@move] ()\n                let inner = func [h@ref] () => ()\n                g(inner)\n        _ => ()\n", "UnprovenConstraint_Kd inner")]
    [InlineData("    return\nfunc q<s/T>(pair: (s/T, i32))\n    s is owner or uniq\n    match pair@move\n        (let x, _)\n            var h = Wrap.init(x@follow@raw@raw/u8)\n            let outer = func [h@move] ()\n                let inner = func [h@move] () => ()\n                g(inner@move)\n", "UnprovenConstraint_Kd inner@move")]
    [InlineData("    return\nfunc q<s/T>(arr: Array<(s/T, i32)>)\n    s is owner or uniq\n    for (x, _) in arr@move\n        var h = Wrap.init(x@follow@raw@raw/u8)\n        let outer = func [h@move] ()\n            let inner = func [h@move] () => ()\n            g(inner@move)\n", "UnprovenConstraint_Kd inner@move")]
    public void ANamedClosureOverAnEnclosingBodyAtomKeepsItsConstraintRecord(string body, string expected)
    {
        var source = "struct Wrap<E>\n    var value: E\n    public init(value: E) => self.value = value@move\nstruct Box\n    var n: i32\n" +
            "    public init(n: i32) => self.n = n\n    public func each(self: ref/Self, f: (ref/i32 during self) -> ()) => ()\nfunc g(f: () -> ()) => ()\n" +
            "func apply(x: ref/i32, f: (ref/i32 during x) -> ()) => ()\n" + Main + body;
        Assert.Equal(expected, string.Join("; ", Records(source)));
    }

    // A let annotation, a default, a call argument, a Case payload (PLAN G381: was the construction's TypeMismatch_Kd), a captured
    // reference value and a join's arm give the same record at the converted value;
    // of two failing captures the body-local borrow is named, whatever their order, and in a nested closure the enclosing body's borrow
    // is fixed while the body's own is local (R4-M161). A failed condition of the contract is its own record beside it (`beside`; SPEC
    // 23.1.2, PLAN G379): f's result, which also borrows from its call receiver, is no `ref/i32` of `() -> ref/i32`, whatever n@uniq is.
    [Theory]
    [InlineData(Main + "    let text = \"a\"\n    let f: () -> () = func [text@ref] () => ()\n    f()\n", "func [text@ref] () => ()", "text", "text@ref", "text@ref")]
    [InlineData("func runH(text: string, action: () -> () = func [text@ref] () => ()) -> () => action()\n\n" + Main + "    runH(\"a\")\n", "func [text@ref] () => ()", "text", "text@ref", "text@ref")]
    [InlineData("func call(action: (i32) -> i32, x: i32) -> i32\n    return action(x)\n\n" + Main + "    let y: i32 = 2\n    require call(func [y@ref] (n) => n + y@follow, 1) == 3 else => $abort(\"k1\")\n", "func [y@ref] (n) => n + y@follow", "y", "y@ref", "y@ref")]
    [InlineData("enum E\n    A(() -> i32)\n    B\n\n" + Main + "    let v = 1\n    let r = v@ref\n    let e = E.A(func [r] () -> i32 => 0)\n", "func [r] () -> i32 => 0", "r", "v@ref", "v@ref")]
    [InlineData(Main + "    var n = 7\n    let view = n@uniq\n    let f = func [view] () => view@follow@ref\n    let e: () -> ref/i32 = f@move\n", "f@move", "view", "n@uniq", "n@uniq", "UnprovenOriginContract_Kd f@move: the result requires (view and call receiver) outlives static, which is not proven")]
    [InlineData(Main + "    let y: i32 = 2\n    let f = func [y@ref] (n: i32) => n + y@follow\n    let g: (i32) -> i32 = f\n", "f", "y", "y@ref", "y@ref")]
    [InlineData(Join + "    let v = 1\n    let r = v@ref\n    let g: () -> i32 = if c => func [r] () -> i32 => 0 else => func [] () -> i32 => 1\n    return 0\n", "func [r] () -> i32 => 0", "r", "v@ref", "v@ref")]
    [InlineData(Main + "    let a = 1\n    require k(a@ref) == 0 else => $abort(\"p1\")\n\nfunc k(x: ref/i32) -> i32\n    let v = 1\n    let r = v@ref\n    let g: () -> i32 = func [x, r] () -> i32 => 0\n    return 0\n", "func [x, r] () -> i32 => 0", "r", "v@ref", "v@ref")]
    [InlineData(Main + "    require m() == 0 else => $abort(\"p5\")\n\nfunc m() -> i32\n    let w = 1\n    let mr = w@ref\n    let k = func [mr] () -> i32\n        let v = 1\n        let kr = v@ref\n        let g: () -> i32 = func [mr, kr] () -> i32 => 0\n        return 0\n    return k()\n", "func [mr, kr] () -> i32 => 0", "kr", "v@ref", "v@ref")]
    public void ACaptureOverABorrowIsAnUnsatisfiedConstraint(string source, string text, string member, string origin, string related, string beside = "")
    {
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.UnsatisfiedConstraint_Kd));
        Assert.Equal(beside, string.Join(" | ", output.Diagnostics.Where(x => !ReferenceEquals(x, error)).Select(x => $"{x.Code} {Text(source, x.Span)}: {x.Label}")));
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedConstraint_Kd), DiagnosticCategory.Language, text), (error.Code, error.Category, Text(source, error.Span)));
        Assert.Equal(related, Text(source, Assert.Single(error.Related!, static x => x.Role == "origin").Span));
        Assert.Contains($"the capture {member} depends on the borrow {origin}, which is not static", error.Note, StringComparison.Ordinal);
        var json = JsonSerializer.Serialize(new DiagnosticResult(output.Diagnostics, output.Sources), DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains($"{{\"name\":\"member\",\"kind\":\"Text\",\"value\":\"{member}\",\"elided\":false}}", json, StringComparison.Ordinal);
        Assert.Contains($"{{\"name\":\"origin\",\"kind\":\"Origin\",\"value\":\"{origin}\",\"elided\":false,\"origin\":\"borrow\"}}", json, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(DiagnosticCode.TypeMismatch_Kd), json, StringComparison.Ordinal);
    }

    // SPEC 15.2.3, 7.7.4, 23.1.2 (DECISIONS BU-107, PLAN G381): a failed Owned part is the converted value's own record wherever the
    // value is: a Tuple or array element, an element of a payload or call argument, each failing join arm and array element, and beside
    // another part's independent record. Before, an enclosing literal's TypeMismatch_Kd, or one record for two failures.
    [Theory]
    [InlineData("b1", "    let t: (() -> i32, i32) = (func [r] () -> i32 => 0, 1)\n", "UnsatisfiedConstraint_Kd func [r] () -> i32 => 0")]
    [InlineData("b2", "    let a: Array<() -> i32> = [func [r] () -> i32 => 0]\n", "UnsatisfiedConstraint_Kd func [r] () -> i32 => 0")]
    [InlineData("b7", "    let e = E2.A((func [r] () -> i32 => 0, 1))\n", "UnsatisfiedConstraint_Kd func [r] () -> i32 => 0")]
    [InlineData("b9", "    let n = takeT((func [r] () -> i32 => 0, 1))\n", "UnsatisfiedConstraint_Kd func [r] () -> i32 => 0")]
    [InlineData("j2", "    let h: () -> i32 = if c => func [r] () -> i32 => 0 else => func [r] () -> i32 => 1\n", Two)]
    [InlineData("ar2", "    let a: Array<() -> i32> = [func [r] () -> i32 => 0, func [r] () -> i32 => 1]\n", Two)]
    [InlineData("tm1", "    let t: (() -> i32, i32) = (func [r] () -> i32 => 0, missing)\n", "UnsatisfiedConstraint_Kd func [r] () -> i32 => 0; UnresolvedBinding_Kd missing")]
    public void EachFailedOwnedErasureIsItsValuesRecord(string id, string statement, string records)
    {
        var source = "enum E2\n    A((() -> i32, i32))\n    B\n\nfunc takeT(t: (() -> i32, i32)) -> i32 => 0\n\n" + Main +
            "    require g(true) == 0 else => $abort(\"g\")\n\nfunc g(c: bool) -> i32\n    let v = 1\n    let r = v@ref\n" + statement + "    return 0\n";
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics.OrderBy(static x => x.Span!.Value.Start);
        Assert.Equal((id, records), (id, string.Join("; ", diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)}"))));
    }

    // A bound Type parameter that is not proven Owned leaves the proof Unknown; its member is the Item's bound Type argument, with no
    // Origin. A default and a let annotation agree.
    [Theory]
    [InlineData("func identity<T>(value: T) -> T => value@move\n\nfunc runT<T>(value: T, action: (T) -> T = identity) -> T => action(value@move)\n\n" + Main + "    require runT(4) == 4 else => $abort(\"t\")\n")]
    [InlineData("func identity<T>(value: T) -> T => value@move\n\nfunc runT<T>(value: T) -> T\n    let f: (T) -> T = identity\n    return f(value@move)\n\n" + Main + "    require runT(4) == 4 else => $abort(\"t\")\n")]
    public void AnUnprovenTypeArgumentIsAnUnprovenConstraint(string source)
    {
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), DiagnosticCategory.Proof, "identity"), (error.Code, error.Category, Text(source, error.Span)));
        var json = JsonSerializer.Serialize(new DiagnosticResult(output.Diagnostics, output.Sources), DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("{\"name\":\"member\",\"kind\":\"Text\",\"value\":\"1st Type argument\",\"elided\":false}", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\":\"origin\"", json, StringComparison.Ordinal);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(new DiagnosticResult(output.Diagnostics, output.Sources), string.Empty);
        Assert.Contains("the 1st Type argument is not proven Owned", console.Text, StringComparison.Ordinal);
    }

    // The counterparts: an Owned Constraint proves the conversion, and the receiver condition keeps its Type mismatch.
    [Fact]
    public void AnOwnedConstraintProvesTheConversion()
        => Assert.Empty(DiagnosticCorpus.Check("func identity<T>(value: T) -> T => value@move\n\nfunc keepOwned<T>(value: T) -> (T) -> T\n    T is Owned\n    let f: (T) -> T = identity\n    return f@move\n\n" + Main + "    let f = keepOwned(1)\n    require f(2) == 2 else => $abort(\"f\")\n").Diagnostics);

    // A call argument, a join's arm (grouped: in an arm's single-item body a closure takes no indented body, SPEC F.4.4), and a closure
    // whose receiver and environment both fail (the receiver is its record).
    [Theory]
    [InlineData("func call(action: (i32) -> i32, x: i32) -> i32\n    return action(x)\n\n" + Main + "    let c: i32 = 0\n    require call(func [var c] (n) -> i32\n        c += 1\n        return n + c\n    , 1) == 2 else => $abort(\"k2\")\n", "func [var c]", "expected (i32) -> i32, found closure (i32) -> i32")]
    [InlineData(Join + "    var n: i32 = 0\n    let g: () -> i32 = if c => (func [var n] () -> i32\n        n += 1\n        return n\n    ) else => func [] () -> i32 => 1\n    return 0\n", "if c => (func [var n]", "expected () -> i32, found closure () -> i32")]
    [InlineData(Join + "    var n: i32 = 0\n    let v = 1\n    let r = v@ref\n    let g: () -> i32 = func [var n, r] () -> i32\n        n += 1\n        return n\n    return 0\n", "func [var n, r]", "expected () -> i32, found closure () -> i32")]
    public void AnExclusiveClosureStaysATypeMismatch(string source, string at, string label)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.TypeMismatch_Kd), label, (string?)null), (error.Code, error.Label, error.Note));
        Assert.StartsWith(at, source[error.Span!.Value.Start..], StringComparison.Ordinal);
    }

    // SPEC 23.1.2 (DECISIONS BU-75): an Owned proof that could not judge its subject, because a part names a failed declaration, fails the
    // conversion as derived from that declaration, with no record of its own: a let, an Item's own record beside it, a call argument, an
    // assignment, a return, an annotation naming the failed Type, two captures and a later use give only the declaration's records. These
    // were InternalInvariant_Kd (BU's n7).
    [Theory]
    [InlineData("func use(s: S) -> ()\n    let g: () -> () = func [s@move] () => ()\n    return\n", null)]
    [InlineData("func identity<T>(value: T) -> T => value@move\n\nfunc use(s: S) -> ()\n    let f: (S) -> S = identity\n    let g: () -> () = func [s@move] () => ()\n    return\n", "InvalidConstraint_Kd identity")]
    [InlineData("func take(g: () -> ()) -> ()\n    return\n\nfunc use(s: S) -> ()\n    take(func [s@move] () => ())\n    return\n", null)]
    [InlineData("func use(s: S) -> ()\n    var g: () -> () = func () => ()\n    g = func [s@move] () => ()\n    return\n", null)]
    [InlineData("func use(s: S) -> () -> ()\n    return func [s@move] () => ()\n", null)]
    [InlineData("func use(s: S) -> ()\n    let g: (S) -> () = func [s@move] (x: S) => ()\n    return\n", null)]
    [InlineData("func use(s: S, t: S) -> ()\n    let g: () -> () = func [s@move, t@move] () => ()\n    return\n", null)]
    [InlineData("func use(s: S) -> ()\n    let g: () -> () = func [s@move] () => ()\n    let h: () -> () = g@move\n    return\n", null)]
    public void AnOwnedFailureOnAFailedDeclarationIsDerived(string uses, string? own)
        => Assert.Equal(
            ["InvalidConstraint_Kd contract", "UnresolvedBinding_Kd Missing", "UnresolvedBinding_Kd C", .. own is null ? Array.Empty<string>() : [own]],
            Records("contract C: Missing\n    func m(self) -> i32\n\nstruct S: C\n    let x: i32\n    func m(self) -> i32 => 1\n\n" + uses + "\n" + Main + "    return\n"));

    // The valid twins: the same captures of a declaration that formed convert with no record.
    [Theory]
    [InlineData("func use(s: S) -> ()\n    let g: () -> () = func [s@move] () => ()\n    return\n")]
    [InlineData("func use(s: S) -> () -> ()\n    return func [s@move] () => ()\n")]
    public void AnOwnedCaptureOfAFormedDeclarationConverts(string uses)
        => Assert.Empty(Records("struct S\n    let x: i32\n    func m(self) -> i32 => 1\n\n" + uses + "\n" + Main + "    return\n"));

    // SPEC 23.1.2 (DECISIONS BU-76): the Owned walk holds the stored Type it reads, which its declaration fails, so a capture whose field,
    // Option field, enum payload or returned closure stores a failed declaration gives only the declarations' records; the valid twin
    // converts. These were InternalInvariant_Kd (r2-1b's B1).
    [Theory]
    [InlineData("struct W\n    let s: S\n\nfunc use(w: W) -> ()\n    let g: () -> () = func [w@move] () => ()\n    return\n", "InvalidConstraint_Kd let s: S")]
    [InlineData("struct W\n    let s: Option<S>\n\nfunc use(w: W) -> ()\n    let g: () -> () = func [w@move] () => ()\n    return\n", "InvalidConstraint_Kd let s: Option<S>")]
    [InlineData("enum V\n    A(S)\n    B\n\nfunc use(v: V) -> ()\n    let g: () -> () = func [v@move] () => ()\n    return\n", null)]
    [InlineData("struct W\n    let s: S\n\nfunc use(w: W) -> () -> ()\n    return func [w@move] () => ()\n", "InvalidConstraint_Kd let s: S")]
    public void AnOwnedFailureOnAFailedStoredTypeIsDerived(string uses, string? own)
    {
        Assert.Equal(
            ["InvalidConstraint_Kd contract", "UnresolvedBinding_Kd Missing", "UnresolvedBinding_Kd C", .. own is null ? Array.Empty<string>() : [own]],
            Records("contract C: Missing\n    func m(self) -> i32\n\nstruct S: C\n    let x: i32\n    func m(self) -> i32 => 1\n\n" + uses + "\n" + Main + "    return\n"));
        Assert.Empty(Records("struct S\n    let x: i32\n\n" + uses + "\n" + Main + "    return\n"));
    }

    // SPEC 6.2, 8.3.3, 23.1.2 (DECISIONS BU-76, BU-128): a stored Type whose conformance binding stores itself at a deeper instance fails with
    // the binding's InvalidInlineLayout_Kd, and a capture of its holder rests on it with no record; a terminating binding converts. PLAN
    // G1278 (G1278-A, Q13; F's G1278-3): a Field's name carries its written Type, so its restating InvalidConstraint_Kd goes (`p` here, in
    // AnOwnedFailureOnAResolutionUsingItselfIsDerived's ch, k-cond, r-gen, r-mut and k-inh, and `a` in AnIdentifiedTypeIsOneTypeForStorageAndA5's z03).
    [Theory]
    [InlineData("PH<W<(X, X)>>", "InvalidInlineLayout_Kd Has2.Out is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: PH<W<i32>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("PH<V<Option<X>>>", "")]
    public void AnOwnedFailureOnAConformanceUsingItselfIsDerived(string binding, string records)
        => Assert.Equal(
            records,
            string.Join(" | ", Records("contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is " + binding +
                "\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: PH<W<i32>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n" + Main + "    return\n")));

    // DECISIONS BU-75, BU-76: Binding.Check's Final prologue settles each use FailDerived listed; a part that is not Invalid there is a
    // broken contract, InternalInvariant_Kd, never a Language record.
    [Fact]
    public void ADerivedUseOnAPartNotInvalidIsABrokenContract()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    let x: i32\n\nfunc use(s: S) -> ()\n    let g: () -> () = func [s@move] () => ()\n    return\n\n" + Main + "    return\n");
        Assert.True(c.Bind().IsComplete);
        var use = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "g");
        var part = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single();
        typeof(Binding).GetMethod("FailDerived", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Koto), typeof(Koto)])!.Invoke(c.Binding, [use, part]);
        Assert.Equal(BindingFailure.InvalidConstraint, c.Semantics.FailureOf(use));
        typeof(Binding).GetMethod("SettleDerivedUses", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.Binding, []);
        Assert.Equal(BindingFailure.Internal, c.Semantics.FailureOf(use));

        // R7-E5 b2-int: the broken contract is the check's own record, the use's one problem.
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        var subject = SourceRef.Written(use);
        var problem = report.Find(subject, DiagnosticRequirement.Binding(BindingFailure.Internal), 0);
        Assert.True(problem >= 0);
        Assert.Equal((problem, -1, DiagnosticCode.InternalInvariant_Kd), (report.First(subject), report.Next(problem), report.Problem(problem).Code));
    }

    // SPEC 8.3.2, 8.3.3, 23.1.2 (DECISIONS BU-76, R7-M233): a stored Type that nests a conformance resolution using itself (Option, tuple,
    // Array, an inherited binding, a chain of two bindings, two failing bindings) reads the rejected binding's node, and a capture of its
    // holder rests on it (Error absorbs), with no record; the guards (the stored Type itself fails, an enum payload, a generic holder, mutual and
    // conditional bindings, an inherited binding, the chain's twin) keep the declarations' records. ch-opt to k-inh-opt were
    // InternalInvariant_Kd at the closure. A generic holder's capture (r-gen) also fails on its Type argument's own Owned, unproven beside
    // the rejected binding (SPEC 15.2.3, 8.3.2 as revised by the owner's O-711 (A) and O-716 (a), DECISIONS R7-M286): its own record.
    // O-639 (e) A4-2 (DECISIONS Q13, counted; design-a4-2 §2.6): k-inh and k-inh-opt's field Types read Leaf's binding, inherited from
    // Base's rejected one (InvalidInlineLayout_Kd Base<X>, reported), and rest on it (rule W): their two InvalidConstraint_Kd go.
    [Theory]
    [InlineData("ch-opt", "contract K\n    associate B\ncontract Has2\n    associate Out\nstruct Q<X>\n    Self is K\n    associate K.B is PH<W<(X, X)>>\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is Q<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct S\n    let p: Option<PH<W<i32>>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd K.B is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: Option<PH<W<i32>>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("ch2", "contract K\n    associate B\ncontract Has2\n    associate Out\nstruct Q<X>\n    X is Has2\n    Self is K\n    associate K.B is PH<W<(X, X)>>\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is Q<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct S\n    let p: Option<PH<W<i32>>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd K.B is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: Option<PH<W<i32>>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node; R7-C3 (F's C2 ruling 283 (c), DECISIONS Q13): - Q's `struct` and W's `Self is Has2` records and S's PrerequisiteUnavailable_Kd (now its own InvalidConstraint_Kd): the cause's records are Q's `K.B is PH<W<(X, X)>>` (InvalidInlineLayout_Kd, InvalidConstraint_Kd) (ruling 283 (c))
    [InlineData("r-opt", "contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: Option<PH<W<i32>>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: Option<PH<W<i32>>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("r-tup", "contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: (PH<W<i32>>, i32)\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: (PH<W<i32>>, i32) | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("r-arr", "contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: Array<PH<W<i32>>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: Array<PH<W<i32>>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("k-inh-opt", "contract Has2\n    associate Out\nopen struct Base<X>\n    Self is Has2\n    associate Has2.Out is PH<Leaf<(X, X)>>\n    public init() => ()\nstruct Leaf<X>: Base<X>\n    public init() => ()\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: Option<PH<Leaf<i32>>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<Leaf<(X, X)>> | InvalidConstraint_Kd PH<Leaf<(X, X)>> | InvalidInlineLayout_Kd Base<X>")] // R7-C3 C3-1b (F's C2 rulings 298, 302, DECISIONS Q13): the evidence step reads the inherited path's declared binding as failed, so generation stops there (no limit record, O-448 (a)); R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("ch", "contract K\n    associate B\ncontract Has2\n    associate Out\nstruct Q<X>\n    Self is K\n    associate K.B is PH<W<(X, X)>>\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is Q<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct S\n    let p: PH<W<i32>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd K.B is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: PH<W<i32>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("ch-twin", "contract K\n    associate B\ncontract Has2\n    associate Out\nstruct Q<X>\n    Self is K\n    associate K.B is PH<W<(X, X)>>\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is Q<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\n", "InvalidInlineLayout_Kd K.B is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>>")]
    [InlineData("k-cond", "contract Has2\n    associate Out\nstruct W<X>\n    Self is Has2 when X is i32\n        associate Has2.Out is PH<W<(X, X)>>\n    Self is Has2 when X is (i32, i32)\n        associate Has2.Out is i32\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: PH<W<i32>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | DuplicateBinding_Kd Self is Has2 | InvalidConstraint_Kd let p: PH<W<i32>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C3 (F's C2 ruling 283 (c), DECISIONS Q13): - the conditional conformance's `Self is Has2 when X is i32` record and S's PrerequisiteUnavailable_Kd (now its own InvalidConstraint_Kd): the cause's records are `Has2.Out is PH<W<(X, X)>>` (InvalidInlineLayout_Kd, InvalidConstraint_Kd) (ruling 283 (c))
    [InlineData("r-enum", "contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nenum S\n    A(PH<W<i32>>)\n    B\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("r-gen", "contract Has2\n    associate Out\nstruct V<Y>\n    Self is Has2\n    associate Has2.Out is i32\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S<Y>\n    let p: PH<W<Y>>\nfunc inspect2<Y>(a: S<Y>) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n", "InvalidInlineLayout_Kd Has2.Out is PH<W<(X, X)>> | InvalidConstraint_Kd PH<W<(X, X)>> | InvalidConstraint_Kd let p: PH<W<Y>> | InvalidConstraint_Kd PH<W<Y>> | UnprovenConstraint_Kd func [a@move] () => ()")] // G1928 (the owner's O-711 (A) and O-716 (a), DECISIONS Q13, R7-M286): + the capture's UnprovenConstraint_Kd, Y's own (no `Y is Owned`), which R7-C6 c (F's C6C-16, R7-M233) counted dependent
    [InlineData("r-mut", "contract Has2\n    associate Out\nstruct A<X>\n    Self is Has2\n    associate Has2.Out is PH<B<(X, X)>>\nstruct B<X>\n    Self is Has2\n    associate Has2.Out is PH<A<(X, X)>>\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: PH<A<i32>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<B<(X, X)>> | InvalidConstraint_Kd PH<B<(X, X)>> | InvalidInlineLayout_Kd Has2.Out is PH<A<(X, X)>> | InvalidConstraint_Kd PH<A<(X, X)>> | InvalidConstraint_Kd let p: PH<A<i32>> | InvalidConstraint_Kd PH<A<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - R7-C3 C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    [InlineData("k-inh", "contract Has2\n    associate Out\nopen struct Base<X>\n    Self is Has2\n    associate Has2.Out is PH<Leaf<(X, X)>>\n    public init() => ()\nstruct Leaf<X>: Base<X>\n    public init() => ()\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: PH<Leaf<i32>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n", "InvalidInlineLayout_Kd Has2.Out is PH<Leaf<(X, X)>> | InvalidConstraint_Kd PH<Leaf<(X, X)>> | InvalidInlineLayout_Kd Base<X>")] // R7-C3 C3-1b (F's C2 rulings 298, 302, DECISIONS Q13): the evidence step reads the inherited path's declared binding as failed, so generation stops there (no limit record, O-448 (a)); R7-C6 c (F's C6C-16, DECISIONS Q13, R7-M233): - C3-1b's dependent UnprovenConstraint_Kd at the capture, which rests on the rejected binding's node
    public void AnOwnedFailureOnAResolutionUsingItselfIsDerived(string id, string declarations, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", Records(declarations + "\n" + Main + "    return\n"))));

    // DECISIONS BU-76 (BU-61's first part wins): the settle rests a listed use on its held cause's first failed candidate only when no
    // site recorded a part for it first; a recorded part is kept, here one that is not Invalid, so the use is InternalInvariant_Kd.
    [Fact]
    public void TheSettleKeepsAPartAnotherSiteRecorded()
    {
        var c = CompilationTestHelper.ParseSuccess("contract Has2\n    associate Out\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\n" +
            "struct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nfunc use(s: i32) -> ()\n    let g: () -> () = func [s] () => ()\n    return\n\n" + Main + "    return\n");
        c.Bind();
        var use = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "g");
        var recorded = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "use");
        var impls = (ImplTable)typeof(Binding).GetField("impls", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        var held = impls.Paths.Single(static x => x.Type.Name == "W");
        Assert.Equal((BindingState.Invalid, BindingState.Resolved), (c.Semantics.StateOf(((ICheckCause)held).Use), c.Semantics.StateOf(recorded)));
        typeof(Binding).GetMethod("AddPendingPrerequisite", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.Binding, [use, recorded]);
        typeof(Binding).GetMethod("FailDerived", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Koto), typeof(ICheckCause)])!.Invoke(c.Binding, [use, held]);
        typeof(Binding).GetMethod("SettleDerivedUses", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.Binding, []);
        Assert.Equal(BindingFailure.Internal, c.Semantics.FailureOf(use));
    }

    // DECISIONS BU-76, R7-M233: FailDerived lists a use with its held cause's one node in a kept list, so a warm rebind that derives a use
    // from a resolution using itself (W's rejected binding's node), and settles it, allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindSettlesADerivedUseWithoutAllocating()
    {
        var c = CompilationTestHelper.ParseSuccess("contract Has2\n    associate Out\nstruct W<X>\n    Self is Has2\n    associate Has2.Out is PH<W<(X, X)>>\n" +
            "struct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S\n    let p: Option<PH<W<i32>>>\nfunc inspect(a: S) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n" + Main + "    return\n");
        Assert.False(c.Binding.Bind(BindingMode.Final).IsComplete);
        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // SPEC 8.2.3, 8.6.3 (DECISIONS BU-22, R7-M233): an identity step is read, never expanded: W<Yi>'s binding is the node of
    // Yi.(Has2).Out, whose identity premise S's walk reads through the one judge and walks, here 2 and 140 levels of constructed roots
    // (they were InternalInvariant_Kd at the closure). The walk ends at an associated Type of a premise conformance that nothing in scope proves
    // Owned, so the capture's record is independent (SPEC 15.2.3, 23.1.2) of the one at inspect's signature, whose premises inspect cannot
    // prove (one record per written occurrence, R7-V1c). The row with one conformance fewer (S is Invalid) pins a dependent UnprovenConstraint_Kd at the closure: an interim the owner
    // approved under PLAN G354 (3), removed with G354 (3)'s settle for Unknown Owned verdicts on a context that fails by the prologue.
    // In that row `let p` reads S's Invalid environment, which names its failed node (PLAN G651 U1), so its dependent record rests on that
    // node's reported one (rule W, DECISIONS Q13).
    [Theory]
    [InlineData(2, 3, "UnprovenConstraint_Kd S<Y> | UnprovenConstraint_Kd func [a@move] () => ()")]
    [InlineData(140, 141, "UnprovenConstraint_Kd S<Y> | UnprovenConstraint_Kd func [a@move] () => ()")]
    [InlineData(2, 2, "UnprovenConstraint_Kd PH<W<Y2>> | InvalidConstraint_Kd W<Y2> | InvalidConstraint_Kd S<Y> | UnprovenConstraint_Kd func [a@move] () => ()")] // R7-C3 (F's C2 ruling 283 (c), DECISIONS Q13): the cause's record is S's `Y1.(Has2).Out is PH<W<Y2>>` (UnprovenConstraint_Kd PH<W<Y2>>: Y2 is not proven Has2); S's `struct` record and the records over Y0, Y1, p, PH<W<Y0>> and W<Y0> go as its dependents; W<Y2>'s second and inspect's two S<Y> records change code: their formations read S's declaration, whose named unproven input is its own record (ruling 255), as Error (a read of a failed declaration, SPEC 8.3.1), not as dev's open Unknown; R7-V1c (ruling 2, Q13): the walk visits each written Type once, so W<Y2>'s second judgment (Unproven, which read the premise the first one failed) and S<Y>'s second copy go
    public void AnIdentityStepIsReadNotExpanded(int identities, int conformances, string records)
    {
        var parameters = string.Join(", ", Enumerable.Range(0, identities + 1).Select(static i => "Y" + i));
        var source = "contract Has2\n    associate Out\nstruct W<X>\n    X is Has2\n    Self is Has2\n    associate Has2.Out is X.(Has2).Out\n    let x: X\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S<" + parameters + ">\n" +
            string.Concat(Enumerable.Range(0, conformances).Select(static i => $"    Y{i} is Has2\n")) +
            string.Concat(Enumerable.Range(0, identities).Select(static i => $"    Y{i}.(Has2).Out is PH<W<Y{i + 1}>>\n")) +
            "    let p: PH<W<Y0>>\nfunc inspect<" + parameters + ">(a: S<" + parameters + ">) -> ()\n    let g: () -> () = func [a@move] () => ()\n    return\n\n" + Main + "    return\n";
        Assert.Equal(records.Replace("S<Y>", "S<" + parameters + ">", StringComparison.Ordinal), string.Join(" | ", Records(source)));
    }

    // SPEC 15.3.5 Fixed points, 8.2.3, 8.6.3, 15.2.3 (DECISIONS BU-22, R7-M233): a chain's projection is read as its binding's node, keyed
    // by the path, the identity and the later steps over the binding, and read by its parts mapped through the Subject, never expanded.
    // mx1 reads A1<Y>.(Has2).Out's node (Q<PH<A2<Y'>>>.(K).B in A1's formals), which reads Q's node under Q<PH<A2<Y'>>>, and so A2's under
    // A2<Y'>: valid, as its twin, n4 (an inner conformance at the end of a chain), mx2-ctl and mx2-identity (one judge: `Y.(Has2).Out` is
    // `PH<W<W<V>>>`, ending at `V.(Has2).Out is Owned`). mx2, A2's binding nested deeper, is the same reading: V and accepted (it was the
    // located Unsupported_Kd of the deleted re-entry test); mx2-m adds a move after the capture, so A5's MovedPlace_Kd at `a` is its one
    // record. mx3 and mx3r (G's binding reads C<G<(Z, Z)>> again, a self-edge of its node) and mg (D's and E's bindings read each other
    // through PH and PK) are V and Binding accepts them; mx3r's and mg's instance families are unbounded through `rc/`, so generation's
    // located GenerationResourceLimit_Kd moves to the capture, its first requester (DECISIONS R5-M170; dev's at the parameter's Type).
    // mg-inline stores them inline, an inline cycle at both bindings (SPEC 6.2), and the capture rests on their records with none of its
    // own (Q13: dev's dependent UnprovenConstraint_Kd goes). mxq: a later step's Contract reference M<A1<Y>> is M<Self> in A1's formals. mxq2-mxq6 are V and the named limit, a located Unsupported_Kd at the
    // stored Type (the owner's 「O-642 は (i)」, PLAN G1775): the later reference M<U> has no anti-substitution into A1's formals (mxq2,
    // V in no argument) or several (mxq3 a closed argument kept or its formal, mxq4 likewise, mxq5 two equal arguments, mxq6 an argument
    // containing another).
    [Theory]
    [InlineData("mx1", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct A2<Y>\n    Self is Has2\n    associate Has2.Out is Q<i32>\n    let y: Y\nstruct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<PH<A2<Y>>>\n    let y: Y\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "")]
    [InlineData("mx1-twin", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<i32>\n    let y: Y\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "")]
    [InlineData("n4", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Hk<X>\n    Self is K\n    associate K.B is i32\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct A1<Y>\n    Self is Has2\n    associate Has2.Out is Hk<Y>\n    let y: Y\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "")]
    [InlineData("mx2", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct A2<Y>\n    Self is Has2\n    associate Has2.Out is Q<H<H<H<H<H<H<H<H<i32>>>>>>>>>\n    let y: Y\nstruct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<PH<A2<Y>>>\n    let y: Y\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "")]
    [InlineData("mx2-m", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct A2<Y>\n    Self is Has2\n    associate Has2.Out is Q<H<H<H<H<H<H<H<H<i32>>>>>>>>>\n    let y: Y\nstruct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<PH<A2<Y>>>\n    let y: Y\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        let b = a@move\n        return\n", "MovedPlace_Kd a")]
    [InlineData("mx2-identity", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct W<X>\n    X is Has2\n    Self is Has2\n    associate Has2.Out is X.(Has2).Out\n    let x: X\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S<Y, V>\n    Y is Has2\n    V is Has2\n    Y is Owned\n    V is Owned\n    Y.(Has2).Out is PH<W<W<V>>>\n    V.(Has2).Out is Owned\n    let p: PH<W<Y>>\n    func inspect(a: S<Y, V>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "")] // R7-C3: valid; the identity path ends at V.(Has2).Out is Owned (SPEC 8.2.3, 8.3.3)
    [InlineData("mx2-ctl", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct PH<T>\n    T is Has2\n    T.(Has2).Out is K\n    let v: T.(Has2).Out.(K).B\nstruct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<H<H<H<H<H<H<H<H<i32>>>>>>>>>\n    let y: Y\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n    func inspect(a: S<Y>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "")]
    [InlineData("mx3", RootGrowth + "struct M<V>\n    V is ObjectPayload\n    Self is B\n    associate B.Y is i32\n    let n: i32\n" + ReadsGrowth + CaptureS, "")]
    [InlineData("mx3r", RootGrowth + "struct M<V>\n    V is ObjectPayload\n    Self is B\n    associate B.Y is rc/V\n    let n: i32\n" + ReadsGrowth + CaptureS, "GenerationResourceLimit_Kd func [a@move] () => ()")]
    [InlineData("mg", Mg + "rc/" + MgTail + CaptureS, "GenerationResourceLimit_Kd func [a@move] () => ()")]
    [InlineData("mg-inline", Mg + MgTail + CaptureS, "InvalidInlineLayout_Kd K.B is PH<E<H<X>>> | InvalidConstraint_Kd PH<E<H<X>>> | InvalidInlineLayout_Kd Has2.Out is PK<D<H<Z>>> | InvalidConstraint_Kd PK<D<H<Z>>> | InvalidConstraint_Kd let p: PK<D<i32>> | InvalidConstraint_Kd PK<D<i32>>")] // R7-C6 c (F's C6C-16, DECISIONS Q13): dev's records - the capture's dependent UnprovenConstraint_Kd
    [InlineData("mxq", "contract Has2\n    associate Out\ncontract M<A>\n    associate B\nstruct H<X>\n    let x: X\n" + QOpen + "struct PH<T>\n    T is Has2\n    T.(Has2).Out is M<T>\n    let v: T.(Has2).Out.(M<T>).B\nstruct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<A1<Y>>\n    let y: Y\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y>>\n" + CaptureY, "")]
    [InlineData("mxq2", LaterStep + QClosed + "struct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<A1<Y>>\n    let y: Y\nstruct S<Y, V>\n    Y is Owned\n    V is i32\n    let p: PH<A1<Y>, V>\n" + CaptureYV, "Unsupported_Kd PH<A1<Y>, V>")]
    [InlineData("mxq3", LaterStep + QClosed + "struct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<A1<Y>>\n    let y: Y\nstruct S\n    let p: PH<A1<i32>, i32>\n" + CaptureS, "Unsupported_Kd PH<A1<i32>, i32>")]
    [InlineData("mxq4", LaterStep + QOpen + "struct A1<Y>\n    Self is Has2\n    associate Has2.Out is Q<Y>\n    let y: Y\nstruct S\n    let p: PH<A1<i32>, i32>\n" + CaptureS, "Unsupported_Kd PH<A1<i32>, i32>")]
    [InlineData("mxq5", LaterStep + QOpen + "struct A1<Y1, Y2>\n    Self is Has2\n    associate Has2.Out is Q<Y2>\n    let y: Y1\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y, Y>, Y>\n" + CaptureY, "Unsupported_Kd PH<A1<Y, Y>, Y>")]
    [InlineData("mxq6", LaterStep + QOpen + "struct A1<Y1, Y2>\n    Self is Has2\n    associate Has2.Out is Q<H<Y1>>\n    let y: Y2\nstruct S<Y>\n    Y is Owned\n    let p: PH<A1<Y, H<Y>>, H<Y>>\n" + CaptureY, "Unsupported_Kd PH<A1<Y, H<Y>>, H<Y>>")]
    public void AMixedChainReadsEachBindingAsItsNode(string id, string declarations, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", Records(declarations + "\n" + Main + "    return\n"))));

    // SPEC 15.2.3 (S2-h22): OwnedOrigins are the outer Origin and the Semantics target, so no raw layer adds one: a `during self` struct
    // over an Owned T is Owned. A parameter's raw layer stating any other Origin is one InvalidOriginBinding_Kd at the layer (SPEC 5.7,
    // S1-h44): record selection where the erasure was UnprovenConstraint_Kd, V -> I for `static` (raw C C1b-2b).
    [Theory]
    [InlineData("func f(r: ref/i32, p: raw/i32 during r) => keep(p)", "InvalidOriginBinding_Kd: raw/i32 during r")]
    [InlineData("func f(p: raw/i32 during static) => keep(p)", "InvalidOriginBinding_Kd: raw/i32 during static")]
    [InlineData("struct B<T>\n    let data: raw/T during self\n    public init() => self.data = null\nfunc f() => keep(B<i32>.init())", null)]
    public void ARawLayerAddsNoOwnedOrigin(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], RawPointerSyntaxTest.Records("func keep<T>(value: T)\n    T is Owned\n    _ = value@move\n" + declarations));

    // SPEC 7.7.4, 15.2.3 (DECISIONS BU-73, PLAN G353): an erasure judges its subject's complete environment, never its call signature,
    // which the required Function Type states: a Closure whose signature fixes an enclosing function's Origin converts (p1, p11), a
    // capture of the borrowed parameter stays the one record at the value (p12), and a maker's result converts (p2, below).
    [Theory]
    [InlineData("p1", "func f(r: ref/i32) -> i32\n    let inner = func (y: ref/i32 during r) => ()\n    let g: (ref/i32 during r) -> () = inner\n    return 1", null)]
    [InlineData("p11", "func f(r: ref/i32) -> i32\n    let n = 1\n    let inner = func [n] (y: ref/i32 during r) -> i32 => n\n    let g: (ref/i32 during r) -> i32 = inner\n    return 1", null)]
    [InlineData("p12", "func f(r: ref/i32) -> i32\n    let inner = func [r] (y: ref/i32 during r) -> i32 => 0\n    let g: (ref/i32 during r) -> i32 = inner\n    return 1", "UnprovenConstraint_Kd: inner")]
    public void AnErasureJudgesTheEnvironmentNotTheSignature(string id, string declarations, string? records)
        => Assert.Equal([id, .. records is null ? [] : records.Split(" | ")], [id, .. RawPointerSyntaxTest.Records(declarations)]);

    // p2: a maker's result through a call. The old Analysis' stop at it (DECISIONS R4-M159's K5: five located Unsupported_Kd, at the
    // maker's two signatures, `let c = outer(p)`, `outer(p)` and `c`) went with the MIR deciding acceptance (H5; 1a, the owner
    // 2026-11-03): the program has no record, and a Library build (every root, K11) generates h.
    [Fact]
    public void AMakersResultThroughACallConverts()
    {
        const string Declarations = "func h(p: ref/i32) -> i32\n    let outer = func (x: ref/i32) => func (y: ref/i32 during x) -> i32 => 0\n    let c = outer(p)\n    let g: (ref/i32 during p) -> i32 = c@move\n    return 1";
        Assert.Empty(RawPointerSyntaxTest.Records(Declarations));
        Assert.Contains("h", MinimalEmissionTest.GeneratedBodies(Declarations + "\npublic func main() => ()\n", OutputKind.Library, accepted: true));
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A unit other than
    // guard is the plan's unit that makes the row pass: the row is Explicit until that unit lands and removes the marker.
    [Theory]
    // SPEC 15.2.3, 8.3.2: a premise proves a stored projection Owned, through an identity step too; without it the erasure's Owned is Unknown.
    [InlineData("guard", "hp-ctl", HeldPair + "struct S<Y>\n    Y is Has2\n    Y is Owned\n    Y.(Has2).Out is Owned\n    let p: PH<Y>\n" + CaptureY, "")]
    [InlineData("guard", "hp-mo2", HeldPair + "struct S<Y, V>\n    Y is Has2\n    V is Has2\n    Y is Owned\n    V is Owned\n    Y.(Has2).Out is PH<V>\n    V.(Has2).Out is Owned\n    let p: PH<Y>\n" + CaptureYV, "")]
    [InlineData("guard", "hp-deep", HeldPair + "struct S<Y>\n    Y is Has2\n    Y is Owned\n    Y.(Has2).Out is Has2\n    Y.(Has2).Out is Owned\n    Y.(Has2).Out.(Has2).Out is Owned\n    let p: PH<Y.(Has2).Out>\n" + CaptureY, "")]
    [InlineData("guard", "hp-n", HeldPair + "struct S<Y, V>\n    Y is Has2\n    V is Has2\n    Y is Owned\n    V is Owned\n    Y.(Has2).Out is PH<V>\n    let p: PH<Y>\n" + CaptureYV, "UnprovenConstraint_Kd: let g: () -> () = func [a@move] () => ()")]

    // SPEC 8.2.3, 15.2.3, 8.3.3: each identity step resolves and every stored Type ends at i32, so Owned is Proven, at an erasure and at a call, and no
    // limit is reached. An unresolved stored Type stays its own failure (mp-bad).
    [InlineData("guard", "mp", MixedChain + MixedStore + "    func inspect(a: S<Z, V>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "")]
    [InlineData("guard", "mp-call-g", MixedChain + "group Kq\n    public func need<T>(x: T) -> ()\n        T is Owned\n        return\n" + MixedStore + "    func inspect(a: S<Z, V>) -> ()\n        Kq.need(a@move)\n        return\n", "")] // R7-C6 c (F's C6C-12 item 3): the call half; `need` in a group, which S's member sees (SPEC 6.1.1)
    [InlineData("guard", "mp-two", MixedChain + MixedStore + "    func inspect(a: S<Z, V>, b: S<Z, V>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        let h: () -> () = func [b@move] () => ()\n        return\n", "")]
    [InlineData("guard", "mp-bad", MixedChain + MixedStore + "    let q: Missing\n    func inspect(a: S<Z, V>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        return\n", "*: let q: Missing | ...")]
    public void OwnedReachesAStoredProjection(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // R7-C3 (F's C2 ruling 304, the Middle's RP17 on Q-584: B1, C2; SPEC 6.2, 8.2.3, 15.6). y1: S2's storage `V.(Has2).Out` is S2<V>
    // under its premise, so it reaches S2 again: InvalidInlineLayout_Kd at S2 (dev's; the inline walk reads the projection through the
    // one judge, and failed before the fix: accepted). y4: S2's record with a concrete Z. The formations `S2<Z>` at Z's binding and at
    // `use`'s parameter read S2's failed premise `V.(Has2).Out is S2<V>` and nothing failed of their own: uses, which rest on S2's
    // premise records (DECISIONS R7-M63 "its uses rest", SPEC 8.2.3; G2200f), so S2's records alone are reported. Dev's dependents (the
    // Middle's RP17 re-check, finding 2: PrerequisiteUnavailable_Kd at `let p`, InvalidConstraint_Kd at `p` and a second at its Type, and
    // InvalidConstraint_Kd at Z's `Self is Has2`) rest on the same records (DECISIONS Q13). z03 (the RP17 re-check's C3):
    // a chain whose premise is only at its root A stores A again through B and C (SPEC 6.2: in A's scope the stored projection is A<V>),
    // so InvalidInlineLayout_Kd is A's, beside the premise's and A's field's InvalidConstraint_Kd records, and B and C stay valid; dev
    // accepts it (a newly rejected invalid program). da1/da2: the identified `T.(K).X` local is an i32 to A5 (dv1's counterpart, newly
    // accepted da2). m4: mx2-identity's inspect reaches A5 (MovedPlace_Kd in place of the G369 Unsupported_Kd).
    [Theory]
    [InlineData("y1", "contract Has2\n    associate Out\nstruct S2<V>\n    V is Has2\n    V.(Has2).Out is S2<V>\n    let p: V.(Has2).Out\npublic func main() => ()\n", "InvalidInlineLayout_Kd struct | InvalidConstraint_Kd V.(Has2).Out | InvalidConstraint_Kd S2<V> | InvalidConstraint_Kd let p: V.(Has2).Out | InvalidConstraint_Kd V.(Has2).Out")]
    [InlineData("y4", "contract Has2\n    associate Out\nstruct S2<V>\n    V is Has2\n    V.(Has2).Out is S2<V>\n    let p: V.(Has2).Out\nstruct Z\n    Self is Has2\n    associate Has2.Out is S2<Z>\nfunc use(s: ref/S2<Z>) -> i32 => 0\npublic func main() => ()\n", "InvalidInlineLayout_Kd struct | InvalidConstraint_Kd V.(Has2).Out | InvalidConstraint_Kd S2<V> | InvalidConstraint_Kd let p: V.(Has2).Out | InvalidConstraint_Kd V.(Has2).Out")]
    [InlineData("z03", "contract Has2\n    associate Out\nstruct C<V>\n    V is Has2\n    let c: V.(Has2).Out\nstruct B<V>\n    V is Has2\n    let b: C<V>\nstruct A<V>\n    V is Has2\n    V.(Has2).Out is A<V>\n    let a: B<V>\npublic func main() => ()\n", "InvalidInlineLayout_Kd struct | InvalidConstraint_Kd V.(Has2).Out | InvalidConstraint_Kd A<V> | InvalidConstraint_Kd let a: B<V> | InvalidConstraint_Kd B<V>")]
    [InlineData("da1", "public contract Origin\npublic struct Source\n    Self is Origin\ncontract K\n    associate X\n    Self.(K).X is i32\n    Source is Origin\nfunc sink(v: ref/i32) -> i32 => 0\nfunc f<T>(v: T.(K).X) -> i32\n    T is K\n    var c: T.(K).X = v\n    let r = c@ref\n    c = 5\n    return sink(r)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd c = 5")]
    [InlineData("da2", "public contract Origin\npublic struct Source\n    Self is Origin\ncontract K\n    associate X\n    Self.(K).X is i32\n    Source is Origin\nfunc sink(v: ref/i32) -> i32 => 0\nfunc f<T>(v: T.(K).X) -> i32\n    T is K\n    var c: T.(K).X = v\n    let r = c@ref\n    let k = sink(r)\n    c = 5\n    return k\npublic func main() => ()\n", "")]
    [InlineData("m4", "contract Has2\n    associate Out\ncontract K\n    associate B\nstruct H<X>\n    let x: X\nstruct Q<X>\n    Self is K\n    associate K.B is H<X>\nstruct W<X>\n    X is Has2\n    Self is Has2\n    associate Has2.Out is X.(Has2).Out\n    let x: X\nstruct PH<T>\n    T is Has2\n    let v: T.(Has2).Out\nstruct S<Y, V>\n    Y is Has2\n    V is Has2\n    Y is Owned\n    V is Owned\n    Y.(Has2).Out is PH<W<W<V>>>\n    V.(Has2).Out is Owned\n    let p: PH<W<Y>>\n    func inspect(a: S<Y, V>) -> ()\n        let g: () -> () = func [a@move] () => ()\n        let b = a@move\n        return\n\npublic func main() -> ()\n    return\n", "MovedPlace_Kd a")]
    public void AnIdentifiedTypeIsOneTypeForStorageAndA5(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", Records(program))));

    // SPEC 7.7.1, 7.7.4, 15.2.3, 15.6.1 (PLAN G2245): an erasure is the operation of the body that evaluates the literal, so its environment
    // is Owned by that body's premises; what the literal's own input states is a premise of the literal's body alone. Each row fails at `at`
    // where no premise of the evaluating body relates a to `static`, and is valid where one does (`premise`, at the mark).
    [Theory]
    // How the literal's input states the relation: a layer, a clause of its Type, an equality, a chain through a second Origin, a held Function Type, an omitted parameter Type.
    [InlineData("layer", "func k(x: ref/i32 during a) -> (" + Told + ") -> i32\n§    return " + OwnInput + "\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("ref", "func k(x: ref/i32 during a) -> (ref/(ref/i32 during a) during static) -> i32\n§    return func [x] (p: ref/(ref/i32 during a) during static) -> i32 => x@follow\n", "    origin a outlives static\n", "func [x] (p: ref/(ref/i32 during a) during static) -> i32 => x@follow")]
    [InlineData("clause", "struct E {e}\n    origin e outlives static\n    public let v: ref/i32 during e\n    public init(v: ref/i32 during e) => self.v = v\nfunc k(x: ref/i32 during a) -> (Option<E{d}>) -> i32\n§    origin d.e == a\n    return func [x] (p) => x@follow\n", "    origin a outlives static\n", "func [x] (p) => x@follow")]
    [InlineData("equality", "struct E {e}\n    origin e == static\n    public let v: ref/i32 during e\n    public init(v: ref/i32 during e) => self.v = v\nfunc k(x: ref/i32 during a) -> (Option<E{d}>) -> i32\n§    origin d.e == a\n    return func [x] (p) => x@follow\n", "    origin a outlives static\n", "func [x] (p) => x@follow")]
    [InlineData("through", "func k(x: ref/i32 during a, y: ref/i32 during b) -> (Option<ref/(ref/i32 during a) during b>, Option<ref/(ref/i32 during b) during static>) -> i32\n§    return func [x] (p, q) => x@follow\n", "    origin a outlives static\n", "func [x] (p, q) => x@follow")]
    [InlineData("function", "func k(x: ref/i32 during a) -> (Option<ref/((ref/i32 during a) -> i32) during static>) -> i32\n§    return func [x] (p) => x@follow\n", "    origin a outlives static\n", "func [x] (p) => x@follow")]

    // The position that erases it, a `var` local's region (judged once the body is bound) and a Move capture.
    [InlineData("let", "func k(x: ref/i32 during a) -> i32\n§    let f: (" + Told + ") -> i32 = " + OwnInput + "\n    return 0\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("argument", "func take(f: (" + Told + ") -> i32, x: ref/i32 during a) -> i32 => 0\nfunc k(x: ref/i32 during a) -> i32\n§    return take(" + OwnInput + ", x)\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("generic", "func take<T>(t: T, f: (Option<ref/T during static>) -> i32) -> i32 => 0\nfunc k(x: ref/i32 during a) -> i32\n§    return take(x, " + OwnInput + ")\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("payload", "func k(x: ref/i32 during a) -> Option<(" + Told + ") -> i32>\n§    return .Some(" + OwnInput + ")\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("tuple", "func k(x: ref/i32 during a) -> i32\n§    let t: ((" + Told + ") -> i32, i32) = (" + OwnInput + ", 0)\n    return 0\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("arm", "func k(x: ref/i32 during a, b: bool) -> i32\n§    let f: (" + Told + ") -> i32 = if b => " + OwnInput + " else => func [] (p) => 0\n    return 0\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("omitted", "func k(x: ref/i32 during a) -> i32\n§    let f: (" + Told + ") -> i32 = func (p) => x@follow\n    return 0\n", "    origin a outlives static\n", "func (p) => x@follow")]
    [InlineData("move", "struct G {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k(x: ref/i32 during a) -> (" + Told + ") -> i32\n§    let g = G.init(x)\n    return func [g@move] (p) => 0\n", "    origin a outlives static\n", "func [g@move] (p) => 0")]
    [InlineData("var", "func k(x: ref/i32 during a) -> i32\n§    var s = x\n    let f: (" + Told + ") -> i32 = func [s] (p) => s@follow\n    return 0\n", "    origin a outlives static\n", "func [s] (p) => s@follow")]
    [InlineData("default", "func take(x: ref/i32 during a, f: (" + Told + ") -> i32 = " + OwnInput + ") -> i32\n§    return 0\n", "    origin a outlives static\n", OwnInput)]
    [InlineData("getter", "struct S {a}\n§    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public computed f: (" + Told + ") -> i32\n        get() -> (" + Told + ") -> i32\n            let y = self.x\n            return func [y] (p) => y@follow\n", "    origin a outlives static\n", "func [y] (p) => y@follow")]
    [InlineData("field", "struct S {a}\n§    public let x: ref/i32 during a\n    public let f: (" + Told + ") -> i32 = func [] (p) => 0\n    public init(x: ref/i32 during a) => self.x = x\n", "    origin a outlives static\n", "func [] (p) => 0")]

    // The literal is the whole body of the function around it: that function's own input proves it, or a default argument and a written Type that only its signature's premises may prove.
    [InlineData("expression", "func k(x: ref/i32 during a§) -> (" + Told + ") -> i32 => " + OwnInput, ", q: " + Told, OwnInput)]
    [InlineData("default-need", "func need<T>(t: T) -> i32\n    T is Owned\n    return 0\nfunc k(x: ref/i32 during a§, n: i32 = need(x)) -> (" + Told + ") -> i32 => func [] (p) => 0", ", q: " + Told, "need(x)")]
    [InlineData("signature", "struct OB<T>\n    T is Owned\n    public let v: T\n    public init(v: T) => self.v = v@move\nfunc k(x: ref/i32 during a§, c: OB<ref/i32 during a>) -> (" + Told + ") -> i32 => func [] (p) => 0", ", q: " + Told, "OB<ref/i32 during a>")]
    [InlineData("meet", "func k(x: ref/i32 during a, m: ref/i32 during (a and b), o: ref/i32 during b, w: Option<ref/(ref/i32 during b) during static>§) -> (" + Told + ") -> i32 => func [m] (p) => m@follow", ", q: " + Told, "func [m] (p) => m@follow")]

    // A literal inside another: the enclosing literal's body evaluates it, so that literal's input proves it and its own does not; one Type asked in both bodies has both answers.
    [InlineData("outer", "func k(x: ref/i32 during a) -> i32\n    let h = func [x] (n: i32§) -> i32\n        let f: () -> i32 = func [x] () => x@follow\n        return f()\n    return 0\n", ", p: " + Told, "func [x] () => x@follow")]
    [InlineData("outer-expression", "func k(x: ref/i32 during a) -> i32\n    let h = func [x] (n: i32§) -> (() -> i32) => func [x] () => x@follow\n    return 0\n", ", p: " + Told, "func [x] () => x@follow")]
    [InlineData("inner", "func k(x: ref/i32 during a) -> i32\n    let h = func [x] (n: i32§) -> i32\n        let f: (" + Told + ") -> i32 = " + OwnInput + "\n        return 0\n    return 0\n", ", p: " + Told, OwnInput)]
    [InlineData("inside", "func need<T>(t: T) -> i32\n    T is Owned\n    return 0\nfunc k(x: ref/i32 during a) -> i32\n    let h = func [x] (n: i32§) -> i32 => need(x)\n    return 0\n", ", p: " + Told, "need(x)")]
    [InlineData("both", "func need<T>(t: T) -> i32\n    T is Owned\n    return 0\nfunc k(x: ref/i32 during a) -> i32\n§    let f: (" + Told + ") -> i32 = func [x] (p) => need(x)\n    return 0\n", "    origin a outlives static\n", "func [x] (p) => need(x)")]

    // The literal captures a local whose region its call leaves to the body around the literal, which alone reads the region's sources.
    [InlineData("call region", "func j(x: ref/i32 during q, y: Option<ref/i32 during q>) -> ref/i32 during q => x\nfunc k(x: ref/i32 during a) -> () -> i32\n§    let t = j(x, .None)\n    return func [t] () => t@follow\n", "    origin a outlives static\n", "func [t] () => t@follow")]
    [InlineData("call region, argument", "func j(x: ref/i32 during q, y: Option<ref/i32 during q>) -> ref/i32 during q => x\nfunc take(f: () -> i32) -> i32 => 0\nfunc k(x: ref/i32 during a) -> i32\n§    let t = j(x, .None)\n    return take(func [t] () => t@follow)\n", "    origin a outlives static\n", "func [t] () => t@follow")]
    [InlineData("call region, generic", "func j(x: ref/i32 during q, y: Option<ref/i32 during q>) -> ref/i32 during q => x\nfunc app<T>(x: T, f: () -> T) -> T => f()\nfunc k(x: ref/i32 during a) -> i32\n§    let t = j(x, .None)\n    return app(t, func [t] () => t)@follow\n", "    origin a outlives static\n", "func [t] () => t")]
    public void AnErasureReadsThePremisesOfTheBodyThatEvaluatesTheLiteral(string form, string program, string premise, string at)
    {
        string Shown(string premise) => $"{form}: {string.Join("; ", Records(program.Replace("§", premise, StringComparison.Ordinal) + "\npublic func main() => ()\n"))}";
        Assert.Equal($"{form}: UnprovenConstraint_Kd {at}", Shown(string.Empty));
        Assert.Equal($"{form}: ", Shown(premise));
    }

    // R7-D3 C (DECISIONS BU-73): the erasure's Owned failure explained through n Closure signatures (OwnChain). Invalid: the record at the
    // converted value names d's capture c100 and c0's captured borrow of v, reached through 100 signatures; valid with c0 capturing nothing.
    [Fact]
    public void AnOwnedFailureIsExplainedThroughClosureSignatures()
    {
        Assert.Empty(Records(OwnChain(100, capture: false)));
        var source = OwnChain(100, capture: true);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedConstraint_Kd), "d@move"), (error.Code, Text(source, error.Span)));
        Assert.Contains("the capture c100 depends on the borrow v, which is not static", error.Note, StringComparison.Ordinal);
    }

    // R7-D3 C c1 (the Front reader's F1): the walk leaves a deep branch with no refuted leaf and goes on at its parent's next part. In
    // g<T>, c0 captures a20, whose 20 signatures end at a0's `x: T` (Unknown with no premise, never refuted), then r; c1..c30 follow
    // through signatures. Invalid: the record names c30 and the borrow v; valid with `T is Owned` and c0 capturing a value (labels:
    // r7-d3c review-f bkmid30-i, bkmid30-v).
    [Theory]
    [InlineData(false, "UnsatisfiedConstraint_Kd d@move")]
    [InlineData(true, "")]
    public void TheOwnedWalkGoesOnAfterADeepBranchWithNoRefutedLeaf(bool valid, string records)
    {
        var source = Pass + "func g<T>(t: ref/T) -> i32\n" + (valid ? "    T is Owned\n    let k = 1\n" : "    let v = 1\n    let r = v@ref\n") +
            "    let a0 = func [] (x: T) -> i32 => 0\n" + Links("a", 20) + $"    let c0 = func [a20, {(valid ? "k" : "r")}] () -> i32 => 1\n" + Links("c", 30) +
            "    let d = func [c30] () -> i32 => 0\n    let f: () -> i32 = d@move\n    return 0\npublic func main() => ()\n";
        var output = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("; ", output.Diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)}")));
        Assert.All(output.Diagnostics, static x => Assert.Contains("the capture c30 depends on the borrow v, which is not static", x.Note, StringComparison.Ordinal));
    }

    // R7-D3 C c1 (DECISIONS BU-135): the walk that explains the failure (OwnedMember's RefutedLeaf) holds the chain's depth on its own
    // frames, never the host's stack. At 1,000 links, the erasure's Owned proof run again after Bind on a thread whose 256 KB stack a
    // recursion of about four host frames a link would overflow completes with the fact it has on a 64 MB stack: the record's member
    // (capture 0, c1000) and its refuted leaf.
    [Fact]
    public void TheOwnedWalkHoldsAChainsDepthOnItsOwnStack()
    {
        var c = CompilationTestHelper.ParseSuccess(OwnChain(1000, capture: true));
        Assert.False(c.Bind().IsComplete);
        var use = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "f").InitializerKoto!;
        var main = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "main");
        var prove = typeof(Binding).GetMethod("ProveErasedOwned", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var expected = Owned(64 << 20);
        var fact = expected.GetType();
        Assert.Equal((0, true), ((int)fact.GetProperty("Member")!.GetValue(expected)!, (bool)fact.GetProperty("Refuted")!.GetValue(expected)!));
        Assert.Equal(expected, Owned(256 << 10));

        object Owned(int stack)
        {
            object?[] arguments = [use.TypeOf(), use, new ExecutableBody(main.SymbolOf()), null];
            Exception? fault = null;
            var thread = new Thread(() => fault = Record.Exception(() => prove.Invoke(c.Binding, arguments)), stack);
            thread.Start();
            thread.Join();
            Assert.Null(fault);
            return arguments[3]!;
        }
    }

    // R7-D3 C c1: the walk's frames are Binding's scratch, kept across passes, so a warm Bind that explains the failure through 100
    // signatures, its frames more than the links, allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmBindExplainsAnOwnedFailureThroughSignaturesWithoutAllocating()
    {
        var c = CompilationTestHelper.ParseSuccess(OwnChain(100, capture: true));
        Assert.False(c.Binding.Bind(BindingMode.Final).IsComplete);
        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        var frames = typeof(Binding).GetField("ownedFrames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.True((int)frames.GetType().GetProperty("RetainedCapacity", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(frames)! > 100);
    }

    // SPEC 7.7.4, 15.2.3 (labels: r7-d3c ownchain-i, ownchain-v): d's environment holds c_n, and each c_i's signature names ref/c_(i-1)
    // (a concrete Closure's fixed signature Origins), so its OwnedOrigins reach c0's capture through n signatures: not Owned when c0
    // captures a borrow of a local (one record at `d@move`), Owned when it captures nothing.
    internal static string OwnChain(int links, bool capture)
        => Pass + Main + (capture ? "    let v = 1\n    let r = v@ref\n    let c0 = func [r] () -> i32 => 1\n" : "    let c0 = func [] () -> i32 => 1\n") +
            Links("c", links) + $"    let d = func [c{links}] () -> i32 => 0\n    let f: () -> i32 = d@move\n";

    // The locals name1..name<links>, each a Closure whose fixed signature names a borrow of the last (Pass).
    private static string Links(string name, int links)
        => string.Concat(Enumerable.Range(1, links).Select(i => $"    let {name}{i} = pass({name}{i - 1}@ref, func [] (x) -> i32 => 1)\n"));

    private static string[] Records(string source) => [.. DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)}")];

    private static string Text(string source, SourceSpan? span) => span is { } at ? source.Substring(at.Start, at.Length) : string.Empty;
}
