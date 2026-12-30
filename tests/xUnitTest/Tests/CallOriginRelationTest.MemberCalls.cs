// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// One question decides which call opens the Type of its receiver (Binding.NamesOccurrence): an accessor's, a loop's entry's and an operator's have the verdict of the same
// contract as a method called by its name (PLAN G4049, G1003). Each -v uses the result at the shorter of two borrows, each -i at the longer lifetime that nothing proves.
// Dev 28b0d3469 refused every -v but the named guards; the -i are guards, but for kept-i and those of a Loan, where it had its record at the call.
public partial class CallOriginRelationTest
{
    private const string Pair = "{origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n";
    private const string First = "    public computed first: ref{b}/i32\n        get()\n            a outlives b\n            return self.x\n    public func take(self: ref/Self) -> ref{b}/i32\n        a outlives b\n        return self.x\n";
    private const string Local = "(p: ref/i32, q: ref/i32) -> i32\n    let t = Two.init(p, q)\n    ";
    private const string Kept = "(p: ref/i32, q: ref{origin k}/i32) -> ref{k}/i32\n    let t = Two.init(p, q)\n    ";
    private const string Related = "struct It {origin a, origin b}\n    a outlives b\n    Self is Iterator\n    associate Iterator.Item is ref{b}/i32\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
        "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public func next(self: uniq/Self) -> Option<ref{b}/i32> => .None\n";

    private const string Premised = "struct Two<T> {origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public let v: T\n    public init(x: ref{a}/i32, y: ref{b}/i32, v: T)\n        self.x = x\n        self.y = y\n        self.v = v@move\n" +
        "    Self is Negatable when T is Copy\n        associate Negatable.Output is It{a: a, b: b}\n        public func negated(self: ref/Self) -> It{a: a, b: b} => It.init(self.x, self.y)\n";

    private const string Sink = "    public let f: (ref{c}/i32) -> ()\n    public let y: ref{v}/i32\n    public init(f: (ref{c}/i32) -> (), y: ref{v}/i32)\n        self.f = f@move\n        self.y = y\n";

