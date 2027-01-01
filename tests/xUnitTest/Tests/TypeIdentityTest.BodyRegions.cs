// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.3.6, 15.6.5 (DECISIONS Q72; PLAN G3956): where one of two Origins that an identity or a Contract's argument compares at a use is, or holds, a region that the
// body infers, their equality is a relation of that body and is judged with all the others, those of later statements too; it takes no part in a candidate. Two finite Origins and
// two raw Borrows agree by the premises alone (TwoRawBorrowsNeverAgreeByBeingAnchors).
public partial class TypeIdentityTest
{
    // The everyday uses of one holder whose Origin the body infers: each row says what its program does. The statement that a record names, written before the last line, ends or changes what the
    // holder has, and is refused.
    private const string Everyday = """
        group Words
            public func size(text: ref/string) -> isize => Text.utf8(text).length
        contract Visitor<T>
            func visit(self: uniq/Self, item: T)
        struct Longest {origin w}
            Self is Visitor<ref{w}/string>
            public var word: ref{w}/string
            public init(word: ref{w}/string) => self.word = word
            public func visit(self: uniq/Self, item: ref{w}/string)
                if Words.size(item) > Words.size(self.word) => self.word = item
        struct Page {origin w}
            Self is Visitor<ref{w}/string>
            public var lines: Array<ref{w}/string>
            public init() => self.lines = []
            public func visit(self: uniq/Self, item: ref{w}/string) => self.lines.append(item)
        struct Dial {origin r}
            Self is Visitor<ref{r}/i32>
            public var last: ref{r}/i32
            public init(first: ref{r}/i32) => self.last = first
            public func visit(self: uniq/Self, item: ref{r}/i32) => self.last = item
        struct Last {origin w}
            Self is Visitor<ref{w}/string>
            Self is Knows<ref{w}/string>
            public var item: Option<ref{w}/string>
            public init() => self.item = .None
            public func visit(self: uniq/Self, item: ref{w}/string) => self.item = .Some(item)
            public func knows(self: ref/Self, item: ref{w}/string) -> bool
                return match self.item
                    .Some(let old) => old == item
                    .None => false
        contract Knows<T>
            func knows(self: ref/Self, item: T) -> bool
        contract Stack<T>
            func push(self: uniq/Self, item: T)
            func take(self: uniq/Self) -> Option<T>
        struct ArrayStack<T>
            Self is Stack<T>
            var items: Array<T>
            public init() => self.items = []
            public func push(self: uniq/Self, item: T) => self.items.append(item@move)
            public func take(self: uniq/Self) -> Option<T> => self.items.pop()
        struct Node
            public let value: i32
            public let children: Array<Node>
            public init(value: i32, children: Array<Node>)
                self.value = value
                self.children = children@move
        func walk<V>(words: ref{origin w}/Array<string>, visitor: uniq/V)
            V is Visitor<ref{w}/string>
            for word in words => visitor.visit(word)
        func copyAll<I, V>(items: I, into: uniq/V)
            I is Iterator
            V is Visitor<I.(Iterator).Item>
            var rest = items@move
            loop
                match rest.next()
                    .Some(let item) => into.visit(item@move)
                    .None => return
        func show<V, T>(visitor: uniq/V, item: T)
            V is Visitor<T>
            visitor.visit(item@move)
        func warn<V>(visitor: uniq/V, text: ref{origin t}/string)
            V is Visitor<ref{t}/string>
            visitor.visit(text)
        func seenBefore<S>(store: uniq/S, word: ref{origin w}/string) -> bool
            S is Visitor<ref{w}/string>
            S is Knows<ref{w}/string>
            let seen = store.knows(word)
            store.visit(word)
            return seen
        func longest<I>(words: I, start: ref{origin a}/string) -> ref{a}/string
            I is Iterator
            I.(Iterator).Item is ref{a}/string
            var rest = words@move
            var best = start
            loop
                match rest.next()
                    .Some(let word)
                        if Words.size(word) > Words.size(best) => best = word
                    .None => return best
        func pick<T, U>(old: T, new: U, better: bool) -> T
            T is U
            return if better => new@move else => old@move
        func total<S>(root: ref{origin t}/Node, stack: uniq/S) -> i32
            S is Stack<ref{t}/Node>
            var sum: i32 = 0
            stack.push(root)
            loop
                match stack.take()
                    .Some(let node)
                        sum += node.value
                        for child in node.children => stack.push(child)
                    .None => return sum
        public func main()
            var fruit: Array<string> = ["pear", "strawberry", "fig"]
            var trees: Array<string> = ["oak", "horse chestnut"]
            let morning: i32 = 12
            var evening: i32 = 17

        """;

