// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 4.7, 4.6.3, 4.7.1: built-in element selection accepts a position of any Type satisfying Position and range
/// selection a range of any Type satisfying PositionRange, including closed and from-end range syntax; keys resolve against
/// the current length.</summary>
public class KeyedIndexingTest
{
    [Theory]
    [InlineData("Saved", "last")]
    [InlineData("FromEnd", "^1")]
    [InlineData("Narrow", "1@u8")]
    public void BorrowedScalarArgumentsRetainTheResolvedKey(string name, string key)
        => ScalarEmissionTest.EmitFixture("BorrowedPositionArgument" + name, "let values: [2 of i32] = [1, 2]\nlet last = ^1\nConsole.writeLine(\"\\(values[" + key + "])\")", "2\n");

    private const string IndexKeys =
        "let values: [4 of i32] = [10, 20, 30, 40]\nlet last = ^1\n" +
        "require values[last] == 40 and values[1@u8] == 20 and values[^4] == 10 and values[2@i64] == 30 else => $abort(\"fixed\")\n" +
        "let view = values[..]\nrequire view[last] == 40 and view[^2] == 30 and view[0@u64] == 10 else => $abort(\"slice\")\n" +
        "let dynamic: Array<i32> = [1, 2, 3]\nrequire dynamic[^1] == 3 and dynamic[1@i16] == 2 and dynamic[last] == 3 else => $abort(\"array\")\n" +
        "func at(items: ref/[4 of i32], position: FromEnd<i32>) -> i32 => items[position]\nrequire at(values, ^2) == 30 else => $abort(\"through reference\")\n" +
        "func pick<P>(items: Slice<i32>, position: P) -> i32\n    P is Position\n    return items[position]\nlet everything = ..\nrequire pick(values[..], ^1) == 40 and pick(values[..], 1@u8) == 20 and pick(values[..], everything.start) == 10 else => $abort(\"generic\")\n" +
        "let text: [2 of string] = [\"First text.\", \"Last text.\"]\nlet words = text[..]\nConsole.writeLine(words[last])\nConsole.writeLine(words[^2])\n" +
        "let borrowed = words[0@usize]@ref\nConsole.writeLine(borrowed)\nConsole.writeLine(\"ok\")";

    private const string RangeKeys =
        "let values: [5 of i32] = [1, 2, 3, 4, 5]\nlet saved = 1..^1\nlet middle = values[saved]\n" +
        "require middle.length == 3 and middle[0] == 2 and middle[^1] == 4 else => $abort(\"saved\")\n" +
        "let inclusive = values[1..=2]\nrequire inclusive.length == 2 and inclusive[0] == 2 and inclusive[1] == 3 else => $abort(\"inclusive\")\n" +
        "let tail = values[^2..]\nrequire tail.length == 2 and tail[0] == 4 else => $abort(\"from-end start\")\n" +
        "let head = values[..^1]\nrequire head.length == 4 and head[3] == 4 else => $abort(\"from-end end\")\n" +
        "let resolved = saved.resolve(values.length)\nlet again = values[resolved]\nrequire again.length == 3 and again[1] == 3 else => $abort(\"resolved\")\n" +
        "let empty = values[^0..]\nrequire empty.isEmpty else => $abort(\"empty\")\n" +
        "let whole = ..\nrequire values[whole].length == 5 and middle[whole].length == 3 else => $abort(\"whole\")\n" +
        "let nested = middle[1..]\nrequire nested.length == 2 and nested[0] == 3 else => $abort(\"nested\")\n" +
        "let direct = (1..3).resolve(3)\nlet applied = middle[direct]\nrequire applied.length == 2 and applied[0] == 3 else => $abort(\"direct\")\n" +
        "Console.writeLine(\"ok\")";

