// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class NormalizedConstraintProofBindingTest
{
    private const string Head = "public contract Origin\n    associate Item\npublic struct Source\n    Self is Origin\n    associate Origin.Item is i32\n";

    private const string Takes = "group G\n    func take<T>()\n        T is Copy\n        ()\n";

    private const string CopyTrees = "contract Tree[9]\n    associate Child is Tree\ncontract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\n";

    private const string Trees = CopyTrees +
        "contract K\n    associate X\n    Self.(K).X is i32\n";

    // R7-C2e2-1's valid twins: `Moved`, a projection's body use, whose fill writes its scope's premises between requests (the view's
    // entry is rebuilt at the new serial); `Derived`, a view whose identity table a derived identity fact keeps Provisional (`T is K`
    // supplies `T.(K).X is i32`): its class keys are not final, so the entry stays the request's.
    private const string Moved = "func twice<T>(value: T.(Tree).Child) -> (T.(Tree).Child, T.(Tree).Child)\n    T is CopyTree\n" +
        "    let x: T.(Tree).Child = value\n    let y = (x, x)\n    return (x, x)\n";

    private const string Validated = "contract K<X>\n    associate E\nfunc f<T, U, V>(t: T, u: U, v: V)\n    T is K<U>\n    T is K<V>\n    T is K<i32>\n" +
        "    T.(K<U>).E is i32\n    T.(K<V>).E is i32\n    T.(K<i32>).E is i32\n    ()\n" +
        "contract P<E>\n    func read(self: ref/Self, value: ref/E) -> i32\ncontract Left: P<i32>\ncontract Right<U>: P<U>\n" +
        "struct S<U, T>\n    Self is Left when T is i32\n    Self is Right<U> when T is string\n" +
        "    public func read(self: ref/Self, value: ref/i32) -> i32 => 1\n    public func read(self: ref/Self, value: ref/U) -> i32 => 2\n";

    private const string Derived = "func both<T, U>(a: U.(Tree).Child, b: U.(Tree).Child.(Tree).Child) -> (U.(Tree).Child, U.(Tree).Child, " +
        "U.(Tree).Child.(Tree).Child, U.(Tree).Child.(Tree).Child)\n    T is U\n    T is CopyTree\n    T is K\n    return (a, a, b, b)\n";

    // SPEC 8.3.1, 8.3.2 (PLAN G3285): a premise states its reading in the view, `S<U>.(Q).Z is Copy` that `Option<U>` is, for every question of
    // it and whatever else the view holds: each row alone, beside a premise that has nothing to do with it (`V is Mk`) and beside an identity
    // (`V is i32`), each in both orders of the declarations.
    // The declaration's own formation (own), a Contract's clause in a header and in a body (con, body), a pair application (pair), a question
    // inside another (in); a premise that its Type refutes (contra, flag), or that another premise does (both, sum: SPEC 13.3.4). self: what
    // a premise states of the whole struct is no evidence for its Field's Copy (SPEC 3.5.2). argument, whole: a premise as it is written, so that
    // only what stands beside it differs, asked where no Supply is: of the Type argument of a question (SPEC 15.2.3) and of the declaration's own
    // checked `Self is Owned`, which holds for every binding that its Constraints admit (SPEC 8.7.1). inside: the identity stands in the premise's
    // projected Type, so the view reads the premise at another Type of one class than the question names (SPEC 8.2.3); each Type of it asks. The
    // -none twins state it of `(X, i64)`, of another capability and of another parameter. nested: the projected Type holds a projection of the
    // identity's parameter, by which the class's constructor member still names its part, and the -none twins hold another parameter.
    // rests: beside a refused premise an unproven question has its own record (SPEC 23.1.2), but where that premise would have given it (-would).
    public static TheoryData<string, string, string, string> PremisesAreReadInTheirView()
    {
        const string Common = "contract Mk\ncontract Flag\ncontract Q\n    associate Z\nstruct W<U>\n    public var u: U\n    public init(u: U) => self.u = u@move\n" +
            "struct Need<T>\n    T is Copy\n    public var n: i32\nstruct NeedOwned<T>\n    T is Owned\n    public var n: i32\n" +
            "contract Owns<A>\n    A is Owned\ncontract Copies<A>\n    A is Copy\n";
        const string Asks = "contract Origin\nstruct Src\n    public var n: i32\nfunc asks<A>(x: ref/A) -> ()\n    A is ";
        const string Clause = "contract K\n    associate Y\n    S<Self.(K).Y>.(Q).Z is Copy\n";
        const string Own = "    public func m(self: ref/Self) -> i32 => 0\n";
        const string Field = "    public var n: i32\n";
        const string Error = "InvalidConstraint_Kd: struct D<";
        const string Unproven = "UnprovenConstraint_Kd: ";
        var rows = new TheoryData<string, string, string, string>();
        foreach (var (other, parameter, premise) in new[] { (string.Empty, string.Empty, string.Empty), ("-beside", ", V", "    V is Mk\n"), ("-identity", ", V", "    V is i32\n") })
        {
            Struct("own-copy", "Option<U>", "U", "S<U>.(Q).Z is Copy", Own);
            Struct("own-owned", "W<U>", "U", "S<U>.(Q).Z is Owned", Own);
            Struct("in", "Option<U>", "U", "S<U>.(Q).Z is Copy", "    public var n: Need<(Option<U>, i32)>\n");
            Struct("in-none", "Option<U>", "U", "S<U>.(Q).Z is Owned", "    public var n: Need<(Option<U>, i32)>\n", Unproven + "public var n: Need<(Option<U>, i32)>");
            Struct("pair", "U", "s/P, U, T", "s is owner|T is Owns<s/W<U>>", "    public var n: NeedOwned<s/W<U>>\n");
            Struct("pair-none", "U", "s/P, U, T", "s is owner|T is Owns<s/U>", "    public var n: NeedOwned<s/W<P>>\n", Unproven + "public var n: NeedOwned<s/W<P>>");
            Struct("contra-array", "Array<U>", "U", "S<U>.(Q).Z is Copy", Field, Error);
            Struct("contra-struct", "W<U>", "U", "S<U>.(Q).Z is Copy", Field, Error);
            Struct("flag", "W<U>", "U", "S<U>.(Q).Z is Flag", Field, Error);
            Struct("both", "Option<U>", "U", "S<U>.(Q).Z is not Copy|S<U>.(Q).Z is Copy", Field, Error);
            Struct("sum", "U", "U, T", "S<U>.(Q).Z is Addable<T>|S<T>.(Q).Z is LeftAddable<U>", Field, "ArithmeticDirection_Kd: struct D<");
            Struct("self", "U", "T, U", $"S<U>.(Q).Z is Owned|T is Copies<D<T, U{parameter}>>", "    Self is Copy\n    public var t: T\n", Unproven + "Self is Copy | ...");
            Struct("self-copy", "U", "T, U", $"S<U>.(Q).Z is Owned|T is Copies<D<T, U{parameter}>>|T is Copy", "    Self is Copy\n    public var t: T\n");
            Struct("argument", "U", "U, T", "T is Owns<W<U>>", "    public var n: NeedOwned<W<W<U>>>\n");
            Struct("argument-projection", "U", "P, U, T", "S<P>.(Q).Z is Mk|T is Owns<W<U>>", "    public var n: NeedOwned<W<W<U>>>\n");
            Struct("argument-none", "U", "P, U, T", "T is Owns<W<P>>", "    public var n: NeedOwned<W<W<U>>>\n", Unproven + "public var n: NeedOwned<W<W<U>>>");
            Struct("whole", "U", "T", $"T is Owns<D<T{parameter}>>", "    Self is Owned\n    public var t: T\n");
            Struct("whole-none", "U", "T, U", "T is Owns<U>", "    Self is Owned\n    public var t: T\n", Unproven + "Self is Owned");
            Struct("whole-copy", "U", "T", $"T is Copies<D<T{parameter}>>", "    Self is Copy\n    public var t: T\n", Unproven + "Self is Copy | ...");
            foreach (var (row, premises, own) in new[] { ("copy", "T is Copies<D<T, U@>>", true), ("flag", "S<D<T, U@>>.(Q).Z is Flag", true), ("would", "S<D<T, U@>>.(Q).Z is Holds", false) })
            {
                var (refused, records) = ($"    {premises.Replace("@", parameter, StringComparison.Ordinal)}\n", $"{Error}T, U{parameter}>{(own ? $" | {Unproven}Self is Owned" : string.Empty)}");
                Add($"rests-{row}", "U", $"contract Holds: Owned\nstruct D<T, U{parameter}>\n{refused}{premise}    Self is Owned\n    public var u: U\n", records);
                Add($"rests-{row}-last", "U", $"contract Holds: Owned\nstruct D<T, U{parameter}>\n{premise}    Self is Owned\n{refused}    public var u: U\n", records);
            }

            foreach (var (row, asked, bad, use, own) in new[]
            {
                ("call", "Copy", "Bad\n    Src is Origin\n", "asks(x)", true),
                ("call-would", "Copy", "Bad: Copy\n    Src is Origin\n", "asks(x)", false),
                ("leaf", "not ObjectPayload", "Bad\n    Src is Origin\n", "asks(x)", true),
                ("leaf-would", "not ObjectPayload", "Bad\n    Src is Origin\n    Self is not ObjectPayload\n", "asks(x)", false),
                ("sum", "Copy", "Bad\n    Src is Origin\n", "let r = x@follow + 1", true),
                ("sum-would", "Copy", "Bad: Addable<i32>\n    Src is Origin\n", "let r = x@follow + 1", false),
                ("turned", "Copy", "Bad: Addable<i32>\n    Src is Origin\n", "let r = 1 + x@follow", true),
                ("turned-would", "Copy", "Bad: LeftAddable<i32>\n    Src is Origin\n", "let r = 1 + x@follow", false),
            })
            {
                Add($"rests-{row}", "U", $"{Asks}{asked}\n    ()\ncontract {bad}func f<T{parameter}>(x: ref/T) -> ()\n    T is Bad\n{premise}    {use}\n    ()\n", $"UnsatisfiedConstraint_Kd: Src is Origin{(own ? $" | {Unproven}{use}" : string.Empty)}");
            }

            Add("con", "Option<U>", $"{Clause}func g<T{parameter}>(x: ref/Need<Option<T.(K).Y>>) -> ()\n    T is K\n{premise}    ()\n");
            Add("body", "Option<U>", $"{Clause}func two<T{parameter}>(t: ref/T, v: Option<T.(K).Y>) -> (Option<T.(K).Y>, Option<T.(K).Y>)\n    T is K\n{premise}    return (v, v)\n");

            void Struct(string row, string type, string parameters, string premises, string rest, string records = "")
            {
                var clauses = premises.Replace("|", "\n    ", StringComparison.Ordinal);
                Add(row, type, $"struct D<{parameters}{parameter}>\n    {clauses}\n{premise}{rest}", records.EndsWith('<') ? $"{records}{parameters}{parameter}>" : records);
            }

            void Add(string row, string type, string use, string records = "")
                => rows.Add(row + other, $"{Common}struct S<U>\n    Self is Q\n    associate Q.Z is {type}\n", use, records);
        }

        const string Pair = "struct Pair<A, B>\n    Self is Mk when A is Mk\n    Self is Flag when A is Mk\n    public var n: i32\n";
        const string Inside = Common + "struct S<U>\n    Self is Q\n    associate Q.Z is U\n" + Pair;
        foreach (var contract in new[] { "Owned", "Copy", "Transferable", "Flag" })
        {
            var declarations = $"{Inside}contract Has<A>\n    A is {contract}\nstruct Asks<T>\n    T is {contract}\n    public var n: i32\n";
            foreach (var other in new[] { "i32", contract == "Copy" ? "Option<i32>" : "W<i32>", "J" })
            {
                foreach (var (form, premise) in new[] { ("argument", "T is Has<S<{0}>.(Q).Z>"), ("subject", $"S<{{0}}>.(Q).Z is {contract}") })
                {
                    Inner("inside", "V", string.Empty);
                    Inner("inside-none", "i64", $"{Unproven}public var v: Asks<{Of("V")}> | {Unproven}public var c: Asks<{Of(other)}>");

                    void Inner(string row, string at, string records)
                    {
                        var (stated, identity) = ($"    {string.Format(premise, Of(at))}\n", $"    V is {other}\n");
                        foreach (var (order, clauses) in new[] { ("after", stated + identity), ("before", identity + stated) })
                        {
                            rows.Add($"{row}-{form}-{contract}-{other}-{order}", declarations, $"struct D<T, X, V, J>\n{clauses}    public var v: Asks<{Of("V")}>\n    public var c: Asks<{Of(other)}>\n", records);
                        }
                    }
                }
            }

            var nested = $"{Common}{Pair}struct S<U>\n    Self is Q\n    associate Q.Z is {Around("U")}\nstruct Asks<T>\n    T is {contract}\n    public var n: i32\n";
            foreach (var (row, at, identity) in new[] { ("later", "J", "J is V"), ("later-other", "J", "V is J"), ("least", "V", "J is V"), ("least-other", "V", "V is J"), ("none", "X", "J is V") })
            {
                var records = row == "none" ? $"{Unproven}public var v: Asks<{Around(Around("V"))}> | {Unproven}public var j: Asks<{Around(Around("J"))}>" : string.Empty;
                var (stated, same) = ($"    S<S<{at}>.(Q).Z>.(Q).Z is {contract}\n", $"    {identity}\n");
                foreach (var (order, clauses) in new[] { ("after", stated + same), ("before", same + stated) })
                {
                    rows.Add($"nested-{row}-{contract}-{order}", nested, $"struct D<X, V, J>\n{clauses}    public var v: Asks<{Around(Around("V"))}>\n    public var j: Asks<{Around(Around("J"))}>\n{Own}", records);
                }
            }

            string Around(string part) => contract == "Flag" ? $"Pair<{part}, i32>" : $"Option<{part}>";
            string Of(string second) => contract == "Flag" ? $"Pair<X, {second}>" : $"(X, {second})";
        }

        const string Function = "func takes<U>() -> ()\n    U is Copy\n    ()\nfunc f<T, X, Y, V>(t: ref/T, n: ref/Need<(X, V)>) -> ()\n    T is Copies<S<(X, V)>.(Q).Z>\n    V is Option<i32>\n";
        rows.Add("inside-function", Inside, Function + "    takes<(X, Option<i32>)>()\n", string.Empty);
        rows.Add("inside-function-none", Inside, Function + "    takes<(Y, V)>()\n", Unproven + "takes<(Y, V)>()");
        const string Twice = Common + "struct S<U>\n    Self is Q\n    associate Q.Z is Option<U>\n";
        foreach (var (row, at, record) in new[] { ("nested-use", "V", string.Empty), ("nested-use-none", "X", "TransferRequired_Kd: return a@follow") })
        {
            rows.Add(row, Twice, $"struct D<X, V, J>\n    S<S<{at}>.(Q).Z>.(Q).Z is Copy\n    V is J\n    public func m(self: ref/Self, a: ref/Option<Option<J>>) -> Option<Option<J>>\n        return a@follow\n", record);
        }

        rows.Add("inside-other-none", Inside, "struct D<T, X, V>\n    T is Owns<S<(X, V)>.(Q).Z>\n    V is i32\n    public var v: Need<(X, V)>\n", Unproven + "public var v: Need<(X, V)>");
        return rows;
    }

    // DECISIONS R7-C2e2-1: Closure(view) forms a view's index once per view value, not once per request. n Copy requests in one view of
    // n written premises read one entry, so each added premise adds a fact to each of a few views' entries; a per-request index walks the
    // n facts once per request (4,800 more facts from 8 to 16 premises). No projection: a fill moves the view at each use.
    [Fact]
    public void AViewsIndexIsFormedOncePerViewNotPerRequest()
    {
        var (small, large) = (Work(8), Work(16));
        Assert.True(large - small <= 16 * 8, $"{small} at 8, {large} at 16");

        static int Work(int n)
        {
            var range = Enumerable.Range(0, n);
            var parameters = string.Join(", ", range.Select(static i => $"T{i}"));
            var values = string.Join(", ", range.Select(static i => $"v{i}: T{i}"));
            var results = string.Join(", ", range.Select(static i => $"T{i}, T{i}"));
            var premises = string.Concat(range.Select(static i => $"    T{i} is CopyTree\n"));
            var copies = string.Join(", ", range.Select(static i => $"v{i}, v{i}"));
            var c = MinimalEmissionTest.Analyze(ContractChain.Expand(Trees) + $"func f<{parameters}>({values}) -> ({results})\n{premises}    return ({copies})\n" +
                "public func main() -> ()\n    return\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.ClosureIndexWork;
        }
    }

    // DECISIONS R7-C2e2-1: an entry is its view's at the serial it was formed at (Moved), and Kept only when its class keys are final
    // (Derived: a Provisional identity table; the readings' admission is x1's count row below). Each with its invalid twin: `T is Tree`
    // supplies no Copy.
    [Theory]
    [InlineData(Moved, "clean")]
    [InlineData(Derived, "clean")]
    [InlineData(Moved, "invalid")]
    [InlineData(Derived, "invalid")]
    public void AViewsIndexIsTheViewsAtItsSerialAndCompletion(string function, string records)
    {
        var twin = records == "clean" ? function : function.Replace("T is CopyTree", "T is Tree", StringComparison.Ordinal);
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(ContractChain.Expand(Trees + twin + "public func main() => ()\n")) == "clean" ? "clean" : "invalid");
    }

    // DECISIONS R7-C2e2-1: the pairs the entries index for Moved (the fill moves its view: the entry is formed again at the new serial)
    // and Derived (an identity view with the derived identity fact of `T is K`: K's state is Proven, so the fact's availability is
    // Complete (W6, R7-C2e2 e2-3a), the table Final and the entry Kept; 1,416 while W6 kept every derived fact Provisional and each
    // request formed the entry again), less the library's: exact, over the publications that form the entries again. Every row counts.
    // PLAN G949 S1-1c (the environments are judged again only after a failure) leaves this count: the entry is
    // formed once and Kept (dev's count, W6 Provisional: 1,416 before S1-1c, 912 after it).
    // R7-C3 (C7, design §13.1): one outermost request per proof and the readings under the class key: 220 -> 172 (1,416 -> 736 before
    // e2-3a's W6 kept the entry).
    // R7-C2c2 c2-5b2 (F's CC-27 (1), CC-15 Q5 (a)): Supply's rows reader (ExactAssumption) makes one FirstRows request for every atom
    // proposition, and each request outside a Kept region forms its view's entry again: 172 -> 286, the reader's own requests.
    // R7-C2c2 c2-5c (F's CC-35): IndexNormalized files the reading of a Contract fact over a projection in a view with no identity
    // premise too (the per-fact domain), and such an entry outside a Kept region indexes those readings at each formation (plan
    // section 2's cost): 286 -> 306.
    // R7-C2e2 e2-7 (G1406-49 (4), G1406-50): the requests' pairs stay dev's (325 - 19 = 306), and the view's identity closure forms
    // one T(G) entry per view per serial (GroundsEntry: the view's facts as written and under T(G)'s keys, then its readings), 5 more
    // formations than the library's, 48 pairs and 4 readings: 306 -> 358.
    // R7-C2 c3 K4' (k32fix; F's C2C3-42 item 1): FileClosure files a root's closure under each abstract link on its Dec members'
    // chains in T(G), and a later request at such a link reads the filed closure (identityRoots) instead of closing it again, so the
    // entries that closure's rounds formed are not formed. Only a view with a projection identity premise falls (Derived's
    // `T.(K).X is i32`, supplied by `T is K`): 358 -> 350 (inferred from which rows move, not traced pair by pair).
    // PLAN G2588 (R7-M525): a root function binds its header and Constraints after every step of the Container declarations, after the
    // capability phase's publication (PublishSourceStates' ForgetKeptTables), so it forms no entry there for the publication to forget
    // and a later read to form again; its readings form once after it. Traced by publication phase (pairs before the capability
    // publication / between it and ValidateConformances' / after; dev -> head): 298 + 33 + 19 -> 0 + 76 + 19: 350 -> 95. The
    // document-local cut (E27-BOUND (P)) forgets the headers' filings before SettlePremiseFailures, so Check forms no reading keyed by a
    // closure the final publication forgets (after it: 33 without the cut, 19 with it; artifacts/units/g2588/land/phases-*.txt).
    // PLAN G2978 (SPEC 8.3.3): Trees' Contracts are finite chains, so the numbers above are history: 44, measured alike with this text on
    // the compiler before G2978 and after it.
    // PLAN G3285 (SPEC 8.3.2): an entry holds the listed supply of its view, whose deeper Trees its readers derive, and no entry of grounds is
    // formed beside it: 44 -> 27. A use asks nothing, so ValidateAssociatedOverlapAgreement forms the entry of Derived's view, 10 pairs, for its
    // own read, and SettlePremiseFailures the view's: one formation more a view, none a use: 27 -> 37.
    [Fact]
    public void AViewsIndexIsFormedAtEachSerialUntilComplete()
        => Assert.Equal(37, ClosureWork(ContractChain.Expand(Trees + Moved + Derived)) - ClosureWork(ContractChain.Expand(Trees)));

    // R7-C2e2 e2-3a's coverage rows (`coverage-e23.md`): a published read's Completion (W8), W6 the meet of every source read, the
    // walk's Completion admitting its rows, every kept table for one publication. Each program's records, exact (equal under dev's
    // rules). dv1 is valid by SPEC 8.2.3 (`T is K` makes `T.(K).X` an `i32`) and rejected on dev too: an identity in a value position,
    // not this unit's (F's PLAN row). m1e's first source is in Error because its clause is a syntax error (an applied Type is no
    // ConstraintSubject). Not pinned by a row: the walk's admission and W8's Provisional for a Pending state; ContractSolver's Kept
    // rows states them as located invariants with the mutations' evidence (a row kept inside a round, stale from its source's
    // settling until the next publication's start, moves no record while the eager derivation answers the same proposition).
    // R7-C3 (merge of dev 8a1d8cff6; SPEC 8.2.3, 8.3.1, 23.1.2; F's C2 rulings 245, 255, 287-294, 302): dv1 is accepted (the one judge
    // forms `T.(K).X` as i32 under `T is K`). A premise naming an invalid Contract (K, Pending, Marker) is its declaration's premise
    // error, reported once there (dv1n's f, m4's and c12c's caller, c12s/c12e/c12r's Target; Revision 3 of design-c31b), and its uses rest
    // (m4's and c12c's `take<T>()`); the conformance clause keeps dev's record (c12s/c12e/c12r's `Self is C`, ruling 294). m1u: caller's
    // record goes only because its other premise `T is B` (B: Copy) proves what its judgment of `T is A` reads, so the consult's limit
    // decides nothing (the valid facts decide, ruling 276 (2)); with `U is B` (another subject) the record stays, as m4's: a dependent
    // record selected by the valid facts, DECISIONS Q13.
    [Theory]
    [InlineData("dv1", "public contract Origin\npublic struct Source\n    Self is Origin\ncontract K\n    associate X\n    Self.(K).X is i32\n    Source is Origin\nfunc f<T>(v: T.(K).X) -> i32\n    T is K\n    return v\n", "clean")]
    [InlineData("dv1n", "public contract Origin\npublic struct Source\ncontract K\n    associate X\n    Self.(K).X is i32\n    Source is Origin\nfunc f<T>(v: T.(K).X) -> i32\n    T is K\n    return v\n", "1*TypeMismatch_Kd 1*UnsatisfiedConstraint_Kd")] // The projections `Self.(K).X` and `T.(K).X` read K, whose closed `Source is Origin` is Refuted, and rest on that record (SPEC 23.1.2; Q13: 2 dependent records fewer, PLAN G3285)
    [InlineData("dv2", "public contract Origin\npublic struct Source\n    Self is Origin\ncontract K\n    associate X\n    Self.(K).X is i32\n    Source is Origin\nfunc g<T>(v: T.(K).X) -> (T.(K).X, T.(K).X)\n    T is K\n    return (v, v)\nfunc h<T>(v: T.(K).X) -> (T.(K).X, T.(K).X)\n    T is K\n    return (v, v)\n", "clean")]
    [InlineData("dv2n", "public contract Origin\npublic struct Source\n    Self is Origin\ncontract K\n    associate X\n    Source is Origin\nfunc g<T>(v: T.(K).X) -> (T.(K).X, T.(K).X)\n    T is K\n    return (v, v)\nfunc h<T>(v: T.(K).X) -> (T.(K).X, T.(K).X)\n    T is K\n    return (v, v)\n", "4*TransferRequired_Kd")]
    [InlineData("m1v", "public contract Origin\npublic struct Source\n    Self is Origin\npublic contract A: Copy\n    Source is Origin\npublic contract B: Copy\n" + Takes + "    func caller<T>(value: T)\n        T is A\n        T is B\n        take<T>()\n", "clean")]
    [InlineData("m1u", "public contract Origin\npublic struct Source\npublic contract A: Copy\n    Source is Origin\npublic contract B: Copy\n" + Takes + "    func caller<T>(value: T)\n        T is A\n        T is B\n        take<T>()\n", "1*UnsatisfiedConstraint_Kd")]
    [InlineData("m1e", "public struct Box<T>\n    T is Copy\npublic contract A: Copy\n    Box<string> is Copy\npublic contract B: Copy\n" + Takes + "    func caller<T>(value: T)\n        T is A\n        T is B\n        take<T>()\n", "1*ExpectedSyntax_Kd")]
    [InlineData("m2", "public contract M: Copy\n    Self is not Copy\n" + Takes + "    func caller<T>(value: T)\n        T is M\n        take<T>()\n", "1*InvalidConstraint_Kd")]
    [InlineData("m2r", Takes + "    func caller<T>(value: T)\n        T is M\n        take<T>()\npublic contract M: Copy\n    Self is not Copy\n", "1*InvalidConstraint_Kd")]
    [InlineData("m2v", "public contract M: Copy\n" + Takes + "    func caller<T>(value: T)\n        T is M\n        take<T>()\n", "clean")]
    [InlineData("m2n", "public contract M: Copy\n    Self is not Copy\ngroup G\n    func caller<T>(value: T)\n        T is not Copy\n        T is M\n        ()\n", "1*InvalidConstraint_Kd")] // SPEC 23.1.2: M's own step, which failed it, still read it available; caller must not (SourceStates' standingContracts).
    [InlineData("m4", "public contract Origin\npublic struct Source\npublic contract Pending: Copy\n    Source is Origin\n" + Takes + "    func caller<T>(value: T)\n        T is Pending\n        take<T>()\n", "1*UnsatisfiedConstraint_Kd")] // R7-C3 C3-1b (F's C2 rulings 287-290, DECISIONS Q13): `caller`'s premise error is back (SPEC 8.3.1, 8.2.3); dev's second record, at the call, is a dependent and rests ("never again at uses")
    [InlineData("c12s", "public contract C\npublic contract Marker: Copy\n    string is Copy\npublic struct Target<T>\n    T is Marker\n    Self is C\n", "1*UnsatisfiedConstraint_Kd")] // R7-C3 C3-1b (F's C2 ruling 294): dev's records back: Target's premise error and `Self is C`'s kept dependent (DECISIONS Q13, as src.conf)
    [InlineData("c12r", "public contract C\npublic struct Target<T>\n    T is Marker\n    Self is C\npublic contract Marker: Copy\n    string is Copy\n", "1*UnsatisfiedConstraint_Kd")] // R7-C3 C3-1b (F's C2 ruling 294): dev's records back: Target's premise error and `Self is C`'s kept dependent (DECISIONS Q13, as src.conf)
    [InlineData("c12e", "public contract C\npublic contract Marker: Copy\n    string is Copy\npublic enum Target<T>\n    T is Marker\n    Self is C\n    A\n", "1*UnsatisfiedConstraint_Kd")] // R7-C3 C3-1b (F's C2 ruling 294): dev's records back: Target's premise error and `Self is C`'s kept dependent (DECISIONS Q13, as src.conf)
    [InlineData("c12v", "public contract C\npublic contract Marker: Copy\n    i32 is Copy\npublic struct Target<T>\n    T is Marker\n    Self is C\n", "clean")]
    [InlineData("c12c", "public contract Marker: Copy\n    string is Copy\n" + Takes + "    func caller<T>(value: T)\n        T is Marker\n        take<T>()\n", "1*UnsatisfiedConstraint_Kd")] // R7-C3 C3-1b (F's C2 rulings 287-290, DECISIONS Q13): `caller`'s premise error is back (SPEC 8.3.1, 8.2.3); dev's second record, at the call, is a dependent and rests ("never again at uses")
    public void APublishedReadIsKeptOnlyWhereItIsFinal(string row, string program, string records)
        => Assert.True(records == DiagnosticCorpus.RecordProfile(program), $"{row}: {DiagnosticCorpus.RecordProfile(program)}");

    // DECISIONS R7-C2e2-1, R7-M20 (implementation review 2's twins): `(a, a)` is an in-region Copy request, which keeps the view's entry
    // with readings; `Box<U>.(K).X` then normalizes through `Box<T>: K when T is C`, whose condition is proven by premise inside that
    // associated normalization, an outermost request outside KeptRegion: it forms the entry again with its own readings. The condition
    // holds by `U is C` (x1) or through the identity by `T is C` (x2); without it (x1n) `Box<U>` is not K.
    [Theory]
    [InlineData("x1", "    U is C\n", "")]
    [InlineData("x2", "    T is C\n", "")]
    [InlineData("x1n", "", "UnprovenConstraint_Kd: let y: Box<U>.(K).X = b")]
    public void AKeptEntrysReadingsAreNotReadInsideANormalization(string form, string premise, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Boxed(premise) + "public func main() => ()\n", records);

    // The pairs x1's entries index over the library's, exact (a fact of the identity view also under its class key; the table is Final,
    // so the entry is Kept): the request inside the normalization indexes the view again, so reading the Kept entry there, without
    // IndexOf's rebuild branch, indexes 68, as does an entry Kept with readings that were not kept.
    // R7-C3 (C7, design §13.1): the written pairs are dev's; the normalized readings are filed under the class key T, not the loop's
    // U (5 + 6 against 12 + 18): 98 -> 79.
    // R7-C2c2 c2-5b2 (F's CC-27 (1), CC-15 Q5 (a)): the rows reader's own requests for every atom proposition: 87 -> 134.
    // R7-C2e2 e2-7 (G1406-49 (4), G1406-50): the requests' pairs stay dev's (134), and the view's identity closure forms one T(G) entry
    // per view per serial (GroundsEntry), 3 formations, 26 pairs and 4 readings: 134 -> 164.
    // O-639 (e) A4-2 (DECISIONS R7-M275; design-a4-2 §2, P1): the route proves no path conditions (PathConditions, PathEvidence,
    // InstanceFormation) inside the normalization's request: 164 -> 140.
    // PLAN G2588 (R7-M525): a root function binds its header and Constraints after every step of the Container declarations, after the
    // capability phase's publication (PublishSourceStates' ForgetKeptTables), so it forms no entry there for the publication to forget
    // and a later read to form again; its readings form once after it. Traced by publication phase (pairs before the capability
    // publication / between it and ValidateConformances' / after; dev -> head): 84 + 35 + 21 -> 0 + 53 + 21: 140 -> 74 (after it 33
    // without the document-local cut, as AViewsIndexIsFormedAtEachSerialUntilComplete's).
    // Q-1562 p3: a scope that states no fact reads the nearest stating scope's view (ContractSolver's Stating): the scope of Box over its
    // conditional conformance's (`T is C`) formed that view's one pair again in each of two publications: 74 -> 72 (traced).
    // PLAN G2978 (SPEC 8.3.3): CopyTrees' Contracts are finite chains, so the numbers above are history: 37 beside those Contracts, measured
    // alike with this text on the compiler before G2978 and after it.
    [Fact]
    public void ARequestInsideANormalizationIndexesItsViewAgain()
        => Assert.Equal(24, ClosureWork(Boxed("    U is C\n")) - ClosureWork(ContractChain.Expand(CopyTrees))); // dev 106 (98; 108 before f6324930d, below); R7-C3 C7 -19; c2-5b2 +47; e2-7 T(G) +30; A4-2 the route -24; G2588 -66; p3 -2 (to 72); G2978: the Contracts beside; G3285: the listed supply of `T is CopyTree`, no entry of grounds and none of the header (35 -> 24)

    // DECISIONS R7-C2e2-2: a closure validator's read forms its view's entry when it has a fact to pair, and the entry goes back when
    // the read ends. The agreement reads f's view (three identities of one projection through K<U>, K<V> and K<i32>, SPEC 8.9.2);
    // disjointness reads the scopes of S's two conditional conformances (`T is i32` against `T is string`, SPEC 8.9.1). The pairs their
    // entries and the requests' index over the library's: exact.
    // R7-C3 (B2', C7, design §13.1): f's identity facts are filed once (the agreement's input proofs read CollisionScope, one request
    // per proof), the Contract facts' readings under T (9): 89 -> 71.
    // PLAN x41n (F's C2 ruling 321 (D), counted by a temporary probe): the direction check asks the rows of T in each of S's two
    // conditional conformance scopes, a scope with premises of its own (`T is i32`, `T is string`); each request forms that view's entry
    // with its one written pair and does not keep it, so disjointness's read forms it again as before: 77 -> 79. Its other seed requests
    // (f's, Left's and Right's) form entries other readers form anyway (0).
    // R7-C2c2 c2-5b2 (F's CC-27 (1), CC-15 Q5 (a)): the rows reader's own requests for every atom proposition: 79 -> 133.
    // R7-C2e2 e2-7 (G1406-49 (4), G1406-50): the requests' pairs stay dev's (133), and the view's identity closure forms one T(G) entry
    // per view per serial (GroundsEntry), 15 formations, 52 pairs and 8 readings: 133 -> 193.
    // PLAN G2588 (R7-M525): a root function binds its header and Constraints after every step of the Container declarations, after the
    // capability phase's publication (PublishSourceStates' ForgetKeptTables), so it forms no entry there for the publication to forget
    // and a later read to form again; its readings form once after it. Traced by publication phase (pairs before the capability
    // publication / between it and ValidateConformances' / after; dev -> head): 162 + 20 + 11 -> 0 + 62 + 11: 193 -> 73 (re-traced with
    // the document-local cut: unchanged).
    // PLAN G2607 (f1d12270e4): the identification of a requirement reads both sides in their class's form in the conformance's scope (SPEC
    // 8.8.2). In each of S's two conditional scopes the overload that is not the implementation asks whether U is i32 there, and the request
    // forms that view's entry with its one written pair (as x41n's): 73 -> 75.
    // R7-C9 F5 (R7-M644): S's two paths to P (P<i32>, P<U>) prove their conditions in the pair's two overlap scopes, each a view of its own,
    // before disjointness answers (`T is i32` against `T is string`), which was asked first: 75 -> 82 (traced: 75 with it asked first).
    // At most a fixed number of views for each pair of paths.
    [Fact]
    public void AValidatorsReadIndexesItsViewOncePerRead()
        => Assert.Equal(46, ClosureWork(Validated) - ClosureWork(string.Empty)); // dev 77 (95; 89; 97 before f6324930d, below); R7-C3 C7 -18; x41n +2; c2-5b2 +54; e2-7 T(G) +60; G2588 -120; G2607 +2; F5 +7; G3285 -36, the grounds' entries

    // R7-C2c2 c2-3b at R7-C2e2-2's merge (merge review N1): a Callable fact is a row kind's fact, so a request's entry files it under its
    // subject and its class key, and a validator's read (no classes) under its subject alone. In f's view (`U is T`, whose class key is T)
    // the entry is formed by three outermost requests (one more since R7-C2e2 e2-3a: a publication's start forgets the Kept entry, so
    // a request after it forms the entry again) and by the agreement's one read (SPEC 8.9.2, `T.(K).E is i32`): the fact on the class
    // mate U adds 2 + 2 + 2 + 1 pairs, on the key T 1 + 1 + 1 + 1 (no class-key copy), on U without the projection identity 2 + 2 + 2
    // (no read). The pairs the fact adds, exact; valid without the fact too (`(a, a)` is a Copy request through T, SPEC 8.2.3).
    // R7-C2c2 c2-5b2 (F's CC-27 (1), CC-15 Q5 (a)): the rows reader's own requests for every atom proposition: 7, 4, 6 -> 9, 5, 8.
    // R7-C2e2 e2-7 (G1406-49 (4), G1406-50): the requests' pairs stay dev's (9, 5, 8), and f's view's identity closure forms one T(G)
    // entry per view per serial (GroundsEntry), 2 formations with or without the fact, each filing the fact on U under its subject and
    // its class key T (2 + 2), on T under T alone (1 + 1): 9, 5, 8 -> 13, 7, 12.
    // R7-C2 c3 K4' (k32fix; F's C2C3-42 item 1): FileClosure files a root's closure under each abstract link on its Dec members'
    // chains in T(G), and a later request at such a link reads the filed closure (identityRoots) instead of closing it again, so the
    // entries that closure's rounds formed are not formed. Only the rows with the projection identity premise `T.(K).E is i32`
    // (read) fall: 13, 7, 12 -> 11, 6, 12 (inferred from which rows move, not traced pair by pair).
    // PLAN G2588 (R7-M525): a root function binds its header and Constraints after every step of the Container declarations, after the
    // capability phase's publication (PublishSourceStates' ForgetKeptTables), so it forms no entry there for the publication to forget
    // and a later read to form again; its readings form once after it. Traced by publication phase (pairs before the capability
    // publication / between it and ValidateConformances' / after; dev -> head): 7 + 2 + 2 -> 0 + 4 + 2, 4 + 1 + 1 -> 0 + 2 + 1,
    // 6 + 2 + 4 -> 0 + 4 + 4: 11, 6, 12 -> 6, 3, 8 (re-traced with the document-local cut: unchanged).
    // PLAN G3285 (SPEC 8.3.2: a use supplies nothing): the header's `T.(K).E` asked for its premise and formed the entry that the agreement's
    // read and the premises' judgment then found; it asks nothing now, so the read forms its own and the judgment the kept one: one formation
    // more where the projection's identity is read (traced by formation).
    [Theory]
    [InlineData("U", true, 7)] // 5, 3 and 4 before e2-3a's publication lifetime (with ForgetKeptTables skipped)
    [InlineData("T", true, 3)] // PLAN G3285: no entry of grounds: 3 -> 2, 8 -> 6; then 6 -> 7, 2 -> 3
    [InlineData("U", false, 6)]
    public void ACallableFactIsFiledUnderItsClassKeyOnlyInARequestsEntry(string subject, bool read, int pairs)
    {
        var head = "contract K\n    associate E\nfunc f<T, U>(a: U, b: T.(K).E) -> (U, U)\n    U is T\n    T is Copy\n    T is K\n" + (read ? "    T.(K).E is i32\n" : string.Empty);
        Assert.Equal(pairs, ClosureWork(head + $"    {subject} is Callable<(i32) -> i32>\n    return (a, a)\n") - ClosureWork(head + "    return (a, a)\n"));
    }

    // DECISIONS R7-C2e2-2 (the read's lifetime): the entry a validator's read forms goes back when the read ends. Three paths to P<i32>
    // (SPEC 8.9.1): pair (1, 0)'s disjointness read forms L1's view's entry, which holds no class-key pairs (a read has no request's
    // classes); pair (2, 0) then proves L3's conditions in L1's scope, an outermost request whose classes join T and U, so it forms
    // that view's entry again with its class-key pairs. Kept until that request returned, the read's entry is reused without them:
    // 4 fewer pairs on t-q (the struct's `U is C` met by L1's `T is U`), 3 on t-q with the roles swapped (measured with the prototype's
    // lifetime, EndClosureRead keeping the read's entry: 18 and 17). L1's condition names Q, a struct that is C, so L1's scope is
    // consistent: with `{joined} is i32` (R7-C2e2-2's l2, l2r) the struct's premise meets i32's closed world in L1's scope, N9's premise
    // error (the owner's O-296 (a); RecursiveContractTest's l2 rows). Q joins the class where i32 did and its own conformance forms no
    // view entry, so the pairs are l2's and l2r's. The pairs over the library's: exact.
    // These three counts under e2-3a (each publication forgets the Kept entries, ForgetKeptTables, so a walk after one forms its views'
    // entries again): dev's f6324930d (PLAN G949 S1-1c) skips the program pass's certificate round when its validation walk recorded no
    // failure, and with it that round's entries: 108 -> 106, 97 -> 95, 28/26 -> 24/22 (dev, whose entries live for the epoch: 98, 89,
    // 22/20 either way). With the skip disabled the counts are e2-3a's again. R7-C3 (F's C2 ruling 282 (1), the owner's O-296 (a); SPEC
    // 8.2.3: a premise error is reported where the premises first meet): each conformance scope with premises judges the struct's
    // premises in its own view (ValidateConstraintEnvironments), whose entries add 6 and 5: 30 and 27.
    // R7-C2c2 c2-5b2 (F's CC-27 (1)): one pair fewer each with the rows reader's requests for every atom proposition, observed and not
    // located: 30 -> 29, 27 -> 26.
    // R7-C2e2 e2-7 (G1406-49 (4), G1406-50): the requests' pairs stay dev's (29, 26), and the views' identity closures form one T(G)
    // entry per view per serial (GroundsEntry), 6 formations, 18 pairs on t-q and 15 with the roles swapped, no reading:
    // 29 -> 47, 26 -> 41.
    // R7-C9 F5 (R7-M644): each pair of paths proves its conditions in its two overlap scopes, each a view of its own over one path's scope,
    // in place of the paths' own scopes, whose entries other readers form too, and asks the Type's inputs there: 47 -> 71, 41 -> 61 (traced:
    // 47 and 41 with the paths' own scopes read and no input asked). At most a fixed number of views for each pair of paths.
    // Q-1562 p3: the scope of L3's clause, which states nothing over its conformance's (`T is C`, the struct's `U is C`), formed that view's
    // two pairs again twice: 71 -> 67, 61 -> 57 (traced; `read`'s scope now forms the struct's own entry, one pair as before).
    // G3390: `T is string`, an identity that no premise states, asks the identity judge whether the two are known to differ (the Contract
    // `T is C` may supply T an identity), so L2's overlap scope forms its view's T(G) entry, four pairs, once: 67 -> 71, 57 -> 61 (traced).
    [Theory]
    // PLAN G3285: no entry of grounds, 71 -> 39, 61 -> 34; a reading with a closed subject (`Q is C`) is filed, five pairs: 44 and 39. The
    // struct states one premise, met at its Contract (MetAtItsContract), so its validation forms no entry, one pair: 43 and 38 (traced).
    [InlineData("T", "U", 43)]
    [InlineData("U", "T", 38)]
    public void AValidatorsReadEntryGoesBackWhenTheReadEnds(string joined, string premised, int pairs)
    {
        var source = "struct Q\n    Self is C\n    public var v: i32\n    public init(v: i32) => self.v = v\n" +
            "contract C\ncontract P<E>\n    func read(self: ref/Self, value: ref/E) -> i32\ncontract L1: P<i32>\ncontract L2: P<i32>\n" +
            $"contract L3: P<i32>\nstruct S<T, U>\n    {premised} is C\n    Self is L1 when {joined} is {premised}, {joined} is Q\n" +
            $"    Self is L2 when {joined} is string\n    Self is L3 when {joined} is C\n" +
            "    public func read(self: ref/Self, value: ref/i32) -> i32 => 1\n";
        Assert.Equal(pairs, ClosureWork(source) - ClosureWork(string.Empty));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindThatRebuildsAViewsIndexAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(ContractChain.Expand(Trees + Moved + Derived + "public func main() => ()\n"));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The rebind failed.");
            }
        }));
    }

    [Theory]
    [InlineData("Source.(Origin).Item", "i32", ConstraintProof.Proven)]
    [InlineData("i32", "Source.(Origin).Item", ConstraintProof.Proven)]
    [InlineData("Source.(Origin).Item or string", "i32 or string", ConstraintProof.Proven)]
    [InlineData("i32 or string", "Source.(Origin).Item or string", ConstraintProof.Proven)]
    [InlineData("not Source.(Origin).Item", "i32", ConstraintProof.Refuted)]
    [InlineData("not i32", "Source.(Origin).Item", ConstraintProof.Refuted)]
    [InlineData("[2 of Source.(Origin).Item] or string", "[2 of i32] or string", ConstraintProof.Proven)]
    [InlineData("(Source.(Origin).Item, string) or bool", "(i32, string) or bool", ConstraintProof.Proven)]
    [InlineData("Source.(Origin).Item or string", "i32", ConstraintProof.Unknown)]
    [InlineData("Source.(Origin).Item or string\n    T is not i32", "string", ConstraintProof.Unknown)]
    [InlineData("Source.(Origin).Item\n    T is not i32", "bool", ConstraintProof.Error)]
    public void EquivalentRequirementSpellingsUseTheSameEvidence(string evidence, string requirement, ConstraintProof expected)
    {
        var c = MinimalEmissionTest.Analyze(Head + "func context<T>(value: T)\n    T is " + evidence + "\n    ()\nfunc query<T>(value: T)\n    T is " + requirement + "\n    ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        AssertProof(c, expected);
        c.Bind();
        AssertProof(c, expected);
        var restored = CompilationTestHelper.Reload(c);
        restored.Bind();
        AssertProof(restored, expected);
    }

    [Theory]
    [InlineData("Source.(Origin).Item or string", "i32 or string")]
    [InlineData("i32 or string", "Source.(Origin).Item or string")]
    [InlineData("not Source.(Origin).Item", "not i32")]
    [InlineData("not i32", "not Source.(Origin).Item")]
    public void DependentCallsUseEquivalentCompoundPremises(string evidence, string requirement)
    {
        var c = MinimalEmissionTest.Analyze(Head + "func take<T>()\n    T is " + requirement + "\n    ()\nfunc caller<U>()\n    U is " + evidence + "\n    take<U>()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Assert.IsType<InvocationKoto>(Function(c, "caller").Body!.Items.Single()).CallOf());
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
    }

    [Theory]
    [InlineData("i32", ConstraintProof.Proven)]
    [InlineData("string", ConstraintProof.Refuted)]
    public void ConcreteProofNormalizesTheAssociatedRequirement(string argument, ConstraintProof expected)
    {
        var c = MinimalEmissionTest.Analyze(
            Head + "func query<T>(value: T)\n    T is Source.(Origin).Item\n    ()\nfunc context(value: " + argument + ") => ()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        AssertProof(c, expected);
    }

    // SPEC 8.2.3, 8.3.2: two normalized Types are refuted where a head, a length or a component is known to differ, never by a rule of logic.
    [Theory]
    [InlineData("Source.(Origin).Item and Copy", "i32 and Copy", ConstraintProof.Proven)]
    [InlineData("not (Source.(Origin).Item and string)", "not i32", ConstraintProof.Unknown)]
    [InlineData("not (Source.(Origin).Item and string)", "not (i32 and string)", ConstraintProof.Proven)]
    [InlineData("[2 of Source.(Origin).Item]", "[3 of i32]", ConstraintProof.Refuted)]
    [InlineData("[2 of Source.(Origin).Item]", "[2 of string]", ConstraintProof.Refuted)]
    [InlineData("[2 of Source.(Origin).Item]", "[2 of i32]", ConstraintProof.Proven)]
    [InlineData("ref{static}/Source.(Origin).Item", "i32", ConstraintProof.Refuted)]
    public void NormalizationDoesNotAddLogicalRulesOrEraseTypeStructure(string evidence, string requirement, ConstraintProof expected)
        => this.EquivalentRequirementSpellingsUseTheSameEvidence(evidence, requirement, expected);

    // SPEC 8.2.3 (Refuted), 8.3.2: a difference known at a corresponding position refutes the identity whatever the unbound inputs are, so
    // its negation holds; inputs that may still make the two one Type leave it unproven, and identical Types refute the negation. While a
    // candidate is not selected, two Types that differ only in Origins are identical (SPEC 10.1, O-1228 (A)): the first row with `ref{x}`.
    [Theory]
    [InlineData("T is [2 of Source.(Origin).Item]", "[3 of i32]", "clean")]
    [InlineData("T is Option<Source.(Origin).Item>", "Option<string>", "clean")]
    [InlineData("T is Option<Source.(Origin).Item>", "Option<i32>", "1*NoApplicableOverload_Kd")]
    [InlineData("U is Source\n    T is [2 of U.(Origin).Item]", "[2 of string]", "clean")]
    [InlineData("U is Source\n    T is [2 of U.(Origin).Item]", "[2 of i32]", "1*NoApplicableOverload_Kd")]
    [InlineData("U is Origin\n    T is [2 of U.(Origin).Item]", "[3 of i32]", "clean")]
    [InlineData("U is Origin\n    T is [2 of U.(Origin).Item]", "[2 of i32]", "1*UnprovenConstraint_Kd")]
    [InlineData("T is [2 of U]", "[3 of i32]", "clean")]
    [InlineData("T is [2 of U]", "[2 of i32]", "1*UnprovenConstraint_Kd")]
    [InlineData("T is (U, i32)", "(i32, string)", "clean")]
    [InlineData("T is (U, i32)", "(string, i32)", "1*UnprovenConstraint_Kd")]
    [InlineData("T is (U) -> i32", "(i32, i32) -> i32", "clean")]
    [InlineData("T is ref{x}/i32", "ref{static}/string", "clean")]
    [InlineData("T is ref{x}/i32", "ref{static}/i32", "1*NoApplicableOverload_Kd")]
    [InlineData("T is U", "i32", "1*UnprovenConstraint_Kd")]
    public void AKnownDifferenceRefutesAnIdentityWithUnboundInputs(string premises, string other, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(Head + "func need<X>()\n    X is not " + other + "\n    ()\nfunc f<T, U>(x: ref/i32)\n    " + premises + "\n    need<T>()\n"));

    // SPEC 8.2.3 (Projections), 8.3.2 (PLAN G3390 over G3452): J is Opt<T> and K is Arr<T>, two subjects that differ, and at T = i64 both bind B
    // to i32. So their projections may be one Type, at a position of a Function Type as anywhere else, and only what stands beside them differs.
    [Theory]
    [InlineData("(i32) -> J.(Q).B", "(i32) -> K.(Q).B", "1*UnprovenConstraint_Kd")]
    [InlineData("(J.(Q).B) -> i32", "(K.(Q).B) -> i32", "1*UnprovenConstraint_Kd")]
    [InlineData("Option<J.(Q).B>", "Option<K.(Q).B>", "1*UnprovenConstraint_Kd")]
    [InlineData("(i32) -> (J.(Q).B, i32)", "(i32) -> (K.(Q).B, string)", "clean")]
    public void ProjectionsOfTwoSubjectsAreNoKnownDifference(string first, string second, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("contract Q\n    associate B\nstruct Opt<A>\n    Self is Q when A is i64\n        associate Q.B is i32\n" +
            "struct Arr<A>\n    Self is Q when A is i64\n        associate Q.B is i32\nfunc need<F, G>(f: ref/F) -> i32\n    F is not G\n    return 1\n" +
            $"func f<J, K, T>(f: ref/({first})) -> i32\n    J is Q\n    J is Opt<T>\n    K is Q\n    K is Arr<T>\n    return need<{first}, {second}>(f)\n"));

    // SPEC 15.3.4, 15.4.2: `Slot.(K).A` in a nested signature omits an Origin of that signature, so each Type is the one that the callee
    // refuses, and the call is an error. Binding still completes the slot with an Origin from outside the signature (PLAN G2974, G3422), so a
    // difference in Origins alone is left unproven until then; the last row, VALID, waits for it too.
    [Theory]
    [InlineData("func f(g: ref/((Slot.(K).A) -> i32)) => need<(Slot.(K).A) -> i32>(g)", "1*MissingOriginBinding_Kd")]
    [InlineData("func f(g: ref/((Slot.(K).A) -> i32)) => need(g)", "1*UnprovenConstraint_Kd")]
    [InlineData("func f(g: ref/((Slot.(K).A) -> i32, i32)) => need(g.0@ref)", "1*UnprovenConstraint_Kd")]
    [InlineData("func make(x: ref/i32) -> ((Slot.(K).A) -> i32) => any\nfunc f(x: ref/i32)\n    let g = make(x)\n    need(g@ref)", "1*UnprovenConstraint_Kd")]
    [InlineData("func f()\n    let g: (Slot.(K).A) -> i32 = any\n    need(g@ref)", "1*UnprovenConstraint_Kd")]
    [InlineData("func f(g: ref/((ref{static}/i32) -> i32)) => need(g)", "1*UnprovenConstraint_Kd")]
    public void ADifferenceInOriginsAloneIsLeftUnproven(string use, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("contract K\n    associate A\nstruct Slot {origin a}\n    Self is K\n    associate K.A is ref{a}/i32\n" +
            "func any(x: ref/i32) -> i32 => 0\nfunc need<X>(v: ref/X)\n    X is not (ref/i32) -> i32\n    ()\n" + use + "\n"));

    // SPEC 23.1.2: `a` and `b` name no T, and two Types whose only inputs are Origins differ whatever these are, so the premises' own error
    // hides no record of the call.
    [Fact]
    public void AFailedPremiseHidesNoDifferenceOfTwoTypesWithoutItsInput()
        => Assert.Equal("1*InvalidConstraint_Kd 1*NoApplicableOverload_Kd", DiagnosticCorpus.RecordProfile("func same<X, Y>(a: ref/X, b: ref/Y)\n    X is Y\n    ()\n" +
            "func f<T>(p: ref{origin x}/i32, a: ref/ref{x}/i32, b: ref/ref{x}/string)\n    T is ref{x}/i32\n    T is ref{x}/bool\n    same(a, b)\n"));

    // SPEC 10.1 (step 5): a candidate whose Constraint is refuted is not applicable, where an unproven one still takes part.
    [Theory]
    [InlineData("[2 of U]", "clean")]
    [InlineData("[3 of U]", "1*AmbiguousBinding_Kd")]
    public void ARefutedConstraintExcludesItsCandidate(string type, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("func pick<X, Y>(a: ref/X, b: Y) -> i32 => 1\nfunc pick<X>(a: ref/X, b: i32) -> i32\n    X is [3 of i32]\n    return 2\n" +
            "func f<T, U>(a: ref/T) -> i32\n    T is " + type + "\n    return pick(a, 1@i32)\n"));

    [Fact]
    public void ReplacingAssociatedIdentityRebuildsProofEvidence()
    {
        const string functions = "func context<T>(value: T)\n    T is Source.(Origin).Item or string\n    ()\nfunc query<T>(value: T)\n    T is i32 or string\n    ()";
        var c = MinimalEmissionTest.Analyze(Head + functions);
        AssertProof(c, ConstraintProof.Proven);
        var clause = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Source").Members.OfType<IsKoto>().Single(x => x.IsAssociatedConstraint);
        var original = clause.Right;
        var donor = MinimalEmissionTest.Analyze(Head.Replace("is i32", "is bool", StringComparison.Ordinal) + functions);
        var replacement = donor.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Source").Members.OfType<IsKoto>().Single(x => x.IsAssociatedConstraint).Right;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(clause, original, replacement));
        Assert.True(c.Bind().IsComplete);
        AssertProof(c, ConstraintProof.Unknown);
        Assert.True(KotoHelper.Replace(clause, replacement, original));
        Assert.True(c.Bind().IsComplete);
        AssertProof(c, ConstraintProof.Proven);
    }

    // DECISIONS R7-C2e1 (F1): `T is K` supplies `T.(K).X is Q` and Q's clause `T.(K).X.(Q).Y is i32` (SPEC 8.3.2), so the written premise
    // asks `i32 is Marker`, which a primitive's fixed conformances refute (SPEC 8.7.1): f's premises contradict, and each use of them is
    // InvalidConstraint_Kd. f's view's environment is written after its facts are first read in the pass, so a kept reading is valid only
    // under the serial naming the environment's state. Both orders. R7-C3 (C2 rulings 243, 250 (2), F's (c); Q13): a use that reads the
    // failed premise rests on f's record: 9 -> 3 (f@11, the two g calls) -> 1 (PLAN G3285: what makes the premise false is a fact of f's
    // list, two Contracts down as one, so the premise has failed before the calls read it).
    [Theory]
    [InlineData("x.q()\n    g<i32>()\n")]
    [InlineData("g<i32>()\n    x.q()\n")]
    public void AReadingIsKeptOnlyForTheEnvironmentItWasFormedIn(string uses)
        => Assert.Equal(
            "1*InvalidConstraint_Kd",
            DiagnosticCorpus.RecordProfile("contract Marker\ncontract Q\n    associate Y\n    Self.(Q).Y is i32\n    func q(self: ref/Self) -> ()\n" +
                "contract K\n    associate X is Q\nfunc g<Z>()\n    Z is Marker\n    ()\nfunc f<T>(x: ref/T.(K).X)\n    T is K\n    T.(K).X.(Q).Y is Marker\n" +
                "    g<T.(K).X.(Q).Y>()\n    " + uses));

    // SPEC 8.6.4 (PLAN G2602): a requirement's signature is formed in its declaration's view, whatever Contract reference a call tries it
    // under, so P's own clause refutes `read`'s `Box<E.(Src).Item>` once and each call's candidate with it. Both orders.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARequirementsSignatureIsItsDeclarationsUnderEveryReference(bool reversed)
    {
        const string Declarations = "contract Marker\ncontract Src\n    associate Item\nstruct Box<T>\n    T is Marker\n    public init() => ()\n" +
            "contract P<E>\n    E is Src\n    E.(Src).Item is not Marker\n    func read(self: ref/Self) -> Box<E.(Src).Item>\n";
        var (first, second) = (Use("via", "A"), Use("via2", "B"));
        var source = Declarations + (reversed ? second + first : first + second);
        Assert.Equal("2*NoApplicableOverload_Kd 1*UnsatisfiedConstraint_Kd", DiagnosticCorpus.RecordProfile(source)); // the requirement `read` carries its written result `Box<E.(Src).Item>`, which keeps the record: the Function's restating one goes (G1278-A, Q13; F's G1278-3)

        static string Use(string name, string slot)
            => $"func {name}<T, {slot}>(t: ref/T)\n    T is P<{slot}>\n    {slot} is Src\n    {slot}.(Src).Item is not Marker\n    t.read()\n";
    }

    // DECISIONS R7-C2e1 (F6): the builtin specification of `T.(Addable<T>).Output` proves T's arithmetic conditions in f's view, where
    // both premises naming the projection meet the open normalization and stay unreduced. Those readings are not the view's: `g<V>()`
    // reads the second premise as `V is Marker` (SPEC 8.2.3). Both orders; without that premise `V is Marker` is unproven.
    [Theory]
    [InlineData("T.(Addable<T>).Output is V\n    T.(Addable<T>).Output is Marker\n", "clean")]
    [InlineData("T.(Addable<T>).Output is Marker\n    T.(Addable<T>).Output is V\n", "clean")]
    [InlineData("T.(Addable<T>).Output is V\n", "1*UnprovenConstraint_Kd")]
    public void AReadingFormedUnderANormalizationIsNotKept(string premises, string records)
        => Assert.Equal(
            records,
            DiagnosticCorpus.RecordProfile("contract Marker\nfunc g<X>()\n    X is Marker\n    ()\nfunc f<T, V>()\n    T is Addable<T>\n    " + premises + "    g<V>()\n"));

    [Theory]
    [MemberData(nameof(PremisesAreReadInTheirView))]
    public void APremiseIsReadInItsView(string row, string declarations, string use, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(row, declarations + use + "public func main() => ()\n", records);
        CompilationTestHelper.AssertRecordsAtLines(row + ", the use first", use + declarations + "public func main() => ()\n", records);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmNormalizedProofsAndCallsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Head + "func take<T>()\n    T is [2 of i32] or string\n    ()\nfunc caller<U>()\n    U is [2 of Source.(Origin).Item] or string\n    take<U>()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Normalized constraint proof failed.");
            }
        }));
    }

    private static string Boxed(string premise)
        => ContractChain.Expand(CopyTrees + "contract C\n" +
            "contract K\n    associate X\nstruct Box<T>\n    public let v: i32\n    Self is K when T is C\n        associate K.X is i32\n" +
            "func f<T, U>(a: U.(Tree).Child, b: i32) -> (U.(Tree).Child, U.(Tree).Child)\n    T is U\n    T is CopyTree\n" + premise +
            "    let p = (a, a)\n    let y: Box<U>.(K).X = b\n    return p\n");

    // Closure(view)'s pairs indexed by a compilation of `source` (the class's scaling measure).
    private static int ClosureWork(string source)
    {
        var c = MinimalEmissionTest.Analyze(source + "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        return c.Binding.ClosureIndexWork;
    }

    private static void AssertProof(Compilation c, ConstraintProof expected)
    {
        var context = Function(c, "context");
        var query = Function(c, "query");
        var proposition = ((IsKoto)query.TypeConstraints[0]).ConstraintOf()!;
        Assert.Equal(expected, c.Binding.Prove(proposition, query, [context.Parameters[0].Type.TypeOf()], context));
    }

    private static FunctionKoto Function(Compilation c, string name)
        => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == name);
}
