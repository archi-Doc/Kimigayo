// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.3.4, 15.3.7, 15.6.1: an input's Type may name another input's Origin, `x: ref/ref{y}/i32`, which is well formed only where y outlives x, and the body uses that.
// It is a premise of the signature: whoever takes the function for another Type, and whoever calls it, has to have it. Else a safe function returns a borrow of a dead local
// as one of a living value.
public class InputPremiseTest
{
    // `{F}` is the Function Type of the place and `{K}` the inputs of the one who calls: with the premise, then without it.
    private const string With = "(x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32";
    private const string Without = "(x: ref/ref/i32, y: ref/i32) -> ref{x}/i32";
    private const string Headed = "{origin b} (x: ref/ref{b}/i32, y: ref{b}/i32) -> ref{x}/i32";
    private const string Has = "k: ref/ref{v}/i32, v: ref/i32";
    private const string HasNot = "k: ref/ref/i32, v: ref/i32";

    private const string Two = "struct Two {origin a, origin b}\n    b outlives a\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
        "func first(t: Two{b: y}, y: ref/i32) -> ref{t.a}/i32 => y\n";

    private const string One = "func one {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y\n";

    private const string Note = "func note(list: uniq/Array<ref{p}/i32>, p: ref/i32) => list.append(p)\n";

    private const string Library = """
        func pick(x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y
        func keep(x: ref/ref/i32, y: ref/i32) -> ref{x}/i32 => x@follow
        struct Shop
            public init() => ()
            public func pick(x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y
        contract Maker
            associate Fn
            func make(self: ref/Self) -> Self.Fn
        struct View {origin s}
            public let at: ref{s}/i32
            public init(at: ref{s}/i32) => self.at = at
        func look(x: ref/View{y}, y: ref/i32) -> ref{x}/i32 => y

        """;

    // The places that take a function by a Type written there: each refuses one whose premise the Type does not state. The call behind it is good in both.
    [Theory]
    [InlineData("let f: {F} = pick\n    return f(k, v)", "UnprovenOriginContract_Kd pick")]
    [InlineData("let f: {F} = Shop.pick\n    return f(k, v)", "UnprovenOriginContract_Kd Shop.pick")]
    [InlineData("let f: " + Headed + " = pick\n    let g: {F} = f@move\n    return g(k, v)", "UnprovenOriginContract_Kd f@move")]
    [InlineData("let f: " + With + " = pick\n    let g: {F} = f@move\n    return g(k, v)", "UnprovenOriginContract_Kd f@move")]
    [InlineData("let w = func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y\n    let f: {F} = w\n    return f(k, v)", "UnprovenOriginContract_Kd w")]
    [InlineData("let w = func [] {origin b} (x: ref/ref{b}/i32, y: ref{b}/i32) -> ref{x}/i32 => y\n    let f: {F} = w\n    return f(k, v)", "UnprovenOriginContract_Kd w")]
    [InlineData("let f: {F} = func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y\n    return f(k, v)", "UnprovenOriginContract_Kd func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y")]
    [InlineData("let f: {F} = func [] (x, y) => y\n    return f(k, v)", "UnprovenOriginRelation_Kd y")]
    [InlineData("let f: Array<{F}> = [pick]\n    return f[0](k, v)", "UnprovenOriginContract_Kd pick")]
    [InlineData("let f: Option<{F}> = .Some(pick)\n    match f\n        .Some(let g) => return g(k, v)\n        .None => return k@follow", "UnprovenOriginContract_Kd pick")]
    [InlineData("return run(pick, k, v)\nfunc run(f: {F}, {K}) -> ref{k}/i32 => f(k, v)", "UnprovenOriginContract_Kd pick")]
    [InlineData("return give()(k, v)\nfunc give() -> ({F}) => pick", "UnprovenOriginContract_Kd pick")]
    [InlineData("let f: Step = pick\n    return f(k, v)\nalias Step = {F}", "UnprovenOriginContract_Kd pick")]
    [InlineData("let b = Box.init(pick)\n    return b.f(k, v)\nstruct Box\n    public let f: {F}\n    public init(f: {F}) => self.f = f@move", "UnprovenOriginContract_Kd pick")]
    [InlineData("let f: " + With + " = pick\n    let b = Box.init(f@move)\n    return open(b, k, v)\nstruct Box<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\nfunc open(b: ref/Box<{F}>, {K}) -> ref{k}/i32 => b.f(k, v)", "UnprovenOriginContract_Kd b")]
    [InlineData("return k@follow\nfunc take(f: uniq/Array<{F}>) -> isize => f.length\nfunc go(f: uniq/Array<" + With + ">) -> isize => take(f)", "UnprovenOriginContract_Kd f")]
    [InlineData("return k@follow\nfunc run(g: (" + With + ") -> ()) => g(pick)\nfunc host(h: ({F}) -> ()) => run(h@move)", "UnprovenOriginContract_Kd h@move")]
    [InlineData("return Mk.init().make()(k, v)\nstruct Mk\n    Self is Maker\n    associate Maker.Fn is {F}\n    public init() => ()\n    public func make(self: ref/Self) -> ({F}) => func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y", "UnprovenOriginContract_Kd func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y")]
    public void ATypeWithoutThePremiseTakesNoFunctionThatHasIt(string body, string record)
        => Check(body, record);

