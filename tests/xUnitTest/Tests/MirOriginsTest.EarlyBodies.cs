// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// PLAN G2426 (SPEC 15.3.2, 15.3.3, 15.3.4, 9.3; DECISIONS BU-264, R7-M422): a body's function binds its Constraints and header
// after the formations are published and the slots solved, so a body local they demand owes its Types' formations and reads its
// slots' variance: each I is its control's record, each V accepted (each labelled from SPEC before its run).
public sealed partial class MirOriginsTest
{
    // A function whose body declares the local `w` and a function that names it; the call of `g` in `w`'s initializer owes `a outlives b`.
    private const string Around = "func k(a: ref/i32, b: ref/i32) -> ref{b}/i32\n";
    private const string Proven = "    origin a outlives b\n";
    private const string NamesW = "    func g(x: ref{origin q}/i32, y: ref{origin r}/i32, z: Option<ref{w}/i32>) -> ref{r}/i32\n        origin q outlives r\n        return x\n";

    [Theory]
    [InlineData("nc1s-v", "// nc1s-v\ncontract Source\n    associate Item\nstruct Cursor {origin at}\n    Self is Source\n    associate Item is ref{at}/i32\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc outer() -> i32\n    func f<T>(v: ref/T, x: ref{origin k}/i32, y: ref{k}/i32) -> ref{k}/i32\n        T is Source\n        T.(Source).Item is Cursor{k}.Item\n        var r = x\n        r = y\n        return r\n    return 0\npublic func main() => ()\n", "")] // A body function's associated-binding Constraint bound after the formations keeps its binding.
    [InlineData("nc1s-i", "// nc1s-i\ncontract Source\n    associate Item\nstruct Cursor {origin at}\n    Self is Source\n    associate Item is ref{at}/i32\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc outer() -> i32\n    func f<T>(v: ref/T, x: ref{origin k}/i32, y: ref/i32) -> ref{k}/i32\n        T is Source\n        T.(Source).Item is Cursor{k}.Item\n        var r = x\n        r = y\n        return r\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 15:16")] // A body function's associated-binding Constraint bound after the formations keeps its binding.
    // A root function's body is its document's top-level statements (PLAN G2437): its header and Constraints demand a top-level local after
    // the publication, so each I is its record without the function, and each V stays accepted. n3-box-i read a freed buffer natively.
    // A body's function's Constraints keep their projections as written, as a root function's do (RecursiveContractTest's n8-e4, guard-e6
    // and ground-deepq, the function nested in `outer`).
    [InlineData("n8-e4-nest-v", "contract Holder\n    associate Item\ncontract CopyHolder: Holder\n    Self.(Holder).Item is Copy\ncontract OwnHolder: Holder\n    Self.(Holder).Item is Owned\ncontract OCHolder: Holder\n    Self.(Holder).Item is Copy and Owned\ncontract Mark\nfunc needMark<V>(v: ref/V)\n    V is Mark\n    ()\nstruct P2\n    Self is Copy\n    Self is Mark\n    public var x: i32\n    public init(x: i32) => self.x = x\nstruct PH2\n    Self is CopyHolder\n    associate Holder.Item is P2\nfunc outer() -> i32\n    func f<T>(x: ref/P2)\n        T is PH2\n        T.(Holder).Item is Mark\n        needMark<P2>(x)\n    return 0\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("guard-e6-nest-i", "contract Holder\n    associate Item\ncontract CopyHolder: Holder\n    Self.(Holder).Item is Copy\ncontract OwnHolder: Holder\n    Self.(Holder).Item is Owned\ncontract OCHolder: Holder\n    Self.(Holder).Item is Copy and Owned\nstruct P\n    Self is Copy\n    public var x: i32\n    public init(x: i32) => self.x = x\nstruct PH\n    Self is CopyHolder\n    associate Holder.Item is P\nstruct PO\n    Self is OwnHolder\n    associate Holder.Item is P\nstruct POC\n    Self is OCHolder\n    associate Holder.Item is P\nfunc outer() -> i32\n    func f<T>(x: T.(Holder).Item) -> i32\n        T is PH\n        T.(Holder).Item is i32\n        return 0\n    return 0\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd 25:9")]
    [InlineData("ground-deepq-nest-l", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nfunc needCopy<W>(w: ref/W)\n    W is Copy\n    ()\nfunc outer() -> i32\n    func f<T, V>(x: ref/V)\n        T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>\n        V is T.(C).X\n        needCopy(x)\n    return 0\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "AnalysisLimit_Kd 16:10")]
    // Their admitted sets, object forms and associated names are judged once those clauses are bound, as a root function's are
    // (PairCaseTypeTest's tw-child-w, ObjectPayloadTest, UseLookupTest; the function nested in `outer`). PLAN G2588 r2.4: the clause binds
    // after the proof gate, and its 9.7.3 judgment still waits until the function's clauses close (ClausesOpen), so the ambiguity is
    // recorded then and the function keeps no InvalidConstraint_Kd of its own (amb3-nest, own-nest; UseLookupTest's root rows).
    [InlineData("tw-child-w-nest-v", "contract Peek<s/T, U>\n    s is ref or uniq\n\ncontract Child<W>: Peek<W, i32>\n\nfunc outer() -> i32\n    func g<s2/V, X, F>(d: s2/V, x: X, f: F) -> i32\n        X is Child<s2/V>\n        F is Callable<owner, (s2/V) -> uniq/i32>\n        return 0\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 9:40")]
    [InlineData("obj-nest-i", "contract K<T>\nstruct D\n    Self is not ObjectPayload\n    public init() => ()\nfunc outer() -> i32\n    func f<T>(a: T)\n        T is K<obj/D>\n        ()\n    return 0\npublic func main() => ()\n", "NotObjectPayload_Kd 7:16")]
    [InlineData("amb3-nest-i", "contract C<T>\n    associate Item\n    associate Elem\ncontract D<T>\nstruct P\n    public init() => ()\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is P\n    associate C<i32>.Elem is P\n    public struct Item\n        public init() => ()\nfunc outer() -> i32\n    func f<U>(u: U) -> i32\n        U is D<S.Item>\n        return 0\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 15:16")]
    [InlineData("own-nest-i", "contract C\n    associate Item\ncontract K<X>\nstruct P\n    public init() => ()\nstruct S\n    Self is C\n    associate C.Item is P\n    public struct Item\n        public init() => ()\n    public init() => ()\nfunc outer() -> i32\n    func f<T>(a: T)\n        T is K<S.Item>\n        ()\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:16")]
    // A Constraint demands a local whose Type names a closed projection: the declaration is no clause's Type, so it is normalized.
    // Root functions are complete before any nested one binds, and what a Constraint demands is no part of it: (par) the demanded local reads
    // the parameter of the root function around, (late) its initializer calls a root function declared later, whose Constraint the call proves,
    // (env, inp) the Constraint demands a Closure's environment or the parameter of the function around, whose Type names a projection,
    // (ovl) the demanded local's call does not select the demanding overload, (set) an Origin written in a Callable input is named elsewhere,
    // (def) the demanded local's call binds the header of a function whose premises narrow its semantics parameter,
    // (sup, lim) the function's own `{origin k}` demands its header before its premises are expanded: what the header's projection supplies is kept, and
    // the closure of the premises still reaches its limit.
    [InlineData("inp-group-v", "contract H\n    associate Part\nstruct P\n    Self is H\n    associate H.Part is i32\nstruct Q\n    Self is H\n    associate H.Part is i64\ngroup G\n    func deep(p: ref/i32) -> i32\n        func mid(q: ref/P.(H).Part) -> i32\n            func inner<U>(u: U) -> i32\n                U is (ref{q}/i32)\n                return 0\n            return q@follow\n        return mid(p)\n    public func run() -> i32\n        let one: i32 = 1\n        return deep(one@ref)\nConsole.writeLine(\"\\(G.run())\")\n", "")]
    [InlineData("set-root-v", "contract Source\n    associate Item\nstruct Cursor {origin at}\n    Self is Source\n    associate Item is ref{at}/i32\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\ncontract K<T>\nfunc f<T>(t: ref/T, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    T is Callable<(Cursor{y}) -> i32>\n    return y\npublic func main() => ()\n", "")]
    [InlineData("set-root-i", "contract Source\n    associate Item\nstruct Cursor {origin at}\n    Self is Source\n    associate Item is ref{at}/i32\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\ncontract K<T>\nfunc f<T>(t: ref/T, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    T is Callable<(Cursor{y}) -> i32>\n    return x\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 11:12")]
    [InlineData("sup-nest-v", "contract D\n    associate Y is Owned\ncontract C\n    associate X is D\nstruct E\n    Self is D\n    associate D.Y is i32\n    public init() => ()\nstruct A\n    Self is C\n    associate C.X is E\n    public init() => ()\ncontract K<W>\nstruct View<T> {origin source}\n    let data: ref{source}/T\n    public init(data: ref{source}/T) => self.data = data\nstruct Z<T>\n    public let d: ref{static}/T\nfunc mk<V>(v: Option<V>) -> Option<Z<V>> => .None\nfunc o1() -> i32\n    func g<T, F>(t: Option<T>, q: Option<T.X.Y>, f: Option<F>, x: ref{k}/i32) -> ref{k}/i32\n        T is C\n        F is K<View<i32>{origin k}>\n        let z = mk(q@move)\n        return x\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("lim-root-l", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract K<W>\nfunc needCopy<W>(w: ref/W)\n    W is Copy\n    ()\nstruct View<T> {origin source}\n    let data: ref{source}/T\n    public init(data: ref{source}/T) => self.data = data\nfunc f<T, V, F>(x: ref/V, q: ref/T.(C).X, g: Option<F>, y: ref{k}/i32) -> i32\n    F is K<View<i32>{origin k}>\n    T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>\n    V is T.(C).X\n    needCopy(x)\n    return 0\n()\n", "AnalysisLimit_Kd 19:6")]
    // A Constraint's demand reaches a function declared later in its step (PLAN G2497): the functions whose Constraints enter a body bind
    // after the others, so the call reads a bound Constraint, at the root (o, c-hdc-roota), nested in main (nfn), in a Closure (clo), in a
    // nested call (nst), and through the parameter of a function around (encl-par); a header naming a local leaves its function first
    // (hdr-only); a Constraint whose own demand calls its function keeps its record (self-cyc); a callee of the second half declared later
    // is a located limit at its first unbound Constraint, on which the call rests (chainx-rev; the demander's two InvalidConstraint_Kd
    // are the dependent records a Constraint naming a local whose Type failed still keeps, as beside the call's record on 52a3f43c7).
    // PLAN G2588 (SPEC 10.1): the demanded call binds after the proof gate, so its Refuted candidate is inapplicable at the selection
    // (NoApplicableOverload_Kd where dev's closed gate left a pending UnsatisfiedConstraint_Kd), with the demander's same dependent
    // records (encl-par also its header's InvalidOriginBinding_Kd on `w`); self-cyc's call reads its callee's re-entered Constraint as
    // invalid (dev: the closed gate's Unknown, UnprovenConstraint_Kd), with the callee's and its clause's dependent records.
    // A Closure `inner` in the body that writes k (E1): k has only lower bounds, so nothing proves `q outlives` c's input, as without
    // `inner` (gen1n-i); it was once accepted (the generator gate's finding on G2426, blind label I).
    [InlineData("gen1-i", "group P12c\n    struct D {origin s}\n        public let v: ref{s}/i32\n        public init(v: ref{s}/i32) => self.v = v\n    func carry(q: ref/i32, y: ref/i32) -> ref{y}/i32\n        origin q outlives y\n        let f1 = func [q, y] ()\n            var g: Option<D{origin k}> = .None\n                origin k outlives q\n            let inner = func [] (w: Option<ref{k}/i32>) -> i32 => 0\n            let zz = func [] (w: ref{k}/i32) -> ref{k}/i32 => w\n            let p3: (ref{k}/i32) -> ref{y}/i32 = zz@move\n            return func [p3@move] (w: ref{k}/i32) -> ref{y}/i32 => p3(w)\n        let c = f1()\n        return c(q)\n    public func run() -> i32\n        let one: i32 = 1\n        let local: i32 = 7\n        var r: ref/i32 = one@ref\n        if true\n            r = carry(local@ref, one@ref)\n        return r@follow\npublic func main() => Console.writeLine(\"read \\(P12c.run())\")\n", "UnprovenOriginRelation_Kd 15:18")]
    public void ALocalABodysFunctionDemandsOwesThePublishedFormations(string id, string source, string records)
        => Assert.Equal((id, records), (id, LocatedCodes(source)));

    // SPEC 15.3.4, 15.4.4 (PLAN G2869): a local's written Type that states every Origin answers a name of the local without its initializer, so a
    // signature may name a local whose initializer calls it: in an input, in a Constraint, and in turn with another; the call still owes the
    // clauses. An omitted Origin is the initializer's to give, which closes the cycle again, and is read from it where there is none. A failed
    // initializer keeps its one record. Fail-before on 155c7149c: the first four, each the cycle's record at the call.
    [Theory]
    [InlineData(Proven + "    let w: ref{b}/i32 = g(a, b, .None)\n" + NamesW + "    return w\n", "")]
    [InlineData("    let w: ref{b}/i32 = g(a, b, .None)\n" + NamesW + "    return w\n", "UnprovenOriginRelation_Kd g(a, b, .None)")]
    [InlineData("    let w: ref{b}/i32 = c(b, b)\n    func c<U>(x: ref/i32, u: U) -> ref{x}/i32\n        U is (ref{w}/i32)\n        return x\n    return w\n", "")]
    [InlineData("    let v: ref{b}/i32 = e(b, .None)\n    let w: ref{b}/i32 = d(b, .None)\n    func d(y: ref/i32, m: Option<ref{v}/i32>) -> ref{y}/i32 => y\n    func e(y: ref/i32, m: Option<ref{w}/i32>) -> ref{y}/i32 => y\n    return w\n", "")]
    [InlineData(Proven + "    let w: ref/i32 = g(a, b, .None)\n" + NamesW + "    return w\n", "PrerequisiteUnavailable_Kd g(a, b, .None)")]
    [InlineData("    let w: ref/ref{b}/i32 = b@ref\n    func inner(u: Option<ref{w}/i32>) -> i32 => 0\n    return w@follow\n", "")]
    [InlineData("    let w: ref{b}/i32 = a\n    func inner(u: Option<ref{w}/i32>) -> i32 => 0\n    return b\n", "UnprovenOriginRelation_Kd a")]
    [InlineData("    let w: ref{b}/i32 = missing\n    func inner(u: Option<ref{w}/i32>) -> i32 => 0\n    return b\n", "UnresolvedBinding_Kd missing")]
    [InlineData("    let w: ref{b}/Missing = b\n    func inner(u: Option<ref{w}/i32>) -> i32 => 0\n    return b\n", "UnresolvedBinding_Kd Missing; InvalidOriginBinding_Kd w")]
    public void AWrittenLocalAnswersANameOfItWithoutItsInitializer(string body, string records)
        => Assert.Equal(records, MirBorrowsTest.Records($"{Around}{body}public func main() => ()\n"));

    // Whether a local's annotation states every Origin is read in each pass: a row that an earlier one made for an Origin the annotation omitted then
    // decides nothing after an edit, back and forth. Fail-before on the first form of PLAN G2869: the edited source stayed refused.
    [Fact]
    public void AWrittenLocalIsReadAsItStandsInThePass()
    {
        const string Omitted = Around + Proven + "    let w: ref/i32 = g(a, b, .None)\n" + NamesW + "    return w\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Omitted);
        var local = Local(c);
        var original = local.TypeKoto!;
        var donor = Local(MinimalEmissionTest.Analyze(Omitted.Replace("w: ref/i32 =", "w: ref{b}/i32 =", StringComparison.Ordinal))).TypeKoto!;
        var written = ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
        Assert.False(c.Bind().IsComplete);
        Assert.True(KotoHelper.Replace(local, original, written));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Bind().IsComplete);
        Assert.True(KotoHelper.Replace(local, written, original));
        Assert.False(c.Bind().IsComplete);

        static VariableKoto Local(Compilation c) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "w");
    }

