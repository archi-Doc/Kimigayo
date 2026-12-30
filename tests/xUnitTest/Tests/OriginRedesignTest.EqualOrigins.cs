// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.2.2, 15.3.3, 15.4.1 (DECISIONS Q48, Q49 (b)): Origins that outlive each other, also through others, are equal, and one that the declaration
// declares takes the value of its set in everything that the declaration binds.
public partial class OriginRedesignTest
{
    private const string Equal = "    c outlives d\n    d outlives c\n";
    private const string Held = "struct Bx {origin h}\n    public var x: ref{h}/i32\n    let v: i32\n    public init(x: ref{h}/i32, v: i32)\n        self.x = x\n        self.v = v\n";
    private const string Getter = Held + "    public computed n: ref{h}/i32\n        get()\n            self outlives h\n            h outlives self\n            return self.v@ref\n";
    private const string Slotted = "struct V {origin s}\n    Self is Copy\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n";
    private const string Kinds = "contract Source\n    associate Item\ncontract Take<X>\n    func take(self: ref/Self, t: X) -> i32\n" + Slotted;

    // SPEC 15.3.4: a Constraint binds before its header's lines are closed, and every use reads it as they have made it, whichever of the equal names it
    // writes: the function's own call, an implementation's comparison, and a nested function's Constraint, which binds after them. Without the lines the
    // two names are two Origins.
    [Theory]
    [InlineData("T is Callable<(i32) -> ref{O}/i32>")]
    [InlineData("T is Callable<(ref{O}/i32) -> i32>")]
    [InlineData("T is Callable<(uniq/ref{O}/i32) -> i32>")]
    [InlineData("T is Callable<(ref{O}/i32) -> ref{O}/i32>")]
    [InlineData("T is Callable<(i32) -> ref{O}/i32> or Callable<(i32) -> V{O}>")]
    [InlineData("T is not (ref{O}/i32)")]
    [InlineData("T is ref{O}/i32")]
    [InlineData("T is Take<ref{O}/i32>")]
    [InlineData("T is Source\n    T.(Source).Item is V{O}")]
    public void AConstraintNamesEitherOfTwoEqualOrigins(string constraint)
    {
        foreach (var (stated, asked) in new[] { ("c", "d"), ("d", "c") })
        {
            Assert.Equal(string.Empty, Codes(Called(Equal)));
            Assert.Equal("UnprovenConstraint_Kd", Codes(Called(string.Empty)));
            Assert.Equal(string.Empty, Codes(Required(Equal)));
            Assert.Equal("UnprovenConstraint_Kd", Codes(Required(string.Empty)));
            Assert.Equal(string.Empty, Codes(Nested(Equal)));
            Assert.Equal("UnprovenConstraint_Kd", Codes(Nested(string.Empty)));
            Assert.Equal(string.Empty, Codes(Deeper(Equal)));
            Assert.Equal("UnprovenConstraint_Kd", Codes(Deeper(string.Empty)));

            string Of(string name, string indent = "    ") => (indent + constraint + "\n").Replace("O}", name + "}", StringComparison.Ordinal).Replace("\n    T", "\n" + indent + "T", StringComparison.Ordinal);

            string Called(string lines) => Kinds + "func ask<T>(t: ref/T, v: ref{origin e}/i32) -> i32\n" + Of("e") + "    return 0\n" +
                "func from<T>(t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + Of(stated) + lines +
                $"    return ask(t, {(asked == "c" ? "x" : "y")})";

            string Required(string lines) => Kinds + "contract R\n    func go<T>(self: ref/Self, t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" +
                Of(stated, "        ") + lines.Replace("    ", "        ", StringComparison.Ordinal) + "struct I\n    Self is R\n    public init() => ()\n" +
                "    public func go<T>(self: ref/Self, t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + Of(asked, "        ") + "        return 0";

            string Nested(string lines) => Kinds + "func ask<T>(t: ref/T, v: ref{origin e}/i32) -> i32\n" + Of("e") + "    return 0\n" +
                "func outer(x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + lines + "    func from<T>(t: ref/T, v: ref{" + asked + "}/i32) -> i32\n" + Of(stated, "        ") +
                "        return ask(t, v)\n    return 0";

            // Its clauses bind before the header around it has closed.
            string Deeper(string lines) => Kinds + "func ask<T>(t: ref/T, v: ref{origin e}/i32) -> i32\n" + Of("e") + "    return 0\n" +
                "func outer() -> i32\n    func middle(x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + lines.Replace("    ", "        ", StringComparison.Ordinal) +
                "        func from<T>(t: ref/T, v: ref{" + asked + "}/i32) -> i32\n" + Of(stated, "            ") + "            return ask(t, v)\n        return 0\n    return 0";
        }
    }

