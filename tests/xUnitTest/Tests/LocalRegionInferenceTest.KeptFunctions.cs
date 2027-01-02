// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class LocalRegionInferenceTest
{
    // Containers that keep a function, and what a function that is handed on fills.
    private const string Keepers = """
        group Table
            public let zero: i32 = 0
        struct Row {origin s}
            public let name: ref{s}/i32
            public let score: i32
            public init(name: ref{s}/i32, score: i32)
                self.name = name
                self.score = score
        struct Hold<T, U>
            public let f: (T) -> U
            public init(f: (T) -> U) => self.f = f@move
        struct Two<T, U>
            public let f: (T) -> U
            public let g: (T) -> U
            public init(f: (T) -> U, g: (T) -> U)
                self.f = f@move
                self.g = g@move
        struct Both<T, V, U>
            public let f: (T, V) -> U
            public init(f: (T, V) -> U) => self.f = f@move
        struct Maker
            public init() => ()
            public func hold<T, U>(self: ref/Self, f: (T) -> U) -> Hold<T, U> => Hold<T, U>.init(f@move)
        struct Fill<V>
            public init() => ()
            public func empty<F is Callable<(uniq/Option<V>) -> ()>>(self: Self, set: F) -> Option<V>
                var out: Option<V> = .None
                set(out@uniq)
                return out@move
            public func lent<F is Callable<(uniq/Option<V>, ref/i32) -> ()>>(self: Self, set: F) -> Option<V>
                var out: Option<V> = .None
                set(out@uniq, Table.zero@ref)
                return out@move
            public func next<F is Callable<(V) -> V>>(self: Self, first: V, step: F) -> V
                return step(first@move)
        func hold<T, U>(f: (T) -> U) -> Hold<T, U> => Hold<T, U>.init(f@move)
        func two<T, U>(f: (T) -> U, g: (T) -> U) -> Two<T, U> => Two<T, U>.init(f@move, g@move)
        func both<T, V, U>(f: (T, V) -> U) -> Both<T, V, U> => Both<T, V, U>.init(f@move)
        func tried<T>(f: (T) -> bool, sample: T) -> Hold<T, bool>
            let passed = f(sample@move)
            return Hold<T, bool>.init(f@move)
        func show<T>(value: T) => ()
        func owned<T is Owned>(value: T) -> () => ()
        func same<T>(value: T) -> T => value@move
        func made<V, F is Callable<(uniq/Option<V>) -> ()>>(set: F) -> Option<V>
            var out: Option<V> = .None
            set(out@uniq)
            return out@move
        func passed<A, B, F is Callable<(uniq/Option<A>) -> ()>, G is Callable<(uniq/Option<A>, uniq/Option<B>) -> ()>>(first: F, second: G) -> Option<B>
            var one: Option<A> = .None
            var two: Option<B> = .None
            first(one@uniq)
            second(one@uniq, two@uniq)
            return two@move
        public func main() => ()

        """;

    // A call whose region the function that it is given fills with a's borrow (PLAN G4317).
    private const string MadeOfA = "made(func [a] (out: uniq/Option<ref/i32>) => out@follow = .Some(a))";
    private const string RowAt = "Row.init(a, 3)";
    private const string RowThen = "Row.init(b, 9)";
    private const string OverRow = "hold<ref/Row{s}, ref/i32>(func [] (r: ref/Row{s}) -> ref/i32";
    private const string OrZero = "func [] (n: ref/i32) -> ref/i32 => if n@follow > 5 => n else => Table.zero@ref";
    private const string Passes = "func [] (n: ref/i32) -> bool => n@follow > 5";
    private const string Own = Keepers + """
        group Last
            public var shown: ref{static}/i32 = Table.zero@ref
        struct Own<T, U, F is Callable<(T) -> U>>
            public let f: F
            public init(f: F) => self.f = f@move
            public func run(self: ref/Self, x: T) -> U => self.f(x@move)
        struct Beside<T, F is Callable<(T) -> ()>>
            public let first: T
            public let f: F
            public init(first: T, f: F)
                self.first = first@move
                self.f = f@move
            public func run(self: ref/Self, x: T) => self.f(x@move)
        struct Passing<T, U, F is Callable<(T) -> U>>
            public let first: T
            public let f: F
            public init(first: T, f: F)
                self.first = first@move
                self.f = f@move
        struct Pair<T, F is Callable<uniq, (T) -> ()>>
            public let a: (T) -> ()
            public var g: F
            public init(a: (T) -> (), g: F)
                self.a = a@move
                self.g = g@move
        struct Slot<T>
            public let first: T
            public let f: (T) -> ()
            public init(first: T, f: (T) -> ())
                self.first = first@move
                self.f = f@move
            public func run(self: ref/Self, x: T) => self.f(x@move)
        struct Owns<T, U>
            public init() => ()
            public func with<F is Callable<(T) -> U>>(self: Self, f: F) -> Own<T, U, F>
                return Own<T, U, F>.init(f@move)
            public func next<F is Callable<(T) -> U>>(self: Self, first: T, step: F) -> U
                return step(first@move)
            public func beside<F is Callable<(T) -> ()>>(self: Self, first: T, f: F) -> Beside<T, F>
                return Beside<T, F>.init(first@move, f@move)
            public func passing<F is Callable<(T) -> U>>(self: Self, first: T, f: F) -> Passing<T, U, F>
                return Passing<T, U, F>.init(first@move, f@move)
            public func pair<F is Callable<uniq, (T) -> ()>>(self: Self, a: (T) -> (), g: F) -> Pair<T, F>
                return Pair<T, F>.init(a@move, g@move)

        """;

    private const string Gives = "func [] (n: ref/i32) -> ref/i32 => n";
    private const string Notes = "func [] (n: ref/i32) => Last.shown = n";
    private const string Waits = "var shown = a\n    if true\n        let made = Owns<ref/i32, ()>.init().pair(func [] (n: ref{shown}/i32) => show(n), func [shown@uniq] (n: ref/i32) => shown@follow = n)\n        var two = made@move\n        ";
    private const string Given = "\n    let give = func [shown] () => shown\n    return give()";

    // SPEC 7.7.1 ("A written result Type is the function's own contract, which the body proves"), 15.4.4, 15.6.4: what a function gives back under its header, and proves by its input's
    // well-formedness or as `static`, gives the Origin that the kept function's Type leaves open no value, in each way in which it is kept. So it takes a lender that is a local, whose
    // Loan lasts as long as what it gave is read: written again behind the last read the program is valid, before it it is refused at that line alone.
    [Theory]
    [InlineData("a name", RowAt, RowThen, OverRow + " => r.name)", "kept.f(lender@ref)")]
    [InlineData("the row's own score", RowAt, RowThen, OverRow + " => r.score@ref)", "kept.f(lender@ref)")]
    [InlineData("either", RowAt, RowThen, OverRow + " => if r.score < 5 => r.name else => r.score@ref)", "kept.f(lender@ref)")]
    [InlineData("a name or a fixed zero", RowAt, RowThen, OverRow + " => if r.score > 5 => r.name else => Table.zero@ref)", "kept.f(lender@ref)")]
    [InlineData("result written", RowAt, RowThen, "hold<ref/Row{s}, ref/i32>(func [] (r: ref/Row{s}) -> ref{r}/i32 => r.name)", "kept.f(lender@ref)")]
    [InlineData("parameter omitted", RowAt, RowThen, "hold<ref/Row{s}, ref/i32>(func [] (r) -> ref/i32 => r.name)", "kept.f(lender@ref)")]
    [InlineData("exclusive", RowAt, RowThen, "hold<uniq/Row{s}, ref/i32>(func [] (r: uniq/Row{s}) -> ref/i32 => r.name)", "kept.f(lender@uniq)")]
    [InlineData("a borrow of a borrow", "a", "b", "hold<ref/ref{s}/i32, ref/i32>(func [] (r: ref/ref{s}/i32) -> ref/i32 => r@follow)", "kept.f(lender@ref)")]
    [InlineData("one lender", "3", "9", "hold<ref/i32, ref/i32>(func [] (n: ref/i32) -> ref/i32 => n)", "kept.f(lender@ref)")]
    [InlineData("a number or a fixed zero", "3", "9", "hold<ref/i32, ref/i32>(" + OrZero + ")", "kept.f(lender@ref)")]
    [InlineData("a fixed name", "Row.init(Table.zero@ref, 3)", "Row.init(Table.zero@ref, 9)", "hold<ref/Row{static}, ref/i32>(func [] (r: ref/Row{static}) -> ref/i32 => r.name)", "kept.f(lender@ref)")]
    [InlineData("Option", RowAt, RowThen, "hold<ref/Row{s}, Option<ref/i32>>(func [] (r: ref/Row{s}) -> Option<ref/i32> => .Some(r.name))", "kept.f(lender@ref)")]
    [InlineData("Tuple", RowAt, RowThen, "hold<ref/Row{s}, (ref/i32, i32)>(func [] (r: ref/Row{s}) -> (ref/i32, i32) => (r.name, r.score))", "kept.f(lender@ref)")]
    [InlineData("a second input", RowAt, RowThen, "both<ref/Row{s}, ref/Row{s}, ref/i32>(func [] (p: ref/Row{s}, q: ref/Row{s}) -> ref{p}/i32 => q.name)", "kept.f(lender@ref, lender@ref)")]
    [InlineData("a closure inside", RowAt, RowThen, OverRow + "\n        let inner = func [r] () => r.name\n        return inner()\n    )", "kept.f(lender@ref)")]
    [InlineData("a method", RowAt, RowThen, "Maker.init()." + OverRow + " => r.name)", "kept.f(lender@ref)")]
    [InlineData("a pair", RowAt, RowThen, "(" + OverRow + " => r.name), 1)", "kept.0.f(lender@ref)")]
    [InlineData("two callbacks", RowAt, RowThen, "two<ref/Row{s}, ref/i32>(func [] (r: ref/Row{s}) -> ref/i32 => r.name, func [] (r: ref/Row{s}) -> ref/i32 => r.score@ref)", "kept.g(lender@ref)")]
    [InlineData("a list", RowAt, RowThen, "[" + OverRow + " => r.name), " + OverRow + " => r.score@ref)]", "kept[1].f(lender@ref)")]
    [InlineData("one of two", RowAt, RowThen, "if a@follow > 0 => " + OverRow + " => r.name) else => " + OverRow + " => r.score@ref)", "kept.f(lender@ref)")]
    public void AKeptFunctionTakesWhatAnyCallLends(string form, string lender, string changed, string kept, string call)
    {
        var program = Keepers + $"func use {{origin s}} (a: ref{{s}}/i32, b: ref{{s}}/i32)\n    let kept = {kept}\n    var lender = {lender}\n    let given = {call}\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program + $"    show(given)\n    lender = {changed}\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{form}, written again", program + $"    lender = {changed}\n    show(given)\n", $"ComparisonLoanConflict_Kd: lender = {changed}");
    }

    // What is no bound still passes its Loan (SPEC 15.6.1, 15.6.5): what the row names is a local here, lent as long as what the kept function gave back is read.
    [Theory]
    [InlineData("show(given)\n    near = 5", "")]
    [InlineData("near = 5\n    show(given)", "ComparisonLoanConflict_Kd: near = 5")]
    public void WhatARowNamesStaysLentThroughAKeptFunction(string end, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            end,
            Keepers + $"func use()\n    var near: i32 = 1\n    let row = Row.init(near@ref, 3)\n    let kept = hold<ref/Row, ref/i32>(func [] (r: ref/Row) -> ref/i32 => r.name)\n    let given = kept.f(row@ref)\n    {end}\n",
            record);

    // The same of a function that stores a fixed borrow in what it is lent: `static outlives` whatever Origin that has, so the store gives it no value either (SPEC 15.3.6, 15.6.5).
    [Theory]
    [InlineData("let kept = hold<uniq/Option<ref/i32>, ()>(func [] (out: uniq/Option<ref/i32>) => out@follow = .Some(Table.zero@ref))")]
    [InlineData("let kept = hold<uniq/Option<ref/i32>, ()>(func [] (out) => out@follow = .Some(Table.zero@ref))")]
    [InlineData("let kept = hold(func [] (out: uniq/Option<ref/i32>) -> () => out@follow = .Some(Table.zero@ref))")]
    [InlineData("let kept: Hold<uniq/Option<ref/i32>, ()> = hold(func [] (out: uniq/Option<ref/i32>) => out@follow = .Some(Table.zero@ref))")]
    public void AKeptFunctionStoresAFixedBorrowInAnySlot(string declaration)
    {
        var program = Keepers + $"func use()\n    {declaration}\n    var near: i32 = 3\n    var slot: Option<ref/i32> = .Some(near@ref)\n    kept.f(slot@uniq)\n";
        CompilationTestHelper.AssertRecordsAtLines(declaration, program + "    show(slot)\n    near = 4\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{declaration}, written again", program + "    near = 4\n    show(slot)\n", "ComparisonLoanConflict_Kd: near = 4");
    }

    // SPEC 15.3.6, 10.8: a relation that a function which is handed on cannot prove by itself is evidence: a captured borrow that it stores or gives back, and an argument beside it.
    // SPEC 15.2.3, 15.6.5: an Origin that nothing gives a value, a fixed borrow stored there included, is not Owned and is fixed without a premise in a nested body, however the function is kept.
    [Theory]
    [InlineData("stored", "let got = Fill<ref/i32>.init().empty(func [a] (out) => out@follow = .Some(a))", "let read = func [got] () -> Option<ref{a}/i32> => got", true)]
    [InlineData("stored", "let got = Fill<ref/i32>.init().empty(func [a] (out) => out@follow = .Some(a))", "owned(got)", false)]
    [InlineData("a fixed one stored", "let got = Fill<ref/i32>.init().empty(func [] (out) => out@follow = .Some(Table.zero@ref))", "owned(got)", false)]
    [InlineData("a fixed one stored under a header", "let got = Fill<ref/i32>.init().empty(func [] (out: uniq/Option<ref/i32>) => out@follow = .Some(Table.zero@ref))", "owned(got)", false)]
    [InlineData("a fixed one stored where the Origin is written", "let got = Fill<ref{static}/i32>.init().empty(func [] (out) => out@follow = .Some(Table.zero@ref))", "owned(got)", true)]
    [InlineData("a captured one given back", "let got = Fill<ref/i32>.init().next(Table.zero@ref, func [a] (n: ref/i32) -> ref/i32 => a)", "let read = func [got] () -> ref{a}/i32 => got", true)]
    [InlineData("a captured one given back", "let got = Fill<ref/i32>.init().next(Table.zero@ref, func [a] (n: ref/i32) -> ref/i32 => a)", "owned(got)", false)]
    [InlineData("a fixed sample", "let kept = tried<ref/i32>(" + Passes + ", Table.zero@ref)", "owned(kept@move)", true)]
    [InlineData("no sample", "let kept = hold<ref/i32, bool>(" + Passes + ")", "owned(kept@move)", false)]
    [InlineData("a number or a fixed zero", "let kept = hold<ref/i32, ref/i32>(" + OrZero + ")", "owned(kept@move)", false)]
    [InlineData("a number or a fixed zero, inferred", "let kept = hold(" + OrZero + ")", "owned(kept@move)", false)]
    [InlineData("a number or a fixed zero, the Type at the local", "let kept: Hold<ref/i32, ref/i32> = hold(" + OrZero + ")", "owned(kept@move)", false)]
    public void WhatNoSignatureTellsGivesAnOriginItsValue(string form, string declaration, string use, bool valid)
        => CompilationTestHelper.AssertRecordsAtLines($"{form}: {use}", Keepers + $"func use(a: ref/i32)\n    {declaration}\n    {use}\n", valid ? string.Empty : $"UnprovenConstraint_Kd: {use}");

    // SPEC 15.6.5: what a function stores outlives what the local that it fills goes on to, a `var` local's region too, which the function's own body reads as its value: a caller that is promised
    // another's borrow would else read freed memory.
    [Theory]
    [InlineData("let got = Fill<ref/i32>.init().empty(func [a] (out) => out@follow = .Some(a))")]
    [InlineData("var got = Fill<ref/i32>.init().empty(func [a] (out) => out@follow = .Some(a))")]
    [InlineData("var got: Option<ref/i32> = Fill<ref/i32>.init().empty(func [a] (out) => out@follow = .Some(a))")]
    [InlineData("let got: Option<ref{origin g}/i32>\n    got = Fill<ref{g}/i32>.init().empty(func [a] (out) => out@follow = .Some(a))")]
    [InlineData("var kept = a\n    var got = Fill<ref/i32>.init().empty(func [kept] (out) => out@follow = .Some(kept))")]
    [InlineData("var got = Fill<ref/i32>.init().empty(func [a] (out)\n        var put = func [out, a] () => out@follow = .Some(a)\n        put()\n    )")]
    [InlineData("let got = " + MadeOfA)]
    [InlineData("var got = " + MadeOfA)]
    [InlineData("let got: Option<ref/i32> = " + MadeOfA)]
    [InlineData("var got: Option<ref/i32> = " + MadeOfA)]
    [InlineData("var got: Option<ref/i32> = .None\n    got = " + MadeOfA)]
    [InlineData("let got: Option<ref/i32>\n    got = " + MadeOfA)]
    [InlineData("let got = same(" + MadeOfA + ")")]
    [InlineData("var kept = a\n    let got = made(func [kept] (out: uniq/Option<ref/i32>) => out@follow = .Some(kept))")]
    [InlineData("let got = made(func [a] (out: uniq/Option<ref/i32>)\n        var put = func [out, a] () => out@follow = .Some(a)\n        put()\n    )")]
    [InlineData("let got = passed(func [a] (out: uniq/Option<ref/i32>) => out@follow = .Some(a), func [] (from: uniq/Option<ref/i32>, to: uniq/Option<ref/i32>) => to@follow = from@follow)")]
    [InlineData("let got = made(func [a] (out: uniq/Option<ref/i32>)\n        out@follow = .Some(a)\n        let now = out@follow\n        show(now)\n    )")]
    [InlineData("var got = made(func [a] (out: uniq/Option<ref/i32>)\n        let was = out@follow\n        out@follow = .Some(a)\n        show(was)\n    )")]
    public void WhatAFunctionStoresOutlivesWhereItsLocalGoes(string declaration)
    {
        CompilationTestHelper.AssertRecordsAtLines(declaration, Keepers + $"func filled(a: ref/i32, b: ref/i32) -> Option<ref{{a}}/i32>\n    {declaration}\n    return got\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(declaration, Keepers + $"func filled(a: ref/i32, b: ref/i32) -> Option<ref{{b}}/i32>\n    {declaration}\n    return got\n", "UnprovenOriginRelation_Kd: return got");
    }

    // SPEC 15.6.3: what a function stores in what its call makes stays lent there.
    [Theory]
    [InlineData("let got = " + MadeOfA)]
    [InlineData("var got = " + MadeOfA)]
    [InlineData("let got = passed(func [a] (out: uniq/Option<ref/i32>) => out@follow = .Some(a), func [] (from: uniq/Option<ref/i32>, to: uniq/Option<ref/i32>) => to@follow = from@follow)")]
    public void WhatAFunctionStoresStaysLentInWhatItsCallMakes(string declaration)
    {
        var program = Keepers + $"func use()\n    var near: i32 = 7\n    let a = near@ref\n    {declaration}\n";
        CompilationTestHelper.AssertRecordsAtLines(declaration, program + "    show(got)\n    near = 8\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{declaration}, written again", program + "    near = 8\n    show(got)\n", "ComparisonLoanConflict_Kd: near = 8");
    }

    // SPEC 15.6.5: a function inside the one that fills gives the Origin a value with what the function around both is lent, an Origin of the region's own body, and none with what the
    // filling one is lent at its call, which no Type of that body names.
    [Theory]
    [InlineData("a", "a", "")]
    [InlineData("", "n", "UnprovenOriginRelation_Kd: var put = func [slot, n] () => slot@follow = .Some(n)")]
    public void AFunctionInsideTheFillingOneBoundsByWhatIsLentAroundBoth(string captured, string stored, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            stored,
            Keepers + $"func use(a: ref/i32)\n    let got = Fill<ref/i32>.init().lent(func [{captured}] (slot, n)\n        var put = func [slot, {stored}] () => slot@follow = .Some({stored})\n        put()\n    )\n    show(got)\n",
            record);

    // SPEC 15.4.4: an Origin that a local's initializer omits is a region of the local from its declaration on, also where a use after it names the Origin: the contract of a function kept at its
    // own Type `F`, compared at a call of the local's method, a call of the function by its Field, and what such a call gives.
    [Theory]
    [InlineData("the number", "let step = Owns<ref/i32, ref/i32>.init().with(" + Gives + ")", "step.run(near@ref)")]
    [InlineData("the number, no header", "let step = Owns<ref/i32, ref/i32>.init().with(func [] (n) => n)", "step.run(near@ref)")]
    [InlineData("the number, by the Field", "let step = Owns<ref/i32, ref/i32>.init().with(" + Gives + ")", "step.f(near@ref)")]
    [InlineData("the number, in a var", "var step = Owns<ref/i32, ref/i32>.init().with(" + Gives + ")", "step.run(near@ref)")]
    [InlineData("the number or a fixed zero", "let step = Owns<ref/i32, ref/i32>.init().with(" + OrZero + ")", "step.run(near@ref)")]
    [InlineData("the number or a fixed zero, moved into a var", "let made = Owns<ref/i32, ref/i32>.init().with(" + OrZero + ")\n    var step = made@move", "step.run(near@ref)")]
    [InlineData("given through a function", "", "Owns<ref/i32, ref/i32>.init().next(near@ref, " + Gives + ")")]
    public void AFunctionKeptAtItsOwnTypeIsReadAtItsLocalsOrigins(string form, string declaration, string call)
    {
        var program = Own + $"func use()\n    var near: i32 = 7\n    {declaration}\n    let given = {call}\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program + "    show(given)\n    near = 8\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{form}, written again", program + "    near = 8\n    show(given)\n", "ComparisonLoanConflict_Kd: near = 8");
    }

    // The verdicts of a function kept in a slot `(T) -> ()`: a second borrow beside the one that fixed the Origin, and the step moved into a `var`.
    [Theory]
    [InlineData("step.run(near@ref)")]
    [InlineData("step.run(step.first)")]
    [InlineData("var next = step@move\n    next.run(near@ref)")]
    public void AFunctionKeptAtItsOwnTypeTakesWhatTheSameOneInASlotTakes(string use)
    {
        foreach (var made in (string[])["Owns<ref/i32, ()>.init().beside(first@ref, func [] (n: ref/i32) => show(n))", "Slot<ref/i32>.init(first@ref, func [] (n: ref/i32) => show(n))"])
        {
            CompilationTestHelper.AssertRecordsAtLines($"{use}: {made}", Own + $"func use()\n    let first: i32 = 1\n    let near: i32 = 7\n    let step = {made}\n    {use}\n", string.Empty);
        }
    }

    // Where the declaration gave that Origin the value `static`, a local is lent to nothing that keeps it: accepted before, and read after its storage was freed. The method's call has the records
    // that it has where the initializer writes `static`: the clause that is not proven, and the relation that the call leaves to the body.
    [Theory]
    [InlineData("step.run(Table.zero@ref)", "")]
    [InlineData("step.f(Table.zero@ref)", "")]
    [InlineData("step.run(near@ref)", "UnprovenConstraint_Kd: step.run(near@ref) | UnsatisfiedOriginRelation_Kd: step.run(near@ref)")]
    [InlineData("step.f(near@ref)", "UnsatisfiedOriginRelation_Kd: step.f(near@ref)")]
    public void AFunctionKeptAtItsOwnTypeKeepsTheValueOfItsLocalsOrigin(string call, string record)
    {
        foreach (var made in (string[])[$"let step = Owns<ref/i32, ()>.init().beside(Table.zero@ref, {Notes})", "let step = Owns<ref/i32, ()>.init().beside(Table.zero@ref, func [] (n) => Last.shown = n)", "let step = Owns<ref{static}/i32, ()>.init().beside(Table.zero@ref, func [] (n) => Last.shown = n)"])
        {
            CompilationTestHelper.AssertRecordsAtLines($"{call}: {made}", Own + $"func use()\n    let near: i32 = 7\n    {made}\n    {call}\n", record);
        }
    }

    // Where the declaration made that Origin a meet, what the function gives back outlives no operand alone; where its value waits for the body's end, what the function stores is stored under it.
    // Each was accepted before; by the second a freed number was read.
    [Theory]
    [InlineData("c: bool, a: ref/i32, b: ref/i32) -> ref{a and b}", "let step = Owns<ref/i32, ref/i32>.init().passing(if c => a else => b, " + Gives + ")\n    return step.f(a)", "")]
    [InlineData("c: bool, a: ref/i32, b: ref/i32) -> ref{a}", "let step = Owns<ref/i32, ref/i32>.init().passing(if c => a else => b, " + Gives + ")\n    return step.f(a)", "UnprovenOriginRelation_Kd: return step.f(a)")]
    [InlineData("a: ref/i32, b: ref/i32) -> ref{a}", Waits + "two.g(a)" + Given, "")]
    [InlineData("a: ref/i32, b: ref/i32) -> ref{a}", Waits + "two.g(b)" + Given, "UnprovenOriginRelation_Kd: two.g(b) | UnprovenOriginRelation_Kd: return give()")]
    public void AFunctionKeptAtItsOwnTypeIsBoundByWhatItsLocalsOriginIs(string header, string body, string record)
        => CompilationTestHelper.AssertRecordsAtLines($"{header}: {body}", Own + $"func use({header}/i32\n    {body}\n", record);

    // The place that a sample gives the Type parameter stands beside the input's, written or inferred: the sample's Origin is the kept function's.
    [Theory]
    [InlineData("tried<ref/i32>(")]
    [InlineData("tried(")]
    public void ASampleFixesTheOriginOfAKeptFunction(string maker)
        => CompilationTestHelper.AssertRecordsAtLines(
            maker,
            Keepers + $"func use(a: ref/i32)\n    let kept = {maker}{Passes}, a)\n    let near: i32 = 9\n    show(kept.f(near@ref))\n",
            "UnsatisfiedOriginRelation_Kd: show(kept.f(near@ref))");
}
