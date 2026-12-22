// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>What a call's contract allows (SPEC 15.6.4; PLAN G3008): a Type's positions numbered by placeholders (<see cref="TyCtxt.Numbered"/>)
/// and whether a Loan can stand at a hidden one (<see cref="TyCtxt.Carries"/>).</summary>
public sealed class ContractFlowTest
{
    private const string Main = "public func main() => ()\n";

    private const string Declarations =
        "struct Own<T>\n    public var p: raw/T\n    public init(p: raw/T) => self.p = p\n" +
        "struct Cell<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" +
        "struct Pair<T, U>\n    public let first: T\n    public let second: U\n    public init(first: T, second: U)\n" +
        "        self.first = first@move\n        self.second = second@move\n" +
        "struct Meet {m, n}\n    public let r: ref/i32 during (m and n)\n    public init(r: ref/i32 during (m and n)) => self.r = r\n" +
        "contract Lens\n    associate Kept(w)\nstruct Handler<X>\n    public let show: (X) -> ()\n    public init(show: (X) -> ()) => self.show = show@move\n";

    private const string Instances =
        "struct Zp<T> {q}\n    public let r: ref/T during q\n    public init(r: ref/T during q) => self.r = r\ncontract Src\n    associate Item\n" +
        "struct Bag {w}\n    Self is Src\n    associate Item is ref/i32 during w\n    public let r: ref/i32 during w\n    public init(r: ref/i32 during w) => self.r = r\n" +
        "contract Mark<E>\nstruct Mk<Y> {c}\n    Self is Copy\n    Self is Mark<ref/Y during c>\n    public init() => ()\n";

    private const string Holders =
        "struct Maker {a, b}\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let item = func [] (m: Option<ref/(ref/i32 during a) during b>)\n" +
        "        func inner(z: ref/i32 during a) -> ref/i32 during b => z\n        return inner\n    public init()\n        self.p = .None\n        self.q = .None\n" +
        "struct Eq {a, b}\n    origin a == b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init()\n        self.p = .None\n        self.q = .None\n" +
        "struct Over<T> {a, b}\n    public let t: T\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let item = func [] ()\n" +
        "        func inner(z: ref/i32 during a) -> Option<ref/i32 during b> => .None\n        return inner\n    public init(t: T)\n        self.t = t@move\n        self.p = .None\n        self.q = .None\n";

    private const string Marks =
        "contract Mark<E>\n    func put(self: uniq/Self, e: E) -> ()\nstruct Cell {c}\n    Self is Mark<ref/i32 during c>\n    public var at: ref/i32 during c\n" +
        "    public init(at: ref/i32 during c) => self.at = at\n    public func put(self: uniq/Self, e: ref/i32 during c) -> () => self.at = e\n" +
        "struct Late<V, W>\n    V is Mark<W>\n    public var v: V\n    public var w: Option<W>\n    public init(v: V, w: W)\n        self.v = v@move\n        self.w = .Some(w@move)\n";

    private const string Stores =
        "struct Nest {x, y}\n    public let at: Meet{q}\n        origin q.m == x\n        origin q.n == y\n    public init(at: Meet{q})\n        origin q.m == x\n        origin q.n == y\n        self.at = at@move\n" +
        "struct Deep {x, y, o}\n    public let at: Meet{q}\n        origin q.m == (x and y)\n        origin q.n == o\n    public init(at: Meet{q})\n        origin q.m == (x and y)\n        origin q.n == o\n        self.at = at@move\n" +
        "contract Src\n    associate Item\nstruct Zp {a, b}\n    Self is Src\n    associate Src.Item is ref/i32 during (a and b)\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
        "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
        "struct Box<I>\n    I is Src\n    public let item: I.Item\n    public init(item: I.Item) => self.item = item@move\n";

