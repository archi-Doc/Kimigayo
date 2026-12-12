// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// R7-C4 commit 0 (PLAN G172, G955; design `design-g172.md` Revision 2 §2 and §7; the owner's O-484): the coverage table's programs, each labelled
// from SPEC before any run (the probes' labels.tsv, quoted per program). A row whose verdict dev gives is a guard; a row C4 moves is
// Explicit until the cutover (commit 3) removes the marker. An invalid row asserts its independent records (SPEC 23.1.2) as its label
// names them, one set in every order (C4 ruling 10 (2)); the records resting on them are left open (`...`): a header's
// InvalidConstraint_Kd over a failed conformance, a conformance's IncompatibleContractImplementation_Kd over its implementations'
// headers, a binding's inference failure over a failed binding it reads. They are dev's own, and R7-E5's per-problem inputs (D-924)
// settle them; C4 suppresses none.
public partial class AssociatedInferenceTest
{
    // invalid: 8.5.5 Completion: E.W = Never (w's declared result; holds with D.X and E.V pending), so b supplies Never and a supplies i32: conflicting complete Types at D's conformance.
    private const string C4N1D = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> Never => $abort(\"w\")\n    public func v(self: ref/Self) -> D.(DC).X => $abort(\"v\")\n()\n";

    // invalid: the same, declarations swapped.
    private const string C4N1E = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> Never => $abort(\"w\")\n    public func v(self: ref/Self) -> D.(DC).X => $abort(\"v\")\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\n()\n";

    // invalid: the same, E's implementations swapped.
    private const string C4N1EVw = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct E\n    Self is EC\n    public func v(self: ref/Self) -> D.(DC).X => $abort(\"v\")\n    public func w(self: ref/Self) -> Never => $abort(\"w\")\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\n()\n";

    // valid: twin of n1: w returns i32, so a and b agree on i32; E.V = D.X = i32 (D.X holds with E's values pending: a's i32).
    private const string C4N2D = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => 0\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> i32 => 0\n    public func v(self: ref/Self) -> D.(DC).X => $abort(\"v\")\n()\n";

    // valid: the same, swapped.
    private const string C4N2E = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> i32 => 0\n    public func v(self: ref/Self) -> D.(DC).X => $abort(\"v\")\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => 0\n()\n";

    // invalid: 8.5.5 Completion through two definitions: F.U = Never, E.W = F.U = Never (neither reads D), so D.X has i32 and Never.
    private const string C4N4Def = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract FC\n    associate U\n    associate R\n    func u(self: ref/Self) -> Self.U\n    func t(self: ref/Self) -> Self.R\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F.(FC).U => $abort(\"w\")\nstruct F\n    Self is FC\n    public func u(self: ref/Self) -> Never => $abort(\"u\")\n    public func t(self: ref/Self) -> D.(DC).X => $abort(\"t\")\n()\n";

    // invalid: the same, rotated.
    private const string C4N4Efd = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract FC\n    associate U\n    associate R\n    func u(self: ref/Self) -> Self.U\n    func t(self: ref/Self) -> Self.R\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F.(FC).U => $abort(\"w\")\nstruct F\n    Self is FC\n    public func u(self: ref/Self) -> Never => $abort(\"u\")\n    public func t(self: ref/Self) -> D.(DC).X => $abort(\"t\")\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\n()\n";

    // invalid: the same, rotated.
    private const string C4N4Fde = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract FC\n    associate U\n    associate R\n    func u(self: ref/Self) -> Self.U\n    func t(self: ref/Self) -> Self.R\nstruct F\n    Self is FC\n    public func u(self: ref/Self) -> Never => $abort(\"u\")\n    public func t(self: ref/Self) -> D.(DC).X => $abort(\"t\")\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F.(FC).U => $abort(\"w\")\n()\n";

    // invalid: 8.5.5: C.U is inferred from A.Item, B.Value from C.U, so with them pending A.Other's evidence determines nothing.
    private const string C4C3Abc = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\ncontract HC\n    associate U\n    func u(self: ref/Self) -> Self.U\nstruct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\nstruct B\n    Self is HB\n    public func value(self: ref/Self) -> C.(HC).U => 0\nstruct C\n    Self is HC\n    public func u(self: ref/Self) -> A.(HA).Item => 0\n()\n";

    // invalid: the same, rotated.
    private const string C4C3Bca = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\ncontract HC\n    associate U\n    func u(self: ref/Self) -> Self.U\nstruct B\n    Self is HB\n    public func value(self: ref/Self) -> C.(HC).U => 0\nstruct C\n    Self is HC\n    public func u(self: ref/Self) -> A.(HA).Item => 0\nstruct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\n()\n";

    // invalid: the same, rotated.
    private const string C4C3Cab = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\ncontract HC\n    associate U\n    func u(self: ref/Self) -> Self.U\nstruct C\n    Self is HC\n    public func u(self: ref/Self) -> A.(HA).Item => 0\nstruct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\nstruct B\n    Self is HB\n    public func value(self: ref/Self) -> C.(HC).U => 0\n()\n";

    // valid: A.Item explicit: C.U = B.Value = A.Other = i32.
    private const string C4C3X = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\ncontract HC\n    associate U\n    func u(self: ref/Self) -> Self.U\nstruct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\nstruct B\n    Self is HB\n    public func value(self: ref/Self) -> C.(HC).U => 0\nstruct C\n    Self is HC\n    public func u(self: ref/Self) -> A.(HA).Item => 0\n()\n";

    // valid: 8.5.5 Identification: take's key reads S.Item (missing): pending; S.Item = read's i32; E.W = S.Item = i32 (holds with E pending); take identified again: i32 = i32.
    private const string C4K1S = "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: Self.Item) -> ()\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> () => ()\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\n()\n";

    // valid: the same, swapped.
    private const string C4K1E = "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: Self.Item) -> ()\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> () => ()\n()\n";

    // invalid: twin: E.W = Option<i32>, so take's re-identification finds no implementation of take(x: i32): missing (8.6.3).
    private const string C4K2S = "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: Self.Item) -> ()\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> () => ()\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> Option<S.(C).Item> => $abort(\"w\")\n()\n";

    // invalid: the same, swapped.
    private const string C4K2E = "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: Self.Item) -> ()\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> Option<S.(C).Item> => $abort(\"w\")\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> () => ()\n()\n";

    // invalid: SPEC 8.5.5 Identification + 8.3.3 depends (reviewer): take's key i32 vs E.W, E.W inferred from S.Item: pending, so take has no
    // identified implementation (8.6.3), so S.Other has no evidence: missing at S's `Self is C` (CC-84).
    private const string C4K3S = "contract C\n    associate Item\n    associate Other\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: i32) -> Self.Other\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> i64 => 0\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\n()\n";

    // invalid: the same, swapped: take has no identified implementation (8.6.3), so S.Other has no evidence (CC-84).
    private const string C4K3E = "contract C\n    associate Item\n    associate Other\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: i32) -> Self.Other\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> i64 => 0\n()\n";

    // valid: twin: S.Item explicit (a frozen premise): E.W = i32, take unique, S.Other = i64.
    private const string C4K3X = "contract C\n    associate Item\n    associate Other\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: i32) -> Self.Other\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    associate C.Item is i32\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> i64 => 0\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\n()\n";

    // valid: SPEC 8.5.5 (reviewer): E.W = F; F.U = u1 i64, u2 reads A.X inferred from F.U: none; A.X = E.W.U = F.U = i64; a value-dependent read (E.(EC).W.(FC).U).
    private const string C4DrAef = "contract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract FC\n    associate U\n    func u1(self: ref/Self) -> Self.U\n    func u2(self: ref/Self) -> Self.U\ncontract EC\n    associate W is FC\n    func w(self: ref/Self) -> Self.W\nstruct A\n    Self is HA\n    public func x(self: ref/Self) -> E.(EC).W.(FC).U => $abort(\"x\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F => $abort(\"w\")\nstruct F\n    Self is FC\n    public func u1(self: ref/Self) -> i64 => 0\n    public func u2(self: ref/Self) -> A.(HA).X => $abort(\"u2\")\n()\n";

    // valid: SPEC 8.5.5 (reviewer): E.W = F; F.U = u1 i64, u2 reads A.X inferred from F.U: none; A.X = E.W.U = F.U = i64; a value-dependent read (E.(EC).W.(FC).U).
    private const string C4DrFea = "contract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract FC\n    associate U\n    func u1(self: ref/Self) -> Self.U\n    func u2(self: ref/Self) -> Self.U\ncontract EC\n    associate W is FC\n    func w(self: ref/Self) -> Self.W\nstruct F\n    Self is FC\n    public func u1(self: ref/Self) -> i64 => 0\n    public func u2(self: ref/Self) -> A.(HA).X => $abort(\"u2\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F => $abort(\"w\")\nstruct A\n    Self is HA\n    public func x(self: ref/Self) -> E.(EC).W.(FC).U => $abort(\"x\")\n()\n";

    // valid: SPEC 8.5.5 (reviewer): E.W = F; F.U = u1 i64, u2 reads A.X inferred from F.U: none; A.X = E.W.U = F.U = i64; a value-dependent read (E.(EC).W.(FC).U).
    private const string C4DrEfa = "contract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract FC\n    associate U\n    func u1(self: ref/Self) -> Self.U\n    func u2(self: ref/Self) -> Self.U\ncontract EC\n    associate W is FC\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F => $abort(\"w\")\nstruct F\n    Self is FC\n    public func u1(self: ref/Self) -> i64 => 0\n    public func u2(self: ref/Self) -> A.(HA).X => $abort(\"u2\")\nstruct A\n    Self is HA\n    public func x(self: ref/Self) -> E.(EC).W.(FC).U => $abort(\"x\")\n()\n";

    // valid: SPEC 8.5.5 (reviewer): a ring of six definitions; each Y has i32 (c), every read of a value inferred from the current definition supplies none; every X and Y = i32 (the model agrees).
    private const string C4Ring6 = "contract RC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\nstruct R0\n    Self is RC\n    public func a(self: ref/Self) -> R1.(RC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> R1.(RC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> R1.(RC).X => $abort(\"d\")\nstruct R1\n    Self is RC\n    public func a(self: ref/Self) -> R2.(RC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> R2.(RC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> R2.(RC).X => $abort(\"d\")\nstruct R2\n    Self is RC\n    public func a(self: ref/Self) -> R3.(RC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> R3.(RC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> R3.(RC).X => $abort(\"d\")\nstruct R3\n    Self is RC\n    public func a(self: ref/Self) -> R4.(RC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> R4.(RC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> R4.(RC).X => $abort(\"d\")\nstruct R4\n    Self is RC\n    public func a(self: ref/Self) -> R5.(RC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> R5.(RC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> R5.(RC).X => $abort(\"d\")\nstruct R5\n    Self is RC\n    public func a(self: ref/Self) -> R0.(RC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> R0.(RC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> R0.(RC).X => $abort(\"d\")\n()\n";

    // invalid: SPEC 8.5.5 (B3): PB.W's only evidence w reads PA<PB.(Q).Y>.(P).X, whose conformance needs the premise PB.Y is Copy; PB.Y is PB's own inferred value, so with PB's values held pending the premise is not proven and w determines nothing: PB.W undetermined (8.5.1).
    private const string C4PremOwn = "contract P\n    associate X\n    associate Z\n    func x(self: ref/Self) -> Self.X\n    func z(self: ref/Self) -> Self.Z\ncontract Q\n    associate Y\n    associate W\n    func y(self: ref/Self) -> Self.Y\n    func w(self: ref/Self) -> Self.W\nstruct PA<T>\n    public init() => ()\n    Self is P when T is Copy\n        public func x(self: ref/Self) -> T => $abort(\"x\")\n        public func z(self: ref/Self) -> i32 => 0\nstruct PB\n    public init() => ()\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> PA<PB.(Q).Y>.(P).X => $abort(\"w\")\n()\n";

    // valid: SPEC 8.5.5 (B3): PB.W = PA<E.(EC).V>.(P).X; the premise E.V is Copy reads E.V = i64 (E's own constant, not inferred from PB), proven; X = T = i64; PB.Y = i64; E.U = PB.Y = i64 (PB.Y is PB's constant, not inferred from E).
    private const string C4PremE = "contract P\n    associate X\n    associate Z\n    func x(self: ref/Self) -> Self.X\n    func z(self: ref/Self) -> Self.Z\ncontract Q\n    associate Y\n    associate W\n    func y(self: ref/Self) -> Self.Y\n    func w(self: ref/Self) -> Self.W\ncontract EC\n    associate V\n    associate U\n    func v(self: ref/Self) -> Self.V\n    func u(self: ref/Self) -> Self.U\nstruct PA<T>\n    public init() => ()\n    Self is P when T is Copy\n        public func x(self: ref/Self) -> T => $abort(\"x\")\n        public func z(self: ref/Self) -> i32 => 0\nstruct E\n    public init() => ()\n    Self is EC\n    public func v(self: ref/Self) -> i64 => 0\n    public func u(self: ref/Self) -> PB.(Q).Y => $abort(\"u\")\nstruct PB\n    public init() => ()\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> PA<E.(EC).V>.(P).X => $abort(\"w\")\n()\n";

    // valid: the same, PB declared first (8.3.3 Finality: order never changes the result).
    private const string C4PremP = "contract P\n    associate X\n    associate Z\n    func x(self: ref/Self) -> Self.X\n    func z(self: ref/Self) -> Self.Z\ncontract Q\n    associate Y\n    associate W\n    func y(self: ref/Self) -> Self.Y\n    func w(self: ref/Self) -> Self.W\ncontract EC\n    associate V\n    associate U\n    func v(self: ref/Self) -> Self.V\n    func u(self: ref/Self) -> Self.U\nstruct PA<T>\n    public init() => ()\n    Self is P when T is Copy\n        public func x(self: ref/Self) -> T => $abort(\"x\")\n        public func z(self: ref/Self) -> i32 => 0\nstruct PB\n    public init() => ()\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> PA<E.(EC).V>.(P).X => $abort(\"w\")\nstruct E\n    public init() => ()\n    Self is EC\n    public func v(self: ref/Self) -> i64 => 0\n    public func u(self: ref/Self) -> PB.(Q).Y => $abort(\"u\")\n()\n";

    // invalid: SPEC 8.5.5 (B2, the model's smallest leak): D2.X has i64 (b, c) and a's D0.X, which with D2.X pending is i32 (D1.X = b's i32 there): a conflict at D2; D1.X has i32 and D2.X = i64 with D1.X pending: a conflict; D0.X = i64 (D2.X is i64 with D0.X pending, D1.X a conflict there). A held Type kept as Complete makes D0.X a conflict in some orders (the model's leak).
    private const string C4B2012 = "contract C0\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.X\nstruct D0\n    Self is C0\n    public func a(self: ref/Self) -> D2.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> D1.(C0).X => $abort(\"b\")\n    public func c(self: ref/Self) -> D2.(C0).X => $abort(\"c\")\nstruct D1\n    Self is C0\n    public func a(self: ref/Self) -> D2.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> D2.(C0).X => $abort(\"c\")\nstruct D2\n    Self is C0\n    public func a(self: ref/Self) -> D0.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> i64 => 0\n    public func c(self: ref/Self) -> i64 => 0\n()\n";

    // invalid: the same, declarations reversed (records must agree in every order: a held Type is never kept as Complete).
    private const string C4B2210 = "contract C0\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.X\nstruct D2\n    Self is C0\n    public func a(self: ref/Self) -> D0.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> i64 => 0\n    public func c(self: ref/Self) -> i64 => 0\nstruct D1\n    Self is C0\n    public func a(self: ref/Self) -> D2.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> D2.(C0).X => $abort(\"c\")\nstruct D0\n    Self is C0\n    public func a(self: ref/Self) -> D2.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> D1.(C0).X => $abort(\"b\")\n    public func c(self: ref/Self) -> D2.(C0).X => $abort(\"c\")\n()\n";

    // valid: SPEC 8.5.5: every X, Y is i32 (C12 constants; d = K.(KC).W.(CC).X = Z.(CC).X = i32, its reads K.W and Z.X read no C_j).
    private const string C4Ov12 = "contract CC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\ncontract KC\n    associate W is CC\n    func w(self: ref/Self) -> Self.W\nstruct Z\n    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> i32 => 0\nstruct K\n    Self is KC\n    public func w(self: ref/Self) -> Z => $abort(\"w\")\nstruct C0\n    Self is CC\n    public func a(self: ref/Self) -> C1.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C1.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C1.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C1\n    Self is CC\n    public func a(self: ref/Self) -> C2.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C2.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C2.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C2\n    Self is CC\n    public func a(self: ref/Self) -> C3.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C3.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C3.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C3\n    Self is CC\n    public func a(self: ref/Self) -> C4.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C4.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C4.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C4\n    Self is CC\n    public func a(self: ref/Self) -> C5.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C5.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C5.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C5\n    Self is CC\n    public func a(self: ref/Self) -> C6.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C6.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C6.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C6\n    Self is CC\n    public func a(self: ref/Self) -> C7.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C7.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C7.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C7\n    Self is CC\n    public func a(self: ref/Self) -> C8.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C8.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C8.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C8\n    Self is CC\n    public func a(self: ref/Self) -> C9.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C9.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C9.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C9\n    Self is CC\n    public func a(self: ref/Self) -> C10.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C10.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C10.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C10\n    Self is CC\n    public func a(self: ref/Self) -> C11.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C11.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C11.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C11\n    Self is CC\n    public func a(self: ref/Self) -> C12.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C12.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C12.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C12\n    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> i32 => 0\n()\n";

    // valid: the same, declarations reversed (8.3.3 Finality).
    private const string C4Ov12R = "contract CC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\ncontract KC\n    associate W is CC\n    func w(self: ref/Self) -> Self.W\nstruct C12\n    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> i32 => 0\nstruct C11\n    Self is CC\n    public func a(self: ref/Self) -> C12.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C12.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C12.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C10\n    Self is CC\n    public func a(self: ref/Self) -> C11.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C11.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C11.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C9\n    Self is CC\n    public func a(self: ref/Self) -> C10.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C10.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C10.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C8\n    Self is CC\n    public func a(self: ref/Self) -> C9.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C9.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C9.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C7\n    Self is CC\n    public func a(self: ref/Self) -> C8.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C8.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C8.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C6\n    Self is CC\n    public func a(self: ref/Self) -> C7.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C7.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C7.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C5\n    Self is CC\n    public func a(self: ref/Self) -> C6.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C6.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C6.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C4\n    Self is CC\n    public func a(self: ref/Self) -> C5.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C5.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C5.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C3\n    Self is CC\n    public func a(self: ref/Self) -> C4.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C4.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C4.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C2\n    Self is CC\n    public func a(self: ref/Self) -> C3.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C3.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C3.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C1\n    Self is CC\n    public func a(self: ref/Self) -> C2.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C2.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C2.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct C0\n    Self is CC\n    public func a(self: ref/Self) -> C1.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> C1.(CC).Y => $abort(\"b\")\n    public func c(self: ref/Self) -> C1.(CC).Y => $abort(\"c\")\n    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\nstruct K\n    Self is KC\n    public func w(self: ref/Self) -> Z => $abort(\"w\")\nstruct Z\n    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> i32 => 0\n()\n";

    // valid: SPEC 8.5.5 (the delta check D2-B1, labelled by its reviewer): A.X = S.W.U.Q = G<M>.U.Q = M.Q = i64; q2 reads A.X, inferred from M.Q: none (assuming the outer projection's conformance is proven on the normalized subject, 8.3.2).
    private const string C4Generic = "contract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract FC\n    associate U\n    func u(self: ref/Self) -> Self.U\ncontract MC\n    associate Q\n    func q1(self: ref/Self) -> Self.Q\n    func q2(self: ref/Self) -> Self.Q\ncontract EC\n    associate W is FC\n    func w(self: ref/Self) -> Self.W\nstruct G<T>\n    Self is FC\n    public func u(self: ref/Self) -> T => $abort(\"u\")\nstruct S\n    Self is EC\n    public func w(self: ref/Self) -> G<M> => $abort(\"w\")\nstruct M\n    Self is MC\n    public func q1(self: ref/Self) -> i64 => 0\n    public func q2(self: ref/Self) -> A.(HA).X => $abort(\"q2\")\nstruct A\n    Self is HA\n    public func x(self: ref/Self) -> S.(EC).W.(FC).U.(MC).Q => $abort(\"x\")\n()\n";

    // invalid: SPEC 8.5.5 Completion: M.Q has q1's i64 and q2's N.V = i32 (no dependence on A): a conflict at M.
    private const string C4GenericConflict = "contract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract FC\n    associate U\n    func u(self: ref/Self) -> Self.U\ncontract MC\n    associate Q\n    func q1(self: ref/Self) -> Self.Q\n    func q2(self: ref/Self) -> Self.Q\ncontract EC\n    associate W is FC\n    func w(self: ref/Self) -> Self.W\nstruct G<T>\n    Self is FC\n    public func u(self: ref/Self) -> T => $abort(\"u\")\nstruct S\n    Self is EC\n    public func w(self: ref/Self) -> G<M> => $abort(\"w\")\ncontract NC\n    associate V\n    func v(self: ref/Self) -> Self.V\nstruct N\n    Self is NC\n    public func v(self: ref/Self) -> i32 => 0\nstruct M\n    Self is MC\n    public func q1(self: ref/Self) -> i64 => 0\n    public func q2(self: ref/Self) -> N.(NC).V => $abort(\"q2\")\nstruct A\n    Self is HA\n    public func x(self: ref/Self) -> S.(EC).W.(FC).U.(MC).Q => $abort(\"x\")\n()\n";

    // valid: SPEC 8.5.5, 9.6: D.X = Outer<E.W>.Inner = Outer<i32>.Inner, read through a nested Type's qualifier argument (E.W = i32).
    private const string C4NestedPath = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct Outer<T>\n    public struct Inner\n        public init() => ()\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> Outer<E.(EC).W>.Inner => $abort(\"a\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> i32 => 0\n()\n";

    // valid: SPEC 8.5.5 (C4 ruling 8, labelled before any run): S.Other = i32 (other, unique); read's identification is pending (its key
    // reads the missing Other) and is identified again after completion: PA<i32> and PA<i32> are compatible. The candidate's parameter
    // holds the pending projection inside a generic argument, so its header is bound partially while Other is pending.
    // valid: SPEC 8.5.5, 8.6.1 (C4 ruling 10 (3), labelled before any run): a pending projection inside a Contract use's argument. E and PB
    // read each other (one component), so w's header is bound partially before the request with E.V pending in `K<E.(EC).V>`; E.V = i64 is
    // E's constant (not inferred from PB), so PB.W = S.(K<i64>).Out = bool; PB.Y = i64; E.U = PB.Y = i64.
    private const string C4ContractArgument = "contract K<T>\n    associate Out\n    func out(self: ref/Self) -> Self.Out\ncontract Q\n    associate Y\n    associate W\n    func y(self: ref/Self) -> Self.Y\n    func w(self: ref/Self) -> Self.W\ncontract EC\n    associate V\n    associate U\n    func v(self: ref/Self) -> Self.V\n    func u(self: ref/Self) -> Self.U\nstruct S\n    public init() => ()\n    Self is K<i64>\n    public func out(self: ref/Self) -> bool => true\nstruct PB\n    public init() => ()\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> S.(K<E.(EC).V>).Out => $abort(\"w\")\nstruct E\n    public init() => ()\n    Self is EC\n    public func v(self: ref/Self) -> i64 => 0\n    public func u(self: ref/Self) -> PB.(Q).Y => $abort(\"u\")\n()\n";

    private const string C4ParamPending = "contract C\n    associate Other\n    func read(self: ref/Self, p: PA<Self.Other>)\n    func other(self: ref/Self) -> Self.Other\nstruct PA<T>\n    public init() => ()\nstruct S\n    public init() => ()\n    Self is C\n    public func read(self: ref/Self, p: PA<Self.(C).Other>) => ()\n    public func other(self: ref/Self) -> i32 => 0\n()\n";

    // invalid: SPEC 8.5.5 (C4 ruling 17 B1; the review's eq-b, labelled before any run): D.W's only source w reads P.X, inferred from
    // D.(K).B, which the contract's `associate B is A` equates to D.A; with D's values held, D.A is pending, so P.X supplies nothing and
    // D.W has no evidence: AssociatedTypeInferenceFailed_Kd at D's `Self is DC`. P.X = D.A = i32 stands. P declared first.
    private const string C4EqBPd = "contract K\n    associate A\n    associate B is A\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).B => $abort(\"x\")\nstruct D\n    Self is K\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\n()\n";

    // invalid: the same, D declared first.
    private const string C4EqBDp = "contract K\n    associate A\n    associate B is A\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct D\n    Self is K\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).B => $abort(\"x\")\n()\n";

    // invalid: the same through D's own specification `associate K.B is Self.(K).A` (the review's eq2-b), P declared first.
    private const string C4Eq2BPd = "contract K\n    associate A\n    associate B\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).B => $abort(\"x\")\nstruct D\n    Self is K\n    Self is DC\n    associate K.B is Self.(K).A\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\n()\n";

    // invalid: the same, D declared first.
    private const string C4Eq2BDp = "contract K\n    associate A\n    associate B\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct D\n    Self is K\n    Self is DC\n    associate K.B is Self.(K).A\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).B => $abort(\"x\")\n()\n";

    // invalid: the twins reading the identical projection by its own name, `D.(K).A` (rejected on dev and the head alike).
    private const string C4EqAPd = "contract K\n    associate A\n    associate B is A\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).A => $abort(\"x\")\nstruct D\n    Self is K\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\n()\n";

    private const string C4EqADp = "contract K\n    associate A\n    associate B is A\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct D\n    Self is K\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).A => $abort(\"x\")\n()\n";

    private const string C4Eq2APd = "contract K\n    associate A\n    associate B\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).A => $abort(\"x\")\nstruct D\n    Self is K\n    Self is DC\n    associate K.B is Self.(K).A\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\n()\n";

    // valid: SPEC 8.5.5 (C4 ruling 13 (2)): S.Other = i32 from other; read's Other position reads S's own Other (supplies none);
    // S.Item = ref/i32. Its read of Other lies in Item's Reach through the definition's held bindings (ruling 14).
    private const string C4OwnRead = "contract C\n    associate Item\n    associate Other\n    func read() -> (Self.Item, Self.Other)\n    func other() -> Self.Other\nstruct S\n    Self is C\n    public func read() -> (ref/i32, Self.Other)\n        $abort(\"unused\")\n    public func other() -> i32 => 1\n()\n";

    // valid: SPEC 8.5.5, 8.3.3 Finality (PLAN G1792; labelled before any run): T2.Y is inferred from S.X; with S.X held, T2.Y is held too,
    // so `Gate<T2.Y> is HasItem` is undetermined and b supplies nothing; X = Y = i32 (a), and b's `Gate<i32>.Item` = Never is
    // result-compatible (10.7).
    private const string G1792LateNever = "contract HasItem\n    associate Item\nstruct Gate<T>\n    Self is HasItem when T is i32\n        associate HasItem.Item is Never\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> S.(C).X => $abort(\"y\")\nstruct S\n    Self is C\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> Gate<T2.(K).Y>.(HasItem).Item => $abort(\"b\")\n()\n";

    // valid: the same with b's receiver holding S.X itself.
    private const string G1792LateNeverS = "contract HasItem\n    associate Item\nstruct Gate<T>\n    Self is HasItem when T is i32\n        associate HasItem.Item is Never\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> S.(C).X => $abort(\"y\")\nstruct S\n    Self is C\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> Gate<S.(C).X>.(HasItem).Item => $abort(\"b\")\n()\n";

    // valid: the same through the unqualified projection `Gate<T2.(K).Y>.Item` (Gate's one conformance names Item, 8.5.2).
    private const string G1792LnU = "contract HasItem\n    associate Item\nstruct Gate<T>\n    Self is HasItem when T is i32\n        associate HasItem.Item is Never\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> S.(C).X => $abort(\"y\")\nstruct S\n    Self is C\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> Gate<T2.(K).Y>.Item => $abort(\"b\")\n()\n";

    // invalid: 8.5.5 Completion: b's result is Never itself, so a's i32 and b's Never are both usable evidence for S.X and differ.
    private const string G1792LateNeverC = "contract HasItem\n    associate Item\nstruct Gate<T>\n    Self is HasItem when T is i32\n        associate HasItem.Item is Never\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> S.(C).X => $abort(\"y\")\nstruct S\n    Self is C\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> Never => $abort(\"b\")\n()\n";

    // invalid: SPEC 8.5.5, 8.6.3, 10.7: late-never with Gate's Item bool: b supplies nothing, X = Y = i32, and b's `Gate<i32>.Item` is
    // then bool, not result-compatible with i32: b's implementation at S's conformance.
    private const string G1792N1 = "contract HasItem\n    associate Item\nstruct Gate<T>\n    Self is HasItem when T is i32\n        associate HasItem.Item is bool\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> S.(C).X => $abort(\"y\")\nstruct S\n    Self is C\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> Gate<T2.(K).Y>.(HasItem).Item => $abort(\"b\")\n()\n";

    // O-639 (e) A4-1 cG' (PLAN G1794; twins `artifacts\units\o639-e\twins\ad0\`, labelled from SPEC before any run): Gate3's Item is Never
    // whenever B is i32, so `Gate3<T2.(K).Y, i32>.(HasItem).Item` is Never with T2.Y held (8.3.3 Finality); T2's Y is inferred from S's X.
    private const string G1794Gate3 = "contract HasItem\n    associate Item\nstruct Gate3<A, B>\n    Self is HasItem when B is i32\n        associate HasItem.Item is Never\n";

    private const string G1794T2 = "contract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> S.(C).X => $abort(\"unused\")\n";

    private const string G1794C = "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n";

    private const string G1794B = "    public func b(self: ref/Self) -> Gate3<T2.(K).Y, i32>.(HasItem).Item => $abort(\"unused\")\npublic func main() => ()\n";

    // O-639 (e) A1c (SPEC 8.2.3 Projections as revised (4), 8.9.2, 8.3.3 Finality; DECISIONS R7-M271; twins `artifacts\units\o639-e\twins\a1c\`,
    // labelled from SPEC before any run): W's two paths to C (D1, Option<bool>; D2<E's Tag>, Option<E.(Kind).Tag>) are a held agreement on X.
    private const string HeldPair = "contract C\n    associate X\ncontract D1: C\n    Self.(C).X is Option<bool>\ncontract D2<U>: C\n    Self.(C).X is Option<U>\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct W\n    Self is D1\n    Self is D2<E.(Kind).Tag>\n";

    // invalid under reading 1: E's Tag is inferred from `W.(C).X`, whose two paths agree only once Tag is known (8.3.3 Finality: the
    // agreement reads E's held Tag), so W.X grounds nothing in E's view and Tag has no evidence; after completion the pair disagrees.
    private const string AgreeHeld = HeldPair + "struct E\n    Self is Kind\n    public func tag(self: ref/Self) -> W.(C).X => $abort(\"unused\")\n()\n";

    // valid: the same with E's Tag written: the agreement holds with nothing held (Option<bool> both).
    private const string AgreeHeldW = HeldPair + "struct E\n    Self is Kind\n    associate Kind.Tag is bool\n    public func tag(self: ref/Self) -> W.(C).X => $abort(\"unused\")\n()\n";

    // valid: 8.9.2: Q's Box path (when V is E's Tag) and Plain path meet where V is E's Tag, bool, and agree there; Plain gives E's Tag
    // bool (8.5.5), in either declaration order (the pair's first read inside E's request, or a certain read first).
    private const string AgreeCondQ = "contract HasItem\n    associate Item\ncontract Box<T>: HasItem\n    Self.(HasItem).Item is T\ncontract Plain: HasItem\n    Self.(HasItem).Item is bool\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct Q<V>\n    Self is Box<V> when V is E.(Kind).Tag\n    Self is Plain\n";

    private const string AgreeCondE = "struct E\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<Q<E.(Kind).Tag>.(HasItem).Item> => $abort(\"unused\")\n";

    // valid: 8.9.2 under S's `A is i32`: the D1 and D2<A> paths agree on Y (i32, A), so on X (Option<Y>, Option<A>) and Z (X); sibling
    // keys of one pair are agreements of their own that read each other (A1a alone rejects it: one table per pair).
    private const string A1cSib = "contract C\n    associate X\n    associate Y\n    associate Z\ncontract D1: C\n    Self.(C).Y is i32\n    Self.(C).X is Option<Self.(C).Y>\n    Self.(C).Z is Self.(C).X\ncontract D2<T>: C\n    Self.(C).Y is T\n    Self.(C).X is Option<T>\n    Self.(C).Z is Self.(C).X\nstruct S<A>\n    A is i32\n    Self is D1\n    Self is D2<A>\n()\n";

    // invalid: 8.9.2: S's D1 and D2<A> paths meet where A is Option<i32> and give Option<bool> and Option<Option<i32>>. In get's view V is
    // S<Option<A>>: the D2<A> path, D1's rival at `V.(C).X`, is not excluded (its head's A is its own variable, SPEC 6.1, bound to
    // Option<A>, so its condition unifies) and does not agree, so it blocks D1 (8.2.3 Projections as revised (4)): the premise forms no Conflict.
    private const string A1cC1 = "contract C\n    associate X\ncontract D1: C\n    Self.(C).X is Option<bool>\ncontract D2<U>: C\n    Self.(C).X is Option<U>\nstruct S<A>\n    Self is D1\n    Self is D2<A> when A is Option<i32>\n    public func get<V>(self: ref/Self, v: ref/V) -> i32\n        V is S<Option<A>>\n        V.(C).X is Option<i64>\n        return 0\npublic func main() => ()\n";

    // valid: SPEC 8.5.5, 8.2.3 (O-639 (e) AD-D, PLAN G1795; `twins\ad` ad-r1, labelled before any run): Qr's premise
    // `A.(Source).Element is T2.(K).Y` names T2's binding (T2.Y = i32), which Qr's runs read; a's and b's evidence are one Type only through
    // that premise, one Type of Qr's head (O-639 (e) AD: compared in the head scope), so Z = i32 (dev: a read outside Qr's Reach,
    // InternalInvariant_Kd).
    private const string G1795R1 = "contract Source\n    associate Element\n    func read(self: ref/Self) -> Element\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> i32 => 0\nstruct Qr<A>\n    A is Source\n    A.(Source).Element is T2.(K).Y\n    Self is Two\n    public func a(self: ref/Self) -> A.(Source).Element => $abort(\"unused\")\n    public func b(self: ref/Self) -> i32 => 0\n()\n";

    // valid: the same through the enclosing declaration's premise (ad-r5; SPEC 6.1: a nested Container's premises include its enclosing
    // declaration's): Inner's head reaches Outer's premise, so Z = i32.
    private const string G1795R5 = "contract Source\n    associate Element\n    func read(self: ref/Self) -> Element\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> i32 => 0\nstruct Outer<A>\n    A is Source\n    A.(Source).Element is T2.(K).Y\n    struct Inner\n        Self is Two\n        public func a(self: ref/Self) -> A.(Source).Element => $abort(\"unused\")\n        public func b(self: ref/Self) -> i32 => 0\n()\n";

    // invalid: SPEC 8.5.5, 8.6.3 (ad-r3n): T2.Y is inferred from `Qr<Src>.(Two).Z` and Qr's premise names T2.Y (one component {Qr, T2});
    // Src's Element is i64, so `Qr<Src>`'s obligation `i64 is T2.(K).Y` fails for T2.Y = i32. Until a's image, which rests on T2.Y held,
    // supplies none (PLAN G1886, not AD's), the records are Qr's conflicting evidence and T2's inference reading it (dev: a read
    // outside Qr's Reach, InternalInvariant_Kd).
    private const string G1795R3n = "contract Source\n    associate Element\n    func read(self: ref/Self) -> Element\ncontract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct Src\n    Self is Source\n    public func read(self: ref/Self) -> i64 => 0\nstruct Qr<A>\n    A is Source\n    A.(Source).Element is T2.(K).Y\n    Self is Two\n    public func a(self: ref/Self) -> A.(Source).Element => $abort(\"unused\")\n    public func b(self: ref/Self) -> i32 => 0\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> Qr<Src>.(Two).Z => $abort(\"unused\")\n()\n";

    // valid: SPEC 8.5.5, 8.8.2 (ad-r4): the conformance's condition `A is Q<T2.(K).Y>` names T2's binding (a Contract atom's argument),
    // which Qc's runs read; a and b give i32 (dev: a read outside Qc's Reach, InternalInvariant_Kd).
    private const string G1795R4 = "contract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract Q<T>\n    func get(self: ref/Self) -> T\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> i32 => 0\nstruct Qc<A>\n    Self is Two when A is Q<T2.(K).Y>\n        public func a(self: ref/Self) -> i32 => 0\n        public func b(self: ref/Self) -> i32 => 0\n()\n";

    // invalid: SPEC 8.6.3, 8.8.2 (ad-r4n): ad-r4 used: `Qc<P64>`'s condition is `P64 is Q<i32>` (T2.Y = i32), Refuted, so needTwo's
    // `W is Two` does not hold for x: the call's one candidate does not apply (the record a written `associate K.Y is i32` gives too).
    private const string G1795R4n = "contract K\n    associate Y\n    func y(self: ref/Self) -> Self.Y\ncontract Q<T>\n    func get(self: ref/Self) -> T\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct T2\n    Self is K\n    public func y(self: ref/Self) -> i32 => 0\nstruct Qc<A>\n    Self is Two when A is Q<T2.(K).Y>\n        public func a(self: ref/Self) -> i32 => 0\n        public func b(self: ref/Self) -> i32 => 0\nstruct P64\n    Self is Q<i64>\n    public func get(self: ref/Self) -> i64 => 0\nfunc needTwo<W>(w: ref/W)\n    W is Two\n    ()\nfunc callTwo(x: ref/Qc<P64>)\n    needTwo(x)\n()\n";

    // valid: SPEC 8.2.3 Projections, 8.6.3, 8.9.1 (O-639 (e) OE-258; A1c's twins rest-order and rest-order-p, `twins\a1c`, labelled from SPEC
    // before any run): with m = `Q<G.(Kind).Tag>.(HasItem).Item`, E's Tag is bool through S's `It2<i32, m>` conformance, so m is i32 and S's
    // two references are apart, in either order. Q's conformances are conditional with no block (SPEC F.6.2: the block is optional); their
    // clauses and conditions are parts of Q's row as a block's are, so the reference judge's read of E's batch through H1's condition lies in
    // its Reach.
    private const string RestOrderContracts = "contract HasItem\n    associate Item\ncontract It2<T, U>\n    associate X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\ncontract H1: HasItem\n    Self.(HasItem).Item is i32\ncontract H2: HasItem\n    Self.(HasItem).Item is i32\n";

    private const string RestOrder = RestOrderContracts + "struct Q<V>\n    Self is H1 when V is E.(Kind).Tag\n    Self is H2 when V is u8\nstruct G\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<bool> => $abort(\"unused\")\nstruct S\n    Self is It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>\n    associate It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>.X is Option<bool>\n    Self is It2<u8, i32>\n    associate It2<u8, i32>.X is Option<string>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> S.(It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>).X => $abort(\"unused\")\n()\n";

    private const string RestOrderP = RestOrderContracts + "struct E\n    Self is Kind\n    public func tag(self: ref/Self) -> S.(It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>).X => $abort(\"unused\")\nstruct S\n    Self is It2<u8, i32>\n    associate It2<u8, i32>.X is Option<string>\n    Self is It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>\n    associate It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>.X is Option<bool>\nstruct Q<V>\n    Self is H2 when V is u8\n    Self is H1 when V is E.(Kind).Tag\nstruct G\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<bool> => $abort(\"unused\")\n()\n";

    // invalid: SPEC 8.8.1 (a conditional block declares no conformances; O-639 (e) OE-274, twin `twins\reach\rest-order-nested-i`): rest-order
    // with H2's conformance written inside H1's block. The row walk takes only a member conditional conformance, as Indexing keeps its scope,
    // so the nested one is not walked and the records are the checks' own.
    private const string RestOrderNested = RestOrderContracts + "struct Q<V>\n    Self is H1 when V is E.(Kind).Tag\n        public func one(self: ref/Self) -> i32 => 0\n        Self is H2 when V is u8\nstruct G\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<bool> => $abort(\"unused\")\nstruct S\n    Self is It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>\n    associate It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>.X is Option<bool>\n    Self is It2<u8, i32>\n    associate It2<u8, i32>.X is Option<string>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> S.(It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>).X => $abort(\"unused\")\n()\n";

    // valid: SPEC 8.5.5 (10c), 8.2.3 (O-639 (e) AD; `twins\ad` inf-id, labelled before any run): D's identity atom
    // `A.(Source).Element is i32` makes a's and b's evidence one Type of Qi's head, so Z = i32.
    private const string AdInfId = "contract Source\n    associate Element\n    func read(self: ref/Self) -> Element\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct Qi<A>\n    A is Source\n    A.(Source).Element is i32\n    Self is Two\n    public func a(self: ref/Self) -> A.(Source).Element => $abort(\"unused\")\n    public func b(self: ref/Self) -> i32 => 0\npublic func main() => ()\n";

    // valid: the same through P's identity atom (ad-v1; the conformance's condition is a head premise of its path).
    private const string AdV1 = "contract Source\n    associate Element\n    func read(self: ref/Self) -> Element\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct Qv<A>\n    A is Source\n    Self is Two when A.(Source).Element is i32\n        public func a(self: ref/Self) -> A.(Source).Element => $abort(\"unused\")\n        public func b(self: ref/Self) -> i32 => 0\npublic func main() => ()\n";

    // valid: SPEC 8.5.5 (10b) (ext-id): extraction follows the head's form of `A.(OptI).Out`, `Option<i32>` (D's atom), so Inner = i32.
    private const string AdExtId = "contract OptI\n    associate Out\ncontract OneOpt\n    associate Inner\n    func get(self: ref/Self) -> Option<Inner>\nstruct ExtI<A>\n    A is OptI\n    A.(OptI).Out is Option<i32>\n    Self is OneOpt\n    public func get(self: ref/Self) -> A.(OptI).Out => $abort(\"unused\")\npublic func main() => ()\n";

    // invalid: ext-id plus get2 -> `Option<i64>` (ad-n2): Inner is i32 by get's head form and i64 by get2's: conflicting evidence.
    private const string AdN2 = "contract OptI\n    associate Out\ncontract TwoOpt\n    associate Inner\n    func get(self: ref/Self) -> Option<Inner>\n    func get2(self: ref/Self) -> Option<Inner>\nstruct ExtN<A>\n    A is OptI\n    A.(OptI).Out is Option<i32>\n    Self is TwoOpt\n    public func get(self: ref/Self) -> A.(OptI).Out => $abort(\"unused\")\n    public func get2(self: ref/Self) -> Option<i64> => $abort(\"unused\")\npublic func main() => ()\n";

    // valid: SPEC 8.5.5, 8.2.3 (ad-o1): D's `origin p == q` makes f's and g's results one Type of Ro's head (no domain test, OE-25 item 2).
    private const string AdO1 = "contract Two\n    associate Z\n    func f(self: ref/Self) -> Z\n    func g(self: ref/Self) -> Z\nstruct Ro {p, q}\n    origin p == q\n    Self is Two\n    let x: ref/i32 during p\n    let y: ref/i32 during q\n    public func f(self: ref/Self) -> ref/i32 during p => $abort(\"unused\")\n    public func g(self: ref/Self) -> ref/i32 during q => $abort(\"unused\")\npublic func main() => ()\n";

    // invalid: ad-o1 without the relation (ad-o1n): two Types, conflicting evidence.
    private const string AdO1n = "contract Two\n    associate Z\n    func f(self: ref/Self) -> Z\n    func g(self: ref/Self) -> Z\nstruct Ro {p, q}\n    Self is Two\n    let x: ref/i32 during p\n    let y: ref/i32 during q\n    public func f(self: ref/Self) -> ref/i32 during p => $abort(\"unused\")\n    public func g(self: ref/Self) -> ref/i32 during q => $abort(\"unused\")\npublic func main() => ()\n";

    // valid: SPEC 8.5.5, 8.2.3 (ad-s1): D's `s is rc` makes a's `s/V` and b's `rc/V` one Type of Sp's head (the pair head the admitted set
    // fixes), so Z is inferred (`s/V`, the least by Order). Until the result compatibility reads that pair head (PLAN G302's row, e04;
    // a written `associate Two.Z is s/V` gets the same record), b's `rc/V` is rejected there.
    private const string AdS1 = "contract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct Sp<s/V>\n    s is rc\n    Self is Two\n    public func a(self: ref/Self) -> s/V => $abort(\"unused\")\n    public func b(self: ref/Self) -> rc/V => $abort(\"unused\")\npublic func main() => ()\n";

    // invalid: ad-s1 with `s is rc or arc` (ad-s1n): s is not fixed, two Types, conflicting evidence.
    private const string AdS1n = "contract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct Sp<s/V>\n    s is rc or arc\n    Self is Two\n    public func a(self: ref/Self) -> s/V => $abort(\"unused\")\n    public func b(self: ref/Self) -> rc/V => $abort(\"unused\")\npublic func main() => ()\n";

    // invalid (U-SPEC as revised): SPEC 8.2.3 (4), 8.5.5 (inf-d): a's and b's evidence are one Type only through IntSource's identity
    // Constraint, which a Contract atom supplies: no head premise, so conflicting evidence.
    private const string AdInfD = "contract Source\n    associate Element\n    func read(self: ref/Self) -> Element\ncontract IntSource: Source\n    Self.(Source).Element is i32\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\nstruct Qd<A>\n    A is IntSource\n    Self is Two\n    public func a(self: ref/Self) -> A.(Source).Element => $abort(\"unused\")\n    public func b(self: ref/Self) -> i32 => 0\npublic func main() => ()\n";

    // valid: SPEC 8.5.5, 8.3.3 (ad-c4; OE-122 C4): S.X's run forms x1's image in S's head, whose build grounds `T is E.(K).Z`; E.Z
    // (`S<i32>.(C).Y`) reads S.Y, whose run is evaluated nested and builds its own key head (no InternalInvariant_Kd). Until y2's `T`, which
    // rests on E.Z held, supplies none (PLAN G1886, as ad-r3n), X and Y are conflicting and E.Z rests on them.
    private const string AdC4 = "contract K\n    associate Z\n    func z(self: ref/Self) -> Self.Z\ncontract C\n    associate X\n    associate Y\n    func x1(self: ref/Self) -> Self.X\n    func x2(self: ref/Self) -> Self.X\n    func y1(self: ref/Self) -> Self.Y\n    func y2(self: ref/Self) -> Self.Y\nstruct E\n    Self is K\n    public func z(self: ref/Self) -> S<i32>.(C).Y => $abort(\"unused\")\nstruct S<T>\n    T is E.(K).Z\n    Self is C\n    public func x1(self: ref/Self) -> Option<T> => $abort(\"unused\")\n    public func x2(self: ref/Self) -> Option<i32> => .None\n    public func y1(self: ref/Self) -> i32 => 0\n    public func y2(self: ref/Self) -> T => $abort(\"unused\")\npublic func main() => ()\n";

    // valid: SPEC 8.5.5 (10c), 8.2.3, 8.3.3 Finality (ad-ord-xwg, ad-ord-gxw; review-impl-ad-c2 N1, labelled before any run): Q's premises
    // make x's `B.(T).X`, w's `B.(T).W` and g's `Option<A.(S).E>` one Type of Q's head, so Z = Option<i32> in either source order. The
    // stored value is the least of the sources' head forms, `Option<i32>`, whatever their order; no record shows it, so the pair is a guard.
    private const string AdOrdXwg = "contract S\n    associate E\ncontract T\n    associate X\n    associate W\ncontract Three\n    associate Z\n    func x(self: ref/Self) -> Z\n    func w(self: ref/Self) -> Z\n    func g(self: ref/Self) -> Z\nstruct Q<A, B>\n    A is S\n    B is T\n    A.(S).E is i32\n    B.(T).X is Option<i32>\n    B.(T).W is Option<i32>\n    Self is Three\n    public func x(self: ref/Self) -> B.(T).X => $abort(\"unused\")\n    public func w(self: ref/Self) -> B.(T).W => $abort(\"unused\")\n    public func g(self: ref/Self) -> Option<A.(S).E> => $abort(\"unused\")\npublic func main() => ()\n";

    // valid: the same, the sources (Three's requirements and Q's implementations) in the order g, x, w.
    private const string AdOrdGxw = "contract S\n    associate E\ncontract T\n    associate X\n    associate W\ncontract Three\n    associate Z\n    func g(self: ref/Self) -> Z\n    func x(self: ref/Self) -> Z\n    func w(self: ref/Self) -> Z\nstruct Q<A, B>\n    A is S\n    B is T\n    A.(S).E is i32\n    B.(T).X is Option<i32>\n    B.(T).W is Option<i32>\n    Self is Three\n    public func g(self: ref/Self) -> Option<A.(S).E> => $abort(\"unused\")\n    public func x(self: ref/Self) -> B.(T).X => $abort(\"unused\")\n    public func w(self: ref/Self) -> B.(T).W => $abort(\"unused\")\npublic func main() => ()\n";

    // valid, a resource failure expected: SPEC 8.3.3 Limits, 8.5.5 (ad-lim, ad-lim-ord; labelled before any run): Qi's identity atom names
    // a Type deeper than the premises' closure limit, so Qi's head table is cut (AnalysisLimit_Kd at Qi). T2.Y's run reads Qi.Z held, and
    // SameEvidence's Unknown over the cut head decides the component at the limit: its record at Qi's `Self is Two`, the component's least
    // use, is the cut's dependent record (PLAN G1887), which G1887's cure drops. With T2 declared first, the same two records.
    private const string AdLimHead = "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ncontract Source\n    associate Element\n    func read(self: ref/Self) -> Element\ncontract K\n    associate Y\n    associate V\n    func y(self: ref/Self) -> Self.Y\n    func v(self: ref/Self) -> Self.V\ncontract Two\n    associate Z\n    associate W\n    func a(self: ref/Self) -> Z\n    func b(self: ref/Self) -> Z\n    func w(self: ref/Self) -> W\n";

    private const string AdLimQi = "struct Qi<P>\n    P is Source\n    P.(Source).Element is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>.(C).X\n    Self is Two\n    public func a(self: ref/Self) -> P.(Source).Element => $abort(\"unused\")\n    public func b(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> T2<P>.(K).V => $abort(\"unused\")\n";

    private const string AdLimT2 = "struct T2<G>\n    G is Source\n    G.(Source).Element is i32\n    Self is K\n    public func y(self: ref/Self) -> Qi<G>.(Two).Z => $abort(\"unused\")\n    public func v(self: ref/Self) -> i64 => 0\n";

    // O-639 (e) Reach r2.0 (the (e) batch's gate list; twins `twins\a1b`, `m-consent-reach`, labelled from SPEC before any run): R5's
    // K.Out is inferred from `out`'s result A.(C).X, which the identity premise `A is L` makes L's inferred X, i32 (8.5.5 (10c), 8.2.3).
    // The batch reads L's batch through R5's premise, a read Reach's closure node gives (before Reach, a CheckFaulted_Kd).
    private const string ReachBatK = "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\ncontract K\n    associate Out\n    func out(self: ref/Self) -> Self.Out\n";

    private const string ReachBatR5 = "struct R5<A>\n    A is C\n    A is L\n    Self is K\n    public func out(self: ref/Self) -> A.(C).X => $abort(\"unused\")\n";

    // O-639 (e) Reach r2.2 (dr-aef-y, labelled from SPEC before any run): C4DrAef whose E also reads A's second value Y, so E.W is
    // undetermined when A's header is first bound, in E's, A's and F's one component on every tree. Valid: A.Y and E.V are i32, E.W is F,
    // F.U is i64 (u1; u2 reads A.X), and A.X is E.W's U, read once E.W is determined (8.5.5 Extraction): i64.
    private const string ReachDrY = "contract HA\n    associate X\n    associate Y\n    func x(self: ref/Self) -> Self.X\n    func y(self: ref/Self) -> Self.Y\ncontract FC\n    associate U\n    func u1(self: ref/Self) -> Self.U\n    func u2(self: ref/Self) -> Self.U\ncontract EC\n    associate W is FC\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct A\n    Self is HA\n    public func x(self: ref/Self) -> E.(EC).W.(FC).U => $abort(\"x\")\n    public func y(self: ref/Self) -> i32 => 0\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F => $abort(\"w\")\n    public func v(self: ref/Self) -> A.(HA).Y => $abort(\"v\")\nstruct F\n    Self is FC\n    public func u1(self: ref/Self) -> i64 => 0\n    public func u2(self: ref/Self) -> A.(HA).X => $abort(\"u2\")\n()\n";

    // O-639 (e) Reach r2.0 (the gate list's agreement witnesses; twins `twins\a1b`, `m-consent-reach`, labelled from SPEC before any run):
    // S's D1 and D2 reach K with K.Y `A.(C).X` and `i32`, two paths that may meet (L is Marker and Describe), so their Y must agree there
    // (8.9.2); `A is L` makes `A.(C).X` L's X, inferred from L's `get` (8.2.3, 8.5.5). ReachAgrL + the result of L's `get` + ReachAgrS.
    private const string ReachAgrL = "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Marker\ncontract Describe\nstruct L\n    Self is C\n    Self is Marker\n    Self is Describe\n    public func get(self: ref/Self) -> ";

    private const string ReachAgrS = " => $abort(\"unused\")\ncontract K\n    associate Y\ncontract D1: K\ncontract D2: K\nstruct S<A>\n    A is C\n    A is L\n    Self is D1 when A is Marker\n        associate K.Y is A.(C).X\n    Self is D2 when A is Describe\n        associate K.Y is i32\npublic func main() => ()\n";

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records).
    [Theory]
    [InlineData("guard", "n1-d", C4N1D, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("C4", "n1-e", C4N1E, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("C4", "n1-e-vw", C4N1EVw, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("C4", "n2-d", C4N2D, "")]
    [InlineData("guard", "n2-e", C4N2E, "")]
    [InlineData("guard", "n4-def", C4N4Def, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("C4", "n4-efd", C4N4Efd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "n4-fde", C4N4Fde, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "c3-abc", C4C3Abc, "AssociatedTypeInferenceFailed_Kd: Self is HA | ...")]
    [InlineData("guard", "c3-bca", C4C3Bca, "AssociatedTypeInferenceFailed_Kd: Self is HA | ...")]
    [InlineData("guard", "c3-cab", C4C3Cab, "AssociatedTypeInferenceFailed_Kd: Self is HA | ...")]
    [InlineData("guard", "c3-x", C4C3X, "")]
    [InlineData("C4", "k1-s", C4K1S, "")]
    [InlineData("guard", "k1-e", C4K1E, "")]
    [InlineData("guard", "k2-s", C4K2S, "MissingContractImplementation_Kd: Self is C | ...")]
    [InlineData("guard", "k2-e", C4K2E, "MissingContractImplementation_Kd: Self is C | ...")]
    // O-639 (e) A4-2 (design-a4-2 §2; SPEC 8.5.5; DECISIONS Q13): S's inference fails at its conformance (ATIF), where the head recorded
    // a missing implementation (MCI); both stay rejected.
    [InlineData("guard", "k3-s", C4K3S, "AssociatedTypeInferenceFailed_Kd: Self is C | ...")]
    [InlineData("guard", "k3-e", C4K3E, "AssociatedTypeInferenceFailed_Kd: Self is C | ...")]
    [InlineData("guard", "k3-x", C4K3X, "")]
    [InlineData("guard", "dr-aef", C4DrAef, "")]
    [InlineData("C4", "dr-fea", C4DrFea, "")]
    [InlineData("C4", "dr-efa", C4DrEfa, "")]
    [InlineData("C4", "ring6", C4Ring6, "")]
    [InlineData("guard", "prem-own", C4PremOwn, "AssociatedTypeInferenceFailed_Kd: Self is Q | ...")]
    [InlineData("C4", "prem-e", C4PremE, "")]
    [InlineData("C4", "prem-p", C4PremP, "")]
    [InlineData("guard", "b2-012", C4B2012, "AssociatedTypeInferenceFailed_Kd: Self is C0 | ...")]
    [InlineData("guard", "b2-210", C4B2210, "AssociatedTypeInferenceFailed_Kd: Self is C0 | ...")]
    [InlineData("guard", "ov12", C4Ov12, "")]
    [InlineData("guard", "ov12-r", C4Ov12R, "")]
    [InlineData("C4", "generic", C4Generic, "")]
    [InlineData("C4", "generic-conflict", C4GenericConflict, "AssociatedTypeInferenceFailed_Kd: Self is MC | ...")]
    [InlineData("guard", "nested-path", C4NestedPath, "")]
    [InlineData("C4", "param-pending", C4ParamPending, "")]
    [InlineData("C4", "contract-argument", C4ContractArgument, "")]
    [InlineData("C4", "own-read", C4OwnRead, "")]
    [InlineData("guard", "eq-b-pd", C4EqBPd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq-b-dp", C4EqBDp, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq2-b-pd", C4Eq2BPd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq2-b-dp", C4Eq2BDp, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq-a-pd", C4EqAPd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq-a-dp", C4EqADp, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq2-a-pd", C4Eq2APd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("G1792", "late-never", G1792LateNever, "")]
    [InlineData("G1792", "late-never-s", G1792LateNeverS, "")]
    [InlineData("G1792", "ln-u", G1792LnU, "")]
    [InlineData("guard", "late-never-c", G1792LateNeverC, "AssociatedTypeInferenceFailed_Kd: Self is C | ...")]
    [InlineData("G1792", "ad0-n1", G1792N1, "IncompatibleContractImplementation_Kd: Self is C | ...")]
    // O-639 (e) A4-1 cG' (G1794, G1798; each a CheckFaulted_Kd before it): a node formed over a withheld part is withheld, and the header
    // reads the node (Withheld), so it is formed again after the requests. Valid: ad0-nv (b's Never and a's Never agree: X = Y = Never),
    // ad0-nv-p (b's Never in a parameter, which supplies nothing: X = Never from a), box-pair (b's `Box<Never>` inside a Pair gives
    // X = Never, a withheld argument under a published `Box`), a4-qual-v (S's path answers its own projection: Option<bool>, Tag = bool,
    // 8.2.3). Invalid: ad0-n3 (a's i32 and b's Never are both usable evidence for X and differ, 8.5.5 Completion; only that record is
    // pinned), r22-param (c's parameter, a node withheld for a part, is formed again with X = Y = u8: Need<u8> needs `u8 is Marker`,
    // Refuted, so its formation fails, 8.6.3).
    [InlineData("G1794", "ad0-nv", G1794Gate3 + G1794C + G1794T2 + "struct S\n    Self is C\n    public func a(self: ref/Self) -> Never => $abort(\"unused\")\n" + G1794B, "")]
    [InlineData("G1794", "ad0-nv-p", G1794Gate3 + "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self, x: Self.X) -> i32\n" + G1794T2 + "struct S\n    Self is C\n    public func a(self: ref/Self) -> Never => $abort(\"unused\")\n    public func b(self: ref/Self, x: Gate3<T2.(K).Y, i32>.(HasItem).Item) -> i32 => 0\npublic func main() => ()\n", "")]
    [InlineData("G1794", "box-pair", G1794Gate3 + "struct Pair<A, B>\nstruct Box<T>\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Pair<Box<Self.X>, Self.X>\n" + G1794T2 + "struct S\n    Self is C\n    public func a(self: ref/Self) -> Never => $abort(\"unused\")\n    public func b(self: ref/Self) -> Pair<Box<Gate3<T2.(K).Y, i32>.(HasItem).Item>, T2.(K).Y> => $abort(\"unused\")\npublic func main() => ()\n", "")]
    [InlineData("G1798", "a4-qual-v", "contract It<T>\n    associate X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct S\n    Self is It<E.(Kind).Tag>\n    associate It<E.(Kind).Tag>.X is Option<bool>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> S.(It<E.(Kind).Tag>).X => $abort(\"unused\")\npublic func main() => ()\n", "")]
    [InlineData("G1794", "ad0-n3", G1794Gate3 + G1794C + G1794T2 + "struct S\n    Self is C\n    public func a(self: ref/Self) -> i32 => 0\n" + G1794B, "AssociatedTypeInferenceFailed_Kd: Self is C | ...")]
    [InlineData("G1794", "r22-param", "contract HasItem\n    associate Item\ncontract Marker\nstruct Mk\n    Self is Marker\nstruct Need<T>\n    T is Marker\n    Self is HasItem\n    associate HasItem.Item is bool\nstruct Box<T>\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func c(self: ref/Self, x: bool) -> i32\n" + G1794T2 + "\nstruct S\n    Self is C\n    public func a(self: ref/Self) -> u8 => $abort(\"unused\")\n    public func c(self: ref/Self, x: Need<T2.(K).Y>.(HasItem).Item) -> i32 => 0\npublic func main() => ()\n", "UnsatisfiedConstraint_Kd: public func c(self: ref/Self, x: Need<T2.(K).Y>.(HasItem).Item) -> i32 => 0 | ...")]
    [InlineData("G1795", "ad-r1", G1795R1, "")]
    [InlineData("G1795", "ad-r5", G1795R5, "")]
    [InlineData("G1795", "ad-r3n", G1795R3n, "AssociatedTypeInferenceFailed_Kd: Self is Two | AssociatedTypeInferenceFailed_Kd: Self is K | ...")]
    [InlineData("G1795", "ad-r4", G1795R4, "")]
    [InlineData("G1795", "ad-r4n", G1795R4n, "NoApplicableOverload_Kd: needTwo(x)")]
    [InlineData("A1b", "rest-order", RestOrder, "")]
    [InlineData("A1b", "rest-order-p", RestOrderP, "")]
    [InlineData("A1b", "rest-order-nested-i", RestOrderNested, "InvalidConstraint_Kd: Self is H1 when V is E.(Kind).Tag | InvalidConstraint_Kd: Self is H2 when V is u8 | InvalidConstraint_Kd: Self is It2<i32, Q<G.(Kind).Tag>.(HasItem).Item> | InvalidConstraint_Kd: associate It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>.X is Option<bool> | IncompatibleContractImplementation_Kd: Self is Kind | InvalidConstraint_Kd: public func tag(self: ref/Self) -> S.(It2<i32, Q<G.(Kind).Tag>.(HasItem).Item>).X => $abort(\"unused\")")]
    [InlineData("AD", "inf-id", AdInfId, "")]
    [InlineData("AD", "ad-v1", AdV1, "")]
    [InlineData("AD", "ext-id", AdExtId, "")]
    [InlineData("AD", "ad-n2", AdN2, "AssociatedTypeInferenceFailed_Kd: Self is TwoOpt")]
    [InlineData("AD", "ad-o1", AdO1, "")]
    [InlineData("AD", "ad-o1n", AdO1n, "AssociatedTypeInferenceFailed_Kd: Self is Two")]
    [InlineData("AD", "ad-s1", AdS1, "IncompatibleContractImplementation_Kd: Self is Two")]
    [InlineData("AD", "ad-s1n", AdS1n, "AssociatedTypeInferenceFailed_Kd: Self is Two")]
    [InlineData("AD", "inf-d", AdInfD, "AssociatedTypeInferenceFailed_Kd: Self is Two")]
    [InlineData("AD", "ad-c4", AdC4, "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is K | ...")]
    [InlineData("AD", "ad-ord-xwg", AdOrdXwg, "")]
    [InlineData("AD", "ad-ord-gxw", AdOrdGxw, "")]
    // O-639 (e) A4-2 (O-652 (a), M's consent): the route's own limit records at T2 and its `y` beside Qi's and Two's (AL x4).
    [InlineData("AD", "ad-lim", AdLimHead + AdLimQi + AdLimT2 + "public func main() => ()\n", "AnalysisLimit_Kd: struct Qi<P> | AnalysisLimit_Kd: Self is Two | AnalysisLimit_Kd: struct T2<G> | AnalysisLimit_Kd: public func y(self: ref/Self) -> Qi<G>.(Two).Z => $abort(\"unused\")")]
    [InlineData("AD", "ad-lim-ord", AdLimHead + AdLimT2 + AdLimQi + "public func main() => ()\n", "AnalysisLimit_Kd: struct Qi<P> | AnalysisLimit_Kd: Self is Two | AnalysisLimit_Kd: struct T2<G> | AnalysisLimit_Kd: public func y(self: ref/Self) -> Qi<G>.(Two).Z => $abort(\"unused\")")]
    // O-639 (e) Reach r2.0 (the gate list's batch witnesses, each a CheckFaulted_Kd before Reach): valid, a1b-dec-id-bat and
    // tw-bat-two-v (out2's i32 is the same Type as A.(C).X, 8.5.5 (10c)), and p1-alias-bat and p1w-gen-bat (M's X through the member Type
    // Token's D.Y = T.(C).X with T = L, by the alias or written in full: i32); invalid, tw-bat-two (out2's u8 differs from i32: K.Out's
    // evidence conflicts, 8.5.5).
    [InlineData("Reach", "a1b-dec-id-bat", ReachBatK + ReachBatR5 + "public func main() => ()\n", "")]
    [InlineData("Reach", "tw-bat-two-v", ReachBatK + "    func out2(self: ref/Self) -> Self.Out\n" + ReachBatR5 + "    public func out2(self: ref/Self) -> i32 => 0\npublic func main() => ()\n", "")]
    [InlineData("Reach", "tw-bat-two", ReachBatK + "    func out2(self: ref/Self) -> Self.Out\n" + ReachBatR5 + "    public func out2(self: ref/Self) -> u8 => 0\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is K")]
    [InlineData("Reach", "p1-alias-bat", "alias Family<L>\ncontract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public struct Token\n        Self is D\n        associate D.Y is T.(C).X\nstruct M\n    Self is C\n    public func get(self: ref/Self) -> Token.(D).Y => $abort(\"unused\")\npublic func main() => ()\n", "")]
    [InlineData("Reach", "p1w-gen-bat", "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract D\n    associate Y\nstruct L\n    Self is C\n    public func get(self: ref/Self) -> i32 => $abort(\"unused\")\nstruct Family<T>\n    T is C\n    public struct Token<V>\n        Self is D\n        associate D.Y is T.(C).X\nstruct M\n    Self is C\n    public func get(self: ref/Self) -> Family<L>.Token<i32>.(D).Y => $abort(\"unused\")\npublic func main() => ()\n", "")]
    [InlineData("Reach", "dr-aef-y", ReachDrY, "")]
    // O-639 (e) A2 (OE-246 (7); twin a2s2-inf, V, labelled from SPEC before any run): Pick's Item is M2 by item alone while E's Tag is held
    // (8.5.5), and Pick's head has no identity atom (V is Marker2 is an obligation), so its conditional path grounds It<M2>: Apart from
    // It<i32>, and E's Tag is S.(It<i32>).X's Option<M2> (accepted; rejected before A2).
    [InlineData("A2", "a2s2-inf", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\n    func peer(self: ref/Self) -> Self.Item\ncontract Marker2\ncontract It<T>\n    associate X\ncontract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\nstruct M2\n    Self is Marker2\nstruct Pick<V>\n    Self is HasItem when V is Marker2\n        public func item(self: ref/Self) -> M2 => $abort(\"unused\")\n        public func peer(self: ref/Self) -> E.(Kind).Tag => $abort(\"unused\")\nstruct S\n    Self is It<i32>\n    associate It<i32>.X is Option<M2>\n    Self is It<Pick<E.(Kind).Tag>.(HasItem).Item>\n    associate It<Pick<E.(Kind).Tag>.(HasItem).Item>.X is Option<string>\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> S.(It<i32>).X => $abort(\"unused\")\npublic func main() => ()\n", "")]
    public void EveryValueFollowsItsEvidenceInEveryOrder(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program, records);

    // O-639 (e) A1c's rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records). agree-cond and
    // agree-cond-r stay Explicit until G1897 (OE-306): A2 selects the conditional paths, but the pair's first answer is still read
    // inside E's request.
    [Theory]
    [InlineData("A1c", "agree-held", AgreeHeld, "AssociatedTypeInferenceFailed_Kd: Self is Kind | ...")]
    [InlineData("A1c", "agree-held-w", AgreeHeldW, "")]
    [InlineData("A1c", "a1c-sib", A1cSib, "")]
    [InlineData("G1897", "agree-cond", AgreeCondQ + AgreeCondE + "()\n", "", Explicit = true)]
    [InlineData("G1897", "agree-cond-r", AgreeCondE + AgreeCondQ + "()\n", "", Explicit = true)]
    // O-639 (e) Reach r2.0, r2.1 (the gate list's witnesses, each a CheckFaulted_Kd before Reach): valid, a1b-dec-id-agr (L's X `i32`, so
    // both Y are i32). Invalid: tw-agr-u8 (L's X `u8`: the Y are refuted to agree where the paths meet, 8.9.2); tw-agr-self (L's X is
    // S<L>.(K).Y, the projection the agreement decides, so no fact proves it without assuming it, 8.3.3 Recursion: L's inference fails and
    // what reads it is invalid); reach-b1-miss (`Missing` names nothing, 23.1.2: one record at the name, the agreement over D1's unbound
    // specification derived); reach-b1-fam (D1 omits K.Y, which declares an Origin parameter, 8.5.4: one record at that conformance).
    [InlineData("Reach", "a1b-dec-id-agr", ReachAgrL + "i32" + ReachAgrS, "")]
    [InlineData("Reach", "tw-agr-u8", ReachAgrL + "u8" + ReachAgrS, "IncompatibleContractImplementation_Kd: Self is D1 when A is Marker | IncompatibleContractImplementation_Kd: Self is D2 when A is Describe")]
    [InlineData("Reach", "tw-agr-self", ReachAgrL + "S<L>.(K).Y" + ReachAgrS, "AssociatedTypeInferenceFailed_Kd: Self is C | InvalidConstraint_Kd: public func get(self: ref/Self) -> S<L>.(K).Y => $abort(\"unused\") | InvalidConstraint_Kd: struct S<A> | InvalidConstraint_Kd: Self is D1 when A is Marker | InvalidConstraint_Kd: associate K.Y is A.(C).X | InvalidConstraint_Kd: Self is D2 when A is Describe")]
    [InlineData("Reach", "reach-b1-miss", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract K\n    associate Y\ncontract D1: K\ncontract D2: K\ncontract Marker\ncontract Describe\nstruct S<A>\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n    Self is D1 when A is Marker\n        associate K.Y is Missing\n    Self is D2 when A is Describe\n        associate K.Y is i32\npublic func main() => ()\n", "UnresolvedBinding_Kd: associate K.Y is Missing")]
    [InlineData("Reach", "reach-b1-fam", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract K\n    associate Y(a)\ncontract D1: K\ncontract D2: K\ncontract Marker\ncontract Describe\nstruct S<A>\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n    Self is D1 when A is Marker\n    Self is D2 when A is Describe\n        associate K.Y(a) is i32\npublic func main() => ()\n", "InvalidAssociatedType_Kd: Self is D1 when A is Marker")]
    public void AHeldAgreementGroundsOnlyOnceProven(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program, records);

    // O-639 (e) A1c (twin a1c-c1, labelled from SPEC before any run): exactly S's two records and get's two resting on S's failed
    // conformance, one per line. An exclusion reading the rival head's A as get's view's A fails the occurs check and lets D1 ground
    // Option<bool>: a second InvalidConstraint_Kd on the premise's line, the clause-wide Conflict (a false record, DECISIONS Q13).
    [Fact]
    public void ARivalsHeadParametersAreItsOwnAtExclusion()
    {
        CompilationTestHelper.AssertRecordsAtLines("a1c-c1 [A1c]", A1cC1, "IncompatibleContractImplementation_Kd: Self is D1 | IncompatibleContractImplementation_Kd: Self is D2<A> when A is Option<i32> | InvalidConstraint_Kd: public func get<V>(self: ref/Self, v: ref/V) -> i32 <- V.(C).X is Option<i64> | InvalidConstraint_Kd: V.(C).X is Option<i64>");
        Assert.Equal("2*IncompatibleContractImplementation_Kd 2*InvalidConstraint_Kd", DiagnosticCorpus.RecordProfile(A1cC1, "Application"));
    }
}