    // SPEC 15.3.3, 15.6.1 (PLAN G2869): `g`'s first clause names the local whose initializer calls `g`. A written local's Type answers it, so the
    // call owes the clause after it too; the header is still open where the local's Origin is the initializer's to give, and the call is the
    // located limit, valid or not (the last pair is valid both ways: the call gives the local nothing). Fail-before on 155c7149c: the call owed the
    // first clause alone, and each was accepted.
    [Theory]
    [InlineData("    let w: ref{b}/i32 = g(a, b, .None)\n", "UnprovenOriginRelation_Kd g(a, b, .None)", "")]
    [InlineData("    let w: ref/i32 = g(a, b, .None)\n", "Unsupported_Kd g(a, b, .None)", "Unsupported_Kd g(a, b, .None)")]
    [InlineData("    let w = g(a, b, .None)\n", "Unsupported_Kd g(a, b, .None)", "Unsupported_Kd g(a, b, .None)")]
    [InlineData("    let f = g\n    let w = f(a, b, .None)\n", "Unsupported_Kd f(a, b, .None)", "Unsupported_Kd f(a, b, .None)")]
    [InlineData("    func ap(x: ref/i32, y: ref/i32, f: (ref{x}/i32, ref{y}/i32, Option<ref{y}/i32>) -> ref{y}/i32) -> ref{y}/i32 => f(x, y, .None)\n    let w = ap(a, b, g)\n", "Unsupported_Kd g", "Unsupported_Kd g")]
    [InlineData("    func ap(n: i32, y: ref/i32) -> ref{y}/i32 => y\n    let w = ap(g(a, b, .None)@follow, b)\n", "Unsupported_Kd g(a, b, .None)", "Unsupported_Kd g(a, b, .None)")]
    [InlineData("    let f: (ref{a}/i32, ref{b}/i32, Option<ref{b}/i32>) -> ref{b}/i32 = g\n    let w = f(a, b, .None)\n", "Unsupported_Kd g", "Unsupported_Kd g")]
    public void AUseOwesTheClauseAfterTheOneThatNamesItsLocal(string local, string without, string with)
    {
        var body = local + "    func g(x: ref{origin q}/i32, y: ref{origin r}/i32, z: Option<ref{origin s}/i32>) -> ref{r}/i32\n        origin w outlives s\n        origin q outlives r\n        return x\n    return w\npublic func main() => ()\n";
        Assert.Equal(without, MirBorrowsTest.Records(Around + body));
        Assert.Equal(with, MirBorrowsTest.Records(Around + Proven + body));
    }

