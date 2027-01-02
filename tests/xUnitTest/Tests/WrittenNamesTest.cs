// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// The rule of a written use (WrittenNames; PLAN Q-1936). A program marks every Name that the list holds, and the list holds no other:
//   ⟦1 x⟧ declares declaration 1 (twice: two places), ⟦2>1 x⟧ a specialization of 1;
//   ⟨1 x⟩ a use of 1, ⟨2>1 x⟩ of the alias 2, which stands for 1, ⟨1|3 x⟩ not decided, one of these, ⟨1.init init⟩ what the language makes at 1's place;
//   ⟨* x⟩ of a declaration of the library, ⟨: Kimi⟩ of a module;
//   ⟨? x⟩ given by the language, ⟨! x⟩ not resolved, ⟨~ x⟩ a syntax error.
public sealed partial class WrittenNamesTest
{
    private const string App = "main.kimi";
    private const string Windows = "x86_64-pc-windows-msvc";

    // What the lexer reads as a Name and the grammar as a word at its place (SPEC F.3.2), beside those of the Semantics.
    private static readonly string[] Words = ["confined", "effect", "length", "of", "open", "origin", "outlives", "override", "specialize", "virtual", "when"];

    // SPEC 6.1, 6.2, 6.3, 7.2, 9.5: declarations, their members and the uses in bodies; a local that shadows; one Name as a Field and a parameter.
    [Fact]
    public void ANameMeansTheDeclarationThatItsPlaceTells()
        => Assert.Empty(Differences(
            """
            struct ⟦1 Box⟧
                public let ⟦2 n⟧: i32
                public ⟦3 init⟧(⟦4 n⟧: i32) => ⟨3.self self⟩.⟨2 n⟩ = ⟨4 n⟩
                public func ⟦5 add⟧(⟦6 self⟧: ref/⟨1 Self⟩, ⟦7 count⟧ as ⟦7 by⟧: i32) -> i32 => ⟨6 self⟩.⟨2 n⟩ + ⟨7 by⟩
            func ⟦8 twice⟧(⟦9 n⟧: i32) -> i32
                if ⟨9 n⟩ > 0
                    let ⟦10 n⟧ = ⟨9 n⟩ + ⟨9 n⟩
                    return ⟨10 n⟩
                return ⟨9 n⟩
            public func ⟦11 main⟧()
                let ⟦12 box⟧ = ⟨1 Box⟩.⟨3 init⟩(⟨4 n⟩: ⟨8 twice⟩(1))
                let ⟦13 xs⟧ = [⟨12 box⟩.⟨5 add⟩(⟨7 count⟩: 2)]
                for ⟦14 xs⟧ in ⟨13 xs⟩
                    _ = ⟨14 xs⟩
                _ = ⟨13 xs⟩.⟨? length⟩
            """));

    // SPEC 6.1.2: a struct and a group in two files are one declaration with two places, in whatever order the files come.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryPartOfADeclarationDeclaresIt(bool turned)
    {
        const string First = """
            public struct ⟦1 Order⟧
                public var ⟦2 fee⟧: i32 = 0
                public ⟦3 init⟧(⟦4 fee⟧: i32) => ⟨3.self self⟩.⟨2 fee⟩ = ⟨4 fee⟩
            group ⟦5 Tax⟧
                public let ⟦6 rate⟧: i32 = 3
            public func ⟦7 main⟧()
                let ⟦8 o⟧ = ⟨1 Order⟩.⟨3 init⟩(⟨4 fee⟩: ⟨5 Tax⟩.⟨9 half⟩())
                _ = ⟨8 o⟩.⟨10 twice⟩()
            """;
        const string Second = """
            public struct ⟦1 Order⟧
                public func ⟦10 twice⟧(⟦11 self⟧: ref/⟨1 Self⟩) -> i32 => ⟨11 self⟩.⟨2 fee⟩ * 2
            group ⟦5 Tax⟧
                public func ⟦9 half⟧() -> i32 => ⟨5 Tax⟩.⟨6 rate⟩ / 2
            """;
        Assert.Empty(turned ? Differences(Second, First) : Differences(First, Second));
    }

    // SPEC 9.4, 18.2.1: a use through an alias is the alias's, and through it that of what it stands for, also at the end of a path: in a call, a Type, a Type
    // argument and a pattern. A tuple has no declaration.
    [Fact]
    public void AQualifiedAliasIsUsedItself()
        => Assert.Empty(Differences(
            """
            alias ⟦1 Rows⟧ = ⟨* Array⟩<⟨2 Shop⟩.⟨3 Price⟩>
            alias ⟦4 Pair⟧ = (⟨2 Shop⟩.⟨3 Price⟩, i32)
            group ⟦2 Shop⟧
                public struct ⟦3 Price⟧
                    public let ⟦5 n⟧: i32
                    public ⟦6 init⟧(⟦7 n⟧: i32) => ⟨6.self self⟩.⟨5 n⟩ = ⟨7 n⟩
                public group ⟦8 Tools⟧
                    public func ⟦9 half⟧(⟦10 n⟧: i32) -> i32 => ⟨10 n⟩ / 2
                public alias ⟦11 Cost⟧ = ⟨3 Price⟩
                public alias ⟦12 Kit⟧ = ⟨8 Tools⟩
                public alias ⟦13 Maybe⟧ = ⟨* Option⟩<i32>
            func ⟦14 rows⟧(⟦22 r⟧: ref/⟨1>* Rows⟩) -> isize => ⟨22 r⟩.⟨? length⟩
            func ⟦15 pair⟧(⟦16 p⟧: ref/⟨4 Pair⟩) -> i32 => ⟨16 p⟩.1
            public func ⟦17 main⟧()
                let ⟦18 a⟧: ⟨2 Shop⟩.⟨11>3 Cost⟩ = ⟨2 Shop⟩.⟨11>3 Cost⟩.⟨6 init⟩(⟨2 Shop⟩.⟨12>8 Kit⟩.⟨9 half⟩(4))
                let ⟦19 b⟧ = ⟨* Option⟩<⟨2 Shop⟩.⟨11>3 Cost⟩>.⟨* None⟩
                let ⟦20 c⟧ = ⟨2 Shop⟩.⟨13>* Maybe⟩.⟨* Some⟩(⟨18 a⟩.⟨5 n⟩)
                match ⟨20 c⟩
                    ⟨2 Shop⟩.⟨13>* Maybe⟩.⟨* Some⟩(let ⟦21 v⟧) => _ = ⟨21 v⟩
                    ⟨2 Shop⟩.⟨13>* Maybe⟩.⟨* None⟩ => ()
            """));

    // SPEC 10.1, 7.4.3: the call or the expected Type selects one function of a group, and the Name means that one.
    [Fact]
    public void ASelectedFunctionIsTheOneThatItsNameMeans()
        => Assert.Empty(Differences(
            """
            func ⟦1 show⟧(⟦2 x⟧: i32) -> i32 => ⟨2 x⟩
            func ⟦3 show⟧(⟦4 x⟧: string) -> i32 => 1
            func ⟦5 show⟧<⟦6 T⟧>(⟦7 x⟧: ref/⟨* Array⟩<⟨6 T⟩>) -> i32 => 2
            public func ⟦8 main⟧()
                let ⟦9 xs⟧ = [1, 300@wrap<u8>@i32]
                let ⟦10 f⟧: (string) -> i32 = ⟨3 show⟩
                _ = ⟨1 show⟩(1) + ⟨3 show⟩("a") + ⟨5 show⟩(⟨9 xs⟩@ref) + ⟨10 f⟩("z") + (⟨3 show⟩)("b")
            """));