    // SPEC 4.8.1, 4.8.2: a view of a fixed-array element reached through a Slice retains the backing storage, not the
    // handles used to form it.
    private const string NestedViews =
        "let grid: [3 of [4 of i32]] = [[1, 2, 3, 4], [10, 20, 30, 40], [5, 6, 7, 8]]\nlet rows: Slice<[4 of i32]> = grid[1..]\nlet row = rows[0][..]\n" +
        "require row.length == 4 and row[1] == 20 else => $abort(\"row\")\n" +
        "let middle: Slice<i32> = label selection: do\n    let inner: Slice<[4 of i32]> = grid[1..]\n    let line = inner[0][..]\n    exit to selection line[1..3]\n" +
        "require middle.length == 2 and middle[0] == 20 and middle[1] == 30 else => $abort(\"middle\")\n" +
        "let last = rows[^1][1..]\nrequire last.length == 3 and last[0] == 6 else => $abort(\"last\")\n" +
        "let saved = 1..^1\nlet keyed = rows[0][saved]\nrequire keyed.length == 2 and keyed[0] == 20 else => $abort(\"keyed\")\n" +
        "func head(table: ref/[3 of [4 of i32]]) -> i32 => table[2][..][0]\nrequire head(grid) == 5 else => $abort(\"reference\")\nConsole.writeLine(\"ok\")";

    // SPEC 4.6.3: a key resolves against the length of the receiver the selection evaluated, so a call receiver runs once.
    private const string CallReceivers =
        "func make(count: uniq/i32) -> [3 of i32]\n    count@follow += 1\n    return [1, 2, 3]\n" +
        "func makeArray(count: uniq/i32) -> Array<i32>\n    count@follow += 1\n    return [4, 5, 6]\n" +
        "var calls: i32 = 0\nlet last = ^1\n" +
        "require make(calls@uniq)[^1] == 3 and make(calls@uniq)[last] == 3 and calls == 2 else => $abort(\"fixed\")\n" +
        "require makeArray(calls@uniq)[^2] == 5 and calls == 3 else => $abort(\"array\")\n" +
        "let middle = make(calls@uniq)[1..^1].length\nrequire middle == 1 and calls == 4 else => $abort(\"range\")\nConsole.writeLine(\"ok\")";

    // SPEC 4.6.3, 4.7.1: saved positions and ranges apply to a receiver of any form, which is located once, and a key read
    // from the receiver itself keeps no borrow of it.
    private const string ReceiverForms =
        "func make() -> [4 of i32] => [1, 2, 3, 4]\nfunc makeArray() -> Array<i32> => [5, 6, 7, 8]\n" +
        "struct Holder\n    public var values: [4 of i32]\n    public init() => self.values = [1, 2, 3, 4]\n" +
        "let saved = 1..^1\nlet closed = 0..=2\nlet last = ^1\nlet whole = ..\nlet flag = true\nlet a: [4 of i32] = [1, 2, 3, 4]\nlet b: [4 of i32] = [5, 6, 7, 8]\nvar holder = Holder.init()\n" +
        "require make()[saved].length == 2 and make()[closed].length == 3 else => $abort(\"call\")\n" +
        "require makeArray()[saved][0] == 6 and makeArray()[last] == 8 else => $abort(\"array call\")\n" +
        "require (if flag => a else => b)[saved][0] == 2 and (if flag => a else => b)[last] == 4 else => $abort(\"selection\")\n" +
        "require holder.values[saved].length == 2 and holder.values[whole].length == 4 else => $abort(\"field\")\n" +
        "holder.values[last] = 9\nrequire holder.values[3] == 9 else => $abort(\"field write\")\n" +
        "var keys: [3 of i32] = [2, 0, 1]\nkeys[keys[0]] = 7\nrequire keys[2] == 7 else => $abort(\"own key\")\n" +
        "var items: Array<i32> = [1, 0, 5]\nlet removed = items.remove(items[0])\nrequire removed == 0 and items.length == 2 and items[1] == 5 else => $abort(\"own position\")\n" +
        "Console.writeLine(\"ok\")";