    // A Constraint, a requirement, an original and a virtual function: what stands in for them states no premise that they do not.
    [Theory]
    [InlineData("return use(pick, k, v)\nfunc use<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<{F}>\n    return f(k, v)", "UnprovenConstraint_Kd pick")]
    [InlineData("return outer(pick, k, v)\nfunc use<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<{F}>\n    return f(k, v)\nfunc outer<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<" + With + ">\n    return use(f, k, v)", "UnprovenConstraint_Kd use(f, k, v)")]
    [InlineData("return outer(pick, k, v)\nfunc use<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<{F}>\n    return f(k, v)\nfunc outer<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<" + Headed + ">\n    return use(f, k, v)", "UnprovenConstraint_Kd use(f, k, v)")]
    [InlineData("return outer(pick, k, v)\nfunc use<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<{F}>\n    return f(k, v)\nfunc outer(f: " + With + ", {K}) -> ref{k}/i32 => use(f, k, v)", "UnprovenConstraint_Kd f")]
    [InlineData("return k@follow\nfunc use<G>(g: ref/G)\n    G is Callable<((" + With + ") -> ())>\n    g(pick)\nfunc outer<G>(g: ref/G)\n    G is Callable<(({F}) -> ())>\n    use(g)", "UnprovenConstraint_Kd use(g)")]
    [InlineData("let m = Mk.init()\n    return ask(m, k, v)\nstruct Mk\n    Self is Maker\n    associate Maker.Fn is " + With + "\n    public init() => ()\n    public func make(self: ref/Self) -> (" + With + ") => func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y\nfunc ask<M>(m: ref/M, {K}) -> ref{k}/i32\n    M is Maker\n    M.Fn is Callable<{F}>\n    return m.make()(k, v)", "UnprovenConstraint_Kd ask(m, k, v)")]
    [InlineData("return k@follow\ncontract Get\n    func get(self: ref/Self, {X}, y: ref/i32) -> ref{x}/i32\nstruct G\n    Self is Get\n    public init() => ()\n    public func get(self: ref/Self, x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y", "IncompatibleContractImplementation_Kd Self is Get")]
    [InlineData("return k@follow\nopen struct A\n    public init() => ()\n    public virtual func get(self: objref/Self, {X}, y: ref/i32) -> ref{x}/i32 => x@follow\nstruct B: A\n    public init() => ()\n    override func get(self: objref/Self, x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y", "UnprovenOriginContract_Kd ref/ref{y}/i32")]
    [InlineData("return k@follow\nfunc one<T>({T}, y: ref/T) -> ref{x}/T => x@follow\nspecialize func one<i32>(x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y", "UnprovenOriginContract_Kd ref/ref{y}/i32")]
    public void NoImplementationStatesAPremiseOfItsOwn(string body, string record)
        => Check(body, record);

