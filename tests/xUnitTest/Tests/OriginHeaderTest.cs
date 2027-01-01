// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.3.4: the Origin header of a named callable, `func f {origin a} (..)`: a function's, a constructor's, a requirement's and an accessor's.
// Braces that are no header are in OriginSyntaxDiagnosticTest.
public class OriginHeaderTest
{
    private const string Page = "struct Page {origin s}\n    public let line: ref{s}/i32\n    public init(line: ref{s}/i32) => self.line = line\n";
    private const string Two = "struct Two {origin left, origin right}\n    public let a: ref{left}/i32\n    public let b: ref{right}/i32\n    public init(a: ref{left}/i32, b: ref{right}/i32)\n        self.a = a\n        self.b = b\n";
    private const string Lens = "struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\ncontract Lens\n    associate Out{origin n}\n";
    private const string Base = "open struct Base\n    public init() => ()\n    public virtual func pick {origin e} (self: objref/Self, all: ref/Array<ref{e}/i32>) -> ref{e}/i32 => all[0]@follow\n";
    private const string Sub = "struct Sub: Base\n    public init() : base() => ()\n    override func pick";
    private const string Keep = "func keep<T> {origin a} (x: T, all: ref/Array<ref{a}/i32>) -> ref{a}/i32 => all[0]@follow\n";
    private const string Tree = "struct Tree<T> {origin o}\n    public struct Node<U>\n        public let at: ref{o}/i32\n        public let tag: U\n        public init(at: ref{o}/i32, tag: U)\n            self.at = at\n            self.tag = tag@move\n    public struct Leaf\n        public let at: ref{o}/i32\n        public init(at: ref{o}/i32) => self.at = at\n";
    private const string Main = "\npublic func main() => ()\n";
    private const string Names = ", first declaration";

    // The Names of the header are the Origins of the signature, in its order, and stand for one Origin each wherever the signature, its clauses, its
    // body and a nested function name them. The same text with the declaration at the first use says the same.
    [Theory]
    [InlineData("func f {origin a} (x: ref/Array<ref{a}/i32>) -> ref{a}/i32 => x[0]@follow", "func f(x: ref/Array<ref{origin a}/i32>) -> ref{a}/i32 => x[0]@follow", "a: ref{x}/Kimi.Array<ref{a}/i32>, ref{a}/i32")]
    [InlineData("func f {origin a} (x: ref{a}/ref{a}/i32) -> ref{a}/i32 => x@follow", "func f(x: ref{origin a}/ref{a}/i32) -> ref{a}/i32 => x@follow", "a: ref{a}/ref{a}/i32, ref{a}/i32")]
    [InlineData("func f<T> {origin a} (x: uniq/Array<ref{a}/T>, p: ref{a}/T) => x.append(p)", "func f<T>(x: uniq/Array<ref{origin a}/T>, p: ref{a}/T) => x.append(p)", "a: uniq{x}/Kimi.Array<ref{a}/T>, ref{a}/T, ()")]
    [InlineData("func f {origin a} () -> Option<ref{a}/i32> => .None", "func f() -> Option<ref{origin a}/i32> => .None", "a: Kimi.Option<ref{a}/i32>")]
    [InlineData("func f {origin a} (x: ref/Array<ref{a}/i32>) -> i32\n    let y: ref{a}/i32 = x[0]@follow\n    return y@follow", "func f(x: ref/Array<ref{origin a}/i32>) -> i32\n    let y: ref{a}/i32 = x[0]@follow\n    return y@follow", "a: ref{x}/Kimi.Array<ref{a}/i32>, i32")]
    [InlineData("func f {origin a} (x: uniq/ref{a}/i32, y: ref/i32) -> ()\n    y outlives a\n    x@follow = y", "func f(x: uniq/ref{origin a}/i32, y: ref/i32) -> ()\n    y outlives a\n    x@follow = y", "a: uniq{x}/ref{a}/i32, ref{y}/i32, ()")]
    [InlineData("func f {origin a} (x: ref/ref{a}/i32) -> ref{a}/i32\n    func g(v: ref{a}/i32) -> ref{a}/i32 => v\n    return g(x@follow)", "func f(x: ref/ref{origin a}/i32) -> ref{a}/i32\n    func g(v: ref{a}/i32) -> ref{a}/i32 => v\n    return g(x@follow)", "a: ref{x}/ref{a}/i32, ref{a}/i32")]
    [InlineData("func f {origin a} (x: ref/ref{a}/i32, n: i32) -> ref{a}/i32\n    if n == 0\n        return x@follow\n    return f(x, n - 1)", "func f(x: ref/ref{origin a}/i32, n: i32) -> ref{a}/i32\n    if n == 0\n        return x@follow\n    return f(x, n - 1)", "a: ref{x}/ref{a}/i32, i32, ref{a}/i32")]
    [InlineData("func f {origin a, origin b,} (x: ref/Array<Two{left: a, right: b}>) -> Two{left: b, right: a} => Two.init(x[0].b, x[0].a)\n" + Two, "func f(x: ref/Array<Two{left: origin a, right: origin b}>) -> Two{left: b, right: a} => Two.init(x[0].b, x[0].a)\n" + Two, "a b: ref{x}/Kimi.Array<Two{left: a, right: b}>, Two{left: b, right: a}")]
    public void TheHeaderDeclaresTheOriginsOfTheSignature(string header, string inside, string signature)
    {
        Assert.Equal(signature, Signature(header));
        Assert.Equal(signature, Signature(inside));
    }

