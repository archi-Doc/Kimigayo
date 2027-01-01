// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Compiler.Target;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>The parser's record of written declarations (<see cref="WrittenDeclarations"/>): compared with the tree over every stored
/// program, then rule by rule.</summary>
public sealed class WrittenDeclarationsTest
{
    // Every kind of node is on one of the two lists. A new kind of declaration calls TokenReader.Declare and joins Named, so that Declared
    // finds its Name; a node that writes no declaration joins the other list.
    private static readonly KotoKind[] Named =
    [
        KotoKind.Contract, KotoKind.Enum, KotoKind.Group, KotoKind.Struct, KotoKind.Function, KotoKind.Alias, KotoKind.Property, KotoKind.EnumCase, KotoKind.AssociatedType, KotoKind.Is,
    ];

    private static readonly KotoKind[] Unnamed =
    [
        KotoKind.Invalid, KotoKind.Error, KotoKind.Field, KotoKind.BoolLiteral, KotoKind.CharLiteral, KotoKind.NumberLiteral, KotoKind.StringLiteral, KotoKind.ArrayLiteral,
        KotoKind.DictionaryLiteral, KotoKind.IdentifierName, KotoKind.TypeSemantics, KotoKind.OptionalType, KotoKind.Try, KotoKind.Discard, KotoKind.Attribute, KotoKind.Macro,
        KotoKind.Reference, KotoKind.Dereference, KotoKind.FromEndIndex, KotoKind.PrefixPlus, KotoKind.PrefixMinus, KotoKind.Not, KotoKind.Parenthesized, KotoKind.MemberAccess,
        KotoKind.Index, KotoKind.Asterisk, KotoKind.Conversion, KotoKind.Slash, KotoKind.Percent, KotoKind.Plus, KotoKind.Minus, KotoKind.LessThanLessThan,
        KotoKind.GreaterThanGreaterThan, KotoKind.LessThan, KotoKind.LessThanEquals, KotoKind.GreaterThan, KotoKind.GreaterThanEquals, KotoKind.EqualsEquals,
        KotoKind.ExclamationEquals, KotoKind.Ampersand, KotoKind.Caret, KotoKind.Bar, KotoKind.And, KotoKind.Or, KotoKind.Equals, KotoKind.PlusEquals, KotoKind.MinusEquals,
        KotoKind.AsteriskEquals, KotoKind.SlashEquals, KotoKind.PercentEquals, KotoKind.AmpersandEquals, KotoKind.CaretEquals, KotoKind.BarEquals,
        KotoKind.LessThanLessThanEquals, KotoKind.GreaterThanGreaterThanEquals, KotoKind.Invocation, KotoKind.Generics, KotoKind.Range, KotoKind.CodeBlock, KotoKind.If,
        KotoKind.CompileTimeSwitch, KotoKind.Match, KotoKind.While, KotoKind.Return, KotoKind.Exit, KotoKind.Continue, KotoKind.TupleType, KotoKind.FunctionType, KotoKind.For,
        KotoKind.Loop, KotoKind.Yield, KotoKind.PropertyAccessor, KotoKind.Labeled, KotoKind.UnitLiteral, KotoKind.InterpolatedString, KotoKind.TupleLiteral, KotoKind.UnsafeBlock,
        KotoKind.DeferredBlock, KotoKind.NullLiteral, KotoKind.ParenthesizedType, KotoKind.FixedArrayType, KotoKind.LengthParameter, KotoKind.RootName, KotoKind.InferredCase,
        KotoKind.ConditionalConformance, KotoKind.BindingPattern, KotoKind.CasePattern, KotoKind.TuplePattern, KotoKind.NamedTerm, KotoKind.Require, KotoKind.ConstructorReference,
        KotoKind.InferredType, KotoKind.GenericParameter, KotoKind.Do, KotoKind.TestVerification, KotoKind.OriginRelation, KotoKind.OriginApplication, KotoKind.EffectBound,
        KotoKind.NoInit, KotoKind.BaseReference, KotoKind.CaptureEntry, KotoKind.Omega,
    ];

    private static readonly Kimigayo Service = Kimigayo.CreateSilent();

    [Fact]
    public void EveryKindOfNodeIsKnown()
        => Assert.Equal(Enum.GetValues<KotoKind>(), Named.Concat(Unnamed).Order());

    [Fact]
    public void TheListEqualsTheTree()
    {
        var programs = Programs();
        Assert.True(programs.Length > 1300, $"{programs.Length} programs.");
        var differences = programs.AsParallel().SelectMany(static x => Differences(x.Source).Select(y => $"{x.Name}: {y}")).Order(StringComparer.Ordinal).ToArray();
        Assert.True(differences.Length == 0, string.Join('\n', differences.Take(50)));
    }

    // What a target or a project selects is no fact of the text.
    [Fact]
    public void TheListIsTheSameForEachTarget()
        => Assert.Empty(Programs().AsParallel().Where(static x =>
        {
            var alone = List(x.Source, WrittenDeclarations.Of(Service, new("p.kimi", x.Source)));
            return new[] { TargetProfile.Windows.Target, "x86_64-unknown-linux-gnu" }.Any(target => List(x.Source, Of(x.Source, target).Written) != alone);
        }).Select(static x => x.Name));

    // The library's own files are read as they are under its mark, but that a declaration which the compiler implements misses its body there.
    [Fact]
    public void ALibraryFileIsReadAsAnyText()
    {
        foreach (var file in Directory.GetFiles(DiagnosticCorpus.RepositoryPath("src", "Kimi", "Library"), "*.kimi"))
        {
            var document = new SourceDocument(file, File.ReadAllText(file));
            var compilation = new Compilation(Service, new Project(Service));
            var marked = WrittenDeclarations.Of(Kotonoha.ForKimiLibrary(compilation, "compiler://Kimi/test"), document);
            var alone = WrittenDeclarations.Of(Service, document);
            Assert.True(marked.Complete, file);
            Assert.NotEmpty(marked.Items);
            Assert.Equal(marked.Items.Select(Ranges), alone.Items.Select(Ranges));

            // A constructor takes no Attribute elsewhere, so a comment above one is not its own there (SPEC 2.3, 6.7).
            Assert.All(marked.Items.Zip(alone.Items).Where(static x => x.First.Start != x.Second.Start), x => Assert.StartsWith("#Lang", document.SourceText[x.Second.Start..]));
        }
    }

