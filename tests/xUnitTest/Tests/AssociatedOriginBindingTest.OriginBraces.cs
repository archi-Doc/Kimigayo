// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.5.4, F.6.2: a family's Origin parameters in braces, `origin a` in its declaration and `origin s` or `_` in its specification.
public partial class AssociatedOriginBindingTest
{
    private const string Families = "contract L\n    associate View{origin a}\ncontract Source\n    associate Item\nstruct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n";

    private const string BraceFamily = "contract L\n    associate X{origin a}\n    func get(self: ref{origin q}/Self) -> Self.X{q}\n";

    // A specification has as many parameters as the declaration; `_` is one that nothing names.
    [Theory]
    [InlineData("associate X{origin a}", "associate L.X{_} is i32", "")]
    [InlineData("associate X{origin a} is Copy", "associate X{_} is i32", "")]
    [InlineData("associate X{origin a, origin b}", "associate (L).X{_, _} is i32", "")]
    [InlineData("associate X{origin a} for ref{a}/Self", "associate L.X{_} is i32", "")]
    [InlineData("associate X{origin a}", "associate L.X{origin s} is ref{s}/i32", "")]
    [InlineData("associate X{origin a, origin a}", "associate L.X{_, _} is i32", "DuplicateBinding_Kd")]
    [InlineData("associate X{origin a}", "associate L.X{_, _} is i32", "InvalidAssociatedType_Kd InvalidAssociatedType_Kd")] // The item and its conformance.
    [InlineData("associate X", "associate L.X{_} is i32", "AssociatedTypeInferenceFailed_Kd InvalidAssociatedType_Kd")]
    [InlineData("associate X{origin a}", "associate L.X{_} is ref{a}/i32", "MissingOriginBinding_Kd")]
    public void AFamilyDeclaresItsParametersInBraces(string declaration, string specification, string codes)
        => Assert.Equal(codes, Codes($"contract L\n    {declaration}\nstruct S\n    Self is L\n    {specification}\n"));

    // SPEC 8.5.4, 15.3.4: a specification names the parameters that it uses, in its right-hand side or a clause attached to it: any other name is
    // one record at the name, as is one that repeats or hides an Origin. A Type or a slot of that name is no use.
    [Theory]
    [InlineData("origin s", "ref{s}/i32", "")]
    [InlineData("origin s", "Option<(i32, ref{static and s}/i32)>", "")]
    [InlineData("origin s", "Pair{l: static, r: s}", "")]
    [InlineData("origin l", "Pair{l: static, r: l}", "")]
    [InlineData("origin s", "i32", "InvalidOriginBinding_Kd s")]
    [InlineData("origin s", "ref{static}/i32", "InvalidOriginBinding_Kd s")]
    [InlineData("origin l", "Pair{l: static, r: static}", "InvalidOriginBinding_Kd l")]
    [InlineData("origin T", "Option<T>", "InvalidOriginBinding_Kd T")]
    [InlineData("origin s", "Nosuch", "InvalidOriginBinding_Kd s | UnresolvedBinding_Kd Nosuch")]
    [InlineData("origin s", "ref{s}/Nosuch", "UnresolvedBinding_Kd Nosuch")]
    [InlineData("origin at", "ref{at}/i32", "DuplicateBinding_Kd at, Origin slot")]
    [InlineData("origin at", "i32", "DuplicateBinding_Kd at, Origin slot")]
    public void ASpecificationNamesWhatItUses(string parameter, string type, string records)
    {
        Assert.Equal(records, Unplaced(Specified(parameter, type)));

        static string Specified(string parameter, string type) => "struct Pair {origin l, origin r}\n    public let left: ref{l}/i32\n    public let right: ref{r}/i32\n" +
            "contract L\n    associate X{origin a}\n" + $"struct S<T> {{origin at}}\n    Self is L\n    associate L.X{{{parameter}}} is {type}\n    public let v: ref{{at}}/i32\n";
    }

