// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

/// <summary>A5 at a delivery. A body's (SPEC 6.3.4, 16.2.2, 15.6.3; DECISIONS R4-M156): a Return delivers local 0 to its caller, which uses
/// it, so local 0's holder is live after the Return and every reader of a live holder counts the delivered value: a constructor's Field
/// borrow it still carries is a Loan conflict at the Return. A construct's (SPEC 16.2.2; PLAN G3580): its value is used after the last scope it ends.</summary>
public sealed partial class MirBorrowsTest
{
    // The delivery shapes: a guard with a `drop`, and the calls the constructors make.
    private const string DeliveryShapes = """
        struct Watch {w}
            public let r: ref/Cel during w
            public init(r: ref/Cel during w) => self.r = r
            drop => ()
        group Del
            public func keepCel(slot: uniq/(ref/Cel during a), v: ref/Cel during a) => slot@follow = v
            public func seeCel(c: ref/Cel) => ()

        """;

    // A value whose Fields a match borrows as Places of its Subject, and a call that lends its argument.
    private const string LeavingShapes = """
        struct Kept
            public var task: Task
            public var more: Option<Task>
            public init()
                self.task = Task.init(1)
                self.more = .Some(Task.init(2))
        func look(value: ref/Task) -> ref/Task during value => value

        """;

    // SPEC 6.3.4 (Field borrows end before completion), 16.2.2-16.2.3 (completion is the delivery after Scope Exit), 15.6.3 and 15.6's holders
    // (DECISIONS R4-M156): a Field borrow the delivered receiver still carries is one conflict at the Return, its body block's or, for an
    // early `return`, the declaration's: stored into another Field (stored), through a second exclusive reference (twoUniq), in a `defer`
    // (deferred, deferredUniq), on an early return (early), through a local (viaLocal), in an Option under a branch (optional), and also where
    // the Field is overwritten later, since a part write ends none of the holder's Loans (overwritten). One stored into storage the body does
    // not own stays one record (outParam, outEarly, outDeferred; a Refuted Field borrow's derived, outCall). Valid: a guard local whose Loan
    // ends in Scope Exit (guarded), a `defer` reading a local (deferRead), a replacement ending the child before the delivery (replaced), a
    // local use (localUse), a parameter's Reborrow stored (paramStored), a local read (localRead), and a `drop`, whose Fields are destroyed in
    // place (dropped; DECISIONS R4-M103's reading L).
    [Fact]
    public void AFieldBorrowTheDeliveredReceiverCarriesConflictsAtTheReturn()
        => Assert.Equal(
            [
                "init: self.u = oStored", "init: self.u = oTwo", "init: self.u = oDeferred", "init: self.u = oDeferredU",
                "init: public init(oEarly: uniq/Cel during a, r: ref/Cel during a, flag: bool)", "init: self.u = oVia", "init: self.u = oOpt",
                "init: self.u = oOver", "init: self.u = oOut", "init: public init(oOutE: uniq/Cel during a, out: uniq/(ref/Cel during a), flag: bool)",
                "init: self.u = oOutD", "init: self.cel = Cel.init()",
            ],
            AnchorProblems(DeliveryShapes + """
                struct Stored {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oStored: uniq/Cel during a)
                        self.u = oStored
                        self.view = self.u@follow@ref
                struct TwoUniq {a}
                    public var u: uniq/Cel during a
                    public var w: uniq/Cel during a
                    public init(oTwo: uniq/Cel during a, y: uniq/Cel during a)
                        self.u = oTwo
                        self.w = y
                        self.w = self.u@follow@uniq
                struct Deferred {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oDeferred: uniq/Cel during a, r: ref/Cel during a)
                        self.u = oDeferred
                        self.view = r
                        defer => self.view = self.u@follow@ref
                struct DeferredUniq {a}
                    public var u: uniq/Cel during a
                    public var w: uniq/Cel during a
                    public init(oDeferredU: uniq/Cel during a, y: uniq/Cel during a)
                        self.u = oDeferredU
                        self.w = y
                        defer => self.w = self.u@follow@uniq
                struct Early {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oEarly: uniq/Cel during a, r: ref/Cel during a, flag: bool)
                        self.u = oEarly
                        self.view = r
                        if flag
                            self.view = self.u@follow@ref
                            return
                        self.view = r
                struct ViaLocal {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oVia: uniq/Cel during a, r: ref/Cel during a)
                        self.u = oVia
                        self.view = r
                        let k = self.u@follow@ref
                        self.view = k
                struct Optional {a}
                    public var u: uniq/Cel during a
                    public var view: Option<ref/Cel during a>
                    public init(oOpt: uniq/Cel during a)
                        self.u = oOpt
                        self.view = .None
                        if self.u.n > 0
                            self.view = .Some(self.u@follow@ref)
                struct Overwritten {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oOver: uniq/Cel during a, r: ref/Cel during a)
                        self.u = oOver
                        self.view = self.u@follow@ref
                        self.view = r
                struct OutParam {a}
                    public var u: uniq/Cel during a
                    public init(oOut: uniq/Cel during a, out: uniq/(ref/Cel during a))
                        self.u = oOut
                        out@follow = self.u@follow@ref
                struct OutEarly {a}
                    public var u: uniq/Cel during a
                    public init(oOutE: uniq/Cel during a, out: uniq/(ref/Cel during a), flag: bool)
                        self.u = oOutE
                        if flag
                            out@follow = self.u@follow@ref
                            return
                        let z: i32 = 1
                struct OutDeferred {a}
                    public var u: uniq/Cel during a
                    public init(oOutD: uniq/Cel during a, out: uniq/(ref/Cel during a))
                        self.u = oOutD
                        defer => out@follow = self.u@follow@ref
                struct OutCall {a}
                    public var cel: Cel
                    public init(out: uniq/(ref/Cel during a))
                        self.cel = Cel.init()
                        Del.keepCel(out, self.cel@ref)
                struct Guarded
                    public var cel: Cel
                    public init()
                        self.cel = Cel.init()
                        let g = Watch.init(self.cel@ref)
                struct DeferRead
                    public var cel: Cel
                    public init()
                        self.cel = Cel.init()
                        let r = self.cel@ref
                        defer => Del.seeCel(r)
                struct Replaced {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oRep: uniq/Cel during a, second: uniq/Cel during a)
                        self.u = oRep
                        self.view = self.u@follow@ref
                        self.u = second
                struct LocalUse {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oLocal: uniq/Cel during a, r: ref/Cel during a)
                        self.u = oLocal
                        self.view = r
                        let k = self.u@follow@ref
                        let m = k.n
                struct ParamStored {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oParam: uniq/Cel during a, r: uniq/Cel during a)
                        self.u = oParam
                        self.view = r@follow@ref
                struct LocalRead
                    public var cel: Cel
                    public init()
                        self.cel = Cel.init()
                        let r = self.cel@ref
                        _ = r
                struct Dropped {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(oDrop: uniq/Cel during a, r: ref/Cel during a)
                        self.u = oDrop
                        self.view = r
                    drop
                        self.view = self.u@follow@ref

                """));

