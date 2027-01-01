// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class SpecializationBindingTest
{
    private const string Shop = "group Shop\n    public struct Row\n        public let n: i32 = 0\n        public init() => ()\n    public struct Item\n";

    // An associated Type bound to a number, a text, a Function Type and a borrow.
    private const string Sources = "contract Source\n    associate Item\nstruct Ages\n    Self is Source\n    associate Source.Item is i32\nstruct Years\n    Self is Source\n    associate Source.Item is i32\nstruct Names\n    Self is Source\n    associate Source.Item is string\n" +
        "struct Calls\n    Self is Source\n    associate Source.Item is (ref/i32) -> i32\nstruct Cursor {origin at}\n    Self is Source\n    associate Source.Item is ref{at}/i32\n    public let r: ref{at}/i32\nstruct Plain\n";

    private const string Give = Sources + "func give<S>(s: ref/S, item: S.(Source).Item) -> S.(Source).Item\n    S is Source\n    return item@move\n";

    private const string Ordinary = "func weight<T>(value: ref/T) -> i32 => 1\n";
    private const string FailedPath = "struct Outer<T>\n    public contract C\n        associate X\nstruct S\nfunc g<T>(x: ref/T) -> i32 => 1\n";

    // SPEC 8.13: a length slot is supplied as an evaluated constant and enters the selection key (LengthKey(N)).
    private const string Lengths = "func pick<length N, T>(values: ref/[N of T]) -> i32 => 0\n";

    [Fact]
    public void LengthSlotsSelectTheSpecialization()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationLengthSlots",
            Lengths + "specialize func pick<3, i32>(values: ref/[3 of i32]) -> i32 => 1\nfunc forward<length N, T>(values: ref/[N of T]) -> i32 => pick<N, T>(values)\nlet a: [3 of i32] = [1, 2, 3]\nlet b: [2 of i32] = [1, 2]\nrequire pick<3, i32>(a@ref) == 1 and pick<2, i32>(b@ref) == 0 and forward<3, i32>(a@ref) == 1 and forward<2, i32>(b@ref) == 0 else => $abort(\"selection\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 8.13.1, 8.13.3: closed compound arguments (Tuple, fixed array) form distinct selection keys.
    [Fact]
    public void CompoundArgumentsSelectTheirSpecializations()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationCompound",
            Ordinary + "specialize func weight<(i32, bool)>(value: ref/(i32, bool)) -> i32 => 2\nspecialize func weight<[2 of i32]>(value: ref/[2 of i32]) -> i32 => 3\nlet pair = (1, true)\nlet array: [2 of i32] = [1, 2]\nlet n: i32 = 0\nrequire weight<(i32, bool)>(pair@ref) == 2 and weight<[2 of i32]>(array@ref) == 3 and weight<i32>(n@ref) == 1 else => $abort(\"weight\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 8.13.3: function references obey the same choice: an explicit Item, an Item selected by its expected signature and an Item
    // formed in a generic body run the specialization their key selects, and an Item whose key selects none runs the original.
    [Fact]
    public void FunctionItemsSelectTheSpecialization()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationFunctionItem",
            Ordinary + "specialize func weight<i32>(value: ref/i32) -> i32 => 2\nfunc relay<T>(value: ref/T) -> i32\n    let item = weight<T>\n    return item(value)\nlet n: i32 = 4\nlet flag = true\nlet f = weight<i32>\nlet g: (ref/i32) -> i32 = weight\nlet h = weight<bool>\nrequire f(n@ref) == 2 and g(n@ref) == 2 and relay<i32>(n@ref) == 2 and h(flag@ref) == 1 and relay<bool>(flag@ref) == 1 else => $abort(\"item\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 8.13.2: the original's generic Constraints are inherited; the closed arguments must satisfy them.
    private const string Constrained = "func twice<T>(value: T) -> T\n    T is Copy\n    return value\n";

    [Fact]
    public void ConstrainedOriginalsAcceptSatisfyingSpecializations()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationConstrained",
            Constrained + "specialize func twice<i32>(value: i32) -> i32 => value + value\nrequire twice<i32>(4) == 8 and twice<bool>(true) == true else => $abort(\"twice\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    [Fact]
    public void RejectsSpecializationsThatViolateInheritedConstraints()
    {
        var c = MinimalEmissionTest.Analyze("struct Token\n    drop => ()\n" + Constrained + "specialize func twice<Token>(value: Token) -> Token => value@move");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == Kimi.DiagnosticCode.UnsatisfiedConstraint_Kd);
    }

    // SPEC 8.13.1: an instance method's specialization restates the receiver at the original's position.
    private const string Receiver = "struct Scale\n    var unit: i32 = 1\n    public func weight<U>(self: ref/Self, other: ref/U) -> i32 => self.unit\n";

    [Fact]
    public void ReceiverSpecializationsSelectThroughMethodCalls()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationReceiver",
            Receiver + "    specialize func weight<i32>(self: ref/Self, other: ref/i32) -> i32 => self.unit + other\nfunc relay<U>(scale: ref/Scale, other: ref/U) -> i32 => scale.weight<U>(other)\nlet scale = Scale.init()\nlet n: i32 = 4\nlet flag = true\nrequire scale.weight<i32>(n@ref) == 5 and scale.weight<bool>(flag@ref) == 1 and relay<i32>(scale@ref, n@ref) == 5 else => $abort(\"weight\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    [Theory]
    [InlineData("    specialize func weight<i32>(self: uniq/Self, other: ref/i32) -> i32 => 2")]
    [InlineData("    specialize func weight<i32>(other: ref/i32) -> i32 => 2")]
    [InlineData("    specialize func weight<i32>(self: ref/Self, other: ref/i32) -> i64 => 2")]
    public void RejectsMismatchedReceiverContracts(string specialization)
    {
        var c = MinimalEmissionTest.Analyze(Receiver + specialization);
        Assert.False(c.Binding.Result.IsComplete);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
    }

    // SPEC 8.13.2: the header inherits the original's boundary and defaults; callers still use the original omission rules.
    private const string Defaults = "func find<T>(value: T, count: i32 = 1) -> i32 => count\n";

    [Fact]
    public void InheritsDefaultsWithoutRedeclaringThem()
    {
        var c = MinimalEmissionTest.Analyze(Defaults + "specialize func find<i32>(value: i32, count: i32) -> i32 => count + 1\nrequire find<i32>(10) == 2 and find<i32>(10, count: 5) == 6 and find<bool>(true) == 1 else => $abort(\"defaults\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.13.2: a redeclared default is the specialization check's IncompatibleContractImplementation_Kd. The parser owns a
    // redeclared modifier or `!` boundary (syntax corpus `specialization-access-modifier`, `specialization-argument-boundary`).
    [Fact]
    public void RejectsRedeclaredDefaults()
    {
        var c = MinimalEmissionTest.Analyze(Defaults + "specialize func find<i32>(value: i32, count: i32 = 1) -> i32 => count");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd);
    }

    // SPEC 8.13.2: written binder names are inherited from the original; the body serves every admitted binding.
    private const string Named = "func first<T>(values: ref{origin source}/[3 of T]) -> ref{source}/T => values[0]@ref/T\n";

    [Fact]
    public void InheritedBindersKeepTheOriginalContract()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationInheritedBinders",
            Named + "specialize func first<i32>(values: ref{source}/[3 of i32]) -> ref{source}/i32 => values[2]@ref/i32\nfunc forward<T>(values: ref{origin source}/[3 of T]) -> ref{source}/T => first<T>(values)\nlet a: [3 of i32] = [1, 2, 3]\nlet b: [3 of bool] = [true, false, false]\ndo\n    let local: [3 of i32] = [7, 8, 9]\n    require first<i32>(local@ref) == 9 else => $abort(\"local\")\nrequire first<i32>(a@ref) == 3 and forward<i32>(a@ref) == 3 and first<bool>(b@ref) == true else => $abort(\"first\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    [Fact]
    public void OmittedBinderNamesAreInheritedThroughTheirInputs()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationOmittedBinders",
            Named + "specialize func first<i32>(values: ref/[3 of i32]) -> ref/i32 => values[2]@ref/i32\nlet a: [3 of i32] = [1, 2, 3]\ndo\n    let local: [3 of i32] = [7, 8, 9]\n    require first<i32>(local@ref) == 9 else => $abort(\"local\")\nrequire first<i32>(a@ref) == 3 else => $abort(\"first\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    [Theory]
    [InlineData("specialize func first<i32>(values: ref{other}/[3 of i32]) -> ref{other}/i32 => values[2]@ref/i32")]
    [InlineData("specialize func first<i32>(values: ref{source}/[3 of i32]) -> ref{static}/i32 => values[2]@ref/i32")]
    [InlineData("specialize func first<i32>(values: ref{source}/[3 of i32]) -> ref{source}/i32 => values[2]@ref/i32\nspecialize func first<i32>(values: ref{source}/[3 of i32]) -> ref{source}/i32 => values[1]@ref/i32")]
    public void RejectsRenamedNarrowedOrDuplicateBinders(string specialization)
    {
        var c = MinimalEmissionTest.Analyze(Named + specialization);
        Assert.False(c.Binding.Result.IsComplete);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
    }

    [Theory]
    [InlineData("specialize func pick<2, i32>(values: ref/[3 of i32]) -> i32 => 1")]
    [InlineData("specialize func pick<i32, 3>(values: ref/[3 of i32]) -> i32 => 1")]
    [InlineData("specialize func pick<N, i32>(values: ref/[3 of i32]) -> i32 => 1")]
    [InlineData("specialize func pick<3, i32>(values: ref/[3 of i32]) -> i32 => 1\nspecialize func pick<3, i32>(values: ref/[3 of i32]) -> i32 => 2")]
    public void RejectsInvalidLengthSlots(string specialization)
    {
        var c = MinimalEmissionTest.Analyze(Lengths + specialization);
        Assert.False(c.Binding.Result.IsComplete);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
    }

    [Theory]
    [InlineData("specialize func weight<i32>(value: ref/i32) -> i32 => 2")]
    [InlineData("specialize func weight<i64>(value: ref/i64) -> i32 => 3")]
    [InlineData("specialize func weight<i32>(value as renamed: ref/i32) -> i32 => 2")]
    public void AcceptsClosedImplementation(string specialization)
    {
        var c = MinimalEmissionTest.Analyze(Ordinary + specialization + "\nfunc forward<T>(value: ref/T) -> i32 => weight<T>(value)\nlet value: i32 = 4\nlet result = forward<i32>(value@ref/i32)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("specialize func missing<i32>(value: ref/i32) -> i32 => 2")]
    [InlineData("specialize func weight<i32>(value: ref/i64) -> i32 => 2")]
    [InlineData("specialize func weight<i32>(value: ref/i32) -> i64 => 2")]
    [InlineData("specialize func weight<i32>(other: ref/i32) -> i32 => 2")]
    [InlineData("specialize func weight<i32, i64>(value: ref/i32) -> i32 => 2")]
    [InlineData("specialize func weight<T>(value: ref/T) -> i32 => 2")]
    [InlineData("specialize func weight<i32>(value: ref{static}/i32) -> i32 => 2")]
    [InlineData("specialize func weight<i32>(value: ref/i32) -> i32 => true")]
    [InlineData("specialize func weight<i32>(value: ref/i32) -> i32 => 2\nspecialize func weight<i32>(value: ref/i32) -> i32 => 3")]
    [InlineData("specialize func weight<i32>(value: ref/i32) -> i32\n    i32 is Copy\n    return 2")]
    public void RejectsInvalidImplementation(string specialization)
    {
        var c = MinimalEmissionTest.Analyze(Ordinary + specialization);
        Assert.False(c.Binding.Result.IsComplete);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
    }

    // SPEC 8.13.2, 23.1.2 (R7-E5 b2-else): a specialization inherits the original's Constraints and writes none, whatever the written one
    // says: that failure stands beside the Constraint's own, whose subject is no parameter (SPEC 8.2).
    [Fact]
    public void AWrittenConstraintIsReportedBesideItsOwnFailure()
        => Assert.Equal(
            "1*IncompatibleContractImplementation_Kd 1*InvalidConstraint_Kd",
            DiagnosticCorpus.RecordProfile(Ordinary + "specialize func weight<i32>(value: ref/i32) -> i32\n    i32 is Copy\n    return 2\npublic func main() => ()\n", "Application"));

    // SPEC 7.3, 8.13, 23.1.2 (R7-E5 b2-else): a specialization's receiver is judged from its parameters and its length argument from its value,
    // so a second `self` or a `self` that is no receiver has a record of its own at the function, beside the header's formation, which rests on
    // the length's record: two problems of one requirement at two keys, never a compiler defect. With a receiver the length's record is alone.
    [Theory]
    [InlineData("self: ref/Self, self: ref/Self", "1*DuplicateBinding_Kd 1*DuplicateExternalParameterName_Kd 2*InvalidTypeFormation_Kd")] // sp3b: the repeated name is its own (SPEC 9.1; R7-E5 a1)
    [InlineData("self: i32, v: [2 of i32]", "2*InvalidTypeFormation_Kd")] // sp4
    [InlineData("self: ref/Self, v: [2 of i32]", "1*InvalidTypeFormation_Kd")] // sp4v
    public void AReceiversFailureIsReportedBesideAFailedLength(string parameters, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("struct S\n    public init() => ()\n    public func f<length N>(self: ref/Self, v: [N of i32]) -> i32 => 1\n    specialize func f<(-1)>(" + parameters + ") -> i32 => 2\npublic func main() => ()\n", "Application"));

    // SPEC 8.13.2, 15.4.2 (PLAN G863): a Type argument's omitted Origin slots are the original's, each call's, and the restated
    // inputs and result inherit them: a ref, Slice and uniq slot, one nested in a Type argument, Tuple, array or Slice element, a
    // borrow layer's (outer, uniq, a pair's outer one, nested in a Type argument, Tuple, borrow target or restated input), a
    // related pair, one argument in several inputs or only in the result, a method original, a restated binder; Origins bound
    // inside a Function Type argument (and their meet) restrict nothing; an Origin-free argument meets `T is Owned`; outside a
    // header's Type arguments the limits below do not apply. In a restated callback (the callback rows) an omission where the original has
    // the Type parameter is the Type argument's, at any depth of its signatures, and any other one is the signature's own. Rows are named by G863's coverage table (row and program). The body
    // serves the call's slot (the Middle's C-331 rows, named by its labels): a result over the input (directly, through a call or a
    // generic call, in a method), a write through a uniq slot, one T's two inputs, a static value or a subslice in the result, a
    // Move; a raw layer states no Origin (PLAN G888: outer, in an enum or struct instance, a Tuple, an array, a raw layer or a
    // Function Type, over an aggregate whose slot is the call's, in a method original, in a Slice, through a projection, as a
    // pair's argument, under `T is Owned` (Z7: an Origin-free raw layer is Owned); a call writes any Origin). The Middle's rows
    // (G888 Tn, C-340): the valid twins of the rejected forms (a parameter beside it, nested, a Function Type input, the original's
    // binder, the `?` spelling, `T is Owned`, a raw layer's Type argument); a written Origin argument the bound Type does not use
    // (T52). From raw C C1b-2b a raw layer states no Origin (SPEC 5.7, S1-h44): R27 and T56, which stated one,
    // went with that rule.
    private const string Box = "struct Box {origin source}\n    public let value: ref{source}/i32\n    public init(value: ref{source}/i32) => self.value = value\nstruct W {origin source}\n    public let data: uniq{source}/i32\n    public init(data: uniq{source}/i32) => self.data = data\nstruct Wrap<T>\n    public let inner: T\n    public init(inner: T) => self.inner = inner@move\nfunc f<T>(x: ref/T) -> i32 => 0\n";

    [Theory]
    [InlineData("C1 v1", "specialize func f<Box>(x: ref/Box) -> i32 => 1")]
    [InlineData("C2 v2", "func g<T>(x: T) -> i32 => 0\nspecialize func g<Slice<u8>>(x: Slice<u8>) -> i32 => 1")]
    [InlineData("C3 v3", "func w<T>(d: uniq/T) -> i32 => 0\nspecialize func w<W>(d: uniq/W) -> i32 => 1")]
    [InlineData("C4 v5", "specialize func f<Wrap<Box>>(x: ref/Wrap<Box>) -> i32 => 1")]
    [InlineData("C4 r01", "specialize func f<Option<Box>>(x: ref/Option<Box>) -> i32 => 1")]
    [InlineData("C5 r02", "specialize func f<(Box, Box)>(x: ref/(Box, Box)) -> i32 => 1")]
    [InlineData("C6 n01", "specialize func f<[2 of Box]>(x: ref/[2 of Box]) -> i32 => 1")]
    [InlineData("C7 r09", "specialize func f<Slice<Box>>(x: ref/Slice<Box>) -> i32 => 1")]
    [InlineData("C8 r03", "struct Related {origin first, origin second}\n    first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\n    public init(left: ref{first}/i32, right: ref{second}/i32)\n        self.left = left\n        self.right = right\nspecialize func f<Related>(x: ref/Related) -> i32 => 1")]
    [InlineData("C9 r11", "func p<A, B>(x: ref/A, y: ref/B) -> i32 => 0\nspecialize func p<Box, i32>(x: ref/Box, y: ref/i32) -> i32 => 1")]
    [InlineData("C10 two", "func two<T>(x: ref/T, y: Option<T>) -> i32 => 0\nspecialize func two<Box>(x: ref/Box, y: Option<Box>) -> i32 => 1")]
    [InlineData("C10 v6", "func k<T>(x: Option<T>) -> i32 => 0\nspecialize func k<Box>(x: Option<Box>) -> i32 => 1\nfunc two<T>(x: ref/T, y: ref/T) -> i32 => 0\nspecialize func two<Box>(x: ref/Box, y: ref/Box) -> i32 => 1")]
    [InlineData("C10 r04b", "func pick<T>(x: Option<T>, y: Option<T>) -> Option<T> => x@move\nspecialize func pick<Box>(x: Option<Box>, y: Option<Box>) -> Option<Box> => y@move")]
    [InlineData("C11 v9", "func make<T>(x: i32) -> Option<T> => .None\nspecialize func make<Box>(x: i32) -> Option<Box> => .None")]
    [InlineData("C11 r10", "func mk<T>(n: i32) -> Option<T> => .None\nspecialize func mk<Option<W>>(n: i32) -> Option<Option<W>> => .None")]
    [InlineData("C12 v7", "struct Holder\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m<T>(self: ref/Self, x: ref/T) -> i32 => 0\n    specialize func m<Box>(self: ref/Self, x: ref/Box) -> i32 => 1")]
    [InlineData("C14 n10", "func first<T>(values: ref{origin source}/[3 of T]) -> i32 => 0\nspecialize func first<Box>(values: ref{source}/[3 of Box]) -> i32 => 1")]
    [InlineData("C19 v10", "func h<T>(x: T) -> i32 => 0\nspecialize func h<ref/i32>(x: ref/i32) -> i32 => 1")]
    [InlineData("C19 v13", "func h<T>(x: T) -> i32 => 0\nspecialize func h<uniq/i32>(x: uniq/i32) -> i32 => 1")]
    [InlineData("C19 v12", "func h<T>(x: T) -> i32 => 0\nspecialize func h<Wrap<ref/i32>>(x: Wrap<ref/i32>) -> i32 => 1")]
    [InlineData("C19 v14", "func h<T>(x: T) -> i32 => 0\nspecialize func h<(ref/i32, i32)>(x: (ref/i32, i32)) -> i32 => 1")]
    [InlineData("C19 v15", "func h<T>(x: T) -> i32 => 0\nspecialize func h<ref/(ref/i32)>(x: ref/(ref/i32)) -> i32 => 1")]
    [InlineData("C19 v16", "specialize func f<ref/i32>(x: ref/(ref/i32)) -> i32 => 1")]
    [InlineData("C19 v17", "func g<T>(x: Option<ref{origin a}/T>) -> i32 => 0\nspecialize func g<i32>(x: Option<ref/i32>) -> i32 => 1")]
    [InlineData("C19 r14", "func h<T>(x: T) -> i32 => 0\nspecialize func h<Option<ref/i32>>(x: Option<ref/i32>) -> i32 => 1")]
    [InlineData("C19 r15", "func p<s/T>(x: s/T) -> i32 => 0\nspecialize func p<ref/Box>(x: ref/Box) -> i32 => 1")]
    [InlineData("callback result", "func first<B>(f: (ref/i32) -> B, x: ref/i32) -> B => f(x)\nspecialize func first<ref/i32>(f: (ref/i32) -> ref/i32, x: ref/i32) -> ref/i32 => f(x)")]
    [InlineData("callback result Box", "func first<B>(f: (ref/i32) -> B, x: ref/i32) -> B => f(x)\nspecialize func first<Box>(f: (ref/i32) -> Box, x: ref/i32) -> Box => f(x)")]
    [InlineData("callback input", "func each<T>(a: T, y: ref/i32, f: (T) -> i32) -> i32 => f(a@move)\nspecialize func each<ref/i32>(a: ref/i32, y: ref/i32, f: (ref/i32) -> i32) -> i32 => f(a)")]
    [InlineData("callback no input", "func made<B>(f: () -> B) -> B => f()\nspecialize func made<ref/i32>(f: () -> ref/i32) -> ref/i32 => f()")]
    [InlineData("callback list", "func first<B>(fs: Array<(ref/i32) -> B>, x: ref/i32) -> B => fs[0](x)\nspecialize func first<ref/i32>(fs: Array<(ref/i32) -> ref/i32>, x: ref/i32) -> ref/i32 => fs[0](x)")]
    [InlineData("callback nested", "func deep<B>(f: (() -> B) -> B, g: () -> B) -> B => f(g@move)\nspecialize func deep<ref/i32>(f: (() -> ref/i32) -> ref/i32, g: () -> ref/i32) -> ref/i32 => f(g@move)")]
    [InlineData("callback own", "func apply<T>(x: T, f: (ref/i32) -> ref/i32, y: ref/i32) -> i32 => f(y)@follow\nspecialize func apply<ref/i32>(x: ref/i32, f: (ref/i32) -> ref/i32, y: ref/i32) -> i32 => f(x)@follow + f(y)@follow")]
    [InlineData("callback name", "func apply<T>(x: T, y: ref{origin a}/i32, f: () -> ref{a}/i32) -> T => x@move\nspecialize func apply<ref/i32>(x: ref/i32, y: ref/i32, f: () -> ref{a}/i32) -> ref/i32 => x")]
    [InlineData("C16 n04", "func size<T>() -> i32 => 0\nspecialize func size<(ref/i32) -> i32>() -> i32 => 1")]
    [InlineData("C16 n05", "func size<T>() -> i32 => 0\nspecialize func size<(ref/i32, ref/i32) -> ref/i32>() -> i32 => 1")]
    [InlineData("C16 r18", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<(i32) -> i32>(f: (i32) -> i32) -> i32 => 1")]
    [InlineData("C18 s25", "func o<T>(x: ref/T) -> i32\n    T is Owned\n    return 0\nspecialize func o<i32>(x: ref/i32) -> i32 => 1")]
    [InlineData("C21 s33", "func g(f: () -> ref/i32) -> i32 => 0")]
    [InlineData("C21 s34", "specialize func f<i32>(x: ref/i32) -> i32\n    var h: Option<() -> ref/i32> = .None\n    return 1")]
    [InlineData("C21 s35", "func apply<T>(f: Option<T>) -> i32 => 0\nlet n = apply<() -> ref/i32>(.None)")]
    [InlineData("a1 C-331", "func r<T>(x: ref/T) -> ref/i32 => r<T>(x)\nspecialize func r<Box>(x: ref/Box) -> ref/i32 => x.value")]
    [InlineData("a3 C-331", "func r<T>(x: ref/T) -> ref/i32 => r<T>(x)\nfunc pass(y: ref/i32) -> ref/i32 => y\nspecialize func r<Box>(x: ref/Box) -> ref/i32 => pass(x.value)")]
    [InlineData("a4 C-331", "func r<T>(x: ref/T) -> ref/i32 => r<T>(x)\nfunc idg<U>(y: U) -> U => y@move\nspecialize func r<Box>(x: ref/Box) -> ref/i32 => idg(x.value)")]
    [InlineData("m1 C-331", "struct Holder\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m<T>(self: ref/Self, x: ref/T) -> ref{x}/i32 => self.m<T>(x)\n    specialize func m<Box>(self: ref/Self, x: ref/Box) -> ref/i32 => x.value")]
    [InlineData("d1 C-331", "func w<T>(d: uniq/T) -> i32 => 0\nspecialize func w<W>(d: uniq/W) -> i32\n    d.data@follow = 7\n    return d.data@follow")]
    [InlineData("b1 C-331", "func two<T>(x: T, y: T) -> T => x@move\nspecialize func two<Box>(x: Box, y: Box) -> Box\n    var t = x@move\n    t = y@move\n    return t@move")]
    [InlineData("c1 C-331", "func make<T>(x: i32) -> Option<T> => .None\nfunc sref() -> ref/i32 => sref()\nspecialize func make<Box>(x: i32) -> Option<Box> => .Some(Box.init(sref()))")]
    [InlineData("s1 C-331", "func g2<T>(x: T) -> T => x@move\nspecialize func g2<Slice<u8>>(x: Slice<u8>) -> Slice<u8> => x[1..]")]
    [InlineData("mv2 C-331", "func k2<T>(x: T) -> i32 => 0\nspecialize func k2<W>(x: W) -> i32\n    var a = x@move\n    a.data@follow = 3\n    return a.data@follow")]
    [InlineData("k1 C-331", "func h<T>(x: T) -> i32 => 0\nspecialize func h<raw/i32>(x: raw/i32) -> i32 => 1")]
    [InlineData("G888 R5", "func h<T>(x: T) -> i32 => 0\nspecialize func h<Option<raw/i32>>(x: Option<raw/i32>) -> i32 => 1")]
    [InlineData("G888 R7", "func h<T>(x: T) -> i32 => 0\nspecialize func h<Wrap<raw/i32>>(x: Wrap<raw/i32>) -> i32 => 1")]
    [InlineData("G888 R9", "func h<T>(x: T) -> i32 => 0\nspecialize func h<(raw/i32, i32)>(x: (raw/i32, i32)) -> i32 => 1")]
    [InlineData("G888 R11", "func h<T>(x: T) -> i32 => 0\nspecialize func h<[2 of raw/i32]>(x: [2 of raw/i32]) -> i32 => 1")]
    [InlineData("G888 R13", "func h<T>(x: T) -> i32 => 0\nspecialize func h<raw/(raw/i32)>(x: raw/(raw/i32)) -> i32 => 1")]
    [InlineData("G888 R14", "func h<T>(x: T) -> i32 => 0\nspecialize func h<raw/Box>(x: raw/Box) -> i32 => 1")]
    [InlineData("G888 R20", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<() -> raw/i32>(f: () -> raw/i32) -> i32 => 1")]
    [InlineData("G888 R23", "struct Holder\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m<T>(self: ref/Self, x: T) -> i32 => 0\n    specialize func m<raw/i32>(self: ref/Self, x: raw/i32) -> i32 => 1")]
    [InlineData("G888 X2", "func h<T>(x: T) -> i32 => 0\nspecialize func h<Slice<raw/i32>>(x: Slice<raw/i32>) -> i32 => 1")]
    [InlineData("G888 X12", "contract Holds\n    associate Item\nstruct P\n    Self is Holds\n    associate Holds.Item is raw/i32\nfunc h<T>(x: T) -> i32 => 0\nspecialize func h<P.(Holds).Item>(x: P.(Holds).Item) -> i32 => 1")]
    [InlineData("G888 X14", "func p<s/T>(x: s/T) -> i32 => 0\nspecialize func p<raw/i32>(x: raw/i32) -> i32 => 1")]
    [InlineData("G888 Z7", "func o3<T>(x: ref/i32, z: T) -> i32\n    T is Owned\n    return 0\nspecialize func o3<raw/i32>(x: ref/i32, z: raw/i32) -> i32 => 1")]
    [InlineData("G888 T31", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<(raw/i32) -> i32>(f: (raw/i32) -> i32) -> i32 => 1")]
    [InlineData("G888 T32", "func first<T>(values: ref{origin source}/[3 of T]) -> i32 => 0\nspecialize func first<raw/i32>(values: ref{source}/[3 of raw/i32]) -> i32 => 1")]
    [InlineData("G888 T33", "func h3<T>(y: ref/i32, x: T) -> i32 => 0\nspecialize func h3<raw/i32>(y: ref/i32, x: raw/i32) -> i32 => 1")]
    [InlineData("G888 T34", "func h3<T>(y: ref/i32, x: T) -> i32 => 0\nspecialize func h3<Option<raw/i32>>(y: ref/i32, x: Option<raw/i32>) -> i32 => 1")]
    [InlineData("G888 T35", "func h<T>(x: T) -> i32 => 0\nspecialize func h<raw/i32?>(x: raw/i32?) -> i32 => 1")]
    [InlineData("G888 T36", "func o<T>(x: T) -> i32\n    T is Owned\n    return 0\nspecialize func o<raw/i32>(x: raw/i32) -> i32 => 1")]
    [InlineData("G888 T37", "func h<T>(x: T) -> i32 => 0\nspecialize func h<raw/Wrap<raw/i32>>(x: raw/Wrap<raw/i32>) -> i32 => 1")]
    [InlineData("G888 T52", "contract Holds2\n    associate Item{origin o}\nstruct P2\n    Self is Holds2\n    associate Holds2.Item{_} is raw/i32\nfunc h<T>(x: T) -> i32 => 0\nspecialize func h<P2.(Holds2).Item{static}>(x: P2.(Holds2).Item{static}) -> i32 => 1")]
    [InlineData("G3420 input", "func with<T>(t: T, g: (ref/i32) -> i32) -> i32 => 0\nspecialize func with<i32>(t: i32, g: (ref/i32) -> i32) -> i32 => 1")]
    [InlineData("G3420 result", "func give<T>(t: T) -> (ref/i32) -> i32 => give<T>(t@move)\nspecialize func give<i32>(t: i32) -> (ref/i32) -> i32 => func [] (x: ref/i32) -> i32 => x@follow")]
    public void ArgumentOriginsAreInheritedFromTheOriginal(string row, string specialization)
    {
        var c = MinimalEmissionTest.Analyze(Box + specialization + "\n()");
        Assert.True(c.Binding.Result.IsComplete, row + ": " + MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, row + ": " + MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.13.3: the key excludes Origins, so the specialization runs for a local Box and W, at a direct call and after substitution.
    [Fact]
    public void InheritedArgumentOriginsSelectTheSpecialization()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationInheritedArgumentOrigins",
            Box + "specialize func f<Box>(x: ref/Box) -> i32 => 1\nfunc relay<T>(x: ref/T) -> i32 => f(x)\nfunc w<T>(d: uniq/T) -> i32 => 0\nspecialize func w<W>(d: uniq/W) -> i32 => 1\nfunc local() -> i32\n    let n = 5\n    let b = Box.init(n)\n    var m = 6\n    var u = W.init(m@uniq)\n    return f(b) + relay(b) * 10 + w(u@uniq) * 100\nrequire local() == 111 else => $abort(\"the generic body ran\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 8.13.3 (coverage C22 r16): an `Option<Box>` argument's specialization runs for a Box of a parameter's Origin, directly and
    // forwarded.
    [Fact]
    public void InheritedArgumentOriginsSelectAtAParameterOrigin()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationInheritedOptionArgumentOrigins",
            Box + "specialize func f<Option<Box>>(x: ref/Option<Box>) -> i32 => 1\nfunc fwd<T>(x: ref/T) -> i32 => f(x)\nfunc local(r: ref/i32) -> i32\n    let o: Option<Box> = .Some(Box.init(r))\n    return f(o@ref) + fwd(o@ref) * 10\nlet n: i32 = 3\nrequire local(n@ref) == 11 else => $abort(\"the generic body ran\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    // SPEC 8.13.1-8.13.3: the header writes no Origin of the inherited contract: a Type argument's slot written static, as a
    // parameter's Origin, as the original's or an added binder, inside a nested argument, a Tuple element or a pair's outer layer,
    // in a method original, and a restated input's slot written static restrict the bindings the original admits (the second of two
    // one-key specializations included); so do C-331's: `static` over a direct input, a parameter's Origin in a method original, a
    // fresh binder in a restated input's inner or outer layer, a parameter's Origin inside a Function Type argument. An
    // Origin-carrying argument still meets the target search, the inherited Constraints (q1i: q1n's Origin-free control) and the one
    // key. The review's rows (G888 Xn): a borrow's at a Function Type input (X19: any variance); the Origin-free twin X24 under a
    // refuted inherited Constraint, and at a fixed array, undecided until PLAN G715 (b) (the Constraint's record). Each row lists its
    // records' nodes in source order. From raw C C1b-2b a raw layer states no Origin (SPEC 5.7, S1-h44): PLAN G888's
    // rows stating a raw layer's Origin went with that rule (each such layer is one InvalidOriginBinding_Kd,
    // ARawLayerStatesOnlyTheOwningMark); R16 states a pointee's slot. A restated callback (the callback rows): another Origin written where
    // the Type argument's stands, and the signature's own omission where the original writes `static` or a name.
    [Theory]
    [InlineData("C1 i2", "specialize func f<Box{static}>(x: ref/Box) -> i32 => 1", "specialize func f<Box{static}>(x: ref/Box) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C4 r13", "specialize func f<Option<Box{static}>>(x: ref/Option<Box>) -> i32 => 1", "specialize func f<Option<Box{static}>>(x: ref/Option<Box>) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C5 s36", "specialize func f<(Box{static}, i32)>(x: ref/(Box, i32)) -> i32 => 1", "specialize func f<(Box{static}, i32)>(x: ref/(Box, i32)) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C12 n03", "struct Holder\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m<T>(self: ref/Self, x: ref/T) -> i32 => 0\n    specialize func m<Box{static}>(self: ref/Self, x: ref/Box) -> i32 => 1", "specialize func m<Box{static}>(self: ref/Self, x: ref/Box) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C13 i3", "specialize func f<Box>(x: ref/i32) -> i32 => 1", "specialize func f<Box>(x: ref/i32) -> i32 => 1", Kimi.DiagnosticCode.SpecializationInputMismatch_Kd)]
    [InlineData("C14 r12", "specialize func f<Box{x}>(x: ref/Box) -> i32 => 1", "specialize func f<Box{x}>(x: ref/Box) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C14 n09", "func first<T>(values: ref{origin source}/[3 of T]) -> i32 => 0\nspecialize func first<Box{source}>(values: ref{source}/[3 of Box]) -> i32 => 1", "specialize func first<Box{source}>(values: ref{source}/[3 of Box]) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C14 n02", "func p<s/T>(x: s/T) -> i32 => 0\nspecialize func p<ref{static}/Box>(x: ref/Box) -> i32 => 1", "specialize func p<ref{static}/Box>(x: ref/Box) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C14 i1", "specialize func f<Box{source}>(x: ref/Box{source}) -> i32 => 1", "source|source", Kimi.DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("C15 i7", "specialize func f<Box>(x: ref/Box{static}) -> i32 => 1", "specialize func f<Box>(x: ref/Box{static}) -> i32 => 1", Kimi.DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("C16 s27", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<(ref/i32) -> ref{static}/i32>(f: (ref/i32) -> ref{static}/i32) -> i32 => 1", "specialize func apply<(ref/i32) -> ref{static}/i32>(f: (ref/i32) -> ref{static}/i32) -> i32 => 1", Kimi.DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("C18 n08", "func c<T>(x: ref/T) -> i32\n    T is Copy\n    return 0\nspecialize func c<W>(x: ref/W) -> i32 => 1", "specialize func c<W>(x: ref/W) -> i32 => 1", Kimi.DiagnosticCode.UnsatisfiedConstraint_Kd)]
    [InlineData("q1i C-331", "contract Marker\nfunc tr<T>(x: ref/T) -> i32\n    T is Marker\n    return 0\nspecialize func tr<i32>(x: ref/i32) -> i32 => 1", "specialize func tr<i32>(x: ref/i32) -> i32 => 1", Kimi.DiagnosticCode.UnsatisfiedConstraint_Kd)]
    [InlineData("a2s C-331", "func g<T>(x: T) -> ref/i32 => g(x@move)\nspecialize func g<Box{static}>(x: Box) -> ref/i32 => x.value", "specialize func g<Box{static}>(x: Box) -> ref/i32 => x.value", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("m2 C-331", "struct Holder\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m<T>(self: ref/Self, x: ref/T) -> ref{x}/i32 => self.m<T>(x)\n    specialize func m<Box{x}>(self: ref/Self, x: ref/Box) -> ref/i32 => x.value", "specialize func m<Box{x}>(self: ref/Self, x: ref/Box) -> ref/i32 => x.value", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("w1 C-331", "specialize func f<Box>(x: ref/Box{q}) -> i32 => 1", "q", Kimi.DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("w2 C-331", "specialize func f<Box>(x: ref{q}/Box) -> i32 => 1", "q", Kimi.DiagnosticCode.MissingOriginBinding_Kd)]
    [InlineData("w6 C-331", "func apply2<T>(x: ref/i32, f: T) -> i32 => 0\nspecialize func apply2<() -> ref{x}/i32>(x: ref/i32, f: () -> ref{x}/i32) -> i32 => 1", "specialize func apply2<() -> ref{x}/i32>(x: ref/i32, f: () -> ref{x}/i32) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C23 i4", "specialize func f<Box>(x: ref/Box) -> i32 => 1\nspecialize func f<Box{static}>(x: ref/Box) -> i32 => 2", "specialize func f<Box{static}>(x: ref/Box) -> i32 => 2", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("C23 i6", "specialize func f<Box>(x: ref/Box) -> i32 => 1\nspecialize func f<Box>(x: ref/Box) -> i32 => 2", "specialize func f<Box>(x: ref/Box) -> i32 => 2", Kimi.DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("G888 R16", "func h<T>(x: T) -> i32 => 0\nspecialize func h<raw/Box{static}>(x: raw/Box{static}) -> i32 => 1", "specialize func h<raw/Box{static}>(x: raw/Box{static}) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("G888 X24", "contract Marker\nfunc tr<T>(x: T) -> i32\n    T is Marker\n    return 0\nspecialize func tr<raw/i32>(x: raw/i32) -> i32 => 1", "specialize func tr<raw/i32>(x: raw/i32) -> i32 => 1", Kimi.DiagnosticCode.UnsatisfiedConstraint_Kd)]
    [InlineData("G888 X24 array", "contract Marker\nfunc tr<T>(x: T) -> i32\n    T is Marker\n    return 0\nspecialize func tr<[2 of i32]>(x: [2 of i32]) -> i32 => 1", "specialize func tr<[2 of i32]>(x: [2 of i32]) -> i32 => 1", Kimi.DiagnosticCode.UnsatisfiedConstraint_Kd)]
    [InlineData("G888 X19", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<(ref{static}/i32) -> i32>(f: (ref{static}/i32) -> i32) -> i32 => 1", "specialize func apply<(ref{static}/i32) -> i32>(f: (ref{static}/i32) -> i32) -> i32 => 1", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("G3420 input", "func with<T>(t: T, g: (ref/i32) -> i32) -> i32 => 0\nspecialize func with<i32>(t: i32, g: (ref{static}/i32) -> i32) -> i32 => 1", "specialize func with<i32>(t: i32, g: (ref{static}/i32) -> i32) -> i32 => 1", Kimi.DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("G3420 T", "func mk<T>(x: T) -> T => x@move\nspecialize func mk<(ref/i32) -> ref/i32>(x: (ref/i32) -> ref/i32) -> (ref/i32) -> ref/i32 => x@move", "specialize func mk<(ref/i32) -> ref/i32>(x: (ref/i32) -> ref/i32) -> (ref/i32) -> ref/i32 => x@move", Kimi.DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("callback written", "func first<B>(f: (ref/i32) -> B, x: ref/i32) -> B => f(x)\nspecialize func first<ref/i32>(f: (ref/i32) -> ref{static}/i32, x: ref/i32) -> ref/i32 => f(x)", "specialize func first<ref/i32>(f: (ref/i32) -> ref{static}/i32, x: ref/i32) -> ref/i32 => f(x)", Kimi.DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("callback own static", "func apply<T>(x: T, y: ref{origin a}/i32, f: (ref/i32) -> ref{static}/i32) -> T => x@move\nspecialize func apply<ref/i32>(x: ref/i32, y: ref/i32, f: (ref/i32) -> ref/i32) -> ref/i32 => x", "specialize func apply<ref/i32>(x: ref/i32, y: ref/i32, f: (ref/i32) -> ref/i32) -> ref/i32 => x", Kimi.DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("callback own name", "func apply<T>(x: T, y: ref{origin a}/i32, f: () -> ref{a}/i32) -> T => x@move\nspecialize func apply<ref/i32>(x: ref/i32, y: ref/i32, f: () -> ref/i32) -> ref/i32 => x", "specialize func apply<ref/i32>(x: ref/i32, y: ref/i32, f: () -> ref/i32) -> ref/i32 => x", Kimi.DiagnosticCode.UnprovenOriginContract_Kd)]
    public void RejectsWrittenArgumentOrigins(string row, string specialization, string located, Kimi.DiagnosticCode code)
        => AssertRecords(row, specialization, located.Split('|').Select(x => (x, code)));

    // SPEC 8.13.2, 15.4.2 (PLAN G863): an omitted Origin of T's binding that no row completes yet is one located Unsupported_Kd per
    // occurrence, and the header rests on it: a Function Type result that no input of its own gives (a borrow, an aggregate, nested
    // in an Option or a Function Type's input; C-331's h1, whose body would read it as `static`), and an undecided inherited
    // Constraint over the header's universal Origins (`T is Owned`; `T is Marker` that Box does not meet, C-331's q1n, G863's
    // remainder (b)). PLAN G888: an undecided Constraint over a header's written parameter Origins, a meet (X8) as its atom (X27),
    // is the limit too (G863's remainder (b): the header's own restriction is not reported beside it).
    [Theory]
    [InlineData("C20 r08", "func apply<T>(f: ref/T) -> i32 => 0\nspecialize func apply<() -> ref/i32>(f: ref/(() -> ref/i32)) -> i32 => 1", "ref/i32")]
    [InlineData("C20 r20", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<() -> ref/i32>(f: () -> ref/i32) -> i32 => 1", "ref/i32")]
    [InlineData("C20 s23", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<() -> Box>(f: () -> Box) -> i32 => 1", "Box")]
    [InlineData("C20 s24", "func apply<T>(f: ref/T) -> i32 => 0\nspecialize func apply<Option<() -> ref/i32>>(f: ref/Option<() -> ref/i32>) -> i32 => 1", "ref/i32")]
    [InlineData("C20 s32", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<(() -> ref/i32) -> i32>(f: (() -> ref/i32) -> i32) -> i32 => 1", "ref/i32")]
    [InlineData("C18 r06", "func o<T>(x: ref/T) -> i32\n    T is Owned\n    return 0\nspecialize func o<Box>(x: ref/Box) -> i32 => 1", "specialize func o<Box>(x: ref/Box) -> i32 => 1")]
    [InlineData("h1 C-331", "func apply<T>(f: T) -> Option<ref/i32> => .None\nspecialize func apply<() -> ref/i32>(f: () -> ref/i32) -> Option<ref/i32> => .Some(f())", "ref/i32")]
    [InlineData("G888 X8", "func o2<T>(x: ref/i32, y: ref/i32, z: T) -> i32\n    T is Owned\n    return 0\nspecialize func o2<ref{x and y}/i32>(x: ref/i32, y: ref/i32, z: ref{x and y}/i32) -> i32 => 1", "specialize func o2<ref{x and y}/i32>(x: ref/i32, y: ref/i32, z: ref{x and y}/i32) -> i32 => 1")]
    [InlineData("G888 X27", "func o2<T>(x: ref/i32, y: ref/i32, z: T) -> i32\n    T is Owned\n    return 0\nspecialize func o2<ref{x}/i32>(x: ref/i32, y: ref/i32, z: ref{x}/i32) -> i32 => 1", "specialize func o2<ref{x}/i32>(x: ref/i32, y: ref/i32, z: ref{x}/i32) -> i32 => 1")]
    public void UncompletedArgumentOriginsAreALocatedLimit(string row, string specialization, string located)
        => AssertRecords(row, specialization, located.Split('|').Select(x => (x, Kimi.DiagnosticCode.Unsupported_Kd)));

    // SPEC 23.1.2 (PLAN G863): independent records of one header, each at its node, in source order: the header's restriction alone, a
    // slot written `{static}` being valid (C3 i5); no target (C19 i8); a callback's omission that is the Type argument's,
    // in the body (the callback rows); the Function Type
    // result's limit beside the restated result's pre-existing missing Origin (C20 v18, G863's remainder (c)); a local borrow as the
    // call's Origin in the body (C10 r05; Binding records it once, the CLI's report shows it twice as for its ordinary twin: G56's row).
    // SPEC 8.13.2, 15.6 (C-331): a body that reads the call's slot as `static` (directly, through a generic call, nested, a Slice's
    // element), as `self`'s, a parameter's or another argument's Origin gets its direct twin's record. SPEC 8.13.2 (O-947 (A)): A5's bound
    // gives its own record beside it (SPEC 23.1.2): the located limit where the key argument has an argument of its own (e2, s2; e1, nested
    // under a borrow, which its twin accepts, has that limit alone: O-956 (A)) or the value comes from a call (c2), and the Language error
    // where an input is given whole to a result that the original, its slots abstract, keeps nothing of it in (b2). SPEC 5.7, 15.3.2 (G888
    // R18): `self` on a raw layer of a Type argument is an error at each layer, in the argument and the restated input; the
    // header's closedness verdict rests on the failed argument (SPEC 23.1.2), as T50's.
    // SPEC 5.7 (G888 T50): a raw layer takes no braces, so a meet is invalid at each layer that writes it.
    [Theory]
    [InlineData("q1n C-331", "contract Marker\nfunc tr<T>(x: ref/T) -> i32\n    T is Marker\n    return 0\nspecialize func tr<Box>(x: ref/Box) -> i32 => 1", "UnsatisfiedConstraint_Kd: specialize func tr<Box>(x: ref/Box) -> i32 => 1")] // O-344 (a): Box declares no Marker, Refuted whatever its uncompleted Origins
    [InlineData("C3 i5", "func w<T>(d: uniq/T) -> i32 => 0\nspecialize func w<W{static}>(d: uniq/W) -> i32 => 1", "IncompatibleContractImplementation_Kd: specialize func w<W{static}>(d: uniq/W) -> i32 => 1")]
    [InlineData("C19 i8", "specialize func missing<i32>(x: Option<ref/i32>) -> i32 => 1", "MissingSpecializationTarget_Kd: specialize func missing<i32>(x: Option<ref/i32>) -> i32 => 1")]
    [InlineData("C20 v18", "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<() -> uniq/i32>(f: () -> uniq/i32) -> i32 => 1", "Unsupported_Kd: uniq/i32|MissingOriginBinding_Kd: uniq/i32")]
    [InlineData("C10 r05", "func make<T>(x: i32) -> Option<T> => .None\nspecialize func make<Box>(x: i32) -> Option<Box>\n    let n: i32 = 1\n    return .Some(Box.init(n@ref))", "ComparisonLoanConflict_Kd: let n: i32 = 1|UnsatisfiedOriginRelation_Kd: Box.init(n@ref)")]
    [InlineData("callback input y", "func each<T>(a: T, y: ref/i32, f: (T) -> i32) -> i32 => f(a@move)\nspecialize func each<ref/i32>(a: ref/i32, y: ref/i32, f: (ref/i32) -> i32) -> i32 => f(y)", "UnprovenOriginRelation_Kd: y")]
    [InlineData("callback no input static", "func made<B>(f: () -> B, x: B) -> ref{static}/i32 => made(f@move, x@move)\nspecialize func made<ref/i32>(f: () -> ref/i32, x: ref/i32) -> ref{static}/i32 => f()", "UnprovenOriginRelation_Kd: f()")]
    [InlineData("a2 C-331", "func g<T>(x: T) -> ref/i32 => g(x@move)\nspecialize func g<Box>(x: Box) -> ref/i32 => x.value", "UnprovenOriginRelation_Kd: x.value")]
    [InlineData("a5 C-331", "func g<T>(x: T) -> ref/i32 => g(x@move)\nfunc idg<U>(y: U) -> U => y@move\nspecialize func g<Box>(x: Box) -> ref/i32 => idg(x.value)", "UnprovenOriginRelation_Kd: idg(x.value)")]
    [InlineData("e1 C-331", "func r<T>(x: ref/T) -> ref/i32 => r<T>(x)\nspecialize func r<Wrap<Box>>(x: ref/Wrap<Box>) -> ref/i32 => x.inner.value", "Unsupported_Kd: x.inner.value")]
    [InlineData("e2 C-331", "func g<T>(x: T) -> ref/i32 => g(x@move)\nspecialize func g<Wrap<Box>>(x: Wrap<Box>) -> ref/i32 => x.inner.value", "UnprovenOriginRelation_Kd: x.inner.value|Unsupported_Kd: x.inner.value")]
    [InlineData("s2 C-331", "func g3<T>(x: T) -> Option<ref/u8> => .None\nspecialize func g3<Slice<u8>>(x: Slice<u8>) -> Option<ref/u8> => x.tryGet(0)", "UnprovenOriginRelation_Kd: x.tryGet(0)|Unsupported_Kd: x.tryGet(0)")]
    [InlineData("m3 C-331", "struct Holder\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m2<T>(self: ref/Self, x: T) -> ref/i32 => self.m2(x@move)\n    specialize func m2<Box>(self: ref/Self, x: Box) -> ref/i32 => x.value", "UnprovenOriginRelation_Kd: x.value")]
    [InlineData("c2 C-331", "func mk2<T>(x: ref/i32) -> Option<T> => .None\nspecialize func mk2<Box>(x: ref/i32) -> Option<Box> => .Some(Box.init(x))", "Unsupported_Kd: .Some(Box.init(x))|UnprovenOriginRelation_Kd: Box.init(x)")]
    [InlineData("b2 C-331", "func two2<A, B>(x: A, y: B) -> A => x@move\nspecialize func two2<Box, Box>(x: Box, y: Box) -> Box => y@move", "UnprovenOriginRelation_Kd: y@move|IncompatibleContractImplementation_Kd: y")]
    [InlineData("G888 R18", "func h<T>(x: T) -> i32 => 0\nspecialize func h<raw{own}/i32>(x: raw{own}/i32) -> i32 => 1", "InvalidOriginBinding_Kd: raw{own}/i32|InvalidOriginBinding_Kd: raw{own}/i32")]
    [InlineData("G888 T50", "func h4<T>(y: ref/i32, z: ref/i32, x: T) -> i32 => 0\nspecialize func h4<raw{y and z}/i32>(y: ref/i32, z: ref/i32, x: raw{y and z}/i32) -> i32 => 1", "InvalidOriginBinding_Kd: raw{y and z}/i32|InvalidOriginBinding_Kd: raw{y and z}/i32")]
    public void ReportsEveryIndependentHeaderRecord(string row, string specialization, string records)
        => AssertRecords(row, specialization, records.Split('|').Select(x => (x[(x.IndexOf(": ", StringComparison.Ordinal) + 2)..], Enum.Parse<Kimi.DiagnosticCode>(x[..x.IndexOf(": ", StringComparison.Ordinal)]))));

    // SPEC 23.1.2 (rule W, DECISIONS R7-M61; R7-E5 c2-con-3b): a header verdict over a failed part (a failed Type argument or restated
    // input, its placement Error) rests on that part with no failure of its own: the specialization is Invalid with no failure and has
    // no record, derived or published; the part's record is the one, and the body's own record stays (r20-body).
    [Theory]
    [InlineData("C20 r20", Box + "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<() -> ref/i32>(f: () -> ref/i32) -> i32 => 1\n()", "Unsupported_Kd: ref/i32")]
    [InlineData("C20 r08", Box + "func apply<T>(f: ref/T) -> i32 => 0\nspecialize func apply<() -> ref/i32>(f: ref/(() -> ref/i32)) -> i32 => 1\n()", "Unsupported_Kd: ref/i32")]
    [InlineData("r20-body", Box + "func apply<T>(f: T) -> i32 => 0\nspecialize func apply<() -> ref/i32>(f: () -> ref/i32) -> i32 => missing\n()", "Unsupported_Kd: ref/i32|UnresolvedBinding_Kd: missing")]
    [InlineData("W3 input", FailedPath + "specialize func g<i32>(x: S.(Outer<Missing>.C).X) -> i32 => 2\n()", "UnresolvedBinding_Kd: Missing")]
    [InlineData("W3 argument", FailedPath + "specialize func g<S.(Outer<Missing>.C).X>(x: ref/i32) -> i32 => 2\n()", "UnresolvedBinding_Kd: Missing")]
    [InlineData("W3 name", FailedPath + "specialize func g<i32>(x: Missing) -> i32 => 2\n()", "UnresolvedBinding_Kd: Missing")]
    [InlineData("pick", "public func main()\n    func pick<A>(a: ref/A) -> i32 => 0\n    specialize func pick<i32>(a: ref/i32) -> i32 => 1\n    Console.writeLine(\"a\")\n", "")]
    public void AHeaderOverAFailedPartRestsOnItWithoutARecord(string row, string source, string records)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var specialization = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.FunctionKoto>().Single(static x => x.IsSpecialization);
        Assert.Equal((Kimi.Compiler.BindingState.Invalid, Kimi.Diagnostics.BindingRequirement.None), (specialization.StateOf(), specialization.FailureOf()));
        Assert.DoesNotContain(c.Binding.Issues.Concat(c.Binding.DerivedIssues), x => ReferenceEquals(x.Node, specialization));
        Assert.Equal((row, records), (row, string.Join('|', MirTargetSide.MirSide(c).OrderBy(static x => x.Node.Span.Start).Select(static x => $"{x.Code}: {x.Node}"))));
    }

    // SPEC 15.6, 15.1.3 (C-331): A5 judges a body's Loans and Moves over the call's slot as its direct twin's: two live exclusive
    // reborrows through a uniq slot, a second Move of an argument.
    [Theory]
    [InlineData("d2 C-331", "func w<T>(d: uniq/T) -> i32 => 0\nspecialize func w<W>(d: uniq/W) -> i32\n    let a = d.data@follow@uniq\n    let b = d.data@follow@uniq\n    a@follow = 1\n    b@follow = 2\n    return 0", "ComparisonLoanConflict_Kd d.data@follow@uniq")]
    [InlineData("mv1 C-331", "func k2<T>(x: T) -> i32 => 0\nspecialize func k2<W>(x: W) -> i32\n    let a = x@move\n    let b = x@move\n    return 0", "MovedPlace_Kd x")]
    public void AnalysisJudgesTheSlotInTheBody(string row, string specialization, string problems)
    {
        var c = MinimalEmissionTest.Analyze(Box + specialization + "\n()");
        Assert.True(c.Binding.Result.IsComplete, row + ": " + MinimalEmissionTest.Describe(c));
        Assert.Equal(problems, MinimalEmissionTest.Problems(c));
    }

    // SPEC 8.13.1-8.13.3, 15.2.3 (R8-W2 b2-1's coverage S2, Text.writer's form in user code): a group member with a Constraint,
    // specialized at an unqualified user Type whose Origin slot requires uniq, binds and runs for a local Lw, directly and after
    // substitution (s3); the argument written `{static}` restricts the original's bindings and cannot supply uniq, two
    // independent records, and the restated parameter's record rests on the argument's (s3x, its records' nodes in source order).
    private const string GroupWriter = "struct Lw {origin source}\n    Self is BufferWriter\n    let data: uniq{source}/i32\n    public init(data: uniq{source}/i32) => self.data = data\n    public func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull> => .Err(BufferFull.init())\ngroup G\n    public func w<W>(d: uniq/W) -> i32\n        W is BufferWriter\n        return 0\n";

    [Fact]
    public void AGroupMembersUniqSlotArgumentSelectsTheSpecialization()
        => ScalarEmissionTest.EmitFixture(
            "SpecializationGroupUniqArgument",
            GroupWriter + "    specialize func w<Lw>(d: uniq/Lw) -> i32 => 1\nfunc relay<W>(d: uniq/W) -> i32\n    W is BufferWriter\n    return G.w(d)\nfunc local() -> i32\n    var m = 6\n    var u = Lw.init(m@uniq)\n    return G.w(u@uniq) * 10 + relay(u@uniq)\nrequire local() == 11 else => $abort(\"the generic body ran\")\nConsole.writeLine(\"ok\")",
            "ok\n");

    [Fact]
    public void AGroupMembersArgumentWrittenStaticIsTheHeadersRestriction()
    {
        var c = MinimalEmissionTest.Analyze(GroupWriter + "    specialize func w<Lw{static}>(d: uniq/Lw) -> i32 => 1\n()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(
            [(Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd, "specialize func w<Lw{static}>(d: uniq/Lw) -> i32 => 1")],
            c.Binding.Issues.Select(x => (x.Code, x.Node.ToString())));
    }

    // SPEC 8.13.2, 8.2.3: a callback restated with its Origins omitted is the original's; one that fixes an Origin is another Function Type.
    [Theory]
    [InlineData("v", OriginRedesignTest.TokenStruct + "func visit<T>(value: ref/T, on: (Option<T>, Token) -> ()) => ()\nspecialize func visit<i32>(value: ref/i32, on: (Option<i32>, Token) -> ()) => ()\nfunc go(n: ref/i32) => visit<i32>(n, func [] (v, t) => ())\n", "")]
    [InlineData("i", OriginRedesignTest.TokenStruct + "func visit<T>(value: ref/T, on: (Token) -> ()) => ()\nspecialize func visit<i32>(value: ref/i32, on: (Token{static}) -> ()) => ()\n", "UnprovenOriginContract_Kd: specialize func visit<i32>(value: ref/i32, on: (Token{static}) -> ()) => ()")]
    public void ACallbackIsRestatedByWhatItQuantifies(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    // SPEC 8.13.3: specializations never enter the candidate set; an invalid one does not fail calls to the original.
    [Fact]
    public void InvalidSpecializationDoesNotCascadeIntoCalls()
    {
        var c = MinimalEmissionTest.Analyze(Ordinary + "specialize func weight<i32>(other: ref/i32) -> i32 => 2\nfunc forward<T>(value: ref/T) -> i32 => weight<T>(value)\nlet value: i32 = 4\nlet result = weight<i32>(value@ref) + forward<i32>(value@ref)");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.All(c.Binding.Issues, x => Assert.Equal(Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd, x.Code));
    }

    // SPEC 8.13.3: a call that no candidate fits counts the original alone; its specialization is no candidate.
    [Fact]
    public void ASpecializationIsNoCandidateOfAFailedCall()
    {
        var c = MinimalEmissionTest.Analyze(Ordinary + "specialize func weight<i32>(value: ref/i32) -> i32 => 2\nlet n = weight(1, 2)");
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal(nameof(Kimi.DiagnosticCode.NoApplicableOverload_Kd), error.Code);
        Assert.Equal("none of 1 candidates applies", error.Label);
    }

    // SPEC 8.13.1: diagnostics distinguish no target, an input-structure mismatch, multiple targets and a contract mismatch.
    [Theory]
    [InlineData("specialize func missing<i32>(value: ref/i32) -> i32 => 2", Kimi.DiagnosticCode.MissingSpecializationTarget_Kd)]
    [InlineData("specialize func weight<i32, i64>(value: ref/i32) -> i32 => 2", Kimi.DiagnosticCode.MissingSpecializationTarget_Kd)]
    [InlineData("specialize func weight<i32>(value: ref/i64) -> i32 => 2", Kimi.DiagnosticCode.SpecializationInputMismatch_Kd)]
    [InlineData("specialize func weight<i32>(value: ref/i32, other: i32) -> i32 => 2", Kimi.DiagnosticCode.SpecializationInputMismatch_Kd)]
    [InlineData("func weight<T>(other: ref/i32) -> i32 => 3\nspecialize func weight<i32>(value: ref/i32) -> i32 => 2", Kimi.DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData("specialize func weight<i32>(value: ref/i32) -> i64 => 2", Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd)]
    public void TargetIdentificationDiagnosticsAreDistinct(string specialization, Kimi.DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(Ordinary + specialization);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
    }

    [Fact]
    public void StillChecksOrdinaryBody()
    {
        var c = MinimalEmissionTest.Analyze("func weight<T>(value: ref/T) -> i32 => true\nspecialize func weight<i32>(value: ref/i32) -> i32 => 2\nlet value: i32 = 4\nlet result = weight<i32>(value@ref)");
        Assert.False(c.Binding.Result.IsComplete);
    }

    [Fact]
    public void CannotUseResultsOrNamesToResolveTargetAmbiguity()
    {
        var c = MinimalEmissionTest.Analyze("func f<T>(value: T) -> i32 => 1\nfunc f<T>(other: i32) -> bool => true\nspecialize func f<i32>(value: i32) -> i32 => 2\n()");
        Assert.False(c.Binding.Result.IsComplete);
    }

    [Fact]
    public void RebindingRechecksTheSpecializationSet()
    {
        var c = MinimalEmissionTest.Analyze(Ordinary + "specialize func weight<i32>(value: ref/i32) -> i32 => 2\n()");
        Assert.True(c.Binding.Result.IsComplete);
        Assert.True(c.Bind().IsComplete);
        c.Kotonoha.AddSource(new Kimi.Compiler.SourceDocument("duplicate.kimi", "specialize func weight<i32>(value: ref/i32) -> i32 => 3"));
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == Kimi.DiagnosticCode.MissingSpecializationTarget_Kd);
    }

    [Fact]
    public void InheritedOriginRelationsAreAvailableInTheSpecializedBody()
        => ScalarEmissionTest.EmitFixture("SpecializationInheritedRelations", "func choose<T>(a: ref/T, b: ref/T) -> ref{b}/T\n    a outlives b\n    return a\nspecialize func choose<i32>(a: ref/i32, b: ref/i32) -> ref{b}/i32 => a\nlet a = 7\nlet b = 9\nrequire choose(a@ref, b@ref) == 7 else => $abort(\"inherited relation\")", string.Empty);

    // SPEC 8.13.2, 15.3.4: a nested function's header names a parameter of a root specialization, whose contract is inherited before anything in the
    // body is bound: with the parameters' Origins written, or omitted beside a local that writes the inherited name, and beside a local without a
    // Type.
    [Theory]
    [InlineData("specialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref/i32\n    let q: ref{x}/i32 = b\n    func inner(z: ref{b}/i32) -> i32 => 0\n    return q")]
    [InlineData("specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let q: ref{x}/i32 = b\n    func inner(z: ref{b}/i32) -> i32 => 0\n    return q")]
    [InlineData("specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let q = b\n    func inner<T>(z: ref{b}/i32, k: T) -> i32\n        T is Copy\n        return 0\n    return q")]
    public void ANestedHeaderReadsACompleteSpecialization(string specialization)
    {
        var c = MinimalEmissionTest.Analyze("func pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a\n" + specialization + "\n()");
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.13.1, 8.13.2, 6.4.1, 9.6 (PLAN G2556): a specialization's and an override's header, bound a second time under the inherited contract, names a
    // Type by a path as every other header does, and a path that selects nothing has the record that it has there. A record stands at its line.
    [Theory]
    [InlineData("argument", Shop + "func show<T>(v: ref/T) => ()\nspecialize func show<Shop.Row>(v: ref/Shop.Row) => ()", "")]
    [InlineData("argument-first", "specialize func show<Shop.Row>(v: ref/Shop.Row) => ()\nfunc show<T>(v: ref/T) => ()\n" + Shop, "")]
    [InlineData("parameter", Shop + "func show<T>(v: T, r: ref/Shop.Row) => ()\nspecialize func show<i32>(v: i32, r: ref/Shop.Row) => ()", "")]
    [InlineData("result", Shop + "func make<T>(v: T) -> Shop.Row => Shop.Row.init()\nspecialize func make<i32>(v: i32) -> Shop.Row => Shop.Row.init()", "")]
    [InlineData("root", Shop + "func show<T>(v: ref/T) => ()\nspecialize func show<::Shop.Row>(v: ref/::Shop.Row) => ()", "")]
    [InlineData("root-one", "struct Row\nfunc show<T>(v: ref/T) => ()\nspecialize func show<::Row>(v: ref/::Row) => ()", "")]
    [InlineData("nested-in-generic", "struct Table<T>\n    public struct Row\nfunc show<T>(v: ref/T) => ()\nspecialize func show<Table<i32>.Row>(v: ref/Table<i32>.Row) => ()", "")]
    [InlineData("heir", "open struct Base<T>\n    public struct Node\nstruct Tree : Base<i32>\nfunc show<T>(v: ref/T) => ()\nspecialize func show<Tree.Node>(v: ref/Tree.Node) => ()", "")]
    [InlineData("override", Shop + "open struct Printer\n    public virtual func show(self: objref/Self, r: ref/Shop.Row) -> Shop.Row => Shop.Row.init()\nstruct Loud : Printer\n    override func show(self: objref/Self, r: ref/Shop.Row) -> Shop.Row => Shop.Row.init()", "")]
    [InlineData("parameter-other", Shop + "func show<T>(v: T, r: ref/Shop.Row) => ()\nspecialize func show<i32>(v: i32, r: ref/Shop.Item) => ()", "SpecializationInputMismatch_Kd: specialize func show<i32>(v: i32, r: ref/Shop.Item) => ()")]
    [InlineData("nested-in-generic-other", "struct Table<T>\n    public struct Row\nfunc show<T>(v: ref/T) => ()\nspecialize func show<Table<i32>.Row>(v: ref/Table<i64>.Row) => ()", "SpecializationInputMismatch_Kd: specialize func show<Table<i32>.Row>(v: ref/Table<i64>.Row) => ()")]
    [InlineData("result-other", Shop + "func make<T>(v: T) -> Shop.Row => Shop.Row.init()\nspecialize func make<i32>(v: i32) -> Shop.Item => $abort(\"\")", "IncompatibleContractImplementation_Kd: specialize func make<i32>(v: i32) -> Shop.Item => $abort(\"\")")]
    [InlineData("result-missing", Shop + "func make<T>(v: T) -> Shop.Row => Shop.Row.init()\nspecialize func make<i32>(v: i32) -> Shop.Rwo => $abort(\"\")", "UnresolvedBinding_Kd: specialize func make<i32>(v: i32) -> Shop.Rwo => $abort(\"\")")]
    [InlineData("result-ambiguous", "alias Shop\nalias Store\n" + Shop + "group Store\n    public struct Row\nfunc make<T>(v: T) -> Shop.Row => Shop.Row.init()\nspecialize func make<i32>(v: i32) -> Row => $abort(\"\")", "AmbiguousBinding_Kd: specialize func make<i32>(v: i32) -> Row => $abort(\"\")")]
    [InlineData("override-ambiguous", "alias Shop\nalias Store\n" + Shop + "group Store\n    public struct Row\nopen struct Printer\n    public virtual func show(self: objref/Self) -> Shop.Row => Shop.Row.init()\nstruct Loud : Printer\n    override func show(self: objref/Self) -> Row => $abort(\"\")", "AmbiguousBinding_Kd: override func show(self: objref/Self) -> Row => $abort(\"\")")]
    public void ARestatedHeaderNamesATypeByAPath(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\n()", records);

    // SPEC 8.13.1, 9.1 (PLAN G3466): the original's parameter with the header's arguments is compared in its normalized form, a completed projection
    // expanded, however the header writes it. A header that does not restate it has its record at its own line.
    [Theory]
    [InlineData("ref/S.(Source).Item", "Ages", "ref/i32", "")]
    [InlineData("ref/S.(Source).Item", "Ages", "ref/Ages.(Source).Item", "")]
    [InlineData("ref/S.(Source).Item", "Ages", "ref/Years.(Source).Item", "")]
    [InlineData("S.(Source).Item", "Names", "string", "")]
    [InlineData("S.(Source).Item", "Calls", "(ref/i32) -> i32", "")]
    [InlineData("S.(Source).Item", "Cursor", "ref/i32", "")]
    [InlineData("(S.(Source).Item) -> i32", "Ages", "(i32) -> i32", "")]
    [InlineData("Option<S.(Source).Item>", "Ages", "Option<i32>", "")]
    [InlineData("(S.(Source).Item, i64)", "Ages", "(i32, i64)", "")]
    [InlineData("ref/[2 of S.(Source).Item]", "Ages", "ref/[2 of i32]", "")]
    [InlineData("ref/S.(Source).Item", "Ages", "ref/i64", "SpecializationInputMismatch_Kd")]
    [InlineData("ref/S.(Source).Item", "Ages", "i32", "SpecializationInputMismatch_Kd")]
    [InlineData("ref/S.(Source).Item", "Ages", "ref/Names.(Source).Item", "SpecializationInputMismatch_Kd")]
    [InlineData("ref/S.(Source).Item", "Plain", "ref/i32", "SpecializationInputMismatch_Kd")]
    [InlineData("S.(Source).Item", "Calls", "(ref/i64) -> i32", "SpecializationInputMismatch_Kd")]
    [InlineData("S.(Source).Item", "Cursor", "ref{static}/i32", "UnprovenOriginContract_Kd")]
    public void AProjectionIsRestatedByWhatItIs(string original, string argument, string header, string code)
    {
        var specialization = $"specialize func take<{argument}>(s: ref/{argument}, item: {header}) -> i32 => 1";
        CompilationTestHelper.AssertRecordsAtLines(
            header,
            $"{Sources}func take<S>(s: ref/S, item: {original}) -> i32\n    S is Source\n    return 0\n{specialization}\n()",
            code.Length == 0 ? string.Empty : $"{code}: {specialization}");
    }

    // SPEC 8.13.1 to 8.13.3: what stands behind the match is judged as for any other parameter: the result, the external names, one key for two
    // spellings; and two originals of one input structure are two matches.
    [Theory]
    [InlineData("result", Give + "specialize func give<Ages>(s: ref/Ages, item: i32) -> i32 => item + 1", "")]
    [InlineData("result-other", Give + "specialize func give<Ages>(s: ref/Ages, item: i32) -> i64 => 1", "IncompatibleContractImplementation_Kd: specialize func give<Ages>(s: ref/Ages, item: i32) -> i64 => 1")]
    [InlineData("name-other", Give + "specialize func give<Ages>(s: ref/Ages, thing: i32) -> i32 => 1", "IncompatibleContractImplementation_Kd: specialize func give<Ages>(s: ref/Ages, thing: i32) -> i32 => 1")]
    [InlineData("one-key", Give + "specialize func give<Ages>(s: ref/Ages, item: i32) -> i32 => 1\nspecialize func give<Ages>(s: ref/Ages, item: Ages.(Source).Item) -> i32 => 2", "DuplicateBinding_Kd: specialize func give<Ages>(s: ref/Ages, item: Ages.(Source).Item) -> i32 => 2")]
    [InlineData("premise", "contract Keys\n    associate Item\nstruct Table<K>\n    K is Keys\n    K.(Keys).Item is i32\n    public func get<T>(self: ref/Self, tag: T, item: K.(Keys).Item) -> i32 => 0\n    specialize func get<bool>(self: ref/Self, tag: bool, item: i32) -> i32 => item", "")]
    [InlineData("premise-none", "contract Keys\n    associate Item\nstruct Table<K>\n    K is Keys\n    public func get<T>(self: ref/Self, tag: T, item: K.(Keys).Item) -> i32 => 0\n    specialize func get<bool>(self: ref/Self, tag: bool, item: i32) -> i32 => item", "SpecializationInputMismatch_Kd: specialize func get<bool>(self: ref/Self, tag: bool, item: i32) -> i32 => item")]
    [InlineData("two-originals", Sources + "func show<S>(s: ref/S, item: ref/S.(Source).Item) -> i32\n    S is Source\n    return 0\nfunc show<S>(s: ref/S, item: ref/i32) -> i32\n    S is Source\n    return 1\nspecialize func show<Ages>(s: ref/Ages, item: ref/i32) -> i32 => 2", "AmbiguousBinding_Kd: specialize func show<Ages>(s: ref/Ages, item: ref/i32) -> i32 => 2")]
    public void ARestatedProjectionIsJudgedAsAnyParameter(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "\n()", records);

    // SPEC 8.13.3: the specialization runs where the key is known at the call and where a generic caller's arguments give it: a method, a function with
    // a borrowed item, a projection of a projection, a Function Type with a borrowed input and a result; another key runs the original.
    [Fact]
    public void ASpecializationThatRestatesAProjectionRuns()
    {
        const string Program =
            "contract Source\n    associate Item\nstruct Ages\n    Self is Source\n    associate Source.Item is i32\n    public init() => ()\nstruct Names\n    Self is Source\n    associate Source.Item is string\n    public init() => ()\nstruct Calls\n    Self is Source\n    associate Source.Item is (ref/i32) -> i32\n    public init() => ()\n" +
            "contract Shelf\n    associate Kept is Source\nstruct Room\n    Self is Shelf\n    associate Shelf.Kept is Ages\n    public init() => ()\n" +
            "struct Log\n    public var total: i32\n    public init() => self.total = 0\n    public func add<S>(self: uniq/Self, s: ref/S, item: S.(Source).Item)\n        S is Source\n        self.total = self.total + 1\n    specialize func add<Ages>(self: uniq/Self, s: ref/Ages, item: i32) => self.total = self.total + item\n" +
            "func show<S>(s: ref/S, item: ref/S.(Source).Item) -> i32\n    S is Source\n    return 0\nspecialize func show<Ages>(s: ref/Ages, item: ref/i32) -> i32 => item@follow\nfunc relay<S>(s: ref/S, item: ref/S.(Source).Item) -> i32\n    S is Source\n    return show(s, item)\n" +
            "func size<R>(r: ref/R, item: R.(Shelf).Kept.(Source).Item) -> i32\n    R is Shelf\n    return 0\nspecialize func size<Room>(r: ref/Room, item: i32) -> i32 => item\n" +
            "func call<S>(s: ref/S, n: i32, item: S.(Source).Item) -> i32\n    S is Source\n    return 0\nspecialize func call<Calls>(s: ref/Calls, n: i32, item: (ref/i32) -> i32) -> i32 => item(n@ref)\n" +
            "func give<S>(s: ref/S, item: S.(Source).Item) -> S.(Source).Item\n    S is Source\n    return item@move\nspecialize func give<Ages>(s: ref/Ages, item: i32) -> i32 => item + 1\n" +
            "let ages = Ages.init()\nlet names = Names.init()\nlet calls = Calls.init()\nlet room = Room.init()\nlet n: i32 = 5\nlet t = \"text\"\nvar log = Log.init()\nlog.add(ages@ref, 40)\nlog.add(names@ref, \"x\")\nrequire log.total == 41 else => $abort(\"method\")\nrequire show(ages@ref, n@ref) == 5 and relay(ages@ref, n@ref) == 5 and relay(names@ref, t@ref) == 0 else => $abort(\"relay\")\n" +
            "require size(room@ref, 8) == 8 else => $abort(\"chain\")\nrequire call(calls@ref, 7, func [] (z: ref/i32) -> i32 => z@follow) == 7 else => $abort(\"callable\")\nrequire give(ages@ref, 5) == 6 else => $abort(\"result\")\nConsole.writeLine(give(names@ref, \"ok\"))";
        ScalarEmissionTest.EmitFixture("SpecializationProjectedParameters", Program, "ok\n");
    }

    // SPEC 8.13.2: "Origin relations are never written under a specialization": the clause belongs to no declaration (F.6.3).
    [Theory]
    [InlineData("a outlives b")]
    [InlineData("a outlives static")]
    public void AFullSpecializationCannotAddAnOriginPrecondition(string clause)
    {
        var c = MinimalEmissionTest.Analyze("func choose<T>(a: ref/T, b: ref/T) -> i32 => 1\nspecialize func choose<i32>(a: ref/i32, b: ref/i32) -> i32\n    " + clause + "\n    return 2\n()");
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.FunctionKoto>().Single(x => x.IsSpecialization);
        Assert.Empty(Kimi.Compiler.Parsing.OriginClauses.Get(implementation));
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal((nameof(Kimi.DiagnosticCode.MisplacedSyntax_Kd), clause), (record.Code, record.Text));
    }

    // A rejecting row's records as (node, code) pairs in source order.
    private static void AssertRecords(string row, string specialization, IEnumerable<(string Node, Kimi.DiagnosticCode Code)> records)
    {
        var c = MinimalEmissionTest.Analyze(Box + specialization + "\n()");
        // R7-O1 H: Binding's and the analysis's verdict and records (MirSide), a body relation being A5's record.
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified, row);
        Assert.Equal(records, MirTargetSide.MirSide(c).OrderBy(static x => x.Node.Span.Start).Select(static x => (x.Node.ToString()!, x.Code)));
    }
}
