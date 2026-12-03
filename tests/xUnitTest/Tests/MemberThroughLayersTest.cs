// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 3.4.3: a member or Tuple element selected through several reference layers is reached through one
/// reference to its declaring Type, shared when any layer is shared and exclusive otherwise.</summary>
public class MemberThroughLayersTest
{
    private const string P = "struct P\n    public var v: i32\n    public var name: string\n    public init(v: i32, name: string)\n        self.v = v\n        self.name = name@move\n";

    private const string Source =
        P + "let a = P.init(1, \"a\")\nlet views = [a@ref]\nfor v in views\n    require v.v == 1 else => $abort(\"read\")\n    Console.writeLine(v.name)\n" +
        "var b = P.init(1, \"b\")\nvar exclusive: [1 of uniq/P] = [b@uniq]\nfor v in exclusive@uniq\n    v.v += 10\n    v.v = v.v + 1\nfor v in exclusive\n    require v.v == 12 else => $abort(\"write\")\n" +
        "let t: (i32, i32) = (1, 2)\nlet tuples = [t@ref]\nfor r in tuples\n    require r.0 + r.1 == 3 else => $abort(\"tuple\")\nConsole.writeLine(\"ok\")";

    // SPEC 15.6.4 (H3b T30): the exclusive iteration over `exclusive`'s uniq elements keeps the direct Loans naming its own targets past
    // layer 1 (retention per argument: exclusive's element storage can hold a borrow formed through the iteration's argument), so
    // exclusive carries the iteration's exclusive Loan on itself and the MIR rejects this valid program by the SPEC's letter at the later
    // shared iteration, and generation refuses it; the old analysis accepted it and ran it to "a\nok\n". The ends of `b` and `exclusive`
    // observe no Loan: each storage end replaces its holder, the only value that carries the Loan on it (15.6: "other than those P
    // replaces"; 15.6.3), and b's storage, of a Type that holds no Loan, retains nothing (MirBorrowsTest's exclusiveElements, the A5 value
    // redesign's U6; R4-M120's untracked rule had carried the store to storage the body does not own). H5's (e) list (the owner,
    // 2026-11-03, 「推奨どおり」, board O-1): PLAN G148 (2), GXS adopted with its extension (exclusive-element collections), restores the
    // acceptance and re-points this test back to its run. The program is valid (SPEC 3.4.3, 14.6.2, 15.6.4: the iterator's raw layer
    // retains nothing, S2-h13); its record stays at A3b; predicted to move at L1b, raw-c ruling 83 item 1 (the iterator's raw layer states an Origin, `raw/E during
    // source`, which A3b's stated-layer route still reads).
    [Fact]
    public void FieldsAndTupleElementsAreSelectedThroughLayers()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Accepts);
        MirTargetSide.Check(c, (DiagnosticCode.ComparisonLoanConflict_Kd, MirTargetSide.At("for v in exclusive\n", "exclusive")));
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void ASharedLayerBoundsTheSelectedPathToSharedAccess()
    {
        var c = MinimalEmissionTest.Analyze(P + "var a = P.init(1, \"a\")\nvar views: [1 of uniq/P] = [a@uniq]\nfor v in views\n    v.v = 5");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.SharedPathAccess_Kd);
    }

    [Fact]
    public void TheOuterLoansStayActiveWhileTheSelectionIsUsed()
    {
        var c = MinimalEmissionTest.Analyze(P + "var a = P.init(1, \"a\")\nvar views: [1 of uniq/P] = [a@uniq]\nfor v in views@uniq\n    let name: ref/string = v.name@ref\n    views = [a@uniq]\n    Console.writeLine(name)");
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }
}