    // A Name whose selection failed means one of the group, or the one where there is only one. What was found beside it keeps its answer.
    [Fact]
    public void AFunctionThatWasNotSelectedIsNotDecided()
        => Assert.Empty(DifferencesBesideErrors(
            """
            alias ⟦27 Bad⟧ = ⟨! Missing⟩
            contract ⟦31 Odd⟧
                effect ⟨! Missing⟩.⟨! take⟩ confined
            func ⟦28 takes⟧(⟦29 b⟧: ⟨27 Bad⟩) => ()
            struct ⟦1 Box⟧
                public let ⟦2 n⟧: i32
                public ⟦3 init⟧(⟦4 n⟧: i32) => ⟨3.self self⟩.⟨2 n⟩ = ⟨4 n⟩
                public func ⟦5 add⟧(⟦6 self⟧: ref/⟨1 Self⟩, ⟦7 by⟧: i32) -> i32 => ⟨7 by⟩
                public func ⟦8 add⟧(⟦9 self⟧: ref/⟨1 Self⟩, ⟦10 word⟧: string) -> i32 => 1
            func ⟦11 show⟧(⟦12 x⟧: i32) -> i32 => ⟨12 x⟩
            func ⟦13 show⟧(⟦14 x⟧: string) -> i32 => 1
            func ⟦15 once⟧(⟦16 x⟧: i32) -> i32 => ⟨16 x⟩
            public func ⟦17 main⟧()
                let ⟦18 a⟧ = ⟨1 Box⟩.⟨3 init⟩(⟨4 n⟩: 1)
                let ⟦19 bad⟧ = ⟨11|13 show⟩(true)
                let ⟦20 worse⟧ = ⟨18 a⟩.⟨5|8 add⟩(⟨7 by⟩: "t")
                let ⟦21 rests⟧ = ⟨11|13 show⟩(⟨! absent⟩)
                let ⟦22 alone⟧ = ⟨11|13 show⟩
                let ⟦23 odd⟧ = ⟨15 once⟩("a")
                let ⟦24 none⟧ = ⟨18 a⟩.⟨! missing⟩
                let ⟦25 gone⟧ = ⟨! absent⟩(⟨18 a⟩.⟨2 n⟩)
                let ⟦26 good⟧ = ⟨11 show⟩(1) + ⟨18 a⟩.⟨8 add⟩(⟨10 word⟩: "q")
                match ⟨! absent⟩
                    .⟨! Some⟩(let ⟦30 v⟧) => _ = ⟨30 v⟩
            """));

    // SPEC 10.4, 23.1.2: what a call selected is what its Name and its labels mean, also where a part of it failed afterwards. A Name that rests on a syntax error says so.
    [Fact]
    public void AFailedPartLeavesTheSelectionAndASyntaxErrorIsSaid()
        => Assert.Empty(DifferencesBesideErrors(
            """
            func ⟦1 apply⟧(⟦2 f⟧: (i32) -> i32, ⟦3 count⟧: i32) -> i32 => ⟨2 f⟩(⟨3 count⟩)
            func ⟦4 apply⟧(⟦5 text⟧: string, ⟦6 count⟧: i32) -> i32 => ⟨6 count⟩
            func ⟦7 main⟧(⟦8 n⟧: i32)
                let ⟦9 a⟧ = ⟨1 apply⟩(func (⟦10 x⟧: i32) -> i32 => ⟨10 x⟩ + ⟨! missing⟩, ⟨3 count⟩: 2)
                ⟨7 main⟩(⟨8 n⟩: ⟨~ n⟩; 2)
            """));

    // SPEC 6.3.6, 6.3.7, 7.5: a constructor that no text declares is its struct's; a base call names the base's; `f` of `base.f()` names the slot.
    [Fact]
    public void ConstructorsAndSlotsAreNamedWhereTheyAreDeclared()
        => Assert.Empty(Differences(
            """
            struct ⟦1 Plain⟧
                public let ⟦2 n⟧: i32 = 1
            open struct ⟦3 Animal⟧
                public ⟦4 init⟧(⟦5 age⟧: i32) => ()
                public virtual func ⟦6 sound⟧(⟦7 self⟧: objref/⟨3 Self⟩) -> i32 => 1
            struct ⟦8 Dog⟧ : ⟨3 Animal⟩
                public ⟦9 init⟧() : ⟨4 base⟩(3) => ()
                override func ⟦10 sound⟧(⟦11 self⟧: objref/⟨8 Self⟩) -> i32 => ⟨11 base⟩.⟨6 sound⟩() + 1
            open struct ⟦13 Root⟧
                public ⟦14 init⟧() => ()
            struct ⟦15 Leaf⟧ : ⟨13 Root⟩
                public ⟦16 init⟧() => ()
            public func ⟦12 main⟧()
                _ = ⟨1 Plain⟩.⟨1.init init⟩().⟨2 n⟩
                _ = ⟨8 Dog⟩.⟨9 init⟩()
            """));

    // SPEC 14.3, 9.4: a label is a declaration of its own, whatever local has its Name; a transfer names the construct's.
    [Fact]
    public void ATransferNamesTheLabelOfItsConstruct()
        => Assert.Empty(Differences(
            """
            func ⟦1 find⟧(⟦2 n⟧: i32) -> i32
                var ⟦3 seen⟧ = 0
                label ⟦4 rows⟧: for ⟦5 rows⟧ in 0..3
                    label ⟦6 cells⟧: for ⟦7 x⟧ in 0..3
                        if ⟨7 x⟩ == ⟨5 rows⟩ => continue to ⟨4 rows⟩
                        if ⟨7 x⟩ > 1 => exit to ⟨6 cells⟩
                        ⟨3 seen⟩ += 1
                return label ⟦8 work⟧: do
                    if ⟨3 seen⟩ > ⟨2 n⟩ => exit to ⟨8 work⟩ ⟨3 seen⟩
                    exit to ⟨8 work⟩ 0
            """));

    // SPEC 7.2.2, 10.1: a label at a call names the parameter of the function that was selected, `self` too; one that none has names nothing.
    [Fact]
    public void ALabelNamesAParameterOfWhatTheCallSelected()
        => Assert.Empty(DifferencesBesideErrors(
            """
            struct ⟦1 Meter⟧
                public var ⟦2 hits⟧: i32 = 0
                public func ⟦3 update⟧(⟦4 self⟧: uniq/⟨1 Self⟩, ⟦5 hits⟧: i32) => ⟨4 self⟩.⟨2 hits⟩ = ⟨5 hits⟩
            func ⟦6 show⟧(⟦7 x⟧: i32, ⟦8 by⟧: i32 = 1) -> i32 => ⟨7 x⟩
            func ⟦9 show⟧(⟦10 x⟧: string, ⟦11 by⟧: i32 = 1) -> i32 => 1
            public func ⟦12 main⟧()
                var ⟦13 m⟧ = ⟨1 Meter⟩.⟨1.init init⟩()
                ⟨1 Meter⟩.⟨3 update⟩(⟨4 self⟩: ⟨13 m⟩@uniq, ⟨5 hits⟩: 2)
                _ = ⟨9 show⟩("a", ⟨11 by⟩: ⟨6 show⟩(⟨7 x⟩: 1))
                _ = ⟨6|9 show⟩(true, ⟨8|11 by⟩: 1)
                _ = ⟨6|9 show⟩(1, ⟨! of⟩: 1)
            """));

