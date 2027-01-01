// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>What a call's contract allows (SPEC 15.6.4; PLAN G3008): a Type's positions numbered by placeholders (<see cref="TyCtxt.Numbered"/>)
/// and whether a Loan can stand at a hidden one (<c>TyCtxt.Carries</c>).</summary>
public sealed class ContractFlowTest(ITestOutputHelper output)
{
    private const string Main = "public func main() => ()\n";

    private const string Declarations =
        "struct Own<T>\n    public var p: raw/T\n    public init(p: raw/T) => unsafe => self.p = p\n" +
        "struct Cell<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" +
        "struct Pair<T, U>\n    public let first: T\n    public let second: U\n    public init(first: T, second: U)\n" +
        "        self.first = first@move\n        self.second = second@move\n" +
        "struct Meet {origin m, origin n}\n    public let r: ref{m and n}/i32\n    public init(r: ref{m and n}/i32) => self.r = r\n" +
        "contract Lens\n    associate Kept{origin w}\nstruct Handler<X>\n    public let show: (X) -> ()\n    public init(show: (X) -> ()) => self.show = show@move\n";

    private const string Instances =
        "struct Zp<T> {origin q}\n    public let r: ref{q}/T\n    public init(r: ref{q}/T) => self.r = r\ncontract Src\n    associate Item\n" +
        "struct Bag {origin w}\n    Self is Src\n    associate Item is ref{w}/i32\n    public let r: ref{w}/i32\n    public init(r: ref{w}/i32) => self.r = r\n" +
        "contract Mark<E>\nstruct Mk<Y> {origin c}\n    Self is Copy\n    Self is Mark<ref{c}/Y>\n    public init() => ()\n";

    private const string Nested =
        "func same(v: ref/i32) -> ref/i32 => v\nfunc show(v: ref/i32) => ()\nfunc held<T>(v: T) => ()\n" +
        "func made(u: ref{origin i}/i32, v: ref{origin j}/i32) -> (ref{i}/i32, ref{j}/i32) -> ref{j}/i32\n    return func (y: ref{i}/i32, w: ref{j}/i32) -> ref{j}/i32 => w\n" +
        "func tied(u: ref{origin i}/i32, v: ref{origin j}/i32) -> (ref{i}/i32, ref{j}/i32) -> ref{j}/i32\n    i outlives j\n    return func (y: ref{i}/i32, w: ref{j}/i32) -> ref{j}/i32 => y\n" +
        "struct Later {origin x, origin y, origin o}\n    y outlives x\n    let out: uniq{o}/ref{x}/i32\n    public var value: ref{y}/i32\n    public init(out: uniq{o}/ref{x}/i32, value: ref{y}/i32)\n        self.out = out@move\n        self.value = value\n    drop => self.out@follow = self.value\n";

    private const string Bases =
        "open struct Duet<T, U>\n    public let one: Own<T>\n    public let two: Own<Own<U>>\n    public init(one: Own<T>, two: Own<Own<U>>)\n        self.one = one@move\n        self.two = two@move\n" +
        "open struct Solo<X, T, U>: Duet<T, U>\n    public let own: X\n    public init(own: X, one: Own<T>, two: Own<Own<U>>): base(one@move, two@move) => self.own = own@move\n";

    private const string Duo =
        "struct Duo {origin x, origin y}\n    public var first: ref{x}/i32\n    public var second: ref{y}/i32\n    public var both: ref{x and y}/i32\n    public init(first: ref{x}/i32, second: ref{y}/i32)\n        self.first = first\n        self.second = second\n        self.both = first\n";

    private const string Marks =
        "contract Mark<E>\n    func put(self: uniq/Self, e: E) -> ()\nstruct Cell {origin c}\n    Self is Mark<ref{c}/i32>\n    public var at: ref{c}/i32\n" +
        "    public init(at: ref{c}/i32) => self.at = at\n    public func put(self: uniq/Self, e: ref{c}/i32) -> () => self.at = e\n" +
        "struct Late<V, W>\n    V is Mark<W>\n    public var v: V\n    public var w: Option<W>\n    public init(v: V, w: W)\n        self.v = v@move\n        self.w = .Some(w@move)\n";

    private const string PickBody = "x: ref{origin o}/i32, y: ref{origin m}/i32, z: ref{origin q}/i32) -> ref{q}/i32\n        m outlives q\n" +
        "        return pick(x, y)";

    private const string Gives = "Callable<ref, () -> R>\n";

    private const string Holder = "    public var f: F\n    public init(f: F, n: Option<R>) => self.f = f@move\n    public func get(self: ref/Self) -> R\n        $abort(\"x\")\n";

    private const string StoredRows =
        "contract Cells\n    associate Head\ncontract Lay\n    associate Row is Cells\n    associate Pl{origin a}\n" +
        "struct Heads<V> {origin d}\n    V is Cells\n    public let at: ref{d}/V.Head\n    public init(at: ref{d}/V.Head) => self.at = at\n" +
        "struct Deep<V> {origin d}\n    V is Cells\n    public let at: Heads<V>{d}\n    public init(at: Heads<V>{d}) => self.at = at@move\n" +
        "struct One<V> {origin d}\n    V is Lay\n    public let at: V.Pl{d}\n    public init(at: V.Pl{d}) => self.at = at@move\n" +
        "struct Lent<V, P> {origin d}\n    public let at: ref{d}/P\n    public init(at: ref{d}/P) => self.at = at\n";

    private const string Stores =
        "struct Nest {origin x, origin y}\n    public let at: Meet{m: x, n: y}\n    public init(at: Meet{m: x, n: y})\n        self.at = at@move\n" +
        "struct Deep {origin x, origin y, origin o}\n    public let at: Meet{m: x and y, n: o}\n    public init(at: Meet{m: x and y, n: o})\n        self.at = at@move\n" +
        "contract Src\n    associate Item\nstruct Zp {origin a, origin b}\n    Self is Src\n    associate Src.Item is ref{a and b}/i32\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
        "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
        "struct Box<I>\n    I is Src\n    public let item: I.Item\n    public init(item: I.Item) => self.item = item@move\n" +
        "struct Two<I, V>\n    public let item: V\n    public init(item: V) => self.item = item@move\n";

    // SPEC 15.6.4: each position has the placeholder of its place, though two places have one Origin; `static` and a hidden part stay, and an
    // Origin that is no position's (behind a raw layer, in a callable's signature) is kept.
    [Theory]
    [InlineData("v: ref{origin a}/i32", 0, "#0")]
    [InlineData("v: ref{a and b}/i32, w: ref{origin b}/i32, pa: ref{origin a}/i32", 3, "#3")]
    [InlineData("v: (ref{origin a}/i32, uniq{origin c}/Array<ref{a}/i32>)", 2, "#2 #3 #4!")]
    [InlineData("v: (ref{static}/i32, ref{origin a}/i32)", 0, "static #1")]
    [InlineData("v: (raw/ref{origin a}/i32, ref{origin b}/i32)", 0, "#0")]
    [InlineData("v: ((ref{a}/i32) -> i32, ref{origin a}/i32)", 0, "#0")]
    [InlineData("v: Own<ref{origin a}/i32>", 0, "#0!")]
    [InlineData("v: Pair<Meet, ref{origin b}/obj/Cell<ref{origin a}/i32>>", 1, "#1 #2 #3 #4!")]
    [InlineData("v: ref{origin a}/T", 0, "#0 T!")]
    [InlineData("v: Pair<T, ref{origin a}/T>", 0, "T! #1 T!")]
    [InlineData("v: s{origin a}/U", 0, "#0 U!")]
    [InlineData("v: s/U", 5, "#5 U!")]
    [InlineData("v: ref{origin a}/s/U", 0, "#0 #1 U!")]
    [InlineData("v: s{origin b}/ref{origin a}/i32", 0, "#0 #1!")]
    [InlineData("v: K.Kept{a}, w: ref{origin a}/i32", 0, "K.Kept{#1}! #1!")]
    [InlineData("v: [2 of ref{origin a}/i32]", 0, "#0")]
    [InlineData("v: (ref{origin a}/i32, ref{a}/i32, ref{origin b}/i32)", 2, "#2 #3")]
    [InlineData("v: (ref{origin a}/i32, Own<ref{a}/i32>, ref{a}/i32)", 0, "#0 #1!")]
    [InlineData("v: Slice<ref{origin a}/i32>{origin b}", 0, "#0 #1")]
    public void ATypeIsNumberedPlaceByPlace(string parameter, int first, string positions)
    {
        var (c, body) = Built(Declarations + $"func f<T, s/U, K>({parameter}) -> i32\n    s is ref or uniq\n    K is Lens\n    return 1\n");
        var type = body.Locals[1].Type!;
        var numbered = c.Types.Numbered(type, first);
        Assert.Equal(positions, Positions(c.Types, numbered));
        Assert.Equal(c.Types.Positions(type).ToArray().Select(static x => (x.Variance, x.Exclusive)), c.Types.Positions(numbered).ToArray().Select(static x => (x.Variance, x.Exclusive)));
        Assert.True(MirTypes.Agree(c.Types, type, numbered));
        Assert.Same(numbered, c.Types.Numbered(type, first));
    }

    // A Type without a position is its own numbered form, and so is one with more positions than a graph is asked over (FlowBound).
    [Theory]
    [InlineData("v: Array<i32>")]
    [InlineData("v: raw/ref{origin a}/i32")]
    [InlineData("v: (ref{a}/i32) -> i32, w: ref{origin a}/i32")]
    public void ATypeWithoutAPlaceIsItself(string parameter)
    {
        var (c, body) = Built(Declarations + $"func f({parameter}) -> i32 => 1\n");
        Assert.Same(body.Locals[1].Type, c.Types.Numbered(body.Locals[1].Type!));
    }

    [Fact]
    public void ATypePastTheBoundIsNotNumbered()
    {
        var (c, body) = Built("func f(v: ref{origin a}/i32) -> i32 => 1\n");
        var type = body.Locals[1].Type!;
        for (var count = 1; count < TyCtxt.FlowBound; count *= 2)
        {
            type = c.Types.Tuple([c.Types.Numbered(type), c.Types.Numbered(type, count)]);
        }

        Assert.Equal(TyCtxt.FlowBound, c.Types.Positions(type).Length);
        Assert.Equal($"#{TyCtxt.FlowBound - 1}", c.Types.Positions(c.Types.Numbered(type))[^1].Origin!.Name);
        Assert.Same(type, c.Types.Numbered(type, 1));
    }

    // A placeholder is no region of a body, not rigid, not at the top, and fixed in every body.
    [Fact]
    public void APlaceholderIsAFixedOriginOfNoDeclaration()
    {
        var (c, body) = Built("func f(v: ref{origin a}/i32) -> i32 => 1\n");
        var origin = c.Types.Numbered(body.Locals[1].Type!, 7).Origin!;
        Assert.Equal((OriginKind.Input, 7, false, false), (origin.Kind, origin.Slot, origin.IsRigid, origin.IsOwned));
        Assert.True(origin is { Binder: null, Declaration: null });
        Assert.False(Binding.IsLocalRegion(origin) || Binding.IsTop(origin));
        Assert.True(Binding.FixedOrigin(origin));
    }

    // A Closure's captures are numbered like what stands beside it; as its body sees them they keep the definition's Origins (ClosureEnvironment).
    [Fact]
    public void AClosuresCapturesAreNumbered()
    {
        var (c, body) = Built("func f(v: ref{origin a}/i32, w: ref{origin b}/i32) -> i32\n    let g = (func [v] () -> i32 => v@follow, w)\n    return 1\n");
        var type = body.Locals.ToArray().First(static x => x.Type is { Kind: BoundTypeKind.Tuple, Components: [{ Kind: BoundTypeKind.Closure }, ..] }).Type!;
        Assert.Equal("#0 #1", Positions(c.Types, c.Types.Numbered(type)));
        Assert.Equal("a", Positions(c.Types, c.Types.ClosureEnvironment(c.Types.Numbered(type).Components[0])!));
    }

