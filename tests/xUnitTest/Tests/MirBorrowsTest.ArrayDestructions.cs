// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>The shared acceptance tests of PLAN G264 U0′ (WORKFLOW Q11; written from the problem statement before either candidate):
/// A5's records at Array <c>truncate</c> and <c>removeAll</c> calls whose elements' destruction stores through a raw layer (SPEC 4.9.6,
/// 15.6.4, 16.3.1). U0′ published the two rows; A5 composes the destruction each row lists at the call (G264 U1, DECISIONS R4-M150,
/// which removed R4-M143's referent guard), and every row here holds before and after it.</summary>
public sealed partial class MirBorrowsTest
{
    // The problem statement's prelude: a Writer whose drop stores its q through its raw slot p (SPEC 15.6.4's example), a maker of one
    // from an abstract Type, a function item over `ref/Writer`, and a raw-writing helper a Closure's captures reach (the removeAllWrite
    // form, PLAN G266's). No shape Binding reports, so the published records are the forms' own.
    private const string DestructionShapes = """
        func inspect<T>(value: ref/T) => ()
        func usep<T>(p: raw/T) => ()
        func consume<T>(x: T) => ()
        func alwaysW(v: ref/Writer) -> bool => true
        func stash(p: raw/(raw/u8), q: raw/u8) -> bool
            unsafe => *p = q
            return true
        struct Writer
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public init(q: raw/u8)
                self.p = null
                unsafe => self.q = q
            drop
                unsafe => *self.p = self.q
        contract MakeW
            func make(p: raw/(raw/u8), q: raw/u8) -> Self

        """;

    // The problem statement's forms (its probe p1-forms and p3-plain): a Writer whose drop stores its q, which addresses w, which carries
    // y's Loan, into slot; appended, then the Array's elements destroyed by the operation and the Array consumed; Bad writes `y` before
    // `usep(slot)`, Ok after. truncateFull keeps the element (the row names no count, R4's settlement); Item passes a function item; Cap a
    // Closure capturing `b = y@ref`, used after the call; Gen an abstract element made by `T is MakeW`. The Plain forms hold `Array<i32>`:
    // a borrow of y live across the call, a Closure capturing it, one capturing the Array itself and an element borrow live at the call.
    private const string Forms = """
        func removeAllDrop2Bad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.removeAll(matching: func (v) => true)
            consume(a@move)
            y = 5
            usep(slot)
        func removeAllDrop2Ok()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.removeAll(matching: func (v) => true)
            consume(a@move)
            usep(slot)
            y = 5
        func truncateDrop3Bad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.truncate(0)
            consume(a@move)
            y = 5
            usep(slot)
        func truncateDrop3Ok()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.truncate(0)
            consume(a@move)
            usep(slot)
            y = 5
        func truncateFullBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.truncate(1)
            consume(a@move)
            y = 5
            usep(slot)
        func truncateFullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.truncate(1)
            consume(a@move)
            usep(slot)
            y = 5
        func clearDrop2Bad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.clear()
            consume(a@move)
            y = 5
            usep(slot)
        func clearDrop2Ok()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.clear()
            consume(a@move)
            usep(slot)
            y = 5
        func removeAllItemBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.removeAll(matching: alwaysW)
            consume(a@move)
            y = 5
            usep(slot)
        func removeAllItemOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.removeAll(matching: alwaysW)
            consume(a@move)
            usep(slot)
            y = 5
        func removeAllCapBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            let b = y@ref
            a.removeAll(matching: func [b] (v) => b@follow > 0)
            consume(a@move)
            usep(slot)
            y = 5
            inspect(b)
        func removeAllCapOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            let b = y@ref
            a.removeAll(matching: func [b] (v) => b@follow > 0)
            consume(a@move)
            usep(slot)
            inspect(b)
            y = 5
        func truncateGenBad<T>()
            T is MakeW
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var a: Array<T> = []
            a.append(T.make(p: slot@raw, q: w@raw@raw/u8))
            a.truncate(0)
            consume(a@move)
            y = 5
            usep(slot)
        func truncateGenOk<T>()
            T is MakeW
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var a: Array<T> = []
            a.append(T.make(p: slot@raw, q: w@raw@raw/u8))
            a.truncate(0)
            consume(a@move)
            usep(slot)
            y = 5
        func removeAllGenBad<T>()
            T is MakeW
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var a: Array<T> = []
            a.append(T.make(p: slot@raw, q: w@raw@raw/u8))
            a.removeAll(matching: func (v) => true)
            consume(a@move)
            y = 5
            usep(slot)
        func removeAllGenOk<T>()
            T is MakeW
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var a: Array<T> = []
            a.append(T.make(p: slot@raw, q: w@raw@raw/u8))
            a.removeAll(matching: func (v) => true)
            consume(a@move)
            usep(slot)
            y = 5
        func truncatePlainOk()
            var y: i32 = 1
            var a: Array<i32> = [1]
            let b = y@ref
            a.truncate(0)
            inspect(b)
            y = 5
        func removeAllPlainOk()
            var y: i32 = 1
            var a: Array<i32> = [1]
            let b = y@ref
            a.removeAll(matching: func (v) => true)
            inspect(b)
            y = 5
        func removeAllCapPlainBad()
            var y: i32 = 1
            var a: Array<i32> = [1]
            let b = y@ref
            a.removeAll(matching: func [b] (v) => b@follow > 0)
            y = 5
            inspect(b)
        func removeAllCapPlainOk()
            var y: i32 = 1
            var a: Array<i32> = [1]
            let b = y@ref
            a.removeAll(matching: func [b] (v) => b@follow > 0)
            inspect(b)
            y = 5
        func removeAllCapArrBad()
            var a: Array<i32> = [1]
            let v = a@ref
            a.removeAll(matching: func [v] (e) => v@follow.length > 0)
            inspect(v)
        func removeAllElemBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            let e = a[0]@ref
            a.removeAll(matching: func (v) => true)
            inspect(e)
            usep(slot)
            y = 5

        """;