    [Theory]
    [InlineData("the longest word of a list, by a visitor", "var best = Longest.init(fruit[0]@ref)\nwalk(fruit@ref, best@uniq)\nConsole.writeLine(best.word)", "CallActivationConflict_Kd: fruit.clear()")]
    [InlineData("the longest word of two lists, by one visitor", "var best = Longest.init(fruit[0]@ref)\nwalk(fruit@ref, best@uniq)\nwalk(trees@ref, best@uniq)\nConsole.writeLine(best.word)", "CallActivationConflict_Kd: trees.clear()")]
    [InlineData("a closure that prints the longest word", "let report = func [fruit@ref] ()\n    var best = Longest.init(fruit[0]@ref)\n    walk(fruit, best@uniq)\n    Console.writeLine(best.word)\nreport()", "")]
    [InlineData("the longest word of two lists, by their iterators", "var best = fruit[0]@ref\nbest = longest(fruit.iterate(), best)\nbest = longest(trees.iterate(), best)\nConsole.writeLine(best)", "CallActivationConflict_Kd: trees.clear()")]
    [InlineData("a page that takes the words of a list", "var page = Page.init()\ncopyAll(fruit.iterate(), page@uniq)\nfor line in page.lines => Console.writeLine(line@follow)", "CallActivationConflict_Kd: fruit.clear()")]
    [InlineData("the sum of a tree, by a stack of its nodes", "let tree = Node.init(1, [Node.init(2, []), Node.init(3, [Node.init(4, [])])])\nvar stack: ArrayStack<ref/Node> = ArrayStack.init()\nConsole.writeLine(\"\\(total(tree@ref, stack@uniq))\")", "")]
    [InlineData("the words that follow themselves, by the last one seen", "var last = Last.init()\nfor word in fruit\n    if seenBefore(last@uniq, word) => Console.writeLine(word)", "")]
    [InlineData("the longest word so far, in a `var`", "var best = fruit[0]@ref\nfor word in fruit => best = pick(best, word, Words.size(word) > Words.size(best))\nConsole.writeLine(best)", "CallActivationConflict_Kd: fruit.clear()")]
    [InlineData("a dial that shows the last value given", "var dial = Dial.init(morning@ref)\nshow(dial@uniq, evening@ref)\nConsole.writeLine(\"\\(dial.last@follow)\")", "ComparisonLoanConflict_Kd: evening = 0")]
    [InlineData("the last warning given", "var log = Last.init()\nwarn(log@uniq, fruit[0]@ref)\nwarn(log@uniq, trees[0]@ref)\nif log.knows(trees[0]@ref) => Console.writeLine(\"oak\")", "")]
    public void AHolderIsUsedByAContract(string does, string body, string record)
    {
        var lines = body.Split('\n');
        CompilationTestHelper.AssertRecordsAtLines(does, Everyday + Indented(lines), string.Empty);
        if (record.Length != 0)
        {
            CompilationTestHelper.AssertRecordsAtLines($"{does}, changed", Everyday + Indented([.. lines[..^1], record[(record.IndexOf(": ", StringComparison.Ordinal) + 2)..], lines[^1]]), record);
        }

        static string Indented(string[] lines) => string.Concat(lines.Select(static x => $"    {x}\n"));
    }

    // The Types of the rows below: their clause makes two Types one, and gives out the value that came in by the second.
    private const string Formed = """
        struct Same<T, U>
            T is U
            T is Copy
            public let seed: T
            public let item: U
            public init(seed: T, item: U)
                self.seed = seed
                self.item = item
            public func give(self: ref/Self) -> T => self.item
            public func again(self: ref/Self) -> Same<T, U> => Same.init(self.seed, self.item)
        func make<T, U>(seed: T, item: U) -> Same<T, U>
            T is U
            T is Copy
            return Same.init(seed, item)
        func cast<T, U>(seed: T, item: U) -> T
            T is U
            T is Copy
            return item
        func put<T, U>(slot: uniq/T, item: U)
            T is U
            slot@follow = item@move
        func twin<K>(x: K, y: K) -> Same<K, K>
            K is Copy
            return Same.init(x, y)
        struct Keep<S>
            public var slot: S
            public init(slot: S) => self.slot = slot@move
        enum Pick<T, U>
            T is U
            T is Copy
            Two(T, U)
            public func give(self: ref/Self) -> T
                match self
                    .Two(_, let item) => return item@follow
        struct Two<T, U>
            T is U
            T is Copy
            U is Copy
            let a: T
            let b: U
            public init(a: T, b: U)
                self.a = a
                self.b = b
            public computed pair: Same<T, U>
                get() => Same.init(self.a, self.b)
        contract Keeps<T>
            func keep(self: uniq/Self, item: T)
        struct Kept {origin w}
            Self is Keeps<ref{w}/i32>
            public var last: Option<ref{w}/i32>
            public init() => self.last = .None
            public func keep(self: uniq/Self, item: ref{w}/i32) => self.last = .Some(item)
        struct Drawer<S, E> {origin u}
            S is Keeps<E>
            public let inner: uniq{u}/S
            public init(inner: uniq{u}/S, sample: E) => self.inner = inner
            public func put(self: uniq/Self, item: E) => self.inner.keep(item@move)

        """;

    // SPEC 8.2.3, 15.3.6, 15.6.1 (PLAN G4012, G4014): whatever in a body forms a Type, or takes a function as a value, owes its clauses as a call owes its own, so their relations over the regions of the
    // body are judged with all the others. Each program gives out a Borrow of `near` through the clause; it is refused where `near` ends before the Borrow is read. Fail-before: each valid one was refused
    // for the clause, but "one var twice" and "one name for both", which guard.
    [Theory]
    [InlineData("a construction", "", "let s = Same.init(a, b)\nout = .Some(s.give())", "")]
    [InlineData("a written Type", "", "let s: Same<ref/i32, ref/i32> = Same.init(a, b)\nout = .Some(s.give())", "")]
    [InlineData("the result of a call, used at once", "", "out = .Some(make(a, b).give())", "")]
    [InlineData("a Pattern", "", "match Option.Some(Same.init(a, b))\n    .Some(let s) => out = .Some(s.give())\n    .None => ()", "")]
    [InlineData("a for slot", "", "for s in [Same.init(a, b)] => out = .Some(s.give())", "")]
    [InlineData("a Case", "", "let s = Pick.Two(a, b)\nout = .Some(s.give())", "")]
    [InlineData("a Property", "", "let s = Two.init(a, b)\nout = .Some(s.pair.give())", "")]
    [InlineData("a Type that makes another of itself", "", "let s = Same.init(a, b)\nout = .Some(s.again().give())", "")]
    [InlineData("a Field of an outer value", "var c = far[1]@ref\nvar keep = Keep.init(Same.init(c, c))", "keep.slot = Same.init(a, b)", "out = .Some(keep.slot.give())")]
    [InlineData("an element of an outer list", "var c = far[1]@ref\nvar list = [Same.init(c, c)]", "list.append(Same.init(a, b))", "for s in list => out = .Some(s.give())")]
    [InlineData("a Contract's argument, the keeper outside", "var kept = Kept.init()", "var d = Drawer.init(kept@uniq, b)\nd.put(b)", "out = kept.last")]
    [InlineData("a function as a value", "", "let m: (ref{origin t}/i32, ref{origin u}/i32) -> ref{t}/i32 = cast\nout = .Some(m(a, b))", "")]
    [InlineData("a function as a value, which writes", "var best = far[1]@ref", "let m: (uniq/ref{origin t}/i32, ref{origin u}/i32) -> () = put\nm(best@uniq, b)", "out = .Some(best)")]
    [InlineData("one branch makes the pair, the other casts", "", "b = far[1]@ref\nif far[0] == 1\n    let s = Same.init(a, b)\n    out = .Some(s.give())\nelse\n    b = near[0]@ref\n    out = .Some(cast(a, b))", "")]
    [InlineData("one var twice, in a Closure", "", "let mk = func [b] ()\n    var b2 = b\n    return Same.init(b2, b2)\nout = .Some(mk().give())", "")]
    [InlineData("one name for both", "", "out = .Some(twin(a, b).give())", "")]
    public void ATypeThatABodyFormsIsJudgedWithTheBody(string does, string before, string body, string after)
    {
        const string Near = "let near: Array<i32> = [11, 12]\n";
        foreach (var ends in new[] { false, true })
        {
            var program = Formed + "public func main()\n    let far: Array<i32> = [343, 7]\n" + (ends ? string.Empty : "    " + Near) + "    var out: Option<ref/i32> = .None\n" + Indented(before, 4) + "    if far.length == 2\n" + (ends ? "        " + Near : string.Empty) +
                "        var a = far[0]@ref\n        var b = near[0]@ref\n" + Indented(body, 8) + Indented(after, 4) + "    match out\n        .Some(let x) => Console.writeLine(\"\\(x@follow)\")\n        .None => ()\n";
            CompilationTestHelper.AssertRecordsAtLines($"{does}, {(ends ? "near ends" : "near stays")}", program, ends ? "ComparisonLoanConflict_Kd: " + Near.TrimEnd() : string.Empty);
        }

        static string Indented(string lines, int by) => lines.Length == 0 ? lines : string.Concat(lines.Split('\n').Select(x => $"{new string(' ', by)}{x}\n"));
    }