    // PLAN G2588, G2628 (SPEC 8.3.3 Finality, 10.1, 7.4.4): a body a document-local declaration demands binds after every step of the
    // Container declarations, so it reads the gates its statement reads (the capabilities, the proofs, the groups' shape contracts): each I
    // is its record without the demander, each V accepted. Dev bound it before them: a waiting re-trial went pending on the closed gate's
    // Unknown, and the statement's second binding resolved the call with that stale failure, published as Error, so the Loan was lost
    // (none-con-root-r-i, cal-own-nest-h-i, and a Closure's, a group's and a Copy Constraint's route); a call missed its group's shape
    // contract (co-hdr-i, arr-hdr-i); a formation, a function reference and an overload comparison decided on the Unknown (typ, fref, ovl;
    // SPEC 10.1: the Refuted candidate is inapplicable, with the demander's dependent records). A demand of a second-half Constraint its step
    // has not bound is G2497's located limit (rv-pass2-rev-v, rv-pass2-dep-v); rw-p2-rev-v stays accepted, and a root function's import
    // attribute keeps its three records (rw-imp-root-i).
    [Theory]
    [InlineData("rw-imp-root-i", "#LibraryImport(\"c\", \"puts\")\nfunc puts(s: string) -> i32\nlet n = puts(\"hi\")\nConsole.writeLine(\"n \\(n)\")\n", "InvalidImportSignature_Kd 1:1 | InvalidLibraryImport_Kd 1:1 | UnavailableReservedImport_Kd 1:1")]
    public void ADemandedBodyReadsTheGatesItsStatementReads(string id, string source, string records)
        => Assert.Equal((id, records), (id, LocatedCodes(source)));

