// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// R7-C3a, SPEC 8.2.3: a declaration's identity premises form classes whose compared attributes each domain decides; a premise set that
// makes a Refuted identity, a cycle or an unproven attribute is the table's premise error, recorded once in the declaration whose
// premises form it, at its last premise clause with a Type in the class (R7-C3 C3d), in every order, and never again at uses (no
// dependent record at its other clauses or at a use reading the class).
public partial class TypeIdentityTest
{
    private const string Ref3 = "func f<T>(first: ref{origin a}/i32, mid: ref{origin b}/i32, second: ref{origin c}/i32, value: T) -> i32\n";
    private const string CE = "contract C\n    associate E\n";
    private const string Pair3 = "func f<s/W, U, V>(x: s/W, first: ref{origin a}/i32, u: U, v: V) -> i32\n";
    private const string FlagBlock = "contract Flag\nstruct Either<A, B>\n    var value: A\n    Self is Flag when A is Option<B>, A is Array<B>\n        public func get(self: ref/Self) -> i32 => 1\n";
    private const string NameBlock = "contract Flag\ncontract K2\n    func name(self: ref/Self) -> i32\nstruct Either<A, B>\n";

    // SPEC 8.2.3 ("obtained directly"; the owner's O-1255 (A); Q-1777): a declaration judges what its premises write and what the Contracts that they name
    // state. K1 and K2 say opposite things of T.X.Y one Contract farther, through X, so each -v row is valid, whatever its signature or body names; only a
    // use that asks has the record (asked). A contradiction with one side that near is the declaration's (near, written, paths). The premises on a pair's
    // Semantics (pair-) are INVALID by 8.3.4 too: something asks for s, which E1 and E2 leave no Semantics, whether the line that names E2's member
    // stands before or behind it, and what asks has the one record.
    public static TheoryData<string, string, string> DistantPremiseRows()
    {
        const string Y = "T.X.(A1).Y";
        const string Function = "func f<T>(x: ref/" + Y + ") -> i32\n    T is K1\n    T is K2\n    return 0\n";
        const string Look = "contract Look<K>\n    associate Out\ncontract ByName<K>: Look<K>\n    Self.(Look<K>).Out is string\ncontract ByRank<K>: Look<K>\n    Self.(Look<K>).Out is i32\n";
        const string Pair = "contract Rb<s/U>\n    associate P\n    s is ref or uniq\ncontract Ow<s/U>\n    associate Q\n    s is owner\ncontract E1<s/U>\n    associate X is Rb<s/U>\n" +
            "contract E2<s/U>\n    associate Y is Ow<s/U>\nfunc need<t/W>(x: t/W) -> i32\n    t is ref or uniq\n    return 1\n";
        const string First = "ref/T.(E1<s/U>).X.(Rb<s/U>).P";
        const string Second = "ref/T.(E2<s/U>).Y.(Ow<s/U>).Q";
        const string Both = "    T is E1<s/U>\n    T is E2<s/U>\n";
        const string Late = "    let n: Option<" + Second + "> = .None\n    return 1\n";
        const string Head = "func f<s/U, T>(x: s/U, p: " + First + ") -> i32";
        return new()
        {
            { "contract-v", Two("Flag") + Function, string.Empty },
            { "copy-v", Two("Copy") + Function, string.Empty },
            { "identity-v", Two("i32") + Function, string.Empty },
            { "callable-v", Two("Callable<ref, () -> i32>") + Function, string.Empty },
            { "move-v", Two("Copy") + $"func f<T>(x: {Y}) -> {Y}\n    T is K1\n    T is K2\n    return x@move\n", string.Empty },
            { "result-v", Two("Copy") + $"func f<T>() -> {Y}\n    T is K1\n    T is K2\n    return make<{Y}>()\n", string.Empty },
            { "clause-v", Two("Copy") + $"func f<T>(x: ref/{Y}) -> i32\n    T is K1\n    T is K2\n    {Y} is Flag\n    return 0\n", string.Empty },
            { "struct-v", Two("Copy") + $"struct S<T>\n    T is K1\n    T is K2\n    public let x: {Y}\n    public init(x: {Y}) => self.x = x@move\n", string.Empty },
            { "body-v", Two("Copy") + $"func f<T>(x: ref/{Y}) -> i32\n    T is K1\n    T is K2\n    let n: Option<ref/T.X.(A2).Y> = .None\n    return 0\n", string.Empty },
            { "two-paths-v", Look + "contract Shelf\n    associate Index\ncontract Named<K>: Shelf\n    Self.(Shelf).Index is ByName<K>\ncontract Ranked<K>: Shelf\n    Self.(Shelf).Index is ByRank<K>\nfunc both<S, N, R>(a: ref/S.(Shelf).Index.(ByName<N>).Out, b: ref/S.(Shelf).Index.(ByRank<R>).Out) -> i32\n    S is Named<N>\n    S is Ranked<R>\n    return 0\n", string.Empty },
            { "near-deep-v", Look + "contract Shelf\n    associate Index\ncontract Ranked<K>: Shelf\n    Self.(Shelf).Index is ByRank<K>\nfunc half<S, N, R>(a: ref/S.(Shelf).Index.(ByName<N>).Out, b: ref/S.(Shelf).Index.(ByRank<R>).Out) -> i32\n    S is Shelf\n    S.(Shelf).Index is ByName<N>\n    S is Ranked<R>\n    return 0\n", string.Empty },
            { "asked-i", Two("Flag") + $"func needFlag<Z>(z: ref/Z) -> i32\n    Z is Flag\n    return 0\nfunc f<T>(x: {Y}) -> i32\n    T is K1\n    T is K2\n    return needFlag(x@ref)\n", "InvalidConstraint_Kd: return needFlag(x@ref)" },
            { "near-i", Two("Flag") + "func f<T>(x: T) -> T\n    T is A1\n    T is A2\n    return x@move\n", "InvalidConstraint_Kd: func f<T>(x: T) -> T" },
            { "written-i", Two("Flag") + "func f<T>(t: ref/T) -> i32\n    T is K2\n    T.X.Y is Flag\n    return 0\n", "InvalidConstraint_Kd: func f<T>(t: ref/T) -> i32" },
            { "paths-i", Look + "func f<T, A, B>(t: ref/T, a: A, b: B) -> i32\n    T is ByName<A>\n    T is ByRank<B>\n    return 0\n", "InvalidAssociatedType_Kd: func f<T, A, B>(t: ref/T, a: A, b: B) -> i32" },
            { "pair-adapt-i", Pair + $"{Head}\n{Both}    var z = x@move\n    let y = z@s\n{Late}", "InvalidConstraint_Kd: let y = z@s" },
            { "pair-follow-i", Pair + $"{Head}\n{Both}    let r = x@follow@ref\n{Late}", "InvalidConstraint_Kd: let r = x@follow@ref" },
            { "pair-need-i", Pair + $"func f<s/U, T>(x: s/U, p: {First}, q: {Second}) -> i32\n{Both}    return need(x@move)\n", "InvalidConstraint_Kd: return need(x@move)" },
            { "pair-near-i", Pair + "func f<s/U, T>(n: i32, t: ref/T) -> i32\n    T is Rb<s/U>\n    T is Ow<s/U>\n    return n\n", "InvalidConstraint_Kd: func f<s/U, T>(n: i32, t: ref/T) -> i32" },
        };

        static string Two(string stated)
            => "contract Flag\ncontract H\n    associate Y\ncontract H0\n    associate X is H\n" +
                $"contract A1: H\n    Self.(H).Y is {stated}\ncontract A2: H\n    Self.(H).Y is not {stated}\ncontract K1: H0\n    Self.(H0).X is A1\ncontract K2: H0\n    Self.(H0).X is A2\n" +
                "func make<Z>() -> Z\n    return make<Z>()\n";
    }

    [Theory]
    [InlineData(Ref3 + "    T is ref{a}/i32\n    T is ref{c}/i32\n    a outlives b\n    b outlives c\n    c outlives a\n", "")]
    [InlineData(Ref3 + "    T is ref{a}/i32\n    T is ref{c}/i32\n    a outlives b\n    b outlives c\n", "UnprovenConstraint_Kd@3")]
    [InlineData("func f<T>(value: T) -> i32\n    T is (ref/i32) -> i32\n    T is (ref/i32) -> i32\n", "")]
    [InlineData("func f<T>(value: T) -> i32\n    T is Option<(ref/i32) -> i32>\n    T is Option<(ref/i32) -> i32>\n", "")]
    [InlineData("func f<T, U>(value: T, u: U) -> i32\n    T is (ref/U, ref/i32) -> i32\n    T is (ref/i32, ref/U) -> i32\n", "")]
    [InlineData("func f<T>(value: T) -> i32\n    T is (ref/bool) -> i32\n    T is (ref/i32) -> i32\n", "InvalidConstraint_Kd@3")]
    [InlineData("func f<T>(value: T) -> i32\n    T is (ref/i32) -> i32\n    T is (ref/i32, ref/i32) -> i32\n", "InvalidConstraint_Kd@3")]
    [InlineData("func f<T, U>(value: T, u: U) -> i32\n    T is [4 of U]\n    T is [(2 + 2) of i32]\n", "")]
    [InlineData("func f<T, U>(value: T, u: U) -> i32\n    T is [4 of U]\n    T is [5 of i32]\n", "InvalidConstraint_Kd@3")]
    [InlineData(Pair3 + "    s is ref\n    V is s{a}/U\n    V is ref{a}/i32\n", "")]
    [InlineData(Pair3 + "    s is ref or uniq\n    V is s{a}/U\n    V is ref{a}/i32\n", "UnprovenConstraint_Kd@4")]
    [InlineData(Pair3 + "    s is owner\n    V is s/U\n    V is Option<i32>\n", "")]
    [InlineData(Pair3 + "    s is owner\n    V is s/U\n    V is ref{a}/i32\n", "")]
    [InlineData(Pair3 + "    s is owner or ref\n    V is s/U\n    V is Option<i32>\n", "MissingOriginBinding_Kd@3 UnprovenConstraint_Kd@4")]
    [InlineData("func f<s/W, U>(x: s/W, u: U) -> i32\n    s is owner\n    U is s/U\n", "")]
    [InlineData("func f<s/W, U>(x: s/W, u: U) -> i32\n    s is owner or ref\n    U is s/U\n", "MissingOriginBinding_Kd@3 UnprovenConstraint_Kd@3")]
    [InlineData("func f<s/W, U>(x: s/W, first: ref{origin a}/i32, u: U) -> i32\n    s is ref\n    U is s{a}/U\n", "InvalidConstraint_Kd@3")]
    public void PremiseErrorsFollowTheIdentityTable(string source, string records)
        => Assert.Equal(records, PremiseRecords(source + "    return 0\n"));