    // The other side of the same premise: the value, the Constraint or the requirement states it, and a caller without it is refused.
    [Theory]
    [InlineData("let f: " + With + " = pick\n    return f(k, v)", "f(k, v)")]
    [InlineData("let f: " + Headed + " = pick\n    return f(k, v)", "f(k, v)")]
    [InlineData("return use(pick, k, v)\nfunc use<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<" + With + ">\n    return f(k, v)", "f(k, v)")]
    [InlineData("return use(pick, k, v)\nfunc use<F>(f: ref/F, {K}) -> ref{k}/i32\n    F is Callable<" + Headed + ">\n    return f(k, v)", "f(k, v)")]
    [InlineData("return use(k, v)\nfunc use({K}, f: " + With + " = pick) -> ref{k}/i32 => f(k, v)", "f(k, v)")]
    [InlineData("let w = func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y\n    return w(k, v)", "w(k, v)")]
    [InlineData("let b = Box.init(pick)\n    return b.f(k, v)\nstruct Box\n    public let f: " + With + "\n    public init(f: " + With + ") => self.f = f@move", "b.f(k, v)")]
    [InlineData("let n: " + With + " = pick\n    let w: " + Without + " = keep\n    let f = if v@follow > 0 => n@move else => w@move\n    return f(k, v)", "f(k, v)")]
    [InlineData("let n: " + With + " = pick\n    let w: " + Without + " = keep\n    let f = if v@follow > 0 => w@move else => n@move\n    return f(k, v)", "f(k, v)")]
    [InlineData("return ask(k, v)\ncontract Get\n    func get(self: ref/Self, x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32\nstruct G\n    Self is Get\n    public init() => ()\n    public func get(self: ref/Self, x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y\nfunc ask({K}) -> ref{k}/i32 => by(G.init(), k, v)\nfunc by<T>(g: T, {K}) -> ref{k}/i32\n    T is Get\n    return g.get(k, v)", "g.get(k, v)")]
    [InlineData("return use(k, v)\nfunc use({K}) -> ref{k}/i32 => by(Mk.init(), k, v)\nstruct Mk\n    Self is Maker\n    associate Maker.Fn is " + With + "\n    public init() => ()\n    public func make(self: ref/Self) -> (" + With + ") => func [] (x: ref/ref{y}/i32, y: ref/i32) -> ref{x}/i32 => y\nfunc by<M>(m: M, {K}) -> ref{k}/i32\n    M is Maker\n    M.Fn is Callable<" + With + ">\n    let f = m.make()\n    return f(k, v)", "f(k, v)")]
    public void ACallerHasThePremiseOfWhatItCalls(string body, string call)
        => Check(body, "UnprovenOriginRelation_Kd " + call, With);

    // Other forms of a premise: a slot, a clause of a struct, one Origin for two inputs, an exclusive list that keeps the other input, an Origin that the result alone names.
    [Theory]
    [InlineData(
        "func f(k: ref/View{v}, v: ref/i32) -> ref{k}/i32\n    let g: (x: ref/View{y}, y: ref/i32) -> ref{x}/i32 = look\n    return g(k, v)",
        "func f(k: ref/View, v: ref/i32) -> ref{k}/i32\n    let g: (x: ref/View, y: ref/i32) -> ref{x}/i32 = look\n    return g(k, v)",
        "UnprovenOriginContract_Kd look")]
    [InlineData(
        "func f(k: ref/View{v}, v: ref/i32) -> ref{k}/i32\n    let g: {origin b} (x: ref/View{b}, y: ref{b}/i32) -> ref{x}/i32 = look\n    return g(k, v)",
        "func f(k: ref/View, v: ref/i32) -> ref{k}/i32\n    let g: {origin b} (x: ref/View{b}, y: ref{b}/i32) -> ref{x}/i32 = look\n    return g(k, v)",
        "UnprovenOriginRelation_Kd g(k, v)")]
    [InlineData(
        Two + "func f(t: Two{b: v}, v: ref/i32) -> ref{t.a}/i32\n    let g: (t: Two{b: y}, y: ref/i32) -> ref{t.a}/i32 = first\n    return g(t@move, v)",
        Two + "func f(t: Two, v: ref/i32) -> ref{t.a}/i32\n    let g: (t: Two, y: ref/i32) -> ref{t.a}/i32 = first\n    return g(t@move, v)",
        "UnprovenOriginContract_Kd first")]
    [InlineData(
        One + "func f(k: ref/i32, v: ref/i32) -> ref{k and v}/i32\n    let g: {origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32 = one\n    return g(k, v)",
        One + "func f(k: ref/i32, v: ref/i32) -> ref{k}/i32\n    let g: (ref{k}/i32, ref/i32) -> ref{k}/i32 = one\n    return g(k, v)",
        "UnprovenOriginContract_Kd one")]
    [InlineData(
        One + "func f(k: ref/i32, v: ref/i32) -> ref{k and v}/i32\n    let g: (x: ref/i32, y: ref/i32) -> ref{x and y}/i32 = one\n    return g(k, v)",
        One + "func f(k: ref/i32, v: ref/i32) -> ref{k}/i32\n    let g: (x: ref/i32, y: ref/i32) -> ref{x}/i32 = one\n    return g(k, v)",
        "UnprovenOriginContract_Kd one")]
    [InlineData(
        Note + "func f(add: (list: uniq/Array<ref{p}/i32>, p: ref/i32) -> (), list: uniq/Array<ref{p}/i32>, p: ref/i32) => add(list, p)\nfunc g(list: uniq/Array<ref{p}/i32>, p: ref/i32) => f(note, list, p)",
        Note + "func f(add: (uniq/Array<ref/i32>, ref/i32) -> (), list: uniq/Array<ref/i32>, p: ref/i32) => add(list, p)\nfunc g(list: uniq/Array<ref/i32>, p: ref/i32) => f(note, list, p)",
        "UnprovenOriginContract_Kd note")]
    [InlineData(
        "func none {origin s} () -> Option<ref{s}/i32> => .None\nfunc f(v: ref/i32) -> Option<ref{v}/i32>\n    let g: {origin a} () -> Option<ref{a}/i32> = none\n    return g()",
        "func f(v: ref/i32, h: () -> Option<ref{v}/i32>) -> Option<ref{v}/i32>\n    let g: {origin a} () -> Option<ref{a}/i32> = h@move\n    return g()",
        "UnprovenOriginContract_Kd h@move")]
    public void EachFormOfAPremiseIsOneOfItsTaker(string valid, string invalid, string record)
    {
        Assert.Empty(Records(valid));
        Assert.Equal([record], Records(invalid));
    }

