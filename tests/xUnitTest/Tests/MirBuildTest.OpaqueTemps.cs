// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>An Opaque temp of the MIR build is no storage (PLAN G247; DECISIONS R4-M149): no Ref, pair-case acquisition or case
/// adaptation lends a Place in a temp the builder holds an Opaque value in.</summary>
public sealed partial class MirBuildTest
{
    // SPEC 23.1.2, 3.6, 13.5.6 (PLAN G247; DECISIONS R4-M149, amending R4-M109 (a) and L1): a lending rvalue over a Place rooted at an
    // Opaque temp (the derived value of `w`, `h` or `b`, each use of which rests on its unresolved Type: the key `Missing` names nothing,
    // a local of no Type, PLAN G1073) is its consumer's derived value, an Opaque whose site names the temp. The forms: a Borrow of a
    // Field chain, in parentheses, of the rejected name itself, an address; an upcast's view; a runtime index's guard and its element's
    // Borrow, also with a write; a Slice's backing and first element; `.capacity`; a runtime Type test; an update's Writeback; a
    // method's receiver; a Subject; a pair-case acquisition; a case adaptation (fail-before: each a Ref, PairAcquire or Adapt of a
    // Place in the temp). A getter-only Property's update lends nothing: its read is a call whose receiver `w` rests on its unresolved
    // Type (PLAN G214; before, the getter took its own derived value of the receiver, DECISIONS R4-M109), so the update is that failed
    // read's derived value, and nothing of it lends; since DECISIONS Z27 the update's site names its target's kept receiver, w's
    // derived value in its Opaque temp, as an enclosing use (derived; fail-before: w's root, no derived value). The
    // valid twin (an i32 key) lends the local each time and holds no Opaque value or construction record (R5's guard that a complete
    // compilation never reaches Unlent); a literal's Borrow, valid in both, lends its materialized temporary (implementation review 1's
    // B1). Each row: f's lending rvalues and derived values in order, a lent root by name, `opaque` for a temp an Opaque is assigned to,
    // else `temp`; `derived` for an Opaque naming one such temp. The lists of the `Missing` key are the MIR build's, read from G1278-A's
    // run (F3; F's G1278-7, G1278-9 (4)): each holds only `derived` values (two to four; `w.inner.mutate()` none), so no row lends a
    // Place in the temp. Under that key a method call over the temp rests whole (its receiver has no Type, so no method is selected, and
    // its Opaque keeps only its arguments): its receiver is never lowered, so `w.inner.mutate()` lends nothing and `w.inner.pick()`'s
    // derived value is its `let`'s, the match row's its Subject's (the Middle's C-563; F's G1278-12).
    [Theory]
    [InlineData("let p = w.v@ref", "derived | derived | derived", "Shared w")]
    [InlineData("let p = w.inner.n@uniq", "derived | derived | derived | derived", "Uniq w")]
    [InlineData("let p = (w.v)@ref", "derived | derived | derived", "Shared w")]
    [InlineData("let p = h@ref", "derived | derived", "Shared h")]
    [InlineData("let p = w.v@raw", "derived | derived | derived", "Raw w")]
    [InlineData("let view = w.sq@objref/Shape", "derived | derived | derived", "Shared w")]
    [InlineData("let i = 1\n    let p = w.arr[i]@ref", "derived | derived | derived", "Shared w | Shared w")]
    [InlineData("let p = w.xs[g()]@ref", "derived | derived | derived", "Shared w | Shared w")]
    [InlineData("let i = 1\n    w.arr[i] = 3", "derived", "Shared w")]
    [InlineData("let s = w.xs[0..1]", "derived | derived", "Shared w | Raw w")]
    [InlineData("let n = w.xs.capacity", "derived | derived | derived", "Shared w")]
    [InlineData("let k = w.sq is Square", "derived | derived | derived", "Shared w")]
    [InlineData("w.v += 1", "derived", "TwoPhaseUniq w")]
    [InlineData("w.q += 1", "derived", "TwoPhaseUniq w | Shared w")]
    [InlineData("w.inner.mutate()", "", "TwoPhaseUniq w")]
    [InlineData("let r = w.inner.pick()", "derived", "Shared w")]
    [InlineData("let r: ref/i32 = match w.inner\n        let x => x.pick()", "derived", "Shared w")]
    [InlineData("b.item", "derived", "acquire b")]
    [InlineData("let x = b.item", "derived | derived", "acquire b")]
    [InlineData("let x = keepS(b.item)", "derived | derived | derived", "acquire b")]
    [InlineData("let r = w.v@s", "derived | derived | derived", "adapt w")]
    [InlineData("let p = 1@ref", "Shared temp", "Shared temp")]
    [InlineData("let p = 5@uniq", "Uniq temp", "Uniq temp")]
    [InlineData("let p = (1)@ref", "Shared temp", "Shared temp")]
    public void AnOpaqueTempLendsNothing(string statement, string failed, string valid)
    {
        foreach (var (key, expected) in new[] { ("Missing", failed), ("i32", valid) })
        {
            var c = Compile(RejectedRoots(key) + "    " + statement + "\npublic func main() => ()\n");
            Assert.Equal(key == "Missing", c.Binding.Issues.Any());
            var program = c.BuildMir();
            Assert.Empty(program.Findings);
            var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
            Assert.Equal(expected.Length == 0 ? [] : expected.Split(" | "), Lending(c, body, RejectedRoots(key).Length));
            if (key == "i32")
            {
                // A complete compilation holds no Opaque value and no construction record, so none of its rvalues reaches Unlent.
                Assert.DoesNotContain(program.Bodies.ToArray(), static x => x.HasOpaque);
                Assert.Empty(program.Records(MirRecordClass.Construction));
            }
        }
    }

