// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 8.6.3, 15.6.4 (Q-1982): an implementation whose contract passes Loans on that its requirement's does not owes nothing for them. Its caller is refused where it writes what the result still borrows, for the
// names given together in one abstract Type, one Function Type or one premise reach each other.
public partial class ContractBindingTest
{
    // An implementation is shown the place of a family, whose Type holds a function.
    private const string Shown = """
        contract Has
        contract Grp
            associate Place{origin o}
        struct Work<T> {origin x, origin o}
            Self is Has
            public let one: ref{x}/i32
            public let two: ref{o}/i32
            public let run: $function
        struct Fam<T> {origin x}
            Self is Grp
            associate Place{origin o} is $place
            let one: ref{x}/i32
        struct Shelf<F is Grp> {origin o}
            public let at: F.(Grp).Place{o}
        contract Show<T, E, F is Grp>
            func show {origin u} (self: ref/Self, e: E, q: ref{u}/i32, $requirement) -> $result
        struct First<$first> {origin y}
            Self is Show<T, $given, Fam<T>{y}>
            public init() => ()
            public func show {origin u} (self: ref/Self, e: $given, q: ref{u}/i32, $member) -> $result
                $abort("unused")
        public func main() => ()

        """;

    private const string Finder = "(ref{x}/Array<i32>) -> ref{o}/i32";
    private const string Place = "p: ref/FAM.(Grp).Place{u}";
    private const string Lent = "f: ref{u}/FAM, p: ref/FAM.(Grp).Place{u}";

    // A team lends an iterator of the names of its people, a map over the iterator of an Array, whose function takes a person at one Origin and gives a name at another.
    private const string Team = """
        struct Person {origin x}
            public let name: ref{x}/string
            public init(name: ref{x}/string) => self.name = name
        struct Mapped<I is Iterator, U>
            Self is Iterator
            associate Iterator.Item is U
            var inner: I
            let give: (I.(Iterator).Item) -> U
            public init(inner: I, give: (I.(Iterator).Item) -> U)
                self.inner = inner@move
                self.give = give@move
            public func next(self: uniq/Self) -> Option<U>
                match self.inner.next()
                    .Some(let item) => return .Some(self.give(item@move))
                    .None => return .None
        struct Team {origin x}
            Self is Iterable
            associate Iterable.IteratorType{origin source} is Mapped<ArrayIterator<Person{x}>{source}, ref{x}/string>
            let people: Array<Person{x}>
            public init(people: Array<Person{x}>) => self.people = people@move
            public func iterate(self: ref/Self) -> Mapped<ArrayIterator<Person{x}>{self}, ref{x}/string>
                return Mapped<ArrayIterator<Person{x}>{self}, ref{x}/string>.init(self.people.iterate(), func(person: ref{self}/Person{x}) -> ref{x}/string => person.name)
        contract Counts<C is Iterable, E>
            func left {origin u, origin v} (self: ref/Self, store: ref{u}/C, it: uniq/C.(Iterable).IteratorType{u}, other: ref{v}/C, more: uniq/C.(Iterable).IteratorType{v}) -> $result
        struct Counter {origin x}
            Self is Counts<Team{x}, ref{x}/string>
            public init() => ()
            public func left {origin u, origin v} (self: ref/Self, store: ref{u}/Team{x}, it: uniq/Mapped<ArrayIterator<Person{x}>{u}, ref{x}/string>, other: ref{v}/Team{x}, more: uniq/Mapped<ArrayIterator<Person{x}>{v}, ref{x}/string>) -> $own
                $abort("unused")
        public func main()
            let ann = "ann"
            let team = Team.init([Person.init(ann@ref)])
            for name in team@ref
                Console.writeLine("\(name@follow)")

        """;

    // A desk gives a finder, a function that finds a name in its list.
    private const string Desk = """
        contract Desk
            associate Finder{origin o}$formation
            func finder(self: ref/Self) -> Self.Finder{self}
            func show {origin u} (self: $self, find: ref/Self.Finder{u}, like: ref{u}/i32) -> $result
        struct Find {origin x, origin o}
            public let first: (ref{x}/Array<string>) -> ref{o}/string
            public init(first: (ref{x}/Array<string>) -> ref{o}/string) => self.first = first@move
        struct Names {origin x}
            Self is Desk
            associate Finder{origin o} is Find{x: x, o: o}
            let names: ref{x}/Array<string>
            public init(names: ref{x}/Array<string>) => self.names = names
            public func finder(self: ref/Self) -> Find{x: x, o: self} => Find{x: x, o: self}.init(func(all: ref{x}/Array<string>) -> ref{self}/string => all@follow[0]@ref)
            public func show {origin u} (self: $self, find: ref/Find{x: x, o: u}, like: ref{u}/i32) -> $result => $body
        public func main() => ()

        """;