    // The Type arguments of the instance that closed a Closure, which its captures' Types name as its body sees them (`environment`), are numbered
    // by the positions at which its captures have them, whatever is captured before, and its Origins are kept there; an argument that no capture has is
    // kept too.
    [Theory]
    [InlineData("x: T", "x@move", "#3", "#3")]
    [InlineData("x: T, y: ref/i32", "x@move, y", "#3 #4", "#3 b")]
    [InlineData("x: T, y: ref/i32", "y, x@move", "#3 #4", "b #4")]
    [InlineData("x: T, y: ref/i32", "y", "#3 #4", "b")]
    [InlineData("x: (T, T)", "x@move", "#3", "#3")]
    public void AClosuresInstanceIsNumbered(string parameters, string captures, string positions, string environment)
    {
        var (c, body) = Built("func f(v: ref{origin a}/i32, w: ref{origin b}/i32) -> i32 => make" + (parameters.Contains("(T", StringComparison.Ordinal) ? "((v, v))" : parameters.Contains('y') ? "(v, y: w)" : "(v)") +
            $"\nfunc make<T>({parameters}) -> i32\n    let g = func [{captures}] () -> i32 => 1\n    return 1\n");
        var nodes = KotoTree.Walk(c.Kotonoha.RootKoto).ToArray();
        var definition = nodes.OfType<FunctionKoto>().Single(static x => x.IsAnonymous).ClosureOf()!.EnvironmentType!;
        var call = nodes.OfType<InvocationKoto>().Single(static x => x.CallOf()?.Target.Name == "make").CallOf()!;
        var closed = c.Types.ReadableInstance(definition, c.Types.SubstOf(call)!)!;
        Assert.NotNull(closed.InstanceContext);
        var numbered = c.Types.Numbered(c.Types.Tuple([closed, body.Locals[1].Type!]), 3);
        Assert.Equal(positions, Positions(c.Types, numbered));
        Assert.Equal(environment, Positions(c.Types, c.Types.ClosureEnvironment(numbered.Components[0])!));
    }