    // As the sources that the compiler holds: a declaration without a Body is whole there, its comment is its own, and what speaks to the implementation alone is no
    // Attribute of it. `#Unsupported` is one.
    [Fact]
    public void TheLibraryIsReadAsTheLibrary()
    {
        var read = KimiLibrary.Texts.Select(static x => (x.Path, x.Text, Written: SourceContent.FromLibrary(x.Path, x.Text).Declarations(Service))).ToArray();
        Assert.Equal(Directory.GetFiles(DiagnosticCorpus.RepositoryPath("src", "Kimi", "Library"), "*.kimi").Length, read.Length);
        Assert.All(read, static x => Assert.True(x.Written.Complete && x.Written.Items.All(static y => y is { Guessed: false, Name.Length: > 0 }), x.Path));
        Assert.Equal(["#Layout", "#LibraryImport", "#Unsupported"], read.SelectMany(static x => x.Written.Items.SelectMany(static y => y.Attributes, (_, y) => Text(x.Text, y).Split('(')[0])).Distinct().Order(StringComparer.Ordinal));
        var array = read.Single(static x => x.Path.EndsWith("/Array.kimi", StringComparison.Ordinal));
        var constructor = array.Written.Items.First(static x => x.Introducer == TokenKind.Init);
        Assert.Equal("public init(! capacity: isize)", Text(array.Text, SourceSpan.FromBounds(constructor.Header, constructor.SignatureEnd)));
        Assert.StartsWith("/// Creates an empty Array", Text(array.Text, constructor.Comment), StringComparison.Ordinal);
    }

    // Its Conditions have the values of its freeze, whatever the project's: a file is excluded for a target that another one selects it for.
    [Fact]
    public void TheLibraryExcludesWhatItsFreezeDoes()
    {
        foreach (var target in new[] { "x86_64-pc-windows-msvc", "x86_64-unknown-linux-gnu", "x86_64-unknown-none-elf" })
        {
            var conditions = Compilation.LibraryConditions(target)!;
            Assert.Equal(KimiLibrary.Unfrozen(TargetTriple.Parse(target), Service, new Project(Service)).Variables.OrderBy(static x => x.Key), conditions.OrderBy(static x => x.Key));
            Assert.Equal(
                target == TargetProfile.Windows.Target ? [] : ["Time.kimi", "Windows.kimi"],
                KimiLibrary.Texts.Where(x => SourceContent.FromLibrary(x.Path, x.Text).Excluded(Service, conditions).Parts.Any(y => Text(x.Text, y.Directive) == "windows")).Select(static x => x.Path.Split('/')[^1]).Order(StringComparer.Ordinal));
        }

        Assert.Null(Compilation.LibraryConditions("nowhere"));
    }

