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
        "func made(u: ref/i32, v: ref/i32) -> (ref{u}/i32, ref{v}/i32) -> ref{v}/i32\n    return func (y: ref{u}/i32, w: ref{v}/i32) -> ref{v}/i32 => w\n" +
        "func tied(u: ref/i32, v: ref/i32) -> (ref{u}/i32, ref{v}/i32) -> ref{v}/i32\n    u outlives v\n    return func (y: ref{u}/i32, w: ref{v}/i32) -> ref{v}/i32 => y\n" +
        "struct Later {origin x, origin y, origin o}\n    y outlives x\n    let out: uniq{o}/ref{x}/i32\n    public var value: ref{y}/i32\n    public init(out: uniq{o}/ref{x}/i32, value: ref{y}/i32)\n        self.out = out@move\n        self.value = value\n    drop => self.out@follow = self.value\n";

    private const string Bases =
        "open struct Duet<T, U>\n    public let one: Own<T>\n    public let two: Own<Own<U>>\n    public init(one: Own<T>, two: Own<Own<U>>)\n        self.one = one@move\n        self.two = two@move\n" +
        "open struct Solo<X, T, U>: Duet<T, U>\n    public let own: X\n    public init(own: X, one: Own<T>, two: Own<Own<U>>): base(one@move, two@move) => self.own = own@move\n";

    private const string Duo =
        "struct Duo {origin x, origin y}\n    public var first: ref{x}/i32\n    public var second: ref{y}/i32\n    public var both: ref{x and y}/i32\n    public init(first: ref{x}/i32, second: ref{y}/i32)\n        self.first = first\n        self.second = second\n        self.both = first\n";

    private const string Marks =
        "contract Mark<E>\n    func put(self: uniq/Self, e: E) -> ()\nstruct Cell {origin c}\n    Self is Mark<ref{c}/i32>\n    public var at: ref{c}/i32\n" +
        "    public init(at: ref{c}/i32) => self.at = at\n    public func put(self: uniq/Self, e: ref{c}/i32) -> () => self.at = e\n" +
        "struct Late<V is Mark<W>, W>\n    public var v: V\n    public var w: Option<W>\n    public init(v: V, w: W)\n        self.v = v@move\n        self.w = .Some(w@move)\n";

    private const string PickBody = "x: ref/i32, y: ref/i32, z: ref/i32) -> ref{z}/i32\n        y outlives z\n" +
        "        return pick(x, y)";

    private const string Gives = "Callable<ref, () -> R>\n";

    private const string Holder = "    public var f: F\n    public init(f: F, n: Option<R>) => self.f = f@move\n    public func get(self: ref/Self) -> R\n        $abort(\"x\")\n";

    private const string StoredRows =
        "contract Cells\n    associate Head\ncontract Lay\n    associate Row is Cells\n    associate Pl{origin a}\n" +
        "struct Heads<V is Cells> {origin d}\n    public let at: ref{d}/V.Head\n    public init(at: ref{d}/V.Head) => self.at = at\n" +
        "struct Deep<V is Cells> {origin d}\n    public let at: Heads<V>{d}\n    public init(at: Heads<V>{d}) => self.at = at@move\n" +
        "struct One<V is Lay> {origin d}\n    public let at: V.Pl{d}\n    public init(at: V.Pl{d}) => self.at = at@move\n" +
        "struct Lent<V, P> {origin d}\n    public let at: ref{d}/P\n    public init(at: ref{d}/P) => self.at = at\n";

    private const string Stores =
        "struct Nest {origin x, origin y}\n    public let at: Meet{m: x, n: y}\n    public init(at: Meet{m: x, n: y})\n        self.at = at@move\n" +
        "struct Deep {origin x, origin y, origin o}\n    public let at: Meet{m: x and y, n: o}\n    public init(at: Meet{m: x and y, n: o})\n        self.at = at@move\n" +
        "contract Src\n    associate Item\nstruct Zp {origin a, origin b}\n    Self is Src\n    associate Src.Item is ref{a and b}/i32\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
        "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
        "struct Box<I is Src>\n    public let item: I.Item\n    public init(item: I.Item) => self.item = item@move\n" +
        "struct Two<I, V>\n    public let item: V\n    public init(item: V) => self.item = item@move\n";

    // SPEC 15.6.4: each position has the placeholder of its place, though two places have one Origin; `static` and a hidden part stay, and an
    // Origin that is no position's (behind a raw layer, in a callable's signature) is kept.
    [Theory]
    [InlineData("v: ref/i32", 0, "#0")]
    [InlineData("v: ref{pa and w}/i32, w: ref/i32, pa: ref/i32", 3, "#3")]
    [InlineData("v: (ref{x}/i32, uniq/Array<ref{x}/i32>), x: ref/i32", 2, "#2 #3 #4!")]
    [InlineData("v: (ref{static}/i32, ref/i32)", 0, "static #1")]
    [InlineData("v: (raw/ref/i32, ref/i32)", 0, "#0")]
    [InlineData("v: ((ref{x}/i32) -> i32, ref{x}/i32), x: ref/i32", 0, "#0")]
    [InlineData("v: Own<ref/i32>", 0, "#0!")]
    [InlineData("v: Pair<Meet, ref/obj/Cell<ref/i32>>", 1, "#1 #2 #3 #4!")]
    [InlineData("v: ref/T", 0, "#0 T!")]
    [InlineData("v: Pair<T, ref/T>", 0, "T! #1 T!")]
    [InlineData("v: s{x}/U, x: ref/i32", 0, "#0 U!")]
    [InlineData("v: s/U", 5, "#5 U!")]
    [InlineData("v: ref/s/U", 0, "#0 #1 U!")]
    [InlineData("v: s/ref/i32", 0, "#0 #1!")]
    [InlineData("v: K.Kept{w}, w: ref/i32", 0, "K.Kept{#1}! #1!")]
    [InlineData("v: [2 of ref/i32]", 0, "#0")]
    [InlineData("v: (ref{x}/i32, ref{x}/i32, ref/i32), x: ref/i32", 2, "#2 #3")]
    [InlineData("v: (ref{x}/i32, Own<ref{x}/i32>, ref{x}/i32), x: ref/i32", 0, "#0 #1!")]
    [InlineData("v: Slice<ref/i32>", 0, "#0 #1")]
    public void ATypeIsNumberedPlaceByPlace(string parameter, int first, string positions)
    {
        var (c, body) = Built(Declarations + $"func f<T, s/U, K is Lens>({parameter}) -> i32\n    s is ref or uniq\n    return 1\n");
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
    [InlineData("v: raw/ref/i32")]
    [InlineData("v: (ref{w}/i32) -> i32, w: ref/i32")]
    public void ATypeWithoutAPlaceIsItself(string parameter)
    {
        var (c, body) = Built(Declarations + $"func f({parameter}) -> i32 => 1\n");
        Assert.Same(body.Locals[1].Type, c.Types.Numbered(body.Locals[1].Type!));
    }

    [Fact]
    public void ATypePastTheBoundIsNotNumbered()
    {
        var (c, body) = Built("func f(v: ref/i32) -> i32 => 1\n");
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
        var (c, body) = Built("func f(v: ref/i32) -> i32 => 1\n");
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
        var (c, body) = Built("func f(v: ref/i32, w: ref/i32) -> i32\n    let g = (func [v] () -> i32 => v@follow, w)\n    return 1\n");
        var type = body.Locals.ToArray().First(static x => x.Type is { Kind: BoundTypeKind.Tuple, Components: [{ Kind: BoundTypeKind.Closure }, ..] }).Type!;
        Assert.Equal("#0 #1", Positions(c.Types, c.Types.Numbered(type)));
        Assert.Equal("v", Positions(c.Types, c.Types.ClosureEnvironment(c.Types.Numbered(type).Components[0])!));
    }

    // The Type arguments of the instance that closed a Closure, which its captures' Types name as its body sees them (`environment`), are numbered
    // by the positions at which its captures have them, whatever is captured before, and its Origins are kept there; an argument that no capture has is
    // kept too.
    [Theory]
    [InlineData("x: T", "x@move", "#3", "#3")]
    [InlineData("x: T, y: ref/i32", "x@move, y", "#3 #4", "#3 w")]
    [InlineData("x: T, y: ref/i32", "y, x@move", "#3 #4", "w #4")]
    [InlineData("x: T, y: ref/i32", "y", "#3 #4", "w")]
    [InlineData("x: (T, T)", "x@move", "#3", "#3")]
    public void AClosuresInstanceIsNumbered(string parameters, string captures, string positions, string environment)
    {
        var (c, body) = Built("func f(v: ref/i32, w: ref/i32) -> i32 => make" + (parameters.Contains("(T", StringComparison.Ordinal) ? "((v, v))" : parameters.Contains('y') ? "(v, y: w)" : "(v)") +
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
    [InlineData("func f<T is Owned>(v: T) -> i32\n    return 1\n", false)]
    [InlineData("func f<T is Copy>(v: T) -> i32\n    return 1\n", true)]
    [InlineData("func f<T is PrimitiveInteger>(v: T) -> i32\n    return 1\n", false)]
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
        var (c, body) = Built(Declarations + "func f<T>(v: Pair<ref/T, Cell<ref/i32>>) -> i32\n    return 1\nfunc u(v: Pair<ref/string, Cell<ref/i32>>) => _ = f(v@move)\n");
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
    // `static`, which outlives all), a projection's Origin argument, which stays where the projection alone is Owned, for that has no content and gives its root's nothing, and a Type that a clause names
    // in a part's place, which is the part's form. What a Field's signature alone names is a place too. A content is named by its root, `K.Kept{a}` by `K`, and a Type parameter
    // that a clause gives a form is one more name of what stands there, `T` of `a`.
    [Theory]
    [InlineData("(b: ref/ref/i32)", "", "b b';  | b'>b")]
    [InlineData("(a: ref/i32, b: ref/i32) -> ref{b}/ref{a}/i32", "", "a; b; b a | a>b")]
    [InlineData("(a: ref/i32, b: ref/i32) -> ref{a and b}/i32", "", "a; b; a and b | a>a and b b>a and b")]
    [InlineData("(a: ref/i32, b: ref/i32)", "", "a; b;  | ")]
    [InlineData("(a: ref/i32, b: ref/i32)", "a outlives b", "a; b;  | a>b")]
    [InlineData("<T is Mark<ref{b}/ref{a}/bool>>(m: T, a: ref/i32, b: ref/i32)", "", "T; a; b;  | a>b")]
    [InlineData("<T>(v: T, b: ref/i32)", "", "T; b;  | ")]
    [InlineData("<T>(a: ref/T)", "", "a T;  | T>a")]
    [InlineData("<T is Owned>(v: T, b: ref/i32)", "", "T; b;  | T>b")]
    [InlineData("<K is Lens>(a: uniq/K, b: ref/i32) -> K.Kept{a}", "K.Kept{a} is Owned", "a K; b; K a | K>a")]
    [InlineData("<T is Owned>(v: T, b: ref/i32, d: ref/i32)", "b outlives static", "T; b; d;  | T>b T>d b>T b>d")]
    [InlineData("<K is Lens>(a: ref/i32) -> K.Kept{a}", "", "a; K a | ")]
    [InlineData("<T is ref{a}/i32> {origin a} (m: Option<T>, b: ref/ref{a}/i32)", "", "a; b a;  | a>b a>T T>a T>b")]
    [InlineData("(v: ref{static}/i32, b: ref/ref/i32)", "", "static; b b';  | static>b static>b' b'>b")]
    [InlineData(" {origin k} (h: Handler<ref{k}/i32>, a: ref/i32, b: ref/i32)", "a outlives k\n    k outlives b", "k; a; b;  | k>b a>k a>b")]
    public void ADeclarationsContractRelatesItsOrigins(string signature, string clause, string graph)
    {
        var (c, body) = Built($"{Declarations}contract Mark<E>\nfunc f{signature}\n{(clause.Length == 0 ? string.Empty : $"    {clause}\n")}    $abort(\"x\")\n");
        Assert.Equal(graph, Graph(c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, [])));
    }

    // The same as a call instantiates it: a node is a place of the call's Subst, so two arguments with one Origin have two, and so have two places of one argument, `(v, v)`
    // (PLAN G3471), an argument that the signature names twice has one, a projection of an argument names the argument's place, and one at `static` is `static`, whatever
    // another call of the callee has there. What the conformance that proves a Constraint of the callee relates is one (8.6.1;
    // the owner's O-1214 (A)): `Mk<Y>{c}` is `Mark<ref{c}/Y>` where Y outlives c, which relates what the call asks there too, `ref{w}/T` (O-1258 (A)). What its declaration writes with one name is one
    // place (15.6.4): `c` and `w`, and Y and T, of `Mn`'s Y and T alone, though no requirement of `Mark` gives the one to the other. A projection that has a form names the form's place: no other Origin of its Contract reference comes there. One that has none
    // is the content of its root: `I.Item` is `I`.
    [Theory]
    [InlineData("func g<T>(x: T) -> T => x@move\n", "(v: Option<Zp<ref/i32>>)", "g(v@move)", "#0 #1; #0 #1 | #1>#0")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", " {origin a} (v: ref{a}/i32, w: ref{a}/i32)", "g(v, w)", "#0; #1;  | ")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref{static}/i32, w: ref/i32)", "g(v, w)", "static; #1;  | static>#1")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref/i32, w: ref/i32)", "g((v, v), w)", "#0 #1; #2;  | ")]
    [InlineData("func g<T>(x: T, d: uniq/Array<T>) => ()\n", " {origin a} (v: ref{a}/i32, w: uniq/Array<ref{a}/i32>)", "g(v, w)", "#0; d #0;  | #0>d")]
    [InlineData("func g<I is Src>(x: I) -> I.Item\n    $abort(\"x\")\n", "(v: Bag)", "g(v@move)", "#0; #0 | ")]
    [InlineData("func g<T, K is Mark<ref{w}/T>>(k: K, b: T, w: ref/bool)\n    $abort(\"x\")\n", " {origin a} (k: Mk<ref{a}/i32>{b}, b: ref{a}/i32, d: ref{b}/bool)", "g(k, b, d)", "#1 #2; #0; w;  | #1>w #2>#1 #2>#0 #2>w #0>#1 #0>#2 #0>w w>#1")]
    [InlineData("struct Mn<Y> {origin c}\n    Self is Copy\n    Self is Mark<Y>\n    public init() => ()\nfunc g<T, K is Mark<T>>(k: K, b: T)\n    $abort(\"x\")\n", " {origin a} (k: Mn<ref{a}/i32>{b}, b: ref{a}/i32)", "g(k, b)", "#1 #2; #0;  | #2>#0 #0>#2")]
    [InlineData("struct Q<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n    public func g(self: uniq/Self, x: T, b: ref/i32) => ()\n", " {origin a} (q: uniq/Q<ref{a}/i32>, v: ref{a}/i32)", "q.g(v, v)", "self #0; #0; b;  | #0>self")]
    [InlineData("contract R\n    associate Item\n    func g(self: ref/Self) -> ref{self}/Self.Item\n", "<I is R>(q: ref/I)", "_ = q.g()", "self I; self I | I>self")]
    [InlineData("contract Tg<A, B>\n    associate E\nstruct Wd<A, B>\n    Self is Tg<A, B>\n    associate E is B\nfunc g<V is Tg<P, Q>, P, Q>(h: V, o: uniq/Q, x: P)\n    V.E is Q\n    $abort(\"x\")\n", " {origin a, origin b} (w: Wd<ref{a}/i32, ref{b}/i32>, o: uniq/ref{b}/i32, x: ref{a}/i32)", "g(w@move, o@move, x)", "#0 #1; o #3; #2;  | #0>#2 #1>o #1>#3 #3>#1 #3>o #2>#0")]
    [InlineData("contract Tg<A, B>\n    associate E\nstruct Wd<A, B>\n    Self is Tg<A, B>\n    associate E is A\nfunc g<V is Tg<P, Q>, P, Q>(h: V, o: uniq/V.(Tg<P, Q>).E, x: P, q: Q)\n    V.E is P\n    $abort(\"x\")\n", " {origin a, origin b} (w: Wd<ref{a}/i32, ref{b}/i32>, o: uniq/ref{a}/i32, x: ref{a}/i32, y: ref{b}/i32)", "g(w@move, o@move, x, y)", "#0 #1; o #0; #2; #3;  | #0>o #0>#2 #0>Wd<ref/i32, ref/i32>.E #1>#3 #2>#0 #2>o #2>Wd<ref/i32, ref/i32>.E #3>#1 Wd<ref/i32, ref/i32>.E>#0 Wd<ref/i32, ref/i32>.E>o Wd<ref/i32, ref/i32>.E>#2")]
    public void ACallsContractRelatesItsPlaces(string callee, string signature, string call, string graph)
    {
        var (c, body) = Built($"{Declarations}{Instances}{callee}func f{signature}\n    {call}\n");
        var bound = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(static x => x.CallOf()?.Target.Name == "g").CallOf()!;
        Assert.Equal(graph, Graph(c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, [])));
    }

    // A callable value's graph: a Closure's environment and the fixed Origins of its signature are above its call receiver, input 0, as a borrow
    // over the Closure asks (SPEC 15.6.1); a Function value's nodes are its signature's.
    [Theory]
    [InlineData("(a: ref/i32, b: ref/i32)\n    let h = func [a] (x: ref{b}/i32, y: ref/i32) -> ref{b}/i32 => x", "Projection a; b; y; b | a>Projection b>Projection")]
    [InlineData("(h: (ref{b}/ref{a}/i32, ref{b}/i32) -> ref{a}/i32, a: ref/i32, b: ref/i32)", "b a; b; a | a>b")]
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
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", " {origin a} (v: uniq/ref{a}/i32, w: uniq/ref{a}/i32)", "g(v, w)", "0.1>1.1 1.1>0.1")]
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", " {origin b, origin a} (v: uniq/uniq{b}/ref{a}/i32, w: uniq/uniq{b}/ref{a}/i32)", "g(v, w)", "0.1>1.1 0.2>0.1 0.2>1.1 0.2>1.2 1.1>0.1 1.2>0.1 1.2>0.2 1.2>1.1")]
    [InlineData("func g<T> {origin r} (a: uniq{r}/T, b: uniq{r}/T) -> uniq{r}/T => $abort(\"x\")\n", " {origin c, origin a} (v: uniq{c}/ref{a}/i32, w: uniq{c}/ref{a}/i32)", "_ = g(v, w)", "0.1>1.1 0.1>r.1 1.1>0.1 1.1>r.1 r.1>0.1 r.1>1.1")]
    [InlineData("struct W<T> {origin w}\n    public var t: uniq{w}/Array<T>\n    public init(t: uniq{w}/Array<T>) => self.t = t\nfunc g<T>(t: uniq/Array<T>) -> W<T>{t} => W.init(t)\n", "(v: uniq/Array<ref/i32>)", "_ = g(v)", "0.1>r.1 r.1>0.1")]
    [InlineData("struct W<T> {origin w}\n    public var t: uniq{w}/Array<T>\n    public init(t: uniq{w}/Array<T>) => self.t = t\n    public func g(self: uniq/Self) -> Option<uniq{self.w}/T> => .None\n", "(v: uniq/W<ref/i32>)", "_ = v.g()", "0.2>0.1 0.2>r.1 r.1>0.1 r.1>0.2")]
    [InlineData("struct Q<T>\n    public var item: Array<T>\n    public init() => self.item = []\n    public func g(self: uniq/Self, x: T) => ()\n", " {origin b, origin a} (q: uniq/Q<uniq{b}/ref{a}/i32>, v: uniq{b}/ref{a}/i32)", "q.g(v)", "0.2>0.1 0.2>1.1 1.1>0.1 1.1>0.2")]
    [InlineData("", " {origin b, origin a} (v: uniq/Array<uniq{b}/ref{a}/i32>, w: uniq{b}/ref{a}/i32)", "v.append(w@move)", "0.2>0.1 0.2>1.1 1.1>0.1 1.1>0.2")]
    [InlineData("", "(v: uniq/Array<ref/i32>)", "_ = v.iterateUniq()", "0.1>r.1 r.1>0.1")]
    [InlineData("func g<T>(t: (uniq/T, uniq/T)) => ()\n", " {origin a} (v: uniq/ref{a}/i32, w: uniq/ref{a}/i32)", "g((v, w))", "0.1>0.1")]
    [InlineData("func g<T>(a: uniq/T) -> (uniq{a}/T, uniq{a}/T) => $abort(\"x\")\n", "(v: uniq/ref/i32)", "_ = g(v)", "0.1>r.1 r.1>0.1 r.1>r.1")]
    [InlineData("func g<T>(out: uniq/Array<T>, x: T) => ()\n", " {origin a} (v: uniq/Array<ref{a}/i32>, w: ref{a}/i32)", "g(v, w)", "")]
    [InlineData("func g<T> {origin r} (a: uniq{r}/Array<T>, b: uniq/Array<T>, n: ref{r}/i32) -> ref{r}/i32 => n\n", " {origin c, origin a} (v: uniq{c}/Array<ref{a}/i32>, w: uniq/Array<ref{a}/i32>, n: ref{c}/i32)", "_ = g(v, w, n)", "0.1>1.1 1.1>0.1")]
    [InlineData("func g<T>(a: uniq/Array<T>, b: ref/uniq/Array<T>) => ()\n", " {origin a} (v: uniq/Array<ref{a}/i32>, w: ref/uniq/Array<ref{a}/i32>)", "g(v, w)", "1.2>0.1")]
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
    [InlineData("func g<T> {origin r} (to: uniq/ref{r}/T, from: ref{r}/T) => to@follow = from\n", " {origin b, origin a} (v: uniq/ref{b}/ref{a}/i32, w: ref{b}/ref{a}/i32)", "g(v, w)", "-++; --; ")]
    [InlineData("struct Hold<X>\n    public var at: X\n    public init(at: X) => self.at = at@move\n    public func g(self: uniq/Self, v: X) => self.at = v@move\n", " {origin b, origin a} (h: uniq/Hold<ref{b}/ref{a}/i32>, v: ref{b}/ref{a}/i32)", "h.g(v)", "-++; --; ")]
    [InlineData("func g<T>(a: ref/T, b: uniq/T, c: T) -> ref{a}/i32 => $abort(\"x\")\n", " {origin b, origin a} (v: ref/uniq{b}/ref{a}/i32, w: uniq/uniq{b}/ref{a}/i32, x: uniq{b}/ref{a}/i32)", "_ = g(v, w, x@move)", "---; -++; -+; +")]
    [InlineData("func g<T>(a: ref/T, b: T) => ()\n", "<U>(v: ref/U, w: U)", "g(v, w@move)", "--; +; ")]
    [InlineData("contract Look<K>\n    func g(self: ref/Self, key: K) -> bool\n", "<S is Look<ref{x}/i32>>(s: ref/S, x: ref/i32)", "_ = s.g(x)", "--; -; ")]
    [InlineData("contract Keep<K>\n    func g(self: uniq/Self, key: K) -> ()\n", "<S is Keep<ref{x}/i32>>(s: uniq/S, x: ref/i32)", "s.g(x)", "-+; -; ")]
    [InlineData("struct Handler<X>\n    let show: (uniq/X) -> ()\nfunc g<X>(h: ref/Handler<X>, v: X) -> Handler<X> => $abort(\"x\")\n", " {origin a} (h: ref/Handler<ref{a}/i32>, v: ref{a}/i32)", "_ = g(h, v)", "--; -; +")]
    [InlineData("struct Handler<X>\n    let show: (ref/X) -> ref/X\nfunc g<X>(h: ref/Handler<X>, v: X) -> Handler<X> => $abort(\"x\")\n", " {origin a} (h: ref/Handler<ref{a}/i32>, v: ref{a}/i32)", "_ = g(h, v)", "-+; -; +")]
    [InlineData("struct Bare<T>\n    let p: raw/T\nfunc g<T>(b: ref/Bare<T>, v: ref/T) => ()\n", " {origin b, origin a} (k: ref{b}/Bare<ref{a}/i32>, v: ref{b}/ref{a}/i32)", "g(k, v)", "--; --; ")]
    [InlineData("", " {origin b, origin a} (p: raw/uniq{b}/ref{a}/i32, v: uniq{b}/ref{a}/i32)", "unsafe => Raw.initialize(p, v@move)", "; -+; ")]
    public void ACallLeavesALoanAtAnExit(string callee, string signature, string call, string exits)
    {
        var (c, body) = Built($"{callee}func f{signature}\n    {call}\n");
        var bound = KotoTree.Walk(body.Key.Decl!.Declaration).OfType<InvocationKoto>().Select(static x => x.CallOf()).First(static x => x is not null)!;
        var flow = c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, []);
        Assert.Equal(exits, string.Join("; ", Enumerable.Range(0, flow.Inputs).Append(ContractFlow.Result).Select(
            input => string.Concat(Enumerable.Range(0, flow.Nodes(input).Length).Select(position => flow.Exit(input, position) ? "+" : "-")))));
    }

    // SPEC 15.6.4 (PLAN G3008), stage 2: a callable that the contract hands its body is one more call. No requirement is
    // read: at a Self that is known what its conformance writes with one name is one place in stage 1 already (`Cell{c}` is `Mark<ref{c}/i32>`, asked for `Mark<T>`); at an
    // abstract Self it is a group, below a shared receiver too: a body may give back what an earlier call gave S. A requirement whose scope hands
    // itself ends; an Item, a Closure and a Function value (PLAN G2484) have their own rows; one that relates nothing adds nothing; an Origin that only handed signatures name
    // joins two of them; a name that a Closure has of the bodies around it, `a` in four rows, is no node: each entry of the Closure's own row is asked at
    // it by the body that has the name (SPEC 15.6.5, DECISIONS R7-M815); a Type that an argument reaches hands what its `drop` relates: Late has none, so nothing that
    // `g` runs puts one Field into the other; that of Gone may.
    [Theory]
    [InlineData("func g<T, K is Mark<T>>(k: uniq/K, b: T)\n    $abort(\"x\")\n", " {origin a} (k: uniq/Cell{a}, b: ref{a}/i32)", "g(k, b)", "#1>k #1>#0 #0>k #0>#1 | #1>k #1>#0 #0>k #0>#1")]
    [InlineData("func g<T, K is Mark<T>>(k: ref/K, b: T)\n    $abort(\"x\")\n", " {origin a} (k: ref/Cell{a}, b: ref{a}/i32)", "g(k, b)", "#1>k #1>#0 #0>k #0>#1 | #1>k #1>#0 #0>k #0>#1")]
    [InlineData("func g<T, K is Mark<T>>(k: uniq/K, b: T)\n    $abort(\"x\")\n", "<J is Mark<S>, S>(k: uniq/J, b: S)", "g(k, b@move)", "J>k | J>k {J S}")]
    [InlineData("contract Look<K>\n    func g(self: ref/Self, key: K) -> bool\n", "<S is Look<ref{x}/i32>>(s: ref/S, x: ref/i32)", "_ = s.g(x)", "S>self | S>self {S #1}")]
    [InlineData("func g<T, U, F is Callable<(T) -> U>>(f: F, b: T) -> U\n    return f(b@move)\n", " {origin a} (h: (ref{a}/i32) -> ref{a}/i32, b: ref{a}/i32)", "_ = g(h@move, b)", " | #0>#1")]
    [InlineData("func g<T, U, F is Callable<(T) -> U>>(f: F, b: T) -> U\n    return f(b@move)\n", "(a: ref/i32)\n    let h = func [] (z: ref{a}/i32) -> ref{a}/i32 => z", "_ = g(h@move, a)", " | #0>#1")]
    [InlineData("func g<F is Callable<(A) -> C>, H is Callable<(C) -> B>, A, B, C>(f: F, h: H, a: A) -> B\n    return h(f(a@move))\n", "(a: ref/i32)\n    let h = func [] (z: ref{a}/i32) -> ref{a}/i32 => z\n    let k = func [] (z: ref{a}/i32) -> ref{a}/i32 => z", "_ = g(h@move, k@move, a)", " | #0>#1 #0>#2 #2>#1")]
    [InlineData("func g<T, F is Callable<uniq, (uniq/T) -> ()>>(xs: uniq/T, f: F)\n    $abort(\"x\")\n", " {origin a} (n: uniq/i32, v: uniq/ref{a}/i32)\n    let h = func [n@move] (x: uniq/ref{a}/i32) => n@follow += 1", "g(v, h@move)", "#0>xs | #0>xs")]
    [InlineData("func g<F is Callable<uniq, (T) -> i32>, T>(h: uniq/F, v: T)\n    let n = h(v@move)\n", "(a: ref/i32, v: ref/i32)\n    v outlives a\n    var last: ref{a}/i32 = a\n    var h = func [var last] (value: ref{a}/i32) -> i32\n        let old = last@follow\n        last = value\n        return old", "g(h@uniq, v)", "#0>h | #0>h #1>h #1>#0")]
    [InlineData("func g<T>(t: T) => ()\n", " {origin a} (l: Late<Cell{a}, ref{a}/i32>)", "g(l@move)", " | ")]
    [InlineData("func g<T>(t: T) => ()\n", "<J is Mark<S>, S>(l: Late<J, S>)", "g(l@move)", " | ")]
    [InlineData("struct Gone<V is Mark<W>, W>\n    public var v: V\n    public var w: Option<W>\n    public init(v: V, w: W)\n        self.v = v@move\n        self.w = .Some(w@move)\n    drop\n        match self.w@exchange(.None)\n            .Some(let x) => self.v.put(x@move)\n            .None => ()\nfunc g<T>(t: T) => ()\n", " {origin a} (l: Gone<Cell{a}, ref{a}/i32>)", "g(l@move)", " | #0>#1 #1>#0")]
    [InlineData("struct Gone<V is Mark<W>, W>\n    public var v: V\n    public var w: Option<W>\n    public init(v: V, w: W)\n        self.v = v@move\n        self.w = .Some(w@move)\n    drop\n        match self.w@exchange(.None)\n            .Some(let x) => self.v.put(x@move)\n            .None => ()\nfunc g<T>(t: T) => ()\n", "<J is Mark<S>, S>(l: Gone<J, S>)", "g(l@move)", " |  {J S}")]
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
    [InlineData(" {origin s} (x: ref/ref{s}/i32, k: ref{s}/i32) -> ref{x}/i32 => k", "ref{a}/i32", "#0>q | #0>q #1>q #1>#0")]
    [InlineData(" {origin s} (x: ref/((ref{s}/i32, ref/i32)), k: ref{s}/i32) -> ref{x}/i32 => k", "(ref{a}/i32, ref/i32)", "#0>q #1>q | #0>q #1>q #2>q")]
    [InlineData("(x: ref/ref/i32, k: ref/i32) -> ref{x}/i32 => x@follow", "ref{a}/i32", "#0>q | #0>q")]
    public void WhatAHandedCallableGivesAtAChosenOriginComesToWhatTheBodyMayChoose(string key, string part, string row)
    {
        const string callee = "func g<F is Callable<(ref/T, U) -> ref/i32>, T, U>(q: ref/T, u: U, f: ref/F) -> ref{q}/i32\n    return f(q, u@move)\n";
        var (c, body) = Built($"func key{key}\n{callee}func f {{origin a}} (t: ref/{part}, u: ref/i32)\n    u outlives a\n    _ = g(t, u, key)\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(row, $"{Edges(flow, (from, to) => Way(flow, from, to))} | {Edges(flow, stage.Edge)}{Groups(flow, stage.Unseen)}");
    }

    // SPEC 15.6.4, 8.8.2, 8.9.2: what runs for a requirement at a known Self may call what the premises of its conformance's scope state, which the
    // requirement does not: here to give what a Closure captured, #0, in its result, the last. The names of such a premise are a group, by which #0 comes to an argument where the asking body lets it, and the numbers of
    // one argument are one place by the conformance itself, which stage 1 says (each but the last is behind a `ref` alone in `g`, so nothing comes there). The premises are a condition of the path, of a base's path or of
    // the evidence that a condition rests on. One member serves every path, so it calls what each of them states, also by another Contract that has the
    // requirement (Left), and nothing where one of two states no callable.
    [Theory]
    [InlineData("struct W<F, R>\n    Self is Src<R> when F is " + Gives + Holder, "W.init(h@move, n)", " {#0 #1}")]
    [InlineData(
        "open struct B<E, G>\n    Self is Src<E> when G is Callable<ref, () -> E>\n    public init() => ()\n    public func get(self: ref/Self) -> E\n        $abort(\"x\")\n" +
        "struct W<F, R>: B<R, F>\n    public var f: F\n    public init(f: F, n: Option<R>): base() => self.f = f@move\n",
        "W.init(h@move, n)",
        " {#0 #1}")]
    [InlineData("struct V<F, R>\n    Self is Src<R> when F is " + Gives + Holder + "struct W<F, R>\n    Self is Src<R> when F is Src<R>\n" + Holder, "W.init(V.init(h@move, n), n)", " {#0 #1}")]
    [InlineData("struct W<F, R>\n    Self is Left<R> when F is " + Gives + "    Self is Right<R> when F is " + Gives + Holder, "W.init(h@move, n)", " {#0 #1} {#1 #2} {#0 #2}")]
    [InlineData("struct V<F, R>\n    Self is Left<R> when F is " + Gives + Holder + "struct W<F, R>\n    Self is Left<R> when F is Src<R>\n    Self is Right<R> when F is Left<R>\n" + Holder, "W.init(V.init(h@move, n), n)", " {#0 #1} {#1 #2} {#1 #3} {#2 #3} {#0 #2} {#0 #3}")]
    [InlineData("struct W<F, R>\n    Self is Left<R> when F is " + Gives + "    Self is Right<R>\n" + Holder, "W.init(h@move, n)", "")]
    public void WhatRunsMayCallWhatItsConformanceStates(string declarations, string made, string edges)
    {
        var (c, body) = Built($"contract Src<R>\n    func get(self: ref/Self) -> R\ncontract Left<R>: Src<R>\ncontract Right<R>: Src<R>\n{declarations}func g<S is Src<R>, R>(s: ref/S, n: Option<R>) -> R\n    return s.get()\n" +
            $"func f {{origin a}} (y: ref/i32, n: Option<ref{{a}}/i32>)\n    y outlives a\n    let h = func [y] () -> ref{{a}}/i32 => y\n    let w = {made}\n    _ = g(w@ref, n)\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(edges, Edges(flow, (from, to) => stage.Edge(from, to) && !Way(flow, from, to)) + Groups(flow, stage.Unseen));
    }

    // SPEC 15.6: a Loan that enters at a meet at which a declared Type stores a part enters each slot that the part stands at: where the Type is in
    // an exit, in the result or in a callable that is handed over, at any depth, and where the instance alone makes the part such a borrow. What
    // stands at one slot enters no other one, and the meet of a signature has a place of its own. A place is
    // its node's number.
    [Theory]
    [InlineData(" {origin qM, origin qN} (t: uniq/Meet{m: qM, n: qN}, v: ref{qM and qN}/i32)", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("<s/T> {origin qM, origin qN} (t: s/Meet{m: qM, n: qN}, v: ref{qM and qN}/i32)", "s is ref or uniq", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData(" {origin a, origin b} (x: ref{a}/i32, y: ref{b}/i32, v: ref{a and b}/i32) -> Meet{m: a, n: b}", "", "0; 1; 2; 0 1 | 0>2 1>2 2>0 2>1")]
    [InlineData("(t: uniq/Meet, v: ref/i32)", "v outlives (t.m and t.n)", "0 1 2; 4;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2 4>0 4>1 4>2 4>3")]
    [InlineData(" {origin q} (t: uniq/Meet{m: q}, v: ref{q}/i32)", "", "0 1 2; 1;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData(" {origin qM, origin qN} (t: ref/Meet{m: qM, n: qN}, v: ref{qM and qN}/i32)", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0")]
    [InlineData(" {origin a, origin b} (x: uniq/Array<ref{a}/i32>, y: uniq/Array<ref{b}/i32>) -> ref{a and b}/i32", "", "0 1; 2 3; 4 | 1>0 1>4 3>2 3>4")]
    [InlineData(" {origin qX, origin qY} (t: uniq/Nest{x: qX, y: qY}, v: ref{qX and qY}/i32)", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData(" {origin qX, origin qY, origin qO} (t: uniq/Deep{x: qX, y: qY, o: qO}, v: ref{qX and qY and qO}/i32)", "", "0 1 2 3; 5;  | 1>0 1>4 1>5 2>0 2>4 2>5 3>0 3>5 4>0 4>1 4>2 4>5 5>0 5>1 5>2 5>3 5>4")]
    [InlineData(" {origin qX, origin qY} (t: uniq/Deep{x: qX, y: qY}, v: ref{qX and qY}/i32)", "", "0 1 2 3; 4;  | 1>0 1>4 1>5 2>0 2>4 2>5 3>0 3>5 4>0 4>1 4>2 4>5 5>0 5>1 5>2 5>3 5>4")]
    [InlineData(" {origin a, origin b, origin k} (h: (Meet{m: a, n: b}, uniq/ref{k}/i32) -> (), x: ref{a}/i32, y: ref{b}/i32, v: ref{a and b}/i32, o: uniq/ref{k}/i32)", "", "; 0; 1; 2; 3 4;  | 0>2 1>2 2>0 2>1 4>3 {a b k}")]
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
    [InlineData("func g<I is Src>(s: ref/I, v: I.Item) -> Box<I>\n    return Box<I>.init(v@move)\n", " {origin qA, origin qB} (z: ref/Zp{a: qA, b: qB}, v: ref{qA and qB}/i32)", "_ = g(z, v)", "s #0 #1; #0 and #1; #0 #1 #0 and #1 | #0>s #0>#0 and #1 #1>s #1>#0 and #1 #0 and #1>s")]
    [InlineData("func g<I is Src>(s: ref/I, v: I.Item) -> Two<I, I.Item>\n    return Two<I, I.Item>.init(v@move)\n", " {origin qA, origin qB} (z: ref/Zp{a: qA, b: qB}, v: ref{qA and qB}/i32)", "_ = g(z, v)", "s #0 #1; #0 and #1; #0 #1 #0 and #1 | #0>s #0>#0 and #1 #1>s #1>#0 and #1 #0 and #1>s")] // The twin of the row above: the item as a Type argument.
    [InlineData("func put {origin qM, origin qN} (t: uniq/Meet{m: qM, n: qN}, v: ref{qM and qN}/i32) => ()\nfunc g<F is Callable<(uniq/T, U) -> ()>, T, U>(f: F, t: uniq/T, v: U)\n    f(t, v@move)\n", " {origin qM2, origin qN2} (t: uniq/Meet{m: qM2, n: qN2}, v: ref{qM2 and qN2}/i32)", "g(put, t, v)", "; t #0 #1; #2;  | #0>t #0>#0 and #1 #1>t #1>#0 and #1 #0 and #1>t #0 and #1>#0 #0 and #1>#1 #2>t #2>#0 #2>#1 #2>#0 and #1")]
    [InlineData("func g<F is Callable<uniq, (A) -> Option<A>>, A>(h: uniq/F, a: A) -> Option<A>\n    return h(a@move)\n", "(a: ref/i32, b: ref/i32)\n    var last: Option<ref{a and b}/i32> = .None\n    var h = func [var last] (z: ref{a and b}/i32) -> Option<ref{a and b}/i32>\n        let old = last\n        last = .Some(z)\n        return old", "_ = g(h@uniq, a)", "h #0; #1; #1 | #0>h #0>#1 #1>h #1>#0")]
    [InlineData("func take {origin k} (t: Meet, o: uniq/ref{k}/i32)\n    t.m outlives k\n    t.n outlives k\n    o@follow = t.r\nfunc g<F is Callable<(Meet{m: t.m, n: t.n}, uniq/K) -> ()>, K>(h: F, t: Meet, v: ref{t.m and t.n}/i32, o: uniq/K)\n    $abort(\"x\")\n", " {origin k} (t: Meet, v: ref{t.m and t.n}/i32, o: uniq/ref{k}/i32)\n    t.m outlives k\n    t.n outlives k", "g(take, t@move, v, o)", "; t.m t.n; t.m and t.n; o #0;  | t.m>t.m and t.n t.m>o t.m>#0 t.n>t.m and t.n t.n>o t.n>#0 t.m and t.n>t.m t.m and t.n>t.n t.m and t.n>o t.m and t.n>#0 #0>o")]
    [InlineData("", "(t: uniq/Meet, v: ref{t.m and t.n}/i32)", "func g(k: uniq/Meet, w: ref{k.m and k.n}/i32) => ()\n    g(t, v)", "k k.m k.n; k.m and k.n;  | k.m>k k.m>k.m and k.n k.n>k k.n>k.m and k.n k.m and k.n>k k.m and k.n>k.m k.m and k.n>k.n")] // A nested function, whose body names the same meet.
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
                "func g<T, K is C0<T>>(k: uniq/K, b: T)\n    $abort(\"x\")\nfunc f {origin a} (k: uniq/Tab{a}, b: ref{a}/i32)\n    g(k, b)\n");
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
            Assert.StartsWith("#1>k #1>#0 #0>k #0>#1", rows, StringComparison.Ordinal); // Tab's conformance writes one name for what it holds and for E (SPEC 15.6.4), whatever the requirements are given.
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

    // SPEC 15.6.5: what a body nested in `f` may move between the Origins `b`, `c` and `d` of `f`'s inputs: by its flows, what it calls and what it
    // destroys. A callable that it converts, or whose Type it changes, moves nothing by that: a call of the value is an entry of its own; nor does anything stand at a name that only a Type argument of a call has (`held`).
    // Each call is one of its own, so what a function is given at one of them does not come out of another. Bodies that call each other have one answer, whichever is asked first. A callable
    // that the body does not see, or that it hands on or is given back, makes an entry, which `f` decides, here printed with the names that lead to it and from it. `-` is a Closure.
    [Theory]
    [InlineData("pass", "    func pass(x: ref{b}/i32) -> ref{c}/i32 => x\n    _ = pass(b)\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, y: ref{c}/i32) -> ref{c}/i32 => y\n    _ = pass(b, c)\n", "")]
    [InlineData("-", "    let g = func [b] () -> ref{c}/i32 => b\n    _ = g()\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, out: uniq/ref{c}/i32)\n        let l = Later.init(out@move, x)\n    var r: ref{c}/i32 = c\n    pass(b, r@uniq)\n", "b>c")]
    [InlineData("walk", "    func walk(m: i32, x: ref{b}/i32) -> ref{c}/i32\n        if m == 0\n            return x\n        return walk(m - 1, x)\n    _ = walk(n, b)\n", "b>c")]
    [InlineData("even odd", "    func even(m: i32, x: ref{b}/i32) -> ref{c}/i32\n        if m == 0\n            return x\n        return odd(m - 1, x)\n    func odd(m: i32, x: ref{b}/i32) -> ref{c}/i32 => even(m - 1, x)\n    _ = odd(n, b)\n", "b>c; b>c")]
    [InlineData("odd even", "    func even(m: i32, x: ref{b}/i32) -> ref{c}/i32\n        if m == 0\n            return x\n        return odd(m - 1, x)\n    func odd(m: i32, x: ref{b}/i32) -> ref{c}/i32 => even(m - 1, x)\n    _ = odd(n, b)\n", "b>c; b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32) -> ref{c}/i32\n        let g: (ref{b}/i32) -> ref{c}/i32 = func (y: ref{b}/i32) -> ref{c}/i32 => y\n        return g(x)\n    _ = pass(b)\n", "b>c {b c}")]
    [InlineData("pass", "    let g: (ref{b}/i32) -> ref{c}/i32 = func (y: ref{b}/i32) -> ref{c}/i32 => y\n    func pass(x: ref{b}/i32, h: ref/((ref{b}/i32) -> ref{c}/i32)) -> ref{c}/i32 => h(x)\n    _ = pass(b, g@ref)\n", "{b c}")]
    [InlineData("mk pass", "    func mk() -> ((ref{b}/i32) -> ref{c}/i32) => same\n    func pass(x: ref{b}/i32, k: ref{c}/i32) -> ref{c}/i32\n        let r = k\n        let h: (ref{b}/i32) -> ref{r}/i32 = mk()\n        return h(x)\n    _ = pass(b, c)\n", "; {b c}")]
    [InlineData("pass", "    func mk() -> Option<(ref{b}/i32) -> ref{c}/i32> => .Some(same)\n    func pass(x: ref{b}/i32, k: ref{d}/i32) -> ref{d}/i32\n        let r = k\n        let o: Option<(ref{b}/i32) -> ref{r}/i32> = mk()\n        return match o@move\n            .Some(let h) => h(x)\n            .None => k\n    _ = pass(b, d)\n", "{b d}")]
    [InlineData("pass", "    func mk() -> ((ref{b}/i32) -> ref{c}/i32) => same\n    func pass(x: ref{b}/i32, k: ref{d}/i32) -> ref{d}/i32\n        let r = k\n        let g = mk()\n        let u: ref/((ref{b}/i32) -> ref{r}/i32) = g@ref\n        return u(x)\n    _ = pass(b, d)\n", "{b d}")]
    [InlineData("fill go", "    var g: Option<(ref{b}/i32) -> ref{c}/i32> = .None\n    func fill(o: uniq/Option<(ref{b}/i32) -> ref{c}/i32>) => o@follow = .Some(same)\n    func go(o: uniq/Option<(ref{b}/i32) -> ref{c}/i32>) => fill(o@follow@uniq)\n    go(g@uniq)\n", "; ")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        show(same(x))\n        return same(z)\n    _ = pass(b, c)\n", "")]
    [InlineData("pass", "    func pass(x: ref{b}/i32) -> ref{c}/i32\n        show(same(x))\n        return same(x)\n    _ = pass(b)\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        let r = x\n        let g: (ref{b}/i32) -> ref{r}/i32 = func (y: ref{b}/i32) -> ref{r}/i32 => y\n        let h = made(r, z)\n        return h(g(x), z)\n    _ = pass(b, c)\n", "{b c}")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        var r = x\n        let h = made(r, z)\n        return h(r, z)\n    _ = pass(b, c)\n", "{b c}")]
    [InlineData("pass", "    func pass(x: ref{b}/i32, z: ref{c}/i32) -> ref{c}/i32\n        let r = x\n        let h = tied(r, z)\n        return h(x, z)\n    _ = pass(b, c)\n", "b>c {b c}")]
    [InlineData("pass", "    func pass(x: ref{b}/i32) => held<ref{c}/i32>(x)\n    pass(b)\n", "")]
    [InlineData("pass", "    func pass(x: ref{b}/i32)\n        let g: (ref{b}/i32) -> () = held<ref{c}/i32>\n        g(x)\n    pass(b)\n", "")]
    public void ANestedBodyFormsRelationsOfTheBodiesAroundIt(string definitions, string body, string formed)
    {
        var (c, f) = Built($"{Nested}func f(b: ref/i32, c: ref/i32, d: ref/i32, n: i32)\n    b outlives c\n    c outlives d\n{body}");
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
            "    func g {origin a, origin b} (x: uniq/ref{a}/i32, y: uniq/ref{b}/i32) -> uniq{x}/ref{b}/i32\n        a outlives b\n" +
            "        return x\n    var one = 1\n    var two = 2\n    var rx = one@ref\n    var ry = two@ref\n    see(g(rx@uniq, ry@uniq)@follow)\n" +
            $"    {written} = 5\n    see({read})\n";
        OriginRelationDiagnosticTest.AssertRecords(written, source, records, null);
    }

    // SPEC 15.6.5, 15.6.4: the same of a call in the nested body. `put`: its premise `a outlives b` fails there, so `s` does not come to `r` inside
    // the callee either. `pick`: its result is at the meet of `x` and `y`, which outlives `z` where both do (15.3.6), so `x` passes nothing, `y` does.
    [Theory]
    [InlineData("put", "x: uniq/ref/i32, y: uniq/ref/i32) => put(x, y)", "var r = p\n    var s = k@ref\n    outer(r@uniq, s@uniq)", "UnprovenOriginRelation_Kd y")]
    [InlineData("pick, the operand that fails", PickBody, "let r = outer(k@ref, p, p)", "UnprovenOriginRelation_Kd pick(x, y)")]
    [InlineData("pick, the other", PickBody, "let r = outer(p, k@ref, p)", "ComparisonLoanConflict_Kd k = 5; UnprovenOriginRelation_Kd pick(x, y)")]
    public void AFailedRelationOfACallInANestedBodyPassesNoLoan(string form, string outer, string calls, string records)
    {
        var source = "func see(p: ref/i32) => ()\nfunc put {origin b, origin a} (x: uniq/ref{b}/i32, y: uniq/ref{a}/i32)\n    a outlives b\n" +
            "    x@follow = y@follow\nfunc pick {origin c} (a: ref{c}/i32, b: ref{c}/i32) -> ref{c}/i32 => a\n" +
            $"func f(p: ref/i32)\n    func outer({outer}\n    var k = 1\n    {calls}\n    k = 5\n    see(r)\n";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 15.6: a nested body that stores a part at a meet of a value's slots, or gives out a value of its own that has the part there, brings what
    // it stores to a slot at which a reader of the part finds it: to each one, also where another value of the body has it at the one's Origin already.
    // `w` is a Loan at `v`; the row is the positions of `t` that it comes to.
    [Theory]
    [InlineData("v outlives (t.x and t.y)", "        var u = Duo.init(t.first, t.second)\n        u.both = w\n        t@follow = u@move\n", "1 2")]
    [InlineData("v outlives (t.x and t.y)", "        show(w)\n        var u = Duo.init(t.first, t.second)\n        u.both = t.first\n        t@follow = u@move\n", "")]
    [InlineData("v outlives (t.x and t.y)", "        t@follow.both = w\n", "1 2")]
    [InlineData("v outlives t.x", "        let other: ref{t.x}/i32 = w\n        show(other)\n        t@follow.both = w\n", "1 2")]
    public void ANestedBodyFormsWhatEntersAtAStoredMeet(string clause, string body, string positions)
    {
        var (c, f) = Built($"{Nested}{Duo}func f(v: ref/i32, t: uniq/Duo)\n    {clause}\n    var g = func [t@move] (w: ref{{v}}/i32)\n{body}    g(v)\n");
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
    [InlineData("(ref{a}/i32, ref{a}/i32, ref{b}/i32)", "(ref{p}/i32, ref{q}/i32, ref{q}/i32)", "a>p a>q b>q")]
    [InlineData("(ref{a}/i32, ref{a}/i32, ref{b}/i32)", "(ref{p}/i32, ref{q}/i32, ref{r}/i32)", "a>p a>q b>r")]
    [InlineData("(ref{a}/i32, ref{b}/i32)", "ref{p}/i32", "a=p b=p")]
    [InlineData("((ref{a}/i32) -> ref{b}/i32, ref{a}/i32, ref{b}/i32)", "((ref{p}/i32) -> ref{q}/i32, ref{q}/i32, ref{p}/i32)", "a<p a>q b>p b>q")]
    public void APositionMeetsEachOneAtItsPlaces(string given, string taken, string pairs)
    {
        var (c, body) = Built($"func f(x: {given}, y: {taken}, a: ref/i32, b: ref/i32, p: ref/i32, q: ref/i32, r: ref/i32) => ()\n");
        Assert.Equal(pairs, Pairs(c, body.Locals[1].Type!, body.Locals[2].Type!).Distinct().Order(StringComparer.Ordinal).Aggregate((a, b) => $"{a} {b}"));
    }

    // A Function part of a Type that has it at 2^26 places is paired at one of them.
    [Fact]
    public void AFunctionPartOfASharedPartIsPairedOnce()
    {
        var (c, body) = Built("func f(x: (ref{a}/i32) -> ref{b}/i32, y: (ref{p}/i32) -> ref{q}/i32, a: ref/i32, b: ref/i32, p: ref/i32, q: ref/i32) => ()\n");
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
        var (c, f) = Built($"{Declarations}{Bases}func f(b: ref/i32, c: ref/i32, d: ref/i32)\n    b outlives c\n" +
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

    // n Origins in a chain, one group: one walk from each, which meets what is below it.
    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(256)]
    public void AGroupIsWalkedOncePerMember(int count)
    {
        var (c, f) = Built($"{Nested}func f(p: ref/i32)\n    var r1 = p\n{string.Concat(Enumerable.Range(2, count - 1).Select(static i => $"    var r{i} = r{i - 1}\n"))}    show(r{count})\n");
        var origins = Judged(c, f, out var site);
        var found = Reached(c, f, origins, site, [.. Enumerable.Range(1, count).Select(static i => $"r{i}")]);
        output.WriteLine($"{count}: {found.Count} pairs, {origins.ReachWalks.Count} walks, {origins.ReachWalks.Nodes} nodes met");
        Assert.Equal((count * (count - 1) / 2, count), (found.Count, origins.ReachWalks.Count));
        Assert.True(origins.ReachWalks.Nodes <= (count + 4) * count, $"{origins.ReachWalks.Nodes} nodes met");
    }

    // SPEC 15.6.4 (PLAN G4445): n projections, each of what the one before gives. The atom of each has two names, the content of T and the one before, so a walk meets each node once, however deep the last one is.
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void AProjectionOfAProjectionHasItsOwnNamesAlone(int count)
    {
        var (c, f) = Built("contract Viewer\n    associate View{origin o}\n    func view(self: ref/Self, x: ref/i32) -> Self.View{x}\nfunc near<s/W>(m: s/W, b: i32) -> ref/i32 => $abort(\"none\")\n" +
            $"func f<T is Viewer and Owned>(t: ref/T, r0: ref/i32)\n{string.Concat(Enumerable.Range(1, count).Select(static i => $"    let r{i} = near(t.view(r{i - 1}), 5)\n"))}");
        var origins = Judged(c, f, out var site);
        var found = Reached(c, f, origins, site, [.. Enumerable.Range(0, count + 1).Select(static i => $"r{i}")]);
        output.WriteLine($"{count}: {found.Count} pairs, {origins.ReachWalks.Count} walks, {origins.ReachWalks.Nodes} nodes met");
        Assert.Equal((count * (count + 1), count + 1), (found.Count, origins.ReachWalks.Count));
        Assert.True(origins.ReachWalks.Nodes <= (count + 2) * (count + 1), $"{origins.ReachWalks.Nodes} nodes met");
    }

    // SPEC 15.6.5 (PLAN G3008): what stage 2 has read of a nested body holds until an edit (MirContracts.Read, TyCtxt.Edits), so what is built after one is
    // what the edited program forms, however often it was built before: after an edit of the body, of a contract that it calls, and of a clause around it,
    // after which its own judgment alone changes, whether `b` may go out at `c` (MirProgram.Failed).
    [Theory]
    [InlineData("body", "c", "b")]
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
            => $"func give(r: ref/i32, s: ref/i32) -> {(place == "callee" ? form : "ref{s}/i32")} => $abort(\"x\")\n" +
                $"func f(b: ref/i32, c: ref/i32, d: ref/i32)\n    {(place == "clause" ? form : "b")} outlives c\n" +
                $"    let g = func [b, c] () -> ref{{c}}/i32 => {place switch { "body" => form, "callee" => "give(b, c)", _ => "b" }}\n    _ = g()\n";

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
        var (c, body) = Built($"{Marks}func g<T, K is Mark<T>>(k: uniq/K, b: T)\n    $abort(\"x\")\nfunc h(b: ref/i32, n: i32) -> ref{{b}}/i32 => b\nfunc f {{origin a}} (k: uniq/Cell{{a}}, b: ref{{a}}/i32)\n    g(k, b)\n    k.put(h(b, 1))\n");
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

    // SPEC 15.6.4: a hidden part of the signature of a callable that the contract hands its body is the content of its root, whatever Origin it names, one that the signature chooses
    // among them: `K.Pl{i}` and `K.Pl{e}` are what `K` holds, so no choice stands for it. The row has what is related to that content, and where the callable `C` may leave a Loan: where what
    // its premise names, C, K and S together, comes to. A second part that does not outlive `q` (the third row) excludes nothing, nor does one that names one Origin twice (the fourth).
    [Theory]
    [InlineData("ref/K.Pl{i}", "p", "ref{q}/K.Pl{e}", "K>k K>q | q")]
    [InlineData("ref/K.Pl{i}", "p", "(ref{q}/K.Pl{static}, ref/K.Pl{e})", "K>k K>q K>p' static>K | q p'")]
    [InlineData("ref/K.Pl{i}, more: ref{p}/K.Ql{i}", "p", "ref{q}/K.Pl{e}", "K>k K>q | q")]
    [InlineData("ref/K.Pr{i, i}", "p", "(ref{q}/K.Pr{e, q}, ref/K.Pr{e, e})", "K>k K>q K>p' | q p'")]
    [InlineData("ref{d}/K.Pr{i, d}", "d", "(ref{q}/K.Pr{e, q}, ref/K.Pr{e, e})", "K>k K>q K>p' | q p'")]
    [InlineData("Box<K.Pl{i}>", "p.d", "Box<K.Pl{e}>{q}", "K>k K>q e>K | q")]
    [InlineData("Two<K.Pl{i}, K.Pl{i}.It>", "p.d", "Two<K.Pl{e}, K.Pl{e}.It>{q}", "K>k K>q e>K | q")]
    public void AHiddenPartOfAHandedSignatureIsTheContentOfItsRoot(string asked, string result, string given, string row)
    {
        var (c, body) = Built(
            "contract Hd\n    associate It\n    func hd(self: ref/Self) -> Self.It\nstruct Box<V is Hd> {origin d}\n    public let at: ref{d}/V.It\n    public init(at: ref{d}/V.It) => self.at = at\n" +
            "struct Two<V, I> {origin d}\n    public let at: ref{d}/I\n    public init(at: ref{d}/I) => self.at = at\n" +
            $"contract Lay\n    associate Pl{{origin a}} is Hd\n    associate Ql{{origin a}}\n    associate Pr{{origin a, origin c}}\ncontract Vw<K is Lay, S>\n    func vw{(result == "d" ? " {origin d} " : string.Empty)}(self: ref/Self, i: ref/i32, p: {asked}, s: S) -> ref{{{result}}}/i32\n" +
            $"func g<C is Vw<K, S>, K is Lay, S>(c: ref/C, k: ref/K, e: ref/i32, p: {given}, q: ref/i32, s: S) -> ref{{q}}/i32\n    return q\n" +
            $"func f<C is Vw<K, S>, K is Lay, S>(c: ref/C, k: ref/K, e: ref/i32, p: {given}, q: ref/i32, s: S)\n    _ = g(c, k, e, p@move, q, s@move)\n");
        var flow = Called(c, body);
        var edges = Edges(flow, (from, to) => (Name(flow, from) == "K" || Name(flow, to) == "K") && Way(flow, from, to));
        var nodes = Enumerable.Range(0, flow.Shown).ToArray();
        var groups = new MirContracts(c.Types).Flow(c.BuildMir(), flow).Unseen.ToArray().Chunk(flow.GroupWords).Where(x => Array.Exists(nodes, y => Name(flow, y) == "C" && InGroup(flow, x, y))).ToArray();
        var into = Array.FindAll(nodes, x => Array.Exists(groups, y => (y[(2 * flow.Words) + (x >> 6)] & (1UL << x)) != 0));
        var leaves = nodes.Where(x => Name(flow, x) is "q" or "p'" && Array.Exists(into, y => y == x || Way(flow, y, x))).Select(x => Name(flow, x));
        Assert.Equal(row, $"{edges} | {string.Join(" ", leaves)}");
    }

    // SPEC 15.3.5, 15.6, 15.6.4 (PLAN G4072): a projection that a Type stores is related as the same part given as a Type argument is, at any depth and whatever Origins it
    // names: both are the content of one root, `K`, so what the Type says of the heads of a row it says of the row too (`held`: what no premise proves, which is nothing).
    [Theory]
    [InlineData("s: Heads<K.Row>{q}, q: ref/i32", "s: Lent<K.Row, K.Row.Head>{q}, q: ref/i32", "K>q", "")]
    [InlineData("s: Deep<K.Row>{q}, q: ref/i32", "s: Lent<K.Row, K.Row.Head>{q}, q: ref/i32", "K>q", "")]
    [InlineData("s: Heads<K.Row>{q}, q: ref/K.Row", "s: Lent<K.Row, K.Row.Head>{q}, q: ref/K.Row", "K>q", "")]
    [InlineData(
        "s: One<K>{a}, t: One<K>{b}, v: ref{b}/K.Pl{a}, w: ref{a}/K.Pl{b}, a: ref/i32, b: ref/i32",
        "s: Lent<K, K.Pl{a}>{a}, t: Lent<K, K.Pl{b}>{b}, v: ref{b}/K.Pl{a}, w: ref{a}/K.Pl{b}, a: ref/i32, b: ref/i32",
        "a>b K>a K>b b>a",
        "")]
    public void AStoredProjectionIsRelatedAsATypeArgument(string stored, string argument, string edges, string held)
    {
        Assert.Equal(((edges, held), (edges, held)), (Between(stored), Between(argument)));

        static (string Proven, string Held) Between(string inputs)
        {
            var (c, body) = Built($"{StoredRows}func f<K is Lay>({inputs})\n    ()\n");
            var flow = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
            return (Shown(flow.Proven), Shown((from, to) => Way(flow, from, to) && !flow.Proven(from, to)));

            string Shown(Func<int, int, bool> leads) => Edges(flow, (from, to) => leads(from, to) && Name(flow, from) is not "Input" && Name(flow, to) is not "Input");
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
            $"struct Level<C is Work>\n    let item: C.Item\nfunc f{signature} => $abort(\"x\")\n{Main}");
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
        var shown = Enumerable.Range(0, flow.Origins.Length).Where(x => flow.Origins[x] is { Kind: OriginKind.Parameter or OriginKind.Input } origin && NameOf(origin) is "b" or "c" or "d" && flow.Node(flow.Origins[x]) == x).OrderBy(x => Name(flow, x), StringComparer.Ordinal).ToArray();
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
        var source = new StringBuilder($"func f {{origin c}} (b: ref/i32, h0: ref/({Callable})) -> ref{{c}}/i32\n    b outlives c\n");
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

        return source.Append("    return g1(b, h0)\n").ToString();
    }

    // Only the one in the middle returns what it is given.
    private static string RingOfBodies(int count)
    {
        var source = new StringBuilder("func f(b: ref/i32, c: ref/i32, n: i32)\n    b outlives c\n");
        for (var i = 1; i <= count; i++)
        {
            source.Append($"    func g{i}(m: i32, x: ref{{b}}/i32) -> ref{{c}}/i32\n{(i == count / 2 ? "        if m == 0\n            return x\n" : string.Empty)}        return g{(i % count) + 1}(m - 1, x)\n");
        }

        return source.Append("    _ = g1(n, b)\n").ToString();
    }

    private static string DagOfLocals(string binding, int depth)
    {
        var source = new StringBuilder($"func f(p: ref/i32, k: bool)\n    let z = 1\n    let other = z@ref\n    {binding} a0 = p\n    {binding} b0 = p\n");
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
        return pairs.ConvertAll(static x => $"{NameOf(x.Left)}{(x.Variance == OriginVariance.Covariant ? '>' : x.Variance == OriginVariance.Contravariant ? '<' : '=')}{NameOf(x.Right)}");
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
            : origin.Operands is { Count: > 0 } meet ? string.Join(" and ", meet.Select(NameOf)) : NameOf(origin);

    // An Origin by its Name. One that an input omits has none of its own, its input says it (SPEC 15.3.4): `v`, `v.m` for the slot m of the input's Type, `v'` for a layer
    // below the outer one.
    private static string NameOf(BoundOrigin origin)
        => origin is not { Kind: OriginKind.Input, InputIndex: >= 0, Binder: FunctionKoto signature } || origin.InputIndex >= signature.Parameters.Count ? origin.Name
            : signature.Parameters[origin.InputIndex].InternalName +
                (origin.Occurrence is not { } place ? string.Empty : origin.TargetSlot < 0 ? "'" : $".{place.TypeOf()!.Symbol!.Schema!.Origins[origin.TargetSlot].Name}");

    // A Type's positions: each one's Origin or hidden part, an exclusive one marked.
    private static string Positions(TyCtxt types, BoundType type)
        => string.Join(" ", types.Positions(type).ToArray().Select(static x => (x.Origin is { } origin ? NameOf(origin) : x.Hidden?.ToString() ?? "none") + (x.Exclusive ? "!" : string.Empty)));

    private static (Compilation C, MirBody Body) Built(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        return (c, c.BuildMir().Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "f" }));
    }
}