    // SPEC 16.2.2 steps 3 to 5, 3.6, 14.2.1, 15.1.6 (PLAN G3580): a construct delivers its value after the last scope it
    // ends, so a value that borrows what one of them holds is an error at that borrow though nothing reads it later: a body's temporary
    // (do, if, else, else if, an arm, one with a guard, nested bodies), whole or in a Tuple or payload, whatever takes the value (a
    // binding, a discard, a match that reads none of it), an arm's own binding, and the match's own Subject (subject*), which ends after
    // the arms (fail-before: no record but at a transfer's, whose Move is its delivery, R5-M50: yielded, exited).
    [Fact]
    public void AValueThatBorrowsWhatItsConstructEndsConflictsUnread()
        => Assert.Equal(
            [
                "doBody: 1 + 1", "ifBody: 1 + 1", "elseBody: 1 + 1", "elseIf: 1 + 1", "arm: 1 + 1", "guarded: 1 + 1", "doInDo: 1 + 1", "ifInDo: 1 + 1",
                "doInIf: 1 + 1", "tuple: 1 + 1", "payload: 1 + 1", "reassignable: 1 + 1", "discarded: 1 + 1", "matched: 1 + 1", "armBinding: let v",
                "matchInDo: Kept.init()", "yielded: 1 + 1", "exited: 1 + 1", "subject: Kept.init()", "subjectPayload: Kept.init()", "subjectYielded: Kept.init()",
                "subjectTuple: Kept.init()", "subjectBorrow: Task.init(1)", "subjectCall: Task.init(1)",
            ],
            Problems(LeavingShapes + """
                func doBody()
                    let p = do => keep(1 + 1)
                func ifBody(c: bool, b: ref/i32)
                    let p = if c => keep(1 + 1) else => b
                func elseBody(c: bool, b: ref/i32)
                    let p = if c => b else => keep(1 + 1)
                func elseIf(c: bool, d: bool, b: ref/i32)
                    let p = if c => b else if d => keep(1 + 1) else => b
                func arm(c: bool, b: ref/i32)
                    let p = match c
                        true => keep(1 + 1)
                        false => b
                func guarded(n: i32, b: ref/i32)
                    let p = match n
                        let v if v == 1 => keep(1 + 1)
                        _ => b
                func doInDo()
                    let p = do => do => keep(1 + 1)
                func ifInDo(c: bool, b: ref/i32)
                    let p = do => if c => keep(1 + 1) else => b
                func doInIf(c: bool, b: ref/i32)
                    let p = if c => (do => keep(1 + 1)) else => b
                func tuple(c: bool, b: ref/i32)
                    let p = if c => (keep(1 + 1), 1) else => (b, 2)
                func payload()
                    let p: Option<ref/i32> = do => .Some(keep(1 + 1))
                func reassignable()
                    var p = do => keep(1 + 1)
                func discarded(c: bool, b: ref/i32)
                    _ = if c => keep(1 + 1) else => b
                func matched() -> i32
                    return match (do => keep(1 + 1))
                        _ => 0
                func armBinding()
                    let p = match Task.init(1)
                        let v => v@ref
                func matchInDo()
                    let p = do => match Kept.init().task
                        let v => v
                func yielded(c: bool, b: ref/i32)
                    let p = if c
                        yield keep(1 + 1)
                    else => b
                func exited()
                    let p = loop => exit keep(1 + 1)
                func subject()
                    let p = match Kept.init().task
                        let v => v
                func subjectPayload(t: ref/Task)
                    let p = match Kept.init().more
                        .Some(let v) => v
                        .None => t
                func subjectYielded()
                    let p = match Kept.init().task
                        let v
                            yield v
                func subjectTuple()
                    let p = match Kept.init().task
                        let v => (v, 1)
                func subjectBorrow()
                    let p = match Task.init(1)@ref
                        let v => v
                func subjectCall()
                    let p = match look(Task.init(1))
                        let v => v

                """));