    [Theory]
    [InlineData("struct Box<T>\n    public let value: T\nfunc first() -> Box<i32>=> Box.init(1)\nlet box = first()", true, "Box<T>: [struct Box<T>] {public let value: T}", "value: [public let value: T]", "first(): [func first() -> Box<i32>] {Box.init(1)}")]
    [InlineData("struct Box\n    func total(self -> i32\n        return 1\n    func other(self) -> i32 => bad", false, "Box: [struct Box] {func total(self -> i32 / return 1 / func other(self) -> i32 => bad}", "total(self)?: [func total(self -> i32 / return 1]", "other(self): [func other(self) -> i32] {bad}")]
    [InlineData("pubic struct Point\n    public let x: i32\ngroup Shapes\n    pubic struct Line\n        let y: i32\n    let z: i32 = 0", false, "?: [pubic struct Point / public let x: i32]", "Shapes: [group Shapes] {pubic struct Line / let y: i32 / let z: i32 = 0}", "?: [pubic struct Line / let y: i32]", "z: [let z: i32 = 0]")]
    [InlineData("#if linux\n    pubic struct Point\nstruct A", false, "?: [pubic struct Point]", "A: [struct A]")]
    [InlineData("struct A\n    let x: i32\n/* open\nstruct B", false, "A: [struct A] {let x: i32}", "x: [let x: i32]")]
    [InlineData("func f() => 1\n\n// far\n/*\nfunc g() => 2", false, "f(): [func f()] {1}")]
    [InlineData("group G\n    func f()\n        /* open\n        b()\nfunc g() => 2", false, "G: [group G] {func f()}", "f()?: [func f()]")]
    [InlineData("func f(\n    a: i32,\n    /* open\n    b: i32) => 1", false, "f(i32)?: [func f( / a: i32,]")]
    [InlineData("func f() => \"abc\n/* open\nfunc g() => 1", false, "f()?: [func f()] {\"abc}")]
    [InlineData("group G\n    func f() => \"abc\n    /* open", false, "G?: [group G] {func f() => \"abc}", "f()?: [func f()] {\"abc}")]
    [InlineData("func f() => 1 /* one */ /* open", false, "f(): [func f()] {1}")]
    [InlineData("func f() => /* open", false, "f()?: [func f() =>]")]
    [InlineData("/* open\nfunc f() => 1", false)]
    [InlineData("pubic /* open", false, ": [pubic]")]
    [InlineData("/// far\n#if windows\n/// f's\n#Test\nfunc f() => ()\n#if custom\n    /// g's\n    func g() => ()", true, "f(): #if windows / /// f's / #Test / [func f()] {()}", "g(): /// g's / [func g()] {()}")]
    [InlineData("/// G's\ngroup G\n\n    /// H's\n    /// too\n    group H\n        /// f's\n        #Test\n        func f()\n            // none\n            /// g's\n            func g() => ()\n            g()\n        /// h's\n        func h()\n            /// a's\n            let a = 1\n    // none\nstruct S\n    // none\n    let x: i32", true, "G: /// G's / [group G] {/// H's / /// too / group H / /// f's / #Test / func f() / // none / /// g's / func g() => () / g() / /// h's / func h() / /// a's / let a = 1}", "H: /// H's / /// too / [group H] {/// f's / #Test / func f() / // none / /// g's / func g() => () / g() / /// h's / func h() / /// a's / let a = 1}", "f(): /// f's / #Test / [func f()] {/// g's / func g() => () / g()}", "g(): /// g's / [func g()] {()}", "h(): /// h's / [func h()] {let a = 1}", "S: [struct S] {let x: i32}", "x: [let x: i32]")]
    [InlineData("struct S : B\n    let x: i32 = 5\n        private get\n    computed y: i32\n        get() => 1\n    public init(limit: i32 ! x: ref/i32 = 1) : base(func (y: i32) -> i32\n        func deep() => ()\n        y\n    )\n        self.x = limit\n    drop => ()", true, "S: [struct S : B] {let x: i32 = 5 / private get / computed y: i32 / get() => 1 / public init(limit: i32 ! x: ref/i32 = 1) : base(func (y: i32) -> i32 / func deep() => () / y / ) / self.x = limit / drop => ()}", "x: [let x: i32 = 5] {private get}", "y: [computed y: i32] {get() => 1}", "init(i32, ref/i32): [public init(limit: i32 ! x: ref/i32 = 1) : base(func (y: i32) -> i32 / func deep() => () / y / )] {self.x = limit}", "deep(): [func deep()] {()}", "drop: [drop] {()}")]
    [InlineData("contract C\n    associate Item{origin a} for ref{a}/Self\n        a outlives a\n    associate Next is Copy\n    property z: i32 has get, set\n    func zip<s/T, length N>(self, key as k: (s/T)) -> i32\n        T is Copy", true, "C: [contract C] {associate Item{origin a} for ref{a}/Self / a outlives a / associate Next is Copy / property z: i32 has get, set / func zip<s/T, length N>(self, key as k: (s/T)) -> i32 / T is Copy}", "Item: [associate Item{origin a} for ref{a}/Self] {a outlives a}", "Next: [associate Next is Copy]", "z: [property z: i32 has get, set]", "zip<s/T, length N>(self, (s/T)): [func zip<s/T, length N>(self, key as k: (s/T)) -> i32] {T is Copy}")]
    [InlineData("struct S\n    S is C\n    associate P.C.Item{origin a} is ref{a}/i32\n    Self is Copy when i32 is Copy\n        associate Item is i32\nenum E\n    Red\n    Green(i32, i32)", true, "S: [struct S] {S is C / associate P.C.Item{origin a} is ref{a}/i32 / Self is Copy when i32 is Copy / associate Item is i32}", "P.C.Item: [associate P.C.Item{origin a} is ref{a}/i32]", "Item: [associate Item is i32]", "E: [enum E] {Red / Green(i32, i32)}", "Red: [Red]", "Green: [Green(i32, i32)]")]
    [InlineData("alias Kimi.Text\nalias Short = Text.View\nrootgroup A.B\n    func f()\n        let a = 1\n        func g<T>(x: T) -> T => x\n        g<i32>(a)\nfunc zero<T>() -> T\nspecialize func zero<i32>() -> i32 => 0", false, "Short: [alias Short = Text.View]", "A.B: [rootgroup A.B] {func f() / let a = 1 / func g<T>(x: T) -> T => x / g<i32>(a)}", "f(): [func f()] {let a = 1 / func g<T>(x: T) -> T => x / g<i32>(a)}", "g<T>(T): [func g<T>(x: T) -> T] {x}", "zero<T>()?: [func zero<T>() -> T]", "zero<i32>(): [specialize func zero<i32>() -> i32] {0}")]
    [InlineData("struct S\n    func f() => 1 2\n    public\n    func #Test g() => ()\n    func 5() => ()", false, "S: [struct S] {func f() => 1 2 / public / func #Test g() => () / func 5() => ()}", "f(): [func f()] {1}", "?: [2]", "g()?: public / [func #Test g()] {()}", "?: [func 5() => ()]")]
    [InlineData("struct B : A\n    init() : foo( => ()\nfunc main() => ()", false, "B: [struct B : A] {init() : foo( => ()}", "init()?: [init() : foo(] {()}", "main(): [func main()] {()}")]
    [InlineData("struct S\n    let x: i32 = 5 junk\n        private get", false, "S: [struct S] {let x: i32 = 5 junk / private get}", "x?: [let x: i32 = 5 junk] {private get}")]
    [InlineData("struct S\n    public abstract func f()\n        g()\n    let x: i32\nvirtual struct T\n    let y: i32", false, "S: [struct S] {public abstract func f() / g() / let x: i32}", "?: [public abstract func f() / g()]", "x: [let x: i32]", "?: [virtual struct T / let y: i32]")]
    [InlineData("struct ) P\n    let x: i32", false, "P?: [struct ) P] {let x: i32}", "x: [let x: i32]")]
    [InlineData("func name() -> string => \"Kimigayo\nfunc age() -> i32 => 3", false, "name()?: [func name() -> string] {\"Kimigayo}", "age(): [func age() -> i32] {3}")]
    [InlineData("struct S\n    func c() -> char => 'a\n    let s: string = \"abc\nfunc d() => ()", false, "S?: [struct S] {func c() -> char => 'a / let s: string = \"abc}", "c()?: [func c() -> char] {'a}", "s?: [let s: string = \"abc]", "d(): [func d()] {()}")]
    [InlineData("func f() -> string => \"n \\(g(1)\"\nfunc h() => ()", false, "f()?: [func f() -> string] {\"n \\(g(1)\"}", "h(): [func h()] {()}")]
    [InlineData("func h(n: i32) => print(\"n = \\(n\")\nfunc g() => ()", false, "h(i32)?: [func h(n: i32)] {print(\"n = \\(n\")}", "g(): [func g()] {()}")]
    [InlineData("struct S\n    \"n \\(g(1)\"\nfunc d() => '", false, "S?: [struct S] {\"n \\(g(1)\"}", "?: [\"n \\(g(1)\"]", "d()?: [func d()] {'}")]
    [InlineData("struct Account\n    public\n        let id: i32\n        let name: string\n    private\n        let balance: i32\n    /// s\n    #Test\n    func show(self: ref/Self) => ()\n    public\n    func g() => ()", false, "Account: [struct Account] {public / let id: i32 / let name: string / private / let balance: i32 / /// s / #Test / func show(self: ref/Self) => () / public / func g() => ()}", "?: [public / let id: i32 / let name: string]", "?: [private / let balance: i32]", "show(ref/Self): /// s / #Test / [func show(self: ref/Self)] {()}", "g(): public / [func g()] {()}")]
    [InlineData("struct S\n    func g() => )\n    func h() => else\n    let x: i32", false, "S: [struct S] {func g() => ) / func h() => else / let x: i32}", "g()?: [func g() =>]", "?: [)]", "h()?: [func h() =>]", "?: [else]", "x: [let x: i32]")]
    [InlineData("func f() => 1 2\nfunc g() => )\nfunc h() =>\n    a()\nfunc main()\n    func k() => 1 2\n    k() 3", false, "f(): [func f()] {1}", "?: [2]", "g()?: [func g() =>]", "?: [)]", "h()?: [func h() =>]", "main(): [func main()] {func k() => 1 2 / k() 3}", "k(): [func k()] {1}", "?: [2]")]
    [InlineData("func f() => \"n \\(g(1)\"\nfunc h() => print(\"x\")\nfunc k() => 1", false, "f()?: [func f() =>]", "?: [\"n \\(g(1)\" / func h() => print(\"x\")]", "k(): [func k()] {1}")]
    [InlineData("struct S\n    func f() =>\n        a()\n    func g() => ()", false, "S: [struct S] {func f() => / a() / func g() => ()}", "f()?: [func f() =>]", "?: [a()]", "g(): [func g()] {()}")]
    [InlineData("func f(x: (i32), y: ((i32) -> i32), w: (i32)?) -> Box<Box<i32>>=> g(x)", true, "f((i32), ((i32) -> i32), (i32)?): [func f(x: (i32), y: ((i32) -> i32), w: (i32)?) -> Box<Box<i32>>] {g(x)}")]
    [InlineData("struct Box<T is Copy and P,\n    U is not Q> : B\n    let x: T\nfunc f<s/T, V is P and\n    Copy, length N>(x: V) -> V => x\nenum E<T is P>\n    One(T)", true, "Box<T, U>: [struct Box<T is Copy and P, / U is not Q> : B] {let x: T}", "x: [let x: T]", "f<s/T, V, length N>(V): [func f<s/T, V is P and / Copy, length N>(x: V) -> V] {x}", "E<T>: [enum E<T is P>] {One(T)}", "One: [One(T)]")]
    [InlineData("enum E\n    a\u0301\n    Red junk\n    Blue\n        1", false, "E: [enum E] {a\u0301 / Red junk / Blue / 1}", "?: [a\u0301]", "Red: [Red]", "?: [junk]", "Blue: [Blue] {1}")]
    [InlineData("func f() =>\nfunc g() => \"\\(func () -> i32\n    func h() => 1\n    h()\n)\"", false, "f()?: [func f() =>]", "g(): [func g()] {\"\\(func () -> i32 / func h() => 1 / h() / )\"}", "h(): [func h()] {1}")]
    public void EachRuleOfTheRecordHolds(string source, bool complete, params string[] expected)
    {
        var written = WrittenDeclarations.Of(Service, new("p.kimi", source));
        Assert.Equal(string.Join('\n', expected), List(source, written));
        Assert.Equal(complete, written.Complete);
    }

