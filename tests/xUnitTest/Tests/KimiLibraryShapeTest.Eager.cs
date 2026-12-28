// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections;
using System.Reflection;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Compiler.Target;
using Xunit;

namespace XunitTest;

// PLAN G949 Stage 2 U2b-1 (design u2-design 2.7; rows e1 and e2; labels back\notes\l1-s2\u2b-impl\labels.md): the library's remaining lazy
// facts are made when the library is made, so a later pass or reader writes none on a library object (the eager remainder beside S1-1's
// B1 steps, k4).
public partial class KimiLibraryShapeTest
{
    private const string TwoPicks = "func pick<T>(value: ref/T) -> i32\n    T is not Owned\n    return 1\nfunc pick<T>(value: ref/T, tag: i32 = 0) -> string => \"two\"\n";

    // SPEC 10.1 "Selection reads no Origin": one program for each place that judges in a selection's view (BindingScope.SelectionView), each with a
    // library declaration of its own there, whose scope the view asks what the declaration states (DeclarationProves).
    private static readonly (string Place, string Source)[] Selections =
    [
        ("a call", TwoPicks + "func use(x: ref/Option<i32>) -> string\n    let r = pick(x)\n    return r@move\n"),
        ("a function reference", "func pick<T>(value: ref/T) -> i32\n    T is Owned\n    return 1\nfunc use() -> i32\n    let f: (ref/Result<i32, i32>) -> i32 = pick\n    return 0\n"),
        ("a Function Item", TwoPicks + "func use() -> string\n    let f = Intrinsics.makeRc<i32>\n    let r = pick(f)\n    return r@move\n"),
        ("a call in an argument", TwoPicks + "func take(x: i32) -> i32 => x\nfunc take(x: string, tag: i32 = 0) -> string => x@move\nfunc use(x: ref/FromEnd<i32>) -> string\n    let r = take(pick(x))\n    return r@move\n"),
        ("a value call's argument", TwoPicks + "func use<F>(f: F, x: ref/RangeIterator<i32>) -> i32\n    F is Callable<(string) -> i32>\n    return f(pick(x))\n"),
        ("an operator's conformance", "struct M<T>\n    Self is Addable<i64>\n    Self is Addable<i32> when T is Owned\n        associate Addable<i32>.Output is i32\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 1\n    associate Addable<i64>.Output is string\n    public let v: T\n    public init(v: T) => self.v = v@move\n    public func added(self: ref/Self, right: ref/i64) -> string => \"two\"\nfunc use(v: Range<i32, i32>, k: i32) -> i32\n    let m = M.init(v@move)\n    return m + k\n"),
        ("an operator's other operand", "func pick<T>(value: ref/T) -> i32\n    T is not Owned\n    return 1\nfunc pick<T>(value: ref/T, tag: i32 = 0) -> i64 => 2\nstruct M\n    Self is Addable<i64>\n    associate Addable<i64>.Output is i32\n    public init() => ()\n    public func added(self: ref/Self, right: ref/i64) -> i32 => 1\nfunc use(x: ref/ArrayOwningIterator<i32>) -> i32 => M.init() + pick(x)\n"),
        ("an index's conformance", "struct Row<T>\n    Self is Indexable<i64>\n    Self is Indexable<i32> when T is Owned\n        associate Indexable<i32>.Element is i32\n        public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n    associate Indexable<i64>.Element is string\n    let n: i32\n    let s: string\n    public let t: T\n    public init(t: T)\n        self.n = 1\n        self.s = \"a\"\n        self.t = t@move\n    public func index(self: ref/Self, key: ref/i64) -> ref{self}/string => self.s@ref\nfunc use(r: ref/Row<ClosedRange<i32, i32>>, k: i32) -> i32 => r[k]\n"),
        ("a requirement item", "contract Eats<A>\n    func show(self: ref/Self, x: ref/A) -> i32\nfunc at<M, F>(m: ref/M, g: F) -> i32\n    F is Callable<(ref/M, ref/ClosedRangeIterator<i32>) -> i32>\n    return 1\nfunc use<X>(x: ref/X) -> i32\n    X is Eats<ClosedRangeIterator<i32>>\n    return at(x, X.show)\n"),
    ];

