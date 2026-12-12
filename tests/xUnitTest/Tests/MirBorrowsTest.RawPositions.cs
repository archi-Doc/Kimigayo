// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// A Storage and a view over a raw pointer (PLAN G597's L2). The probe families of a raw layer's step by its position (DECISIONS BU-113;
// PLAN G487, G493, G501) stated a raw layer's Origin and went with that rule in raw C C1b-2b (SPEC 5.7, S1-h44).
public sealed partial class MirBorrowsTest
{
    // SPEC 5.3 (PLAN G597's L2; the Middle's C-459 ruling, B's ruling 12 C2): a Storage over a raw pointer Place is `copy p`'s value, so
    // its element step is p's raw referent (MirSteps.Index's table), never p's own storage. Twin r4, labelled from SPEC first, valid in
    // each form, where v's referent is written while the view v lives: after the remainder's raw word p is overwritten ("overwrite") or
    // moved ("move"), and while a shared borrow r of p is live ("borrowed"). A5 reports nothing. A valid-program control: it passes with
    // and without MirSteps.Index's raw row in all three forms, so it pins no difference between the readings (B's ruling 15); the pin was
    // r8 (AStorageOverARawPointerKeepsNoLoan) until raw C A3a, where a write through a raw pointer stopped reaching anything. A hand-built
    // body.
    [Theory]
    [InlineData("overwrite")]
    [InlineData("move")]
    [InlineData("borrowed")]
    public void AStorageOverARawPointerBorrowsNoneOfItsWord(string form)
    {
        var c = MirBuildTest.Compile("func w() -> i32 => 1\n");
        var program = c.BuildMir();
        program.Problems.Clear();
        var body = new MirBody();
        body.Reset(Body(program, "w").Key, default);
        body.AddLocal(c.Types, new(BoundType.I32, MirLocalKind.Return, default));
        var pointer = c.Types.Pointer(BoundType.I32);
        var reference = c.Types.Reference(SemanticsKind.Ref, pointer);
        MirPlace Local(BoundType type) => new(body.AddLocal(c.Types, new(type, MirLocalKind.Var, default)));
        var (p, q, v, r) = (Local(pointer), Local(pointer), Local(pointer), Local(reference));
        SourceInfo At(int id) => new(new(0, id), 0, true);
        int Constant(BoundType type, long n) => body.AddOperand(MirOperand.Const(body.Const(new(MirConstKind.Integer, type, n))));
        var block = body.AddBlock();
        body.Push(block, MirStatement.Assign(p, MirRvalue.Use(Constant(pointer, 0)), At(1)));
        body.Push(block, MirStatement.Assign(v, MirRvalue.Storage(p, pointer), At(2)));
        var during = form switch
        {
            "move" => MirStatement.Assign(q, MirRvalue.Use(body.AddOperand(MirOperand.Move(p))), At(3)),
            "borrowed" => MirStatement.Assign(r, MirRvalue.Ref(MirRefKind.Shared, p, reference), At(3)),
            _ => MirStatement.Assign(p, MirRvalue.Use(Constant(pointer, 0)), At(3)),
        };
        body.Push(block, during);
        body.Push(block, MirStatement.Assign(body.Project(c.Types, v, MirProjectionKind.Deref, 0), MirRvalue.Use(Constant(BoundType.I32, 5)), At(4)));
        if (form == "borrowed")
        {
            body.Push(block, MirStatement.Of(MirStatementKind.FakeRead, r, At(5)));
        }

        body.Push(block, MirStatement.Assign(new(0), MirRvalue.Use(Constant(BoundType.I32, 1)), At(6)));
        body.Terminate(block, MirTerminator.Return(At(7)));
        new Stratum(c.Types).Run(program, Validated(c, body));
        Assert.Empty(program.Problems.All.ToArray());
    }

