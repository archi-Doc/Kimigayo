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

    // A callable value's graph: a Closure's environment is above its call receiver, input 0; a Function value's nodes are its signature's.
    [Theory]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b)\n    let h = func [v] (x: ref/i32 during b, y: ref/i32) -> ref/i32 during b => x", "Projection a; b; Input; b | a>Projection")]
    [InlineData("(h: (ref/(ref/i32 during a) during b, ref/i32 during b) -> ref/i32 during a, v: ref/i32 during a, w: ref/i32 during b)", "b a; b; a | a>b")]
    public void ACallablesContractRelatesItsOrigins(string source, string graph)
    {
        var (c, body) = Built($"func f{source}\n    $abort(\"x\")\n");
        var callee = body.Locals.ToArray().First(static x => x.Type is { Kind: BoundTypeKind.Closure or BoundTypeKind.Function }).Type!;
        var signature = callee.Kind == BoundTypeKind.Function ? callee : c.Binding.ClosureSignature(callee)!;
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

    // A graph: the nodes of each input, then of the result, `-` for none; its relations but identity, `>` where a Loan may go so and `~` where
    // none may; the nodes at `static`.
    private static string Graph(ContractFlow flow)
    {
        Assert.Equal(FlowState.Whole, flow.State);
        var origins = flow.Origins.ToArray();
        string Name(int node) => node < 0 ? "-" : origins[node].OwnedType?.ToString() ?? (origins[node].Operands is { Count: > 0 } meet ? string.Join(" and ", meet.Select(static x => x.Name)) : origins[node].Name);
        var lists = Enumerable.Range(0, flow.Inputs).Append(ContractFlow.Result).Select(input => string.Join(" ", flow.Nodes(input).ToArray().Select(x => Name(x))));
        var nodes = Enumerable.Range(0, origins.Length).ToArray();
        var edges = nodes.SelectMany(from => nodes.Where(to => to != from && flow.Proven(from, to)).Select(to => $"{Name(from)}{(flow.Leads(from, to) ? '>' : '~')}{Name(to)}"));
        return string.Join("; ", lists) + " | " + string.Join(" ", edges.Concat(nodes.Where(x => !flow.Leads(x, x)).Select(x => $"={Name(x)}")));
    }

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
