// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// The Origins that a nested signature's inputs omit: a Function Type's, a `Callable`'s and an anonymous function's (SPEC 15.3.4, 15.4.2).
public partial class OriginRedesignTest
{
    internal const string TokenStruct = "struct Token {origin text}\n    public let word: ref{text}/string\n    public init(word: ref{text}/string) => self.word = word\n";

    // SPEC 15.4.2, row 1 ("Input or receiver, wherever its signature stands"): each slot and layer that an input omits below its outer layer is an Origin of
    // that signature, a new one for each call: in a parameter, a result, a Field, a payload, a Property, an associated Type, a default, a Type argument, an
    // input of another signature, and in a declaration that is given one Type twice or names itself. A function that fixes or ties one is no such function (15.3.7).
    [Theory]
    [InlineData("two-slots-v", "struct Two {origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc sum(use: (Two) -> i32) -> i32\n    let one: i32 = 1\n    let two: i32 = 2\n    return use(Two.init(one@ref, two@ref))\nfunc go() -> i32 => sum(func [] (p) => p.x@follow + p.y@follow)\n", "")]
    [InlineData("two-layers-v", "func same<T>(items: ref/Array<T>, test: ((ref/T, ref/T)) -> bool) -> bool => test((items[0]@ref, items[1]@ref))\nfunc go(data: ref/Array<i32>) -> bool => same(data, func [] (p) => p.0@follow == p.1@follow)\n", "")]
    [InlineData("pair-v", "func each<s/T>(x: s/T, use: (Option<ref/T>) -> i32) -> i32\n    s is ref\n    return use(.Some(x@follow@ref))\nfunc go(one: ref/i32) -> i32 => each(one, func [] (o) => 5)\n", "")]
    [InlineData("tie-v", "func both(use: (Option<ref/i32>, Option<ref/i32>) -> ())\n    let one: i32 = 1\n    let two: i32 = 2\n    use(.Some(one@ref), .Some(two@ref))\nfunc tied(a: Option<ref{origin k}/i32>, b: Option<ref{k}/i32>) => ()\nfunc go() => both(tied)\n", "")]
    [InlineData("tie-i", "func both(use: (uniq/Array<ref/i32>, ref/i32) -> ())\n    var list: Array<ref/i32> = []\n    let two: i32 = 2\n    use(list@uniq, two@ref)\nfunc put(list: uniq/Array<ref{origin k}/i32>, item: ref{k}/i32) => list.append(item)\nfunc go() => both(put)\n", "UnprovenOriginContract_Kd: func go() => both(put)")]
    [InlineData("result-v", TokenStruct + "func printer() -> (Token) -> () => func [] (t) => Console.writeLine(t.word)\nfunc go(word: ref/string) => printer()(Token.init(word))\n", "")]
    [InlineData("result-i", "func first(use: (Option<ref/i32>) -> ref/i32) -> ref/i32\n    let one: i32 = 1\n    return use(.Some(one@ref))\nfunc get(o: Option<ref{origin k}/i32>) -> ref{k}/i32 => $abort(\"none\")\nfunc go() -> i32 => first(get)@follow\n", "UnprovenOriginContract_Kd: func go() -> i32 => first(get)@follow")]
    [InlineData("field-v", TokenStruct + "struct Scanner\n    var handlers: Array<(Token) -> ()>\n    public init() => self.handlers = []\n    public func listen(self: uniq/Self, on: (Token) -> ()) => self.handlers.append(on@move)\n    public func scan(self: ref/Self, word: ref/string)\n        for on in self.handlers@ref => on(Token.init(word))\nfunc go(text: ref/string)\n    var scanner = Scanner.init()\n    scanner.listen(func [] (t: Token) => ())\n    scanner.scan(text)\n", "")]
    [InlineData("field-i", TokenStruct + "struct Hub {origin o}\n    public var seen: Array<Token{o}>\n    public let on: (uniq/Array<Token{o}>, Token) -> ()\n    public init(on: (uniq/Array<Token{o}>, Token) -> ())\n        self.seen = []\n        self.on = on@move\nfunc put(list: uniq/Array<Token{origin k}>, t: Token{k}) => list.append(t@move)\nfunc go()\n    var hub = Hub.init(put)\n", "UnprovenOriginContract_Kd: var hub = Hub.init(put)")]
    [InlineData("payload-v", TokenStruct + "enum Step\n    Stop\n    Emit((Token) -> ())\nfunc run(step: ref/Step, word: ref/string)\n    match step\n        .Emit(let on) => on@follow(Token.init(word))\n        .Stop => ()\nfunc go(word: ref/string)\n    let step: Step = .Emit(func [] (t) => ())\n    run(step@ref, word)\n", "")]
    [InlineData("property-v", TokenStruct + "struct Button\n    public var on: (Token) -> ()\n    public init(on: (Token) -> ()) => self.on = on@move\nfunc go(word: ref/string)\n    var b = Button.init(func [] (t) => ())\n    b.on = func [] (t: Token) => ()\n    b.on(Token.init(word))\n", "")]
    [InlineData("associated-v", TokenStruct + "contract Source\n    associate Handler\n    func handler(self: ref/Self) -> Self.Handler\nstruct Words\n    Self is Source\n    associate Handler is (Token) -> ()\n    public init() => ()\n    public func handler(self: ref/Self) -> (Token) -> () => func [] (t) => ()\nfunc go(word: ref/string)\n    let on = Words.init().handler()\n    on(Token.init(word))\n", "")]
    [InlineData("default-v", TokenStruct + "func ignore(t: Token) => ()\nfunc feed(word: ref/string, on: (Token) -> () = ignore) => on(Token.init(word))\nfunc go(word: ref/string) => feed(word)\n", "")]
    [InlineData("runner-v", TokenStruct + "func twice(run: ((Token) -> ()) -> ())\n    run(func [] (t) => ())\n    run(func [] (t: Token) => ())\nfunc feed(on: (Token) -> ()) => on(Token.init(\"x\"@ref))\nfunc go()\n    twice(func [] (on: (Token) -> ()) => on(Token.init(\"x\"@ref)))\n    twice(feed)\n", "")]
    [InlineData("maker-v", TokenStruct + "func use(make: (i32) -> (Token) -> i32) -> i32\n    let handler = make(3)\n    return handler(Token.init(\"abc\"@ref))\nfunc go() -> i32 => use(func [] (n) => func [n] (t: Token) -> i32 => n + 1)\n", "")]
    [InlineData("runner-i", "func each(use: (Option<ref/i32>) -> ())\n    let one: i32 = 7\n    use(.Some(one@ref))\nfunc fixed(run: ((Option<ref{origin k}/i32>) -> ()) -> (), keep: (Option<ref{k}/i32>) -> ()) => run(keep@move)\nfunc go() => fixed(each, func [] (o) => ())\n", "UnprovenOriginContract_Kd: func go() => fixed(each, func [] (o) => ())")]
    [InlineData("two-parameters-v", "struct Shelf<K, V>\n    let test: (Option<ref/K>, Option<ref/V>) -> bool\n    public init(test: (Option<ref/K>, Option<ref/V>) -> bool) => self.test = test@move\n    public func ask(self: ref/Self, k: ref/K, v: ref/V) -> bool => self.test(.Some(k), .Some(v))\nfunc same<K>(shelf: Shelf<K, K>, k: ref/K) -> bool => shelf.ask(k, k)\nfunc pair<K, V>(k: Option<ref/K>, v: Option<ref/V>) -> bool => true\nfunc go(text: ref/string) -> bool => same(Shelf<string, string>.init(pair<string, string>), text)\n", "")]
    [InlineData("static-v", TokenStruct + "group Log\n    public let on: (Token) -> () = func [] (t) => ()\nfunc go(word: ref/string) => Log.on(Token.init(word))\n", "")]
    [InlineData("argument-v", "func run(table: ref/Dictionary<string, (Slice<string>) -> i32>, name: ref/string, args: Slice<string>) -> i32\n    return match table.tryGet(name)\n        .Some(let command) => command@follow(args)\n        .None => -1\nfunc go(args: Slice<string>) -> i32\n    var table: Dictionary<string, (Slice<string>) -> i32> = [:]\n    _ = table.insertOrReplace(\"count\", func [] (args) => args.length@i32)\n    return run(table@ref, \"count\"@ref, args)\n", "")]
    [InlineData("itself-v", TokenStruct + "struct Menu {origin m}\n    public let name: ref{m}/string\n    public let choose: Option<ref{m}/((Menu) -> i32)>\n    public init(name: ref{m}/string, choose: Option<ref{m}/((Menu) -> i32)>)\n        self.name = name\n        self.choose = choose\nfunc walk(n: i32, text: ref/string, visit: ref/((Token) -> ()))\n    if n == 0 => return\n    visit(Token.init(text))\n    walk(n - 1, text, visit)\nfunc go(name: ref/string) -> i32\n    let count: (Menu) -> i32 = func [] (m) => 1\n    let visit: (Token) -> () = func [] (t) => ()\n    walk(2, name, visit@ref)\n    return match Menu.init(name, Option.Some(count@ref)).choose\n        .Some(let f) => f@follow(Menu.init(name, .None))\n        .None => 0\n", "")]
    public void AnOriginThatAnInputOmitsIsItsSignatures(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    // SPEC 15.3.4, 15.8.2, 15.6.4: what a callback is given is new for each call, so it stays in no capture, no owner's store, no static and no result past its
    // lender, whatever way it goes there. With one named Origin it does (WhatACallbackKeepsAtOneOriginLives).
    [Theory]
    [InlineData("capture", "func lend<F>(use: uniq/F)\n    F is Callable<uniq, (Option<ref/i32>) -> ()>\n    let one: i32 = 7\n    use(.Some(one@ref))\nfunc go()\n    var kept: Option<ref/i32> = .None\n    var keep = func [kept@uniq] (o: Option<ref/i32>) => kept@follow = o\n    lend(keep@uniq)\n", "UnprovenOriginRelation_Kd: var keep = func [kept@uniq] (o: Option<ref/i32>) => kept@follow = o")]
    [InlineData("owner", "func lend(store: uniq/Array<Option<ref/i32>>, use: (uniq/Array<Option<ref/i32>>, Option<ref/i32>) -> ())\n    let one: i32 = 7\n    use(store, .Some(one@ref))\nfunc put(store: uniq/Array<Option<ref{origin k}/i32>>, item: Option<ref{k}/i32>) => store.append(item)\nfunc go(store: uniq/Array<Option<ref/i32>>) => lend(store, put)\n", "UnprovenOriginContract_Kd: func go(store: uniq/Array<Option<ref/i32>>) => lend(store, put)")]
    [InlineData("static", "group Last\n    public var seen: Option<ref/i32> = .None\nfunc lend(use: (Option<ref/i32>) -> ()) => use(.None)\nfunc go() => lend(func [] (o: Option<ref/i32>) => Last.seen = o)\n", "UnprovenOriginRelation_Kd: func go() => lend(func [] (o: Option<ref/i32>) => Last.seen = o)")]
    [InlineData("static-no-type", "group Last\n    public var seen: Option<ref/i32> = .None\nfunc lend(use: (Option<ref/i32>) -> ()) => use(.None)\nfunc go() => lend(func [] (o) => Last.seen = o)\n", "UnprovenOriginRelation_Kd: func go() => lend(func [] (o) => Last.seen = o)")]
    [InlineData("result", "func go() -> i32\n    let same = func [] (o: Option<ref/i32>) => o\n    var kept: Option<ref/i32> = .None\n    do\n        let one: i32 = 7\n        kept = same(.Some(one@ref))\n    return match kept\n        .Some(let x) => x@follow\n        .None => 0\n", "ComparisonLoanConflict_Kd: let one: i32 = 7")]
    [InlineData("exchange", "func lend<F>(use: uniq/F)\n    F is Callable<uniq, (uniq/Option<ref/i32>) -> ()>\n    let one: i32 = 7\n    var cell: Option<ref/i32> = .Some(one@ref)\n    use(cell@uniq)\nfunc go()\n    var kept: Option<ref/i32> = .None\n    var trade = func [kept@uniq] (cell: uniq/Option<ref/i32>) => cell@follow@swap(kept)\n    lend(trade@uniq)\n", "UnprovenOriginRelation_Kd: var trade = func [kept@uniq] (cell: uniq/Option<ref/i32>) => cell@follow@swap(kept)")]
    public void WhatIsNewForEachCallIsNotKept(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    [Fact]
    public void WhatACallbackKeepsAtOneOriginLives()
    {
        const string Source = TokenStruct + """
            struct Scanner
                var handlers: Array<(Token) -> ()>
                public init() => self.handlers = []
                public func listen(self: uniq/Self, on: (Token) -> ()) => self.handlers.append(on@move)
                public func scan(self: ref/Self, text: ref/string)
                    for on in self.handlers@ref => on(Token.init(text))
            struct Hub {origin o}
                public var seen: Array<Token{o}>
                let on: (uniq/Array<Token{o}>, Token{o}) -> ()
                public init(on: (uniq/Array<Token{o}>, Token{o}) -> ())
                    self.seen = []
                    self.on = on@move
                public func feed(self: uniq/Self, text: ref{o}/string) => self.on(self.seen@uniq, Token.init(text))
            func lend<F>(text: ref{origin k}/string, use: uniq/F)
                F is Callable<uniq, (Token{k}) -> ()>
                use(Token.init(text))
            func trade<F>(cell: uniq/Option<ref{origin k}/string>, use: uniq/F)
                F is Callable<uniq, (uniq/Option<ref{k}/string>) -> ()>
                use(cell)
            func put(list: uniq/Array<Token{origin k}>, t: Token{k}) => list.append(t@move)
            func show(o: Option<ref/string>)
                match o
                    .Some(let x) => Console.writeLine(x)
                    .None => Console.writeLine("none")
            func run(one: ref{origin k}/string, two: ref{k}/string)
                var kept: Array<Token{k}> = []
                var keep = func [kept@uniq] (t: Token{k}) => kept.append(t@move)
                lend(one, keep@uniq)
                lend(two, keep@uniq)
                Console.writeLine("\(kept[0].word@follow) \(kept[1].word@follow)")
                var cell: Option<ref{k}/string> = .Some(one)
                var held: Option<ref{k}/string> = .None
                var exchange = func [held@uniq] (c: uniq/Option<ref{k}/string>) => c@follow@swap(held)
                trade(cell@uniq, exchange@uniq)
                show(cell)
                show(held)
            public func main()
                let one = "one \(1)"
                let two = "two \(2)"
                run(one@ref, two@ref)
                var hub = Hub.init(put)
                hub.feed(two@ref)
                Console.writeLine(hub.seen[0].word)
                let same = func [] (o: Option<ref/string>) => o
                show(same(.Some(one@ref)))
                var scanner = Scanner.init()
                scanner.listen(func [] (t) => Console.writeLine("a \(t.word@follow)"))
                scanner.listen(func [] (t: Token) => Console.writeLine("b \(t.word@follow)"))
                scanner.scan(two@ref)
            """;
        ScalarEmissionTest.EmitFixture("OriginNestedSignatureKept", Source, "one 1 two 2\nnone\none 1\ntwo 2\none 1\na two 2\nb two 2\n");
    }
}