    // The valid twins (the same rule): the value borrows what outlives the construct (bodies, places, subjects), or nothing of what ends
    // there (parts, number), it is discarded in its body (statement), it is one value of the position (one, SPEC 14.9.2 step 3), or its
    // operand's temporary ends with the statement, since a try is no body (tried, SPEC 17.3).
    [Fact]
    public void AValueThatBorrowsWhatOutlivesItsConstructIsDelivered()
        => Assert.Empty(Problems(LeavingShapes + """
            func bodies(c: bool, d: bool, n: i32, b: ref/i32)
                let p = do => keep(b)
                let q = if c => keep(b) else if d => (do => b) else => p
                var r = match n
                    let v if v == 1 => keep(q)
                    _ => b
                _ = if c => keep(b) else => r
            func places(c: bool)
                let kept = Kept.init()
                let p = if c => kept.task@ref else => look(kept.task)
                let q = do => match kept.more
                    .Some(let v) => v
                    .None => p
            func subjects(t: ref/Task)
                let kept = Kept.init()
                let p = match kept.task
                    let v => v
                let q = match Kept.init().more
                    .Some(let v) => t
                    .None => p
            func parts(b: ref/i32)
                let p = do => (b, size(1 + 1))
            func number() -> i32
                let p = match Kept.init().task
                    let v => v.value
                return p
            func statement(c: bool, b: ref/i32)
                do => _ = keep(1 + 1)
                if c => _ = keep(1 + 1)
            func one(c: bool)
                let p: ref/Task = if c => Task.init(1) else => Task.init(2)
                let q: ref/i32 = do => 1 + 1
            func tried() -> Option<i32>
                let p = try some(1 + 1)
                return .None
            func some(value: ref/i32) -> Option<ref/i32 during value> => .Some(value)

            """));