    // SPEC 8.2.3: two Function Types are one where their Origins stand at the same places. Names, those of the header and its order, and whether a header or an omission makes an
    // Origin are no part of the Type; another tie is another Type.
    [Theory]
    [InlineData("(x: ref/i32, y: ref/i32) -> ref{x}/i32", "(u: ref/i32, v: ref/i32) -> ref{u}/i32", true)]
    [InlineData("(x: ref/i32, y: ref/i32) -> i32", "(ref/i32, ref/i32) -> i32", true)]
    [InlineData("{origin c, origin d} (uniq/Array<ref{c}/i32>, ref{c}/i32, uniq/Array<ref{d}/i32>, ref{d}/i32) -> ()", "{origin d, origin c} (uniq/Array<ref{c}/i32>, ref{c}/i32, uniq/Array<ref{d}/i32>, ref{d}/i32) -> ()", true)]
    [InlineData("{origin c} (ref{c}/i32, ref{c}/i32) -> ref{c}/i32", "(x: ref/i32, y: ref{x}/i32) -> ref{y}/i32", true)]
    [InlineData("(x: ref/i32, y: ref/i32) -> ref{x and y}/i32", "(u: ref/i32, v: ref/i32) -> ref{v and u}/i32", true)]
    [InlineData("(x: ref/i32, y: ref/i32, z: ref{x and y}/i32) -> i32", "(u: ref/i32, v: ref/i32, w: ref{v and u}/i32) -> i32", true)]
    [InlineData("{origin c, origin d} () -> (Option<ref{c}/i32>, Option<ref{d}/i32>)", "{origin d, origin c} () -> (Option<ref{c}/i32>, Option<ref{d}/i32>)", true)]
    [InlineData("{origin c} (ref{c}/i32, ref{c}/i32) -> i32", "(x: ref/i32, y: ref/i32) -> i32", false)]
    [InlineData("(x: ref/i32, y: ref/i32) -> ref{x}/i32", "(x: ref/i32, y: ref/i32) -> ref{y}/i32", false)]
    [InlineData("{origin c} (ref{c}/i32, ref{c}/i32) -> ref{c}/i32", "(x: ref/i32, y: ref/i32) -> ref{x and y}/i32", false)]
    [InlineData("{origin c} () -> Option<ref{c}/i32>", "() -> Option<ref{static}/i32>", false)]
    [InlineData("(x: ref/ref/i32) -> ref{x}/i32", "{origin c} (ref{c}/ref{c}/i32) -> ref{c}/i32", false)]
    public void AFunctionTypeIsThePlacesOfItsOrigins(string one, string other, bool same)
    {
        foreach (var (a, b) in new[] { (one, other), (other, one) })
        {
            Assert.Equal(same ? [] : ["UnprovenOriginContract_Kd q"], Records($"func fit(p: uniq/Array<{a}>) -> isize => p.length\nfunc go(q: uniq/Array<{b}>) -> isize => fit(q)"));
        }
    }

    // `body` is that of a function which has the premise, then of one which has it not; `without` is `{F}` there.
    private static void Check(string body, string record, string without = Without)
    {
        Assert.Empty(Records(Filled(With, Has, "ref{y}")));
        Assert.Equal([record], Records(Filled(without, HasNot, "ref")));

        string Filled(string type, string inputs, string inner)
            => $"func launder({{K}}) -> ref{{k}}/i32\n    {body}".Replace("{F}", type).Replace("{K}", inputs).Replace("{X}", $"x: ref/{inner}/i32").Replace("{T}", $"x: ref/{inner}/T");
    }

    // Each record's code and text.
    private static IEnumerable<string> Records(string source)
        => DiagnosticCorpus.Check(Library + source + "\npublic func main() => ()\n").Diagnostics.Select(x => $"{x.Code} {(Library + source).AsSpan(x.Span!.Value.Start, x.Span.Value.Length)}");
}