    // Order-free: the classes are a function of the premise set, so each order gives one record, at the last premise clause with a Type
    // in the erroneous class (SPEC 8.2.3's site, R7-C3 C3d: `reaching` names those premises), and no other.
    [Theory]
    [InlineData("    T is (ref/U) -> i32\n", "    T is (ref/i32) -> i32\n", "    V is ref{a}/W\n", "    V is ref{b}/i32\n", "cd")]
    [InlineData("    T is ref{b}/i32\n", "    T is X.(K).A\n", "    X.(K).A is ref{a}/U\n", "    X is K\n", "abc")]
    public void APremiseErrorIsOneRecordInEveryOrder(string a, string b, string c, string d, string reaching)
    {
        string[] premises = [a, b, c, d];
        var header = premises.Any(static x => x.Contains("X.(K)", StringComparison.Ordinal)) ?
            "contract K\n    associate A\nfunc f<T, X, U>(first: ref{origin a}/U, second: ref{origin b}/i32, value: T, x: X.(K).A) -> ref{a}/U\n" :
            "func f<T, U, V, W>(first: ref{origin a}/W, second: ref{origin b}/i32, value: T, u: U, v: V) -> i32\n";
        var body = header.StartsWith("contract", StringComparison.Ordinal) ? "    return x\n" : "    return 0\n";
        var line = header.Count(static x => x == '\n');
        foreach (var order in new[] { premises, [d, c, b, a], [b, d, a, c] })
        {
            var site = order.Select((x, i) => reaching.Contains((char)('a' + Array.IndexOf(premises, x)), StringComparison.Ordinal) ? i : -1).Max();
            Assert.Equal($"UnprovenConstraint_Kd@{line + 1 + site}", PremiseRecords(header + string.Concat(order) + body));
        }
    }

    [Theory]
    [MemberData(nameof(DistantPremiseRows))]
    public void ADeclarationJudgesNoContradictionBeyondTheContractsItNames(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, source + "public func main() => ()\n", records);