    // The G266 forms, kept apart: a Closure capturing `p = slot@raw` and `q`, which carries y's Loan, stores q through p when called.
    private const string WriteForms = """
        func removeAllWriteBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            let p = slot@raw
            let q = w@raw@raw/u8
            var a: Array<i32> = [1]
            a.removeAll(matching: func [p, q] (v) => stash(p, q))
            consume(a@move)
            y = 5
            usep(slot)
        func removeAllWriteOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            let p = slot@raw
            let q = w@raw@raw/u8
            var a: Array<i32> = [1]
            a.removeAll(matching: func [p, q] (v) => stash(p, q))
            consume(a@move)
            usep(slot)
            y = 5

        """;

    // SPEC 4.9.6, 15.6.4, 16.3.1 (PLAN G264 U0′ and U1; DECISIONS R4-M147, R4-M150): a `truncate` or `removeAll` call composes the
    // destruction of the elements it removes, whichever argument form, a Closure, a function item (Item) or a capturing Closure (Cap),
    // and whatever the length argument (truncateFull: the row names no count); `clear`'s twins are the comparison. V from B1a (S2-h3: a
    // destruction whose drop stores through a raw layer retains nothing): the Writer elements' drops store q through their raw slot and
    // keep nothing of y, so the Drop2, Drop3, Full and Item forms, Bad and Ok, and removeAllCapOk are valid; removeAllCapBad errs at
    // `y = 5` by b's Loan, which its Closure captures and which is used after (I at every text; its Writer part retains nothing from B1a,
    // S2-h3, and carries nothing from A3a, S1-h18). Over an abstract `T` not proven Copy (Gen), the element's erased destruction (16.3.3,
    // BU-47's `0 Content store 0`) stores what the element holds, q, a raw pointer whose value carries no Loan and reaches no holder (SPEC
    // 5, S1-h18), so Bad and Ok are valid, FIRST raw C A3a (P-g; each erred at `y = 5` until then, as clearGen's). removeAllElemBad keeps
    // its activation conflict; its MIR-only `y = 5` rested on q's Loan and went at raw C A3a (V-h18, P-g).
    [Fact]
    public void ATruncateOrRemoveAllComposesItsElementsDestruction()
    {
        var c = MirBuildTest.Compile(DestructionShapes + Forms);
        Assert.Equal(
            [
                "removeAllCapBad: y = 5", "removeAllCapPlainBad: y = 5",
                "removeAllCapArrBad: a.removeAll(matching: func [v](e) => v@follow.length > 0) CallActivationConflict_Kd",
                "removeAllElemBad: a.removeAll(matching: func (v) => true) CallActivationConflict_Kd",
            ],
            Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]));
    }

    // SPEC 15.6, 15.6.4, 15.6.7, 4.9.6 (PLAN G264 U0′ and S1, G160; DECISIONS BU-67): the records each form publishes, the MIR's rows.
    // Since the MIR decides acceptance (R6-check H5, DECISIONS R5-M185), each Writer, Item and Cap form publishes A5's
    // record at `y = 5`, as ATruncateOrRemoveAllWhoseReferentMayObserveKeepsW
    // lists: the old analysis accepted these programs, and the MIR closes that unsound acceptance (H3b's 1r). Over an abstract `T` (Gen),
    // the element's erased destruction stores only q, a raw pointer whose value carries no Loan (SPEC 5, S1-h18), so Bad and Ok are valid
    // from raw C A3a (P-g; they erred at `y = 5` from G264 (S) S2 until then). The Plain forms are as SPEC
    // says: a borrow of y live across the call is valid (truncatePlainOk, removeAllPlainOk), a Closure capturing it keeps b's Loan
    // (removeAllCapPlainBad errs at `y = 5`, its twin valid; removeAllCapBad errs there, by b's Loan), and a Closure capturing the Array or
    // an element borrow live at the call is the activation conflict at the call (removeAllCapArrBad, removeAllElemBad: callbacks cannot
    // observe the Array); removeAllElemBad's `y = 5`, published from H5, went at raw C A3a (V-h18). Guards: each row holds today and must
    // hold after.
    [Theory]
    [InlineData("removeAllDrop2Bad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("removeAllDrop2Ok", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("truncateDrop3Bad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("truncateDrop3Ok", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("truncateFullBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("truncateFullOk", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("clearDrop2Bad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("clearDrop2Ok", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("removeAllItemBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("removeAllItemOk", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("removeAllCapBad", "ComparisonLoanConflict_Kd y = 5")] // I by b's Loan (b is used after `y = 5`); its Writer part retains nothing from B1a (S2-h3) and carries nothing from A3a (S1-h18)
    [InlineData("removeAllCapOk", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("truncateGenBad", "")] // V by S1-h18 (the erased destruction stores q, a raw pointer whose value carries no Loan), FIRST raw C A3a (P-g)
    [InlineData("truncateGenOk", "")] // V by S1-h18 (the erased destruction stores q, a raw pointer whose value carries no Loan), FIRST raw C A3a (P-g)
    [InlineData("removeAllGenBad", "")] // V by S1-h18 (the erased destruction stores q, a raw pointer whose value carries no Loan), FIRST raw C A3a (P-g)
    [InlineData("removeAllGenOk", "")] // V by S1-h18 (the erased destruction stores q, a raw pointer whose value carries no Loan), FIRST raw C A3a (P-g)
    [InlineData("truncatePlainOk", "")]
    [InlineData("removeAllPlainOk", "")]
    [InlineData("removeAllCapPlainBad", "ComparisonLoanConflict_Kd y = 5")]
    [InlineData("removeAllCapPlainOk", "")]
    [InlineData("removeAllCapArrBad", "CallActivationConflict_Kd a.removeAll(matching: func [v] (e) => v@follow.length > 0)")]
    [InlineData("removeAllElemBad", "CallActivationConflict_Kd a.removeAll(matching: func (v) => true)")] // I by the activation conflict; its `y = 5` went at raw C A3a (V-h18: q carries no Loan; P-g)
    public void ATruncateOrRemoveAllCallPublishesItsRecords(string form, string records)
    {
        var source = DestructionShapes + Form(Forms, form) + "public func main() => ()\n";
        Assert.Equal($"{form}: {records}", $"{form}: {Records(source)}");
    }

    // Kept apart (PLAN G264's open point, not a row's): SPEC 15.6.4, storage reached through a Closure's captures may retain an argument
    // by the instantiated contract: `removeAll`'s callback stores q into slot through its captured p. q is a raw pointer, whose value
    // carries no Loan and no address from raw C A3a (SPEC 5, S1-h18; S2-h5), so removeAllWriteBad is valid (V, FIRST A3a, P-g; until then
    // it was labelled I at `y = 5` and Explicit, since G264 U1's composition does not reach the callback's call), as its Ok twin, which
    // uses slot before, is. Both are accepted.
    [Theory]
    [InlineData("removeAllWriteBad", "")]
    [InlineData("removeAllWriteOk", "")]
    public void ARemoveAllCallbackStoringThroughItsCapturesRetainsAsTheCallDoesPendingG264(string form, string expected)
    {
        var c = MirBuildTest.Compile(DestructionShapes + Form(WriteForms, form));
        Assert.Equal(expected.Length == 0 ? [] : [expected], Problems(c, Analyze(c), LoanCodes));
    }

    // PLAN P3's forms (probes g160-rem P1-P4, m-p3rv): kk's exclusive Loan r reaches spare, a raw pointer; q addresses other; a box whose
    // drop writes 7 through p (PunBox: a usize over other's raw/u8 Place, a pun, SPEC 5.2; PunBoxC: through its own raw/usize conversion
    // of q) is destroyed by a published operation's destruction of its Callable input, then `stash(q, spare)` may store r's Loan into
    // other (5.7 Calls), so where the destruction has punned other, kk = 2 conflicts (15.6.4). The keys are the same drops in
    // `insertOrReplace`'s unused key (composed since R4-M150).
    private const string MatchingForms = """
        func stash(slot: raw/(raw/u8), value: raw/u8) => ()
        func usep(p: raw/u8) => ()
        struct QuietBox
            public var p: raw/usize
            public init()
                self.p = null
        struct PunBox
            public var p: raw/usize
            public init()
                self.p = null
            drop
                if self.p != null
                    unsafe => *self.p = 7
        struct PunBoxC
            public var p: raw/(raw/(raw/u8))
            public init()
                self.p = null
            drop
                let s = self.p@raw/usize
                if s != null
                    unsafe => *s = 7
        struct PunKeyC
            Self is Equatable
            public var p: raw/(raw/(raw/u8))
            public var n: i32
            public init(n: i32)
                self.p = null
                self.n = n
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.n == other.n
        struct DropKey
            Self is Equatable
            public var p: raw/usize
            public var n: i32
            public init(n: i32)
                self.p = null
                self.n = n
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.n == other.n
            drop
                if self.p != null
                    unsafe => *self.p = 7
        struct DropKeyC
            Self is Equatable
            public var p: raw/(raw/(raw/u8))
            public var n: i32
            public init(n: i32)
                self.p = null
                self.n = n
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.n == other.n
            drop
                let s = self.p@raw/usize
                if s != null
                    unsafe => *s = 7
        struct StashKey
            Self is Equatable
            public var p: raw/(raw/u8)
            public var v: raw/u8
            public var n: i32
            public init(n: i32)
                self.p = null
                self.v = null
                self.n = n
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.n == other.n
            drop
                if self.p != null
                    unsafe => *self.p = self.v
        struct StashBox
            public var p: raw/(raw/u8)
            public var v: raw/u8
            public init()
                self.p = null
                self.v = null
            drop
                if self.p != null
                    unsafe => *self.p = self.v
        func p3QuietOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = QuietBox.init()
            unsafe => box.p = q@raw@raw/usize
            var a: Array<i32> = [1, 2]
            a.removeAll(matching: func [box@move] (v: ref/i32) -> bool => v > 0)
            stash(q, spare)
            kk = 2
        func p3TypedOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            var box = PunBox.init()
            unsafe => box.p = junk@raw
            var a: Array<i32> = [1, 2]
            a.removeAll(matching: func [box@move] (v: ref/i32) -> bool => v > 0)
            stash(q, spare)
            kk = 2
        func p3RemoveAllBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            var a: Array<i32> = [1, 2]
            a.removeAll(matching: func [box@move] (v: ref/i32) -> bool => v > 0)
            stash(q, spare)
            kk = 2
        func p3ConvBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBoxC.init()
            unsafe => box.p = q@raw
            var a: Array<i32> = [1, 2]
            a.removeAll(matching: func [box@move] (v: ref/i32) -> bool => v > 0)
            stash(q, spare)
            kk = 2
        func p3FnValueBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            var a: Array<i32> = [1, 2]
            let f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            a.removeAll(matching: f@move)
            stash(q, spare)
            kk = 2
        func p3DirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            let c = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = c@move
            stash(q, spare)
            kk = 2
        func sortQuietOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = QuietBox.init()
            unsafe => box.p = q@raw@raw/usize
            var a: Array<i32> = [2, 1]
            a.sort(by: func [box@move] (x: ref/i32, y: ref/i32) -> i32 => 0)
            stash(q, spare)
            kk = 2
        func sortPunBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            var a: Array<i32> = [2, 1]
            a.sort(by: func [box@move] (x: ref/i32, y: ref/i32) -> i32 => 0)
            stash(q, spare)
            kk = 2
        func sortConvBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBoxC.init()
            unsafe => box.p = q@raw
            var a: Array<i32> = [2, 1]
            a.sort(by: func [box@move] (x: ref/i32, y: ref/i32) -> i32 => 0)
            stash(q, spare)
            kk = 2
        func sortDirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            let c = func [box@move] (x: ref/i32, y: ref/i32) -> i32 => 0
            _ = c@move
            stash(q, spare)
            kk = 2
        func equalsConvNoWriteOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var k = PunKeyC.init(n: 1)
            unsafe => k.p = q@raw
            var d: Dictionary<PunKeyC, i32> = [:]
            _ = d.insertOrReplace(PunKeyC.init(n: 1), 1)
            _ = d.insertOrReplace(k@move, 2)
            stash(q, spare)
            kk = 2
        func dictKeyDropPunBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var k = DropKey.init(n: 1)
            unsafe => k.p = q@raw@raw/usize
            var d: Dictionary<DropKey, i32> = [:]
            _ = d.insertOrReplace(DropKey.init(n: 1), 1)
            _ = d.insertOrReplace(k@move, 2)
            stash(q, spare)
            kk = 2
        func dictKeyDropConvBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var k = DropKeyC.init(n: 1)
            unsafe => k.p = q@raw
            var d: Dictionary<DropKeyC, i32> = [:]
            _ = d.insertOrReplace(DropKeyC.init(n: 1), 1)
            _ = d.insertOrReplace(k@move, 2)
            stash(q, spare)
            kk = 2
        func dictKeyStoreBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var k = StashKey.init(n: 1)
            unsafe => k.p = q
            unsafe => k.v = spare
            var d: Dictionary<StashKey, i32> = [:]
            _ = d.insertOrReplace(StashKey.init(n: 1), 1)
            _ = d.insertOrReplace(k@move, 2)
            kk = 2
            usep(other)
        func p3StoreSavedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = StashBox.init()
            unsafe => box.p = q
            unsafe => box.v = spare
            var a: Array<i32> = [1, 2]
            a.removeAll(matching: func [box@move] (v: ref/i32) -> bool => v > 0)
            let saved = other
            kk = 2
            usep(saved)
        func p3StoreSavedOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = StashBox.init()
            unsafe => box.p = q
            box.v = null
            var a: Array<i32> = [1, 2]
            a.removeAll(matching: func [box@move] (v: ref/i32) -> bool => v > 0)
            let saved = other
            kk = 2
            usep(saved)
        func p3SiblingSavedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = StashBox.init()
            unsafe => box.p = q
            box.v = null
            var a: Array<i32> = [1, 2]
            a.removeAll(matching: func [box@move, spare] (v: ref/i32) -> bool => v > 0)
            let saved = other
            kk = 2
            usep(saved)
        func sortStoreSavedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = StashBox.init()
            unsafe => box.p = q
            unsafe => box.v = spare
            var a: Array<i32> = [2, 1]
            a.sort(by: func [box@move] (x: ref/i32, y: ref/i32) -> i32 => 0)
            let saved = other
            kk = 2
            usep(saved)
        func sortStoreSavedOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = StashBox.init()
            unsafe => box.p = q
            box.v = null
            var a: Array<i32> = [2, 1]
            a.sort(by: func [box@move] (x: ref/i32, y: ref/i32) -> i32 => 0)
            let saved = other
            kk = 2
            usep(saved)
        func stashDirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = StashBox.init()
            unsafe => box.p = q
            unsafe => box.v = spare
            _ = box@move
            let saved = other
            kk = 2
            usep(saved)
        func stashClosureDirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = StashBox.init()
            unsafe => box.p = q
            unsafe => box.v = spare
            let c = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = c@move
            let saved = other
            kk = 2
            usep(saved)
        func dictKeyStoreSavedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var k = StashKey.init(n: 1)
            unsafe => k.p = q
            unsafe => k.v = spare
            var d: Dictionary<StashKey, i32> = [:]
            _ = d.insertOrReplace(StashKey.init(n: 1), 1)
            _ = d.insertOrReplace(k@move, 2)
            let saved = other
            d = [:]
            kk = 2
            usep(saved)
        func dictKeyStoreSavedOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var k = StashKey.init(n: 1)
            unsafe => k.p = q
            k.v = null
            var d: Dictionary<StashKey, i32> = [:]
            _ = d.insertOrReplace(StashKey.init(n: 1), 1)
            _ = d.insertOrReplace(k@move, 2)
            let saved = other
            d = [:]
            kk = 2
            usep(saved)

        """;

    // SPEC 4.9.6 ("Calls of `matching`; destruction of the removed `T`" and of `matching`, which `removeAll` consumes), 15.6.4 (a
    // destruction retains as a call of each `drop` it runs, composed at the call), 16.3.3 (a by-value input's cleanup is the callee's):
    // `removeAll` composes its `matching`'s destruction as the caller's own drop of that Closure would (P3d), and `insertOrReplace` its
    // unused key's. Labels from SPEC, before any run: p3QuietOk V (no drop); p3TypedOk V (the drop writes a usize over a usize Place, no
    // pun, 5.2); p3RemoveAllBad I at kk = 2 (the drop puns other, 5.2, so spare's Loan stored there outlives kk = 2, 15.6.4); p3ConvBad I
    // at kk = 2 (the same through its own raw/usize pointer); p3FnValueBad I at kk = 2 (a Function value's erased destruction, 16.3.3,
    // retains as an abstract value's drop, 15.6.4), a guard rejected on dev and head; p3DirectBad I at kk = 2 (the caller's own drop, the
    // guard); equalsConvNoWriteOk V; dictKeyDropPunBad, dictKeyDropConvBad I at kk = 2 (the key's composed drop, R4-M150);
    // dictKeyStoreBad V by S1-h18 (the key's drop stores spare into other, but spare is a raw pointer whose value carries no Loan; I at kk
    // = 2 by 5.7 Calls and 15.6 Addresses until raw C A3a, P-g). Fail-before (dev 27ce27522): p3RemoveAllBad and p3ConvBad are accepted.
    [Theory]
    [InlineData("p3QuietOk", "")]
    [InlineData("p3TypedOk", "")]
    [InlineData("p3RemoveAllBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("p3ConvBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("p3FnValueBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("p3DirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("equalsConvNoWriteOk", "")]
    [InlineData("dictKeyDropPunBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("dictKeyDropConvBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("dictKeyStoreBad", "")] // V by S1-h18 (the key's drop stores spare, a raw pointer whose value carries no Loan), FIRST raw C A3a (P-g)
    public void ARemoveAllComposesItsMatchingsDestruction(string form, string records)
    {
        var source = MatchingForms[..MatchingForms.IndexOf("func p3QuietOk(", StringComparison.Ordinal)] + Form(MatchingForms, form) + "public func main() => ()\n";
        Assert.Equal($"{form}: {records}", $"{form}: {Records(source)}");
    }

    // SPEC 4.9.6, 15.6.4, 16.3.3 (P3, O-412 (1)): `sort(by:)` consumes `by` and destroys it inside the operation, so the call composes
    // its destruction as the caller's own drop of that Closure would (sortDirectBad, the guard). Labels from SPEC, before any run:
    // sortQuietOk V (no drop); sortPunBad I at kk = 2 (the drop puns other, 5.2, so spare's Loan stored there outlives kk = 2, 15.6.4);
    // sortConvBad I at kk = 2 (the same through its own raw/usize pointer); sortDirectBad I at kk = 2. Fail-before (commit 2, `sort`
    // without a row): sortPunBad and sortConvBad are accepted.
    [Theory]
    [InlineData("sortQuietOk", "")]
    [InlineData("sortPunBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("sortConvBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("sortDirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    public void ASortByComposesItsBysDestruction(string form, string records)
        => this.ARemoveAllComposesItsMatchingsDestruction(form, records);

    // SPEC 15.6.4, 16.3.1 (DECISIONS R4-M226): a destruction's `self` refers to the destroyed part, so a by-value input a callee destroys
    // (4.9.6: of `matching`, of `by`, the unused key) is read as a kept Drop of the argument's Place reads it: the argument's own value
    // and, by 15.6's whole holder, every Loan its holder carries. Labels from SPEC, before any run: p3StoreSavedBad I at kk = 2 (the
    // box's composed drop stores spare, r's Loan, into other, read after kk = 2 through saved; 4.9.6 "destruction of `matching`");
    // p3StoreSavedOk V (the drop stores null); p3SiblingSavedBad I at kk = 2 (the drop stores box.v, null, but a read through `self`
    // carries every Loan of its holder, the Closure, which captures spare; 15.6, tupDropOk's class); sortStoreSavedBad I at kk = 2 (4.9.6
    // "destruction of `by`"); sortStoreSavedOk V; stashDirectBad, stashClosureDirectBad I at kk = 2 (the caller's own Drops of the box and
    // of the Closure, the oracle twins); dictKeyStoreSavedBad I at kk = 2 and dictKeyStoreSavedOk V, guards (the key's Loans join d,
    // 4.9.6, whose own destruction composes the same drop, so no key row observes the receiver; review C3). Fail-before (commit 3):
    // p3StoreSavedBad, p3SiblingSavedBad and sortStoreSavedBad are accepted.
    [Theory]
    [InlineData("p3StoreSavedBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("p3StoreSavedOk", "")]
    [InlineData("p3SiblingSavedBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("sortStoreSavedBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("sortStoreSavedOk", "")]
    [InlineData("stashDirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("stashClosureDirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("dictKeyStoreSavedBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("dictKeyStoreSavedOk", "")]
    public void AByValueInputsDestructionReadsItsArgumentAsAKeptDropDoes(string form, string records)
        => this.ARemoveAllComposesItsMatchingsDestruction(form, records);

    // SPEC 15.6.4 (P3): each `removeAll` call composes its `matching`'s destruction once, the drop rows of its Closure's Type memoized
    // (DropRows), so the composition's own work over N calls (A5's work with PunBox's drop less the same body with QuietBox, which has
    // none; the body's own dataflow grows faster, a ratio of 3.2 at these N) grows linearly: at N = 8, 16 and 32 the second difference
    // stays within 3 times the first.
    [Fact]
    public void ARemoveAllsMatchingDestructionWorkGrowsLinearly()
    {
        const string Calls = "func shape()\n«N:    var box{0} = Box.init()\n    var a{0}: Array<i32> = [1]\n" +
            "    a{0}.removeAll(matching: func [box{0}@move] (v: ref/i32) -> bool => v > 0)\n»public func main() => ()\n";
        var prelude = MatchingForms[..MatchingForms.IndexOf("func p3QuietOk(", StringComparison.Ordinal)];
        long[] work = [.. new[] { 8, 16, 32 }.Select(n => Measured(prelude + Expand(Calls.Replace("Box.", "PunBox.", StringComparison.Ordinal), n, 0)).Work -
            Measured(prelude + Expand(Calls.Replace("Box.", "QuietBox.", StringComparison.Ordinal), n, 0)).Work)];
        output.WriteLine($"N 8, 16, 32: composed work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // PLAN G1575's forms (SPEC 16.3.3, 15.6 Holders): P3's head lines (kk's exclusive Loan r reaches spare; q addresses other) beside a
    // Function value whose erased destruction may write what its holder carries. FnPair and Outer nest one beside a raw Field, FnTwo two,
    // Mixed nests a declared drop, NLeaf is an open View Target's payload, and QPair is FnPair's shape over a part with no drop (the
    // scaling baseline).
    private const string ErasedForms = """
        struct FnPair
            public var f: (ref/i32) -> bool
            public var p: raw/usize
            public init(f: (ref/i32) -> bool)
                self.f = f@move
                self.p = null
        struct QPair
            public var f: QuietBox
            public var p: raw/usize
            public init(f: QuietBox)
                self.f = f@move
                self.p = null
        struct Outer
            public var inner: FnPair
            public var n: i32
            public init(inner: FnPair)
                self.inner = inner@move
                self.n = 0
        struct Mixed
            public var b: PunBox
            public var p2: raw/usize
            public init()
                self.b = PunBox.init()
                self.p2 = null
        open struct NBase
            public init() => ()
        struct NLeaf : NBase
            public var p: raw/usize
            public init() : base()
                self.p = null
            drop
                if self.p != null
                    unsafe => *self.p = 7
        struct FnTwo
            public var f1: (ref/i32) -> bool
            public var f2: (ref/i32) -> bool
            public var p: raw/usize
            public init(f1: (ref/i32) -> bool, f2: (ref/i32) -> bool)
                self.f1 = f1@move
                self.f2 = f2@move
                self.p = null
        func fnDirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            var f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = f@move
            stash(q, spare)
            kk = 2
        func p3FnValueDirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            let f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = f@move
            stash(q, spare)
            kk = 2
        func sortFnValueDirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            let f: (ref/i32, ref/i32) -> i32 = func [box@move] (x: ref/i32, y: ref/i32) -> i32 => 0
            _ = f@move
            stash(q, spare)
            kk = 2
        func fnValueQuietDirectBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = QuietBox.init()
            unsafe => box.p = q@raw@raw/usize
            let f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = f@move
            stash(q, spare)
            kk = 2
        func fnValueJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            var box = PunBox.init()
            unsafe => box.p = junk@raw
            let f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = f@move
            stash(q, spare)
            kk = 2
        func fnValueOtherHolderOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var other2: raw/u8 = null
            var q2: raw/(raw/u8) = other2@raw
            var box = PunBox.init()
            unsafe => box.p = q2@raw@raw/usize
            let f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = f@move
            stash(q, spare)
            kk = 2
        func fnPairBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            var pair = FnPair.init(func [box@move] (v: ref/i32) -> bool => v > 0)
            _ = pair@move
            stash(q, spare)
            kk = 2
        func fnPairSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var pair = FnPair.init(func [] (v: ref/i32) -> bool => v > 0)
            unsafe => pair.p = q@raw@raw/usize
            _ = pair@move
            stash(q, spare)
            kk = 2
        func fnPairSiblingBodyBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var pair = FnPair.init(func [] (v: ref/i32) -> bool => v > 0)
            unsafe => pair.p = q@raw@raw/usize
            _ = pair@move
            unsafe => *q = spare
            kk = 2
        func fnPairSiblingBodyLiveBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var pair = FnPair.init(func [] (v: ref/i32) -> bool => v > 0)
            unsafe => pair.p = q@raw@raw/usize
            _ = pair@move
            unsafe => *q = spare
            kk = 2
            usep(other)
        func fnPairSafeLiveBad()
            var kk: u8 = 1
            let r = kk@ref
            var pair = FnPair.init(func [] (v: ref/i32) -> bool => v > 0)
            _ = pair@move
            kk = 2
            let n = r@follow
        func fnPairNoStashOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var pair = FnPair.init(func [] (v: ref/i32) -> bool => v > 0)
            unsafe => pair.p = q@raw@raw/usize
            _ = pair@move
            kk = 2
        func fnPairJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            var box = PunBox.init()
            unsafe => box.p = junk@raw
            var pair = FnPair.init(func [box@move] (v: ref/i32) -> bool => v > 0)
            _ = pair@move
            stash(q, spare)
            kk = 2
        func fnFieldStoreBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            var pair = FnPair.init(func [] (v: ref/i32) -> bool => v > 0)
            pair.f = func [box@move] (v: ref/i32) -> bool => v > 0
            _ = pair@move
            stash(q, spare)
            kk = 2
        func fnFieldStoreSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            var box = PunBox.init()
            unsafe => box.p = junk@raw
            var pair = FnPair.init(func [] (v: ref/i32) -> bool => v > 0)
            pair.f = func [box@move] (v: ref/i32) -> bool => v > 0
            unsafe => pair.p = q@raw@raw/usize
            _ = pair@move
            stash(q, spare)
            kk = 2
        func fnTupleBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var box = PunBox.init()
            unsafe => box.p = q@raw@raw/usize
            var f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            var t = (f@move, 0)
            _ = t@move
            stash(q, spare)
            kk = 2
        func tupSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var t = (g@move, q@raw@raw/usize)
            _ = t@move
            stash(q, spare)
            kk = 2
        func tupSharedSiblingOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var t = (g@move, q@ref)
            _ = t@move
            stash(q, spare)
            kk = 2
        func deepSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var o = Outer.init(FnPair.init(g@move))
            unsafe => o.inner.p = q@raw@raw/usize
            _ = o@move
            stash(q, spare)
            kk = 2
        func deepOtherHolderOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var other2: raw/u8 = null
            var q2: raw/(raw/u8) = other2@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var o = Outer.init(FnPair.init(g@move))
            unsafe => o.inner.p = q2@raw@raw/usize
            _ = o@move
            stash(q, spare)
            kk = 2
        func optFnSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            var o: Option<FnPair> = .Some(pair@move)
            _ = o@move
            stash(q, spare)
            kk = 2
        func optFnSiblingJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            var o: Option<FnPair> = .Some(pair@move)
            _ = o@move
            stash(q, spare)
            kk = 2
        func closureEnvSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            var c = func [pair@move] (v: ref/i32) -> bool => v > 0
            _ = c@move
            stash(q, spare)
            kk = 2
        func closureEnvSiblingJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            var c = func [pair@move] (v: ref/i32) -> bool => v > 0
            _ = c@move
            stash(q, spare)
            kk = 2
        func twoFnSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var t2 = FnTwo.init(g@move, g2@move)
            unsafe => t2.p = q@raw@raw/usize
            _ = t2@move
            stash(q, spare)
            kk = 2
        func twoFnSiblingJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var t2 = FnTwo.init(g@move, g2@move)
            unsafe => t2.p = junk@raw
            _ = t2@move
            stash(q, spare)
            kk = 2
        func mixedDropBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var m = Mixed.init()
            unsafe => m.b.p = q@raw@raw/usize
            _ = m@move
            stash(q, spare)
            kk = 2
        func mixedDropSiblingBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            var m = Mixed.init()
            unsafe => m.b.p = junk@raw
            unsafe => m.p2 = q@raw@raw/usize
            _ = m@move
            stash(q, spare)
            kk = 2
        func nbaseLeafBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var o: obj/NLeaf = NLeaf.init()@obj
            unsafe => o.p = q@raw@raw/usize
            var b: obj/NBase = o@move@obj/NBase
            _ = b@move
            stash(q, spare)
            kk = 2
        func nbaseLeafJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            var o: obj/NLeaf = NLeaf.init()@obj
            unsafe => o.p = junk@raw
            var b: obj/NBase = o@move@obj/NBase
            _ = b@move
            stash(q, spare)
            kk = 2
        func twoHopCallBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var q3: raw/(raw/(raw/u8)) = q@raw
            var box = PunBox.init()
            unsafe => box.p = q3@raw@raw/usize
            var a: Array<i32> = [1, 2]
            let f: (ref/i32) -> bool = func [box@move] (v: ref/i32) -> bool => v > 0
            a.removeAll(matching: f@move)
            stash(q, spare)
            kk = 2
        func derefFnBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            let rp = pair@uniq
            rp.f = g2@move
            stash(q, spare)
            kk = 2
        func derefFnJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            let rp = pair@uniq
            rp.f = g2@move
            stash(q, spare)
            kk = 2
        func derefFnSoleBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            let rp = pair@uniq
            rp.f = g2@move
            stash(q, spare)
            other = null
            kk = 2
        func derefFnSoleJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            let rp = pair@uniq
            rp.f = g2@move
            stash(q, spare)
            other = null
            kk = 2
        func derefOuterSoleBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var o = Outer.init(FnPair.init(g@move))
            unsafe => o.inner.p = q@raw@raw/usize
            let ro = o@uniq
            ro.inner.f = g2@move
            stash(q, spare)
            other = null
            kk = 2
        func derefOuterSoleJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var o = Outer.init(FnPair.init(g@move))
            unsafe => o.inner.p = junk@raw
            let ro = o@uniq
            ro.inner.f = g2@move
            stash(q, spare)
            other = null
            kk = 2
        func derefThroughSoleBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            let rp = pair@uniq
            unsafe => rp.p = q@raw@raw/usize
            rp.f = g2@move
            stash(q, spare)
            other = null
            kk = 2
        func derefThroughSoleJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            let rp = pair@uniq
            unsafe => rp.p = junk@raw
            rp.f = g2@move
            stash(q, spare)
            other = null
            kk = 2
        func derefNoDropSoleOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            stash(q, spare)
            other = null
            kk = 2
        func arrFnClearBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            var a: Array<FnPair> = []
            a.append(pair@move)
            a.clear()
            stash(q, spare)
            kk = 2
        func arrFnClearJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            var a: Array<FnPair> = []
            a.append(pair@move)
            a.clear()
            stash(q, spare)
            kk = 2
        func arrLitClearSoleBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            var a: Array<FnPair> = [pair@move]
            a.clear()
            stash(q, spare)
            other = null
            kk = 2
        func arrLitClearSoleJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            var a: Array<FnPair> = [pair@move]
            a.clear()
            stash(q, spare)
            other = null
            kk = 2
        func arrLitTruncateSoleBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            var a: Array<FnPair> = [pair@move]
            a.truncate(0)
            stash(q, spare)
            other = null
            kk = 2
        func arrLitTruncateSoleJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            var a: Array<FnPair> = [pair@move]
            a.truncate(0)
            stash(q, spare)
            other = null
            kk = 2
        func replaceSoleBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            pair = FnPair.init(g2@move)
            stash(q, spare)
            other = null
            kk = 2
        func replaceSoleJunkOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var junk: usize = 0
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            let g2: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = junk@raw
            pair = FnPair.init(g2@move)
            stash(q, spare)
            other = null
            kk = 2
        func arrLitNoClearSoleOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let g: (ref/i32) -> bool = func [] (v: ref/i32) -> bool => v > 0
            var pair = FnPair.init(g@move)
            unsafe => pair.p = q@raw@raw/usize
            var a: Array<FnPair> = [pair@move]
            stash(q, spare)
            other = null
            kk = 2

        """;

    // SPEC 16.3.3, 15.6 Holders, 15.6.4 route 1 (PLAN G1575): a Function value's erased destruction (and an open View Target's payload's)
    // retains as an abstract value's drop, so it writes the holders its holder's Loans and addresses name and may leave its own pointer
    // there; stash's store of spare, which carries r's Loan, through q may then lie in storage the body does not own, and kk = 2
    // conflicts. A destruction row with no output at its receiver takes route 1 there (R4-M221's site 5),
    // whatever destroys the part: a Drop of the root or of a nested part beside the address (the whole holder), a Drop past a Deref
    // (DropReceiver's Reborrow; in the *Sole rows `other = null` ends other's Loans before kk = 2, so that destruction is the only use
    // carrying q's address), or an operation's cleanup (clear, truncate; guards, since the operation's own Call puns q first).
    // Labels from SPEC, before any run; each I row is I at kk = 2 by that chain. The root (16.3.3): fnDirectBad, p3FnValueDirectBad,
    // sortFnValueDirectBad, fnValueQuietDirectBad I (f's erased destruction uses the whole holder f, whose captured box carries q's
    // address; its effects are unknown, so QuietBox's lack of a drop is not taken); nbaseLeafBad I (b's View Target NBase is not
    // Sealed, so its payload's destruction is erased). A nested part (15.6 Holders: its destruction uses the whole holder, which a
    // written value's Loans and addresses join): fnPairSiblingBad, fnFieldStoreBad, fnFieldStoreSiblingBad I (the holder pair);
    // fnTupleBad, tupSiblingBad I (a tuple element; t); deepSiblingBad I (two Fields deep; o); optFnSiblingBad I (the Case payload of
    // o's Some); closureEnvSiblingBad I (c's Closure environment, which captures pair); twoFnSiblingBad I (two erased rows in one
    // destruction of t2; one record). Past a Deref: derefFnSoleBad, derefOuterSoleBad, derefThroughSoleBad I (the old f's destruction
    // at the `=` through rp or ro; the whole holder pair or o). Guards, one record before and after: fnPairBad I (15.6.4: the init
    // Call's pun scan writes q first, design r1.2); mixedDropBad I (5.2: m.b's declared drop puns other); mixedDropSiblingBad I (15.6
    // Holders: m.b's drop uses the whole holder m); twoHopCallBad I (4.9.6, the destruction of `matching`); derefFnBad I (the old f at
    // the `=` through rp) and arrFnClearBad I (4.9.6 clear), whose pair and a also carry q's address at their scope-end destruction
    // after kk = 2; arrLitClearSoleBad, arrLitTruncateSoleBad I (4.9.6: clear and truncate destroy the elements); replaceSoleBad I
    // (13.7.1: the target's old value is destroyed). V: each *JunkOk twin (the holder carries junk's address only, a usize with no raw
    // layer, so route 1 never writes q and stash's store stays in other, unused after kk = 2); fnValueOtherHolderOk, deepOtherHolderOk
    // (the holder carries q2's address only; nothing it carries names q or other); fnPairNoStashOk (nothing carrying r's Loan is stored
    // through q); fnPairSiblingBodyBad (S2-h17-h19: the destruction gives q no reach, so the body's store lands in other, unused after
    // kk = 2; fnPairSiblingBodyLiveBad uses other after it, I until S1-h18); tupSharedSiblingOk (15.6.4 item 1: route 1 never writes a holder that only a shared Loan names); the controls
    // derefNoDropSoleOk and arrLitNoClearSoleOk (pair's and a's destruction follows kk = 2). P0's fnPairOk, fnFieldStoreOk and
    // mixedDropOk are the *SiblingBad rows. Fail-before: dev 6465f0e1dc accepts the implementation review's optFnSiblingBad,
    // closureEnvSiblingBad and twoFnSiblingBad, and F's head 268f6f9c00 the other root, nested-part and deref*SoleBad rows.
    // p3FnValueBad and p3DirectBad are ARemoveAllComposesItsMatchingsDestruction's rows; twoHopDirectBad (I, accepted: route 1's
    // reach-on past q3) is G1575's open rest.
    [Theory]
    [InlineData("fnDirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("p3FnValueDirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("sortFnValueDirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("fnValueQuietDirectBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("fnValueJunkOk", "")]
    [InlineData("fnValueOtherHolderOk", "")]
    [InlineData("fnPairBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("fnPairSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("fnPairSiblingBodyBad", "")] // V from A4 (S2-h17-h19: no punned reach; the destruction's store through pair.p retains nothing, S2-h3)
    // I at A4's text (15.6 Addresses: spare carries r's Loan; `*q = spare` adds it to other, used after kk = 2), V by S1-h18 (spare
    // carries no Loan, and `*q = spare` has no target), FIRST raw C A3a: fnPairSiblingBodyBad with a later use of other.
    [InlineData("fnPairSiblingBodyLiveBad", "")]
    [InlineData("fnPairSafeLiveBad", "ComparisonLoanConflict_Kd kk = 2")] // I (15.6 Live): r is read after kk = 2; AWarmDestructionAllocatesNothing's form.
    [InlineData("fnPairNoStashOk", "")]
    [InlineData("fnPairJunkOk", "")]
    [InlineData("fnFieldStoreBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("fnFieldStoreSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("fnTupleBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("tupSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("tupSharedSiblingOk", "")]
    [InlineData("deepSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("deepOtherHolderOk", "")]
    [InlineData("optFnSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("optFnSiblingJunkOk", "")]
    [InlineData("closureEnvSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("closureEnvSiblingJunkOk", "")]
    [InlineData("twoFnSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("twoFnSiblingJunkOk", "")]
    [InlineData("mixedDropBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("mixedDropSiblingBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("nbaseLeafBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("nbaseLeafJunkOk", "")]
    [InlineData("twoHopCallBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("derefFnBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("derefFnJunkOk", "")]
    [InlineData("derefFnSoleBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("derefFnSoleJunkOk", "")]
    [InlineData("derefOuterSoleBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("derefOuterSoleJunkOk", "")]
    [InlineData("derefThroughSoleBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("derefThroughSoleJunkOk", "")]
    [InlineData("derefNoDropSoleOk", "")]
    [InlineData("arrFnClearBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("arrFnClearJunkOk", "")]
    [InlineData("arrLitClearSoleBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("arrLitClearSoleJunkOk", "")]
    [InlineData("arrLitTruncateSoleBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("arrLitTruncateSoleJunkOk", "")]
    [InlineData("replaceSoleBad", "")] // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("replaceSoleJunkOk", "")]
    [InlineData("arrLitNoClearSoleOk", "")]
    public void AnErasedDestructionCarriesItsPartsAddresses(string form, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {Records(Erased(Form(ErasedForms, form)))}");

    // SPEC 15.6.4, 16.3.3 (PLAN G1575): each Drop of a pair composes its Function part's erased destruction once, route 1 at the row's
    // receiver key over the holder's one address, the drop rows memoized (DropRows), so the composition's own work over N drops (A5's
    // work with FnPair less the same body with QPair, whose QuietBox part composes no row) grows linearly: at N = 8, 16 and 32 the second
    // difference stays within 3 times the first.
    [Fact]
    public void AnErasedDestructionsWorkGrowsLinearly()
    {
        const string Drops = "func shape()\n    var other: raw/u8 = null\n    var q: raw/(raw/u8) = other@raw\n" +
            "«N:    var pair{0} = PAIR\n    unsafe => pair{0}.p = q@raw@raw/usize\n    _ = pair{0}@move\n»";
        long[] work = [.. new[] { 8, 16, 32 }.Select(n =>
            Measured(Erased(Expand(Drops.Replace("PAIR", "FnPair.init(func [] (v: ref/i32) -> bool => v > 0)", StringComparison.Ordinal), n, 0))).Work -
            Measured(Erased(Expand(Drops.Replace("PAIR", "QPair.init(QuietBox.init())", StringComparison.Ordinal), n, 0))).Work)];
        output.WriteLine($"N 8, 16, 32: composed work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // The published Error records of a program: each code and the first line of its subject, in order.
    internal static string Records(string source)
        => string.Join("; ", ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error)
            .Select(x => $"{x.Code} {source.Substring(x.Span.Start, x.Span.Length).Split('\n')[0].Trim()}"));

    // One form's function in a forms text: from its header to the next top-level declaration or the end.
    private static string Form(string forms, string name)
    {
        var start = forms.IndexOf($"func {name}(", StringComparison.Ordinal) is >= 0 and var found ? found : forms.IndexOf($"func {name}<", StringComparison.Ordinal);
        Assert.True(start >= 0, name);
        var end = forms.IndexOf("\nfunc ", start + 1, StringComparison.Ordinal);
        return end < 0 ? forms[start..] : forms[start..(end + 1)];
    }

    // A program over the erased forms' prelude (MatchingForms' and ErasedForms' declarations before their first form), then `body`.
    private static string Erased(string body)
        => MatchingForms[..MatchingForms.IndexOf("func p3QuietOk(", StringComparison.Ordinal)] +
            ErasedForms[..ErasedForms.IndexOf("func fnDirectBad(", StringComparison.Ordinal)] + body + "public func main() => ()\n";
}