    // SPEC 15.3.4: the same where the outermost declaration is a method, and where the deepest function has lines of its own.
    [Theory]
    [InlineData("struct S\n    let n: i32\n    public init() => self.n = 0\n    func go(self: ref/Self) -> i32\n@        return 0", "")]
    [InlineData("func outer() -> i32\n@    return 0", "            e outlives d\n            c outlives e\n")]
    public void ADeeperFunctionsConstraintIsReadAsEachHeaderAroundItMadeIt(string outer, string own)
    {
        const string Asks = "contract Keep<X>\n";
        var indent = outer.StartsWith("struct", StringComparison.Ordinal) ? "    " : string.Empty;
        Assert.Equal(string.Empty, Codes(Program("        c outlives d\n        d outlives c\n")));
        Assert.Contains("UnprovenConstraint_Kd", Codes(Program("        c outlives d\n")), StringComparison.Ordinal);

        string Program(string lines)
        {
            var middle = "    func middle(x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + lines +
                "        func low<T>(t: ref/T, w: ref{origin e}/i32, v: uniq/ref{c}/i32) -> i32\n            T is Keep<ref{d}/i32>\n" + own +
                "            func need<G>(g: ref/G, u: uniq/ref{origin z}/i32) -> i32\n                G is Keep<ref{z}/i32>\n                return 0\n" +
                "            return need(t, v)\n        return 0\n";
            return Asks + outer.Replace("@", string.Concat(middle.Split('\n').SkipLast(1).Select(x => indent + x + "\n")), StringComparison.Ordinal);
        }
    }

    // SPEC 15.3.4, 8.5.5: a header closes once, at its end, whatever projections it writes and in whichever order: its Types and its Constraints name one
    // Origin, though it declares none itself. A projection's Contract may name either of the two; with one line they are two Origins.
    [Theory]
    [InlineData("x: F.Item", "F.Item is Option<i32>", "Option<i32>", "")]
    [InlineData("x: F.Item, y: F.(Keep<ref{d}/i32>).Item", "F.Item is Option<i32>", "Option<i32>", "")]
    [InlineData("y: F.(Keep<ref{d}/i32>).Item, x: F.Item", "F.Item is Option<i32>", "Option<i32>", "")]
    [InlineData("y: F.Item, x: F.(Keep<ref{c}/i32>).Item", "F.Item is Option<i32>", "Option<i32>", "TypeMismatch_Kd UnprovenConstraint_Kd")]
    [InlineData("x: F.Item.Item", "F.Item is Keep<ref{d}/i32>\n                F.Item.Item is Option<i32>", "Option<i32>", "")]
    [InlineData("x: Option<i32>", "F.Item is Option<i32>", "F.Item", "")]
    public void AHeaderClosesOnceWhateverProjectionsItWrites(string inputs, string constraints, string result, string unequal)
    {
        foreach (var lines in new[] { "        c outlives d\n        d outlives c\n", "        d outlives c\n        c outlives d\n" })
        {
            Assert.Equal(string.Empty, Codes(Program(lines)));
        }

        Assert.Equal(unequal, Codes(Program("        c outlives d\n")));

        string Program(string lines) => "contract Keep<X>\n    associate Item\nfunc outer() -> i32\n    func middle(z: ref{origin c}/i32, w: ref{origin d}/i32) -> i32\n" + lines +
            "        func low<F>(" + inputs + ") -> " + result + "\n            F is Keep<ref{d}/i32>\n            " + constraints.Replace("                F", "            F", StringComparison.Ordinal) +
            "\n            return x@move\n        return 0\n    return 0";
    }