    // SPEC 4.8.2: the read operations of fixed arrays and Array mean the same operation on their whole-range Slice, for
    // positions of every form, valid or not.
    private const string ReadApis =
        "func value(o: Option<ref{origin a}/i32>) -> i32\n    match o\n        .Some(let x) => return x\n        .None => return -1\n" +
        "func size(o: Option<Slice<i32>>) -> isize\n    match o\n        .Some(let s)\n            let handle = s@follow\n            return handle.length\n        .None => return -1\n" +
        "func split(o: Option<(Slice<i32>, Slice<i32>)>) -> isize\n    match o\n        .Some(let parts) => return parts.0.length\n        .None => return -1\n" +
        "func position<P>(fixed: ref/[4 of i32], array: ref/Array<i32>, p: P) -> bool\n    P is Position\n" +
        "    let a = value(fixed.tryGet(p))\n    return a == value(fixed[..].tryGet(p)) and a == value(array.tryGet(p)) and a == value(array[..].tryGet(p)) and " +
        "split(fixed.trySplitAt(p)) == split(fixed[..].trySplitAt(p)) and split(array.trySplitAt(p)) == split(array[..].trySplitAt(p)) and split(fixed.trySplitAt(p)) == split(array.trySplitAt(p))\n" +
        "func range<R>(fixed: ref/[4 of i32], array: ref/Array<i32>, r: R) -> bool\n    R is PositionRange\n" +
        "    let a = size(fixed.trySlice(r))\n    return a == size(fixed[..].trySlice(r)) and a == size(array.trySlice(r)) and a == size(array[..].trySlice(r))\n" +
        "let fixed: [4 of i32] = [10, 20, 30, 40]\nlet array: Array<i32> = [10, 20, 30, 40]\n" +
        "require position(fixed, array, 0) and position(fixed, array, 3) and position(fixed, array, ^1) and position(fixed, array, ^0) else => $abort(\"positions\")\n" +
        "require position(fixed, array, 5) and position(fixed, array, -1) and position(fixed, array, 1@u8) and position(fixed, array, ^(2@i64)) and position(fixed, array, ^5) else => $abort(\"more positions\")\n" +
        "require range(fixed, array, 1..^1) and range(fixed, array, ..=3) and range(fixed, array, 2..) and range(fixed, array, 3..1) and range(fixed, array, ^5..) and range(fixed, array, 0..=4) else => $abort(\"ranges\")\n" +
        "require fixed.splitAt(^1).0.length == fixed[..].splitAt(^1).0.length and array.splitAt(1@u8).1.length == array[..].splitAt(1@u8).1.length else => $abort(\"split\")\n" +
        "require value(fixed.tryGet(^1)) == 40 and size(array.trySlice(1..^1)) == 2 else => $abort(\"values\")\nConsole.writeLine(\"ok\")";

    // SPEC 4.7, 15.1.3: after a Partial Move through a literal static path the remaining elements stay accessible by
    // literal paths, and positions select through chained arrays.
    private const string PartialMoveAndChains =
        "var names: [3 of string] = [\"a\", \"b\", \"c\"]\nlet taken = names[2]@move\nConsole.writeLine(taken)\nConsole.writeLine(names[1])\nnames[2] = \"d\"\nConsole.writeLine(names[2])\n" +
        "var matrix: [2 of [3 of i32]] = [[1, 2, 3], [4, 5, 6]]\nmatrix[^1][^1] = 9\nrequire matrix[1][2] == 9 and matrix[^2][..^1].length == 2 and matrix[1][1@u8..][0] == 5 else => $abort(\"chain\")\nConsole.writeLine(\"ok\")";

    // SPEC 4.6.2, 4.6.3: a parenthesized `^x` boundary and an isize boundary written with parentheses, an operation or an
    // explicit `@` apply directly, and fields and metadata of range, `^x` and `indices` temporaries and of a borrowed Slice
    // are read in place.
    private const string BoundaryForms =
        "func tail(v: Slice<i32>, n: isize) -> isize\n    return v[^(n + 1)..].length\n" +
        "func size(v: ref/Slice<i32>) -> isize => v.length\n" +
        "var values: Array<i32> = [1, 2, 3, 4, 5]\nlet fixed: [5 of i32] = [1, 2, 3, 4, 5]\nlet a: isize = 1\nlet n8: u8 = 1\n" +
        "require values[(^1)..].length == 1 and values[..(^1)].length == 4 and values[(1)..=(^1)].length == 4 and values[(^n8)..(5)].length == 1 else => $abort(\"parenthesized from-end\")\n" +
        "require values[(a)..].length == 4 and values[..=^(a)].length == 5 and values[(a)..3].length == 2 and values[^(a + 1)..].length == 2 else => $abort(\"isize forms\")\n" +
        "require values[1@isize..].length == 4 and values[..^(a@isize)].length == 4 and fixed[(a)..^(a)].length == 3 and fixed[(^2)..].length == 2 and tail(values[..], 1) == 2 else => $abort(\"more forms\")\n" +
        "require values.indices.end == 5 and fixed.indices.start == 0 and values[1..].indices.end == 4 else => $abort(\"indices fields\")\n" +
        "require (1..^1).start == 1 and (a..).start == 1 and (2..=^3).end.offset == 3 and (^a).offset == 1 and (0..3).end == 3 else => $abort(\"range fields\")\n" +
        "var view = values[1..]\nlet borrowed = view@ref\nrequire borrowed.length == 4 and size(view@ref) == 4 and borrowed.indices.end == 4 and not borrowed.isEmpty else => $abort(\"borrowed slice\")\n" +
        "Console.writeLine(\"ok\")";