    // Each #if with what it controls: [from its # to the end of its Condition] {what stands behind that, to the end}.
    [Theory]
    [InlineData("#Test\n#if windows // here\nfunc f() => 1\nfunc g() => 2", "[#if windows] { // here / func f() => 1}")]
    [InlineData("#if (os == \"linux\"\n    or os == \"macos\")\n    func f() => 1\n\n    func g() => 2\nfunc h() => 3", "[#if (os == \"linux\" / or os == \"macos\")] { / func f() => 1 /  / func g() => 2}")]
    [InlineData("#if linux or\n    debug\nfunc f() => 1", "[#if linux or] { / debug}")]
    [InlineData("#if linux\n#if debug\nfunc f() => 1\nfunc g() => 2", "[#if linux] { / #if debug / func f() => 1}", "[#if debug] { / func f() => 1}")]
    [InlineData("#if linux\n#if debug\n    func f() => 1\nfunc g() => 2", "[#if linux] { / #if debug / func f() => 1}", "[#if debug] { / func f() => 1}")]
    [InlineData("#if windows\n    a()\n    #if linux\n        b()\n    c()\nd()", "[#if windows] { / a() / #if linux / b() / c()}", "[#if linux] { / b()}")]
    [InlineData("#if linux\ngroup G\n    #if debug\n    let x: i32 = 1 // x\n    // none\nlet y = 2", "[#if linux] { / group G / #if debug / let x: i32 = 1}", "[#if debug] { / let x: i32 = 1}")]
    [InlineData("func f()\n    #if debug\n        func t() => 1\n    a()", "[#if debug] { / func t() => 1}")]
    [InlineData("#if debug\n    #switch\n        #case linux\n            #if x86\n                a()\n        #case _\n            b()\nc()", "[#if debug] { / #switch / #case linux / #if x86 / a() / #case _ / b()}", "[#if x86] { / a()}")]
    [InlineData("#if linux\n    pubic struct Point\n        let x: i32\nstruct A", "[#if linux] { / pubic struct Point / let x: i32}")]
    [InlineData("#if linux\npubic struct Point\n    let x: i32\nstruct A", "[#if linux] { / pubic struct Point / let x: i32}")]
    [InlineData("#if linux\nvirtual struct T\n    let y: i32\nstruct A", "[#if linux] { / virtual struct T / let y: i32}")]
    [InlineData("group G\n    func f() => 1\n    #if linux\nfunc g() => 2", "[#if linux] {}")]
    [InlineData("#if linux\npublic\nfunc f() => 1\nfunc g() => 2", "[#if linux] { / public / func f() => 1}")]
    [InlineData("func f()\n    if a\n        #if linux\n    else\n        b()", "[#if linux] {}")]
    [InlineData("#if linux junk\nfunc f() => 1\nfunc g() => 2", "[#if linux] { junk / func f() => 1}")]
    [InlineData("#if\nfunc f() => 1\nfunc g() => 2", "[#if] { / func f() => 1}")]
    [InlineData("#if os == \"linux\nfunc f() => 1\nfunc g() => 2", "[#if os == \"linux] { / func f() => 1}")]
    [InlineData("#if linux\n    func f() => 1\n/* open\nfunc g() => 2", "[#if linux] { / func f() => 1}")]
    [InlineData("#case linux\n    #if debug\n        func f() => 1", "[#if debug] { / func f() => 1}")]
    [InlineData("func f() => 1\n#if linux", "[#if linux] {}")]
    [InlineData("#switch\n    #case windows\n        a()\n    #if debug\n    #case linux\n        #if x86\n            b()\n    #case _\n        c()\nd()", "[#if debug] {}", "[#if x86] { / b()}")]
    public void EachDirectiveIsListed(string source, params string[] expected)
    {
        var written = WrittenDeclarations.Of(Service, new("p.kimi", source));
        Assert.Equal(expected, written.Directives.Select(x => $"[{Text(source, SourceSpan.FromBounds(x.Start, x.ConditionEnd))}] {{{Text(source, SourceSpan.FromBounds(x.ConditionEnd, x.End))}}}"));
    }

