// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a Field stores at a projection of a Type parameter is not read off what the argument's own Fields show (SPEC 15.6; PLAN G4072). The invalid
/// programs have no `unsafe` and printed the text of a dead string on dev 95fff25fe; all are labelled from SPEC before any run.</summary>
public sealed partial class MirBorrowsTest
{
    // `Fill` shows `w` behind a Slice alone, and `Desk` stores an exclusive reference to a `ref{w}`: `given` ends while `shown`, which is read later, may hold it
    // (6:9). The twin reads `shown` before that.
    [Theory]
    [InlineData("    let kind: C\n", "self.kind = kind@move")]
    [InlineData("", "()")]
    public void AStoredProjectionMayBeWrittenWhateverItsSubjectShows(string field, string set)
    {
        string Main(string inside, string outside) => $$"""
            public func main()
                let fallback = "none \(1)"
                var shown = fallback@ref
                let lines = [fallback@ref]
                do
                    let given = "given \(2)"
                    let variable = start(lines.slice(), shown@uniq).open()
                    variable@follow = given@ref
                    {{inside}}
                {{outside}}
            /// A kind of work: what its open item is.
            contract Work
                associate Item
            /// A line to be written in, beside the lines that others wrote.
            struct Fill {origin a, origin w, origin d}
                Self is Work
                associate Work.Item is uniq{a}/ref{w}/string
                let earlier: Slice<ref{w}/string>{d}
                public init(earlier: Slice<ref{w}/string>{d}) => self.earlier = earlier
            /// Work and its open item.
            struct Desk<C>
                C is Work
            {{field}}    let item: C.Item
                public init(kind: C, item: C.Item)
                    {{set}}
                    self.item = item@move
                public func open(self: Self) -> C.Item
                    let me = self@move
                    return me.item@move
            func start(lines: Slice<ref{origin w}/string>{origin d}, item: uniq{origin a}/ref{w}/string) -> Desk<Fill{a: a, w: w, d: d}>
                return Desk<Fill{a: a, w: w, d: d}>.init(Fill{a: a, w: w, d: d}.init(lines), item)
            """;
        Assert.Equal("6:9", Cells(Main("()", "Console.writeLine(shown)")));
        Assert.Equal(string.Empty, Cells(Main("Console.writeLine(shown)", "()")));
    }

    // `ByLine` names `w` only in the signature of a function that it keeps, and `Task` stores a `ref{w}`: the task carries the Loan of `given`, which ends
    // before the task is read (5:9). The twin has `given` live as long as the task.
    [Fact]
    public void AStoredProjectionCarriesWhatItsSubjectNamesInASignature()
    {
        string Main(string scope, string indent) => $$"""
            public func main()
                let first = "first \(1)"
                var task = checkLine(first@ref)
                {{scope}}
                {{indent}}let given = "given \(2)"
                {{indent}}task = checkLine(given@ref)
                Console.writeLine(task.item@follow)
            /// A kind of check: what it is made on.
            contract Check
                associate Item
            /// A check of a line by a function of the caller.
            struct ByLine {origin w}
                Self is Check
                associate Check.Item is ref{w}/string
                let isGood: (ref{w}/string) -> bool
                public init(isGood: (ref{w}/string) -> bool) => self.isGood = isGood@move
            /// A check and the item that it waits for.
            struct Task<C>
                C is Check
                let check: C
                public let item: C.Item
                public init(check: C, item: C.Item)
                    self.check = check@move
                    self.item = item@move
            func isEmpty(line: ref/string) -> bool => line@follow == ""
            func checkLine(line: ref{origin w}/string) -> Task<ByLine{w}> => Task<ByLine{w}>.init(ByLine{w}.init(isEmpty), line)
            """;
        Assert.Equal("5:9", Cells(Main("do", "    ")));
        Assert.Equal(string.Empty, Cells(Main("()", string.Empty)));
    }
}