    // SPEC 15.6.4: each position has the placeholder of its place, though two places have one Origin; `static` and a hidden part stay, and an
    // Origin that is no position's (behind a raw layer, in a callable's signature) is kept.
    [Theory]
    [InlineData("v: ref/i32 during a", 0, "#0")]
    [InlineData("v: ref/i32 during (a and b), w: ref/i32 during b", 3, "#3")]
    [InlineData("v: (ref/i32 during a, uniq/Array<ref/i32 during a> during c)", 2, "#2 #3 #4!")]
    [InlineData("v: (ref/i32 during static, ref/i32 during a)", 0, "static #1")]
    [InlineData("v: (raw/(ref/i32 during a), ref/i32 during b)", 0, "#0")]
    [InlineData("v: ((ref/i32 during a) -> i32, ref/i32 during a)", 0, "#0")]
    [InlineData("v: Own<ref/i32 during a>", 0, "#0!")]
    [InlineData("v: Pair<Meet{x}, ref/obj/Cell<ref/i32 during a> during b>", 1, "#1 #2 #3 #4!")]
    [InlineData("v: ref/T during a", 0, "#0 T!")]
    [InlineData("v: Pair<T, ref/T during a>", 0, "T! #1 T!")]
    [InlineData("v: s/U during a", 0, "#0 U!")]
    [InlineData("v: s/U", 5, "#5 U!")]
    [InlineData("v: ref/s/U during a", 0, "#0 #1 U!")]
    [InlineData("v: s/(ref/i32 during a) during b", 0, "#0 #1!")]
    [InlineData("v: K.Kept(a), w: ref/i32 during a", 0, "K.Kept(#1)! #1!")]
    [InlineData("v: [2 of ref/i32 during a]", 0, "#0")]
    [InlineData("v: Slice<ref/i32 during a> during b", 0, "#0 #1")]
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
    [InlineData("v: raw/(ref/i32 during a)")]
    [InlineData("v: (ref/i32 during a) -> i32, w: ref/i32 during a")]
    public void ATypeWithoutAPlaceIsItself(string parameter)
    {
        var (c, body) = Built(Declarations + $"func f({parameter}) -> i32 => 1\n");
        Assert.Same(body.Locals[1].Type, c.Types.Numbered(body.Locals[1].Type!));
    }

    [Fact]
    public void ATypePastTheBoundIsNotNumbered()
    {
        var (c, body) = Built("func f(v: ref/i32 during a) -> i32 => 1\n");
        var type = body.Locals[1].Type!;
        for (var count = 1; count < TyCtxt.FlowBound; count *= 2)
        {
            type = c.Types.Tuple([type, type]);
        }

        Assert.Equal(TyCtxt.FlowBound, c.Types.Positions(type).Length);
        Assert.Equal($"#{TyCtxt.FlowBound - 1}", c.Types.Positions(c.Types.Numbered(type))[^1].Origin!.Name);
        Assert.Same(type, c.Types.Numbered(type, 1));
    }

    // A placeholder is no region of a body, not rigid, not at the top, and fixed in every body.
    [Fact]
    public void APlaceholderIsAFixedOriginOfNoDeclaration()
    {
        var (c, body) = Built("func f(v: ref/i32 during a) -> i32 => 1\n");
        var origin = c.Types.Numbered(body.Locals[1].Type!, 7).Origin!;
        Assert.Equal((OriginKind.Input, 7, false, false), (origin.Kind, origin.Slot, origin.IsRigid, origin.IsOwned));
        Assert.True(origin is { Binder: null, Declaration: null });
        Assert.False(Binding.IsLocalRegion(origin) || Binding.IsTop(origin));
        Assert.True(Binding.FixedOrigin(origin));
    }

    // A Closure keeps its definition's Origins (ClosureEnvironment), so what stands beside it keeps its number.
    [Fact]
    public void AClosureKeepsItsDefinitionsOrigins()
    {
        var (c, body) = Built("func f(v: ref/i32 during a, w: ref/i32 during b) -> i32\n    let g = (func [v] () -> i32 => v@follow, w)\n    return 1\n");
        var type = body.Locals.ToArray().First(static x => x.Type is { Kind: BoundTypeKind.Tuple, Components: [{ Kind: BoundTypeKind.Closure }, ..] }).Type!;
        Assert.Equal("a #1", Positions(c.Types, c.Types.Numbered(type)));
        Assert.Same(type.Components[0], c.Types.Numbered(type).Components[0]);
    }

