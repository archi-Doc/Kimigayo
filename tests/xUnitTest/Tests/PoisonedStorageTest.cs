// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>A checking build (Compilation.PoisonsDeadStorage) overwrites a local's home where its storage ends (SPEC 16) and a heap block
/// where it is released (SPEC 5.6), and every other build is the module without it.</summary>
public class PoisonedStorageTest
{
    // The fixtures read dead storage through raw pointers, which SPEC gives no value: only a checking build fixes what they read, an i32 of
    // four bytes 0xDD in a dead local's home and 0xCD in a released block.
    private const string DeadLocal = "-572662307";
    private const string DeadBlock = "-842150451";

    private const string Big = "struct Big\n    public var id: i32\n    public var rest: [7 of i32]\n    public init(id: i32)\n" +
        "        self.id = id\n        self.rest = [id, id, id, id, id, id, id]\n\n";

    private const string BlockLocal = "public func main()\n    var dead: raw/i32 = null\n    do\n        var x: i32 = 7\n        dead = x@raw\n" +
        "    unsafe => Console.writeLine(\"\\(*dead)\")";

    private const string Argument = Big + "unsafe func take(value: Big) -> raw/i32 => value.id@raw\n\npublic func main()\n    var x = Big.init(7)\n" +
        "    unsafe\n        let dead = take(x@move)\n        Console.writeLine(\"\\(*dead)\")";

    private const string Released = "public func main()\n    unsafe\n        let dead = Raw.allocate<i32>(1)\n        Raw.initialize(dead, 7)\n" +
        "        Raw.release(dead)\n        let next = Raw.allocate<i32>(1)\n        Raw.initialize(next, 9)\n" +
        "        Console.writeLine(\"\\(*dead) \\(*next)\")\n        Raw.release(next)";

    // A medium block of 4,000 bytes, above a Slab's 1,008, released, then one of its size: the released block stays off its list too.
    private const string ReleasedMedium = "public func main()\n    unsafe\n        let dead = Raw.allocate<i32>(1000)\n        Raw.initialize(dead, 7)\n" +
        "        Raw.release(dead)\n        let next = Raw.allocate<i32>(1000)\n        Raw.initialize(next, 9)\n" +
        "        Console.writeLine(\"\\(*dead) \\(*next)\")\n        Raw.release(next)";

    // A run of 98 pages, above a medium block's 256 KiB. The allocator keeps it mapped as its spare (at most 1 MiB, IMPL 21.4.3) for the
    // next run of its length, so that a loop of large blocks stays bounded; it is read before any such allocation could take it.
    private const string ReleasedRun = "public func main()\n    unsafe\n        let dead = Raw.allocate<i32>(100000)\n        Raw.initialize(dead, 7)\n" +
        "        Raw.initialize(dead + 99999, 8)\n        Raw.release(dead)\n        Console.writeLine(\"\\(*dead) \\(dead[99999])\")";

    private const string Receiver = "struct Pair\n    public var a: i32\n    public var b: i32\n    public init(a: i32, b: i32)\n" +
        "        self.a = a\n        self.b = b\n\n    drop => Console.writeLine(\"\\(self.a) \\(self.b)\")\n\n" +
        "func consume(pair: Pair) => Console.writeLine(\"in\")\n\npublic func main()\n    var x = Pair.init(1, 2)\n    consume(x@move)\n" +
        "    x = Pair.init(3, 4)\n    let shared = Pair.init(5, 6)@rc";

    private const string Returned = Big + "func next(value: Big) -> Big\n    var result = value@move\n    result.id += 1\n    return result@move\n\n" +
        "public func main()\n    var x = Big.init(7)\n    x = next(x@move)\n    x = next(x@move)\n    Console.writeLine(\"\\(x.id) \\(x.rest[6])\")";

    private const string Grown = "public func main()\n    var values: Array<i32> = []\n    for i in 0..20 => values@uniq.append(i)\n" +
        "    var sum: i32 = 0\n    for value in values => sum += value\n    Console.writeLine(\"\\(sum) \\(values.capacity)\")";

