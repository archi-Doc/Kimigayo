// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.5.4: an application for every Origin, `{_}` or `{origin x}` on the projection chain of a Constraint's subject.
public partial class AssociatedOriginBindingTest
{
    private const string Cell = "contract Cell\n    associate G{origin a} for uniq{a}/Self\n    func lock(self: uniq/Self) -> Self.G{self}\n    func wipe(self: uniq/Self) -> ()\n";

    private const string Slot = "contract Slot<E>\n    func get(self: ref/Self) -> E\nstruct Gd<T is Copy>\n    Self is Slot<T>\n    let v: T\n    public init(v: T) => self.v = v\n    public func get(self: ref/Self) -> T => self.v\n";

    private const string Two = "contract Two\n    associate H{origin a, origin b}\n    func pick(self: ref/Self, x: ref/i32) -> Self.H{self, x}\ncontract Fam\n    associate F{origin a} for uniq{a}/Self\n    associate N\n    func in(self: uniq/Self) -> Self.F{self}\n";

    // The box gives what it holds (`Kept`), a borrow of itself (`Lent`), or a number, each as such and by a Slot (`*S`).
    private const string Kept = "struct Kept {origin x}\n    Self is Cell\n    associate Cell.G{_} is ref{x}/i32\n    let d: ref{x}/i32\n    public init(d: ref{x}/i32) => self.d = d\n    public func lock(self: uniq/Self) -> ref{x}/i32 => self.d\n    public func wipe(self: uniq/Self) -> () => ()\n";

    private const string Lent = "struct Lent\n    Self is Cell\n    associate Cell.G{origin a} is ref{a}/i32\n    var d: Array<i32>\n    public init() => self.d = [41, 42]\n    public func lock(self: uniq/Self) -> ref{self}/i32 => self.d[0]@ref\n    public func wipe(self: uniq/Self) -> () => self.d = []\n";

    private const string LentS = "struct LentS\n    Self is Cell\n    associate Cell.G{origin a} is Gd<ref{a}/i32>\n    var d: Array<i32>\n    public init() => self.d = [41, 42]\n    public func lock(self: uniq/Self) -> Gd<ref{self}/i32> => Gd.init(self.d[0]@ref)\n    public func wipe(self: uniq/Self) -> () => self.d = []\n";

    private const string KeptS = "struct KeptS {origin x}\n    Self is Cell\n    associate Cell.G{_} is Gd<ref{x}/i32>\n    let d: ref{x}/i32\n    public init(d: ref{x}/i32) => self.d = d\n    public func lock(self: uniq/Self) -> Gd<ref{x}/i32> => Gd.init(self.d)\n    public func wipe(self: uniq/Self) -> () => ()\n";

    private const string Number = "struct Number\n    Self is Cell\n    associate Cell.G{_} is Gd<i32>\n    public init() => ()\n    public func lock(self: uniq/Self) -> Gd<i32> => Gd.init(7)\n    public func wipe(self: uniq/Self) -> () => ()\n";

    private const string First = "func first<M is Cell, S>(m: uniq/M) -> S\n    M.(Cell).G{_} is S\n    return m.lock()\n";

    private const string FirstS = "func first<M is Cell, S>(m: uniq/M) -> S\n    M.(Cell).G{_} is Slot<S>\n    return m.lock().get()\n";

    private const string Inner = "func inner<M is Cell>(m: uniq/M) -> i32\n    M.(Cell).G{_} is Slot<i32>\n    return m.lock().get()\n";

    private const string SetFirst = "func setFirst<C is UniqIterable, E>(c: uniq/C, e: E)\n    C.(UniqIterable).IteratorType{_} is Iterator\n    C.(UniqIterable).IteratorType{origin x}.(Iterator).Item is uniq{x}/E\n    var i = c.iterateUniq()\n    match i.next()\n        .Some(let v) => v@follow = e@move\n        .None => ()\n";