    // SPEC 15.2.3, 8.7.2: a Loan can stand at a hidden position unless the asking definition's premises prove the part Owned.
    [Theory]
    [InlineData("func f<T>(v: T) -> i32\n    return 1\n", true)]
    [InlineData("func f<T>(v: T) -> i32\n    T is Owned\n    return 1\n", false)]
    [InlineData("func f<T>(v: T) -> i32\n    T is Copy\n    return 1\n", true)]
    [InlineData("func f<T>(v: T) -> i32\n    T is PrimitiveInteger\n    return 1\n", false)]
    public void AHiddenPlaceCarriesUnlessItIsOwned(string source, bool carries)
    {
        var (c, body) = Built(source);
        var hidden = c.Types.Positions(body.Locals[1].Type)[0].Hidden!;
        Assert.Equal(carries, c.Types.Carries(hidden, body.Key.Decl));
        Assert.True(c.Types.Carries(hidden, null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmQuestionAllocatesNothing()
    {
        var (c, body) = Built(Declarations + "func f<T>(v: Pair<ref{origin a}/T, Cell<ref{origin b}/i32>>) -> i32\n    return 1\nfunc u(v: Pair<ref{origin a}/string, Cell<ref{origin b}/i32>>) => _ = f(v@move)\n");
        var type = body.Locals[1].Type!;
        var hidden = c.Types.Positions(type)[1].Hidden!;
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(static x => x.CallOf()?.Target.Name == "f").CallOf()!;
        var (callee, subst) = (call.Target, c.Types.SubstOf(call));
        bool Ask() => ReferenceEquals(c.Types.Numbered(type, 3), type) || !c.Types.Carries(hidden, body.Key.Decl) || c.Types.Premises(callee, subst, body.Key.Decl, []).State != FlowState.Whole;
        Assert.False(Ask());
        Assert.Equal(0, AllocationMeasurement.Measure(() => Ask()));
    }

    // SPEC 15.6.4 step 3, 15.6.1: the graph of a declaration's own contract, one row for each source of a relation: the layers of an input and
    // of the result, a meet, a clause, a Type that a clause names, the premise that a part is Owned (its place outlives
    // `static`, which outlives all), a projection's Origin argument, which stays where the projection alone is Owned, and a Type that a clause names
    // in a part's place, which is the part's form. What a Field's signature alone names is a place too.
    [Theory]
    [InlineData("(v: ref{origin b}/ref{origin a}/i32)", "", "b a;  | a>b")]
    [InlineData("(v: ref{origin a}/i32, w: ref{origin b}/i32) -> ref{b}/ref{a}/i32", "", "a; b; b a | a>b")]
    [InlineData("(v: ref{origin a}/i32, w: ref{origin b}/i32) -> ref{a and b}/i32", "", "a; b; a and b | a>a and b b>a and b")]
    [InlineData("(v: ref{origin a}/i32, w: ref{origin b}/i32)", "", "a; b;  | ")]
    [InlineData("(v: ref{origin a}/i32, w: ref{origin b}/i32)", "a outlives b", "a; b;  | a>b")]
    [InlineData("<T>(m: T, v: ref{origin a}/i32, w: ref{origin b}/i32)", "T is Mark<ref{b}/ref{a}/bool>", "T; a; b;  | a>b")]
    [InlineData("<T>(v: T, w: ref{origin b}/i32)", "", "T; b;  | ")]
    [InlineData("<T>(v: ref{origin a}/T)", "", "a T;  | T>a")]
    [InlineData("<T>(v: T, w: ref{origin b}/i32)", "T is Owned", "T; b;  | T>b")]
    [InlineData("<K>(v: uniq{origin a}/K, w: ref{origin b}/i32) -> K.Kept{a}", "K is Lens\n    K.Kept{a} is Owned", "a K; b; K.Kept{a} a | K>a K.Kept{a}>a K.Kept{a}>K K.Kept{a}>b")]
    [InlineData("<T>(v: T, w: ref{origin b}/i32, x: ref{origin d}/i32)", "T is Owned\n    b outlives static", "T; b; d;  | T>b T>d b>T b>d")]
    [InlineData("<K>(v: ref{origin a}/i32) -> K.Kept{a}", "K is Lens", "a; K.Kept{a} a | ")]
    [InlineData("<T>(m: Option<T>, w: ref{origin b}/ref{origin a}/i32)", "T is ref{a}/i32", "a; b a;  | a>b")]
    [InlineData("(v: ref{static}/i32, w: ref{origin b}/ref{origin a}/i32)", "", "static; b a;  | static>b static>a a>b")]
    [InlineData("(h: Handler<ref{origin k}/i32>, v: ref{origin a}/i32, w: ref{origin b}/i32)", "a outlives k\n    k outlives b", "k; a; b;  | k>b a>k a>b")]
    public void ADeclarationsContractRelatesItsOrigins(string signature, string clause, string graph)
    {
        var (c, body) = Built($"{Declarations}contract Mark<E>\nfunc f{signature}\n{(clause.Length == 0 ? string.Empty : $"    {clause}\n")}    $abort(\"x\")\n");
        Assert.Equal(graph, Graph(c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, [])));
    }

    // The same as a call instantiates it: a node is a place of the call's Subst, so two arguments with one Origin have two, and so have two places of one argument, `(v, v)`
    // (PLAN G3471), an argument that the signature names twice has one, a projection of an argument names the argument's place, and one at `static` is `static`, whatever
    // another call of the callee has there. That a Constraint of the callee makes two places one (`K is Mark<ref{w}/T>`, whose evidence is
    // of another place) is no edge here: what the callee calls through it states it. What the conformance that proves the Constraint relates is one (8.6.1;
    // the owner's O-1214 (A)): `Mk<Y>{c}` is `Mark<ref{c}/Y>` where Y outlives c, which relates what the call asks there too, `ref{w}/T` (O-1258 (A)), and
    // `Mn`'s relates nothing. A projection that has a form names the form's place: no other Origin of its Contract reference comes there.
    [Theory]
    [InlineData("func g<T>(x: T) -> T => x@move\n", "(v: Option<Zp<ref{origin a}/i32>{origin b}>)", "g(v@move)", "#0 #1; #0 #1 | #1>#0")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref{origin a}/i32, w: ref{a}/i32)", "g(v, w)", "#0; #1;  | ")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref{static}/i32, w: ref{origin a}/i32)", "g(v, w)", "static; #1;  | static>#1")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref{origin a}/i32, w: ref{origin b}/i32)", "g((v, v), w)", "#0 #1; #2;  | ")]
    [InlineData("func g<T>(x: T, y: uniq{origin d}/Array<T>) => ()\n", "(v: ref{origin a}/i32, w: uniq/Array<ref{a}/i32>)", "g(v, w)", "#0; d #0;  | #0>d")]
    [InlineData("func g<I>(x: I) -> I.Item\n    I is Src\n    $abort(\"x\")\n", "(v: Bag{origin a})", "g(v@move)", "#0; #0 | ")]
    [InlineData("func g<T, K>(k: K, b: T, d: ref{origin w}/bool)\n    K is Mark<ref{w}/T>\n    $abort(\"x\")\n", "(k: Mk<ref{origin a}/i32>{b}, b: ref{a}/i32, d: ref{b}/bool)", "g(k, b, d)", "#1 #2; #0; w;  | #2>#1 #2>w #0>#1 #0>w")]
    [InlineData("struct Mn<Y> {origin c}\n    Self is Copy\n    Self is Mark<Y>\n    public init() => ()\nfunc g<T, K>(k: K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "(k: Mn<ref{origin a}/i32>{b}, b: ref{a}/i32)", "g(k, b)", "#1 #2; #0;  | ")]
    [InlineData("struct Q<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n    public func g(self: uniq{origin s}/Self, x: T, y: ref{origin b}/i32) => ()\n", "(q: uniq/Q<ref{origin a}/i32>, v: ref{a}/i32)", "q.g(v, v)", "s #0; #0; b;  | #0>s")]
    [InlineData("contract R\n    associate Item\n    func g(self: ref{origin s}/Self) -> ref{s}/Self.Item\n", "<I>(q: ref/I)\n    I is R", "_ = q.g()", "s I; s I.Item | I>s I.Item>s I.Item>I")]
    [InlineData("contract Tg<A, B>\n    associate E\nstruct Wd<A, B>\n    Self is Tg<A, B>\n    associate E is B\nfunc g<V, P, Q>(h: V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    V.E is Q\n    $abort(\"x\")\n", "(w: Wd<ref{origin a}/i32, ref{origin b}/i32>, o: uniq{origin c}/ref{b}/i32, x: ref{a}/i32)", "g(w@move, o@move, x)", "#0 #1; Input #3; #2;  | #1>Input #1>#3 #3>#1 #3>Input")]
    [InlineData("contract Tg<A, B>\n    associate E\nstruct Wd<A, B>\n    Self is Tg<A, B>\n    associate E is A\nfunc g<V, P, Q>(h: V, o: uniq/V.(Tg<P, Q>).E, x: P, q: Q)\n    V is Tg<P, Q>\n    V.E is P\n    $abort(\"x\")\n", "(w: Wd<ref{origin a}/i32, ref{origin b}/i32>, o: uniq{origin c}/ref{a}/i32, x: ref{a}/i32, y: ref{b}/i32)", "g(w@move, o@move, x, y)", "#0 #1; Input #0; #2; #3;  | #0>Input #0>#2 #2>#0 #2>Input")]
    public void ACallsContractRelatesItsPlaces(string callee, string signature, string call, string graph)
    {
        var (c, body) = Built($"{Declarations}{Instances}{callee}func f{signature}\n    {call}\n");
        var bound = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(static x => x.CallOf()?.Target.Name == "g").CallOf()!;
        Assert.Equal(graph, Graph(c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, [])));
    }

    // A callable value's graph: a Closure's environment and the fixed Origins of its signature are above its call receiver, input 0, as a borrow
    // over the Closure asks (SPEC 15.6.1); a Function value's nodes are its signature's.
    [Theory]
    [InlineData("(v: ref{origin a}/i32, w: ref{origin b}/i32)\n    let h = func [v] (x: ref{b}/i32, y: ref/i32) -> ref{b}/i32 => x", "Projection a; b; Input; b | a>Projection b>Projection")]
    [InlineData("(h: (ref{b}/ref{a}/i32, ref{b}/i32) -> ref{a}/i32, v: ref{origin a}/i32, w: ref{origin b}/i32)", "b a; b; a | a>b")]
    public void ACallablesContractRelatesItsOrigins(string source, string graph)
    {
        var (c, body) = Built($"func f{source}\n    $abort(\"x\")\n");
        var callee = body.Locals.ToArray().Last(static x => x.Type is { Kind: BoundTypeKind.Closure or BoundTypeKind.Function or BoundTypeKind.FunctionItem }).Type!;
        var signature = callee.Kind == BoundTypeKind.Closure ? c.Binding.ClosureSignature(callee)! : callee;
        Assert.Equal(graph, Graph(c.Types.Premises(callee, signature, body.Key.Decl, [])));
    }

    // SPEC 15.6: "A relation holds from its operation on": the edges between two exclusive places of a call last, whether or not a body could leave
    // a pointer from the one to the other (`g` that gives back n alone). An equality is a pair each way; past an outermost shared layer nothing
    // is written, so a place there is the left side alone; what is given at a covariant position is a value of its own. A position that stands at two
    // places is related with itself: what enters one of them later is at the other too. That the call itself stores nothing through a value (an
    // Array's `append`, whose value moves in) ends no relation: a later write through the Array reaches what the value leads to.
    [Theory]
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", "(v: uniq/ref{origin a}/i32, w: uniq/ref{a}/i32)", "g(v, w)", "0.1>1.1 1.1>0.1")]
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", "(v: uniq/uniq{origin b}/ref{origin a}/i32, w: uniq/uniq{b}/ref{a}/i32)", "g(v, w)", "0.1>1.1 0.2>0.1 0.2>1.1 0.2>1.2 1.1>0.1 1.2>0.1 1.2>0.2 1.2>1.1")]
    [InlineData("func g<T>(a: uniq{origin r}/T, b: uniq{r}/T) -> uniq{r}/T => $abort(\"x\")\n", "(v: uniq{origin c}/ref{origin a}/i32, w: uniq{c}/ref{a}/i32)", "_ = g(v, w)", "0.1>1.1 0.1>r.1 1.1>0.1 1.1>r.1 r.1>0.1 r.1>1.1")]
    [InlineData("struct W<T> {origin w}\n    public var t: uniq{w}/Array<T>\n    public init(t: uniq{w}/Array<T>) => self.t = t\nfunc g<T>(t: uniq{origin w}/Array<T>) -> W<T>{w} => W.init(t)\n", "(v: uniq{origin c}/Array<ref{origin a}/i32>)", "_ = g(v)", "0.1>r.1 r.1>0.1")]
    [InlineData("struct W<T> {origin w}\n    public var t: uniq{w}/Array<T>\n    public init(t: uniq{w}/Array<T>) => self.t = t\n    public func g(self: uniq/Self) -> Option<uniq{self.w}/T> => .None\n", "(v: uniq/W<ref{origin a}/i32>{origin c})", "_ = v.g()", "0.2>0.1 0.2>r.1 r.1>0.1 r.1>0.2")]
    [InlineData("struct Q<T>\n    public var item: Array<T>\n    public init() => self.item = []\n    public func g(self: uniq/Self, x: T) => ()\n", "(q: uniq/Q<uniq{origin b}/ref{origin a}/i32>, v: uniq{b}/ref{a}/i32)", "q.g(v)", "0.2>0.1 0.2>1.1 1.1>0.1 1.1>0.2")]
    [InlineData("", "(v: uniq/Array<uniq{origin b}/ref{origin a}/i32>, w: uniq{b}/ref{a}/i32)", "v.append(w@move)", "0.2>0.1 0.2>1.1 1.1>0.1 1.1>0.2")]
    [InlineData("", "(v: uniq{origin b}/Array<ref{origin a}/i32>)", "_ = v.iterateUniq()", "0.1>r.1 r.1>0.1")]
    [InlineData("func g<T>(t: (uniq{origin p}/T, uniq{origin q}/T)) => ()\n", "(v: uniq/ref{origin a}/i32, w: uniq/ref{a}/i32)", "g((v, w))", "0.1>0.1")]
    [InlineData("func g<T>(a: uniq{origin r}/T) -> (uniq{r}/T, uniq{r}/T) => $abort(\"x\")\n", "(v: uniq{origin c}/ref{origin a}/i32)", "_ = g(v)", "0.1>r.1 r.1>0.1 r.1>r.1")]
    [InlineData("func g<T>(out: uniq/Array<T>, x: T) => ()\n", "(v: uniq/Array<ref{origin a}/i32>, w: ref{a}/i32)", "g(v, w)", "")]
    [InlineData("func g<T>(a: uniq{origin r}/Array<T>, b: uniq/Array<T>, n: ref{r}/i32) -> ref{r}/i32 => n\n", "(v: uniq{origin c}/Array<ref{origin a}/i32>, w: uniq/Array<ref{a}/i32>, n: ref{c}/i32)", "_ = g(v, w, n)", "0.1>1.1 1.1>0.1")]
    [InlineData("func g<T>(a: uniq/Array<T>, b: ref/uniq{origin d}/Array<T>) => ()\n", "(v: uniq/Array<ref{origin a}/i32>, w: ref/uniq{origin c}/Array<ref{a}/i32>)", "g(v, w)", "1.2>0.1")]
    public void ARelationBetweenTwoExclusivePlacesLasts(string callee, string signature, string call, string ties)
    {
        var (c, body) = Built($"{callee}func f{signature}\n    {call}\n");
        var bound = KotoTree.Walk(body.Key.Decl!.Declaration).OfType<InvocationKoto>().Select(static x => x.CallOf()).First(static x => x is not null)!;
        var flow = c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, []);
        var found = new List<FlowTie>();
        flow.Tie(flow.Rows, found);
        Assert.Equal(ties, string.Join(" ", found.Select(static x => $"{(x.LeftInput == ContractFlow.Result ? "r" : x.LeftInput)}.{x.LeftPosition}>{(x.RightInput == ContractFlow.Result ? "r" : x.RightInput)}.{x.RightPosition}")));
    }

    // Where a call may leave a Loan: every position of the result, and of an input an exclusive one that the contract stores through (5.2's
    // Placement writes its place, never its value), below an outermost shared layer none, also where no Field shows what stands there (Bare): a shared
    // borrow that stands below an exclusive one is stored whole, with what stands past it. What a stored callable's signature names is one whatever stands above if the signature gives a value at
    // an Origin of the call, and else none past a shared layer. An abstract
    // part below a shared layer is none, also of a requirement's receiver: whatever it is, nothing is written past that layer.
    [Theory]
    [InlineData("func g<T>(to: uniq/ref{origin r}/T, from: ref{r}/T) => to@follow = from\n", "(v: uniq/ref{origin b}/ref{origin a}/i32, w: ref{b}/ref{a}/i32)", "g(v, w)", "-++; --; ")]
    [InlineData("struct Hold<X>\n    public var at: X\n    public init(at: X) => self.at = at@move\n    public func g(self: uniq/Self, v: X) => self.at = v@move\n", "(h: uniq/Hold<ref{origin b}/ref{origin a}/i32>, v: ref{b}/ref{a}/i32)", "h.g(v)", "-++; --; ")]
    [InlineData("func g<T>(a: ref{origin r}/T, b: uniq/T, c: T) -> ref{r}/i32 => $abort(\"x\")\n", "(v: ref/uniq{origin b}/ref{origin a}/i32, w: uniq/uniq{b}/ref{a}/i32, x: uniq{b}/ref{a}/i32)", "_ = g(v, w, x@move)", "---; -++; -+; +")]
    [InlineData("func g<T>(a: ref/T, b: T) => ()\n", "<U>(v: ref/U, w: U)", "g(v, w@move)", "--; +; ")]
    [InlineData("contract Look<K>\n    func g(self: ref/Self, key: K) -> bool\n", "<S>(s: ref/S, x: ref{origin a}/i32)\n    S is Look<ref{a}/i32>", "_ = s.g(x)", "--; -; ")]
    [InlineData("contract Keep<K>\n    func g(self: uniq/Self, key: K) -> ()\n", "<S>(s: uniq/S, x: ref{origin a}/i32)\n    S is Keep<ref{a}/i32>", "s.g(x)", "-+; -; ")]
    [InlineData("struct Handler<X>\n    let show: (uniq/X) -> ()\nfunc g<X>(h: ref/Handler<X>, v: X) -> Handler<X> => $abort(\"x\")\n", "(h: ref{origin b}/Handler<ref{origin a}/i32>, v: ref{a}/i32)", "_ = g(h, v)", "--; -; +")]
    [InlineData("struct Handler<X>\n    let show: (ref/X) -> ref/X\nfunc g<X>(h: ref/Handler<X>, v: X) -> Handler<X> => $abort(\"x\")\n", "(h: ref{origin b}/Handler<ref{origin a}/i32>, v: ref{a}/i32)", "_ = g(h, v)", "-+; -; +")]
    [InlineData("struct Bare<T>\n    let p: raw/T\nfunc g<T>(b: ref/Bare<T>, v: ref/T) => ()\n", "(k: ref{origin b}/Bare<ref{origin a}/i32>, v: ref{b}/ref{a}/i32)", "g(k, v)", "--; --; ")]
    [InlineData("", "(p: raw/uniq{origin b}/ref{origin a}/i32, v: uniq{b}/ref{a}/i32)", "unsafe => Raw.initialize(p, v@move)", "; -+; ")]
    public void ACallLeavesALoanAtAnExit(string callee, string signature, string call, string exits)
    {
        var (c, body) = Built($"{callee}func f{signature}\n    {call}\n");
        var bound = KotoTree.Walk(body.Key.Decl!.Declaration).OfType<InvocationKoto>().Select(static x => x.CallOf()).First(static x => x is not null)!;
        var flow = c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, []);
        Assert.Equal(exits, string.Join("; ", Enumerable.Range(0, flow.Inputs).Append(ContractFlow.Result).Select(
            input => string.Concat(Enumerable.Range(0, flow.Nodes(input).Length).Select(position => flow.Exit(input, position) ? "+" : "-")))));
    }

    // SPEC 15.6.4 (PLAN G3008), stage 2: a callable that the contract hands its body is one more call. A requirement at a Self that is known is
    // read by its Contract (`K is Mark<T>`: what `k.put(b)` stores), so the edge that numbering took from stage 1 is its own row's; at an
    // abstract Self it is a group, below a shared receiver too: a body may give back what an earlier call gave S. A requirement whose scope hands
    // itself ends; an Item, a Closure and a Function value (PLAN G2484) have their own rows; one that relates nothing adds nothing; an Origin that only handed signatures name
    // joins two of them; a name that a Closure has of the bodies around it, `a` in four rows, is no node: each entry of the Closure's own row is asked at
    // it by the body that has the name (SPEC 15.6.5, DECISIONS R7-M815); a Type that an argument reaches hands what its declaration states (Late, whose `drop` could put one Field into the other:
    // at one Origin the two are two positions all the same).
    [Theory]
    [InlineData("func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "(k: uniq/Cell{origin a}, b: ref{a}/i32)", "g(k, b)", "#1>Input | #1>Input #0>Input #0>#1")]
    [InlineData("func g<T, K>(k: ref/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "(k: ref/Cell{origin a}, b: ref{a}/i32)", "g(k, b)", "#1>Input | #1>Input #0>Input #0>#1")]
    [InlineData("func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "<J, S>(k: uniq/J, b: S)\n    J is Mark<S>", "g(k, b@move)", "J>Input | J>Input {J S}")]
    [InlineData("contract Look<K>\n    func g(self: ref/Self, key: K) -> bool\n", "<S>(s: ref/S, x: ref{origin a}/i32)\n    S is Look<ref{a}/i32>", "_ = s.g(x)", "S>Input | S>Input {S #1}")]
    [InlineData("func g<T, U, F>(f: F, b: T) -> U\n    F is Callable<(T) -> U>\n    return f(b@move)\n", "(h: (ref{a}/i32) -> ref{a}/i32, b: ref{origin a}/i32)", "_ = g(h@move, b)", " | #0>#1")]
    [InlineData("func g<T, U, F>(f: F, b: T) -> U\n    F is Callable<(T) -> U>\n    return f(b@move)\n", "(b: ref{origin a}/i32)\n    let h = func [] (z: ref{a}/i32) -> ref{a}/i32 => z", "_ = g(h@move, b)", " | #0>#1")]
    [InlineData("func g<F, H, A, B, C>(f: F, h: H, a: A) -> B\n    F is Callable<(A) -> C>\n    H is Callable<(C) -> B>\n    return h(f(a@move))\n", "(b: ref{origin a}/i32)\n    let h = func [] (z: ref{a}/i32) -> ref{a}/i32 => z\n    let k = func [] (z: ref{a}/i32) -> ref{a}/i32 => z", "_ = g(h@move, k@move, b)", " | #0>#1 #0>#2 #2>#1")]
    [InlineData("func g<T, F>(xs: uniq/T, f: F)\n    F is Callable<uniq, (uniq/T) -> ()>\n    $abort(\"x\")\n", "(n: uniq{origin c}/i32, v: uniq/ref{origin a}/i32)\n    let h = func [n@move] (x: uniq/ref{a}/i32) => n@follow += 1", "g(v, h@move)", "#0>Input | #0>Input")]
    [InlineData("func g<F, T>(h: uniq/F, v: T)\n    F is Callable<uniq, (T) -> i32>\n    let n = h(v@move)\n", "(x: ref{origin a}/i32, v: ref{origin b}/i32)\n    b outlives a\n    var last: ref{a}/i32 = x\n    var h = func [var last] (value: ref{a}/i32) -> i32\n        let old = last@follow\n        last = value\n        return old", "g(h@uniq, v)", "#0>Input | #0>Input #1>Input #1>#0")]
    [InlineData("func g<T>(t: T) => ()\n", "(l: Late<Cell{origin a}, ref{a}/i32>)", "g(l@move)", " | #1>#0")]
    [InlineData("func g<T>(t: T) => ()\n", "<J, S>(l: Late<J, S>)\n    J is Mark<S>", "g(l@move)", " |  {J S}")]
    public void AHandedCallableIsOneMoreCall(string callee, string signature, string call, string row)
    {
        var (c, body) = Built($"{Marks}{callee}func f{signature}\n    {call}\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(row, $"{Edges(flow, (from, to) => Way(flow, from, to))} | {Edges(flow, stage.Edge)}{Groups(flow, stage.Unseen)}");
    }

    // SPEC 15.6.4, 15.3.7: what a handed callable gives at an Origin that the asked signature chooses per call, the result's here, comes to each node that the
    // body may choose there: one to which every Origin leads that the signature has above it. With one above it, to that one and on; with two, only
    // to what both lead to. A callable that keeps none of the key gives nothing of it, whatever the result's Origin is.
    [Theory]
    [InlineData("(x: ref{origin d}/ref{origin s}/i32, k: ref{s}/i32) -> ref{d}/i32 => k", "ref{origin a}/i32", "#0>q | #0>q #1>q #1>#0")]
    [InlineData("(x: ref{origin d}/((ref{origin s}/i32, ref{origin t}/i32)), k: ref{s}/i32) -> ref{d}/i32 => k", "(ref{origin a}/i32, ref{origin c}/i32)", "#0>q #1>q | #0>q #1>q #2>q")]
    [InlineData("(x: ref{origin d}/ref{origin s}/i32, k: ref/i32) -> ref{d}/i32 => x@follow", "ref{origin a}/i32", "#0>q | #0>q")]
    public void WhatAHandedCallableGivesAtAChosenOriginComesToWhatTheBodyMayChoose(string key, string part, string row)
    {
        const string callee = "func g<F, T, U>(t: ref{origin q}/T, u: U, f: ref/F) -> ref{q}/i32\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\n";
        var (c, body) = Built($"func key{key}\n{callee}func f(t: ref/{part}, u: ref{{origin b}}/i32)\n    b outlives a\n    _ = g(t, u, key)\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(row, $"{Edges(flow, (from, to) => Way(flow, from, to))} | {Edges(flow, stage.Edge)}{Groups(flow, stage.Unseen)}");
    }

    // SPEC 15.6.4, 8.8.2, 8.9.2: what runs for a requirement at a known Self may call what the premises of its conformance's scope state, which the
    // requirement does not: here to give what a Closure captured, #0, in its result, the last (each other is the same argument at a place of the Type, which `g` has behind a `ref` alone, so nothing comes there). The premises are a condition of the path, of a base's path or of
    // the evidence that a condition rests on. One member serves every path, so it calls what each of them states, also by another Contract that has the
    // requirement (Left), and nothing where one of two states no callable.
    [Theory]
    [InlineData("struct W<F, R>\n    Self is Src<R> when F is " + Gives + Holder, "W.init(h@move, n)", "#0>#2 #1>#2")]
    [InlineData(
        "open struct B<E, G>\n    Self is Src<E> when G is Callable<ref, () -> E>\n    public init() => ()\n    public func get(self: ref/Self) -> E\n        $abort(\"x\")\n" +
        "struct W<F, R>: B<R, F>\n    public var f: F\n    public init(f: F, n: Option<R>): base() => self.f = f@move\n",
        "W.init(h@move, n)",
        "#0>#2 #1>#2")]
    [InlineData("struct V<F, R>\n    Self is Src<R> when F is " + Gives + Holder + "struct W<F, R>\n    Self is Src<R> when F is Src<R>\n" + Holder, "W.init(V.init(h@move, n), n)", "#0>#3 #1>#3 #2>#3")]
    [InlineData("struct W<F, R>\n    Self is Left<R> when F is " + Gives + "    Self is Right<R> when F is " + Gives + Holder, "W.init(h@move, n)", "#0>#2 #1>#2")]
    [InlineData("struct V<F, R>\n    Self is Left<R> when F is " + Gives + Holder + "struct W<F, R>\n    Self is Left<R> when F is Src<R>\n    Self is Right<R> when F is Left<R>\n" + Holder, "W.init(V.init(h@move, n), n)", "#0>#3 #1>#3 #2>#3")]
    [InlineData("struct W<F, R>\n    Self is Left<R> when F is " + Gives + "    Self is Right<R>\n" + Holder, "W.init(h@move, n)", "#1>#2")]
    public void WhatRunsMayCallWhatItsConformanceStates(string declarations, string made, string edges)
    {
        var (c, body) = Built($"contract Src<R>\n    func get(self: ref/Self) -> R\ncontract Left<R>: Src<R>\ncontract Right<R>: Src<R>\n{declarations}func g<S, R>(s: ref/S, n: Option<R>) -> R\n    S is Src<R>\n    return s.get()\n" +
            $"func f(y: ref{{origin b}}/i32, n: Option<ref{{origin a}}/i32>)\n    b outlives a\n    let h = func [y] () -> ref{{a}}/i32 => y\n    let w = {made}\n    _ = g(w@ref, n)\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(edges, Edges(flow, (from, to) => stage.Edge(from, to) && !Way(flow, from, to)) + Groups(flow, stage.Unseen));
    }

    // SPEC 15.6: a Loan that enters at a meet at which a declared Type stores a part enters each slot that the part stands at: where the Type is in
    // an exit, in the result or in a callable that is handed over, at any depth, and where the instance alone makes the part such a borrow. What
    // stands at one slot enters no other one, and the meet of a signature has a place of its own. A place is
    // its node's number.
    [Theory]
    [InlineData("(t: uniq{origin z}/Meet{m: origin qM, n: origin qN}, v: ref{qM and qN}/i32)", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("<s/T>(t: s{origin z}/Meet{m: origin qM, n: origin qN}, v: ref{qM and qN}/i32)", "s is ref or uniq", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("(x: ref{origin a}/i32, y: ref{origin b}/i32, v: ref{a and b}/i32) -> Meet{m: a, n: b}", "", "0; 1; 2; 0 1 | 0>2 1>2 2>0 2>1")]
    [InlineData("(t: uniq{origin z}/Meet{m: origin qM, n: origin qN}, v: ref{origin c}/i32)", "c outlives (qM and qN)", "0 1 2; 4;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2 4>0 4>1 4>2 4>3")]
    [InlineData("(t: uniq{origin z}/Meet{m: origin q}, v: ref{q}/i32)", "", "0 1 2; 1;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("(t: ref{origin z}/Meet{m: origin qM, n: origin qN}, v: ref{qM and qN}/i32)", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0")]
    [InlineData("(x: uniq{origin s}/Array<ref{origin a}/i32>, y: uniq{origin t}/Array<ref{origin b}/i32>) -> ref{a and b}/i32", "", "0 1; 2 3; 4 | 1>0 1>4 3>2 3>4")]
    [InlineData("(t: uniq{origin z}/Nest{x: origin qX, y: origin qY}, v: ref{qX and qY}/i32)", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("(t: uniq{origin z}/Deep{x: origin qX, y: origin qY, o: origin qO}, v: ref{qX and qY and qO}/i32)", "", "0 1 2 3; 5;  | 1>0 1>4 1>5 2>0 2>4 2>5 3>0 3>5 4>0 4>1 4>2 4>5 5>0 5>1 5>2 5>3 5>4")]
    [InlineData("(t: uniq{origin z}/Deep{x: origin qX, y: origin qY}, v: ref{qX and qY}/i32)", "", "0 1 2 3; 4;  | 1>0 1>4 1>5 2>0 2>4 2>5 3>0 3>5 4>0 4>1 4>2 4>5 5>0 5>1 5>2 5>3 5>4")]
    [InlineData("(h: (Meet{m: a, n: b}, uniq/ref{k}/i32) -> (), x: ref{origin a}/i32, y: ref{origin b}/i32, v: ref{a and b}/i32, o: uniq/ref{origin k}/i32)", "", "; 0; 1; 2; 3 4;  | 0>2 1>2 2>0 2>1 4>3 {a b k}")]
    public void WhatEntersAtAStoredMeetEntersEachSlot(string signature, string clause, string row)
    {
        var (c, body) = Built($"{Declarations}{Stores}func f{signature}\n{(clause.Length == 0 ? string.Empty : $"    {clause}\n")}    $abort(\"x\")\n");
        var flow = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        var nodes = Enumerable.Range(0, flow.Origins.Length).ToArray();
        var edges = nodes.SelectMany(from => nodes.Where(to => to != from && stage.Edge(from, to)).Select(to => $"{from}>{to}"));
        Assert.Equal(row, $"{string.Join("; ", Enumerable.Range(0, flow.Inputs).Append(ContractFlow.Result).Select(input => string.Join(" ", flow.Nodes(input).ToArray())))} | {string.Join(" ", edges)}{Groups(flow, stage.Unseen)}");
    }

    [Theory]
    [InlineData("func g<I>(it: ref{origin s}/I, v: I.Item) -> Box<I>\n    I is Src\n    return Box<I>.init(v@move)\n", "(z: ref{origin a}/Zp{a: origin qA, b: origin qB}, v: ref{qA and qB}/i32)", "_ = g(z, v)", "s #0 #1; #0 and #1; #0 #1 #0 and #1 | #0>s #0>#0 and #1 #1>s #1>#0 and #1 #0 and #1>s")]
    [InlineData("func g<I>(it: ref{origin s}/I, v: I.Item) -> Two<I, I.Item>\n    I is Src\n    return Two<I, I.Item>.init(v@move)\n", "(z: ref{origin a}/Zp{a: origin qA, b: origin qB}, v: ref{qA and qB}/i32)", "_ = g(z, v)", "s #0 #1; #0 and #1; #0 #1 #0 and #1 | #0>s #0>#0 and #1 #1>s #1>#0 and #1 #0 and #1>s")] // The twin of the row above: the item as a Type argument.
    [InlineData("func put(t: uniq/Meet{m: origin qM, n: origin qN}, v: ref{qM and qN}/i32) => ()\nfunc g<F, T, U>(f: F, t: uniq/T, v: U)\n    F is Callable<(uniq/T, U) -> ()>\n    f(t, v@move)\n", "(t: uniq/Meet{m: origin qM2, n: origin qN2}, v: ref{qM2 and qN2}/i32)", "g(put, t, v)", "; Input #0 #1; #2;  | #0>Input #0>#0 and #1 #1>Input #1>#0 and #1 #0 and #1>Input #0 and #1>#0 #0 and #1>#1 #2>Input #2>#0 #2>#1 #2>#0 and #1")]
    [InlineData("func g<F, A>(h: uniq/F, a: A) -> Option<A>\n    F is Callable<uniq, (A) -> Option<A>>\n    return h(a@move)\n", "(v: ref{origin a}/i32, w: ref{origin b}/i32)\n    var last: Option<ref{a and b}/i32> = .None\n    var h = func [var last] (z: ref{a and b}/i32) -> Option<ref{a and b}/i32>\n        let old = last\n        last = .Some(z)\n        return old", "_ = g(h@uniq, v)", "Input #0; #1; #1 | #0>Input #0>#1 #1>Input #1>#0")]
    [InlineData("func take(t: Meet, o: uniq/ref{origin k}/i32)\n    t.m outlives k\n    t.n outlives k\n    o@follow = t.r\nfunc g<F, K>(h: F, t: Meet, v: ref{t.m and t.n}/i32, o: uniq/K)\n    F is Callable<(Meet{m: t.m, n: t.n}, uniq/K) -> ()>\n    $abort(\"x\")\n", "(t: Meet, v: ref{t.m and t.n}/i32, o: uniq/ref{origin k}/i32)\n    t.m outlives k\n    t.n outlives k", "g(take, t@move, v, o)", "; Input Input; Input and Input; Input #0;  | Input>Input and Input Input>Input Input>#0 Input>Input and Input Input>Input Input>#0 Input and Input>Input Input and Input>Input Input and Input>Input Input and Input>#0 #0>Input")]
    [InlineData("", "(t: uniq{origin z}/Meet, v: ref{t.m and t.n}/i32)", "func g(s: uniq{origin k}/Meet, w: ref{s.m and s.n}/i32) => ()\n    g(t, v)", "k Input Input; Input and Input;  | Input>k Input>Input and Input Input>k Input>Input and Input Input and Input>k Input and Input>Input Input and Input>Input")] // A nested function, whose body names the same meet.
    public void WhatEntersAtAStoredMeetOfAnInstanceEntersEachSlot(string callee, string signature, string call, string row)
    {
        var (c, body) = Built($"{Declarations}{Stores}{callee}func f{signature}\n    {call}\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(row, $"{string.Join("; ", Enumerable.Range(0, flow.Inputs).Append(ContractFlow.Result).Select(input => string.Join(" ", flow.Nodes(input).ToArray().Select(x => Name(flow, x)))))} | {Edges(flow, stage.Edge)}{Groups(flow, stage.Unseen)}");
    }

    // The handed requirements of one Contract hand each other, and those of a chain of refining Contracts the ones below: their rows are the
    // least fixed point whichever is asked first, each composed in at most two rounds over all that they hand.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RequirementsThatHandEachOtherAreOneFixedPoint(bool chain)
    {
        foreach (var n in new[] { 1, 8, 32, 40 })
        {
            string[] requirements = [.. Enumerable.Range(0, n).Select(static i => $"    func r{i}(self: uniq/Self, {(i % 2 == 0 ? "e: E" : "h: (E) -> ref{static}/i32, o: uniq/E")}) -> ()\n")];
            var contracts = chain ? string.Concat(Enumerable.Range(0, n).Select(i => $"contract C{i}<E>{(i + 1 < n ? $": C{i + 1}<E>" : string.Empty)}\n{requirements[i]}")) : $"contract C0<E>\n{string.Concat(requirements)}";
            var members = string.Concat(requirements.Select(static x => $"    public {x[4..^1].Replace("E", "ref{c}/i32", StringComparison.Ordinal)} => ()\n"));
            var (c, body) = Built($"{contracts}struct Tab {{origin c}}\n    Self is C0<ref{{c}}/i32>\n    public var at: ref{{c}}/i32\n    public init(at: ref{{c}}/i32) => self.at = at\n{members}" +
                "func g<T, K>(k: uniq/K, b: T)\n    K is C0<T>\n    $abort(\"x\")\nfunc f(k: uniq/Tab{origin a}, b: ref{a}/i32)\n    g(k, b)\n");
            var flow = Called(c, body);
            var program = c.BuildMir();
            ContractFlow[] asked = [flow, .. c.Types.Handed(flow).ToArray().Select(static x => x.Contract)];
            (string Rows, int Work) Ask(IEnumerable<ContractFlow> order)
            {
                var stage = new MirContracts(c.Types);
                Assert.All(order, x => Assert.Equal(FlowState.Whole, stage.Flow(program, x).State));
                return (string.Join("; ", asked.Select(x => $"{Edges(x, stage.Flow(program, x).Edge)} {string.Join(" {", Groups(x, stage.Flow(program, x).Unseen).Split(" {").Order(StringComparer.Ordinal))}")), stage.Work); // Groups are a set.
            }

            var (rows, work) = Ask(asked);
            Assert.StartsWith(n == 1 ? "#1>Input #0>Input #0>#1" : "#1>Input #1>#0 #0>Input #0>#1", rows, StringComparison.Ordinal); // `o` is given what Self holds; `h`, a Function value, would keep nothing of it (DECISIONS Q130).
            Assert.Equal(rows, Ask(asked.Reverse()).Rows);
            var handed = asked.Sum(x => c.Types.Handed(x).Length);
            Assert.True(work <= 2 * handed, $"{n}: {work} of {handed}");
        }
    }

    // SPEC 15.6.4's recorded bound: a callable that an argument holds past HandedBound alone is not read, so the row says that it is a lower
    // bound; one that is met within it too is read there.
    [Theory]
    [InlineData("f30", "Deep")]
    [InlineData("f30 f0", "Whole")]
    [InlineData("f0 f30", "Whole")]
    public void ACallablePastTheBoundMakesTheRowDeep(string fields, string state)
    {
        var held = string.Concat(fields.Split(' ').Select(static x => $"    public var {x}: {(x == "f30" ? string.Concat(Enumerable.Repeat("(i32, ", 30)) + "CB<T>" + new string(')', 30) : "CB<T>")}\n"));
        var (c, body) = Built($"struct CB<T>\n    public var x: (i32, (i32, (raw/u8) -> T))\nstruct H<T>\n{held}func g<T>(to: uniq/T, h: H<T>) => ()\nfunc f<T>(t: uniq/T, h: H<T>)\n    g(t, h@move)\n");
        Assert.Equal(state, new MirContracts(c.Types).Flow(c.BuildMir(), Called(c, body)).State.ToString());
    }

    // SPEC 15.6.5: what a body nested in `f` may move between the Origins `b`, `c` and `d` that `f` declares: by its flows, what it calls and what it
    // destroys. A callable that it converts, or whose Type it changes, moves nothing by that: a call of the value is an entry of its own; nor does anything stand at a name that only a Type argument of a call has (`held`).
    // Each call is one of its own, so what a function is given at one of them does not come out of another. Bodies that call each other have one answer, whichever is asked first. A callable
    // that the body does not see, or that it hands on or is given back, makes an entry, which `f` decides, here printed with the names that lead to it and from it. `-` is a Closure.
    [Theory]
    [InlineData("pass", "    func pass(x: ref{b}/i32) -> ref{c}/i32 => x\n    _ = pass(p)\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, y: ref{c}/i32) -> ref{c}/i32 => y\n    _ = pass(p, q)\n", "")]
    [InlineData("-", "    let g = func [p] () -> ref{c}/i32 => p\n    _ = g()\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, out: uniq/ref{c}/i32)\n        let l = Later.init(out@move, x)\n    var r: ref{c}/i32 = q\n    pass(p, r@uniq)\n", "b>c")]
    [InlineData("walk", "    func walk(m: i32, x: ref{b}/i32) -> ref{c}/i32\n        if m == 0\n            return x\n        return walk(m - 1, x)\n    _ = walk(n, p)\n", "b>c")]
    [InlineData("even odd", "    func even(m: i32, x: ref{b}/i32) -> ref{c}/i32\n        if m == 0\n            return x\n        return odd(m - 1, x)\n    func odd(m: i32, x: ref{b}/i32) -> ref{c}/i32 => even(m - 1, x)\n    _ = odd(n, p)\n", "b>c; b>c")]
    [InlineData("odd even", "    func even(m: i32, x: ref{b}/i32) -> ref{c}/i32\n        if m == 0\n            return x\n        return odd(m - 1, x)\n    func odd(m: i32, x: ref{b}/i32) -> ref{c}/i32 => even(m - 1, x)\n    _ = odd(n, p)\n", "b>c; b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32) -> ref{c}/i32\n        let g: (ref{b}/i32) -> ref{c}/i32 = func (y: ref{b}/i32) -> ref{c}/i32 => y\n        return g(x)\n    _ = pass(p)\n", "b>c {b c}")]
    [InlineData("pass", "    let g: (ref{b}/i32) -> ref{c}/i32 = func (y: ref{b}/i32) -> ref{c}/i32 => y\n    func pass(x: ref{b}/i32, h: ref/((ref{b}/i32) -> ref{c}/i32)) -> ref{c}/i32 => h(x)\n    _ = pass(p, g@ref)\n", "{b c}")]
    [InlineData("mk pass", "    func mk() -> ((ref{b}/i32) -> ref{c}/i32) => same\n    func pass(x: ref{b}/i32, k: ref{c}/i32) -> ref{c}/i32\n        let r = k\n        let h: (ref{b}/i32) -> ref{r}/i32 = mk()\n        return h(x)\n    _ = pass(p, q)\n", "; {b c}")]
    [InlineData("pass", "    func mk() -> Option<(ref{b}/i32) -> ref{c}/i32> => .Some(same)\n    func pass(x: ref{b}/i32, k: ref{d}/i32) -> ref{d}/i32\n        let r = k\n        let o: Option<(ref{b}/i32) -> ref{r}/i32> = mk()\n        return match o@move\n            .Some(let h) => h(x)\n            .None => k\n    _ = pass(p, s)\n", "{b d}")]
    [InlineData("pass", "    func mk() -> ((ref{b}/i32) -> ref{c}/i32) => same\n    func pass(x: ref{b}/i32, k: ref{d}/i32) -> ref{d}/i32\n        let r = k\n        let g = mk()\n        let u: ref/((ref{b}/i32) -> ref{r}/i32) = g@ref\n        return u(x)\n    _ = pass(p, s)\n", "{b d}")]
    [InlineData("fill go", "    var g: Option<(ref{b}/i32) -> ref{c}/i32> = .None\n    func fill(o: uniq/Option<(ref{b}/i32) -> ref{c}/i32>) => o@follow = .Some(same)\n    func go(o: uniq/Option<(ref{b}/i32) -> ref{c}/i32>) => fill(o@follow@uniq)\n    go(g@uniq)\n", "; ")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        show(same(x))\n        return same(z)\n    _ = pass(p, q)\n", "")]
    [InlineData("pass", "    func pass(x: ref{b}/i32) -> ref{c}/i32\n        show(same(x))\n        return same(x)\n    _ = pass(p)\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        let r = x\n        let g: (ref{b}/i32) -> ref{r}/i32 = func (y: ref{b}/i32) -> ref{r}/i32 => y\n        let h = made(r, z)\n        return h(g(x), z)\n    _ = pass(p, q)\n", "{b c}")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        var r = x\n        let h = made(r, z)\n        return h(r, z)\n    _ = pass(p, q)\n", "{b c}")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        let r = x\n        let h = tied(r, z)\n        return h(x, z)\n    _ = pass(p, q)\n", "b>c {b c}")]
    [InlineData("pass", "    func pass(x: ref{b}/i32) => held<ref{c}/i32>(x)\n    pass(p)\n", "")]
    [InlineData("pass", "    func pass(x: ref{b}/i32)\n        let g: (ref{b}/i32) -> () = held<ref{c}/i32>\n        g(x)\n    pass(p)\n", "")]
    public void ANestedBodyFormsRelationsOfTheBodiesAroundIt(string definitions, string body, string formed)
    {
        var (c, f) = Built($"{Nested}func f(p: ref{{origin b}}/i32, q: ref{{origin c}}/i32, s: ref{{origin d}}/i32, n: i32)\n    b outlives c\n    c outlives d\n{body}");
        var (program, contracts) = (c.BuildMir(), new MirContracts(c.Types));
        Assert.Equal(formed, string.Join("; ", definitions.Split(' ').Select(x => Formed(contracts.Formed(program, Defined(program, f, x))))));
    }

    // SPEC 15.6.5: the relation with the record passes no Loan, in the bodies around the nested one neither (15.6.4). `return x` makes `a` and `b`
    // equal: what stands at `b` does not come to `a`; the other direction is the declared one, so what stands at `a` comes to `b`.
    [Theory]
    [InlineData("two", "rx", "UnprovenOriginRelation_Kd x")]
    [InlineData("one", "ry", "ComparisonLoanConflict_Kd one = 5; UnprovenOriginRelation_Kd x")]
    public void AFailedRelationOfANestedBodyPassesNoLoan(string written, string read, string records)
    {
        var source = "func see(p: ref/i32) => ()\nfunc f()\n" +
            "    func g(x: uniq/ref{origin a}/i32, y: uniq/ref{origin b}/i32) -> uniq{x}/ref{b}/i32\n        a outlives b\n" +
            "        return x\n    var one = 1\n    var two = 2\n    var rx = one@ref\n    var ry = two@ref\n    see(g(rx@uniq, ry@uniq)@follow)\n" +
            $"    {written} = 5\n    see({read})\n";
        OriginRelationDiagnosticTest.AssertRecords(written, source, records, null);
    }

    // SPEC 15.6.5, 15.6.4: the same of a call in the nested body. `put`: its premise `a outlives b` fails there, so `s` does not come to `r` inside
    // the callee either. `pick`: its result is at the meet of `o` and `m`, which outlives `q` where both do (15.3.6), so `o` passes nothing, `m` does.
    [Theory]
    [InlineData("put", "x: uniq/ref{origin q}/i32, y: uniq/ref{origin o}/i32) => put(x, y)", "var r = p\n    var s = k@ref\n    outer(r@uniq, s@uniq)", "UnprovenOriginRelation_Kd y")]
    [InlineData("pick, the operand that fails", PickBody, "let r = outer(k@ref, p, p)", "UnprovenOriginRelation_Kd pick(x, y)")]
    [InlineData("pick, the other", PickBody, "let r = outer(p, k@ref, p)", "ComparisonLoanConflict_Kd k = 5; UnprovenOriginRelation_Kd pick(x, y)")]
    public void AFailedRelationOfACallInANestedBodyPassesNoLoan(string form, string outer, string calls, string records)
    {
        var source = "func see(p: ref/i32) => ()\nfunc put(x: uniq/ref{origin b}/i32, y: uniq/ref{origin a}/i32)\n    a outlives b\n" +
            "    x@follow = y@follow\nfunc pick(a: ref{origin c}/i32, b: ref{c}/i32) -> ref{c}/i32 => a\n" +
            $"func f(p: ref/i32)\n    func outer({outer}\n    var k = 1\n    {calls}\n    k = 5\n    see(r)\n";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 15.6: a nested body that stores a part at a meet of a value's slots, or gives out a value of its own that has the part there, brings what
    // it stores to a slot at which a reader of the part finds it: to each one, also where another value of the body has it at the one's Origin already.
    // `w` is a Loan at `b`; the row is the positions of `t` that it comes to.
    [Theory]
    [InlineData("b outlives (qX and qY)", "        var u = Duo.init(t.first, t.second)\n        u.both = w\n        t@follow = u@move\n", "1 2")]
    [InlineData("b outlives (qX and qY)", "        show(w)\n        var u = Duo.init(t.first, t.second)\n        u.both = t.first\n        t@follow = u@move\n", "")]
    [InlineData("b outlives (qX and qY)", "        t@follow.both = w\n", "1 2")]
    [InlineData("b outlives qX", "        let other: ref{qX}/i32 = w\n        show(other)\n        t@follow.both = w\n", "1 2")]
    public void ANestedBodyFormsWhatEntersAtAStoredMeet(string clause, string body, string positions)
    {
        var (c, f) = Built($"{Nested}{Duo}func f(v: ref{{origin b}}/i32, t: uniq{{origin z}}/Duo{{x: origin qX, y: origin qY}})\n    {clause}\n    var g = func [t@move] (w: ref{{b}}/i32)\n{body}    g(v)\n");
        var program = c.BuildMir();
        var row = new MirContracts(c.Types).Formed(program, Defined(program, f, "-"));
        var given = row.Premises.Node(Places("v")[0].Origin!);
        var taken = Places("t").Select(x => row.Premises.Node(x.Origin!)).ToArray();
        Assert.True(given >= 0, "No node for the parameter's Origin.");
        Assert.Equal(positions, string.Join(" ", Enumerable.Range(0, taken.Length).Where(x => taken[x] >= 0 && row.Edge(given, taken[x]))));

        OriginPlace[] Places(string local) => c.Types.Positions(f.Locals.ToArray().Single(x => x.Name == local).Type).ToArray();
    }

    // n nested functions, each in the body of the one before, which calls it twice, handing on a callable that it is given and one of its own
    // (deep), or n beside each other, each calling the next one and the last the first (ring): what one of them forms goes to those that call it,
    // each call is composed a bounded number of times, and the body of each is read once for every one that comes to it, at any depth.
    [Theory]
    [InlineData("deep", 15, "b>c {b c}")]
    [InlineData("deep", 30, "b>c {b c}")]
    [InlineData("deep", 60, "b>c {b c}")]
    [InlineData("ring", 15, "b>c")]
    [InlineData("ring", 30, "b>c")]
    [InlineData("ring", 60, "b>c")]
    public void NestedBodiesThatCallEachOtherAreComposedOnce(string shape, int count, string formed)
    {
        var (c, f) = Built($"{Nested}{(shape == "deep" ? DeepBodies(count) : RingOfBodies(count))}");
        var (program, contracts) = (c.BuildMir(), new MirContracts(c.Types));
        Assert.All(Enumerable.Range(1, count), i => Assert.Equal(formed, Formed(contracts.Formed(program, Defined(program, f, $"g{i}")))));
        output.WriteLine($"{shape} {count}: {contracts.Work} calls composed, {contracts.Bodies} bodies read");
        Assert.True(contracts.Work <= 24 * count && contracts.Bodies <= 2 * count * count, $"{contracts.Work} calls composed, {contracts.Bodies} bodies read");
    }

    // SPEC 15.6.4: what stands at one place of two Types: a position of either may be with several of the other, `a` is `p` and `q` here, and two Types
    // that are not one form meet everywhere, both ways (`=`). The inputs of a Function part meet the other way (`<`).
    [Theory]
    [InlineData("(ref{origin a}/i32, ref{a}/i32, ref{origin b}/i32)", "(ref{origin p}/i32, ref{origin q}/i32, ref{q}/i32)", "a>p a>q b>q")]
    [InlineData("(ref{origin a}/i32, ref{a}/i32, ref{origin b}/i32)", "(ref{origin p}/i32, ref{origin q}/i32, ref{origin r}/i32)", "a>p a>q b>r")]
    [InlineData("(ref{origin a}/i32, ref{origin b}/i32)", "ref{origin p}/i32", "a=p b=p")]
    [InlineData("((ref{a}/i32) -> ref{b}/i32, ref{origin a}/i32, ref{origin b}/i32)", "((ref{p}/i32) -> ref{q}/i32, ref{origin q}/i32, ref{origin p}/i32)", "a<p a>q b>p b>q")]
    public void APositionMeetsEachOneAtItsPlaces(string given, string taken, string pairs)
    {
        var (c, body) = Built($"func f(x: {given}, y: {taken}) => ()\n");
        Assert.Equal(pairs, Pairs(c, body.Locals[1].Type!, body.Locals[2].Type!).Distinct().Order(StringComparer.Ordinal).Aggregate((a, b) => $"{a} {b}"));
    }

    // A Function part of a Type that has it at 2^26 places is paired at one of them.
    [Fact]
    public void AFunctionPartOfASharedPartIsPairedOnce()
    {
        var (c, body) = Built("func f(x: (ref{a}/i32) -> ref{b}/i32, y: (ref{p}/i32) -> ref{q}/i32, r: ref{origin a}/i32, s: ref{origin b}/i32, t: ref{origin p}/i32, u: ref{origin q}/i32) => ()\n");
        var (given, taken) = (body.Locals[1].Type!, body.Locals[2].Type!);
        for (var i = 0; i < 26; i++)
        {
            (given, taken) = (c.Types.Tuple([given, given]), c.Types.Tuple([taken, taken]));
        }

        Assert.Equal(["a<p", "b>q"], Pairs(c, given, taken));
    }

    // SPEC 6.2.2, 15.6.4: an upcast in a nested body keeps the layer's own Origin apart from the payload's, also where that has more positions than the
    // whole: two slots that differ below the payload alone are one position below `objuniq`.
    [Fact]
    public void AnUpcastInANestedBodyKeepsItsLayer()
    {
        const string payload = "ref{static}/i32, ref{static}/i32>";
        var (c, f) = Built($"{Declarations}{Bases}func f(p: ref{{origin b}}/i32, q: ref{{origin c}}/i32, s: ref{{origin d}}/i32)\n    b outlives c\n" +
            $"    func pass(x: objuniq{{b}}/Solo<ref{{static}}/i32, {payload}) -> objuniq{{c}}/Duet<{payload} => x@objuniq/Duet<{payload}\n    ()\n");
        var program = c.BuildMir();
        Assert.Equal("b>c", Formed(new MirContracts(c.Types).Formed(program, Defined(program, f, "pass"))));
    }

    // SPEC 15.6.4: where a Loan may come to by what a body relates, which it asks for a callee that is not seen. A dag of locals, each of two of the
    // ones before: 2^n paths, of which none is walked for itself. What is borrowed of a local comes to none of them.
    [Theory]
    [InlineData("let", 15)]
    [InlineData("let", 30)]
    [InlineData("let", 60)]
    [InlineData("var", 15)]
    [InlineData("var", 30)]
    [InlineData("var", 60)]
    public void ALoanComesThroughADagOfLocals(string binding, int depth)
    {
        var (c, f) = Built($"{Nested}{DagOfLocals(binding, depth)}");
        var origins = Judged(c, f, out var site);
        var found = Reached(c, f, origins, site, "a0", $"a{depth}", "other");
        Assert.Contains($"a0>a{depth}", found);
        Assert.DoesNotContain(found, static x => x.Contains("other", StringComparison.Ordinal));
    }

    // SPEC 15.3.6: a meet is outlived by each of its operands and outlives what they all outlive. `p` and `q` come to `m`, one of the two, and `m` to neither;
    // to `t`, which takes both, `m` comes too, and nothing leads back from it.
    [Fact]
    public void AChainPassesAMeetToNoneOfItsOperands()
    {
        var (c, f) = Built($"{Nested}func f(k: bool)\n    let x = 1\n    let y = 2\n    let p = x@ref\n    let q = y@ref\n    let m = if k => p else => q\n    var t = p\n    t = q\n    show(m)\n    show(t)\n");
        Assert.Equal(["p>m", "q>m"], Reached(c, f, Judged(c, f, out var site), site, "p", "q", "m").Order(StringComparer.Ordinal));
        Assert.Equal(["m>t", "p>m", "p>t", "q>m", "q>t"], Reached(c, f, Judged(c, f, out site), site, "p", "q", "m", "t").Order(StringComparer.Ordinal));
    }

    // n Origins in a chain, one group: one walk from each, and one from what is Fixed; each meets what is below it.
    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(256)]
    public void AGroupIsWalkedOncePerMember(int count)
    {
        var (c, f) = Built($"{Nested}func f(p: ref{{origin b}}/i32)\n    var r1 = p\n{string.Concat(Enumerable.Range(2, count - 1).Select(static i => $"    var r{i} = r{i - 1}\n"))}    show(r{count})\n");
        var origins = Judged(c, f, out var site);
        var found = Reached(c, f, origins, site, [.. Enumerable.Range(1, count).Select(static i => $"r{i}")]);
        output.WriteLine($"{count}: {found.Count} pairs, {origins.ReachWalks.Count} walks, {origins.ReachWalks.Nodes} nodes met");
        Assert.Equal((count * (count - 1) / 2, count + 1), (found.Count, origins.ReachWalks.Count));
        Assert.True(origins.ReachWalks.Nodes <= (count + 4) * count, $"{origins.ReachWalks.Nodes} nodes met");
    }

    // SPEC 15.6.5 (PLAN G3008): what stage 2 has read of a nested body holds until an edit (MirContracts.Read, TyCtxt.Edits), so what is built after one is
    // what the edited program forms, however often it was built before: after an edit of the body, of a contract that it calls, and of a clause around it,
    // after which its own judgment alone changes, whether `p` may go out at `c` (MirProgram.Failed).
    [Theory]
    [InlineData("body", "q", "p")]
    [InlineData("callee", "ref{s}/i32", "ref{r}/i32")]
    [InlineData("clause", "d", "b")]
    public void ANestedBodyIsReadAgainAfterAnEdit(string place, string apart, string related)
    {
        var (c, f) = Built(Source(apart));
        var contracts = new MirContracts(c.Types);
        Assert.Equal(string.Empty, Formed(contracts.Formed(c.BuildMir(), Defined(c.BuildMir(), f, "-"))));
        foreach (var form in new[] { related, apart, related })
        {
            var edited = Edited(c);
            var donor = Edited(Built(Source(form)).C);
            Assert.True(KotoHelper.Replace(edited.Parent!, edited, ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext))));
            for (var build = 0; build < 2; build++)
            {
                Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
                var program = c.BuildMir();
                f = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "f" });
                Assert.Equal(form == related ? "b>c" : string.Empty, Formed(contracts.Formed(program, Defined(program, f, "-"))));
            }
        }

        string Source(string form)
            => $"func give(x: ref{{origin r}}/i32, y: ref{{origin s}}/i32) -> {(place == "callee" ? form : "ref{s}/i32")} => $abort(\"x\")\n" +
                $"func f(p: ref{{origin b}}/i32, q: ref{{origin c}}/i32, n: ref{{origin d}}/i32)\n    {(place == "clause" ? form : "b")} outlives c\n" +
                $"    let g = func [p, q] () -> ref{{c}}/i32 => {place switch { "body" => form, "callee" => "give(p, q)", _ => "p" }}\n    _ = g()\n";

        Koto Edited(Compilation compilation)
        {
            var nodes = KotoTree.Walk(compilation.Kotonoha.RootKoto).ToArray();
            return place switch
            {
                "body" => nodes.OfType<FunctionKoto>().Single(static x => x.IsAnonymous).ExpressionBody!,
                "callee" => nodes.OfType<FunctionKoto>().Single(static x => x.Name == "give").ReturnType!,
                _ => nodes.OfType<OriginRelationKoto>().Single().Left,
            };
        }
    }

    // Both stages answer a known call from their tables: a callee with a Subst, one without, one that is handed a requirement; stage 2 also in a new
    // version of the program, which no edit made.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmFlowAllocatesNothing()
    {
        var (c, body) = Built($"{Marks}func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\nfunc h(b: ref{{origin a}}/i32, n: i32) -> ref{{a}}/i32 => b\nfunc f(k: uniq/Cell{{origin a}}, b: ref{{a}}/i32)\n    g(k, b)\n    k.put(h(b, 1))\n");
        var calls = KotoTree.Walk(body.Key.Decl!.Declaration).OfType<InvocationKoto>().Select(static x => x.CallOf()).OfType<CallPlan>().Select(x => (x.Target, Subst: c.Types.SubstOf(x))).ToArray();
        var (program, contracts, nodes) = (c.BuildMir(), new MirContracts(c.Types), 0);
        void Run()
        {
            nodes = 0;
            program.Version++;
            foreach (var (target, subst) in calls)
            {
                nodes += contracts.Flow(program, c.Types.Premises(target, subst, body.Key.Decl, [])).Premises.Origins.Length;
            }
        }

        Run();
        Assert.True(calls.Length == 3 && nodes > 3, $"{calls.Length} calls, {nodes} nodes");
        Assert.Equal(0, AllocationMeasurement.Measure(Run));
    }

    // SPEC 15.6.4 (PLAN G3332): a hidden part that names an Origin which the signature chooses stands in the contract at some choice, `K.Pl{some1}`, a part of its
    // own beside `K.Pl{static}`: it outlives what each part does that differs from it there alone, at whatever depth, and nothing but `static` leads back. So
    // the callable leaves at `q` where the part, or the one that it names, outlives `q`; with a second one above that does not, at none, for a hidden part is no
    // Origin that it may choose. What `K` holds comes to `q` where one of its parts outlives `q` (PLAN G4178), and so what the other parts hold; but the callable chooses nothing by
    // that, which no premise proves. What another callable names (`hd` of `K.Pl{e}`) is no part of the contract's own. A part that names one of them twice may be
    // one that has one Origin at both places alone.
    [Theory]
    [InlineData("ref{origin d}/K.Pl{e}", "ref{origin q}/K.Pl{e}", "K.Pl{some1}>Input K.Pl{some1}>K K.Pl{some1}>q K.Pl{some1}>K.Pl{e} | q")]
    [InlineData("ref{origin d}/K.Pl{e}", "(ref{origin q}/K.Pl{static}, ref{origin w}/K.Pl{e})", "static>K.Pl{some1} K.Pl{some1}>Input K.Pl{some1}>K K.Pl{some1}>q K.Pl{some1}>K.Pl{static} K.Pl{some1}>w K.Pl{some1}>K.Pl{e} | q w")]
    [InlineData("ref{origin d}/K.Pl{e}, more: ref{d}/K.Ql{e}", "ref{origin q}/K.Pl{e}", "K.Pl{some1}>Input K.Pl{some1}>K K.Pl{some1}>q K.Pl{some1}>K.Pl{e} K.Ql{some1}>Input K.Ql{some1}>K K.Ql{some1}>q | ")]
    [InlineData("ref{origin d}/K.Pr{e, e}", "(ref{origin q}/K.Pr{e, q}, ref{origin w}/K.Pr{e, e})", "K.Pr{some1, some1}>Input K.Pr{some1, some1}>K K.Pr{some1, some1}>q K.Pr{some1, some1}>w K.Pr{some1, some1}>K.Pr{e, e} | w")]
    [InlineData("ref{origin d}/K.Pr{e, d}", "(ref{origin q}/K.Pr{e, q}, ref{origin w}/K.Pr{e, e})", "K.Pr{some1, some2}>Input K.Pr{some1, some2}>K K.Pr{some1, some2}>q K.Pr{some1, some2}>K.Pr{e, q} K.Pr{some1, some2}>w K.Pr{some1, some2}>K.Pr{e, e} | q w")]
    [InlineData("Box<K.Pl{e}>{origin d}", "Box<K.Pl{e}>{origin q}", "K.Pl{some1}>Input K.Pl{some1}>K K.Pl{some1}>q K.Pl{some1}>K.Pl{e} K.Pl{some1}.It>Input K.Pl{some1}.It>K K.Pl{some1}.It>q K.Pl{some1}.It>K.Pl{e} K.Pl{some1}.It>K.Pl{e}.It K.Pl{some1}.It>K.Pl{some1} | q")]
    [InlineData("Two<K.Pl{e}, K.Pl{e}.It>{origin d}", "Two<K.Pl{e}, K.Pl{e}.It>{origin q}", "K.Pl{some1}>Input K.Pl{some1}>K K.Pl{some1}>q K.Pl{some1}>K.Pl{e} K.Pl{some1}.It>Input K.Pl{some1}.It>K K.Pl{some1}.It>q K.Pl{some1}.It>K.Pl{e} K.Pl{some1}.It>K.Pl{e}.It K.Pl{some1}.It>K.Pl{some1} | q")]
    public void AHiddenPartOfAHandedSignatureStandsAtSomeChoice(string asked, string given, string row)
    {
        var (c, body) = Built(
            "contract Hd\n    associate It\n    func hd(self: ref/Self) -> Self.It\nstruct Box<V> {origin d}\n    V is Hd\n    public let at: ref{d}/V.It\n    public init(at: ref{d}/V.It) => self.at = at\n" +
            "struct Two<V, I> {origin d}\n    public let at: ref{d}/I\n    public init(at: ref{d}/I) => self.at = at\n" +
            $"contract Lay\n    associate Pl{{origin a}} is Hd\n    associate Ql{{origin a}}\n    associate Pr{{origin a, origin c}}\ncontract Vw<K, S>\n    K is Lay\n    func vw(self: ref/Self, i: ref{{origin e}}/i32, p: {asked}, s: S) -> ref{{d}}/i32\n" +
            $"func g<C, K, S>(c: ref/C, k: ref/K, i: ref{{origin e}}/i32, p: {given}, h: ref{{q}}/i32, s: S) -> ref{{q}}/i32\n    K is Lay\n    C is Vw<K, S>\n    return h\n" +
            $"func f<C, K, S>(c: ref/C, k: ref/K, i: ref{{origin e}}/i32, p: {given}, h: ref{{q}}/i32, s: S)\n    K is Lay\n    C is Vw<K, S>\n    _ = g(c, k, i, p@move, h, s@move)\n");
        var flow = Called(c, body);
        var some = Enumerable.Range(0, flow.Origins.Length).Where(x => Name(flow, x).Contains("{some", StringComparison.Ordinal)).ToHashSet();
        var edges = Edges(flow, (from, to) => (from < flow.Shown || some.Contains(from)) && (to < flow.Shown || some.Contains(to)) && (some.Contains(from) || some.Contains(to)) && Way(flow, from, to));
        var into = new MirContracts(c.Types).Flow(c.BuildMir(), flow).Unseen.ToArray().Chunk(flow.GroupWords).Select(x => x[(2 * flow.Words)..]).ToArray();
        var leaves = Enumerable.Range(0, flow.Shown).Where(x => Name(flow, x) is "q" or "w" && Array.Exists(into, y => (y[x >> 6] & (1UL << x)) != 0)).Select(x => Name(flow, x));
        Assert.Equal(row, $"{edges} | {string.Join(" ", leaves)}");
    }

    // SPEC 15.3.5, 15.6, 15.6.4 (PLAN G4072): a projection that a Type stores is related as the same part given as a Type argument is, at any depth and whatever Origins it
    // names: what the Type says of the part, and no more. `s` says that the heads of a row outlive `q`, and nothing of the row; a Loan in the row goes to no head by it, but to `q`,
    // for a body that knows the row may take a head from it (PLAN G4178; `held`: what no premise proves).
    [Theory]
    [InlineData("s: Heads<K.Row>{origin q}", "s: Lent<K.Row, K.Row.Head>{origin q}", "K.Row.Head>q K.Row.Head>K.Row", "K.Row>q")]
    [InlineData("s: Deep<K.Row>{origin q}", "s: Lent<K.Row, K.Row.Head>{origin q}", "K.Row.Head>q K.Row.Head>K.Row", "K.Row>q")]
    [InlineData("s: Heads<K.Row>{origin q}, w: ref{q}/K.Row", "s: Lent<K.Row, K.Row.Head>{origin q}, w: ref{q}/K.Row", "K.Row>q K.Row.Head>q K.Row.Head>K.Row", "")]
    [InlineData(
        "s: One<K>{origin a}, t: One<K>{origin b}, v: ref{b}/K.Pl{a}, w: ref{a}/K.Pl{b}",
        "s: Lent<K, K.Pl{a}>{origin a}, t: Lent<K, K.Pl{b}>{origin b}, v: ref{b}/K.Pl{a}, w: ref{a}/K.Pl{b}",
        "a>b K.Pl{a}>a K.Pl{a}>b b>a K.Pl{b}>a K.Pl{b}>b",
        "")]
    public void AStoredProjectionIsRelatedAsATypeArgument(string stored, string argument, string edges, string held)
    {
        Assert.Equal(((edges, held), (edges, held)), (Between(stored), Between(argument)));

        static (string Proven, string Held) Between(string inputs)
        {
            var (c, body) = Built($"{StoredRows}func f<K>({inputs})\n    K is Lay\n    ()\n");
            var flow = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
            return (Shown(flow.Proven), Shown((from, to) => Way(flow, from, to) && !flow.Proven(from, to)));

            string Shown(Func<int, int, bool> leads) => Edges(flow, (from, to) => leads(from, to) && Name(flow, from) is not ("K" or "Input") && Name(flow, to) is not ("K" or "Input"));
        }
    }

    // SPEC 15.6: a contract with a Type whose storage leads to ever new projections, in its inputs or its result, is no whole one, for no position shows them all.
    [Theory]
    [InlineData("(g: ref/Level<Two<i32>>, n: ref/i32)", "Limited")]
    [InlineData("(m: ref/i32, n: ref/i32) -> Option<Level<Two<i32>>>", "Limited")]
    [InlineData("(g: ref/(One, Array<Level<Two<i32>>>), n: ref/i32)", "Limited")]
    [InlineData("(g: ref/Level<One>, n: ref/i32)", "Whole")]
    public void AContractWithATypeThatGrowsIsLimited(string signature, string state)
    {
        var c = MirBuildTest.Compile("contract Work\n    associate Item\nstruct Two<X>\n    Self is Work\n    associate Work.Item is Option<rc/Level<Two<Two<X>>>>\nstruct One\n    Self is Work\n    associate Work.Item is i32\n" +
            $"struct Level<C>\n    C is Work\n    let item: C.Item\nfunc f{signature} => $abort(\"x\")\n{Main}");
        Assert.Empty(c.Binding.Issues);
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").SymbolOf()!;
        Assert.Equal(state, c.Types.Premises(f, null, f, []).State.ToString());
    }

    // The stage-1 row of the one call of `g`.
    private static ContractFlow Called(Compilation c, MirBody body)
        => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(static x => x.CallOf()).Single(static x => x?.Target.Name == "g") is { } bound
            ? c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, []) : throw new InvalidOperationException();

    // A graph: the nodes of each input, then of the result, `-` for none; its relations but identity.
    private static string Graph(ContractFlow flow)
    {
        Assert.Equal(FlowState.Whole, flow.State);
        var lists = Enumerable.Range(0, flow.Inputs).Append(ContractFlow.Result).Select(input => string.Join(" ", flow.Nodes(input).ToArray().Select(x => Name(flow, x))));
        var nodes = Enumerable.Range(0, flow.Origins.Length).ToArray();
        var edges = nodes.SelectMany(from => nodes.Where(to => to != from && Way(flow, from, to)).Select(to => $"{Name(flow, from)}>{Name(flow, to)}"));
        return string.Join("; ", lists) + " | " + string.Join(" ", edges);
    }

    // The definition of a function nested in a body, `-` of its one Closure.
    private static BindingSymbol Defined(MirProgram program, MirBody body, string name)
    {
        var nested = KotoTree.Walk(body.Key.Decl!.Declaration).OfType<FunctionKoto>().ToHashSet<Koto>(ReferenceEqualityComparer.Instance);
        return program.Bodies.ToArray().Select(static x => x.Key).Single(x => x.Decl is { } own && nested.Contains(own.Declaration) && (name == "-" ? x.Kind == MirBodyKind.Closure : own.Name == name)).Decl!;
    }

    // A nested body's row between the names `b`, `c` and `d`, not between them and a value of its own at one of them: its edges, then the entries that lead from or to two of them.
    private static string Formed(ContractRow row)
    {
        Assert.Equal(FlowState.Whole, row.State);
        var flow = row.Premises;
        var shown = Enumerable.Range(0, flow.Origins.Length).Where(x => flow.Origins[x] is { Kind: OriginKind.Parameter, Name: "b" or "c" or "d" } && flow.Node(flow.Origins[x]) == x).OrderBy(x => Name(flow, x), StringComparer.Ordinal).ToArray();
        var found = shown.SelectMany(from => shown.Where(to => to != from && row.Edge(from, to)).Select(to => $"{Name(flow, from)}>{Name(flow, to)}")).ToList();
        for (var start = 0; start < row.Unseen.Length; start += flow.GroupWords)
        {
            var entry = start;
            var names = shown.Where(x => Enumerable.Range(0, flow.Origins.Length).Any(y => InGroup(flow, row.Unseen[entry..], y) && (x == y || row.Edge(x, y) || row.Edge(y, x)))).Select(x => Name(flow, x)).ToArray();
            if (names.Length > 1)
            {
                found.Add($"{{{string.Join(" ", names)}}}");
            }
        }

        return string.Join(" ", found.Distinct().Order(StringComparer.Ordinal));
    }

    private static string DeepBodies(int count)
    {
        const string Callable = "(ref{b}/i32) -> ref{c}/i32";
        var source = new StringBuilder($"func f(p: ref{{origin b}}/i32, h0: ref/({Callable})) -> ref{{origin c}}/i32\n    b outlives c\n");
        for (var i = 1; i <= count; i++)
        {
            var indent = new string(' ', 4 * i);
            source.Append($"{indent}func g{i}(x{i}: ref{{b}}/i32, h{i}: ref/({Callable})) -> ref{{c}}/i32\n{indent}    let k{i}: {Callable} = func (y{i}: ref{{b}}/i32) -> ref{{c}}/i32 => y{i}\n");
        }

        source.Append($"{new string(' ', 4 * (count + 1))}return h{count}(x{count})\n");
        for (var i = count; i > 1; i--)
        {
            var indent = new string(' ', 4 * i);
            source.Append($"{indent}show(g{i}(x{i - 1}, h{i - 1}))\n{indent}return g{i}(x{i - 1}, k{i - 1}@ref)\n");
        }

        return source.Append("    return g1(p, h0)\n").ToString();
    }

    // Only the one in the middle returns what it is given.
    private static string RingOfBodies(int count)
    {
        var source = new StringBuilder("func f(p: ref{origin b}/i32, q: ref{origin c}/i32, n: i32)\n    b outlives c\n");
        for (var i = 1; i <= count; i++)
        {
            source.Append($"    func g{i}(m: i32, x: ref{{b}}/i32) -> ref{{c}}/i32\n{(i == count / 2 ? "        if m == 0\n            return x\n" : string.Empty)}        return g{(i % count) + 1}(m - 1, x)\n");
        }

        return source.Append("    _ = g1(n, p)\n").ToString();
    }

    private static string DagOfLocals(string binding, int depth)
    {
        var source = new StringBuilder($"func f(p: ref{{origin b}}/i32, k: bool)\n    let z = 1\n    let other = z@ref\n    {binding} a0 = p\n    {binding} b0 = p\n");
        for (var i = 1; i <= depth; i++)
        {
            source.Append($"    {binding} a{i} = if k => a{i - 1} else => b{i - 1}\n    {binding} b{i} = if k => b{i - 1} else => a{i - 1}\n");
        }

        return source.Append($"    show(a{depth})\n    show(other)\n").ToString();
    }

    // The Origin stratum with a body judged, and the site of its first call.
    private static MirOrigins Judged(Compilation c, MirBody body, out SourceRef site)
    {
        var origins = new MirOrigins(c.Types, new MirCases(c.Types));
        origins.Judge(body, MirCases.Count(body));
        site = body.Subject(body.Blocks.ToArray().First(static x => x.Terminator.Kind == MirTerminatorKind.Call).Terminator.Source);
        return origins;
    }

    // Which of some locals' Origins a Loan at another one's may come to, as one group.
    private static List<string> Reached(Compilation c, MirBody body, MirOrigins origins, SourceRef site, params string[] locals)
    {
        var pairs = new List<(int From, int To)>();
        origins.BeginReaches(body, 0, [], site);
        var ends = locals.Select((name, i) => (Member: i, Choice: 0, c.Types.Positions(body.Locals.ToArray().Single(x => x.Name == name).Type)[0].Origin)).ToArray();
        origins.Reaches([.. ends, .. ends.Select(static x => (~x.Member, 0, x.Origin))], site, pairs); // Each gives and takes.
        return pairs.FindAll(static x => x.From != ~x.To).ConvertAll(x => $"{locals[x.From]}>{locals[~x.To]}");
    }

    private static List<string> Pairs(Compilation c, BoundType given, BoundType taken)
    {
        var pairs = new List<FlowPair>();
        c.Types.Pair(given, taken, OriginVariance.Covariant, pairs);
        return pairs.ConvertAll(static x => $"{x.Left.Name}{(x.Variance == OriginVariance.Covariant ? '>' : x.Variance == OriginVariance.Contravariant ? '<' : '=')}{x.Right.Name}");
    }

    // Whether a Loan at one node may stand at another by the declarations.
    private static bool Way(ContractFlow flow, int from, int to) => flow.Has(flow.Rows, from, to);

    private static string Edges(ContractFlow flow, Func<int, int, bool> leads)
    {
        var nodes = Enumerable.Range(0, flow.Origins.Length).ToArray();
        return string.Join(" ", nodes.SelectMany(from => nodes.Where(to => to != from && leads(from, to)).Select(to => $"{Name(flow, from)}>{Name(flow, to)}")));
    }

    private static string Groups(ContractFlow flow, ReadOnlySpan<ulong> groups)
    {
        var found = new List<string>();
        for (var start = 0; start < groups.Length; start += flow.GroupWords)
        {
            var names = new List<string>();
            for (var node = 0; node < flow.Origins.Length; node++)
            {
                names.AddRange(InGroup(flow, groups[start..], node) ? [Name(flow, node)] : []);
            }

            found.Add($" {{{string.Join(" ", names)}}}");
        }

        return string.Concat(found.Distinct());
    }

    // Whether a node gives or takes by a list's first entry.
    private static bool InGroup(ContractFlow flow, ReadOnlySpan<ulong> entry, int node)
        => ((entry[node >> 6] | entry[(2 * flow.Words) + (node >> 6)]) & (1UL << node)) != 0;

    private static string Name(ContractFlow flow, int node)
        => node < 0 ? "-" : flow.Origins[node] is var origin && origin.OwnedType is { } owned ? owned.ToString()
            : origin.Operands is { Count: > 0 } meet ? string.Join(" and ", meet.Select(static x => x.Name)) : origin.Name;

    // A Type's positions: each one's Origin or hidden part, an exclusive one marked.
    private static string Positions(TyCtxt types, BoundType type)
        => string.Join(" ", types.Positions(type).ToArray().Select(static x => (x.Origin?.Name ?? x.Hidden?.ToString() ?? "none") + (x.Exclusive ? "!" : string.Empty)));

    private static (Compilation C, MirBody Body) Built(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        return (c, c.BuildMir().Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "f" }));
    }
}