    // DIAGNOSTICS (A6 facts, DECISIONS R4-M156): the delivery's record has the Field borrow as its Anchor and no witness, since the
    // delivered value's next use is the caller's; a Refuted Field borrow stored where the body does not own is the derived conflict (its
    // Cause fact), whose Store is E's store, keepCel's call (Z18b). R7-O1 H: Binding judges no body relation, so a store whose Field borrow is Refuted (Assigned) is built too: its conflict
    // is derived from that relation, listed on the MIR side with its Cause, one published record (F-H-9's class; it was an Opaque).
    [Fact]
    public void TheDeliveryRecordCarriesItsAnchor()
    {
        var c = MirBuildTest.Compile(Prelude + RawShapes + OwnStepShapes + AnchorShapes + DeliveryShapes + """
            struct Stored {a}
                public var u: uniq/Cel during a
                public var view: ref/Cel during a
                public init(o: uniq/Cel during a)
                    self.u = o
                    self.view = self.u@follow@ref
            struct OutCall {a}
                public var cel: Cel
                public init(out: uniq/(ref/Cel during a))
                    self.cel = Cel.init()
                    Del.keepCel(out, self.cel@ref)

            """);
        var program = Analyze(c);
        var found = program.Problems.All.ToArray().Select((x, i) => (Problem: x, Index: i))
            .Where(static x => x.Problem.Code == DiagnosticCode.ComparisonLoanConflict_Kd && x.Problem.Subject.Module == 0)
            .Select(x => $"{Line(c, x.Problem.Subject)}: " + string.Join(", ", program.Problems.Facts(x.Index).ToArray()
                .Select(f => $"{f.Kind} {Line(c, f.Site)}")))
            .ToArray();
        Assert.Equal(
            [
                "self.u = o: Anchor self.u@follow@ref",
                "self.cel = Cel.init(): Anchor self.cel@ref, Store Del.keepCel(out, self.cel@ref), Cause self.cel@ref",
            ],
            found);
        var assigned = MirBuildTest.Compile(Prelude + RawShapes + OwnStepShapes + AnchorShapes + DeliveryShapes + """
            struct Assigned {a}
                public var cel: Cel
                public var view: ref/Cel during a
                public init(r: ref/Cel during a)
                    self.cel = Cel.init()
                    self.view = r
                    self.view = self.cel@ref

            """);
        Assert.True(assigned.Binding.Result.IsComplete);
        var derived = Analyze(assigned);
        Assert.Equal(
            ["self.cel = Cel.init(): Anchor self.cel@ref, Cause self.cel@ref"],
            derived.Problems.All.ToArray().Select((x, i) => (Problem: x, Index: i))
                .Where(static x => x.Problem.Code == DiagnosticCode.ComparisonLoanConflict_Kd && x.Problem.Subject.Module == 0)
                .Select(x => $"{Line(assigned, x.Problem.Subject)}: " + string.Join(", ", derived.Problems.Facts(x.Index).ToArray()
                    .Select(f => $"{f.Kind} {Line(assigned, f.Site)}"))));
    }

    // SPEC 15.6.3 and 15.6's holders, the same rule at an operand Move (DECISIONS R4-M156 (2)): a value holding a child formed through its
    // own reference Field, or a Tuple element's through another, conflicts at the Move that takes it into a local (moved, tupleMoved), a
    // call (consumed), the result (returned, tupleReturned) or an aggregate (aggregated); valid: its scope ends without a Move (scoped),
    // and a replacement ends the child before the Move (replacedFirst).
    [Fact]
    public void AnOperandMoveOfASelfHoldingValueConflictsAtTheMove()
        => Assert.Equal(
            ["moved: h", "consumed: h", "returned: h", "tupleMoved: t", "tupleReturned: t", "aggregated: x"],
            AnchorProblems(DeliveryShapes + """
                struct SelfPin {a}
                    public var u: uniq/Cel during a
                    public var view: ref/Cel during a
                    public init(o: uniq/Cel during a, r: ref/Cel during a)
                        self.u = o
                        self.view = r
                func take(h: SelfPin) => ()
                func moved(b: uniq/Cel, c: ref/Cel)
                    var h = SelfPin.init(b, r: c)
                    h.view = h.u@follow@ref
                    let m = h@move
                    let k = m.view.n
                func consumed(b: uniq/Cel, c: ref/Cel)
                    var h = SelfPin.init(b, r: c)
                    h.view = h.u@follow@ref
                    take(h@move)
                func returned(b: uniq/Cel during a, c: ref/Cel during a) -> SelfPin during a
                    var h = SelfPin.init(b, r: c)
                    h.view = h.u@follow@ref
                    return h@move
                func tupleMoved(b: uniq/Cel, c: ref/Cel)
                    var t: (uniq/Cel, ref/Cel) = (b, c)
                    t.1 = t.0@follow@ref
                    let m = t@move
                    let k = m.1.n
                func tupleReturned(b: uniq/Cel during a, c: ref/Cel during a) -> (uniq/Cel during a, ref/Cel during a)
                    var t: (uniq/Cel during a, ref/Cel during a) = (b, c)
                    t.1 = t.0@follow@ref
                    return t@move
                func aggregated(b: uniq/Cel during a) -> (ref/Cel during a, uniq/Cel during a)
                    var x = b
                    return (x@follow@ref, x)
                func scoped(b: uniq/Cel, c: ref/Cel)
                    var h = SelfPin.init(b, r: c)
                    h.view = h.u@follow@ref
                    seeCel(h.view)
                func replacedFirst(b: uniq/Cel, c: ref/Cel, d: uniq/Cel)
                    var h = SelfPin.init(b, r: c)
                    h.view = h.u@follow@ref
                    h.u = d
                    let m = h@move
                    let k = m.view.n

                """));
}