    // What a declaration's use may rely on, in the order of the text: Name: access | comment | Attributes | {clauses}. The access is `-` where the
    // production takes none and `default` where none is written; a conditional conformance has its members' premise before the end of its block.
    [Theory]
    [InlineData("/// B's\n/// too\n#Test\npublic struct B\n    private var a: i32\n    /* p */\n    protected internal let b: i32\n    private protected func c()\n    func d()\n    open struct E", "B: Public | /// B's / /// too | #Test", "a: Private", "b: ProtectedOrInternal", "c: ProtectedAndInternal", "d: default", "E: default")]
    [InlineData("enum E\n    /// r's\n    Red\n    Green(i32)\n    public func f(self) => ()", "E: default", "Red: - | /// r's", "Green: -", "f: Public")]
    [InlineData("contract C\n    property x: i32 has get\n    func f(self)\n        Self is Copy\n    associate T is Copy\nopen struct A\n    virtual func g(self) => ()\nstruct B : A\n    override func g(self) => ()\n    drop => ()\n    public init() => ()", "C: default", "x: -", "f: - | {Self is Copy}", "T: -", "A: default", "g: default", "B: default", "g: -", "drop: -", "init: Public")]
    [InlineData("func f()\n    func g() => ()\npublic func main() => ()\nalias Kimi.Text\npublic alias T = Kimi.Text\nalias U = Kimi.Text\nspecialize func f<i32>() => ()", "f: -", "g: -", "main: Public", "T: Public", "U: default", "f: -")]
    [InlineData("public group A\n    group B\n        func f() => ()\nrootgroup A.B\n    func g() => ()", "A: Public", "B: default", "f: default", "A.B: default", "g: default")]
    [InlineData("struct S<T, U>\n    T.Item is Copy\n    Self is Copy when T is Copy, U is Copy\n        associate Item is i32\n        func f(self)\n            T.Item is Equatable\n            ()\n    U is (func () -> i32)\n        effect confined\n    let x: T", "S: default | {T.Item is Copy; Self is Copy when T is Copy, U is Copy [ / associate Item is i32 / func f(self) / T.Item is Equatable / ()]; U is (func () -> i32) / effect confined}", "Item: -", "f: default | {T.Item is Equatable}", "x: default")]
    [InlineData("struct S\n    public var x: i32\n        get\n        private set\n    computed y: ref/i32\n        get(self: ref{a}/Self)\n            a outlives static\n            self.x\n        private set(self, value) => ()", "S: default", "x: Public | {get; private set}", "y: default | {get(self: ref{a}/Self); a outlives static; private set(self, value)}")]
    [InlineData("func f<T, U>(x: T) -> i32\n    T.Item is Copy\n    #if linux\n        U is Copy\n    #if windows\n    U is Equatable\n    #switch\n        #case linux\n            T.Item is Equatable\n        #case _\n            U is Hashable\n    let t = x is i32\n    if x is i32 => 1\n    else => 2", "f: - | {T.Item is Copy; U is Copy; U is Equatable; T.Item is Equatable; U is Hashable}")]
    [InlineData("group G\n    #if linux\n        /// s's\n        #Test\n        private struct S<T>\n            T.Item is Copy\n            #if debug\n            T.Item is Equatable", "G: default", "S: Private | /// s's | #Test | {T.Item is Copy; T.Item is Equatable}")]
    [InlineData("struct S<T>\n    T.Item is Copy\n    let a: i32\nprivate struct S<T>\n    Self is Copy when T is Copy\n        let b: i32\nstruct S<T>\n    let c: i32", "S: default | {T.Item is Copy}", "a: default", "S: Private | {Self is Copy when T is Copy [ / let b: i32]}", "b: default", "S: default", "c: default")]
    [InlineData("/// far\n\n/// f's\n#Test\n#Test(1)\nfunc f() => ()\n/// g's\n#if linux\nfunc g() => ()", "f: - | /// f's | #Test #Test(1)", "g: -")]
    [InlineData("struct S<T>\n    Self is Stream when T is Copy\n        associate Item is T\n    Self is Show when T is Equatable\n        associate Item is i32\n    private\n        #Test\n        let a: T", "S: default | {Self is Stream when T is Copy [ / associate Item is T]; Self is Show when T is Equatable [ / associate Item is i32]}", "Item: -", "Item: -", ": -")]
    [InlineData("struct S\n    private #Test func f(\n        self,\n        x: i32\n    ) -> i32 => 1", "S: default", "f: Private")]
    [InlineData("struct S\n    public func f(x i32) -> i32\n        1\n    /// y's\n    private let y: i32", "S: default", "f: Public", "y: Private | /// y's")]
    [InlineData("func f<T>(x: T)\n    T.Item is Copy\n    #if T is i32\n        g()\n    #if T is\n        h()", "f: - | {T.Item is Copy}")]
    [InlineData("struct S<T>\n    #if T is i32\n        let a: T\n    #if Self is Copy\n    func b(self) => ()\n    #if linux\n        #if Self is Copy\n            T is Copy", "S: default | {T is Copy}", "a: default", "b: default")]
    [InlineData("func f<T>(x: T)\n    #switch\n        #case T is i32\n            g()\n        #case _\n            T is Copy\n    #case T is u8\n        h()", "f: - | {T is Copy}")]
    [InlineData("struct S{origin a, origin b}\n    #if linux\n        a outlives b\n    #switch\n        #case linux\n            Self is Copy when i32 is Copy\n                func f(self) => ()\n    b outlives static", "S: default | {a outlives b; Self is Copy when i32 is Copy [ / func f(self) => ()]; b outlives static}", "f: default")]
    [InlineData("func f{origin a}(x: ref{a}/i32)\n    #if linux\n        a outlives static\n    g()\n    #if linux\n        g(x) is i32", "f: - | {a outlives static}")]
    [InlineData("struct S\n    computed y: i32\n        get(self: ref{a}/Self)\n            #if linux\n                a outlives static\n            1", "S: default", "y: default | {get(self: ref{a}/Self); a outlives static}")]
    [InlineData("struct S\n    associate P.C.Item{origin a} is ref{a}/i32\n        a outlives static\n    associate Made is (func () -> i32)\n        effect confined", "S: default", "P.C.Item: - | {a outlives static}", "Made: - | {effect confined}")]
    [InlineData("func f<T is Copy>(x: T)\n    ()\nfunc g<T>(x: T)\n    T.Item is Copy\n    ()\nfunc h<T is Copy>(x: T)\n    T.Item is Equatable\n    ()", "f: -", "g: - | {T.Item is Copy}", "h: - | {T.Item is Equatable}")]
    [InlineData("struct Box<T is Copy and P,\n    U is not Q> : B\n    T.Item is Equatable\n    let x: T\nfunc f<V is P and\n    Copy>(x: V)\n    V.Item is Equatable\n    ()", "Box: default | {T.Item is Equatable}", "x: default", "f: - | {V.Item is Equatable}")]
    [InlineData("struct A<T is Copy>\nstruct B<T>\n    T.Item is Copy\nstruct C<T is Copy, U>\n    T.Item is Equatable\n    Self is Copy when U is Copy", "A: default", "B: default | {T.Item is Copy}", "C: default | {T.Item is Equatable; Self is Copy when U is Copy}")]
    [InlineData("")]
    [InlineData("/// nobody's")]
    [InlineData("struct S\n    private /* x */ func\n    public let y i32", "S: default", ": -", "y: Public")]
    public void EachPartOfTheContractIsListed(string source, params string[] expected)
    {
        Assert.Equal(expected, WrittenDeclarations.Of(Service, new("p.kimi", source)).Items.Select(x => $"{Text(source, x.Name)}: " + string.Join(" | ", new[]
        {
            x.Access is { } access ? access == ModifierKind.NoModifier ? "default" : access.ToString() : "-",
            Text(source, x.Comment),
            string.Join(' ', x.Attributes.Select(y => Text(source, y))),
            x.Clauses.Length == 0 ? string.Empty : $"{{{string.Join("; ", x.Clauses.Select(y => Text(source, SourceSpan.FromBounds(y.Start, y.End)) + (y.BlockEnd == y.End ? string.Empty : $" [{Text(source, SourceSpan.FromBounds(y.End, y.BlockEnd))}]")))}}}",
        }.Where(static x => x.Length != 0))));
    }

