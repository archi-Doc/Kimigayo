// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 8.6.3: what an implementation owes for a function that it sees where its requirement names a projection alone.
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
        struct Shelf<F> {origin o}
            F is Grp
            public let at: F.(Grp).Place{o}
        contract Show<T, E, F>
            F is Grp
            func show(self: ref/Self, e: E, q: ref{origin u}/i32, $requirement) -> $result
        struct First<T> {origin y}$premise
            Self is Show<T, $given, Fam<T>{y}>
            public init() => ()
            public func show(self: ref/Self, e: $given, q: ref{origin u}/i32, $member) -> $result
                $abort("unused")
        public func main() => ()

        """;

    private const string Finder = "(ref{x}/Array<i32>) -> ref{o}/i32";
    private const string Place = "p: ref/FAM.(Grp).Place{u}";
    private const string Lent = "f: ref{u}/FAM, p: ref/FAM.(Grp).Place{u}";
    private const string Refused = "IncompatibleContractImplementation_Kd: Self is Show<T, ref{y}/Array<i32>, Fam<T>{y}>";
    private const string RefusedKey = "IncompatibleContractImplementation_Kd: Self is Show<T, ref{y}/i32, Fam<T>{y}>";

    // A team lends an iterator of the names of its people, a map over the iterator of an Array, whose function takes a person at one Origin and gives a name at another.
    private const string Team = """
        struct Person {origin x}
            public let name: ref{x}/string
            public init(name: ref{x}/string) => self.name = name
        struct Mapped<I, U>
            I is Iterator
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
        contract Counts<C, E>
            C is Iterable
            func left(self: ref/Self, store: ref{origin u}/C, it: uniq/C.(Iterable).IteratorType{u}) -> $result
        struct Counter {origin x}
            Self is Counts<Team{x}, ref{x}/string>
            public init() => ()
            public func left(self: ref/Self, store: ref{origin u}/Team{x}, it: uniq/Mapped<ArrayIterator<Person{x}>{u}, ref{x}/string>) -> $own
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
            func finder(self: ref{origin o}/Self) -> Self.Finder{o}
            func show(self: $self, find: ref/Self.Finder{$at}) -> $result
        struct Find {origin x, origin o}
            public let first: (ref{x}/Array<string>) -> ref{o}/string
            public init(first: (ref{x}/Array<string>) -> ref{o}/string) => self.first = first@move
        struct Names {origin x}
            Self is Desk
            associate Finder{origin o} is Find{x: x, o: o}
            let names: ref{x}/Array<string>
            public init(names: ref{x}/Array<string>) => self.names = names
            public func finder(self: ref{origin o}/Self) -> Find{x: x, o: o} => Find{x: x, o: o}.init(func(all: ref{x}/Array<string>) -> ref{o}/string => all@follow[0]@ref)
            public func show(self: $self, find: ref/Find{x: x, o: $at}) -> $result => $body
        public func main() => ()

        """;

    // What goes into the function outlives what comes out, as far as the value may leave the implementation; not what a function that it is given may do, which is the caller's own.
    [Theory]
    [InlineData(Finder, Place, "ref{u}/i32", "ref{y}/Array<i32>", "", Refused)]
    [InlineData(Finder, Lent, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData(Finder, Place, "i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", Lent, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", Lent, "E", "ref{y}/i32", "", RefusedKey)]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", "p: uniq/FAM.(Grp).Place{u}", "E", "ref{y}/i32", "", "")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", "p: FAM.(Grp).Place{u}", "E", "ref{y}/i32", "", "")]
    [InlineData("(ref{x}/Array<i32>, ref{o}/i32) -> (ref{x}/i32, ref{o}/i32)", Lent, "E", "ref{y}/i32", "", RefusedKey)]
    [InlineData("(ref{x}/Array<i32>) -> (ref{x}/i32, ref{o}/i32)", Lent, "E", "ref{y}/i32", "", "")]
    [InlineData("(uniq{x}/Option<ref{x}/i32>) -> uniq{o}/Option<ref{o}/i32>", Lent, "E", "ref{y}/i32", "", RefusedKey)]
    [InlineData("(ref{o}/i32) -> T", Place, "T", "ref{y}/i32", "", RefusedKey)]
    [InlineData("(ref{o}/i32) -> T", Place, "T", "ref{y}/i32", "T is Owned", "")]
    [InlineData("() -> ((ref{x}/Array<i32>) -> ref{o}/i32)", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", Refused)]
    [InlineData("((ref{x}/Array<i32>) -> ref{o}/i32) -> i32", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref{o}/i32) -> ref{o}/i32", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    [InlineData("(ref/Array<i32>) -> ref/i32", Place, "ref{u}/i32", "ref{y}/Array<i32>", "", "")]
    public void AnImplementationOwesWhatAHiddenFunctionPassesOn(string function, string inputs, string result, string given, string premise, string records)
        => AssertShown("Work<T>{x: x, o: o}", function, inputs, inputs, result, given, premise, records);

    [Theory]
    [InlineData("p: FAM.(Grp).Place{u}")]
    [InlineData("p: uniq/FAM.(Grp).Place{u}")]
    [InlineData("p: ref/Option<FAM.(Grp).Place{u}>")]
    [InlineData("p: Option<ref{origin v}/FAM.(Grp).Place{u}>")]
    [InlineData("p: ref/(i32, FAM.(Grp).Place{u})")]
    [InlineData("p: ref/Shelf<FAM>{u}")]
    [InlineData("p: () -> FAM.(Grp).Place{u}")]
    public void ItOwesItWhateverSpellsThePlace(string inputs) => AssertShown("Work<T>{x: x, o: o}", Finder, inputs, inputs, "ref{u}/i32", "ref{y}/Array<i32>", string.Empty, Refused);

    // So may a Type parameter of the requirement's own that a clause of it makes the place.
    [Fact]
    public void AnOwnTypeParameterMayBeThePlace()
    {
        var program = ShownProgram("Work<T>{x: x, o: o}", Finder, "p: ref/S", "p: ref/S", "ref{u}/i32", "ref{y}/Array<i32>", string.Empty).Replace("func show(", "func show<S>(", StringComparison.Ordinal);
        program = program.Replace("struct First<T>", "        S is F.(Grp).Place{u}\nstruct First<T>", StringComparison.Ordinal).Replace("        $abort", "        S is Work<T>{x: y, o: u}\n        $abort", StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines("S", program, Refused);
    }

    [Theory]
    [InlineData("Work<T>{x: x, o: o} and Has", Refused)]
    [InlineData("Has and Work<T>{x: x, o: o}", Refused)]
    [InlineData("Dictionary<string, (i32, Option<Work<T>{x: x, o: o}>)>", Refused)]
    [InlineData("ref{o}/i32", "")]
    [InlineData("DEEP", "Unsupported_Kd: Self is Show<T, ref{y}/Array<i32>, Fam<T>{y}>")]
    public void ItOwesItWhateverHoldsTheFunction(string place, string records)
        => AssertShown(place.Replace("DEEP", string.Concat(Enumerable.Repeat("Option<", 34)) + "Work<T>{x: x, o: o}" + new string('>', 34), StringComparison.Ordinal), Finder, Place, Place, "ref{u}/i32", "ref{y}/Array<i32>", string.Empty, records);

    // The form that a Contract itself fixes shows its function to every caller, in a Field too; one that a refining Contract fixes is not that of the Contract which the requirement names.
    [Theory]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o} is Rate<E>{o}", "ref/F.(Grp<E>).Place{u}", "ref/Rate<ref{y}/i32>{u}", "")]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o} is Rate<E>{o}", "ref/Shelf<E, F>{u}", "ref/Shelf<ref{y}/i32, Fam{y}>{u}", "")]
    [InlineData("Grp<E>", "contract Grp<E>\n    associate Place{origin o}\ncontract Kid<E>: Grp<E>\n    associate Grp<E>.Place{origin o} is Rate<E>{o}", "ref/F.(Grp<E>).Place{u}", "ref/Rate<ref{y}/i32>{u}", "IncompatibleContractImplementation_Kd: Self is Turn<ref{y}/i32, Fam{y}>")]
    public void AFormThatTheContractFixesIsNoSecret(string bound, string contracts, string requirement, string member, string records)
    {
        var kid = contracts.Contains("Kid", StringComparison.Ordinal);
        var program = $"struct Rate<E> {{origin o}}\n    public let rate: (ref{{o}}/i32) -> E\n{contracts}\nstruct Shelf<E, F> {{origin o}}\n    F is {bound}\n    public let at: F.({bound}).Place{{o}}\n" +
            $"struct Fam {{origin x}}\n    Self is {(kid ? "Kid" : "Grp")}<ref{{x}}/i32>\n    let one: ref{{x}}/i32\ncontract Turn<E, F>\n    F is {bound}\n    func turn(self: ref/Self, q: ref{{origin u}}/i32, p: {requirement}) -> E\n" +
            $"struct First {{origin y}}\n    Self is Turn<ref{{y}}/i32, Fam{{y}}>\n    public init() => ()\n    public func turn(self: ref/Self, q: ref{{origin u}}/i32, p: {member}) -> ref{{y}}/i32 => $abort(\"unused\")\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(requirement + kid, program, records);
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

    [Theory]
    [InlineData("", "ref/Self", "origin u", "()", "Console.writeLine(\"\\(find.first(self.names)@follow)\")", "")]
    [InlineData("", "ref/Self", "origin u", "ref{u}/string", "find.first(self.names)", "IncompatibleContractImplementation_Kd: Self is Desk")]
    [InlineData(" for ref{o}/Self", "ref{origin u}/Self", "u", "ref{u}/string", "find.first(self.names)", "")]
    public void ADeskShowsWhatItsFinderFinds(string formation, string self, string at, string result, string body, string records)
    {
        var program = Desk.Replace("$formation", formation, StringComparison.Ordinal).Replace("$self", self, StringComparison.Ordinal).Replace("$at", at, StringComparison.Ordinal).Replace("$result", result, StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines(self + result, program.Replace("$body", body, StringComparison.Ordinal), records);
    }

    // SPEC 23.1: the record names the requirement and both Origins.
    [Theory]
    [InlineData(Finder, "ref{u}/i32", "ref{y}/Array<i32>", "a function in the 4th parameter requires self.y outlives u, which show does not state")]
    [InlineData("(ref{o}/i32) -> ref{x}/i32", "E", "ref{y}/i32", "a function in the 4th parameter requires u outlives self.y, which show does not state")]
    public void ARefusedImplementationNamesBothOrigins(string function, string result, string given, string reason)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(ShownProgram("Work<T>{x: x, o: o}", function, Place, Place, result, given, string.Empty)).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.IncompatibleContractImplementation_Kd), reason, "requirement"), (error.Code, error.Label, Assert.Single(error.Related!).Role));
    }

    private static void AssertShown(string place, string function, string requirement, string member, string result, string given, string premise, string records)
        => CompilationTestHelper.AssertRecordsAtLines(place + function + requirement + result + premise, ShownProgram(place, function, requirement, member, result, given, premise), records);

    private static string ShownProgram(string place, string function, string requirement, string member, string result, string given, string premise)
        => Shown.Replace("$function", function, StringComparison.Ordinal).Replace("$place", place, StringComparison.Ordinal)
            .Replace("$requirement", requirement.Replace("FAM", "F", StringComparison.Ordinal), StringComparison.Ordinal).Replace("$member", member.Replace("FAM", "Fam<T>{y}", StringComparison.Ordinal), StringComparison.Ordinal)
            .Replace("$premise", premise.Length == 0 ? string.Empty : "\n    " + premise, StringComparison.Ordinal).Replace("-> $result\n        $abort", $"-> {result.Replace("E", given, StringComparison.Ordinal)}\n        $abort", StringComparison.Ordinal)
            .Replace("$result", result, StringComparison.Ordinal).Replace("$given", given, StringComparison.Ordinal);
}