    // What the implementation's contract passes from one Origin to another, every caller counts, whether it knows the implementation or the Contract alone: the place names both. A Function value relates all that its
    // signature names (SPEC 15.6.4), a function that it is given and what it only gives included.
    [Theory]
    [InlineData(Finder, Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData(Finder, Lent, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData(Finder, Place, "i32", "ref{y}/Array<i32>", "", "")]
    [InlineData(Finder, "p: Shelf<FAM>{u}", "i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", Lent, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", Lent, "E", "ref{y}/i32", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", "p: uniq/FAM.(Grp).Place{u}", "E", "ref{y}/i32", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", "p: FAM.(Grp).Place{u}", "E", "ref{y}/i32", "", "")]
    [InlineData("(ref{x}/Array<i32>, ref{o}/i32) -> (ref{x}/i32, ref{o}/i32)", Lent, "E", "ref{y}/i32", "", "")]
    [InlineData("(ref{x}/Array<i32>) -> (ref{x}/i32, ref{o}/i32)", Lent, "E", "ref{y}/i32", "", "")]
    [InlineData("(uniq{x}/Option<ref{x}/i32>) -> uniq{o}/Option<ref{o}/i32>", Lent, "E", "ref{y}/i32", "", "")]
    [InlineData("(ref{o}/i32) -> T", Place, "T", "ref{y}/i32", "", "")]
    [InlineData("(ref{o}/i32) -> T", Place, "T", "ref{y}/i32", "T is Owned", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", Place, "FAM.(Grp).Place{u}", "ref{y}/i32", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", Place, "(E, Option<FAM.(Grp).Place{u}>)", "ref{y}/i32", "", "")]
    [InlineData("() -> ((ref{x}/Array<i32>) -> ref{o}/i32)", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("((ref{x}/Array<i32>) -> ref{o}/i32) -> i32", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref{o}/i32) -> ref{o}/i32", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref/Array<i32>) -> ref/i32", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    public void AnImplementationOwesNothingForWhatAHiddenFunctionPassesOn(string function, string inputs, string result, string given, string premise, string records)
        => AssertShown("Work<T>{x: x, o: o}", function, inputs, inputs, result, given, premise, records);

    // So does the caller that hands the place on in any of these forms.
    [Theory]
    [InlineData("p: FAM.(Grp).Place{u}")]
    [InlineData("p: uniq/FAM.(Grp).Place{u}")]
    [InlineData("p: ref/Option<FAM.(Grp).Place{u}>")]
    [InlineData("p: Option<ref/FAM.(Grp).Place{u}>")]
    [InlineData("p: ref/(i32, FAM.(Grp).Place{u})")]
    [InlineData("p: ref/Shelf<FAM>{u}")]
    public void ItOwesNothingWhateverSpellsThePlace(string inputs) => AssertShown("Work<T>{x: x, o: o}", Finder, inputs, inputs, "ref{u}/i32", "ref{y}/Array<i32>", string.Empty, string.Empty);

    // A Type parameter of the requirement's own may be the place too, by a clause: that premise gives its names together, and the caller is refused.
    [Fact]
    public void AnOwnTypeParameterMayBeThePlace()
    {
        var program = ShownProgram("Work<T>{x: x, o: o}", Finder, "p: ref/S", "p: ref/S", "ref{q}/i32", "ref{y}/Array<i32>", string.Empty).Replace("q: ref{u}/i32", "q: ref/i32", StringComparison.Ordinal);
        program = program.Replace("public func show {origin u} (", "public func show<S is Work<T>{x: y, o: q}>(", StringComparison.Ordinal).Replace("func show {origin u} (", "func show<S is F.(Grp).Place{q}>(", StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines("S", program, string.Empty);
    }

    // Whatever holds the function, the caller sees the place's names alone and is refused; one that knows a place as deep as DEEP is stopped by the limit at its call.
    [Theory]
    [InlineData("Work<T>{x: x, o: o} and Has", "")]
    [InlineData("Has and Work<T>{x: x, o: o}", "")]
    [InlineData("Dictionary<string, (i32, Option<Work<T>{x: x, o: o}>)>", "")]
    [InlineData("ref{o}/i32", "")]
    [InlineData("DEEP", "")]
    public void ItOwesNothingWhateverHoldsTheFunction(string place, string records)
        => AssertShown(place.Replace("DEEP", string.Concat(Enumerable.Repeat("Option<", 34)) + "Work<T>{x: x, o: o}" + new string('>', 34), StringComparison.Ordinal), Finder, Place, Place, "ref{u}/i32", "ref{y}/Array<i32>", string.Empty, records);

    // Nor for a place that is Copy: a caller that knows it to be Copy and one that does not are both refused where they write what the result still borrows.
    [Theory]
    [InlineData("p: FAM.(Grp).Place{u}")]
    [InlineData("p: ref/FAM.(Grp).Place{u}")]
    [InlineData("p: uniq/FAM.(Grp).Place{u}")]
    [InlineData("p: ref/FAM.(Grp).Place{u}, s: (FAM.(Grp).Place{u}) -> ()")]
    public void ItOwesNothingForAPlaceThatIsCopy(string inputs)
    {
        var program = ShownProgram("Work<T>{x: x, o: o}", "ref{o}/((ref{o}/i32) -> ref{x}/i32)", "f: ref{u}/FAM, " + inputs, "f: ref{u}/FAM, " + inputs, "E", "ref{y}/i32", string.Empty);
        program = program.Replace("Place{origin o}\n", "Place{origin o} for ref{o}/Self\n", StringComparison.Ordinal).Replace("    Self is Has\n", "    Self is Has\n    Self is Copy\n", StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines(inputs, program.Replace("struct Shelf<F is Grp> {origin o}\n    public let at: F.(Grp).Place{o}\n", string.Empty, StringComparison.Ordinal), string.Empty);
    }

    // An input beside the place may take the Loan as the result does: the caller is refused while it uses either.
    [Theory]
    [InlineData("uniq/(Option<$E>, Option<ref{u}/i32>)", "")]
    [InlineData("uniq/Option<(ref{u}/i32) -> $E>", "")]
    [InlineData("() -> Option<$P>", "")]
    [InlineData("(uniq/$P) -> ()", "")]
    public void AnInputBesideThePlaceTellsWhatItHolds(string beside, string records)
    {
        var inputs = Place + ", s: " + beside.Replace("$P", "FAM.(Grp).Place{u}", StringComparison.Ordinal);
        AssertShown("Work<T>{x: x, o: o}", "(ref{o}/i32) -> ref{x}/i32", inputs.Replace("$E", "E", StringComparison.Ordinal), inputs.Replace("$E", "ref{y}/i32", StringComparison.Ordinal), "E", "ref{y}/i32", string.Empty, records);
    }

    // What passes them on need not be a function: a loan of a row's cell is well formed only where the key's Origin outlives it. No caller of the row's projection sees
    // that, so it is refused where it writes what the key borrows while it uses the result: the projection gives both names together.
    [Theory]
    [InlineData("ref{row.d}/i32", "")]
    [InlineData("i32", "")]
    public void AFormThatATypeNeedsIsNoSecretEither(string result, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            result,
            """
            contract Cells
                associate Cell{origin a}
            struct Key {origin b}
                Self is Cells
                associate Cell{_} is ref{b}/i32
                public let one: ref{b}/i32
            struct Lend<V is Cells> {origin d}
                public let at: Option<ref{d}/V.Cell{d}>
            contract Rows
                associate Row{origin a} is Cells
            struct Table
                Self is Rows
                associate Row{origin a} is Key{a}
            contract Reads<F is Rows>
                func read {origin e} (self: ref/Self, key: ref{e}/i32, row: Lend<F.Row{e}>) -> $result
            struct Reader
                Self is Reads<Table>
                public init() => ()
                public func read {origin e} (self: ref/Self, key: ref{e}/i32, row: Lend<Key{e}>) -> $result => $abort("unused")
            public func main() => ()

            """.Replace("$result", result, StringComparison.Ordinal),
            records);

    // A requirement that fails keeps its record beside two whose implementations pass a Loan on, which have none: their callers are refused.
    [Fact]
    public void EachImplementationOwesItsOwn()
    {
        var program = ShownProgram("Work<T>{x: x, o: o}", Finder, Place, Place, "ref{u}/i32", "ref{y}/Array<i32>", string.Empty);
        var (show, member) = (program[program.IndexOf("    func show {", StringComparison.Ordinal)..program.IndexOf("struct First", StringComparison.Ordinal)], program[program.IndexOf("    public func show {", StringComparison.Ordinal)..program.IndexOf("public func main", StringComparison.Ordinal)]);
        program = program.Replace(show, show + show.Replace("show {", "again {", StringComparison.Ordinal) + "    func size(self: ref/Self) -> i32\n", StringComparison.Ordinal)
            .Replace(member, member + member.Replace("show {", "again {", StringComparison.Ordinal) + "    public func size(self: ref/Self) -> i64 => 0\n", StringComparison.Ordinal);
        Assert.Equal(["Show.size(ref/Self) is not implemented as its Contract requires"], DiagnosticCorpus.Check(program).Diagnostics.Select(x => x.Label ?? string.Empty).Order(StringComparer.Ordinal));
    }

    // The form that a Contract itself fixes shows its function to every caller, in a Field, a payload and a base too (PLAN G4179); one that a refining Contract fixes is not that of the Contract which the requirement names:
    // there the caller takes the names of the place as given together, and is refused.
    [Theory]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o} is Rate<E>{o}", "ref/F.(Grp<E>).Place{u}", "ref/Rate<ref{y}/i32>{u}", "")]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o} is Rate<E>{o}", "ref/Shelf<E, F>{u}", "ref/Shelf<ref{y}/i32, Fam{y}>{u}", "")]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o} is Rate<E>{o}", "ref/Shelf<E, F>{u}", "ref/Shelf<ref{y}/i32, Fam{y}>{u}", "", "enum Shelf<E, F is Grp<E>> {origin o}|    One(%)")]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o} is Rate<E>{o}", "ref/Shelf<E, F>{u}", "ref/Shelf<ref{y}/i32, Fam{y}>{u}", "", "open struct Box<T>|    let at: T|struct Shelf<E, F is Grp<E>> {origin o}: Box<%>|    let n: i32")]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o}\ncontract Kid<E>: Grp<E>\n    associate Grp<E>.Place{origin o} is Rate<E>{o}", "ref/F.(Grp<E>).Place{u}", "ref/Rate<ref{y}/i32>{u}", "")]
    public void AFormThatTheContractFixesIsNoSecret(string bound, string contracts, string requirement, string member, string records, string shelf = "struct Shelf<E, F is Grp<E>> {origin o}|    public let at: %")
    {
        var kid = contracts.Contains("Kid", StringComparison.Ordinal);
        var program = $"struct Rate<E> {{origin o}}\n    public let rate: (ref{{o}}/i32) -> E\n{contracts}\n{shelf.Replace("%", "F.(Grp<E>).Place{o}", StringComparison.Ordinal).Replace('|', '\n')}\n" +
            $"struct Fam {{origin x}}\n    Self is {(kid ? "Kid" : "Grp")}<ref{{x}}/i32>\n    let one: ref{{x}}/i32\ncontract Turn<E, F is {bound}>\n    func turn {{origin u}} (self: ref/Self, q: ref{{u}}/i32, p: {requirement}) -> E\n" +
            $"struct First {{origin y}}\n    Self is Turn<ref{{y}}/i32, Fam{{y}}>\n    public init() => ()\n    public func turn {{origin u}} (self: ref/Self, q: ref{{u}}/i32, p: {member}) -> ref{{y}}/i32 => $abort(\"unused\")\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(requirement + kid, program, records);
    }

    // SPEC 8.6.3 (PLAN G4179): an implementation that gives what the rule in its own case may give passes on a Loan that the requirement does not state, whether the case writes the rule or `F.Place{o}`, which the Contract makes one.
    // It owes nothing for it: its caller, which knows the clerk or the desk alone, is refused.
    [Theory]
    [InlineData("F.(Grp<E>).Place{o}")]
    [InlineData("Rate<E>{o}")]
    public void AnImplementationOwesNothingForWhatItsOwnCaseHides(string part)
        => CompilationTestHelper.AssertRecordsAtLines(
            part,
            """
            struct Rate<E> {origin o}
                public let rate: (ref{o}/i32) -> E
            contract Grp<E>
                associate Place{origin o}
            contract Kid<E>: Grp<E>
                associate Grp<E>.Place{origin o} is Rate<E>{o}
            enum Shelf<E, F is Kid<E>> {origin o}
                One($part)
            contract Desk<E>
                associate Case{origin o}
                func ask {origin u} (self: ref/Self, p: ref/Self.Case{u}, q: ref{u}/i32) -> E
            struct Clerk<T, F is Kid<T>>
                Self is Desk<T>
                associate Desk<T>.Case{origin o} is Shelf<T, F>{o}
                public init() => ()
                public func ask {origin u} (self: ref/Self, p: ref/Shelf<T, F>{u}, q: ref{u}/i32) -> T => match p
                    .One(let x) => x.rate(q)
            public func main() => ()

            """.Replace("$part", part, StringComparison.Ordinal),
            string.Empty);

    // A requirement whose own contract is past the limit asks nothing here: each call of it is at that limit.
    [Fact]
    public void ARequirementPastTheLimitAsksNothing()
    {
        var deep = "p: ref/" + string.Concat(Enumerable.Repeat("Option<", 40)) + "FAM.(Grp).Place{u}" + new string('>', 40);
        AssertShown("Work<T>{x: x, o: o}", Finder, deep, deep, "ref{u}/i32", "ref{y}/Array<i32>", string.Empty, string.Empty);
    }

    // A requirement that is shown no place asks nothing, however deep `Self` is.
    [Fact]
    public void ARequirementThatIsShownNoPlaceAsksNothing()
    {
        var deep = string.Concat(Enumerable.Repeat("Option<", 40)) + "(ref{x}/i32) -> ref{o}/i32" + new string('>', 40);
        CompilationTestHelper.AssertRecordsAtLines("Self", $"contract Reset\n    func reset(self: uniq/Self, at: ref/i32) -> ref{{self}}/i32\nstruct Holder {{origin x, origin o}}\n    Self is Reset\n    let one: ref{{x}}/i32\n    let item: {deep}\n    public func reset(self: uniq/Self, at: ref/i32) -> ref{{self}}/i32 => $abort(\"unused\")\npublic func main() => ()\n", string.Empty);
    }

    // The family's own line owes nothing. What comes back in the place itself, for as long as the store is lent, or nowhere, the caller counts, and what a place that is lent exclusively gives.
    [Theory]
    [InlineData("i32", "i32", "")]
    [InlineData("Option<C.(Iterable).IteratorType{u}.(LendingIterator).LentItem{store}>", "Option<ref{x}/string>", "")]
    [InlineData("Option<ref{u}/string>", "Option<ref{u}/string>", "")]
    [InlineData("Option<E>", "Option<ref{x}/string>", "")]
    public void AMapOverAnIteratorIsLent(string result, string own, string records)
        => CompilationTestHelper.AssertRecordsAtLines(result, Team.Replace("$result", result, StringComparison.Ordinal).Replace("$own", own, StringComparison.Ordinal), records);

    // A desk that gives a name at the finder's Origin is not refused: whoever asks it is, where it writes the names while it uses what came back, for the finder's Function Type gives both Origins together.
    [Theory]
    [InlineData("", "ref/Self", "()", "Console.writeLine(\"\\(find.first(self.names)@follow)\")", "")]
    [InlineData("", "ref/Self", "ref{u}/string", "find.first(self.names)", "")]
    [InlineData(" for ref{o}/Self", "ref{u}/Self", "ref{u}/string", "find.first(self.names)", "")]
    public void ADeskShowsWhatItsFinderFinds(string formation, string self, string result, string body, string records)
    {
        var program = Desk.Replace("$formation", formation, StringComparison.Ordinal).Replace("$self", self, StringComparison.Ordinal).Replace("$result", result, StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines(self + result, program.Replace("$body", body, StringComparison.Ordinal), records);
    }

    // No record of any kind stands for what such an implementation passes on, in either direction: its caller has it.
    [Theory]
    [InlineData(Finder, "ref{u}/i32", "ref{y}/Array<i32>")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", "E", "ref{y}/i32")]
    public void AnImplementationThatPassesALoanOnHasNoRecord(string function, string result, string given)
        => Assert.Empty(DiagnosticCorpus.Check(ShownProgram("Work<T>{x: x, o: o}", function, Place, Place, result, given, string.Empty)).Diagnostics);

    private static void AssertShown(string place, string function, string requirement, string member, string result, string given, string premise, string records)
        => CompilationTestHelper.AssertRecordsAtLines(place + function + requirement + result + premise, ShownProgram(place, function, requirement, member, result, given, premise), records);

    private static string ShownProgram(string place, string function, string requirement, string member, string result, string given, string premise)
        => Shown.Replace("$function", function, StringComparison.Ordinal).Replace("$place", place, StringComparison.Ordinal)
            .Replace("$requirement", requirement.Replace("FAM", "F", StringComparison.Ordinal), StringComparison.Ordinal).Replace("$member", member.Replace("FAM", "Fam<T>{y}", StringComparison.Ordinal), StringComparison.Ordinal)
            .Replace("$first", premise.Length == 0 ? "T" : premise, StringComparison.Ordinal).Replace("-> $result\n        $abort", $"-> {result.Replace("E", given, StringComparison.Ordinal).Replace("FAM", "Fam<T>{y}", StringComparison.Ordinal)}\n        $abort", StringComparison.Ordinal)
            .Replace("$result", result.Replace("FAM", "F", StringComparison.Ordinal), StringComparison.Ordinal).Replace("$given", given, StringComparison.Ordinal);
}