    // e1 (D-4; O-U2-4, the Front's C-380 16:55; C-380 F3 (b)): after the empty program's Bind every non-Not constraint of the layer's level
    // (PLAN G949 Stage 2 U4), the library pass's, has its negation (a Not constraint's is its operand, never stored). Before U2b a negation
    // was formed only where a pass used it.
    [Fact]
    public void EveryLibraryConstraintHasItsNegation()
    {
        var c = Bound(string.Empty);
        var constraints = c.Library.Layer.Constraints.Values.ToArray();
        Assert.NotEmpty(constraints);
        Assert.Empty(constraints.Where(static x => x.Kind != ConstraintKind.Not && x.Negation is null).Select(static x => x.ToString()));
    }

    // e2 (D-C1): every library document's logical name is in the library module's memo once the library is made, so no reader of a library
    // node's source name writes it. Before U2b only a compilation that collected documentation formed them all.
    [Fact]
    public void EveryLibraryDocumentHasItsLogicalName()
    {
        var c = Bound(string.Empty);
        var names = (IDictionary)typeof(Kotonoha).GetField("names", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Library.Kotonoha)!;
        var documents = c.Library.Kotonoha.Syntax.Nodes.ToArray().OfType<Koto>().Select(static x => x.CodeContext?.SourceDocument).OfType<SourceDocument>()
            .Distinct<SourceDocument>(ReferenceEqualityComparer.Instance).ToArray();
        Assert.NotEmpty(documents);
        Assert.All(documents, x => Assert.True(names.Contains(x), $"{x.Path} has no logical name in the memo"));
    }

    // e3 (PLAN G3970): a program whose selection asks a library declaration's scope leaves the layer as the empty program's, whichever
    // compilation of the process came first. On a library of its own, so the row does not rest on the suite's order. Before the fix the
    // first such program formed the scope's view (Option's here), and the rows above that compare the layer failed by the order of the classes.
    [Fact]
    public void ASelectionLeavesTheLibraryLayerAsTheEmptyPrograms()
    {
        var library = KimiLibrary.Freeze(Unfrozen(TargetTriple.Parse(TargetProfile.Windows.Target), debugAndSetting: false));
        var before = LibraryLayer.Dump(BoundOver(library, string.Empty));
        var (place, source) = Selections[0];
        BoundOver(library, source);
        SameLayer(place, before, LibraryLayer.Dump(BoundOver(library, string.Empty)), library.Layer.TypeCount);
    }

    // e4 (PLAN G3970): nor does a selection write a field of any frozen object, or add one, in whichever place it judges (Selections).
    // Before the fix each formed the view of its own library scope, but for the index and the requirement item, which ask none.
    [Fact]
    public void ASelectionWritesNoFrozenObject()
    {
        var library = KimiLibrary.Freeze(Unfrozen(TargetTriple.Parse(TargetProfile.Windows.Target), debugAndSetting: false));
        var reader = BoundOver(library, string.Empty);
        var fields = FieldSnapshot(reader);
        var written = new List<string>();
        foreach (var (place, source) in Selections)
        {
            BoundOver(library, source);
            var after = FieldSnapshot(reader);
            written.AddRange(FieldChanges(fields, after).Select(x => $"{place}: {x}"));
            fields = after;
        }

        Assert.Empty(written);
    }

    // e5 (PLAN G3970): a scope over the frozen library's that its pass did not form is refused where it would be formed. A premise layer
    // stands for it: no program asks one of a library scope, so none has it.
    [Fact]
    public void AScopeOverAFrozenScopeIsRefused()
    {
        var c = Bound(string.Empty);
        var scope = c.Binding.ConstraintScope(c.Library.Kotonoha.RootKoto);
        Assert.Contains("PLAN G3970", Assert.Throws<InvalidOperationException>(() => scope.EvaluatedPremises).Message, StringComparison.Ordinal);
        Assert.True(scope.SelectionView.ReadsNoOrigin);
    }

    private static Compilation BoundOver(KimiLibrary library, string source)
    {
        var c = CompilationTestHelper.Parse(source + "public func main() => ()\n");
        c.UseLibrary(library);
        Assert.True(c.Bind().IsComplete);
        return c;
    }
}