    // SPEC 4.6.2, 14.9.2: a literal-only boundary takes the S or E of a call candidate's range and the Type of the other
    // result sources.
    private const string RangeInference =
        "func take(r: Range<i64, u8>) -> i64 => r.start + r.end@i64\n" +
        "func same<A, B>(r: ClosedRange<A, B>) -> A\n    A is PrimitiveInteger\n    B is A\n    return r.end\n" +
        "func show(r: Range<i64, i64>) -> i64 => r.end\n" +
        "let n: i64 = 5\nlet m: u16 = 4\nlet flag = true\n" +
        "require take(n..10) == 15 and take((n)..(10)) == 15 and same(1..=4@u8) == 4 and show(n..10) == 10 else => $abort(\"arguments\")\n" +
        "let x: Range<i64, i64> = if flag => 0..n else => 0..3\nlet y = if flag => ^m else => ^1\nlet z: FromEnd<u16> = y\n" +
        "require x.end == 5 and z.offset == 4 else => $abort(\"results\")\nConsole.writeLine(\"ok\")";

    public static TheoryData<string, string, string> Fixtures => new()
    {
        { "BoundaryForms", BoundaryForms, "ok\n" },
        { "RangeInference", RangeInference, "ok\n" },
        { "ReceiverForms", ReceiverForms, "ok\n" },
        { "ReadApis", ReadApis, "ok\n" },
        { "PartialMoveAndChains", PartialMoveAndChains, "c\nb\nd\nok\n" },
        { "IndexKeys", IndexKeys, "Last text.\nFirst text.\nFirst text.\nok\n" },
        { "RangeKeys", RangeKeys, "ok\n" },
        { "NestedViews", NestedViews, "ok\n" },
        { "CallReceivers", CallReceivers, "ok\n" },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Executes(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("KeyedIndexing" + name, source, stdout);

    [Theory]
    [InlineData("let values: [3 of i32] = [1, 2, 3]\nlet i = 1.5\nlet v = values[i]", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let values: [3 of i32] = [1, 2, 3]\nlet v = values[true]", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let values: [3 of i32] = [1, 2, 3]\nlet v = values[^1.5]", DiagnosticCode.TypeMismatch_Kd)]
    public void RejectsAtBinding(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
    }

    // SPEC 4.7, 4.8.2, 15.1.3: a position other than an integer literal is no static Move Path, like a runtime isize, also for a Copy
    // element (15.1.5, 13.5.3: `@move` transfers even a Copy value); a dynamic position may select a moved element; and an Array read
    // result keeps the receiver shared-borrowed.
    [Theory]
    [InlineData("var names: [3 of string] = [\"a\", \"b\", \"c\"]\nlet taken = names[^1]@move", DiagnosticCode.StaticMovePathRequired_Kd)]
    [InlineData("var names: [3 of string] = [\"a\", \"b\", \"c\"]\nlet i: isize = 2\nlet taken = names[i]@move", DiagnosticCode.StaticMovePathRequired_Kd)]
    [InlineData("var c: [2 of i32] = [1, 2]\nlet i: isize = 1\nlet x = c[i]@move", DiagnosticCode.StaticMovePathRequired_Kd)]
    [InlineData("var names: [3 of string] = [\"a\", \"b\", \"c\"]\nlet taken = names[0]@move\nConsole.writeLine(names[^1])", DiagnosticCode.MovedPlace_Kd)]
    [InlineData("var array: Array<i32> = [1, 2]\nlet first = array.tryGet(0)\narray.append(3)\nlet again = first", DiagnosticCode.CallActivationConflict_Kd)]
    [InlineData("var array: Array<i32> = [1, 2]\nlet part = array.trySlice(..1)\narray.append(3)\nlet again = part", DiagnosticCode.CallActivationConflict_Kd)]
    public void RejectsAtOwnership(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code == code);
    }

    // SPEC 3.5.3, 4.6.1, 8.7.1: a generic position is a read Type, so it is read from its borrow more than once, and it is Copy and Owned by its
    // Contract's parents. Another Contract gives neither.
    [Theory]
    [InlineData("position", "Position", "")]
    [InlineData("range", "PositionRange", "")]
    [InlineData("other", "Equatable", "NoApplicableOverload_Kd: let n = need<P>(p) | TypeMismatch_Kd: return (p, p)")]
    public void APositionIsReadFromItsBorrow(string name, string contract, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, $"func need<T>(x: T) -> i32\n    T is Copy and Owned\n    return 0\nfunc twice<P>(p: ref/P) -> (P, P)\n    P is {contract}\n    let n = need<P>(p)\n    return (p, p)\n()", records);

    // SPEC 15.1.3: an explicit Move without a static Move Path is one Language error, and the rejected Move takes nothing, so
    // later uses of the array report no Move. The eligible counterpart moves.
    [Fact]
    public void IneligibleMovesAreExplainedOnce()
    {
        var c = MinimalEmissionTest.Analyze("var names: [2 of string] = [\"a\", \"b\"]\nlet n: isize = 0\nlet a = names[n]@move\nlet b = names[0@isize]@move\nlet d = names[1 + 0]@move\nlet e = names[2]@move");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(4, c.Problems.Count);
        Assert.All(c.Problems, static x => Assert.Equal(DiagnosticCode.StaticMovePathRequired_Kd, x.Code));

        var valid = MinimalEmissionTest.Analyze("var names: [2 of string] = [\"a\", \"b\"]\nlet a = names[(0)]@move\nlet b = names[0x1]@move");
        Assert.True(valid.Analysis.IsVerified, MinimalEmissionTest.Describe(valid));
    }

    // SPEC 4.7.1, 4.6.2 (DECISIONS R7-M210): a from-end key's resolution and a view's position functions are calls whose explicit Type
    // argument, the key's Type, is their pin's, never a generic name's.
    [Fact]
    public void AKeysResolutionAndAViewsPositionCallsPinTheKeysType()
    {
        var c = CompilationTestHelper.BindSuccess(
            "func f(values: ref/[4 of i32], items: uniq/[3 of i32]) -> isize\n    _ = values[(^1)]\n" +
            "    var view = items.sliceUniq()\n    view[1] = 5\n    let part = view[0..2]\n    return part.length\n");
        var indexes = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IndexKoto>().ToArray();
        InvocationKoto[] calls = [c.Binding.ResolvedKeyCall(indexes[0])!, c.Binding.IndexerCall(indexes[1], true)!, c.Binding.ViewRangeCall(indexes[2])!];
        Assert.All(calls, static x => Assert.Null(x.Method)); // A pinned call has no callee (DECISIONS R7-M210).
        Assert.Equal(["Kimi.FromEnd<i32>", "i32", "Kimi.Range<i32, i32>"], calls.Select(CompilationTestHelper.PinnedTypes));
    }

    // SPEC 4.6.3 (DECISIONS R7-M213, R9-M37): a key's length is its resolution's prepared input, no node: the call's one node is the key,
    // and its prepared position (1) holds an operation without a Source whose Type is the length's, isize, its pin's prepared Type.
    [Fact]
    public void AKeysLengthIsItsResolutionsPreparedInput()
    {
        var c = CompilationTestHelper.BindSuccess("func f(values: ref/[4 of i32]) -> isize\n    _ = values[(^1)]\n    return values.length\n");
        var index = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IndexKoto>().Single();
        var call = c.Binding.ResolvedKeyCall(index)!;
        var plan = c.Binding.CallOf(call)!;
        Assert.Same(index.Right, call.ArgumentNodes.Single());
        Assert.Equal(1, plan.Prepared);
        Assert.Null(plan.ArgumentOperations[1].Source);
        Assert.Equal("isize", plan.ArgumentOperations[1].SourceType?.ToString());
        Assert.Same(BoundType.ISize, HirTables.CallStorage(call)!.Pin!.Value.PreparedType);
    }

    // SPEC 4.6.3 (DECISIONS R9-M37): a warm rebind of a key's resolution allocates nothing: its call is kept, and its pin with the prepared
    // length's Type is rewritten in place.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfAKeysResolutionAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("func f(values: ref/[4 of i32]) -> isize\n    _ = values[(^1)]\n    return values.length\n");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var allocated = AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Warm key Binding failed.");
            }
        });
        Assert.Equal(0, allocated);
    }
}