    // The Type arguments of the instance that closed a Closure, which its captures' Types name, are numbered in the Closure's own range, and
    // its Origins are kept; where the arguments have more positions than the captures, they are kept too.
    [Theory]
    [InlineData("x: T", "x@move", "#3 #4")]
    [InlineData("x: T, y: ref/i32", "x@move, y", "#3 b #5")]
    [InlineData("x: T, y: ref/i32", "y", "b #4")]
    [InlineData("x: (T, T)", "x@move", "#3 #3 #5")]
    public void AClosuresInstanceIsNumbered(string parameters, string captures, string positions)
    {
        var (c, body) = Built("func f(v: ref/i32 during a, w: ref/i32 during b) -> i32 => make" + (parameters.Contains("(T", StringComparison.Ordinal) ? "((v, v))" : parameters.Contains('y') ? "(v, y: w)" : "(v)") +
            $"\nfunc make<T>({parameters}) -> i32\n    let g = func [{captures}] () -> i32 => 1\n    return 1\n");
        var nodes = KotoTree.Walk(c.Kotonoha.RootKoto).ToArray();
        var definition = nodes.OfType<FunctionKoto>().Single(static x => x.IsAnonymous).ClosureOf()!.EnvironmentType!;
        var call = nodes.OfType<InvocationKoto>().Single(static x => x.CallOf()?.Target.Name == "make").CallOf()!;
        var closed = c.Types.ReadableInstance(definition, c.Types.SubstOf(call)!)!;
        Assert.NotNull(closed.InstanceContext);
        Assert.Equal(positions, Positions(c.Types, c.Types.Numbered(c.Types.Tuple([closed, body.Locals[1].Type!]), 3)));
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
        var (c, body) = Built(Declarations + "func f<T>(v: Pair<ref/T during a, Cell<ref/i32 during b>>) -> i32\n    return 1\nfunc u(v: Pair<ref/string during a, Cell<ref/i32 during b>>) => _ = f(v@move)\n");
        var type = body.Locals[1].Type!;
        var hidden = c.Types.Positions(type)[1].Hidden!;
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(static x => x.CallOf()?.Target.Name == "f").CallOf()!;
        var (callee, subst) = (call.Target, c.Types.SubstOf(call));
        bool Ask() => ReferenceEquals(c.Types.Numbered(type, 3), type) || !c.Types.Carries(hidden, body.Key.Decl) || c.Types.Premises(callee, subst, body.Key.Decl, []).State != FlowState.Whole;
        Assert.False(Ask());
        Assert.Equal(0, AllocationMeasurement.Measure(() => Ask()));
    }

