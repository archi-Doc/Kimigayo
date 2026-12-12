// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class TypeBindingTest
{
    [Theory]
    [InlineData("func f(x: ref/i32 during a)")]
    [InlineData("func f(x: ref/(uniq/i32 during b) during a)")]
    [InlineData("func f(x: owner/(ref/i32 during a))")]
    [InlineData("struct View<T> {source}\n    let value: ref/T during source\nfunc f(x: View<i32>{a})")]
    [InlineData("struct View<T> {source}\n    let value: ref/T during source\n    func f(self: ref/Self) -> ref/T during self.source => self.value")]
    [InlineData("func identity<s/T>(x: s/T) -> s/T => x@move\nlet x = identity(1)")]
    [InlineData("struct Box<T>\n    let value: T\nfunc f(x: Box<ref/i32 during a>)")]
    [InlineData("func f(x: raw/obj/Thing)\nstruct Thing")]
    public void SupportedCompleteTypesBind(string source)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("func f(x: ref/ref/i32)", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("struct S\n    let value: ref/i32", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("func f()\n    var value: ref/i32", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("struct S {a, a}", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f<s/s>(x: s/s)", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f<T>(x: T)\nfunc f<s/U>(x: s/U)", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f(x: ref/i32 during a)\nfunc f(x: ref/i32 during b)", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("struct S\n    let x: ref/i32 during absent", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("func f(x: i32, y: ref/i32 during x)", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("func f(x: obj/(ref/i32 during static))", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("func f(x: i32{slots})", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("group G\n    var x: ref/i32 during static = make()\n    func make() -> ref/i32 during static => $abort(\"unused\")", DiagnosticCode.Unsupported_Kd)]
    [InlineData("struct View {source}\n    let value: ref/i32 during source\nstruct Stored\n    let value: View", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("struct View {source}\n    let value: ref/i32 during source\nfunc f(x: View{v})\n    origin v.wrong == static", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("struct View {source}\n    let value: ref/i32 during source\nfunc f(x: View{v}, y: View{v})", DiagnosticCode.DuplicateBinding_Kd)]
    public void InvalidTypeAndOriginFormsAreDiagnosed(string source, DiagnosticCode code)
    {
        var c = Parse(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, issue => issue.Code == code);
    }

    [Fact]
    public void AppendedStorageChangesInvalidateOriginRequirements()
    {
        var c = Parse("struct View {source}\n    let count: i32");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var view = c.Kotonoha.RootKoto.NestedContainers.Single();
        Assert.Equal((OriginVariance.Invariant, default), (Slot().Variance, Slot().Requirement)); // Phantom.
        c.Kotonoha.CreateCodeContext().Parse(view, "let shared: ref/i32 during source");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal((OriginVariance.Covariant, new SlotRequirement(LoanRequirement.Ref, default, default)), (Slot().Variance, Slot().Requirement));

        OriginParameter Slot() => view.SymbolOf()!.Schema!.Origins[0];
    }

    [Fact]
    public void OriginDeclarationSpansAndExpressionBindingsAreRetained()
    {
        var c = Parse("func f(x: ref/i32 during (first and second)) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        var schema = f.SymbolOf()!.Schema!;
        var document = f.CodeContext.SourceDocument!;
        Assert.Equal("second", document.AsSpan().Slice(schema.Origins[1].Span.Start, schema.Origins[1].Span.Length).ToString());
        var origins = Nodes(c).OfType<IdentifierNameKoto>().Where(x => x.OriginOf() is not null).ToArray();
        Assert.Equal(2, origins.Length);
        Assert.Same(schema.Origins[0].Origin, origins[0].OriginOf());
    }

    [Fact]
    public void StaticStorageDoesNotTreatPointerPointeesAsRetainedBorrows()
    {
        var c = Parse("struct PointerBox<T>\n    let value: raw/T\ngroup Values\n    var p: PointerBox<ref/i32 during static> = make()\n    func make() -> PointerBox<ref/i32 during static> => $abort(\"unused\")");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var retained = Parse("struct Box<T>\n    let value: T\ngroup Values\n    var p: Box<ref/i32 during static> = make()\n    func make() -> Box<ref/i32 during static> => $abort(\"unused\")");
        Assert.False(retained.Bind().IsComplete);
        Assert.Equal(DiagnosticCode.Unsupported_Kd, Assert.Single(retained.Binding.Issues).Code);
    }

    [Fact]
    public void ExclusiveReferentsRemainInvariantWhileSharedOriginsMayShorten()
    {
        var c = Parse("func f(x: ref/i32 during a, y: ref/i32 during (a and b), u: uniq/(ref/i32 during a) during a, v: uniq/(ref/i32 during (a and b)) during a) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.True(c.Binding.FitsType(f.Parameters[0].Type.TypeOf()!, f.Parameters[1].Type.TypeOf()!));
        Assert.False(c.Binding.FitsType(f.Parameters[2].Type.TypeOf()!, f.Parameters[3].Type.TypeOf()!));
    }

    [Fact]
    public void GenericWholeTypeSubstitutionPreservesBorrowOrigins()
    {
        var c = Parse("func identity<s/T>(value: s/T) -> s/T => value@move\nfunc f(value: ref/i32) -> ref/i32 => identity(value)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        var call = Nodes(c).OfType<InvocationKoto>().Single();
        Assert.Same(f.Parameters[0].Type.TypeOf(), call.TypeOf());
        Assert.Equal(GenericSlotKind.Pair, call.CallOf()!.Target.Schema!.GenericSlots[0].Kind);
    }

    [Fact]
    public void LocalOmissionsRetainFixedVariablesAndInitializerConstraints()
    {
        var c = Parse("func f(x: ref/i32)\n    var local: ref/i32 = x");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var local = Nodes(c).OfType<FieldKoto>().Single();
        var input = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        // The mutable local owns one stable region; its initializer contributes the fixed input bound.
        Assert.True(Binding.IsLocalRegion(local.TypeOf()!.Origin!));
        Assert.NotSame(input.Origin, local.TypeOf()!.Origin);
        Assert.Contains(input.Origin!, c.Binding.LocalRegionSources(local.TypeOf()!.Origin!).ToArray().Select(static s => s.Origin));
        Assert.DoesNotContain(c.Binding.Obligations, x => x.Kind == BindingObligationKind.OriginInference);
        Assert.Contains(c.Binding.Obligations, x => x.Kind == BindingObligationKind.OriginOutlives &&
            ReferenceEquals(x.Longer, input.Origin) && ReferenceEquals(x.Shorter, local.TypeOf()!.Origin));
        var origin = local.TypeOf()!.Origin;
        var count = c.Binding.Obligations.Count;
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Same(origin, local.TypeOf()!.Origin);
        Assert.Equal(count, c.Binding.Obligations.Count);
    }

    [Fact]
    public void LengthSlotsRemainSymbolicAndSignaturesUseSlotIdentity()
    {
        var c = Parse("func f<length N>(x: [(N + 1) of i32]) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.Equal(GenericSlotKind.Length, f.SymbolOf()!.Schema!.GenericSlots[0].Kind);
        Assert.NotNull(f.Parameters[0].Type.TypeOf()!.LengthExpression);
        Assert.Contains(c.Binding.Obligations, x => x.Deadline == BindingDeadline.Instantiation);
        var duplicate = Parse("func f<length N>(x: [(N + 1) of i32]) => ()\nfunc f<length M>(x: [(M + 1) of i32]) => ()");
        Assert.False(duplicate.Bind().IsComplete);
        Assert.Contains(duplicate.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
    }

    [Theory]
    [InlineData("struct A {a}\nstruct A {b}")]
    [InlineData("struct A<T>\nstruct A<U>")]
    public void FragmentSchemasMustAgree(string source)
    {
        var c = Parse(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RebindingOriginRichHeadersReusesAllScratchStorage()
    {
        var text = new System.Text.StringBuilder("struct View<T> {a, b}\n    let x: ref/T during a\n    let y: ref/T during b\n");
        for (var i = 0; i < 128; i++)
        {
            text.Append($"func function{i}(x: View<i32>{{v}}, y: ref/(ref/i32 during a) during b)\n    origin v.a == a\n    origin v.b == b\n    ()\n");
        }

        var c = Parse(text.ToString());
        Assert.True(c.Bind().IsComplete, Describe(c));
        var allocated = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void OriginRelationsUseSchemaIdentityAndInternTypes()
    {
        var c = Parse("struct Pair {left, right}\n    let x: ref/i32 during left\n    let y: ref/i32 during right\nfunc f(x: Pair, y: Pair)\n    origin y.right == x.right\n    origin x.left == y.left");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.Same(f.Parameters[0].Type.TypeOf(), f.Parameters[1].Type.TypeOf());
        Assert.Equal(OriginKind.Input, f.Parameters[0].Type.TypeOf()!.OriginArguments[0].Kind);
        var schema = f.SymbolOf()!.Schema;
        var type = f.Parameters[0].Type.TypeOf();
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Same(schema, f.SymbolOf()!.Schema);
        Assert.Same(type, f.Parameters[0].Type.TypeOf());
    }

    [Fact]
    public void ResultElisionUsesOnlyDirectInputsAndPreservesExplicitRelations()
    {
        var c = Parse("struct Pair {left, right}\n    let x: ref/i32 during left\n    let y: ref/i32 during right\nfunc f(x: ref/i32, y: ref/i32, value: Pair) -> Pair{result}\n    origin value.left == x\n    origin value.right == x and y\n    origin result.left == x\n    return value@move");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        var result = f.ReturnType!.TypeOf()!;
        Assert.Same(f.Parameters[0].Type.TypeOf()!.Origin, result.OriginArguments[0]);
        Assert.Equal(OriginKind.Intersection, result.OriginArguments[1].Kind);
        Assert.Equal(2, result.OriginArguments[1].Operands.Count);
    }

    [Fact]
    public void IntersectionsNormalizeWithoutLosingNestedOrigins()
    {
        var c = Parse("func f(x: ref/(ref/i32 during a) during (a and b), y: ref/(ref/i32 during a) during (b and a and a))");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.Same(f.Parameters[0].Type.TypeOf(), f.Parameters[1].Type.TypeOf());
        Assert.Same(f.SymbolOf()!.Schema!.Origins[0].Origin, f.Parameters[0].Type.TypeOf()!.Components[0].Origin);
    }

    [Fact]
    public void RequirementsPropagateThroughForwardAndRecursiveDeclarations()
    {
        var c = Parse("struct A {a}\n    let b: B{bb}\n        origin bb.b == a\nstruct B {b}\n    let a: raw/(A{aa})\n        origin aa.a == b\n    let value: uniq/i32 during b");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var a = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "A");
        Assert.Equal(new SlotRequirement(LoanRequirement.Uniq, default, default), a.SymbolOf()!.Schema!.Origins[0].Requirement);
    }

    // PLAN G1553 (SPEC 15.3.5, 15.8.1, 3.8): `obj` is invariant in its target, as `uniq`, `objuniq` and `raw` are, at a value fit and in
    // declaration variance, so `obj/Rh<ref/i32 during x>` fits `obj/Rh<ref/i32 during w>` only where `x == w`: an invalid row has A5's
    // record at the fitted value; a valid one proves the equality or creates the handle at `w`. SPEC 13.6.2 (G1553-8): a creation keeps
    // its operand's Origins, so `Rh.init(x)@obj` is `obj/Rh<ref/i32 during x>`, while an unannotated `var r = Rh.init(x)` can shorten.
    public static TheoryData<string, string, string> ObjectTargetRows => new()
    {
        { "objLetBad2", ObjectTargetRh + ObjectTargetLet.Replace("{premise}", "x outlives w", StringComparison.Ordinal), "UnprovenOriginRelation_Kd h@move" },
        { "objLetEqOk", ObjectTargetRh + ObjectTargetLet.Replace("{premise}", "x == w", StringComparison.Ordinal), string.Empty },
        { "objLetSwapBad", ObjectTargetLet.Replace("{premise}", "x outlives w", StringComparison.Ordinal) + ObjectTargetRh, "UnprovenOriginRelation_Kd h@move" },
        {
            "objRetBad",
            ObjectTargetRh + """
            func view(x: ref/i32, w: ref/i32) -> obj/Rh<ref/i32 during w>
                origin x outlives w
                var h: obj/Rh<ref/i32 during x> = Rh<ref/i32 during x>.init(x)@obj
                return h@move

            """,
            "UnprovenOriginRelation_Kd h@move"
        },
        { "objLocalBad", ObjectTargetRh + ObjectTargetLocal.Replace("{local}", "var h = Rh.init(x)@obj", StringComparison.Ordinal), "UnprovenOriginRelation_Kd Rh.init(x)@obj" },
        {
            "objLocalAnn",
            ObjectTargetRh + """
            func view(x: ref/i32, w: ref/i32) -> ()
                origin x outlives w
                var h: obj/Rh<ref/i32 during w> = Rh.init(x)@obj
                _ = h@move

            """,
            "UnprovenOriginRelation_Kd Rh.init(x)@obj"
        },
        { "objViaVar", ObjectTargetRh + ObjectTargetLocal.Replace("{local}", "var r = Rh.init(x)\n    var h = r@move@obj", StringComparison.Ordinal), string.Empty },
        { "objPreShort", ObjectTargetRh + ObjectTargetLocal.Replace("{local}", "let s: ref/i32 during w = x\n    var h = Rh.init(s)@obj", StringComparison.Ordinal), string.Empty },
        { "declObjVarBad", ObjectTargetRh + ObjectTargetDeclared.Replace("{premise}", "origin x outlives w", StringComparison.Ordinal), "UnprovenOriginRelation_Kd hx@move" },
        { "declObjVarOk", ObjectTargetRh + ObjectTargetDeclared.Replace("{premise}", "origin x outlives w\n    origin w outlives x", StringComparison.Ordinal), string.Empty },
    };

    [Theory]
    [MemberData(nameof(ObjectTargetRows))]
    public void AnObjectHandleIsInvariantInItsTarget(string row, string source, string records)
    {
        var found = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span!.Value.Length)}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(records.Split('|', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).SequenceEqual(found), $"{row}: {string.Join(" | ", found)}");
    }

    private const string ObjectTargetRh = """
        struct Rh<h/V>
            h is ref
            public var r: h/V
            public init(r: h/V) => self.r = r
        public func main() => ()

        """;

    private const string ObjectTargetLet = """
        func view(x: ref/i32, w: ref/i32) -> ()
            origin {premise}
            var h: obj/Rh<ref/i32 during x> = Rh<ref/i32 during x>.init(x)@obj
            let a: obj/Rh<ref/i32 during w> = h@move
            _ = a@move

        """;

    private const string ObjectTargetLocal = """
        func view(x: ref/i32, w: ref/i32) -> ()
            origin x outlives w
            {local}
            let a: obj/Rh<ref/i32 during w> = h@move
            _ = a@move

        """;

    private const string ObjectTargetDeclared = """
        struct H {a}
            public let o: obj/Rh<ref/i32 during a>
            public init(o: obj/Rh<ref/i32 during a>) => self.o = o@move
        func view(x: ref/i32, w: ref/i32) -> ()
            {premise}
            let hx: H during x = H.init(Rh<ref/i32 during x>.init(x)@obj)
            let a: H during w = hx@move
            _ = a@move

        """;

    private static Compilation Parse(string source)
    {
        // Header fixtures use a trivial Unit body unless an executable body is supplied.
        var lines = source.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith("func ", StringComparison.Ordinal))
            {
                continue;
            }

            var depth = 0;
            var hasBody = false;
            for (var j = 0; j + 1 < lines[i].Length; j++)
            {
                if (lines[i][j] == '(')
                {
                    depth++;
                }

                if (lines[i][j] == ')')
                {
                    depth--;
                }

                if (depth == 0 && lines[i][j] == '=' && lines[i][j + 1] == '>')
                {
                    hasBody = true;
                }
            }

            if (hasBody)
            {
                continue;
            }

            var indent = lines[i].Length - lines[i].TrimStart().Length;
            if (i + 1 < lines.Length && lines[i + 1].Length - lines[i + 1].TrimStart().Length > indent)
            {
                continue;
            }

            lines[i] += " => ()";
        }

        source = string.Join('\n', lines);
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare("x86_64-pc-windows-msvc"));
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        Assert.Empty(TestDiagnostics.Of(c));
        return c;
    }

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));

    private static IEnumerable<Koto> Nodes(Compilation c) => KotoTree.Walk(c.Kotonoha.RootKoto);
}