    // Each declaration with the innermost directive that excludes it, and why: its Condition is False (or an earlier arm was selected), or an Error keeps it from selecting.
    [Theory]
    [InlineData("#if linux\nfunc f() => 1\nfunc g() => 2", "f: False by linux", "g")]
    [InlineData("#if os == \"linux\"\n    func f() => 1\n\n    #if windows\n    func g() => 2", "f: False by os == \"linux\"", "g: False by os == \"linux\"")]
    [InlineData("#if windows\n    func f() => 1\n    #if linux\n        func g() => 2\nfunc h() => 3", "f", "g: False by linux", "h")]
    [InlineData("#if linux\n    #if debugg\n        func f() => 1\n    func g() => 2", "f: Error by debugg", "g: False by linux")]
    [InlineData("#if debugg\n    func f() => 1\n    #if windows\n        func g() => 2", "f: Error by debugg", "g: Error by debugg")]
    [InlineData("#if windows and 1\nfunc f() => 1", "f: Error by windows and 1")]
    [InlineData("#if windows junk\nfunc f() => 1\nfunc g() => 2", "f: Error by windows", "g")]
    [InlineData("#switch\n    #case linux\n        func f() => 1\n    #case windows\n        func g() => 2\n    #case _\n        func h() => 3", "f: False by #case linux", "g", "h: False by #case _")]
    [InlineData("#switch\n    #case linux\n        func f() => 1\n    #case windowz\n        func g() => 2\n    #case _\n        func h() => 3", "f: Error by #case linux", "g: Error by #case windowz", "h: Error by #case _")]
    [InlineData("#switch\n    #case linux\n        func f() => 1", "f: Error by #case linux")]
    [InlineData("#case windows\n    func f() => 1\nfunc g() => 2", "f: Error by #case windows", "g")]
    [InlineData("func f() => 1\n#if linux\nfunc f() => 2\nfunc f() => 3", "f", "f: False by linux", "f")]
    [InlineData("struct S\n    #if linux\n    private let s: string = \"open\n    let t: i32", "S", "s: False by linux", "t")]
    public void WhatTheConditionsExcludeIsTold(string source, params string[] expected)
    {
        var document = new SourceDocument("p.kimi", source);
        var code = WrittenDeclarations.Excluded(Service, document, Of(source, TargetProfile.Windows.Target).Compilation.Variables);
        Assert.Equal(expected, WrittenDeclarations.Of(Service, document).Items.Select(x => Text(source, x.Name) +
            (code.At(x.Header) is { } part ? $": {(part.InError ? "Error" : "False")} by {Text(source, part.Directive)}" : string.Empty)));
    }