    // SPEC 15.3.1, 15.3.2, 15.3.4: the Origins that a Type's header and a signature's declare; a parameter's Name as one; a slot by its Name.
    [Fact]
    public void AWrittenOriginNamesTheNameThatDeclaresIt()
        => Assert.Empty(Differences(
            """
            struct ⟦1 Two⟧ {origin ⟦2 left⟧, origin ⟦3 right⟧}
                ⟨3 right⟩ outlives ⟨2 left⟩
                public let ⟦4 a⟧: ref{⟨2 left⟩}/i32
                public let ⟦5 b⟧: ref{⟨3 right⟩}/i32
                public ⟦6 init⟧(⟦7 a⟧: ref{⟨2 left⟩}/i32, ⟦8 b⟧: ref{⟨3 right⟩}/i32)
                    ⟨6.self self⟩.⟨4 a⟩ = ⟨7 a⟩
                    ⟨6.self self⟩.⟨5 b⟩ = ⟨8 b⟩
            func ⟦9 make⟧(⟦10 a⟧: ref/i32, ⟦11 b⟧: ref/i32) -> ⟨1 Two⟩{⟨2 left⟩: ⟨10 a⟩, ⟨3 right⟩: ⟨11 b⟩}
                ⟨11 b⟩ outlives ⟨10 a⟩
                return ⟨1 Two⟩.⟨6 init⟩(⟨10 a⟩, ⟨11 b⟩)
            func ⟦12 first⟧(⟦13 t⟧: ref/⟨1 Two⟩) -> ref{⟨13 t⟩.⟨2 left⟩}/i32 => ⟨13 t⟩.⟨4 a⟩
            func ⟦14 pick⟧<⟦15 T⟧> {origin ⟦16 a⟧}(⟦17 x⟧: ref{⟨16 a⟩}/⟨15 T⟩, ⟦18 y⟧: ref{⟨16 a⟩}/⟨15 T⟩) -> ref{⟨16 a⟩}/⟨15 T⟩ => ⟨18 y⟩
            func ⟦28 both⟧ {origin ⟦30 l⟧}(⟦29 t⟧: ref/⟨1 Two⟩{⟨2 left⟩: ⟨30 l⟩}, ⟦32 x⟧: ref{⟨30 l⟩}/i32) -> ref{⟨30 l⟩}/i32
                ⟨29 t⟩.⟨3 right⟩ outlives ⟨30 l⟩
                return ⟨29 t⟩.⟨4 a⟩
            func ⟦23 visit⟧(⟦24 f⟧: ref/((⟦25 owner⟧: ref/i32, ⟦26 other⟧: i32) -> ref{⟨25 owner⟩}/i32), ⟦27 x⟧: ref/i32) -> ref{⟨27 x⟩}/i32 => ⟨24 f⟩(⟨27 x⟩, 1)
            """));

    // SPEC 8.5.4, 15.3.4: the Origins that a conformance clause, an application for every Origin on a Constraint's subject, a nested signature and a local's annotation
    // declare, each visible where the language says; `_` is no Name.
    [Fact]
    public void AnOriginIsDeclaredInAClauseANestedSignatureAndAnAnnotationToo()
        => Assert.Empty(Differences(
            """
            contract ⟦1 Sink⟧<⟦2 T⟧>
                func ⟦3 put⟧(⟦4 self⟧: uniq/⟨1 Self⟩, ⟦5 x⟧: ⟨2 T⟩)
            struct ⟦6 Cell⟧ {origin ⟦7 a⟧}
                public let ⟦8 n⟧: ref{⟨7 a⟩}/i32
                public ⟦9 init⟧(⟦10 n⟧: ref{⟨7 a⟩}/i32) => ⟨9.self self⟩.⟨8 n⟩ = ⟨10 n⟩
            struct ⟦11 Store⟧
                ⟨11 Self⟩ is ⟨1 Sink⟩<⟨6 Cell⟩{origin ⟦12 k⟧}>
                public func ⟦13 put⟧(⟦14 self⟧: uniq/⟨11 Self⟩, ⟦15 x⟧: ⟨6 Cell⟩{⟨12 k⟩}) => ()
            contract ⟦16 Lending⟧
                associate ⟦17 Lent⟧ {origin ⟦18 r⟧}
                func ⟦19 lend⟧(⟦20 self⟧: uniq/⟨16 Self⟩) -> ⟨17 Lent⟩{⟨20 self⟩}
            func ⟦21 every⟧<⟦22 M⟧ is ⟨16 Lending⟩>(⟦23 m⟧: uniq/⟨22 M⟩) -> ref{⟨23 m⟩}/i32
                ⟨22 M⟩.(⟨16 Lending⟩).⟨17 Lent⟩{origin ⟦24 x⟧} is ref{⟨24 x⟩}/i32
                return ⟨23 m⟩.⟨19 lend⟩()
            func ⟦25 copied⟧<⟦26 M⟧ is ⟨16 Lending⟩>(⟦27 m⟧: uniq/⟨26 M⟩) -> i32
                ⟨26 M⟩.(⟨16 Lending⟩).⟨17 Lent⟩{_} is i32
                return ⟨27 m⟩.⟨19 lend⟩()
            func ⟦28 nested⟧(⟦29 f⟧: ref/({origin ⟦30 q⟧} (ref{⟨30 q⟩}/i32, ref{⟨30 q⟩}/i32) -> ref{⟨30 q⟩}/i32), ⟦31 n⟧: ref/i32) -> ref{⟨31 n⟩}/i32
                let ⟦32 r⟧: ref{origin ⟦33 z⟧}/i32 = ⟨29 f⟩(⟨31 n⟩, ⟨31 n⟩)
                let ⟦34 same⟧: ref{⟨33 z⟩}/i32 = ⟨32 r⟩
                let ⟦35 g⟧ = func {origin ⟦36 p⟧} (⟦37 a⟧: ref{⟨36 p⟩}/i32, ⟦38 b⟧: ref{⟨36 p⟩}/i32) -> ref{⟨36 p⟩}/i32 => ⟨38 b⟩
                return ⟨35 g⟩(⟨34 same⟩, ⟨31 n⟩)
            """));

    // SPEC 8.5.4, 8.13.2, 15.3.4: an associated Type's Origin parameter, in its requirement and in each specification its own; what an override and a specialization
    // inherit is the original's.
    [Fact]
    public void AnInheritedOriginIsTheOriginals()
        => Assert.Empty(Differences(
            """
            contract ⟦1 Lending⟧
                associate ⟦2 Lent⟧ {origin ⟦3 r⟧}
                func ⟦4 lend⟧(⟦5 self⟧: uniq/⟨1 Self⟩) -> ⟨2 Lent⟩{⟨5 self⟩}
            struct ⟦6 Counter⟧
                ⟨6 Self⟩ is ⟨1 Lending⟩
                associate ⟨2 Lent⟩{origin ⟦7 q⟧} is ref{⟨7 q⟩}/i32
                public var ⟦8 count⟧: i32 = 0
                public func ⟦9 lend⟧(⟦10 self⟧: uniq/⟨6 Self⟩) -> ref{⟨10 self⟩}/i32 => ⟨10 self⟩.⟨8 count⟩@ref
            open struct ⟦11 Base⟧
                public ⟦12 init⟧() => ()
                public virtual func ⟦13 pick⟧ {origin ⟦14 a⟧}(⟦15 self⟧: objref/⟨11 Self⟩, ⟦16 x⟧: ref{⟨14 a⟩}/i32, ⟦17 y⟧: ref{⟨14 a⟩}/i32) -> ref{⟨14 a⟩}/i32 => ⟨16 x⟩
            struct ⟦18 Leaf⟧ : ⟨11 Base⟩
                override func ⟦19 pick⟧(⟦20 self⟧: objref/⟨18 Self⟩, ⟦21 x⟧: ref{⟨14 a⟩}/i32, ⟦22 y⟧: ref{⟨14 a⟩}/i32) -> ref{⟨14 a⟩}/i32 => ⟨22 y⟩
            func ⟦23 same⟧<⟦24 T⟧> {origin ⟦25 b⟧}(⟦26 x⟧: ref{⟨25 b⟩}/⟨24 T⟩, ⟦27 y⟧: ref{⟨25 b⟩}/⟨24 T⟩) -> ref{⟨25 b⟩}/⟨24 T⟩ => ⟨26 x⟩
            specialize func ⟦28>23 same⟧<i32>(⟦29 x⟧: ref{⟨25 b⟩}/i32, ⟦30 y⟧: ref{⟨25 b⟩}/i32) -> ref{⟨25 b⟩}/i32 => ⟨30 y⟩
            """));

