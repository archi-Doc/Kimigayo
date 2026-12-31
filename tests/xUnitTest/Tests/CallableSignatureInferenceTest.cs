// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class CallableSignatureInferenceTest(ITestOutputHelper output)
{
    private const string Len = "func len(n: ref/i32) -> i32 => n@follow\n";

    private const string Pick = "func pick(n: ref/i32) -> ref/i32 => n\n";

    private const string FixedMake = "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\n";

    private const string MixedMake = "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32, ref/i32) -> T) -> i32 => 1\nfunc run()\n    let n: i32 = 6\n";

    private const string WrapDeclarations = "func identity<T>(value: T) -> T => value@move\nfunc wrap<T>(v: T) -> Option<T> => .Some(v@move)\nfunc wrap2<T>(v: (T, i32)) -> Option<T> => .None\nfunc twice(v: i64) -> i64 => v\nfunc show(value: i32) -> () => ()\nfunc show<T>(value: T) -> () => ()\nfunc k() -> i32\n";

    private const string NeverDeclarations = "func stopAt(x: i32) -> Never => $abort(\"stop\")\nfunc stopB(x: bool) -> Never => $abort(\"stop\")\nfunc h(f: (i32) -> i32) -> i32 => f(1)\nfunc cb<F>(f: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(1)\n";

    // Sources whose known result is Never, and a control, for the rows of O-1158 (A).
    private const string NeverSources = "func stop() -> Never => $abort(\"stop\")\nfunc one() -> i32 => 1\nfunc die<U>(u: U) -> Never => $abort(\"die\")\n";

    private const string NeverBoth = NeverSources + "func both<T, F, G>(a: ref/F, b: ref/G) -> i32\n    F is Callable<() -> T>\n    G is Callable<() -> T>\n    return 0\n";

    private const string NeverTuple = NeverSources + "func beside<T>(p: (Option<T>, () -> T)) -> i32 => 0\nfunc alone<T>(p: (() -> T, i32)) -> i32 => 0\n";

    private const string NeverCase = NeverSources + "enum E<T>\n    Beside(() -> T, T)\n    Alone(() -> T)\n    N\n";

    private const string NeverArgument = NeverSources + "func beside<T>(value: Option<T>, other: () -> T) -> i32 => 0\nfunc alone<T>(other: () -> T) -> i32 => 0\n";

    private const string NeverTake = NeverSources + "func take(p: i64) -> Never => stop()\n";

    private const string NeverParts = NeverTake + "func run<T>(g: (bool) -> T) -> i32 => 1\nfunc run(g: (i64) -> bool) -> i32 => 2\n";

    private const string NeverPartsAtF = NeverTake + "func run<T, F>(g: ref/F) -> i32\n    F is Callable<(bool) -> T>\n    return 1\nfunc run<F>(g: ref/F) -> i32\n    F is Callable<(i64) -> bool>\n    return 2\n";

    private const string PairBoundLate = NeverSources + "func mk<V>(v: V) -> ref{static}/V => $abort(\"n\")\nfunc run<s/T>(p: (s{static}/Option<i32>) -> i32, x: s/T) -> i32 => 1\n";

    private const string PairsExchanged = NeverSources + "func lift<W>(p: W) -> i32 => 0\nfunc swap<s/U, t/V>(m: s/U, k: t/V, g: (s/i64) -> i32) -> i32\n    s is owner or rc\n    t is owner or rc\n    U is Owned\n    V is Owned\n";

    private const string NeverLate = NeverTake + "contract Has\n    associate Item\nstruct B\n    Self is Has\n    associate Has.Item is bool\nfunc hb(p: i32) -> B => $abort(\"b\")\n";

    private const string LateByArgument = NeverLate + "func run<I, T, F, H>(g: ref/F, h: ref/H) -> i32\n    I is Has\n    F is Callable<(I.(Has).Item) -> T>\n    H is Callable<(i32) -> I>\n    return 1\nfunc run<F, H>(g: ref/F, h: ref/H) -> i32\n    F is Callable<(i64) -> bool>\n    H is Callable<(i32) -> B>\n    return 2\n";

    private const string LateByResult = NeverLate + "func run<I, T, F>(g: ref/F) -> Option<I>\n    I is Has\n    F is Callable<(I.(Has).Item) -> T>\n    return .None\nfunc run<F>(g: ref/F) -> Option<B>\n    F is Callable<(i64) -> bool>\n    return .None\n";

    private const string NeverLayer = NeverSources + "func layer<s/U, T>(m: s/U, g: s/(() -> T), x: T) -> i32\n    s is owner or ref\n    return 0\nfunc late<s/U, T>(g: s/(() -> T), x: T, m: s/U) -> i32\n    s is owner or ref\n    return 0\nfunc inner<s/U, T>(m: s/U, g: s/(() -> Option<T>), x: T) -> i32\n    s is owner or ref\n    return 0\n";

    private const string ItemDeclarations = "func twice(v: i64) -> i64 => v\nfunc g<T>(x: T) -> i32 => 0\nfunc k(c1: bool, c2: bool) -> i32\n";

    private const string ItemIdentity = "func identity<T>(value: T) -> T => value@move\n" + ItemDeclarations;

    private const string ItemCall = "func h(f: (i64) -> i64) -> i32 => 0\n" + ItemDeclarations;

    // A closure whose result borrows its hidden environment receiver (SPEC 8.10, 7.7.4).
    private const string EnvironmentClosure = "public func main() -> ()\n    let values: Array<i32> = [11, 22]\n    let c = func [values@move] () => values@ref\n";

    // Structs that keep a function, and helpers whose Callable Constraint is on the kept one's Type (SPEC 10.8); the row's main body follows.
    private const string Kept = "struct Job<F>\n    public let work: F\n    public init(work: F) => self.work = work@move\n    public func answer<T>(self: ref/Self) -> T\n        F is Callable<() -> T>\n        return self.work()\n" +
        "func run<T, F>(job: ref/Job<F>) -> T\n    F is Callable<() -> T>\n    return job.work()\nfunc runOr<T, F>(job: ref/Job<F>, other: T, ready: bool) -> T\n    F is Callable<() -> T>\n    if ready => return job.work()\n    return other@move\n" +
        "func both<T, F, G>(one: ref/Job<F>, two: ref/Job<G>) -> T\n    F is Callable<() -> T>\n    G is Callable<() -> T>\n    _ = two.work()\n    return one.work()\nfunc fire<A, R, F>(job: ref/Job<F>, event: A) -> R\n    F is Callable<(A) -> R>\n    return job.work(event@move)\n" +
        "func five() -> i32 => 5\nfunc six() -> i64 => 6\nfunc stop() -> Never => $abort(\"stop\")\nfunc half(n: i32) -> i32 => n / 2\nfunc len(t: ref/string) -> i32 => 2\nfunc same(t: ref/string) -> ref/string => t\nfunc eat(t: string) -> () => ()\npublic func main()\n";

    private const string KeptTwo = "struct Rules<F, G>\n    public let first: F\n    public let second: G\n    public init(first: F, second: G)\n        self.first = first@move\n        self.second = second@move\nfunc each<A, B, R, S, F, G>(rules: ref/Rules<F, G>, a: A, b: B) -> (R, S)\n    F is Callable<(A) -> R>\n    G is Callable<(B) -> S>\n    return (rules.first(a@move), rules.second(b@move))\n";

    private const string KeptAside = "struct Runner<T, F>\n    F is Callable<() -> T>\n    public let job: Job<F>\n    public init(job: Job<F>) => self.job = job@move\nstruct Answer<A, R, F>\n    F is Callable<(A) -> R>\n    public let job: Job<F>\n    public let value: Option<R>\n    public init(job: Job<F>, event: A)\n        self.value = .Some(job.work(event@move))\n        self.job = job@move\n" +
        "struct Outer<T, F>\n    F is Callable<() -> T>\n    public init() => ()\n    public struct Inner\n        public let job: Job<F>\n        public init(job: Job<F>) => self.job = job@move\n        public func run(self: ref/Self) -> T => self.job.work()\n";

    private const string KeptOverloads = "func pick<T, F>(p: (F, i32)) -> i32\n    F is Callable<(bool) -> T>\n    return 1\nfunc pick<F>(p: (F, i32)) -> i32\n    F is Callable<(i64) -> bool>\n    return 2\nfunc take(n: i64) -> Never => stop()\nfunc wide(n: i64) -> i64 => n\n";

    [Theory]
    [InlineData("Item", "func answer() -> i32 => 42\nlet value = consume(answer)")]
    [InlineData("Closure", "let answer = func [] () -> i32 => 42\nlet value = consume(answer)")]
    [InlineData("Common", "let answer: () -> i32 = func [] () -> i32 => 42\nlet value = consume(answer@move)")]
    public void IndependentlyTypedCallableResultsInferOuterSlots(string name, string expression)
    {
        var source = "func consume<T, F>(action: F) -> T\n    F is Callable<owner, () -> T>\n    return action@move()\n" + expression + "\nrequire value == 42 else => $abort(\"inference\")";
        ScalarEmissionTest.EmitFixture("CallableSignature" + name, source, string.Empty);
    }

    [Theory]
    [InlineData("Shared", "func invoke<T, F>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\nrequire invoke(answer) == 42 else => $abort(\"shared\")")]
    [InlineData("Exclusive", "func invoke<T, F>(f: uniq/F) -> T\n    F is Callable<uniq, () -> T>\n    return f()\nvar f = answer\nrequire invoke(f@uniq) == 42 else => $abort(\"exclusive\")")]
    [InlineData("Input", "func input<T, F>(f: ref/F) -> i32\n    F is Callable<(T) -> i32>\n    return 42\nfunc identity(value: i64) -> i32 => 42\nrequire input(identity) == 42 else => $abort(\"input\")")]
    [InlineData("Forward", "func invoke<T, F>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\nfunc forward<G>(f: ref/G) -> i32\n    G is Callable<() -> i32>\n    return invoke(f)\nrequire forward(answer) == 42 else => $abort(\"forward\")")]
    [InlineData("Tuple", "func invoke<T, F>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\nfunc pair() -> (i32, bool) => (42, true)\nlet result = invoke(pair)\nrequire result.0 == 42 and result.1 else => $abort(\"tuple\")")]
    public void SignaturesInferThroughEachReceiverAndGenericForwarding(string name, string body)
        => ScalarEmissionTest.EmitFixture("CallableSignature" + name, "func answer() -> i32 => 42\n" + body, string.Empty);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SignatureEvidencePrecedesLiteralDefaultsInEitherOrder(bool reversed)
    {
        var parameters = reversed ? "value: T, f: ref/F" : "f: ref/F, value: T";
        var invocation = reversed ? "accept(0, answer)" : "accept(answer, 0)";
        var source = "func answer() -> i64 => 42\nfunc need(value: i64) => require value == 42 else => $abort(\"type\")\nfunc accept<T, F>(" + parameters + ") -> T\n    F is Callable<() -> T>\n    return f()\nlet result = " + invocation + "\nneed(result)";
        ScalarEmissionTest.EmitFixture("CallableSignatureLiteral" + reversed, source, string.Empty);
    }

    [Fact]
    public void AnInferredNonCopyResultKeepsItsDestructionResponsibility()
    {
        const string Source = """
            struct Item
                drop => Console.writeLine("drop")
            func make() -> Item => Item.init()
            func consume<T, F>(action: F) -> T
                F is Callable<owner, () -> T>
                return action@move()
            let result = consume(make)
            Console.writeLine("alive")
            """;
        ScalarEmissionTest.EmitFixture("CallableSignatureNonCopy", Source, "alive\ndrop\n");
    }

    [Fact]
    public void ContainerArgumentsAreSubstitutedBeforeSignatureMatching()
    {
        const string Source = """
            struct Box<T>
                public func apply<R, F>(self: ref/Self, f: ref/F, value: T) -> R
                    F is Callable<(T) -> R>
                    return f(value@move)
            func widen(value: i32) -> i64 => value@i64
            func need(value: i64) => require value == 42 else => $abort("container")
            let box = Box<i32>.init()
            let result = box.apply(widen, 42)
            need(result)
            func flag(value: bool) -> i32 => if value => 7 else => 0
            let other = Box<bool>.init()
            let small = other.apply(flag, true)
            require small == 7 else => $abort("other instance")
            """;
        ScalarEmissionTest.EmitFixture("CallableSignatureContainer", Source, string.Empty);
    }

    // SPEC 10.8, 10.7: T is fixed to i32 by the receiver, so the part `(T)` of S holds no unbound slot and flag's `(bool)` is no evidence
    // there: R alone is inferred, and the Callable Constraint refutes flag at step 5 (PLAN G2824; the step-3 misfit's signatures named
    // the record before).
    [Fact]
    public void AFixedContainerInputCannotBeInferredFromTheCallable()
    {
        const string Source = """
            struct Box<T>
                public func accept<R, F>(self: ref/Self, f: ref/F)
                    F is Callable<(T) -> R>
                    return
            func flag(value: bool) -> i64 => 42
            let box = Box<i32>.init()
            box.accept(flag)
            """;
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("NoApplicableOverload_Kd", error.Code);
        Assert.Contains("accept requires F is Callable<(T) -> R>; this condition is refuted for function item flag", error.Note, StringComparison.Ordinal);
    }

    // SPEC 10.5.2, 10.8: a misfit's record says what the candidate requires of the argument; the argument's own call signature shapes no
    // part of that requirement, after the misfit or before it. A misfit at a part holding an unbound slot is the match's (T bound to i32,
    // then met by i64); one at a part holding none is no evidence, and the Callable Constraint refuting it at step 5 names the clause as
    // declared (PLAN G2824; the match's record before).
    [Theory]
    [InlineData("(p: i32) -> i32 => p", "(i64) -> T", "f requires F is Callable<(i64) -> T>; this condition is refuted")]
    [InlineData("(p: i32, q: i32) -> () => ()", "(i64, T) -> ()", "f requires F is Callable<(i64, T) -> ()>; this condition is refuted")]
    [InlineData("(p: i32, q: i32) -> () => ()", "(T, i64) -> ()", "f requires F is Callable<(T, i64) -> ()>; this condition is refuted")]
    [InlineData("(p: i32, q: i64) -> () => ()", "(T, T) -> ()", "the candidate requires (T, T) -> () from")]
    public void AMisfittingSignatureShapesNoRequirement(string argument, string required, string note)
    {
        var c = MinimalEmissionTest.Analyze($"func h{argument}\nfunc f<T, F>(g: F) -> T\n    F is Callable<{required}>\n    return $abort(\"no\")\nlet r = f(h)");
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("NoApplicableOverload_Kd", error.Code);
        Assert.Contains(note, error.Note, StringComparison.Ordinal);
    }

    // SPEC 10.8, 10.7 (O-1158 (A)): a known signature's result Never by its source and its position. Where it need only be compatible, at F
    // and `ref/F` and for an erasure at `() -> T`, it supplies no evidence: T is what the Option gives, and unbound without it. A value of a
    // common Function Type (`h`, a nested call's result) at `() -> T` is related by subtyping: T = Never, which the Option contradicts.
    [Theory]
    [InlineData("stop", "() -> T", false)]
    [InlineData("stop", "ref/F", false)]
    [InlineData("stop", "F", false)]
    [InlineData("c", "() -> T", false)]
    [InlineData("c", "ref/F", false)]
    [InlineData("c", "F", false)]
    [InlineData("h", "() -> T", true)]
    [InlineData("h", "ref/F", false)]
    [InlineData("h", "F", false)]
    [InlineData("mk()", "() -> T", true)]
    [InlineData("mk()", "ref/F", false)]
    [InlineData("mk()", "F", false)]
    public void ANeverResultIsEvidenceOnlyWhereSubtypingRelatesIt(string source, string position, bool evidence)
    {
        var (slots, body) = position == "() -> T" ? ("<T>", " => 0\n") : ("<T, F>", "\n    F is Callable<() -> T>\n    return 0\n");
        var argument = source is "c" or "h" && position != "ref/F" ? source + "@move" : source;
        var declarations = $"func stop() -> Never => $abort(\"stop\")\nfunc mk() -> (() -> Never) => stop\nfunc beside{slots}(value: Option<T>, other: {position}) -> i32{body}func alone{slots}(other: {position}) -> i32{body}" +
            "func k(x: Option<i32>, h: () -> Never) -> i32\n    let c = func () => stop()\n    return ";
        Assert.Multiple(
            () => Row($"beside(x@move, {argument})", evidence ? "NoApplicableOverload_Kd" : null),
            () => Row($"alone({argument})", evidence ? null : "UnboundTypeArgument_Kd"));

        void Row(string call, string? code)
            => CompilationTestHelper.AssertRecordsAtLines(call, declarations + call + "\n()", code is null ? string.Empty : $"{code}: return {call}");
    }

    // SPEC 10.8, 10.7 (O-1158 (A)): the same rule wherever a known signature is matched: in a Tuple literal, a Case payload and the arms of a
    // selection; two signatures at one slot in either order; a written header; a generic reference; a layer `s/(() -> T)`, matched below its
    // owner layers; a group, a constructor and S with Origins (org-*).
    // Never at a parameter of the signature or inside its result is a Type like any other, matched by identity (in-*, par). An overload that
    // only its Never result refused competes (ov-*).
    [Theory]
    [InlineData("tup-item-x", NeverTuple + "func k(x: Option<i32>) -> i32 => beside((x@move, stop))\n", "")]
    [InlineData("tup-item-a", NeverTuple + "func k() -> i32 => alone((stop, 1))\n", "UnboundTypeArgument_Kd: func k() -> i32 => alone((stop, 1))")]
    [InlineData("tup-val-x", NeverTuple + "func k(x: Option<i32>, h: () -> Never) -> i32\n    return beside((x@move, h@move))\n", "NoApplicableOverload_Kd: return beside((x@move, h@move))")]
    [InlineData("tup-val-a", NeverTuple + "func k(h: () -> Never) -> i32 => alone((h@move, 1))\n", "")]
    [InlineData("case-item-x", NeverCase + "func k(n: i32)\n    let e = E.Beside(stop, n)\n", "")]
    [InlineData("case-val-x", NeverCase + "func k(n: i32, h: () -> Never)\n    let e = E.Beside(h@move, n)\n", "TypeMismatch_Kd: let e = E.Beside(h@move, n)")]
    [InlineData("case-val-a", NeverCase + "func k(h: () -> Never)\n    let e = E.Alone(h@move)\n", "")]
    [InlineData("case-head", NeverSources + "enum E<s/T, Y>\n    s is owner or ref\n    Y is Owned\n    P(() -> s/Option<Y>, s/T, Y)\n    N\nfunc k(n: i64, y: i32)\n    let e = E.P(func () -> Never => stop(), n@move, y@move)\n", "")]
    [InlineData("join-item-x", NeverArgument + "func k(x: Option<i32>, b: bool) -> i32 => beside(x@move, if b => stop else => stop)\n", "")]
    [InlineData("join-item-a", NeverArgument + "func k(b: bool) -> i32\n    return alone(if b => stop else => stop)\n", "UnboundTypeArgument_Kd: return alone(if b => stop else => stop)")]
    [InlineData("join-val-x", NeverArgument + "func k(x: Option<i32>, b: bool, h: () -> Never, g: () -> Never) -> i32\n    return beside(x@move, if b => h@move else => g@move)\n", "NoApplicableOverload_Kd: return beside(x@move, if b => h@move else => g@move)")]
    [InlineData("join-val-a", NeverArgument + "func k(b: bool, h: () -> Never, g: () -> Never) -> i32 => alone(if b => h@move else => g@move)\n", "")]
    [InlineData("nv-both-one-v", NeverBoth + "func k() -> i32 => both(one, stop)\n", "")]
    [InlineData("nv-both-one-vs", NeverBoth + "func k() -> i32 => both(stop, one)\n", "")]
    [InlineData("nv-both-two-i", NeverBoth + "func k() -> i32 => both(stop, stop)\n", "UnboundTypeArgument_Kd: func k() -> i32 => both(stop, stop)")]
    [InlineData("head-expl", NeverArgument + "func k() -> i32 => alone<i32>(func () -> Never => stop())\n", "")]
    [InlineData("gen-fix", NeverSources + "func f(g: (i32) -> i32) -> i32 => 0\nfunc k() -> i32 => f(die)\n", "")]
    [InlineData("gen-ref", NeverSources + "func f<F>(g: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return 0\nfunc k() -> i32 => f(die)\n", "")]
    [InlineData("gen-arg", NeverSources + "func map<T>(x: i32, f: (i32) -> T, d: T) -> i32 => 0\nfunc k(d: i64) -> i32 => map(1, die, d)\n", "")]
    [InlineData("layer", NeverLayer + "func k(n: i64, x: i32) -> i32 => layer(n@move, stop, x)\n", "")]
    [InlineData("layer-s", NeverLayer + "func k(n: i64, x: i32) -> i32 => late(stop, x, n@move)\n", "")]
    [InlineData("layer-in", NeverLayer + "func k(n: i64, x: i32) -> i32 => inner(n@move, stop, x)\n", "")]
    [InlineData("layer-one", NeverLayer + "func k(n: i64, x: i32) -> i32 => layer(n@move, one, x)\n", "")]
    [InlineData("in-v", "func none() -> Option<Never> => .None\nfunc accept<T, F>(f: ref/F) -> i32\n    F is Callable<() -> Option<T>>\n    return 0\nfunc k() -> i32 => accept(none)\n", "")]
    [InlineData("in-i", "func none() -> Option<Never> => .None\nfunc beside<T, F>(value: Option<T>, f: ref/F) -> i32\n    F is Callable<() -> T>\n    return 0\nfunc k(x: Option<Option<i32>>) -> i32 => beside(x@move, none)\n", "NoApplicableOverload_Kd: func k(x: Option<Option<i32>>) -> i32 => beside(x@move, none)")]
    [InlineData("par", "func eat(n: Never) -> i32 => 0\nfunc accept<T, F>(f: ref/F) -> i32\n    F is Callable<(T) -> i32>\n    return 0\nfunc k() -> i32 => accept(eat)\n", "")]
    [InlineData("ov-int", NeverSources + "func run<T>(f: () -> T, d: T) -> i32 => 1\nfunc run(f: () -> bool, d: i32) -> i32 => 2\nfunc k(x: i32) -> i32 => run(stop, x)\n", "AmbiguousBinding_Kd: func k(x: i32) -> i32 => run(stop, x)")]
    [InlineData("ov-head", NeverSources + "func on(f: () -> i32) -> i32 => 1\nfunc on(f: () -> Never) -> i32 => 2\nfunc k() -> i32 => on(func () -> Never => stop())\n", "AmbiguousBinding_Kd: func k() -> i32 => on(func () -> Never => stop())")]
    [InlineData("group", NeverSources + "func halt(x: i32) -> Never => $abort(\"a\")\nfunc halt(x: bool) -> Never => $abort(\"b\")\nfunc m<T, F>(f: ref/F, x: T) -> i32\n    F is Callable<(i32) -> T>\n    return 0\nfunc k(x: i32) -> i32 => m(halt, x)\n", "")]
    [InlineData("init", NeverSources + "struct Lazy<T, F>\n    F is Callable<() -> T>\n    public init(f: F, seed: Option<T>) => ()\nfunc k(x: Option<i32>)\n    let z = Lazy.init(stop, x@move)\n", "")]
    [InlineData("org-item", NeverSources + "func halt(p: ref/i32) -> Never => $abort(\"r\")\nfunc r<T>(f: (ref/i32) -> ref/T, x: T) -> i32\n    T is Owned\n    return 0\nfunc k(x: i64) -> i32 => r(halt, x)\n", "")]
    [InlineData("org-ref", NeverSources + "func halt(p: ref/i32) -> Never => $abort(\"r\")\nfunc r<T, F>(f: ref/F, x: T) -> i32\n    T is Owned\n    F is Callable<(ref/i32) -> ref/T>\n    return 0\nfunc k(x: i64) -> i32 => r(halt, x)\n", "")]
    [InlineData("org-head", NeverSources + "func halt(p: ref/i32) -> Never => $abort(\"r\")\nfunc r<T>(f: (ref/i32) -> ref/T, x: T) -> i32\n    T is Owned\n    return 0\nfunc k(x: i64) -> i32 => r(func (p: ref/i32) -> Never => stop(), x)\n", "")]
    public void ANeverResultIsMatchedAsItsFitRelatesIt(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 10.8, 8.1.2: a signature is matched in the callee's own terms, its pair layers formed once: a self-call, a construction or a Case
    // that exchanges its declaration's two pairs, by a Closure (min, opt, never), a Function Item (item) and below a layer of its own (own).
    [Theory]
    [InlineData("min", PairsExchanged + "    let c = func (p: t/i64) -> i32 => 0\n    return swap(k@move, m@move, c@move)\n", "")]
    [InlineData("never", PairsExchanged + "    let c = func (p: t/i64) -> Never => stop()\n    return swap(k@move, m@move, c@move)\n", "")]
    [InlineData("item", PairsExchanged + "    return swap(k@move, m@move, lift<t/i64>)\n", "")]
    [InlineData("opt", NeverSources + "func swap<s/U, t/V, T>(m: s/U, k: t/V, g: (s/Option<i64>) -> T, x: T) -> i32\n    s is owner or rc\n    t is owner or rc\n    U is Owned\n    V is Owned\n    T is Owned\n    let c = func (p: t/Option<i64>) -> T => $abort(\"no\")\n    return swap(k@move, m@move, c@move, x@move)\n", "")]
    [InlineData("own", NeverSources + "func swap<s/U, t/V, o/W>(q: o/W, m: s/U, k: t/V, g: o/((s/i64) -> i32)) -> i32\n    s is owner or rc\n    t is owner or rc\n    o is owner or rc\n    U is Owned\n    V is Owned\n    W is Owned\n    let c = func (p: t/i64) -> i32 => 0\n    return swap(1, k@move, m@move, c@move)\n", "")]
    [InlineData("init", "struct S<s/U, t/V>\n    s is owner or rc\n    t is owner or rc\n    U is Owned\n    V is Owned\n    public init(m: s/U, k: t/V, g: (s/i64) -> i32) => ()\n    public func go(self: ref/Self, m: s/U, k: t/V)\n        let c = func (p: t/i64) -> i32 => 0\n        let z = S.init(k@move, m@move, c@move)\n", "")]
    [InlineData("case", "enum E<s/U, t/V>\n    s is owner or rc\n    t is owner or rc\n    U is Owned\n    V is Owned\n    P(s/U, t/V, (s/i64) -> i32)\n    N\n    public func go(self: ref/Self, m: s/U, k: t/V)\n        let c = func (p: t/i64) -> i32 => 0\n        let z = E.P(k@move, m@move, c@move)\n", "")]
    public void ASignatureIsMatchedInTheCalleesTermsWhereItsPairsAreExchanged(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 10.8, 10.7, 10.4 (O-1158 (A)): a result Never leaves T unbound, and what holds no unbound slot is still judged before selection: the
    // parameters of an erasure (item, clo, head, layer) and of S at `ref/F` (f-*), the arity, a Closure's receiver (in a Tuple too) and environment, and whether F is callable at all (f-value), with one
    // record where no candidate is left; an erasure at an open position is ranked as one (class: `y` decides, T = i32 by the default). An
    // application of a binder that only a waiting nested call binds is no closed part (binder, binder-never). An
    // abstract Type's premise is no known difference (8.3.2): its candidate stays beside a proven one (10.1; f-premise, f-premise-recv). A part
    // of S that a later source closes, a projection or a pair layer, is judged as one closed before, a header's in a literal and in a Case
    // too (late-*; no argument order decides). env: an environment that holds a local's borrow fails by an Origin alone, which drops no candidate (the owner's O-1242 (A)), so the
    // slot's own failure is the record.
    [Theory]
    [InlineData("item", NeverParts + "func k() -> i32 => run(take)\n", "")]
    [InlineData("clo", NeverParts + "func k() -> i32\n    let c = func (p: i64) -> Never => stop()\n    return run(c)\n", "")]
    [InlineData("head", NeverParts + "func k() -> i32 => run(func (p: i64) -> Never => stop())\n", "")]
    [InlineData("lone", NeverTake + "func run<T>(g: (bool) -> T) -> i32 => 1\nfunc k() -> i32 => run(take)\n", "NoApplicableOverload_Kd: func k() -> i32 => run(take)")]
    [InlineData("lose", NeverTake + "func run<T>(g: (bool) -> T) -> i32 => 1\nfunc run<T>(g: (string) -> T) -> i32 => 2\nfunc k() -> i32 => run(take)\n", "NoApplicableOverload_Kd: func k() -> i32 => run(take)")]
    [InlineData("layer", NeverTake + "func run<s/U, T>(m: s/U, g: s/((bool) -> T)) -> i32\n    s is owner or rc\n    U is Owned\n    return 1\nfunc run(m: i64, g: (i64) -> bool) -> i32 => 2\nfunc k(n: i64) -> i32 => run(n, take)\n", "")]
    [InlineData("binder", PairBoundLate + "func g(a: ref{static}/Option<i32>) -> i32 => 0\nfunc k() -> i32 => run(g, mk(1))\n", "")]
    [InlineData("binder-never", PairBoundLate + "func g(a: ref{static}/Option<i32>) -> Never => stop()\nfunc k() -> i32 => run(g, mk(1))\n", "")]
    [InlineData("class", NeverSources + "func run<T, U>(g: () -> T, y: U, d: T) -> i32 => 1\nfunc run(g: () -> bool, y: i32, d: i32) -> i32 => 2\nfunc k(y: ref/i32) -> i32 => run(stop, y, 1)\n", "")]
    [InlineData("env", NeverSources + "func run<T>(g: (i32) -> T) -> i32 => 1\nfunc k(y: i32) -> i32\n    let c = func [y@ref] (n: i32) -> Never => stop()\n    return run(c@move)\n", "UnboundTypeArgument_Kd: return run(c@move)")]
    [InlineData("f-item", NeverPartsAtF + "func k() -> i32 => run(take)\n", "")]
    [InlineData("f-clo", NeverPartsAtF + "func k() -> i32\n    let c = func (p: i64) -> Never => stop()\n    return run(c)\n", "")]
    [InlineData("f-head", NeverPartsAtF + "func k() -> i32 => run(func (p: i64) -> Never => stop())\n", "")]
    [InlineData("f-arity", NeverTake + "func run<T, F>(g: ref/F) -> i32\n    F is Callable<() -> T>\n    return 1\nfunc run<F>(g: ref/F) -> i32\n    F is Callable<(i64) -> bool>\n    return 2\nfunc k() -> i32 => run(take)\n", "")]
    [InlineData("f-lone", NeverTake + "func run<T, F>(g: ref/F) -> i32\n    F is Callable<(bool) -> T>\n    return 1\nfunc k() -> i32 => run(take)\n", "NoApplicableOverload_Kd: func k() -> i32 => run(take)")]
    [InlineData("f-recv", NeverSources + "func run<T, F>(g: F) -> i32\n    F is Callable<(i32) -> T>\n    return 1\nfunc run<F>(g: F) -> i32\n    F is Callable<owner, (i32) -> i32>\n    return 2\nfunc k() -> i32\n    var total = 0\n    var c = func [var total] (n: i32) -> Never\n        total = total + n\n        stop()\n    return run(c@move)\n", "")]
    [InlineData("f-recv-tuple", NeverSources + "func run<T, F>(g: (F, i32)) -> i32\n    F is Callable<(i32) -> T>\n    return 1\nfunc run<F>(g: (F, i32)) -> i32\n    F is Callable<owner, (i32) -> i32>\n    return 2\nfunc k() -> i32\n    var total = 0\n    var c = func [var total] (n: i32) -> Never\n        total = total + n\n        stop()\n    return run((c@move, 1))\n", "")]
    [InlineData("f-recv-or", NeverSources + "func run<T, F>(g: F) -> i32\n    F is Callable<(i32) -> T> or Callable<(i64) -> T>\n    return 1\nfunc k() -> i32\n    var total = 0\n    var c = func [var total] (n: i32) -> Never\n        total = total + n\n        stop()\n    return run(c@move)\n", "NoApplicableOverload_Kd: return run(c@move)")]
    [InlineData("f-value", "func run<T, F>(g: F) -> i32\n    F is Callable<(bool) -> T>\n    return 1\nfunc run<F>(g: F) -> i32\n    F is Copy\n    return 2\nfunc k(n: i32) -> i32 => run(n)\n", "")]
    [InlineData("f-value-lone", "func run<T, F>(g: F) -> i32\n    F is Callable<(bool) -> T>\n    return 1\nfunc k(n: i32) -> i32 => run(n)\n", "NoApplicableOverload_Kd: func k(n: i32) -> i32 => run(n)")]
    [InlineData("f-premise", NeverSources + "func run<T, F>(g: ref/F) -> i32\n    F is Callable<(bool) -> T>\n    return 1\nfunc run<F>(g: ref/F) -> i32\n    F is Callable<(i64) -> Never>\n    return 2\nfunc k<G>(g: ref/G) -> i32\n    G is Callable<(i64) -> Never>\n    return run(g)\n", "AmbiguousBinding_Kd: return run(g)")]
    [InlineData("f-premise-recv", NeverSources + "func run<T, F>(g: F) -> i32\n    F is Callable<(i64) -> T>\n    return 1\nfunc run<F>(g: F) -> i32\n    F is Callable<owner, (i64) -> Never>\n    return 2\nfunc k<G>(g: G) -> i32\n    G is Callable<uniq, (i64) -> Never>\n    return run(g@move)\n", "AmbiguousBinding_Kd: return run(g@move)")]
    [InlineData("late-arg", LateByArgument + "func k() -> i32 => run(take, hb)\n", "")]
    [InlineData("late-arg-first", LateByArgument + "func k() -> i32 => run(h: hb, g: take)\n", "")]
    [InlineData("late-pair", NeverSources + "func take(p: Option<i64>) -> Never => stop()\nfunc hr(p: i32) -> rc/i64 => $abort(\"r\")\nfunc run<s/U, T, F, H>(g: ref/F, h: ref/H) -> i32\n    s is owner or rc\n    U is ObjectPayload\n    F is Callable<(s/Option<i64>) -> T>\n    H is Callable<(i32) -> s/U>\n    return 1\nfunc run<F, H>(g: ref/F, h: ref/H) -> i32\n    F is Callable<(Option<i64>) -> bool>\n    H is Callable<(i32) -> rc/i64>\n    return 2\nfunc k() -> i32 => run(take, hr)\n", "")]
    [InlineData("late-result", LateByResult + "func k() -> Option<B> => run(take)\n", "")]
    [InlineData("late-result-head", LateByResult + "func k() -> Option<B> => run(func (p: i64) -> Never => stop())\n", "")]
    [InlineData("late-tuple-head", NeverLate + "func run<I, T, F>(g: (F, i32), x: I) -> i32\n    I is Has\n    F is Callable<(I.(Has).Item) -> T>\n    return 1\nfunc run<F>(g: (F, i32), x: B) -> i32\n    F is Callable<(i64) -> bool>\n    return 2\nfunc k(b: B) -> i32 => run((func (p: i64) -> Never => stop(), 1), b@move)\n", "")]
    [InlineData("late-case-head", NeverLate + "enum E<I, T, F>\n    I is Has\n    F is Callable<(I.(Has).Item) -> T>\n    P(F, I)\n    N\nfunc k(b: B)\n    let e = E.P(func (p: i64) -> Never => stop(), b@move)\n", "TypeMismatch_Kd: let e = E.P(func (p: i64) -> Never => stop(), b@move)")]
    public void ASignatureThatLeavesItsSlotUnboundIsJudgedAtItsOtherParts(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 10.5, 10.8 (DECISIONS R7-M667): a known signature is a source as an argument's Type is: it is read again once another part of it,
    // another signature or an argument fixes the binder of a layer it met, in either order.
    [Theory]
    [InlineData("sig-one-v", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc g(a: Option<i32>, b: i64) -> i32 => 0\nfunc use() -> i32 => apply(g)\n", "clean")]
    [InlineData("sig-one-vs", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/T, s/Option<X>) -> i32>\n    return 0\nfunc g(a: i64, b: Option<i32>) -> i32 => 0\nfunc use() -> i32 => apply(g)\n", "clean")]
    [InlineData("sig-one-i", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc g(a: bool, b: i64) -> i32 => 0\nfunc use() -> i32 => apply(g)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("sig-one-is", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/T, s/Option<X>) -> i32>\n    return 0\nfunc g(a: i64, b: bool) -> i32 => 0\nfunc use() -> i32 => apply(g)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("sig-res-v", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    X is Owned\n    F is Callable<(i32) -> (s/Option<X>, s/T)>\n    return 0\nfunc stop() -> Never => $abort(\"stop\")\nfunc g(a: i32) -> (Option<i32>, i64) => stop()\nfunc use() -> i32 => apply(g)\n", "clean")]
    [InlineData("sig-res-i", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    X is Owned\n    F is Callable<(i32) -> (s/Option<X>, s/T)>\n    return 0\nfunc stop() -> Never => $abort(\"stop\")\nfunc g(a: i32) -> (bool, i64) => stop()\nfunc use() -> i32 => apply(g)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("sig-two-v", "func apply<F, G, s/T, X>(f: ref/F, h: ref/G) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    G is Callable<(s/T) -> i32>\n    return 0\nfunc go(a: Option<i32>) -> i32 => 0\nfunc gk(b: i64) -> i32 => 0\nfunc use() -> i32 => apply(go, gk)\n", "clean")]
    [InlineData("sig-two-i", "func apply<F, G, s/T, X>(f: ref/F, h: ref/G) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    G is Callable<(s/T) -> i32>\n    return 0\nfunc gb(a: bool) -> i32 => 0\nfunc gk(b: i64) -> i32 => 0\nfunc use() -> i32 => apply(gb, gk)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("sig-refone-v", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc g(a: ref/Option<i32>, b: ref/i64) -> i32 => 0\nfunc use() -> i32 => apply(g)\n", "clean")]
    [InlineData("sig-refone-i", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc g(a: ref/bool, b: ref/i64) -> i32 => 0\nfunc use() -> i32 => apply(g)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("chain-sig-v", "func put<F, s/S, t/T, u/U, X>(f: ref/F, r: ref{origin a}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    u is owner or ref\n    F is Callable<(s/Option<X>, t/Option<s/S>, u/Option<t/T>, u/U) -> i32>\n    return 0\nfunc g(a0: Option<i32>, a1: Option<i64>, a2: Option<i16>, a3: i8) -> i32 => 0\nfunc use(r: ref/i32) -> i32 => put(g, r)\n", "clean")]
    [InlineData("chain-sig-vs", "func put<F, s/S, t/T, u/U, X>(f: ref/F, r: ref{origin a}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    u is owner or ref\n    F is Callable<(u/U, u/Option<t/T>, t/Option<s/S>, s/Option<X>) -> i32>\n    return 0\nfunc g(a3: i8, a2: Option<i16>, a1: Option<i64>, a0: Option<i32>) -> i32 => 0\nfunc use(r: ref/i32) -> i32 => put(g, r)\n", "clean")]
    [InlineData("chain-sig-i", "func put<F, s/S, t/T, u/U, X>(f: ref/F, r: ref{origin a}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    u is owner or ref\n    F is Callable<(s/Option<X>, t/Option<s/S>, u/Option<t/T>, u/U) -> i32>\n    return 0\nfunc g(a0: bool, a1: Option<i64>, a2: Option<i16>, a3: i8) -> i32 => 0\nfunc use(r: ref/i32) -> i32 => put(g, r)\n", "1*NoApplicableOverload_Kd")]
    public void ASignatureIsReadAgainOnceItsLayerIsFormed(string form, string source, string records)
        => Assert.Equal((form, records), (form, DiagnosticCorpus.RecordProfile(source)));

    [Fact]
    public void ANeverResultLeavesTheSlotToTheOtherArgument()
    {
        const string Source = "func stop() -> Never => $abort(\"unreachable\")\nfunc accept<T, F>(f: ref/F, value: T)\n    F is Callable<() -> T>\n    return\nfunc alone<T>(other: () -> T) => ()\nlet number: i32 = 7\nlet h: () -> Never = stop\naccept(stop, number)\nalone(h@move)\nConsole.writeLine(\"alive\")";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().ToArray();
        Assert.Same(BoundType.I32, Assert.Single(calls, x => x.CallOf()?.Target.Name == "accept").CallOf()!.TypeArguments[0]);
        Assert.Same(BoundType.Never, Assert.Single(calls, x => x.CallOf()?.Target.Name == "alone").CallOf()!.TypeArguments[0]);
        ScalarEmissionTest.EmitFixture("CallableSignatureNever", Source, "alive\n");
    }

    // SPEC 10.7: a callable of result Never called where F's signature says i32 or string: it runs by its own signature, no result is stored
    // and nothing after the call runs (SPEC 3.8). The three sources of a known signature, a result in a register and one in a result slot.
    [Theory]
    [InlineData("Item", "stop", "i32", "7")]
    [InlineData("Closure", "c", "i32", "7")]
    [InlineData("Value", "h", "i32", "7")]
    [InlineData("ItemSlot", "stop", "string", "\"seven\"")]
    [InlineData("ClosureSlot", "c", "string", "\"seven\"")]
    [InlineData("ValueSlot", "h", "string", "\"seven\"")]
    public void ANeverCallableRunsAtAnotherResult(string name, string callable, string type, string value)
    {
        const string Stop = "func stop() -> Never => ";
        var source = Stop + "$abort(\"stop\")\nfunc run<F, T>(f: ref/F, x: T) -> T\n    F is Callable<() -> T>\n    return f()\nlet c = func () => stop()\nlet h: () -> Never = stop\n" +
            $"let x: {type} = {value}\nConsole.writeLine(\"before\")\nlet r: {type} = run({callable}, x@move)\nConsole.writeLine(\"after\")";
        ScalarEmissionTest.EmitFixture("CallableSignatureNeverCall" + name, source, "before\n", 1, $"Hello.kimi:1:{Stop.Length + 1}: abort KIMI_E_ABORT: stop\n");
    }

    [Fact]
    public void ARealNeverExpressionStillSuppliesNoTypeEvidence()
    {
        const string Source = "func stop() -> Never => $abort(\"stop\")\nfunc keep<T>(first: T, second: T) -> T => first@move\nlet result = keep(7, stop())";
        var column = Source.IndexOf("$abort", StringComparison.Ordinal) + 1;
        ScalarEmissionTest.EmitFixture("CallableSignatureNeverExpression", Source, string.Empty, 1, $"Hello.kimi:1:{column}: abort KIMI_E_ABORT: stop\n");
    }

    [Fact]
    public void AnIndependentReferenceSuppliesEvidenceBeforeCommonFunctionErasure()
    {
        const string Source = "func answer() -> i64 => 42\nfunc make<T>(f: () -> T) -> T => f()\nfunc need(value: i64) => require value == 42 else => $abort(\"signature\")\nlet result = make(answer)\nneed(result)";
        ScalarEmissionTest.EmitFixture("CallableSignatureCommonReference", Source, string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConflictingOrdinaryEvidenceRejectsInEitherArgumentOrder(bool reversed)
    {
        var parameters = reversed ? "value: T, f: ref/F" : "f: ref/F, value: T";
        var invocation = reversed ? "accept(true, answer)" : "accept(answer, true)";
        var source = "func answer() -> i32 => 42\nfunc accept<T, F>(" + parameters + ")\n    F is Callable<() -> T>\n    return\n" + invocation;
        var path = Path.GetFullPath("callable-signature.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), error.Code);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(invocation, source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal("none of 1 candidates applies", error.Label);
        var fact = Assert.Single(error.Reason!);
        Assert.Equal("candidates", fact.Name);
        Assert.Equal("1", fact.Value);
        Assert.Equal("candidate", Assert.Single(error.Related!).Role);
        Assert.Contains("known call signature is () -> i32", error.Note, StringComparison.Ordinal);
        Assert.Contains("requires () -> bool", error.Note, StringComparison.Ordinal);
        Assert.Null(error.Repairs);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        Assert.Contains(invocation, console.Text, StringComparison.Ordinal);
        Assert.Contains(error.Message, console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains(error.Message, sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void AnAnonymousWaitingBodyDoesNotInferItsOuterResult()
    {
        const string Source = "func consume<T, F>(action: F) -> T\n    F is Callable<owner, () -> T>\n    return action@move()\nlet value = consume(func [] () => 42)";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("accept(missing, true)", "UnresolvedBinding_Kd")]
    [InlineData("accept(answer, true)\nlet independent: i32 = true", "NoApplicableOverload_Kd,TypeMismatch_Kd")]
    public void MissingPrerequisitesAndIndependentErrorsKeepTheirCauses(string body, string codes)
    {
        var source = "func answer() -> i32 => 42\nfunc accept<T, F>(f: ref/F, value: T)\n    F is Callable<() -> T>\n    return\n" + body;
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(codes.Split(','), TestDiagnostics.Of(c).Select(x => x.Code));
    }

    // SPEC 10.8: a known call signature over its own Origins supplies a slot's structure and Semantics. A per-call Origin never solves
    // the slot's Origin: it becomes an open region, a local region of the call that other evidence or an expected result fills (SPEC
    // 15.3.6), and the argument's per-call Origin is instantiated to it under SPEC 10.7.
    [Theory]
    [InlineData("ItemRefT", "func run<T, F>(action: ref/F) -> i32\n    F is Callable<(ref/T) -> i32>\n    return 7\nrequire run(len) == 7 else => $abort(\"item\")")]
    [InlineData("ClosureRefT", "func run<T, F>(action: ref/F) -> i32\n    F is Callable<(ref/T) -> i32>\n    return 7\nlet f = func (n: ref/i32) => n@follow\nrequire run(f@ref) == 7 else => $abort(\"closure\")")]
    [InlineData("CommonRefT", "func run<T, F>(action: ref/F) -> i32\n    F is Callable<(ref/T) -> i32>\n    return 7\nlet f: (ref/i32) -> i32 = len\nrequire run(f@ref) == 7 else => $abort(\"common\")")]
    [InlineData("OpenItem", "func run<T, F>(action: ref/F) -> i32\n    F is Callable<(T) -> i32>\n    return 7\nrequire run(len) == 7 else => $abort(\"open item\")")]
    [InlineData("OpenCommon", "func runOnly<T>(action: (T) -> i32) -> i32 => 7\nrequire runOnly(len) == 7 else => $abort(\"open common\")")]
    [InlineData("OpenClosure", "func runOnly<T>(action: (T) -> i32) -> i32 => 7\nlet f = func (n: ref/i32) => n@follow\nrequire runOnly(f) == 7 else => $abort(\"open closure\")")]
    [InlineData("OpenResult", "func runOnly<T>(action: (T) -> i32) -> Option<T> => .None\nlet r = runOnly(len)\nlet s: Option<ref/i32> = r\nmatch s\n    .Some(let v) => $abort(\"open result\")\n    .None => ()")]
    [InlineData("FixedValue", "func keep<T>(value: T, action: (T) -> i32) -> i32 => action(value@move)\nlet x: i32 = 4\nrequire keep(x@ref, len) == 4 else => $abort(\"fixed value\")")]
    [InlineData("FixedClosure", "func keep<T>(value: T, action: (T) -> i32) -> i32 => action(value@move)\nlet x: i32 = 4\nlet f = func (n: ref/i32) => n@follow\nrequire keep(x@ref, f) == 4 else => $abort(\"fixed closure\")")]
    [InlineData("FixedCallable", "func keep<T, F>(value: T, action: ref/F) -> i32\n    F is Callable<(T) -> i32>\n    return action(value@move)\nlet x: i32 = 4\nrequire keep(x@ref, len) == 4 else => $abort(\"fixed callable\")")]
    [InlineData("FixedHeader", "func run<T, F>(action: ref/F) -> i32\n    F is Callable<(T) -> ()>\n    return 7\nrequire run(func (n: ref/i32) => ()) == 7 else => $abort(\"header\")")]
    [InlineData("ExpectedResult", "func runOnly<T>(action: (T) -> i32) -> Option<T> => .None\nfunc get(x: ref/i32) -> Option<ref{x}/i32> => runOnly(len)\nlet a: i32 = 1\nmatch get(a@ref)\n    .Some(let v) => $abort(\"expected\")\n    .None => ()")]
    public void OriginBearingSignaturesInferSlots(string name, string body)
        => ScalarEmissionTest.EmitFixture("OriginSignatureEvidence" + name, Len + body, string.Empty);

    // SPEC 10.7, 15.3.6: a universal Origin of an Item that none of its inputs mentions, such as the result-only `s` of `constant() ->
    // ref{s}/i32`, is a call-time Origin that each call instantiates, so it is instantiated to the slot's open region and the
    // erasure and the Callable proof hold. `make(constant)` was accepted before the Item's Origins became open regions, and then was
    // NoApplicableOverload_Kd.
    [Theory]
    [InlineData("Erased", "func make<T>(f: () -> T) -> i32 => 7\nlet r = make(constant)")]
    [InlineData("Callable", "func make<T, F>(f: ref/F) -> i32\n    F is Callable<() -> T>\n    return 7\nlet r = make(constant)")]
    [InlineData("Input", "func make<T>(f: (ref/i32) -> T) -> i32 => 7\nlet r = make(constantOf)")]
    [InlineData("InputCallable", "func make<T, F>(f: ref/F) -> i32\n    F is Callable<(ref/i32) -> T>\n    return 7\nlet r = make(constantOf)")]
    public void AResultOnlyUniversalIsInstantiatedToTheOpenRegion(string name, string body)
        => ScalarEmissionTest.EmitFixture("OriginSignatureEvidenceResultOnly" + name, "func constant() -> ref{origin s}/i32 => $abort(\"never\")\nfunc constantOf(n: ref/i32) -> ref{origin s}/i32 => $abort(\"never\")\n" + body + "\nrequire r == 7 else => $abort(\"result only\")", string.Empty);

    // DECISIONS BU-175 (R7-C8 U-D3r): the Input row with its input nested in Tuples past 64 levels; `s` is still result-only. On
    // `2f7d4a10d^` this valid form fails by Mentions' count of 64 (NoApplicableOverload_Kd). Today it guards the form's acceptance,
    // not Mentions: with that count put back, or with Mentions answering "mentioned" at every depth, no row of this class changes,
    // since FitOrigin proves the result's relation that IsResultOnlyOrigin would decide. No invalid twin: the cut only answered
    // "mentioned", which an input naming the universal already is.
    [Theory]
    [InlineData(65)]
    [InlineData(130)]
    public void AResultOnlyUniversalBesideADeepInputIsInstantiatedToTheOpenRegion(int depth)
    {
        // A nested borrow names its Origin (SPEC 15.4.2): `t` in the Item, `static` in the expected signature.
        string Nest(string terminal) => new string('(', depth) + terminal + string.Concat(Enumerable.Repeat(", i32)", depth));
        var source = $"func constantOf(n: {Nest("ref{origin t}/i32")}) -> ref{{origin s}}/i32 => $abort(\"never\")\n" +
            $"func make<T>(f: ({Nest("ref{static}/i32")}) -> T) -> i32 => 7\n" +
            "let r = make(constantOf)\nrequire r == 7 else => $abort(\"result only\")\n";
        CompilationTestHelper.AssertBindingRecordsAtLines($"result-only-{depth}", source, string.Empty); // Binding's records; see AReferenceBindsASlotOfAnyHeight.
    }

    // A universal bounded by an input is not result-only: this separate signature inference boundary remains located.
    [Theory]
    [InlineData("    let r = makeOf(bounded)\n    Console.writeLine(\"\\(r@follow)\")\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd), "bounded")]
    public void AResultOnlyInstantiationKeepsItsLimits(string body, string code, string text)
    {
        var source = "func constant() -> ref{origin s}/i32 => $abort(\"never\")\nfunc bounded(n: ref/i32) -> ref{origin s}/i32\n    n outlives s\n    return n\n" +
            "func make<T>(f: () -> T) -> T => f()\nfunc makeOf<T>(f: (ref/i32) -> T) -> T => $abort(\"never\")\npublic func main() -> ()\n" + body;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, text), (error.Code, Text(source, error.Span)));
    }

    // SPEC 10.8: no argument fixes a slot first by traversal order; the value's Origin fills the open region in either order, so the
    // result keeps the Loan of x and a later write is a Loan conflict.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FixedEvidenceWinsInEitherOrder(bool reversed)
    {
        var parameters = reversed ? "value: T, action: (T) -> i32" : "action: (T) -> i32, value: T";
        var arguments = reversed ? "x@ref, len" : "len, x@ref";
        var body = $"func keep<T>({parameters}) -> T => value@move\nvar x: i32 = 4\nlet r = keep({arguments})\n";
        var c = MinimalEmissionTest.Analyze(Len + body + "require r@follow == 4 else => $abort(\"order\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), static x => x.CallOf()?.Target.Name == "keep");
        var slot = call.CallOf()!.TypeArguments[0]!;
        var borrow = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>(), static x => x.ToString() == "x@ref");
        Assert.Same(borrow.TypeOf()!.Origin, slot.Origin);
        ScalarEmissionTest.EmitFixture("OriginSignatureEvidenceOrder" + reversed, Len + body + "require r@follow == 4 else => $abort(\"order\")", string.Empty);

        var source = "func len(n: ref/i32) -> i32 => n@follow\n" + body.Replace("var x", "    var x", StringComparison.Ordinal).Replace("let r", "    let r", StringComparison.Ordinal);
        source = source.Replace($"func keep<T>({parameters}) -> T => value@move\n", $"func keep<T>({parameters}) -> T => value@move\npublic func main() -> ()\n", StringComparison.Ordinal) + "    x = 5\n    Console.writeLine(\"\\(r@follow)\")\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "x = 5"), (error.Code, Text(source, error.Span)));
    }

    // SPEC 10.8: the per-call Origins of a known call signature are no evidence for the callee's own Origins either, so `x` is solved
    // from the borrow in either argument order; `len` first gave NoApplicableOverload_Kd.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKnownSignatureIsNoEvidenceForTheCalleesOrigins(bool reversed)
    {
        var declaration = reversed ? "func apply(f: (ref{x}/i32) -> i32, x: ref/i32) -> i32 => f(x)\n" : "func apply(x: ref/i32, f: (ref{x}/i32) -> i32) -> i32 => f(x)\n";
        var call = reversed ? "apply(len, n@ref)" : "apply(n@ref, len)";
        ScalarEmissionTest.EmitFixture("OriginSignatureEvidenceCallee" + reversed, Len + declaration + "let n: i32 = 2\nrequire " + call + " == 2 else => $abort(\"callee\")", string.Empty);
    }

    // SPEC 10.8, 15.3.6: with no other evidence, the slot keeps an open region that no Loan supports and that is never displayed.
    [Fact]
    public void APerCallOriginLeavesTheSlotOriginOpen()
    {
        var c = MinimalEmissionTest.Analyze(Len + "func runOnly<T>(action: (T) -> i32) -> Option<T> => .None\nlet r = runOnly(len)\nlet again = runOnly(len)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Where(static x => x.CallOf()?.Target.Name == "runOnly").ToArray();
        Assert.Equal(2, calls.Length);
        var first = calls[0].CallOf()!.TypeArguments[0]!;
        var second = calls[1].CallOf()!.TypeArguments[0]!;
        Assert.Equal((BoundTypeKind.Semantics, SemanticsKind.Ref), (first.Kind, first.Semantics));
        Assert.Equal((OriginKind.Inference, true), (first.Origin!.Kind, first.Origin.Open));
        Assert.NotSame(first.Origin, second.Origin); // Each call site has its own local region.
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));

        // SPEC 15.3.7, IMPL 21.3: Origin differences alone never duplicate generated code: both calls call the one instance.
        var startup = GeneratedIr.Parse(CompilationTestHelper.WriteIr(c)).Startup;
        var entries = startup.Instructions.Where(static x => x.Callee?.Signature == "internal void (ptr, ptr)").ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Same(entries[0].Callee, entries[1].Callee);
    }

    // Local-region inference keeps the actual Loan inserted after a result-only call or at a generic argument.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOpenRegionRetainsLaterBorrows(bool argument)
    {
        const string Declarations = "func runOnly<T>(action: (T) -> i32) -> Option<T> => .None\nfunc keepSome<T>(action: (T) -> i32, value: Option<T>) -> Option<T> => value@move\nfunc len(n: ref/i32) -> i32 => n@follow\n";
        var body = argument ? "    let z = keepSome(len, .Some(y@ref))\n" : "    var z = runOnly(len)\n    z = .Some(y@ref)\n";
        var prefix = Declarations + "public func main() -> ()\n    var y: i32 = 3\n" + body;
        const string Use = "    match z\n        .Some(let v) => require v@follow == 3 else => $abort(\"value\")\n        .None => $abort(\"none\")\n";
        var source = prefix + "    y = 4\n" + Use;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "y = 4"), (error.Code, Text(source, error.Span)));
        ScalarEmissionTest.EmitFixture("OriginSignatureEvidenceLaterBorrow" + argument, prefix + Use + "    y = 4\n", string.Empty);
    }

    [Fact]
    public void AResultOnlyInstantiationAllowsLocalReassignment()
    {
        const string Source = "func constant() -> ref{origin s}/i32 => $abort(\"never\")\nfunc make<T>(f: () -> T) -> T => f()\npublic func main()\n    var r = make(constant)\n    let local: i32 = 3\n    r = local@ref\n    require r@follow == 3 else => $abort(\"value\")\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.6, 10.8: when only the argument's own per-call Origin would satisfy the slot (the Function value or Callable proof holds
    // once that Origin stands in for the slot's open region, and fails otherwise), the candidate stays applicable and the selected call
    // is MissingOriginBinding_Kd at the call, whose Reason names the argument and the slot, with the argument related. It was
    // NoApplicableOverload_Kd. A Function Item value and a concrete Closure value give the same record.
    [Theory]
    [InlineData("func make<T>(action: (ref/i32) -> T) -> i32 => 7\n", "make(pick)", "pick")]
    [InlineData("func make<T, F>(action: ref/F) -> i32\n    F is Callable<(ref/i32) -> T>\n    return 7\n", "make(pick)", "pick")]
    [InlineData("func make<T>(action: (ref/i32) -> T) -> i32 => 7\n", "make(f)", "f")]
    [InlineData("func make<T>(action: (ref/i32) -> T) -> i32 => 7\n", "make(g)", "g")]
    public void OnlyAPerCallOriginWouldSatisfyTheSlot(string declaration, string call, string argument)
    {
        var source = "func pick(n: ref/i32) -> ref/i32 => n\n" + declaration + "public func main() -> ()\n    let f = pick\n    let g = func (n: ref/i32) => n\n    let m = " + call + "\n    Console.writeLine(\"\\(m)\")\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.MissingOriginBinding_Kd), call, $"only a per-call Origin of {argument} would satisfy T"), (error.Code, Text(source, error.Span), error.Label));
        var related = Assert.Single(error.Related!);
        Assert.Equal(("argument", argument), (related.Role, Text(source, related.Span)));
    }

    // D-840 (R7-N5 B4): the per-call Origin fact is a fact of its pass, so a call node that an edit keeps and turns into another failure is
    // reported as a fresh compilation reports it: no per-call label and no related argument. The table had no reset, so the edited
    // compilation's Check read the earlier pass's fact. The kept node is a stored Property's initializer, where the per-call failure
    // `G.A(G.pick)` becomes `E.A($abort("x"))`, a misfit to the Property's Type. An AST edit keeps the call's source span, so the row
    // compares the code, the label and the related roles, not the text.
    [Fact]
    public void AnEditedCallKeepsNoPerCallOriginOfAnEarlierPass()
    {
        const string Declarations = "group G\n    public func pick(n: ref/i32) -> ref/i32 => n\n    public func A<T>(action: (ref/i32) -> T) -> i32 => 7\nenum E {origin a}\n    A(ref{a}/i32)\n    B\nstruct S\n    public let h: i32 = ";
        const string Edited = Declarations + "E.A($abort(\"x\"))\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Check(Declarations + "G.A(G.pick)\npublic func main() => ()\n");
        Assert.Contains("MissingOriginBinding_Kd | only a per-call Origin of G.pick would satisfy T | argument", Records(c));
        var call = Call(c.Kotonoha.RootKoto, "G.A(G.pick)");
        var donor = Call(ParseTestHelper.ParseSuccess(Edited).RootKoto, "E.A($abort(\"x\"))");
        Assert.True(KotoHelper.Replace(call, call.Method!, ParseTestHelper.Detach(donor.Method!, new CodeBlockKoto(donor.CodeContext))));
        Assert.True(KotoHelper.Replace(call, call.ArgumentNodes[0], ParseTestHelper.Detach(donor.ArgumentNodes[0], new CodeBlockKoto(donor.CodeContext))));
        c.Check();
        var fresh = Records(MinimalEmissionTest.Check(Edited));
        Assert.Equal("TypeMismatch_Kd", Assert.Single(fresh).Split(" | ")[0]);
        Assert.EndsWith(" | ", fresh[0]); // No related role: the record has no fact.
        Assert.Equal(fresh, Records(c));

        static string[] Records(Compilation compilation)
            => [.. compilation.Diagnostics.Finalize(DiagnosticPartition.Input, DiagnosticPartition.Emission).Diagnostics
                .Select(static x => $"{x.Code} | {x.Label} | {string.Join(',', x.Related?.Select(static r => r.Role) ?? [])}")];

        static InvocationKoto Call(Koto root, string text) => KotoTree.Walk(root).OfType<InvocationKoto>().Single(x => x.ToString() == text);
    }

    // SPEC 10.8, 10.6: a header that omits its result supplies no evidence for T, which only the waiting body could fix; that is the
    // inference-boundary record at the call, relating the anonymous function, not a per-call Origin.
    [Fact]
    public void AnOmittedHeaderResultLeavesTheSlotUnbound()
    {
        var c = MinimalEmissionTest.Analyze("func make<T>(action: (ref/i32) -> T) -> i32 => 7\nlet m = make(func (n: ref/i32) => n)");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal((nameof(DiagnosticCode.UnboundTypeArgument_Kd), "make(func (n: ref/i32) => n)"), (error.Code, error.Text));
    }

    // SPEC 15.3.6: other Constraints still decide applicability, so a slot that the stand-in fails another Constraint for stays
    // inapplicable; a signature whose input also holds the slot, or whose result needs no per-call Origin, satisfies it.
    [Fact]
    public void APerCallStandInDecidesNothingElse()
    {
        var source = "func pick(n: ref/i32) -> ref/i32 => n\nfunc owned<T, F>(action: ref/F) -> i32\n    F is Callable<(ref/i32) -> T>\n    T is Owned\n    return 7\npublic func main() -> ()\n    let c = owned(pick)\n";
        var owned = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        // The one candidate is unproven, never refuted by an Origin (SPEC 10.1, 15.6.1; PLAN G2242).
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "pick"), (owned.Code, Text(source, owned.Span)));
        ScalarEmissionTest.EmitFixture("OriginSignatureEvidencePerCallValid", Len + "func pick(n: ref/i32) -> ref/i32 => n\nfunc same<T>(action: (T) -> T) -> i32 => 7\nfunc make<T>(action: (ref/i32) -> T) -> i32 => 7\nrequire same(pick) + make(len) == 14 else => $abort(\"valid\")", string.Empty);
    }

    // SPEC 10.7, 10.8: a required input over a fixed Origin, such as the callee's `x` of `(ref{x}/i32) -> T`, instantiates the
    // argument's per-call input to that Origin, which then solves the slot. It is no per-call Origin, so nothing is reported, in either
    // argument order and for a Function Item, a Function Item value, a Closure value and a Callable proof alike (these were a Language
    // MissingOriginBinding_Kd claiming that only a per-call Origin of pick would satisfy T).
    [Theory]
    [InlineData("Value", "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\nlet r = make(n@ref, pick)")]
    [InlineData("Reversed", "func make<T>(action: (ref{x}/i32) -> T, v: ref{origin x}/i32) -> T => action(v)\nlet r = make(pick, n@ref)")]
    [InlineData("Item", "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\nlet f = pick\nlet r = make(n@ref, f)")]
    [InlineData("Closure", "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\nlet c = func (k: ref/i32) => k\nlet r = make(n@ref, c)")]
    [InlineData("Callable", "func make<T, U, F>(v: T, f: ref/F) -> U\n    F is Callable<(T) -> U>\n    return f(v@move)\nlet r = make(n@ref, pick)")]
    [InlineData("Returned", "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\nfunc g(p: ref/i32) -> ref{p}/i32 => make(p, pick)\nlet r = g(n@ref)")]
    public void AFixedRequiredInputInstantiatesThePerCallInput(string name, string body)
        => ScalarEmissionTest.EmitFixture("OriginSignatureEvidenceFixedInput" + name, "func pick(n: ref/i32) -> ref/i32 => n\nlet n: i32 = 6\n" + body + "\nrequire r@follow == 6 else => $abort(\"fixed input\")", string.Empty);

    // A per-call input beside the fixed one still needs a per-call Origin, and an instantiation never lets the result escape.
    [Fact]
    public void AFixedRequiredInputDecidesNothingElse()
    {
        var mixed = "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32, ref/i32) -> T) -> i32 => 1\nfunc both(a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => a\npublic func main() -> ()\n    let n: i32 = 6\n    let r = make(n@ref, both)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(mixed).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.MissingOriginBinding_Kd), "make(n@ref, both)", "only a per-call Origin of both would satisfy T"), (error.Code, Text(mixed, error.Span), error.Label));

        var escape = "func pick(n: ref/i32) -> ref/i32 => n\nfunc make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\nfunc g() -> ref{static}/i32\n    let local: i32 = 6\n    return make(local@ref, pick)\n" +
            "func h(p: ref/i32, q: ref/i32) -> ref{q}/i32 => make(p, pick)\npublic func main() -> ()\n    Console.writeLine(\"\\(g()@follow)\")\n";
        var rejected = DiagnosticCorpus.Check(escape);
        Assert.False(rejected.Accepted);
        // SPEC 10.8 sentence 2 (O-854 (I); PLAN G2342): pick's instantiation bounds T by x, so each failure is the call's relation (local@ref
        // outlives static, refuted; p outlives q, unproven), and pick's contract then fits: a record moved from the argument to the call.
        Assert.Equal(["make(local@ref, pick)", "make(p, pick)"], rejected.Diagnostics.Select(x => Text(escape, x.Span)));
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    // SPEC 10.7, 10.8, 15.6.1 (PLAN G379 (a)): the per-call stand-in decides only a function group's or a Closure or Function Item value's
    // argument whose own per-call input left an open region; a Function value and an anonymous function written in the call keep their
    // fit, so no Origin fact makes the candidate inapplicable. mixc is the instantiation's row: an instantiation that leaves the
    // argument's other per-call input open solves nothing (AFixedRequiredInputDecidesNothingElse's rule for a Closure). The fixed-input
    // forms of an anonymous function and a Function value (anonfixed, fvfixedm, fvparam, fvret) are valid and wait for the stand-in of
    // those kinds (G1037, the open issue PLAN G379 (a) opens).
    [Theory]
    [InlineData("guard", "anonfixed", "func make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\nfunc run()\n    let n: i32 = 6\n    let r = make(n@ref, func (k: ref/i32) -> ref/i32 => k)\n    require r@follow == 6 else => $abort(\"fixed input\")\n", "")]
    [InlineData("guard", "anonmake", "func make<T>(action: (ref/i32) -> T) -> i32 => 7\nfunc run()\n    let m = make(func (k: ref/i32) -> ref/i32 => k)\n", "UnprovenOriginContract_Kd: let m = make(func (k: ref/i32) -> ref/i32 => k)")]
    [InlineData("G1037", "fvfixedm", Pick + FixedMake + "func run()\n    let n: i32 = 6\n    let fv: (ref/i32) -> ref/i32 = pick\n    let r = make(n@ref, fv@move)\n    require r@follow == 6 else => $abort(\"fixed input\")\n", "", Explicit = true)]
    [InlineData("G1037", "fvparam", FixedMake + "func use(fv: (ref/i32) -> ref/i32) -> i32\n    let n: i32 = 6\n    let r = make(n@ref, fv@move)\n    return r@follow\n", "", Explicit = true)]
    [InlineData("G1037", "fvret", Pick + "func get() -> (ref/i32) -> ref/i32 => pick\n" + FixedMake + "func run()\n    let n: i32 = 6\n    let r = make(n@ref, get())\n    require r@follow == 6 else => $abort(\"fixed input\")\n", "", Explicit = true)]
    [InlineData("guard", "fvmakem", Pick + "func make<T>(action: (ref/i32) -> T) -> i32 => 7\nfunc run()\n    let fv: (ref/i32) -> ref/i32 = pick\n    let m = make(fv@move)\n", "Unsupported_Kd: let m = make(fv@move)")]
    [InlineData("guard", "fvsamem", Pick + "func same<T>(action: (T) -> T) -> i32 => 7\nfunc run()\n    let fv: (ref/i32) -> ref/i32 = pick\n    let m = same(fv@move)\n", "")]
    [InlineData("guard", "mixc", MixedMake + "    let c = func (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => a\n    let r = make(n@ref, c)\n", "MissingOriginBinding_Kd: let r = make(n@ref, c)")]
    [InlineData("guard", "mixcv", MixedMake + "    let c = func (a: ref/i32, b: ref/i32) -> ref{a}/i32 => a\n    let r = make(n@ref, c)\n", "")]
    public void APerCallStandInDecidesOnlyItsOwnArguments(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 23.1: the record and its related argument reach the CLI, the language server and JSON.
    [Fact]
    public void EveryOutputCarriesThePerCallOriginRecord()
    {
        var source = "func pick(n: ref/i32) -> ref/i32 => n\nfunc make<T>(action: (ref/i32) -> T) -> i32 => 7\npublic func main() -> ()\n    let m = make(pick)\n    Console.writeLine(\"\\(m)\")\n";
        var check = DiagnosticCorpus.Check(source);
        var record = Assert.Single(check.Diagnostics);
        var result = new DiagnosticResult(check.Diagnostics, check.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        Assert.Contains("MissingOriginBinding_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains("only a per-call Origin of pick would satisfy T", console.Text, StringComparison.Ordinal);
        Assert.Contains(" = argument: ", console.Text, StringComparison.Ordinal);

        var identity = SourceIdentity.FromPath(check.Sources[record.Source].Path);
        var plain = Assert.Single(DiagnosticPlacement.Place(check, [identity], identity, false)[identity]);
        Assert.Equal((record.Code, record.Display!.Range), (plain.Code, plain.Range));
        var withRelated = Assert.Single(DiagnosticPlacement.Place(check, [identity], identity, true)[identity]);
        Assert.Equal(record.Related![0].Range, Assert.Single(withRelated.RelatedInformation!).Location.Range);

        var json = System.Text.Json.JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("only a per-call Origin of pick would satisfy T", json, StringComparison.Ordinal);
        Assert.Equal(result, System.Text.Json.JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.DiagnosticResult));
    }

    // SPEC 8.10, 7.7.4: a closure result over its hidden environment receiver satisfies no Callable signature and no erasure, so it
    // never solves a slot; otherwise `s` would outlive the environment that `c@move` destroys. A captured shared reference keeps its
    // external Origin, so it is evidence, and the result keeps the Loan of x.
    [Theory]
    [InlineData("func make<T, F>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\n", "    let s = make(c@ref)\n    let d = c@move\n")]
    [InlineData("func make<T, F>(f: F) -> T\n    F is Callable<() -> T>\n    return f()\n", "    let s = make(c@move)\n")]
    public void AnEnvironmentResultIsNoSlotEvidence(string declaration, string body)
    {
        var source = declaration + EnvironmentClosure + body + "    Console.writeLine(\"\\(s[0])\")\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        var call = body.Trim().Split('\n')[0][8..];
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), call), (error.Code, Text(source, error.Span)));

        // DECISIONS BU-86 (amended by R7-E3 E3b-2): the record relates the judgment that left the candidate pending, the argument and the
        // slot's Type parameter; it has no Note.
        Assert.Null(error.Note);
        Assert.Collection(
            error.Related!,
            argument => Assert.Equal(("argument", call[5..^1]), (argument.Role, Text(source, argument.Span))),
            slot => Assert.Equal(("declaration", "T"), (slot.Role, Text(source, slot.Span))));

        var valid = "func make<T, F>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\npublic func main() -> ()\n    var x: i32 = 5\n    let r = x@ref\n    let c = func [r] () => r\n    let s = make(c@ref)\n    x = 6\n    Console.writeLine(\"\\(s@follow)\")\n";
        var conflict = Assert.Single(DiagnosticCorpus.Check(valid).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "x = 6"), (conflict.Code, Text(valid, conflict.Span)));
        ScalarEmissionTest.EmitFixture("OriginSignatureEvidenceCapturedReference", "func make<T, F>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\nlet x: i32 = 5\nlet r = x@ref\nlet c = func [r] () => r\nlet s = make(c@ref)\nrequire s@follow == 5 else => $abort(\"captured\")", string.Empty);
    }

    // SPEC 7.7.4, 10.1, 23.1.1: the same result at an erased parameter depends on the hidden receiver, whatever its Origins are, so the erasure does not apply.
    [Fact]
    public void AnEnvironmentResultLeavesNoErasure()
    {
        var source = "func make<T>(f: () -> T) -> T => f()\n" + EnvironmentClosure + "    let s = make(c@move)\n    Console.writeLine(\"\\(s[0])\")\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.NoApplicableOverload_Kd), "make(c@move)"), (error.Code, Text(source, error.Span)));
    }

    // DECISIONS BU-86: a result whose callee Origin no argument substitutes (`.None` is no evidence for s) no longer leaves the candidate
    // Pending: s is a call region (SPEC 15.6.4 step 1; DECISIONS BU-104's twelfth-amendment paragraph), so the record is the Callable
    // Constraint's own, with the call's Note and the Constraint and the called declaration related (R7-E2 E2-5b, M4: a location the record
    // names is shown), and still carries no environment judgment. T is unbound, but the clause keeps its subject (SPEC 10.8), which the Note names.
    [Fact]
    public void AnUnsubstitutedResultOriginCarriesNoEnvironmentJudgment()
    {
        var source = "func make<T, F>(f: ref/F, o: Option<ref{origin s}/i32>) -> Option<ref{s}/i32>\n    F is Callable<() -> T>\n    return o@move\npublic func main() -> ()\n    let values: Array<i32> = [11, 22]\n    let c = func [values@move] () => values@ref\n    let r = make(c@ref, .None)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(
            (nameof(DiagnosticCode.UnprovenConstraint_Kd), "make(c@ref, .None)", "Call make requires F is Callable<() -> T>; this condition cannot be proven for closure () -> ref/Array<i32>"),
            (error.Code, Text(source, error.Span), error.Note));
        Assert.Equal(["constraint", "declaration"], error.Related!.Select(static x => x.Role));
        Assert.Equal(("F is Callable<() -> T>", "make"), (Text(source, error.Related![0].Span), error.Related![1].Label));
    }

    // DECISIONS BU-86 (2026-11-03): the environment judgment decides only for a slot that no evidence binds (SPEC 10.8). Once another
    // argument (`n: i32`) or the expected result binds T, the closure's result part is matched by no inference; the Callable Constraint
    // at F judges it and refutes it (SPEC 8.10), so the candidate is inapplicable whatever position stays open (U's Literal).
    [Theory]
    [InlineData("func make<T, U, F>(f: ref/F, t: T, u: U) -> T\n    F is Callable<() -> T>\n    return t@move\n", "    let n: i32 = 1\n    let r = make(c@ref, n, 2)\n")]
    [InlineData("func make<T, U, F>(f: ref/F, u: U) -> T\n    F is Callable<() -> T>\n    return $abort(\"x\")\n", "    let r: i32 = make(c@ref, 2)\n")]
    public void AnEnvironmentResultDecidesOnlyAnUnsolvedSlot(string declaration, string body)
    {
        var source = declaration + EnvironmentClosure + body;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        var call = body[(body.LastIndexOf("= ", StringComparison.Ordinal) + 2)..^1];
        Assert.Equal(
            (nameof(DiagnosticCode.NoApplicableOverload_Kd), call, "make requires F is Callable<() -> T>; this condition is refuted for closure () -> ref/Array<i32>"),
            (error.Code, Text(source, error.Span), error.Note));
    }

    // SPEC 10.8, 8.10: with T bound by a reference to another place, the Callable proof decides; only its Origin part is Unknown, so the
    // record is that proof's own, at the argument.
    [Fact]
    public void ABoundSlotsReferenceIsJudgedByTheCallableProof()
    {
        var source = "func make<T, U, F>(f: ref/F, t: T, u: U) -> T\n    F is Callable<() -> T>\n    return t@move\n" + EnvironmentClosure +
            "    let w: Array<i32> = [1]\n    let n = w@ref\n    let r = make(c@ref, n, 2)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "c@ref"), (error.Code, Text(source, error.Span)));
        Assert.StartsWith("F is Callable<() -> T> is not proven", error.Note, StringComparison.Ordinal);
    }

    // SPEC 10.8, 10.1 steps 4-5: when another argument or the expected result binds T, the environment result is no evidence and the
    // candidate is judged by its proof: refuted (SPEC 8.10), so the overload applies (rows 1-2), or proven for a closure whose result is
    // not over its environment (row 3).
    [Theory]
    [InlineData("func make<T, U, F>(f: ref/F, t: T, u: U) -> i32\n    F is Callable<() -> T>\n    return 1\nfunc make<F>(f: ref/F, t: i32, u: i64) -> i32\n    return 2\n" + EnvironmentClosure, "    let n: i32 = 1\n    let r = make(c@ref, n, 2)\n")]
    [InlineData("func make<T, U, F>(f: ref/F, u: U) -> T\n    F is Callable<() -> T>\n    return $abort(\"x\")\nfunc make<F>(f: ref/F, u: i64) -> i32\n    return 2\n" + EnvironmentClosure, "    let r: i32 = make(c@ref, 2)\n")]
    [InlineData("func make<T, U, F>(f: ref/F, t: T, u: U) -> T\n    F is Callable<() -> T>\n    return t@move\npublic func main() -> ()\n    let c = func [] () => 5\n", "    let n: i32 = 1\n    let r = make(c@ref, n, 2)\n")]
    public void ABoundEnvironmentSlotLeavesTheCandidateToItsProof(string declarations, string body)
        => Assert.Empty(DiagnosticCorpus.Check(declarations + body).Diagnostics);

    // SPEC 10.8 (traversal order never chooses a solution; DECISIONS BU-86): the environment judgment that decides is that of the first
    // unsolved slot in slot order, whatever the order of the arguments. T is bound by n, U only by e's environment result, so each order
    // twin, with or without an overload, is pending on U.
    [Theory]
    [InlineData("f: ref/F, g: ref/G", "c@ref, e@ref", false)]
    [InlineData("g: ref/G, f: ref/F", "e@ref, c@ref", false)]
    [InlineData("f: ref/F, g: ref/G", "c@ref, e@ref", true)]
    [InlineData("g: ref/G, f: ref/F", "e@ref, c@ref", true)]
    public void TheEnvironmentJudgmentIsChosenBySlotOrder(string closures, string arguments, bool overload)
    {
        var source = "func make<T, U, V, F, G>(" + closures + ", t: T, v: V) -> i32\n    F is Callable<() -> T>\n    G is Callable<() -> U>\n    return 1\n" +
            (overload ? "func make<F, G>(" + closures + ", t: i32, v: i64) -> i32\n    return 2\n" : string.Empty) + EnvironmentClosure +
            "    let w: Array<i32> = [1]\n    let e = func [w@move] () => w@ref\n    let n: i32 = 1\n    let r = make(" + arguments + ", n, 2)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "make(" + arguments + ", n, 2)"), (error.Code, Text(source, error.Span)));
        Assert.Collection(
            error.Related!,
            argument => Assert.Equal(("argument", "e@ref"), (argument.Role, Text(source, argument.Span))),
            slot => Assert.Equal(("declaration", "U"), (slot.Role, Text(source, slot.Span))));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmOriginSignatureEvidenceAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Len + "func keep<T>(value: T, action: (T) -> i32) -> i32 => action(value@move)\nfunc runOnly<T>(action: (T) -> i32) -> i32 => 7\nlet x: i32 = 4\nrequire keep(x@ref, len) == 4 and runOnly(len) == 7 else => $abort(\"warm\")");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // The fixed-input instantiation and the per-call stand-in rechecks run only when a fit or a Callable proof fails as is; a warm rebind
    // of programs that take them, including a losing overload whose Callable proof needs the stand-in, allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmFixedInputInstantiationAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("func pick(n: ref/i32) -> ref/i32 => n\nfunc make<T>(v: ref{origin x}/i32, action: (ref{x}/i32) -> T) -> T => action(v)\nfunc make2<T, U, F>(v: T, f: ref/F) -> U\n    F is Callable<(T) -> U>\n    return f(v@move)\n" +
            "func rank<F>(f: ref/F, k: i64) -> i32\n    F is Callable<(i32) -> i32>\n    return 1\nfunc rank<F>(f: ref/F, k: i32) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return 2\nlet n: i32 = 6\n" +
            "require make(n@ref, pick)@follow + make2(n@ref, pick)@follow + rank(pick, 1) == 14 else => $abort(\"warm\")");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmSignatureInferenceAndEmissionAllocateNothing()
    {
        const string Source = "func answer() -> i32 => 42\nfunc invoke<T, F>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\nrequire invoke(answer) == 42 else => $abort(\"warm\")";
        var c = MinimalEmissionTest.Analyze(Source);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // A row is (unit, form, program, records). Its verdict comes from SPEC, never from a build: records is empty for a valid program, which
    // also generates, and otherwise lists each expected Error as `Code: source line` (see CompilationTestHelper.AssertRecordsAtLines). unit
    // guard: the row runs today and must keep passing. Any other marker names the unit or PLAN row that the row came with; an Explicit row
    // is Explicit until its PLAN row closes and its unit removes the marker. `dotnet xUnitTest.dll -class <class> -explicit only` runs those.
    [Theory]
    // SPEC 10.5.3, 10.5.1, 10.8 (PLAN G152): a reference that needs S waits, and the expected result gives its position S; without S it is an error. One
    // that does not need S is independently typable (g152i).
    [InlineData("G152", "g152o", WrapDeclarations + "    let o: Option<(i64) -> i64> = wrap(identity)\n    return 0\n", "", Explicit = true)]
    [InlineData("G152", "g152ov", WrapDeclarations + "    let o: Option<(i32) -> ()> = wrap(show)\n    return 0\n", "", Explicit = true)]
    [InlineData("guard", "g152t", WrapDeclarations + "    let o: Option<(i64) -> i64> = wrap2((identity, 1))\n    return 0\n", "")]
    [InlineData("guard", "g152on", WrapDeclarations + "    let o = wrap(identity)\n    return 0\n", "*: let o = wrap(identity) | ...")]
    [InlineData("guard", "g152tn", WrapDeclarations + "    let o = wrap2((identity, 1))\n    return 0\n", "*: let o = wrap2((identity, 1)) | ...")]
    [InlineData("guard", "g152bad", WrapDeclarations + "    let o: Option<(i64) -> bool> = wrap(identity)\n    return 0\n", "*: let o: Option<(i64) -> bool> = wrap(identity) | ...")]
    [InlineData("guard", "g152i", WrapDeclarations + "    let o = wrap(twice)\n    return 0\n", "")]

    // SPEC 10.7 (PLAN G159 (3)): an implementation result R fits Q when R <: Q or R is Never, for erasure and Callable alike; it does not bridge a
    // parameter (n3b...) and a common Function Type relates only by subtyping (n3suba; SPEC 3.8's `let` form is NeverContinuationTest's).
    [InlineData("guard", "n3item", NeverDeclarations + "func k() -> i32\n    let f: (i32) -> i32 = stopAt\n    return 0\n", "")]
    [InlineData("guard", "n3arg", NeverDeclarations + "func k() -> i32\n    return h(stopAt)\n", "")]
    [InlineData("O-1158", "n3cl", NeverDeclarations + "func k() -> i32\n    let f: (i32) -> i32 = func [] (x: i32) -> Never => $abort(\"no\")\n    return 0\n", "")]
    [InlineData("O-1158", "n3cla", NeverDeclarations + "func k() -> i32\n    return h(func [] (x: i32) -> Never => $abort(\"no\"))\n", "")]
    [InlineData("guard", "n3cb", NeverDeclarations + "func k() -> i32\n    return cb(stopAt)\n", "")]
    [InlineData("guard", "n3cbv", NeverDeclarations + "func k() -> i32\n    let c = func [] (x: i32) -> Never => $abort(\"no\")\n    return cb(c)\n", "")]
    [InlineData("guard", "n3cbl", NeverDeclarations + "func k() -> i32\n    return cb(func [] (x: i32) -> Never => $abort(\"no\"))\n", "")]
    [InlineData("guard", "n3b", NeverDeclarations + "func k() -> i32\n    return h(stopB)\n", "*: return h(stopB) | ...")]
    [InlineData("guard", "n3bl", NeverDeclarations + "func k() -> i32\n    let f: (i32) -> i32 = stopB\n    return 0\n", "*: let f: (i32) -> i32 = stopB | ...")]
    [InlineData("guard", "n3bc", NeverDeclarations + "func k() -> i32\n    let f: (i32) -> i32 = func [] (x: bool) -> Never => $abort(\"no\")\n    return 0\n", "*: let f: (i32) -> i32 = func [] (x: bool) -> Never => $abort(\"no\") | ...")]
    [InlineData("guard", "n3cbb", NeverDeclarations + "func k() -> i32\n    return cb(stopB)\n", "*: return cb(stopB) | ...")]
    [InlineData("guard", "n3suba", NeverDeclarations + "func f(handler: (i32) -> Never) -> i32\n    return h(handler@move)\n", "*: return h(handler@move) | ...")]
    public void AReferencesAndANeverResultsFitFollowSignatureCompatibility(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 10.8, 10.2, 7.7.4 (PLAN G356): an explicit Type argument fixes the parameter, so an Item at it is erased, alone and through a join; its
    // result-position form it2 waits for PLAN's SPEC reading; it1 is a guard row (DECISIONS R7-M194).
    [InlineData("guard", "gt1", ItemDeclarations + "    return g<(i64) -> i64>(twice)\n", "")]
    [InlineData("guard", "gt2", ItemDeclarations + "    return g<(i64) -> i64>(if c1 => twice else => twice)\n", "")]
    [InlineData("guard", "gt3", ItemDeclarations + "    return g<(i64) -> i64>(if c1 => twice else if c2 => func [] (v: i64) -> i64 => v else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("guard", "gt4", ItemDeclarations + "    return g<(i64) -> i64>(func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("guard", "gt1n", ItemDeclarations + "    return g<(i64) -> bool>(twice)\n", "*: return g<(i64) -> bool>(twice) | ...")]
    [InlineData("guard", "gt2n", ItemDeclarations + "    return g<(i64) -> bool>(if c1 => twice else => twice)\n", "*: return g<(i64) -> bool>(if c1 => twice else => twice) | ...")]

    // SPEC 14.9.2 steps 1 and 3, 10.5.1, 7.7.4 (PLAN G356 gt3, G957; DECISIONS R7-M212): at a call argument the Target Result Type is the
    // parameter Type under each candidate, so every source of a join awaiting its call (an anonymous function, a reference that needs S, a
    // nested call or selection) is checked there and an Item is erased, at a slot an explicit Type argument fixes and at a non-generic
    // parameter alike, beside a typed local, a Closure local or in a Tuple element too. A Closure's written header that does not fit, or an
    // Item whose erasure fails, makes the call inapplicable, with no record at a fitting Closure (ih-c, ig-c, ig-i, rv-ip, r1-refi); a body
    // that does not fit fails after selection (10.5.4: rv-ib); where T is open, twice's Item Type is evidence for it (10.8: rv-open, r1-lto).
    [InlineData("guard", "gt3o", ItemDeclarations + "    return g<(i64) -> i64>(if c1 => func [] (v: i64) -> i64 => v else if c2 => twice else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("guard", "vh", ItemCall + "    return h(if c1 => twice else if c2 => func [] (v: i64) -> i64 => v else => func [] (v: i64) -> i64 => v + 1)\n", "")]
    [InlineData("guard", "vjc", "func make<T>() -> T => $abort(\"make\")\n" + ItemCall + "    return h(if c1 => twice else if c2 => make() else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("guard", "rv-nest", ItemCall + "    return h(if c1 => twice else => (if c2 => twice else => func [] (v: i64) -> i64 => v))\n", "")]
    [InlineData("guard", "rv-loc", ItemCall + "    let t = twice\n    return h(if c1 => t else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("guard", "rv-locc", "func id2<T>(v: T) -> T => v@move\n" + ItemCall + "    let t = twice\n    return h(if c1 => t else => id2(func [] (v: i64) -> i64 => v))\n", "")]
    [InlineData("guard", "r1-nsv", "func twice(v: i64) -> i64 => v\nfunc f(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool, d: bool, gv: (i64) -> i64) -> i32\n    return f(if c => (if d => func [] (v) => v else => twice) else => gv@move)\n", "")]
    [InlineData("guard", "r1-lt", "func thrice(v: i64) -> i64 => v\n" + ItemCall + "    let t = twice\n    return h(if c1 => t else => thrice)\n", "")]
    [InlineData("guard", "r1-cl", ItemCall + "    let cl = func [] (v: i64) -> i64 => v\n    return h(if c1 => cl@move else => func [] (v) => v)\n", "")]
    [InlineData("guard", "r1-tl", "func f2(x: ((i64) -> i64, i32)) -> i32 => 0\n" + ItemDeclarations + "    let t = twice\n    return f2((if c1 => t else => func [] (v) => v, 3))\n", "")]
    [InlineData("guard", "vl", ItemDeclarations + "    let f: (i64) -> i64 = if c1 => twice else if c2 => func [] (v: i64) -> i64 => v else => func [] (v: i64) -> i64 => v + 1\n    _ = f(1)\n    return 0\n", "")]
    [InlineData("guard", "vjc2", "func make<T>() -> T => $abort(\"make\")\n" + ItemCall + "    return h(if c1 => make() else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("guard", "rv-nj", "func thrice(v: i64) -> i64 => v + 1\n" + ItemCall + "    return h(if c1 => func [] (v: i64) -> i64 => v else => (if c2 => twice else => thrice))\n", "")]
    [InlineData("guard", "r1-ltn", "func thrice(v: i64) -> i64 => v\n" + ItemCall + "    return h(if c1 => twice else => thrice)\n", "")]
    [InlineData("guard", "ih-c", ItemCall + "    return h(if c1 => twice else if c2 => func [] (v: i64) -> bool => v > 0 else => func [] (v: i64) -> i64 => v)\n", "NoApplicableOverload_Kd: return h(if c1 => twice else if c2 => func [] (v: i64) -> bool => v > 0 else => func [] (v: i64) -> i64 => v)")]
    [InlineData("guard", "r1-a1", ItemCall + "    return h(if c1 => (if c2 => undefinedName else => twice) else => func [] (v) => v)\n", "UnresolvedBinding_Kd: return h(if c1 => (if c2 => undefinedName else => twice) else => func [] (v) => v)")]
    [InlineData("guard", "ig-c", ItemDeclarations + "    return g<(i64) -> i64>(if c1 => twice else if c2 => func [] (v: i64) -> bool => v > 0 else => func [] (v: i64) -> i64 => v)\n", "NoApplicableOverload_Kd: return g<(i64) -> i64>(if c1 => twice else if c2 => func [] (v: i64) -> bool => v > 0 else => func [] (v: i64) -> i64 => v)")]
    [InlineData("guard", "ig-i", "func isPos(v: i64) -> bool => v > 0\n" + ItemDeclarations + "    return g<(i64) -> i64>(if c1 => isPos else if c2 => func [] (v: i64) -> i64 => v else => func [] (v: i64) -> i64 => v)\n", "NoApplicableOverload_Kd: return g<(i64) -> i64>(if c1 => isPos else if c2 => func [] (v: i64) -> i64 => v else => func [] (v: i64) -> i64 => v)")]
    [InlineData("guard", "rv-ip", ItemDeclarations + "    return g<(i64) -> i64>(if c1 => twice else => func [] (v: i32) -> i64 => 0)\n", "NoApplicableOverload_Kd: return g<(i64) -> i64>(if c1 => twice else => func [] (v: i32) -> i64 => 0)")]
    [InlineData("guard", "rv-ib", ItemDeclarations + "    return g<(i64) -> i64>(if c1 => twice else => func [] (v) => v > 0)\n", "TypeMismatch_Kd: return g<(i64) -> i64>(if c1 => twice else => func [] (v) => v > 0)")]
    [InlineData("guard", "r1-refi", "func idb<T>(v: T) -> bool => true\n" + ItemCall + "    return h(if c1 => twice else => idb)\n", "NoApplicableOverload_Kd: return h(if c1 => twice else => idb)")]
    [InlineData("guard", "r1-lit", ItemCall + "    let t = twice\n    return h(if c1 => t else if c2 => 1 else => func [] (v) => v)\n", "NoApplicableOverload_Kd: return h(if c1 => t else if c2 => 1 else => func [] (v) => v)")]
    [InlineData("guard", "rv-open", ItemDeclarations + "    return g(if c1 => twice else => func [] (v: i64) -> i64 => v)\n", "NoApplicableOverload_Kd: return g(if c1 => twice else => func [] (v: i64) -> i64 => v)")]
    [InlineData("guard", "r1-lto", "func thrice(v: i64) -> i64 => v\n" + ItemDeclarations + "    let t = twice\n    return g(if c1 => t else => thrice)\n", "NoApplicableOverload_Kd: return g(if c1 => t else => thrice)")]
    public void AnItemIsErasedAtASlotAnExplicitTypeArgumentFixes(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.3, 10.8, 10.3, 10.2 (DECISIONS R7-M194): a lone non-generic Item needs no S, so it is independently typable and binds T
    // to its Function Item Type; the expected result fills no bound slot, and the declaration erases the Item Type (10.2's erasure row).
    // No existing row pins it1's form.
    [Theory]
    [InlineData("guard", "it1", ItemIdentity + "    let v: (i64) -> i64 = identity(twice)\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "it1i", ItemIdentity + "    let v = identity(twice)\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "it1d", ItemIdentity + "    let v: (i64) -> i64 = twice\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "it1n", ItemIdentity + "    let v: (i64) -> bool = identity(twice)\n    return 0\n", "*: let v: (i64) -> bool = identity(twice) | ...")]
    [InlineData("guard", "it1c", ItemIdentity + "    let c = func [] (x: i64) -> i64 => x\n    let v: (i64) -> i64 = identity(c@move)\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "it1j", ItemIdentity + "    let v: (i64) -> i64 = identity(if c1 => twice else => twice)\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "it1t", ItemIdentity + "    let v: ((i64) -> i64, (i64) -> i64) = identity((twice, twice))\n    return 0\n", "*: let v: ((i64) -> i64, (i64) -> i64) = identity((twice, twice)) | ...")]
    [InlineData("guard", "it1b", ItemIdentity + "    let v: (i64) -> i64 = identity(if c1 => twice else => func [] (v: i64) -> i64 => v)\n    return 0\n", "*: let v: (i64) -> i64 = identity(if c1 => twice else => func [] (v: i64) -> i64 => v) | ...")]
    [InlineData("guard", "b3r", ItemIdentity + "    let v: (i64) -> bool = identity(if c1 => twice else => func [] (v: i64) -> i64 => v)\n    return 0\n", "NoApplicableOverload_Kd: let v: (i64) -> bool = identity(if c1 => twice else => func [] (v: i64) -> i64 => v)")]
    [InlineData("guard", "it1a", "func sel<T>(value: T) -> T => value@move\nfunc sel(value: (i64) -> i64) -> (i64) -> i64 => value@move\n" + ItemIdentity + "    let v: (i64) -> i64 = sel(twice)\n    return 0\n", "AmbiguousBinding_Kd: let v: (i64) -> i64 = sel(twice)")]
    [InlineData("guard", "it1r", "func make() -> (i64) -> i64\n    return identity(twice)\n" + ItemIdentity + "    _ = make()\n    return 0\n", "")]
    [InlineData("guard", "it1s", ItemIdentity + "    let v: (i64) -> i64 = if c1 => identity(twice) else => twice\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "t1", ItemIdentity + "    let t: ((i64) -> i64, i32) = (identity(twice), 1)\n    return 0\n", "")]
    [InlineData("guard", "p1", ItemIdentity + "    let o: Option<(i64) -> i64> = .Some(identity(twice))\n    return 0\n", "")]
    [InlineData("guard", "s1", ItemIdentity + "    var v: (i64) -> i64 = twice\n    v = identity(twice)\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "n5", "func sel<T>(value: T) -> T => value@move\nfunc sel(value: (i64) -> i64) -> (i64) -> i64 => value@move\nfunc h(f: (i64) -> i64) -> i64 => f(1)\n" + ItemIdentity + "    _ = h(sel(twice))\n    return 0\n", "NoApplicableOverload_Kd: _ = h(sel(twice))")]
    [InlineData("guard", "a7", "alias One\nalias Two\ninternal group One\n    internal func sel<T>(value: T) -> T => value@move\ninternal group Two\n    internal func thrice(v: i64) -> i64 => v + 1\n    internal func sel<T>(value: T, tag: i32 = 0) -> (i64) -> i64 => thrice\nfunc ka(r: ref/i64) -> i32\n    let c = func [r] (x: i64) -> i64 => x\n    let v: (i64) -> i64 = sel(c@move)\n    _ = v(1)\n    return 0\n" + ItemIdentity + "    return 0\n", "UnprovenConstraint_Kd: let v: (i64) -> i64 = sel(c@move)")]
    [InlineData("guard", "it1u", "alias One\nalias Two\ninternal group One\n    internal func sel<T>(value: T) -> T => value@move\ninternal group Two\n    internal func thrice(v: i64) -> i64 => v + 1\n    internal unsafe func sel<T>(value: T, tag: i32 = 0) -> (i64) -> i64 => thrice\n" + ItemIdentity + "    let v: (i64) -> i64 = sel(twice)\n    _ = v(1)\n    return 0\n", "")]
    [InlineData("guard", "it1e", "alias One\nalias Two\ninternal group One\n    internal func sel<T>(value: T) -> T => value@move\ninternal group Two\n    internal func sel<T>(value: T, tag: i32 = 0) -> () -> ref/Array<i32> => $abort(\"second\")\n" + ItemIdentity + "    let values: Array<i32> = [11, 22]\n    let c = func [values@move] () => values@ref\n    let v: () -> ref/Array<i32> = sel(c@move)\n    return 0\n", "")]
    public void AnItemArgumentKeepsItsItemTypeAndTheExpectedResultErasesIt(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.1 step 6, 10.4 step 4 (DECISIONS R7-M194): the first result is admitted by its erasure, so fewer defaults select it.
    [Fact]
    public void AnErasedResultKeepsItsCandidateInTheRanking()
        => ScalarEmissionTest.EmitFixture("CallableSignatureErasedResult", "alias One\nalias Two\nfunc twice(v: i64) -> i64 => v\ninternal group One\n    internal func sel<T>(value: T) -> T => value@move\ninternal group Two\n    internal func thrice(v: i64) -> i64 => v + 1\n    internal func sel<T>(value: T, tag: i32 = 0) -> (i64) -> i64 => thrice\nlet v: (i64) -> i64 = sel(twice)\nrequire v(1) == 1 else => $abort(\"selection\")", string.Empty);

    // SPEC 10.8, 10.5.2, 8.2.3 (PLAN G1516): a self-call's known call signature binds the callee's slots from the caller's own: F' := F
    // from `ref/F` part by part, so T' := T through F's Callable Constraint (p3, V; UnboundTypeArgument_Kd before, a Q13 named class 1
    // acceptance move). p3x (I) conflicts at T' (10.8: `ref/i32` against T): NoApplicableOverload_Kd, where dev's UnboundTypeArgument_Kd
    // rested on F's unbound slot (counted by code).
    [Theory]
    [InlineData("G1516", "p3", "func f<T, F>(g: ref/F) -> i32\n    F is Callable<() -> T>\n    return f(g)\n", "")]
    [InlineData("G1516", "p3x", "func f<T, F>(g: ref/F, t: ref/T, n: ref/i32) -> i32\n    F is Callable<() -> T>\n    return f(g, n, n)\n", "NoApplicableOverload_Kd: return f(g, n, n)")]
    public void ASelfCallsKnownSignatureBindsItsSlotsFromTheCallers(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.8, 10.5.2: S is matched against the known call signature of the Type bound to F, whatever binds F: an argument at `F`, a part of
    // a larger Type that holds F, or the receiver. (form, declarations, main's body, records); the verdict comes from SPEC.
    [Theory]
    // The function kept in a local, in the argument written at the call, and in the receiver; Never gives nothing.
    [InlineData("let-v", "", "    let job = Job.init(five)\n    let n = run(job)\n    let m: i32 = n\n", "")]
    [InlineData("let-i", "", "    let job = Job.init(half)\n    let n = run(job)\n", "*: let n = run(job)")]
    [InlineData("inline-v", "", "    let n = run(Job.init(five))\n    let m: i32 = n\n", "")]
    [InlineData("type-i", "", "    let n = run(Job.init(five))\n    let m: string = n\n", "*: let m: string = n")]
    [InlineData("method-v", "", "    let job = Job.init(five)\n    let m = job.answer()\n    let n: i32 = m\n", "")]
    [InlineData("method-i", "", "    let job = Job.init(half)\n    let n = job.answer()\n", "*: let n = job.answer()")]
    [InlineData("literal-v", "", "    let n = runOr(Job.init(six), 0, false)\n    let m: i64 = n\n", "")]
    [InlineData("literal-i", "", "    let n = runOr(Job.init(six), \"x\", false)\n", "*: let n = runOr(Job.init(six), \"x\", false)")]
    [InlineData("never-v", "", "    let n = both(Job.init(five), Job.init(stop))\n", "")]
    [InlineData("never-i", "", "    let n = run(Job.init(stop))\n", "UnboundTypeArgument_Kd: let n = run(Job.init(stop))")]
    [InlineData("never-both-i", "", "    let n = both(Job.init(five), Job.init(six))\n", "*: let n = both(Job.init(five), Job.init(six))")]

    // F inside a list, a Tuple and two Types more.
    [InlineData("list-v", "func first<T, F>(jobs: ref/Array<F>) -> T\n    F is Callable<() -> T>\n    return jobs[0]()\n", "    let jobs = [five]\n    let n = first(jobs)\n", "")]
    [InlineData("list-i", "func first<T, F>(jobs: ref/Array<F>) -> T\n    F is Callable<() -> T>\n    return jobs[0]()\n", "    let jobs = [half]\n    let n = first(jobs)\n", "*: let n = first(jobs)")]
    [InlineData("tuple-v", "func apply<A, R, F>(call: ref/(F, A)) -> R\n    F is Callable<(ref/A) -> R>\n    return call.0(call.1@ref)\n", "    let call = (len, \"x\")\n    let n = apply(call)\n", "")]
    [InlineData("tuple-i", "func apply<A, R, F>(call: ref/(F, A)) -> R\n    F is Callable<(ref/A) -> R>\n    return call.0(call.1@ref)\n", "    let call = (len, 8)\n    let n = apply(call)\n", "*: let n = apply(call)")]
    [InlineData("option-v", "func runAll<T, F>(jobs: ref/Array<Option<Job<F>>>) -> i32\n    F is Callable<() -> T>\n    return 1\n", "    let jobs = [Option.Some(Job.init(five))]\n    let n = runAll(jobs)\n", "")]
    [InlineData("option-i", "func runAll<T, F>(jobs: ref/Array<Option<Job<F>>>) -> i32\n    F is Callable<() -> T>\n    return 1\n", "    let jobs = [Option.Some(Job.init(half))]\n    let n = runAll(jobs)\n", "*: let n = runAll(jobs)")]

    // A kept anonymous function gives its completed signature (10.5.1: the constructor's call is typed by itself); one that is itself the
    // argument gives none (10.5.4).
    [InlineData("closure-let-v", "", "    let start = 5\n    let job = Job.init(func [start] () => start + 1)\n    let n = run(job)\n", "")]
    [InlineData("closure-inline-v", "", "    let start = 5\n    let n = run(Job.init(func [start] () => start + 1))\n", "")]
    [InlineData("closure-i", "func call<T, F>(f: F) -> T\n    F is Callable<() -> T>\n    return f()\n", "    let n = call(func () => 5)\n", "*: let n = call(func () => 5)")]
    [InlineData("closure-type-i", "", "    let start = 5\n    let n: string = run(Job.init(func [start] () => start + 1))\n", "*: let n: string = run(Job.init(func [start] () => start + 1))")]

    // A constructor, also of a nested struct, and one whose slots are solved again (10.8.1): the borrow that the kept function lends stays.
    [InlineData("ctor-v", KeptAside, "    let r = Runner.init(Job.init(five))\n    let n: i32 = r.job.work()\n", "")]
    [InlineData("ctor-i", KeptAside, "    let r = Runner.init(Job.init(half))\n", "*: let r = Runner.init(Job.init(half))")]
    [InlineData("ctor-lend-v", KeptAside, "    let t = \"aa\"\n    let k = Answer.init(Job.init(same), t@ref)\n    match k.value\n        .Some(let s) => Console.writeLine(s)\n        .None => ()\n    eat(t@move)\n", "")]
    [InlineData("ctor-lend-i", KeptAside, "    let t = \"aa\"\n    let k = Answer.init(Job.init(same), t@ref)\n    eat(t@move)\n    match k.value\n        .Some(let s) => Console.writeLine(s)\n        .None => ()\n", "*: eat(t@move)")]
    [InlineData("ctor-nested-v", KeptAside + "func make<T, F>(job: Job<F>) -> Outer<T, F>.Inner\n    F is Callable<() -> T>\n    return Outer<T, F>.Inner.init(job@move)\n", "    let r = make(Job.init(five))\n    let n: i32 = r.run()\n", "")]
    [InlineData("ctor-nested-i", KeptAside + "func make<T, F>(job: Job<F>) -> Outer<T, F>.Inner\n    F is Callable<() -> T>\n    return Outer<T, F>.Inner.init(job@move)\n", "    let r = make(Job.init(half))\n", "*: let r = make(Job.init(half))")]

    // Origins (15.3.6): the result holds what the signature lends, no more; a slot that S's own per-call Origin alone would bind has none.
    [InlineData("lend-v", "", "    let t = \"aa\"\n    let r = fire(Job.init(same), t@ref)\n    Console.writeLine(r)\n    eat(t@move)\n", "")]
    [InlineData("lend-i", "", "    let t = \"aa\"\n    let r = fire(Job.init(same), t@ref)\n    eat(t@move)\n    Console.writeLine(r)\n", "*: eat(t@move)")]
    [InlineData("percall-v", "func ask<R, F>(job: ref/Job<F>) -> i32\n    F is Callable<(ref/string) -> R>\n    return 1\n", "    let n = ask(Job.init(len))\n", "")]
    [InlineData("percall-i", "func ask<R, F>(job: ref/Job<F>) -> i32\n    F is Callable<(ref/string) -> R>\n    return 1\n", "    let n = ask(Job.init(same))\n", "MissingOriginBinding_Kd: let n = ask(Job.init(same))")]
    [InlineData("two-v", KeptTwo, "    let t = \"aa\"\n    let u = \"bb\"\n    let r = each(Rules.init(same, len), t@ref, u@ref)\n    eat(u@move)\n    Console.writeLine(r.0)\n", "")]
    [InlineData("two-i", KeptTwo, "    let t = \"aa\"\n    let u = \"bb\"\n    let r = each(Rules.init(same, len), t@ref, u@ref)\n    eat(t@move)\n    Console.writeLine(r.0)\n", "*: eat(t@move)")]

    // S is one signature (10.5.2); its closed parts refute a candidate whose slot stays unbound; a function reference (10.5.3).
    [InlineData("one-signature-v", "func again<T, F>(job: ref/Job<F>) -> T\n    F is Callable<() -> T>\n    F is Callable<uniq, () -> T>\n    return job.work()\n", "    let n = again(Job.init(five))\n", "")]
    [InlineData("two-signatures-i", "func again<T, F>(job: ref/Job<F>) -> T\n    F is Callable<() -> T>\n    F is Callable<(i32) -> T>\n    return job.work()\n", "    let n = again(Job.init(five))\n", "*: let n = again(Job.init(five))")]
    [InlineData("closed-part-v", KeptOverloads, "    let n = pick((take, 1))\n", "")]
    [InlineData("closed-part-i", KeptOverloads, "    let n = pick((wide, 1))\n", "*: let n = pick((wide, 1))")]
    [InlineData("reference-v", "func show<T, F>(job: ref/Job<F>) -> ()\n    F is Callable<() -> T>\n    T is Utf8Format\n    Console.writeLine(\"\\(job.work())\")\n", "    let f: (ref/Job<() -> i32>) -> () = show\n", "")]
    [InlineData("reference-i", "func show<T, F>(job: ref/Job<F>) -> ()\n    F is Callable<() -> T>\n    T is Utf8Format\n    Console.writeLine(\"\\(job.work())\")\n", "    let f: (ref/Job<() -> Job<i32>>) -> () = show\n", "*: let f: (ref/Job<() -> Job<i32>>) -> () = show")]
    [InlineData("reference-direct-v", "func show<T, F>(f: F) -> ()\n    F is Callable<() -> T>\n    T is Utf8Format\n    Console.writeLine(\"\\(f())\")\n", "    let f: (() -> i32) -> () = show\n", "")]

    // 7.4.4: a signature in one candidate alone is an additional source of T, no common one.
    [InlineData("correlation-v", "func over<T, F>(job: ref/Job<F>, other: T, ready: bool) -> i32\n    F is Callable<() -> T>\n    return 1\nfunc over<T, F>(job: ref/Job<F>, other: T) -> i32\n    F is Callable<() -> T>\n    return 2\n", "    let n = over(Job.init(five), 7, true)\n", "")]
    [InlineData("correlation-i", "func again<V>(v: V) -> V => v@move\nfunc over<T, F>(job: ref/Job<F>, other: T, ready: bool) -> i32\n    F is Callable<() -> T>\n    return 1\nfunc over<T, F>(job: ref/Job<F>, other: T) -> i32 => 2\n", "    let n = over(Job.init(five), again(7), true)\n", "UnprovenAcquisitionCorrelation_Kd: let n = over(Job.init(five), again(7), true)")]
    public void AKeptFunctionBindsWhatItsConstraintSaysOfIt(string form, string declarations, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, declarations + Kept + body, records);

    // SPEC 10.8: kept functions run at the slots they bind: a value with its destruction, a closure's number, a borrow beside a number, a count,
    // an i64 that a written 0 takes, a borrow kept by a constructor, and a helper kept as a function value.
    [Fact]
    public void KeptFunctionsRunAtTheTypesTheyBind()
        => ScalarEmissionTest.EmitFixture("CallableSignatureKept", KeptTwo + KeptAside + "struct Item\n    public let n: i32\n    public init(n: i32) => self.n = n\n    drop => Console.writeLine(\"drop\")\nfunc make() -> Item => Item.init(4)\nstruct Counter<F>\n    public var work: F\n    public init(work: F) => self.work = work@move\nfunc next<T, F>(job: uniq/Counter<F>) -> T\n    F is Callable<uniq, () -> T>\n    return job.work()\nfunc show<T, F>(job: ref/Job<F>) -> ()\n    F is Callable<() -> T>\n    T is Utf8Format\n    Console.writeLine(\"\\(job.work())\")\n" + Kept + "    let start = 5\n    let made = run(Job.init(make))\n    Console.writeLine(\"\\(made.n) \\(run(Job.init(func [start] () => start + 1))) \\(Job.init(five).answer())\")\n    let t = \"text\"\n    let u = \"gone\"\n    let pair = each(Rules.init(same, len), t@ref, u@ref)\n    eat(u@move)\n    Console.writeLine(pair.0)\n    var n = 0\n    let count = func [var n] () -> i32\n        n += 1\n        return n\n    var counter = Counter.init(count@move)\n    _ = next(counter@uniq)\n    Console.writeLine(\"\\(next(counter@uniq)) \\(runOr(Job.init(six), 0, true)) \\(pair.1)\")\n    let kept = Answer.init(Job.init(same), t@ref)\n    match kept.value\n        .Some(let s) => Console.writeLine(s)\n        .None => ()\n    let f: (ref/Job<() -> i32>) -> () = show\n    let erased: () -> i32 = five\n    f(Job.init(erased@move))\n", "4 6 5\ntext\n2 6 2\ntext\n5\ndrop\n");

    // SPEC 7.7.4, 23.1: a kept closure whose result borrows its own environment gives T nothing, and the record names the argument that holds
    // the closure, never the callee's F.
    [Fact]
    public void AKeptClosuresResultIsNamedAtItsHolder()
    {
        const string Program = Kept + "    let t = \"aa\"\n    let job = Job.init(func [t@move] () => t@ref)\n    let got = run(job)\n";
        var record = Assert.Single(CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(Program)));
        Assert.Equal("UnprovenConstraint_Kd", record.Code);
        Assert.Equal(Program.LastIndexOf("job", StringComparison.Ordinal), Assert.Single(record.Related!, static x => x.Role == "argument").Span!.Value.Start);
    }

    // SPEC 10.8 ("A per-call Origin never solves an Origin inside a slot"), 7.7.1: where the callee's own signature quantifies what stands at a header's omitted
    // Origin, the header's result gives no slot that Origin, whichever argument comes first; the Origins that it writes below, and an Origin of the callee's, it gives.
    [Theory]
    [InlineData("result-i", "func first<B>(f: (ref/i32) -> B, x: ref/i32) -> B => f(x)\nfunc go(n: ref/i32)\n    let z = first(func [] (n: ref/i32) -> ref/i32 => n, n)\n", "UnprovenOriginContract_Kd: let z = first(func [] (n: ref/i32) -> ref/i32 => n, n)")]
    [InlineData("value-first-i", "func first<B>(x: ref/i32, f: (ref/i32) -> B) -> B => f(x)\nfunc go(n: ref/i32)\n    let z = first(n, func [] (n: ref/i32) -> ref/i32 => n)\n", "UnprovenOriginContract_Kd: let z = first(n, func [] (n: ref/i32) -> ref/i32 => n)")]
    [InlineData("callable-i", "func first<B, F>(f: F, x: ref/i32) -> B\n    F is Callable<ref, (ref/i32) -> B>\n    return f(x)\nfunc go(n: ref/i32)\n    let z = first(func [] (n: ref/i32) -> ref/i32 => n, n)\n", "MissingOriginBinding_Kd: let z = first(func [] (n: ref/i32) -> ref/i32 => n, n)")]
    [InlineData("inner-written-i", "func first<T, B>(f: (ref/T) -> B, x: ref/T) -> B => f(x)\nfunc go(a: ref{origin s}/i32)\n    let v = a\n    let z = first(func [] (n: ref/ref{s}/i32) -> ref/ref{s}/i32 => n, v@ref)\n", "UnprovenOriginContract_Kd: let z = first(func [] (n: ref/ref{s}/i32) -> ref/ref{s}/i32 => n, v@ref)")]
    [InlineData("inner-written-v", "func first<T, B>(f: (ref/T) -> B, x: ref/T) -> B => f(x)\nfunc go(a: ref{origin s}/i32, b: ref{s}/i32) -> ref{s}/i32\n    var v = a\n    let z = first(func [] (n: ref/ref{s}/i32) -> ref{s}/i32 => n@follow, v@ref)\n    v = b\n    return z\n", "")]
    [InlineData("two-omitted-v", "func first<T, B>(f: (ref/T) -> B, x: ref/T) -> B => f(x)\nfunc go(a: ref/i32) -> i32\n    let v = a\n    return first(func [] (n: ref/ref/i32) -> i32 => n@follow@follow, v@ref)\n", "")]
    [InlineData("kept-v", "func each<T, F>(t: ref/T, f: F)\n    F is Callable<uniq, (ref/T) -> ()>\n    var g = f@move\n    g@uniq(t)\nfunc add(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)\n    s outlives c\n    each(row[0]@ref, func [kept] (p: ref/ref{c}/string) => kept.append(p@follow))\n", "")]
    [InlineData("kept-i", "func each<T, F>(t: ref/T, f: F)\n    F is Callable<uniq, (ref/T) -> ()>\n    var g = f@move\n    g@uniq(t)\nfunc add(kept: uniq/Array<ref{origin c}/ref{origin s}/string>, row: ref{c}/Array<ref{s}/string>)\n    each(row[0]@ref, func [kept] (p: ref/ref{s}/string) => kept.append(p))\n", "UnprovenOriginRelation_Kd: each(row[0]@ref, func [kept] (p: ref/ref{s}/string) => kept.append(p))")]
    [InlineData("callee-origin-v", "func first<B>(f: (ref{origin o}/i32) -> B, x: ref{o}/i32) -> B => f(x)\nfunc go(n: ref/i32) -> ref{n}/i32 => first(func [] (n: ref/i32) -> ref/i32 => n, n)\n", "")]
    [InlineData("callee-origin-i", "func first<B>(f: (ref{origin o}/i32) -> B, x: ref{o}/i32) -> B => f(x)\nfunc go() -> i32\n    var m: Array<i32> = [7, 8]\n    let z = first(func [] (n: ref/i32) -> ref/i32 => n, m[0]@ref)\n    m = [1, 2]\n    return z@follow\n", "ComparisonLoanConflict_Kd: m = [1, 2]")]
    public void AHeaderGivesNoSlotAPerCallOrigin(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