    // PLAN G2588: none-con-root-r-i's valid twin is generated (dev's demanded call, published as Error, stopped its generation with
    // InternalInvariant_Kd).
    [Fact]
    public void ADemandedCallIsGenerated()
    {
        var c = MinimalEmissionTest.Analyze("func first<Z>(p: ref/i32, q: ref/Z) -> ref{p}/i32 => p\ncontract KP\nstruct Lo\n    Self is KP\n    public init() => ()\nstruct No\n    public init() => ()\nfunc g<T>(c: ref{origin w}/Array<i32>, o: ref/T, m: Option<i32>) -> ref{w}/i32\n    T is KP\n    return c@follow[0]@ref\nlet one: i32 = 1\nvar a: Array<i32> = [7, 8, 9]\nlet lo = Lo.init()\nlet r = g(a@ref, lo@ref, .None)\nfunc d(u: ref{r}/i32) -> i32 => 0\nConsole.writeLine(\"got \\(r@follow)\")\na = [5, 6, 4]\nvar b: Array<i32> = [1001, 1002, 1003]\n");
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.3.3, 11.6 (PLAN G2588, G381, G552): a stored Property's initializer binds with the bodies, after the proof gate, so a Constraint
    // of its call is judged there: `Lo is KP` holds, `No is KP` does not, and `(i32, i32)` is Copy. A length admits no call (SPEC 4.2), so u-len-cpy-i
    // has the length's record alone (PLAN G2975 (b2)), and u-len-cpy2-i its call's own beside it.
    [Theory]
    [InlineData("rw-fld-lit-v", "contract KP\nstruct Lo\n    Self is KP\n    public init() => ()\ngroup G\n    public func g<T>(o: T, m: i32) -> i32\n        T is KP\n        return m\nstruct S\n    public var x: i32 = G.g(Lo.init(), 1)\n    public init() => ()\nlet s = S.init()\nConsole.writeLine(\"x \\(s.x)\")\n", "")]
    [InlineData("rw-fld-none-v", "contract KP\nstruct Lo\n    Self is KP\n    public init() => ()\ngroup G\n    public func g<T>(o: T, m: Option<i32>) -> i32\n        T is KP\n        return 1\nstruct S\n    public var x: i32 = G.g(Lo.init(), .None)\n    public init() => ()\nlet s = S.init()\nConsole.writeLine(\"x \\(s.x)\")\n", "")]
    [InlineData("rw-fld-none-i", "contract KP\nstruct Lo\n    Self is KP\n    public init() => ()\nstruct No\n    public init() => ()\ngroup G\n    public func g<T>(o: T, m: Option<i32>) -> i32\n        T is KP\n        return 1\nstruct S\n    public var x: i32 = G.g(No.init(), .None)\n    public init() => ()\nlet s = S.init()\nConsole.writeLine(\"x \\(s.x)\")\n", "NoApplicableOverload_Kd 12:25")]
    [InlineData("u-fld-cpy-v", "group G\n    public func take<T>(v: T, m: Option<i32>) -> i32\n        T is Copy\n        return 5\nstruct S\n    public var x: i32 = G.take((1, 2), .None)\n    public init() => ()\nlet s = S.init()\nConsole.writeLine(\"x \\(s.x)\")\n", "")]
    [InlineData("u-len-cpy-i", "group Q\n    public func take<T>(v: T, m: Option<i32>) -> i32\n        T is Copy\n        return 5\ngroup G\n    public let n: i32 = Q.take((1, 2), .None)\nstruct S\n    public var a: [G.n of i32]\npublic func main() => ()\n", "InvalidTypeFormation_Kd 8:20")]
    [InlineData("u-len-cpy2-i", "struct Lo\n    public init() => ()\ngroup Q\n    public func take<T>(v: T, m: Option<i32>) -> i32\n        T is Copy\n        return 5\ngroup G\n    public let n: i32 = Q.take(Lo.init(), .None)\nstruct S\n    public var a: [G.n of i32]\npublic func main() => ()\n", "InvalidTypeFormation_Kd 10:20 | NoApplicableOverload_Kd 8:25")]
    public void AFieldsInitializerIsJudgedAfterTheProofGate(string id, string source, string records)
        => Assert.Equal((id, records), (id, LocatedCodes(source)));

    // SPEC 4.2, 8.3.3 (PLAN G2975 (b2)): a header's length asks its constant's form before it binds it: every form of a Constant-readable initializer is
    // accepted (len-forms-v: each operator, both signs, grouping, a bare name, a nested group, a root path, an alias; len-parent-v: a group under a generic
    // parent), and any other binds with the bodies, so the length's record stands beside the initializer's own alone: an index of the static whose header
    // runs is no cycle (len-index-i), a missing name of a module no crash (len-module-i), and a value's member asks no Type of its name (len-value-i: the
    // failed Type path is no error, SPEC 9.6; len-field-i). A qualifier that goes through an associated Type (SPEC 8.5.2) names its group only once it is
    // bound, so such a constant is bound too (len-proj-*), whoever asks first (len-proj-body-v), and a computed Property or a cycle behind it fails the length.
    [Theory]
    [InlineData("len-forms-v", "alias R => G\ngroup Outer\n    public group Inner\n        public let m: i32 = 2\ngroup G\n    public let p: i32 = 3\n    public let n: i32 = +(-(-p)) * 2 / 2 % 5 - 0 + Outer.Inner.m + ::Outer.Inner.m + R.p\n    public struct S\n        public var a: [n of i32] = [10 of 0]\n        public init() => ()\npublic func main() => ()\n", "")]
    [InlineData("len-parent-v", "struct S<T>\n    T is Copy\n    public group D\n        public let m: i32 = 2\ngroup H\n    public let n: i32 = S<ref{static}/i32>.D.m + 1\nstruct U\n    public var a: [H.n of i32] = [1, 2, 3]\n    public init() => ()\npublic func main() => ()\n", "")]
    [InlineData("len-index-i", "group G\n    public let a: [G.n of i32] = [1]\n    public let n: i32 = G.a[0]\npublic func main() => ()\n", "InvalidTypeFormation_Kd 2:20")]
    [InlineData("len-module-i", "group G\n    public let n: i32 = Kimi.nope\n    public let a: [G.n of i32] = [1]\npublic func main() => ()\n", "InvalidTypeFormation_Kd 3:20 | UnresolvedBinding_Kd 2:25")]
    [InlineData("len-value-i", "alias A\nalias B\ngroup A\n    public struct w\n        public init() => ()\ngroup B\n    public struct w\n        public init() => ()\nstruct W\n    public let k: i32\n    public init() => self.k = 2\ngroup G\n    public let w: W = W.init()\n    public let n: i32 = w.k\n    public let a: [G.n of i32] = [1, 2]\npublic func main() => ()\n", "InvalidTypeFormation_Kd 15:20")]
    [InlineData("len-field-i", "struct W\n    public let k: i32\n    public init() => self.k = 2\ngroup G\n    public let w: W = W.init()\n    public let n: i32 = G.w.k\n    public let a: [G.n of i32] = [1, 2]\npublic func main() => ()\n", "InvalidTypeFormation_Kd 7:20")]
    [InlineData("len-proj-v", "contract Has\n    associate Item\nstruct X\n    Self is Has\n    associate Item is Lo2\nstruct Lo2\n    public init() => ()\n    public group D\n        public let m: i32 = 2\ngroup G\n    public let n: i32 = X.Item.D.m + 1\nstruct U\n    public var a: [G.n of i32] = [1, 2, 3]\n    public init() => ()\npublic func main() => ()\n", "")]
    [InlineData("len-proj-contract-v", "contract Has\n    associate Item\nstruct X\n    Self is Has\n    associate Item is Lo2\nstruct Lo2\n    public init() => ()\n    public group D\n        public let m: i32 = 2\n        public computed c: i32\n            get() -> i32 => 2\n        public group I\n            public let q: i32 = 2\ngroup G\n    public let n: i32 = X.(Has).Item.D.m\nstruct U\n    public var a: [G.n of i32] = [1, 2]\n    public init() => ()\npublic func main() => ()\n", "")]
    [InlineData("len-proj-nested-v", "contract Has\n    associate Item\nstruct X\n    Self is Has\n    associate Item is Lo2\nstruct Lo2\n    public init() => ()\n    public group D\n        public let m: i32 = 2\n        public computed c: i32\n            get() -> i32 => 2\n        public group I\n            public let q: i32 = 2\ngroup G\n    public let n: i32 = 1 + X.Item.D.I.q\nstruct U\n    public var a: [G.n of i32] = [1, 2, 3]\n    public init() => ()\npublic func main() => ()\n", "")]
    [InlineData("len-proj-cond-v", "contract Has\n    associate Item\nstruct Lo2\n    public init() => ()\n    public group D\n        public let m: i32 = 2\nstruct W<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n    Self is Has when T is Copy\n        associate Item is Lo2\ngroup G\n    public let n: i32 = W<i32>.Item.D.m + 1\nstruct U\n    public var a: [G.n of i32] = [1, 2, 3]\n    public init() => ()\npublic func main() => ()\n", "")]
    [InlineData("len-proj-body-v", "contract Has\n    associate Item\nstruct X\n    Self is Has\n    associate Item is Lo2\nstruct Lo2\n    public init() => ()\n    public group D\n        public let m: i32 = 2\n        public computed c: i32\n            get() -> i32 => 2\n        public group I\n            public let q: i32 = 2\nstruct U\n    public init() => ()\n    public func f(self: ref/Self) -> i32\n        let x: [G.n of i32] = [1, 2]\n        return x[0]\ngroup G\n    public let n: i32 = X.Item.D.m\npublic func main() => ()\n", "")]
    [InlineData("len-proj-computed-i", "contract Has\n    associate Item\nstruct X\n    Self is Has\n    associate Item is Lo2\nstruct Lo2\n    public init() => ()\n    public group D\n        public let m: i32 = 2\n        public computed c: i32\n            get() -> i32 => 2\n        public group I\n            public let q: i32 = 2\ngroup G\n    public let n: i32 = X.Item.D.c + 1\nstruct U\n    public var a: [G.n of i32] = [1, 2, 3]\n    public init() => ()\npublic func main() => ()\n", "InvalidTypeFormation_Kd 17:20")]
    [InlineData("len-proj-cycle-i", "contract Has\n    associate Item\nstruct X\n    Self is Has\n    associate Item is Lo2\nstruct Lo2\n    public init() => ()\n    public group D\n        public let m: i32 = G.n\ngroup G\n    public let n: i32 = X.Item.D.m + 1\nstruct U\n    public var a: [G.n of i32] = [1, 2, 3]\n    public init() => ()\npublic func main() => ()\n", "InvalidTypeFormation_Kd 13:20")]
    public void ALengthAsksItsConstantsFormBeforeItBindsIt(string id, string source, string records)
        => Assert.Equal((id, records), (id, LocatedCodes(source)));

    // A program's records as "code line:column", in ordinal order.
    private static string LocatedCodes(string source)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2))).Order(StringComparer.Ordinal));
}
