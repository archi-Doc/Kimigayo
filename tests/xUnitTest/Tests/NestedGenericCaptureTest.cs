// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class NestedGenericCaptureTest
{
    [Fact]
    public void NestedMovesRetainTheEnclosingSubstitution()
    {
        const string Source = "func take<T>(value: T) -> T\n    let outer = func [value@move] () => func [value@move] () -> T => value@move\n    let inner = outer@move()\n    return inner@move()\nrequire take(42) == 42 else => $abort(\"nested\")\nConsole.writeLine(take(\"owned\"))";
        ScalarEmissionTest.EmitFixture("NestedGenericCaptureMove", Source, "owned\n");
    }

    [Fact]
    public void ThreeEmptyEnvironmentsRetainUnstoredTypeArguments()
    {
        const string Source = "func identity<T>(value: T) -> T\n    let first = func [] () => func [] () => func [] (inner: T) -> T => inner@move\n    let second = first()\n    let third = second()\n    return third(value@move)\nrequire identity(true) else => $abort(\"nested\")\nConsole.writeLine(identity(\"empty\"))";
        ScalarEmissionTest.EmitFixture("NestedGenericCaptureEmpty", Source, "empty\n");
    }

    [Fact]
    public void ClosuresInGenericContainerMethodsInheritTheContainer()
    {
        const string Source = "struct Factory<T>\n    public func take(value: T) -> T\n        let action = func [value@move] () -> T => value@move\n        return action@move()\nrequire Factory<i32>.take(7) == 7 else => $abort(\"container\")\nConsole.writeLine(Factory<string>.take(\"owned\"))";
        ScalarEmissionTest.EmitFixture("NestedGenericCaptureContainer", Source, "owned\n");
    }

    [Fact]
    public void NestedOwnedErasureKeepsOneFinalDestructor()
    {
        const string Source = "struct Item\n    public let text: string = \"owned\"\n    drop => Console.writeLine(\"drop\")\nfunc make<T>(value: T) -> () -> i32\n    T is Owned\n    let outer = func [value@move] () => func [value@move] () -> i32 => 9\n    let inner = outer@move()\n    return inner@move\nlet action = make(Item.init())\nrequire action() == 9 and action() == 9 else => $abort(\"nested\")";
        ScalarEmissionTest.EmitFixture("NestedGenericCaptureErasure", Source, "drop\n");
    }

    // SPEC 6.1.3, 4.4.1 (DECISIONS R7-M153): a function declared in a generic body runs in its enclosing instance, each instance's
    // columns after its own (TyCtxt.Chain): under a length-generic function and a generic function nested in it (each outer instance's
    // N, 3 + 3 and 2 + 2), two levels into a generic function, and in a generic struct's getter.
    [Fact]
    public void FunctionsNestedInGenericBodiesRunInTheirEnclosingInstance()
    {
        const string Source = "func outer<length N>(values: [N of i32]) -> isize\n    func mid<T>(t: T) -> isize\n        func inner() -> isize => N\n" +
            "        return inner()\n    return mid(true) + mid(1)\n" +
            "func pick<T>(x: T) -> T\n    T is Copy\n    func middle(a: T) -> T\n        func inner(z: T) -> T => z\n        return inner(a)\n" +
            "    return middle(x)\n" +
            "struct Box<T>\n    T is Copy\n    public var value: T\n    public init(value: T) => self.value = value\n    public computed got: T\n" +
            "        get() -> T\n            func inner(z: T) -> T => z\n            return inner(self.value)\n" +
            "require outer([1, 2, 3]) == 6 and outer([1, 2]) == 4 else => $abort(\"length\")\n" +
            "require pick(2) == 2 and pick(true) else => $abort(\"two levels\")\n" +
            "require Box<i32>.init(7).got == 7 and Box<i64>.init(9).got == 9 else => $abort(\"getter\")\nConsole.writeLine(\"ok\")";
        ScalarEmissionTest.EmitFixture("NestedGenericChain", Source, "ok\n");
    }

    // SPEC 8.13.1, 8.13.3, 6.1.3 (DECISIONS R7-M153, R7-P7c): an Item of a function declared in a selected specialization's body runs in
    // the Container's instance the specialization runs under: two specializations each form their own Item, and each result shows the
    // T of its own Box instance (A's tag 1, B's 2).
    [Fact]
    public void ItemsFormedInSpecializationsRunInTheirContainersInstance()
    {
        const string Source = "contract Tag\n    func tag() -> isize\nstruct A\n    Self is Tag\n    public init() => ()\n    public func tag() -> isize => 1\n" +
            "struct B\n    Self is Tag\n    public init() => ()\n    public func tag() -> isize => 2\n" +
            "struct Box<T>\n    T is Tag\n    public init() => ()\n    public func f<U>(x: U) -> isize => 0\n" +
            "    specialize func f<i32>(x: i32) -> isize\n        func inner() -> isize => T.tag() * 10 + 1\n        let g = inner\n        return g()\n" +
            "    specialize func f<i64>(x: i64) -> isize\n        func inner() -> isize => T.tag() * 10 + 2\n        let g = inner\n        return g()\n" +
            "func run<T>(a: i32, w: i64) -> isize\n    T is Tag\n    return Box<T>.f(a) * 100 + Box<T>.f(w)\nlet a: i32 = 5\nlet w: i64 = 6\n" +
            "require run<A>(a, w) == 1112 and run<B>(a, w) == 2122 else => $abort(\"spec items\")\nConsole.writeLine(\"ok\")";
        ScalarEmissionTest.EmitFixture("NestedGenericSpecializationItems", Source, "ok\n");
    }

    [Fact]
    public void NestedMovesCannotReuseANonCopyEnvironment()
    {
        const string Source = "func invalid<T>(value: T)\n    let outer = func [value@move] () => func [value@move] () -> T => value@move\n    let first = outer@move()\n    let second = outer@move()\ninvalid(\"owned\")";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
        c.ReportAnalysis();
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == "MovedPlace_Kd");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmNestedGenericPlansAllocateNothing()
    {
        const string Source = "func take<T>(value: T) -> T\n    let outer = func [value@move] () => func [value@move] () -> T => value@move\n    let inner = outer@move()\n    return inner@move()\nConsole.writeLine(take(\"owned\"))";
        var c = MinimalEmissionTest.Analyze(Source);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
