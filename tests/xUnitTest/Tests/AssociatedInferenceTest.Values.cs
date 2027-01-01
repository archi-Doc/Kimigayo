// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// R7-C4 commit 0 (PLAN G172, G955; design `design-g172.md` Revision 2 §2 and §7; the owner's O-484): the coverage table's programs, each labelled
// from SPEC before any run (the probes' labels.tsv, quoted per program). A row whose verdict dev gives is a guard; a row C4 moves is
// Explicit until the cutover (commit 3) removes the marker. An invalid row asserts its independent records (SPEC 23.1.2) as its label
// names them, one set in every order (C4 ruling 10 (2)); the records resting on them are left open (`...`): a header's
// InvalidConstraint_Kd over a failed conformance, a conformance's IncompatibleContractImplementation_Kd over its implementations'
// headers, a binding's inference failure over a failed binding it reads. C4 suppresses none; each rests on what its own check named
// (R7-E5, SPEC 23.1.2).
public partial class AssociatedInferenceTest
{
    // invalid: 8.5.5 Completion: E.W = Never (w's declared result; holds with D.X and E.V pending), so b supplies Never and a supplies i32: conflicting complete Types at D's conformance.
    private const string C4N1D = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> Never => $abort(\"w\")\n    public func v(self: ref/Self) -> D.(DC).X => $abort(\"v\")\n()\n";

    // valid: twin of n1: w returns i32, so a and b agree on i32; E.V = D.X = i32 (D.X holds with E's values pending: a's i32).
    private const string C4N2D = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    associate V\n    func w(self: ref/Self) -> Self.W\n    func v(self: ref/Self) -> Self.V\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => 0\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> i32 => 0\n    public func v(self: ref/Self) -> D.(DC).X => $abort(\"v\")\n()\n";

    // invalid: 8.5.5 Completion through two definitions: F.U = Never, E.W = F.U = Never (neither reads D), so D.X has i32 and Never.
    private const string C4N4Def = "contract DC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract FC\n    associate U\n    associate R\n    func u(self: ref/Self) -> Self.U\n    func t(self: ref/Self) -> Self.R\nstruct D\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> E.(EC).W => $abort(\"b\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F.(FC).U => $abort(\"w\")\nstruct F\n    Self is FC\n    public func u(self: ref/Self) -> Never => $abort(\"u\")\n    public func t(self: ref/Self) -> D.(DC).X => $abort(\"t\")\n()\n";

    // invalid: 8.5.5: C.U is inferred from A.Item, B.Value from C.U, so with them pending A.Other's evidence determines nothing.
    private const string C4C3Abc = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\ncontract HC\n    associate U\n    func u(self: ref/Self) -> Self.U\nstruct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\nstruct B\n    Self is HB\n    public func value(self: ref/Self) -> C.(HC).U => 0\nstruct C\n    Self is HC\n    public func u(self: ref/Self) -> A.(HA).Item => 0\n()\n";

    // valid: A.Item explicit: C.U = B.Value = A.Other = i32.
    private const string C4C3X = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\ncontract HC\n    associate U\n    func u(self: ref/Self) -> Self.U\nstruct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => 0\nstruct B\n    Self is HB\n    public func value(self: ref/Self) -> C.(HC).U => 0\nstruct C\n    Self is HC\n    public func u(self: ref/Self) -> A.(HA).Item => 0\n()\n";

    // valid: 8.5.5 Identification: take's key reads S.Item (missing): pending; S.Item = read's i32; E.W = S.Item = i32 (holds with E pending); take identified again: i32 = i32.
    private const string C4K1S = "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: Self.Item) -> ()\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> () => ()\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\n()\n";

    // invalid: twin: E.W = Option<i32>, so take's re-identification finds no implementation of take(x: i32): missing (8.6.3).
    private const string C4K2S = "contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: Self.Item) -> ()\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> () => ()\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> Option<S.(C).Item> => $abort(\"w\")\n()\n";

    // invalid: SPEC 8.5.5 Identification + 8.3.3 depends (reviewer): take's key i32 vs E.W, E.W inferred from S.Item: pending, so take has no
    // identified implementation (8.6.3), so S.Other has no evidence: missing at S's `Self is C` (CC-84).
    private const string C4K3S = "contract C\n    associate Item\n    associate Other\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: i32) -> Self.Other\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> i64 => 0\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\n()\n";

    // valid: twin: S.Item explicit (a frozen premise): E.W = i32, take unique, S.Other = i64.
    private const string C4K3X = "contract C\n    associate Item\n    associate Other\n    func read(self: ref/Self) -> Self.Item\n    func take(self: ref/Self, x: i32) -> Self.Other\ncontract EC\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct S\n    Self is C\n    associate C.Item is i32\n    public func read(self: ref/Self) -> i32 => 0\n    public func take(self: ref/Self, x: E.(EC).W) -> i64 => 0\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> S.(C).Item => 0\n()\n";

    // valid: SPEC 8.5.5 (reviewer): E.W = F; F.U = u1 i64, u2 reads A.X inferred from F.U: none; A.X = E.W.U = F.U = i64; a value-dependent read (E.(EC).W.(FC).U).
    private const string C4DrAef = "contract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\ncontract FC\n    associate U\n    func u1(self: ref/Self) -> Self.U\n    func u2(self: ref/Self) -> Self.U\ncontract EC\n    associate W is FC\n    func w(self: ref/Self) -> Self.W\nstruct A\n    Self is HA\n    public func x(self: ref/Self) -> E.(EC).W.(FC).U => $abort(\"x\")\nstruct E\n    Self is EC\n    public func w(self: ref/Self) -> F => $abort(\"w\")\nstruct F\n    Self is FC\n    public func u1(self: ref/Self) -> i64 => 0\n    public func u2(self: ref/Self) -> A.(HA).X => $abort(\"u2\")\n()\n";

    // invalid: SPEC 8.5.5 (B3): PB.W's only evidence w reads PA<PB.(Q).Y>.(P).X, whose conformance needs the premise PB.Y is Copy; PB.Y is PB's own inferred value, so with PB's values held pending the premise is not proven and w determines nothing: PB.W undetermined (8.5.1).
    private const string C4PremOwn = "contract P\n    associate X\n    associate Z\n    func x(self: ref/Self) -> Self.X\n    func z(self: ref/Self) -> Self.Z\ncontract Q\n    associate Y\n    associate W\n    func y(self: ref/Self) -> Self.Y\n    func w(self: ref/Self) -> Self.W\nstruct PA<T>\n    public init() => ()\n    Self is P when T is Copy\n        public func x(self: ref/Self) -> T => $abort(\"x\")\n        public func z(self: ref/Self) -> i32 => 0\nstruct PB\n    public init() => ()\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> PA<PB.(Q).Y>.(P).X => $abort(\"w\")\n()\n";

    // valid: SPEC 8.5.5 (B3): PB.W = PA<E.(EC).V>.(P).X; the premise E.V is Copy reads E.V = i64 (E's own constant, not inferred from PB), proven; X = T = i64; PB.Y = i64; E.U = PB.Y = i64 (PB.Y is PB's constant, not inferred from E).
    private const string C4PremE = "contract P\n    associate X\n    associate Z\n    func x(self: ref/Self) -> Self.X\n    func z(self: ref/Self) -> Self.Z\ncontract Q\n    associate Y\n    associate W\n    func y(self: ref/Self) -> Self.Y\n    func w(self: ref/Self) -> Self.W\ncontract EC\n    associate V\n    associate U\n    func v(self: ref/Self) -> Self.V\n    func u(self: ref/Self) -> Self.U\nstruct PA<T>\n    public init() => ()\n    Self is P when T is Copy\n        public func x(self: ref/Self) -> T => $abort(\"x\")\n        public func z(self: ref/Self) -> i32 => 0\nstruct E\n    public init() => ()\n    Self is EC\n    public func v(self: ref/Self) -> i64 => 0\n    public func u(self: ref/Self) -> PB.(Q).Y => $abort(\"u\")\nstruct PB\n    public init() => ()\n    Self is Q\n    public func y(self: ref/Self) -> i64 => 0\n    public func w(self: ref/Self) -> PA<E.(EC).V>.(P).X => $abort(\"w\")\n()\n";

    // invalid: SPEC 8.5.5 (B2, the model's smallest leak): D2.X has i64 (b, c) and a's D0.X, which with D2.X pending is i32 (D1.X = b's i32 there): a conflict at D2; D1.X has i32 and D2.X = i64 with D1.X pending: a conflict; D0.X = i64 (D2.X is i64 with D0.X pending, D1.X a conflict there). A held Type kept as Complete makes D0.X a conflict in some orders (the model's leak).
    private const string C4B2012 = "contract C0\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.X\nstruct D0\n    Self is C0\n    public func a(self: ref/Self) -> D2.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> D1.(C0).X => $abort(\"b\")\n    public func c(self: ref/Self) -> D2.(C0).X => $abort(\"c\")\nstruct D1\n    Self is C0\n    public func a(self: ref/Self) -> D2.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> D2.(C0).X => $abort(\"c\")\nstruct D2\n    Self is C0\n    public func a(self: ref/Self) -> D0.(C0).X => $abort(\"a\")\n    public func b(self: ref/Self) -> i64 => 0\n    public func c(self: ref/Self) -> i64 => 0\n()\n";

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

    // invalid: the same through D's own specification `associate K.B is Self.(K).A` (the review's eq2-b), P declared first.
    private const string C4Eq2BPd = "contract K\n    associate A\n    associate B\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).B => $abort(\"x\")\nstruct D\n    Self is K\n    Self is DC\n    associate K.B is Self.(K).A\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\n()\n";

    // invalid: the twins reading the identical projection by its own name, `D.(K).A` (rejected on dev and the head alike).
    private const string C4EqAPd = "contract K\n    associate A\n    associate B is A\n    func a(self: ref/Self) -> Self.A\ncontract DC\n    associate W\n    func w(self: ref/Self) -> Self.W\ncontract HA\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct P\n    Self is HA\n    public func x(self: ref/Self) -> D.(K).A => $abort(\"x\")\nstruct D\n    Self is K\n    Self is DC\n    public func a(self: ref/Self) -> i32 => 0\n    public func w(self: ref/Self) -> P.(HA).X => $abort(\"w\")\n()\n";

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

    // valid: SPEC 8.5.5, 8.2.3 (ad-o1): D's two lines, which make p and q equal, make f's and g's results one Type of Ro's head (no domain test, OE-25 item 2).
    private const string AdO1 = "contract Two\n    associate Z\n    func f(self: ref/Self) -> Z\n    func g(self: ref/Self) -> Z\nstruct Ro {origin p, origin q}\n    p outlives q\n    q outlives p\n    Self is Two\n    let x: ref{p}/i32\n    let y: ref{q}/i32\n    public func f(self: ref/Self) -> ref{p}/i32 => $abort(\"unused\")\n    public func g(self: ref/Self) -> ref{q}/i32 => $abort(\"unused\")\npublic func main() => ()\n";

    // invalid: ad-o1 without the relation (ad-o1n): two Types, conflicting evidence.
    private const string AdO1n = "contract Two\n    associate Z\n    func f(self: ref/Self) -> Z\n    func g(self: ref/Self) -> Z\nstruct Ro {origin p, origin q}\n    Self is Two\n    let x: ref{p}/i32\n    let y: ref{q}/i32\n    public func f(self: ref/Self) -> ref{p}/i32 => $abort(\"unused\")\n    public func g(self: ref/Self) -> ref{q}/i32 => $abort(\"unused\")\npublic func main() => ()\n";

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

    // valid: SPEC 8.5.5 (10c), 8.2.3, 8.3.3 Finality (ad-ord-xwg; review-impl-ad-c2 N1, labelled before any run): Q's premises
    // make x's `B.(T).X`, w's `B.(T).W` and g's `Option<A.(S).E>` one Type of Q's head, so Z = Option<i32> in every source order. The
    // stored value is the least of the sources' head forms, `Option<i32>`, whatever their order; no record shows it, so the row is a guard.
    private const string AdOrdXwg = "contract S\n    associate E\ncontract T\n    associate X\n    associate W\ncontract Three\n    associate Z\n    func x(self: ref/Self) -> Z\n    func w(self: ref/Self) -> Z\n    func g(self: ref/Self) -> Z\nstruct Q<A, B>\n    A is S\n    B is T\n    A.(S).E is i32\n    B.(T).X is Option<i32>\n    B.(T).W is Option<i32>\n    Self is Three\n    public func x(self: ref/Self) -> B.(T).X => $abort(\"unused\")\n    public func w(self: ref/Self) -> B.(T).W => $abort(\"unused\")\n    public func g(self: ref/Self) -> Option<A.(S).E> => $abort(\"unused\")\npublic func main() => ()\n";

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

    private const string FormsHead = "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract P\n    associate V\n    func p1(self: ref/Self) -> Self.V\n    func p2(self: ref/Self) -> Self.V\ncontract Q\n    associate W\n    associate W2\n    func w(self: ref/Self) -> Self.W\n    func w2(self: ref/Self) -> Self.W2\nstruct D<T, U>\n    T is C\n    U is C\n";

    private const string FormsD = "    Self is P\n    public func p1(self: ref/Self) -> E<T, U>.(Q).W2 => $abort(\"x\")\n    public func p2(self: ref/Self) -> T.(C).X => $abort(\"x\")\nstruct E<T, U>\n    T is C\n    U is C\n";

    private const string FormsE = "    Self is Q\n    public func w(self: ref/Self) -> D<T, U>.(P).V => $abort(\"x\")\n    public func w2(self: ref/Self) -> ";

    private const string FormsOne = "    T.(C).X is U.(C).X\n";

    private const string PlacesHead = "contract S\n    associate E\n    func r(self: ref/Self) -> Self.E\ncontract IS: S\n    associate S.E is i32\ncontract Q\n    associate Y\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E<A>\n    A is IS\n    Self is Q\n    associate Q.Y is (E<A>.(Q).W, i32)\n    public func w(self: ref/Self) -> D<A>.(P).Z => $abort(\"x\")\ncontract P\n    associate X\n    associate Z\n    func z(self: ref/Self) -> Self.Z\n    func pair(self: ref/Self) -> ";

    private const string PlacesD = "\nstruct D<A>\n    A is IS\n    Self is P\n    public func z(self: ref/Self) -> i32 => $abort(\"x\")\n    public func pair(self: ref/Self) -> ";

    private const string PlacesEnd = " => $abort(\"x\")\npublic func main() => ()\n";

    private const string UnjudgedHead = "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract C3: C\n    func c(self: ref/Self) -> Self.X\ncontract Flag\n";

    private const string UnjudgedFlag = "struct B\n    Self is Flag\n";

    // AReaderOfAValueAtTheLimitAddsNoRecord: D's X is VALUE by b, whose condition `T is Copy` no phase can judge while X is inferred.
    private const string LimitX = "D<B>.(C).X";

    private const string LimitHead = "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n";

    private const string LimitTail = "    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> VALUE => $abort(\"x\")\nstruct B\n    Self is Copy\n";

    // D's X is i32 by b, whose condition is B's conformance to K, and K's requirement names X (PLAN G3725): B's function gives i32 there
    // (CircleInput, CircleResult), so the conformance needs the value, or X itself (SameInput, SameResult), so it does not (PLAN G3554).
    private const string CircleHead = LimitHead + "    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n";

    private const string CircleInput = CircleHead + "struct B\n    Self is K\n    public func k(self: ref/Self, v: i32) -> i32 => $abort(\"x\")\ncontract K\n    func k(self: ref/Self, v: " + LimitX + ") -> i32\n";

    private const string SameInput = CircleHead + "struct B\n    Self is K\n    public func k(self: ref/Self, v: " + LimitX + ") -> i32 => $abort(\"x\")\ncontract K\n    func k(self: ref/Self, v: " + LimitX + ") -> i32\n";

    private const string CircleResult = CircleHead + "struct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\ncontract K\n    func k(self: ref/Self) -> " + LimitX + "\n";

    private const string SameResult = CircleHead + "struct B\n    Self is K\n    public func k(self: ref/Self) -> " + LimitX + " => $abort(\"x\")\ncontract K\n    func k(self: ref/Self) -> " + LimitX + "\n";

    private const string CircleMain = "public func main() => ()\n";

    private const string GivenX = "D<B{a}>{a}.(C).X";

    private const string GivenEvidence = "contract Keyed\n    associate Key\n    associate Tag\nstruct Nm<E>\n    Self is Keyed\n    associate Keyed.Key is ref{static}/E\n    associate Keyed.Tag is i32\n";

    private const string GivenDomain = "contract Lent<E>\n    associate View{origin q} is Copy for ref{q}/E\nstruct P<E>\n    Self is Lent<E>\n    associate Lent<E>.View{_} is i32\n";

    private const string GivenOther = "struct E<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n";

    private const string GivenCopy = "struct G<U>\n    U is Copy\n    let g: U\n    public init(g: U) => self.g = g\n";

    private const string GivenFrame = "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K\n        public func b(self: ref/Self) -> VALUE => $abort(\"x\")\nstruct B {origin a}\n    Self is W{a}.K\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func WRITTEN => $abort(\"x\")\nstruct W {origin a}\n    public contract K\n        func REQUIRED\n";

    private const string DefaultFrame = "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\n    REQUIRED\nstruct D\n    Self is C2\n    public func b(self: ref/Self) -> i32 => 0\n    WRITTEN\n";

    // m-nope-own's parts (PLAN G3496): A's `associate IO.I is Nope` binds nothing, and D reads it beside a Constraint that C does not state.
    private const string NopeHead = "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b<U>(self: ref/Self, u: ref/U) -> i32\ncontract IO\n    associate O is C\n    associate I\n    func i(self: ref/Self) -> Self.I\n";

    private const string NopeA = "struct A\n    Self is IO\n    associate IO.O is D\n    associate IO.I is Nope\n    public func i(self: ref/Self) -> i32 => $abort(\"x\")\n";

    private const string NopeD = "struct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n    public func b<U>(self: ref/Self, u: ref/U) -> i32\n        U is Copy\n        $abort(\"x\")\npublic func main() => ()\n";

    private const string NopeRecords = "UnprovenConstraint_Kd: Self is C | UnresolvedBinding_Kd: associate IO.I is Nope";

    // C2's condition at D asks for B's conformance, which fails.
    private const string ConditionFails = "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\n    func n<U>(self: ref/Self, u: ref/U) -> i32\nstruct D<T>\n    T is B\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nMEMBERstruct B\n    Self is K\n    public func k(self: ref/Self) -> ref{self}/i32 => $abort(\"x\")\ncontract K\n    func k(self: ref/Self) -> ref{static}/i32\n";

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records).
    [Theory]
    [InlineData("guard", "n1-d", C4N1D, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("C4", "n2-d", C4N2D, "")]
    [InlineData("guard", "n4-def", C4N4Def, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "c3-x", C4C3X, "")]
    [InlineData("C4", "k1-s", C4K1S, "")]
    // O-639 (e) A4-2 (design-a4-2 §2; SPEC 8.5.5; DECISIONS Q13): S's inference fails at its conformance (ATIF), where the head recorded
    // a missing implementation (MCI); both stay rejected.
    [InlineData("guard", "k3-s", C4K3S, "AssociatedTypeInferenceFailed_Kd: Self is C | ...")]
    [InlineData("guard", "k3-x", C4K3X, "")]
    [InlineData("guard", "dr-aef", C4DrAef, "")]
    [InlineData("guard", "prem-own", C4PremOwn, "AssociatedTypeInferenceFailed_Kd: Self is Q | ...")]
    [InlineData("C4", "prem-e", C4PremE, "")]
    [InlineData("guard", "b2-012", C4B2012, "AssociatedTypeInferenceFailed_Kd: Self is C0 | ...")]
    [InlineData("C4", "generic", C4Generic, "")]
    [InlineData("C4", "generic-conflict", C4GenericConflict, "AssociatedTypeInferenceFailed_Kd: Self is MC | ...")]
    [InlineData("guard", "nested-path", C4NestedPath, "")]
    [InlineData("C4", "param-pending", C4ParamPending, "")]
    [InlineData("C4", "contract-argument", C4ContractArgument, "")]
    [InlineData("C4", "own-read", C4OwnRead, "")]
    [InlineData("guard", "eq-b-pd", C4EqBPd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq2-b-pd", C4Eq2BPd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq-a-pd", C4EqAPd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("guard", "eq2-a-pd", C4Eq2APd, "AssociatedTypeInferenceFailed_Kd: Self is DC | ...")]
    [InlineData("G1792", "late-never", G1792LateNever, "")]
    [InlineData("G1792", "late-never-s", G1792LateNeverS, "")]
    [InlineData("G1792", "ln-u", G1792LnU, "")]
    [InlineData("guard", "late-never-c", G1792LateNeverC, "AssociatedTypeInferenceFailed_Kd: Self is C | ...")]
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
    [InlineData("A1b", "rest-order-nested-i", RestOrderNested, "InvalidConstraint_Kd: Self is H2 when V is u8")] // Q13, Q-1606: the dependent IC at E goes
    [InlineData("AD", "inf-id", AdInfId, "")]
    [InlineData("AD", "ad-v1", AdV1, "")]
    [InlineData("AD", "ext-id", AdExtId, "")]
    [InlineData("AD", "ad-n2", AdN2, "AssociatedTypeInferenceFailed_Kd: Self is TwoOpt")]
    [InlineData("AD", "ad-o1", AdO1, "")]
    [InlineData("AD", "ad-o1n", AdO1n, "AssociatedTypeInferenceFailed_Kd: Self is Two")]
    [InlineData("AD", "ad-s1", AdS1, "")] // `s/V` is `rc/V` where `s is rc` (13.5.5; DECISIONS Q170)
    [InlineData("AD", "ad-s1n", AdS1n, "AssociatedTypeInferenceFailed_Kd: Self is Two")]
    [InlineData("AD", "inf-d", AdInfD, "AssociatedTypeInferenceFailed_Kd: Self is Two")]
    [InlineData("AD", "ad-c4", AdC4, "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is K | ...")]
    [InlineData("AD", "ad-ord-xwg", AdOrdXwg, "")]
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
    // PLAN G3496 (SPEC 8.5.2, 8.2.3, 23.1.2): a value is what its path binds, whatever else of that path fails, so a definition that reads a
    // value of a refused one adds nothing in any order: c3, k2, ad0-n1 and mx-w3, whose readers ask while the source is judged. un-w: A's
    // written I does not fit A's own `i`, and D's written X does not fit it. ga-id: a premise over the refused A (`...`: PLAN G1913) and its
    // valid twin; when-ok: A whole behind a condition. oc-lows: the bounds of the held `h` may lengthen u, so nothing of D's fails by itself.
    // m-nope-own: A's check judges D (`O is C`) before A is refused, and A.(IO).I has no Type for good by then, as it has where A also infers
    // a Type (r-nope-own): D's unproven Constraint is its own in either order.
    [InlineData("guard", "c3", C4C3Abc, "AssociatedTypeInferenceFailed_Kd: Self is HA")]
    [InlineData("guard", "k2", C4K2S, "MissingContractImplementation_Kd: Self is C")]
    [InlineData("G1792", "ad0-n1", G1792N1, "IncompatibleContractImplementation_Kd: Self is C")]
    [InlineData("G3496", "un-w", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract IO\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\nstruct A\n    Self is IO\n    associate IO.I is bool\n    public func i(self: ref/Self) -> i32 => $abort(\"x\")\n    public func o(self: ref/Self) -> i32 => $abort(\"x\")\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is IO | IncompatibleContractImplementation_Kd: Self is C")]
    [InlineData("G3496", "mx-w3", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract T3\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\n    func p(self: ref/Self) -> Self.O\nstruct A\n    Self is T3\n    public func i(self: ref/Self) -> i64 => $abort(\"x\")\n    public func o(self: ref/Self) -> i32 => $abort(\"x\")\n    public func p(self: ref/Self) -> E.(C).X => $abort(\"x\")\nstruct B\n    Self is C\n    public func a(self: ref/Self) -> A.(T3).I => $abort(\"x\")\nstruct E\n    Self is C\n    public func a(self: ref/Self) -> B.(C).X => $abort(\"x\")\nstruct D\n    Self is C\n    associate C.X is i64\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is T3")]
    [InlineData("G3496", "ga-id", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract IO\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\nstruct A\n    Self is IO\n    public func o(self: ref/Self) -> i32 => $abort(\"x\")\nstruct G<T>\n    T is IO\n    T.(IO).I is i32\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> T.(IO).I => $abort(\"x\")\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> G<A>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "MissingContractImplementation_Kd: Self is IO | ...")]
    [InlineData("G3496", "ga-id-v", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract IO\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\nstruct A\n    Self is IO\n    public func i(self: ref/Self) -> i32 => $abort(\"x\")\n    public func o(self: ref/Self) -> i32 => $abort(\"x\")\nstruct G<T>\n    T is IO\n    T.(IO).I is i32\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> T.(IO).I => $abort(\"x\")\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> G<A>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3496", "when-ok", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract IO\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\nstruct A\n    Self is IO\n    public func i(self: ref/Self) -> i32 => $abort(\"x\")\n    public func o(self: ref/Self) -> i32 => $abort(\"x\")\nstruct G<T>\n    T is IO\n    Self is C when T.(IO).I is Copy\n        public func a(self: ref/Self) -> i32 => $abort(\"x\")\nstruct U\n    Self is C\n    public func a(self: ref/Self) -> G<A>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3496", "oc-lows", "struct C {origin c}\n    public let f: (ref{c}/i32) -> i32\ncontract CQ\n    associate X\n    func g(self: ref/Self, f: C, h: Self.X) -> i32\ncontract IO\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\nstruct A\n    Self is IO\n    public func o(self: ref/Self) -> i32 => $abort(\"x\")\nstruct D\n    Self is CQ\n    associate CQ.X is A.(IO).I\n    public func g(self: ref/Self, f: C{origin u}, h: (ref{u}/i32) -> i32) -> i32\n        u outlives static\n        $abort(\"x\")\npublic func main() => ()\n", "MissingContractImplementation_Kd: Self is IO")]
    [InlineData("G3496", "oc-lows-v", "struct C {origin c}\n    public let f: (ref{c}/i32) -> i32\ncontract CQ\n    associate X\n    func g(self: ref/Self, f: C, h: Self.X) -> i32\ncontract IO\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\nstruct A\n    Self is IO\n    public func i(self: ref/Self) -> (ref{static}/i32) -> i32 => $abort(\"x\")\n    public func o(self: ref/Self) -> i32 => $abort(\"x\")\nstruct D\n    Self is CQ\n    associate CQ.X is A.(IO).I\n    public func g(self: ref/Self, f: C{origin u}, h: (ref{u}/i32) -> i32) -> i32\n        u outlives static\n        $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3496", "m-nope-own", NopeHead + NopeA + NopeD, NopeRecords)]
    [InlineData("G3496", "r-nope-own", NopeHead + "    associate R\n    func r(self: ref/Self) -> Self.R\n" + NopeA + "    public func r(self: ref/Self) -> i32 => $abort(\"x\")\n" + NopeD, NopeRecords)]
    // PLAN G3541 (SPEC 8.5.5: "the same value" with the values held pending; labelled from SPEC before the repair). forms: D.V by E.W2 and by
    // p2 is T.X or U.X as E.W2 is held or not, one Type of the head by its premise (forms-i32: by a premise with a constant); without the
    // premise D.V has two Types and E.W has none. place: E.W reads D's own Z, so its position supplies nothing; each other position of the
    // result supplies its own part, whatever stands before it (place-below: in the structure of E.Y). i32 and A.E are one Type only by the
    // judgment `A is IS`, a conflict: place-three-i lost it with the count of the positions, place-two-i is its control.
    [InlineData("G3541", "forms", FormsHead + FormsOne + FormsD + FormsOne + FormsE + "U.(C).X" + PlacesEnd, "")]
    [InlineData("G3541", "forms-i32", FormsHead + "    T.(C).X is i32\n" + FormsD + "    T.(C).X is i32\n" + FormsE + "i32" + PlacesEnd, "")]
    [InlineData("G3541", "forms-i", FormsHead + FormsD + FormsE + "U.(C).X" + PlacesEnd, "AssociatedTypeInferenceFailed_Kd: Self is P | AssociatedTypeInferenceFailed_Kd: Self is Q")]
    [InlineData("G3541", "place-first", PlacesHead + "(Self.X, Self.X)" + PlacesD + "(E<A>.(Q).W, i32)" + PlacesEnd, "")]
    [InlineData("G3541", "place-last", PlacesHead + "(Self.X, Self.X)" + PlacesD + "(i32, E<A>.(Q).W)" + PlacesEnd, "")]
    [InlineData("G3541", "place-nested", PlacesHead + "(Self.X, Option<Self.X>)" + PlacesD + "(E<A>.(Q).W, Option<i32>)" + PlacesEnd, "")]
    [InlineData("G3541", "place-below", PlacesHead + "(Self.X, Self.X)" + PlacesD + "E<A>.(Q).Y" + PlacesEnd, "")]
    [InlineData("G3541", "place-three-v", PlacesHead + "(Self.X, Self.X, Self.X)" + PlacesD + "(E<A>.(Q).W, A.(S).E, A.(S).E)" + PlacesEnd, "")]
    [InlineData("G3541", "place-three-i", PlacesHead + "(Self.X, Self.X, Self.X)" + PlacesD + "(E<A>.(Q).W, i32, A.(S).E)" + PlacesEnd, "AssociatedTypeInferenceFailed_Kd: Self is P")]
    [InlineData("G3541", "place-two-i", PlacesHead + "(Self.X, Self.X)" + PlacesD + "(i32, A.(S).E)" + PlacesEnd, "AssociatedTypeInferenceFailed_Kd: Self is P")]
    [InlineData("G3541", "place-none", PlacesHead + "(Self.X, Self.X)" + PlacesD + "(E<A>.(Q).W, E<A>.(Q).W)" + PlacesEnd, "AssociatedTypeInferenceFailed_Kd: Self is P")]
    [InlineData("G3541", "place-other", PlacesHead + "(Self.X, Self.X)" + PlacesD + "(E<A>.(Q).W, bool)" + PlacesEnd, "IncompatibleContractImplementation_Kd: Self is P")]
    // PLAN G3552 (SPEC 9.6, 8.5.5): a rooted Type is read as its twin without the root is: a generic one, one inside a Tuple, a nested
    // Type's qualifier and a base; the last is a cycle of A and B.
    [InlineData("G3552", "root-generic", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct Cell<T>\n    public var v: T\nstruct A\n    Self is C\n    public func a(self: ref/Self) -> ::Cell<B.(C).X> => $abort(\"x\")\nstruct B\n    Self is C\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3552", "root-inside", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct Cell<T>\n    public var v: T\nstruct A\n    Self is C\n    public func a(self: ref/Self) -> (Option<::Cell<B.(C).X>>, i32) => $abort(\"x\")\nstruct B\n    Self is C\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3552", "root-qualifier", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct Outer<T>\n    public struct Inner\n        public var v: i32\nstruct A\n    Self is C\n    public func a(self: ref/Self) -> ::Outer<B.(C).X>.Inner => $abort(\"x\")\nstruct B\n    Self is C\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3552", "root-base", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nopen struct Bs\n    Self is C\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")\nstruct H: ::Bs\nstruct A\n    Self is C\n    public func a(self: ref/Self) -> H.(C).X => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3552", "root-cycle", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct Cell<T>\n    public var v: T\nstruct A\n    Self is C\n    public func a(self: ref/Self) -> ::Cell<B.(C).X> => $abort(\"x\")\nstruct B\n    Self is C\n    public func a(self: ref/Self) -> A.(C).X => $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    // PLAN G3554 (SPEC 8.5.5 Completion, 8.3.2, 23.1.1): the destination's premises prove a source's condition by a declared conformance too
    // (cond, read, heir: by two bases, property, arithmetic). Its check reads the values that the inference gives: one of an earlier component (head,
    // head-n), one of its own component that is determined without the asked value (held), never the asked one (held-n, cycle,
    // property-n). A condition that no phase can judge yet, a nominal capability (copy), is undecided: the one value that it would give is
    // the implementation's limit, never "not inferred". Two sources of one Type are accepted, of two a conflict (beside-v, beside). An
    // abstract T without a premise is decided: no evidence, and what a method states of T by itself is no premise of the path (private,
    // private-declared; private-v states it on D). A head that names a value of its own component is bound with it, before any
    // later component asks the conformance (own-parameter to own-property).
    [InlineData("G3554", "cond", UnjudgedHead + UnjudgedFlag + "struct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "copy", UnjudgedHead + "struct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is Copy\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "abstract", UnjudgedHead + UnjudgedFlag + "struct D<T>\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("G3554", "private", UnjudgedHead + "struct D<T>\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32\n            T is Flag\n            return $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("G3554", "private-v", UnjudgedHead + "struct D<T>\n    T is Flag\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32\n            T is Flag\n            return $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "private-declared", UnjudgedHead + UnjudgedFlag + "struct D<T>\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n    Self is C3 when T is B\n        public func c(self: ref/Self) -> i32\n            T is B\n            return $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("G3554", "beside-v", UnjudgedHead + UnjudgedFlag + "struct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n    Self is C3\n    public func c(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "beside", UnjudgedHead + UnjudgedFlag + "struct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> string => $abort(\"x\")\n    Self is C3\n    public func c(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is C2 when T is Flag | AssociatedTypeInferenceFailed_Kd: Self is C3")]
    [InlineData("G3554", "read", UnjudgedHead + UnjudgedFlag + "struct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\ncontract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct E\n    Self is K\n    public func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\nstruct E2\n    Self is K\n    associate K.V is i32\n    public func k(self: ref/Self) -> E.(K).V => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "read-path", UnjudgedHead + "struct B\n    Self is Copy\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct E\n    Self is C\n    Self is C3\n    public func c(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "read-part", UnjudgedHead + "struct B\n    Self is Copy\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\ncontract R\n    associate Y\n    func r(self: ref/Self) -> Self.Y\nstruct Id<A>\n    Self is R\n    public func r(self: ref/Self) -> A => $abort(\"x\")\nstruct E\n    Self is C\n    Self is C3\n    public func c(self: ref/Self) -> Id<D<B>.(C).X>.(R).Y => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "cycle", UnjudgedHead + "contract G\n    associate Y\ncontract G2: G\n    func g(self: ref/Self) -> Self.Y\ncontract K\n    associate V\n    func k(self: ref/Self) -> Self.V\ncontract K2\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct D2<T>\n    T is B2\n    Self is G\n    Self is G2 when T is K2\n        public func g(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> D2<B2>.(G).Y => $abort(\"x\")\nstruct B2\n    Self is K2\n    public func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C | Unsupported_Kd: Self is G | ...")]
    [InlineData("G3554", "head", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    associate K.V is i32\n    public func k(self: ref/Self) -> E.(Q).W => $abort(\"x\")\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "head-n", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    associate K.V is i32\n    public func k(self: ref/Self) -> E.(Q).W => $abort(\"x\")\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> string => $abort(\"x\")\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is K | ...")]
    [InlineData("G3554", "held", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\n    public func w(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "held-n", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C | ...")]
    [InlineData("G3554", "heir", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D<T>\n    T is H2\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nopen struct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\nopen struct H: B\n    public let z: i32 = 0\nstruct H2: H\n    public let y: i32 = 0\npublic func main() => ()\n", "")]
    [InlineData("G3554", "property", UnjudgedHead + "contract KP\n    property p: i32 has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is KP\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is KP\n    public let p: i32 = 0\npublic func main() => ()\n", "")]
    [InlineData("G3554", "property-n", UnjudgedHead + "contract KP\n    property p: i32 has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is KP\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is KP\n    public let p: D<B>.(C).X = 0\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "arithmetic", UnjudgedHead + "struct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is Addable<G.(C).X>\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is Addable<G.(C).X>\n    public func added(self: ref/Self, right: ref/i32) -> i64 => $abort(\"x\")\nstruct G\n    Self is C\n    Self is C2\n    Self is C3\n    public func b(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\n    public func c(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "own-parameter", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract C3: C\n    func c(self: ref/Self) -> Self.X\ncontract Flag\ncontract KF\n    func f(self: ref/Self, g: i32) -> i32\nstruct G<T>\n    T is F\n    Self is C\n    Self is C3\n    public func c(self: ref/Self) -> i32 => $abort(\"x\")\nstruct F\n    Self is Flag\n    Self is KF\n    public func f(self: ref/Self, g: G<F>.(C).X) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "own-parameter-asked", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract C3: C\n    func c(self: ref/Self) -> Self.X\ncontract Flag\ncontract KF\n    func f(self: ref/Self, g: i32) -> i32\nstruct G<T>\n    T is F\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct F\n    Self is Flag\n    Self is KF\n    public func f(self: ref/Self, g: G<F>.(C).X) -> i32 => $abort(\"x\")\nstruct Q<T>\n    T is F\n    Self is C\n    Self is C2 when T is KF\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct W<T>\n    T is i32\nstruct V\n    public let w: W<Q<F>.(C).X>\npublic func main() => ()\n", "")]
    [InlineData("G3554", "own-result", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract C3: C\n    func c(self: ref/Self) -> Self.X\ncontract Flag\ncontract KF\n    func f(self: ref/Self) -> i32\nstruct G<T>\n    T is F\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct F\n    Self is Flag\n    Self is KF\n    public func f(self: ref/Self) -> G<F>.(C).X => $abort(\"x\")\nstruct Q<T>\n    T is F\n    Self is C\n    Self is C2 when T is KF\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct W<T>\n    T is i32\nstruct V\n    public let w: W<Q<F>.(C).X>\npublic func main() => ()\n", "")]
    [InlineData("G3554", "own-property", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract C3: C\n    func c(self: ref/Self) -> Self.X\ncontract Flag\ncontract KF\n    property p: i32 has get\nstruct G<T>\n    T is F\n    Self is C\n    Self is C2 when T is Flag\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct F\n    Self is Flag\n    Self is KF\n    public let p: G<F>.(C).X = $abort(\"x\")\nstruct Q<T>\n    T is F\n    Self is C\n    Self is C2 when T is KF\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct W<T>\n    T is i32\nstruct V\n    public let w: W<Q<F>.(C).X>\npublic func main() => ()\n", "")]
    [InlineData("G3554", "required", UnjudgedHead + "contract K\n    func k(self: ref/Self) -> D<B>.(C).X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "required-v", UnjudgedHead + "contract K\n    func k(self: ref/Self) -> E.(Q).W\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "required-specified", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    associate K.V is D<B>.(C).X\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "required-specified-v", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    associate K.V is E.(Q).W\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "required-parent", UnjudgedHead + "contract K0\n    func k(self: ref/Self) -> D<B>.(C).X\ncontract K: K0\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "required-parent-v", UnjudgedHead + "contract K0\n    func k(self: ref/Self) -> E.(Q).W\ncontract K: K0\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "required-heir", UnjudgedHead + "contract K\n    func k(self: ref/Self) -> D<H>.(C).X\nstruct D<T>\n    T is H\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct H: B\n    public let y: i32 = 0\nopen struct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "required-heir-v", UnjudgedHead + "contract K\n    func k(self: ref/Self) -> E.(Q).W\nstruct D<T>\n    T is H\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct H: B\n    public let y: i32 = 0\nopen struct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "open-ancestor", UnjudgedHead + "contract KO\n    associate V is Ch or Flag\ncontract P0\n    associate U is KO\ncontract P1: P0\ncontract Ch: P1\ncontract Nope\nstruct A\n    Self is KO\n    associate KO.V is B\nstruct B\n    Self is Ch\n    associate P0.U is A\n    Self is Flag\nstruct D<T, S, U>\n    T is B\n    S is A\n    Self is C\n    Self is C2 when S is KO, U is Nope\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n    Self is C3 when T is P1\n        public func c(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "open-ancestor-first", UnjudgedHead + "contract KO\n    associate V is Ch or Flag\ncontract P0\n    associate U is KO\ncontract P1: P0\ncontract Ch: P1\ncontract Nope\nstruct A\n    Self is KO\n    associate KO.V is B\nstruct B\n    Self is Ch\n    associate P0.U is A\n    Self is Flag\nstruct D<T, S, U>\n    T is B\n    S is A\n    Self is C\n    Self is C3 when T is P1\n        public func c(self: ref/Self) -> i32 => $abort(\"x\")\n    Self is C2 when S is KO, U is Nope\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "open-ancestor-condition", UnjudgedHead + "contract KO\n    associate V is Ch or Flag\ncontract P0\n    associate U is KO\ncontract P1: P0\ncontract Ch: P1\ncontract Nope\nstruct A\n    Self is KO\n    associate KO.V is B\nstruct B\n    Self is Ch\n    associate P0.U is A\n    Self is Flag\nstruct D<T, S, U>\n    T is B\n    S is A\n    Self is C\n    Self is C2 when S is KO, T is P1\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "open-ancestor-condition-first", UnjudgedHead + "contract KO\n    associate V is Ch or Flag\ncontract P0\n    associate U is KO\ncontract P1: P0\ncontract Ch: P1\ncontract Nope\nstruct A\n    Self is KO\n    associate KO.V is B\nstruct B\n    Self is Ch\n    associate P0.U is A\n    Self is Flag\nstruct D<T, S, U>\n    T is B\n    S is A\n    Self is C\n    Self is C2 when T is P1, S is KO\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    // PLAN G3554 (SPEC 8.3.3 Limits, 23.1.2): a Property whose Type is the value that its own conformance decides: D is at the limit, and B's
    // conformances rest on it, whatever the order (property-required to method-ref-i), a loan of it (`ref/X`) too, whose requirement's header
    // is still without its Origin when B is judged. A Field whose Type failed is the failed input of its conformance (field-failed), which
    // still judges what it states itself (field-failed-set).
    [InlineData("G3554", "property-required", UnjudgedHead + "contract K\n    property p: D<B>.(C).X has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public let p: i32 = 0\nstruct V\n    Self is K\n    public let p: i32\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "property-required-v", UnjudgedHead + "contract K\n    property p: E.(Q).W has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public let p: i32 = 0\nstruct V\n    Self is K\n    public let p: i32\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "property-required-i", UnjudgedHead + "contract K\n    property p: D<B>.(C).X has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public let p: i32 = 0\nstruct V\n    Self is K\n    let p: i32\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is K | Unsupported_Kd: Self is C")]
    [InlineData("G3554", "property-computed", UnjudgedHead + "contract K\n    property p: D<B>.(C).X has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public computed p: i32\n        get() => 0\nstruct V\n    Self is K\n    public computed p: i32\n        get() => 0\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "property-computed-i", UnjudgedHead + "contract K\n    property p: D<B>.(C).X has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public computed p: i32\n        get() => 0\nstruct V\n    Self is K\n    public computed p: i32\n        get() => true\npublic func main() => ()\n", "TypeMismatch_Kd: get() => true | Unsupported_Kd: Self is C")]
    [InlineData("G3554", "property-accessors", UnjudgedHead + "contract K\n    property p: i32 has get, set\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public var p: D<B>.(C).X\n        get()\n            return $abort(\"x\")\n        set(value: D<B>.(C).X)\n            return\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "property-ref-set", UnjudgedHead + "contract K\n    property p: ref/D<B>.(C).X\n        get()\n        set(value: D<B>.(C).X)\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public init() => ()\n    public var p: i32 = 0\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "property-ref-set-i", UnjudgedHead + "contract K\n    property p: ref/D<B>.(C).X\n        get()\n        set(value: D<B>.(C).X)\n    func q(self: ref/Self) -> i32\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public init() => ()\n    public var p: i32 = 0\n    public func q(self: ref/Self) -> string => $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C | IncompatibleContractImplementation_Kd: Self is K")]
    [InlineData("G3554", "property-ref", UnjudgedHead + "contract K\n    property p: ref/D<B>.(C).X has get\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public init() => ()\n    public let p: i32 = 0\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "property-ref-i", UnjudgedHead + "contract K\n    property p: ref/D<B>.(C).X has get\n    func q(self: ref/Self) -> i32\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public init() => ()\n    public let p: i32 = 0\n    public func q(self: ref/Self) -> string => $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C | IncompatibleContractImplementation_Kd: Self is K")]
    [InlineData("G3554", "method-ref", UnjudgedHead + "contract K\n    func p(self: ref/Self) -> ref/D<B>.(C).X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public let u: i32 = 0\n    public init() => ()\n    public func p(self: ref/Self) -> ref/i32 => self.u\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "method-ref-i", UnjudgedHead + "contract K\n    func p(self: ref/Self) -> ref/D<B>.(C).X\n    func q(self: ref/Self) -> i32\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public let u: i32 = 0\n    public init() => ()\n    public func p(self: ref/Self) -> ref/i32 => self.u\n    public func q(self: ref/Self) -> string => $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C | IncompatibleContractImplementation_Kd: Self is K")]
    [InlineData("G3554", "field-failed", "contract KP\n    property p: i32 has get\nstruct V\n    Self is KP\n    public let p: Nope\npublic func main() => ()\n", "UnresolvedBinding_Kd: public let p: Nope")]
    [InlineData("G3554", "field-failed-set", "contract KP\n    property p: i32 has get, set\nstruct V\n    Self is KP\n    public let p: Nope\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is KP | UnresolvedBinding_Kd: public let p: Nope")]
    [InlineData("G3554", "field-failed-v", "contract KP\n    property p: i32 has get\nstruct V\n    Self is KP\n    public let p: i32\npublic func main() => ()\n", "")]

    // PLAN G3719 (SPEC 23.1.2): the check of an input in a premise binds the header that names it again, so a projection joins the list
    // that the check walks. Inner is no K for any A, whose `k` gives A where V is i32, so D's X has no evidence, and E, whose W is X, rests on it.
    [InlineData("G3719", "nested-premise", UnjudgedHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\ncontract Q\n    associate W\n    func w(self: ref/Self) -> Self.W\nstruct D<T>\n    T is Outer<E.(Q).W>.Inner\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct Outer<A>\n    public struct Inner\n        Self is K\n        associate K.V is i32\n        public func k(self: ref/Self) -> A => $abort(\"x\")\nstruct E\n    Self is Q\n    public func w(self: ref/Self) -> D<Outer<E.(Q).W>.Inner>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "AssociatedTypeInferenceFailed_Kd: Self is C | IncompatibleContractImplementation_Kd: Self is K")]

    // PLAN G3725 (SPEC 8.5.5, 8.3.3 Finality, 23.1.2): B's conformance to K and D's X hang on each other. X is settled before a body, a base's
    // instance or a constructor's selection reads it, so its readers add no record, with B before D too; what is wrong whatever X is
    // keeps its own: a part of another shape leaves X without evidence (circle-shape), a shorter loan does not (circle-loan). A default
    // value whose parameter's Type reads X rests on the limit, and so does a call that uses it (circle-default-*).
    // PLAN G3554 (SPEC 8.2.3, 8.5.5, 8.6.3): what both sides write as X is one Type whatever X is, so the circle gives it (same-*), also one of
    // three values (same-ring) or two (same-two; same-two-i: X is ref{a}/i32 and no static loan of it is formed) and one that K names by an
    // associated Type written as X (same-associated). Two projections are not one Type while both hang on the circle (other-associated-i), and
    // a requirement that its Type cannot meet (owned-i) or whose Type is another value (circle-body, circle-two-i) needs the value. So
    // does a clause that B writes, K's own included: requirement-clause and accessor-clause are valid and at the limit. A loan that K writes on a
    // pair's layer is compared with B's (layer-*).
    // PLAN G3554 (SPEC 15.4.3): a default that is read once X is known keeps no evidence from X: `b` itself takes `(ref/X) -> ref/i32` (own-input-*),
    // or gives X beside a loan that its receiver gives, whatever `v: ref/X` is (own-result).
    [InlineData("G3725", "circle-body", CircleInput + "func r(v: " + LimitX + ") -> i32 => v\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-method", CircleInput + "struct V\n    public func m(self: ref/Self, v: " + LimitX + ") -> i32 => v\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-accessor", CircleInput + "struct V\n    public computed p: " + LimitX + "\n        get() => 0\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-argument", CircleInput + "func g(v: i32) -> i32 => v\nfunc r(v: " + LimitX + ") -> i32 => g(v)\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-reader-i", CircleInput + "func r(v: " + LimitX + ") -> i32\n    let z: i32 = true\n    return v\n" + CircleMain, "TypeMismatch_Kd: let z: i32 = true | Unsupported_Kd: Self is C")]
    [InlineData("G3554", "required-result", CircleResult + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-heir", CircleResult + "open struct Bs<T>\n    public let t: T\n    public func g(self: ref/Self) -> i32 => 0\nstruct V: Bs<" + LimitX + ">\n    public let u: i32\nfunc r(v: ref/V) -> i32 => v.g()\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-property", CircleHead + "struct B\n    Self is K\n    public let f: i32\n    public computed p: ref/i32\n        get() => self.f@ref\n        set(value: i32) => ()\ncontract K\n    property p: ref/E<B0>.(Q).W\n        get()\ncontract Q\n    associate W\ncontract Q2: Q\n    func w(self: ref/Self) -> Self.W\nstruct B0\n    Self is Copy\nstruct E<T>\n    T is B0\n    Self is Q\n    Self is Q2 when T is Copy\n        public func w(self: ref/Self) -> i32 => $abort(\"x\")\nfunc r(v: " + LimitX + ") -> i32 => v\n" + CircleMain, "Unsupported_Kd: Self is C | Unsupported_Kd: Self is Q")]
    [InlineData("G3725", "circle-loan", CircleHead + "struct B\n    Self is K\n    public func p(self: ref/Self) -> ref/" + LimitX + " => $abort(\"x\")\ncontract K\n    func p(self: ref/Self) -> ref{static}/" + LimitX + "\n" + CircleMain, "IncompatibleContractImplementation_Kd: Self is K")]
    [InlineData("G3725", "circle-shape", CircleHead + "struct B\n    Self is K\n    public func p(self: ref/Self) -> uniq/" + LimitX + " => $abort(\"x\")\ncontract K\n    func p(self: ref/Self) -> ref/" + LimitX + "\n" + CircleMain, "IncompatibleContractImplementation_Kd: Self is K | AssociatedTypeInferenceFailed_Kd: Self is C | AssociatedTypeInferenceFailed_Kd: Self is C2 when T is K")]
    [InlineData("G3725", "circle-inherited", CircleHead + "contract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nopen struct Bs<A>\n    public func k(self: ref/Self) -> A => $abort(\"x\")\nstruct B: Bs<" + LimitX + ">\n    Self is K\n    associate K.V is i32\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-default", CircleInput + "func h(v: " + LimitX + " = 0) -> i32 => 0\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-default-call", CircleInput + "func h(v: " + LimitX + " = 0) -> i32 => 0\nfunc r() -> i32 => h()\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-default-case", CircleInput + "func h(v: Option<" + LimitX + "> = .None) -> i32 => 0\nfunc r() -> i32 => h()\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-default-method", CircleInput + "struct V\n    public func m(self: ref/Self, v: " + LimitX + " = 0) -> i32 => 0\nfunc r(v: ref/V) -> i32 => v.m()\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-default-constructor", CircleInput + "struct V\n    public init(v: " + LimitX + " = 0) => ()\nfunc r() -> V => V.init()\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-default-virtual", CircleInput + "open struct V\n    public virtual func m(self: objref/Self, v: " + LimitX + " = 0) -> i32 => 0\nstruct H: V\n    override func m(self: objref/Self, v: i32) -> i32 => 1\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3725", "circle-default-i", CircleInput + "func h(v: " + LimitX + " = nope) -> i32 => 0\nfunc r() -> i32 => h()\n" + CircleMain, "UnresolvedBinding_Kd: func h(v: " + LimitX + " = nope) -> i32 => 0 | Unsupported_Kd: Self is C")]
    [InlineData("guard", "circle-specified-i", CircleHead + "contract K\n    associate V is C2\nstruct B\n    Self is K\n    associate K.V is D<B>\n" + CircleMain, "Unsupported_Kd: Self is C | UnprovenConstraint_Kd: Self is K")]
    [InlineData("G3554", "own-input", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> Self.X\nstruct D\n    Self is C2\n    public func b(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> i32 => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "own-input-use", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> Self.X\nstruct D\n    Self is C2\n    public func b(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> i32\n        let n: i32 = 1\n        let r: ref/i32 = f(n@ref)\n        return r@follow\npublic func main() => ()\n", "")]
    [InlineData("G3554", "own-input-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> Self.X\nstruct D\n    Self is C2\n    public func b(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> i32\n        let n: i32 = 1\n        let r: ref{static}/i32 = f(n@ref)\n        return r@follow\npublic func main() => ()\n", "UnsatisfiedOriginRelation_Kd: let r: ref{static}/i32 = f(n@ref)")]
    [InlineData("G3554", "own-result", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self, v: ref/Self.X) -> (Self.X, ref/i32)\nstruct D\n    Self is C2\n    public func b(self: ref/Self, v: ref/Self.X) -> (i32, ref/i32) => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "same-input", SameInput + "func r(v: " + LimitX + ") -> i32 => v\n" + CircleMain, "")]
    [InlineData("G3554", "same-input-i", SameInput + "func r(v: " + LimitX + ") -> i32\n    let z: i32 = true\n    return v\n" + CircleMain, "TypeMismatch_Kd: let z: i32 = true")]
    [InlineData("G3554", "same-result", SameResult + "open struct Bs<T>\n    public let t: T\n    public func g(self: ref/Self) -> i32 => 0\nstruct V: Bs<" + LimitX + ">\n    public let u: i32\nfunc r(v: ref/V) -> i32 => v.g()\n" + CircleMain, "")]
    [InlineData("G3554", "same-ring", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract C3: C\n    func c(self: ref/Self) -> Self.X\ncontract Ka\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D0<T>\n    T is B0\n    Self is C\n    Self is C2 when T is Ka\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n    Self is C3\n    public func c(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B0\n    Self is Ka\n    public func k(self: ref/Self) -> D1<B1>.(C).X => $abort(\"x\")\nstruct D1<T>\n    T is B1\n    Self is C\n    Self is C2 when T is Ka\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B1\n    Self is Ka\n    public func k(self: ref/Self) -> D2<B2>.(C).X => $abort(\"x\")\nstruct D2<T>\n    T is B2\n    Self is C\n    Self is C2 when T is Ka\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B2\n    Self is Ka\n    public func k(self: ref/Self) -> D0<B0>.(C).X => $abort(\"x\")\npublic func main() => ()\n", "")]
    [InlineData("G3554", "same-two", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D1<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K1\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is W{a}.K1\n    Self is W{a}.K2\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func k1(self: ref/Self) -> ref{static}/D2<B{a}>{a}.(C).X => $abort(\"x\")\n    public func k2(self: ref/Self) -> ref{static}/D1<B{a}>{a}.(C).X => $abort(\"x\")\nstruct D2<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K2\n        public func b(self: ref/Self) -> i64 => $abort(\"x\")\nstruct W {origin a}\n    public contract K1\n        func k1(self: ref/Self) -> ref/D2<B{a}>{a}.(C).X\n    public contract K2\n        func k2(self: ref/Self) -> ref/D1<B{a}>{a}.(C).X\npublic func main() => ()\n", "")]
    [InlineData("G3554", "same-two-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D1<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K1\n        public func b(self: ref/Self) -> ref{a}/i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is W{a}.K1\n    Self is W{a}.K2\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func k1(self: ref/Self) -> ref{static}/D2<B{a}>{a}.(C).X => $abort(\"x\")\n    public func k2(self: ref/Self) -> ref{static}/D1<B{a}>{a}.(C).X => $abort(\"x\")\nstruct D2<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K2\n        public func b(self: ref/Self) -> i64 => $abort(\"x\")\nstruct W {origin a}\n    public contract K1\n        func k1(self: ref/Self) -> ref/D2<B{a}>{a}.(C).X\n    public contract K2\n        func k2(self: ref/Self) -> ref/D1<B{a}>{a}.(C).X\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is W{a}.K2")]
    [InlineData("G3554", "circle-two-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D1<T>\n    T is B\n    Self is C\n    Self is C2 when T is K1\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct D2<T>\n    T is B\n    Self is C\n    Self is C2 when T is K2\n        public func b(self: ref/Self) -> i64 => $abort(\"x\")\nstruct B\n    Self is K1\n    Self is K2\n    public func k1(self: ref/Self, v: i64) -> i32 => 0\n    public func k2(self: ref/Self, v: i32) -> i32 => 0\ncontract K1\n    func k1(self: ref/Self, v: D2<B>.(C).X) -> i32\ncontract K2\n    func k2(self: ref/Self, v: D1<B>.(C).X) -> i32\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "same-associated", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is K\n    associate K.Y is D<B{a}>{a}.(C).X\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func k(self: ref/Self, v: D<B{a}>{a}.(C).X) -> i32 => $abort(\"x\")\nstruct E<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\ncontract K\n    associate Y\n    func k(self: ref/Self, v: Self.Y) -> i32\npublic func main() => ()\n", "")]
    [InlineData("G3554", "other-associated-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is K\n    associate K.Y is D<B{a}>{a}.(C).X\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func k(self: ref/Self, v: E<B{a}>{a}.(C).X) -> i32 => $abort(\"x\")\nstruct E<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\ncontract K\n    associate Y\n    func k(self: ref/Self, v: Self.Y) -> i32\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "owned-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is K\n    associate K.Y is D<B{a}>{a}.(C).X\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func k(self: ref/Self, v: D<B{a}>{a}.(C).X) -> i32 => $abort(\"x\")\ncontract K\n    associate Y is Owned\n    func k(self: ref/Self, v: Self.Y) -> i32\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "layer", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<s/U, T>\n    s is owner or ref\n    T is B<s/U>\n    Self is C\n    Self is C2 when T is K<s/U>\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B<s/T>\n    s is owner or ref\n    Self is K<s/T>\n    associate K<s/T>.Y is D<s/T, B<s/T>>.(C).X\n    public func k(self: ref/Self, v: s{static}/D<s/T, B<s/T>>.(C).X) -> i32 => $abort(\"x\")\ncontract K<s/T>\n    s is owner or ref\n    associate Y\n    func k(self: ref/Self, v: s{static}/Self.Y) -> i32\npublic func main() => ()\n", "")]
    [InlineData("G3554", "layer-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<s/U, T>\n    s is owner or ref\n    T is B<s/U>\n    Self is C\n    Self is C2 when T is K<s/U>\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B<s/T>\n    s is owner or ref\n    Self is K<s/T>\n    associate K<s/T>.Y is D<s/T, B<s/T>>.(C).X\n    public func k(self: ref/Self, v: s{static}/D<s/T, B<s/T>>.(C).X) -> i32 => $abort(\"x\")\ncontract K<s/T>\n    s is owner or ref\n    associate Y\n    func k(self: ref/Self, v: s/Self.Y) -> i32\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is K<s/T>")]
    [InlineData("G3554", "requirement-clause", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\ncontract K\n    func k<V>(self: ref/Self, a: V, v: D<B>.(C).X) -> i32\n        V is D<B>.(C).X\nstruct B\n    Self is K\n    public init() => ()\n    public func k<V>(self: ref/Self, a: V, v: D<B>.(C).X) -> i32\n        V is D<B>.(C).X\n        return $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "requirement-clause-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\ncontract K\n    func k<V>(self: ref/Self, a: V, v: D<B>.(C).X) -> i32\n        V is i32\nstruct B\n    Self is K\n    public init() => ()\n    public func k<V>(self: ref/Self, a: V, v: D<B>.(C).X) -> i32\n        V is D<B>.(C).X\n        return $abort(\"x\")\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "accessor-clause", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is W{a}.K\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public computed p: D<B{a}>{a}.(C).X\n        get()\n            a outlives a\n            return $abort(\"x\")\nstruct W {origin a}\n    public contract K\n        property p: D<B{a}>{a}.(C).X\n            get()\n                a outlives a\npublic func main() => ()\n", "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "accessor-clause-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is W{a}.K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is W{a}.K\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public computed p: D<B{a}>{a}.(C).X\n        get()\n            a outlives static\n            return $abort(\"x\")\nstruct W {origin a}\n    public contract K\n        property p: D<B{a}>{a}.(C).X\n            get()\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd: Self is W{a}.K | Unsupported_Kd: Self is C")]
    // A value at the limit whose argument is another one: a rested form stands for the projection as published, so it holds no other form.
    [InlineData("G3946", "argument", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T, U>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> Option<U> => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self, v: Option<D<B, i32>.(C).X>) -> i32 => 0\ncontract K\n    func k(self: ref/Self, v: D<B, D<B, i32>.(C).X>.(C).X) -> i32\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3946", "argument-clause", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T, U>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> Option<U> => $abort(\"x\")\nstruct B\n    Self is K\n    public func k<V>(self: ref/Self, a: V, v: D<B, D<B, i32>.(C).X>.(C).X) -> i32\n        V is Copy\n        return 0\ncontract K\n    func k<V>(self: ref/Self, a: V, v: D<B, D<B, i32>.(C).X>.(C).X) -> i32\n        V is Copy\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3946", "argument-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T, U>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> Option<U> => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self, v: Option<D<B, i32>.(C).X>) -> i32 => true\ncontract K\n    func k(self: ref/Self, v: D<B, D<B, i32>.(C).X>.(C).X) -> i32\n" + CircleMain, "TypeMismatch_Kd: public func k(self: ref/Self, v: Option<D<B, i32>.(C).X>) -> i32 => true | Unsupported_Kd: Self is C")]
    // Values that each rest on a limit: the conformance of each has that limit alone, as does one whose sides name X under two Origins (limit-origins).
    [InlineData("G3554", "limit-two", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\ncontract K\n    associate Y\n    func k(self: ref/Self) -> Self.Y\nfunc r(v: B.(K).Y) -> i32 => v\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-two-unread", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\ncontract K\n    associate Y\n    func k(self: ref/Self) -> Self.Y\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-ring-two", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract Ka\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct D0<T>\n    T is B0\n    Self is C\n    Self is C2 when T is Ka\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B0\n    Self is Ka\n    public func k(self: ref/Self) -> D1<B1>.(C).X => $abort(\"x\")\nstruct D1<T>\n    T is B1\n    Self is C\n    Self is C2 when T is Ka\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B1\n    Self is Ka\n    public func k(self: ref/Self) -> D0<B0>.(C).X => $abort(\"x\")\nfunc r(v: B0.(Ka).V, u: D1<B1>.(C).X) -> (i32, i32) => (v, u)\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-origins", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is Copy\n    Self is K\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func k(self: ref/Self, v: ref{static}/D<B{a}>{a}.(C).X) -> i32 => $abort(\"x\")\ncontract K\n    func k(self: ref/Self, v: ref{static}/D<B{static}>{static}.(C).X) -> i32\n" + CircleMain, "Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-origins-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B {origin a}\n    Self is Copy\n    Self is K\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func k(self: ref/Self, v: ref{static}/D<B{a}>{a}.(C).X) -> i32 => $abort(\"x\")\ncontract K\n    func k(self: ref/Self, v: ref/D<B{static}>{static}.(C).X) -> i32\n" + CircleMain, "IncompatibleContractImplementation_Kd: Self is K | Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-two-other-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\n    public unsafe func u(self: ref/Self) -> i32 => 0\ncontract K\n    associate Y\n    func k(self: ref/Self) -> Self.Y\n    func u(self: ref/Self) -> i32\nfunc r(v: B.(K).Y) -> i32 => v\n" + CircleMain, "IncompatibleContractImplementation_Kd: Self is K | Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-two-unsafe-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public unsafe func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\ncontract K\n    associate Y\n    func k(self: ref/Self) -> Self.Y\nfunc r(v: B.(K).Y) -> i32 => v\n" + CircleMain, "IncompatibleContractImplementation_Kd: Self is K | Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-two-private-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    private func k(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\ncontract K\n    associate Y\n    func k(self: ref/Self) -> Self.Y\nfunc r(v: B.(K).Y) -> i32 => v\n" + CircleMain, "IncompatibleContractImplementation_Kd: Self is K | Unsupported_Kd: Self is C")]
    [InlineData("G3554", "limit-two-clause-i", "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T>\n    T is B\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => $abort(\"x\")\ncontract K\n    func k(self: ref/Self) -> D<B>.(C).X\nstruct E\n    Self is L\n    public func k<T>(self: ref/Self, t: T) -> D<B>.(C).X\n        S1.(C).X is Copy\n        return $abort(\"x\")\n    public func y(self: ref/Self) -> D<B>.(C).X => $abort(\"x\")\ncontract L\n    associate Y\n    func k<T>(self: ref/Self, t: T) -> Self.Y\n    func y(self: ref/Self) -> Self.Y\ncontract Cb: C\n    func bb(self: ref/Self) -> Self.X\nstruct S1\n    Self is C2\n    Self is Cb\n    public func b(self: ref/Self) -> i32 => $abort(\"x\")\n    public func bb(self: ref/Self) -> bool => $abort(\"x\")\n" + CircleMain, "AssociatedTypeInferenceFailed_Kd: Self is C2 | AssociatedTypeInferenceFailed_Kd: Self is Cb | InvalidConstraint_Kd: S1.(C).X is Copy | Unsupported_Kd: Self is C")]
    // A result whose omitted Origin waits for an input's value is no evidence: it waits for the value where the input is one (default-value-i), else X is at the limit.
    [InlineData("G3941", "default-value-i", "contract C\n    associate X\n    associate Y\n    func y() -> Self.Y\n    func b(v: Self.Y) -> Self.X\nstruct D\n    Self is C\n    public func y() -> i32 => $abort(\"x\")\n    public func b(v: Self.Y) -> ref/i32 => $abort(\"x\")\n" + CircleMain, "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("G3939", "default-loan", "contract C\n    associate X\n    associate Y\ncontract C2: C\n    func y() -> Self.Y\n    func b(v: ref/Self.Y) -> Self.X\nstruct D\n    Self is C2\n    public func y() -> i32 => 0\n    public func b(v: ref/Self.Y) -> ref/i32 => $abort(\"x\")\n" + CircleMain, "Unsupported_Kd: Self is C2")]
    [InlineData("G3939", "default-loan-static", "contract C\n    associate X\n    associate Y\ncontract C2: C\n    func y() -> Self.Y\n    func b(v: ref{static}/Self.Y) -> Self.X\nstruct D\n    Self is C2\n    public func y() -> i32 => 0\n    public func b(v: ref{static}/Self.Y) -> ref/i32 => $abort(\"x\")\n" + CircleMain, "Unsupported_Kd: Self is C2")]
    [InlineData("G3940", "default-slot", "struct S {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\ncontract C\n    associate X\n    associate Y\ncontract C2: C\n    func y() -> Self.Y\n    func b(v: Option<Self.Y>) -> Self.X\nstruct D\n    Self is C2\n    public func y() -> i32 => $abort(\"x\")\n    public func b(v: Option<Self.Y>) -> S => $abort(\"x\")\n" + CircleMain, "Unsupported_Kd: Self is C2")]
    [InlineData("G3940", "default-beside", "contract C\n    associate X\n    associate Y\ncontract C2: C\n    func y() -> Self.Y\n    func b(v: ref/Self.Y) -> (Self.Y, Self.X)\nstruct D\n    Self is C2\n    public func y() -> i32 => 0\n    public func b(v: ref/Self.Y) -> (Self.Y, i32) => $abort(\"x\")\n" + CircleMain, "")]
    public void EveryValueFollowsItsEvidenceInEveryOrder(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [{unit}]", program, records);

    // PLAN G3554 (SPEC 8.2.3, 8.5.5, 8.6.3): D<B>'s X, GIVEN below, is VALUE by b, whose condition is B's conformance to K, and K's requirement
    // and B's function name GIVEN: one Type on both sides, so the conformance holds without its value, whatever is asked of it once it is
    // known: the loans written on it, evidence that names it, a family's domain. Each is judged then, B's own (-i). A closed part keeps its
    // Origins (closed-*); an input that holds GIVEN gives the defaults of a result, by its value where it is one (default-*, function-*), and lends to a written meet (meet-other-i); and a
    // relation that B's function assumes for its own Types is owed (assumed-i). Another projection is another Type, whatever both turn out to be
    // (two-values-i).
    [Theory]
    [InlineData("loan", "i32", "k(self: ref/Self) -> ref/GIVEN", "k(self: ref/Self) -> ref{static}/GIVEN", "", "")]
    [InlineData("loan-i", "ref{a}/i32", "k(self: ref/Self) -> ref/GIVEN", "k(self: ref/Self) -> ref{static}/GIVEN", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("evidence", "i32", "k(self: ref/Self, v: GIVEN, o: Option<i32>) -> i32", "k(self: ref/Self, v: GIVEN, o: Option<Nm<GIVEN>.(Keyed).Tag>) -> i32", GivenEvidence, "")]
    [InlineData("evidence-i", "ref{a}/i32", "k(self: ref/Self, v: GIVEN, o: Option<i32>) -> i32", "k(self: ref/Self, v: GIVEN, o: Option<Nm<GIVEN>.(Keyed).Tag>) -> i32", GivenEvidence, "IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("domain", "i32", "k(self: ref/Self, v: GIVEN, w: ref/i32, o: Option<i32>) -> ref{w}/i32", "k(self: ref/Self, v: GIVEN, w: ref/i32, o: Option<P<GIVEN>.(Lent<GIVEN>).View{w}>) -> ref{w}/i32", GivenDomain, "")]
    [InlineData("domain-i", "ref{a}/i32", "k(self: ref/Self, v: GIVEN, w: ref/i32, o: Option<i32>) -> ref{w}/i32", "k(self: ref/Self, v: GIVEN, w: ref/i32, o: Option<P<GIVEN>.(Lent<GIVEN>).View{w}>) -> ref{w}/i32", GivenDomain, "InvalidOriginBinding_Kd: public func k(self: ref/Self, v: GIVEN, w: ref/i32, o: Option<P<GIVEN>.(Lent<GIVEN>).View{w}>) -> ref{w}/i32 => $abort(\"x\")")]
    [InlineData("shorter-i", "i32", "k(self: ref/Self) -> ref{static}/GIVEN", "k(self: ref/Self) -> ref/GIVEN", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("longer-input", "i32", "k(self: ref/Self, v: ref{static}/GIVEN) -> i32", "k(self: ref/Self, v: ref/GIVEN) -> i32", "", "")]
    [InlineData("longer-input-i", "i32", "k(self: ref/Self, v: ref/GIVEN) -> i32", "k(self: ref/Self, v: ref{static}/GIVEN) -> i32", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("other-loan-i", "i32", "k(self: ref/Self, v: ref/GIVEN, w: ref/GIVEN) -> ref{v}/GIVEN", "k(self: ref/Self, v: ref/GIVEN, w: ref/GIVEN) -> ref{w}/GIVEN", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("closed-input", "i32", "k(self: ref/Self, v: GIVEN, w: ref{static}/i32) -> i32", "k(self: ref/Self, v: GIVEN, w: ref/i32) -> i32", "", "")]
    [InlineData("closed-input-i", "i32", "k(self: ref/Self, v: GIVEN, w: ref/i32) -> i32", "k(self: ref/Self, v: GIVEN, w: ref{static}/i32) -> i32", "", "AssociatedTypeInferenceFailed_Kd: Self is C | IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("closed-result", "i32", "k(self: ref/Self, v: GIVEN) -> ref/i32", "k(self: ref/Self, v: GIVEN) -> ref{static}/i32", "", "")]
    [InlineData("never", "i32", "k(self: ref/Self, v: GIVEN) -> i32", "k(self: ref/Self, v: GIVEN) -> Never", "", "")]
    [InlineData("formation-i", "i32", "k<U>(self: ref/Self, v: G<Option<(GIVEN, U)>>) -> i32\n            U is Copy", "k<U>(self: ref/Self, v: G<Option<(GIVEN, U)>>) -> i32", GivenCopy, "UnprovenConstraint_Kd: public func k<U>(self: ref/Self, v: G<Option<(GIVEN, U)>>) -> i32 => $abort(\"x\")")]
    [InlineData("two-values-i", "i32", "k(self: ref/Self, v: GIVEN) -> i32", "k(self: ref/Self, v: E<B{a}>{a}.(C).X) -> i32", GivenOther, "Unsupported_Kd: Self is C")]
    [InlineData("closed-result-i", "i32", "k(self: ref/Self, v: GIVEN) -> ref{static}/i32", "k(self: ref/Self, v: GIVEN) -> ref/i32", "", "AssociatedTypeInferenceFailed_Kd: Self is C | IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("default", "i32", "k(v: ref/GIVEN) -> ref{v}/i32", "k(v: ref/GIVEN) -> ref/i32", "", "")]
    [InlineData("default-i", "i32", "k(v: ref/GIVEN) -> ref{static}/i32", "k(v: ref/GIVEN) -> ref/i32", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K | Unsupported_Kd: Self is C")]
    [InlineData("meet-other-i", "i32", "k(v: ref/GIVEN, w: ref/i32) -> ref{w}/i32", "k(v: ref/GIVEN, w: ref/i32) -> ref{v and w}/i32", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K | Unsupported_Kd: Self is C")]
    [InlineData("default-value-i", "ref{a}/i32", "k(v: GIVEN) -> ref{static}/i32", "k(v: GIVEN) -> ref/i32", "", "Unsupported_Kd: Self is C")]
    [InlineData("default-slot-i", "i32", "k(v: ref/GIVEN) -> Option<ref{static}/i32>", "k(v: ref/GIVEN) -> Option<ref/i32>", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K | Unsupported_Kd: Self is C")]
    [InlineData("function-input-i", "i32", "k(self: ref/Self, v: (ref/GIVEN) -> ref/i32) -> i32", "k(self: ref/Self, v: (ref/GIVEN) -> ref{static}/i32) -> i32", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K | Unsupported_Kd: Self is C")]
    [InlineData("function-result", "i32", "k(self: ref/Self) -> (ref/GIVEN) -> ref/i32", "k(self: ref/Self) -> (ref/GIVEN) -> ref/i32", "", "")]
    [InlineData("function-result-i", "i32", "k(self: ref/Self) -> (ref/GIVEN) -> ref{static}/i32", "k(self: ref/Self) -> (ref/GIVEN) -> ref/i32", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K | Unsupported_Kd: Self is C")]
    [InlineData("assumed", "i32", "k(self: ref/Self, p: ref/i32, q: ref/i32, w: Option<ref{q}/ref{p}/GIVEN>) -> ref{q}/i32", "k(self: ref/Self, p: ref/i32, q: ref/i32, w: Option<ref{q}/ref{p}/GIVEN>) -> ref{q}/i32", "", "")]
    [InlineData("assumed-i", "i32", "k(self: ref/Self, p: ref/i32, q: ref/i32, w: Option<ref{q}/ref{origin x}/GIVEN>) -> ref{q}/i32", "k(self: ref/Self, p: ref/i32, q: ref/i32, w: Option<ref{q}/ref{p}/GIVEN>) -> ref{q}/i32", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    public void AValueThatBothSidesNameIsNotNeededInAnyOrder(string form, string value, string required, string written, string more, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, (GivenFrame.Replace("VALUE", value).Replace("REQUIRED", required).Replace("WRITTEN", written) + more + CircleMain).Replace("GIVEN", GivenX), records.Replace("GIVEN", GivenX));

    // PLAN G3554 (SPEC 8.5.5, 8.6.3): the comparison that X waits for reads no Origin of a Type that holds X, so what is wrong there alone passes it, and
    // the comparison made once X is stored (CheckDeclaredConformance) refuses it: of a function, a getter, and a getter with a setter.
    [Theory]
    [InlineData("same", "i32", "GIVEN", "GIVEN", "", "", "")]
    [InlineData("loan", "i32", "ref/GIVEN", "ref{static}/GIVEN", "", "", "")]
    [InlineData("loan-i", "i32", "ref{static}/GIVEN", "ref/GIVEN", "", "IncompatibleContractImplementation_Kd: Self is W{a}.K", "IncompatibleContractImplementation_Kd: Self is W{a}.K")]
    [InlineData("domain", "i32", "(GIVEN, i32)", "(GIVEN, P<GIVEN>.(Lent<GIVEN>).View{static})", GivenDomain, "", "")]
    [InlineData("domain-i", "ref{a}/i32", "(GIVEN, i32)", "(GIVEN, P<GIVEN>.(Lent<GIVEN>).View{static})", GivenDomain, "InvalidOriginBinding_Kd: public func k(self: ref/Self) -> (GIVEN, P<GIVEN>.(Lent<GIVEN>).View{static}) => $abort(\"x\")", "InvalidOriginBinding_Kd: public computed p: (GIVEN, P<GIVEN>.(Lent<GIVEN>).View{static})")]
    public void AHeaderIsComparedAgainOnceItsValueIsStoredInEveryOrder(string form, string value, string required, string written, string more, string function, string accessor)
    {
        const string Getter = "property p: REQUIRED\n            get()";
        const string Got = "public computed p: WRITTEN\n        get()\n            return $abort(\"x\")";
        Check("func k(self: ref/Self) -> REQUIRED", "public func k(self: ref/Self) -> WRITTEN => $abort(\"x\")", function);
        Check(Getter, Got, accessor);
        Check(Getter + "\n            set(value: REQUIRED)", Got + "\n        set(value: REQUIRED) => ()", accessor);

        void Check(string requirement, string implementation, string records)
            => CompilationTestHelper.AssertRecordsInEveryOrder(
                form,
                (GivenFrame.Replace("VALUE", value).Replace("public func WRITTEN => $abort(\"x\")", implementation).Replace("func REQUIRED", requirement).Replace("REQUIRED", required).Replace("WRITTEN", written) + more + CircleMain).Replace("GIVEN", GivenX),
                records.Replace("GIVEN", GivenX));
    }

    // SPEC 8.8.2, 23.1.2 (PLAN G1352; Q-1830): C2's comparison at D asks `B is K`, so it rests on B's failed conformance and has no record beside it, as in the rows
    // above. What fails at D for a reason of its own keeps its record: a missing implementation, one that does not fit, one with a clause that C2 does not give
    // (with X written: beside a failed inference it stays silent, PLAN G1842).
    [Theory]
    [InlineData("rests", "i32 => $abort(\"x\")", "AssociatedTypeInferenceFailed_Kd: Self is C2 when T is K | IncompatibleContractImplementation_Kd: Self is K")]
    [InlineData("own-missing", "", "AssociatedTypeInferenceFailed_Kd: Self is C2 when T is K | IncompatibleContractImplementation_Kd: Self is K | MissingContractImplementation_Kd: Self is C2 when T is K")]
    [InlineData("own-clause", "i32\n            U is Copy\n            return 1\n        associate C.X is i32", "IncompatibleContractImplementation_Kd: Self is K | UnprovenConstraint_Kd: Self is C2 when T is K")]
    [InlineData("own-result", "string => $abort(\"x\")", "AssociatedTypeInferenceFailed_Kd: Self is C2 when T is K | IncompatibleContractImplementation_Kd: Self is C2 when T is K | IncompatibleContractImplementation_Kd: Self is K")]
    public void AConformanceRestsOnItsConditionsFailedConformanceInEveryOrder(string form, string result, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(
            form,
            ConditionFails.Replace("MEMBER", result.Length == 0 ? string.Empty : $"        public func n<U>(self: ref/Self, u: ref/U) -> {result}\n") + CircleMain,
            records);

    // PLAN G3554 (SPEC 15.4.3, 8.5.5): the default of a result is the one that the value of an input gives, though D's X, which the input holds, is
    // inferred, and a written meet names it (two-inputs-meet-i): of a function, of a Function Type written as an input, a result or a Property, for each layer and slot, a named input's too. A
    // borrowed receiver lends alone, whatever the other inputs hold, and an input that failed lends nothing.
    [Theory]
    [InlineData("loan", "func c(v: ref/Self.X) -> ref/i32", "public func c(v: ref/Self.X) -> ref/i32 => v", "", "")]
    [InlineData("loan-i", "func c(v: ref/Self.X) -> ref{static}/i32", "public func c(v: ref/Self.X) -> ref/i32 => $abort(\"x\")", "", "IncompatibleContractImplementation_Kd: Self is C2")]
    [InlineData("exclusive", "func c(v: uniq/Self.X) -> uniq/i32", "public func c(v: uniq/Self.X) -> uniq/i32 => $abort(\"x\")", "", "")]
    [InlineData("two-inputs-meet-i", "func c(v: ref/Self.X, w: ref/i32) -> ref{w}/i32", "public func c(v: ref/Self.X, w: ref/i32) -> ref{v and w}/i32 => w", "", "IncompatibleContractImplementation_Kd: Self is C2")]
    [InlineData("named", "func c(v: ref/Self.X) -> ref{v}/i32", "public func c(v: ref/Self.X) -> ref/i32 => v", "", "")]
    [InlineData("receiver", "func c(self: ref/Self, v: ref/Self.X) -> ref/i32", "public func c(self: ref/Self, v: ref/Self.X) -> ref{self}/i32 => $abort(\"x\")", "", "")]
    [InlineData("receiver-i", "func c(self: ref/Self, v: ref/Self.X) -> ref/i32", "public func c(self: ref/Self, v: ref/Self.X) -> ref/i32 => v", "", "UnprovenOriginRelation_Kd: public func c(self: ref/Self, v: ref/Self.X) -> ref/i32 => v")]
    [InlineData("failed-input-i", "func c(v: ref/Nope) -> ref/i32", "public func c(v: ref/Nope) -> ref/i32 => $abort(\"x\")", "", "UnresolvedBinding_Kd: func c(v: ref/Nope) -> ref/i32 | UnresolvedBinding_Kd: public func c(v: ref/Nope) -> ref/i32 => $abort(\"x\")")]
    [InlineData("function-input", "func c(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> i32", "public func c(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> i32\n        let n: i32 = 1\n        let r: ref/i32 = f(n@ref)\n        return r@follow", "", "")]
    [InlineData("function-input-i", "func c(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> i32", "public func c(self: ref/Self, f: (ref/Self.X) -> ref/i32) -> i32\n        let n: i32 = 1\n        let r: ref{static}/i32 = f(n@ref)\n        return r@follow", "", "UnsatisfiedOriginRelation_Kd: let r: ref{static}/i32 = f(n@ref)")]
    [InlineData("function-result-i", "func c(self: ref/Self) -> (ref/Self.X) -> ref{static}/i32", "public func c(self: ref/Self) -> (ref/Self.X) -> ref/i32 => $abort(\"x\")", "", "IncompatibleContractImplementation_Kd: Self is C2")]
    [InlineData("clause", "func c(self: ref/Self, z: ref{origin q}/i32, w: ref{origin p}/i32) -> (ref/Self.X) -> ref/i32\n        q outlives p", "public func c(self: ref/Self, z: ref{origin q}/i32, w: ref{origin p}/i32) -> (ref/Self.X) -> ref/i32\n        q outlives p\n        return $abort(\"x\")", "", "")]
    [InlineData("clause-i", "func c(self: ref/Self, z: ref{origin q}/i32, w: ref{origin p}/i32) -> (ref/Self.X) -> ref{static}/i32\n        q outlives p", "public func c(self: ref/Self, z: ref{origin q}/i32, w: ref{origin p}/i32) -> (ref/Self.X) -> ref/i32\n        q outlives p\n        return $abort(\"x\")", "", "IncompatibleContractImplementation_Kd: Self is C2")]
    [InlineData("slot", "func c(self: ref/Self, f: (ref/Self.X) -> G) -> i32", "public func c(self: ref/Self, f: (ref/Self.X) -> G) -> i32 => 0", "struct G {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n", "")]
    [InlineData("tuple", "func c(self: ref/Self, f: (ref/Self.X) -> (ref/i32, i32)) -> i32", "public func c(self: ref/Self, f: (ref/Self.X) -> (ref/i32, i32)) -> i32 => 0", "", "")]
    [InlineData("nested", "func c(self: ref/Self, f: (ref/i32) -> (ref/Self.X) -> ref/i32) -> i32", "public func c(self: ref/Self, f: (ref/i32) -> (ref/Self.X) -> ref/i32) -> i32 => 0", "", "")]
    [InlineData("property", "property p: ref/((ref/Self.X) -> ref/i32) has get", "public let p: (ref/Self.X) -> ref/i32\n    public init(p: (ref/Self.X) -> ref/i32) => self.p = p@move\n    public func u(self: ref/Self) -> i32\n        let n: i32 = 1\n        let r: ref/i32 = self.p(n@ref)\n        return r@follow", "", "")]
    [InlineData("property-i", "property p: ref/((ref/Self.X) -> ref/i32) has get", "public let p: (ref/Self.X) -> ref/i32\n    public init(p: (ref/Self.X) -> ref/i32) => self.p = p@move\n    public func u(self: ref/Self) -> i32\n        let n: i32 = 1\n        let r: ref{static}/i32 = self.p(n@ref)\n        return r@follow", "", "UnsatisfiedOriginRelation_Kd: let r: ref{static}/i32 = self.p(n@ref)")]
    public void ADefaultIsTheOneThatTheValueOfAnInputGivesInEveryOrder(string form, string required, string written, string more, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, DefaultFrame.Replace("REQUIRED", required).Replace("WRITTEN", written) + more + CircleMain, records);

    // PLAN G3554 (SPEC 8.5.5, 8.6.3, 23.1.2): B's `associate K.Y` is D<B>'s X, whose evidence hangs on B's conformance to K. The clause names the value that is
    // not known yet, which is no failure of it, so K's function and B's are compared with X unknown, and the program has X's limit alone: a loan of a
    // result and of an input, a family's domain. What is wrong whatever X is keeps its own record at K (-i).
    [Theory]
    [InlineData("input", "k(self: ref/Self, v: ref{static}/Self.Y) -> i32", "k(self: ref/Self, v: ref{static}/GIVEN) -> i32", "", "Unsupported_Kd: Self is C")]
    [InlineData("result", "k(self: ref/Self) -> ref/Self.Y", "k(self: ref/Self) -> ref{static}/GIVEN", "", "Unsupported_Kd: Self is C")]
    [InlineData("longer-input", "k(self: ref/Self, v: ref{static}/Self.Y) -> i32", "k(self: ref/Self, v: ref/GIVEN) -> i32", "", "Unsupported_Kd: Self is C")]
    [InlineData("domain", "k(self: ref/Self, w: ref/i32, v: ref{w}/Self.Y, o: Option<i32>) -> i32", "k(self: ref/Self, w: ref/i32, v: ref{w}/GIVEN, o: Option<P<GIVEN>.(Lent<GIVEN>).View{w}>) -> i32", GivenDomain, "Unsupported_Kd: Self is C")]
    [InlineData("shorter-input-i", "k(self: ref/Self, v: ref/Self.Y) -> i32", "k(self: ref/Self, v: ref{static}/GIVEN) -> i32", "", "IncompatibleContractImplementation_Kd: Self is K | Unsupported_Kd: Self is C")]
    [InlineData("other-result-i", "k(self: ref/Self, v: ref{static}/Self.Y) -> i32", "k(self: ref/Self, v: ref{static}/GIVEN) -> bool", "", "AssociatedTypeInferenceFailed_Kd: Self is C | IncompatibleContractImplementation_Kd: Self is K")]
    public void AValueThatAClauseNamesIsNoFailureOfItInAnyOrder(string form, string required, string written, string more, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(
            form,
            ("contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\nstruct D<T> {origin a}\n    T is B{a}\n    Self is C\n    Self is C2 when T is K\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\n" +
                $"struct B {{origin a}}\n    Self is K\n    associate K.Y is GIVEN\n    public let r: ref{{a}}/i32\n    public init(r: ref{{a}}/i32) => self.r = r\n    public func {written} => $abort(\"x\")\ncontract K\n    associate Y\n    func {required}\n" + more + CircleMain).Replace("GIVEN", GivenX),
            records);

    // PLAN G3554 (SPEC 15.4.3, 8.5.5, 23.1.2): an input whose value failed lends nothing, as any other failed input, so the default beside it is given and the
    // value's record is the only one: no source, a missing implementation, two that differ (a record at each conformance); a function's, a caller's and a local's Function
    // Type. A clause that names such an input reads the layer that is written there (PLAN G4244), so its records are those without the Name (its call's is dev's, asserted under rule W (2)). A value
    // that an heir reads is no failed one: its default is the input's. An input that holds a value at a limit beside the failed one still waits (beside-limit): a
    // result that is wrong whatever the value is keeps its record (-i), and what lends nothing whatever the value is has none (-owned).
    [Theory]
    [InlineData("none", "struct D\n    Self is C\n", "func h(n: ref/i32, v: D.(C).X) -> ref/i32 => n\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("missing", "struct D\n    Self is C2\n", "func h(n: ref/i32, v: D.(C).X) -> ref/i32 => n\n", "MissingContractImplementation_Kd: Self is C2")]
    [InlineData("conflict", "struct D\n    Self is C2\n    Self is C3\n    public func b(self: ref/Self) -> i32 => 0\n    public func c(self: ref/Self) -> i64 => 0\n", "func h(n: ref/i32, v: D.(C).X) -> ref/i32 => n\n", "AssociatedTypeInferenceFailed_Kd: Self is C2 | AssociatedTypeInferenceFailed_Kd: Self is C3")]
    [InlineData("loan", "struct D\n    Self is C\n", "func h(n: ref/i32, v: ref/D.(C).X) -> ref/i32 => n\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("caller", "struct D\n    Self is C\n", "func h(n: ref/i32, v: ref/D.(C).X) -> ref/i32 => $abort(\"x\")\nfunc r(n: ref/i32, v: ref/D.(C).X) -> ref/i32\n    let z: ref/i32 = h(n, v)\n    return n\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("local", "struct D\n    Self is C\n", "func r() -> i32\n    let f: (Option<D.(C).X>) -> ref/i32 = func (v) -> ref/i32 => $abort(\"x\")\n    return 0\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("clause", "struct D\n    Self is C\n", "func h<F, U>(f: F, v: ref/D.(C).X) -> U\n    F is Callable<(ref{v}/D.(C).X) -> U>\n    return f(v)\n", "AssociatedTypeInferenceFailed_Kd: Self is C | NotCallable_Kd: return f(v)")]
    [InlineData("heir", "open struct D\n    Self is C2\n    public func b(self: ref/Self) -> i32 => 0\nstruct E: D\n", "func h(v: ref/E.(C).X) -> ref/i32 => v\nfunc r(n: ref/i32) -> ref{n}/i32 => h(n)\n", "")]
    [InlineData("heir-i", "open struct D\n    Self is C2\n    public func b(self: ref/Self) -> i32 => 0\nstruct E: D\n", "func h(v: ref/E.(C).X) -> ref/i32 => v\nfunc r(n: ref/i32) -> ref{static}/i32 => h(n)\n", "UnprovenOriginRelation_Kd: func r(n: ref/i32) -> ref{static}/i32 => h(n)")]
    [InlineData("beside-limit", "struct D\n    Self is C\nstruct E<T>\n    T is B\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is Copy\n", "contract K\n    func k(v: ref/(D.(C).X, E<B>.(C).X)) -> ref/i32\nstruct V\n    Self is K\n    public func k(v: ref/(D.(C).X, E<B>.(C).X)) -> ref/i32 => $abort(\"x\")\n", "AssociatedTypeInferenceFailed_Kd: Self is C | Unsupported_Kd: Self is C")]
    [InlineData("beside-limit-i", "struct D\n    Self is C\nstruct E<T>\n    T is B\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is Copy\n", "contract K\n    func k(v: ref/(D.(C).X, E<B>.(C).X)) -> ref{static}/i32\nstruct V\n    Self is K\n    public func k(v: ref/(D.(C).X, E<B>.(C).X)) -> ref/i32 => $abort(\"x\")\n", "AssociatedTypeInferenceFailed_Kd: Self is C | UnprovenConstraint_Kd: Self is K | Unsupported_Kd: Self is C")]
    [InlineData("beside-limit-owned", "struct D\n    Self is C\nstruct E<T>\n    T is B\n    Self is C\n    Self is C2 when T is Copy\n        public func b(self: ref/Self) -> i32 => $abort(\"x\")\nstruct B\n    Self is Copy\n", "contract K\n    func k(f: (Option<(D.(C).X, E<B>.(C).X)>) -> ref{static}/i32) -> i32\nstruct V\n    Self is K\n    public func k(f: (Option<(D.(C).X, E<B>.(C).X)>) -> ref/i32) -> i32 => $abort(\"x\")\n", "AssociatedTypeInferenceFailed_Kd: Self is C | Unsupported_Kd: Self is C")]
    [InlineData("beside-given", "struct D\n    Self is C\nstruct E\n    Self is C\n    associate C.X is i32\n", "contract K\n    func k(v: ref/(D.(C).X, E.(C).X)) -> ref{static}/i32\nstruct V\n    Self is K\n    public func k(v: ref/(D.(C).X, E.(C).X)) -> ref/i32 => $abort(\"x\")\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    public void AnInputWhoseValueFailedLendsNothingInEveryOrder(string form, string value, string reader, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, UnjudgedHead + value + reader + CircleMain, records);

    // PLAN G3554 (SPEC 15.4.3, 8.5.5): a default hangs on the value that an input holds only where that input may lend: `Option<Self.Y>` lends nothing, whatever
    // Y is, so `ref/i32` is `ref{static}/i32` and X's evidence at once. `v: Self.Y` may be a borrow, so its result is no evidence yet, and X has no other.
    [Theory]
    [InlineData("other-head", "Option<Self.Y>", "", "", "")]
    [InlineData("other-head-two", "Option<Self.Y>", "    func e() -> Self.X\n", "    public func e() -> ref{static}/i32 => $abort(\"x\")\n", "")]
    [InlineData("other-head-two-i", "Option<Self.Y>", "    func e() -> Self.X\n", "    public func e() -> i32 => 0\n", "AssociatedTypeInferenceFailed_Kd: Self is C2")]
    [InlineData("value-itself-i", "Self.Y", "", "", "AssociatedTypeInferenceFailed_Kd: Self is C2")]
    public void ADefaultWaitsOnlyForAnInputThatMayLendInEveryOrder(string form, string input, string required, string written, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(
            form,
            $"contract C\n    associate X\n    associate Y\ncontract C2: C\n    func y() -> Self.Y\n    func b(v: {input}) -> Self.X\n{required}struct D\n    Self is C2\n    public func y() -> i32 => 0\n    public func b(v: {input}) -> ref/i32 => $abort(\"x\")\n{written}" + CircleMain,
            records);

    // PLAN G3554 (SPEC 8.3.3 Limits, 23.1.2): D's X is at the implementation's limit (its condition is a nominal capability), so each reader of
    // `D<B>.(C).X` rests on that one record and adds none: a value fit in a body, a Property's Field, requirement and accessors, an associated
    // specification, a base's argument and a base that is the value itself, beside whose clause a second record stays (InvalidTypeFormation_Kd,
    // PLAN G3554). What does not read X is still judged (-i), a loan that is wrong whatever X is too (method-ref-i). With X written (`written`)
    // the program has its own records alone.
    [Theory]
    [InlineData("parameter", "i32", "func r(v: " + LimitX + ") -> i32 => v\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("parameter-i", "i32", "func r(v: " + LimitX + ") -> i32\n    let z: i32 = true\n    return v\n", "TypeMismatch_Kd: let z: i32 = true | Unsupported_Kd: Self is C", "TypeMismatch_Kd: let z: i32 = true")]
    [InlineData("default", "i32", "func h(v: " + LimitX + " = 0) -> i32 => 0\nfunc r() -> i32 => h()\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("result", "i32", "func r() -> " + LimitX + " => 1\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("option", "i32", "func r(v: Option<" + LimitX + ">) -> Option<i32> => v\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("call", "i32", "func need<T>(v: ref/T) -> i32\n    T is i32\n    return 0\nfunc r(v: ref/" + LimitX + ") -> i32 => need<" + LimitX + ">(v)\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("field", "i32", "contract KP\n    property p: i32 has get\nstruct V\n    Self is KP\n    public let p: " + LimitX + "\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("field-i", "i32", "contract KP\n    property p: i32 has get\n    property q: i32 has get\nstruct V\n    Self is KP\n    public let p: " + LimitX + "\n    public let q: string\n", "IncompatibleContractImplementation_Kd: Self is KP | Unsupported_Kd: Self is C", "IncompatibleContractImplementation_Kd: Self is KP")]
    [InlineData("field-set", "i32", "contract KP\n    property p: i32 has get, set\nstruct V\n    Self is KP\n    public var p: " + LimitX + "\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("requirement", "i32", "contract KP\n    property p: " + LimitX + " has get\nstruct V\n    Self is KP\n    public let p: i32\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("requirement-i", "i32", "contract KP\n    property p: " + LimitX + " has get\n    func q(self: ref/Self) -> i32\nstruct V\n    Self is KP\n    public let p: i32\n", "MissingContractImplementation_Kd: Self is KP | Unsupported_Kd: Self is C", "MissingContractImplementation_Kd: Self is KP")]
    [InlineData("requirement-set", "i32", "contract KP\n    property p: " + LimitX + " has get, set\nstruct V\n    Self is KP\n    public var p: i32\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("computed", "i32", "contract KP\n    property p: i32 has get\nstruct V\n    Self is KP\n    public computed p: " + LimitX + "\n        get() => 0\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("accessor", "i32", "struct V\n    public computed p: " + LimitX + "\n        get() => 0\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("accessor-i", "i32", "struct V\n    public computed p: " + LimitX + "\n        get()\n            let z: i32 = true\n            return 0\n", "TypeMismatch_Kd: let z: i32 = true | Unsupported_Kd: Self is C", "TypeMismatch_Kd: let z: i32 = true")]
    [InlineData("accessor-required", "i32", "contract KP\n    property p: " + LimitX + "\n        get()\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("accessor-required-set", "i32", "contract KP\n    property p: " + LimitX + "\n        get()\n        set(value: i32)\nstruct V\n    Self is KP\n    public var p: i32\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("accessor-required-i", "i32", "contract KP\n    property p: " + LimitX + "\n        get()\n    func q(self: ref/Self) -> i32\nstruct V\n    Self is KP\n    public let p: i32\n", "MissingContractImplementation_Kd: Self is KP | Unsupported_Kd: Self is C", "MissingContractImplementation_Kd: Self is KP")]
    [InlineData("method-ref", "i32", "contract KP\n    func p(self: ref/Self) -> ref/" + LimitX + "\nstruct V\n    Self is KP\n    public func p(self: ref/Self) -> ref/" + LimitX + " => $abort(\"x\")\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("method-ref-required", "i32", "contract KP\n    func p(self: ref/Self) -> ref/" + LimitX + "\nstruct V\n    Self is KP\n    public func p(self: ref/Self) -> ref/i32 => $abort(\"x\")\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("method-ref-parts", "i32", "contract KP\n    func p(self: ref/Self, v: Option<uniq{origin a}/" + LimitX + ">) -> (Slice<" + LimitX + ">, ref/i32)\nstruct V\n    Self is KP\n    public func p(self: ref/Self, v: Option<uniq{origin a}/" + LimitX + ">) -> (Slice<" + LimitX + ">, ref/i32) => $abort(\"x\")\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("method-ref-two", "i32", "contract KP\n    func p(self: ref{origin s}/Self, v: ref{origin t}/" + LimitX + ") -> ref{t}/" + LimitX + "\nstruct V\n    Self is KP\n    public func p(self: ref{origin s}/Self, v: ref{origin t}/" + LimitX + ") -> ref{t}/" + LimitX + " => $abort(\"x\")\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("property-ref-static", "i32", "contract KP\n    property p: ref{static}/" + LimitX + " has get, set\nstruct V\n    Self is KP\n    public var p: ref{static}/i32\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("method-ref-i", "i32", "contract KP\n    func p(self: ref/Self) -> ref{static}/" + LimitX + "\nstruct V\n    Self is KP\n    public func p(self: ref/Self) -> ref/" + LimitX + " => $abort(\"x\")\n", "IncompatibleContractImplementation_Kd: Self is KP | Unsupported_Kd: Self is C", "IncompatibleContractImplementation_Kd: Self is KP")]
    [InlineData("method-ref-parts-i", "i32", "contract KP\n    func p(self: ref/Self) -> (ref/" + LimitX + ", ref{static}/i32)\nstruct V\n    Self is KP\n    public func p(self: ref/Self) -> (ref/" + LimitX + ", ref/i32) => $abort(\"x\")\n", "IncompatibleContractImplementation_Kd: Self is KP | Unsupported_Kd: Self is C", "IncompatibleContractImplementation_Kd: Self is KP")]
    [InlineData("specified", "i32", "contract KV\n    associate Y is Copy\nstruct V\n    Self is KV\n    associate KV.Y is Option<" + LimitX + ">\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("specified-i", "i32", "contract KV\n    associate Y is Copy\n    associate Z\nstruct V\n    Self is KV\n    associate KV.Y is Option<" + LimitX + ">\n    associate KV.Z is Nope\n", "UnresolvedBinding_Kd: associate KV.Z is Nope | Unsupported_Kd: Self is C", "UnresolvedBinding_Kd: associate KV.Z is Nope")]
    [InlineData("base", "i32", "open struct Bs<T>\n    T is Copy\n    public let t: T\nstruct V: Bs<" + LimitX + ">\n    public let u: i32\nfunc r(v: ref/V) -> i32 => v.t\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("base-i", "i32", "open struct Bs<T>\n    public let t: T\nstruct V: Bs<" + LimitX + ">\n    public let u: i32\nfunc r(v: ref/V) -> i32 => v.nope\n", "UnresolvedBinding_Kd: func r(v: ref/V) -> i32 => v.nope | Unsupported_Kd: Self is C", "UnresolvedBinding_Kd: func r(v: ref/V) -> i32 => v.nope")]
    [InlineData("base-option", "i32", "open struct Bs<T>\n    public let t: T\nstruct V: Bs<Option<" + LimitX + ">>\n    public let u: i32\nfunc r(v: ref/V) -> i32 => v.u\n", "Unsupported_Kd: Self is C", "")]
    [InlineData("base-function", "i32", "open struct Bs<T>\n    public let t: T\n    public func g(self: ref/Self) -> i32 => 0\nstruct V: Bs<" + LimitX + ">\n    public let u: i32\nfunc r(v: ref/V) -> i32 => v.g()\n", "Unsupported_Kd: Self is C", "")]
    public void AReaderOfAValueAtTheLimitAddsNoRecord(string form, string value, string program, string records, string written)
    {
        CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [limit]", LimitHead + LimitTail.Replace("VALUE", value) + program + "public func main() => ()\n", records);
        CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [written]", LimitHead + $"    associate C.X is {value}\n" + LimitTail.Replace("VALUE", value) + program + "public func main() => ()\n", written);
    }

    // SPEC 8.3.3 Limits, 23.1.2, DECISIONS Q13 (PLAN G3725): a call at a parameter whose value rests on the limit has the records it has with
    // the value written, i32, and the limit's, at a circle through Contracts and at a condition's; where the value binds nothing, that is all there is.
    [Theory]
    // A Function Item or a Closure at a Function Type is walked by its signature (SPEC 10.2, 7.7.4), and one that misfits on its own still refuses the candidate.
    [InlineData("item", "func h(v: (VALUE) -> i32) -> i32 => 0\nfunc r() -> i32 => h(g2)\n", "")]
    [InlineData("closure", "func h(v: (VALUE) -> i32) -> i32 => 0\nfunc r() -> i32\n    let c = func (w: i32) => 0\n    return h(c)\n", "")]
    [InlineData("item-arity", "func h(v: (VALUE) -> i32) -> i32 => 0\nfunc r() -> i32 => h(g3)\n", "NoApplicableOverload_Kd: func r() -> i32 => h(g3)")]
    [InlineData("item-result", "func h(v: (VALUE) -> i32) -> i32 => 0\nfunc r() -> i32 => h(g4)\n", "NoApplicableOverload_Kd: func r() -> i32 => h(g4)")]
    [InlineData("closure-arity", "func h(v: (VALUE) -> i32) -> i32 => 0\nfunc r() -> i32\n    let c = func (v: i32, w: i32) => 0\n    return h(c)\n", "NoApplicableOverload_Kd: return h(c)")]
    [InlineData("item-method", "struct O\n    public let u: i32 = 0\n    public func h(self: ref/Self, v: (VALUE) -> i32) -> i32 => 0\nfunc r(o: ref/O) -> i32 => o.h(g2)\n", "")]
    [InlineData("item-constructor", "struct O\n    public init(v: (VALUE) -> i32) => ()\nfunc r() -> O => O.init(g2)\n", "")]
    [InlineData("item-named", "func h(v: (VALUE) -> i32) -> i32 => 0\nfunc r() -> i32 => h(v: g2)\n", "")]
    // An ambiguous call rests where fewer than two of its candidates stand without the limit (SPEC 10.4); two that do stay ambiguous.
    [InlineData("overload-ref", "func h(v: ref/VALUE) -> i32 => 0\nfunc h(v: ref/string) -> i32 => 0\nfunc r(a: ref/string) -> i32 => h(a)\n", "")]
    [InlineData("overload-option", "func h(v: Option<VALUE>) -> i32 => 0\nfunc h(v: Option<string>) -> i32 => 0\nfunc r(a: Option<string>) -> i32 => h(a@move)\n", "")]
    [InlineData("overload-two", "func h(v: ref/VALUE, t: i32) -> i32 => 0\nfunc h<T>(v: ref/string, t: T, a: i32 = 0) -> i32 => 0\nfunc h<T, U>(v: ref/string, t: T, b: Option<U> = .None) -> i32 => 0\nfunc r(a: ref/string) -> i32 => h(a, 0@i32)\n", "AmbiguousBinding_Kd: func r(a: ref/string) -> i32 => h(a, 0@i32)")]
    // The parameter is read as the call forms it (RestedParameter), in a given part and in a used default: it names the callee's T, inferred or the receiver's, or Self.
    [InlineData("given-inferred", "func h<T>(t: ref/T, v: D<T>.(C).X) -> i32\n    T is B\n    return 0\nfunc r(p: ref/B) -> i32 => h(p, 0)\n", "")]
    [InlineData("default-inferred", "func h<T>(t: ref/T, v: D<T>.(C).X = 0) -> i32\n    T is B\n    return 0\nfunc r(p: ref/B) -> i32 => h(p)\n", "")]
    [InlineData("option-inferred", "func h<T>(t: ref/T, v: Option<D<T>.(C).X>) -> i32\n    T is B\n    return 0\nfunc r(p: ref/B) -> i32 => h(p, .None)\n", "")]
    [InlineData("item-inferred", "func h<T>(t: ref/T, v: (D<T>.(C).X) -> i32) -> i32\n    T is B\n    return 0\nfunc r(p: ref/B) -> i32 => h(p, g2)\n", "")]
    [InlineData("item-inferred-arity", "func h<T>(t: ref/T, v: (D<T>.(C).X) -> i32) -> i32\n    T is B\n    return 0\nfunc r(p: ref/B) -> i32 => h(p, g3)\n", "NoApplicableOverload_Kd: func r(p: ref/B) -> i32 => h(p, g3)")]
    [InlineData("default-receiver", "struct P<T>\n    T is B\n    public let u: i32 = 0\n    public func h(self: ref/Self, v: D<T>.(C).X = 0) -> i32 => 0\nfunc r(p: ref/P<B>) -> i32 => p.h()\n", "")]
    [InlineData("default-abstract", "struct P<T>\n    T is B\n    public let u: i32 = 0\n    public func h(self: ref/Self, v: D<T>.(C).X = 0) -> i32 => 0\nfunc r<U>(p: ref/P<U>) -> i32\n    U is B\n    return p.h()\n", "")]
    [InlineData("default-length", "func h<length N, T>(t: ref/T, n: ref/[N of i32], v: [N of D<T>.(C).X] = [N of 0]) -> i32\n    T is B\n    return 0\nfunc r(p: ref/B, n: ref/[2 of i32]) -> i32 => h(p, n)\n", "")]
    // A winner that rests is not solved further: no slot takes a default and no part that waits is completed (each a CheckFaulted_Kd before).
    [InlineData("slot-literal", "func h<T>(t: T, v: D<B>.(C).X) -> i32 => 0\nfunc r() -> i32 => h(0, 0)\n", "")]
    [InlineData("slot-inside", "func h<T>(v: (D<B>.(C).X, T)) -> i32 => 0\nfunc r() -> i32 => h((0, 0))\n", "")]
    [InlineData("slot-result", "func h<T>(f: (D<B>.(C).X) -> T) -> i32 => 0\nfunc r() -> i32 => h(g2)\n", "")]
    [InlineData("slot-length", "func h<length N>(v: [N of D<B>.(C).X]) -> i32 => 0\nfunc r(a: [2 of i32]) -> i32 => h(a)\n", "")]
    [InlineData("slot-nested", "func k<U>(u: U) -> i32 => 0\nfunc h<T>(t: T, v: D<B>.(C).X) -> i32 => 0\nfunc r() -> i32 => k(h(0, 0))\n", "")]
    [InlineData("slot-own", "func h<T>(v: (T, D<T>.(C).X)) -> i32\n    T is B\n    return 0\nfunc r(b: B) -> i32 => h((b@move, 0))\n", "")]
    [InlineData("slot-callable", "func h<F, K>(v: (D<B>.(C).X) -> i32, f: F, k: K) -> i32\n    F is Callable<(i32) -> i32>\n    return 0\nfunc h<F>(v: (D<B>.(C).X) -> i32, f: F, k: i32, a: i32 = 0) -> i32\n    F is Callable<(i32) -> i32>\n    return 0\nfunc r() -> i32 => h(func (w: i32) => 0, func (w: i32) => 0, 0@i32)\n", "")]
    [InlineData("slot-misfit", "func h<T>(t: T, v: D<B>.(C).X) -> Option<T> => .None\nfunc r() -> i32 => h(0, 0)\n", "NoApplicableOverload_Kd: func r() -> i32 => h(0, 0)")]
    public void ACallAtAParameterAtTheLimitAddsNoRecord(string form, string program, string records)
    {
        const string Items = "func g2(v: i32) -> i32 => 0\nfunc g3(v: i32, w: i32) -> i32 => 0\nfunc g4(v: i32) -> string => $abort(\"x\")\n";
        var call = Items + program + "public func main() => ()\n";
        var limited = records.Length == 0 ? "Unsupported_Kd: Self is C" : records + " | Unsupported_Kd: Self is C";
        CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [circle]", CircleInput + call.Replace("VALUE", LimitX), limited);
        CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [limit]", LimitHead + LimitTail.Replace("VALUE", "i32") + call.Replace("VALUE", LimitX), limited);
        CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [written]", LimitHead + "    associate C.X is i32\n" + LimitTail.Replace("VALUE", "i32") + call.Replace("VALUE", LimitX), records);
        CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [failed]", LimitHead + "    associate C.X is Nope\n" + LimitTail.Replace("VALUE", "i32") + call.Replace("VALUE", LimitX), "UnresolvedBinding_Kd: associate C.X is Nope");
    }

    // m-nope-own in two documents (SPEC 8.3.3 Finality): the document read first decides nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueOfAnotherDocumentFollowsItsEvidence(bool reverse)
    {
        var c = CompilationTestHelper.ParseSuccess(reverse ? NopeD : NopeHead + NopeA, "a.kimi");
        c.Kotonoha.AddSource(new("z.kimi", reverse ? NopeHead + NopeA : NopeD));
        c.Bind();
        c.Analyze();
        Assert.Equal("UnprovenConstraint_Kd: Self is C | UnresolvedBinding_Kd: Nope", string.Join(" | ", CompilationTestHelper.PublishedErrors(c).Select(static x => $"{x.Code}: {x.Text}").Order(StringComparer.Ordinal)));
    }

    // The value rows that stay in the orders written: ad-lim takes 0.8 s in each order. O-639 (e) A4-2 (O-652 (a), M's consent): the route's
    // own limit records at T2 and its `y` beside Qi's and Two's (AL x4).
    [Theory]
    [InlineData("AD", "ad-lim", AdLimHead + AdLimQi + AdLimT2 + "public func main() => ()\n", "AnalysisLimit_Kd: struct Qi<P> | AnalysisLimit_Kd: Self is Two | AnalysisLimit_Kd: struct T2<G> | AnalysisLimit_Kd: public func y(self: ref/Self) -> Qi<G>.(Two).Z => $abort(\"unused\")")]
    [InlineData("AD", "ad-lim-ord", AdLimHead + AdLimT2 + AdLimQi + "public func main() => ()\n", "AnalysisLimit_Kd: struct Qi<P> | AnalysisLimit_Kd: Self is Two | AnalysisLimit_Kd: struct T2<G> | AnalysisLimit_Kd: public func y(self: ref/Self) -> Qi<G>.(Two).Z => $abort(\"unused\")")]
    public void AValueFollowsItsEvidenceInTheOrdersWritten(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program, records);

    // O-639 (e) A1c's rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records). agree-cond is
    // the pair of conditional paths that agree (OE-306; PLAN G1897).
    [Theory]
    [InlineData("A1c", "agree-held", AgreeHeld, "AssociatedTypeInferenceFailed_Kd: Self is Kind | ...")]
    [InlineData("A1c", "agree-held-w", AgreeHeldW, "")]
    [InlineData("A1c", "a1c-sib", A1cSib, "")]
    [InlineData("guard", "agree-cond", AgreeCondQ + AgreeCondE + "()\n", "")]
    // O-639 (e) Reach r2.0, r2.1 (the gate list's witnesses, each a CheckFaulted_Kd before Reach): valid, a1b-dec-id-agr (L's X `i32`, so
    // both Y are i32). Invalid: tw-agr-u8 (L's X `u8`: the Y are refuted to agree where the paths meet, 8.9.2); tw-agr-self (L's X is
    // S<L>.(K).Y, the projection the agreement decides, so no fact proves it without assuming it, 8.3.3 Recursion: L's inference fails and
    // what reads it is invalid); reach-b1-miss (`Missing` names nothing, 23.1.2: one record at the name, the agreement over D1's unbound
    // specification derived); reach-b1-fam (D1 omits K.Y, which declares an Origin parameter, 8.5.4: one record at that conformance).
    [InlineData("Reach", "a1b-dec-id-agr", ReachAgrL + "i32" + ReachAgrS, "")]
    [InlineData("Reach", "tw-agr-u8", ReachAgrL + "u8" + ReachAgrS, "IncompatibleContractImplementation_Kd: Self is D1 when A is Marker | IncompatibleContractImplementation_Kd: Self is D2 when A is Describe")]
    [InlineData("Reach", "tw-agr-self", ReachAgrL + "S<L>.(K).Y" + ReachAgrS, "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("Reach", "reach-b1-miss", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract K\n    associate Y\ncontract D1: K\ncontract D2: K\ncontract Marker\ncontract Describe\nstruct S<A>\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n    Self is D1 when A is Marker\n        associate K.Y is Missing\n    Self is D2 when A is Describe\n        associate K.Y is i32\npublic func main() => ()\n", "UnresolvedBinding_Kd: associate K.Y is Missing")]
    [InlineData("Reach", "reach-b1-fam", "contract HasItem\n    associate Item\n    func item(self: ref/Self) -> Self.Item\ncontract K\n    associate Y{origin a}\ncontract D1: K\ncontract D2: K\ncontract Marker\ncontract Describe\nstruct S<A>\n    Self is HasItem\n    public func item(self: ref/Self) -> i32 => 0\n    Self is D1 when A is Marker\n    Self is D2 when A is Describe\n        associate K.Y{_} is i32\npublic func main() => ()\n", "InvalidAssociatedType_Kd: Self is D1 when A is Marker")]
    public void AHeldAgreementGroundsOnlyOnceProven(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [{unit}]", program, records);

    // O-639 (e) A1c (twin a1c-c1, labelled from SPEC before any run): exactly S's two records, one per line; get's
    // premise and its Type rest on S's failed conformance and add none (SPEC 23.1.2). An exclusion reading the rival head's A as get's view's A fails the occurs check and lets D1 ground
    // Option<bool>: a second InvalidConstraint_Kd on the premise's line, the clause-wide Conflict (a false record, DECISIONS Q13).
    [Fact]
    public void ARivalsHeadParametersAreItsOwnAtExclusion()
    {
        CompilationTestHelper.AssertRecordsAtLines("a1c-c1 [A1c]", A1cC1, "IncompatibleContractImplementation_Kd: Self is D1 | IncompatibleContractImplementation_Kd: Self is D2<A> when A is Option<i32>");
        Assert.Equal("2*IncompatibleContractImplementation_Kd", DiagnosticCorpus.RecordProfile(A1cC1, "Application"));
    }
}
