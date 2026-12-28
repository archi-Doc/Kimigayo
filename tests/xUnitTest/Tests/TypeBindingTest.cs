// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class TypeBindingTest
{
    [Theory]
    [InlineData("func f(x: ref{origin a}/i32)")]
    [InlineData("func f(x: ref{origin a}/uniq{origin b}/i32)")]
    [InlineData("func f(x: owner/ref{origin a}/i32)")]
    [InlineData("struct View<T> {origin source}\n    let value: ref{source}/T\nfunc f(x: View<i32>)")]
    [InlineData("struct View<T> {origin source}\n    let value: ref{source}/T\n    func f(self: ref/Self) -> ref{self.source}/T => self.value")]
    [InlineData("func identity<s/T>(x: s/T) -> s/T => x@move\nlet x = identity(1)")]
    [InlineData("struct Box<T>\n    let value: T\nfunc f(x: Box<ref{origin a}/i32>)")]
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
    [InlineData("struct S {origin a, origin a}", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f<s/s>(x: s/s)", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f<T>(x: T)\nfunc f<s/U>(x: s/U)", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f(x: ref{origin a}/i32)\nfunc f(x: ref{origin b}/i32)", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("struct S\n    let x: ref{absent}/i32", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("func f(x: i32, y: ref{x}/i32)", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("func f(x: obj/ref{static}/i32)", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("func f(x: i32{slots})", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("struct View {origin source}\n    let value: ref{source}/i32\nstruct Stored\n    let value: View", DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("struct View {origin source}\n    let value: ref{source}/i32\nfunc f(x: View)\n    origin x.wrong outlives static", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("struct View {origin source}\n    let value: ref{source}/i32\nfunc f(x: View{origin v}, y: View{origin v})", DiagnosticCode.DuplicateBinding_Kd)]
    public void InvalidTypeAndOriginFormsAreDiagnosed(string source, DiagnosticCode code)
    {
        var c = Parse(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, issue => issue.Code == code);
    }

    [Fact]
    public void AppendedStorageChangesInvalidateSlotProperties()
    {
        var c = Parse("struct View {origin source}\n    let count: i32");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var view = c.Kotonoha.RootKoto.NestedContainers.Single();
        Assert.Equal((OriginVariance.Invariant, default), (Slot().Variance, Slot().Stored)); // Phantom.
        c.Kotonoha.CreateCodeContext().Parse(view, "let shared: ref{source}/i32");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal((OriginVariance.Covariant, new SlotCases(true, default)), (Slot().Variance, Slot().Stored));

        OriginParameter Slot() => view.SymbolOf()!.Schema!.Origins[0];
    }

    [Fact]
    public void OriginDeclarationSpansAndExpressionBindingsAreRetained()
    {
        var c = Parse("func f(x: ref{origin first}/i32, y: ref{origin second}/i32, z: ref{first and second}/i32) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        var schema = f.SymbolOf()!.Schema!;
        var document = f.CodeContext.SourceDocument!;
        Assert.Equal("second", document.AsSpan().Slice(schema.Origins[1].Span.Start, schema.Origins[1].Span.Length).ToString());
        var origins = Nodes(c).OfType<IdentifierNameKoto>().Where(x => x.OriginOf() is not null).ToArray();
        Assert.Equal(4, origins.Length);
        Assert.Same(schema.Origins[0].Origin, origins[2].OriginOf());
    }

    [Fact]
    public void ExclusiveReferentsRemainInvariantWhileSharedOriginsMayShorten()
    {
        var c = Parse("func f(x: ref{origin a}/i32, y: ref{a and b}/i32, u: uniq{a}/ref{a}/i32, v: uniq{a}/ref{a and b}/i32, pb: ref{origin b}/i32) => ()");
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
    [InlineData("struct A {origin a}\nstruct A {origin b}")]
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
        var text = new System.Text.StringBuilder("struct View<T> {origin a, origin b}\n    let x: ref{a}/T\n    let y: ref{b}/T\n");
        for (var i = 0; i < 128; i++)
        {
            text.Append($"func function{i}(x: View<i32>{{a: a, b: b}}, y: ref{{origin b}}/ref{{origin a}}/i32)\n    ()\n");
        }

        var c = Parse(text.ToString());
        Assert.True(c.Bind().IsComplete, Describe(c));
        var allocated = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void OriginRelationsUseSchemaIdentityAndInternTypes()
    {
        var c = Parse("struct Pair {origin left, origin right}\n    let x: ref{left}/i32\n    let y: ref{right}/i32\nfunc f(x: Pair, y: Pair)\n    origin y.right outlives x.right\n    origin x.right outlives y.right\n    origin x.left outlives y.left\n    origin y.left outlives x.left");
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
        var c = Parse("struct Pair {origin left, origin right}\n    let x: ref{left}/i32\n    let y: ref{right}/i32\nfunc f(x: ref/i32, y: ref/i32, value: Pair) -> Pair{left: x}\n    origin value.left outlives x\n    origin x outlives value.left\n    origin value.right outlives x and y\n    origin x and y outlives value.right\n    return value@move");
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
        var c = Parse("func f(x: ref{a and b}/ref{origin a}/i32, y: ref{b and a and a}/ref{a}/i32, pb: ref{origin b}/i32)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Nodes(c).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.Same(f.Parameters[0].Type.TypeOf(), f.Parameters[1].Type.TypeOf());
        Assert.Same(f.SymbolOf()!.Schema!.Origins[0].Origin, f.Parameters[0].Type.TypeOf()!.Components[0].Origin);
    }

    [Fact]
    public void RequirementsPropagateThroughForwardAndRecursiveDeclarations()
    {
        var c = Parse("struct A {origin a}\n    let b: B{a}\nstruct B {origin b}\n    let a: raw/A{b}\n    let value: uniq{b}/i32");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var a = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "A");
        Assert.Equal(new SlotCases(true, default), a.SymbolOf()!.Schema!.Origins[0].Stored);
    }

    // PLAN G1553 (SPEC 15.3.5, 15.8.1, 3.8): `obj` is invariant in its target, as `uniq`, `objuniq` and `raw` are, at a value fit and in
    // declaration variance, so `obj/Rh<ref{x}/i32>` fits `obj/Rh<ref{w}/i32>` only where `x == w`: an invalid row has A5's
    // record at the fitted value; a valid one proves the equality or creates the handle at `w`. SPEC 13.6.2 (G1553-8): a creation keeps
    // its operand's Origins, so `Rh.init(x)@obj` is `obj/Rh<ref{x}/i32>`, while an unannotated `var r = Rh.init(x)` can shorten.
    public static TheoryData<string, string, string> ObjectTargetRows => new()
    {
        { "objLetBad2", ObjectTargetRh + ObjectTargetLet.Replace("{premise}", "x outlives w", StringComparison.Ordinal), "UnprovenOriginRelation_Kd h@move" },
        { "objLetEqOk", ObjectTargetRh + ObjectTargetLet.Replace("{premise}", "x outlives w\n    origin w outlives x", StringComparison.Ordinal), string.Empty },
        { "objLetSwapBad", ObjectTargetLet.Replace("{premise}", "x outlives w", StringComparison.Ordinal) + ObjectTargetRh, "UnprovenOriginRelation_Kd h@move" },
        {
            "objRetBad",
            ObjectTargetRh + """
            func view(x: ref/i32, w: ref/i32) -> obj/Rh<ref{w}/i32>
                origin x outlives w
                var h: obj/Rh<ref{x}/i32> = Rh<ref{x}/i32>.init(x)@obj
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
                var h: obj/Rh<ref{w}/i32> = Rh.init(x)@obj
                _ = h@move

            """,
            "UnprovenOriginRelation_Kd Rh.init(x)@obj"
        },
        { "objViaVar", ObjectTargetRh + ObjectTargetLocal.Replace("{local}", "var r = Rh.init(x)\n    var h = r@move@obj", StringComparison.Ordinal), string.Empty },
        { "objPreShort", ObjectTargetRh + ObjectTargetLocal.Replace("{local}", "let s: ref{w}/i32 = x\n    var h = Rh.init(s)@obj", StringComparison.Ordinal), string.Empty },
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
            var h: obj/Rh<ref{x}/i32> = Rh<ref{x}/i32>.init(x)@obj
            let a: obj/Rh<ref{w}/i32> = h@move
            _ = a@move

        """;

    private const string ObjectTargetLocal = """
        func view(x: ref/i32, w: ref/i32) -> ()
            origin x outlives w
            {local}
            let a: obj/Rh<ref{w}/i32> = h@move
            _ = a@move

        """;

    private const string ObjectTargetDeclared = """
        struct H {origin a}
            public let o: obj/Rh<ref{a}/i32>
            public init(o: obj/Rh<ref{a}/i32>) => self.o = o@move
        func view(x: ref/i32, w: ref/i32) -> ()
            {premise}
            let hx: H{x} = H.init(Rh<ref{x}/i32>.init(x)@obj)
            let a: H{w} = hx@move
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