    // SPEC 15.6.4 step 3, 15.6.1: the graph of a declaration's own contract, one row for each source of a relation: the layers of an input and
    // of the result, a meet, a clause, a Type that a clause names, the premise that a part is Owned (its place, marked `=`, is at `static` and
    // leads nowhere, `~`), a projection's Origin argument, which stays where the projection alone is Owned, and a Type that a clause names in
    // a part's place, which is the part's form. What a Field's signature alone names is a place too.
    [Theory]
    [InlineData("(v: ref/(ref/i32 during a) during b)", "", "b a;  | a>b")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b) -> ref/(ref/i32 during a) during b", "", "a; b; b a | a>b")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b) -> ref/i32 during (a and b)", "", "a; b; a and b | a>a and b b>a and b")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b)", "", "a; b;  | ")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b)", "origin a outlives b", "a; b;  | a>b")]
    [InlineData("<T>(m: T, v: ref/i32 during a, w: ref/i32 during b)", "T is Mark<ref/(ref/bool during a) during b>", "T; a; b;  | a>b")]
    [InlineData("<T>(v: T, w: ref/i32 during b)", "", "T; b;  | ")]
    [InlineData("<T>(v: ref/T during a)", "", "a T;  | T>a")]
    [InlineData("<T>(v: T, w: ref/i32 during b)", "T is Owned", "T; b;  | T~b =T")]
    [InlineData("<K>(v: uniq/K during a, w: ref/i32 during b) -> K.Kept(a)", "K is Lens\n    K.Kept(a) is Owned", "a K; b; K.Kept(a) a | K>a K.Kept(a)~a K.Kept(a)~K K.Kept(a)~b =K.Kept(a)")]
    [InlineData("<T>(v: T, w: ref/i32 during b, x: ref/i32 during d)", "T is Owned\n    origin b outlives static", "T; b; d;  | T~b T~d b~T b~d =T =b")]
    [InlineData("<K>(v: ref/i32 during a) -> K.Kept(a)", "K is Lens", "a; K.Kept(a) a | ")]
    [InlineData("<T>(m: Option<T>, w: ref/(ref/i32 during a) during b)", "T is ref/i32 during a", "a; b a;  | a>b")]
    [InlineData("(v: ref/i32 during static, w: ref/(ref/i32 during a) during b)", "", "-; b a;  | a>b")]
    [InlineData("(h: Handler<ref/i32 during k>, v: ref/i32 during a, w: ref/i32 during b)", "origin a outlives k\n    origin k outlives b", "k; a; b;  | k>b a>k a>b")]
    public void ADeclarationsContractRelatesItsOrigins(string signature, string clause, string graph)
    {
        var (c, body) = Built($"{Declarations}contract Mark<E>\nfunc f{signature}\n{(clause.Length == 0 ? string.Empty : $"    {clause}\n")}    $abort(\"x\")\n");
        Assert.Equal(graph, Graph(c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, [])));
    }

    // The same as a call instantiates it: a node is a place of the call's Subst, so two arguments with one Origin have two, an argument that
    // the signature names twice has one, a projection of an argument names the argument's place, and one at `static` has none, whatever
    // another call of the callee has there. That a Constraint of the callee makes two places one (`K is Mark<ref/T during w>`, whose evidence is
    // of another place) is no edge here: what the callee calls through it states it.
    [Theory]
    [InlineData("func g<T>(x: T) -> T => x@move\n", "(v: Option<Zp<ref/i32 during a> during b>)", "g(v@move)", "#0 #1; #0 #1 | #1>#0")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref/i32 during a, w: ref/i32 during a)", "g(v, w)", "#0; #1;  | ")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref/i32 during static, w: ref/i32 during a)", "g(v, w)", "-; #1;  | ")]
    [InlineData("func g<T>(x: T, y: uniq/Array<T> during d) => ()\n", "(v: ref/i32 during a, w: uniq/Array<ref/i32 during a>)", "g(v, w)", "#0; d #0;  | #0>d")]
    [InlineData("func g<I>(x: I) -> I.Item\n    I is Src\n    $abort(\"x\")\n", "(v: Bag during a)", "g(v@move)", "#0; #0 | ")]
    [InlineData("func g<T, K>(k: K, b: T, d: ref/bool during w)\n    K is Mark<ref/T during w>\n    $abort(\"x\")\n", "(k: Mk<ref/i32 during a> during b, b: ref/i32 during a, d: ref/bool during b)", "g(k, b, d)", "#1 #2; #0; w;  | #0>w")]
    [InlineData("struct Q<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n    public func g(self: uniq/Self during s, x: T, y: ref/i32 during b) => ()\n", "(q: uniq/Q<ref/i32 during a>, v: ref/i32 during a)", "q.g(v, v)", "s #0; #0; b;  | #0>s")]
    [InlineData("contract R\n    associate Item\n    func g(self: ref/Self during s) -> ref/Self.Item during s\n", "<I>(q: ref/I)\n    I is R", "_ = q.g()", "s I; s I.Item | I>s I.Item>s I.Item>I")]
    public void ACallsContractRelatesItsPlaces(string callee, string signature, string call, string graph)
    {
        var (c, body) = Built($"{Declarations}{Instances}{callee}func f{signature}\n    {call}\n");
        var bound = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(static x => x.CallOf()?.Target.Name == "g").CallOf()!;
        Assert.Equal(graph, Graph(c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, [])));
    }

    // A callable value's graph: a Closure's environment is above its call receiver, input 0; a Function value's nodes are its signature's. The Origins
    // of what is nested in a Type are those of the instance that holds it, related by what stands around it (the maker's parameter), or by that
    // instance's own argument alone (`T` is Eq, whose clause makes the two one).
    [Theory]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b)\n    let h = func [v] (x: ref/i32 during b, y: ref/i32) -> ref/i32 during b => x", "Projection a; b; Input; b | a>Projection")]
    [InlineData("(h: (ref/(ref/i32 during a) during b, ref/i32 during b) -> ref/i32 during a, v: ref/i32 during a, w: ref/i32 during b)", "b a; b; a | a>b")]
    [InlineData("(m: Maker{o}, z: ref/i32)\n    let h = (m.item)(.None)", "Input; Input | Input>Input")]
    [InlineData("(m: Over<Eq{t}>{o}, z: ref/i32)\n    origin o.a == t.a\n    origin o.b == t.b\n    let h = (m.item)()", "Input; Input | Input>Input Input>Input")]
    public void ACallablesContractRelatesItsOrigins(string source, string graph)
    {
        var (c, body) = Built($"{Holders}func f{source}\n    $abort(\"x\")\n");
        var callee = body.Locals.ToArray().Last(static x => x.Type is { Kind: BoundTypeKind.Closure or BoundTypeKind.Function or BoundTypeKind.FunctionItem }).Type!;
        var signature = callee.Kind == BoundTypeKind.Closure ? c.Binding.ClosureSignature(callee)! : callee;
        Assert.Equal(graph, Graph(c.Types.Premises(callee, signature, body.Key.Decl, [])));
    }

    // SPEC 15.6: "A relation holds from its operation on": the edges between two exclusive places of a call last, whether or not a body could leave
    // a pointer from the one to the other (`g` that gives back n alone). An equality is a pair each way; past an outermost shared layer nothing
    // is written, so a place there is the left side alone; what is given at a covariant position is a value of its own.
    [Theory]
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", "(v: uniq/(ref/i32 during a), w: uniq/(ref/i32 during a))", "g(v, w)", "0.1>1.1 1.1>0.1")]
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", "(v: uniq/(uniq/(ref/i32 during a) during b), w: uniq/(uniq/(ref/i32 during a) during b))", "g(v, w)", "0.1>1.1 0.2>0.1 0.2>1.1 0.2>1.2 1.1>0.1 1.2>0.1 1.2>0.2 1.2>1.1")]
    [InlineData("func g<T>(a: uniq/T during r, b: uniq/T during r) -> uniq/T during r => $abort(\"x\")\n", "(v: uniq/(ref/i32 during a) during c, w: uniq/(ref/i32 during a) during c)", "_ = g(v, w)", "0.1>1.1 0.1>r.1 1.1>0.1 1.1>r.1 r.1>0.1 r.1>1.1")]
    [InlineData("struct W<T> {w}\n    public var t: uniq/Array<T> during w\n    public init(t: uniq/Array<T> during w) => self.t = t\nfunc g<T>(t: uniq/Array<T> during w) -> W<T> during w => W.init(t)\n", "(v: uniq/Array<ref/i32 during a> during c)", "_ = g(v)", "0.1>r.1 r.1>0.1")]
    [InlineData("struct W<T> {w}\n    public var t: uniq/Array<T> during w\n    public init(t: uniq/Array<T> during w) => self.t = t\n    public func g(self: uniq/Self) -> Option<uniq/T during self.w> => .None\n", "(v: uniq/(W<ref/i32 during a> during c))", "_ = v.g()", "0.2>0.1 0.2>r.1 r.1>0.1 r.1>0.2")]
    [InlineData("struct Q<T>\n    public var item: Array<T>\n    public init() => self.item = []\n    public func g(self: uniq/Self, x: T) => ()\n", "(q: uniq/Q<uniq/(ref/i32 during a) during b>, v: uniq/(ref/i32 during a) during b)", "q.g(v)", "0.2>0.1 0.2>1.1 1.1>0.1 1.1>0.2")]
    [InlineData("", "(v: uniq/Array<ref/i32 during a> during b)", "_ = v.iterateUniq()", "0.1>r.1 r.1>0.1")]
    [InlineData("func g<T>(out: uniq/Array<T>, x: T) => ()\n", "(v: uniq/Array<ref/i32 during a>, w: ref/i32 during a)", "g(v, w)", "")]
    [InlineData("func g<T>(a: uniq/Array<T> during r, b: uniq/Array<T>, n: ref/i32 during r) -> ref/i32 during r => n\n", "(v: uniq/Array<ref/i32 during a> during c, w: uniq/Array<ref/i32 during a>, n: ref/i32 during c)", "_ = g(v, w, n)", "0.1>1.1 1.1>0.1")]
    [InlineData("func g<T>(a: uniq/Array<T>, b: ref/(uniq/Array<T> during d)) => ()\n", "(v: uniq/Array<ref/i32 during a>, w: ref/(uniq/Array<ref/i32 during a> during c))", "g(v, w)", "1.2>0.1")]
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
    // Placement writes its place, never its value), below an outermost shared layer only an open one: a shared borrow that stands below an
    // exclusive one is stored whole, with what stands past it. What a stored callable's signature names is one whatever stands above.
    [Theory]
    [InlineData("func g<T>(to: uniq/(ref/T during r), from: ref/T during r) => to@follow = from\n", "(v: uniq/(ref/(ref/i32 during a) during b), w: ref/(ref/i32 during a) during b)", "g(v, w)", "-++; --; ")]
    [InlineData("struct Hold<X>\n    public var at: X\n    public init(at: X) => self.at = at@move\n    public func g(self: uniq/Self, v: X) => self.at = v@move\n", "(h: uniq/Hold<ref/(ref/i32 during a) during b>, v: ref/(ref/i32 during a) during b)", "h.g(v)", "-++; --; ")]
    [InlineData("func g<T>(a: ref/T during r, b: uniq/T, c: T) -> ref/i32 during r => $abort(\"x\")\n", "(v: ref/(uniq/(ref/i32 during a) during b), w: uniq/(uniq/(ref/i32 during a) during b), x: uniq/(ref/i32 during a) during b)", "_ = g(v, w, x@move)", "---; -++; -+; +")]
    [InlineData("func g<T>(a: ref/T, b: T) => ()\n", "<U>(v: ref/U, w: U)", "g(v, w@move)", "-+; +; ")]
    [InlineData("struct Handler<X>\n    let show: (uniq/X) -> ()\nfunc g<X>(h: ref/Handler<X>, v: X) -> Handler<X> => $abort(\"x\")\n", "(h: ref/Handler<ref/i32 during a> during b, v: ref/i32 during a)", "_ = g(h, v)", "-+; -; +")]
    [InlineData("struct Bare<T>\n    let p: raw/T\nfunc g<T>(b: ref/Bare<T>, v: ref/T) => ()\n", "(k: ref/Bare<ref/i32 during a> during b, v: ref/(ref/i32 during a) during b)", "g(k, v)", "-+; --; ")]
    [InlineData("", "(p: raw/(uniq/(ref/i32 during a) during b), v: uniq/(ref/i32 during a) during b)", "unsafe => Raw.initialize(p, v@move)", "; --; ")]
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
    // abstract Self it is a group. A requirement whose scope hands itself ends; an Item and a Closure have their own rows; one that relates
    // nothing adds nothing; an Origin that only handed signatures name joins two of them; a Type that an
    // argument reaches hands what its declaration states (Late, whose `drop` could put one Field into the other).
    [Theory]
    [InlineData("func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "(k: uniq/(Cell during a), b: ref/i32 during a)", "g(k, b)", "#1>Input | #1>Input #0>Input #0>#1")]
    [InlineData("func g<T, K>(k: ref/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "(k: ref/(Cell during a), b: ref/i32 during a)", "g(k, b)", "#1>Input | #1>Input #0>Input #0>#1")]
    [InlineData("func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "<J, S>(k: uniq/J, b: S)\n    J is Mark<S>", "g(k, b@move)", "J>Input | J>Input {J S}")]
    [InlineData("func g<T, U, F>(f: F, b: T) -> U\n    F is Callable<(T) -> U>\n    return f(b@move)\n", "(h: (ref/i32 during a) -> ref/i32 during a, b: ref/i32 during a)", "_ = g(h@move, b)", " |  {#0 #1 a}")]
    [InlineData("func g<T, U, F>(f: F, b: T) -> U\n    F is Callable<(T) -> U>\n    return f(b@move)\n", "(b: ref/i32 during a)\n    let h = func [] (z: ref/i32 during a) -> ref/i32 during a => z", "_ = g(h@move, b)", " | #0>#1")]
    [InlineData("func g<F, H, A, B, C>(f: F, h: H, a: A) -> B\n    F is Callable<(A) -> C>\n    H is Callable<(C) -> B>\n    return h(f(a@move))\n", "(b: ref/i32 during a)\n    let h = func [] (z: ref/i32 during a) -> ref/i32 during a => z\n    let k = func [] (z: ref/i32 during a) -> ref/i32 during a => z", "_ = g(h@move, k@move, b)", " | #0>#1 #0>#2 #2>#1")]
    [InlineData("func g<T, F>(xs: uniq/T, f: F)\n    F is Callable<uniq, (uniq/T) -> ()>\n    $abort(\"x\")\n", "(n: uniq/i32 during c, v: uniq/(ref/i32 during a))\n    let h = func [n@move] (x: uniq/(ref/i32 during a)) => n@follow += 1", "g(v, h@move)", "#0>Input | #0>Input")]
    [InlineData("func g<F, T>(h: uniq/F, v: T)\n    F is Callable<uniq, (T) -> i32>\n    let n = h(v@move)\n", "(x: ref/i32 during a, v: ref/i32 during b)\n    origin b outlives a\n    var last: ref/i32 during a = x\n    var h = func [var last] (value: ref/i32 during a) -> i32\n        let old = last@follow\n        last = value\n        return old", "g(h@uniq, v)", "a>Input | a>Input #1>Input #1>a")]
    [InlineData("func g<T>(t: T) => ()\n", "(l: Late<Cell during a, ref/i32 during a>)", "g(l@move)", " | #1>#0")]
    public void AHandedCallableIsOneMoreCall(string callee, string signature, string call, string row)
    {
        var (c, body) = Built($"{Marks}{callee}func f{signature}\n    {call}\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(row, $"{Edges(flow, flow.Leads)} | {Edges(flow, stage.Edge)}{Groups(flow, stage.Unseen)}");
    }

    // SPEC 15.6: a Loan that enters at a meet at which a declared Type stores a part enters each slot that the part stands at: where the Type is in
    // an exit, in the result or in a callable that is handed over, at any depth, and where the instance alone makes the part such a borrow. What
    // stands at one slot enters no other one, and the meet of a signature has a place of its own. A place is
    // its node's number.
    [Theory]
    [InlineData("(t: uniq/Meet{q} during z, v: ref/i32 during (q.m and q.n))", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("(x: ref/i32 during a, y: ref/i32 during b, v: ref/i32 during (a and b)) -> Meet{q}", "origin q.m == a\n    origin q.n == b", "0; 1; 2; 0 1 | 0>2 1>2 2>0 2>1")]
    [InlineData("(t: uniq/Meet{q} during z, v: ref/i32 during c)", "origin c outlives (q.m and q.n)", "0 1 2; 4;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2 4>0 4>1 4>2 4>3")]
    [InlineData("(t: uniq/Meet{q} during z, v: ref/i32 during q.m)", "", "0 1 2; 1;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("(t: ref/Meet{q} during z, v: ref/i32 during (q.m and q.n))", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0")]
    [InlineData("(x: uniq/Array<ref/i32 during a> during s, y: uniq/Array<ref/i32 during b> during t) -> ref/i32 during (a and b)", "", "0 1; 2 3; 4 | 1>0 1>4 3>2 3>4")]
    [InlineData("(t: uniq/Nest{q} during z, v: ref/i32 during (q.x and q.y))", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("(t: uniq/Deep{q} during z, v: ref/i32 during (q.x and q.y and q.o))", "", "0 1 2 3; 5;  | 1>0 1>4 1>5 2>0 2>4 2>5 3>0 3>5 4>0 4>1 4>2 4>5 5>0 5>1 5>2 5>3 5>4")]
    [InlineData("(t: uniq/Deep{q} during z, v: ref/i32 during (q.x and q.y))", "", "0 1 2 3; 4;  | 1>0 1>4 1>5 2>0 2>4 2>5 3>0 3>5 4>0 4>1 4>2 4>5 5>0 5>1 5>2 5>3 5>4")]
    [InlineData("(h: (Meet{q}, uniq/(ref/i32 during k)) -> (), x: ref/i32 during a, y: ref/i32 during b, v: ref/i32 during (a and b), o: uniq/(ref/i32 during k))", "origin q.m == a\n    origin q.n == b", "; 0; 1; 2; 3 4;  | 0>2 1>2 2>0 2>1 4>3 {a b k}")]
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
    [InlineData("func g<I>(it: ref/I during s, v: I.Item) -> Box<I>\n    I is Src\n    return Box<I>.init(v@move)\n", "(z: ref/Zp{q} during a, v: ref/i32 during (q.a and q.b))", "_ = g(z, v)", "s #0 #1; #0 and #1; #0 #1 | #0>s #0>#0 and #1 #1>s #1>#0 and #1 #0 and #1>s #0 and #1>#0 #0 and #1>#1")]
    [InlineData("func put(t: uniq/Meet{q}, v: ref/i32 during (q.m and q.n)) => ()\nfunc g<F, T, U>(f: F, t: uniq/T, v: U)\n    F is Callable<(uniq/T, U) -> ()>\n    f(t, v@move)\n", "(t: uniq/Meet{q}, v: ref/i32 during (q.m and q.n))", "g(put, t, v)", "; Input #0 #1; #2;  | #0>Input #0>#0 and #1 #1>Input #1>#0 and #1 #0 and #1>Input #0 and #1>#0 #0 and #1>#1 #2>Input #2>#0 #2>#1 #2>#0 and #1")]
    [InlineData("func g<F, A>(h: uniq/F, a: A) -> Option<A>\n    F is Callable<uniq, (A) -> Option<A>>\n    return h(a@move)\n", "(v: ref/i32 during a, w: ref/i32 during b)\n    var last: Option<ref/i32 during (a and b)> = .None\n    var h = func [var last] (z: ref/i32 during (a and b)) -> Option<ref/i32 during (a and b)>\n        let old = last\n        last = .Some(z)\n        return old", "_ = g(h@uniq, v)", "Input a and b; #1; #1 | a and b>Input a and b>#1 #1>Input #1>a and b")]
    [InlineData("func take(t: Meet{q}, o: uniq/(ref/i32 during k))\n    origin q.m outlives k\n    origin q.n outlives k\n    o@follow = t.r\nfunc g<F, K>(h: F, t: Meet{q}, v: ref/i32 during (q.m and q.n), o: uniq/K)\n    F is Callable<(Meet{p}, uniq/K) -> ()>\n    origin p.m == q.m\n    origin p.n == q.n\n    $abort(\"x\")\n", "(t: Meet{q}, v: ref/i32 during (q.m and q.n), o: uniq/(ref/i32 during k))\n    origin q.m outlives k\n    origin q.n outlives k", "g(take, t@move, v, o)", "; Input Input; Input and Input; Input #0;  | Input>Input and Input Input>Input Input>#0 Input>Input and Input Input>Input Input>#0 Input and Input>Input Input and Input>Input Input and Input>Input Input and Input>#0 #0>Input")]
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
            string[] requirements = [.. Enumerable.Range(0, n).Select(static i => $"    func r{i}(self: uniq/Self, {(i % 2 == 0 ? "e: E" : "h: (E) -> ref/i32 during static")}) -> ()\n")];
            var contracts = chain ? string.Concat(Enumerable.Range(0, n).Select(i => $"contract C{i}<E>{(i + 1 < n ? $": C{i + 1}<E>" : string.Empty)}\n{requirements[i]}")) : $"contract C0<E>\n{string.Concat(requirements)}";
            var members = string.Concat(requirements.Select(static x => $"    public {x[4..^1].Replace("E", "ref/i32 during c", StringComparison.Ordinal)} => ()\n"));
            var (c, body) = Built($"{contracts}struct Tab {{c}}\n    Self is C0<ref/i32 during c>\n    public var at: ref/i32 during c\n    public init(at: ref/i32 during c) => self.at = at\n{members}" +
                "func g<T, K>(k: uniq/K, b: T)\n    K is C0<T>\n    $abort(\"x\")\nfunc f(k: uniq/(Tab during a), b: ref/i32 during a)\n    g(k, b)\n");
            var flow = Called(c, body);
            var program = c.BuildMir();
            ContractFlow[] asked = [flow, .. c.Types.Handed(flow).ToArray().Select(static x => x.Contract)];
            (string Rows, int Work) Ask(IEnumerable<ContractFlow> order)
            {
                var stage = new MirContracts(c.Types);
                Assert.All(order, x => Assert.Equal(FlowState.Whole, stage.Flow(program, x).State));
                return (string.Join("; ", asked.Select(x => $"{Edges(x, stage.Flow(program, x).Edge)}{Groups(x, stage.Flow(program, x).Unseen)}")), stage.Work);
            }

            var (rows, work) = Ask(asked);
            Assert.StartsWith(n == 1 ? "#1>Input #0>Input #0>#1" : "#1>Input #1>#0 #0>Input #0>#1", rows, StringComparison.Ordinal); // `h` is given what Self holds.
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

    // Both stages answer a known call from their tables: a callee with a Subst, one without, one that is handed a requirement.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmFlowAllocatesNothing()
    {
        var (c, body) = Built($"{Marks}func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\nfunc h(b: ref/i32 during a, n: i32) -> ref/i32 during a => b\nfunc f(k: uniq/(Cell during a), b: ref/i32 during a)\n    g(k, b)\n    k.put(h(b, 1))\n");
        var calls = KotoTree.Walk(body.Key.Decl!.Declaration).OfType<InvocationKoto>().Select(static x => x.CallOf()).OfType<CallPlan>().Select(x => (x.Target, Subst: c.Types.SubstOf(x))).ToArray();
        var (program, contracts, nodes) = (c.BuildMir(), new MirContracts(c.Types), 0);
        void Run()
        {
            nodes = 0;
            foreach (var (target, subst) in calls)
            {
                nodes += contracts.Flow(program, c.Types.Premises(target, subst, body.Key.Decl, [])).Premises.Origins.Length;
            }
        }

        Run();
        Assert.True(calls.Length == 3 && nodes > 3, $"{calls.Length} calls, {nodes} nodes");
        Assert.Equal(0, AllocationMeasurement.Measure(Run));
    }

    // The stage-1 row of the one call of `g`.
    private static ContractFlow Called(Compilation c, MirBody body)
        => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(static x => x.CallOf()).Single(static x => x?.Target.Name == "g") is { } bound
            ? c.Types.Premises(bound.Target, c.Types.SubstOf(bound), body.Key.Decl, []) : throw new InvalidOperationException();

    // A graph: the nodes of each input, then of the result, `-` for none; its relations but identity, `>` where a Loan may go so and `~` where
    // none may; the nodes at `static`.
    private static string Graph(ContractFlow flow)
    {
        Assert.Equal(FlowState.Whole, flow.State);
        var lists = Enumerable.Range(0, flow.Inputs).Append(ContractFlow.Result).Select(input => string.Join(" ", flow.Nodes(input).ToArray().Select(x => Name(flow, x))));
        var nodes = Enumerable.Range(0, flow.Origins.Length).ToArray();
        var edges = nodes.SelectMany(from => nodes.Where(to => to != from && flow.Proven(from, to)).Select(to => $"{Name(flow, from)}{(flow.Leads(from, to) ? '>' : '~')}{Name(flow, to)}"));
        return string.Join("; ", lists) + " | " + string.Join(" ", edges.Concat(nodes.Where(x => !flow.Leads(x, x)).Select(x => $"={Name(flow, x)}")));
    }

    private static string Edges(ContractFlow flow, Func<int, int, bool> leads)
    {
        var nodes = Enumerable.Range(0, flow.Origins.Length).ToArray();
        return string.Join(" ", nodes.SelectMany(from => nodes.Where(to => to != from && leads(from, to)).Select(to => $"{Name(flow, from)}>{Name(flow, to)}")));
    }

    private static string Groups(ContractFlow flow, ReadOnlySpan<ulong> groups)
    {
        var text = string.Empty;
        for (var start = 0; start < groups.Length; start += flow.Words)
        {
            var group = groups.Slice(start, flow.Words).ToArray();
            text += $" {{{string.Join(" ", Enumerable.Range(0, flow.Origins.Length).Where(x => (group[x >> 6] & (1UL << x)) != 0).Select(x => Name(flow, x)))}}}";
        }

        return text;
    }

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
