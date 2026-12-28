// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.2.2, 15.3.3, 15.4.1 (DECISIONS Q48, Q49 (b)): Origins that outlive each other, also through others, are equal, and one that the declaration
// declares takes the value of its set in everything that the declaration binds.
public partial class OriginRedesignTest
{
    private const string Equal = "    origin c outlives d\n    origin d outlives c\n";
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

            string Of(string name, string indent = "    ") => (indent + constraint + "\n").Replace("O}", name + "}", StringComparison.Ordinal).Replace("\n    T", "\n" + indent + "T", StringComparison.Ordinal);

            string Called(string lines) => Kinds + "func ask<T>(t: ref/T, v: ref{origin e}/i32) -> i32\n" + Of("e") + "    return 0\n" +
                "func from<T>(t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + Of(stated) + lines +
                $"    return ask(t, {(asked == "c" ? "x" : "y")})";

            string Required(string lines) => Kinds + "contract R\n    func go<T>(self: ref/Self, t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" +
                Of(stated, "        ") + lines.Replace("    origin", "        origin", StringComparison.Ordinal) + "struct I\n    Self is R\n    public init() => ()\n" +
                "    public func go<T>(self: ref/Self, t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + Of(asked, "        ") + "        return 0";

            string Nested(string lines) => Kinds + "func ask<T>(t: ref/T, v: ref{origin e}/i32) -> i32\n" + Of("e") + "    return 0\n" +
                "func outer(x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" + lines + "    func from<T>(t: ref/T, v: ref{" + asked + "}/i32) -> i32\n" + Of(stated, "        ") +
                "        return ask(t, v)\n    return 0";
        }
    }

    // SPEC 6.4.2, 8.13.2: an override's premises are its original's, as the original's lines have made them.
    [Theory]
    [InlineData("        origin c outlives d\n        origin d outlives c\n", "")]
    [InlineData("        origin c outlives d\n", "UnprovenConstraint_Kd")]
    public void AnOverridesPremisesAreItsOriginalsAtTheEqualOrigins(string lines, string codes)
        => Assert.Equal(codes, Codes(
            "struct Ask\n    public func ask<T>(t: ref/T, v: ref{origin e}/i32) -> i32\n        T is Callable<(i32) -> ref{e}/i32>\n        return 0\n" +
            "open struct Base<T>\n    public init() => ()\n    public virtual func go(self: objref/Self, t: ref/T, x: ref{origin c}/i32, y: ref{origin d}/i32) -> i32\n" +
            "        T is Callable<(i32) -> ref{d}/i32>\n" + lines + "        return 0\n" +
            "struct Leaf<T> : Base<T>\n    public init() : base() => ()\n    override func go(self: objref/Self, t: ref/T, x: ref/i32, y: ref/i32) -> i32\n        return Ask.ask(t, x)"));

    // SPEC 15.4.1, 15.4.3: the omitted inputs complete first, then the lines make Origins equal, then the result defaults by the inputs as they are: an
    // input that the lines make `static` is Owned (rule 4). A line about another Origin makes none so.
    [Theory]
    [InlineData("func f(x: V{origin a}) -> V", "return x")]
    [InlineData("func f(x: V{origin a}, n: i32) -> (V, i32)", "return (x, n)")]
    [InlineData("func f(x: Option<ref{origin a}/i32>) -> Option<V>", "return .None")]
    [InlineData("func f<T>(x: V{origin a}, t: T) -> V\n    T is Owned", "return x")]
    public void AResultDefaultsByTheInputsThatTheLinesMakeStatic(string header, string body)
    {
        Assert.Equal(string.Empty, Codes(Slotted + header + "\n    origin a outlives static\n    origin static outlives a\n    " + body));
        Assert.StartsWith("MissingOriginBinding_Kd", Codes(Slotted + header + "\n    origin static outlives a\n    " + body), StringComparison.Ordinal);
    }

    // SPEC 15.2.2, 15.3.6: a cycle of any length, its lines in any order, makes its Origins equal, so that a specialization may restate each by the name of
    // another (8.13.2); a cycle that lacks a line makes none equal.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ACycleOfAnyLengthMakesItsOriginsEqual(int length)
    {
        var lines = Enumerable.Range(0, length).Select(i => $"    origin o{i} outlives o{(i + 1) % length}\n").ToArray();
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
    [InlineData("origin r outlives x.s and y\n        origin x.s and y outlives r", "V{x.s and y}", "")]
    [InlineData("origin y outlives r\n        origin r outlives x.s and y\n        origin x.s outlives r", "V{x.s and y}", "")]
    [InlineData("origin r outlives x.s and y\n        origin x.s and y outlives r", "V{x.s}", "UnprovenOriginContract_Kd")]
    [InlineData("origin x.s and y outlives r", "V{x.s and y}", "UnprovenOriginContract_Kd")]
    [InlineData("origin r outlives static\n        origin static outlives r\n        origin x.s outlives r", "V{static}", "")]
    [InlineData("origin static outlives r\n        origin x.s outlives r", "V{static}", "UnprovenOriginContract_Kd")]
    public void ACycleThroughAMeetOrStaticIsItsValue(string lines, string restated, string codes)
        => Assert.Equal(codes, Codes(
            Slotted + "open struct Base\n    public init() => ()\n    public virtual func get(self: objref/Self, x: V, y: ref/i32) -> V{origin r}\n        " + lines + "\n        $abort(\"base\")\n" +
            "struct Leaf : Base\n    public init() : base() => ()\n    override func get(self: objref/Self, x: V, y: ref/i32) -> " + restated + " => $abort(\"leaf\")"));

    // SPEC 11.4, 8.6.1, 5.4, 10.3: the value of a set stands in a computed Property's Type, for a conformance clause's Origin in storage, in a pointer's
    // pointee and in the Constraint of a candidate.
    [Theory]
    [InlineData("struct Box {origin h}\n    public let x: ref{h}/i32\n    public init(x: ref{h}/i32) => self.x = x\n    public computed n: ref/i32\n        get(self: ref{origin a}/Self) -> ref{origin r}/i32\n            origin r outlives h\n            origin h outlives a\n            origin a outlives r\n            return self.x", "")]
    [InlineData("contract Named\n    property item: ref/i32\n        get(self: ref{origin s}/Self) -> ref{origin r}/i32\n            origin s outlives r\n            origin r outlives s", "")]
    [InlineData("contract K<T>\nstruct H {origin h}\n    Self is K<ref{origin n}/i32>\n    origin n outlives h\n    origin h outlives n\n    public let v: ref{n}/i32\n    public init(v: ref{h}/i32) => self.v = v", "")]
    [InlineData("contract K<T>\nstruct H {origin h}\n    Self is K<ref{origin n}/i32>\n    origin n outlives h\n    public let v: ref{n}/i32\n    public init(v: ref{h}/i32) => self.v = v", "InvalidOriginBinding_Kd UnprovenOriginRelation_Kd")]
    [InlineData("func take(b: ref/i32, c: ref/i32, q: raw/ref{c}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, k: ref/i32, p: raw/ref{b}/Option<ref{k}/i32>)\n    origin k outlives b\n    origin b outlives k\n    take(b, b, p@raw/(ref/Option<ref{b}/i32>))", "")]
    [InlineData("func take(b: ref/i32, c: ref/i32, q: raw/ref{c}/Option<ref{b}/i32>) => ()\nfunc f(b: ref/i32, k: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{k}/i32>)\n    origin k outlives b\n    origin b outlives k\n    take(b, c, p@raw/(ref/Option<ref{b}/i32>))", "UnprovenOriginRelation_Kd")]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\nfunc host(a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>, e: ref{p}/i32) -> i32 => k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>, t: ref/C) -> i32\n    C is not (ref{x}/i32)\n    origin x outlives y\n    origin y outlives x\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D) -> i32 => 1", "AmbiguousBinding_Kd")]
    public void EveryReaderFindsTheValueOfTheSet(string source, string codes) => Assert.Equal(codes, Codes(source));
}
