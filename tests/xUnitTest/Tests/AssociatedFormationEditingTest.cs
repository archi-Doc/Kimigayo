// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class AssociatedFormationEditingTest
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void FormationEditRevokesAndRestoresTheCertificate(bool capability, bool nested)
    {
        var source = "contract C\n    associate Item(a, b)" + (capability ? " is Copy" : string.Empty) + " for " + (nested ? "(ref/(ref/i32 during a) during b, i32)" : "ref/(ref/i32 during a) during b") + "\nstruct S\n    Self is C\n    associate C.Item(a, b) is i32\nfunc f(q: ref/i32) -> S.Item(static, q) => 42\nlet n: i32 = 1\nrequire f(n@ref) == 42 else => $abort(\"value\")";
        var c = MinimalEmissionTest.Analyze(source);
        using var output = new StringWriter();
        Assert.True(c.Generate(output), MinimalEmissionTest.Describe(c));
        var original = Formation(c.Kotonoha.RootKoto, nested);
        var parent = original.Parent!;
        var donor = ParseTestHelper.ParseSuccess(source.Replace("ref/(ref/i32 during a) during b", "ref/(ref/i32 during b) during a", StringComparison.Ordinal));
        var replacement = Formation(donor.RootKoto, nested);
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(parent, original, replacement));
        output.GetStringBuilder().Clear();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
        Assert.False(c.Bind().IsComplete);
        Assert.True(KotoHelper.Replace(parent, replacement, original));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));

        static Koto Formation(Koto root, bool nested)
        {
            foreach (var node in KotoTree.Walk(root))
            {
                if (node is IsKoto { FormationType: { } formation })
                {
                    return nested ? Assert.IsType<TupleTypeKoto>(formation).ElementNodes[0] : formation;
                }

                if (node is SyntaxFormKoto { Akind: KotoKind.AssociatedType, Operands.Length: 2 } bare)
                {
                    return nested ? Assert.IsType<TupleTypeKoto>(bare.Operands[1]).ElementNodes[0] : bare.Operands[1];
                }
            }

            throw new InvalidOperationException("Missing formation Type.");
        }
    }

    // SPEC 8.1.2, 8.5: editing a pair-layer family's admitted set or its specification revokes its formation, and restoring the
    // clause restores it, without any state left from the edited pass. The edited layer asks the family's own `a outlives static`, which nothing
    // gives; `s/T during static` asks `T outlives static`, a condition that the conformance publishes and each use proves (8.5.4, 8.6.1).
    [Theory]
    [InlineData("s is owner or ref", "s is owner or obj")]
    [InlineData("associate Peek.Item(a) is s/T during a", "associate Peek.Item(a) is s/(ref/i32 during a) during static")] // `a outlives static` names the family's own Origin, so no conformance publishes it (SPEC 8.5.4, 8.6.1)
    public void PairLayerFamilyEditRevokesAndRestoresItsFormation(string original, string edited)
    {
        const string Source = "contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T>\n    s is owner or ref\n    T is Copy\n    Self is Peek\n" +
            "    associate Peek.Item(a) is s/T during a\n    var item: s/T\n    public init(item: s/T) => self.item = item@move\nlet h = H<i32>.init(4)";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var clause = Clause(c.Kotonoha.RootKoto, original);
        var parent = clause.Parent!;
        var replacement = Clause(ParseTestHelper.ParseSuccess(Source.Replace(original, edited, StringComparison.Ordinal)).RootKoto, edited);
        var reader = new TokenReader(replacement.CodeContext, string.Empty, []);
        var placeholder = new IsKoto(ref reader, default, new CodeBlockKoto(replacement.CodeContext), new CodeBlockKoto(replacement.CodeContext));
        ParseTestHelper.Detach(replacement, placeholder);
        Assert.True(KotoHelper.Replace(parent, clause, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.True(KotoHelper.Replace(parent, replacement, clause));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));

        static Koto Clause(Koto root, string text)
            => KotoTree.Walk(root).OfType<IsKoto>().First(x => x.ToString() == text);
    }
}
