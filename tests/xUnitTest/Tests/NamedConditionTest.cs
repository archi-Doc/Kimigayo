// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// Named conditions (SPEC 14.10): where `as` names a term, the scope of its name, what a term binds, moves and cleans up, and the records of
// both. ControlFlowRevisionParseTest has their trees, the syntax corpus (tests/diagnostics/syntax.json) the misplaced forms, and
// tests/mir/conditions.kimi their MIR.
public sealed class NamedConditionTest
{
    private const string Find = "func find(id: i32) -> Option<i32> => if id > 0 => .Some(id) else => .None\n";
    private const string Jobs = "struct Job\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => Console.writeLine(\"gone \\(self.id)\")\n" +
        "func open(id: i32) -> Option<Job> => if id > 0 => .Some(Job.init(id)) else => .None\nfunc look(job: ref/Job) => Console.writeLine(\"see \\(job.id)\")\n" +
        "func check(slot: ref/Option<Job>) => Console.writeLine(if slot as job => \"holds \\(job.id)\" else => \"empty\")\n";

    private const string Pets = "open struct Animal\n    public var legs: i32 = 4\nstruct Dog : Animal\n    public var age: i32 = 1\n    public init(age: i32) => self.age = age\n";

    private const string Casts = "open struct Animal\n    public var legs: i32\n    public init(legs: i32) => self.legs = legs\nstruct Dog : Animal\n    public var age: i32\n    public init(age: i32) : base(4) => self.age = age\n    drop => Console.writeLine(\"dog \\(self.age)\")\nstruct Cat : Animal\n    public init() : base(3) => ()\n    drop => Console.writeLine(\"cat\")\n" +
        "func make(n: i32) -> Option<obj/Animal> => if n < 0 => .None else if n == 0 => .Some(Cat.init()@obj@obj/Animal) else => .Some(Dog.init(n)@obj@obj/Animal)\n" +
        "func fill(slot: uniq/Option<obj/Animal>, n: i32) => slot@follow = make(n)\n" +
        "func ask(slot: uniq/Option<obj/Animal>)\n    if slot as dog: objuniq/Dog and dog.age < 9 => dog.age += 1\n    else if slot as cat: objref/Cat => Console.writeLine(\"\\(cat.legs)\")\n    else => fill(slot, 5)\n" +
        "var pets: Array<Option<obj/Animal>> = [make(-1), make(0), make(1), make(9)]\nfor pet in pets@uniq => ask(pet)\nvar slot = make(-1)\nif slot as dog: objref/Dog => () else => fill(slot@uniq, 7)\n" +
        "if make(3) as dog: objuniq/Dog and dog.age > 2 => Console.writeLine(\"old\")\nif make(0) as dog: objref/Dog => () else => Console.writeLine(\"none\")\n" +
        "while slot as dog: objuniq/Dog and dog.age < 9 => dog.age += 1\nlet shared = Dog.init(6)@rc@rc/Animal\nif shared as dog: objref/Dog\n    let other = shared@clone\n    Console.writeLine(\"\\(dog.age)\")";

    private const string Owns = "open struct Animal\n    public var legs: i32\n    public init(legs: i32) => self.legs = legs\nstruct Dog : Animal\n    public var age: i32\n    public init(age: i32) : base(4) => self.age = age\n    drop => Console.writeLine(\"dog \\(self.age)\")\nstruct Cat : Animal\n    public init() : base(3) => ()\n    drop => Console.writeLine(\"cat\")\n" +
        "func make(n: i32) -> Option<obj/Animal> => if n < 0 => .None else if n == 0 => .Some(Cat.init()@obj@obj/Animal) else => .Some(Dog.init(n)@obj@obj/Animal)\n" +
        "func keep(slot: Option<obj/Animal>, kennel: uniq/Array<obj/Dog>)\n    if slot@move as dog: obj/Dog and dog.age < 9 => kennel.append(dog@move)\n    else => Console.writeLine(\"no\")\n" +
        "var kennel: Array<obj/Dog> = []\nkeep(make(-1), kennel@uniq)\nkeep(make(0), kennel@uniq)\nkeep(make(1), kennel@uniq)\nkeep(make(9), kennel@uniq)\n" +
        "let shared: rc/Animal = Dog.init(5)@rc@rc/Animal\nlet other = shared@clone\nif shared@move as dog: rc/Dog => Console.writeLine(\"\\(dog.age)\")\nvar slot = make(2)\nwhile slot@move as dog: obj/Dog => slot = make(dog.age - 1)";

    private const string Fields = "open struct Animal\n    public var legs: i32\n    public init(legs: i32) => self.legs = legs\nstruct Dog : Animal\n    public var age: i32\n    public init(age: i32) : base(4) => self.age = age\n    drop => Console.writeLine(\"dog \\(self.legs) \\(self.age)\")\n" +
        "func read(view: objref/Animal) -> i32 => view.legs\nfunc step(view: objuniq/Animal) => view.legs += 1\nfunc grow(view: objuniq/Animal)\n    require view as dog: objuniq/Dog else => return\n    dog.legs += 10\n    dog.age += 1\n" +
        "var owner = Dog.init(2)@obj\ndo\n    let seen = owner@objref\n    Console.writeLine(\"\\(read(owner@objref/Animal)) \\(seen.legs)\")\nstep(owner@objuniq/Animal)\ndo\n    let own = owner@objuniq\n    own.legs += 1\nConsole.writeLine(\"\\(read(owner@objref/Animal)) \\(owner.legs)\")\ngrow(owner@objuniq/Animal)\nlet pet = owner@move@obj/Animal\nif pet as dog: objref/Dog => Console.writeLine(\"\\(dog.legs) \\(dog.age) \\(pet.legs)\")";