    // SPEC 6.1.1, 6.1.2, 15.3.2: `A.B` declares a group in another; a later part's header repeats the first one's Names, each a further place of it,
    // also where that part is the one that has the requirements.
    [Fact]
    public void APathAndALaterHeaderDeclareTheSameAgain()
        => Assert.Empty(Differences(
            """
            public rootgroup ⟦1 App⟧.⟦2 Tools⟧
                public let ⟦3 limit⟧: i32 = 7
            public rootgroup ⟦1 App⟧.⟦2 Tools⟧
                public func ⟦4 twice⟧(⟦5 n⟧: i32) -> i32 => ⟨5 n⟩ * ⟨1 App⟩.⟨2 Tools⟩.⟨3 limit⟩
            struct ⟦6 Box⟧<⟦7 T⟧, ⟦8 s⟧/⟦9 U⟧> {origin ⟦11 a⟧}
                public let ⟦12 view⟧: ref{⟨11 a⟩}/⟨7 T⟩
                public ⟦13 init⟧(⟦14 view⟧: ref{⟨11 a⟩}/⟨7 T⟩) => ⟨13.self self⟩.⟨12 view⟩ = ⟨14 view⟩
            struct ⟦6 Box⟧<⟦7 T⟧ is ⟨* Copy⟩, ⟦8 s⟧/⟦9 U⟧> {origin ⟦11 a⟧}
                public func ⟦15 peek⟧(⟦16 self⟧: ref/⟨6 Self⟩) -> ref{⟨11 a⟩}/⟨7 T⟩ => ⟨16 self⟩.⟨12 view⟩
                public func ⟦17 size⟧(⟦18 self⟧: ref/⟨6 Self⟩, ⟦19 x⟧: ref/⟨8 s⟩/⟨9 U⟩) -> i32 => 1
            """));

    // SPEC 6.1.2: a later header that names a parameter otherwise is refused, and its Name declares nothing.
    [Fact]
    public void ALaterHeadersOtherNameDeclaresNothing()
        => Assert.Empty(DifferencesBesideErrors(
            """
            public struct ⟦1 Box⟧<⟦2 T⟧, ⟦3 U⟧>
                public let ⟦4 item⟧: ⟨2 T⟩
                public ⟦5 init⟧(⟦6 item⟧: ⟨2 T⟩) => ⟨5.self self⟩.⟨4 item⟩ = ⟨6 item⟩@move
            public struct ⟦1 Box⟧<⟨! Item⟩, ⟦3 U⟧>
                public func ⟦7 read⟧(⟦8 self⟧) -> ref{⟨8 self⟩}/⟨! Item⟩ => ⟨8 self⟩.⟨4 item⟩@ref
            """));

    // SPEC 14.10.3, 15.8: a pattern's variable in its guard is the one that the pattern declares; `storage` is its Property's.
    [Fact]
    public void AGuardAndAStorageMeanWhatIsDeclaredAroundThem()
        => Assert.Empty(Differences(
            """
            struct ⟦1 Gauge⟧
                public var ⟦2 level⟧: i32 = 0
                    get
                    set(⟦3 self⟧: uniq/⟨1 Self⟩, ⟦4 value⟧: i32)
                        ⟨2.storage storage⟩ = ⟨4 value⟩
            func ⟦5 judge⟧(⟦6 o⟧: ⟨* Option⟩<i32>) -> i32 => match ⟨6 o⟩
                .⟨* Some⟩(let ⟦7 n⟧) if ⟨7 n⟩ > 0 => ⟨7 n⟩
                _ => 0
            """));

    // SPEC 11.3: an accessor's head names its inputs; without one the language does, each accessor its own.
    [Fact]
    public void AnAccessorsInputsAreNamedByItsHeadOrByItsWord()
        => Assert.Empty(Differences(
            """
            struct ⟦1 Shelf⟧
                var ⟦2 held⟧: i32
                public ⟦3 init⟧(⟦4 held⟧: i32) => ⟨3.self self⟩.⟨2 held⟩ = ⟨4 held⟩
                public computed ⟦5 item⟧: i32
                    get(⟦6 self⟧: ref/⟨1 Self⟩) => ⟨6 self⟩.⟨2 held⟩
                    set(⟦7 self⟧: uniq/⟨1 Self⟩, ⟦8 value⟧: i32) => ⟨7 self⟩.⟨2 held⟩ = ⟨8 value⟩
            func ⟦9 read⟧(⟦10 shelf⟧: ref/⟨1 Shelf⟩) -> i32 => ⟨10 shelf⟩.⟨5 item⟩
            """));

    // SPEC 7.7.2: inside a function expression a captured variable's Name is the outer variable's, two functions deep and as a callee too.
    [Fact]
    public void ACapturedVariableIsTheOuterOne()
        => Assert.Empty(Differences(
            """
            func ⟦1 twice⟧(⟦2 x⟧: i32) -> i32 => ⟨2 x⟩ + ⟨2 x⟩
            func ⟦3 run⟧(⟦4 a⟧: i32) -> i32
                let ⟦5 b⟧ = ⟨4 a⟩
                let ⟦6 f⟧ = func [⟨5 b⟩] (⟦7 x⟧: i32) -> i32 => ⟨7 x⟩ + ⟨5 b⟩
                let ⟦8 g⟧ = func [⟨4 a⟩, ⟨6 f⟩@move] () -> i32
                    let ⟦9 h⟧ = func [⟨4 a⟩] () -> i32 => ⟨4 a⟩
                    return ⟨6 f⟩(⟨9 h⟩()) + ⟨1 twice⟩(⟨4 a⟩)
                return ⟨8 g⟩()
            """));

    // SPEC 7.7.2, 23.1.2: also where a part of the function expression failed, or the call that takes it: Binding found the variable all the same.
    [Fact]
    public void ACapturedVariableIsTheOuterOneBesideAFailureToo()
        => Assert.Empty(DifferencesBesideErrors(
            """
            func ⟦1 apply⟧<⟦2 F⟧ is ⟨* Callable⟩<(i32) -> i32>>(⟦3 transform⟧: ref/⟨2 F⟩, ⟦4 value⟧: i32) -> i32 => ⟨3 transform⟩(⟨4 value⟩)
            func ⟦5 total⟧(⟦6 item⟧: i32, ⟦7 factor⟧: i32) -> i32
                var ⟦8 sum⟧ = ⟨1 apply⟩(func (⟦9 x⟧: i32) => ⟨9 x⟩ * ⟨7 factor⟩, ⟨4 value⟩: ⟨6 item⟩, 3)
                ⟨8 sum⟩ += ⟨! aply⟩(func (⟦10 x⟧: i32) => ⟨10 x⟩ + ⟨7 factor⟩, ⟨! value⟩: ⟨6 item⟩)
                let ⟦15 less⟧ = func [⟨7 factor⟩] (⟦11 x⟧: i32) => ⟨11 x⟩ - ⟨! missing⟩ - ⟨7 factor⟩
                let ⟦12 add⟧ = func (⟦13 y⟧: i32) -> i32 => ⟨! aply⟩(func (⟦14 x⟧: i32) => ⟨14 x⟩ + ⟨7 factor⟩ + ⟨13 y⟩, ⟨! value⟩: ⟨13 y⟩)
                return ⟨8 sum⟩ + ⟨12 add⟩(1)
            """));

    // SPEC 8.13.3: a specialization declares itself and names its original; a call names the original alone.
    [Fact]
    public void ASpecializationReachesItsOriginal()
        => Assert.Empty(Differences(
            """
            struct ⟦1 Coin⟧
                public ⟦2 init⟧() => ()
            func ⟦3 kind⟧<⟦4 T⟧>(⟦5 x⟧: ref/⟨4 T⟩) -> i32 => 1
            specialize func ⟦6>3 kind⟧<⟨1 Coin⟩>(⟦7 x⟧: ref/⟨1 Coin⟩) -> i32 => 2
            public func ⟦8 main⟧()
                let ⟦9 c⟧ = ⟨1 Coin⟩.⟨2 init⟩()
                _ = ⟨3 kind⟩<⟨1 Coin⟩>(⟨9 c⟩@ref) + ⟨3 kind⟩(⟨9 c⟩@ref)
            """));

