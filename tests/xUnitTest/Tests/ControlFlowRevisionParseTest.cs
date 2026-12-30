// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class ControlFlowRevisionParseTest
{
    [Fact]
    public void RecognizesExitWithoutReservingBreakOrFrom()
    {
        Assert.Equal(TokenKind.Exit, TokenHelper.GetKeywordOrIdentifierKind("exit"));
        Assert.Equal("exit", TokenKind.Exit.ToText());
        Assert.True(TokenKind.Exit.IsKeyword());
        Assert.Equal(TokenKind.Identifier, TokenHelper.GetKeywordOrIdentifierKind("break"));
        Assert.Equal(TokenKind.Identifier, TokenHelper.GetKeywordOrIdentifierKind("from"));
        Parse("var break = 1");
    }

    [Fact]
    public void ParsesLabelsAndKeepsResultOperandsSeparateFromTargets()
    {
        var parsed = Parse(
            """
            func run() -> i32
                label work: do
                    exit to work
                label outer: for item in values
                    label retry: while ready
                        continue to outer
                        exit to retry
                return (label search: loop
                    label block: do
                        exit value
                        exit to search value + 1
                )
            """);
        foreach (var tree in Versions(parsed))
        {
            var function = Function(tree);
            var body = function.Body!;
            Assert.False(body.HasTrailingExpression);
            var work = Assert.IsType<LabeledKoto>(body.Items[0]);
            Assert.Equal("work", work.Label);
            var workBody = Assert.IsType<DoKoto>(work.Target).Body;
            var blockExit = Assert.IsType<ExitKoto>(Assert.Single(workBody.Items));
            Assert.Null(blockExit.Expression);
            Assert.Equal("work", blockExit.Label);
            Assert.False(workBody.HasTrailingExpression);
            var outer = Assert.IsType<LabeledKoto>(body.Items[1]);
            var forLoop = Assert.IsType<ForKoto>(outer.Target);
            var retry = Assert.IsType<LabeledKoto>(Assert.Single(forLoop.Body.Items));
            var whileLoop = Assert.IsType<WhileKoto>(retry.Target);
            Assert.Equal("outer", Assert.IsType<ContinueKoto>(whileLoop.Body.Items[0]).Label);
            Assert.Equal("retry", Assert.IsType<ExitKoto>(whileLoop.Body.Items[1]).Label);

            var result = Assert.IsType<LabeledKoto>(Assert.IsType<ParenthesizedKoto>(Assert.IsType<ReturnKoto>(body.Items[2]).Expression).Operand);
            var loop = Assert.IsType<LoopKoto>(result.Target);
            Assert.True(Binding.IsValueContext(loop));
            var block = Assert.IsType<DoKoto>(Assert.IsType<LabeledKoto>(Assert.Single(loop.Body.Items)).Target).Body;
            var plainExit = Assert.IsType<ExitKoto>(block.Items[0]);
            Assert.Null(plainExit.Label);
            Assert.IsType<IdentifierNameKoto>(plainExit.Expression);
            var namedExit = Assert.IsType<ExitKoto>(block.Items[1]);
            Assert.Equal("search", namedExit.Label);
            ParseTestHelper.Binary(KotoKind.Plus, namedExit.Expression);
            Assert.Same(block, namedExit.Parent);
            Assert.Same(namedExit, namedExit.Expression!.Parent);
        }
    }

    [Fact]
    public void PreservesExpressionBodiesForNamedAndAnonymousFunctions()
    {
        var parsed = Parse(
            """
            func run() -> i32
                func add(a: i32, b: i32) -> i32 => a + b
                let increment = func (x: i32) -> i32 => x + 1
                let block = func () -> i32
                    return 2
                return add(increment(1), block())
            """);
        foreach (var tree in Versions(parsed))
        {
            var body = Function(tree).Body!;
            var add = Assert.IsType<FunctionKoto>(body.Items[0]);
            Assert.Null(add.Body);
            ParseTestHelper.Binary(KotoKind.Plus, add.ExpressionBody);
            Assert.True(Binding.IsValueContext(add.ExpressionBody!));
            Assert.Same(add, add.ExpressionBody!.Parent);
            var increment = Assert.IsType<FunctionKoto>(Assert.IsType<FieldKoto>(body.Items[1]).InitializerKoto);
            Assert.Equal(string.Empty, increment.Name);
            ParseTestHelper.Binary(KotoKind.Plus, increment.ExpressionBody);
            var block = Assert.IsType<FunctionKoto>(Assert.IsType<FieldKoto>(body.Items[2]).InitializerKoto);
            Assert.Null(block.ExpressionBody);
            Assert.IsType<ReturnKoto>(Assert.Single(block.Body!.Items));
            Assert.False(block.Body.HasTrailingExpression);
        }

        Parse("group Math\n    func add(a: i32, b: i32) -> i32 => a + b");
        Parse("struct Math\n    func add(a: i32, b: i32) -> i32 => a + b");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBranchesDiscardNestedExpressionsRegardlessOfItemCount(bool addStatement)
    {
        var source = "func run()\n    let result = if a\n        if b\n            yield 1\n        else\n            yield 2\n" +
            (addStatement ? "        log()\n        yield 3\n" : string.Empty) + "    else\n        0";
        foreach (var tree in Versions(Parse(source)))
        {
            var outer = Assert.IsType<IfKoto>(Assert.IsType<FieldKoto>(Assert.Single(Function(tree).Body!.Items)).InitializerKoto);
            var branch = outer.Branches[0].Body;
            var inner = Assert.IsType<IfKoto>(branch.Items[0]);
            Assert.True(Binding.IsValueContext(outer));
            Assert.False(Binding.IsValueContext(inner));
            Assert.False(branch.HasTrailingExpression);
            Assert.False(inner.Branches[0].Body.HasTrailingExpression);
            Assert.False(Binding.IsResultRequiringSelection(inner));
        }
    }

    [Fact]
    public void PreservesBranchBodyFormsThroughSerializationAndUnparse()
    {
        var parsed = Parse(
            """
            func run()
                let first = if a
                    if b
                        1
                    else
                        2
                else
                    3
                let second = match a
                    .A => if b => 1 else => 2
                    .B
                        3
                return ()
            """);
        foreach (var tree in Versions(parsed))
        {
            var body = Function(tree).Body!;
            var first = Assert.IsType<IfKoto>(Assert.IsType<FieldKoto>(body.Items[0]).InitializerKoto);
            Assert.False(first.ElseBody!.HasTrailingExpression);
            var nested = Assert.IsType<IfKoto>(first.Branches[0].Body.Items[0]);
            Assert.False(nested.ElseBody!.HasTrailingExpression);
            var second = Assert.IsType<MatchKoto>(Assert.IsType<FieldKoto>(body.Items[1]).InitializerKoto);
            Assert.IsType<IfKoto>(second.Arms[0].Body is ParenthesizedKoto grouped ? grouped.Operand : second.Arms[0].Body);
            Assert.True(Binding.IsValueContext(second.Arms[0].Body));
            var blockArm = Assert.IsType<CodeBlockKoto>(second.Arms[1].Body);
            Assert.False(blockArm.HasTrailingExpression);
            Assert.IsType<UnitLiteralKoto>(Assert.IsType<ReturnKoto>(body.Items[2]).Expression);
        }
    }

    [Fact]
    public void InlineMatchPreservesNestedExpressionResult()
    {
        foreach (var tree in Versions(Parse("func run() -> i32 => match x\n    .A => (if b => 1 else => 2)\n    .B => ()")))
        {
            var match = Assert.IsType<MatchKoto>(Function(tree).ExpressionBody);
            var inner = Assert.IsType<IfKoto>(Assert.IsType<ParenthesizedKoto>(match.Arms[0].Body).Operand);
            Assert.True(Binding.IsValueContext(inner));
            Assert.True(inner.Branches[0].Body.HasTrailingExpression);
        }
    }

    [Fact]
    public void DistinguishesDictionaryKeysAndConversionTypesFromLabels()
    {
        foreach (var tree in Versions(Parse("func run()\n    let map = [key: 1, other: 2]\n    return (label outer: loop\n        exit to outer value@i32\n    )")))
        {
            var body = Function(tree).Body!;
            Assert.IsType<DictionaryLiteralKoto>(Assert.IsType<FieldKoto>(body.Items[0]).InitializerKoto);
            var label = Assert.IsType<LabeledKoto>(Assert.IsType<ParenthesizedKoto>(Assert.IsType<ReturnKoto>(body.Items[1]).Expression).Operand);
            var exit = Assert.IsType<ExitKoto>(Assert.Single(Assert.IsType<LoopKoto>(label.Target).Body.Items));
            Assert.Equal("outer", exit.Label);
            Assert.IsType<ConversionKoto>(exit.Expression);
        }
    }

    [Theory]
    [InlineData("exit to")]
    [InlineData("exit to 1")]
    [InlineData("exit 1 from")]
    [InlineData("continue 10")]
    [InlineData("yield to")]
    [InlineData("work: return 1")]
    [InlineData("work:")]
    [InlineData("func nested() =>")]
    public void ReportsMalformedSyntaxAndPreservesFollowingStatement(string malformed)
    {
        var compilation = Compilation.CreateForTest();
        var tree = compilation.Kotonoha;
        tree.CreateCodeContext().Parse(tree.RootKoto, "func run()\n    " + malformed + "\n    return ()");
        Assert.NotEmpty(TestDiagnostics.Of(tree));
        Assert.IsType<ReturnKoto>(Function(tree).Body!.Items[^1]);
    }

    [Fact]
    public void ParsesExplicitUnitTransferOperands()
    {
        foreach (var tree in Versions(Parse("func run()\n    let result = if a\n        yield ()\n    else\n        yield loop\n            exit ()\n    return ()")))
        {
            var body = Function(tree).Body!;
            var conditional = Assert.IsType<IfKoto>(Assert.IsType<FieldKoto>(body.Items[0]).InitializerKoto);
            Assert.IsType<UnitLiteralKoto>(Assert.IsType<YieldKoto>(Assert.Single(conditional.Branches[0].Body.Items)).Expression);
            var loop = Assert.IsType<LoopKoto>(Assert.IsType<YieldKoto>(Assert.Single(conditional.ElseBody!.Items)).Expression);
            Assert.IsType<UnitLiteralKoto>(Assert.IsType<ExitKoto>(Assert.Single(loop.Body.Items)).Expression);
        }
    }

    [Fact]
    public void PreservesExplicitLabelAfterACompoundOperand()
    {
        foreach (var tree in Versions(Parse("func run() => label outer: loop => exit to outer (if flag => 1 else => 2)")))
        {
            var labeled = Assert.IsType<LabeledKoto>(Function(tree).ExpressionBody);
            var loop = Assert.IsType<LoopKoto>(labeled.Target);
            var exit = Assert.IsType<ExitKoto>(Assert.Single(loop.Body.Items));
            Assert.Equal("outer", exit.Label);
            var conditional = Assert.IsType<IfKoto>(Assert.IsType<ParenthesizedKoto>(exit.Expression).Operand);
            Assert.True(Binding.IsValueContext(conditional));
        }
    }

    [Fact]
    public void DiscardsAWholeNestedIfInABlockBody()
    {
        foreach (var tree in Versions(Parse("func run()\n    if flag\n        if other => 1 else => 2\n    else\n        ()")))
        {
            var outer = Assert.IsType<IfKoto>(Assert.Single(Function(tree).Body!.Items));
            var branch = outer.Branches[0].Body;
            Assert.False(branch.HasTrailingExpression);
            var inner = branch.Items[0] is ParenthesizedKoto parentheses ? parentheses.Operand : branch.Items[0];
            Assert.False(Binding.IsValueContext(Assert.IsType<IfKoto>(inner)));
        }
    }

    [Fact]
    public void KeepsIterationBodiesInDiscardContext()
    {
        var tree = Parse("func run()\n    loop\n        if flag => 1 else => 2\n    let result = loop\n        exit 1");
        var body = Function(tree).Body!;
        var loop = Assert.IsType<LoopKoto>(body.Items[0]);
        Assert.False(Binding.IsValueContext(loop));
        var conditional = Assert.IsType<IfKoto>(Assert.Single(loop.Body.Items));
        Assert.False(Binding.IsValueContext(conditional));
        Assert.True(conditional.Branches[0].Body.HasTrailingExpression);
        var valueLoop = Assert.IsType<LoopKoto>(Assert.IsType<FieldKoto>(body.Items[1]).InitializerKoto);
        Assert.True(Binding.IsValueContext(valueLoop));
        Assert.False(valueLoop.Body.HasTrailingExpression);
    }

    // PLAN G800 (SPEC 14.7, 14.8): a selection states each Body and Pattern as its part where it attaches it, so the Body rule reads no
    // arm list; a Subject, a condition and a guard are no part, and a replacement takes its slot's part.
    [Fact]
    public void SelectionPartsAreStatedAtAttachment()
    {
        foreach (var tree in Versions(Parse("func run() -> i32 => match x\n    .A if c => 1\n    .B\n        if b => 2 else if d => 3 else => 4")))
        {
            var match = Assert.IsType<MatchKoto>(Function(tree).ExpressionBody);
            Assert.False(KotoHelper.IsSelectionBody(match, match.Expression));
            for (var i = 0; i < match.Arms.Count; i++)
            {
                Assert.True(KotoHelper.IsSelectionBody(match, match.Arms[i].Body));
                Assert.Equal((SelectionRole.Body, i), (match.Arms[i].Body.SelectionRole, match.Arms[i].Body.SelectionArm));
                Assert.Equal((SelectionRole.Pattern, i), (match.Arms[i].Pattern.SelectionRole, match.Arms[i].Pattern.SelectionArm));
            }

            Assert.Equal(SelectionRole.None, match.Arms[0].Guard!.SelectionRole);
            var conditional = Assert.IsType<IfKoto>(Assert.IsType<CodeBlockKoto>(match.Arms[1].Body).Items[0]);
            Assert.False(KotoHelper.IsSelectionBody(match, conditional));
            for (var i = 0; i < conditional.Branches.Count; i++)
            {
                Assert.False(KotoHelper.IsSelectionBody(conditional, conditional.Branches[i].Condition));
                Assert.Equal((SelectionRole.Body, i), (conditional.Branches[i].Body.SelectionRole, conditional.Branches[i].Body.SelectionArm));
            }

            Assert.Equal((SelectionRole.Body, 2), (conditional.ElseBody!.SelectionRole, conditional.ElseBody.SelectionArm));
            var old = match.Arms[0].Body;
            var replacement = new CodeBlockKoto(old.CodeContext);
            Assert.True(KotoHelper.Replace(match, old, replacement));
            Assert.True(KotoHelper.IsSelectionBody(match, replacement));
            Assert.Equal(SelectionRole.None, old.SelectionRole);
        }
    }

    // SPEC 14.10.1, F.10.2: a named term is one node of the condition's own `and`s, its operand (a BitOr) and its binding, which is no part
    // that the condition evaluates; the tree and the text go around.
    [Theory]
    [InlineData("if find(1) as n and n > 0 => ()", "find(1) as n")]
    [InlineData("if not busy and a + b as sum and c as item: objref/Leaf<T> => ()", "a + b as sum", "c as item: objref/Leaf<T>")]
    [InlineData("while queue.pop() as job => ()", "queue.pop() as job")]
    [InlineData("require pet@move as dog: obj/Dog\n    else => return", "pet@move as dog: obj/Dog")]
    [InlineData("if a => ()\n    else if not b as c => ()", "not b as c")]
    public void ANamedTermIsOneNodeOfItsCondition(string statement, params string[] terms)
    {
        foreach (var tree in Versions(Parse("func run()\n    " + statement)))
        {
            var named = KotoTree.Walk(Function(tree)).OfType<SyntaxFormKoto>().Where(static x => x.Akind == KotoKind.NamedTerm).ToArray();
            Assert.Equal(terms, named.Select(static x => x.ToString()));
            Assert.All(named, static x =>
            {
                Assert.True(x.Parent is IfKoto or WhileKoto or RequireKoto or BinaryKoto { Akind: KotoKind.And });
                Assert.Equal((2, SelectionRole.None, SelectionRole.Pattern), (x.Operands.Length, x.Operands[0].SelectionRole, x.Operands[1].SelectionRole));
                Assert.Equal(KotoKind.BindingPattern, x.Operands[1].Akind);
                Assert.Equal((x.Operands[0].Span.Start, x.Operands[1].Span.End), (x.Span.Start, x.Span.End));
                Assert.NotNull(KotoHelper.ConditionOwner(x));
            });
        }
    }

    // SPEC 13.1, F.10.2: a condition that names no term is the Expression that it is anywhere else.
    [Theory]
    [InlineData("a and b == c and not d or e and f")]
    [InlineData("a or b and c")]
    [InlineData("a is T and b | c > d")]
    [InlineData("try a and b..c")]
    [InlineData("a and (b or c) and d = e")]
    public void AConditionWithoutANameIsAnExpression(string condition)
    {
        var expected = Assert.IsType<FieldKoto>(Assert.Single(Function(Parse("func run()\n    let x = " + condition)).Body!.Items)).InitializerKoto!;
        var actual = Assert.IsType<IfKoto>(Assert.Single(Function(Parse("func run()\n    if " + condition + " => ()")).Body!.Items)).Branches[0].Condition;
        Assert.Equal(KotoTree.Walk(expected).Select(static x => (x.Akind, x.ToString())), KotoTree.Walk(actual).Select(static x => (x.Akind, x.ToString())));
        Assert.False(KotoHelper.NamesTerm(actual));
    }

    private static FunctionKoto Function(Kotonoha tree)
        => Assert.IsType<FunctionKoto>(Assert.Single(tree.GeneratedFunction!.Body!.Items));

    private static Kotonoha Parse(string source)
    {
        var tree = Compilation.CreateForTest().Kotonoha;
        tree.CreateCodeContext().Parse(tree.RootKoto, source);
        var diagnostics = TestDiagnostics.Of(tree);
        Assert.True(diagnostics.Length == 0, source + "\n" + string.Join("\n", diagnostics.Select(x => x.Message)));
        return tree;
    }

    private static IEnumerable<Kotonoha> Versions(Kotonoha parsed)
    {
        yield return parsed;
        var compilation = Compilation.CreateForTest();
        var restored = new Kotonoha(compilation);
        TinyhandSerializer.DeserializeObject(TinyhandSerializer.Serialize(parsed), ref restored);
        restored!.OnDeserialized(compilation);
        yield return restored;
        var builder = new IndentedStringBuilder();
        string source;
        try
        {
            restored.RootKoto.UnparseAll(ref builder);
            source = builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }

        yield return Parse(source);
    }
}