    // SPEC 14.10.1, 14.11, 9.3: a name is visible in the later terms of its condition and in the Body of an `if`'s clause or a `while`, or
    // behind its `require`; not in its own operand, an `else`, a later clause or a failure body, where an outer name is seen. Each invalid
    // row has its valid counterpart above it.
    [Theory]
    [InlineData("func f() -> i32\n    if find(1) as n and find(n + 1) as m and m > n => return m\n    return 0")]
    [InlineData("func f(n: i32) -> i32\n    if find(n) as n => return n\n    return 0")]
    [InlineData("func f() -> i32\n    if find(n) as n => return n\n    return 0", "UnresolvedBinding_Kd: n")]
    [InlineData("func f(n: i32) -> i32\n    if find(1) as n => return n\n    else => return n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    else => return n", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    else if n > 3 => return 3\n    return 0", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    return n", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    var i = 3\n    while i > 0 and find(i) as n\n        i -= n\n    return i")]
    [InlineData("func f() -> i32\n    while find(1) as n => return n\n    return n", "UnresolvedBinding_Kd: n")]
    [InlineData("func f(x: i32) -> i32\n    if find(1) as n == x => return n\n    return 0", "MisplacedSyntax_Kd: as", "UnresolvedBinding_Kd: n")]
    [InlineData("func f() -> i32\n    require not false and find(1) as n else => return 0\n    return n")]
    [InlineData("func f(n: i32) -> i32\n    do\n        require find(n) as n else => return n\n        return n")]
    [InlineData("func f() -> i32\n    require find(1) as n\n    else\n        let g = func () -> i32 => n\n        return g()\n    return n", "UnresolvedBinding_Kd: n")]
    public void ANameIsSeenWhereItsTermHolds(string declarations, params string[] records)
        => Assert.Equal(records, Records(Find + declarations));

    // SPEC 14.10.1, 9.3: the names of one condition are distinct, its Body cannot redeclare them and a `require`'s join the block; a nested
    // block, another clause and another condition may take the name anew.
    [Theory]
    [InlineData("func f() -> i32\n    if find(1) as n and find(2) as m => return n + m\n    return 0")]
    [InlineData("func f() -> i32\n    if find(1) as n and find(2) as n => return n\n    return 0", "DuplicateBinding_Kd: as n")]
    [InlineData("func f() -> i32\n    if find(1) as n\n        if n > 0\n            let n = 3\n            return n\n        else if find(2) as n => return n\n        return n\n    else\n        let n = 4\n        return n")]
    [InlineData("func f() -> i32\n    if find(1) as n\n        let n = 3\n        return n\n    return 0", "DuplicateBinding_Kd: n")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n\n    if find(2) as n => return n\n    while find(3) as n => return n\n    return 0")]
    [InlineData("func f() -> i32\n    require find(1) as n else => return 0\n    require find(2) as m else => return 0\n    return n + m")]
    [InlineData("func f() -> i32\n    require find(1) as n else => return 0\n    require find(2) as n else => return 0\n    return n", "DuplicateBinding_Kd: as n")]
    [InlineData("func f() -> i32\n    require find(1) as n else => return 0\n    let n = 3\n    return n", "DuplicateBinding_Kd: n")]
    [InlineData("func f(n: i32) -> i32\n    require find(n) as n else => return 0\n    return n", "DuplicateBinding_Kd: as n")]
    public void ANameIsDeclaredOnceInItsScope(string declarations, params string[] records)
        => Assert.Equal(records, Records(Find + declarations));

    // SPEC 23.1.2: a term's operand and the uses beside its name are checked, and a use of the name rests on the term.
    [Theory]
    [InlineData("func f() -> i32\n    if missing(1) as n => return n + 1\n    return 0", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f() -> i32\n    if find(1) as n => return n + missing\n    return 0", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f(p: objref/Animal) -> i32\n    if p as dog: objref/Dog and dog.age > missing => return dog.age\n    return p.legs", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f(p: objref/Animal) -> i32\n    if p as dog: objref/Missing and dog.age > 2 => return dog.age\n    return p.legs", "UnresolvedBinding_Kd: Missing")]
    [InlineData("func f(p: objref/Animal) -> i32\n    if missing(p) as dog: objref/Dog and dog.age > 2 => return dog.age\n    return p.legs", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f(n: i32) -> i32\n    require n as dog: objref/Dog else => return 0\n    return dog.age", "TypeMismatch_Kd: n")]
    public void ATermsPartsAreCheckedOnTheirOwn(string declarations, params string[] records)
        => Assert.Equal(records, Records(Find + Pets + declarations));

    // SPEC 14.10.1, 23.1.2: a misplaced `as` is one record, whatever another language's cast writes after it. A term that an `or`, a `not` or
    // parentheses misplace in a condition still declares its name, once for each condition; one anywhere else is a value and declares none, so
    // two casts to one Type repeat nothing.
    [Theory]
    [InlineData("func f(x: i32) -> i64\n    let n = x as i64\n    return n", 1)]
    [InlineData("func f(p: objref/Animal, q: objref/Animal)\n    let a = p as Dog\n    let b = q as Dog", 2)]
    [InlineData("func f(p: objref/Animal)\n    let dog = p as dog: objref/Dog", 1)]
    [InlineData("func f(o: Option<i32>) => _ = o as Option<i64>", 1)]
    [InlineData("func f(x: i32, y: i32) -> i64 => (x as i64) + (y as i64)", 2)]
    [InlineData("func f() -> i32\n    if (find(1) as n) => return n\n    if not (find(2) as n) or n > 2 => return 0\n    while (find(3) as n) => return n\n    return 0", 3)]
    [InlineData("func f(x: i32) -> i32\n    if find(1) as n == x => return 1\n    return 0", 1)]
    [InlineData("func f(p: objref/Animal, q: objref/Animal) -> i32\n    if (p as Dog).age > 1 and (q as Dog).age > 2 => return 1\n    return 0", 2)]
    [InlineData("func f(p: objref/Animal, q: objref/Animal) -> i32\n    require (p as Dog).age > 1 else => return 0\n    require (q as Dog).age > 2 else => return 0\n    return 1", 2)]
    [InlineData("func f(ready: bool) -> i32\n    require find(1) as n and find(2) as m or ready else => return 0\n    return n + m", 2)]
    public void AMisplacedTermIsOneRecord(string declarations, int count)
        => Assert.Equal(Enumerable.Repeat("MisplacedSyntax_Kd: as", count), Records(Find + Pets + declarations));

    // SPEC 14.10.1: a condition that names a term has a scope, which goes with the name when the condition is edited, and comes with it.
    [Fact]
    public void AnEditedConditionTakesItsNameAlong()
    {
        const string Named = Find + "func f() -> i32\n    if true and find(1) as n => return n\n    return 0";
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare("x86_64-pc-windows-msvc"));
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, Named);
        var plain = ParseTestHelper.ParseSuccess(Named.Replace("find(1) as n", "true", StringComparison.Ordinal));
        for (var i = 0; i < 2; i++)
        {
            c.Bind();
            Assert.Empty(c.Binding.Issues);
            var condition = Condition(c.Kotonoha.RootKoto);
            var (term, bare) = (condition.Right, Condition(plain.RootKoto).Right);
            ParseTestHelper.Detach(bare, new CodeBlockKoto(bare.CodeContext));
            Assert.True(KotoHelper.Replace(condition, term, bare));
            c.Bind();
            Assert.Equal([DiagnosticCode.UnresolvedBinding_Kd], c.Binding.Issues.Select(static x => x.Code));
            Assert.True(KotoHelper.Replace(condition, bare, term));
            plain = ParseTestHelper.ParseSuccess(Named.Replace("find(1) as n", "true", StringComparison.Ordinal));
        }

        static BinaryKoto Condition(Koto root) => Assert.IsType<BinaryKoto>(Assert.Single(KotoTree.Walk(root).OfType<IfKoto>(), static x => x.Branches[0].Condition is BinaryKoto { Akind: KotoKind.And }).Branches[0].Condition);
    }

    // SPEC 14.10.1, 15.1.6: the operand is an Option, also behind safe references, and the name has the Type that `.Some(let x)` of a `match`
    // over the same operand gives: a bare Place is borrowed, in its own mode where it holds a `uniq`, and a value or `P@move` is transferred.
    [Theory]
    [InlineData("o: Option<Job>", "o", "ref/Job")]
    [InlineData("o: Option<Job>", "o@move", "Job")]
    [InlineData("o: Option<Job>", "(o@move)", "Job")]
    [InlineData("o: Option<i32>", "o", "ref/i32")]
    [InlineData("o: ref/Option<Job>", "o", "ref/Job")]
    [InlineData("o: uniq/Option<Job>", "o", "uniq/Job")]
    [InlineData("o: uniq/Option<Job>", "o@move", "uniq/Job")]
    [InlineData("o: Option<uniq/Job>", "o@move", "uniq/Job")]
    [InlineData("o: Option<ref/Job>", "o", "ref/ref/Job")]
    [InlineData("o: (Option<Job>, i32)", "o.0", "ref/Job")]
    [InlineData("n: i32", "open(n)", "Job")]
    [InlineData("n: i32", "find(n)", "i32")]
    [InlineData("o: Option<Option<i32>>", "o@move", "Option<i32>")]
    public void ANameIsBoundAsAPayloadIs(string parameter, string operand, string type)
    {
        foreach (var form in new[] { $"if {operand} as x => ()", $"match {operand}\n        .Some(let x) => ()\n        .None => ()" })
        {
            var c = CompilationTestHelper.BindSuccess($"{Find}{Jobs}func f({parameter})\n    {form}");
            var name = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<SyntaxFormKoto>(), static x => x.Akind == KotoKind.BindingPattern && x.Operands[0].ToString() == "x");
            Assert.Equal(type, System.Text.RegularExpressions.Regex.Replace(name.SymbolOf()!.Type!.ToString()!, @"\{[^}]*\}", string.Empty));
        }
    }

    // SPEC 14.10.1, 23.1.2: any other operand is one record at it, on which the name and its uses rest; `not a as x` names a bool.
    [Theory]
    [InlineData("func f(n: i32) -> i32\n    if n as x and x > 2 => return x\n    return 0", "TypeMismatch_Kd: n")]
    [InlineData("func f(r: Result<i32, i32>) -> i32\n    require r as x else => return 0\n    return x", "TypeMismatch_Kd: r")]
    [InlineData("func f(o: Option<i32>) -> i32\n    while not o as x => return x\n    return 0", "TypeMismatch_Kd: not o")]
    [InlineData("func fail() -> Never => $abort(\"no\")\nfunc f() -> i32\n    if fail() as x => return x\n    return 0", "TypeMismatch_Kd: fail()")]
    [InlineData("func f(job: Job)\n    if job@move as x and x.id > 2 => look(x)\n    else => look(job)", "TypeMismatch_Kd: job@move")]
    [InlineData("func f(n: raw/Option<i32>) -> i32\n    if n as x => return 1\n    return 0", "TypeMismatch_Kd: n")]
    public void AnOperandIsAnOption(string declarations, params string[] records)
        => Assert.Equal(records, Records(Find + Jobs + declarations));

    // SPEC 13.6.5, 13.6.1: a checked cast names the object of the handle that its operand selects, through safe references and at most one Option,
    // at the Semantics that is asked, with the Origins of what it borrows: a stored `objref` is Copied, any other handle lends its object. An
    // owning Semantics takes the handle itself.
    [Theory]
    [InlineData("p: obj/Animal", "p", "objref/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: rc/Animal", "p", "objref/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: arc/Animal", "p", "objref/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: objref/Animal", "p", "objref/Dog", PatternAcquisition.Copy)]
    [InlineData("p: ref/(objref{origin a}/Animal)", "p", "objref/Dog", PatternAcquisition.Copy)]
    [InlineData("p: objuniq/Animal", "p", "objref/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: objuniq/Animal", "p", "objuniq/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: uniq/(obj/Animal)", "p", "objuniq/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: uniq/Array<obj/Animal>", "p[0]", "objuniq/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: uniq/Array<obj/Animal>", "p.tryGetUniq(0)", "objuniq/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: uniq/Option<obj/Animal>", "p", "objuniq/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: Option<uniq{origin a}/(obj/Animal)>", "p", "objuniq/Dog", PatternAcquisition.Borrow)]
    [InlineData("p: ref/Option<objref{origin a}/Animal>", "p", "objref/Dog", PatternAcquisition.Copy)]
    [InlineData("p: objref/Animal", "p", "objref/Animal", PatternAcquisition.Copy)]
    [InlineData("p: obj/Dog", "p", "objref/Animal", PatternAcquisition.Borrow)]
    [InlineData("p: obj/Dog", "p", "objref/Cat", PatternAcquisition.Borrow)]
    [InlineData("p: obj/Animal", "p@move", "obj/Dog", PatternAcquisition.Move)]
    [InlineData("p: rc/Animal", "(p@move)", "rc/Dog", PatternAcquisition.Move)]
    [InlineData("p: arc/Animal", "p@clone", "arc/Dog", PatternAcquisition.Move)]
    [InlineData("p: Option<obj/Animal>", "p@move", "obj/Dog", PatternAcquisition.Move)]
    [InlineData("p: uniq/Array<obj/Animal>", "p.pop()", "obj/Dog", PatternAcquisition.Move)]
    [InlineData("p: obj/Dog", "p@move", "obj/Animal", PatternAcquisition.Move)]
    [InlineData("p: obj/Dog", "p@move", "obj/Dog", PatternAcquisition.Move)]
    public void ACastNamesTheObject(string parameter, string operand, string target, PatternAcquisition acquisition)
    {
        var c = MinimalEmissionTest.Analyze($"{Pets}struct Cat : Animal\nfunc f({parameter})\n    if {operand} as x: {target} => ()\npublic func main() => ()\n");
        var term = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<SyntaxFormKoto>(), static x => x.Akind == KotoKind.NamedTerm);
        Assert.Equal(target, System.Text.RegularExpressions.Regex.Replace(term.Operands[1].SymbolOf()!.Type!.ToString()!, @"\{[^}]*\}", string.Empty));
        Assert.True(c.Binding.TryGetMatch(term, out var plan));
        Assert.Equal((BoundPatternKind.Cast, acquisition), (plan!.Positions[^2].Kind, plan.Positions[^1].Acquisition));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 13.6.5, 13.6.1, 15.1.5: what a cast refuses, one record a term: a target that is no `s/D` or no target of `is`, by an alias too (18.2.2),
    // judged before the operand; an operand that is no object handle, or one that no row of an upcast takes to `s`; an access that its path does
    // not grant.
    [Theory]
    [InlineData("func f(n: Option<i32>)\n    if n as x: i32 => ()", "InvalidTypeFormation_Kd: i32")]
    [InlineData("func f(p: objref/Animal)\n    if p as x: ref/Dog => ()", "InvalidTypeFormation_Kd: ref/Dog")]
    [InlineData("func f(p: objref/Animal)\n    if p as x: objref/Dog? => ()", "InvalidTypeFormation_Kd: objref/Dog?")]
    [InlineData("func f<T>(p: objref/Animal, like: ref/T)\n    if p as x: objref/T => ()", "InvalidTypeFormation_Kd: objref/T")]
    [InlineData("struct Loose : Animal\n    Self is not ObjectPayload\nfunc f(p: objref/Animal)\n    if p as x: objref/Loose => ()", "NotObjectPayload_Kd: objref/Loose")]
    [InlineData("func f(p: objref/Animal)\n    if p as x: objref{p}/Dog => ()", "MisplacedSyntax_Kd: objref{p}/Dog")]
    [InlineData("alias Hound = Dog\nalias Held = obj/Hound\nfunc f(p: obj/Animal)\n    if p as x: objref/Hound => ()\n    if p@move as x: Held => ()")]
    [InlineData("alias Seen = objref{static}/Dog\nfunc f(p: objref/Animal)\n    if p as x: Seen => ()", "InvalidTypeFormation_Kd: Seen")]
    [InlineData("contract Kennel\n    associate Item\nstruct S\n    Self is Kennel\n    associate Item is Dog\nalias Kept = S.Item\nfunc f(p: objref/Animal)\n    if p as x: objref/Kept => ()", "InvalidTypeFormation_Kd: objref/Kept")]
    [InlineData("contract Kennel\n    associate Item\nstruct S\n    Self is Kennel\n    associate Item is Dog\nalias Held = obj/S.Item\nfunc f(p: obj/Animal)\n    if p@move as x: Held => ()", "InvalidTypeFormation_Kd: Held")]
    [InlineData("func f(n: i32)\n    if n as x: ref/Dog => ()", "InvalidTypeFormation_Kd: ref/Dog")]
    [InlineData("func f(p: Option<Option<obj/Animal>>)\n    if p as x: objref/Dog => ()", "TypeMismatch_Kd: p")]
    [InlineData("func f(p: ref/Dog)\n    if p as x: objref/Dog => ()", "TypeMismatch_Kd: p")]
    [InlineData("func f(p: objref/Animal)\n    if p as x: objuniq/Dog => ()", "TypeMismatch_Kd: p")]
    [InlineData("func f(p: rc/Animal)\n    if p as x: objuniq/Dog => ()", "TypeMismatch_Kd: p")]
    [InlineData("func f(p: obj/Animal)\n    if p as x: objuniq/Dog => ()", "InvalidAssignment_Kd: p")]
    [InlineData("func f(p: ref/(obj/Animal))\n    if p as x: objuniq/Dog => ()", "SharedPathAccess_Kd: p")]
    [InlineData("func f(p: ref/Array<obj/Animal>)\n    if p.tryGet(0) as x: objuniq/Dog => ()", "SharedPathAccess_Kd: p.tryGet(0)")]
    [InlineData("func f(p: ref/Option<uniq{origin a}/(obj/Animal)>)\n    if p as x: objuniq/Dog => ()", "SharedPathAccess_Kd: p")]
    [InlineData("func f(p: obj/Animal)\n    if p as x: obj/Dog => ()", "TransferRequired_Kd: p")]
    [InlineData("func f(p: ref/(rc/Animal))\n    if p as x: rc/Dog => ()", "TransferRequired_Kd: p")]
    [InlineData("func f(p: uniq/(obj/Animal))\n    if p@move as x: obj/Dog => ()", "TransferRequired_Kd: p@move")]
    [InlineData("func f(p: ref/Array<obj/Animal>)\n    if p.tryGet(0) as x: obj/Dog => ()", "TransferRequired_Kd: p.tryGet(0)")]
    [InlineData("func f(p: rc/Animal)\n    if p@move as x: obj/Dog => ()", "TypeMismatch_Kd: p@move")]
    [InlineData("func f(p: objuniq/Animal)\n    if p@move as x: obj/Dog => ()", "TypeMismatch_Kd: p@move")]
    [InlineData("func f(p: uniq/Array<obj/Animal>)\n    if p[0]@move as x: obj/Dog => ()", "ExclusivePathTake_Kd: p[0]@move")]
    [InlineData("func fail() -> Never => $abort(\"no\")\nfunc look(p: objref/Dog) => ()\nfunc f()\n    if fail() as x: objref/Dog => look(x)", "UninitializedPlace_Kd: look(x)")]
    [InlineData("func fail() -> Never => $abort(\"no\")\nfunc look(p: objuniq/Dog) => ()\nfunc f()\n    if fail() as x: objuniq/Dog => look(x)", "UninitializedPlace_Kd: x")]
    public void ACastRefusesWhatItCannotTake(string declarations, params string[] records)
        => Assert.Equal(records, Records(Pets + declarations));

    // SPEC 13.6.5, 14.10.1: a Type that is no `s/D` is refused with the word what a Type is for there; one that names no struct is not.
    [Theory]
    [InlineData("i32", "a Type is written here only to cast an object")]
    [InlineData("ref/Dog", "a Type is written here only to cast an object")]
    [InlineData("objref/i32", null)]
    public void ATypeIsWrittenOnlyToCastAnObject(string type, string? note)
    {
        var error = Assert.Single(DiagnosticCorpus.Check($"{Find}{Pets}func f()\n    if find(3) as n: {type} => ()\npublic func main() => ()\n").Diagnostics);
        Assert.Equal(("InvalidTypeFormation_Kd", note), (error.Code, error.Note));
    }

    // SPEC 13.6.5 Target completion, 15.8.1: a base of the View Target has the Origins that it has there, and its erasure is judged once, at the
    // cast; any other target has static ones, so what a cast finds may live on, and takes nothing shorter.
    [Theory]
    [InlineData("func f(view: objref/Base) -> Option<ref{static}/i32> => if view as x: objref/Low => .Some(x.kept) else => .None")]
    [InlineData("func f(view: objref/Mid) -> Option<ref{static}/i32> => if view as x: objref/Low => .Some(x.kept) else => .None")]
    [InlineData("func f(view: objref/Low{origin a}) -> Option<ref{a}/i32> => if view as x: objref/Low => .Some(x.kept) else => .None")]
    [InlineData("func f(view: objref/Low) -> Option<ref{static}/i32> => if view as x: objref/Low => .Some(x.kept) else => .None", "UnprovenOriginRelation_Kd: x.kept")]
    [InlineData("func f(view: objuniq/Mid, n: ref/i32)\n    if view as x: objuniq/Low => x.kept = n", "UnprovenOriginRelation_Kd: n")]
    [InlineData("func f(view: objref/Low)\n    if view as x: objref/Mid => ()", "UnprovenConstraint_Kd: view as x: objref/Mid")]
    [InlineData("func f(low: obj/Low)\n    if low as x: objref/Mid and x as y: objref/Low => _ = y.kept", "UnprovenConstraint_Kd: low as x: objref/Mid")]
    public void ACastCompletesItsTarget(string declarations, params string[] records)
        => Assert.Equal(records, Records("open struct Base\n    public init() => ()\nopen struct Mid {origin m} : Base\n    public var kept: ref{m}/i32\n    public init(kept: ref{m}/i32) : base() => self.kept = kept\nstruct Low {origin o} : Mid{o}\n    public init(kept: ref{o}/i32) : base(kept) => ()\n" + declarations));

    // SPEC 13.6.5, 15.8.1: that completion rests on the erasure: whatever a cast finds behind another View than its own Type is Owned. So each way that
    // gives a handle another View asks it: here a Low over a borrowed number that a member of its base would take for one over a `static` one.
    [Theory]
    [InlineData("func f(low: obj/Low)\n    _ = (low@objref/Root).peek()", "UnprovenConstraint_Kd: low@objref/Root")]
    [InlineData("func f(low: obj/Low)\n    _ = low.peek()", "UnprovenConstraint_Kd: low.peek()")]
    [InlineData("func f(low: rc/Low)\n    _ = low.turn()", "UnprovenConstraint_Kd: low.turn()")]
    [InlineData("    public func mine(self: objref/Self)\n        _ = base.peek()", "UnprovenConstraint_Kd: base.peek()")]
    [InlineData("    public func mine(self: objref/Self)\n        _ = self.turn()", "UnprovenConstraint_Kd: self.turn()")]
    [InlineData("    public func mine(self: objref/Self)\n        if self as root: objref/Root => _ = root.peek()", "UnprovenConstraint_Kd: self as root: objref/Root")]
    [InlineData("    public func mine(self: objref/Self)\n        if self as same: objref/Low => _ = same.peek()", "UnprovenConstraint_Kd: same.peek()")]
    [InlineData("    override func turn(self: objref/Self) -> Option<ref{static}/i32> => if self as root: objref/Root => root.peek() else => .None")]
    [InlineData("    public func same(self: objref/Self) -> objref{self}/Low => self\n    override func turn(self: objref/Self) -> Option<ref{static}/i32> => self.same().peek()", "UnprovenConstraint_Kd: self.same().peek()")]
    [InlineData("    override func turn(self: objref/Self) -> Option<ref{static}/i32> => if self as me: objref/Low => (me@objref/Root).peek() else => .None")]
    [InlineData("open struct Mid {origin m} : Root\n    public let held: ref{m}/i32\n    public init(held: ref{m}/i32) : base() => self.held = held\nstruct Deep {origin o} : Mid{o}\n    public init(held: ref{o}/i32) : base(held) => ()\n    override func turn(self: objref/Self) -> Option<ref{static}/i32> => if self as mid: objref/Mid => (mid@objref/Root).peek() else => .None")]
    public void NoOtherViewIsGivenWithoutAnErasure(string declarations, params string[] records)
        => Assert.Equal(records, Records("open struct Root\n    public init() => ()\n    public func peek(self: objref/Self) -> Option<ref{static}/i32> => if self as low: objref/Low => .Some(low.kept) else => .None\n    public virtual func turn(self: objref/Self) -> Option<ref{static}/i32> => .None\nstruct Low {origin o} : Root\n    public let kept: ref{o}/i32\n    public init(kept: ref{o}/i32) : base() => self.kept = kept\n" + declarations));

    // SPEC 14.10.2, 14.10.3: `P@move` transfers P where its term holds, so P is whole where the term fails, and may be Moved wherever it has held:
    // behind the construct, in an `else` that a later term reaches, at the next test of a `while`. Each invalid row stands behind its valid twin.
    [Theory]
    [InlineData("func f(o: Option<Job>)\n    if o@move as job => look(job)\n    else => check(o)")]
    [InlineData("func f(o: Option<Job>)\n    if o@move as job => look(job)\n    check(o)", "MovedPlace_Kd: o")]
    [InlineData("func f(o: Option<Job>)\n    if o@move as job and job.id > 5 => look(job)\n    else => check(o)", "MovedPlace_Kd: o")]
    [InlineData("func f(o: Option<Job>)\n    if o@move as job => look(job)\n    else if o@move as job => look(job)")]
    [InlineData("func f(o: Option<Job>)\n    if o@move as job and job.id > 5 => look(job)\n    else if o@move as job => look(job)", "MovedPlace_Kd: o")]
    [InlineData("func f(o: Option<Job>)\n    var slot = o@move\n    while slot@move as job => slot = open(job.id - 1)\n    check(slot)")]
    [InlineData("func f(o: Option<Job>)\n    while o@move as job => look(job)", "MovedPlace_Kd: o")]
    [InlineData("func f(o: Option<Job>)\n    require o@move as job else\n        check(o)\n        return\n    look(job)")]
    [InlineData("func f(o: Option<Job>)\n    require o@move as job else => return\n    check(o)", "MovedPlace_Kd: o")]
    [InlineData("struct Desk\n    public var last: Option<Job> = .None\nfunc f(desk: uniq/Desk)\n    if desk.last@move as job => look(job)", "ExclusivePathTake_Kd: desk.last@move")]
    [InlineData("struct Desk\n    public var last: Option<Job>\n    public init(last: Option<Job>) => self.last = last@move\n    drop => ()\nfunc f(o: Option<Job>)\n    var desk = Desk.init(o@move)\n    if desk.last@move as job\n        look(job)\n        desk.last = .None")]
    [InlineData("struct Desk\n    public var last: Option<Job>\n    public init(last: Option<Job>) => self.last = last@move\n    drop => ()\nfunc f(o: Option<Job>)\n    var desk = Desk.init(o@move)\n    if desk.last@move as job => look(job)", "MovedPlace_Kd: var desk = Desk.init(o@move)")]
    [InlineData("func f(p: obj/Animal) -> i32\n    if p@move as dog: obj/Dog => return dog.age\n    else => return p.legs")]
    [InlineData("func f(p: obj/Animal) -> i32\n    if p@move as dog: obj/Dog => return dog.age\n    return p.legs")]
    [InlineData("func f(p: obj/Animal) -> i32\n    if p@move as dog: obj/Dog and dog.age > 5 => return dog.age\n    return p.legs", "MovedPlace_Kd: p.legs")]
    [InlineData("func f(p: Option<rc/Animal>) -> i32\n    if p@move as dog: rc/Dog => return dog.age\n    else if p as pet: objref/Animal => return pet.legs\n    return 0")]
    [InlineData("func f(p: obj/Animal)\n    while p@move as dog: obj/Dog => dog.age", "MovedPlace_Kd: p")]
    public void AMovedOperandIsWholeWhereItsTermFails(string declarations, params string[] records)
        => Assert.Equal(records, Records(Jobs + Pets + declarations));

    // SPEC 15.6.2, 14.10.2: the Loan of a term's Subject ends where the term fails and with the last use of its name; a temporary ends with the
    // condition, so no name keeps a borrow of one past it. P of `P@move`, whole where the term fails, keeps there the Loans that its Type holds.
    // Each name has the Origins of its own Subject (15.1.6).
    [Theory]
    [InlineData("func f(jobs: uniq/Array<Job>)\n    if jobs.tryGetUniq(0) as job => look(job)\n    else => jobs.append(Job.init(5))")]
    [InlineData("func f(jobs: uniq/Array<Job>)\n    if jobs.tryGetUniq(0) as job\n        look(job)\n        jobs.append(Job.init(5))")]
    [InlineData("func f(jobs: uniq/Array<Job>)\n    if jobs.tryGetUniq(0) as job\n        jobs.append(Job.init(5))\n        look(job)", "ComparisonLoanConflict_Kd: jobs")]
    [InlineData("func make() -> Array<Job> => [Job.init(1)]\nfunc f()\n    if make().tryGet(0) as job and job.id > 2 => Console.writeLine(\"old\")")]
    [InlineData("func make() -> Array<Job> => [Job.init(1)]\nfunc f()\n    if make().tryGet(0) as job => look(job)", "ComparisonLoanConflict_Kd: make()")]
    [InlineData("func f(jobs: uniq/Array<Job>)\n    let view: Option<uniq/Job> = jobs.tryGetUniq(0)\n    if view@move as job => look(job)\n    else => jobs.append(Job.init(5))")]
    [InlineData("struct Guard {origin q}\n    let jobs: uniq{q}/Array<Job>\n    public init(jobs: uniq{q}/Array<Job>) => self.jobs = jobs\n    drop => ()\nfunc f(jobs: uniq/Array<Job>)\n    let held: Option<Guard> = .Some(Guard.init(jobs))\n    if held@move as guard => ()\n    else => jobs.append(Job.init(5))", "ComparisonLoanConflict_Kd: jobs")]
    [InlineData("func f(o: ref/Option<Job>, other: ref/Job) -> ref{o}/Job\n    other outlives o\n    return if o as job => job else => other")]
    [InlineData("func elder(mine: ref/Option<Job>, spare: ref/Option<Job>) -> Option<ref{mine and spare}/Job>\n    if mine as a and spare as b and a.id > b.id => return .Some(a)\n    else if spare as b => return .Some(b)\n    return .None")]
    [InlineData("func elder(mine: ref/Option<Job>, spare: ref/Option<Job>) -> Option<ref{mine}/Job>\n    if mine as a and spare as b and a.id > b.id => return .Some(a)\n    else if spare as b => return .Some(b)\n    return .None", "UnprovenOriginRelation_Kd: b")]
    public void ALoanEndsWithItsTermsEdge(string declarations, params string[] records)
        => Assert.Equal(records, Records(Jobs + declarations));

    // SPEC 13.6.5, 15.6.2: the name of a cast borrows its object until its last use, where the cast holds; a failed one acquires nothing, so a view
    // that it would conflict with may live on there. A temporary object dies with the condition.
    [Theory]
    [InlineData("func f(given: obj/Animal) -> i32\n    var pet = given@move\n    if pet as dog: objuniq/Dog => dog.age += 1\n    else => pet = Dog.init(2)@obj@obj/Animal\n    return pet.legs")]
    [InlineData("func f(pet: obj/Animal) -> i32\n    if pet as dog: objref/Dog\n        take(pet@move)\n        return dog.age\n    return 0", "ComparisonLoanConflict_Kd: pet")]
    [InlineData("func f(pet: rc/Animal) -> i32\n    if pet as dog: objref/Dog\n        let gone = pet@move\n        return dog.age\n    return 0", "ComparisonLoanConflict_Kd: pet")]
    [InlineData("func f(pet: obj/Dog) -> i32\n    if pet as animal: objref/Animal\n        let gone = pet@move\n        return animal.legs\n    return 0", "ComparisonLoanConflict_Kd: pet")]
    [InlineData("func f(given: obj/Animal) -> i32\n    var pet = given@move\n    let seen = pet@objref\n    if pet as dog: objuniq/Dog => dog.age += 1\n    else => return seen.legs\n    return 0")]
    [InlineData("func f(given: obj/Animal) -> i32\n    var pet = given@move\n    let seen = pet@objref\n    if pet as dog: objuniq/Dog => _ = dog.age\n    return seen.legs", "ComparisonLoanConflict_Kd: pet as dog: objuniq/Dog")]
    [InlineData("func f(pet: obj/Animal) -> ref{static}/i32\n    if pet as dog: objref/Dog => return dog.age@ref\n    return $abort(\"no dog\")", "UnsatisfiedOriginRelation_Kd: dog.age@ref")]
    [InlineData("func f(pet: ref/(obj/Animal)) -> Option<ref/i32> => if pet as dog: objref/Dog => .Some(dog.age@ref) else => .None")]
    [InlineData("func f(pet: obj/Animal) -> i32\n    if pet as dog: objref/Dog\n        let age = func () => dog.age\n        take(pet@move)\n        return age()\n    return 0", "ComparisonLoanConflict_Kd: pet")]
    [InlineData("func f()\n    if Dog.init(2)@obj@obj/Animal as dog: objuniq/Dog and dog.age > 1 => Console.writeLine(\"old\")")]
    [InlineData("func f() -> i32\n    if Dog.init(2)@obj@obj/Animal as dog: objuniq/Dog => return dog.age\n    return 0", "ComparisonLoanConflict_Kd: Dog.init(2)@obj@obj/Animal")]
    [InlineData("func grow(pets: uniq/Array<obj/Animal>)\n    var found: Array<objuniq/Dog> = []\n    for at in 0..pets.length\n        if pets[at] as dog: objuniq/Dog => found.append(dog)\n    for dog in found@uniq => dog.age += 1", "ComparisonLoanConflict_Kd: pets[at]", "ComparisonLoanConflict_Kd: pets[at] as dog: objuniq/Dog")]
    [InlineData("func f(first: obj/Animal, second: obj/Animal, third: obj/Animal)\n    let ageOf = func [first@move] () -> i32\n        if first as dog: objref/Dog => return dog.age\n        return 0\n    var grow = func [var second@move] () -> i32\n        if second as dog: objuniq/Dog\n            dog.age += 1\n            return dog.age\n        return 0\n    let give = func [third@move] () -> i32\n        if third@move as dog: obj/Dog => return dog.age\n        return 0\n    _ = ageOf() + ageOf() + grow() + grow() + give@move()")]
    [InlineData("func f(pet: obj/Animal) -> i32\n    let grow = func [var pet@move] () -> i32\n        if pet as dog: objuniq/Dog\n            dog.age += 1\n            return dog.age\n        return 0\n    return grow()", "InvalidAssignment_Kd: grow")]
    public void ACastsLoanIsThatOfItsObject(string declarations, params string[] records)
        => Assert.Equal(records, Records(Pets + "func take(pet: obj/Animal) => ()\n" + declarations));

    // SPEC 23.1.2: a failed part of a condition, or a construct refused as a whole, is one record of its own. The names of the other terms keep
    // their Types where they are used, and a Move in a term that still stands is judged.
    [Theory]
    [InlineData("func f()\n    if missing() and open(2) as job => look(job)", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f()\n    if open(1) as a and missing(a) and open(a.id) as b\n        look(a)\n        look(b)", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f()\n    while open(1) as a and missing() => look(a)", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f()\n    require open(1) as a and missing() else => return\n    look(a)", "UnresolvedBinding_Kd: missing")]
    [InlineData("func f(o: Option<Job>)\n    if o@move as job and missing() => look(job)\n    check(o)", "UnresolvedBinding_Kd: missing", "MovedPlace_Kd: o")]
    [InlineData("func f(o: Option<Job>) -> i32\n    let n: i32 = if o@move as job and job.id > 1 => \"two\" else => 1\n    check(o)\n    return n", "TypeMismatch_Kd: if o@move as job and job.id > 1 => \"two\" else => 1", "MovedPlace_Kd: o")]
    [InlineData("func f(ready: bool) -> i32\n    let n: i32 = if ready => 1\n    else if open(3) as job and job.id > 1 => \"two\"\n    else => 1\n    return n", "TypeMismatch_Kd: if ready => 1\n    else if open(3) as job and job.id > 1 => \"two\"\n    else => 1")]
    [InlineData("func f() -> i32\n    let n: i32 = while open(3) as job => look(job)\n    return n", "TypeMismatch_Kd: while open(3) as job => look(job)")]
    [InlineData("func f(o: Option<Job>)\n    require o@move as job else => ()\n    look(job)\n    check(o)", "RequireFallthrough_Kd: ()", "MovedPlace_Kd: o")]
    [InlineData("func f()\n    require missing() and open(2) as job else => ()\n    look(job)", "UnresolvedBinding_Kd: missing", "RequireFallthrough_Kd: ()")]
    [InlineData("func f(p: objref/Animal) -> i32\n    let n: i32 = if p as dog: objref/Dog and dog.age > 1 => \"two\" else => 1\n    return n", "TypeMismatch_Kd: if p as dog: objref/Dog and dog.age > 1 => \"two\" else => 1")]
    [InlineData("func f(given: obj/Animal) -> i32\n    var pet = given@move\n    let n: i32 = while pet as dog: objuniq/Dog => dog.age += 1\n    return n", "TypeMismatch_Kd: while pet as dog: objuniq/Dog => dog.age += 1")]
    [InlineData("func f(p: objref/Animal) -> i32\n    require p as dog: objref/Dog else => ()\n    return dog.age", "RequireFallthrough_Kd: ()")]
    [InlineData("contract Same\n    func same(self: ref/Self, other: ref/Self) -> bool\nstruct Bad : Animal\n    Self is Same\nfunc f(p: objref/Bad) -> bool => if p as bad: objref/Bad => true else => false", "MissingContractImplementation_Kd: Self is Same")]
    [InlineData("contract Same\n    func same(self: ref/Self, other: ref/Self) -> bool\nstruct Bad : Animal\n    Self is Same\nfunc f(p: objref/Animal) -> bool => if p as bad: objref/Bad => true else => false", "MissingContractImplementation_Kd: Self is Same")]
    public void AFailureBesideATermIsOneRecord(string declarations, params string[] records)
        => Assert.Equal(records, Records(Jobs + Pets + declarations));

    // IMPL A.4: past the syntax nesting limit the name of a term is cut; the limit has its records alone.
    [Fact]
    public void AConditionPastTheNestingLimitHasItsRecordAlone()
    {
        var terms = string.Join(" and ", Enumerable.Range(0, 1200).Select(static x => $"find({x}) as n{x}"));
        Assert.Equal(["NestingLimit_Kd"], Records($"{Find}func f() -> i32\n    if {terms} => return 1\n    return 0").Select(static x => x.Split(':')[0]).Distinct());
    }

    // SPEC 14.10.2, 16.2.1: where a term fails, the condition's temporaries go in reverse order and then the names, before the `else` or the failure
    // body; where all hold, the names of an `if` and a `while` go with the Body, and those of a `require` with the block, in its order. A `try` that
    // leaves a later term destroys the names before it.
    [Theory]
    [InlineData(
        "Clauses",
        "func run(a: i32, b: i32)\n    if Job.init(8).id > a and open(a) as x and Job.init(9).id > b and open(b) as y => Console.writeLine(\"both\")\n    else if open(a + 1) as z => look(z)\n    else => Console.writeLine(\"none\")\nrun(1, 2)\nrun(1, 0)\nrun(-1, 0)",
        "gone 9\ngone 8\nboth\ngone 2\ngone 1\ngone 9\ngone 8\ngone 1\nsee 2\ngone 2\ngone 8\nnone\n")]
    [InlineData(
        "Loop",
        "var n = 4\nlabel outer: loop\n    n -= 1\n    while open(n) as job\n        if open(job.id - 2) as low\n            look(low)\n            n -= 1\n            continue\n        exit to outer\nConsole.writeLine(\"end\")",
        "see 1\ngone 1\ngone 3\ngone 2\nend\n")]
    [InlineData(
        "Require",
        "func run(id: i32)\n    let first = Job.init(9)\n    defer => Console.writeLine(\"late\")\n    require open(1) as a and open(id) as b else\n        Console.writeLine(\"no\")\n        return\n    let last = Job.init(8)\n    defer => look(b)\n    Console.writeLine(\"yes\")\nrun(2)\nrun(0)",
        "yes\nsee 2\ngone 8\ngone 2\ngone 1\nlate\ngone 9\ngone 1\nno\nlate\ngone 9\n")]
    [InlineData(
        "Moves",
        "struct Desk\n    public var last: Option<Job>\n    public init(last: Option<Job>) => self.last = last@move\nfunc run(id: i32)\n    var desk = Desk.init(open(id))\n    if desk.last@move as job and job.id > 1 => look(job)\n    else => Console.writeLine(\"no\")\n    desk.last = open(id + 1)\n    if (desk.last@move) as job => look(job)\n    else => check(desk.last)\nrun(2)\nrun(1)\nrun(-1)",
        "see 2\ngone 2\nsee 3\ngone 3\ngone 1\nno\nsee 2\ngone 2\nno\nempty\n")]
    [InlineData(
        "Try",
        "func weight(known: bool) -> Option<i32> => if known => .Some(3) else => .None\nfunc load(known: bool) -> Option<i32>\n    if open(1) as job and try weight(known) > 2\n        Console.writeLine(\"load\")\n        return .Some(job.id)\n    return .None\n_ = load(true)\n_ = load(false)",
        "load\ngone 1\ngone 1\n")]
    public void ConditionsCleanUpInOrder(string name, string source, string expected)
        => ScalarEmissionTest.EmitFixture("NamedCondition" + name, Jobs + source, expected);

    // SPEC 13.6.5, 14.10.2, 16.3.2: whether a cast borrows its object or takes the handle, and whether its condition holds or fails, each object
    // is destroyed and freed once. The count: the objects made (nine, seven, one) and, but in the last, the storage of one Array. `Fields` reads and
    // writes an inherited Field through a base view, a view of the derived struct and a checked cast (SPEC 13.6.1, 13.6.5).
    [Theory]
    [InlineData("Casts", Casts, "3\ndog 9\ndog 3\nold\ncat\nnone\n6\ndog 6\ndog 9\ndog 5\ndog 2\ncat\ndog 5\n", 10)]
    [InlineData("Owns", Owns, "no\nno\ncat\ndog 9\nno\n5\ndog 2\ndog 1\ncat\ndog 5\ndog 1\n", 8)]
    [InlineData("Fields", Fields, "4 4\n6 6\n16 3 16\ndog 16 3\n", 1)]
    public void ConditionsFreeTheirObjects(string name, string source, string expected, int allocations)
        => NativeAllocationAudit.WriteFixture("NamedCondition" + name, source, allocations, allocations, NativeAllocationAudit.Bound.Any, expected);

    private static string[] Records(string declarations) => RawPointerSyntaxTest.Records(declarations);
}
