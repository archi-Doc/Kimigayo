// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 4.3, 4.5 and 4.7: binding rules for the compiler-managed Array Type (PLAN P23).</summary>
public class ArrayBindingTest
{
    private const string Task = "struct Task\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => ()\n";

    private static readonly string TaskOperations = Task.Replace("drop => ()", "drop\n        match self.id\n            1 => Console.writeLine(\"Task 1 destroyed.\")\n            2 => Console.writeLine(\"Task 2 destroyed.\")\n            3 => Console.writeLine(\"Task 3 destroyed.\")\n            _ => Console.writeLine(\"Task 4 destroyed.\")", StringComparison.Ordinal) +
        "var tasks: Array<Task> = []\ntasks@uniq.reserve(additional: 2)\ntasks@uniq.append(Task.init(1))\ntasks@uniq.append(Task.init(3))\ntasks@uniq.insert(1, Task.init(2))\ntasks@uniq.append(Task.init(4))\nrequire tasks.length == 4 and tasks.capacity >= 4 else => $abort(\"growth\")\nlet last = tasks@uniq.remove(3)\nrequire last.id == 4 and tasks.length == 3 else => $abort(\"remove\")\nConsole.writeLine(\"Removed the last task.\")\nmatch tasks@uniq.pop()\n    .Some(let popped)\n        require popped.id == 3 else => $abort(\"pop\")\n        Console.writeLine(\"Popped a task.\")\n    .None => $abort(\"empty\")\ntasks@uniq.shrinkToFit()\nrequire tasks.capacity == 2 else => $abort(\"shrink\")\nConsole.writeLine(\"Clearing.\")\ntasks@uniq.clear()\nrequire tasks.length == 0 and tasks.capacity == 2 else => $abort(\"clear\")\ntasks@uniq.append(Task.init(2))\nConsole.writeLine(\"Done.\")";

    private static readonly string TaskLiterals = Task.Replace("drop => ()", "drop\n        match self.id\n            1 => Console.writeLine(\"Task 1 destroyed.\")\n            2 => Console.writeLine(\"Task 2 destroyed.\")\n            _ => Console.writeLine(\"Task 3 destroyed.\")", StringComparison.Ordinal) +
        "var tasks: Array<Task> = [Task.init(1), Task.init(2), Task.init(3)]\nrequire tasks.length == 3 and tasks.capacity >= 3 else => $abort(\"literal\")\nvar values: Array<i32> = [10, 20, 30]\nmatch values@uniq.pop()\n    .Some(let last) => require last == 30 else => $abort(\"pop\")\n    .None => $abort(\"empty\")\nlet names: Array<string> = [\"alpha\", \"beta\"]\nrequire names.length == 2 else => $abort(\"names\")\nlet flags: Array<bool> = [true, false, true]\nrequire flags.length == 3 else => $abort(\"flags\")\nlet dynamic = [1, 2, 3, 4]\nrequire dynamic.length == 4 and dynamic.capacity >= 4 else => $abort(\"dynamic\")\nlet x: u8 = 7\nvar mixed = [x, 1]\nmatch mixed@uniq.pop()\n    .Some(let one) => require one == 1 else => $abort(\"mixed\")\n    .None => $abort(\"mixed empty\")\nConsole.writeLine(\"Done.\")";