    public static TheoryData<string, string, string> Fixtures => new()
    {
        // Dead storage: an inner block's local, the Place a call moved into its pointer-passed argument, a released slot and a released
        // medium block after the next allocation of its size, and a released run's first and last elements.
        { "PoisonedBlockLocal", BlockLocal, DeadLocal + "\n" },
        { "PoisonedArgument", Argument, DeadLocal + "\n" },
        { "PoisonedRelease", Released, DeadBlock + " 9\n" },
        { "PoisonedMedium", ReleasedMedium, DeadBlock + " 9\n" },
        { "PoisonedRun", ReleasedRun, DeadBlock + " " + DeadBlock + "\n" },

        // Live storage keeps its values: a destructor's receiver, a Place assigned the result of a call its own value was moved into, and
        // an Array grown over released storage.
        { "PoisonedReceiver", Receiver, "in\n1 2\n5 6\n3 4\n" },
        { "PoisonedReturned", Returned, "9 7\n" },
        { "PoisonedGrown", Grown, "190 32\n" },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void ACheckingBuildOverwritesDeadStorageOnly(string name, string source, string stdout)
        => ScalarEmissionTest.WriteFixture(name, Poisoned(MinimalEmissionTest.Analyze(source)), stdout);

    // The switch belongs to each Generate: off, the module is the one a compilation that never saw it writes.
    [Fact]
    public void TheSwitchLeavesOtherBuildsUnchanged()
    {
        var c = MinimalEmissionTest.Analyze(Released);
        var off = CompilationTestHelper.WriteIr(c);
        Assert.NotEqual(off, Poisoned(c));
        c.PoisonsDeadStorage = false;
        Assert.Equal(off, CompilationTestHelper.WriteIr(c));
        Assert.Equal(off, CompilationTestHelper.WriteIr(MinimalEmissionTest.Analyze(Released)));
        Assert.DoesNotContain("@llvm.memset.p0.i64", off, StringComparison.Ordinal); // The fill's; the allocator's own record clear is memset.inline.
        Assert.DoesNotContain("__kimi_heap_poison", off, StringComparison.Ordinal);
    }

    // The poison of a function's homes in text order: the opcode of the home's definition, an alloca or the parameter of a pointer-passed
    // argument, the home's size, and `loop` in a block that runs again.
    [Theory]
    [InlineData("f", "alloca 4, alloca 4, alloca 4", "func f(n: i32) -> i32\n    let x = n + 1\n    return x * 2")]
    [InlineData("f", "alloca 1 loop, alloca 4 loop, alloca 4 loop, alloca 1, alloca 4, alloca 4", "func f(n: i32)\n    var i = 0\n    while i < n\n        let step = i + 1\n        i = step")]
    [InlineData("f", "alloca 4", "func f(u: (), n: i32)\n    let v: () = u")]
    [InlineData("f", "alloca 4, argument 32", Big + "func f(big: Big, n: i32) -> i32 => n")]
    [InlineData("init", "alloca 4, alloca 28, alloca 4", Big)]
    [InlineData("drop", "alloca 4", "struct One\n    public let a: i32 = 1\n\n    drop\n        let read = self.a")]
    public void AHomeIsOverwrittenAtEachStorageDead(string name, string expected, string source)
    {
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library); // Every function is generated.
        var function = Assert.Single(FunctionCodegenTest.FunctionsOf(GeneratedIr.Parse(Poisoned(c)), c, name));
        Assert.Equal(expected, string.Join(", ", Poisons(function)));
    }

    // The release of either runtime, the product's and the test build's, poisons its block first; the module declares the fill once.
    [Theory]
    [InlineData("public func main() => Console.writeLine(\"x\")")]
    [InlineData("#Test\nfunc sample() => $expect(true)")]
    public void AReleasePoisonsItsBlockFirst(string source)
    {
        var ir = Poisoned(FunctionCodegenTest.GeneratedDefinitions(source).C);
        var module = GeneratedIr.Parse(ir);
        Assert.Same(module.Function("__kimi_heap_poison"), module.Function("__kimi_heap_release").Instructions[0].Callee);
        Assert.Single(Regex.Matches(ir, @"(?m)^declare void @llvm\.memset\.p0\.i64\("));
    }

    private static IEnumerable<string> Poisons(IrFunction function)
    {
        foreach (var block in function.Blocks)
        {
            foreach (var instruction in block.Instructions)
            {
                if (Regex.Match(instruction.Shape, @"^call void @\(ptr %, i8 -35, i64 (\d+), i1 true\)$") is { Success: true } poison)
                {
                    yield return $"{instruction.Operands[0].Opcode} {poison.Groups[1].Value}{(Repeats(block) ? " loop" : string.Empty)}";
                }
            }
        }
    }

    // Whether a block reaches itself.
    private static bool Repeats(IrBlock block)
    {
        var reached = new HashSet<IrBlock>();
        var open = new Stack<IrBlock>(block.Successors);
        while (open.TryPop(out var next))
        {
            if (reached.Add(next))
            {
                next.Successors.ForEach(open.Push);
            }
        }

        return reached.Contains(block);
    }

    private static string Poisoned(Compilation c)
    {
        c.PoisonsDeadStorage = true;
        return CompilationTestHelper.WriteIr(c);
    }
}