    // SPEC 8.1.2, 8.2, 8.6, 8.11.4, 6.2: Type parameters, a pair's two Names, a length, associated Types, Contracts and the Names of an effect's selector.
    [Fact]
    public void GenericNamesAndContractsAreNamesAsAllOthers()
        => Assert.Empty(Differences(
            """
            contract ⟦1 Source⟧
                associate ⟦2 Item⟧
                func ⟦3 take⟧(⟦4 self⟧: uniq/⟨1 Self⟩) -> ⟨1 Self⟩.⟨2 Item⟩
            contract ⟦19 Quiet⟧: ⟨1 Source⟩
                associate ⟦20 Kept⟧ is ⟨* Copy⟩
                effect ⟨1 Source⟩.⟨3 take⟩ confined
            contract ⟦24 Keyed⟧<⟦25 K⟧>
                func ⟦26 at⟧(⟦27 self⟧: ref/⟨24 Self⟩, ⟦28 key⟧: ⟨25 K⟩) -> i32
            contract ⟦29 Strict⟧: ⟨1 Source⟩, ⟨24 Keyed⟩<⟨* Option⟩<i32>>
                effect (::⟨1 Source⟩).⟨3 take⟩ confined
                effect (⟨24 Keyed⟩<⟨* Option⟩<i32>>).⟨26 at⟩ confined
            contract ⟦30 Rooted⟧: ::⟨24 Keyed⟩<i32>
                effect ::⟨24 Keyed⟩<i32>.⟨26 at⟩ confined
            struct ⟦5 Numbers⟧
                ⟨5 Self⟩ is ⟨19 Quiet⟩
                associate ⟨2 Item⟩ is i32
                associate ⟨19 Quiet⟩.⟨20 Kept⟩ is i32
                public var ⟦6 at⟧: i32 = 0
                public func ⟦7 take⟧(⟦8 self⟧: uniq/⟨5 Self⟩) -> ⟨5 Self⟩.⟨2 Item⟩ => ⟨8 self⟩.⟨6 at⟩
            func ⟦9 first⟧<⟦10 S⟧ is ⟨1 Source⟩>(⟦11 s⟧: uniq/⟨10 S⟩) -> ⟨10 S⟩.(⟨1 Source⟩).⟨2 Item⟩
                ⟨10 S⟩.(⟨1 Source⟩).⟨2 Item⟩ is ⟨* Copy⟩
                return ⟨11 s⟩.⟨3 take⟩()
            func ⟦12 sum⟧<length ⟦13 N⟧>(⟦14 xs⟧: ref/[⟨13 N⟩ of i32]) -> isize => ⟨13 N⟩
            func ⟦21 hold⟧<⟦22 T⟧ is ⟨* Copy⟩>(⟦23 x⟧: ⟨22 T⟩) -> ⟨22 T⟩ => ⟨23 x⟩
            func ⟦15 keep⟧<⟦16 s⟧/⟦17 U⟧>(⟦18 x⟧: ⟨16 s⟩/⟨17 U⟩) -> ⟨16 s⟩/⟨17 U⟩
                ⟨16 s⟩ is owner or ref
                return ⟨18 x⟩@move
            """));

    // SPEC 13.5.1, 13.5.4: the word of an operation behind `@` is no Name; its Type arguments are, and so is a Type's Name that is spelled like such a word.
    [Fact]
    public void AWordBehindAnAtSignIsNoName()
        => Assert.Empty(Differences(
            """
            struct ⟦1 swap⟧<⟦2 follow⟧>
                public let ⟦3 move⟧: ⟨2 follow⟩
                public ⟦4 init⟧(⟦5 move⟧: ⟨2 follow⟩) => ⟨4.self self⟩.⟨3 move⟩ = ⟨5 move⟩@move
            func ⟦6 take⟧(⟦7 x⟧: ⟨1 swap⟩<i32>) -> ⟨1 swap⟩<i32> => ⟨7 x⟩@move
            func ⟦8 bits⟧<⟦9 T⟧ is u32>() -> ⟨9 T⟩ => 1.5@f32@bits<⟨9 T⟩>
            func ⟦10 turn⟧(⟦11 b⟧: ⟨1 swap⟩<i32>) -> ⟨1 swap⟩<i32>
                var ⟦12 a⟧ = ⟨1 swap⟩<i32>.⟨4 init⟩(1)
                return ⟨12 a⟩@exchange(⟨11 b⟩@move)
            """));

    // SPEC F.3.2: a word of the Semantics is one in a requirement, whatever became of it, and as the receiver of a Callable; anywhere else it is a Name, which may not resolve.
    [Fact]
    public void AWordOfTheSemanticsIsANameOutsideARequirement()
        => Assert.Empty(DifferencesBesideErrors(
            """
            func ⟦1 scale⟧(⟦2 amount⟧: i32) -> i32
                let ⟦3 twice⟧ = ⟨! value⟩ * 2
                let ⟦4 no⟧ = not ⟨! owner⟩ or ⟨! object⟩
                return ⟨3 twice⟩ + ⟨2 amount⟩ - -⟨! borrow⟩
            func ⟦5 run⟧<⟦6 F⟧ is ⟨* Callable⟩<uniq, () -> i32>, ⟦7 G⟧ is ⟨* Callable⟩<owner, () -> i32>>(⟦8 f⟧: uniq/⟨6 F⟩, ⟦9 g⟧: ⟨7 G⟩) -> i32 => ⟨8 f⟩() + ⟨9 g⟩@move()
            func ⟦10 lend⟧<⟦11 s⟧/⟦12 T⟧>(⟦13 x⟧: ⟨11 s⟩/⟨12 T⟩) -> i32
                ⟨11 s⟩ is not (owner or obj)
                ⟨! z⟩ is owner or ref
                ⟨! Gone⟩ is not (obj or borrow) and ⟨! Lost⟩
                return 1
            """));