    // Each entry is `_` or `origin x`, an Origin of its own; a name is visible in its clause alone, hides none, and the rest of the clause uses it.
    [Theory]
    [InlineData("M.(Cell).G{_} is Slot<i32>", "")]
    [InlineData("M.G{_} is Slot<i32> and Copy", "")]
    [InlineData("M.(Cell).G{_} is not Copy", "")]
    [InlineData("M.(Cell).G{_} is Slot<i32> or Copy", "")]
    [InlineData("M.(Cell).G{origin y} is Slot<ref{y}/i32>\n    M.(Cell).G{origin y} is Copy and Slot<ref{y}/i32>", "")]
    [InlineData("T.(Two).H{_, origin y} is ref{y}/i32", "")]
    [InlineData("F.(Fam).F{_} is Fam\n    F.(Fam).F{_}.(Fam).F{_} is Slot<i32>\n    F.(Fam).F{origin y}.(Fam).F{y} is Slot<i32>", "")]
    [InlineData("F.(Fam).F{_} is Fam\n    F.(Fam).F{origin y}.(Fam).N is ref{y}/i32", "")]
    [InlineData("F.(Fam).F{_} is Fam\n    F.(Fam).F{_}.(Fam).F{f} is Slot<i32>", "InvalidOriginBinding_Kd F.(Fam).F{_}.(Fam).F{f}")]
    [InlineData("M.(Cell).G{origin y} is Slot<i32>", "InvalidOriginBinding_Kd y")]
    [InlineData("T.(Two).H{origin y, origin z} is ref{y}/i32", "InvalidOriginBinding_Kd z")]
    [InlineData("T.(Two).H{_, x} is Copy", "InvalidOriginBinding_Kd T.(Two).H{_, x}")]
    [InlineData("M.(Cell).G{_, _} is Copy", "InvalidOriginBinding_Kd M.(Cell).G{_, _}")]
    [InlineData("F.(Fam).N{_} is Copy", "InvalidOriginBinding_Kd F.(Fam).N{_}")]
    [InlineData("M{_}.(Cell).G{_} is Copy", "InvalidOriginBinding_Kd M{_}")]
    [InlineData("M{origin y}.(Cell).G{y} is Copy", "InvalidOriginBinding_Kd M{origin y}")]
    [InlineData("M.(Cell).G{a: origin y} is ref{y}/i32", "InvalidOriginBinding_Kd M.(Cell).G{a: origin y}")]
    [InlineData("M.(Cell).G{origin x} is Slot<ref{x}/i32>", "DuplicateBinding_Kd x, first declaration")]
    [InlineData("F.(Fam).F{_} is Fam\n    F.(Fam).F{origin y}.(Fam).F{origin y} is Slot<ref{y}/i32>", "DuplicateBinding_Kd y, first declaration")]
    [InlineData("M.(Cell).G{origin y} is Slot<ref{y}/i32>\n    M.(Cell).G{m} is Slot<ref{y}/i32>", "MissingOriginBinding_Kd y")]
    [InlineData("M.(Cell).G{m} is Slot<M.(Cell).G{origin y}>", "InvalidOriginBinding_Kd y")]
    [InlineData("M.(Cell).G{m} is Slot<M.(Cell).G{_}>", "ExpectedSyntax_Kd _")]
    [InlineData("M.(Cell).G{_} is i32\n    M.(Cell).G{_} is bool", "InvalidConstraint_Kd M.(Cell).G{_} is bool")]
    [InlineData("M.(Cell).G{_} is i32\n    M.(Cell).G{m} is bool", "InvalidConstraint_Kd M.(Cell).G{m} is bool")]
    public void AConstraintsSubjectStandsForEveryOrigin(string clauses, string records)
        => Assert.Equal(records, Unplaced(Cell + Slot + Two + $"func f<M is Cell, T is Two, F is Fam>(m: uniq/M, t: ref/T, f: uniq/F, x: ref/i32)\n    {clauses}\n    m.wipe()\n"));