    // The same in a refining Contract and in a conditional conformance; each name has its own record.
    [Theory]
    [InlineData("contract Q: L\n    associate L.X{origin s} is ref{s}/i32\n", "")]
    [InlineData("contract Q: L\n    associate L.X{origin s} is i32\n", "InvalidOriginBinding_Kd s")]
    [InlineData("struct S<T>\n    Self is L when T is Copy\n        associate L.X{origin s} is ref{s}/i32\n    public func get(self: ref{origin q}/Self) -> ref{q}/i32 => $abort(\"\")\n", "")]
    [InlineData("struct S<T>\n    Self is L when T is Copy\n        associate L.X{origin s} is i32\n    public func get(self: ref{origin q}/Self) -> i32 => 1\n", "InvalidOriginBinding_Kd s")]
    [InlineData("contract P\n    associate Two{origin a, origin b}\nstruct S\n    Self is P\n    associate P.Two{origin s, origin t} is i32\n", "InvalidOriginBinding_Kd s | InvalidOriginBinding_Kd t")]
    [InlineData("contract P\n    associate Three{origin a, origin a, origin a}\n", "DuplicateBinding_Kd a, first declaration | DuplicateBinding_Kd a, first declaration")]
    public void AnUnusedOrRepeatedParameterIsARecordAtItsName(string source, string records)
        => Assert.Equal(records, Unplaced(BraceFamily + source));

    // SPEC 23.1.2: a refused entry keeps the family's count and, where it writes a Name, its meaning; the item rests on the one record and
    // still names its associated Type, so nothing that reads it adds one. What no entry writes stays missing.
    [Theory]
    [InlineData("contract K\n    associate Y{step} is ref{step}/i32\n", "")]
    [InlineData("contract K\n    associate Y{a, b} is ref{b}/i32\n    func get(self: ref{origin q}/Self) -> Self.Y{q, q}\n", "")]
    [InlineData("contract K\n    associate Y{origin a b} is ref{a}/i32\n    func get(self: ref{origin q}/Self) -> Self.Y{q}\n", "")]
    [InlineData("contract K\n    associate Y{static} is ref{s}/i32\n", " MissingOriginBinding_Kd")]
    [InlineData("contract K\n    associate Y{step} is ref{step}/Nosuch\n", " UnresolvedBinding_Kd")]
    [InlineData("struct S\n    Self is L\n    associate L.X{step} is ref{step}/i32\n    public func get(self: ref{origin q}/Self) -> ref{q}/i32 => $abort(\"\")\n", "")]
    [InlineData("struct S\n    Self is L\n    associate L.X{own} is i32\n    public func get(self: ref{origin q}/Self) -> i32 => 1\n", "")]
    [InlineData("struct S\n    Self is L\n    associate L.X{} is i32\n    public func get(self: ref{origin q}/Self) -> i32 => 1\n", "")]
    [InlineData("struct S\n    Self is L\n    associate L.X{origin s t} is i32\n    public func get(self: ref{origin q}/Self) -> i32 => 1\n", "")]
    [InlineData("struct S\n    Self is L\n    associate L.X{s: origin a} is i32\n    public func get(self: ref{origin q}/Self) -> i32 => 1\n", "")]
    public void ARefusedParameterIsOneRecord(string source, string beside)
        => Assert.Equal("ExpectedSyntax_Kd" + beside, Codes(BraceFamily + source));