    // SPEC 4.3.1, 13.8, F.3.2: `_` leaves something out, and a word behind `$` is the compiler's: neither is a Name, in a Test unit too.
    [Fact]
    public void AHoleAndAWordBehindADollarSignAreNoNames()
    {
        const string text = """
            func check<F is Callable<uniq, (i32) -> i32>>(f: uniq/F) -> i32
                let grid: [_ of [2 of _]] = [[1, 2], [3, 4]]
                require grid[0][1] > 0 else => $abort("none")
                var text = Text.heap(0)
                var writer = Text.writer(text@uniq)
                match $tryWrite(writer@uniq, "n = \(grid[1][0]);")
                    .Ok(_) => ()
                    .Err(_) => ()
                return f(grid[0][0])
            #Test
            func checks()
                var f = func (n: i32) -> i32 => n
                $expect(check(f@uniq) == 1, message: "one")
                $require(f(2) == 2)

            """;
        var c = Create(true, text.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(
            ["Callable", "Err", "F", "Ok", "Text", "check", "checks", "f", "grid", "heap", "n", "text", "writer"],
            HoverBuilder.Open(c).Written.Names.Select(x => c.Kotonoha.SourceDocuments.First().SourceText.Substring(x.Place.Name.Start, x.Place.Name.Length)).Distinct().Order(StringComparer.Ordinal));
    }

    // SPEC 12.4.2, 13.6, 14.10.1: a Name in an interpolated text, in a text within it too, and the one that `as` declares.
    [Fact]
    public void ANameStandsInATextAndBehindAs()
        => Assert.Empty(Differences(
            """
            open struct ⟦1 Pet⟧
                public let ⟦2 age⟧: i32
                public ⟦3 init⟧(⟦4 age⟧: i32) => ⟨3.self self⟩.⟨2 age⟩ = ⟨4 age⟩
            struct ⟦5 Dog⟧ : ⟨1 Pet⟩
                public let ⟦6 tail⟧: i32
                public ⟦7 init⟧(⟦8 tail⟧: i32) : ⟨3 base⟩(⟨4 age⟩: 1) => ⟨7.self self⟩.⟨6 tail⟩ = ⟨8 tail⟩
            func ⟦9 judge⟧(⟦10 pet⟧: objref/⟨1 Pet⟩, ⟦11 other⟧: ⟨* Option⟩<i32>) -> string
                if ⟨10 pet⟩ as ⟦12 dog⟧: objref/⟨5 Dog⟩ => return "\(⟨12 dog⟩.⟨6 tail⟩) of \("in \(⟨10 pet⟩.⟨2 age⟩)")"
                if ⟨11 other⟩ as ⟦13 n⟧ and ⟨13 n⟩ > 0 => return "\(⟨13 n⟩)"
                return "none"
            """));

    // Product and Test of one unit, each with its own source objects: the same declarations by module, place and word.
    [Fact]
    public void TwoUnitsAgreeOnADeclaration()
    {
        const string text = "struct Box\n    public let n: i32 = 1\nfunc f(count as n: i32) -> i32 => n\n#Test\nfunc t()\n    $expect(f(count: Box.init().n) == 1)\n";
        var product = HoverBuilder.Open(Create(false, text)).Written.Declarations.Where(static x => x.Module.EndsWith(".kimiproj", StringComparison.Ordinal) || x.Places.Length != 0).ToArray();
        var test = HoverBuilder.Open(Create(true, text)).Written.Declarations;
        Assert.Equal(["Box", "f", "init@Box", "n", "n", "t"], product.Where(Own).Select(x => Spelled(text, x)).Order(StringComparer.Ordinal));
        Assert.All(product.Where(Own), x => Assert.Single(test, x.IsSame));

        static bool Own(NameDeclaration x) => x.Places is [{ Document.IsBuiltIn: false }, ..];
    }

    // SPEC 18.2: two packages with a struct of one Name hold two declarations, and a package's reference Name is its module, which has no place. The paths of the
    // setting `Alias` are uses too, in a document that is no file (SPEC 18.2.3).
    [Fact]
    public void APackageIsAModuleOfItsOwn()
    {
        const string Target = $"Targets={{\"{Windows}\"}}";
        const string Point = "public struct Point\n    public init() => ()\n";
        const string Main = "group Shop\n    public group Tools\npublic func main()\n    _ = Shape.Point.init()\n    _ = Maths.Point.init()\n";
        var folder = Path.GetFullPath("packages");
        var root = Path.Combine(folder, "App", "App.kimiproj");
        var files = new Dictionary<string, byte[]>(SourceIdentity.PathComparer)
        {
            [root] = Encoding.UTF8.GetBytes($"OutputKind=\"Application\" {Target} Alias={{\"Shop.Tools\"}} Dependencies={{{Reference("Shape", "geo")} {Reference("Maths", "calc")}}}"),
            [Path.Combine(folder, "App", "main.kimi")] = Encoding.UTF8.GetBytes(Main),
        };
        foreach (var id in new[] { "geo", "calc" })
        {
            files.Add(Path.Combine(folder, id, id + ".kimiproj"), Encoding.UTF8.GetBytes($"OutputKind=\"Library\" PackageId=\"{id}\" PackageVersion=\"1\" {Target}"));
            files.Add(Path.Combine(folder, id, id + ".kimi"), Encoding.UTF8.GetBytes(Point));
        }

        var cancellation = TestContext.Current.CancellationToken;
        files.Add(DependencyLock.PathForProject(root), DependencyLock.Serialize(DependencyResolver.Resolve(root, new MemoryInputSource(files), Windows, Compilation.CurrentLanguageVersion, cancellation, null, false)));
        var inputs = new MemoryInputSource(files);
        Assert.True(Project.TryCreate(Kimigayo.CreateSilent(), null, root, inputs, out var project, out _));
        project.KimiOptions = new() { Target = Windows };
        var context = new CheckContext(inputs, true);
        Assert.True(project.Check(context, cancellation));
        var written = HoverBuilder.Open(context.Compilation!).Written;
        var uses = written.Names.Where(static x => x.State == NameState.Uses).ToArray();
        NameDeclaration At(string text) => written.Declarations[Assert.Single(uses, x => x.Place == new NamePlace(SourceIdentity.FromPath(Path.Combine(folder, "App", "main.kimi")), new(Main.IndexOf(text, StringComparison.Ordinal) + text.Length - text.Split('.')[^1].Length, text.Split('.')[^1].Length))).Names];
        var (geo, calc) = (At("Shape.Point"), At("Maths.Point"));
        Assert.Equal((Path.Combine(folder, "geo", "geo.kimi"), Path.Combine(folder, "calc", "calc.kimi")), (geo.Places[0].Document.Value, calc.Places[0].Document.Value));
        Assert.False(geo.IsSame(calc));
        var (shape, maths) = (At("Shape"), At("Maths"));
        Assert.Empty(shape.Places.Concat(maths.Places)); // A module's own Name.
        Assert.Equal((geo.Module, calc.Module), (shape.Module, maths.Module));
        Assert.False(shape.IsSame(maths));
        Assert.Equal(["Shop", "Tools"], uses.Where(static x => x.Place.Document.Value.Contains("#Alias[", StringComparison.Ordinal)).Select(x => Spelled(Main, written.Declarations[x.Names])));

        static string Reference(string name, string id) => $"{name}={{PackageId=\"{id}\" PackageVersion=\"1\" Project=\"../{id}/{id}.kimiproj\"}}";
    }

    // Where Hover is silent a question is answered: the kind, the Name or header, and the Type where there is one. The list is Hover's line of silence, each kind once.
    [Fact]
    public void AQuestionIsAnsweredWhereHoverIsSilent()
    {
        const string text = """
            public rootgroup App.Tools
                public func half(n: i32) -> i32 => n / 2
            enum Shape
                Dot
                Line(i32, string)
            struct Gauge
                public var level: i32 = 0
                    get
                    set(self: uniq/Self, value: i32)
                        storage = value
                public init() => self.level = 1
            open struct Animal
                public init() => ()
                public virtual func legs(self: objref/Self) -> i32 => 4
            struct Dog : Animal
                public init() => ()
                override func legs(self: objref/Self) -> i32 => base.legs()
            func sized<length N>(xs: ref/[N of i32]) -> isize => N
            func pair<s/T>(x: s/T) -> i32
                s is owner
                return 1
            func pass {origin a}(x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => x
            func judge(o: Option<i32>) -> i32 => match o
                .Some(let v) if v > 0 => v
                _ => App.Tools.half(n: 2)
            func run<F is Callable<() -> i32>>(f: ref/F) -> i32
                return f()
            func lines(k: i32) -> i32
                label rows: for i in 0..3 => exit to rows
                let shape = Shape.Line(1, "a")
                let held = Gauge.init()
                let xs = Array<i32>.init(capacity: 2)
                let f = func [k, held@ref] () -> i32 => k + held.level
                return run(f@ref)

            """;
        var c = Create(false, text.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Empty(c.Binding.Issues);
        var document = c.Kotonoha.SourceDocuments.First();
        var shown = HoverBuilder.Create(c).Documents[SourceIdentity.FromPath(document.Path)].Entries.ToArray().Select(static x => x.Span).ToHashSet();
        var builder = HoverBuilder.Open(c);
        var silent = builder.Written.Names.Where(x => !shown.Contains(x.Place.Name)).Select(x => (Name: x, Answer: builder.Ask(x))).Select(x =>
            document.SourceText.Substring(x.Name.Place.Name.Start, x.Name.Place.Name.Length) + ": " +
            (x.Answer.Info is not { } info ? x.Answer.State.ToString() : info.Variable is { } variable ? "Variable " + variable.Declaration.Header : $"{info.Declarations[0].Kind} {info.Declarations[0].Header.Split('\n').First(static x => x[0] != '#')}"));
        Assert.Equal(
            [
                "App: Group group App", "Callable: Contract public contract Callable", "Dot: Case Dot", "Line: Case Line(i32, string)", "N: Length parameter length N",
                "Some: Case Some(T)", "Tools: Group public group Tools", "a: Origin origin a", "base: Variable self: objref{self}/Dog", "capacity: Parameter capacity", "held: Variable held: Gauge",
                "held: Variable held: ref{<projection origin at 31:5>}/Gauge", "k: Variable k: i32", "n: Variable n: i32", "rows: Label label rows", "s: Semantics parameter s/T",
                "self: Parameter self: Gauge", "self: Parameter self: uniq{self}/Gauge", "storage: Property public var level: i32", "v: Variable v: ref{<projection origin at 24:15>}/i32",
                "value: Parameter value: i32",
            ],
            silent.Distinct().Order(StringComparer.Ordinal));
    }

    // SPEC 8.13.2, 15.3.4: what an override and a specialization use before their original declares it is told as the Origin that it is, beside a parameter that only a label names.
    [Fact]
    public void AnOriginIsToldAsOneBeforeItsDeclarationToo()
    {
        const string text = "struct Leaf : Base\n    public init() => ()\n    override func pick(self: objref/Self, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y\n" +
            "open struct Base\n    public init() => ()\n    public virtual func pick {origin a}(self: objref/Self, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => x\n" +
            "specialize func same<i32>(x: ref{b}/i32, y: ref{b}/i32) -> ref{b}/i32 => y\nfunc same<T> {origin b}(x: ref{b}/T, y: ref{b}/T) -> ref{b}/T => x\n" +
            "func main()\n    _ = Array<i32>.init(capacity: 2)\n";
        var c = Create(false, text);
        Assert.Empty(c.Binding.Issues);
        var builder = HoverBuilder.Open(c);
        var told = builder.Written.Names.Select(x => (Name: text.Substring(x.Place.Name.Start, x.Place.Name.Length), x)).Where(static x => x.Name is "a" or "b" or "capacity")
            .Select(x => (x.Name, builder.Ask(x.x).Info!.Declarations[0].Kind)).ToArray();
        Assert.Equal(15, told.Length);
        Assert.All(told, static x => Assert.Equal(x.Name == "capacity" ? "Parameter" : "Origin", x.Kind));
    }

    // SPEC 6.4, 8.5: what a declaration is to others, beside its own header; an accessor has its word's place for who asks from the symbol.
    [Fact]
    public void ADeclarationTellsItsRoleAndAnAccessorItsPlace()
    {
        const string text = "contract Source\n    property size: i32 has get\n    func take(self: uniq/Self) -> i32\nopen struct Base\n    public init() => ()\n    public virtual func legs(self: objref/Self) -> i32 => 4\n" +
            "    public computed wide: i32\n        get() => 1\nstruct Leaf : Base\n    public init() => ()\n    override func legs(self: objref/Self) -> i32 => 2\n    func own(self: ref/Self) -> i32 => 1\n";
        var c = Create(false, text);
        Assert.Empty(c.Binding.Issues);
        var builder = HoverBuilder.Open(c);
        var roles = builder.Written.Names.Where(static x => x.State == NameState.Declares).Select(x => (Name: text.Substring(x.Place.Name.Start, x.Place.Name.Length), Info: builder.Ask(x).Info!))
            .Where(static x => x.Name is "size" or "take" or "legs" or "own" or "Source").Select(static x => x.Name + " " + x.Info.Declarations[0].Role);
        Assert.Equal(["Source None", "size Requirement", "take Requirement", "legs Virtual", "legs Override", "own None"], roles);
        var place = builder.Written.DeclarationOf(c.Semantics.SymbolOf(c.Semantics.BoundNodes.OfType<PropertyAccessorKoto>().Single(static x => x.Parent is PropertyKoto { NameKoto.IdentifierName: "wide" }))!);
        Assert.Equal((text.IndexOf("get()", StringComparison.Ordinal), 3, "get"), (place.Places[0].Name.Start, place.Places[0].Name.Length, place.Word));
    }

    // SPEC 7.2, 10.1: whether a Name is the callee of a call: of a function, a member, a constructor and a Case, in a group too; a function as a value is none. And a
    // declaration is asked by its number: the `init` of a struct that writes none has no Name to ask at.
    [Fact]
    public void AnEntryTellsACalleeAndARowItsMeaning()
    {
        const string text = "struct Plain\n    public let n: i32 = 1\n    public func get(self: ref/Self) -> i32 => self.n\nfunc twice<T is Copy>(x: T) -> T => x\n" +
            "func main() -> i32\n    let p = Plain.init()\n    let f: (i32) -> i32 = twice\n    let o = Option<i32>.Some(f(p.get()))\n    return twice<i32>((twice)(x: 2)) + (f)(p.n)\n";
        var c = Create(false, text);
        Assert.Empty(c.Binding.Issues);
        var builder = HoverBuilder.Open(c);
        Assert.Equal(
            ["init", "Some", "f", "get", "twice", "twice", "f"],
            builder.Written.Names.Where(static x => x.IsCallee).Select(x => text.Substring(x.Place.Name.Start, x.Place.Name.Length)));
        var rows = builder.Written.Declarations;
        var (state, info) = builder.Ask(Enumerable.Range(0, rows.Count).Single(x => rows[x].Word == "init"));
        Assert.Equal((NameState.Declares, "Function", "public init()"), (state, info!.Declarations[0].Kind, info.Declarations[0].Header));
        for (var i = 0; i < rows.Count; i++)
        {
            Assert.True(builder.Ask(i).Info is not null, rows[i].ToString());
        }
    }

    // SPEC 23.4: a Type past the depth that the facts show takes the answer at its own place alone; Hover's index is not formed then.
    [Fact]
    public void ALimitTakesTheAnswerAtItsPlaceAlone()
    {
        var deep = string.Concat(Enumerable.Repeat("Option<", 70)) + "i32" + new string('>', 70);
        var text = $"alias Deep = {deep}\nfunc far(x: ref/Deep) => ()\nfunc near(n: i32) -> i32 => n\n";
        var c = Create(false, text);
        Assert.Empty(c.Binding.Issues);
        Assert.ThrowsAny<HoverLimitException>(() => HoverBuilder.Create(c));
        var builder = HoverBuilder.Open(c);
        var answers = builder.Written.Names.ToLookup(x => text.Substring(x.Place.Name.Start, x.Place.Name.Length), x => builder.Ask(x));
        Assert.Equal((NameState.Limit, null), answers["x"].Single());
        Assert.All(answers["n"], static x => Assert.Equal("n: i32", x.Info!.Variable!.Declaration.Header));
        Assert.Equal("func far(x: ref/Deep)", answers["far"].Single().Info!.Declarations[0].Header);
    }

    // The rule beside Hover, and by itself, over whole texts: where Hover names a declaration with a place, one of its places is the rule's; a Name stands at one place of the
    // list but for the functions of a failed selection; a use and the place that it names are spelled alike, but for words, aliases and specializations' originals. And no Name is
    // missing: of an accepted text, each that the lexer reads stands in the list, but for words of the language, an Attribute's and excluded code.
    [Fact]
    public void TheListHoldsOverTheExamplesAndTheSpecification()
    {
        var wrong = new StringBuilder();
        var (asked, read) = (0, 0);
        var texts = Directory.GetFiles(Path.Combine(Repository.Root, "docs", "examples"), "*.kimi").Select(static x => (Name: Path.GetFileName(x), Source: File.ReadAllText(x)))
            .Concat(DiagnosticCorpus.SpecBlocks.Select(static x => (x.Name, x.Source)));
        foreach (var (name, source) in texts)
        {
            var c = Create(false, source.Replace("\r\n", "\n", StringComparison.Ordinal));
            var document = c.Kotonoha.SourceDocuments.First();
            var text = document.SourceText;
            var builder = HoverBuilder.Open(c);
            var written = builder.Written;
            var answers = written.Names.Select(x => (x.Place, x.Names, builder.Ask(x).Info)).ToLookup(static x => x.Place);
            var identity = SourceIdentity.FromPath(document.Path);
            var declared = written.Names.Where(static x => x.State == NameState.Declares).Select(static x => x.Place).ToHashSet();
            var at = written.Names.ToLookup(static x => x.Place);
            foreach (var place in at)
            {
                Check(answers[place.Key].All(static x => x.Names < 0 || x.Info is not null), "no answer", place.Key);
                var states = place.Select(static x => x.State).Distinct().ToArray();
                Check(place.Count() == 1 || states is [NameState.OneOf], "several answers", place.Key);
                foreach (var entry in place.Where(static x => x.Names >= 0))
                {
                    var row = written.Declarations[entry.Names];
                    var own = row.Places.Where(x => x.Document == identity).ToArray();
                    Check(row.Word is not null || own.All(declared.Contains), "a place that does not declare", place.Key);
                    Check(row.Places.Length != 0 || row.Word is null, "a declaration without a place", place.Key);
                    var word = text.Substring(place.Key.Name.Start, place.Key.Name.Length);
                    Check(
                        own.Length == 0 || row.Word is not null || word is "Self" or "base" or "init" || own.Any(x => text.Substring(x.Name.Start, x.Name.Length) == word),
                        "spelled otherwise",
                        place.Key);
                }
            }

            using var lexer = new Tokenizer(new Compilation(c.Kimigayo, c.Project).Diagnostics.GetOrAddCollection("names"), document);
            lexer.ReadAll();
            for (var i = 0; c.Binding.Issues.Count == 0 && !c.Diagnostics.HasErrors && !Excluding().IsMatch(text) && i < lexer.Tokens.Length; i++)
            {
                var (place, before) = (new NamePlace(identity, lexer.Tokens[i].Span), i == 0 ? TokenKind.Separator : lexer.Tokens[i - 1].Kind);
                if (lexer.Tokens[i].Kind is TokenKind.Identifier or TokenKind.Self && before is not (TokenKind.Sharp or TokenKind.Dollar))
                {
                    read++;
                    var word = text.Substring(place.Name.Start, place.Name.Length);
                    var kind = before == TokenKind.At || SemanticsMaskHelper.TryParse(word, out SemanticsKind _) ? AtWords.KindOf(word) : AtWordKind.None;
                    Check(at.Contains(place) || kind != AtWordKind.None || Words.Contains(word), "no entry", place);
                }
            }

            foreach (var entry in HoverBuilder.Create(c).Documents[identity].Entries)
            {
                Check(answers[new(identity, entry.Span)].All(x => x.Info is { } info && new HoverAgreement().Equal(entry, new(entry.Span, info))), "another answer than Hover's", new(identity, entry.Span));
                var places = entry.Info.Declarations.SelectMany(static x => x.Origins).Concat(entry.Info.Variable?.Declaration.Origins ?? [])
                    .Select(static x => new NamePlace(SourceIdentity.FromPath(x.Source), x.Name)).ToHashSet();
                var rows = at[new(identity, entry.Span)].SelectMany(static x => new[] { x.Names, x.Through }).Where(static x => x >= 0).ToArray();
                var found = rows.SelectMany(x => written.Declarations[x].Places).ToArray();

                // At a pair's first Name Hover shows the pair, at an associated Type's specification the specification itself.
                if (places.Count != 0 && found.Length != 0 && !rows.Any(x => written.SourceOf(x).Symbol is { Kind: BindingSymbolKind.SemanticsParameter or BindingSymbolKind.AssociatedType }))
                {
                    asked++;
                    Check(found.Any(x => places.Any(y => y.Document == x.Document && y.Name.Start <= x.Name.Start && y.Name.End >= x.Name.End)), "another declaration than Hover's", new(identity, entry.Span));
                }
            }

            void Check(bool holds, string what, NamePlace place)
            {
                if (!holds && place.Document == identity)
                {
                    wrong.AppendLine(CultureInfo.InvariantCulture, $"{name}: {what}: {text.Substring(place.Name.Start, place.Name.Length)} at {document.GetSourceRange(place.Name).Start}");
                }
            }
        }

        Assert.True(wrong.Length == 0, wrong.ToString());
        Assert.True(asked > 2_000 && read > 2_000, $"{asked} {read}");
    }

    [GeneratedRegex("#(if|switch|Test)")]
    private static partial Regex Excluding();

    [GeneratedRegex("[⟦⟨]([^ ⟧⟩]+) ([^⟧⟩]+)[⟧⟩]")]
    private static partial Regex Mark();

    // The text without its marks, the marks by the start of the Name, and every place of each declaration.
    private static IEnumerable<string> Differences(params string[] marked) => Differences(true, marked);

    private static IEnumerable<string> DifferencesBesideErrors(params string[] marked) => Differences(false, marked);

    private static IEnumerable<string> Differences(bool accepted, string[] marked)
    {
        var texts = new string[marked.Length];
        var expected = new SortedDictionary<(int File, int Start), (string Name, string Means)>();
        var places = new Dictionary<string, List<NamePlace>>(StringComparer.Ordinal);
        for (var i = 0; i < marked.Length; i++)
        {
            var file = i;
            var removed = 0;
            var source = marked[i].Replace("\r\n", "\n", StringComparison.Ordinal);
            texts[i] = Mark().Replace(
                source,
                match =>
                {
                    var (means, name, start) = (match.Groups[1].Value, match.Groups[2].Value, match.Index - removed);
                    removed += match.Length - name.Length;
                    expected.Add((file, start), (name, (match.Value[0] == '⟦' ? "declares " : string.Empty) + means));
                    if (match.Value[0] == '⟦')
                    {
                        var number = means.Split('>')[0];
                        (places.TryGetValue(number, out var list) ? list : places[number] = []).Add(new(SourceIdentity.FromPath(PathOf(file)), new(start, name.Length)));
                    }

                    return name;
                }) + "\n";
        }

        var c = Create(false, texts);
        Assert.True(accepted == (c.Binding.Issues.Count == 0 && !c.Diagnostics.HasErrors), string.Join('\n', c.Binding.Issues));
        var written = HoverBuilder.Open(c).Written;
        var actual = new SortedDictionary<(int File, int Start), (string Name, string Means)>();
        foreach (var token in written.Names.GroupBy(static x => x.Place))
        {
            var file = Enumerable.Range(0, texts.Length).Single(x => SourceIdentity.FromPath(PathOf(x)) == token.Key.Document);
            var first = token.First();
            var means = first.State switch
            {
                NameState.Given => "?",
                NameState.Failed => "!",
                NameState.Syntax => "~",
                NameState.OneOf => string.Join('|', token.Select(x => Number(x.Names)).OrderBy(static x => int.Parse(x, CultureInfo.InvariantCulture))),
                _ => (first.State == NameState.Declares ? "declares " : string.Empty) + Number(first.Names) + (first.Through < 0 ? string.Empty : ">" + Number(first.Through)),
            };
            actual.Add((file, token.Key.Name.Start), (texts[file].Substring(token.Key.Name.Start, token.Key.Name.Length), means));
        }

        return expected.Except(actual).Select(static x => "expected " + x).Concat(actual.Except(expected).Select(static x => "found " + x)).Order(StringComparer.Ordinal);

        string Number(int number)
        {
            var row = written.Declarations[number];
            return row.Places.Length == 0 ? row.Word is null ? ":" : "without a place"
                : row.Places[0].Document.IsBuiltIn ? "*"
                : places.Where(x => x.Value.Count == row.Places.Length && x.Value.TrueForAll(y => row.Places.Contains(y))).Select(static x => x.Key).SingleOrDefault("another place") + (row.Word is { } word ? "." + word : string.Empty);
        }
    }

    private static string PathOf(int file) => file == 0 ? App : "part" + file.ToString(CultureInfo.InvariantCulture) + ".kimi";

    private static string Spelled(string text, NameDeclaration x) => (x.Word is { } word ? word + "@" : string.Empty) + text.Substring(x.Places[0].Name.Start, x.Places[0].Name.Length);

    private static Compilation Create(bool tests, params string[] texts)
    {
        var c = Compilation.CreateForTest();
        c.IsTestBuild = tests;
        Assert.True(c.Prepare(Windows));
        c.CollectHover = true;
        for (var i = 0; i < texts.Length; i++)
        {
            c.Kotonoha.AddSource(new(PathOf(i), texts[i]));
        }

        c.Bind();
        return c;
    }
}