    // SPEC 5.3 (PLAN G597's L2; the Middle's C-459 answer, B's ruling 16): twins r5 ("stored") and r5r ("returned"), labelled from SPEC
    // first, both valid. `p[n]` is `*(p + n)`, so `v = storage(p)` over the raw pointer parameter p is p's value: v addresses p's
    // referent, the caller's, never p's own storage. r5 keeps v in `(*out).w`, a raw word the caller holds through the exclusive
    // parameter `out`; r5r returns v. A5 reports nothing. Controls too (B's ruling 16 (a)): the Index reading reports nothing in either
    // form, so they pin no difference between the readings; the pin was r8 (AStorageOverARawPointerKeepsNoLoan) until raw C A3a. A
    // hand-built body.
    [Theory]
    [InlineData("stored")]
    [InlineData("returned")]
    public void AStorageOverARawPointerParameterAddressesItsReferent(string form)
    {
        var stored = form == "stored";
        var c = MirBuildTest.Compile(stored ? "struct Out\n    var w: raw/i32\nfunc w(p: raw/i32, out: uniq/Out)\n    out.w = p\n" : "func w(p: raw/i32) -> raw/i32 => p\n");
        var program = c.BuildMir();
        program.Problems.Clear();
        var shape = Body(program, "w");
        var body = new MirBody();
        body.Reset(shape.Key, default);
        foreach (var local in shape.Locals[..(stored ? 3 : 2)])
        {
            body.AddLocal(c.Types, local); // The Return local and the Arg locals p (and out), as the builder gives them.
        }

        var (p, pointer) = (new MirPlace(1), shape.Locals[1].Type!);
        var v = new MirPlace(body.AddLocal(c.Types, new(pointer, MirLocalKind.Var, default)));
        SourceInfo At(int id) => new(new(0, id), 0, true);
        var block = body.AddBlock();
        body.Push(block, MirStatement.Assign(v, MirRvalue.Storage(p, pointer), At(1)));
        var holder = stored ? body.Project(c.Types, body.Project(c.Types, new(2), MirProjectionKind.Deref, 0), MirProjectionKind.Field, 0) : new MirPlace(0);
        body.Push(block, MirStatement.Assign(holder, MirRvalue.Use(body.AddOperand(MirOperand.Copy(v))), At(2)));
        if (stored)
        {
            var unit = body.AddOperand(MirOperand.Const(body.Const(new(MirConstKind.Unit, BoundType.Unit, 0))));
            body.Push(block, MirStatement.Assign(new(0), MirRvalue.Use(unit), At(3)));
        }

        body.Terminate(block, MirTerminator.Return(At(4)));
        new Stratum(c.Types).Run(program, Validated(c, body));
        Assert.Empty(program.Problems.All.ToArray().Select(static x => $"{x.Code} {x.Subject.Id}"));
    }

    // SPEC 5.2, 5.3 (PLAN G597's L2; B's ruling 16 (a), U3's twin r8): SPEC 5.2's `anchored` example over a Storage. p addresses x
    // (`p = x@raw`), and `v = storage(p)` is `p + 0`, p's value (SPEC 5.3), so a reference written through v (`*v = y@ref`) lands in x.
    // A write through a raw pointer keeps no Loan live and makes no storage retain anything (SPEC 5, S1-h18; S1-h23 rewrites the
    // `anchored` example: `y = 5` is valid, with undefined behavior at the write), so "read", x read after `y = 5`, is valid with
    // undefined behavior (V, FIRST raw C A3a; labelled INVALID and a ComparisonLoanConflict_Kd at `y = 5` until then, when the raw
    // reading of a Storage carried what p reached), and its counterpart "unread" stays valid. The A5 layer: a hand-built body, since the
    // library's one producer writes nothing through its view, so no compiled program observes the row.
    [Theory]
    [InlineData("read")]
    [InlineData("unread")]
    public void AStorageOverARawPointerKeepsNoLoan(string form)
    {
        var c = MirBuildTest.Compile("func w() -> i32 => 1\n");
        var program = c.BuildMir();
        program.Problems.Clear();
        var body = new MirBody();
        body.Reset(Body(program, "w").Key, default);
        body.AddLocal(c.Types, new(BoundType.I32, MirLocalKind.Return, default));
        var reference = c.Types.Reference(SemanticsKind.Ref, BoundType.I32);
        var pointer = c.Types.Pointer(reference);
        MirPlace Local(BoundType type) => new(body.AddLocal(c.Types, new(type, MirLocalKind.Var, default)));
        var (z, y, x, p, v) = (Local(BoundType.I32), Local(BoundType.I32), Local(reference), Local(pointer), Local(pointer));
        SourceInfo At(int id) => new(new(0, id), 0, true);
        int Constant(long n) => body.AddOperand(MirOperand.Const(body.Const(new(MirConstKind.Integer, BoundType.I32, n))));
        var block = body.AddBlock();
        body.Push(block, MirStatement.Assign(z, MirRvalue.Use(Constant(0)), At(1)));
        body.Push(block, MirStatement.Assign(y, MirRvalue.Use(Constant(1)), At(2)));
        body.Push(block, MirStatement.Assign(x, MirRvalue.Ref(MirRefKind.Shared, z, reference), At(3)));
        body.Push(block, MirStatement.Assign(p, MirRvalue.Ref(MirRefKind.Raw, x, pointer), At(4)));
        body.Push(block, MirStatement.Assign(v, MirRvalue.Storage(p, pointer), At(5)));
        body.Push(block, MirStatement.Assign(body.Project(c.Types, v, MirProjectionKind.Deref, 0), MirRvalue.Ref(MirRefKind.Shared, y, reference), At(6)));
        body.Push(block, MirStatement.Assign(y, MirRvalue.Use(Constant(5)), At(7)));
        if (form == "read")
        {
            body.Push(block, MirStatement.Of(MirStatementKind.FakeRead, x, At(8)));
        }

        body.Push(block, MirStatement.Assign(new(0), MirRvalue.Use(Constant(1)), At(9)));
        body.Terminate(block, MirTerminator.Return(At(10)));
        new Stratum(c.Types).Run(program, Validated(c, body));
        Assert.Empty(program.Problems.All.ToArray().Select(static e => $"{e.Code} {e.Subject.Id}"));
    }