    // The Middle's C-563 (SPEC 11.3, 11.3.1, 23.1.2; DECISIONS R4-M149): the method-receiver form AnOpaqueTempLendsNothing's `Missing` key
    // cannot reach (`w.inner.mutate()` rests whole). A setter whose written receiver fails (`uniq/Missing`, its one record; SPEC 11.3.1
    // fixes it as `uniq/Self`) executes over the failed self slot (PLAN G1073), and its `storage` keeps the Property's Type `In` (SPEC
    // 11.3), so the method is selected and bound: `storage` is the slot's derived value in an Opaque temp, and the receiver's borrow of
    // that temp is the call's derived value. The valid twin borrows `self`. This key observes existing behavior; no fail-before was run.
    [Theory]
    [InlineData("storage.mutate()", "TwoPhaseUniq self")]
    [InlineData("storage.look()", "Shared self")]
    public void AStorageReceiverOverAFailedSelfLendsNothing(string statement, string valid)
    {
        foreach (var (key, expected) in new[] { ("Missing", "derived | derived"), ("Self", valid) })
        {
            var c = Compile($"""
                struct In
                    public var n: i32 = 0
                    public init() => ()
                    public func mutate(self: uniq/Self) => ()
                    public func look(self: ref/Self) => ()
                struct HW
                    public var x: In = In.init()
                        set(self: uniq/{key}, value: In) -> ()
                            {statement}
                    public init() => ()
                public func main() => ()

                """);
            string[] records = key == "Missing" ? ["UnresolvedBinding_Kd Missing"] : [];
            Assert.Equal(records, c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}"));
            var program = c.BuildMir();
            Assert.Empty(program.Findings);
            Assert.Empty(program.Records(MirRecordClass.Construction));
            var body = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "x.Set");
            Assert.Equal(expected.Split(" | "), Lending(c, body, 0));
            Assert.Equal(key == "Missing", body.HasOpaque);
        }
    }

    // SPEC 13.7.2, 23.1.2 (DECISIONS R5-M195, R7-M<m>; PLAN G323): an update whose route rests over a typed target (its undecided
    // placement, HirTables.UndecidedPlacement) keeps steps 1, 2 and 4: the target is located and reserved once and written, and only the
    // computed value (step 3) is the gate's derived value, an Opaque whose site names the old value and the secured operand, of the
    // write's input Type, with no operation or route call: a built-in operator's, a stored destination's (a Writeback reservation and an
    // assignment through it), a setter's (`h3`: the receiver reserved, `get`, then `set` taking an i64 temp), a user route's over a
    // stored `Num` (`h5`: the old value replaced with its drop, the operand taken by the site alone, so no drop or second take of it) and a
    // Property with a custom `get` and a standard `set` (the Field's Type). The valid twin computes its Binary into the reservation; a
    // rejected update stays one Opaque without its write (R5-M195's Unchanged). Each row: the update's assignments, calls and drops in
    // order (Written; fail-before: the validator's finding on h3 and h5, and `x += missing` and `h.x += missing` a Binary over the
    // operand's derived value).
    [Theory]
    [InlineData(
        "func f()\n    var x: i32 = 0\n    x += missing\n",
        "x += missing",
        "opaque/0 none -> temp | TwoPhaseUniq x | opaque/2 i32 -> temp | Move temp -> *temp | Const -> temp")]
    [InlineData(
        "struct Holder\n    var raw: i64 = 0\n    public init() => ()\n    public computed level: i32\n        get() -> i32 => 0\n" +
        "        set(value: i64) -> () => self.raw = value\nfunc f()\n    var h = Holder.init()\n    h.level += missing\n",
        "h.level += missing",
        "opaque/0 none -> temp | TwoPhaseUniq h | Shared h | call level.Get(Move temp) -> temp | opaque/2 i64 -> temp | call level.Set(Move temp, Move temp) -> temp")]
    [InlineData(
        "struct Num\n    Self is Addable<Num>\n    associate Addable<Num>.Output is Num\n    public init() => ()\n" +
        "    public func added(self: ref/Self, right: ref/Num) -> Num => Num.init()\nfunc f()\n    var m = Num.init()\n    m += nope\n",
        "m += nope",
        "opaque/0 none -> temp | TwoPhaseUniq m | opaque/2 Num -> temp | Move temp -> *temp | Const -> temp")]
    [InlineData(
        "struct HW\n    public var x: i32\n        get() -> i32\n            return storage\n    public init(x: i32) => self.x = x\nfunc f()\n" +
        "    var h = HW.init(x: 3)\n    h.x += missing\n",
        "h.x += missing",
        "opaque/0 none -> temp | TwoPhaseUniq *h | Shared h | call x.Get(Move temp) -> temp | opaque/2 i32 -> temp | Move temp -> *temp | Const -> temp")]
    [InlineData("func f()\n    var x: i32 = 0\n    x += 1\n", "x += 1", "TwoPhaseUniq x | BinaryOp -> *temp | Const -> temp")]
    [InlineData("func f()\n    var x: i32 = 0\n    x += \"a\"\n", "x += \"a\"", "Const -> temp | opaque/2 none -> temp | drop temp")]
    public void ARestingUpdateWritesADerivedResult(string source, string text, string expected)
    {
        var c = Compile(source + "public func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Records(MirRecordClass.Construction));
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        Assert.Equal(expected, Written(c, body, source.IndexOf(text, StringComparison.Ordinal), text.Length));
    }

    // A function `f<s/T>(value: s/T)` whose locals `w` (a struct), `h` (a Dictionary) and `b` (a struct of a pair-typed item) take a key
    // Type: `Missing`, which names nothing, so that each local's written Type is unresolved and each use of it rests (a local of no Type,
    // MirLocal's own Opaque source; PLAN G1278: a written Type with a failed clause is judged only where it is written, so its locals'
    // uses carry it and lend), or i32, the valid twin; `t`
    // is a valid string the independent-error rows move. Its statements follow (AnOpaqueTempLendsNothing, MirBorrowsTest's
    // AnOpaqueTempKeepsTheIndependentRecords).
    internal static string RejectedRoots(string key) => $$"""
        open struct Shape
            public var size: i32
            protected init(size: i32) => self.size = size
        struct Square : Shape
            public init(size: i32) : base(size) => ()
        struct In
            public var n: i32 = 0
            public init() => ()
            public func mutate(self: uniq/Self) => ()
            public func pick(self: ref/Self) -> ref/i32 during self => self.n@ref
            public func put(self: uniq/Self, k: i32) => ()
        struct W<K>
            K is Equatable
            public var v: i32 = 0
            public var inner: In = In.init()
            public var arr: [2 of i32] = [0, 0]
            public var xs: Array<i32> = []
            public var d: Dictionary<i32, i32> = [:]
            public var sq: obj/Square = Kimi.Intrinsics.makeObj<Square>(Square.init(3))
            public var q: i32 = 0
                get() -> i32 => storage
            public init() => ()
        struct B<K, T>
            K is Equatable
            public var item: T
            public init(item: T) => self.item = item@move
        func see(p: ref/i32) => ()
        func hold(value: ref/i32) -> ref/i32 during value => value
        func keepS<s/T>(x: s/T) -> s/T => x@move
        func g() -> i32 => 0
        func take(x: string) -> i32 => 5
        func use(x: string) => ()
        func f<s/T>(value: s/T)
            s is owner or uniq
            T is Copy
            var w: W<{{key}}> = W<{{key}}>.init()
            var h: Dictionary<{{key}}, i32> = [:]
            var b: B<{{key}}, s/T> = B<{{key}}, s/T>.init(item: value)
            var t = "t"

        """;

    // A body's lending rvalues (a Ref, a pair-case acquisition, a case adaptation) and derived values in order, of the statements at or
    // after a source offset: `{kind} {root}` for a lending one, its root by name, `opaque` for a temp an Opaque is assigned to, else
    // `temp`; `derived` for an Opaque whose site names only such a temp.
    private static string[] Lending(Compilation c, MirBody body, int start)
    {
        var statements = body.Statements.ToArray();
        var opaque = statements.Where(x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Opaque } && body.Locals[x.Place.Root].Name is null)
            .Select(static x => x.Place.Root).ToHashSet();
        string Root(int root) => root < 0 ? "static" : body.Locals[root].Name ?? (opaque.Contains(root) ? "opaque" : "temp");
        return [.. statements.Where(x => x.Kind == MirStatementKind.Assign && c.SyntaxOf(x.Source.Syntax).Span.Start >= start).Select(x => x.Rvalue switch
        {
            { Kind: MirRvalueKind.Ref or MirRvalueKind.Storage } borrow => $"{(MirRefKind)borrow.Op} {Root(borrow.Place.Root)}",
            { Kind: MirRvalueKind.Adapt } adapt => $"adapt {Root(adapt.Place.Root)}",
            { Kind: MirRvalueKind.Use } use when body.Operands[use.Start] is { Kind: MirOperandKind.PairAcquire } operand =>
                $"acquire {Root(operand.Place.Root)}",
            { Kind: MirRvalueKind.Opaque } derived when body.OpaqueSites[derived.Arg] is { Count: 1 } site &&
                Root(body.OpaqueUses[site.Start].Root) == "opaque" => "derived",
            _ => null,
        }).OfType<string>()];
    }

    // A body's assignments, calls and drops built at a source range, in block order (ARestingUpdateWritesADerivedResult): a borrow's
    // kind and Place; an Opaque's site use count and Type (`none`), an operand or another rvalue's kind, into its Place; a call's callee and
    // operands into its Place; a drop's Place. A root by name, else `temp`, `*` before a Place through a projection.
    private static string Written(Compilation c, MirBody body, int start, int length)
    {
        bool At(in SourceInfo source) => c.SyntaxOf(source.Syntax).Span.Start - start is var offset && offset >= 0 && offset < length;
        string Place(MirPlace place)
            => (place.Projection == 0 ? string.Empty : "*") + (place.Root < 0 ? "static" : body.Locals[place.Root].Name ?? "temp");
        string Operand(int at)
            => body.Operands[at] is { Kind: MirOperandKind.Const } ? "Const" : $"{body.Operands[at].Kind} {Place(body.Operands[at].Place)}";
        var statements = body.Statements;
        var rows = new List<string>();
        foreach (var block in body.Blocks)
        {
            for (var i = block.Start; i < block.Start + block.Count; i++)
            {
                if (statements[i] is { Kind: MirStatementKind.Assign } assign && At(assign.Source))
                {
                    rows.Add(assign.Rvalue switch
                    {
                        { Kind: MirRvalueKind.Ref } borrow => $"{(MirRefKind)borrow.Op} {Place(borrow.Place)}",
                        { Kind: MirRvalueKind.Opaque } derived =>
                            $"opaque/{body.OpaqueSites[derived.Arg].Count} {derived.Type?.ToString() ?? "none"} -> {Place(assign.Place)}",
                        { Kind: MirRvalueKind.Use } use => $"{Operand(use.Start)} -> {Place(assign.Place)}",
                        var other => $"{other.Kind} -> {Place(assign.Place)}",
                    });
                }
            }

            if (At(block.Terminator.Source))
            {
                switch (block.Terminator)
                {
                    case { Kind: MirTerminatorKind.Call } call:
                        var operands = Enumerable.Range(call.Start, call.Count).Select(Operand);
                        rows.Add($"call {call.Callee.Symbol?.Name}({string.Join(", ", operands)}) -> {Place(call.Place)}");
                        break;
                    case { Kind: MirTerminatorKind.Drop } drop:
                        rows.Add($"drop {Place(drop.Place)}");
                        break;
                }
            }
        }

        return string.Join(" | ", rows);
    }
}