    // SPEC 15.3.4: a second bind keeps the rows of the first one, and a header reads them as the first bind did: a function that writes no line has none until
    // its end, also a specialization, whose row the first bind makes after its header.
    [Theory]
    [InlineData("contract Keep<X>\n    associate Item\nfunc outer() -> i32\n    func middle(z: ref{origin c}/i32, w: ref{origin d}/i32) -> i32\n        c outlives d\n        d outlives c\n        func low<F>(x: F.Item) -> Option<i32>\n            F is Keep<ref{d}/i32>\n            F.Item is Option<i32>\n            return x@move\n        return 0\n    return 0")]
    [InlineData(Slotted + "contract Source\n    associate Item\nstruct Held {origin c}\n    c outlives static\n    static outlives c\n    Self is Source\n    associate Source.Item is V{c}\n    public let q: ref{c}/i32\nfunc g<T>(t: T, x: V{origin p}) -> Held{p}.(Source).Item\n    p outlives static\n    static outlives p\n    return x\nspecialize func g<i32>(t: i32, x: V) -> Held.(Source).Item => x")]
    public void ASecondBindReadsAHeaderAsTheFirstDid(string source)
    {
        var c = MinimalEmissionTest.Analyze(source + "\npublic func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        Assert.True(c.Bind().IsComplete, string.Join("\n", c.Binding.Issues));
    }

    // SPEC 11.3.1, 15.3.3: a receiver that an accessor omits is the one that it could write, also where its lines make it equal to another Origin: a use
    // proves what they state, a requirement and its witness are compared by it, and the body lends it.
    [Theory]
    [InlineData(Getter + "func rd(b: ref/Bx{origin e}) -> ref{e}/i32 => b.n", "UnprovenOriginRelation_Kd")]
    [InlineData(Getter + "func rd(b: ref{origin e}/Bx{e}) -> ref{e}/i32 => b.n", "")]
    [InlineData(Getter + "func rd(r: ref{origin e}/i32) -> ref{e}/i32\n    let b = Bx.init(r, 7)\n    return b.n", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("struct Outer {origin o}\n    public contract Cell\n        property item: ref{o}/i32\n            get()\n                self outlives o\n                o outlives self\n    public func go<T>(t: ref/T) -> ref{o}/i32\n        T is Cell\n        return t.item", "UnprovenOriginRelation_Kd")]
    [InlineData("struct Bx {origin h}\n    let v: i32\n    public var x: ref{h}/i32\n        get()\n            self outlives h\n            h outlives self\n            return self.v@ref\n    public init(x: ref{h}/i32, v: i32)\n        self.x = x\n        self.v = v\nfunc rd(r: ref{origin e}/i32) -> ref{e}/i32\n    let b = Bx.init(r, 7)\n    return b.x", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("struct By {origin h, origin k}\n    let x: ref{h}/i32\n    let y: ref{k}/i32\n    let v: i32\n    public init(x: ref{h}/i32, y: ref{k}/i32, v: i32)\n        self.x = x\n        self.y = y\n        self.v = v\n    public computed n: ref{h}/i32\n        get()\n            self outlives k\n            k outlives h\n            h outlives self\n            return self.v@ref\nfunc rd(r: ref{origin e}/i32) -> ref{e}/i32\n    let b = By.init(r, r, 7)\n    return b.n", "UnsatisfiedOriginRelation_Kd")]
    [InlineData(Held + "    public computed n: i32\n        get() => self.v\n        set(value: i32)\n            self outlives h\n            h outlives self\n            self.x = self.v@ref\nfunc rd(r: ref{origin e}/i32) -> ref{e}/i32\n    var b = Bx.init(r, 7)\n    b.n = 3\n    return b.x", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("struct Outer {origin o}\n    public contract Cell\n        property item: ref{o}/i32\n            get()\n    public struct W\n        Self is Cell\n        let v: i32\n        public init(v: i32) => self.v = v\n        public computed item: ref{o}/i32\n            get()\n                self outlives o\n                o outlives self\n                return self.v@ref", "IncompatibleContractImplementation_Kd")]
    [InlineData("struct Outer {origin o}\n    public contract Cell\n        property item: ref{o}/i32\n            get()\n                self outlives o\n                o outlives self\n    public struct W\n        Self is Cell\n        let v: i32\n        public init(v: i32) => self.v = v\n        public computed item: ref{self}/i32\n            get()\n                return self.v@ref", "")]
    public void AnOmittedReceiverIsTheWrittenOneWhereLinesFixIt(string source, string codes)
    {
        Assert.Equal(codes, Codes(source));
        Assert.Equal(Unplaced(source), Unplaced(source.Replace("get()", "get(self: ref/Self)", StringComparison.Ordinal).Replace("set(value", "set(self: uniq/Self, value", StringComparison.Ordinal)));
    }

    // SPEC 15.3.4: a Field and another Constraint may name a conformance clause's Origin only where the Type's lines make it equal to a slot; an associated
    // specification may in any case.
    [Theory]
    [InlineData("struct Q {origin h}\n    Self is K<Cur{origin n}>\n", "    public let r: ref{n}/i32\n", "InvalidOriginBinding_Kd")]
    [InlineData("struct Q<T> {origin h}\n    Self is K<Cur{origin n}>\n    T is K<Cur{n}>\n", "", "InvalidOriginBinding_Kd")]
    [InlineData("struct Q {origin h}\n    Self is Source\n    Self is K<Cur{origin n}>\n", "    associate Item is Cur{n}\n", "")]
    public void AConformancesOriginEqualToASlotIsNamedOutsideIt(string header, string member, string unequal)
    {
        const string One = "    n outlives h\n", Other = "    h outlives n\n";
        Assert.Equal(string.Empty, Codes(Program(One + Other)));
        Assert.Equal(string.Empty, Codes(Program(Other + One)));
        Assert.Equal(unequal, Codes(Program(One)));
        Assert.Equal(unequal, Codes(Program(Other)));

        string Program(string lines) => "contract Source\n    associate Item\ncontract K<X>\nstruct Cur {origin at}\n    public let item: ref{at}/i32\n" + header + lines + member + "    public let q: ref{h}/i32";
    }

    // SPEC 6.4.2, 8.13.2: an override's premises are its original's, as the original's lines have made them.
    [Theory]
    [InlineData("        c outlives d\n        d outlives c\n", "")]
    [InlineData("        c outlives d\n", "UnprovenConstraint_Kd")]
    public void AnOverridesPremisesAreItsOriginalsAtTheEqualOrigins(string lines, string codes)
        => Assert.Equal(codes, Codes(
            "struct Ask\n    public func ask<T>(t: ref/T, v: ref{origin e}/i32) -> i32\n        T is Callable<(i32) -> ref{e}/i32>\n        return 0\n" +
            "open struct Base<T>\n    public init() => ()\n    public virtual func go(self: objref/Self, t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" +
            "        T is Callable<(i32) -> ref{d}/i32>\n" + lines + "        return 0\n" +
            "struct Leaf<T> : Base<T>\n    public init() : base() => ()\n    override func go(self: objref/Self, t: ref/T, x: ref/i32, y: ref/i32) -> i32\n        return Ask.ask(t, x)"));

    // SPEC 6.4.2 step 2, 6.4.3: two premises that the original's lines make one are one common premise, so an associated name that an override leaves
    // unqualified has one Contract, wherever the original stands; one line leaves two.
    [Theory]
    [InlineData("        c outlives d\n        d outlives c\n", "")]
    [InlineData("        c outlives d\n", "AmbiguousBinding_Kd")]
    public void TwoPremisesThatTheLinesMakeOneAreOneCommonPremise(string lines, string codes)
    {
        const string Contract = "contract K<X>\n    associate Item\n";
        const string Leaf = "struct Leaf<T> : Base<T>\n    public init() : base() => ()\n    override func go(self: objref/Self, t: ref/T, z: uniq/ref{c}/i32, w: uniq/ref{d}/i32, x: T.Item) -> i32 => 0\n";
        var original = "open struct Base<T>\n    public init() => ()\n    public virtual func go(self: objref/Self, t: ref/T, z: uniq/ref{origin c}/i32, w: uniq/ref{origin d}/i32, x: T.(K<ref{c}/i32>).Item) -> i32\n" +
            "        T is K<ref{c}/i32>\n        T is K<ref{d}/i32>\n" + lines + "        return 0\n";
        Assert.Equal(codes, Codes(Contract + original + Leaf));
        Assert.Equal(codes, Codes(Contract + Leaf + original));
    }

    // SPEC 8.13.2, 15.3.4, 15.6.1: what a projection of the original's header states, in its subject and its Contract alike, a header that restates it
    // states of its own Origins: its body reads it and its call owes it. Without the projection nothing states it.
    [Theory]
    [InlineData("i32", "")]
    [InlineData("S{s: c, t: d}.(K<ref{c}/ref{d}/i32>).Item", "UnprovenOriginRelation_Kd UnprovenOriginRelation_Kd ")]
    public void ARestatedHeaderStatesWhatTheOriginalsProjectionStates(string input, string unstated)
    {
        const string Projection = "S{s: c, t: d}.(K<ref{c}/ref{d}/i32>).Item", One = "UnprovenOriginRelation_Kd";
        const string Types = "contract K<X>\n    associate Item\nstruct S {origin s, origin t}\n    Self is K<ref{s}/ref{t}/i32>\n    associate K<ref{s}/ref{t}/i32>.Item is i32\n    public init() => ()\n";
        const string Header = "z: ref{c}/i32, w: ref{d}/i32, x: ", Origins = "z: ref{origin c}/i32, w: ref{origin d}/i32, x: ";
        var leaf = "struct Leaf : Base\n    public init() : base() => ()\n    override func go(self: objref/Self, " + Header + input + ") -> ref{c}/i32 => w\n";
        var given = "specialize func f<i32>(k: ref/i32, " + Header + input + ") -> ref{c}/i32 => w\n";
        foreach (var (statement, codes) in new[] { ("\n    b outlives a\n    return ", string.Empty), (" => ", One) })
        {
            foreach (var receiver in new[] { "Base", "Leaf" })
            {
                var call = "func use(o: objref/" + receiver + ", p: ref{origin a}/i32, q: ref{origin b}/i32) -> ref{a}/i32" + statement + "o.go(p, q, 1)";
                Assert.Equal(codes, Codes(Types + Base(Projection, "w") + leaf + call));
                Assert.Equal(codes, Codes(Types + leaf + Base(Projection, "w") + call));
            }

            Assert.Equal(codes, Codes(Types + General(Projection) + given + "func use(k: ref/i32, p: ref{origin a}/i32, q: ref{origin b}/i32) -> ref{a}/i32" + statement + "f(k, p, q, 1)"));
        }

        Assert.Equal(unstated + One, Codes(Types + Base("i32", "z") + leaf));

        static string Base(string input, string result) => "open struct Base\n    public init() => ()\n    public virtual func go(self: objref/Self, " + Origins + input + ") -> ref{c}/i32 => " + result + "\n";

        static string General(string input) => "func f<T>(k: ref/T, " + Origins + input + ") -> ref{c}/i32 => w\n";
    }

    // SPEC 15.4.1, 15.4.3: the omitted inputs complete first, then the lines make Origins equal, then the result defaults by the inputs as they are: an
    // input that the lines make `static` is Owned (rule 4). A line about another Origin makes none so.
    [Theory]
    [InlineData("func f(x: V{origin a}) -> V", "return x")]
    [InlineData("func f(x: V{origin a}, n: i32) -> (V, i32)", "return (x, n)")]
    [InlineData("func f(x: Option<ref{origin a}/i32>) -> Option<V>", "return .None")]
    [InlineData("func f<T>(x: V{origin a}, t: T) -> V\n    T is Owned", "return x")]
    public void AResultDefaultsByTheInputsThatTheLinesMakeStatic(string header, string body)
    {
        Assert.Equal(string.Empty, Codes(Slotted + header + "\n    a outlives static\n    static outlives a\n    " + body));
        Assert.StartsWith("MissingOriginBinding_Kd", Codes(Slotted + header + "\n    static outlives a\n    " + body), StringComparison.Ordinal);
    }

    // SPEC 15.2.2, 15.3.6: a cycle of any length, its lines in any order, makes its Origins equal, so that a specialization may restate each by the name of
    // another (8.13.2); a cycle that lacks a line makes none equal.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ACycleOfAnyLengthMakesItsOriginsEqual(int length)
    {
        var lines = Enumerable.Range(0, length).Select(i => $"    o{i} outlives o{(i + 1) % length}\n").ToArray();
        Assert.All(Orders(lines), order => Assert.Equal(string.Empty, Codes(Restated(order))));
        Assert.All(lines, line => Assert.Equal("UnprovenOriginContract_Kd", Codes(Restated(lines.Except([line])))));

        string Restated(IEnumerable<string> written)
        {
            var inputs = string.Join(", ", Enumerable.Range(0, length).Select(i => $"p{i}: ref{{origin o{i}}}/i32"));
            return $"func pick<T>(k: T, {inputs}) -> ref{{o0}}/i32\n{string.Concat(written)}    return p0\n" +
                $"specialize func pick<i32>(k: i32, {inputs.Replace("origin ", string.Empty, StringComparison.Ordinal)}) -> ref{{o{length - 1}}}/i32 => p{length - 1}";
        }

        static IEnumerable<IEnumerable<string>> Orders(IEnumerable<string> all)
            => all.Any() ? all.SelectMany(first => Orders(all.Except([first])).Select(rest => rest.Prepend(first))) : [[]];
    }

    // SPEC 15.2.2: a cycle through a meet makes its other end the meet, never an operand, also written operand by operand; one through `static` makes it
    // `static`; one that leaves an operand out states nothing of the meet.
    [Theory]
    [InlineData("r outlives x.s and y\n        x.s and y outlives r", "V{x.s and y}", "")]
    [InlineData("y outlives r\n        r outlives x.s and y\n        x.s outlives r", "V{x.s and y}", "")]
    [InlineData("r outlives x.s and y\n        x.s and y outlives r", "V{x.s}", "UnprovenOriginContract_Kd")]
    [InlineData("x.s and y outlives r", "V{x.s and y}", "UnprovenOriginContract_Kd")]
    [InlineData("r outlives static\n        static outlives r\n        x.s outlives r", "V{static}", "")]
    [InlineData("static outlives r\n        x.s outlives r", "V{static}", "UnprovenOriginContract_Kd")]
    public void ACycleThroughAMeetOrStaticIsItsValue(string lines, string restated, string codes)
        => Assert.Equal(codes, Codes(
            Slotted + "open struct Base\n    public init() => ()\n    public virtual func get(self: objref/Self, x: V, y: ref/i32) -> V{origin r}\n        " + lines + "\n        $abort(\"base\")\n" +
            "struct Leaf : Base\n    public init() : base() => ()\n    override func get(self: objref/Self, x: V, y: ref/i32) -> " + restated + " => $abort(\"leaf\")"));

    // SPEC 15.3.3, 15.3.6 (PLAN G3836): a local's braces that name the Origin which the declaration makes equal to a meet leave the meet's operands to what the
    // value gives, as omitted braces do; the name is then the meet of those, no longer than either.
    [Theory]
    [InlineData("ref{p}/i32", "    let b: Best{origins} = Best.init(x, y, x)\n    let k: ref{r}/i32 = b.best\n    return x", "")]
    [InlineData("ref{(p and q)}/i32", "    let b: Best{origins} = Best.init(x, y, y)\n    let k: ref{r}/i32 = b.best\n    return k", "")]
    [InlineData("ref{p}/i32", "    let b: Best{origins} = Best.init(x, y, y)\n    let k: ref{r}/i32 = b.best\n    return k", "UnprovenOriginRelation_Kd")]
    [InlineData("ref{p}/i32", "    var n = 5\n    let b: Best{origins} = Best.init(x, n@ref, y)\n    let k: ref{r}/i32 = b.best\n    n = 6\n    let z = k@follow\n    return x", "ComparisonLoanConflict_Kd")]
    public void ALocalNamesTheOriginThatItsTypeMakesEqualToAMeet(string result, string body, string codes)
    {
        const string Best = "struct Best {origin a, origin b, origin s}\n    s outlives (a and b)\n    (a and b) outlives s\n    public let left: ref{a}/i32\n    public let right: ref{b}/i32\n    public let best: ref{s}/i32\n" +
            "    public init(left: ref{a}/i32, right: ref{b}/i32, best: ref{s}/i32)\n        self.left = left\n        self.right = right\n        self.best = best\n";
        foreach (var origins in new[] { "{s: origin r}", "{a: origin c, b: origin d, s: origin r}" })
        {
            var source = Best + $"func f(x: ref{{origin p}}/i32, y: ref{{origin q}}/i32) -> {result}\n" + body.Replace("{origins}", origins, StringComparison.Ordinal);
            Assert.Equal(codes, Codes(source));
        }
    }

    // SPEC 11.4, 8.6.1, 5.4, 10.1: the value of a set stands in a computed Property's Type, for a conformance clause's Origin in storage, in a pointer's
    // pointee and in the Constraint that the selected candidate owes. The selection itself reads no Origin: `C is not (ref{x}/i32)` is Refuted at any `ref/i32`.
    [Theory]
    [InlineData("struct Box {origin h}\n    public let x: ref{h}/i32\n    public let v: i32\n    public init(x: ref{h}/i32)\n        self.x = x\n        self.v = 1\n    public computed n: ref{h}/i32\n        get(self: ref{origin a}/Self)\n            h outlives a\n            a outlives h\n            return self.v@ref", "")]
    [InlineData("struct Box {origin h}\n    public let x: ref{h}/i32\n    public let v: i32\n    public init(x: ref{h}/i32)\n        self.x = x\n        self.v = 1\n    public computed n: ref{h}/i32\n        get(self: ref{origin a}/Self)\n            h outlives a\n            return self.v@ref", "UnprovenOriginRelation_Kd")]
    [InlineData("contract K<T>\nstruct H {origin h}\n    Self is K<ref{origin n}/i32>\n    n outlives h\n    h outlives n\n    public let v: ref{n}/i32\n    public init(v: ref{h}/i32) => self.v = v", "")]
    [InlineData("contract K<T>\nstruct H {origin h}\n    Self is K<ref{origin n}/i32>\n    n outlives h\n    public let v: ref{n}/i32\n    public init(v: ref{h}/i32) => self.v = v", "InvalidOriginBinding_Kd UnprovenOriginRelation_Kd")]
    [InlineData("func take(b: ref/i32, c: ref/i32, q: raw/ref{c}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, k: ref/i32, p: raw/ref{b}/Option<ref{k}/i32>)\n    k outlives b\n    b outlives k\n    take(b, b, p@raw/(ref/Option<ref{b}/i32>))", "")]
    [InlineData("func take(b: ref/i32, c: ref/i32, q: raw/ref{c}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, k: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{k}/i32>)\n    k outlives b\n    b outlives k\n    take(b, c, p@raw/(ref/Option<ref{b}/i32>))", "UnprovenOriginRelation_Kd")]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\nfunc host(a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>, e: ref{p}/i32) -> i32 => k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>, t: ref/C) -> i32\n    C is not (ref{x}/i32)\n    x outlives y\n    y outlives x\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D) -> i32 => 1", "")]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\nfunc host(a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>, e: ref{p}/i32) -> i32\n    p outlives q\n    q outlives p\n    return k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>, t: ref/C) -> i32\n    C is (ref{y}/i32)\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D, tag: i32 = 0) -> i32 => 1", "")]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\nfunc host(a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>, e: ref{p}/i32) -> i32\n    p outlives q\n    return k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>, t: ref/C) -> i32\n    C is (ref{y}/i32)\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D, tag: i32 = 0) -> i32 => 1", "UnprovenConstraint_Kd")]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\nfunc host(a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>, e: ref{p}/i32) -> i32\n    q outlives p\n    return k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>, t: ref/C) -> i32\n    C is (ref{y}/i32)\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D, tag: i32 = 0) -> i32 => 1", "UnprovenConstraint_Kd")]
    public void EveryReaderFindsTheValueOfTheSet(string source, string codes) => Assert.Equal(codes, Codes(source));
}