    [Theory]
    [InlineData("contract Chooser\n    func choose {origin e} (self: ref/Self, all: ref/Array<ref{e}/i32>) -> ref{e}/i32\nstruct Last\n    Self is Chooser\n    public init() => ()\n    public func choose {origin z} (self: ref/Self, all: ref/Array<ref{z}/i32>) -> ref{z}/i32 => all[0]@follow\nfunc run<C> {origin q} (c: ref/C, all: ref/Array<ref{q}/i32>) -> ref{q}/i32\n    C is Chooser\n    return c.choose(all)")]
    [InlineData("struct Bag {origin s}\n    public let first: ref{s}/i32\n    public init {origin o} (list: ref/Array<ref{o}/i32>)\n        o outlives s\n        self.first = list[0]@follow")]
    [InlineData(Two + "struct Pair {origin s}\n    var two: Option<Two{left: s, right: s}>\n    public init() => self.two = .None\n    public computed both: Option<Two{left: s, right: s}>\n        get(self: ref/Self) => .None\n        set {origin v} (self: uniq/Self, value: Option<Two{left: v, right: v}>) => ()")]
    [InlineData("struct Slot {origin s}\n    public var at: ref{s}/i32\n        get\n        set {origin v} (self: uniq/Self, value: ref{v}/i32)\n            v outlives s\n            s outlives v\n            storage = value\n    public init(at: ref{s}/i32) => self.at = at")]
    [InlineData(Base + Sub + "(self: objref/Self, all: ref/Array<ref{e}/i32>) -> ref{e}/i32 => all[1]@follow")]
    [InlineData(Keep + "specialize func keep<i8>(x: i8, all: ref/Array<ref{a}/i32>) -> ref{a}/i32 => all[1]@follow")]
    [InlineData(Keep + "specialize func keep<i8> {origin a} (x: i8, all: ref/Array<ref{a}/i32>) -> ref{a}/i32 => all[1]@follow", "InvalidOriginBinding_Kd 2:34 a")]
    [InlineData(Base + Sub + " {origin e} (self: objref/Self, all: ref/Array<ref{e}/i32>) -> ref{e}/i32 => all[1]@follow", "InvalidOriginBinding_Kd 6:32 e")]
    [InlineData(Base + Sub + " {origin z} (self: objref/Self, all: ref/Array<ref{e}/i32>) -> ref{e}/i32 => all[1]@follow", "InvalidOriginBinding_Kd 6:32 z")]
    public void EachNamedCallableTakesAHeaderButASpecializationAndAnOverride(string source, string records = "") => Assert.Equal(records, Records(source));

