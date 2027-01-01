// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public sealed class DuplicateDiagnosticTest(ITestOutputHelper output)
{
    private const string ContractC = "contract C\n    func c(self: ref/Self) -> i32\n";

    private const string Getter = "struct Gauge\n    public var level: i32 = 4\n        get()\n";

    private const string Setter = "struct Gauge\n    public var level: i32 = 4\n        set(value: i32)\n";

    private const string Two = "func f(x: i32) -> i32 => 1\nfunc f(y: i32) -> i32 => 2\n";

    private const string Run = "func run<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n";

    private const string RunIn = "func run<F>(action: ref/F) -> i32\n        F is Callable<(i32) -> i32>\n        return action(1)";

    private const string Pick = "func pick<A, B>(a: A, b: B) -> A\n    A is Copy\n    return a\n";

    private const string Method = "struct Gauge\n    public func read(self, value: i32, storage: i32) -> i32\n";

    // SPEC 9.1, 23.1.2 (PLAN G4010; Q-1830): a Duplicate is a failure of the pair, not of either declaration. What stands inside each of the two is judged
    // whole: its body under its own Constraints, a header's own failure, a second slip (-2, fn-body-w2*, fn-head, clause). A use that a duplicate may apply to
    // rests on the Duplicate, since which of the two it means is what the Duplicate leaves open: a call, a reference with and without a fixed call signature
    // or Type arguments, an argument. A use that neither fits, that another function of the group answers (use-third*) or that is ambiguous without the later
    // one too (a third), is judged by the Signatures.
    [Theory]
    [InlineData("fn-body-w", Run + "    return action(1)\n" + Run + "    return action(1)\n", "1*DuplicateBinding_Kd")]
    [InlineData("fn-body-d", Run + "    return action(1)\nfunc run<F>(action: ref/F, extra: i32 = 0) -> i32\n    F is Callable<(i32) -> i32>\n    return action(extra)\n", "1*DuplicateBinding_Kd")]
    [InlineData("fn-body-w2a", Run + "    let text: string = 1\n    return action(1)\n" + Run + "    return action(1)\n", "1*DuplicateBinding_Kd 1*TypeMismatch_Kd")]
    [InlineData("fn-body-w2b", Run + "    return action(1)\n" + Run + "    let text: string = 1\n    return action(1)\n", "1*DuplicateBinding_Kd 1*TypeMismatch_Kd")]
    [InlineData("fn-same-2", "func same<T, U>(a: T, b: U) -> T\n    T is U\n    return b@move\nfunc same<T, U>(a: T, b: U) -> T\n    return b@move\n", "1*DuplicateBinding_Kd 1*TypeMismatch_Kd")]
    [InlineData("fn-head", "struct Box<T>\n    T is Copy\nfunc open1<T>(x: ref/Box<T>) -> i32 => 1\nfunc open1<T>(x: ref/Box<T>) -> i32 => 1\n", "1*DuplicateBinding_Kd 2*UnprovenConstraint_Kd")]
    [InlineData("fn-copy-2", "func twice<T>(x: ref/T) -> (T, T)\n    T is Copy\n    return (x@follow, x@follow)\nfunc twice<T>(x: ref/T) -> (T, T)\n    return (x@follow, x@follow)\n", "1*DuplicateBinding_Kd 2*TransferRequired_Kd")]
    [InlineData("m-body", "struct S\n    " + RunIn + "\n    " + RunIn + "\n", "1*DuplicateBinding_Kd")]
    [InlineData("t-enum-body", "enum E\n    A\n    " + RunIn + "\nenum E\n    A\n    " + RunIn + "\n", "3*DuplicateBinding_Kd")]
    [InlineData("k-inh", "open struct A\n    public func n(self) -> i32 => 1\nstruct D: A\n    public func n(self) -> i32 => 2\n    " + RunIn + "\n", "1*DuplicateBinding_Kd")]
    [InlineData("clause", "func same<T, U>(a: T, b: U) -> T\n    T is U\n    T is Wrong\n    return b@move\nfunc same<T, U>(a: T, b: U) -> T\n    T is U\n    T is Wrong\n    return b@move\n", "1*DuplicateBinding_Kd 2*UnresolvedBinding_Kd")]
    [InlineData("use-call", Two + "func use() -> i32 => f(1)\n", "1*DuplicateBinding_Kd")]
    [InlineData("use-call-2", Two + "func use() -> i32 => f(\"a\")\n", "1*DuplicateBinding_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("use-call-dt", "func f(x: i32) -> i32 => 1\nfunc f(x: i32, y: i32 = 0) -> i32 => 2\nfunc use() -> string => f(1, 2)\n", "1*DuplicateBinding_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("use-third", Two + "func f(z: string) -> i32 => 3\nfunc use() -> i32 => f(\"a\")\n", "1*DuplicateBinding_Kd")]
    [InlineData("use-third-2", Two + "func f(z: string) -> i32 => 3\nfunc use() -> string => f(\"a\")\n", "1*DuplicateBinding_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("use-ref", Two + "func use()\n    let r: (i32) -> i32 = f\n", "1*DuplicateBinding_Kd")]
    [InlineData("use-ref-2", Two + "func use()\n    let r: (string) -> i32 = f\n", "1*DuplicateBinding_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("fn-pass", Two + "func apply(g: (i32) -> i32) -> i32 => g(1)\nfunc use() -> i32 => apply(f)\n", "1*DuplicateBinding_Kd")]
    [InlineData("fn-op", Two + "func apply<F>(n: i32, g: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return g(n)\nfunc use() -> i32 => apply(1, f)\n", "1*DuplicateBinding_Kd")]
    [InlineData("ref-free", Two + "func use()\n    let g = f\n", "1*DuplicateBinding_Kd")]
    [InlineData("ref-item", "func id<T>(x: T) -> T => x@move\nfunc id<T>(x: T) -> T => x@move\nfunc use()\n    let g = id<i32>\n", "1*DuplicateBinding_Kd")]
    [InlineData("ref-free, a third", Two + "func f(z: string) -> i32 => 3\nfunc use()\n    let g = f\n", "1*AmbiguousBinding_Kd 1*DuplicateBinding_Kd")]
    [InlineData("ref-free, a slot", "func id<T>(x: T) -> T => x@move\nfunc id<T>(x: T) -> T => x@move\nfunc use()\n    let g = id\n", "1*DuplicateBinding_Kd 1*UnboundTypeArgument_Kd")]
    [InlineData("ref-item, a third", "func id<T>(x: T) -> T => x@move\nfunc id<T>(x: T) -> T => x@move\nfunc id<T>(x: T, y: i32) -> T => x@move\nfunc use()\n    let g = id<i32>\n", "1*AmbiguousBinding_Kd 1*DuplicateBinding_Kd")]
    [InlineData("init-use-2", "struct S\n    var x: i32\n    public init(a: i32) => self.x = a\n    public init(b: i32) => self.x = b\nfunc use()\n    let s = S.init(\"a\")\n", "1*DuplicateBinding_Kd 1*NoApplicableOverload_Kd")]
    [InlineData("one Type twice", Pick + Pick + "func use() -> i32 => pick<i32, i32>(1, 2)\n", "1*DuplicateBinding_Kd")]
    [InlineData("one Type twice, its value", Pick + Pick + "func use()\n    let g = pick<i32, i32>\n", "1*DuplicateBinding_Kd")]
    [InlineData("calls itself", "func down<T>(n: i32, x: T) -> T\n    T is Copy\n    return if n > 0 => down(n - 1, x) else => x\nfunc down<T>(n: i32, x: T) -> T\n    T is Copy\n    return if n > 0 => down(n - 1, x) else => x\n", "1*DuplicateBinding_Kd")]
    [InlineData("calls itself-2", "func down<T>(n: i32, x: T) -> T\n    T is Copy\n    return if n > 0 => down(n - 1, x) else => x\nfunc down<T>(n: i32, x: T) -> T\n    T is Copy\n    return if n > 0 => down(\"a\", x) else => x\n", "1*DuplicateBinding_Kd 1*NoApplicableOverload_Kd")]
    public void ADuplicateIsAFailureOfThePairAlone(string form, string source, string records)
        => Assert.Equal(form + ": " + records, form + ": " + DiagnosticCorpus.RecordProfile(source));

    [Theory]
    [InlineData("let x = 1\nlet x = 2\nlet x = 3", "x", "x")]
    [InlineData("func f(x: i32) -> i32 => x\nfunc f(y: i32) -> i32 => y\nfunc f(z: i32) -> i32 => z", "f", "f(y: i32) -> i32")]
    public void LaterDeclarationsReferToTheFirst(string source, string name, string secondText)
    {
        var c = Analyze(source);
        var result = c.Diagnostics.Finalize(rejected: true);
        var errors = result.Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Equal(2, errors.Length);
        Assert.All(errors, error =>
        {
            Assert.Equal(nameof(DiagnosticCode.DuplicateBinding_Kd), error.Code);
            Assert.Equal(DiagnosticCategory.Language, error.Category);
            Assert.Equal(name, Assert.Single(error.Reason!).Value);
            var first = Assert.Single(error.Related!);
            Assert.Equal("declaration", first.Role);
            Assert.Equal(0, first.Range!.Value.Start.Line);
        });
        Assert.Equal([1, 2], errors.Select(static x => x.Display!.Range!.Value.Start.Line));
        Assert.Equal(secondText, source.Substring(errors[0].Span!.Value.Start, errors[0].Span!.Value.Length));
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize(rejected: true));
    }

    // SPEC 6.1, 9.1, 23.1.2 (R7-E2 E2-3b): a group joined by two pairwise checks (Signatures' and the scope's) is recorded once, after the
    // last: each later declaration's record (the first derived), as dev; a repeated loop binding is its own record (DiagnosticPrecisionTest).
    [Fact]
    public void AGroupJoinedByTwoChecksIsRecordedOnce()
        => Assert.Equal(
            "1*DeclarationOrderWarning_Kd 2*DuplicateBinding_Kd",
            DiagnosticCorpus.RecordProfile("group G\n    func f() => ()\n    func f() => ()\n    let f: i32 = 1\npublic func main() => ()\n", "Application"));

    // SPEC 9.1, 9.3, 7.3, 23.1.2 (R7-E2 E2-4's B1; the Front's r1, r1b, r1t): a constructor whose written `self` redeclares the contextual
    // receiver and whose Signature `(i32)` another constructor repeats is invalid, never a compiler defect. Since R7-E2 E2-4b's O-d (b) (B's
    // ruling 2, superseding E2-4's R2.1 B1 (a)) the receiver's problem and the Signature group's each take their own key (RecordNumbered),
    // so every independent failure is reported (M1: r1 one more record, r1b two) and no InternalInvariant_Kd appears. The written `self` is
    // no receiver (SPEC 9.3, 6.3.1), so its duplicate is its one record (G1141-in B1, k8t's form, DECISIONS Q13 class 4:
    // InvalidTypeFormation_Kd -1 in r1, -2 in r1b). Distinct Signatures without a written `self` are valid.
    [Theory]
    [InlineData("init(self: i32) => ()\n    init(x: i32) => ()", "2*DuplicateBinding_Kd")] // r1
    [InlineData("init(self: i32) => ()\n    init(self: i32) => ()", "3*DuplicateBinding_Kd")] // r1b
    [InlineData("init(x: i32) => ()\n    init(y: i64) => ()", "clean")] // r1t
    public void AWrittenSelfInADuplicateConstructorKeepsTheGroupsRecord(string constructors, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("struct S\n    " + constructors + "\npublic func main() => ()\n", "Application"));

    // SPEC 6.1.2, 9.1, 18.4.1, 23.1.2 (R7-E2 E2-4b's gate, ruling 2): a declaration whose further Duplicate problem is recorded before the
    // group step keeps it beside the group's, each at its own key, never a compiler defect: a Semantics name repeating a Type parameter
    // beside a repeated target (d3c: M1, the Semantics name's record was lost), two Contracts named as an inherited Type member (d1c2) and
    // two root Contracts named `Kimi` (d2c2). A Contract pair has one record, at its first declaration (R7-E5 b2-else: beside that one's
    // inherited Name too); its later has none (PLAN G1297). Each record is its code and its related locations' labels, in result order.
    // A struct whose member has an inherited Name rests on the member's record and adds none (R7-E5 a1; SPEC 23.1.2: d1c2, inh2, gr3).
    [Theory]
    [InlineData("func f<T, T/U, U>() -> () => ()\n", "DuplicateBinding_Kd|DuplicateBinding_Kd, first declaration")] // d3c
    [InlineData("func f<T, U>() -> () => ()\n", "")] // d3t
    [InlineData("open struct B\n    public struct N\n    public init() => ()\nstruct D: B\n    contract N\n    contract N\n    public init(): base() => ()\n", "DuplicateBinding_Kd|DuplicateBinding_Kd, first declaration")] // d1c2
    [InlineData("contract Kimi\ncontract Kimi\n", "DuplicateBinding_Kd")] // d2c2
    [InlineData("struct S {origin a, origin a}\n    public init() => ()\nstruct S {origin a}\n    public init() => ()\n", "DuplicateBinding_Kd|DuplicateBinding_Kd, first declaration")] // oo2: the header's repeated Origin beside its group's
    [InlineData("struct S\n    public init() => ()\nstruct S\n    public init() => ()\nstruct S\n    public init() => ()\n", "DuplicateBinding_Kd, first declaration|DuplicateBinding_Kd, first declaration")] // 3s
    [InlineData("open struct Base\n    public func f(self: ref/Self) -> i32 => 1\n    public init() => ()\nstruct S : Base\n    public func f(self: ref/Self) -> i32 => 2\n    public init() => ()\nstruct S\n    public init() => ()\n", "DuplicateBinding_Kd, first declaration|DuplicateBinding_Kd, first declaration")] // inh2
    [InlineData("struct Early: D.N\n    public init(): base() => ()\nopen struct B\n    public init() => ()\n    public struct N\n        public init() => ()\nopen struct B2\n    public init() => ()\n    public func m(self: ref/Self) -> i32 => 1\nstruct D: B\n    public init(): base() => ()\n    public open struct N: B2\n        public init(): base() => ()\n        public func m(self: ref/Self) -> i32 => 2\n", "DuplicateBinding_Kd, first declaration|DuplicateBinding_Kd, first declaration")] // gr3: N's own over B.N, and m's over B2.m
    public void AFurtherDuplicateProblemKeepsItsOwnKey(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.Check(source + "public func main() => ()\n").Diagnostics.Select(static x => x.Code + string.Concat(x.Related?.Select(static r => ", " + r.Label) ?? []))));

    // SPEC 9.1, 23.1.2 (R7-E5 a1): a function that repeats a parameter name records it at itself where the name is declared, so another
    // failure that stands there first (a second `self`, 7.3; a repeated capture, 7.7.2) does not hide it, as none does at a plain function.
    [Theory]
    [InlineData("func f(x: i32, x: i32) -> i32 => 1\n", "1*DuplicateBinding_Kd 1*DuplicateExternalParameterName_Kd")]
    [InlineData("struct S\n    func f(self: ref/Self, self: ref/Self) -> i32 => 1\n    public init() => ()\n", "1*DuplicateBinding_Kd 1*DuplicateExternalParameterName_Kd 1*InvalidTypeFormation_Kd")]
    [InlineData("func h() -> i32\n    let k: i32 = 1\n    let g = func [k, k] (x: i32, x: i32) -> i32 => k\n    return g(1, 2)\n", "2*DuplicateBinding_Kd")]
    public void ARepeatedParameterNameStandsBesideAnotherFailure(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source + "public func main() => ()\n", "Application"));

    // SPEC 8.6.1, 8.6.3, 23.1.2 (G1141-B2): a duplicated conformance's first declaration is verified and reports its own failed
    // requirements; its later declarations are the group's (DuplicateBinding_Kd). The first is the group's earliest, so a conditional
    // declaration before the unconditional pair is it (dfirst-a) as well as an unconditional one (dfirst-b); `Self is C and C` declares
    // (S, C) twice in one clause, verified once (conj-self); `Self is K<i32> and K<i32>` is that duplicate for a generic reference
    // (conj-gen); with `contract D: C0`, `Self is D and C0` is one conformance, a redundant explicit one (conj-refine, valid); and with
    // `contract C: A`, the first `Self is A` and C's own path of A at `Self is C` each report the missing `a`, which replaces
    // InvalidConstraint_Kd at `Self is C`, a record resting on the duplicate (f1b). Each missing requirement was lost (Q13 class 4:
    // independent records regained).
    [Theory]
    [InlineData("dfirst-a", ContractC + "contract P\n    func p(self: ref/Self) -> i32\nstruct W<T>\n    Self is C when T is P\n    Self is C\n    Self is C\n", "MissingContractImplementation_Kd 6:5 Self is C,  | DuplicateBinding_Kd 7:5 Self is C, first declaration | DuplicateBinding_Kd 8:5 Self is C, first declaration")]
    [InlineData("dfirst-b", ContractC + "contract P\n    func p(self: ref/Self) -> i32\nstruct W<T>\n    Self is C\n    Self is C when T is P\n    Self is C\n", "MissingContractImplementation_Kd 6:5 Self is C,  | DuplicateBinding_Kd 7:5 Self is C, first declaration | DuplicateBinding_Kd 8:5 Self is C, first declaration")]
    [InlineData("conj-self", ContractC + "struct S\n    Self is C and C\n", "DuplicateBinding_Kd 4:5 Self is C and C | MissingContractImplementation_Kd 4:5 Self is C and C, ")]
    [InlineData("conj-gen", "contract K<E>\nstruct S\n    Self is K<i32> and K<i32>\n", "DuplicateBinding_Kd 3:5 Self is K<i32> and K<i32>")]
    [InlineData("conj-refine", "contract C0\ncontract D: C0\nstruct S\n    Self is D and C0\n", "")]
    [InlineData("f1b", "contract A\n    func a(self: ref/Self) -> i32\ncontract C: A\nstruct S\n    Self is A\n    Self is A\n    Self is C\n", "MissingContractImplementation_Kd 5:5 Self is A,  | DuplicateBinding_Kd 6:5 Self is A, first declaration | MissingContractImplementation_Kd 7:5 Self is C, ")]
    public void ADuplicatedConformancesFirstDeclarationReportsItsOwnRequirements(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "public func main() => ()\n"))}");

    // SPEC 9.3, 7.3.1, 11.3 (PLAN G3376): a receiver `self`, a setter's `value` and a stored accessor's `storage` cannot be redeclared
    // while active: in the body that has it, a block, a loop, an arm or an anonymous function inside it, by a local, a loop's or a
    // Pattern's binding, a parameter or a local function. In an accessor `var storage` hid the Field, and the write was lost.
    [Theory]
    [InlineData(Getter + "            let storage = 5\n            return storage\n", "4:17 storage")]
    [InlineData(Setter + "            var storage = 0\n            storage = value\n", "4:17 storage")]
    [InlineData(Setter + "            let value = 3\n            storage = value\n", "4:17 value")]
    [InlineData(Getter + "            let self = 5\n            return self\n", "4:17 self")]
    [InlineData(Getter + "            if true\n                let storage = 5\n                return storage\n            return 0\n", "5:21 storage")]
    [InlineData(Setter + "            for value in 0..3 => ()\n            storage = 1\n", "4:17 value")]
    [InlineData(Getter + "            for (a, var storage) in [(1, 2)] => ()\n            return 1\n", "4:25 storage")]
    [InlineData(Getter + "            match Option<i32>.Some(1)\n                .Some(let storage) if storage > 0 => return 1\n                _ => return 0\n", "5:23 let storage")] // Its guard's candidate is the same binding.
    [InlineData(Getter + "            let f = func (storage: i32) => storage\n            return f(1)\n", "4:27 storage")]
    [InlineData(Setter + "            let f = func (self: i32, value: i32) => self + value\n            storage = f(1, 2)\n", "4:27 self", "4:38 value")]
    [InlineData(Getter + "            let f = func () => (func (storage: i32) => storage)(4)\n            return f()\n", "4:39 storage")]
    [InlineData(Setter + "            let f = func [value] () -> i32\n                let value = 3\n                return value\n            storage = f()\n", "5:21 value")]
    [InlineData(Getter + "            func storage() -> i32 => 4\n            func storage(x: i32) -> i32 => x\n            return storage()\n", "4:18 storage() -> i32", "5:18 storage(x: i32) -> i32")]
    [InlineData("struct Gauge\n    public computed level: i32\n        get() => 1\n        set(value: i32)\n            let value = 5\n", "5:17 value")]
    [InlineData(Method + "        if true\n            let self = 5\n            return self\n        return 0\n", "4:17 self")]
    [InlineData("struct Gauge\n    public var n: i32\n    public init(n: i32)\n        let f = func (self: i32) => self\n        self.n = f(n)\n", "4:23 self")]
    [InlineData("struct Gauge\n    drop\n        if true\n            let self = 5\n            _ = self\n", "4:17 self")]
    [InlineData("struct S\n    public func read(self, f: (i32) -> i32 = func (self: i32) => self) -> i32 => f(1)\n", "2:52 self")]
    public void AnActiveContextualBindingIsNotRedeclared(string source, params string[] at)
        => Assert.Equal(at.Select(static x => $"DuplicateBinding_Kd {x}, first declaration"), DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n"));

    // SPEC 9.3, 7.3.1, 7.7.2, 9.2: the names are ordinary where they are not active (a local named function, a function without a receiver,
    // a getter's `value`, a computed accessor's `storage`, a Field initializer), so an inner block may shadow them; a capture entry and a
    // Label redeclare nothing. The redeclaring method did not fail itself, so its call's own error stands beside the record.
    [Theory]
    [InlineData(Getter + "            func helper(storage: i32) -> i32\n                let self = 2\n                let value = storage + self\n                return (func (storage: i32) => storage)(value)\n            return helper(4)\n", "clean")]
    [InlineData(Getter + "            let value = storage\n            return value\n", "clean")]
    [InlineData("struct Gauge\n    public computed level: i32\n        get()\n            let storage = 5\n            return storage\n", "clean")]
    [InlineData(Setter + "            var f = func [var value] () -> i32\n                value += 1\n                return value\n            storage = f()\n", "clean")]
    [InlineData(Getter + "            label storage: loop\n                exit to storage\n            return 1\n", "clean")]
    [InlineData(Method + "        if true\n            let value = 5\n            let storage = 6\n            return value + storage\n        return (func (value: i32) => value)(storage)\n", "clean")]
    [InlineData("struct Gauge\n    public var act: (i32) -> i32 = func (self) => self\n    public func make() -> i32\n        let self = 5\n        return (func (self: i32) => self)(self)\n", "clean")]
    [InlineData("struct S\n    public func read(f: (i32) -> i32 = func (self: i32) => self, self) -> i32 => f(1)\n", "clean")] // SPEC 7.2.3: a default uses preceding parameters.
    [InlineData("open struct B\n    public init(f: (i32) -> i32) => ()\nstruct D : B\n    public init() : base(func (self: i32) => self) => ()\n", "clean")] // SPEC 6.3.3.
    [InlineData("group G\n    func f(self: i32) -> i32\n        if true\n            let self = 5\n            return self\n        return (func () => self)()\n", "clean")]
    [InlineData("struct S\n    public init() => ()\n    public func read(self, k: i32) -> i32\n        if true\n            let self = 1\n        return k\nfunc use(s: S) -> i32 => s.read(true)\n", "1*DuplicateBinding_Kd 1*NoApplicableOverload_Kd")]
    public void AnInactiveContextualNameIsAnOrdinaryName(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source + "public func main() => ()\n", "Application"));

    // SPEC 6.1, 9.1, 23.1.2 (R7-E2 E2-3b, the Front's d4): the repeated Name is judged from the two declarations alone, so the later's
    // initializer's syntax error, which its own binding read, is no input of it: both are
    // reported, as dev's group walk did; the twin with another name reports the syntax error alone.
    [Theory]
    [InlineData("x", "1*DuplicateBinding_Kd 1*ExpectedSyntax_Kd")]
    [InlineData("y", "1*ExpectedSyntax_Kd")]
    public void ARepeatedNameIsReportedBesideItsInitializersSyntaxError(string name, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("group G\n    let x: i32 = 1\n    let " + name + ": i32 = (1 +)\npublic func main() => ()\n", "Application"));

    // SPEC 9.1, F.3.3, 23.1.2 (R7-E2 E2-3b, the Front's k2): the repeated Signature is judged from the two Signatures alone (`unsafe` never
    // distinguishes them), so the later header's own recovery (a second modifier) does not derive it: both are reported, as dev's group
    // walk did; the twin without the second modifier reports the repeat alone.
    [Theory]
    [InlineData("unsafe virtual", "1*DuplicateBinding_Kd 1*MisplacedSyntax_Kd")]
    [InlineData("unsafe", "1*DuplicateBinding_Kd")]
    public void ARepeatedSignatureIsReportedBesideItsHeadersRecovery(string modifiers, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("group G\n    func f() => ()\n    " + modifiers + " func f() => ()\npublic func main() => ()\n", "Application"));

    // SPEC 6.1, 9.3, 23.1.2 (R7-E2 E2-3b, the Front's k4): a Name bound twice by one loop is judged from the names alone, so the loop's
    // recovery (a nested slot list) does not derive it: both are reported; the twin with another name reports the syntax error alone.
    [Theory]
    [InlineData("a", "1*DuplicateBinding_Kd 1*ExpectedSyntax_Kd")]
    [InlineData("b", "1*ExpectedSyntax_Kd")]
    public void ARepeatedLoopNameIsReportedBesideItsLoopsRecovery(string name, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile("public func main()\n    for ((p, q), a, " + name + ") in [((1, 2), 3, 4)]\n        ()\n", "Application"));

    [Theory]
    [InlineData("group G\n    public func x() => ()", "group G\n    public func x() => ()", 24, 3)]
    [InlineData("struct Handle\n    public let value: i32", "enum Handle\n    Closed\n    Open(i32)", 0, 4)] // each body by its own kind
    public void TheFirstDeclarationFollowsConsumedSourceOrder(string first, string second, int start, int length)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("z-first.kimi", first));
        c.Kotonoha.AddSource(new SourceDocument("a-second.kimi", second));
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(["z-first.kimi", "a-second.kimi"], result.Sources.Select(static x => x.Path));
        Assert.Equal(1, error.Source);
        Assert.Equal(new SourceSpan(start, length), error.Span);
        Assert.Equal(0, Assert.Single(error.Related!).Source);
    }

    [Theory]
    [InlineData("let x = 1\nlet y = 2\nlet z = 3")]
    [InlineData("func f(x: i32) -> i32 => x\nfunc f(x: bool) -> bool => x")]
    public void DistinctDeclarationsRemainValid(string source)
    {
        var c = Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Empty(c.Diagnostics.Finalize().Diagnostics);
    }

    [Fact]
    public void IndependentErrorsAndBlankLinesPreserveDuplicateEvidence()
    {
        const string Duplicates = "let x = 1\nlet x = 2";
        foreach (var suffix in new[] { string.Empty, "\nmissing()" })
        {
            var c = Analyze("\n" + Duplicates + suffix);
            var result = c.Diagnostics.Finalize(rejected: true);
            var error = Assert.Single(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.DuplicateBinding_Kd));
            Assert.Equal(2, error.Display!.Range!.Value.Start.Line);
            Assert.Equal(1, Assert.Single(error.Related!).Range!.Value.Start.Line);
            Assert.DoesNotContain(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.PrerequisiteUnavailable_Kd));
            if (suffix.Length != 0)
            {
                Assert.Contains(result.Diagnostics, static x => x.Code == nameof(DiagnosticCode.UnresolvedBinding_Kd));
            }
        }
    }

    [Theory]
    [InlineData("alias A = Kimi\nalias A = Kimi.Console\nalias A = Kimi.Text", "A", 0)]
    [InlineData("contract C\nstruct S<T>\n    Self is C when T is Copy\n    Self is C when T is Owned\n    Self is C when T is Copy", "C", 2)]
    [InlineData("func f<T>(value: ref/T) -> i32 => 1\nspecialize func f<i32>(value: ref/i32) -> i32 => 2\nspecialize func f<i32>(value: ref/i32) -> i32 => 3\nspecialize func f<i32>(value: ref/i32) -> i32 => 4", "f", 1)]
    [InlineData("alias A = Kimi.Console\nalias A = ::Kimi.Console\nalias A = Kimi.Text", "A", 0)]
    public void PairwiseRecordersShareTheSameNormalization(string source, string name, int firstLine)
    {
        var c = Analyze(source);
        var result = c.Diagnostics.Finalize(rejected: true);
        var duplicates = result.Diagnostics.Where(static x => x.Code == nameof(DiagnosticCode.DuplicateBinding_Kd)).ToArray();
        Assert.Equal(2, duplicates.Length);
        Assert.All(duplicates, error =>
        {
            Assert.Equal(name, Assert.Single(error.Reason!).Value);
            Assert.Equal(firstLine, Assert.Single(error.Related!).Range!.Value.Start.Line);
        });
        Assert.DoesNotContain(result.Diagnostics, static x => x.Code is nameof(DiagnosticCode.CheckFaulted_Kd) or nameof(DiagnosticCode.PrerequisiteUnavailable_Kd));
    }

    [Fact]
    public void RootRuntimeDeclarationsRemainSourceLocal()
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        foreach (var path in new[] { "first.kimi", "second.kimi" })
        {
            c.Kotonoha.AddSource(new SourceDocument(path, "let x = 1\nfunc f() => ()"));
        }

        Assert.True(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Empty(c.Diagnostics.Finalize().Diagnostics);
    }

    [Fact]
    public void CliAndLspIdentifyTheLaterAndFirstDeclarations()
    {
        var path = Path.GetFullPath("DuplicateDiagnostic.kimi");
        var c = MinimalEmissionTest.Analyze("let x = 1\nlet x = 2", path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("DuplicateDiagnostic.kimi:2:5", console.Text, StringComparison.Ordinal);
        Assert.Contains("DuplicateDiagnostic.kimi:1:5", console.Text, StringComparison.Ordinal);
        Assert.Contains("'x' is declared again", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var capability in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, capability)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains("'x' is declared again", sent.Message, StringComparison.Ordinal);
            if (capability)
            {
                Assert.Equal(new SourceRange(new(0, 4), new(0, 5)), Assert.Single(sent.RelatedInformation!).Location.Range);
            }
            else
            {
                Assert.Contains("DuplicateDiagnostic.kimi:1:5: first declaration", sent.Message, StringComparison.Ordinal);
            }

            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    // SPEC 9.1 (R7-V2e): a member group's duplicate check hashes each function once and compares only functions of one SignatureHash, so
    // its work is linear in n overloads whose parameter Types differ in their top layer (plus one repeated pair), where the pairwise scan
    // compared n (n + 1) / 2 pairs; the repeat is still the one record, at the last `pick`, related to the first.
    [Fact]
    public void DuplicateSignatureChecksAreLinearInTheGroup()
    {
        var work = new[] { 64, 128, 256 }.Select(static n => Work(n)).ToArray();
        Assert.True(work[0] > 0 && work[2] - work[1] <= (2 * (work[1] - work[0])) + 16, string.Join(' ', work));

        static int Work(int overloads)
        {
            var types = string.Concat(Enumerable.Range(0, overloads).Select(static i => $"struct S{i}\n"));
            var group = string.Concat(Enumerable.Range(0, overloads).Select(static i => $"func pick(value: S{i}) -> i32 => {i}\n"));
            var c = CompilationTestHelper.ParseSuccess(types + group + "func pick(other: S0) -> i32 => 0\n");
            c.Bind();
            var count = c.Binding.DuplicateCheckWork;
            c.Binding.ReportDiagnostics();
            var error = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics, static x => x.Severity == DiagnosticSeverity.Error);
            Assert.Equal(nameof(DiagnosticCode.DuplicateBinding_Kd), error.Code);
            Assert.Equal(2 * overloads, error.Display!.Range!.Value.Start.Line);
            Assert.Equal(overloads, Assert.Single(error.Related!).Range!.Value.Start.Line);
            return count;
        }
    }

    // SPEC 8.6.1, 8.9.1, 9.1, 9.7.3, 23.1.2 (PLAN G3986): a declaration that collides with an earlier one has one record, related to the earliest
    // that it collides with, never to one that stands beside it, and one that collides with later declarations alone has none; the order in which
    // the checks find the pairs decides nothing. Each record is its line and the related one's.
    [Theory]
    [InlineData("contract C<X>\nstruct S<T>\n    Self is C<i32>\n    Self is C<i64>\n    Self is C<T>\n", "5>3")] // d-meet
    [InlineData("contract C<X>\nstruct S<T>\n    Self is C<i32>\n    Self is C<T>\n    Self is C<i64>\n", "4>3 5>4")] // c-chain
    [InlineData("contract C<X>\nstruct S<T>\n    Self is C<i32>\n    Self is C<i32>\n    Self is C<T>\n", "4>3 5>3")] // c-twice
    [InlineData("contract C<X>\nstruct S<T>\n    Self is C<i32>\n    Self is C<T>\n    Self is C<i32>\n", "4>3 5>3")]
    [InlineData("group G\n    public func f(x: i32) -> i32 => 1\n    public let f: i32 = 1\n    public func f(x: string) -> i32 => 2\n", "3>2 4>3")] // c-mixed
    [InlineData("group G\n    public func f() -> i32 => 1\n    public func f() -> i32 => 2\n    public let f: i32 = 1\n", "3>2 4>2")] // the scope's pairs are found before the group's
    [InlineData("struct Box\n    let x: i32 = 1\nenum Box\n    One\nstruct Box\n    func f(self) -> i32 => self.x\n", "3>1")] // the third is the first's fragment
    [InlineData("struct A\n    let x: i32 = 1\nrootgroup A.B\n    func f() -> i32 => 1\n", "3>1")] // the path's first group
    [InlineData("rootgroup A.B\n    func f() -> i32 => 1\nstruct A\n    let x: i32 = 1\n", "3>1")]
    [InlineData("alias A = i32\nrootgroup A.B\n    func f() -> i32 => 1\n", "2>1")]
    [InlineData("struct Handle\n    let value: i32\nenum Handle\n    Open(i32)\nfunc use(handle: Handle) -> i32 => handle.value\nfunc make(value: i32) -> Handle => value@Handle\n", "3>1")] // what only the pair makes ambiguous rests on it
    [InlineData("group G\n    public struct H\n        public let value: i32 = 1\n    public enum H\n        Open(i32)\nopen struct Base\n    public group P\n        public let value: i32 = 1\n    public struct P\nstruct Cover: Base\nfunc use(h: G.H) -> i32 => h.value\nfunc make() -> G.H => G.H.Open(1)\nfunc read() -> i32 => Cover.P.value\n", "4>2 9>7")]
    [InlineData("alias G\nalias F\ngroup G\n    public struct H\n    public enum H\n        Open\ngroup F\n    public struct H\nfunc use(h: H) -> i32 => 1\n", "5>4 9:AmbiguousBinding_Kd")] // F's H too
    [InlineData("alias F\nalias G\ngroup G\n    public struct H\n    public enum H\n        Open\ngroup F\n    public struct H\nfunc use(h: H) -> i32 => 1\n", "5>4 9:AmbiguousBinding_Kd")]
    public void ALaterDeclarationRelatesTheEarliestItCollidesWith(string source, string records)
        => Assert.Equal(records, Relations(source));

    // SPEC 9.1, 23.1.2: one Name for two kinds is one error whatever the arities, at the later declaration, and each body is read by its own kind: each
    // ordered pair of the four kinds, the later one with and without a Type parameter where its kind takes one.
    [Theory]
    [InlineData("")]
    [InlineData("group Outer\n")]
    [InlineData("struct Outer\n")]
    public void OneNameOfTwoKindsIsOneDuplicate(string place)
    {
        (string Kind, string Member)[] kinds = [("group", "func f() -> i32 => 1"), ("struct", "init() => ()"), ("enum", "Closed"), ("contract", "func f(self: ref/Self) -> i32")];
        var pairs = kinds.SelectMany(a => kinds.Where(b => a != b).SelectMany(b => (b.Kind == "group" ? new[] { string.Empty } : [string.Empty, "<T>"]).Select(x => (First: a, Second: b, Parameters: x)))).ToArray();
        var indent = place.Length == 0 ? string.Empty : "    ";
        var source = place + string.Concat(pairs.Select((x, i) => Declare(x.First, i, string.Empty) + Declare(x.Second, i, x.Parameters)));
        var first = place.Length == 0 ? 1 : 2;
        Assert.Equal(string.Join(' ', pairs.Select((_, i) => $"{first + (4 * i) + 2}>{first + (4 * i)}").Order(StringComparer.Ordinal)), Relations(source));

        string Declare((string Kind, string Member) declaration, int index, string parameters)
            => $"{indent}{declaration.Kind} P{index}{parameters}\n{indent}    {declaration.Member}\n";
    }

    // SPEC 9.1 (DECISIONS Q80): two functions of one scope with one Name and one generic count are duplicates when some list of parameter Types is
    // left of both once defaulted parameters are omitted, any of them, all or none; the later one relates the earliest it shares one with, and a
    // Note (`*`) says so where the whole Signatures differ. Names, Origins and slot kinds distinguish nothing. The last rows share no list, no
    // generic count or no scope.
    [Theory]
    [InlineData("r-simple", "func g(x: i32) -> i32 => 1\nfunc g(x: i32, y: i32 = 0) -> i32 => 2\n", "2>1*")]
    [InlineData("r-two", "func g(x: i32, y: string = \"\") -> i32 => 1\nfunc g(x: i32, z: i32 = 0) -> i32 => 2\n", "2>1*")]
    [InlineData("r-mid", "func f(a: i32, b: string = \"\", c: i32) -> i32 => 1\nfunc f(x: i32, y: i32) -> i32 => 2\n", "2>1*")]
    [InlineData("r-both", "func f(a: string = \"\", b: i32) -> i32 => 1\nfunc f(b: i32, c: bool = true) -> i32 => 2\n", "2>1*")]
    [InlineData("r-greedy", "func f(a: bool = true, b: i32, c: bool = true) -> i32 => 1\nfunc f(x: i32 = 0, y: bool) -> i32 => 2\n", "2>1*")]
    [InlineData("r-named", "func f(x: i32 ! wide: bool = false) -> i32 => 1\nfunc f(x: i32 ! deep: string = \"\") -> i32 => 2\n", "2>1*")]
    [InlineData("r-named2", "func f(! mode: i32 = 0, tag: string) -> i32 => 1\nfunc f(! tag: string) -> i32 => 2\n", "2>1*")]
    [InlineData("r-origin", "func f(x: ref/i32) -> i32 => 1\nfunc f(x: ref{static}/i32, y: i32 = 0) -> i32 => 2\n", "2>1*")]
    [InlineData("r-slotkind", "func f<T>(x: T) -> i32 => 1\nfunc f<s/U>(x: s/U, y: i32 = 0) -> i32 => 2\n", "2>1*")]
    [InlineData("r-genparam", "func f<T>(x: i32) -> i32 => 1\nfunc f<T>(x: i32, y: Option<T> = .None) -> i32 => 2\n", "2>1*")]
    [InlineData("r-meth", "struct S\n    public func f(self) -> i32 => 1\n    public func f(self, x: i32 = 0) -> i32 => 2\n", "3>2*")]
    [InlineData("r-recv", "struct S\n    public func f(x: i32 = 0, self) -> i32 => 1\n    public func f(self, y: bool = true) -> i32 => 2\n", "3>2*")]
    [InlineData("r-init", "public open struct Choice\n    public init(first: i32 = 1) => ()\n    public init(second: bool = true) => ()\npublic struct Picked : Choice\n", "3>2*")]
    [InlineData("r-frag", "group K\n    public func f(x: i32) -> i32 => 1\ngroup K\n    public func f(x: i32, y: i32 = 0) -> i32 => 2\n", "4>2*")]
    [InlineData("r-local", "func host()\n    func f(x: i32) -> i32 => 1\n    func f(x: i32, y: i32 = 0) -> i32 => 2\n", "3>2*")]
    [InlineData("r-when", "contract C\n    func a(self) -> i32\nstruct B<T>\n    public func show(self) -> i32 => 1\n    Self is C when T is Copy\n        public func a(self) -> i32 => 1\n        public func show(self, n: i32 = 0) -> i32 => 2\n", "7>4*")]
    [InlineData("r-spec", "func f<T>(x: T) -> i32 => 1\nfunc f<T>(x: T, y: i32 = 0) -> i32 => 2\nspecialize func f<i32>(x: i32, y: i32) -> i32 => 3\n", "2>1*")]
    [InlineData("r-three", "func f(x: i32) -> i32 => 1\nfunc f(x: i32, y: string) -> i32 => 2\nfunc f(x: i32, y: string = \"\", z: bool = true) -> i32 => 3\n", "3>1*")]
    [InlineData("r-chain", "func f(x: i32) -> i32 => 1\nfunc f(x: i32, y: string = \"\", z: bool = true) -> i32 => 2\nfunc f(x: i32, y: string) -> i32 => 3\n", "2>1* 3>2*")]
    [InlineData("g-when-when-d", "contract C\n    func a(self) -> i32\ncontract D\n    func b(self) -> i32\nstruct B<T>\n    Self is C when T is Copy\n        public func a(self) -> i32 => 1\n        public func show(self) -> i32 => 1\n    Self is D when T is Equatable\n        public func b(self) -> i32 => 1\n        public func show(self, n: i32 = 0) -> i32 => 2\n", "11>8*")]
    [InlineData("g-virtual", "public open struct A\n    public init() => ()\n    public virtual func f(self: objref/Self) -> i32 => 1\n    public func f(self: objref/Self, x: i32 = 0) -> i32 => 2\n", "4>3*")]
    [InlineData("g-selfdefault", "func host() -> i32\n    func f(x: i32) -> i32 => x\n    func f(x: i32, self: i32 = 0) -> i32 => x + self\n    return f(1, 2)\n", "3>2*")]
    [InlineData("g-assoc-d", "contract Source\n    associate Element\n    func read(self: ref/Self) -> Self.Element\nstruct S\n    Self is Source\n    public func read(self: ref/Self) -> i32 => 1\n    public func take(value: Self.Element) -> () => ()\n    public func take(value: i32, n: i32 = 0) -> () => ()\n", "8>7*")]
    [InlineData("g-typefunc", "struct S\n    public func f(self) -> i32 => 1\n    public func f(r: ref/S, x: i32 = 0) -> i32 => 2\n", "3>2*")]
    [InlineData("u-unbound", "func f(x: i32) -> i32 => 1\nfunc f(x: i32, y: Missing = 0) -> i32 => 2\n", "2:UnresolvedBinding_Kd 2>1*")]
    [InlineData("whole", "func f(x: i32, y: i32 = 0) -> i32 => 1\nfunc f(a: i32, b: i32 = 0) -> i32 => 2\nfunc f(x: i32) -> i32 => 3\n", "2>1 3>1*")] // the first pair needs no omission
    [InlineData("n-order", "func f(a: string = \"\", b: i32) -> i32 => 1\nfunc f(b: i32, c: string) -> i32 => 2\n", "")]
    [InlineData("n-type", "func f(x: i32, y: i32 = 0) -> i32 => 1\nfunc f(x: string, y: i32 = 0) -> i32 => 2\n", "")]
    [InlineData("n-req", "func f(x: i32) -> i32 => 1\nfunc f(x: i32, y: i32, z: i32 = 0) -> i32 => 2\n", "")]
    [InlineData("n-arity", "func f(x: i32) -> i32 => 1\nfunc f<T>(x: i32, y: Option<T> = .None) -> i32 => 2\n", "")]
    [InlineData("n-spec", "func f<T>(x: T, y: i32 = 0) -> i32 => 2\nspecialize func f<i32>(x: i32, y: i32) -> i32 => 3\n", "")]
    [InlineData("n-base", "public open struct A\n    private func f(self) -> i32 => 1\n    public init() => ()\npublic struct D : A\n    public func f(self, x: i32 = 0) -> i32 => 2\n", "")]
    [InlineData("n-over", "public open struct A\n    public virtual func f(self: objref/Self, x: i32 = 1) -> i32 => x\n    public init() => ()\npublic struct D : A\n    override func f(self: objref/Self, x: i32) -> i32 => 2\n", "")]
    [InlineData("n-impl", "contract C\n    func f(self, x: i32) -> i32\npublic struct S\n    Self is C\n    public func f(self, x: i32 = 0) -> i32 => x\n", "")]
    public void FunctionsWithOneSignatureOnceDefaultsAreOmittedAreDuplicates(string form, string source, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {Relations(source)}");

    [Fact]
    public void TheNoteSaysThatDefaultedParametersAreOmitted()
        => Assert.Equal(
            "'f' and an earlier 'f' have the same Signature once defaulted parameters are omitted (SPEC 9.1)",
            Assert.Single(DiagnosticCorpus.Check("func f(x: i32) -> i32 => 1\nfunc f(x: i32, y: i32 = 0) -> i32 => 2\npublic func main() => ()\n").Diagnostics).Note);

    // SPEC 9.1 (DECISIONS Q80): every ordered pair of functions of up to two parameters of two Types, each with a default or without one, against
    // the lists left of each by enumeration.
    [Fact]
    public void SharedSignaturesAreTheListsLeftOfBoth()
    {
        string[] parameters = ["i32", "i32 = 0", "bool", "bool = true"];
        string[][] functions = [[], .. parameters.Select(static x => new[] { x }), .. parameters.SelectMany(x => parameters.Select(y => new[] { x, y }))];
        var pairs = functions.SelectMany(a => functions.Select(b => (A: a, B: b))).ToArray();
        var source = string.Concat(pairs.Select(static (x, i) => Declare(i, x.A) + Declare(i, x.B)));
        var expected = pairs.Select(static (x, i) => (x, i)).Where(static x => Lists(x.x.A).Intersect(Lists(x.x.B)).Any()).Select(static x => $"{(2 * x.i) + 2}>{(2 * x.i) + 1}{(Types(x.x.A) == Types(x.x.B) ? string.Empty : "*")}");
        Assert.Equal(string.Join(' ', expected.Order(StringComparer.Ordinal)), Relations(source));

        static string Declare(int index, string[] function) => $"func p{index}({string.Join(", ", function.Select(static (x, i) => $"a{i}: {x}"))}) => ()\n";
        static string Types(string[] function) => string.Join(',', function.Select(static x => x.Split(' ')[0]));
        static IEnumerable<string> Lists(string[] function)
            => Enumerable.Range(0, 1 << function.Length).Where(kept => function.Index().All(x => (kept & (1 << x.Index)) != 0 || x.Item.Contains('=')))
                .Select(kept => Types([.. function.Where((_, i) => (kept & (1 << i)) != 0)]));
    }

    // SPEC 9.1 (DECISIONS Q80): each two inputs are compared once, whatever the number of the lists left: 2^90 of each function here, which share
    // none for their last input or share the longest. By enumeration the check does not end, so it has a deadline.
    [Theory]
    [InlineData("string", "")]
    [InlineData("bool", "2>1")]
    public async Task SharedSignaturesAreFoundWithoutTheLists(string last, string records)
    {
        var defaults = string.Concat(Enumerable.Range(0, 90).Select(static i => $"a{i}: i32 = 0, "));
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => Relations($"func f({defaults}z: bool) => ()\nfunc f({defaults}z: {last}) => ()\n"), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        Assert.Equal(records, await run);
    }

    // SPEC 9.1 (R7-V2e): a function is compared with every later function of its SignatureHash, past an unequal one too. The four `d`
    // differ only at their parameter Type's third layer, so all share one hash; d1 and d3, d2 and d4 have one Signature each (the
    // review's q4). A slot inside a direct part hashes by its slot number under each binder, so `Array<T>` and `Array<U>` of two
    // one-parameter generics are one Signature (q7).
    [Theory]
    [InlineData("func d(a: Array<Array<Array<i32>>>) => ()\nfunc d(a: Array<Array<Array<i64>>>) => ()\nfunc d(b: Array<Array<Array<i32>>>) => ()\nfunc d(b: Array<Array<Array<i64>>>) => ()\n", "2*DuplicateBinding_Kd")] // q4
    [InlineData("func g<T>(a: Array<T>) => ()\nfunc g<U>(b: Array<U>) => ()\n", "1*DuplicateBinding_Kd")] // q7
    public void EveryLaterFunctionOfOneSignatureHashIsCompared(string functions, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(functions + "public func main() => ()\n", "Application"));

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public sealed class AllocationTests
    {
        // A warm rebind reuses a group's rows, its problems and their facts, a struct's that rests on its member's inherited Name included
        // (R7-E5 a1), and a program without a duplicate, which joins none, allocates nothing for them.
        [Theory]
        [InlineData("func f(x: i32) -> i32 => x\nfunc f(y: i32) -> i32 => y\nfunc f(z: i32) -> i32 => z", false)]
        [InlineData("open struct B\n    public func g(self: ref/Self) -> i32 => 0\n    public init() => ()\nstruct D: B\n    func g(self: ref/Self) -> i32 => 1\n    public init(): base() => ()\n", false)]
        [InlineData("func f(x: i32) -> i32 => x\nfunc f(y: i64) -> i64 => y\nfunc f(z: bool) -> bool => z", true)]
        [InlineData("func f(x: i32) -> i32 => x\nfunc f(x: i32, y: i32 = 0) -> i32 => y", false)]
        [InlineData("func f(x: i32) -> i32 => x\nfunc f(x: bool, y: i32 = 0) -> i32 => y", true)]
        public void WarmDuplicateChecksReuseTheirGroups(string source, bool complete)
        {
            var c = CompilationTestHelper.ParseSuccess(source);
            Assert.Equal(complete, c.Bind().IsComplete);
            Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        }
    }

    // Each DuplicateBinding record's line and its related one's, `*` where it has a Note; another error's line and code.
    private static string Relations(string source)
    {
        var errors = DiagnosticCorpus.Check(source + "public func main() => ()\n").Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error);
        return string.Join(' ', errors.Select(static x => $"{Line(x.Display!.Range)}{(x.Code == nameof(DiagnosticCode.DuplicateBinding_Kd) ? $">{Line(Assert.Single(x.Related!).Range)}{(x.Note is null ? null : "*")}" : ":" + x.Code)}").Order(StringComparer.Ordinal));

        static int Line(SourceRange? range) => range!.Value.Start.Line + 1;
    }

    private static Compilation Analyze(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        return c;
    }
}