    // Over the stored programs: a declaration is excluded where only the source slots of the tree that a check with the same values makes hold its node.
    [Theory]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("x86_64-unknown-linux-gnu")]
    public void WhatIsExcludedEqualsTheTree(string target)
    {
        var excluded = 0;
        var differences = Programs().AsParallel().SelectMany(program =>
        {
            var (compilation, written) = Of(program.Source, target);
            var code = WrittenDeclarations.Excluded(Service, new("p.kimi", program.Source), compilation.Variables);
            var selected = KotoTree.Walk(compilation.Kotonoha.RootKoto).ToHashSet(ReferenceEqualityComparer.Instance);
            var found = new List<string>();
            foreach (var node in KotoTree.WalkWithSource(compilation.Kotonoha.RootKoto).Where(static x => x is not DeclarationContainerKoto && Named.Contains(x.Akind)))
            {
                if (NameOf(program.Source, node) is { } name && written.Items.FirstOrDefault(x => x.Name == name) is { } record)
                {
                    var without = code.At(record.Header) is not null;
                    _ = without ? Interlocked.Increment(ref excluded) : 0;
                    if (without == selected.Contains(node))
                    {
                        found.Add($"{program.Name}: {Text(program.Source, name)} is {(without ? "not " : string.Empty)}excluded");
                    }
                }
            }

            // What the valueless parse says: nothing is excluded whatever the values.
            if (!WrittenDeclarations.Of(Service, new("p.kimi", program.Source)).Excludes && code.Parts.Any())
            {
                found.Add($"{program.Name}: excludes");
            }

            return found;
        }).Order(StringComparer.Ordinal).ToArray();
        Assert.True(differences.Length == 0, string.Join('\n', differences.Take(50)));
        Assert.True(excluded > 50, $"{excluded} excluded declarations.");
    }

    // Declarations of the library and of an example by the lines of their parts, counted from the first line of the whole.
    [Theory]
    [InlineData("Time.kimi", "let counterFrequency", 1, 1, 0)]
    [InlineData("Time.kimi", "readCounter() -> i64\n            var", 5, 1, 3)]
    [InlineData("Time.kimi", "readCounter() -> i64\n            let", 5, 1, 3)]
    [InlineData("Windows.kimi", "public group Windows", 10, 1, 8)]
    [InlineData("Array.kimi", "public init(! repeating: T", 3, 1, 1)]
    [InlineData("Array.kimi", "drop\n        unsafe\n            let storage: raw/T = self.array.data\n            Storage.destroyValues<T>((storage + self.position)", 5, 1, 4)]
    [InlineData("Formatting.kimi", "internal var hint", 2, 1, 1)]
    [InlineData("Core.kimi", "public struct Range<", 78, 1, 71)]
    [InlineData("../../../docs/examples/ConstructorInference/ConstructorInference.kimi", "drop =>", 1, 1, 1)]
    public void ARealDeclarationHasItsLines(string file, string header, int whole, int signature, int body)
    {
        var source = File.ReadAllText(DiagnosticCorpus.RepositoryPath("src", "Kimi", "Library", file)).Replace("\r\n", "\n", StringComparison.Ordinal);
        var at = source.IndexOf(header, StringComparison.Ordinal);
        Assert.Equal(at, source.LastIndexOf(header, StringComparison.Ordinal));
        var record = Assert.Single(WrittenDeclarations.Of(Service, new("p.kimi", source)).Items, x => x.Header <= at && at <= x.Name.End && x.SignatureEnd > at);
        Assert.Equal((whole, signature, body), (Lines(record.Start, record.End), Lines(record.Header, record.SignatureEnd), record.Body.Length == 0 ? 0 : Lines(record.Body.Start, record.Body.End)));

        int Lines(int start, int end) => source.AsSpan(start, end - start).Count('\n') + 1;
    }

    // A parse that nobody asks pays nothing: the reader reaches the record through its compilation, so neither it nor its context grew.
    [Fact]
    public void AParseThatNobodyAsksPaysNothing()
    {
        Assert.Equal(248, Unsafe.SizeOf<TokenReader>());
        Assert.Equal(64, Unsafe.SizeOf<TokenContext>());
        Assert.Null(Compilation.CreateForTest().Declarations);
    }

    internal static (string Name, string Source)[] Programs()
    {
        string[] folders = [DiagnosticCorpus.RepositoryPath("src", "Kimi", "Library"), DiagnosticCorpus.RepositoryPath("docs", "examples")];
        return
        [
            .. SemanticSnapshotTest.CaseNames().Where(static x => x != "library").Select(static x => (x, SemanticSnapshotTest.Source(x))),
            .. DiagnosticCorpus.SpecBlocks.Select(static x => (x.Name, x.Source)),
            .. folders.SelectMany(static x => Directory.GetFiles(x, "*.kimi", SearchOption.AllDirectories)).Select(static x => (x, File.ReadAllText(x))),
        ];
    }

    // The Name of a node that is a written declaration of its own, or null.
    internal static SourceSpan? NameOf(string source, Koto node) => node switch
    {
        // A function's header begins with its Name, or with an Attribute misplaced before it.
        FunctionKoto { IsAnonymous: false, IsImplicitConstructor: false } function when function.Span.Length != 0 => new(source.IndexOf(function.Name, function.SignatureSpan.Start, StringComparison.Ordinal), function.Name.Length),
        PropertyKoto property => property.NameKoto.Span,
        AliasKoto { Name: not null } alias => alias.NameSpan,
        SyntaxFormKoto { Akind: KotoKind.EnumCase, Parent: not SyntaxFormKoto { Akind: KotoKind.EnumCase } } declared => declared.Children()[0].Span,
        SyntaxFormKoto { Akind: KotoKind.AssociatedType } associated => Head(associated.Children().First(static x => x is not OriginRelationKoto)),
        IsKoto { IsAssociatedConstraint: true } associated => Head(associated.Left),
        _ => null,
    };

    private static (Compilation Compilation, WrittenDeclarations Written) Of(string source, string? target)
    {
        var compilation = new Compilation(Service, new Project(Service)) { CollectHover = true };
        Assert.True(target is null || compilation.Prepare(target));
        return (compilation, WrittenDeclarations.Of(compilation.Kotonoha, new("p.kimi", source)));
    }

    // The list against the tree of the same parse, both ways, and what holds of the ranges alone.
    private static List<string> Differences(string source)
    {
        var (compilation, written) = Of(source, TargetProfile.Windows.Target);
        var differences = new List<string>();
        var left = written.Items.Where(static x => x.Name.Length != 0).ToDictionary(static x => x.Name.Start);
        var fragments = left.Values.Where(x => x.Introducer is TokenKind.Group or TokenKind.Struct or TokenKind.Enum or TokenKind.Contract or TokenKind.RootGroup).ToArray();
        foreach (var node in KotoTree.WalkWithSource(compilation.Kotonoha.RootKoto).Where(static x => Named.Contains(x.Akind)))
        {
            if (node is DeclarationContainerKoto container)
            {
                // A container is one node for its fragments, whose span is the first one's introducer.
                Check(container.Parent is null || fragments.Any(x => x.Header <= node.Span.Start && node.Span.Start < x.Name.Start), $"no record of the {node.Akind} {container.Name}");
            }
            else if (NameOf(source, node) is { } name)
            {
                if (!left.Remove(name.Start, out var record))
                {
                    Check(false, $"no record of the {node.Akind} {Text(name)}");
                    continue;
                }

                Check(record.Name == name || !written.Complete, $"another Name of {Text(name)}");
                if (node is FunctionKoto function && written.Complete)
                {
                    // The tree's body begins at its first token, the record's at the documentation comment above that.
                    var body = function.Body?.Span ?? function.ExpressionBody?.Span ?? (function.IsRequirement ? record.Body : default);
                    var start = record.Body.Start < body.Start && source[record.Body.Start..body.Start].Trim().Split('\n').All(static x => x.TrimStart().StartsWith("///", StringComparison.Ordinal)) ? body.Start : record.Body.Start;
                    Check((start, record.Body.End) == (body.Start, body.End), $"another body of {Text(name)}: {Text(record.Body)} for {Text(body)}");
                }
                else if (node is PropertyKoto && written.Complete)
                {
                    Check(record.End == node.Span.End, $"another end of {Text(name)}");
                }
            }
        }

        foreach (var anchor in compilation.HoverAnchors.Where(static x => x.Syntax is DeclarationContainerKoto { Name: not null } && x.Token.Length != 0))
        {
            Check(!written.Complete || fragments.Any(x => x.Name == anchor.Token) || Text(anchor.Token) != ((DeclarationContainerKoto)anchor.Syntax).Name, $"no record of the fragment at {anchor.Token}");
        }

        var containers = KotoTree.WalkWithSource(compilation.Kotonoha.RootKoto).OfType<DeclarationContainerKoto>().Select(static x => x.Name).ToHashSet();
        foreach (var fragment in fragments)
        {
            Check(containers.Contains(Text(fragment.Name).Split('.')[^1].Trim()), $"no node of {Text(fragment.Name)}");
            left.Remove(fragment.Name.Start);
        }

        // A Property whose accessor could not be read has no node.
        differences.AddRange(left.Values.Where(x => written.Complete || x.Introducer is not (TokenKind.Let or TokenKind.Var or TokenKind.Computed or TokenKind.Property)).Select(x => $"no node of {Text(x.Name)}"));
        Check(written.Complete == !TestDiagnostics.Of(compilation).Any(static x => x.Severity == DiagnosticSeverity.Error && x.Code != "UnknownCompileTimeName_Kd"), "another Complete");
        var cases = KotoTree.WalkWithSource(compilation.Kotonoha.RootKoto).Where(static x => x.Akind == KotoKind.EnumCase).Select(x => NameOf(source, x)?.Start ?? -1).ToHashSet();
        var enclosing = new Stack<WrittenDeclaration>();
        var headers = new HashSet<int>();
        foreach (var item in written.Items)
        {
            Check(item.Start <= item.Header && item.Header <= item.SignatureEnd && item.SignatureEnd <= item.End, $"disordered: {Text(item.Name)}");
            Check(item.Name.Length == 0 || (item.Header <= item.Name.Start && item.Name.End <= item.SignatureEnd), $"a Name outside the signature: {Text(item.Name)}");
            Check(item.Body.Length == 0 || (item.SignatureEnd < item.Body.Start && item.Body.End == item.End), $"a body outside: {Text(item.Name)}");
            Check(!item.Guessed || !written.Complete, $"guessed: {Text(item.Name)}");
            Check(headers.Add(item.Header), $"a second record: {Text(item.Name)}");
            Check(item.Introducer == TokenKind.Invalid ? item.Name.Length == 0 || cases.Contains(item.Name.Start) : Words(item).Contains(item.Introducer.ToText()), $"introduced by {item.Introducer}: {Text(item.Name)}");
            while (enclosing.TryPeek(out var last) && last.End <= item.Start)
            {
                enclosing.Pop();
            }

            // Within one part of what encloses it, a member's comment too.
            Check(!enclosing.TryPeek(out var outer) || (outer.Header <= item.Start && item.End <= outer.SignatureEnd) || (outer.Body.Start <= item.Start && item.End <= outer.Body.End), $"crossing: {Text(item.Name)}");
            enclosing.Push(item);
            if (written.Complete)
            {
                // Behind an entry the next one begins, the list ends, or the slot's requirement does ("is").
                Check((item.Generics ?? []).All(static x => x.Length != 0) && (item.Generics ?? []).All(x => Edge(x, "<,", ",>i")), $"a generic list of {Text(item.Name)}");
                Check((item.Parameters ?? []).All(x => Edge(x, "(,:!", ",)=!")), $"a parameter list of {Text(item.Name)}");
            }
        }

        // What a use may rely on: the tree's access and comments, and each clause of the tree at the innermost record around it, and no other.
        if (written.Complete)
        {
            var nodes = KotoTree.WalkWithSource(compilation.Kotonoha.RootKoto).ToArray();
            foreach (var node in nodes)
            {
                if (NameOf(source, node) is { } name && written.Items.FirstOrDefault(x => x.Name == name) is { } record)
                {
                    var access = node switch { FunctionKoto x => x.Modifier, PropertyKoto x => x.Modifier, AliasKoto x => x.Modifier, _ => ModifierKind.NoModifier };
                    Check((record.Access ?? ModifierKind.NoModifier) == access.ExtractAccessibilityModifiers(), $"another access of {Text(name)}: {record.Access} for {access}");
                    Check(node.AttributeChain is null ? record.Attributes.Length == 0 : record.Attributes.Contains(node.AttributeChain.Span), $"other Attributes of {Text(name)}");
                }

                if (node is OriginRelationKoto or EffectBoundKoto or IsKoto { IsRuntimeTest: false, IsAssociatedConstraint: false, IsSlotConstraint: false } or { Akind: KotoKind.ConditionalConformance })
                {
                    var around = written.Items.Last(x => x.Header <= node.Span.Start && node.Span.End <= x.End);
                    Check(around.Clauses.Any(x => x.Start == node.Span.Start ? node.Span.End == x.BlockEnd || node.Span.End <= x.End : x.Start < node.Span.Start && node.Span.End <= x.End), $"no clause of {Text(around.Name)}: {Text(node.Span)}");
                }
            }

            var clauses = nodes.Where(static x => x is OriginRelationKoto or EffectBoundKoto or IsKoto or PropertyAccessorKoto or { Akind: KotoKind.ConditionalConformance }).Select(static x => x.Span.Start).ToHashSet();
            foreach (var item in written.Items)
            {
                Check(item.Clauses.All(x => clauses.Contains(x.Start) && item.SignatureEnd <= x.Start && x.Start < x.End && x.End <= x.BlockEnd && x.BlockEnd <= item.End), $"a clause too many of {Text(item.Name)}");
                Check(item.Clauses.Zip(item.Clauses.Skip(1)).All(static x => x.First.End <= x.Second.Start), $"clauses of {Text(item.Name)} out of order");
                Check(item.Comment.Length == 0 || (item.Start <= item.Comment.Start && item.Comment.End <= item.Header), $"another comment of {Text(item.Name)}");
            }

            foreach (var comment in compilation.Kotonoha.DocumentationSources.SelectMany(static x => x.Comments).Where(static x => x.Declaration is not null && x.Declaration is not FieldKoto))
            {
                Check(written.Items.Any(x => x.Comment == comment.Span && x.Header == comment.DeclarationSpan.Start), $"no comment at {comment.Span}");
            }
        }

        // Each #if that the lexer finds has its one entry, which ends with the declaration in front of which it stands; no two entries cross.
        var starts = written.Directives.Select(static x => x.Start).ToHashSet();
        Check(starts.Count == written.Directives.Count, "a second entry of a directive");
        var tokenizer = new Tokenizer(compilation.Diagnostics.GetOrAddCollection("tokens"), new SourceDocument("tokens", source));
        tokenizer.ReadAll();
        for (var i = 1; i < tokenizer.Tokens.Length; i++)
        {
            Check(!written.Complete || tokenizer.Tokens[i].Kind != TokenKind.If || tokenizer.Tokens[i - 1].Kind != TokenKind.Sharp || starts.Contains(tokenizer.Tokens[i - 1].Start), $"no entry of the directive at {tokenizer.Tokens[i].Start}");
        }

        tokenizer.Dispose();
        foreach (var directive in written.Directives)
        {
            Check(source.AsSpan(directive.Start).StartsWith("#if") && directive.Start < directive.ConditionEnd && directive.ConditionEnd <= directive.End, $"a directive at {directive.Start}");
            Check(written.Directives.All(x => x.Start <= directive.Start || x.Start >= directive.End || x.End <= directive.End), $"crossing directives at {directive.Start}");
            Check(written.Items.All(x => x.End <= directive.Start || x.Start >= directive.End || (x.Start > directive.Start && x.End <= directive.End) || (x.Start <= directive.Start && (directive.Start < x.Header ? x.End == directive.End : directive.End <= x.End))), $"another end of the directive at {directive.Start}");
        }

        return differences;

        void Check(bool holds, string difference)
        {
            if (!holds)
            {
                differences.Add(difference);
            }
        }

        string Text(SourceSpan span) => source.Substring(span.Start, span.Length);

        // The words up to the Name; that of a constructor and of a destructor is its word.
        string[] Words(WrittenDeclaration x) => source[x.Header..(x.Introducer is TokenKind.Init or TokenKind.Drop ? x.Name.End : x.Name.Start)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        bool Edge(SourceSpan span, string before, string after)
            => before.Contains(source[..span.Start].TrimEnd()[^1]) && after.Contains(source[span.End..].TrimStart()[0]);
    }

    private static SourceSpan Head(Koto head) => (head is OriginApplicationKoto applied ? applied.Type : head).Span;

    private static (int Header, SourceSpan Name, int SignatureEnd, SourceSpan Body, int End) Ranges(WrittenDeclaration x) => (x.Header, x.Name, x.SignatureEnd, x.Body, x.End);

    // One line for each declaration: Name, lists, what stands before its header, [signature] and {body}; `?` where it is guessed.
    private static string List(string source, WrittenDeclarations written)
    {
        return string.Join('\n', written.Items.Select(x =>
            $"{Text(x.Name)}{Entries(x.Generics, "<>")}{Entries(x.Parameters, "()")}{(x.Guessed ? "?" : string.Empty)}: " +
            $"{(x.Start < x.Header ? Text(SourceSpan.FromBounds(x.Start, x.Header)) : string.Empty)}[{Text(SourceSpan.FromBounds(x.Header, x.SignatureEnd))}]{(x.Body.Length == 0 ? string.Empty : $" {{{Text(x.Body)}}}")}"));

        string Text(SourceSpan span) => WrittenDeclarationsTest.Text(source, span);

        string Entries(SourceSpan[]? entries, string brackets) => entries is null ? string.Empty : $"{brackets[0]}{string.Join(", ", entries.Select(Text))}{brackets[1]}";
    }

    // Lines as one, each without its indentation.
    private static string Text(string source, SourceSpan span) => string.Join(" / ", source.Substring(span.Start, span.Length).Split('\n').Select(static (x, i) => i == 0 ? x : x.TrimStart()));
}