    // SPEC 4.7: a borrowed handle shares access for the metadata operation and is read through the reference.
    [Fact]
    public void BorrowedHandlesReadMetadataThroughTheReference()
        => ScalarEmissionTest.EmitFixture(
            "ArrayBorrowedHandle",
            Task + "func describe(tasks: ref/Array<Task>) -> isize => tasks.length\nfunc room(tasks: ref/Array<Task>) -> isize => tasks.capacity\nfunc count(tasks: uniq/Array<Task>) -> isize => tasks.indices.length\nvar tasks: Array<Task> = []\nrequire describe(tasks@ref) == 0 and room(tasks@ref) == 0 and count(tasks@uniq) == 0 and describe(tasks@ref) == 0 else => $abort(\"borrowed\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 4.5: a handle transfers as a value; the callee releases an owned parameter and a result is secured by its caller.
    [Fact]
    public void HandlesTransferAsParametersAndResults()
        => ScalarEmissionTest.EmitFixture(
            "ArrayValues",
            "func make() -> Array<i32> => []\nfunc take(values: Array<i32>) -> isize => values.length\nlet a = make()\nrequire a.length == 0 else => $abort(\"make\")\nlet b: Array<i32> = []\nrequire take(b@move) == 0 and take(make()) == 0 else => $abort(\"take\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 4.5, 16.3.2: a stored handle releases its contents with its containing aggregate.
    [Theory]
    [InlineData("let pair: (Array<i32>, i32) = ([], 1)")]
    [InlineData("struct Table\n    var entries: Dictionary<i32, i32> = [:]\nlet table = Table.init()")]
    public void AggregatesHoldingHandlesHaveRecursiveDestruction(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        using var output = new StringWriter();
        Assert.True(c.Generate(output), MinimalEmissionTest.Describe(c));
        Assert.NotEmpty(output.ToString());
    }

    // SPEC 4.5: Array is Non-Copy and its Owned classification follows the element Type.
    [Theory]
    [InlineData("i32", "n", true)]
    [InlineData("ref/i32", "n@ref", false)]
    public void OwnedFollowsTheElementType(string element, string argument, bool owned)
    {
        const string Keep = "func keep<T>(value: T) -> isize\n    T is Owned\n    return 1\nlet n: i32 = 1\n";
        var plain = MinimalEmissionTest.Analyze(Keep + "let result = keep<" + element + ">(" + argument + ")");
        var array = MinimalEmissionTest.Analyze(Keep + "let values: Array<" + element + "> = []\nlet result = keep<Array<" + element + ">>(values@move)");
        Assert.Equal(owned, plain.Binding.Result.IsComplete);
        Assert.Equal(owned, array.Binding.Result.IsComplete);
        Assert.Equal(plain.Binding.Issues.Select(x => x.Code).Order(), array.Binding.Issues.Select(x => x.Code).Order());
    }

    [Theory]
    [InlineData("let tasks: Array<Task> = [Task.init(1), Task.init(2)]\nlet room: isize = tasks.capacity\nlet all = tasks.indices")]
    [InlineData("let numbers: Array<i32> = [1, 2, 3]\nlet n: isize = numbers.length")]
    [InlineData("let dynamic = [1, 2, 3]\nlet n: isize = dynamic.length")]
    public void ArrayTypesLiteralsAndMetadataBind(string source)
    {
        var c = MinimalEmissionTest.Analyze(Task + source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var outputIr = CompilationTestHelper.WriteIr(c);
    }

    // SPEC 4.3: an element literal reserves its count once and moves each payload into the buffer; without a fixed-array
    // expectation an independent literal constructs an Array whose element Type its elements establish.
    [Fact]
    public void ElementLiteralsConstructArraysNatively()
        => ScalarEmissionTest.EmitFixture(
            "ArrayLiteralElements",
            TaskLiterals,
            "Done.\nTask 3 destroyed.\nTask 2 destroyed.\nTask 1 destroyed.\n");

    [Theory]
    [InlineData("let mixed = [1, true]")]
    [InlineData("let x: u8 = 1\nlet y: i32 = 2\nlet mixed = [x, y]")]
    public void IndependentLiteralsNeedOneElementType(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.TypeMismatch_Kd);
    }

    // SPEC 4.3, 23.1.2: an independent literal binds every element after a failed one, as a Tuple or Dictionary literal does, so each
    // element's own failure is reported: a second unresolved Name, and a second element that does not fit the established Type.
    [Theory]
    [InlineData("let a = [missing, missing2]\n", "UnresolvedBinding_Kd missing; UnresolvedBinding_Kd missing2")]
    [InlineData("var k: i32 = 1\nlet a = [k, true, false]\n", "TypeMismatch_Kd [k, true, false]")] // R7-I2 e1 (I2D2-50 item 5, class 2): the place's typed parts conflict once, the root's record at the literal.
    public void AnIndependentLiteralBindsEveryElementAfterAFailedOne(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 4.1, 4.3.1, 10.2, 12.4 (PLAN G1116): without a fixed-array or Array expectation, at a constructed Type or none, a list literal
    // takes its own Type by the place rule, as a fill and a Dictionary literal do, and the position's fit reports the mismatch; an empty
    // one has no element Type. An expected ref/U still reaches the literal through U. At an abstract expectation (SPEC 8.2.3: a Type
    // parameter, a projection, a pair layer or a pair target, still abstract after the identity premises), which has no form to take the
    // literal's from, no implemented rule types it yet: the located limit stays, for valid and invalid programs alike (the owner's
    // O-449 (a); PLAN G1123 (b)). An empty literal at a place decided later (SPEC 4.3.1 Places, 14.9.2 step 3; PLAN G1123 (a)) waits
    // and takes the Type its siblings or its join form, in either order and as a Dictionary's value; through a join a collecting
    // literal's root holds too (R7-I2 e1); with no Type formed there it has its own record, and a Dictionary literal at an element place
    // a list literal formed is a mismatch.
    [Theory]
    [InlineData("let s: Slice<i32> = [1, 2]\n", "TypeMismatch_Kd [1, 2]")]
    [InlineData("let n: i32 = [1]\n", "TypeMismatch_Kd [1]")]
    [InlineData("let t: (i32, i32) = [1, 2]\n", "TypeMismatch_Kd [1, 2]")]
    [InlineData("let u: uniq/[2 of i32] = [1, 2]\n", "TypeMismatch_Kd [1, 2]")]
    [InlineData("func h<T>()\n    let x: T = [1]\nlet done = 0\n", "Unsupported_Kd [1]")]
    [InlineData("func r() -> i32\n    return [1]\nlet done = 0\n", "TypeMismatch_Kd [1]")]
    [InlineData("let nested: Array<i32> = [[1]]\n", "TypeMismatch_Kd [1]")]
    [InlineData("let n: i32 = []\n", "UnresolvedBinding_Kd []")]
    [InlineData("let unknown = []\n", "UnresolvedBinding_Kd []")]
    [InlineData("let r: ref/[2 of i32] = [1, 2]\n", "")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is owner or uniq\n    let y: s/[2 of i32] = [1, 2]\n    return 0\nlet done = 0\n", "Unsupported_Kd [1, 2]")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is ref\n    let y: s/[2 of i32] = [1, 2]\n    return 0\nlet done = 0\n", "")] // `ref/[2 of i32]` (13.5.5; DECISIONS Q170)
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is uniq\n    let y: s/[2 of i32] = [1, 2]\n    return 0\nlet done = 0\n", "TypeMismatch_Kd [1, 2]")] // `uniq/[2 of i32]`
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is owner or uniq\n    let y: s/i32 = [1]\n    return 0\nlet done = 0\n", "Unsupported_Kd [1]")]
    // R7-C3 (F's C2 ruling 307 (1); SPEC 8.2.3, 4.1, 4.3.1): an identity premise makes T the fixed array or Array, so the expectation is
    // not abstract and the literal takes its form: valid, newly accepted (PLAN G1123 narrowed). Their invalid twins keep a Language
    // record (three elements at [2 of i32]; a bool element at Array<i32>), and T with no identity premise keeps the located limit.
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is owner\n    T is [2 of i32]\n    let y: T = [1, 2]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    T is [2 of i32]\n    let y: T = [1, 2]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is owner\n    T is Array<i32>\n    let y: T = [1]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is owner\n    T is Array<i32>\n    let y: T = []\n    return 0\nlet done = 0\n", "")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    T is [2 of i32]\n    let y: T = [1, 2, 3]\n    return 0\nlet done = 0\n", "TypeMismatch_Kd [1, 2, 3]")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is owner\n    T is Array<i32>\n    let y: T = [true]\n    return 0\nlet done = 0\n", "TypeMismatch_Kd true")]
    [InlineData("func h<s/T>(value: s/T) -> i32\n    s is owner\n    let y: T = [1, 2]\n    return 0\nlet done = 0\n", "Unsupported_Kd [1, 2]")]
    [InlineData("let w = [[1], []]\n", "")]
    [InlineData("let w = [[], [1]]\n", "")]
    [InlineData("let w = [1: [2], 2: []]\n", "")]
    [InlineData("let w = [\"a\": [:], \"b\": [\"c\": 1]]\n", "")]
    [InlineData("let ready = true\nlet x = if ready => [1] else => []\n", "")]
    [InlineData("let x = [[]]\n", "UnresolvedBinding_Kd [[]]")]
    [InlineData("let x = [([], 1)]\n", "UnresolvedBinding_Kd [([], 1)]")] // R7-I2 e1 (I2D2-50 item 5, class 2): the collecting literal is its places' root, so the hole no Type fills is its record.
    [InlineData("let w = [[1], [:]]\n", "TypeMismatch_Kd [[1], [:]]")] // R7-I2 e1 (I2D2-50 item 5, class 2): a list and a Dictionary literal at one place are the root's conflict, at the literal.
    [InlineData("func k(c: bool) -> i32\n    let y = if c => [] else => []\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd []; UnresolvedBinding_Kd []")]
    [InlineData("func k(c: bool) -> i32\n    let y = if c => [:] else => [:]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd [:]; UnresolvedBinding_Kd [:]")]
    [InlineData("func k(c: bool, x: i64) -> i32\n    let y = if c => ([], x) else => ([], x)\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd []; UnresolvedBinding_Kd []")]
    // PLAN G1937 (SPEC 14.9.2 step 2, 4.3.1 Places, 23.1.2): a root join whose formation found a cause rests on it before it binds its
    // waited sources, so a source that supplies no Type (`[[]]`, `[]`, through a held join or under a fill) rests too: the failed
    // name's record alone, and an independent failure in a held join keeps its own.
    [InlineData("func k(c: bool) -> i32\n    let r = if c => [[]] else => [missing]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd missing")]
    [InlineData("func k(c: bool) -> i32\n    let r = if c => (if c => [] else => [[]]) else => [missing]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd missing")]
    [InlineData("func k(c: bool) -> i32\n    let r = if c => (if c => [[]] else => [missing]) else => [[]]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd missing")]
    [InlineData("func k(c: bool) -> i32\n    let r = [(if c => [] else => [[]]), missing]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd missing")]
    [InlineData("func k(c: bool) -> i32\n    let r = [2 of (if c => [[]] else => [missing])]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd missing")]
    [InlineData("func k(c: bool) -> i32\n    let r = if c => (if c => [] else => [other]) else => [missing]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd other; UnresolvedBinding_Kd missing")]
    // F's review C1, C2 (SPEC 23.1.2): under a failed root (Dependent or Conflict) a source holding a part that awaits its call (an
    // anonymous function at a place another part types) is bound with no Type, so the name in its body keeps its record.
    [InlineData("func k(c: bool, g: (i32) -> i32) -> i32\n    let r = if c => ([[]], func (v) => other) else => ([missing], g)\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd [[]]; UnresolvedBinding_Kd v; UnresolvedBinding_Kd other; UnresolvedBinding_Kd missing")]
    [InlineData("func k(c: bool, g: (i32) -> i32) -> i32\n    let r = if c => ([[]], func (v) => other) else => ([true], g)\n    return 0\nlet done = 0\n", "TypeMismatch_Kd if c => ([[]], func (v) => other) else => ([true], g); UnresolvedBinding_Kd [[]]; UnresolvedBinding_Kd v; UnresolvedBinding_Kd other")]
    [InlineData("func k(c: bool, g: (i32) -> i32) -> i32\n    let r = [\"k\": (if c => ([[]], func (v) => other) else => ([missing], g@move))]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd [[]]; UnresolvedBinding_Kd v; UnresolvedBinding_Kd other; UnresolvedBinding_Kd missing")]
    [InlineData("func k(c: bool, b: i32, g: (i32) -> i32) -> i32\n    let r = if c => ([[]], func (v) => v) else => ([[b]], g@move)\n    return 0\nlet done = 0\n", "")]
    // F's re-review N1: a failed collecting literal root (a name, a conflict) binds such a source with no Type too (RootType), so a call
    // at a place another part types reports its own unbound T. R7-I2 i-2 (R7-M342; F's ruling 12-13): the failed `[missing]` takes no part
    // in its whole's waiting (BoundSince), so the root rests on the name's record and `let r` derives no dependent record.
    [InlineData("func k(b: i32) -> i32\n    let r = [([[]], keep([])), ([missing], [b])]\n    return 0\nfunc keep<T>(v: T) -> T => v@move\nlet done = 0\n", "UnresolvedBinding_Kd [[]]; UnboundTypeArgument_Kd keep([]); UnresolvedBinding_Kd missing")]
    [InlineData("func k(b: i32) -> i32\n    let r = [([[]], keep([])), ([true], [b])]\n    return 0\nfunc keep<T>(v: T) -> T => v@move\nlet done = 0\n", "TypeMismatch_Kd [([[]], keep([])), ([true], [b])]; UnresolvedBinding_Kd [[]]; UnboundTypeArgument_Kd keep([])")]
    [InlineData("func k(b: i32) -> i32\n    let r = [([[]], keep([])), ([[b]], [b])]\n    return 0\nfunc keep<T>(v: T) -> T => v@move\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [(if c => [] else => []), [a]]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [(if c => [] else => []), [1]]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let x = [(if c => (a, []) else => (a, [])), (a, [a])]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [[(if c => [] else => [])], [[a]]]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [\"j\": (if c => [:] else => [:]), \"k\": [\"m\": a]]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let x = [((if c => [] else => []), a), ([a], a)]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let x = [(if c => (if c => [] else => []) else => []), [a]]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [(if c => [(return 1)] else => []), [a]]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let x = [(if c => (a, [(return 1)]) else => (a, [])), (a, [a])]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [\"j\": (if c => [\"m\": (return 1)] else => [:]), \"k\": [\"m\": a]]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [(if c => [a] else => [])]\n    return 0\nlet done = 0\n", "")]
    [InlineData("func k(c: bool, a: i64) -> i32\n    let w = [(if c => [] else => [])]\n    return 0\nlet done = 0\n", "UnresolvedBinding_Kd [(if c => [] else => [])]")]
    // SPEC 4.3.1 Places, 14.9.2 steps 2-3 (R7-I2 e1; PLAN G1737, G1858, G1859, G858): a collecting literal no expected Type reaches is
    // its whole's root: its places form its Type over every part there, the joins and whole literals it holds waiting for it, and a
    // place only Never parts reach is Never; a conflict there is the literal's own record, at the literal.
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(if c => (a, (return 1)) else => (1, a)), (2, 3)]\n    return 0\nlet done = 0\n", "")] // u3f-l1: Array<(i64, i64)>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(if c => (n, (return 1)) else => (1, n)), (2, 3)]\n    return 0\nlet done = 0\n", "")] // u3f-l3: Array<(i32, i32)>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(if c => (a, 1) else => (a, 2)), (2, 3)]\n    return 0\nlet done = 0\n", "")] // u3f-d1: Array<(i64, i32)>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(if c => ([], a) else => ([], a)), (if c => ([a], (return 1)) else => ([a], (return 2)))]\n    return 0\nlet done = 0\n", "")] // u3f-x1 (G1859): Array<(Array<i64>, i64)>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(if c => [(return 1)] else => [])]\n    return 0\nlet done = 0\n", "")] // u3f-r0: Array<Array<Never>>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(return 1)]\n    return 0\nlet done = 0\n", "")] // r4-pn1 (G1737): Array<Never>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [[(return 1)]]\n    return 0\nlet done = 0\n", "")] // r4-pnn (G1737): Array<Array<Never>>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [n, 1]\n    return 0\nlet done = 0\n", "")] // e1-n1 (G858): Array<i32>, `n` value-read
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [n, b]\n    return 0\nlet done = 0\n", "")] // e1-n2: Array<i32>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [[n, 1], [n]]\n    return 0\nlet done = 0\n", "")] // e1-n3: Array<Array<i32>>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(1, n), (2, 3)]\n    return 0\nlet done = 0\n", "")] // e1-t1: Array<(i32, i32)>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [1: n, 2: 3]\n    return 0\nlet done = 0\n", "")] // e1-d1: Dictionary<i32, i32>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [a, b]\n    return 0\nlet done = 0\n", "TypeMismatch_Kd [a, b]")] // e1-c1 (I): the root's own record (E1-site (i))
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(if c => (a, (return 1)) else => (1, a)), (b, b)]\n    return 0\nlet done = 0\n", "TypeMismatch_Kd [(if c => (a, (return 1)) else => (1, a)), (b, b)]")] // u3f-l2 (I, G1858): i64 and i32 at .0
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [(if c => (if c => (1, a) else => (2, a)) else => (3, a)), (true, a)]\n    return 0\nlet done = 0\n", "TypeMismatch_Kd 1; TypeMismatch_Kd 2; TypeMismatch_Kd 3")] // u3f-o2 (I, G1858): `true` forms .0 bool, and 1, 2, 3 misfit it
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = [[2 of 1], [3, 4]]\n    return 0\nlet done = 0\n", "")] // e1-fl1 (E8b): the fill fixes its place's list literal, Array<[2 of i32]>
    [InlineData("func k(c: bool, a: i64, b: i32, n: ref/i32) -> i32\n    let x = if c => [2 of 1] else => [3, 4]\n    return 0\nlet done = 0\n", "")] // e1-fl2 (E8b): [2 of i32]
    [InlineData("func k(c: bool, y: i32) -> i32\n    var u: i32 = 1\n    let a = [(u@ref, u@ref), (if c => (y, 1) else => (y, 2))]\n    return 0\nlet done = 0\n", "")] // arr-v0 (G1838): the Tuple waits whole, its parts meet at i32
    [InlineData("func g<T>(x: T) -> i32 => 0\nfunc k(c: bool, y: i32) -> i32\n    var u: i32 = 1\n    let a = [(u@ref, u@ref), (if c => (y, 1) else => (y, 2))]\n    return g(a)\nlet done = 0\n", "TransferRequired_Kd a")] // arr-u (G1838): g(a)'s own record only
    public void ALiteralWithoutAnArrayExpectationTakesItsOwnType(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 4.3.1 Places, 6.5.2, 10.5.3, 10.5.4, 14.9.2 step 3 (PLAN G3111): a part that has no Type of its own, a Case, an anonymous function or a
    // reference that needs S, waits for its place's Type in a collecting literal as in a selection, in any order, at any depth. Where no part
    // gives a Type, each such part has its own record (step 4), and the literal none.
    [Theory]
    [InlineData("[State.On, .Off]", "")]
    [InlineData("[.Off, State.On]", "")]
    [InlineData("[find(1), .None]", "")]
    [InlineData("[.None, find(1)]", "")]
    [InlineData("[Option.Some(1), .Some(2), .None]", "")]
    [InlineData("[1: State.On, 2: .Off]", "")]
    [InlineData("[1: .Off, 2: State.On]", "")]
    [InlineData("[(\"ann\", Option.Some(3)), (\"bob\", .None)]", "")]
    [InlineData("[(.Off, find(1)), (State.On, .None)]", "")]
    [InlineData("[[.Off], [State.On, .On], []]", "")]
    [InlineData("[if c => .On else => .Off, State.On]", "")]
    [InlineData("[Option.Some(State.On), .Some(.Off)]", "")]
    [InlineData("[maker(), func (v) => v * 2]", "")]
    [InlineData("[func (v: i32) => v * 2, maker()]", "")]
    [InlineData("[1: maker(), 2: func (v) => v * 2]", "")]
    [InlineData("[maker(), twice]", "")]
    [InlineData("[twice, maker()]", "")]
    [InlineData("[maker(), same]", "")]
    [InlineData("[func (v: i32) => v]", "")]
    [InlineData("[.Off, .On]", "UnresolvedBinding_Kd .Off; UnresolvedBinding_Kd .On")]
    [InlineData("[1: .Off]", "UnresolvedBinding_Kd .Off")]
    [InlineData("[[.Off], [.On]]", "UnresolvedBinding_Kd .Off; UnresolvedBinding_Kd .On")]
    [InlineData("[.Off, []]", "UnresolvedBinding_Kd .Off")]
    [InlineData("[(if c => .On else => .Off)]", "UnresolvedBinding_Kd .On; UnresolvedBinding_Kd .Off")]
    [InlineData("[1: [.Off], 2: [.On]]", "UnresolvedBinding_Kd .Off; UnresolvedBinding_Kd .On")]
    [InlineData("[twice]", "AmbiguousBinding_Kd twice")]
    [InlineData("[func (v) => v]", "UnresolvedBinding_Kd v")]
    [InlineData("[State.On, .Busy]", "UnresolvedBinding_Kd .Busy")]
    [InlineData("[.Busy, State.On, .Idle]", "UnresolvedBinding_Kd .Busy; UnresolvedBinding_Kd .Idle")]
    [InlineData("[State.On, find(1), .Off]", "TypeMismatch_Kd [State.On, find(1), .Off]; UnresolvedBinding_Kd .Off")]
    [InlineData("[1, .Off]", "UnresolvedBinding_Kd .Off")]
    [InlineData("[Option.Some(1), .Some(\"x\")]", "TypeMismatch_Kd .Some(\"x\")")]
    [InlineData("[Option.Some(1), .Some(missing)]", "UnresolvedBinding_Kd missing")]
    [InlineData("[missing, .Off]", "UnresolvedBinding_Kd missing; UnresolvedBinding_Kd .Off")]
    [InlineData("[func (v: i32) => v, func (v: i32) => v]", "TypeMismatch_Kd [func (v: i32) => v, func (v: i32) => v]")]
    public void APartWithoutATypeOfItsOwnWaitsForItsPlace(string literal, string records)
        => Assert.Equal(records, Records("enum State\n    On\n    Off\nfunc find(n: i32) -> Option<i32> => .Some(n)\nfunc maker() -> (i32) -> i32 => func (v) => v\n" +
            "func twice(v: i32) -> i32 => v * 2\nfunc twice(v: i64) -> i64 => v * 2\nfunc same<T>(v: T) -> T => v@move\nlet c = true\nlet x = " + literal + "\n"));

    // SPEC 15.3.6, 15.6.1 (PLAN G3111): what such a part borrows is a Loan of the literal's Type, as a typed part's is.
    [Theory]
    [InlineData("[Option.Some(a@ref), .Some(b@ref)]")]
    [InlineData("[.Some(b@ref), Option.Some(a@ref)]")]
    [InlineData("[1: Option.Some(a@ref), 2: .Some(b@ref)]")]
    [InlineData("[[Option.Some(a@ref)], [.Some(b@ref)]]")]
    public void AWaitingPartsBorrowIsHeldByTheLiteral(string literal)
    {
        const string Before = "var a = 1\nvar b = 2\nlet x = ";
        Assert.Equal(string.Empty, Records(Before + literal + "\nlet n = x.length\nb = 5\n"));
        Assert.Equal("ComparisonLoanConflict_Kd b = 5", Records(Before + literal + "\nb = 5\nlet n = x.length\n"));
    }

    // The same values by run: short Cases, one with an owned payload, and functions, each converted to its place's Type.
    [Fact]
    public void WaitingPartsRunNatively()
    {
        const string Source =
            "enum State\n    On\n    Off\nfunc say(s: ref/State) -> string => match s\n    .On => \"on\"\n    .Off => \"off\"\nfunc maker() -> (i32) -> i32 => func (v) => v + 10\nfunc twice(v: i32) -> i32 => v * 2\nfunc twice(v: i64) -> i64 => v * 2\n" +
            "let states = [.Off, State.On]\nfor s in states => Console.writeLine(say(s))\nlet table = [1: State.On, 2: .Off]\nConsole.writeLine(say(table[2]@ref))\nlet name = \"ann\"\nlet marks = [(1, Option.Some(\"bob\")), (2, .Some(name@move)), (3, .None)]\n" +
            "for m in marks\n    match m.1@ref\n        .Some(let n) => Console.writeLine(n)\n        .None => Console.writeLine(\"-\")\nlet steps = [func (v) => v - 1, maker(), twice]\nvar n = 1\nfor f in steps => n = f(n)\nConsole.writeLine(\"\\(n)\")";
        ScalarEmissionTest.EmitFixture("ArrayWaitingParts", Source, "off\non\noff\nbob\nann\n-\n20\n");
    }

    // Each inferred inner Array owns its own buffer, destroyed recursively with the outer Array.
    [Fact]
    public void NestedIndependentLiteralsHaveRecursiveStorage()
    {
        var c = MinimalEmissionTest.Analyze("let nested = [[1], [2]]");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified);
        Assert.True(c.Generate(TextWriter.Null));
    }

    // SPEC 4.9.5: the typed empty literal is a zeroed handle that allocates nothing; destruction releases the buffer.
    [Fact]
    public void EmptyHandleLifecycleRunsNatively()
        => ScalarEmissionTest.EmitFixture(
            "ArrayEmptyHandle",
            "var values: Array<i32> = []\nlet empty: Array<bool> = []\nrequire values.length == 0 and values.capacity == 0 and empty.indices.length == 0 else => $abort(\"empty\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 4.3.1, 14.9.2 step 3 (PLAN G1123 (a)): an empty literal at a place decided later waits and takes the Type its join or its
    // siblings form, and the program runs: at a join (`if c => [1, 2] else => []`) and as a nested array's element (`[[1], []]`).
    [Theory]
    [InlineData("ArrayEmptyAtJoin", "func pick(c: bool) -> isize\n    let y = if c => [1, 2] else => []\n    return y.length\nrequire pick(true) == 2 and pick(false) == 0 else => $abort(\"join\")\nConsole.writeLine(\"ok\")")]
    [InlineData("ArrayEmptyNested", "let w = [[1], []]\nrequire w.length == 2 and w[0].length == 1 and w[1].length == 0 else => $abort(\"nested\")\nConsole.writeLine(\"ok\")")]
    public void AWaitingEmptyLiteralRunsNatively(string name, string source)
        => ScalarEmissionTest.EmitFixture(name, source, "ok\n");

    [Fact]
    public void EmptyHandleIsZeroedAndReleasedThroughTheRuntime()
    {
        var c = MinimalEmissionTest.Analyze("var values: Array<i32> = []\nrequire values.length == 0 else => $abort(\"empty\")");
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var ir = CompilationTestHelper.WriteIr(c);
        Assert.Contains("store i64 0, ptr %", ir); // R8-A1d: the aggregate row zeroes the handle's words.
        Assert.Contains("call void @__kimi_free(ptr %", ir); // R8-A1c: destroyArray's Raw.release.
    }

    // SPEC 8.15.3 (R8-A1d): a view formed behind a borrow reads no element, so it needs no element layout: `iterate` and `iterateUniq` over an
    // element that fails its layout are valid, by a call and as a result, and build. The element's first read is the use that needs it.
    [Theory]
    [InlineData("Shared", "#Layout(\"C\")\nstruct Bad\n    public var nothing: ()\n    public var value: i32\nfunc f(v: ref/Array<Bad>) -> isize\n    var it = v.iterate()\n    return 0\npublic func main()\n    let g = f\n    return\n")]
    [InlineData("Exclusive", "#Layout(\"C\")\nstruct Bad\n    public var nothing: ()\n    public var value: i32\nfunc f(v: uniq/Array<Bad>) -> isize\n    var it = v.iterateUniq()\n    return 0\npublic func main()\n    let g = f\n    return\n")]
    [InlineData("Result", "#Layout(\"C\")\nstruct Bad\n    public var nothing: ()\n    public var value: i32\nfunc f(v: ref/Array<Bad>) -> ArrayIterator<Bad>{v}\n    return v.iterate()\npublic func main()\n    let g = f\n    return\n")]
    [InlineData("Oversized", "func f(v: ref/Array<[4611686018427387904 of i64]>) -> isize\n    var it = v.iterate()\n    return 0\npublic func main()\n    let g = f\n    return\n")]
    [InlineData("OversizedExclusive", "func f(v: uniq/Array<[4611686018427387904 of i64]>) -> isize\n    var it = v.iterateUniq()\n    return 0\npublic func main()\n    let g = f\n    return\n")]
    public void AViewNeedsNoElementLayout(string name, string source)
    {
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
        ScalarEmissionTest.EmitFixture("ArrayViewNeedsNoLayout" + name, source, string.Empty);
    }

    // Their invalid counterparts: `next` and `for` read an element, one record at the use, per instance (DECISIONS R8-M2's grouping, R8-A1d).
    [Theory]
    [InlineData("#Layout(\"C\")\nstruct Bad\n    public var nothing: ()\n    public var value: i32\nfunc f(v: ref/Array<Bad>) -> isize\n    var it = v.iterate()\n    _ = it.next()\n    return 0\npublic func main()\n    let g = f\n    return\n", "InvalidCLayout_Kd", "it.next()")]
    [InlineData("#Layout(\"C\")\nstruct Bad\n    public var nothing: ()\n    public var value: i32\nfunc f(v: ref/Array<Bad>) -> isize\n    for x in v\n        return 1\n    return 0\npublic func main()\n    let g = f\n    return\n", "InvalidCLayout_Kd", null)]
    [InlineData("func f(v: ref/Array<[4611686018427387904 of i64]>) -> isize\n    var it = v.iterate()\n    _ = it.next()\n    return 0\npublic func main()\n    let g = f\n    return\n", "OversizedLayout_Kd", "it.next()")]
    public void AnElementsFirstReadNeedsItsLayout(string source, string code, string? at)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(code, record.Code);
        Assert.True(at is null || source.Substring(record.Span!.Value.Start, record.Span.Value.Length) == at);
    }

    // SPEC 4.9.3, 4.9.5: the mutation operations are catalog compiler functions of the Array struct with an exclusive receiver.
    [Theory]
    [InlineData("values@uniq.reserve(additional: 4)")]
    [InlineData("values@uniq.append(1)")]
    [InlineData("values@uniq.insert(0, 2)")]
    [InlineData("let removed: i32 = values@uniq.remove(0)")]
    [InlineData("match values@uniq.pop()\n    .Some(let last) => require last == 1 else => $abort(\"pop\")\n    .None => $abort(\"empty\")")]
    [InlineData("values@uniq.clear()")]
    [InlineData("values@uniq.shrinkToFit()")]
    public void MutationOperationsBindThroughAnExclusiveReceiver(string statement)
    {
        var c = MinimalEmissionTest.Analyze("var values: Array<i32> = []\n" + statement);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var ir = CompilationTestHelper.WriteIr(c);
    }

    // SPEC 4.9.3, 4.9.5: growth, insertion, removal, pop, shrinking and clearing over scalar elements.
    [Fact]
    public void MutationOperationsRunNativelyOverScalars()
        => ScalarEmissionTest.EmitFixture(
            "ArrayOperationsI32",
            "var values: Array<i32> = []\nvalues@uniq.reserve(additional: 4)\nrequire values.length == 0 and values.capacity >= 4 else => $abort(\"reserve\")\nvalues@uniq.append(1)\nvalues@uniq.insert(0, 2)\nvalues@uniq.append(3)\nlet removed: i32 = values@uniq.remove(0)\nmatch values@uniq.pop()\n    .Some(let last) => require last == 3 else => $abort(\"pop\")\n    .None => $abort(\"empty\")\nvalues@uniq.shrinkToFit()\nrequire removed == 2 and values.length == 1 and values.capacity == 1 else => $abort(\"ops\")\nvalues@uniq.clear()\nmatch values@uniq.pop()\n    .Some(_) => $abort(\"cleared\")\n    .None => ()\nvar flags: Array<bool> = []\nflags@uniq.append(true)\nflags@uniq.append(false)\nrequire flags@uniq.remove(0) and flags.length == 1 else => $abort(\"bool\")\nif flags@uniq.remove(0) => $abort(\"bool\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 4.9.7: removed and popped elements transfer out; clear and destruction destroy the remaining elements in reverse index order.
    [Fact]
    public void MutationOperationsDestroyElementsInReverseOrder()
        => ScalarEmissionTest.EmitFixture(
            "ArrayOperationsTasks",
            TaskOperations,
            "Removed the last task.\nPopped a task.\nTask 3 destroyed.\nClearing.\nTask 2 destroyed.\nTask 1 destroyed.\nDone.\nTask 4 destroyed.\nTask 2 destroyed.\n");

    [Fact]
    public void MutationOperationsMoveStringElements()
        => ScalarEmissionTest.EmitFixture(
            "ArrayOperationsStrings",
            "var names: Array<string> = []\nnames@uniq.append(\"alpha\")\nnames@uniq.append(\"gamma\")\nnames@uniq.insert(1, \"beta\")\nlet second = names@uniq.remove(1)\nConsole.writeLine(second)\nmatch names@uniq.pop()\n    .Some(let last) => Console.writeLine(last)\n    .None => $abort(\"empty\")\nrequire names.length == 1 else => $abort(\"length\")\nnames@uniq.clear()\nnames@uniq.append(\"delta\")\nConsole.writeLine(\"ok\")",
            "beta\ngamma\nok\n");

    // SPEC 4.9.3 (R8-A1b): the bodies relocate: both ends and the middle move in order, equal positions change nothing and no destructor runs
    // until the program destroys the values, over an element in memory, a narrowed scalar and a zero-sized element.
    [Theory]
    [InlineData(
        "RelocateTasks",
        "struct Task\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => Console.writeLine(\"drop \\(self.id)\")\nvar tasks: Array<Task> = []\ntasks.append(Task.init(1))\ntasks.append(Task.init(2))\ntasks.insert(0, Task.init(3))\ntasks.insert(1, Task.init(4))\ntasks.insert(^0, Task.init(5))\ntasks.swap(0, ^1)\ntasks.swap(2, 2)\nConsole.writeLine(\"moved\")\nlet middle = tasks.remove(1)\nlet first = tasks.remove(0)\nConsole.writeLine(\"\\(middle.id) \\(first.id) \\(tasks[0].id) \\(tasks[1].id) \\(tasks[2].id)\")",
        "moved\n4 5 1 2 3\ndrop 5\ndrop 4\ndrop 3\ndrop 2\ndrop 1\n")]
    [InlineData(
        "RelocateBools",
        "var values: Array<bool> = [true, false, false]\nvalues.insert(1, true)\nvalues.swap(0, 2)\nlet first = values.remove(0)\nlet second = values.remove(0)\nrequire not first and second and values[0] and not values[1] else => $abort(\"order\")\nConsole.writeLine(\"ok\")",
        "ok\n")]
    [InlineData(
        "RelocateUnits",
        "var units: Array<()> = [(), ()]\nunits.insert(1, ())\nunits.swap(0, 2)\nunits.remove(1)\nmatch units.pop()\n    .Some(_) => ()\n    .None => $abort(\"some\")\nmatch units.pop()\n    .Some(_) => ()\n    .None => $abort(\"some\")\nmatch units.pop()\n    .Some(_) => $abort(\"none\")\n    .None => Console.writeLine(\"ok\")",
        "ok\n")]
    public void MovesRelocateWithoutDestruction(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("ArrayOperations" + name, source, stdout);

    // SPEC 4.9.5 (R8-A1c): shrinking keeps values, order and length and never rejects: an empty Array releases its storage, a filled one fits it,
    // a zero-sized element's capacity shrinks without a buffer; `capacity` reads either collection's word.
    [Theory]
    [InlineData("ShrinkEmpty", "var values: Array<i64> = []\nvalues.reserve(additional: 8)\nvalues.shrinkToFit()\nrequire values.capacity == 0 else => $abort(\"capacity\")\nvalues.append(1)\nrequire values[0] == 1 else => $abort(\"value\")\nConsole.writeLine(\"ok\")")]
    [InlineData("ShrinkFilled", "var values: Array<string> = [\"a\", \"b\"]\nvalues.reserve(additional: 8)\nvalues.shrinkToFit()\nrequire values.capacity == 2 and values[1] == \"b\" else => $abort(\"fit\")\nvalues.shrinkToFit()\nConsole.writeLine(\"ok\")")]
    [InlineData("ShrinkUnits", "var units: Array<()> = [(), ()]\nunits.reserve(additional: 8)\nunits.shrinkToFit()\nrequire units.capacity == 2 and units.length == 2 else => $abort(\"fit\")\nunits.clear()\nunits.shrinkToFit()\nrequire units.capacity == 0 else => $abort(\"empty\")\nConsole.writeLine(\"ok\")")]
    [InlineData("CapacityDictionary", "var entries: Dictionary<i32, i32> = [:]\nrequire entries.capacity == 0 else => $abort(\"empty\")\nentries.reserve(8)\nrequire entries.capacity >= 8 else => $abort(\"reserved\")\nConsole.writeLine(\"ok\")")]
    public void ShrinkingAndCapacityKeepTheirGuarantees(string name, string source)
        => ScalarEmissionTest.EmitFixture("ArrayOperations" + name, source, "ok\n");

    // SPEC 4.9.7, 16.3.2 (R8-A1c): a zero-sized element with a destructor runs each destructor, from clear and from the glue.
    [Fact]
    public void ZeroSizedElementsAreDestroyedOneByOne()
        => ScalarEmissionTest.EmitFixture(
            "ArrayOperationsDestroyZeroSized",
            "struct Mark\n    public init() => ()\n    drop => Console.writeLine(\"drop\")\nvar marks: Array<Mark> = []\nmarks.append(Mark.init())\nmarks.append(Mark.init())\nmarks.clear()\nConsole.writeLine(\"cleared\")\nmarks.append(Mark.init())",
            "drop\ndrop\ncleared\ndrop\n");

    // SPEC 4.9.1, 4.9.7 (R8-A1c; 4.9.7's `log.truncate(1)`): truncate destroys from the end in decreasing index order, one by one for a zero-sized
    // element; at or above the length it changes nothing. A negative length is LibraryAbortContextTest's row.
    [Theory]
    [InlineData("TruncateOrder", "struct Logged\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => Console.writeLine(\"drop \\(self.id)\")\nvar log: Array<Logged> = [Logged.init(1), Logged.init(2), Logged.init(3)]\nlog.truncate(1)\nrequire log.length == 1 else => $abort(\"length\")\nConsole.writeLine(\"kept\")", "drop 3\ndrop 2\nkept\ndrop 1\n")]
    [InlineData("TruncateAtLength", "struct Logged\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => Console.writeLine(\"drop \\(self.id)\")\nvar log: Array<Logged> = [Logged.init(1), Logged.init(2)]\nlet capacity = log.capacity\nlog.truncate(2)\nlog.truncate(3)\nrequire log.length == 2 and log.capacity == capacity else => $abort(\"changed\")\nConsole.writeLine(\"kept\")", "kept\ndrop 2\ndrop 1\n")]
    [InlineData("TruncateZeroSized", "struct Mark\n    public init() => ()\n    drop => Console.writeLine(\"drop\")\nvar marks: Array<Mark> = []\nmarks.append(Mark.init())\nmarks.append(Mark.init())\nmarks.append(Mark.init())\nmarks.truncate(1)\nrequire marks.length == 1 else => $abort(\"length\")\nConsole.writeLine(\"cut\")", "drop\ndrop\ncut\ndrop\n")]
    public void TruncateDestroysTheTail(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("ArrayOperations" + name, source, stdout);

    // SPEC 4.9.1, 4.9.3, 22.5.1 (PLAN G71): an invalid position Aborts in resolution, before the collection changes, at the start of the
    // invoking user expression.
    [Theory]
    [InlineData("InsertBounds", "var values: Array<i32> = []\nvalues@uniq.append(1)\nConsole.writeLine(\"before\")\nvalues@uniq.insert(2, 5)\nConsole.writeLine(\"after\")", "before\n", "Hello.kimi:4:1")]
    [InlineData("RemoveEmpty", "var values: Array<i32> = []\nlet removed = values@uniq.remove(0)\nConsole.writeLine(\"after\")", "", "Hello.kimi:2:15")]
    [InlineData("SwapEqualBeyond", "var values: Array<i32> = [1, 2]\nvalues@uniq.swap(5, 5)\nConsole.writeLine(\"after\")", "", "Hello.kimi:2:1")]
    public void PositionOperationsAbortInResolution(string name, string source, string stdout, string location)
        => ScalarEmissionTest.EmitFixture("ArrayOperations" + name, source, stdout, 1, location + ": abort KIMI_E_INDEX_BOUNDS: Index out of bounds\n");

    // SPEC 4.9.5: a negative reserve amount Aborts before the collection changes.
    [Theory]
    [InlineData("NegativeReserve", "var values: Array<i32> = []\nlet n: isize = -1\nvalues@uniq.reserve(n)\nConsole.writeLine(\"after\")", "", "Hello.kimi:3:1: abort KIMI_E_ARG_RANGE: Argument out of range\n")]
    public void MutationOperationsAbortOnInvalidPositionsAndAmounts(string name, string source, string stdout, string stderr)
        => ScalarEmissionTest.EmitFixture("ArrayOperations" + name, source, stdout, 1, stderr);

    [Fact]
    public void MutationOperationsAreValidatedCatalogDeclarations()
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Bind().IsComplete);
        // R8-A1a to A1c: Kimigayo bodies of the same declaration.
        foreach (var id in new[]
        {
            KimiDeclarationId.ArrayReserve, KimiDeclarationId.ArrayAppend, KimiDeclarationId.ArrayInsert, KimiDeclarationId.ArrayPop, KimiDeclarationId.ArrayRemove,
            KimiDeclarationId.ArraySwap, KimiDeclarationId.ArrayClear, KimiDeclarationId.ArrayShrinkToFit,
        })
        {
            var symbol = c.Library.GetSymbol(id)!;
            Assert.Equal(DispositionKind.Body, symbol.Definition.Kind);
            Assert.Same(c.Library.DynamicArray.Declaration, symbol.Declaration.Parent);
        }
    }

    [Theory]
    // SPEC 7.3.3, 15.6.2 (R7-E4 E4a-3): a receiver through a shared layer records its written twin's failure.
    [InlineData("values@ref.append(1)", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("values@uniq.append(true)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("values@uniq.reserve(4, 5)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("let index = 1.5\nvalues@uniq.insert(index, 1)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("values@uniq.insertAt(0, 1)", DiagnosticCode.InaccessibleBinding_Kd)]
    public void MutationOperationsRejectWrongReceiversAndArguments(string statement, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze("var values: Array<i32> = []\n" + statement);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
    }

    [Theory]
    [InlineData("func count(values: Array<i32>) -> isize => values.length\nlet n = count([1, 2])")]
    [InlineData("func count(values: Array<i32>) -> isize => values.length\nlet n = count([])")]
    [InlineData("func count(values: Array<i64>) -> isize => values.length\nlet n = count([1, -2])")]
    [InlineData("func count(values: Array<string>) -> isize => values.length\nlet n = count([\"a\", \"b\"])")]
    [InlineData("func count(values: Array<(i32, bool)>) -> isize => values.length\nlet n = count([(1, true)])")]
    [InlineData("func count(values: ref/Array<i32>) -> isize => values.length\nlet n = count([1])")]
    [InlineData("func count<T>(values: ref/Array<T>) -> isize => values.length\nlet n = count([1, 2])")]
    public void ACallArgumentLiteralFitsAnArrayParameter(string source)
    {
        // SPEC 4.3: the literal is fitted to the candidate's Array, not first defaulted.
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("func count(values: Array<i32>) -> isize => values.length\nlet n = count([1, true])", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func count(values: Array<i32>) -> isize => values.length\nlet n = count([\"a\"])", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func count(values: uniq/Array<i32>) -> isize => values.length\nlet n = count([1])", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func count(values: Array<i8>) -> isize => values.length\nlet n = count([300])", DiagnosticCode.NoApplicableOverload_Kd)]
    public void ACallArgumentLiteralMustFitTheArrayElement(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
    }

    [Theory]
    [InlineData("func take(values: Array<i32>) => ()\nlet values: Array<i32> = []\ntake(values)", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("let values: Array<i32> = []\nlet empty = values.isFull", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("let values: Array<i32> = [1, true]", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let values: Array<i32, bool> = []", DiagnosticCode.InvalidTypeFormation_Kd)]
    public void ArrayIsNonCopyAndCheckedLikeOtherSequences(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
    }

    // Each public record's code and the source text it locates, in report order.
    private static string Records(string source)
        => string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}"));
}