    // The same in each declaration that has Constraints; in a Contract, a clause on its own family is its `associate` line.
    [Theory]
    [InlineData("struct W<M is Cell>\n    M.(Cell).G{_} is Slot<i32>\n    var m: M\n    public init(m: M) => self.m = m@move\n    public func get(self: uniq/Self) -> i32 => self.m.lock().get()\n")]
    [InlineData("contract Num\n    func num(self: uniq/Self) -> i32\nstruct W<M is Cell>\n    var m: M\n    public init(m: M) => self.m = m@move\n    Self is Num when M.(Cell).G{origin y} is Slot<ref{y}/i32>\n        public func num(self: uniq/Self) -> i32 => self.m.lock().get()@follow\n")]
    [InlineData("contract Of<M is Cell>\n    M.(Cell).G{_} is Slot<i32>\n    func num(self: ref/Self, m: uniq/M) -> i32\n")]
    [InlineData("contract Nc<E>: Cell\n    Self.(Cell).G{_} is Slot<E>\nfunc f<M is Nc<i32>>(m: uniq/M) -> i32 => m.lock().get()\n")]
    [InlineData("func f<M is Cell>(m: uniq/M) -> i32\n    M.(Cell).G{_} is Slot<i32>\n    func in<N is Cell>(n: uniq/N) -> i32\n        N.(Cell).G{_} is Slot<i32>\n        return n.lock().get()\n    let g = func [] (k: uniq/M) -> i32 => k.lock().get()\n    return in(m) + g(m)\n")]
    [InlineData("struct Held {origin a}\n    let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func read(self: ref/Self) -> i32 => self.v@follow\nfunc f<M is Cell>(m: uniq/M) -> i32\n    M.(Cell).G{origin y} is Held{y}\n    return m.lock().read()\n")]
    public void EachDeclarationReadsTheClauseAtEachApplication(string source)
    {
        var c = MinimalEmissionTest.Analyze(Cell + Slot + source + "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    // Whoever uses the declaration proves the clause at Origins of which only the family's formation is known: no Origin of the use takes one as its value,
    // one that holds no Loan neither. A premise proves it where it speaks of every Origin itself.
    [Theory]
    [InlineData(Kept + First, "first<Kept{k}, ref{k}/i32>(Kept.init(n@ref)@uniq)", "")]
    [InlineData(KeptS + FirstS, "first<KeptS{k}, ref{k}/i32>(KeptS.init(n@ref)@uniq)", "")]
    [InlineData(Lent + First, "first<Lent, ref{k}/i32>(Lent.init()@uniq)", "UnprovenConstraint_Kd")]
    [InlineData(LentS + FirstS, "first<LentS, ref{k}/i32>(LentS.init()@uniq)", "UnprovenConstraint_Kd")]
    [InlineData(Lent + First, "first<Lent, ref{static}/i32>(Lent.init()@uniq)", "UnprovenConstraint_Kd")]
    [InlineData(Lent + "func own<M is Cell>(m: uniq/M) -> i32\n    M.(Cell).G{origin y} is ref{y}/i32\n    return m.lock()@follow\n", "own(Lent.init()@uniq)", "")]
    [InlineData(Kept + "func own<M is Cell>(m: uniq/M) -> i32\n    M.(Cell).G{origin y} is ref{y}/i32\n    return m.lock()@follow\n", "own(Kept.init(n@ref)@uniq)", "UnprovenConstraint_Kd")]
    [InlineData(Lent + "func two<M is Cell>(m: uniq/M) -> i32\n    M.(Cell).G{_} is not Copy\n    return 5\n", "two(Lent.init()@uniq)", "NoApplicableOverload_Kd")]
    [InlineData(Number + Inner + "func outer<N is Cell>(n: uniq/N) -> i32\n    N.(Cell).G{_} is Slot<i32>\n    return inner(n)\n", "outer(Number.init()@uniq)", "")]
    [InlineData(Number + Inner + "func outer<N is Cell>(n: uniq/N) -> i32\n    N.(Cell).G{n} is Slot<i32>\n    return inner(n)\n", "outer(Number.init()@uniq)", "UnprovenConstraint_Kd")]
    public void AUseProvesTheClauseAtEveryOrigin(string declarations, string call, string codes)
        => Assert.Equal(codes, string.Join(' ', DiagnosticCorpus.LocatedRecords(Cell + Slot + declarations +
            $"public func main()\n    let n: i32 = 41\n    var z: Option<ref{{origin k}}/i32> = .None\n    let r = {call}\n").Select(static x => x.Split(' ')[0])));

    // SPEC 15.6.4: the clause names the Type parameter's content and `h` together, so a call that hands over a borrow of `h` may leave it in the box: `h` is not
    // written while the box is there. The clause is read by the slot's associated Type, by a Type parameter and by the slot's Contract.
    [Theory]
    [InlineData("M.(Lk).G{_}.(Sl<ref{x}/i32>).Item is ref{x}/i32", "M.(Lk).G{_}.(Sl<ref{h}/i32>).Item is ref{h}/i32")]
    [InlineData("M.(Lk).G{_} is Sl<ref{x}/i32>", "M.(Lk).G{_} is Sl<ref{h}/i32>")]
    public void WhatACallLeavesInTheBoxStaysBorrowed(string note, string work)
    {
        Assert.Equal(string.Empty, Written("    note(m, h@follow[0]@ref)\n"));
        Assert.Equal(string.Empty, Written("    h@follow = [1]\n    note(m, h@follow[0]@ref)\n"));
        Assert.Equal("ComparisonLoanConflict_Kd", Written("    note(m, h@follow[0]@ref)\n    h@follow = [1]\n"));

        string Written(string body) => Codes("contract Sl<E>\n    associate Item is E\n    func put(self: uniq/Self, x: E) -> ()\ncontract Lk\n    associate G{origin a} for uniq{a}/Self\n    func lock(self: uniq/Self) -> Self.G{self}\n" +
            $"func note<M is Lk>(m: uniq/M, x: ref/i32)\n    M.(Lk).G{{_}} is Sl<ref{{x}}/i32>\n    {note}\n    var g = m.lock()\n    g.put(x)\n" +
            $"func work<M is Lk>(m: uniq/M, h: uniq/Array<i32>)\n    M.(Lk).G{{_}} is Sl<ref{{h}}/i32>\n    {work}\n{body}");
    }

    // The clause of a declaration keeps its Origins apart from those that an argument brings, by a Type, by an Origin or for the declaring Type: each asks for every
    // Origin of what stands at one.
    [Theory]
    [InlineData("T.(Cell).G{_}.(Cell).G{_} is Slot<i32>", "W<T.(Cell).G{y}>", "")]
    [InlineData("T.(Cell).G{origin y}.(Cell).G{y} is Slot<i32>", "W<T.(Cell).G{y}>", "UnprovenConstraint_Kd W<T.(Cell).G{y}>")]
    [InlineData("T.(Cell).G{origin y}.(Cell).G{y} is Slot<i32>", "W<T.(Cell).G{y}>.In", "UnprovenConstraint_Kd W<T.(Cell).G{y}>")]
    [InlineData("T.(Cell).G{origin y} is Slot<ref{y}/i32>", "V<T>{y}", "UnprovenConstraint_Kd V<T>")]
    public void AnArgumentKeepsItsOwnOrigins(string premise, string asked, string records)
        => Assert.Equal(records, Unplaced(Cell + Slot + "struct W<M is Cell>\n    M.(Cell).G{_} is Slot<i32>\n    public struct In\n        public init() => ()\n" +
            "struct V<M is Cell> {origin o}\n    M.(Cell).G{_} is Slot<ref{o}/i32>\n    let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n" +
            $"func f<T is Cell>(t: uniq/T)\n    T.(Cell).G{{_}} is Cell\n    {premise}\n    T.(Cell).G{{origin y}} is Slot<{asked}>\n    t.wipe()\n"));

    // SPEC 8.5.4, 15.6.1 (PLAN G4435): that the clause holds says that its Types are formed at the family's Origins: no use owes what they need there beside the clause, a
    // function's as a struct's, and no definition assumes it: `a outlives x` of one clause and `x outlives static` of another, or of the same, relate no given Origins.
    [Theory]
    [InlineData(SetFirst, "var l: Array<ref/i32> = [n@ref]\n    setFirst(l@uniq, b@ref)\n    let r = l[0]@follow", "")]
    [InlineData(SetFirst, "var l: Array<ref/i32> = [n@ref]\n    do\n        let c = 3\n        setFirst(l@uniq, c@ref)\n    let r = l[0]@follow", "ComparisonLoanConflict_Kd let c = 3, borrow that created the loan, later use of the value retaining the conflicting loan")]
    [InlineData(SetFirst + "func all<C is UniqIterable, E is Copy>(c: uniq/C, e: E)\n    C.(UniqIterable).IteratorType{_} is Iterator\n    C.(UniqIterable).IteratorType{origin x}.(Iterator).Item is uniq{x}/E\n    setFirst(c, e)\n    var l: Array<ref/i32> = []\n    let d = 4\n    setFirst(l@uniq, d@ref)\n", "var l: Array<ref/i32> = [n@ref]\n    all(l@uniq, b@ref)", "")]
    [InlineData("func peek<C is Vw, E>(c: ref/C, e: ref/E)\n    C.(Vw).H{origin x} is Held<ref{x}/E>\n    ()\nfunc go(c: ref/Bag<ref{n}/i32>, n: ref/i32) => peek<Bag<ref{n}/i32>, ref{n}/i32>(c, n@ref)\n", "go(Bag.init(n@ref)@ref, n@ref)", "")]
    [InlineData("func peek<C is Vw, E>(c: ref/C, e: ref/E)\n    C.(Vw).H{origin x} is Held<ref{x}/E>\n    ()\nfunc go(c: ref/Bag<ref{n}/i32>, n: ref/i32, e: ref/i32) => peek<Bag<ref{n}/i32>, ref{e}/i32>(c, e@ref)\n", "()", "UnprovenConstraint_Kd peek<Bag<ref{n}/i32>, ref{e}/i32>(c, e@ref), required by the called declaration, peek")]
    [InlineData("struct Desk<C is Vw, E>\n    C.(Vw).H{origin x} is Copy and Held<ref{x}/E>\n    public init() => ()\nfunc go(n: ref/i32)\n    let s = Desk<Bag<ref{n}/i32>, ref{n}/i32>.init()\n", "()", "")]
    [InlineData("struct Desk<C is Vw, E>\n    C.(Vw).H{origin x} is Copy and Held<ref{x}/E>\n    public init() => ()\nfunc go(n: ref/i32, e: ref/i32)\n    let s = Desk<Bag<ref{n}/i32>, ref{e}/i32>.init()\n", "()", "UnprovenConstraint_Kd Desk<Bag<ref{n}/i32>, ref{e}/i32>")]
    [InlineData("struct Desk<C is Vw, E>\n    C.(Vw).H{origin x} is Copy or Held<ref{x}/E>\n    public init() => ()\n", "()", "UnprovenOriginRelation_Kd ref{x}/E, ")]
    [InlineData("func leak<C is Vw, B is Vw>(a: ref/i32) -> ref{static}/i32\n    C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n    B.(Vw).H{origin y} is Need<Gj{g: y, j: static}>\n    return a\n", "()", "UnprovenOriginRelation_Kd a")]
    [InlineData("func show<C is Vw>(c: ref/C, a: ref/i32) -> i32\n    C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n    return a@follow\nfunc go(a: ref/i32) -> i32\n    var d = Dj.init(a)\n    return show(d@ref, a)\n", "let r = go(n@ref)", "")]
    [InlineData("func two<C is Vs, B is Vs>(c: ref/C, b: ref/B, a: ref/i32, s: ref/i32) -> i32\n    C.(Vs).H{origin x} is T1{k: a, x: x}\n    B.(Vs).H{origin y} is T2{k: s, x: y}\n    return a@follow\nfunc go(a: ref/i32, s: ref{static}/i32) -> i32\n    var c = D1.init(a)\n    var b = D2.init(s)\n    return two(c@ref, b@ref, a, s)\n", "()", "")]
    [InlineData("func leak<C is Vs, B is Vs>(c: ref/C, b: ref/B, a: ref/i32, s: ref/i32) -> ref{static}/i32\n    C.(Vs).H{origin x} is T1{k: a, x: x}\n    B.(Vs).H{origin y} is T2{k: s, x: y}\n    return a\nfunc go(a: ref/i32, s: ref{static}/i32) -> ref{static}/i32\n    var c = D1.init(a)\n    var b = D2.init(s)\n    return leak(c@ref, b@ref, a, s)\n", "()", "UnprovenOriginRelation_Kd a")]
    [InlineData("func leak<C is Vs>(c: ref/C, a: ref/i32) -> ref{static}/i32\n    C.(Vs).H{origin x} is T2{k: a, x: x}\n    return a\nfunc go(a: ref/i32) -> ref{static}/i32\n    var c = D2.init(a)\n    return leak(c@ref, a)\n", "()", "UnprovenOriginRelation_Kd a")]
    [InlineData("struct Al\n    public func show<C is Vw>(self: ref/Self, c: ref/C, a: ref/i32) -> i32\n        C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n        return a@follow\n", "()", "")]
    [InlineData("struct Al\n    public func leak<C is Vw, B is Vw>(self: ref/Self, a: ref/i32) -> ref{static}/i32\n        C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n        B.(Vw).H{origin y} is Need<Gj{g: y, j: static}>\n        return a\n", "()", "UnprovenOriginRelation_Kd a")]
    [InlineData("group Al\n    public func show<C is Vw>(c: ref/C, a: ref/i32) -> i32\n        C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n        return a@follow\n", "()", "")]
    [InlineData("group Al\n    public func leak<C is Vw, B is Vw>(a: ref/i32) -> ref{static}/i32\n        C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n        B.(Vw).H{origin y} is Need<Gj{g: y, j: static}>\n        return a\n", "()", "UnprovenOriginRelation_Kd a")]
    [InlineData("contract Pk\n    func show<C is Vw>(self: ref/Self, c: ref/C, a: ref/i32) -> i32\n        C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\nstruct Pi\n    Self is Pk\n    public func show<C is Vw>(self: ref/Self, c: ref/C, a: ref/i32) -> i32\n        C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n        return a@follow\n", "()", "")]
    [InlineData("contract Pk\n    func pick<C is Vw, B is Vw>(self: ref/Self, a: ref/i32) -> ref{static}/i32\n        C.(Vw).H{origin x} is Need<Gj{g: a, j: x}>\n        B.(Vw).H{origin y} is Need<Gj{g: y, j: static}>\nstruct Pi\n    Self is Pk\n    public func pick<C is Vw, B is Vw>(self: ref/Self, a: ref{static}/i32) -> ref{static}/i32 => a\n", "()", "IncompatibleContractImplementation_Kd Self is Pk, ")]
    public void AClausesTypesAreFormedWhereItHolds(string declarations, string body, string records)
        => Assert.Equal(records, Unplaced(
            "contract Vw\n    associate H{origin x} for ref{x}/Self\ncontract Held<E>\nstruct Gr<T> {origin g}\n    Self is Copy and Held<ref{g}/T>\n    let v: ref{g}/T\n    public init(v: ref{g}/T) => self.v = v\n" +
            "struct Bag<T>\n    Self is Vw\n    associate Vw.H{origin x} is Gr<T>{x}\n    let v: T\n    public init(v: T) => self.v = v@move\n" +
            "contract Cap\n    associate Item\nstruct Gj {origin g, origin j}\n    Self is Cap\n    associate Cap.Item is ref{j}/ref{g}/i32\nstruct Need<T is Cap>\nstruct Dj {origin k}\n    Self is Vw\n    associate Vw.H{origin x} is Need<Gj{g: k, j: x}>\n    let v: ref{k}/i32\n    public init(v: ref{k}/i32) => self.v = v\n" +
            "contract Vs\n    associate H{origin x} for ref{x}/Self\n        x outlives static\nstruct T1 {origin k, origin x}\n    k outlives x\nstruct T2 {origin k, origin x}\n    k outlives x\n    x outlives static\n" +
            "struct D1 {origin k}\n    Self is Vs\n    associate Vs.H{origin x} is T1{k: k, x: x}\n    let v: ref{k}/i32\n    public init(v: ref{k}/i32) => self.v = v\nstruct D2 {origin k}\n    Self is Vs\n    associate Vs.H{origin x} is T2{k: k, x: x}\n    let v: ref{k}/i32\n    public init(v: ref{k}/i32) => self.v = v\n" +
            declarations + $"func work()\n    let n: i32 = 1\n    let b: i32 = 2\n    {body}\n"));

    [Fact]
    public void AClauseForEveryOriginRuns()
    {
        const string Raise = "<C is UniqIterable>(c: uniq/C)\n    C.(UniqIterable).IteratorType{_} is Iterator\n    C.(UniqIterable).IteratorType{origin x}.(Iterator).Item is uniq{x}/i32\n";
        const string Source = Cell + Slot + KeptS + Number + FirstS + Inner + "func raise" + Raise + "    for x in c@move => x@follow += 1\nfunc twice" + Raise + "    raise(c)\n    raise(c)\n" +
            "public func main()\n    let n: i32 = 41\n    var z: Option<ref{origin k}/i32> = .None\n    var b = KeptS.init(n@ref)\n    let r = first<KeptS{k}, ref{k}/i32>(b@uniq)\n    b.wipe()\n" +
            "    var m = Number.init()\n    var xs: Array<i32> = [1, 3]\n    twice(xs@uniq)\n    Console.writeLine(\"\\(r@follow) \\(inner(m@uniq)) \\(xs[0]) \\(xs[1])\")\n";
        ScalarEmissionTest.EmitFixture("AssociatedEveryOrigin", Source, "41 7 3 5\n");
    }
}