    // SPEC 8.5.4: braces after a family's name apply it by position, wherever the Type stands; a list that does not fit is one record at the Type, and
    // each entry's failure its own. `S` has the Type `ref{s}/i32`, or the pair of both in their order.
    [Theory]
    [InlineData("(x: ref{origin a}/i32) -> S.(L).X{a} => x", "")]
    [InlineData("(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.(L).X{a} => y", "UnprovenOriginRelation_Kd y")]
    [InlineData("(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.(P).Two{a, b} => (x, y)", "")]
    [InlineData("(x: ref{origin a}/i32) -> Option<(S.X{a})> => .Some(x)", "")]
    [InlineData("(x: ref{origin a}/i32, y: S.(L).X{a}) -> ref{static}/i32 => y", "UnprovenOriginRelation_Kd y")]
    [InlineData("(x: ref{origin a}/i32, y: S.(L).X{static}) -> ref{static}/i32 => y", "")]
    [InlineData("(x: ref{origin a}/i32, y: ref{a}/S.(L).X{a}) -> i32 => 0", "")]
    [InlineData("(x: ref{origin a}/i32, y: ref{a}/S.(L).X) -> i32 => 0", "InvalidAssociatedType_Kd S.(L).X")]
    [InlineData("(y: S.(L).X{origin k}) -> ref{k}/i32 => y", "")]
    [InlineData("(x: ref{origin a}/i32, y: S.(L).X{a, a}) -> i32 => 0", "InvalidOriginBinding_Kd S.(L).X{a, a}")]
    [InlineData("(x: ref{origin a}/i32, y: S.(P).Two{a}) -> i32 => 0", "InvalidOriginBinding_Kd S.(P).Two{a}")]
    [InlineData("(x: ref{origin a}/i32, y: S.(P).Two{a: a, b: a}) -> i32 => 0", "InvalidOriginBinding_Kd S.(P).Two{a: a, b: a}")]
    [InlineData("(y: S.(L).X{nosuch}) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("(y: S.(P).Two{nosuch}) -> i32 => 0", "InvalidOriginBinding_Kd S.(P).Two{nosuch} | MissingOriginBinding_Kd nosuch")]
    public void AFamilyAppliesItsBraces(string function, string records)
        => Assert.Equal(records, Unplaced("contract L\n    associate X{origin a}\ncontract P\n    associate Two{origin a, origin b}\nstruct S\n    Self is L\n    Self is P\n" +
            "    associate L.X{origin s} is ref{s}/i32\n    associate P.Two{origin s, origin t} is (ref{s}/i32, ref{t}/i32)\nfunc f" + function + "\n"));

    // SPEC 8.5.2, 8.5.4: a family's parameters are positions, whatever they are called, also through a short name in its Contract and through a family
    // that is defined by another one with its places exchanged.
    [Theory]
    [InlineData("Two{a, b}", "(ref{q}/i32, ref{p}/i32)", "a", "b", true)]
    [InlineData("Two{a, b}", "(ref{p}/i32, ref{q}/i32)", "a", "b", false)]
    [InlineData("Self.Two{b, a}", "(ref{p}/i32, ref{q}/i32)", "a", "b", true)]
    [InlineData("Self.(P).View{a, b}", "(ref{q}/i32, ref{p}/i32)", "b", "a", true)]
    [InlineData("View{a, b}", "(ref{q}/i32, ref{p}/i32)", "a", "b", false)]
    public void AFamilysParametersArePositions(string result, string type, string first, string second, bool valid)
        => Assert.Equal(valid ? string.Empty : "IncompatibleContractImplementation_Kd", Codes("contract P\n    associate Two{origin a, origin b}\n    associate View{origin a, origin b} is Two{b, a}\n" +
            $"    func get(self: ref/Self, x: ref{{origin a}}/i32, y: ref{{origin b}}/i32) -> {result}\n" +
            $"struct S\n    Self is P\n    associate P.Two{{origin q, origin p}} is {type}\n" +
            $"    public func get(self: ref/Self, x: ref{{origin a}}/i32, y: ref{{origin b}}/i32) -> (ref{{{first}}}/i32, ref{{{second}}}/i32) => $abort(\"\")\n"));

    // SPEC 8.2.1, 8.5.4, F.6.2: a Constraint asks about one application of a family, which it serves for no other Origin; a subject that fails is its
    // own record and the clause adds none.
    [Theory]
    [InlineData("T.(L).X{a} is Copy", "a", "")]
    [InlineData("T.X{a} is Copy", "a", "")]
    [InlineData("T.(L).X{b} is Copy", "a", "UnprovenConstraint_Kd c(y), required by the called declaration, c")]
    [InlineData("T.(L).X{nosuch} is Copy", "a", "MissingOriginBinding_Kd nosuch")]
    [InlineData("T.(L).X{a, b} is Copy", "a", "InvalidOriginBinding_Kd T.(L).X{a, b}")]
    [InlineData("T.(L).X is Copy", "a", "InvalidAssociatedType_Kd T.(L).X")]
    [InlineData("T.(Source).Item{a} is Copy", "a", "InvalidOriginBinding_Kd T.(Source).Item{a}")]
    public void AConstraintAsksAboutAnApplication(string clause, string applied, string records)
        => Assert.Equal(records, Unplaced("contract L\n    associate X{origin a}\ncontract Source\n    associate Item\nfunc c<U>(u: ref/U)\n    U is Copy\n    return\n" +
            $"func f<T>(p: ref{{origin a}}/i32, q: ref{{origin b}}/i32, y: ref/(T.(L).X{{{applied}}}))\n    T is L\n    T is Source\n    {clause}\n    c(y)\n"));

    // The same in a struct's own clause and in the condition of a conformance.
    [Theory]
    [InlineData("T.(L).X{s} is Copy")]
    [InlineData("Self is Copy when T.(L).X{s} is Copy")]
    public void ADeclarationAsksAboutAnApplication(string clause)
        => Assert.Equal(string.Empty, Codes(BraceFamily + $"struct S<T> {{origin s}}\n    T is L\n    {clause}\n    public let v: ref{{s}}/i32\n"));

    // SPEC F.5, 23.1.2: a group's braces belong to no name: the parser's one record, on which a family's name in the group rests.
    [Theory]
    [InlineData("(T.(Source).Item){a}")]
    [InlineData("(T.(L).View){a}")]
    [InlineData("(T.(L).View){a, b}")]
    public void AGroupsBracesAreOneRecord(string type)
        => Assert.Equal("OriginBracesTarget_Kd", Codes(Families + $"func f<T>(x: ref{{origin a}}/i32, y: ref{{origin b}}/i32, v: {type}) -> i32\n    T is L\n    T is Source\n    return 0\n"));

    // SPEC 23.1.2: at an application, a relation that fails at an Origin whose declaration was refused rests on that record, and
    // every other relation of the family's Type is judged and keeps its own.
    [Theory]
    [InlineData("(ref{s}/ref{origin k}/i32, ref{s}/ref{t}/i32)", "a, b", "InvalidOriginBinding_Kd k | InvalidOriginBinding_Kd T.(L).X{a, b}")]
    [InlineData("(ref{s}/ref{origin k}/i32, i32)", "a, b", "InvalidOriginBinding_Kd k")]
    [InlineData("(ref{s}/ref{t}/i32, i32)", "a, b", "InvalidOriginBinding_Kd T.(L).X{a, b}")]
    [InlineData("ref{s}/ref{origin k}/ref{t}/i32", "a, b", "InvalidOriginBinding_Kd k | InvalidOriginBinding_Kd T.(L).X{a, b}")]
    [InlineData("ref{s}/ref{origin k}/ref{t}/i32", "a, a", "InvalidOriginBinding_Kd k")]
    public void ARelationAtARefusedOriginRestsAlone(string type, string applied, string records)
        => Assert.Equal(records, Unplaced("contract L\n    associate X{origin s, origin t} is " + type +
            $"\nfunc f<T>(x: ref{{origin a}}/i32, y: ref{{origin b}}/i32, v: T.(L).X{{{applied}}}) -> i32\n    T is L\n    return 0\n"));

    // SPEC 8.5.4, 23.1.2: an application inside a stored Type is judged at the node that writes its list. One that fails has its one record there, and what
    // holds it rests; one that holds leaves none: what the subject of the projection needs is owed at each use of the struct (AWithheldSubjectIsOwedAtTheUse).
    [Theory]
    [InlineData("", "Option<Host<ref{e}/i32>{b}.LentItem{c}>", "InvalidOriginBinding_Kd Host<ref{e}/i32>{b}.LentItem{c}")]
    [InlineData("", "(Host<ref{e}/i32>{b}.LentItem{c}, i32)", "InvalidOriginBinding_Kd Host<ref{e}/i32>{b}.LentItem{c}")]
    [InlineData("    e outlives c\n", "Option<Host<ref{e}/i32>{b}.LentItem{c}>", "")]
    public void AWithheldTypeNamesTheListThatFailed(string clause, string type, string records)
        => Assert.Equal(records, Unplaced("contract Lend\n    associate LentItem{origin step} for uniq{step}/Self\nstruct Host<T> {origin a}\n    a outlives static\n    Self is Lend\n    associate Lend.LentItem{_} is T\n    public init() => ()\nstruct S {origin b, origin e, origin c}\n" + clause + $"    public let x: {type}\n"));

    // SPEC 8.6.1, 15.3.3: the subject `Host{b}` needs `b outlives static`, which the Field's Type does not show: the borrow that the struct is made with ends
    // too early, or is one of a static.
    [Theory]
    [InlineData("near[0]@ref", "ComparisonLoanConflict_Kd@let near: Array<i32> = [7, 8]|UnsatisfiedOriginRelation_Kd@near[0]@ref")]
    [InlineData("Config.limit@ref", "")]
    public void AWithheldSubjectIsOwedAtTheUse(string lender, string records)
        => ResultPremiseTest.AssertRecords(
            "contract Lend\n    associate LentItem{origin step} for uniq{step}/Self\nstruct Host<T> {origin a}\n    a outlives static\n    Self is Lend\n    associate Lend.LentItem{_} is T\n    public init() => ()\n" +
            "group Config\n    public let limit: i32 = 9\nstruct Shelf {origin b, origin e, origin c}\n    e outlives c\n    public let x: Option<Host<ref{e}/i32>{b}.LentItem{c}>\n    public let name: ref{b}/i32\n    public let step: ref{c}/i32\n" +
            "    public init(name: ref{b}/i32, last: ref{e}/i32, step: ref{c}/i32)\n        self.x = .Some(last)\n        self.name = name\n        self.step = step\n    public func lasting(self: ref/Self) -> ref{static}/i32 => self.name\n" +
            "public func main()\n    let far: Array<i32> = [3, 4]\n    var kept: ref/i32 = far[0]@ref\n    do\n        let near: Array<i32> = [7, 8]\n        let s = Shelf.init($, far[0]@ref, far[1]@ref)\n        kept = s.lasting()\n    Console.writeLine(\"\\(kept@follow)\")\n".Replace("$", lender),
            records);

    // SPEC 8.5.2, 23.1.2: a clause names a projection as written, whose Type holds its subject: what the subject needs is one record. A name that fails
    // holds nothing, and the subject's relation is a failure of its own beside it.
    [Theory]
    [InlineData("Window{data: q, frame: p}.Item", "UnprovenOriginRelation_Kd Option<Window{data: q, frame: p}.Item>, ")]
    [InlineData("Window{data: q, frame: p}.(Src).Item", "UnprovenOriginRelation_Kd Option<Window{data: q, frame: p}.(Src).Item>, ")]
    [InlineData("Window{data: q, frame: p}.Nope", "UnprovenOriginRelation_Kd Window{data: q, frame: p},  | UnresolvedBinding_Kd Window{data: q, frame: p}.Nope")]
    [InlineData("Window{data: q, frame: p}.(Src).Nope", "UnprovenOriginRelation_Kd Window{data: q, frame: p},  | UnresolvedBinding_Kd Window{data: q, frame: p}.(Src).Nope")]
    [InlineData("Window{data: p, frame: q}.(Src).Item", "")]
    public void AClausesProjectionOwesItsSubjectOnce(string projection, string records)
        => Assert.Equal(records, Unplaced("contract Src\n    associate Item\nstruct Window {origin data, origin frame}\n    data outlives frame\n    Self is Src\n    associate Src.Item is i32\n" +
            $"contract Family\n    associate V{{origin p, origin q}} is Option<{projection}>\n        p outlives q\n"));

    // SPEC 15.4.1, 15.3.4, 8.13.2: a projection is judged with the Origins that its declaration gives the slots of its subject, also where that declaration
    // completes them after its clauses or its original's contract: here the result of a Function Type, which follows that Type's own input.
    [Theory]
    [InlineData("func h(x: $, y: ref{origin a}/i32, z: ref{origin b}/i32) -> i32\n    a outlives b\n    return 0\n")]
    [InlineData("func h(x: V, y: ref{origin a}/i32, z: ref{origin b}/i32) -> $\n    a outlives b\n    return x\n")]
    [InlineData("struct S\n    public func h(self: ref/Self, x: $, y: ref{origin a}/i32, z: ref{origin b}/i32) -> i32\n        a outlives b\n        return 0\n")]
    [InlineData("func h(v: V, y: ref/i32) -> i32\n    let k: ($, ref{origin a}/i32) = (v, y)\n    return 0\n")]
    [InlineData("enum E {origin a, origin b}\n    a outlives b\n    One($, ref{a}/i32, ref{b}/i32)\n    None\n")]
    [InlineData("func g<T>(t: T, x: V) -> i32 => 0\nspecialize func g<i32>(t: i32, x: $) -> i32 => 0\n")]
    [InlineData("open struct Base\n    public init() => ()\n    public virtual func f(self: objref/Self, x: V) -> i32 => 0\nstruct D : Base\n    public init() : base() => ()\n    override func f(self: objref/Self, x: $) -> i32 => 0\n")]
    public void AProjectionIsJudgedWithTheOriginsOfItsCompletedDeclaration(string program)
    {
        Assert.Equal(string.Empty, Codes(Called("Iv")));
        Assert.Equal("UnprovenConstraint_Kd UnprovenConstraint_Kd", Codes(Called("Iv{static}"))); // At the Type and at its projection.

        string Called(string result) => "struct V\n    Self is Copy\n    public let r: i32\ncontract C\n    associate Item\nstruct Iv {origin s}\n    public let c: (ref{s}/i32) -> ref{s}/i32\nstruct Wi<F>\n    F is Callable<(ref/i32) -> Iv>\n    Self is C\n    associate Item is V\n    public let j: F\n"
            + program.Replace("$", $"Wi<(ref/i32) -> {result}>.(C).Item");
    }

    private static string Codes(string source)
        => string.Join(' ', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n").Select(static x => x.Split(' ')[0]).Order(StringComparer.Ordinal));

    // The records in source order, by their code and source text.
    private static string Unplaced(string source)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n").Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2]}"));
}