    // The same where the lender is written, not ended: one branch makes the pair, the other casts, and the list grows after the last read of the cast, or before it.
    [Theory]
    [InlineData("Console.writeLine(\"\\(x@follow)\")\n        list.append(9)", "")]
    [InlineData("list.append(9)\n        Console.writeLine(\"\\(x@follow)\")", "CallActivationConflict_Kd: list.append(9)")]
    public void ALenderIsWrittenBesideABranchThatFormsTheType(string last, string record)
    {
        var program = Formed + "public func main()\n    var list: Array<i32> = [343, 7]\n    let far: Array<i32> = [5, 6]\n    var a = far[0]@ref\n    var b = list[1]@ref\n    if far.length == 1\n" +
            $"        let s = Same.init(a, b)\n        Console.writeLine(\"\\(s.give()@follow)\")\n    else\n        let x = cast(a, b)\n        {last}\n    Console.writeLine(\"\\(list.length)\")\n";
        CompilationTestHelper.AssertRecordsAtLines(last, program, record);
    }

    // The everyday forms: a reader that holds a list and a page, and a fold that is given a generic step by its name.
    [Theory]
    [InlineData("Reader", "var reader = Reader.init(words.iterate(), Page.init())\n    reader.run()\n    for line in reader.page.lines => Console.writeLine(line@follow)")]
    [InlineData("Fold", "var page = Page.init()\n    fold(words.iterate(), page@uniq, put)\n    for line in page.lines => Console.writeLine(line@follow)")]
    public void TheLongWordsAreCopied(string name, string body)
    {
        var program =
            "group Words\n    public func size(text: ref/string) -> isize => Text.utf8(text).length\ncontract Collector<T>\n    func add(self: uniq/Self, item: T)\n" +
            "struct Page {origin p}\n    Self is Collector<ref{p}/string>\n    public var lines: Array<ref{p}/string>\n    public init() => self.lines = []\n    public func add(self: uniq/Self, item: ref{p}/string)\n        if Words.size(item) > 3 => self.lines.append(item)\n" +
            "struct Reader<I, C>\n    I is Iterator\n    C is Collector<I.(Iterator).Item>\n    var items: I\n    public var page: C\n    public init(items: I, page: C)\n        self.items = items@move\n        self.page = page@move\n" +
            "    public func run(self: uniq/Self)\n        loop\n            match self.items.next()\n                .Some(let item) => self.page.add(item@move)\n                .None => return\n" +
            "func put<C, T>(page: uniq/C, item: T)\n    C is Collector<T>\n    page.add(item@move)\nfunc fold<I, S, F>(items: I, state: uniq/S, step: F)\n    I is Iterator\n    F is Callable<(uniq/S, I.(Iterator).Item) -> ()>\n" +
            "    var rest = items@move\n    loop\n        match rest.next()\n            .Some(let item) => step(state, item@move)\n            .None => return\n" +
            $"public func main()\n    let words: Array<string> = [\"pear\", \"strawberry\", \"fig\"]\n    {body}\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityFormed" + name, program, "pear\nstrawberry\n");
    }

    // One iterator over two lists, made and handed on by generic functions. The contract of `count` holds positions of the call beside the lending of `next`: fail-before in a Debug build, where the two atoms
    // had no order (Binding.CompareOrigins).
    [Fact]
    public void TheWordsOfTwoListsAreCounted()
    {
        const string Clauses = "    A is Iterator\n    B is Iterator\n    A.(Iterator).Item is B.(Iterator).Item\n";
        const string Program = $"struct Chain<A, B>\n{Clauses}    Self is Iterator\n    associate Iterator.Item is A.(Iterator).Item\n    var first: A\n    var second: B\n" +
            "    public init(first: A, second: B)\n        self.first = first@move\n        self.second = second@move\n    public func next(self: uniq/Self) -> Option<A.(Iterator).Item>\n" +
            "        match self.first.next()\n            .Some(let item) => return .Some(item@move)\n            .None => return self.second.next()\n" +
            $"func chain<A, B>(first: A, second: B) -> Chain<A, B>\n{Clauses}    return Chain.init(first@move, second@move)\n" +
            "func count<I>(items: uniq/I) -> i32\n    I is Iterator\n    var n: i32 = 0\n    loop\n        match items.next()\n            .Some(_) => n += 1\n            .None => return n\n" +
            "public func main()\n    let fruit: Array<string> = [\"pear\", \"fig\"]\n    let trees: Array<string> = [\"oak\"]\n    var left = fruit.iterate()\n    var right = trees.iterate()\n" +
            "    var all = chain(left@move, right@move)\n    Console.writeLine(\"\\(count(all@uniq))\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityFormedChain", Program, "3\n");
    }

    private const string Boxes = "contract Hold<E>\n    func put(self: uniq/Self, e: E)\nstruct Box {origin c}\n    Self is Hold<ref{c}/i32>\n    public var v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func put(self: uniq/Self, e: ref{c}/i32) => self.v = e\nfunc store<B, E>(b: uniq/B, e: E)\n    B is Hold<E>\n    b.put(e@move)\ncontract Sink<E>\n    func take(self: uniq/Self, e: E) -> ()\nstruct Last {origin a, origin o}\n    a outlives o\n    Self is Sink<ref{a}/i32>\n    let s: uniq{o}/ref{a}/i32\n    public init(s: uniq{o}/ref{a}/i32) => self.s = s\n    public func take(self: uniq/Self, e: ref{a}/i32) -> () => self.s@follow = e\nfunc each<F>(x: ref{origin p}/i32, cb: uniq/F) -> ()\n    F is Sink<ref{p}/i32>\n    cb.take(x)\nfunc latest<T, U>(old: T, new: U) -> U\n    T is U\n    return old@move\nstruct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n    public func put<U>(self: uniq/Self, u: U)\n        U is T\n        self.v = u@move\ncontract Same<E>\n    func same(self: ref/Self, e: E) -> bool\nstruct Key {origin c}\n    Self is Same<ref{c}/i32>\n    public let v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func same(self: ref/Self, e: ref{c}/i32) -> bool => self.v@follow == e@follow\nfunc ask<B, E>(b: ref/B, e: E) -> bool\n    B is Same<E>\n    return b.same(e@move)\n";

    private const string Opts = "group Fixed\n    public let ten: i32 = 10\ncontract Has\n    associate Item\nstruct Opt {origin d}\n    Self is Has\n    associate Item is Option<ref{d}/i32>\n    public init() => ()\nfunc put<J>(h: ref/J, cell: uniq/J.(Has).Item, y: Option<ref{origin b}/i32>) -> ()\n    J is Has\n    J.(Has).Item is Option<ref{b}/i32>\n    cell@follow = y\nfunc st<T>(v: T) -> Option<ref{static}/i32>\n    T is Option<ref{static}/i32>\n    return v@move\ncontract Conv<X>\n    func conv(self: ref/Self, x: X) -> Option<ref{static}/i32>\nstruct Cs\n    Self is Conv<Option<ref{static}/i32>>\n    public init() => ()\n    public func conv(self: ref/Self, x: Option<ref{static}/i32>) -> Option<ref{static}/i32> => x\nfunc sc<K, T>(k: K, v: T) -> Option<ref{static}/i32>\n    K is Conv<T>\n    return k.conv(v@move)\nfunc pair<T, U>(v: T, w: U) -> i32\n    T is Option<ref{static}/i32>\n    T is U\n    return 1\nfunc fill(c: uniq/Option<ref{origin a}/i32>, x: ref{a}/i32) -> () => c@follow = .Some(x)\nstruct S\n    public var x: i32\n    public init() => self.x = 7\n";

    private const string Meets = "alias First\nalias Second\ncontract Has\n    associate Item\nstruct One {origin d}\n    Self is Has\n    associate Item is ref{d}/i32\n    public init() => ()\nfunc one<J>(h: ref/J, y: ref{origin b}/i32) -> ref{b}/i32\n    J is Has\n    J.(Has).Item is ref{b}/i32\n    return y\nfunc or2<J>(h: ref/J, y: ref{origin b}/i32, z: ref{origin c}/i32) -> i32\n    J is Has\n    J.(Has).Item is ref{b}/i32 or ref{c}/i32\n    return y@follow\nfunc apart<J, K>(h: ref/J, g: ref/K, y: ref{origin b}/i32) -> i32\n    J is Has\n    K is Has\n    J.(Has).Item is ref{b}/i32\n    K.(Has).Item is not ref{b}/i32\n    return 1\ninternal group First\n    internal func pick<J>(h: ref/J, y: ref{origin b}/i32) -> i32\n        J is Has\n        J.(Has).Item is ref{b}/i32\n        return 1\ninternal group Second\n    internal func pick<J>(h: ref/J, y: ref{origin b}/i32, z: i32 = 0) -> i32\n        J is Has\n        return 2\nstruct Cw<T> {origin d}\n    public let g: Option<ref{d}/i32>\n    public init() => self.g = .None\n    Self is Has when T is ref{d}/i32\n        associate Item is ref{d}/i32\n";

    [Theory]
    // Valid: the holder is a `var`, whose Origin the body infers.
    [InlineData("box-v", "func at() -> i32\n    let one: i32 = 1\n    let two: i32 = 2\n    var b = Box.init(one@ref)\n    store(b@uniq, two@ref)\n    return b.v@follow\n", "")]
    [InlineData("his-v", "func at(r: ref{origin w}/i32, s: uniq/ref{w}/i32) -> ()\n    var f = Last.init(s)\n    each(r, f@uniq)\n", "")]
    [InlineData("two-v", "func at(a: ref{origin e}/i32, b: ref{e}/i32) -> ref{e}/i32\n    var x = a\n    x = b\n    let y: ref{e}/i32 = b\n    return latest(x, y)\n", "")]
    [InlineData("mth-v", "func at() -> i32\n    let one: i32 = 1\n    let two: i32 = 2\n    var c = Cell.init(one@ref)\n    c.put(two@ref)\n    return c.v@follow\n", "")]
    [InlineData("rsv-v", "func at(p: raw/i32, q: raw/i32, x: ref{origin k}/i32) -> ref{k}/i32\n    unsafe\n        var u = (*p)@ref\n        u = (*q)@ref\n        return latest(u, x)\n", "")]
    // Invalid: what comes in through the holder ends too early, is written, or belongs to another Origin of the caller.
    [InlineData("box-i", "func at() -> i32\n    let one: i32 = 1\n    var two: i32 = 2\n    var b = Box.init(one@ref)\n    store(b@uniq, two@ref)\n    two = 5\n    return b.v@follow\n", "ComparisonLoanConflict_Kd: two = 5")]
    [InlineData("box2-i", "func at() -> i32\n    let one: i32 = 1\n    var b = Box.init(one@ref)\n    if one == 1\n        let two: i32 = 2\n        store(b@uniq, two@ref)\n    return b.v@follow\n", "ComparisonLoanConflict_Kd: let two: i32 = 2")]
    [InlineData("his-i", "func at(r: ref{origin q}/i32, s: uniq/ref{origin w}/i32) -> ()\n    var f = Last.init(s)\n    each(r, f@uniq)\n", "UnprovenOriginRelation_Kd: var f = Last.init(s) | UnprovenOriginRelation_Kd: each(r, f@uniq)")]
    [InlineData("rsv-i", "func at(p: raw/i32, x: ref{origin k}/i32) -> ref{k}/i32\n    let l: i32 = 7\n    unsafe\n        var u = (*p)@ref\n        u = l@ref\n        return latest(u, x)\n", "UnsatisfiedOriginRelation_Kd: return latest(u, x)")]
    [InlineData("env-var-v", "func at() -> i32\n    let one: i32 = 1\n    let two: i32 = 2\n    let g = func [one, two] () -> i32\n        var v = one@ref\n        return latest(v, two@ref)@follow\n    return g()\n", "")]
    // The inferred result of a Closure names what came in by the clause (SPEC 15.8.2).
    [InlineData("clo-out-v", "func at() -> i32\n    var two: i32 = 2\n    let g = func [] (y: ref/i32)\n        var n: Option<ref/i32> = .None\n        var s: Option<ref/i32> = .Some(y)\n        return latest(s, n)\n    let r = g(two@ref)\n    return match r\n        .Some(let x) => x@follow\n        .None => 0\n", "")]
    [InlineData("clo-out-i", "func at() -> i32\n    var two: i32 = 2\n    let g = func [] (y: ref/i32)\n        var n: Option<ref/i32> = .None\n        var s: Option<ref/i32> = .Some(y)\n        return latest(s, n)\n    let r = g(two@ref)\n    two = 5\n    return match r\n        .Some(let x) => x@follow\n        .None => 0\n", "ComparisonLoanConflict_Kd: two = 5")]
    // Two finite Origins, and two raw Borrows, agree by the premises alone (DECISIONS Q72).
    [InlineData("let-v", "func at() -> bool\n    let one: i32 = 1\n    let two: i32 = 2\n    let b = Key.init(one@ref)\n    return ask(b@ref, two@ref)\n", "UnprovenConstraint_Kd: return ask(b@ref, two@ref)")]
    [InlineData("env-own", "struct R\n    public var n: i32\n    public init() => self.n = 1\nfunc eat(r: R) -> i32 => r.n\nfunc at() -> i32\n    let r = R.init()\n    let one: i32 = 1\n    let two: i32 = 2\n    let g = func [r@move, one, two] () -> i32\n        let n = latest(one@ref, two@ref)@follow\n        return n + eat(r@move)\n    return g@move()\n", "UnprovenConstraint_Kd: let n = latest(one@ref, two@ref)@follow")]
    [InlineData("two-r", "func at(p: raw/i32, q: raw/i32) -> ()\n    unsafe\n        var b = Box.init((*p)@ref)\n        let c = (*p)@ref\n        let d = (*q)@ref\n        let r = latest(c, d)\n", "UnprovenConstraint_Kd: let r = latest(c, d)")]
    public void AHolderTakesWhatItsRegionHolds(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G3956]", Boxes + body + "public func main() => ()\n", records);

    [Theory]
    // One region of the body, and every relation on it: a chain through it from k to static, wherever its two halves stand.
    [InlineData("two-ids-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    return st(c)\n", "UnprovenOriginRelation_Kd: return st(c)")]
    [InlineData("two-lop-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    var r: Option<ref{static}/i32> = .None\n    var i: i32 = 0\n    while i < 2\n        r = st(c)\n        put(Opt.init()@ref, c@uniq, .Some(x))\n        i = i + 1\n    return r\n", "UnprovenOriginRelation_Kd: r = st(c)")]
    [InlineData("con-arg-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    return sc(Cs.init(), c)\n", "UnprovenOriginRelation_Kd: return sc(Cs.init(), c)")]
    // INVALID, reported as a limit of a region that a nested body reads by its value.
    [InlineData("nst-get-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    let g = func [c] () => st(c)\n    return g()\n", "Unsupported_Kd: let g = func [c] () => st(c)")]
    [InlineData("nst-put-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    var w = func [c@uniq, x] () => put(Opt.init()@ref, c, .Some(x))\n    w()\n    return st(c)\n", "UnprovenOriginRelation_Kd: var w = func [c@uniq, x] () => put(Opt.init()@ref, c, .Some(x))")]
    [InlineData("chn-k-v", "func at(x: ref{origin k}/i32) -> Option<ref{k}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    return c\n", "")]
    [InlineData("lon-arr-i", "func at() -> i32\n    var n: Array<i32> = [343, 0, 0]\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(n[0]@ref))\n    n = [1, 2, 3]\n    return match c\n        .Some(let x) => x@follow\n        .None => 0\n", "ComparisonLoanConflict_Kd: n = [1, 2, 3]")]
    [InlineData("rbv-id-i", "func at(q: uniq/S) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .Some(Fixed.ten@ref)\n    v = .Some(q.x@ref)\n    return st(v)\n", "UnprovenOriginRelation_Kd: return st(v)")]
    [InlineData("rbr-id-i", "func at(q: uniq/S) -> Option<ref{static}/i32>\n    let u: Option<ref/i32> = .Some(q.x@ref)\n    return st(u)\n", "UnprovenConstraint_Kd: return st(u)")]
    // Statements after the use count as those before it.
    [InlineData("nc1-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    let s = st(v)\n    v = .Some(x)\n    return s\n", "UnprovenOriginRelation_Kd: let s = st(v)")]
    [InlineData("nc3-v", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    let s = st(v)\n    v = .Some(Fixed.ten@ref)\n    return s\n", "")]
    [InlineData("nc5-i", "func at() -> i32\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    var w: Option<ref/i32> = .None\n    w = .Some(l@ref)\n    return pair(v, w)\n", "UnsatisfiedOriginRelation_Kd: return pair(v, w)")]
    [InlineData("nc6-v", "func at() -> i32\n    var v: Option<ref/i32> = .None\n    var w: Option<ref/i32> = .None\n    return pair(v, w)\n", "")]
    [InlineData("nc7-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    let s = st(v)\n    fill(v@uniq, l@ref)\n    return s\n", "UnsatisfiedOriginRelation_Kd: let s = st(v)")]
    [InlineData("nc8-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    let g = func [v] () -> Option<ref{static}/i32> => st(v)\n    v = .Some(l@ref)\n    return g()\n", "UnprovenOriginRelation_Kd: let g = func [v] () -> Option<ref{static}/i32> => st(v)")]
    [InlineData("nc9-v", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .Some(Fixed.ten@ref)\n    let g = func [v] () -> Option<ref{static}/i32> => st(v)\n    return g()\n", "")]
    [InlineData("nc10-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    var w: Option<ref/i32> = .None\n    var s: Option<ref{static}/i32> = .None\n    var n: i32 = 0\n    while n < 3\n        s = st(v)\n        v = w\n        w = .Some(l@ref)\n        n = n + 1\n    return s\n", "UnsatisfiedOriginRelation_Kd: s = st(v)")]
    [InlineData("nc11-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    let s = sc(Cs.init(), v)\n    v = .Some(x)\n    return s\n", "UnprovenOriginRelation_Kd: let s = sc(Cs.init(), v)")]
    [InlineData("nc12-v", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    v = .Some(Fixed.ten@ref)\n    return sc(Cs.init(), v)\n", "")]
    public void EveryRelationOfARegionIsJudgedTogether(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G3956]", Opts + body + "public func main() => ()\n", records);

    [Theory]
    // A meet that holds a region: every operand of the longer end outlives the whole shorter one.
    [InlineData("i1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    var w = f\n    w = e\n    let m: ref{s and v and w}/i32 = w\n    return one<One{s}>(One{s}.init()@ref, m)@follow\n", "")]
    [InlineData("j1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    var w = f\n    let m: ref{s and v}/i32 = v\n    return one<One{s and w}>(One{s and w}.init()@ref, m)@follow\n", "")]
    [InlineData("h1-i", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    var v = e\n    var w = f\n    let m: ref{v and w}/i32 = v\n    let r = one<One{v}>(One{v}.init()@ref, m)\n    let q = one<One{w}>(One{w}.init()@ref, m)\n    return r@follow + q@follow\n", "UnprovenOriginRelation_Kd: let r = one<One{v}>(One{v}.init()@ref, m) | UnprovenOriginRelation_Kd: let q = one<One{w}>(One{w}.init()@ref, m)")]
    [InlineData("h2-i", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 1\n    var v = e\n    var w = k@ref\n    let m: ref{v and w}/i32 = w\n    return one<One{v}>(One{v}.init()@ref, m)@follow\n", "UnsatisfiedOriginRelation_Kd: return one<One{v}>(One{v}.init()@ref, m)@follow")]
    [InlineData("ov1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = f\n    let m: ref{s and v}/i32 = v\n    return pick<One{s}>(One{s}.init()@ref, m)\n", "")]
    [InlineData("or2m-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    var v = f\n    let m: ref{e1 and v}/i32 = v\n    return or2<One{e1}>(One{e1}.init()@ref, m, e)\n", "")]
    // Nothing is left to the body where the answer would choose: a negation. A conditional conformance is available where the Origins are equal once each region is read as its candidate (SPEC 8.2.3): v is e1, so the meet is `s`.
    [InlineData("nt-pn-i", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    let m: ref{s and v}/i32 = v\n    return apart<One{s}, One{s}>(One{s}.init()@ref, One{s}.init()@ref, m)\n", "NoApplicableOverload_Kd: return apart<One{s}, One{s}>(One{s}.init()@ref, One{s}.init()@ref, m)")]
    [InlineData("cc1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    let h: Cw<ref{s and v}/i32>{s} = Cw.init()\n    return one<Cw<ref{s and v}/i32>{s}>(h@ref, s)@follow\n", "")]
    public void AMeetWithARegionAgreesOperandByOperand(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G3956]", Meets + body + "public func main() => ()\n", records);

    // SPEC 15.8.2 ("a callable that the body calls .. supplies each Origin from which the relations of its contract lead to the region"): what a clause of the callee relates to a region
    // of the body goes on to what a nested body publishes, though the relation only checks. w gives z back through y, so f's result holds b, and k may give it as o's only where
    // b outlives o. Fail-before: every -i was accepted, and a freed value read natively (O0 and O2), while the clauses held by relations that supplied nothing.
    private const string Carriers = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
        "contract Has\n    associate Item\nstruct Opt {origin d}\n    Self is Has\n    associate Item is Option<ref{d}/i32>\n    public init() => ()\n" +
        "func put<J>(h: ref/J, cell: uniq/J.(Has).Item, y: Option<ref{origin b}/i32>)\n    J is Has\n    J.(Has).Item is Option<ref{b}/i32>\n    cell@follow = y\n" +
        "contract Hold<E>\n    func put(self: uniq/Self, e: E)\nstruct Obox {origin c}\n    Self is Hold<Option<ref{c}/i32>>\n    public var v: Option<ref{c}/i32>\n    public init() => self.v = .None\n" +
        "    public func put(self: uniq/Self, e: Option<ref{c}/i32>) => self.v = e\nfunc store<B, E>(b: uniq/B, e: E)\n    B is Hold<E>\n    b.put(e@move)\n" +
        "contract Keep<E>\n    associate Out\n    func swap(self: uniq/Self, e: E) -> Self.(Keep<E>).Out\nstruct Kb {origin c}\n    Self is Keep<Option<ref{c}/i32>>\n    associate Out is Option<ref{c}/i32>\n" +
        "    public init() => ()\n    public func swap(self: uniq/Self, e: Option<ref{c}/i32>) -> Option<ref{c}/i32> => e\nfunc swap<B, E>(b: uniq/B, e: E) -> B.(Keep<E>).Out\n    B is Keep<E>\n    return b.swap(e@move)\n" +
        "contract Go<A, Q>\n    func go(self: ref/Self, x: A, s: uniq/Q)\nstruct Im {origin p, origin q}\n    p outlives q\n    Self is Go<Option<ref{p}/i32>, Option<ref{q}/i32>>\n    public init() => ()\n" +
        "    public func go(self: ref/Self, x: Option<ref{p}/i32>, s: uniq/Option<ref{q}/i32>) => s@follow = x\nfunc run<T, A, Q>(t: ref/T, x: A, s: uniq/Q)\n    T is Go<A, Q>\n    t.go(x@move, s)\n" +
        "struct Slot<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc slotOf<T, U>(x: T, y: U) -> Slot<T>\n    T is U\n    return Slot.init(y@move)\n" +
        "func same<T, U>(x: uniq/T, y: U)\n    T is U\n    x@follow = y@move\nfunc latest<T, U>(old: T, new: U) -> U\n    T is U\n    return old@move\n";

    private const string Leaving = "func k(b: ref/i32, o: ref/i32) -> Option<ref{o}/i32>\nPREMISE    let f = func [o, b] ()\n        var hh: Option<C{origin h}> = .None\n        var cc: Option<C{origin c}> = .None\n        let e0: Option<ref{b}/ref{c}/i32> = .None\n" +
        "        let e: Option<ref{h and o}/ref{c}/i32> = .None\n        let w = func [e, o] (z: ref{b}/i32) -> Option<ref{h and o}/i32>\n            var tt: Option<C{origin t}> = .None\n            var y: Option<ref{t}/i32> = .None\n" +
        "            let g: Option<ref{t}/ref{b}/i32> = .None\n            let s: Option<ref/i32> = .Some(z)\n            CALL\n            return y\n        return w(b)\n    return f@move()\n";

    [Theory]
    [InlineData("identity", "same(y@uniq, s)")]
    [InlineData("chain", "var x: Option<ref/i32> = .None\n            same(x@uniq, s)\n            same(y@uniq, x)")]
    [InlineData("twice", "same(y@uniq, y)\n            same(y@uniq, s)")]
    [InlineData("projection", "put(Opt.init()@ref, y@uniq, s)")]
    [InlineData("argument", "var q: Obox{t} = Obox.init()\n            store(q@uniq, s)\n            y = q.v")]
    [InlineData("result", "y = latest(s, y)")]
    [InlineData("projected-result", "var q: Kb{t} = Kb.init()\n            y = swap(q@uniq, s)")]
    [InlineData("own-relation", "let m = Im.init()\n            run(m@ref, s, y@uniq)")]
    [InlineData("open-local", "let q = slotOf(y, s)\n            y = q.v")]
    public void WhatAHolderIsGivenGoesOnToWhatTheBodyPublishes(string form, string call)
    {
        var program = Carriers + Leaving.Replace("CALL", call, StringComparison.Ordinal) + "public func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", program.Replace("PREMISE", string.Empty, StringComparison.Ordinal), "UnprovenOriginRelation_Kd: return f@move()");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", program.Replace("PREMISE", "    b outlives o\n", StringComparison.Ordinal), string.Empty);
    }

    [Fact]
    public void WhatAHolderIsGivenLeavesTheBody()
    {
        var program = Carriers + Leaving.Replace("CALL", "same(y@uniq, s)", StringComparison.Ordinal).Replace("PREMISE", "    b outlives o\n", StringComparison.Ordinal) +
            "public func main()\n    let one: i32 = 1\n    let two: i32 = 7\n    match k(two@ref, one@ref)\n        .Some(let d) => Console.writeLine(\"\\(d@follow)\")\n        .None => Console.writeLine(\"none\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityBodySupply", program, "7\n");
    }

    // SPEC 15.8.2 ("from which the body's relations lead to no fixed or finite Origin"), 15.3.6: a region that a clause asks to outlive `static` is none that a caller may choose, though the
    // relation only checks it and gives it no value. s holds a function that needs `static`, and the result carries it at an input (C) and at an invariant place (I). Fail-before: every -i was
    // accepted, and the function kept a borrow of the caller's freed array (O0 and O2), while such a relation stood at neither end or at the upper one alone.
    private const string Asked = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
        "struct I {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public var v: Option<ref{s}/i32>\n    public init(call: (ref{s}/i32) -> i32)\n        self.v = .None\n        self.call = call@move\n" +
        "group G\n    public let ten: i32 = 10\n    public var held: Option<ref{static}/i32> = .None\nfunc sink(x: ref{static}/i32) -> i32\n    G.held = .Some(x)\n    return 0\n";

    private const string Give = "func give<T, U>(x: T, y: U) -> T\n    T is U\n    return y@move\n";
    private const string Same = "func same<T, U>(x: ref/T, y: ref/U)\n    T is U\n    return\nfunc put<T, U>(x: uniq/T, y: U)\n    T is U\n    x@follow = y@move\n";

    private const string Converts = "contract Conv<A, R>\n    func conv(self: ref/Self, a: A) -> R\nstruct Gv {origin c}\n    Self is Conv<%c%, %c%>\n    public init() => ()\n    public func conv(self: ref/Self, a: %c%) -> %c% => a@move\n" +
        "func give<B, U, T>(b: ref/B, x: T, y: U) -> T\n    B is Conv<U, T>\n    return b.conv(y@move)\n";

    private const string Projects = "contract Has\n    associate Item\nstruct H {origin c}\n    Self is Has\n    associate Item is %c%\n    public init() => ()\n" +
        "func give<J, U>(j: ref/J, x: J.(Has).Item, y: U) -> J.(Has).Item\n    J is Has\n    J.(Has).Item is U\n    return y@move\n";

    private const string Swaps = "contract Swap<A, R>\n    func swap(self: ref/Self, a: A) -> R\nstruct W<T, U>\n    public init() => ()\n    Self is Swap<U, T> when T is U\n        public func swap(self: ref/Self, a: U) -> T => a@move\n";

    [Theory]
    [InlineData("identity", Give, "return give(n@move, s@move)")]
    [InlineData("held", Give, "let r = give(n@move, s@move)\n        return r@move")]
    [InlineData("nested", Give, "let j = func [] ()\n            var m: %origin v% = .None\n            let t: %static% = .Some(K.init(sink))\n            let r = give(m@move, t@move)\n            return r@move\n        return j()")]
    [InlineData("chain", Same, "var m: %origin v% = .None\n        same(n@ref, m@ref)\n        same(m@ref, s@ref)\n        return n@move")]
    [InlineData("waiting-slot", Same, "let m = n@uniq\n        put(m, s@move)\n        return n@move")]
    [InlineData("meet", Give, "var b: %origin v% = .None\n        var m: %u and v% = .None\n        let r = give(m@move, s@move)\n        return r@move")]
    [InlineData("argument", Converts, "let g = Gv.init()\n        let r = give(g@ref, n@move, s@move)\n        return r@move")]
    [InlineData("projection", Projects, "let j: H{u} = H.init()\n        let r = give(j@ref, n@move, s@move)\n        return r@move")]
    [InlineData("condition", Swaps, "let w: W<%u%, %origin v%> = W.init()\n        return w.swap(s@move)")]
    public void ACallerDoesNotChooseWhatAClauseRelatesToAFixedOrigin(string form, string declarations, string body)
    {
        foreach (var kind in new[] { "C", "I" })
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}-{kind}-i", AskedProgram(kind, declarations, body, "arr[0]@ref"), "UnsatisfiedOriginRelation_Kd: let n = c.call(arr[0]@ref)");
            CompilationTestHelper.AssertRecordsAtLines($"{form}-{kind}-v", AskedProgram(kind, declarations, body, "G.ten@ref"), string.Empty);
        }
    }

    [Fact]
    public void AClauseGivesTheCallerWhatNeedsStatic()
        => ScalarEmissionTest.EmitFixture("TypeIdentityBodyDemand", AskedProgram("I", Give, "let r = give(n@move, s@move)\n        return r@move", "G.ten@ref"), "10\n");

    // Two references of one Contract that differ in an Origin, by two conformances or two premises: one is selected only where its Origin is equal once each region is read as its candidate
    // (SPEC 8.2.3), in every order of the declarations. tw-v: v is e1, so the meet is `s`, which the first conformance names.
    [Theory]
    [InlineData("tw-i", "contract Eats<A>\ncontract Np<A>: Eats<A>\ncontract Nq<A>: Eats<A>\nstruct Tw {origin a, origin b}\n    Self is Np<ref{a}/i32>\n    Self is Nq<ref{b}/i32>\n    public init() => ()\nfunc want<K, X>(k: ref/K, x: X) -> i32\n    K is Eats<X>\n    return 1\nfunc at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = s\n    return want<Tw{a: e1, b: f1}, ref{v}/i32>(Tw{a: e1, b: f1}.init()@ref, v)\npublic func main() => ()\n", "UnprovenConstraint_Kd: return want<Tw{a: e1, b: f1}, ref{v}/i32>(Tw{a: e1, b: f1}.init()@ref, v)")]
    [InlineData("tw-v", "contract Eats<A>\ncontract Np<A>: Eats<A>\ncontract Nq<A>: Eats<A>\nstruct Tw {origin a, origin b}\n    Self is Np<ref{a}/i32>\n    Self is Nq<ref{b}/i32>\n    public init() => ()\nfunc want<K, X>(k: ref/K, x: X) -> i32\n    K is Eats<X>\n    return 1\nfunc at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    let m: ref{s and v}/i32 = v\n    return want<Tw{a: s, b: f1}, ref{s and v}/i32>(Tw{a: s, b: f1}.init()@ref, m)\npublic func main() => ()\n", "")]
    [InlineData("tp", "contract Eats<A>\nfunc want<K, X>(k: ref/K, x: X) -> i32\n    K is Eats<X>\n    return 1\nfunc gen<X>(x: ref/X, p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32\n    X is Eats<ref{a}/i32>\n    X is Eats<ref{b}/i32>\n    let k: i32 = 5\n    let s = k@ref\n    var v = p\n    let m: ref{s and v}/i32 = v\n    return want<X, ref{s and v}/i32>(x, m)\npublic func main() => ()\n", "UnprovenConstraint_Kd: return want<X, ref{s and v}/i32>(x, m)")]
    public void OfSeveralConformancesOneIsSelectedAtTheCandidateAlone(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [G3956]", program, records);

    // The values that came in through the regions, natively; a warm rebind of these bodies, whose uses leave their relations again, allocates nothing.
    private const string Held = "func through(r: ref{origin w}/i32, s: uniq/ref{w}/i32) -> ()\n    var f = Last.init(s)\n    each(r, f@uniq)\nfunc kept() -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    v = .Some(Fixed.ten@ref)\n    return sc(Cs.init(), v)\npublic func main()\n    let one: i32 = 1\n    let two: i32 = 2\n    var b = Box.init(one@ref)\n    store(b@uniq, two@ref)\n    var t = one@ref\n    through(two@ref, t@uniq)\n    var c = Cell.init(one@ref)\n    c.put(two@ref)\n    let n = match kept()\n        .Some(let x) => x@follow\n        .None => 0\n    Console.writeLine(\"\\(b.v@follow) \\(t@follow) \\(c.v@follow) \\(n)\")\n";

    [Fact]
    public void AHolderGivesWhatItWasGiven() => ScalarEmissionTest.EmitFixture("TypeIdentityBodyRegion", Boxes + Opts + Held, "2 2 2 10\n");

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfRelationsLeftToABodyAllocatesNothing()
    {
        var c = CompilationTestHelper.BindSuccess(Boxes + Opts + Held);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // `%o%` is the carrier `kind` of the Origin o.
    private static string AskedProgram(string kind, string declarations, string body, string given)
        => Asked + System.Text.RegularExpressions.Regex.Replace(
            declarations + "public func main()\n    let mk = func [] ()\n        let s: %static% = .Some(K.init(sink))\n        var n: %origin u% = .None\n        " + body + "\n    let arr: Array<i32> = [343, 7]\n    match mk()\n" +
            $"        .Some(let c)\n            let n = c.call({given})\n        .None => ()\n    match G.held\n        .Some(let x) => Console.writeLine(\"\\(x@follow)\")\n        .None => ()\n",
            "%([a-z ]+)%",
            m => $"Option<{kind}{{{m.Groups[1].Value}}}>").Replace("K.init", $"{kind}.init", StringComparison.Ordinal);
}
