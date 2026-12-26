// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>What a call's contract allows (SPEC 15.6.4; PLAN G3008): a Type's positions numbered by placeholders (<see cref="TyCtxt.Numbered"/>)
/// and whether a Loan can stand at a hidden one (<see cref="TyCtxt.Carries"/>).</summary>
public sealed class ContractFlowTest(ITestOutputHelper output)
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

    private const string Nested =
        "func same(v: ref/i32) -> ref/i32 => v\nfunc show(v: ref/i32) => ()\n" +
        "func made(u: ref/i32 during i, v: ref/i32 during j) -> (ref/i32 during i, ref/i32 during j) -> ref/i32 during j\n    return func (y: ref/i32 during i, w: ref/i32 during j) -> ref/i32 during j => w\n" +
        "func tied(u: ref/i32 during i, v: ref/i32 during j) -> (ref/i32 during i, ref/i32 during j) -> ref/i32 during j\n    origin i outlives j\n    return func (y: ref/i32 during i, w: ref/i32 during j) -> ref/i32 during j => y\n" +
        "struct Later {x, y, o}\n    origin y outlives x\n    let out: uniq/(ref/i32 during x) during o\n    public var value: ref/i32 during y\n    public init(out: uniq/(ref/i32 during x) during o, value: ref/i32 during y)\n        self.out = out@move\n        self.value = value\n    drop => self.out@follow = self.value\n";

    private const string Bases =
        "open struct Duet<T, U>\n    public let one: Own<T>\n    public let two: Own<Own<U>>\n    public init(one: Own<T>, two: Own<Own<U>>)\n        self.one = one@move\n        self.two = two@move\n" +
        "open struct Solo<X, T, U>: Duet<T, U>\n    public let own: X\n    public init(own: X, one: Own<T>, two: Own<Own<U>>): base(one@move, two@move) => self.own = own@move\n";

    private const string Duo =
        "struct Duo {x, y}\n    public var first: ref/i32 during x\n    public var second: ref/i32 during y\n    public var both: ref/i32 during (x and y)\n    public init(first: ref/i32 during x, second: ref/i32 during y)\n        self.first = first\n        self.second = second\n        self.both = first\n";

    private const string Marks =
        "contract Mark<E>\n    func put(self: uniq/Self, e: E) -> ()\nstruct Cell {c}\n    Self is Mark<ref/i32 during c>\n    public var at: ref/i32 during c\n" +
        "    public init(at: ref/i32 during c) => self.at = at\n    public func put(self: uniq/Self, e: ref/i32 during c) -> () => self.at = e\n" +
        "struct Late<V, W>\n    V is Mark<W>\n    public var v: V\n    public var w: Option<W>\n    public init(v: V, w: W)\n        self.v = v@move\n        self.w = .Some(w@move)\n";

    private const string Chained =
        "contract Ev\n    associate It\n    associate Nu(b)\ncontract Gc\n    associate G(a) is Ev\n    associate H(a) is Ev\n" +
        "func f<M, T>(g: M.G(a), k: M.G(p), h: M.H(p), t: T, it: T.It, na: T.Nu(a), nb: T.Nu(b), nc: T.Nu(c), nq: T.Nu(q), " +
        "z: (ref/i32 during a, ref/i32 during b, ref/i32 during c, ref/i32 during p, ref/i32 during q))\n    M is Gc\n    T is Ev\n    ()\n";

    private const string Guarded =
        "contract Put<E>\n    func put(self: uniq/Self, x: E) -> ()\ncontract Ev\n    func ev(self: ref/Self, x: ref/i32 during c) -> ()\n" +
        "contract Gp\n    associate G(a) is Ev for uniq/Self during a\n    associate P(a, c)\n    func lock(self: uniq/Self during l) -> Self.G(l)\n" +
        "    func locks(self: uniq/Self during a) -> Self.P(a, a)\n    func look(self: uniq/Self during a, k: ref/i32 during c) -> Self.P(a, c)\n";

    private const string PickBody = "x: ref/i32 during o, y: ref/i32 during m, z: ref/i32 during q) -> ref/i32 during q\n        origin m outlives q\n" +
        "        return pick(x, y)";

    private const string Gives = "Callable<ref, () -> R>\n";

    private const string Holder = "    public var f: F\n    public init(f: F, n: Option<R>) => self.f = f@move\n    public func get(self: ref/Self) -> R\n        $abort(\"x\")\n";

    private const string StoredRows =
        "contract Cells\n    associate Head\ncontract Lay\n    associate Row is Cells\n    associate Pl(a)\n" +
        "struct Heads<V> {d}\n    V is Cells\n    public let at: ref/V.Head during d\n    public init(at: ref/V.Head during d) => self.at = at\n" +
        "struct Deep<V> {d}\n    V is Cells\n    public let at: Heads<V> during d\n    public init(at: Heads<V> during d) => self.at = at@move\n" +
        "struct One<V> {d}\n    V is Lay\n    public let at: V.Pl(d)\n    public init(at: V.Pl(d)) => self.at = at@move\n";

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
    [InlineData("v: (ref/i32 during a, ref/i32 during a, ref/i32 during b)", 2, "#2 #3")]
    [InlineData("v: (ref/i32 during a, Own<ref/i32 during a>, ref/i32 during a)", 0, "#0 #1!")]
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

    // SPEC 15.6: a projection gives its Loans to each Origin of its subject and arguments, so it shows those of the projections in its subject after its own; the
    // numbered Type shows the same number of them, each at its place.
    [Theory]
    [InlineData("g", "M.G(#1)! #1!")]
    [InlineData("g it", "M.G(#1).It! #1!")]
    [InlineData("g nb nc", "M.G(#3).Nu(#2).Nu(#1)! #1! #2! #3!")]
    [InlineData("g nb it it", "M.G(#2).Nu(#1).It.It! #1! #2!")]
    [InlineData("g nb na", "M.G(#1).Nu(#2).Nu(#1)! #1! #2!")]
    public void AProjectionShowsTheOriginsOfItsSubject(string steps, string positions)
    {
        var (c, body) = Built(Chained);
        var part = Chain(c, body, steps);
        var numbered = c.Types.Numbered(part);
        Assert.Equal(positions, Positions(c.Types, numbered));
        Assert.Equal(c.Types.Positions(part).ToArray().Select(static x => (x.Variance, x.Exclusive, x.Repeated)), c.Types.Positions(numbered).ToArray().Select(static x => (x.Variance, x.Exclusive, x.Repeated)));
    }

    // A chain of n projections: the list of one is its subject's where it has no Origin of its own (`it`), and copies it once where it has.
    [Theory]
    [InlineData(true, 32)]
    [InlineData(true, 64)]
    [InlineData(false, 32)]
    [InlineData(false, 64)]
    public void AProjectionsShownOriginsAreListedOnce(bool shares, int count)
    {
        var counted = Enumerable.Range(1, count).ToArray();
        var (c, body) = Built(Chained.Replace("z: (", string.Concat(counted.Select(static i => $"n{i}: T.Nu(b{i}), y{i}: ref/i32 during b{i}, ")) + "z: (", StringComparison.Ordinal));
        var type = Chain(c, body, "g " + string.Join(' ', counted.Select(i => shares ? "it" : $"n{i}")));
        var (before, shown) = (c.Binding.PositionWork, 0);
        for (; type.Kind == BoundTypeKind.AssociatedProjection; type = type.Components[0])
        {
            shown += c.Types.Positions(type).Length - 1;
        }

        var work = c.Binding.PositionWork - before;
        output.WriteLine($"{shares} {count}: {shown} shown, {work} walked");
        Assert.Equal(shares ? count + 1 : (count + 1) * (count + 2) / 2, shown);
        Assert.True(work <= (4 * count) + (shares ? 0 : shown), $"{work} walked");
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
        var (c, body) = Built("func f(v: ref/i32 during a) -> i32 => 1\n");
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
        var (c, body) = Built("func f(v: ref/i32 during a, w: ref/i32 during b) -> i32\n    let g = (func [v] () -> i32 => v@follow, w)\n    return 1\n");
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
        var (c, body) = Built("func f(v: ref/i32 during a, w: ref/i32 during b) -> i32 => make" + (parameters.Contains("(T", StringComparison.Ordinal) ? "((v, v))" : parameters.Contains('y') ? "(v, y: w)" : "(v)") +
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
    // of the result, a meet, a clause, a Type that a clause names, the premise that a part is Owned (its place outlives
    // `static`, which outlives all), a projection's Origin argument, which stays where the projection alone is Owned, and a Type that a clause names
    // in a part's place, which is the part's form. What a Field's signature alone names is a place too.
    [Theory]
    [InlineData("(v: ref/(ref/i32 during a) during b)", "", "b a;  | a>b")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b) -> ref/(ref/i32 during a) during b", "", "a; b; b a | a>b")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b) -> ref/i32 during (a and b)", "", "a; b; a and b | a>a and b b>a and b")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b)", "", "a; b;  | ")]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b)", "origin a outlives b", "a; b;  | a>b")]
    [InlineData("<T>(m: T, v: ref/i32 during a, w: ref/i32 during b)", "T is Mark<ref/(ref/bool during a) during b>", "T; a; b;  | a>b")]
    [InlineData("<T>(v: T, w: ref/i32 during b)", "", "T; b;  | ")]
    [InlineData("<T>(v: ref/T during a)", "", "a T;  | T>a")]
    [InlineData("<T>(v: T, w: ref/i32 during b)", "T is Owned", "T; b;  | T>b")]
    [InlineData("<K>(v: uniq/K during a, w: ref/i32 during b) -> K.Kept(a)", "K is Lens\n    K.Kept(a) is Owned", "a K; b; K.Kept(a) a | K>a K.Kept(a)>a K.Kept(a)>K K.Kept(a)>b")]
    [InlineData("<T>(v: T, w: ref/i32 during b, x: ref/i32 during d)", "T is Owned\n    origin b outlives static", "T; b; d;  | T>b T>d b>T b>d")]
    [InlineData("<K>(v: ref/i32 during a) -> K.Kept(a)", "K is Lens", "a; K.Kept(a) a | ")]
    [InlineData("<T>(m: Option<T>, w: ref/(ref/i32 during a) during b)", "T is ref/i32 during a", "a; b a;  | a>b")]
    [InlineData("(v: ref/i32 during static, w: ref/(ref/i32 during a) during b)", "", "static; b a;  | static>b static>a a>b")]
    [InlineData("(h: Handler<ref/i32 during k>, v: ref/i32 during a, w: ref/i32 during b)", "origin a outlives k\n    origin k outlives b", "k; a; b;  | k>b a>k a>b")]
    public void ADeclarationsContractRelatesItsOrigins(string signature, string clause, string graph)
    {
        var (c, body) = Built($"{Declarations}contract Mark<E>\nfunc f{signature}\n{(clause.Length == 0 ? string.Empty : $"    {clause}\n")}    $abort(\"x\")\n");
        Assert.Equal(graph, Graph(c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, [])));
    }

    // The same as a call instantiates it: a node is a place of the call's Subst, so two arguments with one Origin have two, an argument that
    // the signature names twice has one, a projection of an argument names the argument's place, and one at `static` is `static`, whatever
    // another call of the callee has there. That a Constraint of the callee makes two places one (`K is Mark<ref/T during w>`, whose evidence is
    // of another place) is no edge here: what the callee calls through it states it.
    [Theory]
    [InlineData("func g<T>(x: T) -> T => x@move\n", "(v: Option<Zp<ref/i32 during a> during b>)", "g(v@move)", "#0 #1; #0 #1 | #1>#0")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref/i32 during a, w: ref/i32 during a)", "g(v, w)", "#0; #1;  | ")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref/i32 during static, w: ref/i32 during a)", "g(v, w)", "static; #1;  | static>#1")]
    [InlineData("func g<T, U>(x: T, y: U) => ()\n", "(v: ref/i32 during a, w: ref/i32 during b)", "g((v, v), w)", "#0; #1;  | ")]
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

    // A callable value's graph: a Closure's environment and the fixed Origins of its signature are above its call receiver, input 0, as a borrow
    // over the Closure asks (SPEC 15.6.1); a Function value's nodes are its signature's.
    [Theory]
    [InlineData("(v: ref/i32 during a, w: ref/i32 during b)\n    let h = func [v] (x: ref/i32 during b, y: ref/i32) -> ref/i32 during b => x", "Projection a; b; Input; b | a>Projection b>Projection")]
    [InlineData("(h: (ref/(ref/i32 during a) during b, ref/i32 during b) -> ref/i32 during a, v: ref/i32 during a, w: ref/i32 during b)", "b a; b; a | a>b")]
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
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", "(v: uniq/(ref/i32 during a), w: uniq/(ref/i32 during a))", "g(v, w)", "0.1>1.1 1.1>0.1")]
    [InlineData("func g<T>(a: uniq/T, b: uniq/T) => ()\n", "(v: uniq/(uniq/(ref/i32 during a) during b), w: uniq/(uniq/(ref/i32 during a) during b))", "g(v, w)", "0.1>1.1 0.2>0.1 0.2>1.1 0.2>1.2 1.1>0.1 1.2>0.1 1.2>0.2 1.2>1.1")]
    [InlineData("func g<T>(a: uniq/T during r, b: uniq/T during r) -> uniq/T during r => $abort(\"x\")\n", "(v: uniq/(ref/i32 during a) during c, w: uniq/(ref/i32 during a) during c)", "_ = g(v, w)", "0.1>1.1 0.1>r.1 1.1>0.1 1.1>r.1 r.1>0.1 r.1>1.1")]
    [InlineData("struct W<T> {w}\n    public var t: uniq/Array<T> during w\n    public init(t: uniq/Array<T> during w) => self.t = t\nfunc g<T>(t: uniq/Array<T> during w) -> W<T> during w => W.init(t)\n", "(v: uniq/Array<ref/i32 during a> during c)", "_ = g(v)", "0.1>r.1 r.1>0.1")]
    [InlineData("struct W<T> {w}\n    public var t: uniq/Array<T> during w\n    public init(t: uniq/Array<T> during w) => self.t = t\n    public func g(self: uniq/Self) -> Option<uniq/T during self.w> => .None\n", "(v: uniq/(W<ref/i32 during a> during c))", "_ = v.g()", "0.2>0.1 0.2>r.1 r.1>0.1 r.1>0.2")]
    [InlineData("struct Q<T>\n    public var item: Array<T>\n    public init() => self.item = []\n    public func g(self: uniq/Self, x: T) => ()\n", "(q: uniq/Q<uniq/(ref/i32 during a) during b>, v: uniq/(ref/i32 during a) during b)", "q.g(v)", "0.2>0.1 0.2>1.1 1.1>0.1 1.1>0.2")]
    [InlineData("", "(v: uniq/Array<uniq/(ref/i32 during a) during b>, w: uniq/(ref/i32 during a) during b)", "v.append(w@move)", "0.2>0.1 0.2>1.1 1.1>0.1 1.1>0.2")]
    [InlineData("", "(v: uniq/Array<ref/i32 during a> during b)", "_ = v.iterateUniq()", "0.1>r.1 r.1>0.1")]
    [InlineData("func g<T>(t: (uniq/T during p, uniq/T during q)) => ()\n", "(v: uniq/(ref/i32 during a), w: uniq/(ref/i32 during a))", "g((v, w))", "0.1>0.1")]
    [InlineData("func g<T>(a: uniq/T during r) -> (uniq/T during r, uniq/T during r) => $abort(\"x\")\n", "(v: uniq/(ref/i32 during a) during c)", "_ = g(v)", "0.1>r.1 r.1>0.1 r.1>r.1")]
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
    // Placement writes its place, never its value), below an outermost shared layer none, also where no Field shows what stands there (Bare): a shared
    // borrow that stands below an exclusive one is stored whole, with what stands past it. What a stored callable's signature names is one whatever stands above if the signature gives a value at
    // an Origin of the call, and else none past a shared layer. An abstract
    // part below a shared layer is none, also of a requirement's receiver: whatever it is, nothing is written past that layer.
    [Theory]
    [InlineData("func g<T>(to: uniq/(ref/T during r), from: ref/T during r) => to@follow = from\n", "(v: uniq/(ref/(ref/i32 during a) during b), w: ref/(ref/i32 during a) during b)", "g(v, w)", "-++; --; ")]
    [InlineData("struct Hold<X>\n    public var at: X\n    public init(at: X) => self.at = at@move\n    public func g(self: uniq/Self, v: X) => self.at = v@move\n", "(h: uniq/Hold<ref/(ref/i32 during a) during b>, v: ref/(ref/i32 during a) during b)", "h.g(v)", "-++; --; ")]
    [InlineData("func g<T>(a: ref/T during r, b: uniq/T, c: T) -> ref/i32 during r => $abort(\"x\")\n", "(v: ref/(uniq/(ref/i32 during a) during b), w: uniq/(uniq/(ref/i32 during a) during b), x: uniq/(ref/i32 during a) during b)", "_ = g(v, w, x@move)", "---; -++; -+; +")]
    [InlineData("func g<T>(a: ref/T, b: T) => ()\n", "<U>(v: ref/U, w: U)", "g(v, w@move)", "--; +; ")]
    [InlineData("contract Look<K>\n    func g(self: ref/Self, key: K) -> bool\n", "<S>(s: ref/S, x: ref/i32 during a)\n    S is Look<ref/i32 during a>", "_ = s.g(x)", "--; -; ")]
    [InlineData("contract Keep<K>\n    func g(self: uniq/Self, key: K) -> ()\n", "<S>(s: uniq/S, x: ref/i32 during a)\n    S is Keep<ref/i32 during a>", "s.g(x)", "-+; -; ")]
    [InlineData("struct Handler<X>\n    let show: (uniq/X) -> ()\nfunc g<X>(h: ref/Handler<X>, v: X) -> Handler<X> => $abort(\"x\")\n", "(h: ref/Handler<ref/i32 during a> during b, v: ref/i32 during a)", "_ = g(h, v)", "--; -; +")]
    [InlineData("struct Handler<X>\n    let show: (ref/X) -> ref/X\nfunc g<X>(h: ref/Handler<X>, v: X) -> Handler<X> => $abort(\"x\")\n", "(h: ref/Handler<ref/i32 during a> during b, v: ref/i32 during a)", "_ = g(h, v)", "-+; -; +")]
    [InlineData("struct Bare<T>\n    let p: raw/T\nfunc g<T>(b: ref/Bare<T>, v: ref/T) => ()\n", "(k: ref/Bare<ref/i32 during a> during b, v: ref/(ref/i32 during a) during b)", "g(k, v)", "--; --; ")]
    [InlineData("", "(p: raw/(uniq/(ref/i32 during a) during b), v: uniq/(ref/i32 during a) during b)", "unsafe => Raw.initialize(p, v@move)", "; -+; ")]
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
    // itself ends; an Item and a Closure have their own rows; one that relates nothing adds nothing; an Origin that only handed signatures name
    // joins two of them; a Type that an argument reaches hands what its declaration states (Late, whose `drop` could put one Field into the other:
    // at one Origin the two are one position, which nothing relates with itself).
    [Theory]
    [InlineData("func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "(k: uniq/(Cell during a), b: ref/i32 during a)", "g(k, b)", "#1>Input | #1>Input #0>Input #0>#1")]
    [InlineData("func g<T, K>(k: ref/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "(k: ref/(Cell during a), b: ref/i32 during a)", "g(k, b)", "#1>Input | #1>Input #0>Input #0>#1")]
    [InlineData("func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\n", "<J, S>(k: uniq/J, b: S)\n    J is Mark<S>", "g(k, b@move)", "J>Input | J>Input {J S}")]
    [InlineData("contract Look<K>\n    func g(self: ref/Self, key: K) -> bool\n", "<S>(s: ref/S, x: ref/i32 during a)\n    S is Look<ref/i32 during a>", "_ = s.g(x)", "S>Input | S>Input {S #1}")]
    [InlineData("func g<T, U, F>(f: F, b: T) -> U\n    F is Callable<(T) -> U>\n    return f(b@move)\n", "(h: (ref/i32 during a) -> ref/i32 during a, b: ref/i32 during a)", "_ = g(h@move, b)", " |  {#0 #1 a}")]
    [InlineData("func g<T, U, F>(f: F, b: T) -> U\n    F is Callable<(T) -> U>\n    return f(b@move)\n", "(b: ref/i32 during a)\n    let h = func [] (z: ref/i32 during a) -> ref/i32 during a => z", "_ = g(h@move, b)", " | #0>#1")]
    [InlineData("func g<F, H, A, B, C>(f: F, h: H, a: A) -> B\n    F is Callable<(A) -> C>\n    H is Callable<(C) -> B>\n    return h(f(a@move))\n", "(b: ref/i32 during a)\n    let h = func [] (z: ref/i32 during a) -> ref/i32 during a => z\n    let k = func [] (z: ref/i32 during a) -> ref/i32 during a => z", "_ = g(h@move, k@move, b)", " | #0>#1 #0>#2 #2>#1")]
    [InlineData("func g<T, F>(xs: uniq/T, f: F)\n    F is Callable<uniq, (uniq/T) -> ()>\n    $abort(\"x\")\n", "(n: uniq/i32 during c, v: uniq/(ref/i32 during a))\n    let h = func [n@move] (x: uniq/(ref/i32 during a)) => n@follow += 1", "g(v, h@move)", "#0>Input | #0>Input")]
    [InlineData("func g<F, T>(h: uniq/F, v: T)\n    F is Callable<uniq, (T) -> i32>\n    let n = h(v@move)\n", "(x: ref/i32 during a, v: ref/i32 during b)\n    origin b outlives a\n    var last: ref/i32 during a = x\n    var h = func [var last] (value: ref/i32 during a) -> i32\n        let old = last@follow\n        last = value\n        return old", "g(h@uniq, v)", "#0>Input | #0>Input #1>Input #1>#0")]
    [InlineData("func g<T>(t: T) => ()\n", "(l: Late<Cell during a, ref/i32 during a>)", "g(l@move)", " | ")]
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
    [InlineData("(x: ref/(ref/i32 during s) during d, k: ref/i32 during s) -> ref/i32 during d => k", "ref/i32 during a", "#0>q | #0>q #1>q #1>#0")]
    [InlineData("(x: ref/((ref/i32 during s, ref/i32 during t)) during d, k: ref/i32 during s) -> ref/i32 during d => k", "(ref/i32 during a, ref/i32 during c)", "#0>q #1>q | #0>q #1>q #2>q")]
    [InlineData("(x: ref/(ref/i32 during s) during d, k: ref/i32) -> ref/i32 during d => x@follow", "ref/i32 during a", "#0>q | #0>q")]
    public void WhatAHandedCallableGivesAtAChosenOriginComesToWhatTheBodyMayChoose(string key, string part, string row)
    {
        const string callee = "func g<F, T, U>(t: ref/T during q, u: U, f: ref/F) -> ref/i32 during q\n    F is Callable<(ref/T, U) -> ref/i32>\n    return f(t, u@move)\n";
        var (c, body) = Built($"func key{key}\n{callee}func f(t: ref/({part}), u: ref/i32 during b)\n    origin b outlives a\n    _ = g(t, u, key)\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(row, $"{Edges(flow, (from, to) => Way(flow, from, to))} | {Edges(flow, stage.Edge)}{Groups(flow, stage.Unseen)}");
    }

    // SPEC 15.6.4, 8.8.2, 8.9.2: what runs for a requirement at a known Self may call what the premises of its conformance's scope state, which the
    // requirement does not: here to give what a Closure captured, #0, in its result, #2 (#1 is the same argument in the Type). The premises are a condition of the path, of a base's path or of
    // the evidence that a condition rests on. One member serves every path, so it calls what each of them states, also by another Contract that has the
    // requirement (Left), and nothing where one of two states no callable.
    [Theory]
    [InlineData("struct W<F, R>\n    Self is Src<R> when F is " + Gives + Holder, "W.init(h@move, n)", "#0>#1 #0>#2 #1>#2")]
    [InlineData(
        "open struct B<E, G>\n    Self is Src<E> when G is Callable<ref, () -> E>\n    public init() => ()\n    public func get(self: ref/Self) -> E\n        $abort(\"x\")\n" +
        "struct W<F, R>: B<R, F>\n    public var f: F\n    public init(f: F, n: Option<R>): base() => self.f = f@move\n",
        "W.init(h@move, n)",
        "#0>#1 #0>#2 #1>#2")]
    [InlineData("struct V<F, R>\n    Self is Src<R> when F is " + Gives + Holder + "struct W<F, R>\n    Self is Src<R> when F is Src<R>\n" + Holder, "W.init(V.init(h@move, n), n)", "#0>#1 #0>#2 #1>#2")]
    [InlineData("struct W<F, R>\n    Self is Left<R> when F is " + Gives + "    Self is Right<R> when F is " + Gives + Holder, "W.init(h@move, n)", "#0>#1 #0>#2 #1>#2")]
    [InlineData("struct V<F, R>\n    Self is Left<R> when F is " + Gives + Holder + "struct W<F, R>\n    Self is Left<R> when F is Src<R>\n    Self is Right<R> when F is Left<R>\n" + Holder, "W.init(V.init(h@move, n), n)", "#0>#1 #0>#2 #1>#2")]
    [InlineData("struct W<F, R>\n    Self is Left<R> when F is " + Gives + "    Self is Right<R>\n" + Holder, "W.init(h@move, n)", "#1>#2")]
    public void WhatRunsMayCallWhatItsConformanceStates(string declarations, string made, string edges)
    {
        var (c, body) = Built($"contract Src<R>\n    func get(self: ref/Self) -> R\ncontract Left<R>: Src<R>\ncontract Right<R>: Src<R>\n{declarations}func g<S, R>(s: ref/S, n: Option<R>) -> R\n    S is Src<R>\n    return s.get()\n" +
            $"func f(y: ref/i32 during b, n: Option<ref/i32 during a>)\n    origin b outlives a\n    let h = func [y] () -> ref/i32 during a => y\n    let w = {made}\n    _ = g(w@ref, n)\n");
        var flow = Called(c, body);
        var stage = new MirContracts(c.Types).Flow(c.BuildMir(), flow);
        Assert.Equal(edges, Edges(flow, (from, to) => stage.Edge(from, to) && !Way(flow, from, to)) + Groups(flow, stage.Unseen));
    }

    // SPEC 15.6: a Loan that enters at a meet at which a declared Type stores a part enters each slot that the part stands at: where the Type is in
    // an exit, in the result or in a callable that is handed over, at any depth, and where the instance alone makes the part such a borrow. What
    // stands at one slot enters no other one, and the meet of a signature has a place of its own. A place is
    // its node's number.
    [Theory]
    [InlineData("(t: uniq/Meet{q} during z, v: ref/i32 during (q.m and q.n))", "", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
    [InlineData("<s/T>(t: s/Meet{q} during z, v: ref/i32 during (q.m and q.n))", "s is ref or uniq", "0 1 2; 3;  | 1>0 1>3 2>0 2>3 3>0 3>1 3>2")]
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
    [InlineData("func g<F, A>(h: uniq/F, a: A) -> Option<A>\n    F is Callable<uniq, (A) -> Option<A>>\n    return h(a@move)\n", "(v: ref/i32 during a, w: ref/i32 during b)\n    var last: Option<ref/i32 during (a and b)> = .None\n    var h = func [var last] (z: ref/i32 during (a and b)) -> Option<ref/i32 during (a and b)>\n        let old = last\n        last = .Some(z)\n        return old", "_ = g(h@uniq, v)", "Input #0; #1; #1 | #0>Input #0>#1 #1>Input #1>#0")]
    [InlineData("func take(t: Meet{q}, o: uniq/(ref/i32 during k))\n    origin q.m outlives k\n    origin q.n outlives k\n    o@follow = t.r\nfunc g<F, K>(h: F, t: Meet{q}, v: ref/i32 during (q.m and q.n), o: uniq/K)\n    F is Callable<(Meet{p}, uniq/K) -> ()>\n    origin p.m == q.m\n    origin p.n == q.n\n    $abort(\"x\")\n", "(t: Meet{q}, v: ref/i32 during (q.m and q.n), o: uniq/(ref/i32 during k))\n    origin q.m outlives k\n    origin q.n outlives k", "g(take, t@move, v, o)", "; Input Input; Input and Input; Input #0;  | Input>Input and Input Input>Input Input>#0 Input>Input and Input Input>Input Input>#0 Input and Input>Input Input and Input>Input Input and Input>Input Input and Input>#0 #0>Input")]
    [InlineData("", "(t: uniq/Meet{q} during z, v: ref/i32 during (q.m and q.n))", "func g(s: uniq/Meet{r} during k, w: ref/i32 during (r.m and r.n)) => ()\n    g(t, v)", "k Input Input; Input and Input;  | Input>k Input>Input and Input Input>k Input>Input and Input Input and Input>k Input and Input>Input Input and Input>Input")] // A nested function, whose body names the same meet.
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

    // SPEC 15.6.5: what a body nested in `f` may move between the Origins `b`, `c` and `d` that `f` declares: by its flows, what it calls and what it
    // destroys, the callables that it converts, and those whose Type it changes at any depth. Each call is one of its own, so what a function
    // is given at one of them does not come out of another. Bodies that call each other have one answer, whichever is asked first. A callable
    // that the body does not see, or that it hands on or is given back, makes a group, which `f` decides. `-` is a Closure.
    [Theory]
    [InlineData("pass", "    func pass(x: ref/i32 during b) -> ref/i32 during c => x\n    _ = pass(p)\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref/i32 during b, y: ref/i32 during c) -> ref/i32 during c => y\n    _ = pass(p, q)\n", "")]
    [InlineData("-", "    let g = func [p] () -> ref/i32 during c => p\n    _ = g()\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref/i32 during b, out: uniq/(ref/i32 during c))\n        let l = Later.init(out@move, x)\n    var r: ref/i32 during c = q\n    pass(p, r@uniq)\n", "b>c")]
    [InlineData("walk", "    func walk(m: i32, x: ref/i32 during b) -> ref/i32 during c\n        if m == 0\n            return x\n        return walk(m - 1, x)\n    _ = walk(n, p)\n", "b>c")]
    [InlineData("even odd", "    func even(m: i32, x: ref/i32 during b) -> ref/i32 during c\n        if m == 0\n            return x\n        return odd(m - 1, x)\n    func odd(m: i32, x: ref/i32 during b) -> ref/i32 during c => even(m - 1, x)\n    _ = odd(n, p)\n", "b>c; b>c")]
    [InlineData("odd even", "    func even(m: i32, x: ref/i32 during b) -> ref/i32 during c\n        if m == 0\n            return x\n        return odd(m - 1, x)\n    func odd(m: i32, x: ref/i32 during b) -> ref/i32 during c => even(m - 1, x)\n    _ = odd(n, p)\n", "b>c; b>c")]
    [InlineData("pass", "    func pass(x: ref/i32 during b) -> ref/i32 during c\n        let g: (ref/i32 during b) -> ref/i32 during c = func (y: ref/i32 during b) -> ref/i32 during c => y\n        return g(x)\n    _ = pass(p)\n", "b>c {b c}")]
    [InlineData("pass", "    let g: (ref/i32 during b) -> ref/i32 during c = func (y: ref/i32 during b) -> ref/i32 during c => y\n    func pass(x: ref/i32 during b, h: ref/((ref/i32 during b) -> ref/i32 during c)) -> ref/i32 during c => h(x)\n    _ = pass(p, g@ref)\n", "{b c}")]
    [InlineData("mk pass", "    func mk() -> ((ref/i32 during b) -> ref/i32 during c) => same\n    func pass(x: ref/i32 during b, k: ref/i32 during c) -> ref/i32 during c\n        let r = k\n        let h: (ref/i32 during b) -> ref/i32 during r = mk()\n        return h(x)\n    _ = pass(p, q)\n", "b>c; b>c {b c}")]
    [InlineData("pass", "    func mk() -> Option<(ref/i32 during b) -> ref/i32 during c> => .Some(same)\n    func pass(x: ref/i32 during b, k: ref/i32 during d) -> ref/i32 during d\n        let r = k\n        let o: Option<(ref/i32 during b) -> ref/i32 during r> = mk()\n        return match o@move\n            .Some(let h) => h(x)\n            .None => k\n    _ = pass(p, s)\n", "b>c b>d c>d {b c} {b d}")]
    [InlineData("pass", "    func mk() -> ((ref/i32 during b) -> ref/i32 during c) => same\n    func pass(x: ref/i32 during b, k: ref/i32 during d) -> ref/i32 during d\n        let r = k\n        let g = mk()\n        let u: ref/((ref/i32 during b) -> ref/i32 during r) = g@ref\n        return u(x)\n    _ = pass(p, s)\n", "b>c b>d c>d {b c}")]
    [InlineData("fill go", "    var g: Option<(ref/i32 during b) -> ref/i32 during c> = .None\n    func fill(o: uniq/Option<(ref/i32 during b) -> ref/i32 during c>) => o@follow = .Some(same)\n    func go(o: uniq/Option<(ref/i32 during b) -> ref/i32 during c>) => fill(o@follow@uniq)\n    go(g@uniq)\n", "b>c; b>c {b c}")]
    [InlineData("pass", "    func pass(x: ref/i32 during b, z: ref/i32 during c) -> ref/i32 during c\n        show(same(x))\n        return same(z)\n    _ = pass(p, q)\n", "")]
    [InlineData("pass", "    func pass(x: ref/i32 during b) -> ref/i32 during c\n        show(same(x))\n        return same(x)\n    _ = pass(p)\n", "b>c")]
    [InlineData("pass", "    func pass(x: ref/i32 during b, z: ref/i32 during c) -> ref/i32 during c\n        let r = x\n        let g: (ref/i32 during b) -> ref/i32 during r = func (y: ref/i32 during b) -> ref/i32 during r => y\n        let h = made(r, z)\n        return h(g(x), z)\n    _ = pass(p, q)\n", "{b c}")]
    [InlineData("pass", "    func pass(x: ref/i32 during b, z: ref/i32 during c) -> ref/i32 during c\n        var r = x\n        let h = made(r, z)\n        return h(r, z)\n    _ = pass(p, q)\n", "")]
    [InlineData("pass", "    func pass(x: ref/i32 during b, z: ref/i32 during c) -> ref/i32 during c\n        let r = x\n        let h = tied(r, z)\n        return h(x, z)\n    _ = pass(p, q)\n", "b>c {b c}")]
    public void ANestedBodyFormsRelationsOfTheBodiesAroundIt(string definitions, string body, string formed)
    {
        var (c, f) = Built($"{Nested}func f(p: ref/i32 during b, q: ref/i32 during c, s: ref/i32 during d, n: i32)\n    origin b outlives c\n    origin c outlives d\n{body}");
        var (program, contracts) = (c.BuildMir(), new MirContracts(c.Types));
        Assert.Equal(formed, string.Join("; ", definitions.Split(' ').Select(x => Formed(contracts.Formed(program, Defined(program, f, x))))));
    }

    // SPEC 15.6.4, 8.5.4 (PLAN G2557): the destruction of an unresolved projection relates its places as the family states them, by a clause or by its
    // formation Type, for no binding may add to that; read by the body that destroys it, and by a nested one's row between the Origins around it. A part
    // of one place, and the payload of a handle, whose own Type may be a derived one, state nothing.
    [Theory]
    [InlineData("X(u, v)", "K.X(b, c)", "Whole ", "")]
    [InlineData("X(u, v)\n        origin u outlives v", "K.X(b, c)", "Whole 1>2", "b>c")]
    [InlineData("X(u, v) for ref/(ref/i32 during u) during v", "K.X(b, c)", "Whole 1>2", "b>c")]
    [InlineData("X(u, v) is ObjectPayload", "obj/(K.X(b, c))", "-", "{b c}")]
    [InlineData("X(u, v)", "K.It", "-", "")]
    public void AnUnresolvedProjectionIsDestroyedAsItsFamilyStates(string family, string part, string graph, string formed)
    {
        var (c, f) = Built($"contract Kk\n    associate It\n    associate {family}\nfunc f<K>(x: {part}, p: ref/i32 during b, q: ref/i32 during c)\n    K is Kk\n    origin b outlives c\n    func pass(y: {part}) => ()\n    pass(x@move)\n");
        var pairs = new List<(short From, short To)>();
        Assert.Equal(graph, c.Types.Destroyed(f.Locals[1].Type!, f.Key.Decl, [], pairs) is { } state ? $"{state} {string.Join(" ", pairs.Select(static x => $"{x.From}>{x.To}"))}" : "-");
        var program = c.BuildMir();
        Assert.Equal(formed, Formed(new MirContracts(c.Types).Formed(program, Defined(program, f, "pass"))));
    }

    // SPEC 15.6.5: the relation with the record passes no Loan, in the bodies around the nested one neither (15.6.4). `return x` makes `a` and `b`
    // equal: what stands at `b` does not come to `a`; the other direction is the declared one, so what stands at `a` comes to `b`.
    [Theory]
    [InlineData("two", "rx", "UnprovenOriginRelation_Kd x")]
    [InlineData("one", "ry", "ComparisonLoanConflict_Kd one = 5; UnprovenOriginRelation_Kd x")]
    public void AFailedRelationOfANestedBodyPassesNoLoan(string written, string read, string records)
    {
        var source = "func see(p: ref/i32) => ()\nfunc f()\n" +
            "    func g(x: uniq/(ref/i32 during a), y: uniq/(ref/i32 during b)) -> uniq/(ref/i32 during b) during x\n        origin a outlives b\n" +
            "        return x\n    var one = 1\n    var two = 2\n    var rx = one@ref\n    var ry = two@ref\n    see(g(rx@uniq, ry@uniq)@follow)\n" +
            $"    {written} = 5\n    see({read})\n";
        OriginRelationDiagnosticTest.AssertRecords(written, source, records, null);
    }

    // SPEC 15.6.5, 15.6.4: the same of a call in the nested body. `put`: its premise `a outlives b` fails there, so `s` does not come to `r` inside
    // the callee either. `pick`: its result is at the meet of `o` and `m`, which outlives `q` where both do (15.3.6), so `o` passes nothing, `m` does.
    [Theory]
    [InlineData("put", "x: uniq/(ref/i32 during q), y: uniq/(ref/i32 during o)) => put(x, y)", "var r = p\n    var s = k@ref\n    outer(r@uniq, s@uniq)", "UnprovenOriginRelation_Kd y")]
    [InlineData("pick, the operand that fails", PickBody, "let r = outer(k@ref, p, p)", "UnprovenOriginRelation_Kd pick(x, y)")]
    [InlineData("pick, the other", PickBody, "let r = outer(p, k@ref, p)", "ComparisonLoanConflict_Kd k = 5; UnprovenOriginRelation_Kd pick(x, y)")]
    public void AFailedRelationOfACallInANestedBodyPassesNoLoan(string form, string outer, string calls, string records)
    {
        var source = "func see(p: ref/i32) => ()\nfunc put(x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during a))\n    origin a outlives b\n" +
            "    x@follow = y@follow\nfunc pick(a: ref/i32 during c, b: ref/i32 during c) -> ref/i32 during c => a\n" +
            $"func f(p: ref/i32)\n    func outer({outer}\n    var k = 1\n    {calls}\n    k = 5\n    see(r)\n";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 15.6: a nested body that stores a part at a meet of a value's slots, or gives out a value of its own that has the part there, brings what
    // it stores to a slot at which a reader of the part finds it: to each one, or to one that it reaches already, though by no value's slot.
    // `w` is a Loan at `b`; the row is the positions of `t` that it comes to.
    [Theory]
    [InlineData("origin b outlives (q.x and q.y)", "        var u = Duo.init(t.first, t.second)\n        u.both = w\n        t@follow = u@move\n", "1 2")]
    [InlineData("origin b outlives (q.x and q.y)", "        show(w)\n        var u = Duo.init(t.first, t.second)\n        u.both = t.first\n        t@follow = u@move\n", "")]
    [InlineData("origin b outlives (q.x and q.y)", "        t@follow.both = w\n", "1 2")]
    [InlineData("origin b outlives q.x", "        let other: ref/i32 during q.x = w\n        show(other)\n        t@follow.both = w\n", "1")]
    public void ANestedBodyFormsWhatEntersAtAStoredMeet(string clause, string body, string positions)
    {
        var (c, f) = Built($"{Nested}{Duo}func f(v: ref/i32 during b, t: uniq/Duo{{q}} during z)\n    {clause}\n    var g = func [t@move] (w: ref/i32 during b)\n{body}    g(v)\n");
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
    [InlineData("(ref/i32 during a, ref/i32 during a, ref/i32 during b)", "(ref/i32 during p, ref/i32 during q, ref/i32 during q)", "a>p a>q b>q")]
    [InlineData("(ref/i32 during a, ref/i32 during a, ref/i32 during b)", "(ref/i32 during p, ref/i32 during q, ref/i32 during r)", "a>p a>q b>r")]
    [InlineData("(ref/i32 during a, ref/i32 during b)", "ref/i32 during p", "a=p b=p")]
    [InlineData("((ref/i32 during a) -> ref/i32 during b, ref/i32 during a, ref/i32 during b)", "((ref/i32 during p) -> ref/i32 during q, ref/i32 during q, ref/i32 during p)", "a<p a>q b>p b>q")]
    public void APositionMeetsEachOneAtItsPlaces(string given, string taken, string pairs)
    {
        var (c, body) = Built($"func f(x: {given}, y: {taken}) => ()\n");
        Assert.Equal(pairs, Pairs(c, body.Locals[1].Type!, body.Locals[2].Type!).Distinct().Order(StringComparer.Ordinal).Aggregate((a, b) => $"{a} {b}"));
    }

    // Two projections are one form where the projections in their subjects are the same ones: each Origin that they show meets the one at its own place.
    [Theory]
    [InlineData("g it", "k it", "OwnedOrigins(M.G(a).It)=OwnedOrigins(M.G(p).It) a=p")]
    [InlineData("g nb", "k nq", "OwnedOrigins(M.G(a).Nu(b))=OwnedOrigins(M.G(p).Nu(q)) a=p b=q")]
    [InlineData("g it", "h it", "OwnedOrigins(M.G(a).It)=OwnedOrigins(M.H(p).It) OwnedOrigins(M.G(a).It)=p a=OwnedOrigins(M.H(p).It) a=p")]
    [InlineData("g it", "t", "OwnedOrigins(M.G(a).It)=OwnedOrigins(T) a=OwnedOrigins(T)")]
    public void ProjectionsOfTheSameProjectionsMeetPlaceByPlace(string given, string taken, string pairs)
    {
        var (c, body) = Built(Chained);
        Assert.Equal(pairs, string.Join(' ', Pairs(c, Chain(c, body, given), Chain(c, body, taken)).Distinct().Order(StringComparer.Ordinal)));
    }

    // A Function part of a Type that has it at 2^26 places is paired at one of them.
    [Fact]
    public void AFunctionPartOfASharedPartIsPairedOnce()
    {
        var (c, body) = Built("func f(x: (ref/i32 during a) -> ref/i32 during b, y: (ref/i32 during p) -> ref/i32 during q, r: ref/i32 during a, s: ref/i32 during b, t: ref/i32 during p, u: ref/i32 during q) => ()\n");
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
        const string payload = "ref/i32 during static, ref/i32 during static>";
        var (c, f) = Built($"{Declarations}{Bases}func f(p: ref/i32 during b, q: ref/i32 during c, s: ref/i32 during d)\n    origin b outlives c\n" +
            $"    func pass(x: objuniq/Solo<ref/i32 during static, {payload} during b) -> objuniq/Duet<{payload} during c => x@objuniq/Duet<{payload}\n    ()\n");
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
        var (c, f) = Built($"{Nested}func f(p: ref/i32 during b)\n    var r1 = p\n{string.Concat(Enumerable.Range(2, count - 1).Select(static i => $"    var r{i} = r{i - 1}\n"))}    show(r{count})\n");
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
    [InlineData("callee", "ref/i32 during s", "ref/i32 during r")]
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
            => $"func give(x: ref/i32 during r, y: ref/i32 during s) -> {(place == "callee" ? form : "ref/i32 during s")} => $abort(\"x\")\n" +
                $"func f(p: ref/i32 during b, q: ref/i32 during c, n: ref/i32 during d)\n    origin {(place == "clause" ? form : "b")} outlives c\n" +
                $"    let g = func [p, q] () -> ref/i32 during c => {place switch { "body" => form, "callee" => "give(p, q)", _ => "p" }}\n    _ = g()\n";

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
        var (c, body) = Built($"{Marks}func g<T, K>(k: uniq/K, b: T)\n    K is Mark<T>\n    $abort(\"x\")\nfunc h(b: ref/i32 during a, n: i32) -> ref/i32 during a => b\nfunc f(k: uniq/(Cell during a), b: ref/i32 during a)\n    g(k, b)\n    k.put(h(b, 1))\n");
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

    // SPEC 15.6.4 (PLAN G3332): a hidden part that names an Origin which the signature chooses stands in the contract at some choice, `K.Pl(some1)`, a part of its
    // own beside `K.Pl(static)`: it outlives what each part does that differs from it there alone, at whatever depth, and nothing but `static` leads back. So
    // the callable leaves at `q` where the part, or the one that it names, outlives `q`; with a second one above that does not, at none, for a hidden part is no
    // Origin that it may choose. What another callable names (`hd` of `K.Pl(e)`) is no part of the contract's own. A part that names one of them twice may be
    // one that has one Origin at both places alone.
    [Theory]
    [InlineData("ref/K.Pl(e) during d", "ref/K.Pl(e) during q", "K.Pl(some1)>Input K.Pl(some1)>K K.Pl(some1)>q K.Pl(some1)>K.Pl(e) | q")]
    [InlineData("ref/K.Pl(e) during d", "(ref/K.Pl(static) during q, ref/K.Pl(e) during w)", "static>K.Pl(some1) K.Pl(some1)>Input K.Pl(some1)>K K.Pl(some1)>q K.Pl(some1)>K.Pl(static) K.Pl(some1)>w K.Pl(some1)>K.Pl(e) | q w")]
    [InlineData("ref/K.Pl(e) during d, more: ref/K.Ql(e) during d", "ref/K.Pl(e) during q", "K.Pl(some1)>Input K.Pl(some1)>K K.Pl(some1)>q K.Pl(some1)>K.Pl(e) K.Ql(some1)>Input K.Ql(some1)>K | ")]
    [InlineData("ref/K.Pr(e, e) during d", "(ref/K.Pr(e, q) during q, ref/K.Pr(e, e) during w)", "K.Pr(some1, some1)>Input K.Pr(some1, some1)>K K.Pr(some1, some1)>w K.Pr(some1, some1)>K.Pr(e, e) | w")]
    [InlineData("ref/K.Pr(e, d) during d", "(ref/K.Pr(e, q) during q, ref/K.Pr(e, e) during w)", "K.Pr(some1, some2)>Input K.Pr(some1, some2)>K K.Pr(some1, some2)>q K.Pr(some1, some2)>K.Pr(e, q) K.Pr(some1, some2)>w K.Pr(some1, some2)>K.Pr(e, e) | q w")]
    [InlineData("Box<K.Pl(e)> during d", "Box<K.Pl(e)> during q", "K.Pl(some1)>Input K.Pl(some1)>K K.Pl(some1)>q K.Pl(some1)>K.Pl(e) K.Pl(some1)>K.Pl(e).It K.Pl(some1)>K.Pl(some1).It K.Pl(some1).It>Input K.Pl(some1).It>K K.Pl(some1).It>q K.Pl(some1).It>K.Pl(e) K.Pl(some1).It>K.Pl(e).It K.Pl(some1).It>K.Pl(some1) | q")]
    public void AHiddenPartOfAHandedSignatureStandsAtSomeChoice(string asked, string given, string row)
    {
        var (c, body) = Built(
            "contract Hd\n    associate It\n    func hd(self: ref/Self) -> Self.It\nstruct Box<V> {d}\n    V is Hd\n    public let at: ref/V.It during d\n    public init(at: ref/V.It during d) => self.at = at\n" +
            $"contract Lay\n    associate Pl(a) is Hd\n    associate Ql(a)\n    associate Pr(a, c)\ncontract Vw<K, S>\n    K is Lay\n    func vw(self: ref/Self, i: ref/i32 during e, p: {asked}, s: S) -> ref/i32 during d\n" +
            $"func g<C, K, S>(c: ref/C, k: ref/K, i: ref/i32 during e, p: {given}, h: ref/i32 during q, s: S) -> ref/i32 during q\n    K is Lay\n    C is Vw<K, S>\n    return h\n" +
            $"func f<C, K, S>(c: ref/C, k: ref/K, i: ref/i32 during e, p: {given}, h: ref/i32 during q, s: S)\n    K is Lay\n    C is Vw<K, S>\n    _ = g(c, k, i, p@move, h, s@move)\n");
        var flow = Called(c, body);
        var some = Enumerable.Range(0, flow.Origins.Length).Where(x => Name(flow, x).Contains("(some", StringComparison.Ordinal)).ToHashSet();
        var edges = Edges(flow, (from, to) => (from < flow.Shown || some.Contains(from)) && (to < flow.Shown || some.Contains(to)) && (some.Contains(from) || some.Contains(to)) && Way(flow, from, to));
        var into = new MirContracts(c.Types).Flow(c.BuildMir(), flow).Unseen.ToArray().Chunk(flow.GroupWords).Select(x => x[(2 * flow.Words)..]).ToArray();
        var leaves = Enumerable.Range(0, flow.Shown).Where(x => Name(flow, x) is "q" or "w" && Array.Exists(into, y => (y[x >> 6] & (1UL << x)) != 0)).Select(x => Name(flow, x));
        Assert.Equal(row, $"{edges} | {string.Join(" ", leaves)}");
    }

    // SPEC 15.2.3, 15.6, 15.6.4 (PLAN G3403): a Loan at a slot of a Type goes to the part that the Type stores there, and nothing outlives anything by that. `s`
    // says that the heads of a row outlive `q`, and nothing of the row, whether one struct holds them or two do; `w` says it. Nor are two parts one Type by it:
    // in the last row `a` and `b` lead to each other, but `K.Pl(a)` is no `K.Pl(b)`.
    [Theory]
    [InlineData("s: Heads<K.Row> during q", "K.Row.Head>q K.Row.Head>K.Row", "K.Row>q K.Row>K.Row.Head")]
    [InlineData("s: Deep<K.Row> during q", "K.Row.Head>q K.Row.Head>K.Row", "K.Row>q K.Row>K.Row.Head")]
    [InlineData("s: Heads<K.Row> during q, w: ref/K.Row during q", "K.Row>q K.Row.Head>q K.Row.Head>K.Row", "K.Row>K.Row.Head")]
    [InlineData(
        "s: One<K> during a, t: One<K> during b, v: ref/K.Pl(a) during b, w: ref/K.Pl(b) during a",
        "a>b K.Pl(a)>a K.Pl(a)>b b>a K.Pl(b)>a K.Pl(b)>b",
        "a>K.Pl(a) a>K.Pl(b) K.Pl(a)>K.Pl(b) b>K.Pl(a) b>K.Pl(b) K.Pl(b)>K.Pl(a)")]
    public void AWayOfALoanProvesNothing(string inputs, string proven, string ways)
    {
        var (c, body) = Built($"{StoredRows}func f<K>({inputs})\n    K is Lay\n    ()\n");
        var flow = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
        Assert.Equal((proven, ways), (Between(flow.Proven), Between((from, to) => Way(flow, from, to) && !flow.Proven(from, to))));

        string Between(Func<int, int, bool> leads) => Edges(flow, (from, to) => leads(from, to) && Name(flow, from) is not ("K" or "Input") && Name(flow, to) is not ("K" or "Input"));
    }

    // What is proven apart costs one more closure for each node, and a contract without such a way none.
    [Theory]
    [InlineData("Heads<K.Row>", 2)]
    [InlineData("ref/K.Row", 1)]
    public void AContractIsClosedOnceMorePerNodeWhereAWayIsNoPremise(string type, int closures)
    {
        foreach (var count in new[] { 16, 32 })
        {
            var (c, body) = Built($"{StoredRows}func f<K>({string.Join(", ", Enumerable.Range(0, count).Select(i => $"s{i}: {type} during q{i}"))})\n    K is Lay\n    ()\n");
            c.Binding.OriginProofMetrics = new();
            var flow = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
            Assert.InRange(flow.Origins.Length, count, count + 4);
            Assert.Equal(closures * flow.Origins.Length, c.Binding.OriginProofMetrics.ContractClosures);
        }
    }

    // SPEC 15.6.4 (PLAN G3383): what stands where a callable that `f` hands its body is given it, and where that may stand afterwards. `lock` is given what
    // stands at `M.G(p)`, or in the form that an identity gives this, for its `M.G(some)` may be that part; `locks` and `look` so what stands at the other's.
    // So may the parts at which `ev` is asked: the family's, for each `a`, and what `lock` returns, at its `l`. One call has one choice: what stands at one of
    // the parts comes to this one alone.
    // What `M` does not outlive, none of them leaves at an Origin that it chooses. `ev` keeps nothing past its shared receiver.
    [Theory]
    [InlineData("M.G(p) is Put<ref/i32 during q>", "M.G(a) M.G(l) M.G(p)", "", "M.G(a)|M M.G(a) p", "M.G(l)|M M.G(l) p", "M.G(p)|M M.G(p) p", "M.G(p) p q|M.G(p) p q")]
    [InlineData("M.G(p) is uniq/(ref/i32 during q) during p", "M.G(a) M.G(l)", " p q", "M.G(a)|M M.G(a) p", "M.G(l)|M M.G(l) p", " p q|M p q")]
    [InlineData("()", "M.G(a) M.G(l)", "", "M.G(a)|M M.G(a) p", "M.G(l)|M M.G(l) p")]
    public void ACallableIsGivenWhatStandsAtAPartThatItMayChoose(string constraint, string parts, string given, params string[] choices)
    {
        const string some = "M.G(some1) M.P(some1, some1) M.P(some1, some2)";
        var (c, body) = Built($"{Guarded}func f<M>(m: uniq/M during p, y: ref/i32 during q)\n    M is Gp\n    {constraint}\n    ()\n");
        var flow = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
        _ = c.Types.Handed(flow); // Then the groups have what a callable leaves at an Origin that it chooses.
        var groups = flow.StatedUnseen.ToArray().Chunk(flow.GroupWords).ToLookup(x => Names(to => Has(x, to), up: true), x => x[(2 * flow.Words)..]);
        Assert.Equal(
            choices.Select(x => x.Split('|')).Select(x => $"{Given(x[0])} > {x[1]}").Concat([$"M {parts} {some}{given} > p", $"M {some} > M {parts} {some} p"]).Order(StringComparer.Ordinal),
            groups.Select(x => $"{x.Key} > {Names(from => x.Any(into => Has(into, from)), up: false)}").Order(StringComparer.Ordinal));

        static string Given(string at) => at.IndexOf(" p q", StringComparison.Ordinal) is >= 0 and var end ? $"M {at[..end]}{(end > 0 ? " " : string.Empty)}{some}{at[end..]}" : $"M {at} {some}";

        string Names(Func<int, bool> has, bool up)
        {
            var nodes = Enumerable.Range(0, flow.Origins.Length).ToArray();
            return string.Join(" ", nodes.Where(x => Array.Exists(nodes, y => has(y) && (up ? Way(flow, x, y) : Way(flow, y, x)))).Select(x => Name(flow, x)).Order(StringComparer.Ordinal));
        }
    }

    // SPEC 15.6.4 (PLAN G3410): a callee whose body its call does not see is given what the declarations around it state too: `lock`, by `M is Gp` of the Contract
    // or the struct, which takes from the guard what `put` leaves there, and leaves it in M.
    [Theory]
    [InlineData("contract Hd<M>\n    M is Gp\n    func g(self: ref/Self, ", "ref/X", "    X is Hd<M>\n")]
    [InlineData("open struct Vb<M>\n    M is Gp\n    public init() => ()\n    public virtual func g(self: objref/Self, ", "objref/Vb<M>", "")]
    public void AnUnseenCalleeHasTheCallablesOfTheDeclarationsAroundIt(string declared, string receiver, string stated)
    {
        var (c, body) = Built($"{Guarded}{declared}m: uniq/M during p, y: ref/i32 during q) -> ()\n        M.G(p) is Put<ref/i32 during q>\n{(stated.Length == 0 ? "        ()\n" : string.Empty)}" +
            $"func f<M, X>(m: uniq/M during o, y: ref/i32 during r, d: {receiver})\n    M is Gp\n    M.G(o) is Put<ref/i32 during r>\n{stated}    d.g(m, y)\n");
        var flow = Called(c, body);
        var groups = flow.StatedUnseen.ToArray().Chunk(flow.GroupWords).ToArray();
        Assert.True(Brings("q", "M.G(p)") && Brings("M.G(p)", "M"), Groups(flow, flow.StatedUnseen));

        bool Brings(string from, string to) => Array.Exists(groups, x => Has(x, Node(from)) && Has(x[(2 * flow.Words)..], Node(to)));

        int Node(string name) => Enumerable.Range(0, flow.Origins.Length).Single(x => Name(flow, x) == name);
    }

    // n parts that an identity gives a form are nodes of no contract: each is closed once, however many parts at a choice may be one of them (lock's and look's).
    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void APartThatAPremiseAloneNamesIsClosedOnce(int count)
    {
        var parts = Enumerable.Range(0, count).ToArray();
        var (c, body) = Built($"{Guarded}func f<M>(m: uniq/M{string.Concat(parts.Select(static i => $", y{i}: ref/i32 during b{i}, z{i}: ref/i32 during a{i}"))})\n    M is Gp\n" +
            $"{string.Concat(parts.Select(static i => $"    M.P(a{i}, a{i}) is uniq/(ref/i32 during b{i}) during a{i}\n"))}    ()\n");
        c.Binding.OriginProofMetrics = new();
        var flow = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
        Assert.Equal(flow.Origins.Length + count, c.Binding.OriginProofMetrics.ContractClosures);
        output.WriteLine($"{count}: {c.Binding.OriginProofMetrics.FormedPlaces} places");
        Assert.InRange(c.Binding.OriginProofMetrics.FormedPlaces, 2 * count, 8 * count); // PLAN G3437: two of each form, for each part at a choice.
    }

    // What a family states is read once for a contract, however many requirements it hands its body.
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void WhatAFamilyStatesIsReadOnce(int count)
    {
        var (c, body) = Built($"contract Ev\n{string.Concat(Enumerable.Range(0, count).Select(static i => $"    func e{i}(self: ref/Self, x: ref/i32 during c) -> ()\n"))}" +
            "contract Gc\n    associate G(a) is Ev\nfunc f<M>(g: M.G(a), z: ref/i32 during a)\n    M is Gc\n    ()\n");
        c.Binding.OriginProofMetrics = new();
        _ = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
        Assert.Equal(2, c.Binding.OriginProofMetrics.FamilyReadings); // M.G at f's Origin and at the family's own; the identities are asked of the signature's form alone.
    }

    // SPEC 15.6.4: n identities that lead from the result, in the order written, to the part of another declaration.
    [Theory]
    [InlineData(32, "")]
    [InlineData(64, "")]
    [InlineData(128, "")]
    [InlineData(32, ".(Src).Item")]
    [InlineData(64, ".(Src).Item")]
    [InlineData(128, ".(Src).Item")]
    public void AChainOfIdentitiesReadsEachTieAFewTimes(int count, string projection)
    {
        var names = string.Join(", ", Enumerable.Range(0, count).Select(static i => $"Q{i}"));
        var clauses = $"{string.Concat(Enumerable.Range(1, count - 1).Select(i => $"    Q{i} is Src\n    Q{i - 1} is Q{i}{projection}\n"))}    Q{count - 1} is W.(Src).Item\n";
        var (c, body) = Built($"contract Src\n    associate Item\ncontract Give<E, W>\n    func g<{names}>(self: ref/Self, e: E) -> Q0\n        W is Src\n{clauses.Replace("    ", "        ")}" +
            $"func f<X, W, {names}>(x: ref/X, y: ref/i32 during b)\n    X is Give<ref/i32 during b, W>\n    W is Src\n{clauses}    let r = x.g<{names}>(y)\n");
        c.Binding.OriginProofMetrics = new();
        _ = Called(c, body);
        output.WriteLine($"{count}{projection}: {c.Binding.OriginProofMetrics.TieReadings} ties read");
        Assert.InRange(c.Binding.OriginProofMetrics.TieReadings, count, 12 * count);
    }

    // Two projections of a Type that has a part at 2^n places are compared by its distinct parts.
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void ProjectionsOfASharedPartAreComparedOncePerPart(int depth)
    {
        var (c, body) = Built($"contract Gc<E>\n    associate G(a) for uniq/Self during a\n    func lock(self: uniq/Self during a) -> Self.G(a)\n" +
            $"func f<M>(m: uniq/M during a, x: M.(Gc<{Doubled("b")}>).G(a), y: M.(Gc<{Doubled("c")}>).G(d), p: (ref/i32 during a, ref/i32 during b, ref/i32 during c, ref/i32 during d))\n" +
            $"    M is Gc<{Doubled("b")}>\n    M is Gc<{Doubled("c")}>\n    origin b outlives c\n    origin c outlives b\n    origin a outlives d\n    origin d outlives a\n    ()\n");
        c.Binding.OriginProofMetrics = new();
        _ = c.Types.Premises(body.Key.Decl!, null, body.Key.Decl, []);
        output.WriteLine($"{depth}: {c.Binding.OriginProofMetrics.ComparedParts} parts compared");
        Assert.InRange(c.Binding.OriginProofMetrics.ComparedParts, depth, 40 * depth);

        string Doubled(string origin) => Enumerable.Range(0, depth).Aggregate($"ref/i32 during {origin}", static (part, _) => $"({part}, {part})");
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

    // A nested body's row between `b`, `c` and `d`: its edges, then the groups that have two of them.
    private static string Formed(ContractRow row)
    {
        Assert.Equal(FlowState.Whole, row.State);
        var flow = row.Premises;
        var shown = Enumerable.Range(0, flow.Origins.Length).Where(x => flow.Origins[x] is { Kind: OriginKind.Parameter, Name: "b" or "c" or "d" }).OrderBy(x => Name(flow, x), StringComparer.Ordinal).ToArray();
        var found = shown.SelectMany(from => shown.Where(to => to != from && row.Edge(from, to)).Select(to => $"{Name(flow, from)}>{Name(flow, to)}")).ToList();
        for (var start = 0; start < row.Unseen.Length; start += flow.GroupWords)
        {
            var entry = start;
            var names = shown.Where(x => InGroup(flow, row.Unseen[entry..], x)).Select(x => Name(flow, x)).ToArray();
            if (names.Length > 1)
            {
                found.Add($"{{{string.Join(" ", names)}}}");
            }
        }

        return string.Join(" ", found.Distinct().Order(StringComparer.Ordinal));
    }

    private static string DeepBodies(int count)
    {
        const string Callable = "(ref/i32 during b) -> ref/i32 during c";
        var source = new StringBuilder($"func f(p: ref/i32 during b, h0: ref/({Callable})) -> ref/i32 during c\n    origin b outlives c\n");
        for (var i = 1; i <= count; i++)
        {
            var indent = new string(' ', 4 * i);
            source.Append($"{indent}func g{i}(x{i}: ref/i32 during b, h{i}: ref/({Callable})) -> ref/i32 during c\n{indent}    let k{i}: {Callable} = func (y{i}: ref/i32 during b) -> ref/i32 during c => y{i}\n");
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
        var source = new StringBuilder("func f(p: ref/i32 during b, q: ref/i32 during c, n: i32)\n    origin b outlives c\n");
        for (var i = 1; i <= count; i++)
        {
            source.Append($"    func g{i}(m: i32, x: ref/i32 during b) -> ref/i32 during c\n{(i == count / 2 ? "        if m == 0\n            return x\n" : string.Empty)}        return g{(i % count) + 1}(m - 1, x)\n");
        }

        return source.Append("    _ = g1(n, p)\n").ToString();
    }

    private static string DagOfLocals(string binding, int depth)
    {
        var source = new StringBuilder($"func f(p: ref/i32 during b, k: bool)\n    let z = 1\n    let other = z@ref\n    {binding} a0 = p\n    {binding} b0 = p\n");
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

    // A projection of a projection, by the names of the locals whose Types are its innermost part, then each `T.X` around it, which no source Type can write.
    private static BoundType Chain(Compilation c, MirBody body, string steps)
        => steps.Split(' ').Select(name => body.Locals.ToArray().Single(x => x.Name == name).Type!)
            .Aggregate((subject, step) => c.Types.Rebuild(step, [subject, step.Components[1]], step.Origin, [.. step.OriginArguments]));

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

    private static bool Has(ulong[] nodes, int node) => (nodes[node >> 6] & (1UL << node)) != 0;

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