    // SPEC 8.2.3 (the pair row), 13.5.5 (PLAN G2593): with `owner` alone admitted `s/T` is T, so it names no class: T read as `s/T` has a pair
    // layer over itself, which a layer walk never leaves (the rows marked `end` did not end before). With a borrow admitted `s/T` is a
    // constructed Type, the form of a slot identical with it whichever is declared first.
    [Theory]
    [InlineData("eq", "s/T, W", "W", "s is owner", "T is Equatable\n    W is s/T", "let same = v == v\n    return 0")]
    [InlineData("end-give", "s/T, W", "W", "s is owner", "T is Getter\n    W is s/T", "return v.get()")]
    [InlineData("end-target", "s/T, W", "T", "s is owner", "T is Getter\n    W is s/T", "return v.get()")]
    [InlineData("end-element", "s/T, W", "W", "s is owner", "T is Getter\n    W is (s/T, i32)", "return v.0.get()")]
    [InlineData("end-chain", "s/T, W, X", "X", "s is owner", "T is Getter\n    W is s/T\n    X is W", "return v.get()")]
    [InlineData("end-other", "s/T, U, W", "W", "s is owner", "U is Getter\n    T is U\n    W is s/T", "return v.get()")]
    [InlineData("end-closure", "s/T, W", "W", "s is owner", "T is Getter\n    W is s/T", "let c = func [v@move] () => v.get()\n    return c()")]
    [InlineData("first", "W, s/T", "W", "s is owner", "T is Getter\n    W is s/T", "return v.get()")]
    [InlineData("first-case", "W, s/T", "W", "s is owner or uniq", "T is Getter\n    W is s/T", "return v.get()")]
    [InlineData("first-ref", "W, s/T", "W", "s is ref", "T is Equatable\n    W is s/T", "let same = v == v\n    return 0")]
    [InlineData("case", "s/T, W", "W", "s is owner or uniq", "T is Getter\n    W is s/T", "return v.get()")]
    public void AnOwnedPairNamesNoClassAndABorrowedOneItsOwn(string row, string slots, string type, string semantics, string premises, string body)
    {
        _ = row;
        var c = MinimalEmissionTest.Analyze($"{Getter}func f<{slots}>(v: {type}) -> i32\n    {semantics}\n    {premises}\n    {body}\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // PLAN G4006 (SPEC 8.2.3, 8.6.1): checking `Self is Handler<E>` forms Pipe under its own identity, whose Field is a projection that a
    // premise rewritten by that identity names. Forming a Type reads no storage, so no such query meets another's walk (each row
    // threw before); the event of another Type has its ordinary record at the call.
    [Theory]
    [InlineData("S.Target", "F is E", "self.target.handle(event@move)", "")]
    [InlineData("S.Target", "E is F", "self.target.handle(event@move)", "")]
    [InlineData("Array<S.Target>", "F is E", "1", "")]
    [InlineData("S.Target", "F is E", "self.target.handle(\"x\")", "NoApplicableOverload_Kd@12")]
    public void AStructOverItsSourcesTargetHandlesTheIdenticalEvent(string field, string identity, string body, string records)
        => Assert.Equal(records, PremiseRecords(
            "contract Handler<E>\n    func handle(self: ref/Self, event: E) -> i32\ncontract Source\n    associate Target\n" +
            $"struct Pipe<S, E, F>\n    S is Source\n    S.Target is Handler<F>\n    {identity}\n    Self is Handler<E>\n    public let target: {field}\n" +
            $"    public init(target: {field}) => self.target = target@move\n    public func handle(self: ref/Self, event: E) -> i32 => {body}\n"));

    // PLAN G4006 (IMPL A.4): a Type whose stored part passes the height is recorded where its storage is read, with an identity premise beside it
    // as without one (at the `let` before, where the identity's form was made).
    [Theory]
    [InlineData("")]
    [InlineData("    F is E\n")]
    public void AnIdentityMovesNoHeightRecord(string identity)
        => Assert.Equal("TypeHeightLimit_Kd@44", PremiseRecords(
            "contract HasItem\n    associate Item\nstruct D0<T>\n    Self is HasItem\n    associate HasItem.Item is (T, i32)\n" +
            string.Concat(Enumerable.Range(1, 12).Select(static i => $"struct D{i}<T>\n    Self is HasItem\n    associate HasItem.Item is D{i - 1}<D{i - 1}<T>.Item>.Item\n")) +
            "struct Big<A, T>\n    public let item: Option<D12<A>.Item>\nfunc f<E, F>(x: Big<D12<i32>.Item, F>, y: E) -> i32\n" + identity +
            "    let z = x@move\n    return 1\n"));

    // N4: a use reading an erroneous class rests on the declaration's record, at its last clause reaching the class (two Contracts'
    // clauses form the unproven meet).
    [Fact]
    public void AUseReadingAnErroneousClassRestsOnTheDeclarationsRecord()
        => Assert.Equal("UnprovenConstraint_Kd@14", PremiseRecords(
            "contract K1\n    associate A\n    associate C\n    Self.(K1).A is Option<Self.(K1).C>\n" +
            "contract K2\n    associate B\n    associate D\n    Self.(K2).B is Option<Self.(K2).D>\n" +
            "func f<T, U>(first: ref{origin a}/U, second: ref{origin b}/i32, c: T.(K1).C, d: T.(K2).D) -> ref{a}/U\n" +
            "    T is K1\n    T is K2\n    T.(K1).A is T.(K2).B\n    T.(K1).C is ref{a}/U\n    T.(K2).D is ref{b}/i32\n    return c\n"));

    // PLAN G4058 (SPEC 8.2.3, 7.7.4, 10.5.4, 10.7): a signature written over a projection («I») that a premise makes i32 is the expected one
    // where the same signature over i32 is, at a function literal and at a named function; a failed erasure has its own record, at the value
    // or at a `let` that keeps it (before: a Type mismatch at the literal, an internal error at the `let`).
    [Theory]
    [InlineData("(«I») -> bool", "func (v: «I») -> bool => v > 0", "")]
    [InlineData("(«I») -> bool", "func (v: i32) -> bool => v > 0", "")]
    [InlineData("(i32) -> bool", "func (v: «I») -> bool => v > 0", "")]
    [InlineData("((«I») -> bool) -> «I»", "func (keep: («I») -> bool) -> «I» => 1", "")]
    [InlineData("(«I») -> bool", "func (v: i64) -> bool => v > 0", "TypeMismatch_Kd")]
    [InlineData("(«I») -> bool", "func (v: «I») -> bool => v > limit@follow", "UnprovenConstraint_Kd")]
    [InlineData("(ref{origin a}/«I», ref{origin b}/«I») -> ref{a}/«I»", "func (x: ref/«I», y: ref/«I») -> ref{y}/«I» => y", "UnprovenOriginContract_Kd")]
    [InlineData("(ref{origin a}/«I», ref{origin b}/«I») -> ref{a}/«I»", "second<S>", "UnprovenOriginContract_Kd")]
    public void AWrittenSignatureIsComparedAsItsPremisesMakeIt(string expected, string value, string record)
    {
        foreach (var body in new[] { $"    return {value}\n", $"    let k = {value}\n    return k\n" })
        {
            var program = "contract Items\n    associate Item\nfunc second<S>(x: ref/«I», y: ref/«I») -> ref{y}/«I»\n    S is Items\n    «I» is i32\n    return y\n" +
                $"func give<S>(limit: ref/i32) -> {expected}\n    S is Items\n    «I» is i32\n{body}";
            var line = program.Count(static x => x == '\n');
            Assert.Equal(record.Length == 0 ? string.Empty : $"{record}@{line}", PremiseRecords(program.Replace("«I»", "S.(Items).Item", StringComparison.Ordinal)));
        }
    }

    // PLAN G4058 (SPEC 8.2.3, 10.5): the same at a parameter whose signature is written over the projection: a named function, and a function
    // literal kept in a `let`, fits it as one written there does (before: a Type mismatch at the argument).
    [Theory]
    [InlineData("take<S>(fine)", "")]
    [InlineData("take<S>(func (v: i32) -> bool => true)", "")]
    [InlineData("let k = func (v: i32) -> bool => true\n    take<S>(k)", "")]
    [InlineData("take<S>(wide)", "NoApplicableOverload_Kd@12")]
    public void AFunctionFitsAParameterWrittenOverAPremise(string body, string records)
        => Assert.Equal(records, PremiseRecords(
            "contract Items\n    associate Item\nfunc fine(v: i32) -> bool => true\nfunc wide(v: i64) -> bool => true\n" +
            "func take<S>(f: (S.(Items).Item) -> bool)\n    S is Items\n    S.(Items).Item is i32\n    ()\n" +
            $"func give<S>()\n    S is Items\n    S.(Items).Item is i32\n    {body}\n"));

    // PLAN G4089 (SPEC 8.2.3, 7.3): the same at a kept function, whose every call completes its argument at the Type in which the call has fitted it (before: an
    // internal error at each literal of parts, a refusal at each function that has a name).
    [Theory]
    [InlineData("(i32, bool)", "(1, true)", "(true, 1)", "TypeMismatch_Kd", "NoApplicableOverload_Kd")]
    [InlineData("[2 of i32]", "[1, 2]", "[1, 2, 3]", "TypeMismatch_Kd", "Unsupported_Kd")]
    [InlineData("((i32) -> i32, i32)", "(same, 1)", "(wide, 1)", "NoApplicableOverload_Kd", "NoApplicableOverload_Kd")]
    [InlineData("(i32, bool)", "(if flag => (1, true) else => (2, false))", "(if flag => (1, true) else => (false, 2))", "TypeMismatch_Kd", "TypeMismatch_Kd")]
    [InlineData("(i32) -> i32", "same", "wide", "TypeMismatch_Kd", "NoApplicableOverload_Kd")]
    [InlineData("(i32) -> i32", "kept", "other", "TypeMismatch_Kd", "NoApplicableOverload_Kd")]
    [InlineData("(i32) -> i32", "func (x) => x", "func (x, y) => x", "TypeMismatch_Kd", "TypeMismatch_Kd")]
    [InlineData("Option<i32>", ".Some(1)", ".Some(true)", "TypeMismatch_Kd", "UnresolvedBinding_Kd")]
    public void AKeptFunctionTakesItsArgumentAsItsPremiseMakesIt(string type, string value, string wrong, string misfit, string missing)
    {
        foreach (var part in new[] { "T", "S.(Items).Item" })
        {
            Assert.Equal(string.Empty, PremiseRecords(Program(part, value, $"{part} is {type}")));
            Assert.Equal(misfit + "@16", PremiseRecords(Program(part, wrong, $"{part} is {type}")));
            Assert.Equal($"{missing}@15 {missing}@16", string.Join(' ', PremiseRecords(Program(part, value, "()")).Split(' ').Distinct())); // The caller states no premise.
        }

        string Program(string part, string second, string premise)
            => "contract Items\n    associate Item\nfunc same(x: i32) -> i32 => x\nfunc wide(x: bool) -> i32 => 1\n" +
                $"func take<T, S>(v: {part})\n    S is Items\n    ()\nfunc give<T, S>(flag: bool)\n    S is Items\n    {premise}\n" +
                $"    let kept = func (x: i32) -> i32 => x + 1\n    let other = func (x: bool) -> i32 => 1\n    let s = take<T, S>\n    ()\n    s({value})\n    s({second})\n";
    }

    // PLAN G4089 (SPEC 8.2.3, 15.6.1, 15.6.4): what a row written there lends owes the Origin that the premise names; a requirement's Item takes such a row as before.
    [Theory]
    [InlineData("keep<R>", "((n, 1))", "")]
    [InlineData("keep<R>", "((m@ref, 1))", "UnsatisfiedOriginRelation_Kd@10")]
    [InlineData("S.put", "(s, (n, 1))", "")]
    [InlineData("S.put", "(s, (m@ref, 1))", "UnsatisfiedOriginRelation_Kd@10")]
    public void ARowLentToAKeptFunctionOwesTheOriginOfItsPremise(string function, string arguments, string records)
        => Assert.Equal(records, PremiseRecords(
            "contract Sink<R>\n    func put(self: ref/Self, row: R) -> R\nfunc keep<R>(row: R) -> R => row@move\nfunc look<S, R>(s: ref/S, n: ref{origin a}/i32) -> R\n" +
            $"    S is Sink<R>\n    R is (ref{{a}}/i32, i32)\n    let m: i32 = 7\n    let k = {function}\n    ()\n    return k{arguments}\n"));

    // PLAN G3450 (SPEC 8.2.3): a value written at a parameter whose whole Type a premise makes another («P»: a Type parameter or a projection) is
    // fitted, chosen and built at that Type, where the caller states the premise (before: no applicable overload for every VALID row).
    [Theory]
    [InlineData("(i32) -> i32", "func (x: i32) -> i32 => x", "func (x: bool) -> i32 => 1")]
    [InlineData("(i32) -> i32", "func (x) => x", "func (x, y) => x")]
    [InlineData("(i32) -> i32", "same", "wide")]
    [InlineData("(i32) -> i32", "kept", "other")]
    [InlineData("Option<i32>", ".Some(1)", ".Some(true)")]
    [InlineData("Option<i32>", ".None", ".Nothing")]
    [InlineData("(i32, bool)", "(1, true)", "(true, 1)")]
    [InlineData("((i32) -> i32, i32)", "(same, 1)", "(wide, 1)")]
    [InlineData("[2 of i32]", "[1, 2]", "[1, 2, 3]")]
    [InlineData("Option<(i32, bool)>", ".Some((1, true))", ".Some((true, 1))")]
    [InlineData("(i32, bool)", "(if flag => (1, true) else => (2, false))", "(if flag => (1, true) else => (false, 2))")]
    public void AnArgumentFitsAParameterAsItsPremiseMakesIt(string type, string value, string wrong)
    {
        foreach (var part in new[] { "T", "S.(Items).Item" })
        {
            Assert.Equal(string.Empty, PremiseRecords(Program(part, value, part + " is " + type)));
            Assert.Equal("NoApplicableOverload_Kd@14", PremiseRecords(Program(part, wrong, part + " is " + type)));
            Assert.Equal("NoApplicableOverload_Kd@14", PremiseRecords(Program(part, value, "()"))); // The caller states no premise.
        }

        string Program(string part, string argument, string premise)
            => "contract Items\n    associate Item\nfunc same(x: i32) -> i32 => x\nfunc wide(x: bool) -> i32 => 1\nfunc take<T, S>(v: «P»)\n    S is Items\n".Replace("«P»", part, StringComparison.Ordinal) +
                $"    {part} is {type}\n    ()\nfunc give<T, S>(flag: bool)\n    S is Items\n    {premise}\n    let kept = func (x: i32) -> i32 => x\n    let other = func (x: bool) -> i32 => 1\n" +
                $"    take<T, S>({argument})\n";
    }

    // PLAN G3450 (SPEC 8.2.3, 15.6.1): a value lent at a parameter that a premise makes a borrow owes the Origin of that borrow, at the argument
    // (before: no applicable overload for the local, whatever it outlives).
    [Theory]
    [InlineData("n", "")]
    [InlineData("n@follow", "")]
    [InlineData("m", "UnsatisfiedOriginRelation_Kd@5")]
    public void ALentArgumentOwesTheOriginOfItsPremise(string argument, string records)
        => Assert.Equal(records, PremiseRecords(
            "func keep<R>(seen: R) -> R => seen@move\nfunc look<R>(n: ref{origin a}/i32) -> R\n    R is ref{a}/i32\n" +
            $"    let m: i32 = 7\n    return keep<R>({argument})\n"));

    // PLAN G3450 (SPEC 8.2.3, 10.2): an argument that has its Type reaches the referent of a parameter through its layers, as where the call writes the Type that the premise names (before: no
    // applicable overload under the name).
    [Theory]
    [InlineData("ref/ref/T", "ref/T", "T", "")]
    [InlineData("ref/ref/T", "ref/T", "Cell", "")]
    [InlineData("ref/uniq/T", "uniq/T", "T", "NoApplicableOverload_Kd@7")]
    [InlineData("ref/uniq/T", "uniq/T", "Cell", "NoApplicableOverload_Kd@7")]
    public void ALayeredArgumentReachesTheTypeThatItsPremiseNames(string given, string parameter, string written, string records)
        => Assert.Equal(records, PremiseRecords($"struct Cell\n    public init() => ()\nfunc see<T>(x: {parameter})\n    ()\nfunc give<T>(z: {given})\n    T is Cell\n    see<{written}>(z)\n"));

    // PLAN G3450 (SPEC 6.3, 8.2.3, 15.3.6): an argument that fits a constructor's parameter only as the premise makes it leaves the constructed Type's Origin a region of the call, which its row bounds: the
    // holder keeps no longer than what it was given (before: no applicable overload for every row). An argument read through its layers gives the innermost `ref`'s Origin
    // (SPEC 10.2): z gives b, which outlives o by the Type of y, and w gives c, which nothing relates to o.
    [Theory]
    [InlineData("(ref{a}/i32, T.(Items).Item)", "(n, (1, true))", "")]
    [InlineData("(ref{a}/i32, T.(Items).Item)", "(m@ref, (1, true))", "UnsatisfiedOriginRelation_Kd@11")]
    [InlineData("ref{a}/T.(Items).Item", "y", "")]
    [InlineData("ref{a}/T.(Items).Item", "z", "")]
    [InlineData("ref{a}/T.(Items).Item", "w", "UnprovenOriginRelation_Kd@11")]
    public void AConstructorKeepsAnArgumentAsItsPremiseMakesIt(string parameter, string argument, string records)
        => Assert.Equal(records, PremiseRecords(
            $"contract Items\n    associate Item\nstruct Keep<T>{{origin a}}\n    T is Items\n    public let kept: {parameter}\n    public init(given: {parameter}) => self.kept = given@move\n" +
            "func f<T>(n: ref{origin o}/i32, y: ref{o}/ref{origin b}/(i32, bool), z: ref{origin e}/ref{b}/(i32, bool), w: ref{e}/ref{origin c}/(i32, bool)) -> Keep<T>{o}\n    T is Items\n    T.(Items).Item is (i32, bool)\n" +
            $"    let m: i32 = 7\n    return Keep<T>.init({argument})\n"));

    // PLAN G3450 (SPEC 15.3.7, 15.6.1): what a call's result owes is read in the form that the caller's premise gives it, a borrow, a parameter or another projection, and is the relation that
    // the callee's own Type owes: the caller has it through an input under either name, or the call has its record, by a function's name, kept in a local, and of a requirement alike.
    [Theory]
    [InlineData("ref{b}/i32", "ref{b}/i32")]
    [InlineData("V", "V")]
    [InlineData("W.(Other).Part", "W.(Other).Part")]
    [InlineData("(V, i32)", "V")]
    public void AResultOwesWhatItsPremiseMakesIt(string type, string part)
    {
        foreach (var call in new[] { "let w = pick<U>(s)", "let g = pick<U>\n    let w = g(s)", "let w = s.look()", "let g = U.look\n    let w = g(s)" })
        {
            Assert.Equal("UnprovenOriginRelation_Kd@" + (13 + call.Count(static x => x == '\n')), PremiseRecords(Program(call, string.Empty)));
            Assert.Equal(string.Empty, PremiseRecords(Program(call, $", h: Option<ref{{static}}/{part}>")));
            Assert.Equal(string.Empty, PremiseRecords(Program(call, ", h: Option<ref{static}/U.(Source).Item>")));
        }

        string Program(string call, string input)
            => "contract Source\n    associate Item\n    func look(self: ref/Self) -> Option<ref{static}/Self.(Source).Item>\ncontract Other\n    associate Part\n" +
                "func pick<T>(t: ref/T) -> Option<ref{static}/T.(Source).Item>\n    T is Source\n    return .None\n" +
                $"func give<U, V, W>(s: ref/U, x: ref{{origin b}}/i32{input})\n    U is Source\n    W is Other\n    U.(Source).Item is {type}\n    {call}\n";
    }

    // PLAN G4058 (SPEC 8.2.3, Compared attributes): two holders that premises make one, over parts («P») whose Origins are not proven equal, are
    // the declaration's one error, and a value of the first keeps its own part (before, its Type took the other's part: an internal error).
    // Where the Origins are stated equal the parts are one Type.
    [Theory]
    [InlineData("(«P», i32)", "(«v», 1)")]
    [InlineData("((«P», i32), i32)", "((«v», 1), 2)")]
    [InlineData("Array<«P»>", "[«v»]")]
    [InlineData("Option<«P»>", ".Some(«v»)")]
    public void AHolderKeepsItsPartOfAnUnprovenOrigin(string holder, string value)
    {
        Assert.Equal("UnprovenConstraint_Kd@3", PremiseRecords(Program(string.Empty, "first")));
        Assert.Equal(string.Empty, PremiseRecords(Program("    a outlives b\n    b outlives a\n", "second")));

        string Program(string relations, string part)
            => $"func give<T, U>(second: ref{{origin b}}/i32, first: ref{{origin a}}/U) -> {Of("ref{a}/U")}\n    T is {Of("ref{a}/U")}\n    T is {Of("ref{b}/i32")}\n{relations}" +
                $"    let k: {Of("ref{a}/U")} = {value.Replace("«v»", part, StringComparison.Ordinal)}\n    return k@move\n";

        string Of(string part) => holder.Replace("«P»", part, StringComparison.Ordinal);
    }

    // SPEC 8.8.2: a conditional conformance's conditions are its scope's premises. Their error is the scope's one record; the
    // conformance's own proof judges the conditions as in a valid view, so its target adds no second record.
    [Theory]
    [InlineData("    Self is Flag when A is Option<B>, A is Array<B>\n", "InvalidConstraint_Kd@4")]
    [InlineData("    Self is Flag when A is Option<B>\n", "")]
    [InlineData("    Self is Flag when A is Option<B>, A is Array<B>\n    Self is Mark when A is Option<B>\n", "InvalidConstraint_Kd@4")]
    public void AConditionsPremiseErrorIsOneRecord(string conformances, string records)
        => Assert.Equal(records, PremiseRecords("contract Flag\ncontract Mark\nstruct Either<A, B>\n" + conformances + "    var value: A\n"));

    // PLAN G2546 (SPEC 8.2.3 Function Item row, 8.8.1): a condition `F is G` over two Function Items, in a view with an identity
    // premise, is judged by their length arguments: constants that differ are Refuted (the conformance does not apply), the caller's
    // two slots unproven; an ordinary record at the use, never an instance the check let through.
    [Theory]
    [InlineData("2", "3>, put<2", "NoApplicableOverload_Kd@21")]
    [InlineData("2", "2>, put<(1 + 1)", "")]
    [InlineData("N", "M>, put<N", "UnprovenConstraint_Kd@21")]
    [InlineData("N", "N>, put<N", "")]
    public void AConditionOverFunctionItemsComparesTheirLengths(string length, string items, string records)
        => Assert.Equal(records, PremiseRecords(
            "func put<length N>(a: uniq/[N of i32]) -> i32 => 0\ncontract Run<A>\n    func run(self: ref/Self, a: uniq/A) -> i32\n" +
            "struct Duo<F, G, A>\n    Self is Run<A> when F is G, G is Callable<(uniq/A) -> i32>\n        public func run(self: ref/Self, a: uniq/A) -> i32 => (self.f)(a)\n" +
            "    public let f: F\n    public let g: G\n    public let z: A\n    public init(f: F, g: G, z: A)\n        self.f = f@move\n        self.g = g@move\n        self.z = z@move\n" +
            "func go<R, A>(r: ref/R, a: uniq/A) -> i32\n    R is Run<A>\n    return r.run(a)\n" +
            $"func g<length N, length M, T>(t: T, a: uniq/[{length} of i32]) -> i32\n    T is i32\n    let z: [{length} of i32] = [{length} of 0]\n" +
            $"    let d = Duo.init(put<{items}>, z@move)\n    return go(d@ref, a)\n" +
            "func m() -> i32\n    var a: [2 of i32] = [1, 2]\n    return g<2, 3, i32>(5, a@uniq)\n"));

    // SPEC 8.8.2, 8.2.3 (G881b C1): a block member's conditions read its conformance's failure as the conformance's own proof does
    // (ReadFailedDeclaration). A premise error keeps the conformance's context, so a use judges the member's conditions as in a valid
    // view and keeps its own record: Refuted, the member is inapplicable (a call); Unknown, unproven (a requirement it implements). A
    // use of a member whose own declaration failed rests on that record.
    [Theory]
    [InlineData(FlagBlock + "func g(e: ref/Either<Option<i32>, i32>) -> i32\n    return e.get()\n", "InvalidConstraint_Kd@4 NoApplicableOverload_Kd@7")]
    [InlineData(FlagBlock, "InvalidConstraint_Kd@4")]
    [InlineData(NameBlock + "    Self is K2\n    var value: A\n    Self is Flag when A is Option<B>, A is Array<B>\n        public func name(self: ref/Self) -> i32 => 1\n", "InvalidConstraint_Kd@7 UnprovenConstraint_Kd@5")]
    [InlineData(NameBlock + "    var value: A\n    Self is Flag when A is Option<B>\n        public func name(self: ref/Self) -> i32 => 1\n    Self is K2 when A is Option<B>\n", "")]
    [InlineData("contract Has1\ncontract Inner\nstruct Box<T>\n    var v: i32\n    Self is Has1 when T is Inner\n        public func m(self: ref/Self, x: Missing) -> i32 => 1\nfunc g<T>(b: ref/Box<T>) -> i32\n    T is Inner\n    return b.m(0)\n", "UnresolvedBinding_Kd@6")]
    public void AConditionalMembersConditionsReadItsConformanceAsItsOwnProof(string source, string records)
        => Assert.Equal(records, PremiseRecords(source));

    // R7-C2e2-2, SPEC 8.2.3: two identity premises of one projection to different complete Types are the table's premise error like
    // any other: one record in the declaration whose premises form it, at its last clause reaching the class (R7-C3 C3d), and none at the
    // clauses' projections or at a use. The forms: a
    // function (the Contract before or after it, two or three premises), a struct, a Contract's own clauses, a requirement the premise
    // `T is D` supplies against a written one, a nested projection, fixed arrays of different lengths, and the projection used in the
    // signature and the body. Each with its valid twin.
    [Theory]
    [InlineData(CE + "func f<T>(v: T)\n    T is C\n    T.(C).E is i32\n    T.(C).E is i32\n    ()\n", "")]
    [InlineData(CE + "func f<T>(v: T)\n    T is C\n    T.(C).E is i32\n    T.(C).E is string\n    ()\n", "InvalidConstraint_Kd@6")]
    [InlineData("func f<T>(v: T)\n    T is C\n    T.(C).E is string\n    T.(C).E is i32\n    ()\n" + CE, "InvalidConstraint_Kd@4")]
    [InlineData(CE + "func f<T>(v: T)\n    T is C\n    T.(C).E is i32\n    T.(C).E is i32\n    T.(C).E is string\n    ()\n", "InvalidConstraint_Kd@7")]
    [InlineData(CE + "struct S<T>\n    T is C\n    T.(C).E is i32\n    T.(C).E is i32\n    var v: T\n", "")]
    [InlineData(CE + "struct S<T>\n    T is C\n    T.(C).E is i32\n    T.(C).E is string\n    var v: T\n", "InvalidConstraint_Kd@6")]
    [InlineData("contract D\n    associate E\n    Self.(D).E is i32\n    Self.(D).E is i32\n", "")]
    [InlineData("contract D\n    associate E\n    Self.(D).E is i32\n    Self.(D).E is string\n", "InvalidConstraint_Kd@4")]
    [InlineData("contract D\n    associate E is i32\nfunc f<T>(v: T)\n    T is D\n    T.(D).E is i32\n    ()\n", "")]
    [InlineData("contract D\n    associate E is i32\nfunc f<T>(v: T)\n    T is D\n    T.(D).E is string\n    ()\n", "InvalidConstraint_Kd@5")]
    [InlineData(CE + "contract D\n    associate F\nfunc f<T>(v: T)\n    T is C\n    T.(C).E is D\n    T.(C).E.(D).F is i32\n    T.(C).E.(D).F is i32\n    ()\n", "")]
    [InlineData(CE + "contract D\n    associate F\nfunc f<T>(v: T)\n    T is C\n    T.(C).E is D\n    T.(C).E.(D).F is i32\n    T.(C).E.(D).F is string\n    ()\n", "InvalidConstraint_Kd@9")]
    [InlineData(CE + "func f<T>(v: T)\n    T is C\n    T.(C).E is [(2 + 2) of i32]\n    T.(C).E is [4 of i32]\n    ()\n", "")]
    [InlineData(CE + "func f<T>(v: T)\n    T is C\n    T.(C).E is [4 of i32]\n    T.(C).E is [5 of i32]\n    ()\n", "InvalidConstraint_Kd@6")]
    [InlineData(CE + "func f<T>(v: T.(C).E) -> i32\n    T is C\n    T.(C).E is i32\n    T.(C).E is i32\n    return v\n", "")]
    [InlineData(CE + "func f<T>(v: T.(C).E) -> i32\n    T is C\n    T.(C).E is i32\n    T.(C).E is string\n    return v\n", "InvalidConstraint_Kd@6")]
    public void AProjectionsPremiseErrorIsOneRecordAtItsDeclaration(string source, string records)
        => Assert.Equal(records, PremiseRecords(source));

    // SPEC 6.3.2, 8.2.3, 8.3.3, 23.1.2 (PLAN G3389): a construction whose qualifier the premises make no structure has no constructor only where
    // they are read whole: over contradictory ones it rests on their record, and over a cut reading on the limit's refusal. One that they make a
    // structure without an `init` member has that structure's own answer: nothing beside its base's failed constructor, or its unproven premise.
    [Theory]
    [InlineData("struct R\n    public let n: i32 = 1\nfunc f<T>(v: ref/T) -> i32\n    T is R\n    return T.init().n\n", "")]
    [InlineData("func f<T>(v: ref/T) -> i32\n    T is i32\n    let x = T.init()\n    return 1\n", "UnresolvedBinding_Kd@3")]
    [InlineData("func f<T>(v: ref/T) -> i32\n    T is i32\n    T is string\n    let x = T.init()\n    return 1\n", "InvalidConstraint_Kd@3")]
    [InlineData(CE + "func f<T>(v: ref/T) -> i32\n    T is C\n    T.(C).E is i32\n    T.(C).E is string\n    let x = T.(C).E.init()\n    return 1\n", "InvalidConstraint_Kd@6")]
    [InlineData(LimChain + "func f<T>(v: ref/T) -> i32\n    T is " + PastLimit + "\n    let x = T.init()\n    return 1\n", "AnalysisLimit_Kd@12")]
    [InlineData("open struct B\n    public init(y: Missing = 1) => ()\nstruct D : B\n    public let n: i32 = 1\nfunc f() -> i32\n    let e = D.init()\n    return 1\n", "UnresolvedBinding_Kd@2")]
    [InlineData("open struct B\n    public init(y: Missing = 1) => ()\nstruct D : B\n    public let n: i32 = 1\nfunc f<T>() -> i32\n    T is D\n    let e = T.init()\n    return 1\n", "UnresolvedBinding_Kd@2")]
    [InlineData("open struct B<Z>\n    public let x: i32\n    public init()\n        Z is Copy\n        self.x = 1\nstruct D<Z> : B<Z>\n    public let n: i32 = 1\nstruct R\n    public let n: i32 = 1\nfunc f() -> i32\n    let e = D<R>.init()\n    return 1\n", "UnprovenConstraint_Kd@11")]
    [InlineData("open struct B<Z>\n    public let x: i32\n    public init()\n        Z is Copy\n        self.x = 1\nstruct D<Z> : B<Z>\n    public let n: i32 = 1\nstruct R\n    public let n: i32 = 1\nfunc f<T>() -> i32\n    T is D<R>\n    let e = T.init()\n    return 1\n", "UnprovenConstraint_Kd@12")]
    public void AConstructionReadsItsQualifiersClassWhole(string source, string records)
        => Assert.Equal(records, PremiseRecords(source));

    // SPEC 8.2.3 (Function row, Refuted), 15.3.4: a per-call Origin belongs to the Function Type that quantifies it. One of a nested Function
    // Type is no difference from an unbound input in its place; the outer signature's own there is (`(U) -> i32`, `(ref/i32) -> i32`). A
    // Function Type nested in one of its own declaration (Fn's) pairs each level's Origins by itself.
    [Theory]
    [InlineData("(U) -> i32", "((ref/i32) -> i32) -> i32", "")]
    [InlineData("(U) -> i32", "(((ref/i32) -> i32) -> i32) -> i32", "")]
    [InlineData("((U) -> i32) -> i32", "(((ref/i32) -> i32) -> i32) -> i32", "")]
    [InlineData("(ref/i32, U) -> i32", "(ref/i32, Option<(ref/i32) -> ref/i32>) -> i32", "")]
    [InlineData("(ref/i32) -> U", "(ref/i32) -> ((ref/i32) -> i32)", "")]
    [InlineData("(U) -> i32", "(ref/i32) -> i32", "InvalidConstraint_Kd@8")]
    [InlineData("((U) -> i32) -> i32", "((ref/i32) -> i32) -> i32", "InvalidConstraint_Kd@8")]
    [InlineData("(U) -> i32", "((ref/i32) -> i32) -> string", "InvalidConstraint_Kd@8")]
    [InlineData("(ref/i32) -> U", "(ref/i32) -> ref/i32", "InvalidConstraint_Kd@8")]
    [InlineData("Fn<Fn<U>.(K).A>.(K).A", "(ref/((ref/i32) -> i32)) -> i32", "")]
    [InlineData("Fn<U>.(K).A", "(ref/((ref/i32) -> i32)) -> i32", "")]
    [InlineData("Fn<Fn<U>.(K).A>.(K).A", "(ref/((ref/i32) -> string)) -> i32", "InvalidConstraint_Kd@8")]
    [InlineData("Fn<Fn<U>.(K).A>.(K).A", "(ref/((ref{static}/i32) -> i32)) -> i32", "InvalidConstraint_Kd@8")]
    public void ANestedFunctionTypeKeepsItsPerCallOrigins(string first, string second, string records)
        => Assert.Equal(records, PremiseRecords("contract K\n    associate A\nstruct Fn<E>\n    Self is K\n    associate K.A is (ref/E) -> i32\n" +
            $"func f<T, U>(x: ref/T)\n    T is {first}\n    T is {second}\n    ()\n"));

    // SPEC 8.2.3 (Projections; PLAN G3452): two premises of one Function Type make the projections at its positions one Type and identify
    // neither their subjects nor their Contract arguments. T read as U returned an i64 as a reference, an access violation in safe code;
    // T.(Q).B is U.(Q).B, and premises whose subjects or arguments differ do not contradict.
    [Theory]
    [InlineData("func f<F, T, U>(f: ref/F, x: T) -> U\n    T is Q\n    U is Q\n    F is (i32) -> T.(Q).B\n    F is (i32) -> U.(Q).B\n    return x@move\n", "TypeMismatch_Kd@16")]
    [InlineData("func f<F, T, U>(f: ref/F, x: T) -> U\n    T is Q\n    U is Q\n    F is (T.(Q).B) -> i32\n    F is (U.(Q).B) -> i32\n    return x@move\n", "TypeMismatch_Kd@16")]
    [InlineData("func f<F, T, U>(f: ref/F, x: T.(Q).B) -> U.(Q).B\n    T is Q\n    U is Q\n    F is (i32) -> T.(Q).B\n    F is (i32) -> U.(Q).B\n    return x@move\n", "")]
    [InlineData("func f<F, K, T, U>(f: ref/F, x: T) -> U\n    K is C2<T>\n    K is C2<U>\n    F is (i32) -> K.(C2<T>).B\n    F is (i32) -> K.(C2<U>).B\n    return x@move\n", "TypeMismatch_Kd@16")]
    [InlineData("struct Pack<F, T, U>\n    T is Q\n    U is Q\n    F is (i32) -> T.(Q).B\n    F is (i32) -> U.(Q).B\n    public func conv(self: ref/Self, x: T) -> U => x@move\n", "TypeMismatch_Kd@16")]
    [InlineData("func f<F, T, U, X>(f: ref/F, x: X) -> i32\n    T is Q\n    U is Q\n    T is Opt<X>\n    U is Arr<X>\n    F is (i32) -> T.(Q).B\n    F is (i32) -> U.(Q).B\n    return 1\n", "")]
    [InlineData("func f<F, T>(f: ref/F) -> i32\n    T is C2<i32>\n    T is C2<string>\n    F is (i32) -> T.(C2<i32>).B\n    F is (i32) -> T.(C2<string>).B\n    return 1\n", "")]
    public void ProjectionsOfAFunctionTypeIdentifyNoSubject(string declaration, string records)
        => Assert.Equal(records, PremiseRecords(
            "contract Q\n    associate B\ncontract C2<X>\n    associate B\nstruct Opt<A>\n    Self is Q\n    associate Q.B is i32\nstruct Arr<A>\n    Self is Q\n    associate Q.B is i32\n" + declaration));

    // The same everyday form as a program: two event sources of one handler give one event Type, so either's event passes for the other's.
    [Fact]
    public void ProjectionsOfAFunctionTypeAreOneTypeAndExecute()
    {
        const string Source =
            """
            contract Source
                associate Event
            struct Clicks
                Self is Source
                associate Source.Event is i32
            struct Names
                Self is Source
                associate Source.Event is i32
            func pass<H, A, B>(handler: ref/H, event: A.(Source).Event) -> B.(Source).Event
                A is Source
                B is Source
                H is (A.(Source).Event) -> ()
                H is (B.(Source).Event) -> ()
                return event@move
            func on(event: i32) -> () => ()
            let handler: (i32) -> () = on
            Console.writeLine("\(pass<(i32) -> (), Clicks, Names>(handler, 4096))")
            ()
            """;
        ScalarEmissionTest.EmitFixture("ProjectionsOfOneFunctionType", Source, "4096\n");
    }

    // SPEC 8.3.2: an open input that may make the conformance's reference the excluded one leaves `is not` unproven, whatever Origins the
    // nested Function Type quantifies.
    [Theory]
    [InlineData("((ref/i32) -> i32) -> i32", "UnprovenConstraint_Kd")]
    [InlineData("((i32) -> i32) -> i32", "UnprovenConstraint_Kd")]
    [InlineData("((ref/i32) -> i32) -> string", "")]
    public void AnOpenInputLeavesANegatedContractReferenceUnproven(string argument, string records)
        => Assert.Equal(records.Length == 0 ? "clean" : "1*" + records, DiagnosticCorpus.RecordProfile("contract C<X>\nstruct S<U>\n    public init() => ()\n    Self is C<(U) -> i32>\n" +
            $"func need<X>()\n    X is not C<{argument}>\n    ()\nfunc f<U>() => need<S<U>>()\n"));

    // PLAN G925 (SPEC 8.1.1, 8.1.2, 8.2.3): the original `s/T` is the pair row's application of `s` to its target, read as every pair
    // layer is: it meets every form by the pair row, its target is a proper part (Cycles), and its conditional slot is an Origin only
    // in its admitted borrow cases. The coverage table's premise rows and the design review's twins, each at its SPEC label: valid
    // accepted, a Proof row's UnprovenConstraint_Kd and a Language row's InvalidConstraint_Kd at the declaration's last premise clause
    // reaching the class (R7-C3 C3d); the forms: the
    // original against a constructed Type, another binder's original, its own binder's application or a projection, directly, in a
    // Function parameter or result (nested too), an annotation, Option and Tuple, and cycles through it.
    [Theory]
    [InlineData("a01v-dir", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/Leaf\n    T is obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("a01v-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is rc\n    T is () -> s/Leaf\n    T is () -> rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("a01v-rev", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> obj/Leaf\n    T is () -> s/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("a01v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> s/Leaf\n    T is () -> obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("a01x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> s/Leaf\n    T is () -> rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is () -> rc/Leaf")]
    [InlineData("a08x-conc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<T>(x: ref/T)\n    T is (obj/Leaf) -> i32\n    T is (obj/Leaf2) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is (obj/Leaf2) -> i32")]
    [InlineData("a08x-rev", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is (obj/Leaf2) -> i32\n    T is (s/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is (s/Leaf) -> i32")]
    [InlineData("a08x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is (s/Leaf) -> i32\n    T is (obj/Leaf2) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is (obj/Leaf2) -> i32")]
    [InlineData("e11v-comp", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T, U>(x: ref/T)\n    s is ref\n    T is (s/A) -> i32\n    T is (s/A) -> U\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("e11v-owner", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    T is (s/A) -> i32\n    T is (Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("e11x-body", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref/A) -> i32\n    s is ref\n    T is (s/A) -> i32\n    T is (ref{static}/Leaf) -> i32\n    return y.v\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (ref{static}/Leaf) -> i32 | UnresolvedBinding_Kd: return y.v")]
    [InlineData("e11x-dir", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is s/A\n    T is ref{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is ref{static}/Leaf")]
    [InlineData("e11x-named", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    T is (s/A) -> i32\n    T is (ref{a}/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (ref{a}/Leaf) -> i32")]
    [InlineData("e11x-quant", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is (s/A) -> i32\n    T is (ref/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is (ref/Leaf) -> i32")]
    [InlineData("e11x-res", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is () -> s/A\n    T is () -> ref{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is () -> ref{static}/Leaf")]
    [InlineData("e11x-rev", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is (ref{static}/Leaf) -> i32\n    T is (s/A) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (s/A) -> i32")]
    [InlineData("e11x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is (s/A) -> i32\n    T is (ref{static}/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (ref{static}/Leaf) -> i32")]
    [InlineData("f04v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    T is () -> s/Leaf\n    T is () -> Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("n-fix-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<T, U>(x: ref/T, y: ref{origin a}/U, z: ref{origin b}/i32)\n    a outlives b\n    b outlives a\n    T is (ref{a}/U) -> i32\n    T is (ref{b}/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("n-fix", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<T, U>(x: ref/T, y: ref{origin a}/U, z: ref{origin b}/i32)\n    T is (ref{a}/U) -> i32\n    T is (ref{b}/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (ref{b}/Leaf) -> i32")]
    [InlineData("n-quant-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<T, U>(x: ref/T)\n    T is (ref/U) -> i32\n    T is (ref/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("n-static", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<T, U>(x: ref/T, y: ref{origin a}/U)\n    T is (ref{a}/U) -> i32\n    T is (ref{static}/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (ref{static}/Leaf) -> i32")]
    [InlineData("t-ann-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    T is s{a}/A\n    T is ref{a}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-ann-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    T is s/A\n    T is s{a}/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is s{a}/A")]
    [InlineData("t-nest-app", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is ((s/Leaf) -> i32) -> i32\n    T is ((obj/Leaf) -> i32) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-nest-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is ((s/A) -> i32) -> i32\n    T is ((rc/Leaf) -> i32) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is ((rc/Leaf) -> i32) -> i32")]
    [InlineData("t-nest-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is ((s/A) -> i32) -> i32\n    T is ((obj/Leaf) -> i32) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-nest-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is ((s/A) -> i32) -> i32\n    T is ((ref{static}/Leaf) -> i32) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is ((ref{static}/Leaf) -> i32) -> i32")]
    [InlineData("t-owner-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    T is s/A\n    T is Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-par-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is (s/A) -> i32\n    T is (obj/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-res-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> s/A\n    T is () -> rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is () -> rc/Leaf")]
    [InlineData("t-res-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> s/A\n    T is () -> obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-two-dis", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj\n    r is rc\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is r/B")]
    [InlineData("t-two-fnobj", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj\n    r is obj\n    T is (s/A) -> i32\n    T is (r/B) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-two-fnref", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is ref\n    r is ref\n    T is (s/A) -> i32\n    T is (r/B) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (r/B) -> i32")]
    [InlineData("t-two-obj", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj\n    r is obj\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t-two-ref", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is ref\n    r is ref\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is r/B")]
    [InlineData("t-two-vary", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is ref or uniq\n    r is ref\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is r/B")]
    [InlineData("w-cyc-fn", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is (s/A) -> i32\n    A is Option<T>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is Option<T>")]
    [InlineData("w-cyc-np", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<T, U>(x: ref/T, y: ref{origin a}/U)\n    T is ref{a}/U\n    U is Option<T>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: U is Option<T>")]
    [InlineData("w-cyc-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner or ref\n    T is s/A\n    A is Option<T>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is Option<T>")]
    [InlineData("w-cyc-rev", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    A is Option<T>\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is s/A")]
    [InlineData("w-cyc-self", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is s/A\n    A is T\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is T")]
    [InlineData("w-cyc-selfown", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner or ref\n    T is s/A\n    A is T\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: A is T")]
    [InlineData("w-cyc-selfowner", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    T is s/A\n    A is T\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("w-cyc-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is s/A\n    A is Option<i32>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("w-cyc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is s/A\n    A is Option<T>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is Option<T>")]
    [InlineData("z-all", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    T is s/A\n    T is obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is obj/Leaf")]
    [InlineData("z-objrc-fn", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is (s/A) -> i32\n    T is (rc/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is (rc/Leaf) -> i32")]
    [InlineData("z-objrc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    T is rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is rc/Leaf")]
    [InlineData("z-objv", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    T is obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("z-vary", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref or uniq\n    T is s/A\n    T is ref{a}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is ref{a}/Leaf")]
    // An emptied pair binder (SPEC 8.3.4: an empty admitted set is Error, one record at the declaration): an identity class whose meet
    // reads its admitted set rests on that record (23.1.2, F's C2/C3 rulings 332, 333), so the clause adds none; each twin without the
    // emptying clause records at its clause (the `t` rows; z-objrc, t-two-obj and r-two-own are the twins of p4-orig-rc, p4-two-obj
    // and p4-two-own).
    [InlineData("p4-empty", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    s is ref\n    T is s/A\n    A is T\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T)")]
    [InlineData("p4-emptyt", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    A is T\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is T")] // p4-empty's twin without the emptying clause (F's C2/C3 ruling 332)
    [InlineData("p4-meet", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    s is ref\n    T is s/A\n    T is Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T)")]
    [InlineData("p4-meett", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    T is Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is Leaf")] // p4-meet's twin without the emptying clause (F's C2/C3 ruling 332)
    [InlineData("p4-orig-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    s is ref\n    T is s/A\n    T is rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T)")]
    [InlineData("p4-app", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    s is ref\n    T is s/Leaf\n    T is Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T) | MissingOriginBinding_Kd: T is s/Leaf")] // Q-1780: under an empty set each Semantics is a case (SPEC 8.15.2), so `ref` asks its Origin
    [InlineData("p4-appt", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/Leaf\n    T is Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is Leaf")] // p4-app's twin without the emptying clause (F's C2/C3 ruling 332)
    [InlineData("p4-app-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    s is ref\n    T is s/Leaf\n    T is rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T) | MissingOriginBinding_Kd: T is s/Leaf")] // Q-1780: under an empty set each Semantics is a case (SPEC 8.15.2), so `ref` asks its Origin
    [InlineData("p4-app-rct", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/Leaf\n    T is rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is rc/Leaf")] // p4-app-rc's twin without the emptying clause (F's C2/C3 ruling 332)
    [InlineData("p4-only", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    s is ref\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T)")]
    [InlineData("p4-noncyc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    s is ref\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T)")]
    [InlineData("p4-two-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner or obj\n    r is obj\n    r is rc\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, r/B, T>(x: ref/T)")]
    [InlineData("p4-two-own-rev", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner or obj\n    r is obj\n    r is rc\n    T is r/B\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, r/B, T>(x: ref/T)")]
    [InlineData("p4-two-own-revt", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner or obj\n    r is obj\n    T is r/B\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is s/A")] // p4-two-own-rev's twin without the emptying clause (F's C2/C3 ruling 332)
    [InlineData("p4-two-obj", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj\n    r is obj\n    r is rc\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, r/B, T>(x: ref/T)")]
    [InlineData("p4-two-app", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner or obj\n    r is obj\n    r is rc\n    T is s/Leaf\n    T is r/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, r/B, T>(x: ref/T) | MissingOriginBinding_Kd: T is r/Leaf")] // Q-1780: under an empty set each Semantics is a case (SPEC 8.15.2), so `ref` asks its Origin
    [InlineData("p4-two-appt", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner or obj\n    r is obj\n    T is s/Leaf\n    T is r/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is r/Leaf")] // p4-two-app's twin without the emptying clause (F's C2/C3 ruling 332)
    [InlineData("p4-two-ownown-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner\n    r is owner\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("p4-two-ownown-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner\n    r is owner\n    T is s/A\n    T is r/B\n    A is Leaf\n    B is Leaf2\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: B is Leaf2")]
    [InlineData("pf-e11x-dir", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-e11x-res", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is () -> s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-e11x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is (s/A) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-w-cyc-fn", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is (s/A) -> i32\n    A is Option<Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-w-cyc-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner or ref\n    T is s/A\n    A is Option<Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-z-all", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-z-objrc-fn", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is (s/A) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-z-objrc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("pf-z-vary", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref or uniq\n    T is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-app-mix", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj or ref\n    T is (s/Leaf) -> i32\n    T is (obj/Leaf) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (obj/Leaf) -> i32")]
    [InlineData("r-app-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    T is s/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-app-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    T is s/Leaf2\n    A is Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is Leaf")]
    [InlineData("r-nom-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is Option<s/A>\n    T is Option<obj/Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-nom-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is Option<s/A>\n    T is Option<rc/Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is Option<rc/Leaf>")]
    [InlineData("r-nres-quant", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is () -> ((s/A) -> i32)\n    T is () -> ((ref/Leaf) -> i32)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is () -> ((ref/Leaf) -> i32)")]
    [InlineData("r-nres-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> (() -> s/A)\n    T is () -> (() -> rc/Leaf)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is () -> (() -> rc/Leaf)")]
    [InlineData("r-nres-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> (() -> s/A)\n    T is () -> (() -> obj/Leaf)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-nres-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is () -> (() -> s/A)\n    T is () -> (() -> ref{static}/Leaf)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is () -> (() -> ref{static}/Leaf)")]
    [InlineData("r-nresp-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is () -> ((s/A) -> i32)\n    T is () -> ((obj/Leaf) -> i32)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-nresp-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is () -> ((s/A) -> i32)\n    T is () -> ((ref{static}/Leaf) -> i32)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is () -> ((ref{static}/Leaf) -> i32)")]
    [InlineData("r-own-ref-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is owner\n    T is s/A\n    T is ref{a}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func f<s/A, T>(x: ref/T, y: ref{origin a}/i32)")]
    [InlineData("r-proj-cyc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    A is Source\n    T is s/A\n    A.(Source).Element is T\n    A.(Source).Element is A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A.(Source).Element is A")]
    // R7-C6 b (PLAN G202; the Middle's consent, BOARD 11-29 03:10): a projection's receiver `A` is the abstract Type the projection is of
    // (SPEC 8.2.3), no standalone value-Type use (8.1.1), so it has no role record and the Language record stands alone. Twins: g1, a
    // standalone `Option<A>` under `s is obj`, keeps its role record; g2, without the invalid clause, is valid.
    [InlineData("r-proj-head", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    A is Source\n    T is s/A\n    T is A.(Source).Element\n    A.(Source).Element is rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A.(Source).Element is rc/Leaf")]
    [InlineData("r-proj-head-g1", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    A is Source\n    T is s/A\n    T is A.(Source).Element\n    A.(Source).Element is rc/Leaf\n    let v: Option<A> = .None\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A.(Source).Element is rc/Leaf | UnprovenConstraint_Kd: let v: Option<A> = .None")]
    [InlineData("r-proj-head-g2", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    A is Source\n    T is s/A\n    T is A.(Source).Element\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-proj-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    A is Source\n    T is s/A\n    A.(Source).Element is T\n    A.(Source).Element is A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-proj-ownref", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is owner or ref\n    A is Source\n    T is s/A\n    A.(Source).Element is T\n    A.(Source).Element is A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: A.(Source).Element is A")]
    [InlineData("r-proj-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    A is Source\n    T is s/A\n    A.(Source).Element is T\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-tup-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is (s/A, i32)\n    T is (ref{static}/Leaf, i32)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is (ref{static}/Leaf, i32)")]
    [InlineData("r-two-dis2", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj or rc\n    r is arc\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is r/B")]
    [InlineData("r-two-eq", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj or rc\n    r is obj or rc\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is r/B")]
    [InlineData("r-two-fndis", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj\n    r is rc\n    T is (s/A) -> i32\n    T is (r/B) -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is (r/B) -> i32")]
    [InlineData("r-two-fnovl", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj or rc\n    r is rc\n    T is () -> s/A\n    T is () -> r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is () -> r/B")]
    [InlineData("r-two-ovl", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj or rc\n    r is rc or arc\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is r/B")]
    [InlineData("r-two-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is owner or obj\n    r is obj\n    T is s/A\n    T is r/B\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is r/B")]
    [InlineData("r-two-same-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is obj\n    r is obj\n    T is s/A\n    T is r/B\n    A is Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("r-uniq-x", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is uniq\n    T is s/A\n    T is ref{a}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is ref{a}/Leaf")]
    [InlineData("o-conf-owner", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    T is s/A\n    T is rc/Leaf\n    A is obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is obj/Leaf")]
    [InlineData("o-cyc-owner", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    T is s/A\n    A is Option<T>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is Option<T>")]
    // PLAN G925, C-365 C3 M1 (the Middle's consent rows, each at its SPEC label): N11's forms outside a Function position: an annotated slot is active only in the admitted borrow cases (8.1.2).
    [InlineData("n11-h1v-top-inact", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is obj\n    T is s{a}/Leaf\n    T is s{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("n11-h2v-top-inact-obj", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is obj\n    T is s{a}/Leaf\n    T is obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("n11-h1x-top-act", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    T is s{a}/Leaf\n    T is s{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is s{static}/Leaf")]
    [InlineData("n11-h2x-top-act-ref", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    T is s{a}/Leaf\n    T is ref{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is ref{static}/Leaf")]
    [InlineData("nb1-opt-inact", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is obj\n    T is Option<s{a}/Leaf>\n    T is Option<s{static}/Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("nb1x-opt-act", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    T is Option<s{a}/Leaf>\n    T is Option<s{static}/Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is Option<s{static}/Leaf>")]
    [InlineData("nb3-mixed", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is obj or ref\n    T is s{a}/Leaf\n    T is s{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is s{static}/Leaf")]
    [InlineData("nb4-objref", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is objref\n    T is s{a}/Leaf\n    T is s{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is s{static}/Leaf")]
    [InlineData("nb5-objrc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is obj or rc\n    T is s{a}/Leaf\n    T is s{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("nb8-tuple-inact", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T, y: ref{origin a}/i32)\n    s is obj\n    T is (s{a}/Leaf, i32)\n    T is (obj/Leaf, i32)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    // PLAN G925, C-365 C3 M2 (the Middle's consent rows, each at its SPEC label): the original in a projection binding, a nested pair and a generic argument (8.1.1: the original carries the outer Origin o).
    [InlineData("oc1p-proj-ref", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    A is Source\n    A.(Source).Element is s/A\n    A.(Source).Element is ref{static}/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: A.(Source).Element is ref{static}/Leaf")]
    // R7-C6 b (the Middle's consent, BOARD 11-29 03:10): the receiver `A` has no role record (SPEC 8.1.1, 8.2.3), as r-proj-head; g1 and g2 as there.
    [InlineData("oc1x-proj-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    A is Source\n    A.(Source).Element is s/A\n    A.(Source).Element is rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A.(Source).Element is rc/Leaf")]
    [InlineData("oc1x-proj-rc-g1", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    A is Source\n    A.(Source).Element is s/A\n    A.(Source).Element is rc/Leaf\n    let v: Option<A> = .None\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A.(Source).Element is rc/Leaf | UnprovenConstraint_Kd: let v: Option<A> = .None")]
    [InlineData("oc1x-proj-rc-g2", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Source\n    associate Element\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    A is Source\n    A.(Source).Element is s/A\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("oc2-nest-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    r is obj\n    A is r/B\n    T is s{a}/A\n    T is ref{a}/(obj/Leaf)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("oc2x-nest-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T, y: ref{origin a}/i32)\n    s is ref\n    r is obj\n    A is r/B\n    T is s{a}/A\n    T is ref{a}/(rc/Leaf)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is ref{a}/(rc/Leaf)")]
    [InlineData("oc2p-nest-o", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, r/B, T>(x: ref/T)\n    s is ref\n    r is obj\n    A is r/B\n    T is s/A\n    T is ref{static}/(obj/Leaf)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is ref{static}/(obj/Leaf)")]
    [InlineData("oc3-gen-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Box<X>\n    public var n: i32\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is Box<s/A>\n    T is Box<obj/Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("oc3x-gen-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Box<X>\n    public var n: i32\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is Box<s/A>\n    T is Box<rc/Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is Box<rc/Leaf>")]
    [InlineData("oc3p-gen-ref", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Box<X>\n    public var n: i32\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is Box<s/A>\n    T is Box<ref{static}/Leaf>\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is Box<ref{static}/Leaf>")]
    // PLAN G925, C-365 C3 M3 (the Middle's consent rows, each at its SPEC label): the original against a primitive, a Function Type, a Tuple cycle, a fixed array and transitively (8.2.3 Structure, Cycles).
    [InlineData("id1-prim", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    T is i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is i32")]
    [InlineData("id1v-prim-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner\n    T is s/A\n    T is i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("id1p-prim-mix", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner or obj\n    T is s/A\n    T is i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: T is i32")]
    [InlineData("id2-fn", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is s/A\n    T is () -> i32\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is () -> i32")]
    [InlineData("id3-tup-cyc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is ref\n    T is s/A\n    A is (T, i32)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is (T, i32)")]
    [InlineData("id3o-tup-cyc-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is owner or ref\n    T is s/A\n    A is (T, i32)\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: A is (T, i32)")]
    [InlineData("id4-arr", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is [2 of s/A]\n    T is [2 of obj/Leaf]\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("id4x-arr", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T>(x: ref/T)\n    s is obj\n    T is [2 of s/A]\n    T is [2 of rc/Leaf]\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: T is [2 of rc/Leaf]")]
    [InlineData("id5-trans", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T, U>(x: ref/T)\n    s is obj\n    T is s/A\n    U is T\n    U is obj/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("id5x-trans", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc f<s/A, T, U>(x: ref/T)\n    s is obj\n    T is s/A\n    U is T\n    U is rc/Leaf\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: U is rc/Leaf")]
    // PLAN G925, C-365 C3 M4 (the Middle's consent rows, each at its SPEC label): queries through the original, valid and their invalid twins (8.2.3, 8.3.2: a required query succeeds only when Proven).
    [InlineData("id8-ann-v-q", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A>(y: ref{origin a}/i32)\n    s is ref\n    A is Leaf\n    needId<s{a}/A, ref{a}/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("x7v-qann-aa", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>(y: ref{origin a}/i32)\n    s is ref\n    A is Leaf\n    needId<s{a}/A, ref{a}/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("x7-qann-ab", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>(y: ref{origin a}/i32, z: ref{origin b}/i32)\n    s is ref\n    A is Leaf\n    needId<s{a}/A, ref{b}/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: needId<s{a}/A, ref{b}/Leaf>()")]
    [InlineData("oc4-genq-v", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nstruct Box<X>\n    public var n: i32\nfunc g<s/A>()\n    s is obj\n    A is Leaf\n    needId<Box<s/A>, Box<obj/Leaf>>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("oc4x-genq-same", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nstruct Box<X>\n    public var n: i32\nfunc g<s/A>()\n    s is obj\n    A is Leaf\n    needDiff<Box<s/A>, Box<obj/Leaf>>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needDiff<Box<s/A>, Box<obj/Leaf>>()")]
    [InlineData("x1-qs-noA", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>()\n    s is obj\n    needId<s/A, obj/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: needId<s/A, obj/Leaf>()")]
    [InlineData("x2-qs-A2", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>()\n    s is obj\n    A is Leaf2\n    needId<s/A, obj/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needId<s/A, obj/Leaf>()")]
    [InlineData("x3-qs-mix", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>()\n    s is obj or rc\n    A is Leaf\n    needId<s/A, obj/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: needId<s/A, obj/Leaf>()")]
    [InlineData("x4-qs-own", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>()\n    s is owner\n    A is Leaf\n    needId<s/A, Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("x5-qs-ownobj", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>()\n    s is owner\n    A is Leaf\n    needId<s/A, obj/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needId<s/A, obj/Leaf>()")] // c2-4b: s/A is A (s is owner), A is Leaf, and Leaf is not obj/Leaf (disjoint outer Semantics), so the requirement is refuted at selection (8.2.3, 10.1)
    [InlineData("x11-qs-owner-noA", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>()\n    s is owner\n    needId<s/A, Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: needId<s/A, Leaf>()")]
    [InlineData("x6-qbox-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nstruct Box<X>\n    public var n: i32\nfunc g<s/A>()\n    s is obj\n    A is Leaf\n    needId<Box<s/A>, Box<rc/Leaf>>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needId<Box<s/A>, Box<rc/Leaf>>()")]
    [InlineData("x9-qfn-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A>()\n    s is obj\n    A is Leaf\n    needId<(s/A) -> i32, (rc/Leaf) -> i32>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needId<(s/A) -> i32, (rc/Leaf) -> i32>()")]
    [InlineData("x12-conv-pos", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Conv<X>\nfunc needNotConv<V, X>(v: ref/V)\n    V is not Conv<X>\n    ()\nfunc needConv<V, X>(v: ref/V)\n    V is Conv<X>\n    ()\nstruct L\n    Self is Conv<(obj/Leaf) -> i32>\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc g<s/A>(x: ref/L)\n    s is obj\n    A is Leaf\n    needConv<L, (s/A) -> i32>(x)\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("x12x-conv-pos-noA", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Conv<X>\nfunc needNotConv<V, X>(v: ref/V)\n    V is not Conv<X>\n    ()\nfunc needConv<V, X>(v: ref/V)\n    V is Conv<X>\n    ()\nstruct L\n    Self is Conv<(obj/Leaf) -> i32>\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc g<s/A>(x: ref/L)\n    s is obj\n    needConv<L, (s/A) -> i32>(x)\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: needConv<L, (s/A) -> i32>(x)")]
    [InlineData("x13-use-T", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A, T>()\n    s is obj\n    T is () -> s/Leaf\n    T is () -> obj/Leaf\n    needId<T, () -> obj/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("x13x-use-T-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A, T>()\n    s is obj\n    T is () -> s/Leaf\n    T is () -> obj/Leaf\n    needId<T, () -> rc/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needId<T, () -> rc/Leaf>()")] // c2-4a: T is `() -> obj/Leaf`, so the requirement is refuted at selection (8.2.3, 10.1)
    [InlineData("x14-use-T-app", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A, T>()\n    s is obj\n    T is () -> obj/Leaf\n    needId<T, () -> s/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("x14x-use-T-app-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc g<s/A, T>()\n    s is obj\n    T is () -> rc/Leaf\n    needId<T, () -> s/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needId<T, () -> s/Leaf>()")]
    [InlineData("x15-trans-q", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A, T, U>()\n    s is obj\n    A is Leaf\n    T is s/A\n    U is obj/Leaf\n    needId<T, U>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("x15x-trans-q-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A, T, U>()\n    s is obj\n    A is Leaf\n    T is s/A\n    U is rc/Leaf\n    needId<T, U>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needId<T, U>()")]
    [InlineData("x15nx-trans-neg-same", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A, T, U>()\n    s is obj\n    A is Leaf\n    T is s/A\n    U is obj/Leaf\n    needDiff<T, U>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "NoApplicableOverload_Kd: needDiff<T, U>()")]
    [InlineData("x16-ref-o-q", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A, T, U>()\n    s is ref\n    A is Leaf\n    T is s/A\n    U is ref{static}/Leaf\n    needId<T, U>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "UnprovenConstraint_Kd: needId<T, U>()")]
    // PLAN G925, C-365 C3 M5 (the Middle's consent rows, each at its SPEC label): an empty admitted set read by a query or a Contract argument: 8.3.4's Error at the declaration, whatever the query.
    [InlineData("ea1-negq", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A>()\n    s is obj\n    s is ref\n    needDiff<s/A, obj/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func g<s/A>()")]
    [InlineData("ea2-negq-rc", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A>()\n    s is obj\n    s is ref\n    needDiff<s/A, rc/Leaf>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func g<s/A>()")]
    [InlineData("ea5-conv", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\ncontract Conv<X>\nfunc needNotConv<V, X>(v: ref/V)\n    V is not Conv<X>\n    ()\nfunc needConv<V, X>(v: ref/V)\n    V is Conv<X>\n    ()\nstruct H<X>\n    Self is Conv<X>\n    public var n: i32\nfunc g<s/A>(x: ref/H<s/Leaf>)\n    s is obj\n    s is ref\n    needNotConv<H<s/Leaf>, obj/Leaf>(x)\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func g<s/A>(x: ref/H<s/Leaf>) | MissingOriginBinding_Kd: needNotConv<H<s/Leaf>, obj/Leaf>(x)")] // Q-1780: under an empty set each Semantics is a case (SPEC 8.15.2), so `ref` asks its Origin; omitted in the input it is the input's own
    [InlineData("ea9-posq", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A>()\n    s is obj\n    s is ref\n    needId<(s/A) -> i32, (obj/Leaf) -> i32>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func g<s/A>()")]
    [InlineData("ea11-alone-q", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nstruct Leaf2\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc needId<X, Y>()\n    X is Y\n    ()\nfunc needDiff<X, Y>()\n    X is not Y\n    ()\nfunc g<s/A>()\n    s is obj\n    s is ref\n    needDiff<i32, bool>()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "InvalidConstraint_Kd: func g<s/A>()")]
    // PLAN G925, C-365 C3 M6 (the Middle's consent rows, each at its SPEC label): C-365 C1 (a): valid: a pair layer's application is read as its one Type in a body fit too (PLAN G1696).
    [InlineData("c3-call-obj", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc h<s/A, T>(x: ref/T) -> i32\n    s is obj\n    T is () -> s/Leaf\n    T is () -> obj/Leaf\n    let o: obj/Leaf = x()\n    return o.v\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")] // V
    [InlineData("c5-one-app-obj", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc h<s/A, T>(x: ref/T) -> i32\n    s is obj\n    T is () -> s/Leaf\n    let o: obj/Leaf = x()\n    return o.v\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")] // V
    [InlineData("bf1-app-fit", "struct Leaf\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc h<s/A>(x: s/Leaf) -> i32\n    s is obj\n    let o: obj/Leaf = x@move\n    return o.v\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")] // V
    public void AnOriginalMeetsAsItsPairApplication(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G925]", program, records);

    internal static string PremiseRecords(string source)
        => string.Join(' ', DiagnosticCorpus.Check(source, "Library").Diagnostics
            .Select(x => $"{x.Code}@{source[..x.Span!.Value.Start].Count(static c => c == '\n') + 1}").Order(StringComparer.Ordinal));
}