    // SPEC 5.2.2, 15.6 (PLAN G597's L2, its twins r1-r3, labelled from SPEC first): an exclusive view's elements are its receiver's, so a
    // reference written through the view is held by the receiver: r1 through a whole view and r2 through a displaced one write y's Loan
    // into a, then y is written while a is read below (invalid, the conflict at `y = 5`); r3 without the write (valid).
    [Fact]
    public void AnExclusiveViewsWrittenReferenceIsItsReceivers()
        => Assert.Equal(
            ["r1: y = 5", "r2: y = 5"],
            Problems("""
                func r1()
                    var z: i32 = 0
                    var y: i32 = 1
                    var a: Array<ref/i32> = [z@ref, z@ref]
                    var v = a.sliceUniq(..)
                    v[0] = y@ref
                    y = 5
                    inspect(a@ref)
                func r2()
                    var z: i32 = 0
                    var y: i32 = 1
                    var a: Array<ref/i32> = [z@ref, z@ref]
                    var v = a.sliceUniq(1..)
                    v[0] = y@ref
                    y = 5
                    inspect(a@ref)
                func r3()
                    var z: i32 = 0
                    var y: i32 = 1
                    var a: Array<ref/i32> = [z@ref, z@ref]
                    var v = a.sliceUniq(..)
                    v[0] = y@ref
                    inspect(a@ref)
                """));

    // SPEC 5.3, 8.15.3 (PLAN G597's L2; the Middle's C-476 C3): the MIR-layer observation of MirBuilder.Form, on Storage.sliceUniq's
    // body, labelled from SPEC first, valid. Its call `viewStart(state.storage, selected.start)` is no Call: it is the keyed Storage over
    // the remainder's raw pointer Place `state.storage`, `storage(_1.0, copy _n.0, const type R)`, with the selected start and a Type
    // token of the body's open R, which each instance decides (fail-before: without Form's branch the call stays a Call, which the MIR
    // validator records as an Operation finding, and no keyed Storage line appears). Its view start is `state.storage + start` (SPEC
    // 5.3), an address among the elements the remainder's pointer reaches in what `source` covers, never the by-value parameter state's
    // own storage, so the view is `during source` as the signature states: the library check (A1-A5 over every library body) and the
    // MIR validator report nothing, with and without MirSteps.Index's raw row (it writes nothing through its view), so it pins no
    // difference between the readings.
    [Fact]
    public void SliceUniqsViewStartAddressesTheRemaindersElements()
    {
        var c = SemanticSnapshotTest.Bind("library").Compilation;
        var program = new MirAnalysis(c.Types).Run(new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1), 1);
        Assert.Empty(program.Problems.All.ToArray().Select(static x => $"{x.Code} {x.Subject.Module}:{x.Subject.Id}"));
        Assert.Empty(program.Findings);
        var body = program.Bodies.ToArray().Single(
            static x => x.Key.Decl is { Name: "sliceUniq", Scope.Owner: DeclarationContainerKoto { Name: "Storage" } });
        var text = new StringBuilder();
        MirDump.Write(body, text, new MirDropTable());
        var view = Assert.Single(text.ToString().Split('\n'), static x => x.Contains("= storage(", StringComparison.Ordinal));
        Assert.Matches(@"^ +(\* )?_\d+ = storage\(_1\.0, copy _\d+\.0, const type R\)", view);
    }
}
