# Unsettled Code

Problems that are left as they are, because the code that shows them is unrealistic and they do no harm: an answer of the compiler
otherwise than [SPEC](SPEC.md), or another problem, such as slowness at a length nobody writes. What "unrealistic" and "harm" mean, and
when a problem is recorded here, is in [AGENTS](../AGENTS.md#agent-rule) (Agent Rule).

- An entry changes no rule: SPEC still says what is right.
- Read this list before a review and before work on a defect. What stands here is not raised again unless harm, or realistic code that goes
  wrong by the same cause, is newly found; the entry then moves to [PLAN](dev/PLAN.md).
- One entry per cause; a further program of that cause joins its entry. A problem stands here or in PLAN, never in both.
- An entry leaves when a change solves it.
- [SETTLED](SETTLED.md) is something else: changes of the language that were deliberately not made. [STATUS](STATUS.md) holds what the
  compiler supports and copies nothing from here.

## Form

An entry is a heading `## UC<n> <what the code is>`, numbered by the Coordinator, with these five points:

- **Program:** the shortest program that shows it, in a `kimi` block. A long or deep one is given by one step and the number of steps.
- **Right by SPEC:** valid or invalid, with the section, and what the compiler should answer; for a problem that is no answer, what is
  wrong.
- **Today:** what the compiler does, with the commit, and the unit where a change caused it.
- **Cause:** the decision that goes wrong and the component that makes it, as far as known.
- **Why it is not fixed:** why no line can say what such a program does (its length, depth or complexity), and what was run without
  finding harm.

## Entries

## UC2 A conformance whose second way asks for a larger Type at every step, over a callable that names an Origin

- **Program:** `growl4-v`, reduced (folder `artifacts/units/rp-g3188/s/lim/growmin-v`):

  ```kimi
  contract Mk
  contract J
  contract J2: J
  contract K1
      associate Na
      Self.Na is J
  contract Has
      associate It
  struct St {origin p}
  struct G1<T, F is Callable<(ref{static}/i32) -> ()>>
      Self is Has
      associate Has.It is P1<G1<T, F>, F>
  struct G2<T, F is Callable<(ref{static}/i32) -> ()>>
      Self is Mk
      Self is Has
      associate Has.It is P2<G2<T, F>, F>
  struct S<U is Has, F>
      Self is J when U is Mk, F is Callable<(ref{static}/i32) -> ()>
      Self is J2 when U.It is K1, F is Callable<(ref{static}/i32) -> ()>
  struct P1<T, F is Callable<(ref{static}/i32) -> ()>>
      Self is K1
      associate K1.Na is S<G2<T, F>, F>
  struct P2<T, F is Callable<(ref{static}/i32) -> ()>>
      Self is K1
      associate K1.Na is S<G1<T, F>, F>
  func need<T is K1>(t: ref/T) => ()
  func k(h: ref/P1<St, (ref{static}/i32) -> ()>)
      need(h)
  public func main() => Console.writeLine("ok")
  ```

- **Right by SPEC:** valid. `G2` is `Mk`, so `S<G2<T, F>, F>` is `J` by its first way, and `P1` is `K1` (8.8.2); `P2` is `K1` by the second way of `S`, because `P1<G1<T, F>, F>` is `K1`. The compiler should accept it.
- **Today:** one `Unsupported_Kd` at the use (`need(h)`, 28:5), since Q-1633 part S (R7-M786); W-719's compiler (5d3defad3) accepted it. With `(ref/i32) -> ()` in place of `(ref{static}/i32) -> ()` it is accepted (`growmin-out-v`). Where one struct of such a circle has a callable over an abstract Type (`F is Callable<(ref/Z) -> ()>`, `Z is i32`), it is refused too (`rewrite/b-q1633s-land/m-conv~p~rp-g3188~atk3~growl3-v~name5`).
- **Also:** two stored programs that were written to take time, `f-repairs/q1719/time/{c256,e256}`: one parameter of a Type 256 wrappers deep (`Wr<Wr<..>>`); at 128 wrappers (`c128`, `e128`) nothing changes.
- **Cause:** `Supply` (`Binding.ConformanceConditions`) reads every condition by which a body behind a use may have a callable, and here these are of ever larger Types: `S<G2<P1<..>>>`, `S<G1<P2<..>>>` and so on. It stops at a Type more than 256 levels high (`SupplyHeight`) or after 32,768 conditions (`SupplyLimit`). Stopping without a record would accept an invalid program whose store stands one level higher.
- **Also:** a finite program of the same cause, `rp-g3188/s/lim/w16`: sixteen structs, each of which states a condition of the next one over two Types, so that 2^16 conditions stand behind one use. W-719's compiler accepts it in 61 s, this one gives the same `Unsupported_Kd` in 77 s; with fifteen (`w15`) both accept it (37 s and 32 s).
- **Why it is not fixed:** no line can say what such a program does: `P1` and `P2` name each other through associated Types, each time over a Type that is larger by one wrapper, and no value of those further Types is ever made. No harm was found: W-719's compiler ends in 4.4 s, this one in 4.8 s (`growl4-v`: 4.2 s and 4.8 s; an empty program: 4.3 s), neither gives an internal error, and the program that W-719's compiler builds prints `ok`, as it should.

## UC3 The former arrow before `self` in a specialization of a free function

- **Program:**

  ```kimi
  func pick<T>(value as self: T) -> i32 => 1
  specialize func pick<i32>(value => self: i32) -> i32 => self
  public func main() => ()
  ```

- **Right by SPEC:** invalid. `=>` is no part of a parameter (SPEC 7.2.1, F.6.3 `ParameterName`), so the compiler should answer with one `MisplacedSyntax_Kd` at the arrow.
- **Today:** that record at 2:33 and a second one, `IncompatibleContractImplementation_Kd` at 2:17 (b4d5ee09c2; caused by Q-1747, S2b 421391c84c).
- **Cause:** `Parser.Functions.TryParseParameter` reads a former arrow before `self` as the plain receiver `self` in every specialization, since the header's form does not say whether its host has a receiver. The external Name `value` is lost, and the specialization no longer matches its original.
- **Why it is not fixed:** nobody can say in a line what a free function names a parameter `self` for, and the spelling is one that the language no longer has. The program is refused with and without the second record; with `as` it is accepted, and a method's specialization (`this => self`) has the arrow's record alone. No harm was found in the 157 labelled programs nor in the reader's 70.

## UC4 A room that asks for each guest and lets those leave who must

- **Program:** a generic function over `Room` hands `each` a callback that collects guests in an `Array` of the function, then changes the room.

  ```kimi
  contract Room
      associate Guest
      func each<F is Callable<uniq, (ref{self}/Guest) -> ()>>(self, visit: uniq/F)
      func leave(self: uniq/Self, guest: ref/Guest)

  func close<R is Room, F is Callable<(ref/R.Guest) -> bool>>(room: uniq/R, mustLeave: ref/F)
      R.Guest is Copy
      let view = room@follow@ref
      var leaving: Array<R.Guest> = []
      var note = func [leaving@uniq, mustLeave] (guest: ref{view}/R.Guest)
          if mustLeave(guest) => leaving.append(guest@follow@copy)
      view.each(note@uniq)
      for guest in leaving => room.leave(guest)

  public func main() => ()
  ```

- **Right by SPEC:** valid (15.6.4, 15.6.5): `view` borrows at a region of the body, and `R.Guest` was chosen by the caller before that region began, so no `Guest` can store the borrow.
- **Today:** `CallActivationConflict_Kd` at `room.leave(guest)`, since Q-1631 (W-724). The body alone was accepted before it. A complete program of it, with a type that is a `Room` and a call of `close`, was refused before it as well
  (`OwnershipDepthLimit_Kd`, PLAN G664). With the room taken by value and given back (`close<R, F>(given: R, mustLeave: ref/F) -> R`) the body is accepted; a complete program of that form is refused as the other one is.
- **Cause:** `MirBorrows.AddBarred` lets a region give an abstract Type nothing only where the region leads to no fixed Origin. The reborrow `room@follow@ref` leads to the Origin of the parameter's own `uniq`, which is fixed, though no
  Constraint relates it with `R.Guest`.
- **Why it is not fixed:** the owner's word (DECISIONS Q87): the code is realistic, and no complete program of it compiles in any case. A finer question about the fixed Origin was tried once (DECISIONS Q76). It refuses a valid program, so no
  run can go wrong by it.

## UC6 A clause that names the longer of two Origins of one call

- **Program:**

  ```kimi
  contract Vs<T>
      func see {origin u, origin w} (self: uniq/Self, v: ref{u}/i32, q: ref{w}/i32, d: Option<ref{u}/ref{w}/i32>)
          T is ref{w}/i32

  func mid<S is Vs<ref{t}/i32>>(m: uniq/Array<i32>, s: uniq/S, t: ref/i32)
      m outlives t
      let e: ref{t}/i32 = m@follow[0]@ref
      s.see(e, t, .None)
      m@follow = [9, 9]

  public func main() => ()
  ```

- **Right by SPEC:** valid (15.6.4): the Type of `d` states that `w` outlives `u`, so a borrow at `u` can not become one at `w`, and `s`, which stores a `ref{w}/i32`, does not keep `v`.
- **Today:** `ComparisonLoanConflict_Kd` at the write to `m`, since Q-1631 (W-724). Without `d`, or with `d` at `w` alone, it is accepted.
- **Cause** (by reading): `Binding.ClausePlaces` lets what comes at one per-call Origin go where a clause leads from another one that a relation of the signature ties to it, whichever of the two outlives the other.
- **Why it is not fixed:** no line says what such a program does: one call takes two borrows of its own, relates them by a third input that is there for its Type alone, and names the longer one in a clause. It refuses a valid program, so no run
  can go wrong by it.

## UC7 A chain of about 60 associated bounds, or bounds that double at each step

- **Program:** (a) one step is `contract G<n><X>` with `associate A is G<n-1><X>`, from `contract G0<X>` with `func put(self: uniq/Self, x: X)`; 60 steps. (b) one step has two bounds, `associate L is G<n-1><Option<X>>` and
  `associate R is G<n-1><Array<X>>`; 10 steps. Behind the last step `G<n>` stands

  ```kimi
  func keep<Z is G<n><ref{v}/i32>>(v: ref/i32) -> ref{v}/i32
      return v

  func use<Z is G<n><ref{t}/i32>>(m: uniq/Array<i32>, t: ref/i32)
      m outlives t
      let e: ref{t}/i32 = m@follow[0]@ref
      let r = keep<Z>(e)
      let n = r@follow
      m@follow = [1, 2]
  ```

- **Right by SPEC:** valid (8.3.2, 15.6.4): `keep` is given no value of `Z` in which `e` could stay, and `r` is last used before the write to `m`.
- **Today:** a located `OwnershipDepthLimit_Kd` at the call `keep<Z>(e)` since Q-1631 (W-724); accepted before it. One step less is accepted.
- **Cause:** the walk of the bounds (`Binding.HandedSignatures`) goes on to the associated Types of each Contract and ends at `TyCtxt.FlowBound`, 1,024 references, which (b) meets; by reading (a) meets the bound of 64 on the height of a Type.
- **Why it is not fixed:** nobody writes 60 Contracts that hang on each other by one associated Type, or 1,024 different references from one bound. The limit is an answer, not a wrong one, and the walk has to end.

## UC8 A pair binder named `move` or `copy`

- **Program:**

  ```kimi
  func f<move/T>(x: ref/(move/T)) -> () => ()
  public func main() => ()
  ```

- **Right by SPEC:** valid. F.3.2: "A contextual keyword is a keyword only in the context listed below and an ordinary Name elsewhere", and `move` and `copy` are listed "Immediately after `@`".
- **Today:** `MisplacedSyntax_Kd` at the `move` of the parameter's Type (dev 3ea96b570).
- **Cause:** `Parser.ParseTypeHead` refuses `move` and `copy` before a `/` in every Type, not only in a target.
- **Why it is not fixed:** a binder of a Semantics is written `s`; one that is called like an operation has no use that a line could name, and another name is always open. The program is refused with a record at the word; no wrong code, internal error or hang was seen (one program run).

## UC9 A variable before two functions of its Name

- **Program:**

```kimi
group G
    public let f: i32 = 1
    public func f(x: i32) -> i32 => 1
    public func f(x: string) -> i32 => 2
public func main() => ()
```

- **Right by SPEC:** invalid (9.1, 9.2: a Name repeats in one scope only as functions of differing Signatures). Both functions collide with the variable, so by 23.1.2 there should be a record at each.
- **Today:** one record, `DuplicateBinding_Kd` at the first function (3:17, related to 2:16); none at the second. Dev's own (W-718, dev 262b619f1), the same on Q-1745's head (W-722).
- **Cause:** a function's search for an earlier declaration of its Name (`Binding.DeclareKept`, Binding.Scopes.cs) ends at the newest member of the function group and does not look behind the group.
- **Why it is not fixed:** nobody writes one Name for a variable and two functions with a purpose; the program is refused at its first collision, and once the Name that the record shows is changed, the second collision is reported or gone. No run was found that accepts such a program (the unit's 93 programs, 9,083 stored ones).

## UC10 A ring whose held states are evaluated again

- **Program:** one step is a requirement `g<i>` of C, its implementation in B, and a struct `E<i>`; from n = 75 steps on.

  ```kimi
  contract C
      associate X
      func g0(self: ref/Self) -> Option<Self.X>
  contract Kind
      associate Tag
      func t(self: ref/Self) -> Self.Tag
      func t2(self: ref/Self) -> Self.Tag
  open struct B
      Self is C
      associate C.X is bool
      public func g0(self: ref/Self) -> Option<E0.(Kind).Tag> => $abort("a")
  open struct D : B
  struct E0
      Self is Kind
      public func t(self: ref/Self) -> D.(C).X => $abort("a")
      public func t2(self: ref/Self) -> bool => $abort("a")
  ()
  ```
- **Right by SPEC:** valid (8.5.5: X and every Tag are bool), and accepted up to 255 steps; from 256 on the state limit refuses it (8.3.3 Limits; the states are n * n + n + 1). Wrong is the time.
- **Today:** the time grows with the cube of n: 50 steps 1.5 s (before Q-1724 0.3 s), 75 4.8 s (0.3), 100 12 s (0.3), 150 53 s (1.2), 165 73 s (1.3), 180 114 s, 200 157 s (single runs beside others). 400 steps, past the state limit, end after 528 s with the limit's record, as before Q-1724 after 9.5 s. The same cause at one result Type that names n values: 2,000 of them 10 s (1.3). Since Q-1724 (7bcfa11a6f); the states are as before.
- **Cause:** `AwaitState` (Binding, associated inference): the evaluation of a held fact names only the first state without an answer that it reads, and is made again from its start when that one is answered. So n values are n evaluations of up to n reads, for each of n holds.
- **Why it is not fixed:** no line can say what a struct does whose 75 methods each name the associated Type of another struct that names its own. It ends. Ordinary code near it does not reach the cause: a visitor with 30, 75 and 150 methods and its heir takes the time it took before (`artifacts/units/q1724/ring/rv/vis`).
- **Second program:** one step is a definition `R<i>` that names R(i+1), the last naming R0; n = 4, 6 and 8 steps (`--associated-inference`, `TwoValueRing`).

  ```kimi
  contract RC
      associate X
      associate Y
      func a(self: ref/Self) -> Self.X
      func b(self: ref/Self) -> Self.X
      func c(self: ref/Self) -> Self.Y
      func d(self: ref/Self) -> Self.Y
  struct R0
      Self is RC
      public func a(self: ref/Self) -> R1.(RC).X => $abort("a")
      public func b(self: ref/Self) -> R1.(RC).Y => $abort("b")
      public func c(self: ref/Self) -> i32 => 0
      public func d(self: ref/Self) -> R1.(RC).X => $abort("d")
  ()
  ```
- **Right by SPEC:** valid (8.5.5: every X and Y is i32), and accepted. Wrong is the time.
- **Today:** a warm Bind takes 1.42, 1.51 and 1.58 times what it took before Q-1724 for 4, 6 and 8 steps (8: 391 to 579 ms; 4: about 1.4 ms more), 1.18 times for 3; for 2 no clear difference. A closed chain of 24 definitions with one value each, which is refused, 1.31 times. Since Q-1724 (W-722; the merge 33b0fe5973 is as before). The states are as before; 8 steps have 41,080, which take 60,061 evaluations now. States and evaluations for 2, 3, 4 and 6 steps: 22 and 31, 99 and 148, 364 and 537, 4,122 and 6,057.
- **Cause:** as above; here an evaluation names every state that its sources wait for at once, so a state is evaluated twice where one of them has no answer yet and once elsewhere.
- **Why it is not fixed:** no line can say what four Types do whose methods return each other's associated Types in a circle and end in `$abort`. It ends, with the same answer, and the evaluations a state stay below 1.5 at every n measured. The nearest that somebody may write, two Types that name each other's, takes nine evaluations more. The repetition can go only with a kept run or with nesting, both rejected in R7-M788.
- **One more** (was PLAN G1909; W-756; also of UC11): beside the ring's `AnalysisLimit_Kd` stand `AmbiguousBinding_Kd` and `InvalidAssociatedType_Kd` of readers of a binding that was answered at the limit (the test `ARingPastTheBoundWithHeldClausesOnTwoTypesHasOneResourceRecord`). The two writers that set `Invalid` before their limit test (`ValidateBoundConformanceAgreement`, `VerifyCollisions`; was G1864) are of the same kind.

## UC11 A ring past the state limit whose definitions have requirements without an associated Type

- **Program:** the text below, then one step for each further definition `C<i>`: C0 without `CW` and `w`, naming C(i+1) and, in `z0` to `z3`, C(i+5), C(i+12), C(i+19) and C(i+26), all modulo n; n = 176 steps (`artifacts/units/q1724/ring/rv/l3/undec-176-4-v`; also `undecrev-`, `undec9-` and `gone-176-4-i`).

  ```kimi
  contract CC
      associate X
      func a(self: ref/Self) -> Self.X
      func b(self: ref/Self) -> Self.X
  contract CW
      associate W
      func w(self: ref/Self) -> Self.W
  contract CZ
      func z0(self: ref/Self) -> i32
      func z1(self: ref/Self) -> i32
      func z2(self: ref/Self) -> i32
      func z3(self: ref/Self) -> i32
  contract Q
      associate X
  contract Q2: Q
      func b(self: ref/Self) -> Self.X
  struct D<T is B>
      Self is Q
      Self is Q2 when T is Copy
          public func b(self: ref/Self) -> i32 => $abort("a")
  struct B
      Self is Copy
  struct C0
      Self is CC
      Self is CZ
      Self is CW
      public func w(self: ref/Self) -> D<B>.(Q).X => $abort("a")
      public func a(self: ref/Self) -> C1.(CC).X => $abort("a")
      public func b(self: ref/Self) -> i32 => $abort("a")
      public func z0(self: ref/Self) -> C5.(CC).X => $abort("a")
      public func z1(self: ref/Self) -> C12.(CC).X => $abort("a")
      public func z2(self: ref/Self) -> C19.(CC).X => $abort("a")
      public func z3(self: ref/Self) -> C26.(CC).X => $abort("a")
  ```
- **Right by SPEC:** `undec`: refused by its limit alone (8.3.3 Limits: the Proven and Error results that the request gave stand). `gone`: `MissingContractImplementation_Kd` five times.
- **Today:** `undec`, `undecrev` and `undec9` have an `AssociatedTypeInferenceFailed_Kd` beside the limit's record; `gone` has it in place of one of the five. Since Q-1724 (7bcfa11a6f); refused before and after.
- **Cause:** `RecordInferenceProblem` and `RecordProblemReads` (Binding, associated inference) ask `GivenUp`, which is true past the limit too, though the definition's run is not made again there.
- **Why it is not fixed:** no line can say what a ring of 176 definitions with these requirements does. Only records of refused programs move.
- **One more:** see UC10's line on the records beside the ring's limit (was PLAN G1909).

## UC12 `IncompatibleContractImplementation_Kd` beside a value at a limit, by the order of the declarations

- **Program:**

  ```kimi
  contract CC
      associate X
      func a0(self: ref/Self) -> Self.X
  contract R1: CC
      func e(self: ref/Self) -> Self.X
  struct B
      Self is Copy
  struct G<U is Copy>
      Self is CC
      public func a0(self: ref/Self) -> U => $abort("a")
  struct C1
      Self is CC
      public func a0(self: ref/Self) -> C1.(CC).X => $abort("a")
  struct C0<T>
      Self is CC
      associate CC.X is i32
      public func a0(self: ref/Self) -> G<C3<B>.(CC).X>.(CC).X => $abort("a")
  struct C3<T is B>
      Self is CC
      Self is R1 when T is Copy
          public func e(self: ref/Self) -> i32 => $abort("a")
      public func a0(self: ref/Self) -> C3<B>.(CC).X => $abort("a")
  public func main() => ()
  ```
- **Right by SPEC:** invalid: C1's X is its own X and nothing else (8.5.5). The record at C0's `a0` should not depend on where C1 stands (23.1.2).
- **Today:** as written, C0's conformance has an `IncompatibleContractImplementation_Kd` beside the records of C1 (`AssociatedTypeInferenceFailed_Kd`) and C3 (`AnalysisLimit_Kd`); with C1 as the last declaration it has none (`artifacts/units/q1724/ring/rv/v1/own-g-bad-x03-i`, `own-g-bad-03x-i`). Dev's own; Q-1724 (95f1acaf7a) moves which programs show it: of 900 cyclic programs in both orders 11 differed before it and 10 after.
- **Cause:** `CompatibleRequirement` and `BindHeader` (Binding, contracts): a comparison that reads a projection over a value at a limit (`G<C3<B>.(CC).X>.(CC).X`) answers Refuted or Error where the header is formed, and rests on the limit where the projection failed while the header was bound.
- **Why it is not fixed:** no line can say what a Type does whose value is its own value. 104 VALID forms were written to make it harmful (52 accepted, 52 at a limit): both compilers agree and none has the record.

## UC13 A result's missing Origin behind an input whose Type rests on a limit

- **Program:**

  ```kimi
  contract C
      associate X
  contract C2: C
      func b(self: ref/Self) -> Self.X
  struct View {origin source}
      public let value: ref{source}/i32
  struct D<T is B>
      Self is C
      Self is C2 when T is K
          public func b(self: ref/Self) -> i32 => $abort("x")
  contract K
      func k(self: ref/Self) -> D<B>.(C).X
  struct B
      Self is K
      public func k(self: ref/Self) -> i32 => $abort("x")
  struct E
      public func z(v: Option<D<B>.(C).X>, w: Option<ref/i32>) -> View => $abort("x")
  public func main() => ()
  ```
- **Right by SPEC:** `w` is not Owned whatever X is, so `View` has no default (15.4.3 rule 4): `MissingOriginBinding_Kd` at `View`, beside the record at D (23.1.2).
- **Today:** D's `Unsupported_Kd` alone; with `w` written before `v` both records are there (`artifacts/units/q1724/ring/e/n1`, `n1rev`). Dev has the same. Since Q-1724 it is so too where E conforms to a Contract whose inference reads `z` (`e/n1L`), which had both before. Where X has failed by an ordinary fault, both records are there in both orders (`e/pf`, `pfL`, `pfP` and their `-rev`).
- **Cause:** by reading, `OwnedWithoutConditionalBorrows` and `JudgeDeferredDefault` (Binding, `Binding.Origins.Annotations.cs`) end at the first input that is not proven Owned and take its cause; an input behind it that is not Owned by itself is not read.
- **Why it is not fixed:** no line can say what a Type does whose value rests on a condition that asks the value. The program is refused either way, and the record comes once the first is mended.

## UC14 A chain of several thousand heirs

- **Program:** one step is an heir `open struct D<i> : D<i+1>`, the last over B; n = 4,000 and 8,000 steps (`artifacts/units/q1724/ring/p/her-4000-v`, `her-8000-v`).

  ```kimi
  contract C
      associate X
      func get(self: ref/Self) -> Self.X
  contract Kind
      associate Tag
      func tag(self: ref/Self) -> Option<Self.Tag>
  open struct B
      Self is C
      associate C.X is Option<bool>
      public func get(self: ref/Self) -> Option<E.(Kind).Tag> => $abort("a")
  open struct D0 : B
  struct E
      Self is Kind
      public func tag(self: ref/Self) -> D0.(C).X => $abort("a")
  ()
  ```
- **Right by SPEC:** valid, and accepted. Wrong is the time and the memory.
- **Today:** 4,000 are accepted in 45 to 64 s; 8,000 were cut by the measure at its limit of 4 GB, on dev W-712 as on 7bcfa11a6f. How they end no run has shown.
- **Cause:** not known; the states are 2n + 1, so it is not the cause of the chain with a clause below (was PLAN G1908).
- **Why it is not fixed:** nobody writes 4,000 levels of inheritance.
- **One more** (was PLAN G1908; W-756): An heir chain whose implementation writes a clause: `AnalysisLimit_Kd` from 362 heirs on, 361 are accepted; the held states grow with the square (R7-M772; `artifacts/units/f-repairs/rows2/conv/p/q1717/o17/val362`). Test rows `cyclic heir chain, clause`, `ACyclicHeirChainPastTheBoundIsOneResourceRecordAtItsLeastHeir`.

## UC15 A long ring of written associated Types

- **Program:** one step is a definition `C<i>` naming C(i+1), the last naming C0; n = 2,000 and 4,000 steps (`artifacts/units/q1724/ring/p/wrt-<n>-i`).

  ```kimi
  contract CC
      associate X
      func a(self: ref/Self) -> Self.X
  struct C0
      Self is CC
      associate X is C1.(CC).X
      public func a(self: ref/Self) -> C1.(CC).X => $abort("a")
  ```
- **Right by SPEC:** invalid (`InvalidAssociatedType_Kd`), as it is answered. Wrong is the time.
- **Today:** 2,000 take 17 to 22 s, 4,000 take 70 to 97 s, about the square of n. 8,000 overflowed the compiler's stack until Q-1724; since then a run was cut after 187 s without an end (by the square about 6 minutes; no run has shown it).
- **Cause:** `ValidateDeclarationProjectionInputs` asks `InputRestsOnLimit` for each projection, and `RestsOnLimit` (Binding) walks every input of the ring again each time.
- **Why it is not fixed:** no line can say what a ring of 2,000 Types without a value does.

## UC16 A ring whose states are spent on requirements that give no value

- **Program:** the ring of UC11 with one requirement `func z0(self: ref/Self) -> i32` and n = 183 definitions.
- **Right by SPEC:** its values take about 50,000 states, under the limit of 65,536 (8.3.3 Limits).
- **Today:** it reaches the limit, for the definition's run evaluates states for `z0` too. No verdict moves by it, only the records of UC11.
- **Cause:** the definition's run (Binding, `CollectRun`) does not pass over the sources that `DiscoverSources` lists for none of its values.
- **Why it is not fixed:** as UC11.

## UC17 A second record at each projection over a value at a limit

- **Program:** one step is a definition `C<i>` naming C(i+1), the last naming C0; n = 100 steps (`artifacts/units/q1724/ring/p/nst-100-v`).

  ```kimi
  contract KK
      associate Y
      func k(self: ref/Self) -> Self.Y
      func l(self: ref/Self) -> Self.Y
  contract CC
      associate X is KK
      func a(self: ref/Self) -> Self.X
  struct C0
      Self is KK
      Self is CC
      public func a(self: ref/Self) -> C1 => $abort("a")
      public func k(self: ref/Self) -> C1.(CC).X.(KK).Y => $abort("a")
      public func l(self: ref/Self) -> i32 => 0
  ```
- **Right by SPEC:** valid; refused by the limit alone (8.3.3 Limits, 23.1.2). `nst-3-v` is accepted.
- **Today:** `nst-100-v` has 100 `UnprovenConstraint_Kd` beside the limit's record. The same before Q-1724.
- **Cause:** at `C<j>.(CC).X.(KK).Y`, where only `associate X is KK` proves that X has a Y, the failed subject of the projection is not read as resting on the limit (Binding, constraint proofs; near PLAN G3938).
- **Why it is not fixed:** no line can say what a ring of 100 definitions does whose Types name each other's Types; the program is refused either way.

## UC18 A row that a callback copies out of a table asked by a borrowed key

- **Program:** a table known by its Contract alone is asked for a row by a borrowed key, a callback copies the row out, then the key is changed and the row is used.

  ```kimi
  contract Rows
      associate Row

  contract Table<K>: Rows
      func find<R>(self: ref/Self, key: K, read: (ref/Self.(Rows).Row) -> R, other: R) -> R

  func copyOut<B is Copy>(value: ref/B) -> B
      return value@follow

  func lookup<T is Table<ref{key}/Array<i32>>>(table: T, key: uniq/Array<i32>, none: T.(Rows).Row) -> T.(Rows).Row
      T.(Rows).Row is Copy
      let hit = table.find(key@follow@ref, copyOut<T.(Rows).Row>, none)
      key@follow = [3]
      return hit

  public func main() => ()
  ```

- **Right by SPEC:** invalid since Q-1631 (15.6.4: where a callable among the inputs takes a value, the body gives it, so the row may hold what came with `key`). By the letter before that sentence it was valid, and complete programs of this
  form compiled and ran rightly (`artifacts/units/f-repairs/percall/spec-rv/q/{s4-find-r,s4-find-k,s4-collect-r,s4-stats-r}`). The compiler follows SPEC here; the entry stands for the use that is lost, not for a wrong answer.
- **Today:** `ComparisonLoanConflict_Kd` at the write to `key`, since Q-1631 (W-724); accepted before it.
- **Cause:** `lookup` is judged by its Contracts alone, and they do not say whether a row is a part of the table or of the key. Two tables stand behind the one `lookup`; with the one whose rows are parts of the key (`q/s4-find-r-i`) it
  was accepted too, and printed memory already freed, in safe code.
- **Why it is not fixed:** the owner's word (O-1348, DECISIONS Q94): the code is realistic, but the good and the bad program have one `lookup`, so both are refused or both accepted. **Way out:** the Contract takes the key at an Origin of each call, `key: ref/Array<i32>` in place of
  `key: K` with a borrow for `K`: the good table is accepted and runs rightly (`percall/s4/out`), the bad one is refused (`percall/s4/out-i`). In the first form a callback that gives a value without an Origin, such as a number, is accepted.

## UC19 A slot whose lifetime is the meet of two that the body leaves open

- **Program:** `mir/g10-o1-idn-inv-slt-v` (under `artifacts/units/f-repairs/q1720/`), its closure (`I` holds a function over its Origin and a value at it, `C` a function alone, `give<T, U>(x: T, y: U) -> T` with `T is U`):

```kimi
let mk = func [] ()
    let s: Option<I{static}> = .Some(I.init(sink))
    var n: Option<I{origin u}> = .None
    let r0 = give(n@move, s@move)
    var b: Option<C{origin v}> = .None
    var m: Option<I{u and v}> = .None
    let r = m@move
    return r@move
```
- **Right by SPEC:** valid (15.8.2, 15.6.5): u is `static` by the clause, v is free, so `u and v` is v, which each caller may choose. The same with `T.(Has).Item is U`, a Contract's argument and a path's condition in place of `T is U` (`g10-o1-{arg,aso,whr}-inv-slt-v`), and `mir/g11-clm-v`, where a call hands the slot on and nothing asks u or v.
- **Today:** UnsatisfiedOriginRelation_Kd where a caller gives a short lifetime (c5578dd81d, Q-1720). dev 109d606111 refuses the five too, for the clause (UnprovenConstraint_Kd). `g11-clm-v` without its clause is accepted by both (`mir/np-clm-a np-clm-b`).
- **Cause:** `Binding.LowersLead` puts a meet operand by operand and takes one that leads to a fixed Origin for the whole; which operand decides the meet it does not ask. For `g11-clm-v`, by reading and not traced: a call's region whose value is a meet is an end.
- **Why it is not fixed:** no line says what a slot declared at the meet of two open lifetimes is for. It refuses only; 16 everyday closures that give a list by a call beside a clause are accepted (`ev4.list`).

## UC20 Four programs of a reader about a function made one with a Closure's own parameter

- **Program:** under `artifacts/units/f-repairs/q1720/`, `rv4/l-par-v` (a slot of a carrier with a function made one with the Closure's own parameter), `rv4/l-bodies-v` (the same from a Closure in a Closure), `rv4/{nn-meet,nn-meet2}-v` (a meet with a fixed Origin asked to be one with a region).
- **Right by SPEC:** valid by their author's labels.
- **Today:** refused, before Q-1720 too; no harm.
- **Cause:** not traced (Binding, the proof of an identity; DECISIONS R7-M789).
- **Why it is not fixed:** they were written to test the compiler; no line says what such a program does.

## UC21 A C struct that holds the former one twice, at two Type arguments

- **Program:** one step is a struct `G<k>` with two Fields of `G<k-1>`; here one step, in the measured program 24
  (`artifacts/units/f-repairs/q1756/rv/p/g-fan-24`).

  ```kimi
  #Layout("C")
  struct G0<T>
      public let v: T

  #Layout("C")
  struct G1<T>
      public let a: G0<[2 of T]>
      public let b: G0<[3 of T]>

  group Native
      #LibraryImport("observer", "observe")
      public func observe(node: ref/G1<i32>) -> i32
  ```
- **Right by SPEC:** valid (22.6). The answer is right, its time is wrong.
- **Today:** with 24 steps `kimi check` takes 251 s; dev 924990821, before Q-1756, took 238 s beside it. 12 steps take no measurable
  time. From 32 steps on the limit of PLAN G4026 ends the walk with the import's `Unsupported_Kd`.
- **Cause:** every path gives `T` another Type, so there are 2^n Types, and the walk judges each (Binding, `CExchangeable`).
- **Why it is not fixed:** no line can say what such a header is for: C has no generic structs. Structs without Type parameters that
  hold one another twice are judged at once.
- **One more** (was PLAN G4026; W-749): Thirty-three C-layout structs, each a Field of the next, behind an import's `ref/`: located `Unsupported_Kd`, 32 are accepted; SPEC 22.6 has no limit. The limit (`CLayoutFieldBound`) also ends this entry's walk, so both go together: judge each declaration once, as `InlineSummary.Parts` does.

## UC23 A condition of a Type that a premise names through a Type parameter

- **Program:**

  ```kimi
  contract Maker
      associate Item
  struct Two {origin a, origin b}
      Self is Maker
      associate Item is Option<ref{b}/ref{a}/i32>
      public init() => ()
  struct Hold<T is Maker>
      public init() => ()
  func run<Q is Maker and Two{a: y, b: b}> {origin b} (k: ref/Hold<Q>, x: uniq/ref{b}/i32, y: ref/i32)
      x@follow = y
  public func main() => ()
  ```
- **Right by SPEC:** valid by the author's reading (.75, no blind word; 8.2.3, 8.6.1, 15.6.1): `Q` and `Two{a: a, b: b}` are one Type, so
  what `Hold<Two{..}>` gives, `a outlives b`, `Hold<Q>` gives too.
- **Today** (dev b69fbed07 and Q-1765 alike): `UnprovenOriginRelation_Kd` at `x@follow = y`; with
  `k: ref/Hold<Two{a: y, b: b}>` in place of the two premises it is accepted.
- **Cause:** what a signature gives by a Type's conformance conditions is read at the Type as written, before the premise makes `Q` that
  Type (Binding, the premises of a declaration). Q-1666's list has not turned it (dev W-761).
- **Why it is not fixed:** no line says why a function would name a Struct with its two Origins by a premise on a Type parameter and not
  write it in the signature; it is a refusal, no harm, and `a outlives b` written out is the way.

## UC25 A region whose only lower end is an exclusive borrow of a raw Place

- **Program:** `f-repairs/q1757/p/y2-meet-u`, one of six stored ones (`y1` to `y6` there):

  ```kimi
  struct C {origin s}
      public let call: (ref{s}/i32) -> i32
      public init(call: (ref{s}/i32) -> i32) => self.call = call@move
  func f(p: raw/i32) -> i32
      var h: Option<C{origin x}> = .None
      unsafe
          let r = (*p)@uniq
          let g: Option<ref{r}/ref{x}/i32> = .None
          let d = func [h@move] (w: ref{r}/i32) -> ref{x}/i32 => w
      return 0
  public func main() => ()
  ```

- **Right by SPEC:** refused. The Origin of a raw Borrow is an inferred region without a candidate (15.6.5), so nothing orders it with another end and x has no candidate either; the relation is unproven. The shared twin (`(*p)@ref`) has been refused since W-612.
- **Today:** one `UnprovenOriginRelation_Kd` at the Closure's result, since Q-1757 (the owner's O-1349); before, the exclusive Borrow counted as a finite end and the six were accepted. Nothing invalid is accepted.
- **Way out:** the Origin written at the Borrow, `let r: uniq{a}/i32 = (*p)@uniq` with an Origin a of the signature; run for all six (`p/y1-below-w` to `p/y6-function-w`, y5's `p/y5-rel-w2`).
- **Cause:** by design; one kind of raw Borrow (R7-M798).
- **Why it is not fixed:** no line can say what such a program does: a Function value is built over a slot that stays empty, only to relate two Origins. The everyday shape beside it, a callback over the raw Borrow that a nested Closure calls, has a way out of one word and stands in DECISIONS R7-M798, Moves.

## UC26 Two parameters that are one Type only by the parts of a Tuple

- **Program:** (`artifacts/units/q1767/rv1/q-par-v`)

  ```kimi
  func f<T is (U, ref{p}/i32) and (V, ref{p}/i32), U is Owned, V>(p: ref/i32, q: ref/i32, b: ref/i32) -> i32
      let w: Option<ref{b}/V> = .None
      return 0
  ```
- **Right by SPEC:** valid by the reviewer's reading of 8.2.3 (the parts of one Tuple are one Type, so V is Owned as U is); the label is not blind.
- **Today** (dev 44cc09a38): `UnprovenOriginRelation_Kd` at `ref{b}/V`.
- **Cause:** the premise graph joins the atoms of projections with their class's key (`AddKeyPremises`), not those of parameters.
- **Why it is not fixed:** no line says what such a program does; the one that names a projection (`V.(Tree).N`) is accepted, and so is one Type parameter written in both places.

## UC27 An identity whose Origins are equal only through another identity

- **Program:** (`artifacts/units/q1767/t/other-i`; the premises that matter)

  ```kimi
  func f<T is P, U is Q, S is ref{p}/i32 and ref{y}/i32>(p: ref/i32, y: ref/T.(P).X.(Q).Z) -> i32
      U.(Q).Z is R<ref{p}/i32>
      y outlives p
      T.(P).X is U
  ```

- **Right by SPEC:** valid by the letter: 8.2.3 forbids an identity to use itself and what depends on it, not another identity. The label is not blind.
- **Today** (dev W-791): `UnprovenConstraint_Kd` at `U.(Q).Z is R<ref{p}/i32>`; in the old form, with both requirements of `S` in the body, at the second of them (dev 44cc09a38).
- **Cause:** an identity's own Origin judgment sets every premise of rule Identity aside, not its own alone.
- **Why it is not fixed:** no line says what the program does; to ask which identity rests on which would need an analysis of dependence that Kimigayo does not have.

## UC28 Associated Types tied to each other so that what covers both orders of their Origins is not read

- **Program:** (1) two Origins that are always equal, in turned order (`artifacts/units/f-repairs/q1760/b/p/law-equal-v`):

  ```kimi
  contract Picker
      associate Out{origin a, origin b}
          a outlives b
          b outlives a
  contract AnyOrder: Picker
      associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}
  public func main() => ()
  ```
  (2) an equivalent that stands in no clause (`b/p/shift-three-v`, `d/rest-cover-v`), and (3) no equivalent, where neither side stands at Origin parameters alone (`d/rest-static-i`):

  ```kimi
  contract Fam
      associate X{origin a, origin b, origin c}
      associate Y{origin a, origin b}
      associate S{origin a}
  contract Shift: Fam
      associate Fam.X{origin o, origin p, _} is Self.(Fam).Y{o, p}
      associate Fam.X{_, origin p, origin q} is Self.(Fam).Y{p, q}
  contract Half: Fam
      associate Fam.S{origin o} is Self.(Fam).Y{o, static}
      associate Fam.S{origin o} is Self.(Fam).Y{static, o}
  public func main() => ()
  ```
- **Right by SPEC** (8.2.3, Equivalents; the author's labels): (1) valid: `o` and `p` are proven equal by the clauses of `Out`. (2) `Shift` is valid: `Y{o, p}` is `Y{p, q}` for every Origin, so `Y{static, static}` is an equivalent. (3) `Half` is an Error: `Y{o, static}` is `Y{static, o}` for every `o`, and nothing covers both.
- **Today** (Q-1760): (1) and (2) have `UnprovenConstraint_Kd` at the Contract, `Half` has none. dev before Q-1760 accepted all three; it refused already the program of (1) with `Out{origin o, _} is ref{o}/i32` and `Out{_, origin p} is ref{p}/i32` in place of the last clause (`b/p/law-equal-elem-v`).
- **Cause:** (1) the Origin clauses of an associated Type are read where a binding or an application is formed (`associate Rows.Cell{origin o, origin p} is ref{p}/ref{o}/i32` with `a outlives b` is accepted), not where two Origins are compared for equality (`Binding.OriginsAgree` at the Contract's scope). (2), (3) `IdentityClasses.Covered` reads the members of the one class, not what follows from them at other Origins; and it asks only where one application stands at Origin parameters alone.
- **Why it is not fixed:** no line says what such a Contract is for: two Origins that are always equal are one Origin (`Out{origin k}`), and an associated Type that is itself at every shifted Origin names none. (1) and (2) only refuse; (3) relates no more than the clause says. No harm.

## UC29 A bound repeated in one Semantics case between two regions that are one in every case

- **Program:** (`artifacts/units/q1744/rv1/m/real-dup2-v`)

  ```kimi
  func nothing {origin s} () -> Option<ref{s}/i32> => .None
  func trade {origin q} (a: uniq/Option<ref{q}/i32>, b: uniq/Option<ref{q}/i32>) -> ()
      return ()
  func f<s/T>(o1: uniq/Option<ref/i32>, o2: uniq/Option<ref/i32>, x: Option<s/T>) -> i32
      s is owner or ref
      var best: Option<ref{origin b}/i32> = nothing()
      var last: Option<ref{origin l}/i32> = nothing()
      trade(best@uniq, last@uniq)
      let seen: Option<s{b}/ref{l}/i32> = .None
      o1@follow = best
      o2@follow = last
      var again = func [best@uniq, last@uniq] () -> () => trade(best, last)
      again()
      return 0
  public func main() => ()
  ```
- **Right by SPEC:** valid (15.3.6, "Positions"; 15.6.5, "one fixed Origin"); the label is the reviewer's, not blind.
- **Today** (since Q-1744; accepted before it): `UnprovenOriginRelation_Kd` at the trade in the Closure.
- **Cause:** `OutlivesVariable.Whole` asks that each bound between the members stands in every case, not that the members are one in every case; `NextOfVariable` (Binding, LocalRegions) reads it.
- **Why it is not fixed:** no line says what the empty `seen` is for; without that line the program is accepted, and so is the ordinary form with two still empty entries that are traded (`rv1/m/real-entry-v`). A refusal, no harm.

## UC30 A Contract in a generic Type whose own Constraint, not the Contract's, makes the Contract's Self one Type

- **Program:** `artifacts/units/f-repairs/q1766/p/enclosing-v`, reduced:

  ```kimi
  contract Scalable
      associate Output is Self
  contract SameOutput<T>: Scalable
      Self.(Scalable).Output is T
  struct Meter
      Self is SameOutput<Meter>
      associate Scalable.Output is Meter
  struct Rod<U is Scalable>
      U.(Scalable).Output is Meter
      public let part: U
      public contract Fits: SameOutput<U>
  ```
- **Right by SPEC:** valid (8.2.3): what `Self is Fits` supplies makes `Self` the parameter `U`; that `U` is `Meter` is `Rod`'s Constraint. What is open is left to the uses of `Fits`.
- **Today:** `InvalidConstraint_Kd` at `Fits` (Q-1766); accepted before it.
- **Cause:** `Binding.JudgeContractSelves` reads `Self` in the Contract's scope, whose identity classes hold the premises around it too.
- **Why it is not fixed:** the program is refused only where `Meter` does not declare `Fits`, and then no Type at all can conform to it, so no line says what `Fits` is for. Where the one Type declares it (`q/enc-declared-v`: a journal over a source of notes, whose `Entry` the Type `Note` declares) or the Constraint around it is not there (`q/enc-plain-v`), the program is accepted. It refuses only; no harm.

## UC31 Fifty Type parameters, each the optional result of a key made of the one before

- **Program** (`artifacts/units/f-repairs/g3983/rv/p/t-quad50-v`; shortened, the chain has 50 lines):

  ```kimi
  contract E<X>
      associate Out
  contract F<X>
      associate Out
  func f<T1, T2 is Option<U.(E<T1>).Out>, T3 is Option<U.(E<T2>).Out>, T4, U>(v: T1) -> ()
      U.(E<T2>).Out is U.(F<T4>).Out
      U.(E<T1>).Out is U.(F<T3>).Out
      // ... the same up to T50, and `U is E<T1>`, `U is F<T1>` for each
      ()
  public func main() => ()
  ```
- **Right by SPEC:** valid (8.3.3, Unbounded Types; the reviewer's label): every expansion has an end.
- **Today** (Q-1758): accepted, but `check` takes about 65 s of CPU time. dev before it took 26 s and refused it (`InvalidAssociatedType_Kd`). With 30 such lines it takes about 6 s more than an empty program, with 10 no measurable time (`f2/q30`, `f2/q10`). With 200 and with 400 (`t-quad200-v`, `t-quad400-v`) neither dev nor Q-1758 came to an end within the run's limit.
- **Cause:** not traced; the time stands in Binding's classes of Type identity (`IdentityClasses`) and grows much faster than the chain.
- **Why it is not fixed:** nobody writes a function with fifty Type parameters that name each other in a row. No harm.

## UC33 A call whose argument reaches a Type past the height limit through a layer

- **Program:** `artifacts/units/g2404/p/rh-call-v`, line 83: a call with an argument whose Type, 64 layers high, holds behind a raw layer a Type of one layer more.
- **Right by SPEC:** valid: the call never reaches that Type as a part.
- **Today:** one `TypeHeightLimit_Kd` at the call; no harm.
- **Cause:** `HeldRun`'s verdict covers every Type reachable from a storage through any layer (Binding, retention at a call; was PLAN G2410).
- **Why it is not fixed:** nobody writes a Type of 64 layers.

## UC34 A premise written twice in two spellings, over a chain of five Contracts

- **Program:** `artifacts/units/q1753/lim/p/both5-ok`; `No<V>` with `associate W`, `associate X` and `Self.(No<V>).W is V`, five Contracts `No_<i><V>: No<V>`, each with `Self.(No<V>).X is No_<i-1><Self.(No<V>).W>`, then

  ```kimi
  contract Pr<A, B>
      associate Y is No_5<A>
      associate Z is No_5<B>
      Self.(Pr<A, B>).Y.(No<A>).X.(No<A>).W is B
  func h<T is Pr<Ka, Kb> and Pr<Ka, Ka>, Ka, Kb>(v: ref/Kb) -> ref/Kb
      return v
  ```

- **Right by SPEC:** valid (8.2.3: the first premise makes Ka and Kb one Type, so the second says the same); a call of `h` is accepted.
- **Today:** `OwnershipDepthLimit_Kd` at the call from five links on; three are accepted (dev b69fbed07, and d44e44683e).
- **Cause:** `Binding.HandedSignatures` walks one Type per `ClassForm`, and two identical projections over `Pr<Ka, Kb>` and `Pr<Ka, Ka>` keep two forms (Binding.TypeIdentity.Keys, invariant 2); the walk doubles at each link and passes `TyCtxt.FlowBound`.
- **Why it is not fixed:** nobody writes one premise twice in two spellings over such a chain; the program is refused, and no wrong value, leak or crash was found (three programs run).

## UC35 Function Types nested in themselves on both sides, ten levels deep and more

- **Programs:** `q1768/s/prem13-v` and `prem16-v` (`X` is `(ref/i32, T, T) -> i32`, applied to itself).
- **Today:** thirteen levels take about 20 s on dev and here (15 to 28 s beside other runs), the start of about 5 s included; sixteen do not end in 120 s on either. The time doubles with each level (`q1768/times9.tsv`).
- **Cause:** the relation of two Function Types relates a part that carries an Origin again at each path to it.
- **Why it is not fixed:** no line says what a callback that takes two callbacks, each taking two more, thirteen levels deep, would do.

## UC36 An implementation with a weaker clause than its requirement, over a reference below a pair layer of owner alone
- **Program:**

```kimi
contract C
    func r<t/Y> {origin c} (self: ref/Self, x: t{c}/ref/i32, w: ref{c}/i32, k: t/Y) -> ref{c}/i32
        t is owner
struct S
    Self is C
    public init() => ()
    public func r<u/Z> {origin c} (self: ref/Self, x: u{c}/ref/i32, w: ref{c}/i32, k: u/Z) -> ref{c}/i32
        u is owner or ref
        return w
public func main() => ()
```

  A second one of the same cause gives the layer back as its result: `x: t{c}/ref{d}/i32` with `{origin c, origin d}` in the header, result `t{c}/ref{d}/i32`; a third names the inner reference alone in the requirement's result (`f-repairs/q1482/p3/impo-in-v`).
- **Right by SPEC:** valid (8.6.3, 13.5.5): the requirement proves the weaker clause, and where `t` is owner the layer is its target in both.
- **Today:** `IncompatibleContractImplementation_Kd` at the conformance. dev 44cc09a38 accepts the first two and refuses the third; Q-1482 refuses all three.
- **Cause:** the comparison of Origins (`Bound`, FunctionTypes) pairs the implementation's Type as written, with its layer, with the requirement's, which has none.
- **Why it is not fixed:** no line says why an implementation would admit `ref` where its requirement admits owner alone and also name the Origin of a reference below that layer. No program is accepted wrongly by it (the refusal is the whole effect); the 12,498 stored programs with a pair layer hold these two.
- **One more** (was PLAN G2965; W-749): The same text as requirement and implementation under `s is owner` alone: `IncompatibleContractImplementation_Kd` 5:5; with `ref` alone or `owner or ref` accepted. PLAN G2962 closes it.

## UC37 A Function Type whose input is a pair layer of owner alone over a reference
- **Program** (`m-conv/p/f-repairs/layer/clo/p/own-named-i`):

```kimi
func st(r: ref{static}/i32) -> i32 => r@follow
func g<z/Y>(k: z/Y) -> i32
    z is owner
    let h: (z/(ref/i32)) -> i32 = st
    return 1
public func main() => ()
```

- **Right by SPEC:** invalid (13.5.5, 15.4.2): `z/(ref/i32)` is `ref/i32`, whose omitted Origin is one for each call, and `st` takes `ref{static}/i32` alone.
- **Today:** Q-1482 accepts it; dev d1e8973ab refuses it for another reason (`TypeMismatch_Kd` 4:35, the layer taken for no reference). Written `(ref/i32) -> i32`, both say `UnprovenOriginContract_Kd` 4:33.
- **Cause:** the omitted Origin is formed below the layer, where it is one fixed Origin of the annotation, before the layer goes; dev accepts `nest-i` and `opt-i` beside it, by the same cause.
- **Why it is not fixed:** no line says why a value's Type would be written through a binder that admits owner alone. No harm was found: a call of `h` with a borrow shorter than the fixed Origin is refused (`own-call-i` `UnsatisfiedOriginRelation_Kd`, `own-ret-i` `UnprovenOriginRelation_Kd`).

## UC38 A Contract whose parent is written with a pair layer of owner alone
- **Program** (`f-repairs/q1482/p26/par-dir-v`; `par-sup-v` with the clause supplied by `P is Only<t/Y>`):

```kimi
contract Part<V>
    func part(self: ref/Self) -> V
contract Sub<w2/Z>: Part<Z>
    w2 is owner or ref
contract D<t/Y>: Sub<t{static}/ref{static}/i32>
    t is owner
func ask<P is D<t/Y>, t/Y>(p: ref/P, k: ref/Y) -> i32
    t is owner
    return p.part()
public func main() => ()
```

- **Right by SPEC:** valid (13.5.5): the parent is `Sub<ref{static}/i32>`, whose parent is `Part<i32>`.
- **Today:** `AmbiguousBinding_Kd` 12:12. dev d1e8973ab accepts it.
- **Cause:** a Contract's parents are bound and flattened (`PrepareContracts`) before any clause, so `Part<ref{static}/i32>` stands beside the `Part<i32>` that the scope of the use reads.
- **Why it is not fixed:** no line says why a parent would be named through a binder that admits owner alone; the parent written without the layer, and one written through a binder that admits more (`p27/par-*`, `parq-*`, `par-op-v`), are accepted. The Contract is a limit since R7-M855 (`Unsupported_Kd` at its declaration, with `AmbiguousBinding_Kd` beside it at the use).
- **A second program** (W-748, was PLAN G4046 (c)): `struct S<t/Y, X>` with `X is Only<t/Y>` (`contract Only<w/Z>`, `w is owner`), `Self is Bag<t{static}/i32>` and `associate Bag<i32>.Item is i64` (`f-repairs/q1482/p38/{sup,whsup}-r`): valid (13.5.5), refused with `InvalidAssociatedType_Kd`. The clause that names the conformance is read before the premise that `X is Only<t/Y>` supplies. No harm; nobody writes the layer there.
- **One more** (was PLAN G1970; W-749): One Contract stated at `s/U` and at `U` under `s is owner`, an implementation that returns each: `IncompatibleContractImplementation_Kd` 11:5. The gate `HasTypeIdentity` counts no binder that admits one Semantics; whoever opens it opens retention's gate in the same change, or `pAb` leaks (`r7-e5/review-same-probes`).

## UC39 Two Origins that are one only because two Types say so together

- **Programs:** `artifacts/units/simp/q1703/half/pub-over-u` and `half-type-i`, `rv/p5/{pf-spec,pk-spec,pk-ovr}-*` and `t18p/ovl-{ain,anest,aproj,ares}-*-i` beside them. A signature names two Types; one states `c outlives d`, the other `d outlives c`, so `c` and `d` are one Origin. One of the two may also be a clause of the function itself and the other the need of a projection's subject: `artifacts/units/f-repairs/q1716/p/simp/q1703/devfaults/spec-pjown-v` and `t18p/over-pjown-{first,late}-v` beside it, where `go` states `d outlives c` and takes a `Pj{u: c, v: d}.(Src).Item`, whose subject states `c outlives d`, and the restated header writes `Iv{c}` for `Iv{d}`.
- **Right by SPEC (8.13.2, 15.6.1):** a restated header (an override, a specialization) may write either name; an overload that a negative Constraint on such an Origin excludes is no candidate.
- **Today:** the header with the other name is `UnprovenOriginContract_Kd` (55 programs), the overload is called (9 programs). No harm: every program that would carry a borrow out this way is refused (about 600 programs run, natives at O0 and O2).
- **Cause:** what the Types of a signature publish is not made an equality of its Origins, or only by the spelling (was PLAN G3904 and G3892's `spec-pjown-v`).
- **Why it is not fixed:** whoever wants one lifetime writes one name. Way out in every case: the original's own name, or no name.

## UC44 An identity over two Origins that stand in some Semantics cases of a pair only
- **Program** (`artifacts/units/f-repairs/q1720/mir/g5-cas-in-v`; also `cs/{id-both,id-ref}-v`):

```kimi
struct D<T>
    public let call: (T) -> i32
    public init(call: (T) -> i32) => self.call = call@move
func give<T is U, U>(x: T, y: U) -> T
    return y@move
func f<s/T> {origin m} (v: s{m}/i32, t: s/T) -> i32
    s is owner or ref
    let mk = func [] ()
        var n: Option<D<s{origin u}/i32>> = .None
        let k: Option<D<s{m}/i32>> = .Some(D.init(func [] (x: s{m}/i32) -> i32 => 1))
        return give(n@move, k@move)
    match mk()
        .Some(let c) => return c.call(v@move)
        .None => return 0
public func main()
    let a: Array<i32> = [343, 7]
    Console.writeLine("\(f(a[0]@ref, a[1]@ref))")
```

- **Right by SPEC:** valid (8.2.3, 15.3.6, 8.15.2): in the case `ref` the two Origins are one region of the body, in the case `owner` there is none.
- **Today:** `UnprovenOriginRelation_Kd` 11:16 and 13:39 (dev 0994abf6df, W-728); `cs/id-*-v` `UnprovenConstraint_Kd` 7:12.
- **Cause:** `PlacesAgree` (Binding.ConformanceConditions.cs) leaves a row for every case, so it leaves none where an end exists in some cases only (`CasedAtCall`).
- **Why it is not fixed:** no line says why a pair's layer is written twice with two lifetimes and then made one by a clause. Three everyday programs over `s/T` were tried and none meets it (`artifacts/units/f-repairs/g4012/p/{15-stack,15-last,15-shelf}`). It refuses only; no program is accepted wrongly by it.

## UC45 Empty locals whose Types alone tie several regions, among them a `let` that no value ever reached

- **Program:** `artifacts/units/repairs/m-class1/s/u-g3185`:

  ```kimi
  struct D {origin s}
      Self is Copy
      public let v: ref{s}/i32
      public init(v: ref{s}/i32) => self.v = v
  func f(p: ref/i32, n: ref/i32) -> i32
      var d: Option<D{origin dd}> = .None
      let a: Option<i32> = .None
      let w: (Option<D{origin m}>, Option<i32>) = (.None, a@move)
      let x: (Option<D{origin xx}>, Option<D{xx}>) = (w.0, d)
      let y: Option<ref{xx}/i32> = .Some(n)
      let z: (Option<D{origin yy}>, Option<D{yy}>) = (d, .Some(D.init(p)))
      let c = func [z] (q: ref{yy}/i32) -> i32 => q@follow
      return c(n)
  public func main() => ()
  ```

  Others: `artifacts/units/m-conv/p/repairs/nocand/words/q4-lowcase-0`, `artifacts/units/m-conv/p/region-solution/t1b/g3071/p/wd-yc-i-s`, `artifacts/units/g2918/p/letmk`, `artifacts/units/repairs/nocand/r3/p/{M4-i-s,L7-i-s}`.
- **Right by SPEC:** invalid (15.3.6, "What a bound gives", "No candidate"): `n outlives yy` is not given. The other way round, valid programs of the same make are refused: `Pd-bm-s`, `m-wj{03,09,14}`, seven of `z1602y*`, and a ring of two such regions (`artifacts/units/repairs/m-class1/s/g3228-ring-v`).
- **Today** (dev W-728): accepted, and the valid ones `UnprovenOriginRelation_Kd`.
- **Cause:** a `let` local's region without a candidate has more than one answer in `Binding.LocalRegions`, by who reads it: the graph of its declaration, another region's candidate, or the record of a relation. The six rows of PLAN are six readers.
- **Why it is not fixed:** each program states relations between regions at which no value stands, so no line says what it does. No harm: a region without a candidate has no lender, and 128 pairs with a real lender (`artifacts/units/repairs/nocand/page.md`, 4) are refused, as is `g3185-ret-i`. Two repairs failed (Q-1674, held 12-27; the last was over +223 lines).
- **Further programs:** `artifacts/units/f-repairs/faults/class1/s/g2900-c-i` (PLAN G2900; with a real text, `g2900-d-i`, refused), `artifacts/units/m-conv/p/g2276/review-b/p/g54-clo-eq-v` (PLAN G3949, first program; with a value, `g3949-a-i`, refused). VALID and refused beside them by the located limit: `artifacts/units/m-conv/p/init-regions/stack-f/words15/p/{b9,b9l,b13,b14}-v` (PLAN G3029).
- **Also** (G3542 `m-conv/p/f155/form/g1`; G3625 `m-conv/p/f155/ask/p/clo`): In a nested function that is called where it stands: accepted, prints the right number (2).

## UC46 A call whose region is bounded by a local that is `.None` and stays so

- **Program:** `artifacts/units/m-conv/p/repairs/nocand/rd/p/ld-cn-ret-i` (92 lines; the step is a `let` without a candidate above the call's region and an inline `.Some(hc@move)` below it); beside it `artifacts/units/m-conv/p/g3240/p/ch-nc-ctlvi-i` (98 lines): `let g = func [vc@move] () => pk(.None, vc@move)`, then `return g@move`.
- **Right by SPEC:** invalid (15.3.6, "What is only checked"; 15.8.2), the authors' labels.
- **Today** (dev W-728): accepted; the twins `ld-cn-cap-v` and `ch-nc-ctlv-i` get `UnprovenOriginRelation_Kd`, the first of them though it is valid.
- **Cause:** Binding's call relations read the empty local's region as the call's bound (G3578), or leave the call's region without a value (G3556).
- **Why it is not fixed:** every callee in them ends in `$abort("none")` and every tied value is empty, so no line says what the call is for. Three forms with a real lender (`g3556-a-i`, `g3556-b-i`, `g3578-a-i`) are refused.
- **Also** (G3777 `openmeet/g3721/n/call-direct-i`): With a `main` that calls it: 7, right; refused with `let e` for `var e`.

## UC47 A borrow of a borrow as an optional parameter that is given `.None`, whose layer alone relates two Origins

- **Program:** `artifacts/units/m-conv/p/region-solution/land2/step-c/f3/w9-layer-i`:

  ```kimi
  struct D {origin s}
      public let v: Option<ref{s}/i32>
      public init(v: Option<ref{s}/i32>) => self.v = v
  func g {origin b0, origin a0} (v0: ref{b0}/i32, v1: Option<ref{b0}/i32>, v2: Option<ref{b0}/ref{a0}/i32>) -> D{a0}
      return $abort("no")
  func f(x0: ref/i32, wu: ref/i32) -> i32
      let z = g(x0, .None, .None)
      let m0: Option<ref{z.s}/i32> = .Some(wu)
      return 0
  public func main() => ()
  ```
- **Right by SPEC:** invalid, .84 (15.6.1): the layer of `v2` asks `a0 outlives b0`, so `z.s` outlives x0, and `wu outlives z.s` is not given.
- **Today** (dev W-728): accepted; the same relation written as a clause is refused.
- **Cause:** no row is formed for the well-formedness of a parameter's borrow layer where the argument is `.None` (Binding, call relations).
- **Why it is not fixed:** the result's Origin is that of an argument which is not there, so the result can hold nothing at it. 54 pairs (`artifacts/units/g3240/route.md`): every invalid one with a real lender is refused.

## UC48 An enum whose clause `static outlives q` says nothing, at a Case construction

- **Program:** `artifacts/units/m-conv/p/repairs/g2905/p/enum-i`:

  ```kimi
  enum E<s/U> {origin q}
      s is owner or ref
      static outlives q
      One(Option<ref{q}/i32>, s{q}/U)
      Two
  func k2<s/T> {origin m} (z: s{m}/i32, r: ref/i32, n: ref{m}/i32) -> ref{r}/i32
      s is owner or ref
      m outlives r
      let t = E<s/i32>.One(.None, z@move)
      let d = func [t@move] (w: ref{t.q and r}/i32) -> ref{r}/i32 => w
      return d(n)
  public func main() => ()
  ```
- **Right by SPEC:** invalid, .86 (15.3.6): `static outlives q` holds for every q and bounds nothing.
- **Today** (dev W-728): accepted.
- **Cause:** `FormOwnClauses` (Binding), which every construction shares, takes the clause as a bound of the call.
- **Why it is not fixed:** nobody writes a clause that every value meets, and without it the program is judged rightly. With a real source (`g3413-a-i`) it is refused.
- **One more** (was PLAN G2847; W-749): The other clause, `a outlives static`, at a Case without payload and a written Type, then asked for Owned: `UnprovenConstraint_Kd` 10:5; without the written Type accepted.

## UC49 A Type written with its Origin left out inside an initializer, and a local of an arm that no value ties

- **Program:** `artifacts/units/repairs/m-class1/p/G3627-armlet-i` (also `armvar-i`; `u-nocall-i` in `artifacts/units/m-conv/p/region-solution/land2/trace-d/rv/`):

  ```kimi
  struct D {origin s}
      public let v: ref{s}/i32
      public init(v: ref{s}/i32) => self.v = v
  func f(x: ref/i32, z: ref/i32) -> i32
      let t = match Option<D>.Some(D.init(x))
          .Some(let p)
              let m = p.v
              let g: Option<ref{m}/i32> = .Some(z)
              yield 0
          .None => 0
      return 0
  public func main() => ()
  ```
- **Right by SPEC:** invalid (15.4.4; O-1263 (A), O-1267 (A)): m's Origin is x's, and `z outlives x` is not given.
- **Today** (dev W-728): accepted; with the Origin named (`arm-named-i`) `UnprovenOriginRelation_Kd`.
- **Cause:** the omitted Origin of `Option<D>`, no Origin of the local's own Type, is read as an open region, and `m` is published without what stands above it (Binding, LocalOrigins).
- **Why it is not fixed:** `g` only states a relation and is never read. Where the value is used (`g3627-a-i`, returned as x's) it is refused, and the everyday forms (`g3627-b-v`, `g3627-c-v`: an arm's value read or returned) are accepted and run rightly.

## UC50 A borrow of a temporary in an arm behind a condition that returns

- **Program:** `artifacts/units/repairs/m-class1/s/u-g3610`:

  ```kimi
  struct Box
      public let n: i32
      public init(n: i32) => self.n = n
      drop => Console.writeLine("d")
  func view(x: ref/Box) -> ref{x}/Box => x
  func pick(c: bool, b: ref/Box) -> i32
      let p = if c => b else if (return 0) => view(Box.init(1)) else => b
      return p.n
  public func main()
      let b = Box.init(9)
      Console.writeLine("\(pick(true, b@ref)) \(pick(false, b@ref))")
  ```
- **Right by SPEC:** invalid, .85 (14.10.3, 3.6): code that no run reaches is checked too, and the temporary ends before `p` is read.
- **Today** (dev W-728): accepted; prints `9 0`, then `d`.
- **Cause:** `MirDataflow.Flows` carries no liveness from a join that runs reach into a block that only the checks reach (R4-M158).
- **Why it is not fixed:** the arm never runs, so no line says what its value is for, and no run can go wrong.

## UC51 A member of a base named through an heir with its Origins written out, where only the heir's header asks a relation

- **Program:** `artifacts/units/repairs/m-class1/s/u-g3784`:

  ```kimi
  open struct Bs {origin a}
      public let v: ref{a}/i32
      public init(v: ref{a}/i32) => self.v = v
      public struct Mb
          public let v: ref{a}/i32
          public init(v: ref{a}/i32) => self.v = v
  struct De {origin d} : Bs{d}
      d outlives static
      public init(v: ref{d}/i32) : base(v) => ()
  func f(x: ref/i32) -> i32
      let k = De{x}.Mb.init(x)
      return k.v@follow
  public func main()
      let near: i32 = 7
      Console.writeLine("\(f(near@ref))")
  ```
- **Right by SPEC:** invalid, .92 to .94 (9.7.1, 9.7.2): `De{x}` asks `x outlives static`, which is not given.
- **Today** (dev W-728): accepted; prints 7. The same path in a parameter's Type, and `De`'s own nested struct, are refused.
- **Cause:** a path's segment that stands before a base clause leaves its own header relation unasked (Binding, path resolution; not traced).
- **Why it is not fixed:** one writes `Bs{x}.Mb`; no line says why the heir is named, whose relation the member cannot use. The base's own relations are asked (`g3784-a-i`, `-b-i`, refused), and the member's body believes only those.

## UC55 A circle of 25 conformances, each with two or more ways that lead on in it

- **Programs:** `artifacts/units/rp-g3188/j709/small/sc/heirs3-{25,30,35}` and, with n ways each, `rp-g3188/rv8/p/cf16-v`.
- **Right by SPEC:** each is decided (8.3.3); no limit is named.
- **Today:** `heirs3-25` takes 10 s before Q-1754 and 25 s with it, `heirs3-30` 57 s and over 120 s, `heirs3-35` over 120 s on both, `cf16-v` over 60 s on both.
- **Cause:** the ways of a circle are read along every path through it.
- **Why it is not fixed:** no line says what 25 Types that each conform by two ways through the next one would do.
- **One more** (was PLAN G3066; W-747): Three Types that name each other through marker bounds, one way of which rests on the first alone, owe one condition too many: `UnprovenOriginRelation_Kd` 68:12, 43:12; VALID .86. Ways out, run: `origin q outlives p` in the caller's head, both arguments at one Origin.

## UC56 An heir that rests on a declared conformance which its own circle refuses

- **Programs:** `artifacts/units/rp-g3188/j709/small/min/{m56o,m56r}-v`.
- **Right by SPEC:** refused, by the one Error of the declared conformance (8.3.3, 8.6.2).
- **Today:** that Error, and `Unsupported_Kd` beside it (since Q-1754).
- **Cause:** the heir waits for a verdict that is withdrawn, and the wait ends as a form without a rule.
- **Why it is not fixed:** generated programs; they are refused rightly, with one record too many.

## UC57 Three uses of an input of a Function Type, of which one alone is owed

- **Programs:** stored programs `159765BB7`, `6DF5278C9`, `76EE6DEB8`, `BD1F4882A`, `D8A3AE1A0`, `FC855A40C`.
- **Right by SPEC:** by a blind word (.70) only the middle use is refused.
- **Today:** all three are refused (dev before Q-1754 too).
- **Cause:** what an input's formation gives is read for the whole signature, not for each use.
- **Why it is not fixed:** no harm, and the programs are refused in any case; no ordinary program of the shape is known.

## UC58 A second record at a declared conformance that holds by one way while another way names a failing one

- **Programs:** `artifacts/units/q1754/ln/x/r-other`: `Rr` lacks a parameter; `Ry is Rum` is reported beside it.
- **Right by SPEC:** one record, at `Rr` (23.1.2).
- **Today:** `IncompatibleContractImplementation_Kd` at both (dev before Q-1754 too).
- **Cause:** the failing way is not told from a way that is not proven when the declared conformance is judged.
- **Why it is not fixed:** the program is refused rightly; the extra record names a real place of the same failure.

## UC42 A call whose callee is told a relation that its body has no use for

- **Program** (`artifacts/units/b-rows/conv/p/g3471/gives/rv3/p/re2-i`, shortened): a call hands on a slot, a value and a Type whose conformance relates the two, and the callee has no Constraint by which it could store:

  ```kimi
  contract P<X, Y>
  contract Q1<X, Y>: P<X, Y>
  contract Q2<X, Y>: P<X, Y>
  struct S {origin a, origin b, origin c, origin d}
      a outlives b
      Self is Q1<ref{b}/i32, ref{a}/i32>
      Self is Q2<ref{d}/i32, ref{c}/i32>
      public init() => ()
  func run<E is P<X, Y>, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()
      return
  func go {origin a, origin z} (e: ref/S{a: a, b: a, c: z, d: z}, m: ref{a}/i32, n: uniq{a}/Array<i32>, w: ref{z}/i32) -> i32
      var x: ref{a}/i32 = m
      run(e, x@uniq, n@follow[0]@ref)
      let r = x
      n@follow = [1, 2, 3, 4]
      return r@follow
  public func main() => ()
  ```

  The same with a stored predicate `(V) -> bool` whose `V` is a view `View<ref{b}/i32>{t}` (`artifacts/units/m-conv/p/rp-stored/v/filter-v`). The first programs of this entry (`artifacts/units/g3920/p/{r18-opaque,s8-opaque,s9-item,r25-eq}-i`) declare an Origin in a local's Function Type, which is refused since HO-D.
- **Right by SPEC:** invalid (15.6.4, "whether or not the body can name them"): `E is P<X, Y>` relates the Types of `x` and `y`, so `x` may hold what came with `n`, and `n` is written before `r` is read for the last time.
- **Today:** accepted (dev W-791, and with HO-D).
- **Cause:** `Binding.SupplyConditions` and `SupplyInput` supply what a callee may store by; these callees are told the relation and cannot use it (DECISIONS R7-M813, R7-M610).
- **Why it is not fixed:** nothing is stored, so each program runs right. No line says what such a program does: a function that is given a slot, a value and a Type that relates the two, and does nothing with them. The wider rule also refuses `AContractThatStoresNothingSuppliesNothing`'s view.
- **Also** (G3638 `re2-i`, `rt3-i`; G3639 `mt2-i`; G3641 `p8-eq-i`; G3689 `jm-orc-i` and three more (`artifacts/units/b-rows/conv/p/g3471/gives/{rv3,rv4,pair}/p/`)): The same with a Constraint `E is P<X, Y>` whose evidence relates the slot and the value: by a second conformance, by a meet, by an equality, under an `or`. With a `main` that calls them: 7, right. **With a requirement that does store, dev refuses the call** (`ComparisonLoanConflict_Kd`: `artifacts/units/b-rows/p/{g3639,g3641}-put-i`).
- **Also** (was PLAN G3640; 12-31): `artifacts/units/g3471/gives/pair/p/pc-own-i`: a requirement of `S<T>`, for `T is Owned` and `T is ref{a}/i32`, stores one argument in the other, and the call is told nothing. Its caller takes a `uniq{a}` with `a outlives static`, and no such borrow exists (SPEC 15.2.3): nobody can call it. INVALID .83 to .88, accepted; its three neighbours are refused.

## UC43 A condition of a Type that rests on the conformance being verified frees its way

- **Program:** `P is D2` must show `V<Bx<P>, Fr{a}, Nm{b}> is M`, whose way `MA` needs `Bx<P> is Kb`, where `Bx<T>` has the Constraint `T is D2`:

  ```kimi
  contract Kz
      associate Wz
  struct Nm {origin a}
      Self is Kz
      associate Kz.Wz is Option<ref{static}/ref{a}/i32>
      public let u: ref{a}/i32
  struct Fr {origin a}
      Self is Kz
      associate Kz.Wz is i32
      public let u: ref{a}/i32
  contract M
  contract MA: M
  contract MB: M
  contract Kb
  contract D2
      associate W0 is M
  struct V<T, A1, U>
      Self is MA when T is Kb, A1 is Kz
      Self is MB when U is Kz
      public let t: Option<(T, A1, U)>
  struct Bx<T is D2>
      Self is Kb
      public let x: Option<T>
  struct P {origin a, origin b}
      Self is D2
      associate D2.W0 is V<Bx<Self>, Fr{a}, Nm{b}>
      public let r: ref{a}/i32
      public let t: ref{b}/i32
  func onlyP<T is D2>(t: Option<T>) -> i32
      return 0
  func none(d: Option<P>) -> i32 => onlyP(d@move)
  ```

  With more functions and in three orders: `artifacts/units/m-conv/p/rp-g3188/d6/p/i1f-{s,o,r}`.
- **Right by SPEC:** `none` is invalid (8.3.3, 8.6.3), `UnprovenOriginRelation_Kd` at the call for `b outlives static`: `Bx<P>`'s Constraint is the conformance being verified, so it is no evidence, only the way `MB` is left, and `P is D2` publishes that relation. Blind label .93 in three orders.
- **Today:** accepted (dev f587e67bd, and Q-1754's f775b979e6).
- **Cause:** the Constraints of an instance are asked by `InstanceFormation`, which does not hold the conformance pending. The mend is known, +9 lines (`artifacts/units/g3920/g3794-a.patch`, on Q-1754's rule); not run there: `ConformanceConditionTest` and compile time.
- **Why it is not fixed:** the program was written to test the compiler, and no ordinary program of this shape was found (a wrapper with a Constraint on `T`, used in `T`'s own associated Type, that reaches one Contract by two ways, one of which needs an Origin condition). No route to harm was found (section 9 of `artifacts/units/g3920/design.md`).

## UC54 A pair binder named `move` or `copy`

- **Program:**

  ```kimi
  func f<move/T>(x: ref/(move/T)) -> () => ()
  public func main() => ()
  ```

- **Right by SPEC:** valid. F.3.2: "A contextual keyword is a keyword only in the context listed below and an ordinary Name elsewhere", and `move` and `copy` are listed "Immediately after `@`".
- **Today:** `MisplacedSyntax_Kd` at the `move` of the parameter's Type (dev f587e67bd too).
- **Cause:** `Parser.ParseTypeHead` refuses `move` and `copy` before a `/` in every Type, not only in a target.
- **Why it is not fixed:** a binder of a Semantics is written `s`; one that is called like an operation has no use that a line could name, and another name is always open. The program is refused with a record at the word; no wrong code, internal error or hang was seen (one program run).

## UC59 A callable that takes a declared Type by value leads between two covariant Origins of it

- **Programs:** `artifacts/units/f-repairs/percall/g4009/p/{by-val,by-tup}` and `rv2/p/ccov` (`F is Siz<Two<E>{u}>`, `size(x: A) -> i32`).
- **Right by SPEC:** valid: 15.6.4 names invariant positions, and `u` is covariant there (a reviewer's reading, not blind).
- **Today:** `ComparisonLoanConflict_Kd` (dev before Q-1779 too).
- **Cause:** a value that is used up is read as one that may write at each Origin of its Type.
- **Why it is not fixed:** a refusal without harm; no line says what a caller has of a callable that uses up a pair and gives a number while its list is written. By `ref` the same is accepted (`p/by-ref`).

## UC60 A Copy premise at one Origin counts at another

- **Programs:** `artifacts/units/f-repairs/percall/g4009/cop/p/nc-cross-i`: the caller states `S.(Scanner).Scan{c} is Copy` and reads a line at `b`.
- **Right by SPEC:** invalid by the letter of 15.6.4 ("proven .. by the premises of the asking body").
- **Today:** accepted (dev before Q-1779 too).
- **Cause:** the premises are read without Origins where `Copy` is asked.
- **Why it is not fixed:** no harm: a Type that is Copy at some Origins holds nothing to write through at any; no line says why a caller would know it of one line alone.

## UC61 A constructor whose slot is shared by a pair layer and a plain borrow, in a body for every admitted Semantics

- **Program:** `artifacts/units/m-conv/p/g1957/g-ctor-i`:

  ```kimi
  struct Go<s2/U> {origin q}
      s2 is owner or ref
      public let a: s2{q}/i32
      public let b: ref{q}/i32
      public init(a: s2{q}/i32, b: ref{q}/i32)
          self.a = a@move
          self.b = b
  func use1(y: ref/i32) -> i32 => 0
  func k<s/T> {origin m} (p: ref/i32, z: s{m}/i32, n: ref/i32) -> i32
      s is owner or ref
      n outlives m
      let t = Go<s/i32>.init(z@move, p)
      let h: (ref{t.q}/i32) -> i32 = use1
      return h(n)
  public func main() => ()
  ```

  Others: `artifacts/units/m-conv/p/rs-f4/review-probes/r-invw2-i` (a call, at its last-resort position), `artifacts/units/m-conv/p/g834/a3/a32/p/red-aptc-v`, `artifacts/units/m-conv/p/f-blind-1221y/b{01..11}`, `artifacts/units/m-conv/p/repairs/g2905/p/{ctor-none-i,ctor-own-i}`.
- **Right by SPEC:** invalid (8.15.2, 15.3.6): where `s` is `owner`, `t.q` is p's Origin alone, and `n outlives p` is not given.
- **Today:** accepted; the same by a function's call is refused since W-644, and a constructor with one case (`ctor-one-i`) too.
- **Cause:** the constructor's own slots have a second writer, `Binding.JoinOwnerClauses`, which gives each case the meet of all cases' bounds (DECISIONS R7-M321).
- **Why it is not fixed:** `h` only states a relation in a body that nobody calls with both Semantics; no line says what it is for. Where the value is used (`n` returned as p's text, `artifacts/units/f-repairs/faults/class1/s/{g1957-a-i,g1957-b-i,g1958-a-i,g3949-b-i}`) it is refused. A design lies in `artifacts/units/g1957/design-r2.md`.

## UC62 Two Origins of a signature related through a `var` that stands as an unused optional argument

- **Program:** `artifacts/units/f-repairs/faults/class1/s/g2265-e-i`:

  ```kimi
  func run {origin v, origin u} (g: (Option<ref{v}/ref{u}/string>) -> i32, o: Option<ref{v}/string>, x: ref{u}/string, y: ref{v}/string) -> ref{v}/string => y
  func k(a: ref/string, b: ref/string, d: ref/string, e: ref/string) -> ref{e}/string
      b outlives e
      d outlives e
      var s = d
      return run(func [] (w: Option<ref{e}/ref{a}/string>) -> i32 => 0, .Some(s), a, b)
  public func main() => ()
  ```

  Others: `artifacts/units/m-conv/p/root-relations/rr1c1/p-er/er-var-x`; over a raw Borrow `artifacts/units/f-repairs/faults/class1/s/g2265-fj-var{ref,uniq}-bp-{fr,fs,er,op}-i`.
- **Right by SPEC:** invalid (15.6.1, "never proven by a chain through a local region of the body"): `a outlives e` has only the chain through `s`.
- **Today:** accepted; with `let s = d` it is valid.
- **Cause:** the proof goes through a call's region whose value names a `var` local's region (Binding, Origin proof).
- **Why it is not fixed:** the callback is never called and its input is an optional borrow of a borrow; no line says what it is for. The eight invalid programs in which a value passes (`g2265-{a,b,c,f,g,h,j,k}-i`) are refused; the eight raw ones print the live value at O0 and O2.

## UC63 A `var` over a borrow of a raw Place, whose Origin three empty locals tie

- **Program:** `artifacts/units/m-conv/p/f-repairs/q1757/p/g2477-fe-u`, the step in `unsafe`:

  ```kimi
  var ra = (*p)@uniq
  let b0: Option<ref{ra and z}/ref{x}/i32> = .None
  let b1: Option<ref{z}/ref{x}/i32> = .None
  let b2: Option<ref{ra and k}/ref{x}/i32> = .None
  let d = func [h@move] (w: ref{z}/i32) -> ref{x}/i32 => w      // var h: Option<C{origin x}> = .None
  ```

  Others: `g2477-fe-{r,z,let-r}` there.
- **Right by SPEC:** invalid (15.6.5: a `var`'s region that no environment captures gives no premise).
- **Today:** accepted.
- **Cause:** a region over a raw Borrow is read as ordered where nothing orders it; not traced.
- **Why it is not fixed:** three empty locals state relations and nothing else. It needs `unsafe`; the natives print the live value at O0 and O2; the forms that leaked are refused (DECISIONS R7-M443, R7-M485).

## UC64 A callback's result that is well-formed only by a local's value, called in another callback

- **Program:** `artifacts/units/f-repairs/faults/class1/s/g2700-b-i`:

  ```kimi
  func mid(q: ref/string, r: ref/string) -> ref{r}/string
      q outlives r
      let h = r
      let u = func [] (x: ref{q}/string) -> Option<ref{h}/ref{q}/string> => .None
      let w = func [u] (x: ref{q}/string) -> i32
          let n = u(x)
          return 0
      return r
  public func main() => ()
  ```

- **Right by SPEC:** invalid (15.6.5): the body of `w` has no premise from h's candidate, so it does not know `q outlives h`.
- **Today:** accepted; without the clause `q outlives r` refused (`g2700-c-i`); with `h` carried by `w` it is valid.
- **Cause:** `DefinitionProves` (Binding.WellFormedPremises.cs) asks at u's own node, where `h` is read as `r`, so no use owes the relation.
- **Why it is not fixed:** the result is an optional borrow of a borrow that is always `.None`. The relation is true wherever the program runs, for it was proven at the definition. The rows' first programs name a local in a named function and are refused since Q-1705.

## UC65 A premise that a Contract's family is `Owned` at `static`, over an empty holder

- **Program:** `artifacts/units/f-repairs/faults/class1/s/u-g2998`:

  ```kimi
  struct Ph<T> {origin a}
      public let x: Option<ref{a}/T>
      public init() => self.x = .None
  func needOwned<T is Owned>(value: T) -> () => ()
  func mk<T> {origin a} (p: Option<ref{a}/T>) -> Ph<T>{a} => Ph<T>.init()
  contract K
      associate View{origin a}
  func f<T is K>(t: T) -> ()
      T.(K).View{static} is Owned
      needOwned(mk<() -> T.(K).View{static}>(.None))
  public func main() => ()
  ```

  Another: `artifacts/units/m-conv/p/g2215r3/review-h4/p/pv-any-s`.
- **Right by SPEC:** invalid (.86, blind; 15.3.6, "No candidate"; an earlier reader was split): the premise says nothing of the holder's own slot.
- **Today:** accepted; without the premise `UnprovenConstraint_Kd` (`u-g2998-b`).
- **Cause:** a slot without a candidate takes `static` from a premise that names the same Function Type (Binding, OriginInference).
- **Why it is not fixed:** the holder holds nothing and its Type argument is a function that nobody has; two readers looked for a run and found none.

## UC66 An Origin that one clause makes equal to `static`, at the slot of an empty local

- **Program:** `artifacts/units/m-conv/p/f-repairs/faults/class1/w/one/k-owner/ks24/rv/old/lett-s-i`:

  ```kimi
  struct D {origin p}
      Self is Copy
      public let v: Option<ref{p}/i32>
      public init(v: Option<ref{p}/i32>) => self.v = v
  func f(q: ref{static}/i32, x: ref/i32) -> i32
      var w: D{origin r} = D.init(.None)
      let h = func [] (k: ref{r}/i32) -> i32 => 0
      let t = q
      let g: (ref{t}/i32) -> i32 = h@move
      let c = func [w] (k: ref{r}/i32) -> Option<ref{static}/i32> => .Some(k)
      return 0
  public func main() => ()
  ```

  Others: `kept-i`, `lett-i` there. Valid and refused by the same cause, `AssociatedTypeInferenceFailed_Kd`: `static-one-v`, `static-ring-v` (`artifacts/units/simp/q1703/p`, old notation; the first was run again, with the same record).
- **Right by SPEC:** invalid (15.2.3, 15.6.1: an Origin proven equal to `static` is read as `static`).
- **Today:** accepted; with `static` written in place of `t` refused.
- **Cause:** the line `x outlives static` is read as a condition and bounds the open slot, where `static` bounds nothing (Binding, Origins).
- **Why it is not fixed:** `w` is empty and never read, and `h`, `g` and `c` are never called; who means `static` writes it. Every caller proves the line, so nothing dead comes in. The owner's word on the form at a conformance clause stands (DECISIONS Q52 (a), Q58).

## UC67 A callback that returns a callback whose input can be nothing but a local of the first

- **Program:** `artifacts/units/f-repairs/faults/class1/s/g3025-c-i`:

  ```kimi
  func run(x: ref/string) -> i32
      let make = func [] ()
          let one = "the local text"
          var b = one@ref
          return func [] (y: ref{b}/string) -> i32 => 7
      let g = make()
      return g(x)
  public func main()
      let t = "the outer text"
      Console.writeLine("\(run(t@ref))")
  ```

  Others: `artifacts/units/m-conv/p/init-regions/stack-f/n1/pa/loc-in-cl-var-{n,o}-s`.
- **Right by SPEC:** invalid (15.8.2): `one` ends with the first callback, and the second one's Type names its Origin.
- **Today:** accepted, prints 7; with `let b` the located limit.
- **Cause:** the region of a `var` in the input of a returned Closure's signature is not taken for one of the body (Binding, LocalRegions).
- **Why it is not fixed:** nobody asks for an argument that cannot be given after the return, and does not read it. Where the input is read or kept (`g3025-a-i`, `g3025-b-i`) it is refused.
- **Also** (G3871 `simplify-nested/step2b/p/i-locc`, `simplify-nested/rs/p/{q4-locv,q4-lock}`; G3593 `b-rows/conv/p/f155/tw/rd/p/{m-plain-no,m-own-no}-i`): With `let` and an `i32` it is accepted as well; run, 0, as computed. Also as a slot of the returned value that only takes in (`Cb0{r}`).

## UC68 A check made in a callback over a local of that callback, handed out

- **Program:** `artifacts/units/f-repairs/faults/class1/s/u-g3833`:

  ```kimi
  struct C {origin s}
      public let put: (ref{s}/i32) -> i32
      public init(put: (ref{s}/i32) -> i32) => self.put = put@move
  func mk(x: ref/i32) -> C{x} => C.init(func [] (y: ref{x}/i32) => 0)
  func run<F is Callable<() -> T>, T>(f: F) -> T
      return f()
  func u(p: ref/i32) -> i32
      let c: C{origin k} = run(func [] ()
          let j: i32 = 2
          return mk(j@ref)
      )
      let d: C{p} = c@move
      return d.put(p)
  public func main() => ()
  ```

  Another: `artifacts/units/m-conv/p/ob/d1/two/lab/n/a-local`. Valid and refused beside it (`UnprovenOriginRelation_Kd`): `a-byref`, `a-byreflet`, `a-byuniq` there.
- **Right by SPEC:** invalid (15.8.2): j's Origin is finite, so `k` is an Origin of its own that is not proven to be reached by `p`.
- **Today:** accepted; the covariant twin `d-local` is refused.
- **Cause:** an Origin that ends with an anonymous function's body still gives a bound to the published result at a contravariant slot (Binding, literals' Origins).
- **Why it is not fixed:** the check ignores what it is given, and it keeps no borrow: only a function's environment could, and that is `Owned`. A check that reads `j` is refused (`g3833-a-i`, `g3833-b-i`).

## UC69 One variable for the results of two calls of a callback, each an empty holder that is invariant in its Origin

- **Program:** `artifacts/units/m-conv/p/f-repairs/harm3/p/h6-oo-i`:

  ```kimi
  struct Inv {origin a}
      public let f: Option<(ref{a}/i32) -> ref{a}/i32>
      public init(z: ref{a}/i32) => self.f = .None
  func mk {origin a} (z: Option<ref{a}/i32>) -> Option<Inv{a}>
      return .None
  func use(m: Option<ref/i32>, n: Option<ref/i32>) -> i32
      let outer = func [] (z: Option<ref/i32>) => mk(z)
      var k = outer(m)
      k = outer(n)
      return 0
  public func main() => ()
  ```

  Another: `artifacts/units/m-conv/p/r7-start/p-d3a/l1-i`.
- **Right by SPEC:** invalid (.82 and .88, blind; 15.3.5, 15.6.4): the variable's Type needs `m` and `n` equal.
- **Today:** accepted; by a named function (`h6-nf-i`) `UnprovenOriginRelation_Kd`.
- **Cause:** a Closure's inferred result is not held to an equality between two calls (Binding, Closures).
- **Why it is not fixed:** the holder is always `.None`. The search for harm with a real slot, a swap, a join and a write after the loan (`artifacts/units/f-repairs/harm3/design.md`, sets s1 to s8 and s14) found every invalid program refused.

## UC70 A conformance to a Contract without members, over two Items of one family at two Origins

- **Program:** `artifacts/units/m-conv/p/ob/n8/rvj10/p/o-t-i`:

  ```kimi
  contract Lend
      associate Item{origin e} is Copy
      func item(self: ref/Self, a: ref/i32) -> Self.Item{a}
  contract Two<X, Y>
  struct D<A is Lend> {origin o, origin q}
      o outlives q
      Self is Two<A.Item{q}, A.Item{o}>
      public let a: A
      public init(a: A) => self.a = a@move
  group G
      public func run<E is Two<X, Y>, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()
          return
  func use<T>(t: ref/T) -> () => ()
  func go<
      A is Lend,
  > {origin z1O, origin z1Q} (d: ref/D<A>{o: z1O, q: z1Q}, l: ref/A, m: ref{z1Q}/i32, n: uniq{z1O}/Array<i32>) -> ()
      var x = l.item(m)
      G.run(d, x@uniq, l.item(n@follow[0]@ref))
      n@follow = [1, 2, 3, 4]
      use(x@ref)
  public func main() => ()
  ```

- **Right by SPEC:** invalid (.85, blind; 15.6.4): `Two<A.Item{q}, A.Item{o}>` relates X and Y, so n's Loan is in `x`.
- **Today:** accepted.
- **Cause:** two Items of one family, met through a conformance, pass no Loan on (Binding, borrow checking).
- **Why it is not fixed:** `Two` has no member, so `run` can do nothing with x and y, and no line says why it is called. With a member that can store the one in the other (`artifacts/units/f-repairs/faults/class1/s/{g3757-a-i,g3757-b-i,g3757-c-i}`) the program is refused.

## UC71 A path that writes out a container's slots, where a Field alone relates them

- **Program:** `artifacts/units/f-repairs/faults/class1/s/u-g3758`:

  ```kimi
  struct Fd {origin c, origin d}
      public let r: ref{d}/ref{c}/i32
      public init(r: ref{d}/ref{c}/i32) => self.r = r
      public group G
          public func n() -> i32 => 0
  func f(x: ref/i32, y: ref/i32) -> i32 => Fd{c: x, d: y}.G.n()
  public func main() => ()
  ```

  Others: `artifacts/units/m-conv/p/ob/n10/rvb2/p/{d11,d12,e03,e12,od12}-i`.
- **Right by SPEC:** invalid (.83 to .85, blind; 15.3.2, 9.7.2): the Field `r` asks `c outlives d`, and `x outlives y` is not given.
- **Today:** accepted; with the relation in a clause of `Fd` refused.
- **Cause:** a path to a member of a container owes the container's clauses, not what its Fields publish (Binding, container references). Beside UC51.
- **Why it is not fixed:** the member does not use the slots, so nobody writes them. A member that uses the relation is refused in its own body (`g3758-a-i`, `g3758-c-i`), so the caller's missing proof can harm nothing.

## UC72 A nested Type named inside its own container without the container's slot

- **Program:** `artifacts/units/m-conv/p/ob/n15/rvb/q/r/y-dev-path`:

  ```kimi
  contract Holds<A>
      func hold(self: ref/Self) -> i32
  struct Mid<U is Holds<ref{m}/i32>> {origin m}
      public let v: ref{m}/i32
      public struct Leaf<V> {origin l}
          public let x: ref{l}/i32
      func mk(z: Mid<U>.Leaf<i32>) -> i32 => 0
  public func main() => ()
  ```

- **Right by SPEC:** invalid (.70, blind; 15.4.2; 9.7.1 and 9.7.2 can be read otherwise): the slot that the path leaves out is a new one, and nothing proves `U is Holds` for it.
- **Today:** accepted; the container's plain name `Mid<U>` there gives `UnprovenConstraint_Kd`.
- **Cause:** a path's omitted slot inside its own container does not owe the container's Constraint (Binding, container references).
- **Why it is not fixed:** one writes `Leaf<i32>` (`artifacts/units/f-repairs/faults/class1/s/u-g3742`, accepted). A body that uses the Constraint at that slot is refused (`g3742-b-i`).

## UC73 A callback's result whose Origin is shorter than the value that a call gave to its local

- **Program:** `artifacts/units/f-repairs/faults/class1/s/u-g3783`:

  ```kimi
  struct Inv {origin s}
      public let f: (ref{s}/string) -> ref{s}/string
      public init(f: (ref{s}/string) -> ref{s}/string) => self.f = f@move
  func mk(a: ref/string) -> Inv{a} => Inv.init(func [] (x) => x)
  func run(a: ref/string, b: ref/string)
      a outlives b
      let make = func [a] () -> Inv{b}
          var c: Inv = mk(a)
          return c@move
      let k = make()
  public func main() => ()
  ```

  Others: `artifacts/units/m-conv/p/ob/n8/b2/dev/E-I-let-i`; the result inferred, `artifacts/units/f-repairs/faults/class1/s/g3796-d-i`.
- **Right by SPEC:** invalid (15.3.6: a relation of the result's destination gives the call no bound): `mk(a)` is an `Inv` at a's Origin, and only `a outlives b` is given.
- **Today:** accepted; in a named function (`u-g3783-b`) `UnprovenOriginRelation_Kd`.
- **Cause:** `OmittedByDestination` (Binding.OriginInference.cs) finds the initializer around the callback, not the one of the local that the call fills (`InitializerForms`).
- **Why it is not fixed:** `mk(a)` could have been made at the shorter Origin, so the value fits it: six programs with a real Place behind the invariant slot (`g3817-a-i`, `-b-i`, `-d-i`, `g3783-a-i`, `g3796-a-i`, `-b-i`) are refused. The everyday form, a list that a callback makes (`g3783-b-q`), is accepted and right, and a repair must keep it.

## UC74 A function handed on behind a borrow, whose result a call may take at any Origin

- **Program:** `artifacts/units/f-repairs/faults/class1/s/g3492-a-i`:

  ```kimi
  func h<X is (uniq/ref{r}/i32) -> ref/i32>(f: ref/X, r: ref/i32) -> ()
      return
  func use<X is (uniq/ref{v}/i32) -> ref/i32>(f: ref/X, v: uniq/i32)
      h<X>(f, v@follow@ref)
      v@follow = 2
  public func main() => ()
  ```

- **Right by SPEC:** invalid by the letter (15.6, 15.6.4: a call of a Function value may give or keep anywhere what it is given).
- **Today:** accepted. The row's own programs (`artifacts/units/m-conv/p/f-repairs/g3285/six/p/ng-c*-i`) are not in today's notation (`CyclicBinding_Kd`).
- **Cause:** a bare Function Type behind `ref` has no positions, so retention sees no way for the Loan (Binding, retention).
- **Why it is not fixed:** `h` takes a function and does not call it, and a function that can store something needs `Callable<uniq, ..>`, where the program is refused (`g3492-b-i`). Six readers found no run.

## UC75 A Type parameter that a Constraint makes equal to a Function Type

- **Program:** `artifacts/units/m-conv/p/f-repairs/refute/hr/p/u-only-fun-i`:

  ```kimi
  func first<X is (i32) -> U, U>(v: ref/X) -> ()
      ()
  func f(g: ref/((i32) -> i32)) -> () => first(g)
  public func main() => ()
  ```

  Others: `u-only-funin-i`, `u-only-funval-i` there.
- **Right by SPEC:** invalid (10.5.2, 10.8): a call signature comes from a common Function Type or from `Callable` alone, so `U` is unbound: `UnboundTypeArgument_Kd`, as with `X is Option<U>` (`u-only-id-i`).
- **Today:** accepted.
- **Cause:** the known call signature of a slot is read through its identities too (Binding, inference).
- **Why it is not fixed:** whoever can write `X is (i32) -> U` writes the parameter `ref/((i32) -> U)` or `X is Callable<(i32) -> U>`. It binds the right Type: `artifacts/units/f-repairs/faults/class1/s/g3481-a-q` prints 8.

## UC76 The first of two values, one wrapped from a literal, one lent

- **Program:** `artifacts/units/f-repairs/faults/class1/s/u-g3744`:

  ```kimi
  func wr<T>(v: T) -> Option<T> => .Some(v@move)
  func lent<T>(v: ref/T) -> ref/T => v
  func fst<T>(a: T, b: T) -> T => a@move
  public func main()
      let x: Option<i32> = wr(6)
      match fst(wr(5), lent(x@ref))
          .Some(let q) => Console.writeLine("\(q)")
          .None => ()
  ```

  Others: `artifacts/units/m-conv/p/k-owner/w697/g3744/{i1,i2,i3,i4}`.
- **Right by SPEC:** invalid (10.8): the two arguments' own Types, `Option<i32>` and a borrow of it, conflict at `T`.
- **Today:** accepted, in both orders, and right at run time (`i3` prints 5, `i4` prints 6); with a typed value in place of the literal `NoApplicableOverload_Kd`, as the row's first programs `r1` to `r4` by now.
- **Cause:** the nested call's Type hangs on a literal and waits, so the other argument binds `T` first (Binding, inference).
- **Why it is not fixed:** nobody asks which of a fresh value and a lent one comes first. A repair would refuse programs that run rightly.

## UC77 Two functions of one Name whose parameters differ by an endless Type alone

- **Program:** `artifacts/units/f-repairs/faults/class1/s/g3352-b-i`:

  ```kimi
  func eo<s/T, X> {origin c} (m: s/T, a: s{c}/ref{c}/X) -> Option<X>
      s is owner or ref
      return .None
  func eo<s/T, X>(m: s/T, a: s/Option<X>) -> i32
      s is owner or ref
      return 2
  public func main() => ()
  ```

- **Right by SPEC:** invalid (.70; 7.4.4, step 2; 7.4.3 does not say whether a failed occurs check proves that two parameters do not overlap).
- **Today:** the pair is accepted; a call of it is `AmbiguousBinding_Kd` (`artifacts/units/m-conv/p/r7-i2rest/g886/rv/gk/{es,es-k}`).
- **Cause:** the check of declaration groups takes the failed occurs check for a proof (Binding, declaration groups).
- **Why it is not fixed:** no call of such a pair is accepted, so nothing runs.

## UC78 Two literals, one of them at a pair layer over the Type that a reference gives

- **Program:** `artifacts/units/f-repairs/faults/class1/s/g3353-b-v`:

  ```kimi
  func pick<s/T, X>(b: X, a: s/X, m: s/T) -> i32
      s is owner or ref
      return 1
  public func main()
      let k: i32 = 5
      let r = k@ref
      Console.writeLine("\(pick(r, 5, 7))")
  ```

- **Right by SPEC:** valid (.88, blind; 10.8): `s` is `owner`, `X` is `ref/i32`.
- **Today:** `NoApplicableOverload_Kd`; with the parameters in the order `m, b, a` (`u-g3353`) accepted.
- **Cause:** `InferLiteral` hands the whole target `ref/i32` to `IsSource` as the literal's Type, so `5` fixes `s` to `ref` (Binding, inference).
- **Why it is not fixed:** no line says what a function does that takes a literal in place of a borrow of the same Type. The way out: `s` or `T` written, or a typed value. G934's repair, if it comes, needs the same Type.

## UC79 Two Constraints that contradict each other only through a deeper fact

- **Program:** `artifacts/units/f-repairs/faults/class1/s/u-g3219-b`:

  ```kimi
  contract H
      associate N
  contract R1: H
      Self.(H).N is i32
  contract R3: H
      Self.(H).N is string
  contract D
      associate X
  contract A1: D
      Self.(D).X is R1
  contract A2: D
      Self.(D).X is R3
  func split<T is A1 and A2>() -> ()
      ()
  public func main() => ()
  ```

  Others: `artifacts/units/m-conv/p/r7-c2c3/p-1224/{above-1,above-2,above-4,forty-1,forty-2,spent-i,spent2-i,split-i}`; at one member of a family `artifacts/units/f-repairs/faults/class1/s/g3624-a-i`. Valid and refused by the same walk: `below-1`, `ret-up-2`, `ret-wide-2` in `p-1224/`.
- **Right by SPEC:** invalid (.91 and above, blind; 8.2.3, 8.3.2): `T.X.N` would be `i32` and `string`.
- **Today:** accepted. `period-23-1`, `period-56-1`, `below-4` and `graph-1` are not in today's notation (`CyclicBinding_Kd`).
- **Cause:** two premises are joined at the facts that they state, not at those that their Contracts give in turn (Binding.ContractSolver; commits 5 and 6 of `artifacts/units/r7-c2c3/design-1224.md`).
- **Why it is not fixed:** no Type meets such Constraints, so nobody can call the function, and no line says what it is for.

## UC80 A condition that asks whether a Type is a part of itself, through an identity

- **Program:** invalid, `artifacts/units/m-conv/p/f-repairs/refute/rv3/p/ph-two-i`:

  ```kimi
  contract Q
      associate B
  contract Mk
  func need<F is not G, G>() -> ()
      ()
  struct H<F is i32 or T, T is U, U>
      public init() => ()
      Self is Mk when F is Option<U>
  public func main() => ()
  ```

  Valid, `ps-mid-v` there: `T is (V, string)`, `F is Option<T>`, a call that asks `F is not V`.
- **Right by SPEC:** 8.2.3, Cycles: a proper part is judged up to the identities that premises give. The first is a condition that never holds beside `F is i32 or T`; the second is proven.
- **Today:** the first is accepted, the second `UnprovenConstraint_Kd` 10:5.
- **Cause:** the parts are asked as they are written (Binding, Constraints).
- **Why it is not fixed:** a Type parameter that is said to be a pair, its Option another, and the question whether the two differ, belong to no program. Nothing can be read through either.

## UC81 A local's Origin named `self` or `value` in an inner block

- **Program:** `artifacts/units/f-repairs/faults/class1/s/u-g3855`:

  ```kimi
  struct V {origin s}
      public let at: ref{s}/i32
      public init(at: ref{s}/i32) => self.at = at
  struct H
      public let n: i32
      public func m(self: ref/Self, r: ref/i32) -> ()
          if true
              let v: V{origin self} = V.init(r)
  public func main() => ()
  ```

  Another: `artifacts/units/f-repairs/faults/class1/s/new-rn-setter-i` (`V{origin value}` in a setter).
- **Right by SPEC:** invalid (.95 and .92, blind; 15.3.4, 9.3): the declaration hides the receiver.
- **Today:** accepted; in the method's own block `DuplicateBinding_Kd`.
- **Cause:** the check of a declared Origin's name looks at its own block (Binding, Origin declarations).
- **Why it is not fixed:** nobody names an Origin `self`; it is a name alone and changes no value.

## UC83 Base clauses that name each other, or a Name that the struct's own body declares

- **Program:** `artifacts/units/m-conv/p/simplify-base/attack/p/c15-proj-mutual`:

  ```kimi
  contract C
      associate Item
  open struct Shell<T>
  struct A : Shell<X.(C).Item>
      Self is C
      associate C.Item is i32
  struct X : Shell<A.(C).Item>
      Self is C
      associate C.Item is i32
  public func main() -> ()
      let x = 1
  ```

  Beside it `n12-doubt-own-first` there (`struct D : N` whose body declares its own `N`) and `attack/z/n1/3/1921` (a Contract as a Qualifier).
- **Right by SPEC:** not settled: invalid (.63) by the sense of 9.5, whose words name only the struct itself and what derives from it; `n12` valid (.70); `1921` valid or not by 9.2 (.60).
- **Today:** `c15` accepted; `n12` `InvalidTypeFormation_Kd`; `1921` `UnresolvedBinding_Kd`.
- **Cause:** SPEC 9.5 names no current container for a struct's own base clause, and 9.2 does not say whether a Contract is a Qualifier.
- **Why it is not fixed:** the two structs take their base's Type argument from each other, or a struct's base has the Name of its own member. The three questions belong to the next revision of 9.5.

## UC53 A meet of two lifetimes that nobody uses

- **Program** (`artifacts/units/repairs/g3630/uc/p1`): `a` is let into the shorter of two lifetimes, w and x. w and y stand at the layer of a pair, so they are there in one case alone; x has no candidate.

```kimi
struct K {origin s, origin t}
    s outlives t
    let v: ref{s}/i32
    let w: ref{t}/i32
func f<s/T, t/U>(p: ref/i32, a: ref/i32, g: ref/i32, h: ref/i32, q: Option<s/T>, r: Option<t/U>) -> i32
    s is owner or ref
    t is owner or ref
    a outlives h
    var k: Option<K{s: origin x, t: g}> = .None
    var cy: Option<s{origin y}/i32> = .None
    var cw: Option<s{origin w}/i32> = .None
    let e1: Option<ref{y}/ref{x}/i32> = .None
    let e2: Option<ref{w}/ref{y}/i32> = .None
    let e4: Option<ref{y}/ref{p}/i32> = .None
    let u: ref{w and x}/i32 = a
    return 0
public func main() => ()
```

- **Right by SPEC:** invalid by 15.6.5, "An operand that is an inferred region with a candidate also gives that candidate as a choice": where `s` is `ref`, w's candidate is y, which leads to p, and x leads to g; neither `a outlives p` nor `a outlives g` is stated. With `s is ref` in place of the two cases dev refuses it at `u` (`UnprovenOriginRelation_Kd`), and accepts it with either clause (run).
- **Today:** accepted since R7-M817 (Q-1786), with HO-D too. Others: `artifacts/units/repairs/g3630/uc/{p2,p3,p4,p5}`; over a cycle of regions in place of pair binders `uc/c2`, which declares an Origin in a local's Function Type and is refused since HO-D; the longer ones: `artifacts/units/q1723/r4/d/{E-chain-i,min-i}`, `artifacts/units/q1723/r4/k/{full,no-e3,no-u2,min,min-ph}-i`.
- **Cause:** `HasCandidateAt` (Binding.LocalRegions.Chains.cs) asks whether the operand has a candidate less widely than the candidate is formed: a bound of it that is a member of a cycle is asked as that member (`Gives`), not as the cycle's variable, whose other member has the bound (`uc/c2`, `E-chain-i`); and it is asked in the least case of a class, as `ValueBinders` does not split by it (`uc/p*`, `min-i`, `k/*`).
- **Why it is not fixed:** no line says what such a program does; no Closure, proof or result takes the region, so no value outlives its owner: with a reader (the return, a Closure, a copy, a freed buffer) each is refused, `artifacts/units/repairs/g3630/harm`.

## UC84 A full circle of Types whose conformances each ask for all the others

- **Program:** `n` Types and `n` Contracts; each Type states `n` ways to its conformance, one for each other Type of the circle:

  ```kimi
  struct F0<T0, T1, T2, T3>
      Self is M0_0 when T0 is K1
      Self is M0_1 when T1 is K2
      Self is M0_2 when T2 is K3
      Self is M0_3 when T3 is Kz
      public let t: Option<(T0, T1, T2, T3)>
  struct P0 {origin a}
      Self is K0
      associate K0.W is F0<P1{a}, P2{a}, P3{a}, Nm{a}>
      public let x: ref{a}/i32
  ```

  and the same for `F1`, `P1` and so on. The whole programs: `artifacts/units/rp-g3188/rv8/p/cf{4,8,10,12,16}-v`.
- **Right by SPEC:** 8.3.3 refuses them since Q-1754 (in a circle every way's conditions are owed), in any time: SPEC sets no bound.
- **Today:** refused as SPEC says (`UnsatisfiedOriginRelation_Kd`), but the time grows by a factor with the size (dev 9f8c375e8, one run each beside other work; about 4.5 s of each is the start): 4 Types 4.7 s, 8: 7.7 s, 10: 10.2 s, 12: 16.6 s, 16: 257 s. A ladder of 60 Types (`ld60-v`) takes 9.9 s. It grew so before Q-1754 too.
- **Cause:** not traced. It is not the number of times that a circle is read: that is linear since Q-1754 (16n + 1, `ACircleReadsEachConformanceAFixedNumberOfTimes`).
- **Why it is not fixed:** what a program with eight Types does whose conformances each ask for all the others cannot be said in a line. Time alone; no wrong value and no internal error was seen.

## UC85 A result Type that only a premise makes Unit

- **Programs:** `artifacts/units/q1790/rv/{f1-premise-unit-v,h1-premise-function-block-v}`: a Constraint states `T.(Has).Item is ()`, and the body of a getter or of a function whose result is `T.(Has).Item` discards its last value.
- **Right by SPEC:** valid (14.2.2, 8.2.3): the result is Unit by the premise.
- **Today:** refused; `T.(Has).Item` is not taken for Unit there (dev before Q-1790 too).
- **Cause:** whether a body's result is Unit is asked of the Type as written, not through the premises.
- **Why it is not fixed:** a generic step whose result Type is fixed as () by a Constraint; the one who writes the Constraint can write `()` as the result. A refusal without harm.

## UC93 A `for` over an iterable that never completes gives its Unit all the same

- **Program:** `artifacts/units/ifnever/stub/for-unit`: `let u: () = for i in items(fail()) => ()`, then a read of `u`, where `fail()` never returns.
- **Right by SPEC:** invalid (14.10.3): the `for` never ends, so `u` is uninitialized. Its `while` twin (`stub/while-unit`) is refused, `UninitializedPlace_Kd`.
- **Today:** accepted (run on dev 95fff25fe).
- **Cause:** Binding counts the Unit of the exhaustion only where the iterable completes; `MirBuilder.For` joins always.
- **Why it is not fixed:** nobody reads the Unit of a `for`. No harm: the program stops before the read.

## UC95 Two overloads that differ inside a Tuple by a value against its borrow, given a join of one each

- **Program** (`artifacts/units/f-repairs/rows/py/p/g814-e16b-i`):

  ```kimi
  func fq(p: (i32, i32)) -> bool => true
  func fq(p: (ref/i32, i32)) -> i32 => 1
  func pick(c: bool, n: ref/i32, v: i32) -> ()
      let r = fq((if c => n else => v, 1))
  ```
- **Right by SPEC:** `AmbiguousBinding_Kd` (10.4 step 1, last sentence; 14.9.2 step 3): the join ranks by the least favourable of its sources, a tie.
- **Today:** accepted; with `n` alone in place of the join it is rightly accepted.
- **Cause:** Binding fits a join whole by its own Type (`FitTyped`), not source by source.
- **Why it is not fixed:** nobody declares two such overloads and calls them so; either function takes the value it is given. The mend needs a new owner for a Reborrow at the selected parameter's Type (PLAN G814-L, part 2). Not run again: `mj-pb`, `aj-elem`, `nj-pb`, `mn-pb`, `mj-bb` of that row, whose programs are not at hand.

## UC96 An implementation's input written as a projection with an Origin of its own that is no part of the Type

- **Program:** `artifacts/units/f-repairs/q1720/spec-d/cnf-own-i`: `func m {origin q} (self: ref/Self, a: Num.(Src).V{q}) -> i32` for `m(a: i32)`, where `Num`'s `V{_}` is `i32`.
- **Right by SPEC:** an Error by its author (.55, weak; 15.3.6, No candidate): the comparison stands in no body, and `q` gets no value.
- **Today:** accepted.
- **Cause:** a conformance's comparison does not ask whether each Origin of the implementation has a value.
- **Why it is not fixed:** the Type is `i32`; nothing is asked of `q`, so nothing can go wrong.

## UC97 Empty locals whose Types alone order several regions that have no value

- **Programs:** `artifacts/units/q1744/rv1/s/up-var` (INVALID, accepted); `artifacts/units/m-conv/p/region-solution/f-tail/review/p/ord-{p,m}-v` (VALID .82, blind; refused, `UnprovenOriginRelation_Kd` 26:62, 27:62); `artifacts/units/f-repairs/rows/py/p/g3055-none-v` (PLAN G3055's `two-let-none-s` in today's notation; VALID by the row, not read again; the same record 18:61).
- **Right by SPEC:** 15.3.6: a region with two unordered lower bounds has no candidate and gives nothing to another's.
- **Today:** a `var` region without a candidate gives its bounds on: that accepts the first and refuses the next two. The fourth was a located limit in the old notation.
- **Cause:** the candidates of the reading cycle are formed from ends that have none themselves (Binding, LocalRegions).
- **Why it is not fixed:** every local is `.None` and stands there for its Type alone; the relations cannot be written in a body otherwise. UC45 is its neighbour. `Binding.StandsUnread` stays with it.

## UC98 Nested calls that abort, over two pair binders and empty options

- **Program** (`artifacts/units/f-repairs/rows/py/p/g3248-m024-q`, the generated `m024` in today's notation):

  ```kimi
  struct E {origin s}
      public let call: Option<(ref{s}/i32) -> i32>
      public init() => self.call = .None
  func cr<s2/U> {origin h, origin b1, origin a0} (p: Option<E{h}>, q: Option<ref{b1}/i32>, w: s2{a0}/U) -> ref{b1}/i32
      s2 is owner or ref
      a0 outlives (b1 and h)
      (b1 and h) outlives a0
      return $abort("no")
  func f<s/T, r/R> {origin a0, origin a1} (x: ref/i32, z: ref/i32, v0: s{a0}/i32, v1: r{a1}/i32) -> i32
      s is owner or ref
      r is owner or ref
      a0 outlives a1
      let p0: Option<E{origin y}> = .None
      let p1: Option<E{y}> = .None
      let none: Option<ref{y}/i32> = .None
      let t0 = cr<s/i32>(p0@move, Option.Some(cr<r/i32>(p1@move, none, v1@move)), v0@move)
      return 0
  ```
- **Right by SPEC:** nobody has read it.
- **Today:** accepted, as nine more generated ones were before RegionSolution's landing II (PLAN G3248); 18 others are refused since.
- **Cause:** not looked for.
- **Why it is not fixed:** the called function aborts and every slot holds `.None`, so no run can go wrong. Of the 28 programs none but this one is written in today's notation: an Origin can no longer be declared in an expression's Type.

## UC92 An empty pair around a generic borrow, filled in a second statement

- **Programs:** `artifacts/units/g3966/nine/p/{k10,k11,k20,k21}-q`: `let b: (Option<D{origin y}>, Box<Option<s{y}/ref{q}/i32>>) = (.None, Box.init(.None))` in a function whose `s` admits `ref`, then a `Box.init(.Some(w@move))` with an Origin of its own.
- **Right by SPEC:** split (blind .65, leaning invalid): 15.3.6, "No candidate", says both "it is read as what the row forms from them as recorded" and "to another variable's candidate it still gives nothing".
- **Today:** refused since Q-1770 (W-740), `UnprovenOriginRelation_Kd`; accepted before.
- **Why it is not settled:** nobody can say in one line what such a program does, and there is no harm.

## UC94 One failure told twice at a call with an expected result

- **Programs:** `artifacts/units/g3966/fam/{let-I-litp-p-i,tup-I-litp-p-i,if-I-plit-p-i}`.
- **Right by SPEC:** the programs are invalid, and each record is true; the argument's record and the call's own rest on the same relation (23.1.2).
- **Today:** since Q-1770 (W-740) two `UnprovenOriginRelation_Kd` where there was one.
- **Why it is not fixed:** no wrong verdict and no harm; to tell the two apart would need an analysis that decides dependence, which AGENTS (Diagnostics) excludes.

## UC99 An associated Type that names an Origin of another conformance clause

- **Program:**
  ```kimi
  contract Src
      associate Item
  contract Keep<X>
  struct Note
      Self is Keep<ref{origin n}/string>
      Self is Src
      associate Item is ref{n}/string
  ```
- **Right by SPEC:** invalid (15.2.3, 8.5.1): every Origin of a binding is, at a use, `static`, a parameter of the associated Type or one of the conforming Type, and Src's reference does not name `n`. An error at the conformance (blind .88, twice: `o03-assoc-hidden-other-i`, `u2-other-clause-v`).
- **Today:** accepted (dev 2728a7c9f and before it).
- **Cause:** `CheckDeclaredConformance` (Binding.ContractMatching) compares a binding with the requirement, never with the reference that declares the associated Type. A patch of 21 lines that refuses it: `artifacts/units/f-repairs/g3854/t8-part2.patch`.
- **Why it is not fixed:** nobody can write what the binding is for: only a static text can be a `ref{n}/string`, for which `ref{static}/string` is the word. 38 programs that try to bring a shorter one in are refused at the call (`n` is one fixed name, no caller proves a relation to it: PLAN G3678; three of the 38 for a fault of their own text); four that give a static text print it, natively at O0 and O2 (`artifacts/units/f-repairs/g3854/{w7,w8,w9,w10,w11}.txt`, `nat11.tsv`).

## UC100 A conformance to a Contract inside a generic Type that is well formed only by this conformance

(PLAN G3061)

- **Program** (`artifacts/units/k-owner/g3061/p/circ-encl-i`); `circ-encl2-i` there with `T is G<T>.K`:

  ```kimi
  struct B
      Self is G<B>.K
      public init() => ()
      public func num(self: ref/Self) -> i32 => 1
  struct G<T is G<B>.K>
      public contract K
          func num(self: ref/Self) -> i32
  public func main() => ()
  ```
- **Right by SPEC:** invalid (8.3.3, 8.6.1: a conformance is no evidence for itself). The blind label, .63, is of a longer form; the short one has none.
- **Today:** accepted.
- **Cause:** not traced.
- **Why it is not fixed:** a struct conforms to a rule that is written inside a box which only this struct may fill: nobody can say what for. `B` has the member that the Contract asks, so a call of it runs right.

## UC101 An override whose inherited clause fails only by the lifetime of a family's parameter

(PLAN G3138 with G3198, one entry for both)

- **Program** (`artifacts/units/b-rows/conv/p/joint3/o1128-read/p7/ovr-first-i`); 17 more under `joint3/attack3/p/{v-ov,x-ov}*-i`:

  ```kimi
  open struct Gv<T>
      public init() => ()
      public virtual func m(self: objref/Self) -> i32
          T is C
          return 1
  struct Hv : Gv<D>
      public init() : base() => ()
      override func m(self: objref/Self) -> i32 => 2
  contract Ke<Q>
      associate W
  struct X {origin s}
      Self is Ke<B>
      associate Ke<B>.W is i32
      Self is Ke<D>
      associate Ke<D>.W is Option<ref{static}/ref{s}/i32>
      Self is Ke<Dd>
      associate Ke<Dd>.W is i32
      public let r: Option<ref{s}/i32>
  contract C
      associate El{origin step} is Ke<Self>
  open struct B
      Self is C
      associate C.El{origin step} is X{step}
      public init() => ()
  open struct D : B
      public init() : base() => ()
  struct Dd : D
      public init() : base() => ()
  public func main() => ()
  ```
- **Right by SPEC:** split, .60 for valid (6.4.3 beside 8.6.2: "proven to fail" or "not proven").
- **Today:** accepted; the form that fails by a Type (`ovr-dir-i`) is refused, and by the row a use that needs `D is C` is refused in one program with it. The two that call the override (`x-ov7-a-i`, `x-ove-a-i`) print the right 7.
- **Cause:** `SettlePublishedConformances` leaves the condition Unknown at an override. One line at its end would refuse all of them, if SPEC says "not proven".
- **Why it is not fixed:** a holder's item is a `static` borrow of a shorter one at one heir alone, and another generic struct is overridden at that heir. 684 programs of an attack gave no wrong value. The sentence of SPEC is the open question, for its next revision.

## UC102 A generic function taken as a callback of a callback, over the lifetime of a `var` that starts from `static`

(PLAN G3336)

- **Program** (`artifacts/units/m-conv/p/r7-p4t2/rv8/cb-own-i`); 28 more: `r7-p4t2/d4`, `rv8`, `rv9`, `rv-o/g3`:

  ```kimi
  func call<F is Owned>(f: F) -> i32
      return 0
  func host(s: ref{static}/i32, p: ref/i32, q: ref/i32) -> i32
      var v = s
      let g: ((ref{v}/i32) -> i32) -> i32 = call
      v = s
      return 0
  public func main() => ()
  ```
- **Right by SPEC:** invalid (15.3.6, 15.6.5): a `var`'s region is no `static`, so `F is Owned` is not proven. Blind labels of the kind, .77 to .80.
- **Today:** accepted.
- **Cause:** a slot with one Type below a `var` region alone is read at that region's candidate (Binding, call solving).
- **Why it is not fixed:** a check that takes a check of a borrow is bound to a name and never called; what it could keep, the callee's body has no value for. Six were built and run, with an empty `main`; none with a caller.

## UC103 A Contract's parent that is asked at a `static` borrow of the Contract's own parameter

(PLAN G3591)

- **Program** (`artifacts/units/b-rows/conv/p/repairs/rooted/rv/min/parc-i`):

  ```kimi
  contract Cg<E>
  contract Zp<T> : Cg<Option<ref{static}/T>>
  struct I {origin s}
      Self is Zp<ref{s}/i32>
  public func main() => ()
  ```
- **Right by SPEC:** invalid (8.6.1), .75: `s outlives static` is owed at the conformance.
- **Today:** accepted; no body takes the relation for given either.
- **Cause:** the condition of an argument that a Contract gives its parent has no owner (Binding, conformances; PLAN G2242 beside it).
- **Why it is not fixed:** neither Contract has a member, so nothing asks for the borrow. Nine programs looked for a route and found none.

## UC104 A premise whose only way asks for a Copy that the conformance cannot prove

(PLAN G3597)

- **Program** (`artifacts/units/b-rows/conv/p/rp-g3186/rv3/k-unk-none`):

  ```kimi
  contract Keyed
      associate Key
  struct Name {origin p}
      Self is Keyed
      associate Keyed.Key is ref{static}/ref{p}/i32
  contract Lister<T>
  contract ByRow<T>: Lister<T>
  contract ByRank<T>: Lister<T>
  struct Table<I, K>
      Self is ByRow<I>
      Self is ByRank<i32> when K is Keyed
      public let item: Option<I>
  struct Line<A, B>
      Self is Keyed when A is Copy, B is Keyed
      associate Keyed.Key is i32
      public let a: Option<A>
      public let b: Option<B>
  contract Column<D>
      func size(self: ref/Self) -> i32
      func title(self: ref/Self) -> ref{static}/i32
          D is Keyed
  struct Price<I> {origin n}
      Self is Column<Line<I, Name{n}>>
      public let head: ref{n}/i32
      public let k: Option<I>
      public init(head: ref{n}/i32, k: Option<I>)
          self.head = head
          self.k = k@move
      public func size(self: ref/Self) -> i32 => 8
      public func title(self: ref/Self) -> ref{n}/i32 => self.head
  func width<T is Column<D>, D>(t: ref/T, d: Option<D>) -> i32
      return t.size()
  func go(x: ref/i32) -> i32
      let k: Option<i32> = .None
      let price = Price.init(x, k)
      let d: Option<Line<i32, Name{x}>> = .None
      return width(price@ref, d@move)
  public func main() => ()
  ```
- **Right by SPEC:** not settled (8.6.1, "Only the paths available in that verification count"): refuse the conformance, or let each call owe the relation, as dev does.
- **Today:** accepted; a call of the member that owes it is refused (`k-unk-call-i`). With a `main` that calls `go`: 8, as computed.
- **Cause:** the comparison of the member's result stands while the premise's way is Unknown.
- **Why it is not fixed:** a table line that is a key only where its first part may be copied, over a name whose lifetime the key keeps. What the member could give away wrongly, the call refuses.

## UC105 A Constraint that denies two denials

(PLAN G3637)

- **Program** (`artifacts/units/b-rows/conv/p/g3471/ow/rv2/p/ng-dm-i`); `ng-type-i` there, the same at a Type:

  ```kimi
  contract K
      associate Item
      func mk(self: ref/Self) -> Self.Item
  struct S {origin a, origin b}
      Self is K
      public let x: Option<ref{a}/i32>
      public let y: Option<ref{b}/i32>
      public init()
          self.x = .None
          self.y = .None
      public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None
  contract Mark
  contract No
  struct Wm<Y>
      Self is Mark when Y is K
      public let y: Option<Y>
      public init() => self.y = .None
  func need<X is not (not Mark and not No)>(x: ref/X) -> i32
      return 0
  func f {origin p, origin q} (w: ref/Wm<S{a: p, b: q}>, x: ref{p}/i32, y: ref{q}/i32) -> i32
      return need(w)
  public func main() => ()
  ```
- **Right by SPEC:** invalid (8.6.1, "directly or indirectly", 8.3.2), .82 blind: `X is Mark` alone proves the clause, so the call owes `p outlives q`.
- **Today:** accepted; `X is Mark or No` and `X is not not Mark` owe it. With a `main` that calls `f`: 0, as computed.
- **Cause:** the negation of `and` has a form of its own that names no evidence (`NegateConstraint`).
- **Why it is not fixed:** `not (not Mark and not No)` says `Mark or No`, and who means that writes it.

## UC106 A Loan that only the input of a callback's callback relates

(PLAN G3996)

- **Program** (`artifacts/units/q1727/rv3/d-q-i`); 16 more there:

  ```kimi
  func use(t: ref/i32) -> i32 => t@follow
  func mkq {origin q} (m: ref{q}/i32, o: (ref{q}/i32) -> i32) -> i32 => 0
  func rgq(f: (ref{x}/i32, (ref{z}/i32) -> i32) -> i32, x: ref/i32, z: ref/i32) -> ref{z}/i32 => z
  func g(x: ref/i32, y: ref/i32) -> i32
      var v: i32 = 5
      let t = rgq(mkq, v@ref, x)
      v = 6
      return use(t)
  ```
- **Right by SPEC:** invalid (15.6.4, "the comparison of a callable's signature with the one asked for"), .75 to .9 by one reader.
- **Today:** accepted. With a `main` that calls `g`: 7, as computed.
- **Cause:** the Loan is not passed on where the wanted Type stands at the input of a callback alone; the relation itself is asked (at a `return` the call is refused).
- **Why it is not fixed:** a function is handed a function that takes a function, and none of the three is called; the value that comes back is one that lives on.

## UC107 A Type that is refused a Contract only by a relation of two fixed lifetimes, handed where the Contract is excluded

(PLAN G4051)

- **Program** (`artifacts/units/q1754/x/f/f5`):

  ```kimi
  contract Widget
      associate Edge{origin step} is Edged<Self>
  contract Edged<W>
      associate Shows
  struct Frame {origin s}
      Self is Edged<Base>
      associate Edged<Base>.Shows is i32
      Self is Edged<Panel>
      associate Edged<Panel>.Shows is ref{static}/ref{s}/i32
  open struct Base
      Self is Widget
      associate Widget.Edge{origin step} is Frame{step}
  struct Panel: Base
  func plain<P is not Widget>(p: Option<P>) -> i32
      return 1
  public func main()
      let none: Option<Panel> = .None
      let n = plain(none@move)
  ```
- **Right by SPEC:** invalid by its author (8.6.2 "proven to fail"; 15.6.5 calls the relation Unknown, never Refuted).
- **Today:** accepted.
- **Cause:** a path that fails by an Origin alone is read as refuted.
- **Why it is not fixed:** `P is not Widget` is asked of a panel that is no widget by any way: the answer is the one that an author expects. Closes with UC101's sentence.

## UC108 A call through a Contract whose subject and arguments name more than 1,024 Origins

(PLAN G3711)

- **Programs:** `artifacts/units/g3471/gives/pair/w/{tt,tu}-*-400` (a Tuple of 400 borrows at three values; 300 pass), `artifacts/units/g3471/rv/r1/{dag-16,dag-20}-v` (a Type doubled 16 and 20 times by `two<T>(p: Pr<T>) -> Pr<(T, T)>`).
- **Right by SPEC:** valid; SPEC bounds no Type's size.
- **Today:** `Unsupported_Kd` (the two `dag` programs run again; the others only by the row).
- **Cause:** the places of the subject and of each argument are numbered apart (`TyCtxt.FlowBound`), up to 1,024; one number for two of them would be the leak that the unit closed.
- **Why it is not fixed:** nobody writes a Tuple of 400 borrows; the refusal is located, and nothing runs wrong.
- **One more** (was PLAN G3736; W-747): One Function Type of 1,030 Origins as the first of three arguments: `ComparisonLoanConflict_Kd` 12:5, a false record in the place of the limit; with the same argument last (`A-sigrev1030-v`), or with 1,000 Origins, accepted. VALID .77.

## UC109 A chain of more than 32 names, each the item of the last, in one requirement

- **Programs:** `artifacts/units/q1797/rv2/p/chain{48,64,128}-v`, `artifacts/units/m-conv/p/repairs/grdm/rv6/p/h128-i` (all generated): `P1 is P0.(C0).Item`, `P2 is P1.(C1).Item`, and so on to `P127`.
- **Right by SPEC:** the `chain` programs are valid, `h128-i` is invalid.
- **Today:** `OwnershipDepthLimit_Kd` at the call for all four, since Q-1797 (W-741, DECISIONS R7-M827); before it the valid ones were accepted and `h128-i` was `ComparisonLoanConflict_Kd`. Chains of 6, 28 and 32 names are accepted.
- **Cause:** in the contract of a body that no one sees, each name reads as the projection that a clause makes it one with, so the last name holds the whole chain.
- **Why it is not fixed:** nobody writes a chain of more than 32 names, each the item of the last; the refusal is located, and nothing runs wrong.

## UC91 A line of a table that is a cell of the same line, through a struct that hands the line on

- **Program:** (`artifacts/units/f-repairs/q1775/b/s/sr-con-1-2-v`; the same with two, three and six `Slot`s: `sr-con-2-3-v`, `sr-con-3-2-v`, `sr-con-6-3-v`)

  ```kimi
  contract Row
      associate Cell{origin l, origin p}
  contract Grid
      associate L0{origin o, origin p} is Row
  struct Slot<T>
      public var value: T
      Self is Grid when T is Grid
          associate Grid.L0{origin o, origin p} is T.(Grid).L0{p, o}
  contract By<V is Grid>: Grid
      associate Grid.L0{origin o, origin p} is V.(Grid).L0{o, p}.(Row).Cell{p, o}
  func f<
      T is Grid and By<Slot<T>>,
  > {origin x, origin y} (v: T.(Grid).L0{x, y}) -> Slot<T>.(Grid).L0{x, y}.(Row).Cell{y, x}
      let r = v@move
      return r@move
  ```
- **Right by SPEC:** valid (8.2.3; blind .78): the result is `By`'s law with o = x and p = y, and by Cycles a Type that a projection's subject contains is no error.
- **Today:** `TypeMismatch_Kd` at the `return` since Q-1775; accepted before it.
- **Cause:** T's line is a cell of the line of `Slot<T>`, which is T's line with the Origins exchanged, and so on without an end. The form of a Type is read to its end now; one whose parts lead back to it reads as itself, so the two spellings keep two forms.
- **Why it is not fixed:** nobody can say what a table is whose line is a cell of that same line. The function has no body that a program could give a value to; no run shows harm. Of the 28 VALID programs of this shape in the unit's list, 16 were `InternalInvariant_Kd` on dev 3b585eaba and refused by a record since dev 28b0d3469; 4 of them are accepted now and 12 stay refused.

## UC110 A picker with a law about its own result, given back under the name of the picker that it mirrors, where one Type has two names

- **Program:** (`artifacts/units/f-repairs/q1775/ab/p8/g8-even-2173-v`; the same cause in `g8-even-483-v`, `g8-even-513-v`, `g8-even-524-v`, `g8-meet-1297-v`)

  ```kimi
  contract Picker
      associate Out{origin a, origin b}
      func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> Self.(Picker).Out{x, y}
  contract Mirror<U is Picker>: Picker
      associate Picker.Out{origin o, origin p} is U.(Picker).Out{p, o}
  contract Law: Picker
      associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}
      associate Picker.Out{origin o, origin p} is Self.(Picker).Out{o and p, o and p}
  func f<U is Picker, T is Mirror<Y> and Law, Y is U>(w: ref/T, x: ref/i32, y: ref/i32) -> U.(Picker).Out{x, y}
      let r = w.pick(x, y)
      return r@move
  ```
- **Right by SPEC:** valid (8.2.3, Equivalents; the label is computed, not blind): T's result is U's for the turned pair, and by `Law` the same for either order.
- **Today:** `UnprovenOriginRelation_Kd` at the `return` since Q-1775; accepted before it.
- **Cause:** that U's result is one for either order follows from T's law read from U's side, which no reader does (PLAN G4071). dev accepted it only through the second name: the same program with one name for U (`ab/uc/one-name-v`) is refused by dev too.
- **Way out:** state the result as the picker's own, `-> T.(Picker).Out{a, b}` (`ab/uc/*-own-v`, all five accepted).
- **Why it is not fixed:** no line says what such a program does for its user: a picker that states a law of its own, mirrors another, and is handed back as that other, which also has a second name. No run shows harm.

## UC112 A holder each of whose parts asks the holder's own part, turned

- **Program:** (`artifacts/units/f-repairs/q1775/rv3/p/alone-tu-i`; `hold-tu-i` alike)

  ```kimi
  contract Picker
      associate Out{origin a, origin b}
  contract Holder
      associate Part{origin q} is Picker
  contract Turned<U is Holder>: Picker
      associate Picker.Out{origin o, origin p} is U.(Holder).Part{o}.(Picker).Out{p, o}
  contract Tower: Holder
      associate Holder.Part{_} is Turned<Self>
  ```
- **Right by SPEC:** invalid (8.2.3, Premise errors): by the law the part of q gives for (o, p) what the part of o gives for (p, o), and that is what the part of q gives for (p, o): two orders of one result are one, and no equivalent says so.
- **Today:** accepted since Q-1775; `UnprovenConstraint_Kd` before it. The plainer spellings stay refused (`both-alone-i`, `fn-both-i`, `own-mirror-alone-i`).
- **Cause:** the two orders stand at different parts only, and `Covered` is not asked across parts. The old record came from the capture that Q-1775 ends: it took the part of o for a pattern.
- **Why it is not fixed:** nobody can say what a part gives that asks the same part again. No struct can conform to such a Contract on any compiler (`box-tu-first-i`, `box-tu-plain-i`, `tower-number-i`, `tower-first-i`), so no program that uses it runs. A function over it (`self-winds-{0,1}-i`, `tower-tu-{0,1}-v`, `tower-by-i`, beside it) is accepted since Q-1666's switch (W-751), without a record: no internal error, no harm.

## UC116 A Type parameter that both boundaries of a range give, where one of them is of Type Never
- **Program:** `func span<S>(r: Range<S, S>)`, called as `span(n..(return 9))` (`artifacts/units/f-repairs/faults/b/p/{c8-gen-v,c8-wait-q}`).
- **Right by SPEC:** valid by the author's label: `n` gives `S`.
- **Today:** `TypeMismatch_Kd` at the Never; before Q-1793 `UnboundTypeArgument_Kd` at the call, as its waiting sibling `span(n..mk())` has on both.
- **Cause:** the parameter takes no evidence from the boundary that has a Type while the other has none.
- **Why it is not fixed:** no harm; no line says what the program does.

## UC114 A statement with one item as the argument of an Attribute that follows another Attribute or an access word
- **Program:** `#Test`, on the next line `#Layout(unsafe => _ = 1)`, then `func check() => ()`; or `public #Layout(unsafe => _ = 1) struct Box`; the same with `defer =>` and with `if true => _ = 1 else => ()`.
- **Right by SPEC:** invalid (6.7: no Attribute takes such an argument); only the records of the argument and, in the second program, the one of the misplaced Attribute.
- **Today:** a false `MisplacedSyntax_Kd` at the Attribute before it; behind an access word a false `ExpectedSyntax_Kd` at the item, and the declaration is skipped, so its uses are unresolved. With `if` on dev d57c7d3c4 already, with `unsafe` (and, by reading, `defer`) since Q-1826.
- **Cause:** the parser reads an Attribute's argument (`ParseAttributeKoto`) while the Attributes and words before it still wait in the reader, and `TryParseStatementItem` takes them for the item's own.
- **Why it is not fixed:** nobody writes a statement as an Attribute's argument; the program is refused in every case, nothing runs. 4 programs (`f-repairs/three/rv-prefix/p/attr-*-u`), no harm found.

## UC122 A Type that writes more than 1,024 Origin places, in a struct that keeps a projection

- **Program:** a struct `Desk<C>` with `let kind: C` and `let item: C.Item`, at a `C` whose argument is a Tuple of twice the same, twelve times over (`struct Two<X>` with `associate Dbl.Both is (X, X)`, and `Two<Two<..>.(Dbl).Both>.(Dbl).Both` over `ref{static}/string`); a function that takes and returns the desk (`artifacts/units/k-owner/q1815/review/p/dagstat12-v`).
- **Right by SPEC:** valid (15.3.5, 15.6); the compiler should accept it.
- **Today:** `Unsupported_Kd` at each call that is given the desk, since Q-1815 (accepted before). Four times over (16 places) it is accepted. The same answer has a struct whose own storage leads to more than 64 kept projections one below the other.
- **Cause:** `Binding.GeneralForm` writes an Origin at every place, so a part that stands twice counts twice; past `TyCtxt.FlowBound` the Type counts as one that grows (`Binding.Grows`), and a contract with it is Limited.
- **Why it is not fixed:** nobody can say in one line what such a Tuple is for. No harm: its invalid twin (`dagstat12-i`) is refused by the same record.

## UC89 A scope whose Contracts lay up more than 131,072 premises, each naming the next one twice

- **Program:** one step is a Contract whose two associated Types are both the next one, and the Contract that binds them; here the last step of 14, asked at two Types (`artifacts/units/m-conv/p/f-repairs/g3285r/sz/fan14`).

  ```kimi
  contract P14
      associate L is P13
      associate R is P13
  contract T14<B>: P14
      Self.(P14).L is T13<B>
      Self.(P14).R is T13<B>
  func f<
      X is K<T> and K<U>,
      T,
      U,
      Z is T14<T>,
      Z2 is T14<U>,
  >(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, z2: ref/Z2, y: X.(K<U>).Y)
      ()
  ```
  Of the same kind: `lim-bound40a-v`, `lim-bound40b-v` (40 levels, over 2^40 premises; both rows of `TypeDagScalingTest.ABoundIsReadOncePerAssociatedDeclaration`), `lim-cycle20-v` (`SharedConditionInCycle(20)`), all three below `artifacts/units/f-repairs/q1666n/s/rv/p/`, and `dp40x2fk-v` (2^40 premises; `artifacts/units/m-conv/p/f-repairs/percall/port/p/`).
- **Right by SPEC:** valid; the limit is the implementation's (8.3.3, Limits; IMPL A.4).
- **Today:** `AnalysisLimit_Kd` at the declaration since Q-1666's switch (W-751), accepted before. `fan14` holds two premises of 81,918 each, `Z is T14<T>` and `Z2 is T14<U>`, 163,836 in one scope; with 13 steps it passes.
- **Cause:** the premises of a scope are one whole list, each counted once, and the limit on it is 131,072 (`PremiseLimit`; DECISIONS Q104, R7-M849).
- **Why it is not fixed:** all five are the compiler's own tests, nobody would write them, and they are past the owner's limit (Q104). Way out: a level less, or one branch at the last Contract. No harm.

## UC124 An identity and its negative, both two Contracts away, used and never asked

- **Program:** (`artifacts/units/f-repairs/q1777/rv/p/id-ret-i`; `id-{arg,add,pass,copy,str}-i` beside it: an argument, `+`, a pass on, a copy; and `x + x`, `x - x` with `PrimitiveInteger` and its negative, `fl-iadd-i`, `pi-sub-i`)

  ```kimi
  contract H
      associate Y
  contract H0
      associate X is H
  contract A1: H
      Self.(H).Y is i32
  contract A2: H
      Self.(H).Y is not i32
  contract K1: H0
      Self.(H0).X is A1
  contract K2: H0
      Self.(H0).X is A2
  func f<T is K1 and K2>(x: T.X.(A1).Y) -> i32
      return x@move
  ```
- **Right by SPEC:** invalid (8.3.2): `T is K1` gives `T.X.(A1).Y is i32`, `T is K2` gives `is not i32`, and the return asks it.
- **Today:** accepted. dev accepted the return, the argument and `-` already by the short spelling `T.X.Y` (`sh-{ret,arg,sub}-i`); Q-1777 (W-751) opens the long one. `need(x)` with `Z is i32` is refused.
- **Cause:** a class of identical Types reads the positive rows alone and asks nobody (DECISIONS R7-M851). Q-1666's switch does not close it.
- **Why it is not fixed:** any Type that gives both sides is refused at its own clause (`in-*-i`), so nothing can call such a function: unrealistic, no harm.

## UC118 A stored function that lends its own slot to a callback

- **Program:** (`artifacts/units/f-repairs/g3731/rd/p/slot-cb-i`; `slot-dir-i` alike) `make(r: ref/i32) -> Hold{r}` keeps a raw slot with `r` in it and returns a function that hands this slot to its callback:

  ```kimi
  struct Hold {origin w}
      public let r: ref{w}/i32
      public let f: ((uniq/ref{w}/i32, ref{w}/i32) -> i32, ref{w}/i32) -> i32
  func write {origin a} (slot: uniq/ref{a}/i32, v: ref{a}/i32) -> i32
      slot@follow = v
      return 0
  // in make:  unsafe => n = k((*(p@raw/ref/i32))@uniq, x)
  // in main:  h.f(write, y@ref), then y = 5, then h.f(read, z@ref)
  ```
- **Right by SPEC:** the maker is at fault (5.2.1, condition 5: a Type that keeps a borrowed value from a call takes `self: uniq/Self` for it; a function called through a shared reference may not).
- **Today:** accepted; prints 5 for 1 at O0 and O2. With the slot given as the function's result (`slot-res-i`) the write to `y` is `ComparisonLoanConflict_Kd`.
- **Cause:** a stored signature is a place of its Type's Origin where it gives a value by its result (15.6), not where it gives one to a callable that it takes; a Function value's environment is Owned, so without `unsafe` nothing can be kept there.
- **Why it is not fixed:** only the maker has `unsafe`, and he breaks his duty in both forms; safe code alone cannot do it, and nobody lends the slot of a stored function to a callback. To count the callback as a way out would be a new rule of 15.6.

## UC111 A member that borrows its receiver for one of the receiver's own Origins

- **Programs:** `artifacts/units/g4049/study/p/{own-g,own-m,own-f}`: `get(self: ref{a}/Self) => self.x` in `struct Two {origin a, origin b}`, read as `t.at` on a local `t` that `Two.init(p, q)` made; the same as a method.
- **Right by SPEC:** valid (15.6.4, step 1; the label is the author's, not blind).
- **Today:** `UnsatisfiedOriginRelation_Kd`; the function that writes the receiver's Type out is accepted.
- **Cause:** the receiver's Type is not opened by a slot that the receiver's own borrow names (`Binding.NamesOccurrence`).
- **Why it is not fixed:** nobody was found who would write it. An everyday program that needs `ref{a}/Self` on a local would make it realistic.

## UC119 A Case Pattern whose written Type rests on a closure cut at its limit

- **Program:** `artifacts/units/spec-1230/p/g-limit-q`: 40 layers of one struct in the Type that a Case Pattern writes.
- **Right by SPEC:** 8.3.3 allows the limit's record alone.
- **Today:** `InvalidPattern_Kd` stands beside `AnalysisLimit_Kd`, on dev before Q-1832 as after it; the same identity at an initializer has one record (`g-limit-let-q`).
- **Cause:** the Pattern's comparison takes a cut closure's "not proven" for a misfit.
- **Why it is not fixed:** nobody writes a Type of such depth. No harm.

## UC52 A layer in the subject of a projection that stands in an input of a nested signature
A layer is a borrow or a `Slice` with a written Origin; the nested signature is a Function Type, or an anonymous function whose input writes it.
- **Programs, invalid by SPEC 15.6.1 and accepted** (the layer's relation is stated by nobody): `artifacts/units/f-repairs/q1716/p/g3020/p/{litin-lay-q-i,litin-lay-r-i,litin-fam-r-i}`, `artifacts/units/f-repairs/q1716/p/g2995/rev/p/{l-lay-i,l-lay-r-i,s-lit-slay-i,x-lit-lay-i}` (a Function Type that a body writes), `artifacts/units/f-repairs/q1716/rv1/p/cl-in-fixed-i` (an anonymous function's input), `artifacts/units/f-repairs/q1716/rv3/p/c3-lay-i` (a nested result inside such an input, `Option<() -> Slice<ref{p}/i32>{q}.(Indexable<isize>).Element>`), such as
  `let f = func [] (d: Option<Slice<ref{p}/i32>{q}.(Indexable<isize>).Element>) -> i32 => 1`, with `p` and `q` of the function around it and unrelated.
- **Programs, valid as declarations and refused:** `artifacts/units/f-repairs/q1716/p/g2995/rev/p/{s-field-arg-i,s-field-zn-i,s-enum-arg-i}`, `artifacts/units/f-repairs/q1716/fin/b/fin-use-v` (a Field or a payload whose Function Type writes such an input): `UnprovenOriginRelation_Kd` at the layer.
- **A use of a struct or an enum whose Field or payload holds such an input owes nothing:** where the nested signature writes the related Type beside the projection the declaration is accepted (`artifacts/units/f-repairs/q1716/p/g2995/rev/p/s-{field,enum}-{arg,zn}-prem-i`), and `Hf{a: p, b: q}` over unrelated `p` and `q` is accepted too (`artifacts/units/f-repairs/q1716/fin/b/fprem-use-i`), as it is with the plain Type in the input (`fplain-use-i`, on dev too).
- **Today:** the same on dev 785cb0f0f and here, but for the `-prem-i` ones and `fprem-use-i`, whose definition dev refuses (`fin/{t-all,t-more,u-b2}.tsv`).
- **Cause** (a Function Type in a body, a Field or a payload, and an anonymous function's input; in the header of a named function or accessor `StateDomains` states the need: `artifacts/units/f-repairs/q1716/rv1/p/ns-in-v`, accepted, and each use owes it): the inputs of a nested signature are premises, and the walk that states them reads the projection resolved, so nobody judges or states what the layer of its subject needs: `CompleteOrigins` forms no layer row in such an input, nor in a nested result inside it, which is judged where it occurs (15.3.4) and is no premise, and a Type's formation takes nothing from inside a nested signature.
- **Why it is not fixed:** no harm is shown (by reading, no premise states the relation, so no body can rest on it), and no line says what such a program does: it names a callable whose input is a projection of a borrowed host that the projection drops.
- **Where to begin:** the condition that leaves out every such input; `TypeBindingContext.Projected` tells a subject from the rest.

## UC113 A write through `has get, set` whose Type is a projection of a written `Slice` that needs a relation
- **Program, invalid by SPEC 11.9 and 15.6.1 and accepted** (`artifacts/units/f-repairs/q1716/rv2/p/rq-plain-i`), in short:
  ```kimi
  contract Put<X>
      property top: Option<Slice<X>{static}.(Indexable<isize>).Element> has get, set
  func put<S is Put<X>, X>(s: uniq/S, v: X) -> ()
      s.top = .Some(v@move)
  ```
  `X outlives static` is stated nowhere, and the write owes it. With the setter written out (`rw-plain-i`), as a method (`rm-plain-i`) and at a read (`rq-get-i`) it is refused.
- **Program, valid and refused** (`rq-set-v`, on dev too): an implementation whose setter writes the same input and rests on it, `IncompatibleContractImplementation_Kd`.
- **Today:** the first accepted since Q-1716; dev refused its Contract. It runs and prints what it should.
- **Cause:** `BindImplicitSetterInput` binds the header a second time for the setter, and `SignatureOf` files both bindings by the syntax, so both at the getter.
- **Why it is not fixed:** no harm: an implementation that rests on the relation is refused (`rq-set-i`), so no body uses what the write does not prove. No line says what such a program does: it spells `X` by a projection of a `static` `Slice`.
- **Where to begin:** the second binding knows its accessor (`setter.Binder` in its `TypeBindingContext`): file the projection there. **Not before PLAN G4086** (a Property's use in a generic function): alone it would refuse a valid generic write too.

## UC125 A position that is `MIN % -1`

- **Program** (was PLAN G1140): own `g1140-pos-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID, with the warning of 17.5.4.
- **Today:** accepted, no warning; with -2147483647 `PositionAlwaysFails_Kd` 3:20.
- **Why it is not fixed:** nobody writes it; the run ends in the same Abort. No harm.

## UC126 Eight Callable signatures one in the other

- **Program** (was PLAN G1190): own `g1190-deep8-i`, `g1190-deep3-i` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** INVALID, the record names the failing part.
- **Today:** the record names "the 1st parameter's 1st parameter's .." and "q outlives p"; the 2nd fails, by "p outlives q". Three deep it is right.
- **Why it is not fixed:** nobody writes a callback of a callback of .. eight deep; only the name in the record is wrong. No harm.

## UC127 One closed Contract stated twice

- **Program** (was PLAN G1206): own `g1206-dup-i` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** INVALID twice over (8.6.1, 8.7).
- **Today:** two `ClosedContractConformance_Kd`, none for the duplicate.
- **Why it is not fixed:** a struct cannot be a `PrimitiveInteger` once, so nobody says so twice. No harm.

## UC128 A Type that grows at each step, behind an array of length 0

- **Program** (was PLAN G1268): own `g1268-empty-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID (4.1): the array holds nothing.
- **Today:** `OwnershipDepthLimit_Kd` 12:14 (the contract's graph past its depth, `Binding.ContractFlow`, which walks the element of an array of length 0; found by Q-1773).
- **Why it is not fixed:** `struct G<T>` with `kids: [0 of rc/G<(T, T)>]`: no value of the larger Type can ever be made. No harm.

## UC129 A callback over a Type of 41 heirs, each 200 wrappers deep, called in a Closure

- **Program** (was PLAN G1372): `InstanceCollectorTest.ACallableBindingsObligationReadsAtItsUse` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** refused by the limit, one record.
- **Today:** a second `TypeHeightLimit_Kd` at the Closure (the test asserts it; read).
- **Why it is not fixed:** the length. No harm.

## UC130 An output path with a colon in the file's name

- **Program** (was PLAN G1821): own `g1821-colon-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** IMPL 20.3.2: refused.
- **Today:** `kimi emit`: `ArtifactPublicationFailed_Kd`, right, and an empty file `Name` stays beside the project.
- **Why it is not fixed:** on Windows no file can have the name; nobody writes it. No harm.

## UC131 `@follow` on a pair that is an owner, whose Type a premise also names

- **Program** (was PLAN G2637): `g2593/h/{wst,sw,swt}-o-follow-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID (13.5.5).
- **Today:** `TypeMismatch_Kd` 8:54, 8:56; without the premise accepted (`un0-o-follow-v`).
- **Why it is not fixed:** generated; the way out is the bare name. No harm.

## UC132 An equality of Origins that a Type states for one of its Semantics cases alone

- **Program** (was PLAN G2855): `g2514/d41/pub-review-m/p/case-gen-only-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .55.
- **Today:** `UnprovenConstraint_Kd` 12:18, `InvalidOriginBinding_Kd` 12:20.
- **Why it is not fixed:** no line; the label is open. No harm.

## UC133 A Constraint of a method that names a slot of `self` through an associated family

- **Program** (was PLAN G2922): `g2869/rest/p2/{cons-v,methcons-v,assocself-v,consself-v}` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .82, .85.
- **Today:** `InvalidOriginBinding_Kd` 14:29, 17:9, 17:55, 15:26.
- **Why it is not fixed:** `X.(KV).View{q, self.t} is Copy`: no line; the unit Q-1463 has a design if somebody meets it. No harm.

## UC134 A conformance of several paths, of which in each Semantics case another one is free

- **Program** (was PLAN G3049): `g2677/rescope/build2/p/own3-percase` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .86.
- **Today:** `UnprovenOriginRelation_Kd` 47:12, twice.
- **Why it is not fixed:** one hand-made form, the price of O-996. No harm.

## UC136 Two function values of one form, one at an input `Option<ref{static}/ref{q}/i32>`, given to one `F`

- **Program** (was PLAN G3124): `joint3/find6/q/{noc,no2,met,fld,ret}-v`, `joint3/attack3/p/{v-pp0,k-ret}-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID by two readers.
- **Today:** `UnprovenOriginRelation_Kd`.
- **Why it is not fixed:** eighteen generated programs; way out: the call's Type argument (`noc-wt-v`). No harm.

## UC137 More than 64 pair binders in one declaration

- **Program** (was PLAN G3140): `joint3/o1128-read/p5/big66-v`, `p6/con66-same-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `Unsupported_Kd` 83:44; `UnprovenOriginRelation_Kd` 91:12 where the limit is owed.
- **Why it is not fixed:** the length; the owner's O-1142 (A). No harm.

## UC138 A Contract requirement whose parameter is made one with a Tuple by its own premise

- **Program** (was PLAN G3150): `joint3/attack3/p/{cp-*,it-*,ve-*}-v` (13) (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID (the attacker's label).
- **Today:** `IncompatibleContractImplementation_Kd` (8), `UnprovenOriginRelation_Kd` (5).
- **Why it is not fixed:** `T is (D, i32)` with `T is Copy`: the author would write the Tuple. No harm.

## UC139 A local of a wrapper over a pair over a wrapper, its Origins left out, set by `.Some`

- **Program** (was PLAN G3187): `joint3/dev2/read2/p/{omitopt,lowcase}-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .90, .86.
- **Today:** `UnprovenOriginRelation_Kd` 30:49, 33:61.
- **Why it is not fixed:** generated (69); without `.Some` accepted. No harm.

## UC140 A callback argument over `s/Option<i32>` where a nested call finds `s` only later

- **Program** (was PLAN G3318): `r7-i2rest/rp-o1158/{sb-h,pair-un,pair-unc}`, `r7-start/g1747/rev/p2b/oc-fn{,-sw}-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .85.
- **Today:** `NoApplicableOverload_Kd`, `AmbiguousBinding_Kd`.
- **Why it is not fixed:** no line; the same with a named function or a Closure without a header is accepted (`sb-i`, `sb-c`). No harm.

## UC141 Two overloads told apart only by what a generic function that never returns could take

- **Program** (was PLAN G3321): `r7-i2rest/rv3-o1158/g-ref-{b,c,l}` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .85 to .91.
- **Today:** `AmbiguousBinding_Kd`.
- **Why it is not fixed:** no line. No harm.

## UC142 Two overloads told apart only by a function that stands in a pair

- **Program** (was PLAN G3357): `r7-p4t2/rv-o/{z,g}/..` (9), `r7-start/p-g1747x/ly-mis2-v-t` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `AmbiguousBinding_Kd`, ten of ten.
- **Why it is not fixed:** generated; way out: the pair in a local with its Type. No harm.

## UC143 An `or` of two conformances, one of them unknown and over a parameter

- **Program** (was PLAN G3642): `g3471/ow/rv3/p/{refv-a-0,refv-b-0}-v` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .84.
- **Today:** `UnprovenOriginContract_Kd` 55:12.
- **Why it is not fixed:** no line. No harm.

## UC144 One Contract at two lifetimes on one Type, and a function that returns the item of one

- **Program** (was PLAN G3658): `q1638/lv/fam/ret-AS-s-ab-v` and seven (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID .83.
- **Today:** `Unsupported_Kd` 17:12, located.
- **Why it is not fixed:** no line; the limit is honest. No harm.

## UC145 A conformance whose condition names a Type that names the subject's own Origins again

- **Program** (was PLAN G3686): `g3471/rv/r1/free-one-v` and seven (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `ComparisonLoanConflict_Kd`.
- **Why it is not fixed:** generated; ways out stand in `g3471/gives/way1/`. No harm.

## UC146 A specification whose right side is a Tuple with one failed Origin beside a good one

- **Program** (was PLAN G3829): `ob/n8/rec3/ind/n/spectup-ref-{d,sd}-zb` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** INVALID.
- **Today:** a dependent `ComparisonLoanConflict_Kd` beside the two right records.
- **Why it is not fixed:** six of 606 generated programs. No harm.

## UC147 A specialization whose Type argument is a projection in a Contract reference

- **Program** (was PLAN G3846): `simplify-spec/attack/p2/{k09-conref-r,f11-pub-v}` (below `artifacts/units/b-rows2/conv/p/`; own ones below `artifacts/units/b-rows2/p/`)
- **Right by SPEC:** VALID (the attacker's labels, one uncertain).
- **Today:** `SpecializationInputMismatch_Kd` 23:17 with `UnprovenConstraint_Kd`; `InvalidAssociatedType_Kd` 16:5.
- **Why it is not fixed:** no line. No harm.

## UC148 A check that takes seconds at a length that nobody writes

- **Programs** (below `artifacts/units/b-rows2/conv/p/`; CPU seconds of one `check`, once each, beside other runs; an empty program takes 4.3):
  - a parameter whose Type is a projection doubled at each level (was PLAN G2674): `g2447/r4/p/dag{12,16,20,22}`: 4.5; 4.9; 6.0; 7.2
  - 80 Constraints of one struct, 80 references of one child (was PLAN G3189): `joint3/stop/read/p/pf-{one,sig}-o80`: 12.8; 12.4
  - a list of 400, 800, 1,200 calls, each of which gives a holder of a callback at a lifetime that nothing names (was PLAN G3347): `r7-i2rest/proto/many-gf-{400,800,1200}`: 7.1; 13.0; 26.2
- **Four more** (Q-1842, W-759; CPU seconds, an empty program 2.6 to 4):
  - a premise of n projections nested in one another, each a Tuple of twice the last (was PLAN G3448; G3462 is a like): `artifacts/units/h5/p/full{12,16,18,20}-v`: 4.9; 11; 21; no answer in 60 s. `Binding.ContractTypeCore`, `SelectedBindings`: the normal form of a projection is read again for each one below it.
  - a borrow in a Tuple doubled n times, in a generic body (was PLAN G3746): `artifacts/units/h5/p/td{20,24,30}-v`: 5; 12; no answer in 60 s. `MirBorrows.Show` walks the two equal parts one after the other. From 12 on refused, `Unsupported_Kd` (UC122).
  - a signature nested n deep whose two halves at each level have inputs that the other lacks (was PLAN G3114): `artifacts/units/b-rows2/conv/p/joint3/late/b34/an-{8,16}-v`: 4.7; no answer in 60 s. `Binding.PublishedTypes` lists a nested result once for each set of inputs around it (traced: every sample stands there).
  - two layers over one Element at each of n levels (was in PLAN G4139): `artifacts/units/g3374/rv/p2/w5-two-{10,14,18}`: 3.2; 4.6; 20. `Binding.KnownForm` takes a table of its own for each layer that a substitution forms. It is no proof, so R7-M857's count does not reach it, and needs none: a table kept across the layers would end it.
  - Beside them the machine-made text `artifacts/units/rewrite/b-q1831-8d6a3fa/simplify-nested~rf~p~mr10~proj2` (a generated text, cleaned away since; the rewriting check makes it again from `simplify-nested`): no answer in 60 s, not traced.
  - An INVALID chain of nine heirs, each with a premise on its own inherited associated Type and resting on the heir before: `artifacts/units/h5/rvk/p/hc-8-i-d`: with Q-1842 the right records (`UnprovenConstraint_Kd`) after 54 s beside other runs; its VALID twin `artifacts/units/h5/rvk/p/hc-8-v-d` 2.8 s. What repeats is a chain through verifications of paths, each a question of its own that counts from 0 (DECISIONS R7-M857, rule (4)). Dev before it has no answer to five such heirs in 15 s.
- **Right by SPEC:** valid.
- **Today:** accepted, slowly.
- **Why it is not fixed:** nobody writes such lengths, and each check ends or its work is finite. No harm.
- **Nine more** (were PLAN G2319, G2322, G3084, G3203, G3213, G3535, G3798, G3880, G3951; W-756): their programs stand in UC210, among its lengths.

## UC200 An identity over two Origins that stand in some Semantics cases of a pair only
- **Program** (`artifacts/units/f-repairs/q1720/mir/g5-cas-in-v`; also `cs/{id-both,id-ref}-v`):

```kimi
struct D<T>
    public let call: (T) -> i32
    public init(call: (T) -> i32) => self.call = call@move
func give<T is U, U>(x: T, y: U) -> T
    return y@move
func f<s/T> {origin m} (v: s{m}/i32, t: s/T) -> i32
    s is owner or ref
    let mk = func [] ()
        var n: Option<D<s{origin u}/i32>> = .None
        let k: Option<D<s{m}/i32>> = .Some(D.init(func [] (x: s{m}/i32) -> i32 => 1))
        return give(n@move, k@move)
    match mk()
        .Some(let c) => return c.call(v@move)
        .None => return 0
public func main()
    let a: Array<i32> = [343, 7]
    Console.writeLine("\(f(a[0]@ref, a[1]@ref))")
```

- **Right by SPEC:** valid (8.2.3, 15.3.6, 8.15.2): in the case `ref` the two Origins are one region of the body, in the case `owner` there is none.
- **Today:** `UnprovenOriginRelation_Kd` 11:16 and 13:39 (dev 0994abf6df); `cs/id-*-v` `UnprovenConstraint_Kd` 7:12.
- **Cause:** `PlacesAgree` (Binding.ConformanceConditions.cs) leaves a row for every case, so it leaves none where an end exists in some cases only (`CasedAtCall`).
- **Why it is not fixed:** no line says why a pair's layer is written twice with two lifetimes and then made one by a clause. Three everyday programs over `s/T` were tried and none meets it (`artifacts/units/f-repairs/g4012/p/{15-stack,15-last,15-shelf}`). It refuses only; no program is accepted wrongly by it.

## UC117 An overloaded call whose first candidate fits only through a pair whose `s` the argument does not tell
- **Program:** (`artifacts/units/g3374/lab/h-plain`)
  ```kimi
  struct Box
      public init() => ()
  func h<s/W>(m: s/W, n: s/Box) -> i32
      s is owner or raw
      return 0
  func h<X, Y>(m: X, n: Y) -> i32
      return 1
  func call<X>(u: X, b: Box) -> i32 => h(u@move, b@move)
  ```
  The same with a function as the second argument (`lab/take-plain`: `take(u@move, put3<X>)` beside `take<Z, F>(z: Z, f: F)`) and with a literal (`lab/g-one`).
- **Right by SPEC:** open. `s` is the outer Semantics of `X`, which no premise fixes, so whether `Box` fits `s/Box` is unproven. By 10.8 such a fit does not hold and the candidate drops out: `h<X, Y>` is the call's. By 10.1 an unproven candidate is "never dropped": the call is ambiguous. A blind reader took the second for three of four such calls (.75 to .78) and was split on the fourth.
- **Today:** the second candidate is selected (dev d883725b0), and since Q-1822 also where a caller's pair target stands for `X` (it was `Unsupported_Kd`). The same calls are ambiguous where the type of the first argument is known (`lab/take-i32`) or the first candidate has no pair (`lab/h-W`).
- **Cause:** `IsSource` (Binding.CallSlots.cs) compares the two layers that the evidence forms and refuses the part where they are two Types; it knows no "unproven".
- **Why it is not fixed:** nobody writes two functions of one name of which one is for a pair whose Semantics the caller leaves open. No harm is known: the function that is selected takes its arguments as they are.

## UC201 A caller's premise on one application of a family, asked by a callee's layer over that family

- **Program:** `artifacts/units/g3374/mend/p/{ln-call-v,ln-all-v}`: the caller states `Y.Lent{c} is ref{c}/i32`; the callee has a layer `s/..` over `T.Lent{a}`.
- **Right by SPEC:** valid (the author's label).
- **Today:** `NoApplicableOverload_Kd`, a false Language record; `PrerequisiteUnavailable_Kd` before Q-1822.
- **Cause:** a layer's selector is made for the family without its Origins, where no declaration but a premise says the Type (DECISIONS R7-M841).
- **Why it is not fixed:** contrived; the selector would have to keep the Origins of a family's application, two heads for one Semantics. No harm.

## UC150 A Closure, or a later line, over locals that are empty (`.None`) and stand there for their Types alone

- **Thirty-one rows of PLAN, one kind of code** (PLAN's group "Lifetimes of locals"; UC45 and UC97 are its first two entries). Each program declares `let` or `var` options that no value ever reaches, whose Types state relations between lifetimes (`let e: Option<ref{a}/ref{b}/i32> = .None`), and a Closure or a last `let` that needs what follows from them. **Right by SPEC:** 15.3.6 ("What a bound gives", "No candidate", "Lower bounds in an executable body"), 15.6.5, 15.8.2; the labels are the rows'. **Today:** `UnprovenOriginRelation_Kd`, `UnprovenConstraint_Kd` or the located `Unsupported_Kd`. **Cause:** a region without a value has more than one answer in `Binding.LocalRegions`, `Binding.OriginProof` and ClosureResults, by who reads it. **Why it is not fixed:** no line says what such a program does; where a value stands, the everyday forms of these rows are accepted (named beside them).
- **Programs** (were rows of PLAN; below `artifacts/units/f-repairs/rows2/conv/p/`):
  - G834: `rs-6h/p/call-st-v`, `rs-6h/m-review/p/b-call{d,var}-v`, `g2276/review-b/p/g54-own{,-eq}-i`: UC 7:5, 6:5; USR 13:25: the empty result of a maker, asked for Owned
  - G2397: `o757/impl/c1/m/fix1/trace-v/p/{fa-eq0,fa-eq}-v`: UOC 6:76, 8:62: a local Tuple makes two lifetimes one by a circle; `t28f` accepted now
  - G2697 (with G2749): `g2199/u4/review-m/p/i-upq-u`, `g2199/u1/review-r7/p/andl-u-v`, `g2199/u1/chain/p/oring{c,k}-v`: UOR 19:60, 21:60
  - G2701: `g2309/gate/fam/{rtn,etn}-self-{no,s}-v`: LIM 23:13: a Closure over a raw borrow's lifetime, never called
  - G2703: `g2309/gate/sfx/{sfx-plain,sfx-plain-wb,sfx-via}-v`, `rs-told/g/*-cap-*-v`: UOR 22:52; the rule stands in `rs-told/design.md` 3
  - G2705: twelve of `rs-6a/c3-3`, `rs-6a/c3-4`: LIM 10:9 and on: the end is a meet that differs by a binder's case (`MeetCeiling`, transitional)
  - G2718: `g2718/r/r1-{0023,0254}`: its relations below a local are no text of today
  - G2769's programs: `g2601/m/{non,val,var}-*-in-v`, `g2601/review/r2/s3lvp-v`, `joint3/dev2/read2/p/*`, `f-repairs/layer/b/mt/r3/*`: LIM, UOR; seven of 36 accepted now. (PLAN keeps one sentence on the two temporary structures)
  - G2814: eleven of `rs-7/c1b-r4/review/p2`: INVALID and accepted, no leak in 45 programs of the reader; no text of today
  - G2835: `g2601/u2/price/p/pt-n4-v`, `w612-source/p/pt-{both,tup,deep}-v`, `rs-7/c1b-pt-n4/p/fam-*-v`: LIM 14:9; way out accepted (`w2-pt-n4-v`)
  - G2878: `rs-6a/c3-3x/partb/r4b/review/p/nr{,0}-{con,inv}-v`, `rs-told/g/L1-cap-{pug,pnv}-v`: LIM 29:13, 28:9: the result is published before the body around it ends
  - G2902: `spec-clar-1222/page2/p/q13-meet`: UOR 8:66; `q13-one` accepted
  - G2887: `putleak/p/{cd-*,mt-s*}-v`, `putleak/attack/p/c-*-v`: LIM 17:9 to 29:9; three of the row's names accepted now
  - G2953: `g2953/q/{q-b-noe1,q-a}`, `rs-6a/c3-3x/partb/attack2/p/om-{ld,li,lc}-a-n-o-2-v`: UOR 16:14, 14:24, 30:26
  - G3074: `g2972/attack2/p/g3-ptv-dir-v`: names a slot of a call's result: no text of today
  - G3086: `nin/m-attack/p/{a-meth-p,h4-s-ann-reto,rt-clos}-v`, `nin/b-review/p/di-*-y-v`: UOR; `h4-s-if-reto-v` accepted now
  - G3108: `g3087/p/per-{inv,inf}-{drop,let}-v`, `g3087/pn/p/{pcon-w,novinv-i}`: LIM 15:9, 12:9; way out accepted (`wnov-a`)
  - G3137: `g3087/pn/p/{two-v,two-w,lone-*,twox-w}`, `region-solution/t1b/a1p/p/uq5-w`: UOR; the ten `lv-*` accepted now
  - G2942: `rs-7/c2/land/rows/p/avar-1` and five more: relations below a local: no text of today
  - G3162: `g3149/q/ng?xX-{e,m}-{r,s}`: UOR 22:53, 23:53; 16 of the 24 that I ran accepted
  - G3163: `g2972/back/p/ows-dir-{cap,clo}-{v,w}`: UC 20:16, 19:16, the INVALID ones alike
  - G3182: `g3149/att/h/una-v`: LIM 21:5; with the Type written accepted, says the row
  - G3856: `simp/q1701/r3/let3-v-l`: UOR 12:119; with its Origins named accepted
  - G3867: `simp/rows/rv4/p/wt-var-{over,layer}`: UOR 19:61
  - G3877: `simp/rows/cyc2/two-v`: UOC 3:83; the two functions the other way round accepted
  - G3885: `q1715/rv/p/region-nested-direct-v`: UC 32:43; one Closure deep accepted
  - G3407: `f-repairs/layer/b/mt/e1/short{,-noret}-v` and six: UOR 11:56 and on; contested labels
  - G3717: `ob/n10a/dbg6/{X5,X8}-v`: UOR 34:13; three neighbours accepted
  - G3767: `openmeet/rv19/p/{b-name,g-arg,b-stat,G-ownarg}-v`: UOR 25:54, UC 25:5; `b-nfn-*` are errors today (15.3.4)
  - G3795: `ob/n8/atk/o/*-var-*`, `ob/n8/rvb1/p/sl-*`, `ob/n8/b2/p/I-*` (59 names): their texts declare lifetimes in a Constraint: no text of today
- **One more** (was PLAN G2478; W-756): `rs-7/c1b-r4/p/std-low-nog-v` (below `artifacts/units/f-repairs/rows2/conv/p/`): VALID, `UnprovenOriginRelation_Kd` 11:60 (dev 1c10f4b8a); eight INVALID twins of it are accepted (O-808 (a), no leak): the lifetime of an empty local whose own relations do not decide it (SPEC 15.6.5, the owner's O-930).

## UC151 A wrap of a parameter of Type Never

- **Program** (was PLAN G1870): own `g1870-wrap-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (13.5.2).
- **Today:** `PrerequisiteUnavailable_Kd` 1:29, a code that names no cause; `@bits` the same (read).
- **Why it is not fixed:** a value of Never never arrives; one completion of `conversion.Right` would mend about 15 sites. No harm.

## UC152 Two Types whose inferred associated Types name each other through a third

- **Program** (was PLAN G1886): `o639-e/twins/ad/{ad-r3,ad-c4}` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.5.5).
- **Today:** `AssociatedTypeInferenceFailed_Kd` 17:5, 21:5; the INVALID `ad-r3n` alike.
- **Why it is not fixed:** made for the review of O-639; way out: the associated Types written. No harm.

## UC153 An associated Type bound to a projection under two conformances of one family

- **Program** (was PLAN G1890): `o639-e/twins/reach/{reach-atom,reach-atom-vdep}` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `InvalidAssociatedType_Kd` 21:5, 22:5; the switch the same.
- **Why it is not fixed:** as G1886. No harm.

## UC154 One Contract taken twice, once at a part that is still inferred

- **Program** (was PLAN G1903): `o639-e/twins/a1c/sep-x-self` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.6.3, 8.9.1).
- **Today:** `DuplicateBinding_Kd` 11:5, as its INVALID twin `self-dup`; `rest-agree` accepted now.
- **Why it is not fixed:** as G1886. No harm.

## UC155 An original pair given where only another argument names the lifetime

- **Program** (was PLAN G1949): `rs-f4/f4-orig-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `UnprovenOriginRelation_Kd` 6:23.
- **Why it is not fixed:** `pick<s/T>(x@move, p)` with an aborting body: no line. No harm.

## UC156 An effect on a parent that a premise makes one with a second parent

- **Program** (was PLAN G1986): `r7-e5/review-same-probes/{pE,pEp,pEc}` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.2.3, 8.9.2).
- **Today:** `InvalidEffectBound_Kd` 9:5, 7:5.
- **Why it is not fixed:** a Contract with one parent twice under two names; `EffectTarget` counts matches, not distinct ones (read). No harm.

## UC157 A Contract declared inside a struct that borrows, met by another Type for every lifetime

- **Program** (was PLAN G2019): own `g2019-slot-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.3.1, 9.7).
- **Today:** `UnprovenConstraint_Kd` 16:26; at `static` accepted (`f40-pass-v`).
- **Why it is not fixed:** nobody puts a Contract into a struct that borrows; way out: the Contract beside it with a parameter. No harm.

## UC158 A Function Type inside a Contract's argument, at a projection that a slot keeps

- **Program** (was PLAN G2024): gone (`g1985/s6n`) (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.6.4).
- **Today:** not shown today.
- **Why it is not fixed:** no line: `X.(K<(V) -> i32>).Y` as a parameter. No harm.

## UC159 An identity that a premise of a premise supplies

- **Program** (was PLAN G2031): gone (`g1985/{x1d,w1d,n1k,p1i,p2i}`) (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.2.3).
- **Today:** not shown today.
- **Why it is not fixed:** generated by a metamorphic set. No harm.

## UC160 A Closure that gives out its own exclusive borrow; what it was handed is written afterwards

- **Program** (was PLAN G2036): gone (`g2022/m-consent/v09-noarg-v`) (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.6.4).
- **Today:** not shown today.
- **Why it is not fixed:** B's PLAN G4135 is its everyday neighbour (a reader handed to a method). No harm.

## UC161 A Field's Closure that gives back a function with a relation of its own

- **Program** (was PLAN G2067): gone (`g2045/m-consent-b/o-none-*`, 36 generated) (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.6.5).
- **Today:** not shown today; as a method accepted (own `g2067-item-v`).
- **Why it is not fixed:** generated. No harm.

## UC162 A projection over a local's lifetime as an explicit Type argument

- **Program** (was PLAN G2075): gone; neighbours `g2002/ready-probes/d3-*-v` accepted (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** not shown today.
- **Why it is not fixed:** `mkk<Cur{u}.Item>()`: no line. No harm.

## UC163 A borrow behind a pair layer of a holder, in a Closure that relates both

- **Program** (was PLAN G2131): `g1923a/p/i-meet-hs-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.6.3).
- **Today:** its relation below a local is no text of today.
- **Why it is not fixed:** found by an attack; the uniq arm merges the cases the same way (read). No harm.

## UC164 A pair in a Field of a parameter that relates two lifetimes from inside

- **Program** (was PLAN G2150): `rs-6h/k2/p/k2-ref-fld2-{call,meth}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.6.1).
- **Today:** `Unsupported_Kd` 4:17, 6:44, the control alike.
- **Why it is not fixed:** `Holder<s2{o}/ref{i}/i32>{q}` with an aborting body: no line. No harm.

## UC165 A function as a value whose lifetime stands in an input and in a callback's input

- **Program** (was PLAN G2244): `root-relations/rr1c2/review-m/p/both-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.3.6).
- **Today:** `UnprovenOriginContract_Kd` 6:62, the INVALID twin alike.
- **Why it is not fixed:** no line; a call has its own solve. No harm.

## UC166 A Function Type whose own input alone says that a lifetime is `static`

- **Program** (was PLAN G2330, G2315): `g2245/blind-s3/p/s{02,04,10,16}` (`f-repairs/rows2/src/g23*`) (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .60 to .66.
- **Today:** `UnprovenConstraint_Kd` 5:76, 8:76, 8:71.
- **Why it is not fixed:** `(Option<ref{static}/ref{a}/i32>) -> Option<OB<ref{a}/i32>>`: the author writes `static`; a build stands (c940149f4). No harm.

## UC167 A borrow of a raw Place at a pair's Type, handed on in a holder

- **Program** (was PLAN G2392): `o757/impl/c1/m/joint/triage/p/holder-of-raw` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.15.2, 15.3.6).
- **Today:** `UnprovenOriginRelation_Kd` 7:16.
- **Why it is not fixed:** a test row; no line. No harm.

## UC168 A Function Type over a pair, its result's lifetime left out, in a clause or a parameter of a nested function

- **Program** (was PLAN G2625): `g2437/{p,review/p}/*-nst-*` (41) (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `Unsupported_Kd`; at the top level the same.
- **Why it is not fixed:** the price of O-971 (A); 41 programs without a body. No harm.

## UC169 An effect bound that a Contract declares on its parent at `Self`

- **Program** (was PLAN G2669): `own-contract/review/p5/sfu-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.11).
- **Today:** `IncompatibleContractImplementation_Kd` 14:5.
- **Why it is not fixed:** `effect P<Self>.p confined` in a refinement: no line; way out: the bound at the function. No harm.

## UC170 A borrow of a call that differs by a binder's case, asked for Owned

- **Program** (was PLAN G2805): `g1957/review-probes/own-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .75.
- **Today:** `UnprovenConstraint_Kd` 10:12, the INVALID twin alike.
- **Why it is not fixed:** ways out accepted (`o1-arg-v`, `o1-ann-v`); an aborting helper. No harm.

## UC171 A clause of a Contract that names another Type's part over its own part

- **Program** (was PLAN G3053): `subject/b2/rv/p/{z-cls-d,z-clsuse-d}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .87, .72.
- **Today:** `UnprovenConstraint_Kd` 16:1.
- **Why it is not fixed:** `Self.Wit is Zn<Self.In>{static}.(Kk).X`; the clause over the Contract's own part is accepted (own `f35-key-v`). No harm.

## UC172 A struct whose Type parameter marks a `static` borrow of the other one

- **Program** (was PLAN G3101): `own-contract/c3/review/p/tw2-i` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID by three blind readings.
- **Today:** `IncompatibleContractImplementation_Kd` 12:5.
- **Why it is not fixed:** the way out, `T is Owned`, is what an author says. No harm.

## UC173 A rule and a pair with a function in one call, in a body that relates lifetimes later

- **Program** (was PLAN G3118): `nin/b-review/p/pv-hvlit-i` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `UnprovenOriginRelation_Kd` 108:12.
- **Why it is not fixed:** the call alone is accepted (own `f26-ask-v`). No harm.

## UC174 Twenty-two pairs, each of the last one twice, over a pair layer

- **Program** (was PLAN G3125): `slotuse/f5/joint/w4/gr/d-22-own` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `Unsupported_Kd` 27:12 at once (38 s when the row was written).
- **Why it is not fixed:** the length. No harm.

## UC175 A Field whose Type needs a premise of the struct through a parent's argument

- **Program** (was PLAN G3136): `own-contract/c3/review/r7/p/xg*-v`, `wif-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `UnprovenConstraint_Kd` 18:12, 16:26, 47:12.
- **Why it is not fixed:** `V is i32` of a struct's own parameter: the author writes `i32`. No harm.

## UC176 Generic identity calls around one-element arrays, at two depths

- **Program** (was PLAN G3142): `g2977/impl7/p/d-same-0ab` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `NoApplicableOverload_Kd` 22:13; `d-same-1ab` accepted.
- **Why it is not fixed:** no line; own `f27-larger-v` accepted. No harm.

## UC177 A borrow layer over a pair in a `let` that only a later use bounds

- **Program** (was PLAN G3239): `g2090/join/no2/edge/p/j-g-{ev,need}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .74, .77.
- **Today:** `UnprovenOriginRelation_Kd` 38:12.
- **Why it is not fixed:** generated; the rule of `tr-own-bound.md` departs from R7-M460. No harm.

## UC178 A nested Contract and an associated Type of one Name

- **Program** (was PLAN G3348): `r7-start/gen-w3/p/{prt2,whn}-m1r-n` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .90.
- **Today:** `AmbiguousBinding_Kd` 46:15, 47:13.
- **Why it is not fixed:** nobody gives both one Name; one read of the role in `AlsoAssociated`'s caller. No harm.

## UC179 A Type variable bound by several equalities, beside an overload with one Type less

- **Program** (was PLAN G3365): `r7-i2rest/rv-o1183c/wf-{idone,clause,static}-*-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .60 to .85.
- **Today:** `UnprovenConstraint_Kd` 10:12, `AmbiguousBinding_Kd` 13:12, 12:12.
- **Why it is not fixed:** "no everyday form" (the row); the `wr2-*` are errors by Q80. No harm.

## UC180 A Type that two decompositions make a function of functions

- **Program** (was PLAN G3467): `f-repairs/f-pairres/p/deep-arg-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .85.
- **Today:** `UnprovenOriginRelation_Kd` 9:21.
- **Why it is not fixed:** no line. No harm.

## UC181 A function given back a pair of a value and a borrow over an abstract Type, whose source is written next

- **Program** (was PLAN G3469): `f-repairs/w671/p/drop-{one,writ}-v`, `f-repairs/f-override/rv/e/lu8-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .85 to .87 (15.6.6).
- **Today:** `ComparisonLoanConflict_Kd` 14:5, 13:5; with `U is Copy` accepted.
- **Why it is not fixed:** `T is (ref/U) -> (U, ref/U)`: no line. No harm.

## UC182 Two ways to one Contract by what a callback takes

- **Program** (was PLAN G3484): `f-repairs/refute/g3484/port-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.9.2).
- **Today:** `IncompatibleContractImplementation_Kd` 12:5, 14:5, the INVALID twin alike.
- **Why it is not fixed:** one of the two signatures names a projection: no line. No harm.

## UC183 A captured pair layer that a premise makes Copy

- **Program** (was PLAN G3529): `f-repairs/postsmall/rv/p/z-use-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `InvalidAssignment_Kd` 7:12.
- **Why it is not fixed:** `W is s{a}/i32` with `W is Copy`: no line; `ReborrowedType` does not ask for Copy first (read). No harm.

## UC184 A generic call that passes an object through, in a choice, at its base borrow

- **Program** (was PLAN G3710): `k-owner/w694/spec-ab/i/same-{arg,let}` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (14.9.2).
- **Today:** `NoApplicableOverload_Kd` 21:13, 21:61.
- **Why it is not fixed:** four of the six forms accepted; the other arm aborts. No harm.

## UC185 A generic call from one borrowed object to a new one, handed on as a borrow

- **Program** (was PLAN G3723): `f-repairs/etjoin/rvet2/p6/obs{1,3}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (10.2).
- **Today:** `NoApplicableOverload_Kd` 119:13, 119:31.
- **Why it is not fixed:** `uci(obg(cell(5)))`: made for a review; with a typed `cell(k32)` accepted. No harm.

## UC186 A formation Type at an associated Type without parameters

- **Program** (was PLAN G3728): `ob/n9/n9b/p/pf{1,2}o-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (8.5.4).
- **Today:** `InvalidConstraint_Kd` 10:15, `PrerequisiteUnavailable_Kd` 10:24.
- **Why it is not fixed:** "for" is there for a family; with a parameter list accepted. No harm.

## UC187 A Case through an associated Type of a struct whose slot is left out

- **Program** (was PLAN G3753): `k-owner/w697/spec-1561/p/d4b-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .75 to .85.
- **Today:** `MissingOriginBinding_Kd` 9:41.
- **Why it is not fixed:** way out: the enum's own name. No harm.

## UC188 A holder that meets a Contract through its part, whose arguments stand crosswise

- **Program** (was PLAN G3842): `simp/rows/p/handed-d-{o,w}` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (O-1214 (A)).
- **Today:** `ComparisonLoanConflict_Kd` 28:5.
- **Why it is not fixed:** 21 spellings of one generated form. **A test's valid half waits for it** (`AConditionOfAConformanceRelatesTheArgumentsOfItsReference`): the Coordinator decides. No harm.

## UC189 A conformance for every lifetime under a condition at the same one

- **Program** (was PLAN G3853): `k-owner/simplify/spec-text/rv-1228b/a5-two-sees-p`, `simp/q1701/e/e23-leading-n-when-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.3.4).
- **Today:** `UnprovenConstraint_Kd` 19:49, 49:47.
- **Why it is not fixed:** `Self is Rel<Cur{n}, Cur{n}> when T is K<Cur{n}>`: no line. No harm.

## UC190 A header that names a part at one of two lifetimes which its clauses make one

- **Program** (was PLAN G3862): `simp/q1703/t8p/pe-call-cd-v`, `simp/q1703/hl/own-*` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `UnprovenConstraint_Kd` 8:55, `AmbiguousBinding_Kd` 3:78.
- **Why it is not fixed:** the author writes one lifetime; in the body accepted. No harm.

## UC191 `+` over a holder of a holder, one lifetime shorter

- **Program** (was PLAN G3957): `f-repairs/q1719/p/{ce-short-i,se-short-op-i,se-short-op-v}` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (the author's label).
- **Today:** `UnprovenConstraint_Kd` 26:12, `UnprovenOriginRelation_Kd` 24:16.
- **Why it is not fixed:** five ways out accepted (`wo-*-lend-v`). No harm.

## UC192 A getter's result at a meet of `self` and its own local

- **Program** (was PLAN G3965): `f-repairs/q1720/meet/b7m2-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .70.
- **Today:** `UnprovenConstraint_Kd` 38:21.
- **Why it is not fixed:** one reader's find. No harm.

## UC193 A function item over a family of two related lifetimes, asked for Callable in a body

- **Program** (was PLAN G3971): `f-repairs/q1720/hl/{prl,cnd,mth,nst}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** `UnprovenConstraint_Kd` 34:15 and on.
- **Why it is not fixed:** way out accepted (`mth-w`). No harm.

## UC194 The same such item twice in one call

- **Program** (was PLAN G3974): `f-repairs/q1720/hl/sib-v`, `f-repairs/q1720/dv/sib{6,8}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID (15.3.6).
- **Today:** two `UnprovenOriginRelation_Kd` 33:43.
- **Why it is not fixed:** way out accepted (`sib-w`). No harm.

## UC195 A base class over a function of two crossing lifetimes, called through a Contract

- **Program** (was PLAN G3978): `joint3/dev2/b9/read/p/nat-ihb-{cd,wd}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID .85, .86.
- **Today:** `Unsupported_Kd` 38:13, 37:13.
- **Why it is not fixed:** generated. No harm.

## UC196 A lifetime that only a clause names, and a generic function that names itself as a value

- **Program** (was PLAN G3924): `f-repairs/q1720/nat/{w8,w9,n10,u5a,sd1,o1-cst-let}-v`, `f-repairs/q1720/own/own{1,3}-v` (below `artifacts/units/f-repairs/rows2/conv/p/`; own ones below `artifacts/units/f-repairs/rows2/p/`)
- **Right by SPEC:** VALID.
- **Today:** USR, UOR, UC.
- **Why it is not fixed:** the commit that adds the bound loses an everyday form (`o11-v`), says the row; "none of them everyday". No harm.

## UC202 A Contract with two parents, one over a pair and one over its target, narrowed to owner alone

- **Program:** `artifacts/units/f-repairs/last/rv/p/p-marks-v` (`p-dia-v`, `c-marks-v` alike):

  ```kimi
  contract Mark<V>
  contract Two<w/Z>: Mark<w/Z>, Mark<Z>
      w is owner or ref
  contract D<t/Y>: Two<t{static}/i32>
      t is owner
  struct W
      Self is D<bool>
      public init() => ()
  ```
- **Right by SPEC:** valid (8.6.1, 13.5.5): with `t` an owner both parents are `Mark<i32>`.
- **Today:** `Unsupported_Kd` at the Contract since Q-1836 (W-748), accepted before.
- **Cause:** the limit of DECISIONS R7-M855, rule 3: the parents are bound before the clause that makes the pair its target, and the limit does not ask whether both readings give the same parents.
- **Why it is not fixed:** nobody can say in one line what a Contract is for that takes one parent twice, over a pair and over its target. Way out: the parent written once, `Two<i32>` (run). No harm.

## UC203 A pair whose written target differs from the pair's own in an Origin alone, given to a function that asks for a borrow

- **Program:** `artifacts/units/q1816/rv/p/a5-ask-other-loan`: `v: s/ref{d}/string` beside `like: s/T`, with `T is ref{x}/string` and `s is owner or ref`, then `shared(v@move)` with `func shared<s2/U>(v: s2/U)`, `s2 is ref`. Of the same kind `artifacts/units/q1816/o/ask-ref-written-clause` and a3, a5 of `artifacts/units/q1816/rv/p/i51`, whose target is the pair's own.
- **Right by SPEC:** open for the first (two Types that differ in an Origin alone have one structure, 8.1.1, so the owner case is the pair's own and `s2 is ref` is not proven; a reader who takes them for two Types finds it proven); the others are INVALID by both readers (8.2.3, 8.3.4).
- **Today:** `UnprovenConstraint_Kd` since Q-1816 (W-750), accepted before.
- **Cause:** a pair's target is read in the layer's Type (DECISIONS R7-M838), so an application over it admits what `s` admits.
- **Why it is not fixed:** the clause that makes the target a borrow leaves `s is owner` no use here. Way out: `s is ref`. No harm.

## UC208 An implementation that is shown a family's place nested deeper than 32 levels, or one that borrows its function beside a function for such places

- **Programs, 1:** `artifacts/units/q1814/again/p/deepline-l` (34 Options around a borrow), `artifacts/units/q1814/again/p/growplace-l`:

  ```kimi
  struct Grow<T> {origin o}
      public let one: ref{o}/T
      public let more: Option<ref{o}/Grow<(T, T)>{o}>
  struct Fam {origin x}
      Self is Grp
      associate Place{origin o} is Grow<i32>{o}
  // and a Type that implements `func pick(.., p: ref/F.(Grp).Place{u}) -> ref{u}/i32` for Fam
  ```
  **Right by SPEC:** valid; no function stands in either. **Today:** `Unsupported_Kd` at the implementing Type's `Self is ..` since R7-M834 (Q-1814); accepted before. **Cause:** the contract graph of the implementation is past the limit of 32 levels (`TyCtxt.HandedBound`), as at each call of it by its own name.
- **Programs, 2:** `artifacts/units/q1814/x/p/{gvc,gvm,gvkc,gvkm}-{gives,takes}-r`: "a turner gives the key that a place's function gives back"; the place is `Copy`, for it borrows its function, and the caller gives a function besides that gives such a place or takes one by `uniq`:

  ```kimi
  contract Grp
      associate Place{origin o} is Copy for ref{o}/Self
  contract Turn<E, F is Grp>
      func turn {origin u} (self: ref/Self, q: ref{u}/i32, f: ref{u}/F, s: () -> Option<F.(Grp).Place{u}>, p: ref/F.(Grp).Place{u}) -> E
  // First gives `p.f@follow(q)`, where Place holds a `ref{o}/((ref{o}/i32) -> ref{x}/i32)`
  ```
  **Right by SPEC:** valid; its caller is told by the function `s` (dev refuses the harm in the body). **Today:** `IncompatibleContractImplementation_Kd` at `Self is Turn<..>` since R7-M834. **Cause:** of a place that a caller may know to be `Copy`, `Binding.LoansOf` counts nothing that comes to the Origins that it names, not even by such a function.
- **Why it is not fixed:** nobody nests a Type 33 levels in a family that an implementation is shown, nor gives a turner both a borrowed function and a maker of such borrows. The first limit is located; in the second, `s` or the `Copy` can go.

## UC209 A Type, a table or a circle past one of the compiler's limits, and the records beside the limit

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (rows of PLAN): a Type over 40 levels high, G1169 `r7-start/p-plan12/G1169-1`, G1612 the test row `c5-height`, G1917 the test rows of `TypeHeightLimitTest` (41 heirs' levels); a closure of premises past its rounds or its size, G1601 the test row `rev-cfx-u` (79 `.Next`), G1887 `o639-e/twins/ad/ad-lim`, G1906 `o639-e/twins/a1a/lim-map-x`, G1907 (by reading), G1918 `o639-e/twins/a4/lgu-{ovu,ovb}`, G1919 `o639-e/m-addendum-a4-2/p/try`; a premise over a Function Type with a pair in it, G2627 `g2437/review/r11/p/x2-{qh,nst-qh,sspec}-v`.
- **Right by SPEC:** one resource failure, and beside it only what does not rest on it (8.3.3 Limits, 23.1.2).
- **Today:** (dev 1c10f4b8a) the limit's record stands in each; beside it a second record at a use (`TypeHeightLimit_Kd` 43:15; `TypeMismatch_Kd` and `UnprovenConstraint_Kd` at `lgu-*`; `TypeMismatch_Kd` at `x2-*`), or an independent one is missing (`c5-height`, `rev-cfx-u`, `lim-map-x`).
- **Why it is not fixed:** nobody writes such heights and chains; every program is refused with a true record. Which dependent records are given is the implementation's own (23.1.2). The rows `c5-height` and `rev-cfx-u` are `Explicit` with the number of their PLAN row: it becomes this entry's.
- **Also** (was PLAN G2491, G2502): a borrow 20 borrows deep behind a handed callable (`artifacts/units/retention-structure/p/deep{20,31}-hand-v`), and `artifacts/units/g2409/attack-o1/p/fx-own-as-n-v`: `OwnershipDepthLimit_Kd` on valid programs.

## UC210 Time that doubles with each level, or grows with the square of a length, where nobody writes the size

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs, doubling** (CPU seconds of one `check`, once each, beside other runs; an empty program takes 2.4):
  | What doubles (row) | Program | Sizes and CPU seconds |
  | --- | --- | --- |
  | a Closure that holds the one before, in a function with a Type parameter (G3261) | `r7-start/p-f7/cres*` | 12, 16, 18, 20, 24 links: 2.6, 3.1, 4.0, 7.6, 81.5; without the parameter 24 links 2.6 |
  | a call over a Tuple of Tuples (G2402) | `root-relations/rr1c2/fix2/p/lkv-refleaf-n20`, `lk-n26` | 20, 26 levels: 2.8, 18.4 |
  | a premise over a chain of projections (G3448) | `b-1225n/dag/full-14`, `-17` | 14, 17 levels: 3.3, 5.3 |
  | a pair's result handed through nested calls (G3462) | `f-repairs/f-pairres/rv/p/na20-v`, `nb20-v` | 20 levels: 16.2, 29.7 |
  | conformances that ask one another (G1896) | `f-repairs/rows2/pb/t-cross-8`, `-12` | 8, 12: 3.5, 6.7 |
  | `match` in `match`, a text that does not parse (G3609) | `f-repairs/rows2/pb/t-omatch-n*` | 14, 18, 22 levels: 2.7, 4.2, 10.5 |
  | a circle of conformances that no way leaves, each asking the next one by two conditions (G3109) | `artifacts/units/harm-rows/p/g3109-none{4,6,8,10,12}-i` | 4, 6, 8, 10 conformances: 3.2, 3.7, 5.2, 11.9 s; 12: over 32 s; with a way out (`g3109-way*-v`) 2.6 to 2.9 s at every size. Refused rightly. Cause: a proof that rests on an open obligation is not kept (`ProofInRequest`); a rule for it: `artifacts/units/harm-rows/units.md`, 2 |
  | a pattern without a slot (a ladder of aliases over a struct) that misfits at every leaf | `artifacts/units/f-repairs/q1930/rv/p/l3-mis*` | 16, 20 levels: 2.4, 4.5; 24: over 15 |
  | a generic function handed as an argument to `((T, i32)) -> i32` over a Tuple doubled at each level | `artifacts/units/f-repairs/q1930/rv/p/m-fref*` | 18, 20, 22, 24 levels: 3.5, 4.9, 7.8, 14.5 |
  | a `var` of a Tuple doubled at each level, lent by `uniq` or assigned: each place of an untyped `var` has a region of its own, so its Type is no longer shared (by reading) | `artifacts/units/f-repairs/q1930/rv/p/m-uniq*`, `m-assign*` | 14 levels: 19.1, 4.5; 18: over 60 |
- **Programs, a length** (for UC148): a circle of 400 raw borrows, each asked for `Owned` (G2319: 28 s when written); 200 and 400 of one projection, callback or call (G2322: 7 to 9 % slower); 100 and 200 supplies of one Closure (G3084: 25 s when written); 64 exclusive captures (G3203); a circle of 800 regions (G3213: 9.6 s when written); 800 and 1,600 definitions, each bound to the last one's item (G3535: 7.4; 11.1); 2,048 slots of one `let` (G3798: 1.5 s when written); 500 specializations of one function (G3880: 10 ms); 64 nested calls whose overloads are all refused (G3951: 1.17 times).
- **Right by SPEC:** valid, but for G3609 (its text does not parse) and `lb-chu*`.
- **Today:** (dev 1c10f4b8a) accepted, slowly.
- **Why it is not fixed:** nobody writes such depths and lengths, and each check of the sizes named ends. **To be known:** a depth that doubles ends at no size a little larger (G3609 did not end at 40 levels), and if that is read as "a compiler that does not end", these are of group H5 of `rows/study.md`.

## UC211 An empty holder made in a callback without a written result, asked at a shorter lifetime

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G3816): `f-repairs/rows2/pb/q01-invres-i`: `rI(func [a, w] (x) => mkI(a), w)`, where `rI` asks for `F is Callable<owner, (V) -> Inv<V{h}>>`, `mkI` makes an `Inv<V{oa}>` and `w` lives shorter. 160 of its kind: `ob/n8/carried/g3816.lst` (they declare a lifetime in a Constraint, no text of today).
- **Right by SPEC:** INVALID (15.6.5, 15.8.2).
- **Today:** (dev 1c10f4b8a) accepted by Q-1472's compiler (dev refuses the text itself, `MissingOriginBinding_Kd` 10:27); with the result written `UnprovenOriginRelation_Kd` 15:12, rightly.
- **Why it is not fixed:** the value is made new from something that lives longer and nobody else holds it, so nothing can be stored through it; a value that existed before the call is refused (168 of 168). No harm.

## UC212 A function value made in a callback whose input only a lasting borrow could enter

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G3807): `ob/n8/rv1582b/p/{q05-contra-finite-v,y27-fn-called-first-v,y37-named-called-first-v}`: a callback names the lifetime of its own local in the input of the function that it gives back; the caller hands it any borrow.
- **Right by SPEC:** INVALID .86 (15.8.2). **Today:** (dev 1c10f4b8a) accepted.
- **Why it is not fixed:** the function reads what it is given and keeps nothing. No harm.

## UC213 A nested function taken as a value while its premise is not proven, and never called

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G2652): `g2309/r6/p/val-plain-q`: `func u(p: Option<ref{b}/ref{a}/i32>) => ()`, `let g = u`.
- **Right by SPEC:** INVALID (15.3.4, "each use of the function"). **Today:** (dev 1c10f4b8a) accepted; a call through `g` is refused.
- **Why it is not fixed:** a value that nobody calls. No harm.

## UC214 A borrow of a raw Place whose lifetime two empty locals bound

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G2702): `g2199/u1/chain/ra/{ra,ra-var}`, `g2309/gate/fam/vtn-{par,both,two,nest,via,zk}-x-i`.
- **Right by SPEC:** INVALID by its reader (.85); a lifetime between the two bounds exists (`t`), so one word more would be needed. **Today:** (dev 1c10f4b8a) accepted, now in the `let` form as in the `var` form.
- **Why it is not fixed:** the borrow comes from `unsafe` code and nothing is ever put into the two options. No harm.

## UC215 A condition of a conformance over an item of a wrapper that is written there

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G1825): `f-repairs/rows2/pb/k34-condown-v` (`Self is Whole when Wrap<A>.(HasItem).Item is Copy`), `o639-e/twins/a1c/a1c-rec`.
- **Right by SPEC:** VALID (8.8.1: "projections"; the row's blind word). 7.5 refuses such a subject for a function, since it only says again what the wrapper's own binding says; one sentence would do so here.
- **Today:** (dev 1c10f4b8a) `InvalidConstraint_Kd` 8:24; 16:21. **Way out:** the condition on the parameter (`k34-condplain-v`, `k34-condparam-v`), accepted.
- **Why it is not fixed:** the author writes `A is Copy`. No harm.

## UC216 Two conditional conformances kept apart by a Constraint that mixes an identity with a Contract

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G1905): `o639-e/twins/a1a/mix-{d,x}` (`A is not i32 or K`, no text of today).
- **Right by SPEC:** VALID (8.3.2). **Today:** (dev 1c10f4b8a) refused.
- **Why it is not fixed:** no line says what it is for. No harm.

## UC217 A pair handed to a function that asks at its lifetime what the pair's value takes

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G1934): `f-repairs/rows2/pb/r11-g944ovl-v` (`CallOriginRelationTest`, tw-g944-e): `U is Eats<ref{q}/i32>`, `a: s2{q}/U` with `{origin q}` in the header, the caller's premise at `static`.
- **Right by SPEC:** VALID by its row. **Today:** (dev 1c10f4b8a) a located `Unsupported_Kd` at the call.
- **Why it is not fixed:** an aborting helper over a pair; no line. No harm.

## UC218 A function that learns from a Contract's own clause that a pair is a borrow

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G2207): `f-repairs/rows2/pb/q02-peek-v`; the test rows tw-inh-v, tw-child-w (`PairCaseTypeTest`).
- **Right by SPEC:** VALID (the owner's O-784 (A)). **Today:** (dev 1c10f4b8a) a located `Unsupported_Kd`, by the owner's O-1169 (A). **Way out:** the clause at the function (`q02-peekown-v`), accepted.
- **Why it is not fixed:** one line more in the header. No harm.

## UC219 A specialization of a body over raw storage that calls itself

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G2645): `g2594/review/p/A1-dir-v` to `A6-val-v`, `g2636/p/op-spec-v` (no text of today: `UnsafeBlockRequired_Kd`).
- **Right by SPEC:** VALID; the INVALID witnesses are closed. **Today:** (dev 1c10f4b8a) a located `Unsupported_Kd` at the specialization. When that limit goes, the function needs a record.
- **Why it is not fixed:** raw storage with a recursive original and a specialization that knows its part. No harm.

## UC220 The records beside premises that contradict each other

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (rows of PLAN): `T is i32` with `T is string`, G3260 `r7-start/p-b12/{prem-bool-ord,tg-errT,s-errT}`; a head that a premise fixes twice, G1898 `o639-e/twins/a2/a2r-mono-conf{,-p}`; G1910 `o639-e/twins/a2/a2s3-conf`; two spellings of one operand, G2172; a Contract whose own clauses contradict each other, G3820 `ob/n8/rv-s2b/p/{q-X_it,q-X_ww,u-X_st,u-A_st}-bb-n`; and of G1913 `f-repairs/q1760/{d,b/p}/*`.
- **Right by SPEC:** the premise error, at the premises that meet, and each independent failure (8.2.3, 23.1.2).
- **Today:** (dev 1c10f4b8a) the premise error stands in all of them; its line moves with the order of the declarations (G1898), or a mismatch beside it is missing (G3260 (1), G3820) or too many (G3260 (2), G1910).
- **Why it is not fixed:** what holds under a contradiction has no meaning to an author, who mends the premises first. No harm.

## UC221 A lifetime's name that is refused, or that hangs on a misspelt Type, met again

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (rows of PLAN): G2183 with G2184 (a slot named through the Name of a local, a function or a declaration whose Type failed; one rule) `r7-start/p/set-failed-i`, G3772 `ob/c3/rv5/p/ofp-0`, G3870 `simplify-nested/rv/p/v05`, G3886 `simp/rows/rv4/p/{j-E-restate,g-out-two}`, `simp/q1701/rv/p/r1-duplicate-i`.
- **Right by SPEC:** each independent slip has its record (23.1.2).
- **Today:** (dev 1c10f4b8a) a second `InvalidOriginBinding_Kd` or `MissingOriginBinding_Kd` that rests on the first record, or the second of two slips is told after the first repair.
- **Why it is not fixed:** in everyday form each has one record (`k23-slot-i`, `k23-holder-i`, `k17-override-i`). Every program is refused with a true record.

## UC222 A slip deep in a call, told twice, or a second one told later

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (rows of PLAN): G3112 `g2977/impl7/p/fc` (k1, k2, k4, k8, k10), G3702 `f-repairs/etjoin/p/bad3-arg-*`, G3307 `r7-start/rv-c2rw2/s8-a`, G3276 `r7-start/p-c4miss/cp-arg`, G3328 `r7-start/gen-ind/keep/f12-result-slot`.
- **Right by SPEC:** 23.1.2. **Today:** (dev 1c10f4b8a) `NoApplicableOverload_Kd` at the call beside `UnresolvedBinding_Kd` at the name (the first two), or one of two.
- **Why it is not fixed:** in everyday form each has one record (`k21-*`, `k35-*`).

## UC223 Two associated Types that are each written as the other

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G3531): `f-repairs/g3496/rv/p/mu-*`: `associate C.X is B.(C).X` in A, `associate C.X is A.(C).X` in B.
- **Right by SPEC:** an error at every member of the circle (8.5.1, 8.3.3). **Today:** (dev 1c10f4b8a) `InvalidAssociatedType_Kd` at the member read first, alone; the others after it is mended.
- **Why it is not fixed:** nobody writes one Type's item as the other's and back; the record is true.

## UC224 A bare Property that two aliases open at two Types

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G3520): `f-repairs/bareacc/p/a-two-i`: `alias Box<A>.G`, `alias Box<B>.G`, then `n`.
- **Right by SPEC:** an ambiguity (18.2.2). **Today:** (dev 1c10f4b8a) a located `Unsupported_Kd` (beside PLAN G633).
- **Why it is not fixed:** refused at the right place under another name.

## UC225 A conformance whose condition names a lifetime that nothing at its use chooses

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G3851): `k-owner/simplify/when/w1` to `w4`, `k-owner/simplify/spec-text/rv-1228b/{a2,a3,n8,n9}-*`: `Self is Mark when T is K<Cur{n}>` beside `Self is K<Cur{origin n}>`.
- **Right by SPEC:** silent; the sentence for a hidden Origin of 15.3.4 taken one step further would refuse the declaration. **Today:** (dev 1c10f4b8a) accepted; each use `UnprovenConstraint_Kd`.
- **Why it is not fixed:** no line; no use is ever wrong.

## UC226 A Case or a function through a Type parameter that a clause makes one known Type

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G3699): `f-repairs/rows2/pb/m08-known-v`, `k-owner/w694/spec-ab/p/{b06,b07,b08,b20}*`: `X is Option<i32>`, then `X.None`, `X.Some(v)`, `X.init(v)`.
- **Right by SPEC:** silent for a Case and a static function; 6.3.2 refuses `X.init`. **Today:** (dev 1c10f4b8a) `UnresolvedBinding_Kd` for the first three, `X.init(v)` accepted.
- **Why it is not fixed:** the author writes the known Type. No harm.

## UC227 Two functions of one Name that a denied identity tells apart

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G3985): `k-owner/o1338/p/pat`: `out<V, X>(x: ref/V, y: ref/X)` with `V is not X` beside `out<V>(x: ref/V, y: ref/V)`, called where `P is not Q`.
- **Right by SPEC:** 10.1's exception does not say it. **Today:** (dev 1c10f4b8a) the second runs.
- **Why it is not fixed:** no run gave a wrong value, and no line says what the two are for.

## UC228 Small things of the records over forms that nobody writes

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Today:** on dev 1c10f4b8a, as each line says. **Why it is not fixed:** no line says what such a program is for, and no run has shown harm.
- G1131 `r7-start/p-plan12/G1131-1`: an override's own located limit is not told where its original is refused (the original's is).
- G2817 `rs-7/c1b2/p3/i7-body-i`: the text of a true record names a lifetime that one case of the pair does not have.
- G2941 `g2878/prop/p/lay3-v`, `leave-body/p/lay4-i` (no text of today): Fields without a written Type that read one another share one body key; 768 pairs with equal verdicts.
- G1864 `o639-e/twins/{co-self-apart,a1b/a1b-c1-atom}`: a conformance whose argument is another Type's inferred item, refused with two or three records.
- G1876 `f-repairs/rows2/pb/y01-specres-i`: a specialization that gives another Type and the other lifetime is told the lifetime alone (`UnprovenOriginContract_Kd`); the Type alone is told rightly.
- G1871 `f-repairs/rows2/pb/r03-wrap-i`: `5000000000@wrap<u64, u32>` has `InvalidNumericLiteral_Kd` beside `InvalidWrapConversion_Kd`.
- G3253 `r7-start/p-hands/lp-str-i`, `f-repairs/rows2/pb/r09-plusclause-v`: `V is LeftAddable<string>`, which no Type can meet, has `InvalidConstraint_Kd` at the clause; by the row's blind word the clause alone is no failure.
- G2317 `g2245/impl/p3/0616`, `0832`, `0580`: `UnprovenConstraint_Kd` 14:16 alone; the second failure of the call shows after the first is mended.
- G2920 `percall-leak/lim-v.txt` (67 programs; three run): a lifetime's record beside a located `Unsupported_Kd` (`dl-oi-vb-b-s-v` 45:24), or the limit alone (`om-lc-a-n-m-1-v`).

## UC229 A callback over a pair's wrapper, handed to a pair function

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Programs** (was PLAN G2425): `g2158/a1/impl/p/fr-prem-v`, `fr2b-v`; INVALID twins `fr-prem-i`, `fr2b-i`.
- **Right by SPEC:** VALID (15.3.2, 15.3.4): the wrapper's own formation gives the callback its premise.
- **Today:** (dev 1c10f4b8a) a located `Unsupported_Kd` (15:12, 16:12). The row's witness `fr-ctl-v`, without the pair, is accepted; the twins are refused.
- **Why it is not fixed:** no line says what the program does. No harm.

## UC230 A pair computed over a list written in place, compared with a pair of literals

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G3110): `f-repairs/rows2/pb/r05-pairlong-v`: `numbered(first([5])) == (5, 3)`; also `g2977/impl7/p/rows` 12:14, 13:22, 16:24.
- **Right by SPEC:** VALID (13.4, 14.9.2 step 3; author's label).
- **Today:** (dev 1c10f4b8a) `NoApplicableOverload_Kd` 4:8. **Way out:** the list in a variable (`r05-pairlongvar-v`), accepted.
- **Why it is not fixed:** nobody takes the first item of a list that is written in place. No harm.

## UC231 Two conformances to one Contract that only an endless Type could make one

- **Paths** (a path without `artifacts/`): below `artifacts/units/f-repairs/rows2/conv/p/`; those that begin with `f-repairs/rows2/pb/`, and the `.lst` and `.txt` lists, below `artifacts/units/`.
- **Program** (was PLAN G1891, by reading): `struct G<A, C>` with `C is Option<A>`, `Self is Box<A>` and `Self is Box<Pair<i32, C>>`.
- **Right by SPEC:** the two never meet (8.9.1 step 2). **Today:** (dev 1c10f4b8a) `MayUnify` answers "may meet"; whether a record follows is not known (my `r12-twoconf-v` fails for two `put` of its own).
- **Why it is not fixed:** no line says what the struct is for. No harm.

## UC206 Beside the limit of proofs the order of two declarations decides

- **Program:** `artifacts/units/h5/rv/p/ord-req1-q` (accepted) and `artifacts/units/h5/rv/p/ord-req2-q` (`AnalysisLimit_Kd` 2417:5): a Contract of about 1,000 associated Types; only the order of two `associate` lines differs.
- **Right by SPEC:** 8.3.3: whether a limit is reached "never depends on the order of checks".
- **Why it is not fixed:** the longest everyday chain asks 64 proofs, the limit is 1,024; an emptied table for each proof would cost every program.

## UC207 Two false `TransferRequired_Kd` beside the limit of proofs

- **Program:** `artifacts/units/h5/rv/p/lim-ord1-q`: a Copy answer that was made at the limit is kept for the pass. Dev does the same at its height limit.
- **Why it is not fixed:** the program has its true record beside them and stays refused.

## UC232 A function value whose clause ties an Origin that none of its inputs names

- **Program** (was PLAN G3956; `artifacts/units/f-repairs/q1720/sd/d2-v`):

  ```kimi
  contract Src
      associate V{origin p}
  struct Num
      Self is Src
      associate V{_} is i32
  struct Fr
      Self is Src
      associate V{origin p} is ref{p}/i32
  func same<K is Src, s/T> {origin q} (a: s{q}/T, b: ref/i32) -> i32
      s is owner or ref
      K.(Src).V{q} is ref{b}/i32
      return 1
  func use(y: ref/i32) -> i32
      let f: (i32, ref{y}/i32) -> i32 = same<Fr, owner/i32>
      return f(1, y)
  public func main() => ()
  ```

  Further programs of the cause, below `artifacts/units/f-repairs/`: `q1718/rv3/{n1-i,n1w-i}`, `q1720/rd/{r04-i,r14-i}`,
  `q1720/hl/{idc-v,ids-v}`, the example's `h` of 15.3.7; with an untyped literal at the slot: `q1720/rv/{e1t,e2t,e1g}-i`,
  `q1720/rv4/l-open-none-v`.
- **Right by SPEC:** VALID (15.3.6: a variable without a candidate, or a `var`'s region whose candidate is `static`, stays an inferred
  region, and the relation only constrains it, 15.6.5). SPEC 15.3.7 shows it as a valid example
  (`let h: (i32, ref{y}/i32) -> i32 = same<Fr, owner/i32>`).
- **Today:** `UnprovenConstraint_Kd` where a function value's fit asks the identity or the Contract's argument (what Q-1720, W-723,
  leaves). **Way out:** the direct call, which proves both (DECISIONS R7-M789).
- **Cause:** the region of the value's fit is hidden; the clause is not proven over it.
- **Why it is not fixed:** no everyday program. No harm.

## UC233 A Closure's header that needs two lifetimes of the body around it to be one
- **Program** (`artifacts/units/f-repairs/g4031/rv/p/d-clohead-main-v`):

  ```kimi
  struct Same<A is B, B>
      public let a: A
      public let b: B
      public init(a: A, b: B)
          self.a = a@move
          self.b = b@move
  public func main()
      let a = 3
      let b = 4
      var x = a@ref
      var y = b@ref
      let f = func [] (s: Same<ref{x}/i32, ref{y}/i32>) -> i32 => s.a@follow
      let r = f(Same.init(x, y))
      Console.writeLine("\(r)")
  ```
- **Right by SPEC:** VALID (8.2.3: the identity is a relation of two regions of the body, and both are open, since `x` and `y` are `var`); it prints `3`.
- **Today:** `UnprovenConstraint_Kd` at the header (dev 3f3115072; Q-1860 does not change it). **Way out:** `Same<ref{x}/i32, ref{x}/i32>`.
- **Cause (by reading):** a Closure's header is formed as a declaration, whose clauses are proven from premises alone; the regions that it names belong to the body around it.
- **Why it is not fixed:** nobody writes a struct whose clause makes its two Type parameters one Type and then names two lifetimes for them in a Closure's header. Run on dev and on Q-1860, Release and Debug: refused, no harm.

## UC234 A virtual call whose argument is a Generic struct with a clause between its two arguments
- **Program** (`artifacts/units/f-repairs/g4031/rv/p/d-overid-v`):

  ```kimi
  struct Same<A is B, B>
      public let a: A
      public let b: B
      public init(a: A, b: B)
          self.a = a@move
          self.b = b@move
  open struct Reader<T>
      public init() => ()
      public virtual func read(self: objref/Self, s: Same<T, T>) -> i32 => 1
  struct Own {origin w} : Reader<ref{w}/i32>
      public init() : base() => ()
      override func read(self: objref/Self, s: Same<ref{w}/i32, ref{w}/i32>) -> i32 => s.a@follow
  func run(x: ref/i32) -> i32
      let o = Own{x}.init()@obj
      return o.read(Same.init(x, x))
  public func main()
      let x = 3
      Console.writeLine("\(run(x@ref))")
  ```
- **Right by SPEC:** VALID (8.2.3: `T` is one Type, so `Same<T, T>` is well formed); it prints `3`.
- **Today:** `UnprovenConstraint_Kd` at the call `o.read(..)` (dev 3f3115072; Q-1860 does not change it). **Way out:** a struct with one Type parameter.
- **Cause:** not traced; the clause of `Same<T, T>`, with `T` the base's `ref{w}/i32`, is not proven where the call reads the header through the derived struct.
- **Why it is not fixed:** as UC233: the clause makes the second Type parameter useless, so nobody writes it. Run on dev and on Q-1860, Release and Debug: refused, no harm.

## UC236 Two Types that differ only past a million characters of their names

- **Program:** `artifacts/units/f-repairs/q1864/rv/p/diff-last-18-i`; in steps: `struct S0<T>` with a Tuple `(T, i32)` and one `(T, i64)`, then 18 structs that each hold the one before over `(T, T)`; one innermost Tuple is assigned to the other.
- **Right by SPEC:** INVALID (3.8), told at the assignment with both Types, `i32` against `i64`.
- **Today** (Q-1864): the right record at the right place, but both Types are cut in front of the difference, so the text shows the same words twice; before it showed the two ends.
- **Cause:** `DiagnosticLimits.TypeText` (DECISIONS BU-315): what comes past 1,048,576 characters is the elision mark.
- **Why it is not fixed:** nobody writes a Type whose name has a million characters. 16 levels show the difference as before. No harm.

## UC237 Three hundred records with Type names of a million characters each

- **Program:** `artifacts/units/f-repairs/q1864/rv/p/many16-i`; in steps: 300 Constraints that fail over a struct of 16 doubled levels.
- **Right by SPEC:** INVALID, each told; it is.
- **Today** (dev a14210727 and Q-1864 alike): the right records, but 1.2 GB of memory (1.7 GB with 30 levels, which dev could not end).
- **Cause:** each record keeps its whole texts until the end of the check.
- **Why it is not fixed:** as UC236; it ends in seconds with the right records. No harm.

## UC239 Two contradictory Callable premises, of which none can be met

- **Program:** `artifacts/units/g4100/q1855/rv1/p/c-contra-q`: `F is Callable<() -> ref{a}/i32>` with `F is not Callable<() -> ref{b}/i32>` where `a outlives b`.
- **Right by SPEC:** no callable can satisfy both (8.10, DECISIONS R7-M867), so nobody can write a call of it.
- **Today:** (with Q-1855) `InvalidConstraint_Kd` 1:6; dev before it accepts the declaration.
- **Why it is not fixed:** unrealistic. No harm.

## UC240 A clause that makes two Types one, between two finished borrows, at a place that may be shortened

- **Program:** `artifacts/units/f-repairs/g4031/w756/grid/cov-let-let-{let,var,arg}`: `let j = if c => o@move else => like(m@ref)` with `like<T, U>(u: ref/Option<U>) -> Option<T>`, `T is U`, and o, m `Option<ref/i32>` of two locals.
- **Right by SPEC:** INVALID (8.2.3 with 15.3.6: the two borrows are finished and are not one Origin), as its contravariant twin is refused (a blind reader .85, the third reviewer .7).
- **Today** (dev and Q-1860 alike): accepted.
- **Why it is not fixed:** no harm: the Loan of m goes into j, and each of eleven programs that would misuse it has its `ComparisonLoanConflict_Kd` (`artifacts/units/f-repairs/g4031/w756/loan.tsv`, `artifacts/units/f-repairs/g4031/rv3/cov-*`). A mend would refuse programs that dev accepts and that do no harm, so it is a candidate for a revision of the text, not of the compiler.

## UC242 A table that forms nothing, whose value is a choice between rows of short Cases, has one record too many

- **Program:** `artifacts/units/f-repairs/g3111/p/none-joinrowtable-i`: `let xs = [1: (if true => [.On] else => [.Off]), 2: []]`.
- **Right by SPEC:** INVALID, with one record at each Case.
- **Today** (Q-1866): one at each Case, and `UnresolvedBinding_Kd` at the table, which rests on them; the same in a list has the two alone.
- **Cause:** `BindWithoutType` binds the choice a second time under the failed table, and its row then rests on itself.
- **A second program, the same kind:** `let xs = if c => func () => [.Off] else => func () => [.On]` (`artifacts/units/f-repairs/g3111/review/`): one `UnresolvedBinding_Kd` at each Case, right, and one more at the `let`, which rests on them (before Q-1866: two, at the lists); the same with `else => return`, and in `[func () => [func () => [.Off]]]` at the outer list. With `[missing]` in the place of `[.Off]` there is none too many. Cause, by reading: the inner list rests on its Case and has no failure of its own, and `PartFailed` reads a literal by its own failure alone.
- **Why it is not fixed:** the program is refused rightly; no harm, and nobody writes it.

## UC243 A callback that gives its input back, or ties two parameters of a function, beside an empty first argument

- **Program:** `artifacts/units/f-repairs/q1472/b/r763/{ref,obj,deep}-one-over-empty-v` (`Q` below is `artifacts/units/f-repairs/q1472`; the other names lie beside it), `uniq-one-over-{none,empty}-v`, `owe-fun-{none,empty}-v`, `res-fun-none-v`: `func mk<T, V>(h: Option<T>, f: (T) -> V) ..`, called `mk(.None, func [] (p: ref/ref{b}/i32) => p)`, and T's Origin is fixed by a `uniq` beside it later.
- **Right by SPEC:** VALID by their author (15.3.6, 10.8), not blind.
- **Today:** refused, on dev 94ce3bcf4 and with Q-1472 alike, with the same record: the call's first solve gives T's place the value of the callback's result (`RecordOpening`), and the later use cannot take it back.
- **Why it is not fixed:** nobody would write one of them as it stands; the everyday form, an empty index of items with a key borrowed from the item (`Q/b/rvm3/key-{empty,none}-v`), is accepted since Q-1472. No harm.
- **Way out:** the first argument's Type written at a local.

## UC244 A cast to a function that takes any reference, asked of a view that shows one with a fixed Origin, or one that ties two Origins

- **Program:** `artifacts/units/q1800/u4/rv/p/c02-static-taker`:

  ```kimi
  open struct Base
      public init() => ()
  struct Slot<U> : Base
      public var value: U
      public init(value: U) : base() => self.value = value@move
  group Numbers
      public let five: i32 = 5
  func f(view: objref/Slot<(ref{static}/i32) -> ()>)
      let n = 6
      if view as slot: objref/Slot<(ref/i32) -> ()> => slot.value(n@ref)
  public func main() => ()
  ```
- **Program, one more case:** `artifacts/units/f-repairs/q1873/b/rv/p/k01-castsame-v` (also `k02-castsamehead-v`, `k03-castbase-v`): `if h as w: objref/Hold<(uniq/Array<ref/i32>, ref/i32) -> ()> => w.f(l, v)` over `h: objref/Hold<(l: uniq/Array<ref{x}/i32>, x: ref/i32) -> ()>`.
- **Right by SPEC:** valid: 13.6.5, row 1 of the table (the test decides) and the sentence that a Function Type in the target has its per-call Origins.
- **Today:** `UnsatisfiedOriginRelation_Kd` at `n@ref` (W-764, Q-1800). `UnprovenOriginRelation_Kd` at `v` in the program with two Origins tied. The first review read `k01` and `k02` as INVALID; the SPEC reader reads them as VALID by "A Function Type in the target has the per-call Origins it has elsewhere" (13.6.5), so the name `w` is free. The test at run time is right (0), so there is no harm.
- **Cause:** `Binding.CompleteTarget` gives the name the View Target's own Type where the target is that Type or a base of it; `NamedBase` compares without Origins. The test at run time is right.
- **Why it is not fixed:** no harm, the name may do less than SPEC grants; an object has to be held behind a view with a narrower function than its own.

## UC245 A chain of Types in which each names the next one twice

- **Program:** `artifacts/units/m-conv/p/rp-g3188/atk2/wide12-v`: twelve structs, each of whose clauses asks the next one twice, so 2^12 Types.
- **Right by SPEC:** VALID.
- **Today:** `AnalysisLimit_Kd` since W-759 (Q-1842, dev 951fa3e47); accepted up to W-758. Its INVALID twin `artifacts/units/m-conv/p/rp-g3188/atk2/wide10-i` has the limit too, in the place of its own record.
- **Cause:** the proof of one conformance asks at most 1,024, itself counted (SPEC 8.3.3, Limits; DECISIONS R7-M857).
- **Why it is not fixed:** no harm, and unrealistic code (Agent Rule): an attacker wrote it, and nobody can say in one line what it does. Found by Back, 12-31.

## UC246 An heir that names one key by two Origins, asked for its base's associated Type or a Contract over the hidden part

- **Program:** `artifacts/units/q1852/rv-p1/p/{h1-assoc-hid-v,h2-assoc-hid-v,h2-gives-hid-v}`: an heir that names one key by two Origins (`a outlives b`, `b outlives a`).
- **Right by SPEC:** VALID by their author (the first review of Q-1852 part 1), not blind.
- **Today:** `NoApplicableOverload_Kd`, dev's own: refused for its base's associated Type or for a Contract over the hidden part. The everyday shape (`v-assoc-hid-v`, `v-gives-hid-v`) is accepted.
- **Why it is not fixed:** no harm, and unrealistic code (Agent Rule): nobody writes such an heir.

## UC247 A literal with an element that never returns, beside a callback whose header names an inner Origin

- **Program:** `artifacts/verify/g216a-oracle/progs/{s9_adyn_wev_never,s9_afix_wev_never}`: `run(func [] (p: Array<ref/ref{a}/i32>) -> i32 => 0, [w, stop()])` with `w: ref/ref{b}/i32`, `b outlives a` and `func stop() -> Never`; the same as a Tuple, `(w, stop())` (`artifacts/units/f-repairs/q1472/w763/{n2,m2}`).
- **Right by SPEC:** INVALID, with the one record `UninitializedPlace_Kd`.
- **Today:** that record, and since Q-1472 (W-763) `UnprovenOriginRelation_Kd` at the call beside it, which is false: `[w]` alone is accepted (`n1`). `[w, if c => w else => stop()]`, `if c => [w] else => stop()` and `.Some(w)` answer as before.
- **Cause** (by its twins, not traced): the elements of a literal that never comes to be do not shrink to the header's Type, so the header's own Origin is taken as w's.
- **Why it is not fixed:** nobody writes a literal with an element that never returns; no harm.
- **Way out:** call `stop()` as a statement.

## UC248 An alias whose Type, written out, is longer than an answer of Hover

- **Program:** a ladder of doubling aliases: `alias A0 = i32`, then `alias A1 = (A0, A0)`, `alias A2 = (A1, A1)` and so on, each the pair of the one before (`artifacts/units/f-repairs/q1863/ladder.py`).
- **Right by SPEC:** valid (18.2.1), and accepted. Hover is a service that the language server may offer (23.4), so no answer is wrong; what is wrong is that Hover is silent where it could show the alias's header.
- **Today** (Q-1863): from 13 steps on, Hover over the highest alias answers nothing (`Hover output limit exceeded`), as over a parameter of that Type; before Q-1863 it showed the header. From 17 steps on, the whole file has no Hover (`Hover work limit exceeded`), before Q-1863 too: a Tuple written in a target has a Hover of its own, which writes the same Type out.
- **Cause:** Hover writes a Type out in full, and its limits (`HoverLimits`: 65,536 characters for an answer, 1,048,576 steps for a name) take away the whole answer and the whole file's index, not the Type alone.
- **Why it is not fixed:** 13 steps are a Type of 8,192 parts, which nobody writes. The check itself is not touched: 16 and 17 steps have the same records.

## UC249 A direct call in a pair body, where a relation that only the callee's owner case needs is asked in the caller's ref case

- **Program:** `artifacts/units/f-repairs/hang/tw/{0703-dir,1655-dir}`, generated programs; the concrete twin `artifacts/units/f-repairs/hang/tw/concdir` is accepted.
- **Right by SPEC:** VALID by the reading of Q-1891's builder, not blind.
- **Today** (dev 763; dev's own, not Q-1891's): `ComparisonLoanConflict_Kd`.
- **Cause:** a direct call in a pair body is read at the slot's argument as formed, so a relation that only the callee's owner case needs is asked in the caller's ref case.
- **Why it is not fixed:** no harm; generated programs, no everyday form known.

## UC250 A relation of a requirement over seven pair binders, each of which may be `owner`

- **Program:** `artifacts/units/f-repairs/q1848/rd1/p/bld-7-v`: `func r<s1/T1, .., s7/T7, U> {origin p, origin c1, .., origin c7} (z1: ref{p}/s1{c1}/i32, .., z7: ref{p}/s7{c7}/i32, h: (i32) -> Option<ref{p}/U>) -> i32` in a contract, with `s1 is owner or ref` to `s7 is owner or ref` and `U is (s1{c1}/i32, .., s7{c7}/i32)`; one step for each binder, seven steps.
- **Right by SPEC:** valid (8.15.2, 15.6.1: in each case the inputs give `c1` to `c7` as far as they are present, each outliving p); beyond the bound on cases the compiler should answer with the located limit.
- **Today:** `UnprovenOriginRelation_Kd` at `ref{p}/U` (dev de6a395c6 and 6c204079a); with six binders accepted (`bld-6-v`).
- **Cause:** not studied; by its look the bound on the cases of 8.15 is answered as "not proven" where a Constraint gives U's Type, and as the limit where a result's well-formedness does.
- **Why it is not fixed:** no harm (a valid program is refused), and nobody writes seven pair binders that relate to one Origin.

## UC251 An editor's text that begins with U+FEFF

- **Program:** the open text `<U+FEFF>func one() -> i32 => true`, sent by a client that keeps the byte order mark in its text. No kimi block can show the character. (a) Over a file without a mark. (b) Over a file that has one.
- **Right by SPEC:** valid in both. The open text stands in the file's place (23.4), and its one leading mark is not part of the source text (2.1), so it is checked without it. Every place that the editor is sent should count the character, since the editor's own text has it.
- **Today:** (with Q-1885) (b) is refused (`InvalidCharacter_Kd`), as before, though `kimi check` accepts the file; so is (a) once the client has saved it. In (a) the check is right, the same records as for the file with these bytes. In the editor every place on the first line is one to the left: the record's range (0:21 to 0:25 for `true`, which stands at 0:22) and the place where a quick fix inserts. Hover answers nothing in the whole text. Before Q-1885 the text was refused (`InvalidCharacter_Kd`).
- **Cause:** a client does not say whether it took the file's mark away. In (b) the server takes the text for what stands behind the file's mark, so the content has two, and a second one is refused. In (a) the window keeps the client's text, the compiler the text without the mark; `DiagnosticPlacement` and `HoverState` take a place of the one for a place of the other, and Hover finds other words at its place and gives no answer.
- **Why it is not fixed:** the program is ordinary, the client is not: no client that keeps the mark in its text is known (VS Code 1.151.1 takes up to two away, by its installed code; it was not run), a script that sends a file as it read it would be one. "One mark, whoever holds it" would mend (b), and hide the refusal of a file that really begins with two marks from an editor that takes one away. A quick fix applied there writes one character to the left, which the next check shows. No harm: no program is judged wrongly, and nothing is built from an open text.

## UC252 A header's Origin that an earlier default writes too

- **Program:** `artifacts/units/f-repairs/q1873/a/spec-reading/p/p19-default-i`: `func shown {origin a} (count: isize = emptyLength<ref{a}/i32>(), first: ref{a}/i32) -> isize => count`; written with `{first}` in the default, `p20-defaultmended-i`.
- **Right by SPEC:** INVALID, by case 2 of **Superfluous declarations** (15.3.4).
- **Today** (Q-1873 part A): refused (`InvalidOriginBinding_Kd`), and `{first}` cannot replace `{a}` there (`MissingOriginBinding_Kd`). The older place, `first: ref{origin a}/i32`, is refused since HO-D, so that default has no form.
- **Cause:** case 2 takes the input's Name to stand for the Origin wherever else the input is visible, and an earlier default does not see a later input (7.2.3).
- **Why it is not fixed:** no harm, and unrealistic code (Agent Rule): nobody can say in one line what such a program is for.

## UC253 A requirement called in a function whose Type parameter a premise makes a borrow of the caller's lifetime

- **Program** (was PLAN G2258): `artifacts/units/m-conv/p/g2258/p/{g01-direct-idp-proj,g04-nf-idp-proj-d2}-v`: `outer<T>(..)` with `T is ref{o}/i32` makes an `SG<T>` over a local and calls `f<SG<T>, T>(w@ref, y@ref)`, whose parameter is `X.(K<T>).Y`.
- **Right by SPEC:** valid by its author (8.2.3, 15.6). **Today:** `Unsupported_Kd` 16:13, 17:17 (dev 4cd0e9b13).
- **Cause:** the rest of a closed internal error (R7-M659); not traced.
- **Why it is not fixed:** no line says why a function that is generic over `T` pins `T` to one borrow; with `ref{o}/i32` written in the place of `T` it is ordinary. No harm: refused.

## UC254 A virtual slot whose Constraint names a lifetime of its own call

- **Program** (was PLAN G2354): `artifacts/units/m-conv/p/g2278/b2/r/p/r-cst-v`: `virtual func keep(self, x: ref/i32, ..)` with `T is C<ref{x}/i32>`; the heir fixes `T` to `W{static}`.
- **Right by SPEC:** valid by its author (8.3, 6.4). **Today:** `UnprovenOriginRelation_Kd` 19:102; without the heir's override (`r-cst-nod-v`) accepted, native right.
- **Cause:** the override's body is not told that `x` is `static` where `W{static} is C<ref{x}/i32>` holds (by reading).
- **Why it is not fixed:** no line says what a slot is for that can be called at one lifetime alone. No harm: refused.

## UC255 A nested Type named like an associated Type that a false condition takes away

- **Program** (was PLAN G3139): `artifacts/units/joint3/attack3/p/n-cnd-{a,z}-v` (today's notation below `artifacts/units/b-rows2/conv/p/`): `struct Hw<T>` is `Uv` only `when T is C`, `Uv` has an associated `V2`, and `Hw` has a nested `struct V2`; a Field of Type `Hw<D>.V2`, where `D` is not `C`.
- **Right by SPEC:** valid (9.7.3, 8.6.2). **Today:** `AmbiguousBinding_Kd` at the Field (40:26, 9:26), accepted in a header and in a body. Way out: another name.
- **Cause:** `VerifyEarlyProjections` asks the conformance before its judgments are published.
- **Why it is not fixed:** nobody gives one Name to both; UC178 is its neighbour. No harm: refused.

## UC256 A specialization whose Type argument is a projection at a lifetime that only the function's clauses make equal

- **Program** (was PLAN G3864 (d)): `artifacts/units/b-rows2/conv/p/simplify-spec/rv3/p/{wgbv,fc1a}`: `specialize func g<Gx{p}.(G<V{q}>).Item>(..)`, where `g` states `p outlives q` and `q outlives p`; `fc1n`, `fc1o` beside them (`artifacts/units/harm-rows/conv/p/..`).
- **Right by SPEC:** valid by its author (15.6.1, 8.13), not blind. **Today:** `InvalidTypeFormation_Kd` and `UnprovenConstraint_Kd` at the header (61:17, 48:17). The three other forms of the row, a body or an input that uses such a relation, are accepted now (10 programs), their INVALID twins refused.
- **Cause:** the specialization's Type arguments are formed before the original's clauses are premises (by reading; not traced).
- **Why it is not fixed:** no line says why a specialization names `i32` by such a path. No harm: refused.

## UC257 Two overloads told apart by `T is not U`, where one part of both is still open

- **Program** (was PLAN G3358): `artifacts/units/r7-p4t2/gy/cov-ntu-static-p-{rt,tr}-d`: `f<T, U>(a: W<T>, b: W<T>, c: W<U>)` with `T is not U`, handed as `(W<(R, ref{static}/i32)>, W<(R, ref{p}/i32)>, W<(R, ref{p}/i32)>) -> i32` to an overloaded `run`, whose `R` a later argument gives.
- **Right by SPEC:** valid by its author, .76 to .87; its twins `-mx`, `-xm` INVALID .70 by a blind reader (10.5.3 does not say what a slot is that the rest binds in part). **Today:** `AmbiguousBinding_Kd` 9:12; the same with `p, p` or `p, static` accepted since W-757.
- **Cause:** the identity of two open Types whose lifetimes meet in the order `static`, `p` stays Unknown (by the runs).
- **Why it is not fixed:** generated programs; an open identity under `not` beside a second `f` and a second `run`. No harm: refused. (STATUS line 66 names the row.)

## UC258 A `Callable` clause joined by `or` with another one, beside an overload

- **Program** (was in PLAN G3320): `artifacts/units/r7-i2rest/rv5-o1158/or-sig`: `run<T, F>(g: F)` with `F is Callable<(bool) -> T> or Copy` beside `run<F>(g: F)` with `F is Callable<(i64) -> i32>`, handed a Closure `(i64) -> Never` that is no Copy.
- **Right by SPEC:** valid by its reviewer, not blind: the closed `bool` refutes the first part and the Closure is no Copy, so the first `run` is inapplicable (10.8, Unbound slots). **Today:** `AmbiguousBinding_Kd` 12:12 (dev cd2811893; the same with Q-1853).
- **Cause:** a clause with `or` gives no one call signature (10.5.2), so its closed parts are not judged while `T` is open.
- **Why it is not fixed:** no line says what a function is for that takes a job or anything that is Copy. No harm: refused.

## UC259 A source that is a named pipe

- **Program:** `kimi check \\.\pipe\A.kimi`, where another program writes `func one() -> i32 => 1` into the pipe.
- **Right by SPEC:** nothing says that a source must be a file on a disk; the text is valid.
- **Today:** (with Q-1894) `SourceReadFailed_Kd`, a failed read; before it the pipe was read to its end.
- **Cause:** `DiskReader` asks the open file for its length before it reads, and a pipe has none.
- **Why it is not fixed:** nobody keeps a source in a pipe: it can be read once, and the editor, the lock and a second command need it again. No harm: the compiler says that it cannot read it.

## UC260 Two library projects in one folder whose name one graph writes in two cases

- **Program:** `Lib/A.kimiproj` and `Lib/B.kimiproj` share one folder with `main.kimi`; the application names `../Lib/A.kimiproj` and `../LIB/B.kimiproj` (Windows). A record in B alone gives `LIB\main.kimi` in `sources` of `kimi check --Format json` and `Lib\main.kimi` in `inputs`.
- **Right by SPEC:** the schema says that an input is spelled as in `sources`.
- **Why it stands here:** two projects in one folder read the same sources, and nobody names one folder in two ways within one program. The hash and the file are right, so no harm. By reading (second review of Q-1886), not run.

## UC261 Two `let` slots of two variables that name each other in different Semantics cases

- **Program:** `artifacts/units/next/ice/p/g3180-a0-s`: one `let` of a Tuple with the slots x, y, `Option<s{v and y}/ref{x}/i32>` and `Option<t{v and x}/ref{y}/i32>`, `s` and `t` each owner or ref, v a `var`'s region, and two callbacks that bound x and y from the other side. `n-ring-third-s` has a third slot beside them.
- **Right by SPEC:** valid (15.3.6, 15.4.4; the four forms with the names written are accepted, `artifacts/units/g3180/att/attack.md`).
- **Today** (Q-1893; valid, unrealistic, harmless now): the located `Unsupported_Kd` at the declaration; before, `CheckFaulted_Kd`. Two slots of one variable that do the same had the limit already.
- **Cause:** x's value is y where t is owner, and y's is x where s is owner. A region is published at one Origin for all cases (DECISIONS R7-M251, R7-M276), and none is exact here.
- **Why it is not fixed:** no harm, and nobody can say in one line what such a declaration is for.
- **Beside it:** `g3180-b4-s`, the same with one binder s in both slots, VALID by its author: refused before and after with `UnprovenOriginRelation_Kd` 21:63 (dev 765); not studied.
- **Way out:** write the Origins in place of x and y.

## UC262 A meet of two inputs' Origins as the Origin of a third, or in a callback among the inputs, written with other Names

- **Program:** `artifacts/units/f-repairs/q1873/b/p/d2-meettwice-v`: `F is Callable<(a: ref/i32, b: ref/i32, c: ref{a and b}/i32) -> ref{c}/i32>` twice, with other Names: two Constraints instead of one, so the call is `AmbiguousBinding_Kd`. `d2-meetval-v`: two values of these two spellings for one Type parameter: `Unsupported_Kd`.
- **Cause:** the comparison without conditions reads a meet's operands place by place. One such Type, also through an alias, is one; so is each use with a Binding (conversion, argument, Callable).
- **Why it is not fixed:** no harm, unrealistic.

## UC263 A literal with two Names where the expected inputs have one Origin, and a result that is invariant in it

- **Program:** `artifacts/units/f-repairs/q1873/b/p/h-twoinv-v`:

  ```kimi
  let f: {origin a} (x: uniq/Array<ref{a}/i32>, y: uniq/Array<ref{a}/i32>, ref{a}/i32, ref{a}/i32) -> uniq{x}/Array<ref{a}/i32> =
      func [] {origin e, origin g} (x: uniq/Array<ref{e}/i32>, y: uniq/Array<ref{g}/i32>, z: ref{e}/i32, w: ref{g}/i32) => x@move
  ```

- **Right by SPEC:** valid (7.7.1: the result's Origins are those that the body gives; e and g are both a at the comparison).
- **Today:** `UnprovenOriginRelation_Kd` at `x@move`.
- **Cause:** `Binding.ExpectedResult` reads the expected result's a as the meet of e and g, which an invariant place does not take. With one Name for all inputs that have the expected Origin (`h-oneinv-v`), at a covariant place (`h-twocov-v`), through a local or with the result written it is accepted. Two more of the same cause (second look, `artifacts/units/f-repairs/q1873/b/rv*/`): `q02-mixinv-v`, one Name beside an input whose Origin is omitted; `q03-staticdef-v`, two `static` inputs beside a borrowed result, given back at a covariant place. The result is read by the inputs before the body; 7.7.1 takes it from the body.
- **Why it is not fixed:** no literal of the form stands in 118,541 stored programs, the library or the examples. No harm.

## UC264 A requirement whose pair may only be `owner`, implemented with its own text

- **Program:** `artifacts/units/f-repairs/q1848/rd/picker-owner-v`: `func pick<s/T> {origin q} (value: s{q}/i32, other: ref/i32, note: Option<s/T>) -> ref{q and other}/i32` with `s is owner`, in a contract and word for word in the struct that conforms.
- **Right by SPEC:** valid (15.3.6, contract comparison: the requirement's own q is a candidate).
- **Today:** `IncompatibleContractImplementation_Kd` at `Self is Picker` (dev bf55eb969 and cd2811893, and with Q-1848). Under `s is owner or ref` the same text is accepted (`b-picker-owner-plain-v`).
- **Cause:** not studied.
- **Why it is not fixed:** no harm (a valid program is refused), and nobody writes a pair whose only case is `owner`.

## UC265 Premises that leave a pair no Semantics, where the first of them leaves one

- **Program:**

  ```kimi
  contract Keeper<s/U>
      s is owner
      func keep(self: ref/Self, x: s/U) -> ()
  contract Stock<s/U>
      associate Room is Keeper<s/U>
  func open<s/U, K is Stock<s/U>>(stock: ref/K, a: s/U) -> ()
      s is ref
  ```
- **Right by SPEC:** invalid (8.3.4: `s` is `ref` by the clause and `owner` by the Contract of `Room`, so no Semantics is left; blind reader .84 to .89): `InvalidConstraint_Kd` at the clause.
- **Today:** accepted since Q-1889 (W-774); refused before. The written-out twin (`K is Stock<ref{a}/U>`) is accepted by every compiler, and the blind words for it are weak (valid, .64). The same with both premises distant (`TypeIdentityTest.WhatAsksForAPairsSetReadsEveryPremise`, rows `need-x`, `union-x`, `written-x`, `written-named-x`; `artifacts/units/g4070/p/low-ask-pair-i`, `artifacts/units/q1666n/s/p/sp/low-w-i`). A direct premise (`K is Keeper<s/U>`) keeps its record.
- **Cause:** the first premise makes `s/U` the Type `ref/U`, so the second is read as `K is Stock<ref/U>`; what a distant premise states of a written Type is not refuted (`ContractSolver`, the facts that a premise supplies).
- **Why it is not fixed:** no line can say what such a function does: nothing can call it. No harm: it has no instance.
- **Two things more** (Q-1862):
  - **One program more:** `V is s/U`, `T is Show<V>` (`s is ref` by the Contract of `Room`), `W is Stock<s/U>` (`s is owner`), and `let y: i32 = x` with `x: s/i32` (a row of `TypeIdentityTest.WhatIsSaidOfAnElementIsNoMoreThanThat`; `q1666n/s/p/sp/low-par-i`): INVALID and accepted, since what is said of `V` leaves `ref` and the second premise is read as `Stock<ref/U>`. With the names the other way round (`T is Show<s/U>`, `W is Stock<V>`) Q-1862 refuses it. No harm; dev accepts both.
  - **The answer depends on the order of the clauses and on the spelling.** Two clauses that leave `s` nothing, and a parameter `ref/U`, which needs `U` to be a value Type in the cases of `s` (8.1.1; over the empty set an Error, 8.3.4): `artifacts/units/m-conv/p/f-repairs/q1666n/table/read/p/ae-idle-v` is accepted on dev and with Q-1862; with its two clauses in the other order (`artifacts/units/f-repairs/g4070/rv2/p/idle-swap-v`) both refuse it, `UnprovenConstraint_Kd` 14:34 at `ref/U`; with the pair named through a projection (`rewrite/q1762-0600-25638/m-conv~p~f-repairs~q1666n~table~read~p~ae-idle-v~proj{1,2}`) dev accepts it and Q-1862 refuses it at the same `ref/U` (19:34). The refusal is right by 8.3.4 (the label VALID overlooked `ref/U`); without that parameter every spelling is accepted (`rv2/p/idle-proj{1,2}-none-v`; O-1255 (A)). Same cause: the first premise leaves `ref`, and the second is read as one on `ref/U`. No line says what such a function does; nothing can call it, no harm.

## UC266 An AI client that closes its input without reading the answers

- **Program:** a client of `kimi csp --Mcp` asks for more than the pipe holds, reads nothing and closes its input, but lives on. The process stays until somebody reads or the client ends: the writer holds the lock that the end needs. As soon as the answers are read it ends with 0; a client that dies breaks the pipe and ends it, too.
- **Right by SPEC:** 23.5 leaves the wire protocol to the implementation. The editors' window waits for its writer as well.
- **Why it stands here:** a client that asks and never reads does nothing for its user, and no answer is wrong, so no harm. Run by the first review of Q-1888 (`artifacts/units/k-owner/csp/stage2/review4/p2.py`: still there after 15 s, then exit 0).

## UC267 A direct call of a function over a pair, whose limit is the implicit Origin of the pair

- **Program:** `artifacts/units/harm-rows-m/p/g2062-v`: `g<s2/U> {origin q} (x: ref{q}/i32, y: s2{q}/U)`, called as `g<s/T>(p, z@move)` with `s is owner or ref`.
- **Right by SPEC:** valid (8.1.2, 15.6.1): y asks for q in the borrow cases of s alone, where q is `(p and o)` (15.3.6, 8.15.2).
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 7:22.
- **Cause:** the solve of the call in the case (`SolveCall`) reads q as p.
- **Why it is not fixed:** no line says what it does. No harm: it is refused, and so are its INVALID twins (`w-ret-i`, `e-ret-i`, 12-13).
- **Was** PLAN G2062.

## UC268 A slot with a pair layer, fitted beside a case in which it is no borrow

- **Program:** `artifacts/units/harm-rows-m/conv/p/g2514/p/{x-pc-e-i,y-bz-e-i}`; the same entry with the limit, `artifacts/units/harm-rows-m/conv/p/g2208/b/twins/{lk-arg,lk-let}-i`.
- **Right by SPEC:** the fit of the slot counts in the cases of the pair in which the slot is a borrow, and in no other.
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 21:19 and 20:23; the limit at 9:9 and 11:9.
- **Cause:** the fit of the pair slot itself is recorded with no Condition on the case of the pair.
- **Why it is not fixed:** no line says what it does; it is refused, so no harm.
- **Was** PLAN G2741.

## UC269 A `let` slot whose own relation names the region of a `var`

- **Program:** `artifacts/units/harm-rows-m/h/g3237-okl-varslot-mklet-cap-v`, `artifacts/units/harm-rows-m/h/g3237-okl-varput-mklet-cap-v`, `artifacts/units/harm-rows-m/h/g3237-okl-vartwo-mklet-clo-v` (six before the rewriting, `artifacts/units/g2090/join/no2/h1/v8`).
- **Right by SPEC:** valid (blind .81 to .86; 15.3.6, 15.6.5).
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 18:42, 18:42, 20:60; accepted before W-644.
- **Cause:** the slot takes the region of the `var` as its candidate, and a nested body reads the candidate; the relation that would hold by itself is lost.
- **Why it is not fixed:** no line says what it does; it is refused, so no harm.
- **Was** PLAN G3237.

## UC270 A call over a `let` slot whose value waits for a `var`, used before the end of the body

- **Program:** `artifacts/units/harm-rows-m/conv/p/region-solution/land2/q/wait-slot-v`.
- **Right by SPEC:** valid (blind .72; 15.3.6).
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 17:14.
- **Cause:** the value is undecided until the end of the body, where only the owner case has one; the ruled price of W-644 (DECISIONS R7-M635).
- **Why it is not fixed:** no line says what it does; it is refused, so no harm.
- **Was** PLAN G3241.

## UC271 A returned Closure that stores through its input, where the region of the input comes from a slot

- **Program:** `artifacts/units/harm-rows-m/conv/p/repairs/g3429/rd/p/nr-dir`; with a relation line below a local, so to be rewritten first, `artifacts/units/harm-rows-m/conv/p/repairs/g3429/q1628a/p/{m2ux-v,m2up-i}`, `artifacts/units/harm-rows-m/conv/p/repairs/g3429/rd/p/{lb-v,ld-v,two2-v,nr-slot,lc-v}`.
- **Right by SPEC:** valid (blind .84 to .87; 15.8.2 publishes the source).
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 37:16, at the `return`; the price of the owner's O-1239 (A).
- **Cause:** the input is published at a supplied region as the own Origin of the call, not as the source of the region (`PositionValue`, `HeldValue`).
- **Why it is not fixed:** no line says what it does, and the everyday form is accepted, native right at O0 and O2 (`artifacts/units/harm-rows-m/p/g3473-make-v`: a function makes a small one that puts the chosen line into the slot it is handed). Way out: the slot written at its Origin (`artifacts/units/harm-rows-m/conv/p/repairs/g3429/merge/p/nr-dir-eq`, accepted).
- **Was** PLAN G3473.

## UC272 A nested Closure over a region that has a candidate in the case `ref` alone, or a bound only after the Closure

- **Program:** `artifacts/units/harm-rows-m/conv/p/repairs/g3429/q1630/rd/p/{pc,pc2,pc3,pc5}-v`, `rd/p/pc5-i`, `rd2/p/ucs-v`, `d/p/{pc,pc2,pc5}-w3-v`, `d/p/pc5-w3-i`, `rd2/p/{afo-i,afo-v,afb-v}` there (thirteen; three suffixes are wrong).
- **Right by SPEC:** valid (blind .84 to .90; 15.6.5).
- **Today** (6ddef3ba1): the located `Unsupported_Kd`, 48:9 to 56:13.
- **Cause:** the limit of O-726 (A), which since Q-1630 sees a carried region too; told to the owner by name, 12-26 (O-996 (A); DECISIONS R7-M702).
- **Why it is not fixed:** all were made for tests; refused, so no harm. Ways out, accepted: the slot without the layer of the pair, or not captured (`*-w1-v`, `ucs-w2-v`); the later line before the Closure (`rd2/p/{bef,beb}-v`).
- **Was** PLAN G3502.

## UC273 A virtual whose Constraint names an Origin of the call, called through two views of one lifetime

- **Program:** `artifacts/units/harm-rows-m/conv/p/repairs/g3443/h2/p/{vcopy,vi32,vopt}-v`, `h3/p/{own,base,fn,call,stat,obj,copyown,mark,vdom}-v`, `i/p/vcopy-{var,arr}-v`, `d/p/{lend,price-ident,contra-len}-q`, `k/p/{vf,vi}-v`, `m/p/sets2-v` there.
- **Right by SPEC:** valid (15.3.5).
- **Today** (6ddef3ba1): refused, all twenty: UOR in seventeen, `UnprovenOriginContract_Kd` 16:28 in `vf-v` and `vi-v`; the ways out are accepted. (`sets2-v` names an Origin that its header does not declare, 14:23, and shows nothing until it is rewritten.)
- **Cause:** a Constraint of a virtual that names an Origin of the call fixes every Type parameter that it names, also where no object can tell: the price of the owner's O-1232 (A), named on its page (DECISIONS R7-M710).
- **Why it is not fixed:** all were made for tests: each needs an upcast view and a view of a base object with a local borrow under one lifetime. Ways out: each view its own Origin (`*-way-v`), the Origin of the call omitted (`*-omit-v`), the object made at the Type of the view (`vf-way-v`).
- **Was** PLAN G3521.

## UC274 A call whose region waits on the lower side of a slot

- **Program:** `artifacts/units/harm-rows-m/conv/p/repairs/nocand/rva/p/G2-v-r`.
- **Right by SPEC:** valid (blind .72, weak).
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 23:20.
- **Cause:** the waiting region is not read where the slot is asked whether it is one with a `var` region (`Binding.LocalRegions`).
- **Why it is not fixed:** no line says what it does; it is refused, so no harm.
- **Was** PLAN G3654.

## UC275 A `let` after a `var` whose own declaration makes two of its Origins one

- **Program:** `artifacts/units/harm-rows-m/conv/p/repairs/nocand/wr/p/{N2,N5}-v-r`; refused rightly, `N3-q-r`, `N1-i-r`.
- **Right by SPEC:** valid (author .80; 15.6.5, "read as its candidate").
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 22:53 with 24:20, 24:53 with 26:20.
- **Cause:** the later `let` reads the region of the `var` through its reading cycle and not as the value that the equality fixes (`Binding.LocalRegions`).
- **Why it is not fixed:** no line says what it does; it is refused, so no harm.
- **Was** PLAN G3655.

## UC276 A `let` slot that closes at its declaration beside an earlier one that waits

- **Program:** `artifacts/units/harm-rows-m/conv/p/repairs/nocand/rva/p/P1-v-r`; without the second slot, `artifacts/units/harm-rows-m/conv/p/repairs/nocand/a336/p/P1a-v-r`.
- **Right by SPEC:** valid (author .70).
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd` 25:20, both.
- **Cause:** the slot that closes does not read the one that waits (`Binding.LocalRegions`).
- **Why it is not fixed:** no line says what it does; it is refused, so no harm.
- **Was** PLAN G3656.

## UC277 The 65th pair binder of a declaring chain

- **Program:** `artifacts/units/harm-rows-m/conv/p/rs-1c/m-review/p/res-n-v`: a definition with a body in whose chain 65 binders each mix a borrow with another Semantics. For a declared Type `artifacts/units/harm-rows-m/conv/p/joint3/dev2/read2/b65b/{form-bor-65-65-r-one-v,user-bor-65-65-r-one-i}`, `artifacts/units/harm-rows-m/conv/p/joint3/dev2/read2/mk65/gen-65-65-r-i`.
- **Right by SPEC:** the two `-v` are valid, the two `-i` INVALID (the reader's labels).
- **Today** (6ddef3ba1): the located `Unsupported_Kd` 133:19 at the binder; `UnprovenOriginRelation_Kd` 163:12 where the limit belongs; the two INVALID ones are accepted and do nothing (an empty `main`).
- **Cause:** a binder has its number in one word (DECISIONS R7-M348); the 65th has none, and the relation of its borrow case is read in every case.
- **Why it is not fixed:** nobody writes 65 pair binders in one chain. "No repair now" (the owner, 12-23). STATUS 51 (twice), `Binding.CaseLimits.cs` 98 and `PairCaseTypeTest` 276, 326, 328 name the row and take this number.
- **Was** PLAN G1943.

## UC278 A second conflict of a reborrowed part, of a program that is refused

- **Program:** `artifacts/units/harm-rows-m/conv/p/m-rescope-raw/progs/g787-{nReborrowElemBad,nOwnReadElemBad}`.
- **Right by SPEC:** INVALID; a conflict that does not rest on the first failure should be told beside it (23.1.2, 15.6.5).
- **Today** (6ddef3ba1): `UnsatisfiedOriginRelation_Kd` 5:32 and 4:32 alone.
- **Cause:** rule W reads the parent Loan of a reborrow as its whole holder (`MirBorrows.Reach.Whole`), so the second conflict counts as resting on the first.
- **Why it is not fixed:** no line says what they do; the second record comes when the first is repaired.
- **Was** PLAN G783.

## UC279 A relation of a meet that a published join hides

- **Program:** `artifacts/units/harm-rows-m/conv/p/g2199/u1/review/f/jfin-w1_lb-s`.
- **Right by SPEC:** INVALID (a split label); one more relation of the meet, "the omitted Origin of lb outlives the omitted Origin of mx", fails by itself.
- **Today** (6ddef3ba1): one record, `UnprovenOriginRelation_Kd` 13:69.
- **Cause:** the owner's O-1067 (A), 12-21.
- **Why it is not fixed:** made by a generator; no leak was found (`artifacts/units/g2514/d41/land5/attack/attack.md`). The comments that cite PLAN G2514 name the rule D that landed and may stay.
- **Was** PLAN G2514.

## UC280 A failed relation that reaches its use only through a published join

- **Program:** `artifacts/units/harm-rows-m/conv/p/g2514/d41/pub/rr/p/two-inf3-i`; with relation lines below a local, so to be rewritten first, `artifacts/units/harm-rows-m/conv/p/g2857/p/{part,part1}-i`, `artifacts/units/harm-rows-m/conv/p/g2857/review/p/oneway-i`.
- **Right by SPEC:** INVALID; one record at a written clause and one at the use (`pub/rr/labels.md`).
- **Today** (6ddef3ba1): one record, `UnprovenOriginRelation_Kd` 12:12.
- **Cause:** which failed relation leaves its own set through the join only A5 knows; the place is decided for the row, not for the relation.
- **Why it is not fixed:** no line says what it does; it is refused at the right line either way.
- **Was** PLAN G2853.

## UC281 A constructor slot between a borrow through a raw pointer and `static`

- **Program:** `artifacts/units/harm-rows-m/h/g2382-x-ctor-lost` (`unsafe`): `D2.init(sv, (*p)@ref)`.
- **Right by SPEC:** valid (O-848 (V)).
- **Today** (6ddef3ba1): `UnprovenConstraint_Kd` 13:9.
- **Cause:** the region has an anchor beside a fixed end and answers "none yet", since publishing the end would drop the Loan of the anchor (`CallCandidate`; 15.6.5, 15.3.6).
- **Why it is not fixed:** no line says what it does; it is refused, so no harm. Its neighbour `artifacts/units/harm-rows-m/conv/p/g2334/rawanchor/p/j-smix-pk-need-v` is accepted.
- **Was** PLAN G2382.

## UC282 A ring of `var` regions that a pair layer alone closes

- **Program:** `lcpc-ring-v` of `LocalRegionInferenceTest.ACloseReadsAVarRegionOnItsOwnReadingCycle` (its text there; four holders, twelve relation lines, one Closure).
- **Right by SPEC:** valid (the owner's O-799 (P); 15.3.6, 15.6.5).
- **Today** (6ddef3ba1): `UnprovenOriginRelation_Kd`, as the test pins it. The same ring without the pair layer (`lc-ring-v`) is accepted.
- **Cause:** not traced.
- **Why it is not fixed:** no line says what it does; it is refused, so no harm. The other programs of the row (`late-reach-i`, `mint-cyc-i`, `cyc-up-i`, `call-y`, `call-q-v`, `pair-m-v`) have relation lines below a local, which the language no longer has. The comment above that test takes this number.
- **Was** PLAN G2573.

## UC283 A Closure that carries what a call gives, where only a later use fixes the Origin

- **Program:** `artifacts/units/harm-rows-m/conv/p/g2090/join/no2/h1/cp-p/{cap,cap-nouse,cap-p,name-both}`, `h1/vg-p/vg-var-lett-cl`, `h1/mut/k-eo-var-{let-cl-v--d65,let-cl-v--wm,var-cl-v--wm}` there; `artifacts/units/harm-rows-m/conv/p/rs-f3/r4/resultOnly-v`, `artifacts/units/harm-rows-m/conv/p/rs-told/p/fc-ret-v` (were PLAN G2806).
- **Right by SPEC:** valid: the first eight by the Middle's or the Front's reading, without a blind word; the last two blind .7 and .72 (15.6.5, 15.3.6).
- **Today** (6ddef3ba1): the located `Unsupported_Kd` in eight; `UnprovenOriginRelation_Kd` 70:18 in the two `--wm`.
- **Cause:** a call whose result Origin no input gives has a region without a candidate, and a nested body may not read one (O-1044 (A)).
- **Why it is not fixed:** no line says what they do; refused, so no harm. Way out: the Type of the `var` written (`artifacts/units/harm-rows-m/conv/p/rs-7/c1b2/ready/owner-p/r4-ann-v`). The other thirteen programs of G3157 are accepted, rightly by the text of today.
- **Was** PLAN G3157.

## UC284 Twenty thousand structs, each of which takes its associated Type from the next

- **Program:** `artifacts/units/harm-rows-m/conv/p/g172-item5/q1694/c/p/wrs-20000`; one step: `C_i` with `associate CN.X is G2<C_(i+1)>.(CN).X`, where `struct G2<T>` has `T is CN` and `associate CN.X is T.(CN).X`, and a function of the requirement that reads X.
- **Right by SPEC:** valid.
- **Today** (6ddef3ba1): the compiler ends in a stack overflow (exit 0xC00000FD after 14 s; M's runs on cd2811893, ff3e35e85 and later alike). The shorter shape passes: `wrsn-20500`, 22 s.
- **Cause:** the formation of a binding (`FormBinding`) forms the next one inside itself.
- **Why it is not fixed:** nobody writes twenty thousand structs in one chain; 10,000 pass (12-27). The Middle's decision, 01-01.
- **Was** PLAN G3781.

## UC285 Sixty-four premises, each a pair of the next

- **Program:** `artifacts/units/harm-rows-m/conv/p/repairs/g3-identity/rd/dag/nomatch-{16,32,64}`: n premises `Ti is (Ti+1, Ti+1)`, no `match` in the body.
- **Right by SPEC:** valid, and accepted; what is wrong is the work, which grows as the square of n (`ContractPartWork` 587, 1,659 and 5,339; 12-25).
- **Today** (6ddef3ba1): accepted; 3.3, 3.2 and 6.9 s (ff3e35e85).
- **Cause:** the walk visits a shared part of the Type again at each premise.
- **Why it is not fixed:** nobody writes 64 nested premises, and nobody would feel it: an empty program takes 3 s. Beside a `match`, or with a use of the value, such a chain has no end: that stays in PLAN (G3438, G2537).
- **Was** PLAN G3472.

## UC286 A call that writes a pair's Type where its caller has a name for it, and a projection of it whose key is open
- **Program** (`artifacts/units/f-repairs/three/p5/own-form-v`; `build-form-v` is the same with bodies):

  ```kimi
  contract Give<E, D>
      func mk<S, Q, Z is Kv<Y, Q> and Srg<K>, K, Y>(self: ref/Self, e: E) -> Z.(Srg<K>).Item
  func mid<X is Give<ref{m}/Array<i32>, D>, D, S, Q, Z is Kv<Y, Q> and Srg<K>, K, Y>(x: X, m: uniq/Array<i32>)
      let e: ref{m}/Array<i32> = m@follow@ref
      let r = x.mk<i32, Q, Kv<Y, Q>, K, Y>(e)
      m@follow = [1, 2]
      let n = r@move
  ```

- **Right by SPEC:** valid (8.2.3: `Z` and `Kv<Y, Q>` are one Type; 15.6.4: nothing leads from `e` to the result). With `Z` written for `Kv<Y, Q>` the call is accepted.
- **Today:** `ComparisonLoanConflict_Kd` at the write to `m`, on dev cd2811893 and before. Where the pair names an Origin of the caller, `Kv<ref{c}/i32, Q>`, it is `Unsupported_Kd` at the call (`artifacts/units/f-repairs/three/c23/p1/f-lent{a,c,ba,bc}-v`).
- **Cause:** the graph of a contract (`Binding.FormContract`) holds each projection as its premises form it, its subject by the class's key: `Z.(Srg<K>).Item`. What the call gives for the callee's own Type parameters stands in the call's `Subst` as written, `Kv<Y, Q>`. `OwnParameters`, which says what the call chooses, looks for `Z` among the written Types, finds none and takes the projection for a fixed Type of the caller, which keeps every Loan. (Where the pair names an Origin, the numbered `Kv<ref{#1}/i32, Q>` is of no class, the subject stays constructed, and the contract is `unread`.)
- **Why it is not fixed:** it needs a caller with a name for a pair's Type by a premise, a key that stays open, and a call that writes the pair out in the place of the name; no line says what such a program does. It refuses, nothing runs. 46 programs with both names (`artifacts/units/f-repairs/three/c23/p1`): no INVALID one is accepted by either.

## UC287 A result's Origin that an heir omits where its original writes a Function Type behind a pair layer
- **Program** (`artifacts/units/f-repairs/q1889/m/q82-app-ov`):

  ```kimi
  open struct Shape<s/T>
      s is owner or ref
      public init() => ()
      public virtual func run(self: objref/Self, f: s/((a: ref/i32, b: ref/i32) -> ref{a and b}/i32)) -> i32 => 1
  struct Circle : Shape<i32>
      public init() : base() => ()
      override func run(self: objref/Self, f: (ref/i32, ref/i32) -> ref/i32) -> i32 => 2
  public func main() => ()
  ```

- **Right by SPEC:** invalid (15.4.3): the heir has to write the Origin, since the original has no Type parameter there. The same holds for a specialization.
- **Today:** accepted; dev's own (before Q-1882 every such omission was).
- **Cause:** `Binding.IsTypeArguments` takes the whole pair `s/T` for what a Type parameter stands for.
- **Why it is not fixed:** nobody writes a Function Type behind a pair layer. No harm: the omission is the original's meet. (Q-1882, second look, 2027-01-01)

## UC288 A `let` of two holders joined by an `if`, whose functions read their layers at different inputs
- **Program** (`artifacts/units/q1859/own/w3-i`):

  ```kimi
  struct Take<T>
      public let f: (T) -> i32
      public init(f: (T) -> i32) => self.f = f@move
  func take<T>(f: (T) -> i32) -> Take<T> => Take<T>.init(f@move)
  func go(a: ref/i32, b: ref/i32, n: bool) -> i32
      let t = if n => take(func [] (p: ref{a}/ref/i32) -> i32 => 1) else => take(func [] (p: ref/ref{b}/i32) -> i32 => 2)
      return 0
  public func main() => ()
  ```

- **Right by SPEC:** invalid (the author's label, not blind): the common Type's layer needs b to outlive a.
- **Today:** accepted, by dev 762, 763 and Q-1859.
- **Cause:** not traced.
- **Why it is not fixed:** nobody writes it: the two readers have no value that both read. No harm was run.

## UC290 A comparison whose operand looks like a Type, beside a second one before a `(` on the same line

- **Program:** `f(i<1e5, c>(d))`; also `i<p.x/c`, `i<(p).x`, `i<(n - 1)/m`, `i<[1, 2].length` (`artifacts/units/f-repairs/less/p/w-*`, `artifacts/units/f-repairs/less/rv/p/d-group-division-v`).
- **Right by SPEC:** valid (F.9.3, rule 2: `<1e5, c>` is no TypeArguments).
- **Today:** read as `f(i<..>(d))`, records at the call (dev W-774 and W-777). No harm: it is refused.
- **Slowness, the same read:** comparisons with closed lists between them, thousands on one line (`i<n, id<u8>, `, 8,000 times), are read again to the line's end: 2.1 s (dev W-774: 0.5 s); calls nested in one another, each compared with spaces (`f(f(x).n < 2).n < 2`), 8,000 deep, step back over each other's groups: 0.19 s, 32,000 deep 3.3 s (dev: 2 and 7 ms).
- **Cause:** `Tokenizer.ReadsAsTypeArguments` is no parser of Types: it knows the last character and the open brackets.
- **Why it is not fixed:** only a `(` or a `.` directly behind the `>` shows it, where the second comparison needs no parentheses at all; a space before the `<` ends it. (Q-1920, 2027-01-01)

## UC292 The direction of an arithmetic Contract is not asked where one side is read through a projection

- **Programs:** `artifacts/units/f-repairs/g170c2/c5/q/ar-proj{,-mk}{,-rev}-i`, `artifacts/units/f-repairs/g170c2/c5/r/sum{,-beside}{,-rev}-i` (eight): a struct with `S<V>.(Q).Z is Addable<W>` beside `S<W>.(Q).Z is LeftAddable<V>`.
- **Right by SPEC:** invalid: both directions of one pair are stated. The plain twin `ar-plain-i` has `ArithmeticDirection_Kd`, and in a function the same clauses are refused.
- **Today:** accepted since the switch of G170 (W-751; Q-1666); before it `ArithmeticDirection_Kd`.
- **Why it is not fixed:** no caller can meet both directions: two Types that conform so are refused at the second conformance (`InvalidArithmeticConformance_Kd`), so no harm can come of it, and nobody can say what such a program is for. (G170's last run, 2027-01-01)

## UC293 A comparison as the key of a Dictionary, behind an entry whose value is one, over two lines

- **Program:** `[true: a<b,` with `c>=d: false]` in the next line, or `[true: a < b,` with `c > (d): false]` (`artifacts/units/f-repairs/less/rv/p/d-dict-ge-lines-v`, `artifacts/units/f-repairs/less/rv/p/d-dict-lines-v`).
- **Right by SPEC:** valid.
- **Today:** refused since W-777 (Q-1920); dev W-776 accepts both. No harm.
- **Cause:** `Tokenizer.IsTypePosition` takes the `:` of an entry for an annotation's.
- **Why it is not fixed:** a Dictionary whose keys are the results of comparisons has two entries at most, and no line says what it is for. Keys that are a string, a number or a Name are read rightly (`artifacts/units/f-repairs/less/rv/p/d-dict-words-v`). (Q-1920, 2027-01-01)

## UC294 A Type parameter that a clause makes another name of a known Type, and that only a callback's signature shows

- **Program:** `artifacts/units/f-repairs/q1762/rest/p/n2-typed-v`:

  ```kimi
  func q<F is Callable<(Z) -> ()>, A, Z is A>(f: F, a: A) -> ()
      f(a@move)
  func run(n: i32) => q(h, n)          // func h(x: i32) -> ()
  ```
  Of the same kind `n2-{idle,rev,clfirst,i32,clo}-v`, `n3-{is,isref,param}-v`, `n5-{out-is,opt}-v`, `ev-ctoris-v` there, and 29 rewritten programs of G170's last run.
- **Right by SPEC:** valid (10.8, Call-signature matching: the signature of `h` gives Z; then `Z is A` is proven).
- **Today:** `UnboundTypeArgument_Kd` at the call, on every compiler asked, W-724 (d3ca78470f) the oldest.
- **Cause:** the signature of the clause is read in the callee's view (`CallableContractType`), where `Z is A` gives Z the name A, so no slot is left to match (by reading).
- **Why it is not fixed:** Z says nothing that A does not, so nobody writes it. What people write is accepted: one name, `I.Item is E`, `I.Item is (K, V)`, `I.Item is Option<V>`, `B is Keep<V>` (`ev-{pair,opt,eq,by,by2}-v`, `n2-src-*-v`). Way out: one name. No harm: it is refused.

## UC295 Two laws of a family that only together make it one Type at every lifetime

- **Program:** `artifacts/units/f-repairs/q1762/rest/p/h4-law-v` (from `artifacts/units/m-conv/p/f-repairs/g3285/rv/p/hc4-v`): in a child Contract `associate Fam.Y{origin o, _} is Self.(Fam).X{o}` beside `associate Fam.X{origin o} is Self.(Fam).Y{static, o}`.
- **Right by SPEC:** valid (8.2.3, Equivalents): `X{o}` is `Y{static, o}`, which is `X{static}`, so `X{static}` is an equivalent of both families for every Origin. It is no exchange of Origins (DECISIONS Q98).
- **Today:** `UnprovenConstraint_Kd` at the Contract; W-724 accepts it, W-750 refuses it, by reading since Q-1760 (W-728, DECISIONS R7-M800). With the covering Type written, `associate Fam.Y{_, _} is Self.(Fam).X{static}`, it is accepted (`h4-cov-v`).
- **Cause:** `IdentityClasses.Covered` looks for the covering Type among the members that are written (by reading).
- **Why it is not fixed:** no line can say what a Contract with the two laws is for. No harm: it is refused.

## UC296 A written `@uniq` of a literal over two overloads, one of which would borrow it a second time

- **Program:** `o(5@uniq)` over `o(a: uniq/i64)` and `o(a: ref/i32)`: `artifacts/units/f-repairs/litref/rv/p/b-uniqref32`.
- **Right by SPEC:** the first function (10.2.2, Expected-Type fitting before Cross-Semantics).
- **Today:** `AmbiguousBinding_Kd` since W-778 (Q-1921, DECISIONS R7-M911); dev W-776 ran the second.
- **Cause:** `CheckedClass` calls every borrow value at every `s/U` Expected-Type fitting.
- **Why it is not fixed:** two overloads that differ by `uniq` and `ref` and by the number's width at once, called with a literal: no line says what it is for. Way out: `5@i64@uniq`. No harm: it is refused.

## UC297 A borrowed literal at the right of a user's operator whose parameter reads through a borrow

- **Program:** `v * 2@ref` at a user's `Multipliable<i64>`: `artifacts/units/f-repairs/litref/rv/p/d-vmul64`.
- **Right by SPEC:** valid (13.3.4; the author's label, .7).
- **Today:** refused, before W-778 too.
- **Cause:** the position hands `U` and not `ref/U`, as at `ages[5@ref]` (PLAN G3910).
- **Why it is not fixed:** nobody writes the borrow: `v * 2` works. No harm: it is refused.

## UC299 Two pairs that one abstract Type makes one, where only the other pair is said to be `owner`

- **Program:** `artifacts/units/f-repairs/g4070/p/two-owner-v`: `func move<A, s/U, t/W, K>(a: ref/A, x: s/U, keeper: ref/K) -> U` with `A is s/U`, `A is t/W`, `K is Keeper<t/W>` (`contract Keeper<s/U>`: `s is owner`), and `return x@move`. The same at a Type's head: `head-two-v` (`T is s/U`, `T is t/W`, `t is owner`); also as a program that runs: `rev/nat-two-v`; and with the set of `t` made of two facts: `rev/split-{one,two,con,mix}-v`.
- **Right by SPEC:** VALID by the first reviewer (8.2.3 Structure, 13.5.5: `t/W` is `W`, an abstract Type without a head). The blind readers split.
- **Today** (dev and Q-1862 alike): `UnprovenConstraint_Kd` at `K is Keeper<t/W>` and `TypeMismatch_Kd` at `x@move`.
- **Why it is not fixed:** nobody can say in a line why one thing should have two pair names in one signature. No harm: a refusal. A form that read it was built and taken out: it read one fact of the other pair, not its set, and cost a second rule beside "only a Type without a head speaks".
- **Way out:** the clause about the pair in use (`K is Keeper<s/U>`), or one name.

## UC300 Two callbacks for one Type parameter, whose headers each name another of its two Origins

- **Program:** `artifacts/units/q1859/falls/p/k2-v-call` (`k4-r-call` over a struct with two Origins, `k5-v-call` with `static`)

  ```kimi
  func both<T>(x: (T) -> i32, y: (T) -> i32) -> Take<T> => Take<T>.init(x@move)
  func go(a: ref/i32, b: ref/i32) -> i32
      a outlives b
      let t = both(func [] (p: ref{a}/ref/i32) -> i32 => 1, func [] (p: ref/ref{b}/i32) -> i32 => 2)
      return 0
  ```
- **Right by SPEC:** VALID by its author (15.3.6, 10.8): `T = ref{a}/ref{a}/i32` fits both. No blind word.
- **Today:** refused since Q-1472 (W-763); on W-776 `UnprovenOriginContract_Kd` at the second function, "the 1st parameter's well-formedness requires b outlives a" (before Q-1859, W-775, `UnprovenOriginRelation_Kd` at the call).
- **Cause** (trace `artifacts/units/f-repairs/g4210/run/k2.out`): each header gives one Origin of T its lower bound and omits the other, which is the place's own; T becomes `ref{a}/ref{b}/i32`, and the layer's need, "the inner outlives the outer", is no lower bound of the inner one, only checked. No body takes part, so Q-1897's rule does not reach it.
- **Why it is not fixed:** no one-line account of what such a pair of functions does was found; no harm. **Way out:** one of the two headers names both Origins.

## UC302 A nested body names a local that took a bound without a candidate, where the relation is stated

- **Programs:** `artifacts/units/next/g3113/named/p/{tk-end,tk-lay,tk-store,cb}-nam-v`, `p/x-taken-var-nam-v`, `artifacts/units/next/g3113/named/rv/p/{b-put,b-alias,b-aliasu,b-turn,b-lturn,b-exch,b-swaps,b-field,b-choose,b-newest,b-deep,b-swap,b-cyc,b-cyct,b-cyccase}-v`, `rv/p/f-cmpk-v`:

  ```kimi
  func mt(x: ref/i32, y: ref/i32) -> ref{x}/i32
      y outlives x
      let before: Option<ref{origin k}/i32> = .None
      let z: ref{k}/i32 = y
      var t = x
      t = z                                                   // k has no candidate, so it gives t's candidate nothing
      let g = func [] (w: ref{t}/i32) -> ref{x}/i32 => w      // names t and captures nothing
      return g(t)
  ```
  **Right by SPEC:** valid (15.6.5: t outlives its candidate x, as y does). **Today:** `UnprovenOriginRelation_Kd` at the nested body's value, before R7-M922 too. **Cause:** a nested body is told that t outlives x only where no bound is left out of t's candidate or t's own body checks it for a capture (`Binding.OutlivesCandidate`); that the premise proves the left-out bound is not asked.
- **Why it is not fixed:** nobody writes a region that only an empty local carries and then gives it a value by a later annotation. Way out, run: capture the local (`func [t]`). Without the line `y outlives x` the same programs read freed storage, so the gate stays as it is.

## UC303 An empty slot whose region only the callback beside it fixes

- **Programs:** `artifacts/units/next/g3113/named/p/{fk-tup-i,fk-tupvar-i}`: a Tuple of an empty `Option<ref{origin k}/..>` and a function literal that takes `k`, as a `let` and as a `var`.
  **Right by SPEC:** invalid (15.6.5: "also where the nested body stands in the declaration that infers the region"). **Today:** accepted, the `let` before R7-M922 too, the `var` since. **Cause:** the bound that the literal gives is taken as a relation of the body around it, so both bodies agree.
- **Why it is not fixed:** nobody can say what such a program is for, and no harm was found: a borrow that such a literal stores keeps its Loan and is refused by it (`p/hl-*`, `rvi/p/d-tup-*`).

## UC305 A view with a label at a meet of two Origins, whose maker writes the name of a list at one of them

- **Program:** `artifacts/units/repairs/g4178/rv2/p/meetor-v`: a view has its label at `a and b`, a second Field at `b` and an item of a list at `a`; the maker writes the list's name into the label, and the caller shows the second Field after the text ended. Accepted since Q-1871, INVALID by the letter of SPEC 15.6 (a value put there gives its Loans to each operand); prints rightly, no harm. A Loan that stands at one slot of a stored meet enters no other (`MirContracts.AtSlot`), and the held step puts it at that slot; to read `Told` there would bring what comes by a held step alone into the other slot too.
- **Why it is not fixed:** nobody writes a view with a slot at a meet beside an item of a list at one of its parts; no harm was found. (Q-1871, 2027-01-01)

## UC298 A Type that names its own conformance in two spellings, one of them with an inferred key

- **By reading, no program:** `SpecifiedPaths` (`Binding.OriginPremises.cs`) reads no held clause: where a Type names its OWN conformance in two spellings that only an inferred key makes one, and says there of a family what only that conformance's lifetimes prove, the second spelling's line is not read. In one spelling the clause is not held, so ordinary code does not meet it. Dev's own; found by Q-1896's builder, judged unrealistic by its reviewer (`q1896/rv2.md` 4).

## UC306 An AI client reads the rest of an older answer last, after it has asked anew

- **Case:** What a client reads last of an older answer, in the rest of it: more files change than an answer holds (400), one of them, F, is deleted and comes back as it was; the AI asks anew before it reads the first answer's rest, and then reads that rest, which says "F: gone". Later answers say nothing of F, since it stands as the server's record has it. No program does this, no text is lost: `apply` compares with what stands. (`artifacts/units/k-owner/csp/stage4a/review-landing1.md`, F4.)
- **Why it is not fixed:** no program does this and nothing is lost. (Q-1944, 2027-01-01)

## UC301 Two originals that only a premise makes one

- **Program:** in `struct Box<T>` with `T is i32`, `item: ref/T` beside `item: ref/i32`, and a specialization of them: `artifacts/units/f-repairs/small2/rv/p/b43-slot-two-ref-q`.
- **Right by SPEC:** invalid (8.2.3). 8.13.1 says "normalized structure" and not whether the header's identity premises count: 8.2.3 says yes, 9.1 can be read as no. The compiler says yes, as for an override (6.4.1).
- **Today:** accepted until Q-1943, `AmbiguousBinding_Kd` since.
- **Why it is not fixed:** each call of the two originals is ambiguous too, so nobody can use them. No harm. (Q-1943, 2027-01-01)

## UC304 2,000 Contracts, each naming the next one

- **Program:** `contract C0<A>: Tree` with `Self.(Tree).Child is C1<A>`, and so on to `C1999` (`artifacts/units/m-conv/p/f-repairs/g170c2/ring/chain2000`).
- **Right by SPEC:** valid (8.3.2, 8.5.3); the compiler accepts it.
- **Today:** accepted, but in 89 s (54 s of processor) and with 6.6 GB (dev W-780, 2027-01-01, alone, with a limit of 10 GB and 15 minutes). 500: 6 s, 0.4 GB; 1,000: 13 s, 1.6 GB; 1,400: 24 s, 3.3 GB. Before W-751: 4 s, 0.1 GB.
- **Cause:** the premises of each scope are one whole list (R7-M849), so the first Contract holds those of all 2,000 and all together 4 million; time and memory grow with the square of the chain. The limit (`PremiseLimit`, 131,072) counts one scope, which holds 4,000 here.
- **Why it is not fixed:** nobody lays 2,000 Contracts in one chain, and no harm: it ends. A limit on the sum of all scopes would be a new number. Way out: a shorter chain. (Q-1930, 2027-01-01)

## UC309 An edit by a name whose document is the project's own file

- **Case:** `{"document":"Shop.kimiproj","declaration":"Totals.of","new":"..."}`: the project's own file as the document of an edit by name counts as no document, and the edit is made in the source that has the name. (`artifacts/units/k-owner/csp/stage3a/review-landing5w.md`, 8.)
- **Why it is not fixed:** no client has a reason to send it, and the answer shows where the edit was made. (Q-1917, 2027-01-01)

## UC307 An identity between two names that must itself wait, in a list of eight

- **Program:** `artifacts/units/g2556/one/land/mp/idd-worst-v`.
- **Right by SPEC:** valid (.87, blind set nl).
- **Today:** `T.Item is Table<U.Item.Key, bool>` writes `T.Item.Key` only once `T.Item is U.Item` is bound; where that identity waits for another member of the list, the name is bound before it is known that `Table` writes it, and is then refused, `AmbiguousBinding_Kd` at the name. dev refused it too. Nor does a name see a parent that states the same reference without it (`Near<Self.Item, i32>.Rows` beside `Shop<i32>.Rows`, `artifacts/units/g2556/one/land/rv2p/d3-near-v`, accepted).
- **Why it is not fixed:** no harm: a record, never another Type. (R7-M926; Q-1925, 2027-01-01)

## UC308 A list of more than about 80 members in the turned order

- **Program:** `artifacts/units/g2556/one/land/t/chain-r-160`, one Contract with 160 parents, each naming the associated Type of the next, in reverse: 2.4 to 18.6 s of processor time; 80: 2.3 to 4.2 s; 20: nothing measurable.
- **Cause:** each walk binds one member and asks all others once more, and each name found goes round all parents once for each link behind it, about the third power of the members. dev refused these lists.
- **Why it is not fixed:** nobody writes one. (R7-M926; Q-1925, 2027-01-01)

## UC311 A fat arrow in a function's closed generic list behind a `(`

- **Program:** `func apply<F (i32) => i32>(f: F) -> i32 => absent` (`artifacts/units/f-repairs/q1947/rv/j/c01`), `func apply<(i32) => i32>(x: i32) -> i32 => absent` (`c02`). Right by SPEC: invalid (F.5), one record at the `(`. Today: five and two records, and the body is not read. Cause: a `(` behind a Name is where the header goes on when the `>` is missing, the commoner slip (`func id<T(x: T) => ..`), so the `=>` counts as the body's.
- **Why it is not fixed:** two slips in one header, refused either way, no harm. (Q-1947, 2027-01-01)

## UC312 A meet of regions that all lack a position in a Semantics case is proven there by nothing

- **Program:** `artifacts/units/f-repairs/g2017/slotopen/rv/p/lets-i` (accepted on dev 26242eaa0 already), `artifacts/units/f-repairs/g2017/slotopen/rv/p/optc-i` (since Q-1967).
- **Right by SPEC:** refused at the Closure's result, since the two regions have no candidate where `s` is owner (15.6.5).
- **Today:** accepted; it runs and prints `0 0` at O0 and O2.
- **Cause:** the meet arm of `UniversalRelations.Outlives` (`Binding.OriginRows.Oracle.cs`) asks an operand only in the cases where its row has a position.
- **Why it is not fixed:** no harm, for nothing bounds the regions there, so the callee can give `.None` or a `static` borrow alone, and no ordinary program has such a callee. What is bounded in every case is refused (`hrm-i`, `clh-i`). (Q-1967, 2027-01-01)

## UC310 A static whose `drop` lies more than 32 Types below its own

- **Program:** `artifacts/units/q1949/p/x-deep`: a static `let` whose Type is a Tuple in a Tuple, forty deep, with a `Log` that has a `drop` at the bottom.
- **Right by SPEC:** valid, with the Warning of 17.5.5.
- **Today:** accepted without the Warning.
- **Cause:** the walk `MirTypes.Destruction` ends at 32 levels (`MirDepths`); `DeclaredDrop` answers "none seen" there.
- **Why it is not fixed:** nobody nests Types forty deep. No harm: what the program does is the same, only the Warning is missing. (Q-1949, 2027-01-01)

## UC313 A symbolic link put in the place of a document that is to be deleted, while `apply` writes

- **Case:** while `apply` writes, and after the sources of the project were asked for, another program puts a symbolic link in the place of a document that is to be deleted. On Windows the deletion then takes the file that the link names and leaves the link. (`artifacts/units/f-repairs/q1945-rv/review.md`, second look, E4.)
- **Why it is not fixed:** nobody replaces a source by a link in the milliseconds of a writing; a link that stands there before is no source that may be edited, and the writing is refused. (Q-1945, 2027-01-01)

## UC314 Very many fragments of one container in one text, with the record of written declarations

- **Case:** very many fragments of one container in ONE text (`struct S<T>` written again and again): with the record of written declarations each end walks the whole node, so the cost grows with their number squared: 1,000 fragments 8 to 20 ms beside 1 to 2 ms of parsing, 10,000 0.8 to 2.4 s. A check asks for no record and pays nothing. (`artifacts/units/f-repairs/q1954/review.md`, row 7.)
- **Why it is not fixed:** nobody writes a thousand fragments of one Type into one file. (Q-1954, 2027-01-01)

## UC317 Two functions of one name of which a literal alone reaches a slot

- **Program:** `f((1, 2), here, xs@move, k)` (`artifacts/units/g2077/b/q09`).
- **Right by SPEC:** ambiguous, by 10.2.1 and 10.8 (Unbound slots).
- **Today:** accepted since Q-1965, as its twin with a number (`q27`) was before; it prints 1.
- **Why it is not fixed:** nobody's program, no harm. (Q-1965, 2027-01-01)

## UC318 A function over a pair whose original `s/T` stands nowhere, only `s/V` and the bare `T`

- **Program:** `store<s/T, V>(key: s/V, item: T)` (`artifacts/units/g2077/b/h35`, `h36`, `i05`, `i06`, `i07`).
- **Right by SPEC:** valid (10.8).
- **Today:** `UnboundTypeArgument_Kd` at every call without written Types, a number and a stored pair alike; dev's own. Written Types are the way out.
- **Cause:** `s` and `T` are both told, the pair is not put together from them.
- **Why it is not fixed:** nobody's program, no harm. (Q-1965, 2027-01-01)

## UC320 A list forty deep beside a part with a `drop` gets the depth limit though no Loan is lost

- **Program:** `artifacts/units/q1949/n0/deep40-list-beside-v`.
- **Right by SPEC:** valid.
- **Today:** `OwnershipDepthLimit_Kd`; accepted until Q-1811 (W-787).
- **Cause:** a walk that ends at 32 levels says so now (PLAN G4355 was harm by the same silence).
- **Why it is not fixed:** far too deep, no harm. (Q-1811, 2027-01-01)

## UC319 A Debug compiler ends at an index whose conformance only the body's own premise states

- **Program:** `func rd<S>(s: ref/S, r: ref/i32) -> ref{static}/i32` with `S is W<J{r}>{r}` and `S is Indexable<i32>`, `return s[0].1` (`artifacts/units/joint3/owe/now/{rd-alone-v,rd-call-v}`, and the valid body of `rd-call-i`). Right by SPEC: accepted, and `rd-call-i` refused at its caller; a Release compiler does both. A Debug compiler says `CheckFaulted_Kd`. Cause: the element's Type rests on `r outlives static`, which the premise assumes and no row of the body states, so the Debug check of value flows (`MirOrigins.Covered`) finds no relation. No accepted program rests on that check.
- **Why it is not fixed:** nobody writes the form, no harm. Before Q-1940 both compilers refused the program. It would need that a premise which states a conformance gives the body that conformance's Origin conditions; the same gap refuses `return r` there (`artifacts/units/g3060/x/p/ps-ret-v`, on every dev). (Q-1940, 2027-01-01)

## UC321 Two Origins that two clauses give equal, and a short name whose identity rests on it

- **Program:** `artifacts/units/f-repairs/q1931/k/no-name-v` (`x outlives y`, `y outlives x`).
- **Right by SPEC:** valid.
- **Today:** `UnresolvedBinding_Kd`; the long name is accepted.
- **Cause** (by reading): a declaration's relations are premises once its header is complete, behind its clauses.
- **Why it is not fixed:** no ordinary program states it, no harm. (Q-1931, 2027-01-01)

## UC322 A short name asked in an open clause list keeps its first "no"

- **Program:** `s is ref or owner`, `R.Item is s/N`, `R.Item is s{static}/D`, `W is Keeper<ref{static}/s/N>` with an input `n: s/N` (`artifacts/units/f-repairs/q1931/rv/p/later-top-v`).
- **Right by SPEC:** valid.
- **Today:** `UnprovenConstraint_Kd`; an internal error until Q-1931. Accepted with the long name (`later-long-v`).
- **Why it is not fixed:** nobody knows an ordinary program for it, no harm. (Q-1931, 2027-01-01)

## UC315 A premise that names the very choice of the family

- **Program:** `artifacts/units/nest/p/prem-twice-x`.
- **Right by SPEC:** invalid, by the letter of 15.6.4 (a premise names the very choice of the family; blind twice, .77).
- **Today:** accepted, as on dev.
- **Why it is not fixed:** no harm is known and none is likely, for one conformance serves every choice. (Q-1868, 2027-01-01)

## UC316 A very long callback gets `Unsupported_Kd` sooner than before Q-1868

- **Case:** one callback of 150 lines that print three interpolations each is accepted and one of 175 refused, where dev took 200; 400 lines that print a constant are accepted, 800 refused. (`artifacts/units/repairs/g4160/rv-first/lim/`)
- **Cause:** the bound of 1,024 nodes of one body's graph; each value has its own node now.
- **Why it is not fixed:** far too long, no harm. (Q-1868, 2027-01-01)

## UC323 A signature of 128 borrow layers takes long to check

- **Program:** `artifacts/units/f-repairs/hod/p/t-head-128`.
- **Today:** 47 s of processor time (measured by Front).
- **Why it is not fixed:** nested very deep, nobody writes it; no harm. (Q-1881, 2027-01-02)

## UC324 34 programs in one file, each contract's name declared up to 34 times

- **Program:** `artifacts/units/next/hang/hang.txt` (1,510 lines; the programs of one test joined by a mistake).
- **Today:** `check` needs 29 s and then ends with its records; 7 s for 1,218 lines, 5 s for 913 (dev W-788; `time.py` there).
- **Why it is not fixed:** nobody writes one name 34 times; no harm, for it ends. (Q-1978, 2027-01-02)

## UC325 A local given later, whose value comes from calls over two pair parameters in one generic body

- **Program:** `artifacts/units/m-conv/p/g2976/land/p3/own-con-p-0-no-dd`, `.../p2/brt-{cb,clo,op}-mo-dn`; the other way 30 of `in2`, `var`, `vard` there.
- **Right by SPEC:** the same answer as with an initializer (15.4.4); the first four INVALID (blind .80 of the initialized twin).
- **Today:** the first four are accepted, the 30 refused (`UnprovenOriginRelation_Kd`), each against its initialized form. Without this unit every one of them was refused.
- **Cause:** the local closes at the body's end, before a call that waits for it is solved again, and with an initializer before the call is made. That order is a rule of its own (R7-M721: a close needs no value of a call that waits; the other order and rounds of both refuse VALID programs), no matter of two lines.
- **Why it is not fixed:** two pairs `s/T` that share one Origin with each helper's body `$abort`: no line says what it is for. No harm shown. (Q-1474, 2027-01-02)

## UC326 A region in a Closure's omitted result whose value differs by Semantics case, over an empty Option

- **Programs:** `f-repairs/g2017/t/c3-c1`, `c3-c2` (rows 566, 567 and `ALetRegionBeyondTheCaseBoundIsReadInNoCase`).
- **Right by SPEC:** valid.
- **Today:** `Unsupported_Kd` at the returned construction, as at a call of a function before.
- **Cause:** the limit of R7-M251.
- **Why it is not fixed:** no line says what the program does; what ordinary code meets of it is PLAN G1812's.
- **Way out:** write the Closure's result (`-> C{o}`).

## UC327 A `let`'s annotation whose n slots are chained by Function values and bounded at the far end

- A `let`'s annotation whose n slots are chained by Function values and bounded at the far end costs n * n / 2 steps (`OriginProofMetrics.CandidateSteps`: 187, 627, 2,275, 8,643 at n = 16, 32, 64, 128, on dev W-790 and on this head alike; 21 ms at 128). PLAN G2813 made it 4n only where the Names were declared inside the Function Types, which no program may write any more. Programs: `hod/steps/p/first-*.kimi` and `onelets-*.kimi`, counted by `hod/steps/`.

## UC330 A temporary folder with a `%` in its path, and the project's folder with one too

- **Program:** any Application, built in `100% done` with `TMP=C:\t%mp`.
- **Right by SPEC:** valid; `kimi build` should write the executable.
- **Today:** LLD's error, which names the path in the temporary folder; no executable (Q-1992; before it, every build into a folder with a `%` failed).
- **Cause:** LLVM fills each `%` of an output's path with a digit when it names its temporary file; `NativeToolchain.Build.Link` goes round that through the temporary folder, which has the same fault here.
- **Why it is not fixed:** nobody can say in a line why both folders have a `%`: a temporary folder gets one from a variable that was never expanded. With a `%` in one of the two alone the build is right. No harm: the build fails and says where.

## UC331 A Type slot whose requirement has a hundred parts, each naming what the one before supplies

- **Program:** one step is `contract C<i><K>` with `associate I<i>` and the part `C<i><T.I<i-1>>`; the first part is `C0<i32>`:

  ```kimi
  contract C0<K>
      associate I0
  contract C1<K>
      associate I1
  contract C2<K>
      associate I2

  func f<T is C0<i32> and C1<T.I0> and C2<T.I1>>(x: ref/T) -> i32
      return 1

  public func main() => ()
  ```

  with 100 parts and more, in this order or turned.
- **Right by SPEC:** valid (8.2.1, 8.5.2), and it is accepted. What is wrong is the time.
- **Today** (dev W-790, one run each on a busy machine): `check` takes 4.2, 10.7 and 25.7 s at 100, 200 and 300 parts, 7.1, 21.5 and 81.7 s in the turned order, an empty program 3.6 s; the same as clauses in the body takes as long. By counts at 16, 32, 64 and 128 parts (dev W-791): the steps of the identity classes' keys and comparisons (`IdentityKeyWork`) 2,952, 25,360, 210,464, 1,715,264, the third power; turned 4,772, 61,320, 845,840, 12,383,264, the fourth. The rows of the premise supply, the parts of Contract Types, the walks of terms and the classes' nodes grow with the square, in both orders alike. The look-up of the names and the operands' contexts are linear. Parts that are independent of each other (800 of them: 7.3 s) are linear in every count (`TypeDagScalingTest.ASlotTakesTheSameWorkForEachOfItsParts`).
- **Cause:** by the counts, the keys and comparisons of `IdentityClasses` (Binding's classes of Type identity). Which reader asks for them, and why so often, is not traced.
- **Why it is not fixed:** nobody writes one requirement of a hundred parts, still less one in which each part names the last. With 16 parts no time is seen. Every size ended and was accepted; no harm.

## UC332 A specialization whose original's body writes a refused Name in an expression

- **Program:** `artifacts/units/f-repairs/hod/rv1/p/n04-bodyexpr-i`: `func g<T>(v: ref/T, y: ref/i32) -> i32` returns `drop1<Option<ref{origin k}/i32>>(.None)`, and `specialize func g<i32>(..)` has `let z: Option<ref{k}/i32> = .None`.
- **Right by SPEC:** INVALID, with two records: no Origin is declared in an expression (15.3.4), and `k` names nothing in the specialization, which does not see the original's body (23.1.2: an independent failure is reported).
- **Today** (with HO-D): the first record alone (`InvalidOriginBinding_Kd` at the Name). `MissingOriginBinding_Kd` at the specialization's `{k}` (5:23), which dev reported before, comes when the first is mended.
- **Cause:** `CompleteImplementationOrigins` makes every Name of the original's `DeclaredNames` known in its specializations and overrides, and that list holds the refused Names of the whole function, those of its body's expressions too. For a Name of the signature or of a Constraint that is right: the use rests on the one record.
- **Why it is not fixed:** no harm, for the program is refused all the same, and no realistic code (Agent Rule); none of the 118,538 stored programs does it.

## UC333 A function inside a Closure that names the Origin of an input which the Closure captures

- **Program:** `artifacts/units/k-owner/spechod/p/q2-capture-old`: `func outer(p: ref{origin a}/i32)`, in it `func [p] () -> i32`, and in that `func low(v: ref{a}/i32) -> ref{a}/i32 => v`.
- **Right by SPEC:** INVALID since HO-D (15.3.4: a signature declares its Origins in its header). `outer`'s header may not declare `a` for one input alone, and inside the Closure the name `p` is the captured one, so `{p}` is not that Origin.
- **Today** (with HO-D): refused at the Name (`InvalidOriginBinding_Kd`); `q2-capture-name` is refused too. Before it the old form was accepted.
- **Cause:** the Name was the one way to say the outer input's Origin behind a capture of the same name.
- **Why it is not fixed:** no harm, and no realistic code (Agent Rule). The ordinary text gives `low` its own Origin, `func low(v: ref/i32) -> ref{v}/i32` (`q2-capture-own`), and takes the same calls.

## UC328 A specialization's parameter that is a Function Type, whose input writes a projection that the original has not

- **Program:** `artifacts/units/q1617/uc328/min-spec-v` (today's spelling; `q1617/grid/p7/min-spec-v` and the review's own `l1-spec-v` there are in the old one).

  ```kimi
  contract Source
      associate Item
  contract Kept
      associate Item
  struct View {origin at}
      public let item: ref{at}/i32
  struct Free {origin a, origin b, origin c}
      b outlives c
      Self is Kept
      associate Item is View{a}
  struct Mark {origin m}
      Self is Source
      associate Source.Item is ref{m}/i32
      public let r: ref{m}/i32

  func keep<T is Source> {origin p, origin h} (t: T, v: View{p}, k: Option<ref{h}/T.(Source).Item>, l: ref{h}/i32, f: (View{p}) -> ()) -> i32
      return 0
  specialize func keep<Mark>(t: Mark, v: View{p}, k: Option<ref{h}/ref{t.m}/i32>, l: ref{h}/i32, f: (Free{a: p, b: t.m, c: h}.(Kept).Item) -> ()) -> i32 => 1
  ```

- **Right by SPEC:** valid (8.13.2): `Free{..}` needs `t.m outlives h`, and `k` needs the same by a layer that the original has at that place, so it is a premise for the Types of the parameters.
- **Today:** `UnprovenOriginRelation_Kd` at `Free{..}`, since Q-1617; dev before it (W-794) accepts. Accepted are the same projection as the parameter itself (`min-param-v`), the same header on an ordinary function (`min-func-v`) and `f: (View{p}) -> ()`, as the original writes it (`min-plain-v`).
- **Cause:** `JudgedAt` of a relation (`Binding.OriginPremises.cs`) sends the row to the Type argument because `t.m` is an Origin of the argument, and there the parameters are no premise. By the review one condition would mend it, `(ReferenceEquals(at, signature) ? signature is FunctionTypeKoto : !IsWithin(at, signature))`; not built, not run.
- **Why it is not fixed:** nobody writes a projection with all its Origins where the original has a plain Type, and no line says what it is for; a refusal, no harm. (Q-1617, 2027-01-02)

## UC334 A premise that states a part of a Type which holds a longer instance of itself, sixteen levels and more a round

- **Program:** `artifacts/units/q2001/x/u-premise-1-16-v`. One level is written here; the program has sixteen, `Option<Option<..<T>..>>`:

  ```kimi
  contract Grp
      associate Place
  struct Node<F is Grp>
      public let next: Array<F.(Grp).Place>
  struct Fam<T>
      Self is Grp
      associate Grp.Place is Node<Fam<Option<T>>>
      let one: i32

  group Ask
      public func owned<T is Owned>(x: ref/T) => ()
  struct Runner<V is Owned>
      Fam<V>.(Grp).Place is Owned
      let at: i32
      public func run(self: ref/Self, n: ref/Node<Fam<V>>) => Ask.owned(n)

  public func main() => ()
  ```

- **Right by SPEC:** valid (8.3.2: the premise states what the call asks).
- **Today** (with Q-2001): `TypeHeightLimit_Kd` at the call, with any number of levels, and also where the premise states the part of a later round (`q2001/g8/premise-1` to `-3`, 128 levels; `q2001/x/k-place-v`, 64). Dev before it accepted these after its climb; with eight levels a round and with one it did not end.
  The twin whose premise says `is not Owned` (`g8/premise-not`, INVALID) has this record in place of `NoApplicableOverload_Kd`.
- **Cause:** `Binding.SummaryCapability` refuses a part that grows (`GrowingPart`) before any premise is asked. `Binding.Supply` could answer the premise that states the very part (`u-premise-1-*`, `k-place-v`), by reading, not the one of a later round (`g8/premise-2`, `-3`).
- **Why it is not fixed:** no line says what such a program does: a Type that holds a Type sixteen levels deeper, and that one a deeper one again, without an end. A refusal, no harm.

## UC335 An override keeps under its base's view a borrow that only the override's Type relates

- **Program:** `artifacts/units/k-owner/guard/p/gt-virt-i`, the stored `virtBad`: an override keeps under its base's view a borrow that only the override's Type relates.
- **Right by SPEC:** the body is judged at its own signature, by which it is valid; the harm would need a view of the override as its base with a payload that is not `Owned`.
- **Today:** accepted, as the seven ways to such a view are all refused (`UnprovenConstraint_Kd`, SPEC 15.8.1; `artifacts/units/k-owner/guard/trial/p7`, `op-*`). Dev refused it.
- **Cause:** an open Type's names are given together with nothing (R7-M952).
- **Why it is not fixed:** no harm, for no caller can make the view.

## UC336 A meet with the Origin of a clause for every Origin is owed by a conformance

- **Program:** `artifacts/units/k-owner/guard/g4435/rv/b06-v`: a clause for every x names a view that is formed by a conformance over `a and x`, `C.(Vw).H{origin x} is Need<Gj{g: a and x, j: static}>`; the view needs the shorter of two borrows to be `static`.
- **Right by SPEC:** sound either way. By the letter of 8.5.4 what the Type needs of other Origins alone is owed by the call; here `a outlives static` is owed although the meet with x may hold it.
- **Today:** refused. The same meet under the struct's own relation, `K3{k: a and x, j: static}`, is accepted (`rv/b07-v`).
- **Cause:** `PartRows` takes the meet of a conformance's row apart; a struct's own relation is read whole.
- **Why it is not fixed:** unrealistic, a refusal, no harm: no body assumes what is not owed (`b01-i`, `b02-i` are refused). (G4435, first review, 2027-01-02)

## UC338 A number written in place under two premises that say Types of different structure for one associated Type

- **Program:** `artifacts/units/q1950/c/t8/order-num-v`, here without its unused functions (also `order-num-rev-v`, `order-some-num-v`, `order-some-num-rev-v` and the four `-back-v`):

  ```kimi
  contract Kind
      associate Part{origin s}
  func one<P is Kind> {origin s} (part: P.(Kind).Part{s}) -> i32 => 1
  func open<P is Kind>(x: ref/i32, z: ref/i32) -> i32
      x outlives z
      P.(Kind).Part{x} is i32
      P.(Kind).Part{z} is ref{z}/i32
      return one<P>(5)
  public func main() => ()
  ```

- **Right by SPEC:** valid: as it stands `5` fits the first stated Type alone, and the second only as a temporary that is lent (15.3.6 Applications, 10.2).
- **Today** (dev W-800, unchanged by Q-1950 part C): refused, `NoApplicableOverload_Kd` at the call; its INVALID twin `order-num-rev-i` is refused too.
- **Cause:** `FitsStated` (Binding) leaves a literal's own fit to the call, so a number fits every stated part and the two count as several.
- **Why it is not fixed:** the Types of one associated Type differ in their Origins alone, so no Type meets both premises and the function can never be called. A refusal, no harm. (Q-1950, 2027-01-02)

## UC339 A Type alone states an Origin above a meet whose region is reset to none

- **Program:** `artifacts/units/q1985/rv/p/v12-stated-read-i`: `let tie: Option<ref{n and x}/ref{y}/i32> = .None` in a function whose local is then set by `t = none`, n being the region of `none`; a nested body names t's region.
- **Right by SPEC:** INVALID (15.3.6, 15.6.5: the Type states that y outlives the meet of n and x, and nothing proves it where n is left out of t's candidate).
- **Today** (since Q-1985): accepted; dev W-797 refused it. The native prints the right value.
- **Cause:** a Type that only states a relation at a meet that names the region is not on the region's row (`RecordSupply`, "is no source"), so `Binding.IsVacant` calls the region vacant.
- **Why it is not fixed:** no value comes by such a statement (a value of y's gets in at the meet alone, which counts always: `v11-stated-cap-i` is refused), and nobody writes the Type of a local that stays empty so. No harm.

## UC341 The declaration to write has a header Origin that the Type's own associated Type makes superfluous
- **Program:** `artifacts/units/f-repairs/csp6/b/rv1/p/org-superfluous`: a Contract's `func look {origin a} (self: ref/Self, x: ref/Array<ref{a}/i32>) -> Self.View{a}`, and a Type with `associate Reader.View{_} is i32`.
- **Right by SPEC:** the member has no header, for `a` stands once in it (15.3.4).
- **Today:** the record gives `.. {origin a} .. -> i32`; written so, the member is `InvalidOriginBinding_Kd`, which names `a`.
- **Cause:** the line has the Contract's header as it is (Q-1974).
- **Why it is not fixed:** nobody binds a family of borrows to a Type without one, and the next record says what to take away; no harm. (Q-1974, 2027-01-02)

## UC342 The declaration to write gives a Property's setter the receiver's Origin where the Contract omits one
- **Program:** `artifacts/units/f-repairs/csp6/b/p/property-of-a-pair-layer-with-set`: `contract Looker<s/T>` with `property item: s/i64 has get, set`, and `Self is Looker<ref{static}/string>`.
- **Right by SPEC:** in the getter's result the omitted Origin is `self`'s (15.4.3), in `set(value: T)` it is the value's own (11.9), so no one Type of a header says both.
- **Today:** the record gives `computed item: ref{self}/i64` with `get()` and `set(value: ref{self}/i64)`; written so, the member is refused and the record stays.
- **Cause:** the setter's `T` is the text of the header's part, whose Origins are those of the getter (Q-1974).
- **Why it is not fixed:** a Contract that lets the pair of its argument choose the borrow of another Type, for a Property with a setter, is no form that a program needs; no harm. (Q-1974, 2027-01-02)