    // SPEC 11.3, 11.3.1, 11.4, 7.3.3, 15.6.4 steps 1 and 3, 15.3.6: the clause of a getter. local, written: a `let`, a `var`. parameter, layers: behind one borrow or two. shared: an `rc` payload.
    // captured: in a Closure's body. inner: by another member of the Type. derived: the slot of a base. nested: one of the enclosing Type. variant: an enum. invariant: b is, a is not; with a invariant
    // too the relation stands between the receiver's own Origins. lent: the Loan of n is in the shorter slot. Guards: written, invariant.
    [Theory]
    [InlineData("local-v", "", Local + "return t.first@follow\n", "")]
    [InlineData("local-i", "", Kept + "return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("written-v", "", "(p: ref/i32, q: ref/i32) -> i32\n    var t = Two.init(p, q)\n    return t.first@follow\n", "")]
    [InlineData("written-i", "", "(p: ref/i32, q: ref{origin k}/i32) -> ref{k}/i32\n    var t = Two.init(p, q)\n    return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("temporary-v", "", "(p: ref/i32, q: ref/i32) -> i32\n    return Two.init(p, q).first@follow\n", "")]
    [InlineData("temporary-i", "", "(p: ref/i32, q: ref{origin k}/i32) -> ref{k}/i32\n    return Two.init(p, q).first\n", "UnprovenOriginRelation_Kd: return Two.init(p, q).first")]
    [InlineData("parameter-v", "", "(t: ref/Two) -> i32\n    return t.first@follow\n", "")]
    [InlineData("parameter-i", "", "(t: ref/Two{a: origin s, b: origin u}) -> ref{u}/i32\n    return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("layers-v", "", "(t: ref/ref{origin i}/Two) -> i32\n    return t.first@follow\n", "")]
    [InlineData("layers-i", "", "(t: ref/ref{origin i}/Two{a: origin s, b: origin u}) -> ref{u}/i32\n    return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("shared-v", "", "(p: ref/i32, q: ref/i32) -> i32\n    let t = Two.init(p, q)@rc\n    return t.first@follow\n", "")]
    [InlineData("shared-i", "", "(p: ref/i32, q: ref{origin k}/i32) -> ref{k}/i32\n    let t = Two.init(p, q)@rc\n    return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("captured-v", "", Local + "let g = func [t@ref] () -> i32 => t.first@follow\n    return g()\n", "")]
    [InlineData("inner-v", "    public func value(self: ref/Self) -> i32 => self.first@follow\n", Local + "return t.value()\n", "")]
    [InlineData("inner-i", "    public func value(self: ref/Self) -> ref{b}/i32 => self.first\n", Local + "return t.value()@follow\n", "UnprovenOriginRelation_Kd: public func value(self: ref/Self) -> ref{b}/i32 => self.first")]
    [InlineData("derived-v", "derived", "(p: ref/i32, q: ref/i32) -> i32\n    let t = Leaf.init(p, q)\n    return t.first@follow\n", "")]
    [InlineData("derived-i", "derived", "(p: ref/i32, q: ref{origin k}/i32) -> ref{k}/i32\n    let t = Leaf.init(p, q)\n    return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("nested-v", "nested", "(t: ref/Outer{origin s}.Inner{origin u}) -> i32\n    return t.first@follow\n", "")]
    [InlineData("nested-i", "nested", "(t: ref/Outer{origin s}.Inner{origin u}) -> ref{u}/i32\n    return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("variant-v", "variant", "(p: ref/i32, q: ref/i32) -> i32\n    let t = Two.Both(p, q)\n    return t.first@follow\n", "")]
    [InlineData("variant-i", "variant", "(p: ref/i32, q: ref{origin k}/i32) -> ref{k}/i32\n    let t = Two.Both(p, q)\n    return t.first\n", "UnprovenOriginRelation_Kd: return t.first")]
    [InlineData("invariant-v", "invariant", "(t: ref/Seen{a: origin s, b: origin u}) -> i32\n    s outlives u\n    return t.first@follow\n", "")]
    [InlineData("invariant-i", "invariant", "(t: ref/Seen{a: origin s, b: origin u}) -> i32\n    return t.first@follow\n", "UnprovenOriginRelation_Kd: return t.first@follow")]
    [InlineData("lent-v", "", "(p: ref/i32, q: ref/i32) -> i32\n    var n = 3\n    let t = Two.init(n@ref, q)\n    let r = t.first@follow\n    n = 4\n    return r + n\n", "")]
    [InlineData("lent-i", "", "(p: ref/i32, q: ref/i32) -> i32\n    var n = 3\n    let t = Two.init(n@ref, q)\n    let r = t.first\n    n = 4\n    return r@follow\n", "ComparisonLoanConflict_Kd: n = 4")]
    public void AGettersClauseHasTheVerdictOfAMethods(string form, string types, string body, string records)
    {
        var program = types switch
        {
            "derived" => "open struct Two " + Pair + First + "struct Leaf {origin a, origin b}: Two{a: a, b: b}\n    public init(x: ref{a}/i32, y: ref{b}/i32): base(x, y) => ()\n",
            "nested" => "struct Outer {origin a}\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public struct Inner {origin b}\n        public let x: ref{a}/i32\n        public let y: ref{b}/i32\n" +
                "        public init(x: ref{a}/i32, y: ref{b}/i32)\n            self.x = x\n            self.y = y\n" + First.Replace("    p", "        p", StringComparison.Ordinal).Replace("\n    ", "\n        ", StringComparison.Ordinal).Replace("            public", "        public", StringComparison.Ordinal),
            "variant" => "enum Two {origin a, origin b}\n    Both(ref{a}/i32, ref{b}/i32)\n" + First.Replace("            return self.x", "            match self\n                .Both(let x, _) => return x", StringComparison.Ordinal).Replace("        return self.x", "        match self\n            .Both(let x, _) => return x", StringComparison.Ordinal),
            "invariant" => "struct Seen {origin a, origin b}\n    public let x: ref{a}/i32\n    public let f: (ref{a}/i32) -> ref{a}/i32\n    public let g: (ref{b}/i32) -> ref{b}/i32\n" + First,
            _ => "struct Two " + Pair + First + types,
        };
        foreach (var member in new[] { "first", "take()" })
        {
            string At(string text) => text.Replace(".first", "." + member, StringComparison.Ordinal);
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {member}", (types.StartsWith("    ", StringComparison.Ordinal) ? At(program) : program) + "func f" + At(body) + Main, At(records));
        }
    }

    // SPEC 11.4, 15.6.1, 15.3.6, 15.3.7: a relation that a result's Type needs and its definition does not prove, by either end. shorter: the clause of the Type of the result. kept: the same from a borrowed parameter, both ends read; its twin asks the shorter end for the longer lifetime. argument: a borrow layer over
    // a Type argument's Origin. condition: one that a conformance publishes, which a projection of the result uses.
    // A definition that proves the relation itself (own, a guard: over the receiver's borrow) opens nothing.
    [Theory]
    [InlineData("shorter-v", "    public MEMBER It{a: a, b: b} => It.init(self.x, self.y)\n", Local + "return t.first.y@follow\n", "")]
    [InlineData("shorter-i", "    public MEMBER It{a: a, b: b} => It.init(self.x, self.y)\n", Kept + "return t.first.y\n", "UnprovenOriginRelation_Kd: return t.first.y")]
    [InlineData("kept-v", "    public MEMBER It{a: a, b: b} => It.init(self.x, self.y)\n", "(t: ref/Two) -> i32\n    let c = t.first\n    return c.x@follow + c.y@follow\n", "")]
    [InlineData("kept-i", "    public MEMBER It{a: a, b: b} => It.init(self.x, self.y)\n", "(t: ref/Two{a: origin s, b: origin u}) -> ref{s}/i32\n    let c = t.first\n    return c.y\n", "UnprovenOriginRelation_Kd: return c.y")]
    [InlineData("argument-v", "    public MEMBER Option<ref{b}/ref{a}/i32> => .None\n", Local + "let r = t.first\n    return 1\n", "")]
    [InlineData("argument-i", "    public MEMBER Option<ref{b}/ref{a}/i32> => .None\n", "(p: ref/i32, q: ref/i32) -> i32\n    var n = 3\n    let t = Two.init(n@ref, q)\n    let r = t.first\n    n = 4\n    let z = r\n    return 1\n", "ComparisonLoanConflict_Kd: n = 4")]
    [InlineData("condition-v", "    public MEMBER Zip{p: a, q: b}.(Pairing).Joined => .None\n", Local + "let r = t.first\n    return 1\n", "")]
    [InlineData("condition-i", "    public MEMBER (Zip{p: a, q: b}.(Pairing).Count, ref{b}/i32) => (1, self.y)\n", Kept + "return t.first.1\n", "UnprovenOriginRelation_Kd: return t.first.1")]
    [InlineData("own-v", "    public MEMBER Option<ref{self}/ref{a}/i32> => .None\n", Local + "let r = t.first\n    return 1\n", "")]
    public void ARelationOfAResultOpensTheReceiver(string form, string member, string body, string records)
    {
        const string Zip = "contract Pairing\n    associate Joined\n    associate Count\nstruct Zip {origin p, origin q}\n    Self is Pairing\n    associate Pairing.Joined is Option<ref{q}/ref{p}/i32>\n    associate Pairing.Count is i32\n";
        foreach (var method in new[] { false, true })
        {
            string At(string text) => method ? text.Replace("t.first", "t.first()", StringComparison.Ordinal) : text;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {method}", Related + Zip + "struct Two " + Pair + ResultMember(member, method) + "func f" + At(body) + Main, At(records));
        }
    }

    // SPEC 15.6.1, 15.3.6: only the longer end of the relation names a slot, at a contravariant position, where the call takes a longer one.
    [Theory]
    [InlineData("getter", "    public computed first: Option<Need{c: c, v: v}>\n        get() => .None\n", "h.first")]
    [InlineData("method", "    public func first(self: ref/Self) -> Option<Need{c: c, v: v}> => .None\n", "h.first()")]
    [InlineData("an Origin of its own", "    public func first(self: ref/Self, at: uniq/ref{origin w}/i32) -> Option<Need{c: c, v: w}> => .None\n", "h.first(at)")]
    public void ALongerEndOfAResultOpensTheReceiver(string form, string member, string call)
    {
        var program = "struct Need {origin c, origin v}\n    c outlives v\n" + Sink + "struct Hold {origin c, origin v}\n" + Sink + member +
            $"func f(h: ref/Hold{{c: origin p, v: origin q}}, at: uniq/ref{{origin r}}/i32) -> i32\n    let need = {call}\n    return 1\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);
    }

    // SPEC 11.3.1, 13.7.2, 15.3.5, 11.9, 11.9.2, 8.6.1: a setter and an update borrow their receiver exclusively, so its slots are equal to the call's: the relation stands between the receiver's own Origins, a `var`'s regions or fixed
    // ones. An accessor that a Constraint's Contract requires keeps that Contract's Type: the argument's conformance is asked at its own Origins. All are guards but `implementation`.
    [Theory]
    [InlineData("setter-v", "(p: ref{origin s}/i32, q: ref{origin u}/i32) -> i32\n    s outlives u\n    var t = Two.init(p, q)\n    t.level = 2\n    return 1\n", "")]
    [InlineData("setter-i", "(t: uniq/Two{a: origin s, b: origin u}) -> i32\n    t.level = 2\n    return 1\n", "UnprovenOriginRelation_Kd: t.level = 2")]
    [InlineData("update-v", "(p: ref/i32, q: ref/i32) -> i32\n    var t = Two.init(p, q)\n    t.level += 1\n    return t.level\n", "")]
    [InlineData("update-i", "(t: uniq/Two{a: origin s, b: origin u}) -> i32\n    t.level += 1\n    return 1\n", "UnprovenOriginRelation_Kd: t.level += 1")]
    [InlineData("implementation-v", Local + "let r = t.seen\n    return 1\n", "")]
    [InlineData("required-v", "(p: ref/i32, q: ref/i32) -> i32\n    p outlives q\n    let t = Two.init(p, q)\n    return look(t@ref)\n", "")]
    [InlineData("required-i", Local + "return look(t@ref)\n", "UnprovenOriginRelation_Kd: return look(t@ref)")]
    public void AnExclusiveOrRequiredAccessorKeepsItsReceiversOrigins(string form, string body, string records)
    {
        var program = "contract Shown\n    associate Seen\n    property seen: Self.Seen has get\nstruct Two {origin a, origin b}\n    Self is Shown\n    associate Shown.Seen is Option<ref{b}/ref{a}/i32>\n" + Pair[(Pair.IndexOf('\n') + 1)..] +
            "    public computed seen: Option<ref{b}/ref{a}/i32>\n        get() => .None\n    public computed level: i32\n        get()\n            a outlives b\n            return 1\n        set(value: i32)\n            a outlives b\n            ()\n" +
            "func look<T>(t: ref/T) -> i32\n    T is Shown\n    let r = t.seen\n    return 1\nfunc f" + body + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 14.6.2, 13.3.4 (the owner's O-1201), 15.6.4 step 1, 10.8, 8.6.1: a loop's entry and an operator are calls of a requirement on a value, so its conformance's condition bounds slots of the call. The same value as a Type argument keeps its Origins (AGenericFunctionAsksAConformanceAtTheOriginsOfItsArgument).
    [Theory]
    [InlineData("by value", "IntoIterable", "IteratorType", "intoIterator(self: Self)", "t@move")]
    [InlineData("by borrow", "Iterable", "IteratorType{_}", "iterate(self: ref/Self)", "t")]
    public void ALoopOpensItsSubjectAsItsEntrysCallDoes(string form, string contract, string associated, string member, string subject)
    {
        foreach (var stated in new[] { " => It.init(self.x, self.y)\n", "\n        a outlives b\n        return It.init(self.x, self.y)\n" })
        {
            var types = $"{Related}struct Two {{origin a, origin b}}\n    Self is {contract}\n    associate {contract}.{associated} is It{{a: a, b: b}}\n{Pair[(Pair.IndexOf('\n') + 1)..]}    public func {member} -> It{{a: a, b: b}}{stated}";
            var entry = $"{subject}.{member[..member.IndexOf('(')]}()";
            CompilationTestHelper.AssertRecordsAtLines(form, $"{types}func f{Local}var n = 0\n    for e in {subject}\n        n += e@follow\n    return n\n{Main}", string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{form}, kept", $"{types}func f{Kept}var r = q\n    for e in {subject}\n        r = e\n    return r\n{Main}", "UnprovenOriginRelation_Kd: return r");
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {entry}", $"{types}func f{Local}let i = {entry}\n    return i.y@follow\n{Main}", string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {entry}, kept", $"{types}func f{Kept}let i = {entry}\n    return i.y\n{Main}", "UnprovenOriginRelation_Kd: return i.y");
        }
    }

    // SPEC 8.6.1, 10.8 (guards).
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd: return enter(t@move)")]
    [InlineData("    p outlives q\n", "")]
    public void AGenericFunctionAsksAConformanceAtTheOriginsOfItsArgument(string given, string records)
    {
        var program = Related + "struct Two {origin a, origin b}\n    Self is IntoIterable\n    associate IntoIterable.IteratorType is It{a: a, b: b}\n" + Pair[(Pair.IndexOf('\n') + 1)..] + "    public func intoIterator(self: Self) -> It{a: a, b: b} => It.init(self.x, self.y)\n" +
            $"func enter<T>(t: T) -> i32\n    T is IntoIterable\n    let i = t@move.intoIterator()\n    return 0\nfunc f(p: ref/i32, q: ref/i32) -> i32\n{given}    let t = Two.init(p, q)\n    return enter(t@move)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(given, program, records);
    }

    // SPEC 13.3.4 (the owner's O-1201), 15.6.1: an operator whose counterpart names no slot opens its operand where the member that its conformance names does (Binding.ConformanceMember). stated: the member writes the clause too.
    [Theory]
    [InlineData("binary", "Addable<i32>", "added(self: ref/Self, right: ref/i32)", " => It.init(self.x, self.y)\n", "t + 1|t.added(1)")]
    [InlineData("left", "LeftAddable<i32>", "addedFrom(left: ref/i32, self: ref/Self)", " => It.init(self.x, self.y)\n", "1 + t")]
    [InlineData("unary", "Negatable", "negated(self: ref/Self)", " => It.init(self.x, self.y)\n", "-t|t.negated()")]
    [InlineData("binary, stated", "Addable<i32>", "added(self: ref/Self, right: ref/i32)", "\n        a outlives b\n        return It.init(self.x, self.y)\n", "t + 1|t.added(1)")]
    [InlineData("unary, stated", "Negatable", "negated(self: ref/Self)", "\n        a outlives b\n        return It.init(self.x, self.y)\n", "-t|t.negated()")]
    public void AnOperatorOpensItsOperandAsItsMembersCallDoes(string form, string contract, string member, string implementation, string calls)
    {
        var types = $"{Related}struct Two {{origin a, origin b}}\n    Self is {contract}\n    associate Output is It{{a: a, b: b}}\n{Pair[(Pair.IndexOf('\n') + 1)..]}    public func {member} -> It{{a: a, b: b}}{implementation}";
        foreach (var call in calls.Split('|'))
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", $"{types}func f{Local}let i = {call}\n    return i.y@follow\n{Main}", string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}, kept", $"{types}func f{Kept}let i = {call}\n    return i.y\n{Main}", "UnprovenOriginRelation_Kd: return i.y");
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}, lent", $"{types}func f(p: ref/i32, q: ref/i32) -> i32\n    var n = 3\n    let t = Two.init(n@ref, q)\n    let i = {call}\n    n = 4\n    return i.y@follow\n{Main}", "ComparisonLoanConflict_Kd: n = 4");
        }
    }

    // longer: SPEC 15.3.6, only the longer end of the relation names a slot, at a contravariant position. The others are guards. wider: the member's parameter names no slot, the conformance's
    // counterpart does, and bounds it. in a function: 8.6.1, 10.8, the argument's conformance is asked at its own Origins.
    [Theory]
    [InlineData("longer", "Negatable", "Option<Need{c: c, v: v}>", "negated(self: ref/Self)", ".None", "(h: ref/Hold{c: origin p, v: origin q}) -> i32\n    let need = -h@follow\n    return 1\n", "")]
    [InlineData("wider", "Addable<(ref{v}/i32, i32)>", "i32", "added(self: ref/Self, right: ref/(ref{origin o}/i32, i32))", "self.y@follow", "(h: ref/Hold{c: origin p, v: origin q}) -> i32\n    let near = 5\n    return h@follow + (near@ref, 1)\n", "")]
    [InlineData("in a function", "Negatable", "Option<Need{c: c, v: v}>", "negated(self: ref/Self)", ".None", "(h: ref/Hold{c: origin p, v: origin q}) -> i32\n    return flip(h)\nfunc flip<T>(t: ref/T) -> i32\n    T is Negatable\n    let r = -t@follow\n    return 1\n", "UnprovenOriginRelation_Kd: return flip(h)")]
    public void AnOperatorOpensByEitherEndAndByItsCounterpart(string form, string contract, string output, string member, string value, string body, string records)
    {
        var program = $"struct Need {{origin c, origin v}}\n    c outlives v\n{Sink}struct Hold {{origin c, origin v}}\n    Self is {contract}\n    associate Output is {output}\n{Sink}    public func {member} -> {output} => {value}\nfunc f{body}{Main}";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 8.8.2, 6.5: the operand is an enum, or its conformance has a condition, which its own Type argument proves or not.
    [Theory]
    [InlineData("an enum", "enum Two {origin a, origin b}\n    Both(ref{a}/i32, ref{b}/i32)\n    Self is Negatable\n    associate Output is It{a: a, b: b}\n    public func negated(self: ref/Self) -> It{a: a, b: b}\n        match self\n            .Both(let x, let y) => return It.init(x@follow, y@follow)\n", "Two.Both(p, q)", "")]
    [InlineData("a condition", Premised, "Two.init(p, q, 7)", "")]
    [InlineData("a condition refuted", Premised, "Two.init(p, q, [1])", "ArithmeticSelection_Kd: let i = -t")]
    public void AnOperandOfAnyDeclarationOpens(string form, string types, string value, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, $"{Related}{types}func f(p: ref/i32, q: ref/i32) -> i32\n    let t = {value}\n    let i = -t\n    return i.y@follow\n{Main}", records);

    // `member`, `MEMBER Type => value`, as a getter or as a method.
    private static string ResultMember(string member, bool method)
    {
        if (method)
        {
            return member.Replace("MEMBER", "func first(self: ref/Self) ->", StringComparison.Ordinal);
        }

        var arrow = member.LastIndexOf(" => ", StringComparison.Ordinal);
        return member[..arrow].Replace("MEMBER", "computed first:", StringComparison.Ordinal) + "\n        get()" + member[arrow..];
    }
}