    // 15.3.4: an Origin is declared once in its scope and hides no visible Origin, parameter or local; the uses of a refused Name rest on its record.
    [Theory]
    [InlineData("func f {origin a, origin a} (x: ref{a}/ref{a}/i32) -> ref{a}/i32 => x@follow", "DuplicateBinding_Kd 1:26 a" + Names)]
    [InlineData("func f {origin a} (x: ref{origin a}/ref{a}/i32) -> ref{a}/i32 => x@follow", "DuplicateBinding_Kd 1:34 a" + Names)]
    [InlineData("func f {origin x} (x: ref{x}/ref{x}/i32) -> ref{x}/i32 => x@follow", "DuplicateBinding_Kd 1:16 x" + Names)]
    [InlineData("struct S {origin s}\n    let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func f {origin s} (self: ref/Self, x: ref/ref{s}/i32) -> ref{s}/i32 => x@follow", "DuplicateBinding_Kd 4:27 s, Origin slot")]
    [InlineData("func o {origin a} (x: ref/ref{a}/i32) -> ref{a}/i32\n    func f {origin a} (v: ref/ref{a}/i32) -> ref{a}/i32 => v@follow\n    return f(x)", "DuplicateBinding_Kd 2:20 a, Origin slot")]
    [InlineData("func o() -> i32\n    let a: i32 = 1\n    func f {origin a} (x: ref/ref{a}/i32) -> ref{a}/i32 => x@follow\n    return a", "DuplicateBinding_Kd 3:20 a" + Names)]
    [InlineData("func f {origin a} (x: ref{a}/ref{b}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "MissingOriginBinding_Kd 1:34 b")]
    [InlineData("func f {origin a, origin a} (x: ref{a}/ref{a}/i32) -> ref{a}/i32 => x@follow\nfunc g(x: ref/ref/i32) -> i32\n    let y = f(x)\n    return y@follow", "DuplicateBinding_Kd 1:26 a" + Names)]
    public void ANameOfAHeaderIsDeclaredOnce(string source, string records) => Assert.Equal(records, Records(source));

    // 15.3.4 (Superfluous declarations): a Name that an input's Name says, or an omission, and one that nothing of the signature uses; `text` is the
    // program after the one repair, which has no record, or null where the record offers none.
    [Theory]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref/i32) -> ref{a}/i32 => x", "1:16 the Name x says this Origin: {x}", "func f(x: ref/i32, y: ref/i32) -> ref{x}/i32 => x")]
    [InlineData("func f {origin a} (x: uniq{a}/i32) -> i32 => x@follow", "1:16 the Name x says this Origin: {x}", "func f(x: uniq/i32) -> i32 => x@follow")]
    [InlineData("func f {origin a} (x: (ref{a}/i32), y: ref/i32) -> ref{y}/i32\n    a outlives y\n    let z: ref{a}/i32 = x\n    return z", "1:16 the Name x says this Origin: {x}", "func f(x: (ref/i32), y: ref/i32) -> ref{y}/i32\n    x outlives y\n    let z: ref{x}/i32 = x\n    return z")]
    [InlineData("func f {origin a} (x: Slice<i32>{a}) -> Slice<i32>{a} => x", "1:16 the Name x says this Origin: {x.source}", "func f(x: Slice<i32>) -> Slice<i32>{x.source} => x")]
    [InlineData("func f {origin a} (x: uniq/ref/Page{a}) -> ref{a}/i32 => x@follow.line\n" + Page, "1:16 the Name x says this Origin: {x.s}", "func f(x: uniq/ref/Page) -> ref{x.s}/i32 => x@follow.line\n" + Page)]
    [InlineData("func f {origin a, origin b} (x: Two{left: a}, y: ref/Array<ref{b}/i32>) -> ref{a and b}/i32 => x.a\n" + Two, "1:16 the Name x says this Origin: {x.left}", "func f {origin b} (x: Two, y: ref/Array<ref{b}/i32>) -> ref{x.left and b}/i32 => x.a\n" + Two)]
    [InlineData("func f {origin b, origin a} (x: Two{right: static, left: a}, y: ref/Array<ref{b}/i32>) -> ref{b}/i32 => y[0]@follow\n" + Two, "1:26 the Name x says this Origin: {x.left}", "func f {origin b} (x: Two{right: static}, y: ref/Array<ref{b}/i32>) -> ref{b}/i32 => y[0]@follow\n" + Two)]
    [InlineData("struct Own {origin o}\n    public struct In\n        public let at: ref{o}/i32\n        public init(at: ref{o}/i32) => self.at = at\nfunc f {origin a} (x: Own{a}.In) -> ref{a}/i32 => x.at", "5:16 the Name x says this Origin: {x.o}", "struct Own {origin o}\n    public struct In\n        public let at: ref{o}/i32\n        public init(at: ref{o}/i32) => self.at = at\nfunc f(x: Own.In) -> ref{x.o}/i32 => x.at")]
    [InlineData("contract Get\n    func get {origin e} (self: ref/Self, x: ref{e}/i32) -> ref{e}/i32", "2:22 the Name x says this Origin: {x}", "contract Get\n    func get(self: ref/Self, x: ref/i32) -> ref{x}/i32")]
    [InlineData("struct Q\n    let n: i32\n    public init(n: i32) => self.n = n\n    public computed m: i32\n        get {origin o} (self: ref{o}/Self) => self.n", "5:21 the Name self says this Origin: {self}", "struct Q\n    let n: i32\n    public init(n: i32) => self.n = n\n    public computed m: i32\n        get(self: ref/Self) => self.n")]
    [InlineData("func f {origin a} (x: ref{a}/i32) -> ref{a}/i32\n    let g = func [] (x: ref{a}/i32) -> i32 => x@follow\n    _ = g(x)\n    return x", "1:16 the Name x says this Origin: {x}", null)]
    [InlineData("open struct Base\n    public init() => ()\n    public virtual func pick {origin e} (self: objref/Self, x: ref{e}/i32) -> ref{e}/i32 => x", "3:38 the Name x says this Origin: {x}", null)]
    [InlineData("func f<T> {origin a} (t: T, x: ref{a}/i32) -> ref{a}/i32 => x\nspecialize func f<i8>(t: i8, x: ref/i32) -> ref{a}/i32 => x", "1:19 the Name x says this Origin: {x}", null)]
    [InlineData("func f {origin a} (x: ref{a}/i32) -> ref{a}/i32\n    func g(v: ref{a}/i32) -> ref{a}/i32 => v\n    return g(x)", "1:16 the Name x says this Origin: {x}", "func f(x: ref/i32) -> ref{x}/i32\n    func g(v: ref{x}/i32) -> ref{x}/i32 => v\n    return g(x)")]
    [InlineData("func f {origin a} (x: ref/Array<ref{a}/i32>) -> isize => x.length", "1:16 an omitted Origin is new for each call too", "func f(x: ref/Array<ref/i32>) -> isize => x.length")]
    [InlineData("func f {origin a, origin b} (x: ref/ref{a}/i32, y: ref/obj/Page{b}) -> ref{b}/i32 => y.line\n" + Page, "1:16 an omitted Origin is new for each call too", "func f {origin b} (x: ref/ref/i32, y: ref/obj/Page{b}) -> ref{b}/i32 => y.line\n" + Page)]
    // A path names the input's Type at any segment, behind Type arguments and `::` too.
    [InlineData("func f {origin a} (x: Tree<i32>{a}.Node<isize>) -> ref{a}/i32 => x.at\n" + Tree, "1:16 the Name x says this Origin: {x.o}", "func f(x: Tree<i32>.Node<isize>) -> ref{x.o}/i32 => x.at\n" + Tree)]
    [InlineData("func f {origin a} (x: ref/Tree<i32>{a}.Node<isize>) -> isize => x.tag\n" + Tree, "1:16 the Name x says this Origin: {x.o}", "func f(x: ref/Tree<i32>.Node<isize>) -> isize => x.tag\n" + Tree)]
    [InlineData("func f {origin a} (x: ::Tree<i32>{a}.Leaf) -> ref{a}/i32 => x.at\n" + Tree, "1:16 the Name x says this Origin: {x.o}", "func f(x: ::Tree<i32>.Leaf) -> ref{x.o}/i32 => x.at\n" + Tree)]
    // A nested parameter and an inner local may have the Name (SPEC 15.3.4): their uses are none of the header's.
    [InlineData("func f {origin a} (x: ref{a}/i32) -> ref{a}/i32\n    func g(a: ref/i32) -> ref{a}/i32 => a\n    return g(x)", "1:16 the Name x says this Origin: {x}", "func f(x: ref/i32) -> ref{x}/i32\n    func g(a: ref/i32) -> ref{a}/i32 => a\n    return g(x)")]
    [InlineData("func f {origin a} (x: ref{a}/i32) -> ref{a}/i32\n    let g = func [] (a: ref/i32) -> ref{a}/i32 => a\n    return g(x)", "1:16 the Name x says this Origin: {x}", "func f(x: ref/i32) -> ref{x}/i32\n    let g = func [] (a: ref/i32) -> ref{a}/i32 => a\n    return g(x)")]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: Option<ref/i32>) -> i32\n    match y\n        .Some(let a)\n            let z: ref{a}/i32 = a\n            return z@follow + x@follow\n        .None => return x@follow", "1:16 the Name x says this Origin: {x}", "func f(x: ref/i32, y: Option<ref/i32>) -> i32\n    match y\n        .Some(let a)\n            let z: ref{a}/i32 = a\n            return z@follow + x@follow\n        .None => return x@follow")]
    [InlineData("func f {origin a} (x: ref/Array<ref{a}/i32>) -> isize\n    func g(a: ref/i32) -> ref{a}/i32 => a\n    let n: i32 = 1\n    _ = g(n)\n    return x.length", "1:16 an omitted Origin is new for each call too", "func f(x: ref/Array<ref/i32>) -> isize\n    func g(a: ref/i32) -> ref{a}/i32 => a\n    let n: i32 = 1\n    _ = g(n)\n    return x.length")]
    [InlineData("func f {origin a} (x: ref/Array<ref{a}/i32>) -> isize\n    if x.length > 1\n        let n: isize = 1\n        let a = n@ref\n        let z: ref{a}/isize = a\n        return z@follow\n    return x.length", "1:16 an omitted Origin is new for each call too", "func f(x: ref/Array<ref/i32>) -> isize\n    if x.length > 1\n        let n: isize = 1\n        let a = n@ref\n        let z: ref{a}/isize = a\n        return z@follow\n    return x.length")]
    [InlineData("func f<s/T> {origin a} (x: s{a}/i32, y: s/T) -> i32\n    s is ref or uniq\n    return x@follow", "1:21 an omitted Origin is new for each call too", "func f<s/T>(x: s/i32, y: s/T) -> i32\n    s is ref or uniq\n    return x@follow")]
    [InlineData("func f<T is ref{a}/i32 and Copy> {origin a} (v: T, y: ref{a}/i32) -> ref{a}/i32 => y", "1:42 the Name y says this Origin: {y}", "func f<T is ref{y}/i32 and Copy>(v: T, y: ref/i32) -> ref{y}/i32 => y")]
    [InlineData("func f {origin a} (x: i32) -> i32\n    let y: Option<ref{a}/i32> = .None\n    return x", "1:16 a stands in no input and not in the result", null)]
    [InlineData("func f<T is ref{a}/i32> {origin a} (x: T) -> i32 => 0", "1:33 a stands in no input and not in the result", null)]
    [InlineData("struct Bag {origin s}\n    public let n: i32\n    public init {origin o} (n: i32)\n        s outlives o\n        self.n = n", "3:25 o stands in no input and not in the result", null)]
    public void ANameThatTheSignatureDoesNotNeedIsAnError(string source, string record, string? text)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source + Main).Diagnostics);
        var start = error.Span!.Value.Start;
        Assert.Equal((nameof(DiagnosticCode.InvalidOriginBinding_Kd), record), (error.Code, $"{source.AsSpan(0, start).Count('\n') + 1}:{start - source.LastIndexOf('\n', start)} {error.Label}"));
        if (text is null)
        {
            Assert.Null(error.Repairs);
            return;
        }

        Assert.Equal(text + Main, UnnecessaryUnsafeBlockTest.Apply(source + Main, Assert.Single(error.Repairs!).Edits));
        Assert.Equal(string.Empty, Records(text));
    }

    // The same rule's other side: a Name at two places, in the result alone, or at a place where an omission means another Origin or none.
    [Theory]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> i32 => 0")]
    [InlineData("func f {origin a} (x: ref/ref{a}/i32) -> ref{a}/i32 => x@follow")]
    [InlineData("func f {origin a, origin b} (x: Option<ref{a and b}/i32>) -> i32 => 0")]
    [InlineData("func f {origin a} (x: uniq/Array<(ref{a}/i32) -> ()>) => x.clear()")]
    [InlineData("func f<s/T> {origin a} (x: s{a}/T) -> i32\n    s is ref or uniq\n    return 0")]
    [InlineData("func f<s/T> {origin a} (x: Option<s{a}/T>) -> i32\n    s is ref or uniq\n    return 0")]
    [InlineData("func f<s/T> {origin a} (x: s{a}/i32, y: s/T, z: ref{static}/i32) -> ref{a}/i32\n    s is ref or uniq\n    return z")]
    [InlineData("struct S {origin s}\n    let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func f {origin o} (self: ref/Self, x: Self{o}) -> i32 => x.v@follow")]
    [InlineData(Lens + "func f<L> {origin a} (x: L.(Lens).Out{a}, n: i32) -> i32\n    L is Lens\n    return n")]
    [InlineData("contract Source\n    associate Item\n" + Lens + "func f<T> {origin k} (x: ref/T, y: Option<ref{k}/i32>) -> i32\n    T is Source\n    T.(Source).Item is Cursor{k}\n    return 0")]
    [InlineData("func f<T is ref{a}/i32> {origin a} (x: T, y: Option<ref{a}/i32>) -> i32 => 0")]
    [InlineData("func f {origin a} (x: (ref/Array<ref{a}/i32>) -> i32, y: () -> Option<ref{a}/i32>) -> i32 => 0")]
    [InlineData("func f {origin a} (x: ref/Array<(Array<ref{a}/i32>) -> i32>) -> i32 => 0")]
    public void ANameThatNothingElseSaysStands(string source) => Assert.Equal(string.Empty, Records(source));

    // SPEC 15.4.2: the path of a Contract reference has no completion, so the one place of a Name there is none where the input could omit it. The
    // projection is valid and refused in the other spelling too (PLAN G3678), which is all that these say.
    [Theory]
    [InlineData("func f {origin a} (x: Glass.(Outer{a}.K).Item) -> i32 => 0", "UnprovenConstraint_Kd Glass.(Outer{a}.K).Item")]
    [InlineData("func f(x: Glass.(Outer{origin a}.K).Item) -> i32 => 0", "UnprovenConstraint_Kd Glass.(Outer{origin a}.K).Item")]
    [InlineData("func f(x: Glass.(Outer.K).Item) -> i32 => 0", "InvalidOriginBinding_Kd Outer.K")]
    [InlineData("func f {origin a} (x: Glass.(Outer{a}.Mid<i32>.K).Item) -> i32 => 0", "UnprovenConstraint_Kd Glass.(Outer{a}.Mid<i32>.K).Item")]
    [InlineData("func f {origin a} (x: Glass.(::Outer{a}.Two{static}.K).Item) -> i32 => 0", "UnprovenConstraint_Kd Glass.(::Outer{a}.Two{static}.K).Item")]
    public void ThePathOfAContractReferenceOmitsNoOrigin(string source, string record)
    {
        const string Types = "struct Outer {origin o}\n    public contract K\n        associate Item\n    public struct Mid<T>\n        public contract K\n            associate Item\n    public struct Two {origin m}\n        public contract K\n            associate Item\n" +
            "struct Glass\n    Self is Outer{origin n}.K\n    associate Outer{n}.K.Item is Option<ref{n}/i32>\n    Self is Outer{origin p}.Mid<i32>.K\n    associate Outer{p}.Mid<i32>.K.Item is Option<ref{p}/i32>\n    Self is Outer{origin q}.Two{origin r}.K\n    associate Outer{q}.Two{r}.K.Item is Option<ref{q}/i32>\n";
        Assert.Equal(record, string.Join(" | ", DiagnosticCorpus.LocatedRecords(Types + source + Main).Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2].Split(',')[0]}")));
    }

    // 15.3.4, 23.1.2: over a failed clause that names it, a Name that stands at an input's own borrow is known, as where that layer declares it.
    [Theory]
    [InlineData("func f {origin a} (x: ref{a}/ref{a}/i32, y: ref/i32) -> ref{a}/i32\n    a outlives nosuch\n    return y")]
    [InlineData("func f(x: ref{origin a}/ref{a}/i32, y: ref/i32) -> ref{a}/i32\n    a outlives nosuch\n    return y")]
    public void AFailedClauseLeavesTheOwnBorrowKnown(string source)
        => Assert.Equal(["MissingOriginBinding_Kd 2", "UnprovenOriginRelation_Kd 3"], DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => x.Split(':')[0]));

    // 23.1.2: how often a signature with a lost input, or whose header lost an entry, uses a Name is not known, and refused braces say nothing of it. A
    // parameter has a Name (SPEC 2.5).
    [Theory]
    [InlineData("func f {origin a} (_: ref{a}/i32) -> ref{a}/i32 => $abort(\"no\")", "ExpectedSyntax_Kd 1:20 _")]
    [InlineData("func f {origin a} (n: ref/ref{a}/i32, _: i32) -> i32 => 0", "ExpectedSyntax_Kd 1:39 _")]
    [InlineData("func f {origin a, b} (x: ref/ref{a}/i32, y: ref/ref{b}/i32) -> ref{b}/i32 => y@follow", "ExpectedSyntax_Kd 1:19 b")]
    [InlineData("struct S\n    public computed n: i32\n        get {origin o} => 0", "MissingSyntax_Kd 3:12 ")]
    [InlineData("func f {origin a} (x: Slice<i32>{nosuch: a}) -> i32 => 0", "InvalidOriginBinding_Kd 1:23 Slice<i32>{nosuch: a}")]
    [InlineData("func f {origin a} (x: raw{a}/i32) -> i32 => 0", "InvalidOriginBinding_Kd 1:23 raw{a}/i32")]
    public void ANameWhoseUsesAreNotKnownIsNotJudged(string source, string records) => Assert.Equal(records, Records(source));

    // 23.1.2: the rule reads the braces alone, so a Type that fails for its arguments or its target has its own record beside the header's.
    [Theory]
    [InlineData("func f {origin a} (x: Tree{a}) -> i32 => 0\n" + Tree, "InvalidOriginBinding_Kd 1:16 | InvalidTypeFormation_Kd 1:23")]
    [InlineData("func f {origin a} (x: objref{a}/ref/i32) -> i32 => 0", "InvalidOriginBinding_Kd 1:16 | InvalidTypeFormation_Kd 1:23")]
    public void ANameIsJudgedBesideAFailureOfTheTypeItself(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3)[..2]))));

    [Theory]
    [InlineData("func f<T> {origin a, origin b} (x: ref/ref{a}/T, y: ref/ref{b}/T) -> ref{a and b}/T => x@follow")]
    [InlineData("func f<T is Copy and Owned> {origin a} (x: ref{a}/T, y: ref{a}/T) -> ref{a}/T => x")]
    [InlineData("struct Bag\n    public init {origin o} (list: ref/ref{o}/i32, p: ref{o}/i32) => ()")]
    [InlineData("contract K\n    func f {origin a} (self: ref/Self, x: ref/ref{a}/i32) -> ref{a}/i32")]
    [InlineData("struct S\n    public computed n: i32\n        get(self: ref/Self) => 0\n        set {origin v} (self: uniq/Self, value: (ref{v}/i32, ref{v}/i32)) => ()")]
    public void AWrittenHeaderReadsBackAsItIs(string source)
    {
        var c = Compilation.CreateForTest();
        c.CollectHover = true;
        c.Kotonoha.AddSource(new("main.kimi", source));
        Assert.Empty(TestDiagnostics.Of(c));
        var header = source[source.IndexOf(" {origin", StringComparison.Ordinal)..(source.IndexOf('}', StringComparison.Ordinal) + 3)];
        var written = ParseTestHelper.Unparse(c.Kotonoha);
        Assert.Contains(header, written, StringComparison.Ordinal);
        Assert.Equal(written, ParseTestHelper.Unparse(ParseTestHelper.ParseSuccess(written)));
        Assert.Contains(header, HoverBuilder.Header(c.HoverAnchors.Select(static x => x.Syntax).Last(static x => x is FunctionKoto or PropertyKoto)), StringComparison.Ordinal);
    }

    private static string Records(string source) => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main));

    // The Origins and the Types of `f` in a program without a record.
    private static string Signature(string source)
    {
        var c = MinimalEmissionTest.Analyze(source + Main);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, source + "\n" + MinimalEmissionTest.Describe(c));
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        return $"{string.Join(' ', function.Origins)}: {string.Join(", ", function.Parameters.Select(static x => x.Type).Append(function.ReturnType).Select(x => x is null ? "()" : c.Binding.HoverTypeName(x.TypeOf()!)))}";
    }
}
