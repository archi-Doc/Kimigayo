# A Contract Requires a Compiler-intrinsic Contract Only as a Parent — Specification Draft and Implementation Plan (r3)

| | |
| --- | --- |
| Status | 取り込み済み (closed 2026-12-27; dispositions in `docs/archive/INTEGRATED.md`). |
| Revision | r3, 2026-12-25, with the changes of §0.4 (2026-12-26). r2: 2026-12-12, on `c69d9e4fe`. r1: 2026-11-29, Japanese. |
| Base | dev `cd6bcd1430` (window W-656), 4,289 commits after r2's base. Checked again on dev `d940abf9f4` (W-689) with the documents of W-690 (§0.4). |
| Decision | Option B, approved by the owner (§2). |
| Class | Major: a SPEC revision that moves acceptance. |
| Start | Now, by the owner's order of 2026-12-26 (§12). |
| Planning session | Front. The cause is in Binding. |
| Consents | Back: the Kimi library hunks (U1a) and the table's hunk (U2). Middle: decision 10, which amends its R7-M258, and the RP17 consent run, because U2 moves acceptance (DECISIONS Q23). Hunks in another area's test classes get that area's review (§9.2). |
| Documents | The Coordinator lands the text of §4 and §5. Each change is a quoted old/new pair, ready for the board's document requests (DECISIONS Q24). |

## 0. What r3 changes

r3 checks r2 against dev `cd6bcd1430` and applies the findings of an independent review (§0.2). The language rule and the owner's decisions are unchanged. The implementation plan gains a fix unit before the library change, splits the test migration in three and follows today's process.

### 0.1. Consistency with dev `cd6bcd1430`

| # | Finding | Change in r3 |
| --- | --- | --- |
| E1 | Every program of §8 was run again with the Release CLI of `cd6bcd1430`. No base result differs from r2's. | The base column now stands for `cd6bcd1430`. The Platform cell that r2 left open is filled. |
| E2 | Two old texts are gone: the `Owned` sentence of SPEC 15.2.3, and the COMPILER_ARCHITECTURE row, which gained `Components` and `StaticOrigins` (DECISIONS R7-M642). All other old texts still match. | §4.8 and §5.3 quote today's text. |
| E3 | `Kimi.Transferable` is implemented (R7-M642, PLAN G124 closed). A Transferable parent can rest on a limit. | Decision 10 is taken again (§7.3). r2's §10.2 and its G124 request go. |
| E4 | New code reads the body form: `SuppliesOwned` (`Binding.Contracts.cs:297-321`, DECISIONS R7-M424), which publishes `BoundContract.ImpliesOwned`. | U2 removes it. U2 is no longer a Small diff (§7.6). R7-M424 is superseded in part (§5.2). |
| E5 | The test inventory grew from 38 positive body lines in 19 files to 57 in 21. | §9.3 is new. U1b is split into three units. |
| E6 | Process rules moved: DECISIONS Q31 rule 5 (the whole suite on the prototype), Q33 (repairs by difference), Q34 (the freeze), the worktree folder and `quiet_guard.py`. | §9 follows them. |

### 0.2. Independent review of r2

A reviewer who wrote none of the plan read r2 against `cd6bcd1430` and ran its programs, 54 test programs in both spellings and 78 generated parent/body pairs. Verdict: **REVISE**. Option B, the main code change and the SPEC wording stand. The author confirmed findings S1 to S4 on the CLI or in the source before applying them. The same reviewer then read r3's difference (§0.3).

| # | Kind | Finding | Resolution in r3 |
| --- | --- | --- | --- |
| S1 | Blocking | The exposure is wider than r2 says. When one conformance clause of a Type fails, another valid clause of the same Type that reaches the same ancestor gets a false `InvalidConstraint_Kd`, with user parents too. With `Platform: Copy`, every Board that lacks a member would gain it, and seven existing test rows would break. | §10.1 states the family. Decision 11 is replaced: a fix unit, UF, lands first (§9.2). |
| S2 | Blocking | Decision 10 does move a record: a Transferable ancestor that rests on a limit loses its own `Unsupported_Kd`. | §7.3 decides again with that fact, names the record and adds the moved row L3. |
| S3 | Blocking | `SuppliesOwned` becomes dead code (E4). | §5.2, §7.2, §7.6, U2. |
| S4 | Blocking | U1a's evidence "fixture IR identical" cannot hold: generated IR embeds `Core.kimi` line numbers, and U1a removes four lines there. | U1a compares after mapping those positions, and states the expected difference. |
| S5 | Blocking | The inventory is stale (E5). | §9.3. |
| S6 | Blocking | The plan misses the start gate, the whole-suite run and today's paths (E6). | §9.1, §9.2, §12. |
| S7 | Note | The Dependent row misses the common conformer, which has its own `Self is Copy`. `AssertBindingCodes` compares distinct codes only, so it cannot pin these counts. | Row Dependent-own; the rows use `CompilationTestHelper.AssertBindingRecordsAtLines` (§8.3). |
| S8 | Note | HCopy and HPay repeat rows that JIP already has. Generic and nested Contracts, an object form and a rooted parent are missing. | §8.1. |
| S9 | Note | `KimiLibraryKinds.cs` may count as a library index file (R7-M2), which is the Back's. | The Back reviews that hunk (§9.2, U2). |
| S10 | Note | PLAN G1772 and G1773 spell a Contract with the body form. Both programs give no record on `cd6bcd1430`. | §5.4 tells the Front, which decides whether the rows close. |

### 0.3. Repeated review of r3's difference

The same reviewer read r3's first draft against r2. Verdict: **REVISE**, with two blocking findings in new text; the other findings of §0.2 were resolved. Both were confirmed on the CLI or in the source and are applied: UF's analysis lacked a second writer, the duplicate rows and the DECISIONS entry it departs from (§5.2, §9.2, §10.1), and U1a's fixture comparison named no runs that hold the fixtures (§9.2). Seven notes are applied as well. On the second draft the reviewer's verdict was **ACCEPT**; its four further notes are applied (§0.2, §9.2).

### 0.4. Changes for W-690

An independent review checked r3 on dev `d940abf9f4` (W-689), on W-690's Back head and against W-690's documents, and ran every program of §8 and §10.1. Where §0.1 to §0.3 name UF, they tell r3's history; the text from §1 on is the plan that is built.

| # | Finding | Change |
| --- | --- | --- |
| N1 | The false record of §10.1 is gone in every row since W-659: a check names the failed inputs that it read, and a record that rests on a reported one is not published (DECISIONS R7-M650, R7-M658). 87 generated parent/body pairs give the same records in both forms, and an independent failure at the other clause keeps its record. | Unit UF goes, with its window, its DECISIONS entry and its PLAN row. U0 pins the rows that U1a and U1b rely on. |
| N2 | SPEC 15.2.3's sentence reads "the environment of an erased function (§7.7.4)" now. All other old texts still match. | §4.8. |
| N3 | `contract Tree` with `associate Child is Tree` is a recursive Contract, an error since W-685 (the owner's O-1106 (8), DECISIONS R7-M583). | §8.1: row CopyNode replaces CopyTree. |
| N4 | Dependent records are gone: Cond and G give one record, not two; the `Self is Shape` analogues of Dependent, Dependent-own, X-bcopy and X-bowned give the clause's record alone. PLAN G1451's programs give the parent's record alone. | §8.1 to §8.3, §5.4, §10.2. |
| N5 | Two new test lines write the body form. `PairVarianceTest`'s row expects no record since R7-M710. | §9.2, §9.3. |
| N6 | The owner's order of 2026-12-26 answers OQ1. DECISIONS Q43 (nobody waits for a long check) is new. | Header, §9.1, §9.2, §12. |

The lines of §7 at `d940abf9f4`: `KimiLibraryKinds.cs:28-35, 41-43, 49-50` and the setters at 64, 65 and 68; `Binding.Constraints.cs:151-153`, 922-932 and 934; `Binding.ContractMatching.cs:282` and 692-711; `Binding.Contracts.cs:236-254` and 299-322; `Binding.Contracts.Model.cs:63-69`; `Binding.OriginPremises.cs:786`; `Binding.ConstraintOperands.cs:115`; `Binding.CopyDeclarations.cs:17`. `Binding.ContractSolver.cs` holds no such comment any more. Each unit finds its lines again by name when it starts.

## 1. Purpose

A Contract states the positive requirements on its `Self` only in its parent list. This covers user Contracts and every compiler-intrinsic Contract except Callable. The body form `Self is X` means the same as the parent `X` today, so it is a second spelling and goes.

```kimi
// Before: two spellings with one meaning (SPEC 8.7.1).
public contract Position: Equatable, Utf8Format
    Self is Copy
    Self is Owned
    effect Utf8Format.format confined

// After: the one spelling.
public contract Position: Equatable, Utf8Format, Copy, Owned
    effect Utf8Format.format confined
```

## 2. Decisions

The owner's answers are quoted verbatim.

| # | Decision | Source |
| --- | --- | --- |
| 1 | Option B: a Contract states a positive requirement on `Self` only in its parent list. | Owner: 「B案で行きましょう。」 |
| 2 | One sentence applies the rule to every compiler-intrinsic Contract except Callable: Copy, Owned, ObjectPayload, Sealed, PrimitiveInteger and Transferable. | Owner: 「a」 |
| 3 | This unit does not update SPECJ. | Owner: 「しない」 |
| 4 | The body form gets `InvalidConstraint_Kd`, the record `Self is Shape` already gets for a user Contract. No new vocabulary and no repair candidate. | Owner: 「このユニットでは記録を同じにするだけにして、新しい語彙は加えません。」 |
| 5 | `Self is not ObjectPayload` stays, as the only valid Contract-wide `Self` clause. | Recommended option. Owner: 「他も、推奨の仕様で結構です。」 |
| 6 | O-153 (1a) stays: an intrinsic parent does not opt a conforming Type in. | Same |
| 7 | A Contract can no longer select one intrinsic requirement with `#if`. DECISIONS records this as a limit. | Same |
| 8 | No `docs/proposals` text. As with O-153, the SPEC commit states the reason and how the Principles hold (§6). | Same |
| 9 | The cause is in Binding, so the Front plans. The Back consents to and reviews the library change. The Coordinator lands the documents. | Same (WORKFLOW Sessions) |
| 10 | Taken again in r3. A judged intrinsic ancestor is not a conformance judgment of its own: `FailAncestorLimit` reads `Judged` (§7.3). It removes one record, a Transferable ancestor's own limit record. | Planning session. This selects records (DECISIONS Q13). It amends the Middle's R7-M258, so the Middle consents. A disagreement goes to the owner (WORKFLOW Owner decisions). |
| 11 | Taken again for W-690. The false record of §10.1 is gone, so no fix unit precedes the change. U0 pins its programs before any library or test Contract moves to the parent form. | Planning session, on the review of §0.4. |

## 3. The rule after the change

A Contract requires something of its `Self` only in these ways.

| Requirement | Written as | Meaning |
| --- | --- | --- |
| A user Contract `B` | `contract C: B` | Refinement (SPEC 8.4.3). Unchanged. |
| A compiler-intrinsic Contract `X` other than Callable | `contract C: X` | Each conforming Type satisfies X by X's own rules. The parent does not opt a Type in. |
| Not ObjectPayload | `Self is not ObjectPayload` in the body | Unchanged. The only valid Contract-wide `Self` clause. |
| Callable | Cannot be written | Unchanged (O-153 (2a)). |
| A projection of `Self` (`Self.(C).X is R`) | A body clause | Unchanged. A projection is not `Self` itself (SPEC 8.5.3). |
| Any other `Self` clause | — | An error. This now includes the body forms `Self is Copy`, `Self is Owned` and `Self is ObjectPayload`. |

The two rules differ on this program only in acceptance and records. Generated code and compile time are the same.

```kimi
contract Shape
    Self is Copy
    func area(self: Self) -> i32
```

- **Before:** accepted, with the meaning of `contract Shape: Copy`.
- **After:** `InvalidConstraint_Kd` at `Self is Copy`, the record `Self is Shape` gets. No repair candidate.
- `contract Shape: Copy` is accepted before and after.

## 4. SPEC revision

Each old text below matches the documents of W-690 verbatim. The changes come in two parts. Part 1 (§4.1, §4.2, §4.7, §4.9) changes only examples and tables. It is valid under the current rule too, because a parent and a body clause mean the same today, so it lands with U1a. Part 2 (§4.3-§4.6, §4.8) changes the rule and lands in the same window as U2.

### 4.1. §4.6.1 Positions, the example (part 1)

Old:

```kimi
public contract Position: Equatable, Utf8Format
    Self is Copy
    Self is Owned
    effect Utf8Format.format confined
    func tryResolve(self: Self, length: isize) -> Option<isize>
```

New:

```kimi
public contract Position: Equatable, Utf8Format, Copy, Owned
    effect Utf8Format.format confined
    func tryResolve(self: Self, length: isize) -> Option<isize>
```

### 4.2. §4.6.3 Resolution, the example (part 1)

Old:

```kimi
public contract PositionRange: Equatable, Utf8Format
    Self is Copy
    Self is Owned
    effect Utf8Format.format confined
    func tryResolve(self: Self, length: isize) -> Option<ResolvedRange>
```

New:

```kimi
public contract PositionRange: Equatable, Utf8Format, Copy, Owned
    effect Utf8Format.format confined
    func tryResolve(self: Self, length: isize) -> Option<ResolvedRange>
```

### 4.3. §8.4.3 Refinement, one sentence of the first paragraph (part 2)

Old:

> Inside a Contract, a clause `Self is C` for a user Contract `C` is an error; `C` is listed as a parent instead (compiler-intrinsic Contracts: [§8.7.1](#871-compiler-intrinsic-contracts)).

New:

> Inside a Contract, a clause `Self is C` is an error for every Contract `C`; a user Contract, or a compiler-intrinsic one other than Callable, is listed as a parent instead (Callable and `Self is not ObjectPayload`: [§8.7.1](#871-compiler-intrinsic-contracts)).

### 4.4. §8.7.1 Compiler-intrinsic Contracts, the paragraph after the table (part 2)

Old:

> In a struct or enum declaration, `Self is not ObjectPayload` is the only negated `Self` clause; it is the opt-out of [§8.7.3](#873-objectpayload). In a Contract, `Self is X` with X one of Copy, Owned and ObjectPayload, and `Self is not ObjectPayload`, is a requirement that every conforming Type satisfies X by X's own rules; listing X as a refinement parent (`contract C: Copy`) means the same as `Self is X` in its body. Neither form opts a conforming Type in: a struct or enum conforming to a Contract that requires Copy is Copy only by its own `Self is Copy`, optionally `when P` ([§3.5.2](03-types-and-values.md#352-copy-capability)), and otherwise the requirement fails. Callable is written only as a requirement `Callable<r, S>` or `Callable<S>` in a Constraint ([§8.10](#810-callable-constraints)): a bare `Callable`, in a Constraint or as a refinement parent, and either form as a refinement parent are errors. Any other Contract-wide clause whose subject is `Self` (a projection of `Self` is not, [§8.5.3](#853-constraints-on-inherited-associated-types)) is an error: a user Contract is related by refinement (`contract C: B`, [§8.4.3](#843-refinement)), and an identity premise on `Self` such as `Self is i32` would admit at most one conforming Type, and `Self is Self` states nothing.

New:

> In a struct or enum declaration, `Self is not ObjectPayload` is the only negated `Self` clause; it is the opt-out of [§8.7.3](#873-objectpayload). In a Contract, a compiler-intrinsic Contract X other than Callable is required of `Self` only as a refinement parent (`contract C: Copy`, [§8.4.3](#843-refinement)): every conforming Type must satisfy X by X's own rules, and the parent never opts a conforming Type in. A struct or enum conforming to a Contract that requires Copy is Copy only by its own `Self is Copy`, optionally `when P` ([§3.5.2](03-types-and-values.md#352-copy-capability)), and otherwise the requirement fails. Callable is written only as a requirement `Callable<r, S>` or `Callable<S>` in a Constraint ([§8.10](#810-callable-constraints)): a bare `Callable`, in a Constraint or as a refinement parent, and either form as a refinement parent are errors. The only valid Contract-wide clause whose subject is `Self` (a projection of `Self` is not one, [§8.5.3](#853-constraints-on-inherited-associated-types)) is `Self is not ObjectPayload`, which every conforming Type must satisfy by ObjectPayload's own rules. Any other is an error: a Contract is required of `Self` only by refinement, an identity premise on `Self` such as `Self is i32` would admit at most one conforming Type, and `Self is Self` states nothing.

What changes:

- The sentence that made `Self is X` and the parent X the same is replaced. Now a compiler-intrinsic X other than Callable is required *of `Self`* only as a parent (decision 2). The words "of `Self`" are needed: without them the sentence would also seem to forbid a requirement's Constraint `T is Copy` (the §8.4.2 example) and `associate Element is Copy` (row Of-self).
- With one form left, "Neither form opts a conforming Type in" becomes "the parent never opts a conforming Type in" (decision 6).
- The negation is stated as the only valid Contract-wide `Self` clause (decision 5). The sentence on other `Self` clauses now follows it, and its reason states the parent rule once, for every Contract.

### 4.5. §8.7.1 Compiler-intrinsic Contracts, the example (part 2)

Old:

```kimi
struct Pair<T>
    Self is Copy when T is Copy     // Derived Copy.
    Self is Owned when T is Owned   // Checked; grants nothing.
    var first: T
    var second: T

struct Plain
    Self is Sealed                  // Error: Sealed is structural.

contract Shape
    Self is Copy                    // Every conforming Type is Copy.

contract Named
    Self is Shape                   // Error: write contract Named: Shape.
```

New:

```kimi
struct Pair<T>
    Self is Copy when T is Copy     // Derived Copy.
    Self is Owned when T is Owned   // Checked; grants nothing.
    var first: T
    var second: T

struct Plain
    Self is Sealed                  // Error: Sealed is structural.

contract Shape: Copy                // A conforming Type is Copy only by its own Self is Copy.
    Self is not ObjectPayload       // The one Contract-wide Self clause.

contract Named
    Self is Copy                    // Error: write contract Named: Copy.
    Self is Shape                   // Error: write contract Named: Shape.
```

The old comment "Every conforming Type is Copy" reads, after O-153, as if the Contract made its conforming Types Copy, so it is corrected here too.

### 4.6. §8.7.3 ObjectPayload, the **Contracts.** paragraph (part 2)

Old:

> **Contracts.** A Contract whose requirement signatures form object forms over `Self` must have `Self is ObjectPayload` Proven, declared or inherited; `T is C` then supplies `T is ObjectPayload`. A positive and a negative form together are contradictory evidence.

New:

> **Contracts.** A Contract whose requirement signatures form object forms over `Self` must have ObjectPayload as an ancestor ([§8.7.1](#871-compiler-intrinsic-contracts)), directly or through a user Contract; `T is C` then supplies `T is ObjectPayload`. In any Contract, ObjectPayload as an ancestor together with `Self is not ObjectPayload`, declared or inherited, is contradictory evidence.

After the change, an ancestor is the only way `Self is ObjectPayload` is Proven inside a Contract, so the requirement names it directly. As in the old text, the contradiction rule applies to a Contract with no object form, and to either side inherited from an ancestor (§8, rows Both, Inh and Inh3).

### 4.7. §8.12 Runtime Contracts, the example (part 1)

Old:

```kimi
contract Speaker
    Self is ObjectPayload
    func speak(self: objref/Self) -> string
```

New:

```kimi
contract Speaker: ObjectPayload
    func speak(self: objref/Self) -> string
```

The rest of the example (`announce`) is unchanged.

### 4.8. §15.2.3 `static` and `Owned`, the list of what requires `Owned` (part 2)

Old (15:278):

> `Owned` is required by static storage, payload erasure into views, the environment of an erased function ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), cyclic-factory payloads ([§13.6.2](13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle)), exclusive lending through shared access ([§15.5](#155-exclusive-origins)), a value taken past a shared layer ([§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places)) and declared Constraints only.

New:

> `Owned` is required by static storage, payload erasure into views, the environment of an erased function ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), cyclic-factory payloads ([§13.6.2](13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle)), exclusive lending through shared access ([§15.5](#155-exclusive-origins)), a value taken past a shared layer ([§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places)), declared Constraints and Contracts that refine it ([§8.7.1](08-generics-constraints-and-contracts.md#871-compiler-intrinsic-contracts)) only.

The old list covered a Contract's Owned through the body clause `Self is Owned`, a declared Constraint. Once Owned is written only as a parent, the "only" list would leave it out, so Contracts that refine Owned are added (not every refinement). The rest of the paragraph is unchanged. No other SPEC sentence lists where Copy, Owned or Transferable is required; 15.2.4 names no form in which a Contract requires Transferable and needs no change.

### 4.9. §22.1 Required Kimi declarations, three table rows (part 1)

Old:

> | `Position: Equatable, Utf8Format` | closed Contract, `Self is Copy`, `Self is Owned`, `effect Utf8Format.format confined`, `func tryResolve(self: Self, length: isize) -> Option<isize>`; conforming Types exactly the twelve integer Types, `FromEnd<T>`, `Start`, `End` ([§4.6.1](04-arrays-indexing-and-slices.md#461-positions)) |
> | `PositionRange: Equatable, Utf8Format` | closed Contract, `Self is Copy`, `Self is Owned`, `effect Utf8Format.format confined`, `func tryResolve(self: Self, length: isize) -> Option<ResolvedRange>`; conforming Types exactly `Range`, `ClosedRange`, `ResolvedRange` ([§4.6.3](04-arrays-indexing-and-slices.md#463-resolution)) |

New:

> | `Position: Equatable, Utf8Format, Copy, Owned` | closed Contract, `effect Utf8Format.format confined`, `func tryResolve(self: Self, length: isize) -> Option<isize>`; conforming Types exactly the twelve integer Types, `FromEnd<T>`, `Start`, `End` ([§4.6.1](04-arrays-indexing-and-slices.md#461-positions)) |
> | `PositionRange: Equatable, Utf8Format, Copy, Owned` | closed Contract, `effect Utf8Format.format confined`, `func tryResolve(self: Self, length: isize) -> Option<ResolvedRange>`; conforming Types exactly `Range`, `ClosedRange`, `ResolvedRange` ([§4.6.3](04-arrays-indexing-and-slices.md#463-resolution)) |

The `Platform` row changes in its first two cells only.

Old: `` | `Platform` | static Contract, `Self is Copy`: `func start(boot: Boot) -> Self`, … ``

New: `` | `Platform: Copy` | static Contract: `func start(boot: Boot) -> Self`, … ``

The list of requirements after `…` is unchanged.

### 4.10. Unchanged

| Place | Reason |
| --- | --- |
| §8.3.2, the Contract refinement row | "`T is C` supplies each ancestor conformance" already gives `T is X` for an intrinsic parent X. |
| §6.1.4 | "one on the conforming Self is an implementation requirement" still holds for projections and for the negation. |
| §8.3.3, "what `Self is K` supplies" | `K` there is a Contract binding (`T is K`), not a body clause. |
| Appendix F, `ContractDeclaration` | The grammar is unchanged. A semantic rule rejects the body `Self is X`. |
| Appendix E, "Compiler-intrinsic Contract" | It names the seven Contracts and nothing about their form. |
| The struct `Self is Copy` in §3.5.2, §8.8 and §22.4.5, and IMPL 21.6's `InterruptFrame` | A Type's own declaration. Out of scope. |
| SPECJ, GUIDE | Decision 3. GUIDE's `Self is Copy` lines are about structs. |

## 5. Other documents

### 5.1. LIBRARY (automatic: the public declarations' text changes; part 1, with U1a)

§3.1 Positions and Ranges, two table rows.

Old:

> | `Position: Equatable, Utf8Format` | `tryResolve(self: Self, length: isize) -> Option<isize>` | Resolves to a boundary in `[0, length]`, or `None` (also when `length < 0`). Implies Copy and Owned; `format` has the `confined` bound, which a generic `format` call on a position uses. … |
> | `PositionRange: Equatable, Utf8Format` | `tryResolve(self: Self, length: isize) -> Option<ResolvedRange>` | Resolves to a validated interval, or `None`. Implies Copy and Owned; `format` has the `confined` bound. … |

New:

> | `Position: Equatable, Utf8Format, Copy, Owned` | `tryResolve(self: Self, length: isize) -> Option<isize>` | Resolves to a boundary in `[0, length]`, or `None` (also when `length < 0`). `format` has the `confined` bound, which a generic `format` call on a position uses. … |
> | `PositionRange: Equatable, Utf8Format, Copy, Owned` | `tryResolve(self: Self, length: isize) -> Option<ResolvedRange>` | Resolves to a validated interval, or `None`. `format` has the `confined` bound. … |

"Implies Copy and Owned;" repeats the header, so it goes. The text after `…` is unchanged.

§9 Freestanding Platform, first paragraph.

Old: "a static Contract with `Self is Copy`, declared on every target."

New: "a static Contract refining Copy, declared on every target."

### 5.2. DECISIONS (drafted by U2's implementer; the Coordinator numbers and lands it in U2's window)

> - **R7-Mxxx A Contract requires a compiler-intrinsic Contract of its `Self` only as a refinement parent** (Front, 2026-12-xx; the owner's O-xxx, option B; Major; U1a `…`, U1b-1 to U1b-3 `…`, U2 `…`; SPEC 4.6.1, 4.6.3, 8.4.3, 8.7.1, 8.7.3, 8.12, 15.2.3 and 22.1 land with it) SPEC 8.4.3, 8.7.1, 8.7.3.
>   - Adopted: a positive requirement on a Contract's `Self` is written only as a refinement parent, for every Contract but Callable. A judged intrinsic X is a parent (BU-152). A Contract-wide `Self is X` is `InvalidConstraint_Kd` at the clause, the record of `Self is B` for a user Contract B, through the existing subject check (no new branch). `Self is not ObjectPayload` is the only valid Contract-wide `Self` clause. The parent never opts a Type in (O-153 (1a)).
>   - A judged intrinsic ancestor is no conformance judgment of its own at the clause: `FailAncestorLimit` reads `Judged`, and joins the table's readers. Its conformance is the capability judgment (BU-152), whose limit joins the refinement's judgment. Moves: a Transferable ancestor that rests on a limit no longer adds its own `Unsupported_Kd` beside the refinement's refutation (ComponentSummaryTest rev-transferable), as an Owned one never did (rev-own). Sealed and PrimitiveInteger rest on no limit (rev-sealed). The Middle consented (R7-M258's owner).
>   - Removes: the `SelfRequirement` column of `IntrinsicContract` (the setters on the Copy, Owned and ObjectPayload rows; the rows stay). `IsSelfRequirement`'s positive branch; what remains, renamed `IsObjectPayloadNegation`, reads `IntrinsicKind.ObjectPayload` directly. `SuppliesOwned`: a Contract implies Owned exactly when it is the library's Owned or has it among its Ancestors. The library's three body forms (Position, PositionRange, Platform).
>   - Rejected: keeping both spellings (Principle 1: the body form has no benefit of its own). The body form as the one form (a user Contract stays a parent by 8.4.3, and Sealed, PrimitiveInteger and Transferable would gain a body form). A parent form of the negation (`contract C: not ObjectPayload`: new syntax for a clause that names no Contract). A record of its own or a repair candidate in this unit (the owner: no new vocabulary). For `FailAncestorLimit`, dropping the exemption (rev-own gains a second, limit record for one judgment), listing kinds at the reader (a second copy of the table), or a column that keeps Transferable's record (two intrinsics judged alike would differ without a reason).
>   - Limit: a Contract can no longer select one intrinsic requirement by `#if`; `#if` or `#switch` over whole declarations can.
>   - Supersedes in part BU-152: "a judged compiler-intrinsic X as a refinement parent and `Self is X` in a Contract are one requirement", "from either form", "Neither form opts a Type in" (now: the parent never does), and "a Contract's Self clause" in its list of the table's readers, which gains `FailAncestorLimit`. Supersedes in part R7-M258's "(not a `SelfRequirement` intrinsic: `contract C: Owned` is `Self is Owned` in C's body)"; the exemption stands, for the reason above. Supersedes in part R7-M424: "or holds a clause whose supplied part is `Self is Owned` for the declaring Contract's own Self (`SuppliesOwned`)", and "SPEC 8.4.3 and 8.7.1 admit no other Contract-wide Self clause that could imply Owned" (now: none can).

No other entry is needed: UF is dropped (§0.4).

### 5.3. COMPILER_ARCHITECTURE (automatic: a recorded contract changes; with U2)

Canonical components, the row "Intrinsic Contracts (SPEC 8.7.1)" (line 175), second cell.

Old:

> `IntrinsicContract.Of`: one row per `IntrinsicKind`, None included, of what Binding decides for it (`Judged`, `Declaration`, `SelfRequirement`; `Components`, K judged over the components whose OwnedOrigins a Type has, and `StaticOrigins`, each Origin of those `static`; DECISIONS R7-M642); a judged intrinsic is a refinement parent whose conformance, as a parent or a Contract clause, is the capability judgment, and never opts a Type in; a judged intrinsic's library declaration is a Contract declaration Binding binds (`BindsDeclaration`: indexed, header and body), so its ancestors and Constraints are its written header's; Callable has no Contract shape and is only registered; a new intrinsic adds a row, never a case at a reader (DECISIONS BU-20, BU-152, R7-M26)

New:

> `IntrinsicContract.Of`: one row per `IntrinsicKind`, None included, of what Binding decides for it (`Judged`, `Declaration`; `Components`, K judged over the components whose OwnedOrigins a Type has, and `StaticOrigins`, each Origin of those `static`; DECISIONS R7-M642); a judged intrinsic is a refinement parent, the one form in which a Contract requires it of `Self`, whose conformance is the capability judgment and never opts a Type in; a judged intrinsic's library declaration is a Contract declaration Binding binds (`BindsDeclaration`: indexed, header and body), so its ancestors and Constraints are its written header's; Callable has no Contract shape and is only registered; a new intrinsic adds a row, never a case at a reader (DECISIONS BU-20, BU-152, R7-M26, R7-Mxxx)

The row "Owned atoms", which names a Contract's `ImpliesOwned` (R7-M424), stays true.

### 5.4. PLAN (automatic; the Coordinator numbers new rows)

- **G1451.** Its programs (a Contract whose parent failed, a struct with its own `Self is Copy` that conforms to it) give the parent's record alone on `d940abf9f4`. The Front closes the row; no row is opened for §10.1.
- **G1772, G1773.** Their programs write `contract Dup` with `Self is Copy`. Rebuilt from their text, both give no record on `cd6bcd1430` in either spelling, and none on `d940abf9f4`. The Front checks whether the rows close; if one stays, its program takes the parent form with U2.
- **G207** stays as it is: decision 10 changes the exemption, not a run condition, which its text rules out.
- Whether PLAN gets a row for the unit itself is the Coordinator's choice.

### 5.5. Unchanged documents

STATUS (no supported boundary moves), GUIDE, SPECJ, CODEMAP (no owner file or entry point changes), DIAGNOSTICS (no record or vocabulary changes). PLAN_HISTORY gets only the lines that closed PLAN rows leave (§5.4).

## 6. How the Principles hold (for the SPEC commit)

| Principle | How it holds |
| --- | --- |
| 1. One Concept, One Canonical Form | Of two spellings with one meaning, the body form goes. Its only benefit of its own is choosing one requirement with `#if`, and no program does that. |
| 2. Local Reasoning | The Contracts a `Self` must satisfy can all be read from the header. The body keeps operations, effect bounds and constraints on associated Types. |
| 3. Explicit Semantics | `Self is Copy` in a struct (a request for derived Copy) and `Self is Copy` in a Contract (a requirement) looked the same and meant different things. Contracts no longer use that spelling. `Self is not ObjectPayload` keeps two meanings, an opt-out in a struct and a requirement in a Contract (decision 5): a negation names no Contract, so it cannot be a parent, and keeping this one clause is smaller than adding syntax. |
| 4. Compiler Server Protocol | The body form gets the existing `InvalidConstraint_Kd`, with no new vocabulary. A later repair candidate "move to the parent list" can guarantee that it keeps the meaning, because SPEC defined the two forms as the same. |
| Implementation Design (consistent, short) | One rule, "a Contract's positive requirement on `Self` is a parent", holds without exception for user Contracts and every intrinsic. The code loses an allowlist (the `SelfRequirement` column). |

## 7. Design

Sites are under `src/Kimi/Compiler/Binding/` unless another folder is named. Lines are those of `cd6bcd1430`.

### 7.1. The chain

- **Required meaning.** SPEC 8.4.3 and 8.7.1 (as revised): inside a Contract, a positive Contract-wide `Self is X` is an error for every Contract X. A compiler-intrinsic X other than Callable is required only as a parent. `Self is not ObjectPayload` stays valid.
- **What the representation wrongly allows.** `IntrinsicContract.SelfRequirement` marks Copy, Owned and ObjectPayload as allowed in a Contract's body. `IsSelfRequirement` reads it, so `BindConstraint` treats the clause as an input of the Contract's environment (`contractSelfClause`, `Binding.Constraints.cs:917`). The clause then passes the subject check that rejects `Self is Shape`.
- **Owner.** Binding's constraint binding (`Binding.Constraints.cs`) decides whether a clause's subject is valid. The table (`KimiLibraryKinds.cs`) decides per-intrinsic facts. The design reads both owners and creates none.
- **What becomes unnecessary.** The `SelfRequirement` column, the positive branch of `IsSelfRequirement`, and the clause walk of `SuppliesOwned`. Without the first two, `Self is Copy` in a Contract is not `input`, `validSubject` is false, and the existing branch records `InvalidConstraint_Kd` (`Binding.Constraints.cs:925-947`), as for `Self is Shape`. The clause's requirement is then an Error, so no Contract clause can supply `Self is Owned` any more.

### 7.2. Sites sharing the cause

Found with `git grep` for `SelfRequirement`, `SuppliesOwned` and `ImpliesOwned` over `src/`, and a search of the comments that describe the body form.

| Site | Today | After |
| --- | --- | --- |
| `KimiLibraryKinds.cs:47-48` and the setters at 62, 63 and 66 | The column. | Deleted. |
| `KimiLibraryKinds.cs:28-34` (the table's contract comment), 39-41 (`Judged`'s summary) | List "a Contract's Self clause" among the readers and omit `FailAncestorLimit`. Say "as a Contract's `Self is K` is … neither form opts the conforming Type in". | Reworded: one form; the reader list drops the Self clause and names `FailAncestorLimit`. |
| `Binding.Constraints.cs:149-151` `IsSelfRequirement` | Positive column test, or the ObjectPayload negation. | `IsObjectPayloadNegation`: the negation only. |
| `Binding.Constraints.cs:917`, its use | `guess \|\| IsSelfRequirement(requirement)` | `guess \|\| IsObjectPayloadNegation(requirement)`. A guessed requirement keeps its treatment: `Self is Copy and` gives `MissingSyntax_Kd` only. |
| `Binding.Constraints.cs:905-914` (two comments) | "a `Self` clause with a table Self requirement"; "`Self is K` for the table's Self requirements and `Self is not ObjectPayload` are …". | Name the negation only. |
| `Binding.ContractMatching.cs:686-693` `FailAncestorLimit` (test at 689) | `!…SelfRequirement`: exempts Copy, Owned and ObjectPayload ancestors. | `!…Judged`: exempts every judged intrinsic ancestor (§7.3). |
| `Binding.ContractMatching.cs:672-685` (its comment) and 266 | "`contract C: Owned` means `Self is Owned` in C's body (SPEC 8.7.1, SelfRequirement)"; "as a Contract clause is proven". | Reason restated from BU-152; the clause wording goes. |
| `Binding.Contracts.cs:297-321` `SuppliesOwned`, its uses at 247-251, its comment at 237-241 | A Contract implies Owned if it is Owned or has its own clause `Self is Owned`. | Deleted. `ImpliesOwned` is "this Contract is the library's Owned, or Owned is among its Ancestors". |
| `Binding.Contracts.Model.cs:63-68`, `Binding.ContractSolver.cs:1317-1318`, `Binding.OriginPremises.cs:785` (comments) | Describe a clause `Self is Owned` of a Contract. | The parent or ancestor. |
| `Binding.CopyDeclarations.cs:17` (comment) | "a Contract that requires Copy, as a parent or a clause, never does". | "as a parent". |
| `Binding.ConstraintOperands.cs:119` (comment) | "k2n's own `Self is ObjectPayload` is judged", naming a test row that U1b-1 migrates. | The row's parent `ObjectPayload`. |
| Test comments: `ContractBindingTest.cs:1013-1015`, `ComponentSummaryTest.cs:527-530`, `ContractSelfTest.cs:128-130`, `MirEffectsTest.cs:727-729`, `MirEffectsTest.RequirementTargets.cs:767`, `ObjectPayloadTest.cs:247`, `RecursiveContractTest.cs:134-136, 606-612`, `ResultPremiseTest.Formations.cs:339-341`, `VirtualEffectSelectionTest.cs:31-32` | Describe the body form as a requirement, or as the same as the parent. | Reworded by the unit that migrates the file (§9.3); the first two by U2. |
| `src/Kimi/Library/Core.kimi:26-28, 39-41`, `Platform.kimi:6-7` | Three body forms. | Parents (U1a). |

No other code reads the column or treats the body form specially. Searched and not affected: component summaries (they read `Components` and `StaticOrigins`), `ContractSupply`, `ContractRelations`, `Contracts.Registration` (its `ObjectPayloadOptOut` serves structs), Hover and SemanticQuery, `Compiler/Documentation`, the diagnostics adapter, the diagnostics corpus (`tests/diagnostics/*.json`), milestone and example programs, and `src/kimi-ext`.

### 7.3. `FailAncestorLimit` (decision 10)

R7-M258 makes an ancestor conformance its own judgment at the clause. Where its answer is the limit, it gets a limit record of its own. Copy, Owned and ObjectPayload ancestors are exempt "because `contract C: Owned` is `Self is Owned` in C's body". The change removes that equivalence, so the exemption needs a reason that does not depend on it, and a predicate that is not the deleted column.

Transferable is judged over Owned's components since R7-M642 and can rest on the same limits, but it has no `SelfRequirement`. Row rev-own's program with each parent, on `cd6bcd1430`:

| Parent of `VO` | Records (`B` is `Plain`) | The `-v` twin (`B` is `i32`) |
| --- | --- | --- |
| Owned | `UnsatisfiedConstraint_Kd` at `Self is VO` | `Unsupported_Kd` at the stored Type |
| Transferable | `Unsupported_Kd` at the stored Type, and `UnsatisfiedConstraint_Kd` at `Self is VO` | `Unsupported_Kd` at the stored Type |
| Sealed | `UnsatisfiedConstraint_Kd` | valid |
| ObjectPayload | `UnsatisfiedConstraint_Kd` | valid |
| PrimitiveInteger | five `MissingContractImplementation_Kd` and `UnsatisfiedConstraint_Kd` | the same |

| Option | Records | Verdict |
| --- | --- | --- |
| (a) Read `Judged`: every judged intrinsic ancestor is exempt. | The Transferable row loses its `Unsupported_Kd` and then equals Owned's. Nothing else moves. | Chosen. BU-152 gives the reason: a conformance to a judged intrinsic, an ancestor's included, is the capability judgment, whose limit joins the refinement's judgment, as every capability work's does (R7-M258). An exact refutation in another part decides. The removed record is therefore no independent record of SPEC (WORKFLOW Review, Diagnostics scope): the commit names it, and the Middle consents to it. |
| (b) Drop the exemption. | rev-own gains a limit record (R7-M258's mutant M3): a second record for one judgment (SPEC 23.1.2). | Rejected. |
| (c) List Copy, Owned and ObjectPayload at the reader. | Unchanged. | Rejected: a second copy of the table (AGENTS, symptom fixes). |
| (d) Keep a column for these three. | Unchanged. | Rejected: Owned and Transferable are judged alike, and today's difference is only a side effect of the column. |

### 7.4. Options for the main change

| Option | Verdict |
| --- | --- |
| (1) Delete the column. The clause falls into the existing subject check, the path of `Self is Shape`. | Chosen. It adds no branch; the record matches decision 4. |
| (2) Keep the column and add a branch that rejects it in a Contract. | Rejected: a clause for one form, and the column would then have no meaning. |
| (3) A dedicated record or a repair candidate. | Out of scope (decision 4). |

### 7.5. Owner, exposure and readings

- **Owner.** The design reads the two owners in §7.1 and moves no decision. `FailAncestorLimit` is Binding code (the Front's), but its exemption is the Middle's decision R7-M258, and the Middle's open PLAN G207 concerns the same function. So the Middle consents to decision 10 and reviews U2's `FailAncestorLimit` hunk (WORKFLOW Sessions; DECISIONS R7-M2). A later G207 fix keeps reading `Judged`.
- **Exposure.** None is known. r3 found one, the false record of §10.1, and it is gone (§0.4). A Type that conforms to a Contract requiring Copy must write its own `Self is Copy`, so with a Copy parent every failed conformance has §10.1's shape: U0 pins it. Paths probed: the subject check with a guess, the ancestor loop and its limit handling, library supply (Position, PositionRange, Platform), ObjectPayload through a user ancestor, the spelled forms of the intrinsic names, generic and nested Contracts, runtime and closed Contracts, `#if`, the published Origin conditions of a conditional Copy, and 87 generated program pairs. No valid program is lost by migrating.
- **Readings.** §11.

### 7.6. Deletions, size and speed

- U2, `src/`: about 45 changed code lines in four Binding files (`KimiLibraryKinds`, `Constraints`, `ContractMatching`, `Contracts`; comments excluded; added and deleted lines both count), of which `SuppliesOwned` and its use are about 25. That is over the 20 lines of the Small-diff rule (DECISIONS Q30), so U2 follows the full Major flow.
- The library loses 5 lines and changes 3 headers.
- Tests: 57 of the 59 positive body lines change spelling (U1b-1 to U1b-3), with one clause parameter; the other 2 become invalid-form rows (U2). One duplicate row goes (U1b-1). About 40 rows are added (U0, U1a, U2).
- Speed: no effect expected. The deleted code was a table read per clause and a clause walk per Contract. No O2 kernel A/B is needed, since no runtime or generated code changes; RP8 is measured at the window as always (DECISIONS Q34, amended 2026-12-24).

### 7.7. Design reviews

- **U2:** required. The change removes a column of a canonical table (a shared representation) and supersedes three DECISIONS entries in part (WORKFLOW Design step 5). The review reads the prototype's diff with this section and §8, and the same reviewer reviews the implementation (DECISIONS Q31).

## 8. Coverage table

Base results come from the Release CLI of `cd6bcd1430` (`check`, one program per row), run by r2's independent reviewer, and again from that of `d940abf9f4`: where the two differ (§0.4), the cell gives the second. Expected results are labelled from the revised SPEC text. "Test row" names the unit that writes the row (§9) and the owning test method; "existing" reuses a row already in that method (DECISIONS Q23 rule 1, WORKFLOW Design step 4). Short names used below:

- **JIP:** `ContractBindingTest.JudgedIntrinsicParentsRefineOrdinarily` (lines 1013-1053), whose rows are a source and its distinct Binding codes. A row that needs a position or a count uses `CompilationTestHelper.AssertBindingRecordsAtLines` instead (`AssertBindingCodes` compares distinct codes only).
- **OPT:** `ObjectPayloadTest`, where U0 adds a theory for the contradiction rows.
- **CST:** `ComponentSummaryTest.LimitsAndStoredProjectionsHaveTheirVerdicts`.

### 8.1. Declarations

```kimi
contract HCopy: Copy
contract BCopy
    Self is Copy
contract HOwned: Owned
contract BOwned
    Self is Owned
contract HPay: ObjectPayload
contract BPay
    Self is ObjectPayload
contract HSealed: Sealed
contract HInt: PrimitiveInteger
contract BInt
    Self is PrimitiveInteger
contract NPay
    Self is not ObjectPayload
contract Both: ObjectPayload
    Self is not ObjectPayload
contract Node
    associate Child
contract CopyNode: Node, Copy
    Self.(Node).Child is Copy
contract Sel
    #if false
        Self is Copy
contract Sel2
    #if true
        Self is Copy
contract Cond
    Self is Copy when Self is Owned
contract SSealed
    Self is Sealed
```

| Row | SPEC | Expected | Base | Moves | Test row |
| --- | --- | --- | --- | --- | --- |
| HCopy, HPay | 8.7.1 | valid | valid | no | existing, JIP (`contract B: Copy`…`enum E` with its own `Self is Copy`; `contract C: ObjectPayload\nstruct S…`) |
| HOwned | 8.7.1 | valid | valid | no | U0, JIP |
| `contract C: Transferable`; `Self is Transferable` in a Contract | 8.7.1 | valid; `InvalidConstraint_Kd` at the clause | same | no | existing, `IntrinsicCapabilityTest.TransferableIsDeclaredByNoType` (q18, q17) |
| `contract C: ::Kimi.Copy, Kimi.Owned` | 8.7.1, 9.5 | valid | valid | no | U0, JIP |
| BCopy, BOwned, BPay | 8.7.1 | `InvalidConstraint_Kd` at the clause | valid | **accepted → rejected** | U2, JIP |
| HSealed, HInt | 8.7.1 | valid | valid | no | existing, JIP (`contract C: Sealed`, `contract C: Kimi.PrimitiveInteger`) |
| BInt, SSealed | 8.7.1 | `InvalidConstraint_Kd` at the clause | same | no | U0, JIP |
| BPay-objref: `contract Named`, `Self is ObjectPayload`, `func get(self: objref/Self) -> i32` | 8.7.1, 8.7.3, 23.1.2 | `InvalidConstraint_Kd` at the clause only (the `Self is Shape` analogue gives exactly this) | valid | **accepted → rejected** | U2, JIP |
| BGen: `contract G<T>` with `Self is Copy`; BNest: a Contract with `Self is Copy` inside a struct | 8.7.1 | `InvalidConstraint_Kd` at the clause | valid | **accepted → rejected** | U2, JIP |
| NPay | 8.7.1 (boundary: the negation) | valid | valid | no | U0, JIP |
| Both | 8.7.3 | `InvalidConstraint_Kd` (contradictory evidence) | `InvalidConstraint_Kd` at the declaration | no | U0, OPT |
| CopyNode | 8.5.3 (boundary: a projection) | valid | valid | no | U0, JIP |
| Sel | 19.4 (boundary: excluded syntax) | valid | valid | no | U0, JIP |
| Sel2 (also with `#if os == "windows"`, on that target only) | 8.7.1, 19 | `InvalidConstraint_Kd` at the clause | valid | **accepted → rejected** | U2, JIP |
| Cond | 8.7.1 | `InvalidConstraint_Kd` | `InvalidConstraint_Kd` at the clause | no | U0, JIP |

### 8.2. Spellings and Callable

```kimi
contract A
    Self is (Copy)
contract B
    Self is Kimi.Copy
contract C
    Self is ::Kimi.Owned
contract Dup: Copy
    Self is Copy
contract E
    Self is Copy and Owned
contract F
    Self is Callable<(i32) -> i32>
contract G: Callable<(i32) -> i32>
```

| Row | SPEC | Expected | Base | Moves | Test row |
| --- | --- | --- | --- | --- | --- |
| A, B, C, Dup | 8.7.1 | `InvalidConstraint_Kd` at the clause | valid | **accepted → rejected** | U2, JIP |
| E | 8.7.1 | `InvalidConstraint_Kd` at the clause | same | no | U0, JIP |
| F | 8.7.1, 8.10 | `InvalidConstraint_Kd` at the clause | same | no | U0, JIP |
| G | 8.7.1 | `InvalidConstraint_Kd` | at the parent | no | existing, JIP (`contract C: Callable<(i32) -> i32>`) |

On the base, E is rejected while each of its conjuncts alone is accepted, because `IsSelfRequirement` reads only a single Contract. Whether the current SPEC accepts E (SPEC 8.3.1 splits a conjunction) is not settled here; after the change the revised text rejects it, so the question no longer arises.

### 8.3. Separate programs

| Row | SPEC | Program | Expected | Base | Moves | Test row |
| --- | --- | --- | --- | --- | --- | --- |
| Speaker | 8.7.3 | `contract Shape: ObjectPayload` with `func area(self: objref/Self) -> f64` | valid | valid | no | U1b-1, `ObjectPayloadTest.ObjectReceiversInAContractNeedTheObjectPayloadClause` (migrated clause row) |
| Speaker-n | 8.7.3 | The same without ObjectPayload | `UnprovenConstraint_Kd` at `objref/Self` | same | no | existing, the same theory (its `""` row) |
| Pay-anc | 8.7.3 (boundary: through a user ancestor) | `contract Pay: ObjectPayload`; `contract Speaker: Pay` with `objref/Self` in a requirement | valid | valid | no | U1b-1, `ObjectPayloadTest.AnInheritedObjectPayloadClauseHoldsForTheRefiningSelf` (its two migrated rows) |
| Pos | 8.3.2 | `contract Pos: Utf8Format, Copy, Owned` with `effect Utf8Format.format confined`; a `T is Pos` value returned as `(p, p)` | valid | valid | no | U0, `IntrinsicCapabilityTest` (a theory that reports ownership records) |
| Pos-n | 3.5 | The same without Copy and Owned | `TransferRequired_Kd` ×2 | same | no | U0, the same theory |
| No opt-in | 8.7.1 | `contract C: Copy`, a struct without `Self is Copy` conforms | `UnsatisfiedConstraint_Kd` | same | no | existing, JIP (`contract C: Copy\nstruct S…`) and `InheritedConformanceTest.RefinementDoesNotInheritCopyWithoutTheDerivedOptIn` |
| Inh | 8.7.3 | `contract NPay` with `Self is not ObjectPayload`; `contract Inh: NPay, ObjectPayload` | `InvalidConstraint_Kd` (contradictory evidence, inherited negation) | `InvalidConstraint_Kd` at `Inh` | no | U0, OPT |
| Inh3 | 8.7.3 | `contract Inh2: ObjectPayload`; `contract Inh3: Inh2` with `Self is not ObjectPayload` | `InvalidConstraint_Kd` (contradictory evidence, inherited positive) | `InvalidConstraint_Kd` at `Inh3` | no | U0, OPT |
| Of-self | 8.7.1 (boundary: "of `Self`") | `contract Bag` with `associate Item is Copy` and a requirement `func take<T>(…)` with `T is Copy` | valid | valid | no | U0, JIP. The requirement-region `Self is Copy` row stays as is (`UseLookupTest.SelfSelectsItsContextsType`, line 575: `InvalidConstraint_Kd`). |
| Dependent | 8.7.1, 23.1.2 | `contract Named` with `Self is Copy`; `struct S` conforms with `Self is Named`; `func f<T>` has `T is Named` | `InvalidConstraint_Kd` at the clause only, as with `Self is Shape` on the base: every other record would rest on it. | `UnsatisfiedConstraint_Kd` (S lacks `Self is Copy`) | records | U2, beside JIP by lines (the converted row at line 1027) |
| Dependent-own | 8.7.1, 23.1.2 | Dependent with `struct S` writing its own `Self is Copy`, the common conformer | `InvalidConstraint_Kd` at the clause only, as Dependent. | valid | **accepted → rejected** | U2, beside Dependent |
| Position | 8.3.2, 4.6.1 | A `P is Position` value read from `ref/P` and returned as `(p, p)` | valid (Copy from the library's new parents) | valid | no | U1a, `KeyedIndexingTest` |
| Platform | 22.4.5, 8.7.1 | A struct without its own `Self is Copy` conforms with `Self is Platform`, on `x86_64-unknown-none` | `UnsatisfiedConstraint_Kd` at `Self is Platform` | same | no | U1a, `ContractBindingTest.AProgramsBoardConformsToTheLibrarysPlatform` |
| Platform-m | 22.4.5, 8.6.3, 8.8.3 | The Kernel's Board without `terminate`, whose struct writes `Self is Copy` | `MissingContractImplementation_Kd` at `Self is Platform` only | same, also with a Contract that has Platform's requirements and a Copy parent | no | existing: `ContractBindingTest` 1287, 1289, 1291; `StartupBindingTest.PlatformRows` 123-131; `EffectBoundImplementationTest` 411 |
| X-hcopy | 8.8.3 | `contract HC: Copy` with a requirement `get`; `struct BadH<T>` has `Self is Copy when T is Copy` and `Self is HC when T is Equatable` | `UnprovenConstraint_Kd` at HC's clause only | same | no | U0, the theory of §10.1's rows |
| X-howned | 8.8.3 | The same with Owned | the same | same | no | none: X-hcopy covers it |
| X-bcopy | 8.7.1, 23.1.2 | X-hcopy with `Self is Copy` in HC's body instead of the parent | `InvalidConstraint_Kd` at HC's `Self is Copy` only. The `Self is Shape` analogue gives exactly this on the base. | `UnprovenConstraint_Kd` only | records | U2, JIP |
| X-bowned | 8.7.1, 23.1.2 | The same with Owned | the same | the same | records | U2, JIP |
| L1 rev-own | 8.6.1, 23.1.2 | R7-M258's row: `contract VO: Owned`, a conformer whose Owned rests on a limit | `UnsatisfiedConstraint_Kd` at `Self is VO`, no limit record | same | no | existing, CST (rev-own, rev-own-v) |
| L2 rev-sealed | 8.6.1, 23.1.2 | rev-own with `contract VO: Sealed`, and its `-v` twin with `associate VO.B is i32` | `UnsatisfiedConstraint_Kd` at `Self is VO`; the twin valid | same | no | U0, CST (guard for decision 10) |
| L3 rev-transferable | 8.6.1, 15.2.4, 23.1.2 | rev-own with `contract VO: Transferable` | `UnsatisfiedConstraint_Kd` at `Self is VO`, no limit record | that, plus `Unsupported_Kd` at the stored Type | records (decision 10) | U2, CST |
| L3-v | 8.6.1, 15.2.4 | Its `-v` twin with `associate VO.B is i32` | `Unsupported_Kd` at the stored Type (the refinement's own limit) | same | no | U0, CST |

Which records a rejected program gets is the Front's choice (DECISIONS Q13). Whether a record difference is a regression follows WORKFLOW Review.


## 9. Implementation plan

### 9.1. Units

Each unit's design phase and implementation phase must each fit in one hour of agent working time (WORKFLOW, Working-time limit; DECISIONS Q12). The estimates are the planning session's sizing for the last commit's `Working-time:` trailer. The trailers on dev since 2026-12-07 that are written in minutes record a median of 25 minutes for a design and 26 for an implementation, and at most 50 (7 records). Three Binding units recorded more, 1:23, 2:00 and 4:00 hours, so U2 is the unit to watch. Heavy runs and waiting for them are not counted.

| Unit | Owner | Class | Design (est.) | Implementation (est.) | Depends on | Lands |
| --- | --- | --- | --- | --- | --- | --- |
| U0: pin the rows the change must not move | Front | Minor, test-only | — | 45 min | — | W1 |
| U1a: the library writes Copy and Owned as parents | Front implements; Back consents and reviews | Minor | — | 45 min | Back's consent | W1, with document part 1 |
| U1b-1: Contract and Constraint tests to the parent form | Front | Minor, test-only | — | 50 min | — | W1 |
| U1b-2: Origin tests to the parent form | Front; Middle reviews | Minor, test-only | — | 35 min | — | W1 |
| U1b-3: MIR, effect and code generation tests to the parent form | Front; Middle and Back review | Minor, test-only | — | 40 min | — | W1 |
| U2: a Contract-wide positive intrinsic `Self` clause is `InvalidConstraint_Kd` | Front | Major, moves acceptance | 45 min | 55 min | U1a and U1b-1 to U1b-3 on dev | W2, with document part 2 |
| U3: documents | Coordinator | documentation | — | part 1: 20 min; part 2: 35 min | SPEC independent review | Part 1 in W1, part 2 in W2 |

W1 and W2 are the first windows that the units reach, not numbers. A unit of W1 that is not ready takes a later window; U2 waits for the last of them.

Why this order:

- U2 makes the body form an error, so the library (U1a) and every test that still writes it (U1b-1 to U1b-3) must already be on dev. U0, U1a and U1b are valid under both rules.
- Only U2 moves acceptance, which is within the window limit of one such unit per area (WORKFLOW Windows, Size).
- The plan Origin Brace Notation rewrites the same test files and SPEC examples. It is built on a branch of its own beside this plan and converts the tests again at each merge of dev; those of its units that change the same Binding files and SPEC sections (OB-N9, N10, S4, S5, S8) start after U2 has landed (DECISIONS Q45).

Files shared within W1: `ContractBindingTest` (U0, U1a, U1b-1), `ObjectPayloadTest` and `IntrinsicCapabilityTest` (U0, U1b-1). Keep the hunks at least four lines apart, or let the later-ready unit take the next window (WORKFLOW Windows, Files; DECISIONS Q21).

### 9.2. Steps of each unit

**Common to every unit**

- Own worktree `temp/worktrees/f-icp-<unit>` on a branch `claude/f-icp-<unit>` cut from the newest dev, with the `toolchain` junction, then `dotnet restore Kimigayo.slnx`.
- Every build, test and probe runs through the main checkout's `artifacts/board/tools/quiet_guard.py`: `run <label> -- <command>`; a class set or a whole suite is a heavy run, `run --heavy F <label> -- <command>` (VERIFICATION, Shared heavy runs).
- Build with `-warnaserror` before review. Unit checks: `./scripts/verify.ps1 -Class <classes>`, which adds `ArchitectureRulesTest`, and the diagnostic snapshot against the shared base of the starting commit (`-DiagnosticSnapshot -DiagnosticBaseline C:/…/diagnostic-snapshot.json`).
- From the day this plan is saved, no unit of any session writes a new Contract with the body form; the Coordinator tells the sessions. Open branches hold some already (rows col3 to col5 of `claude/f-g170-c3c`, both-same-i of `claude/b-q1638`): the unit that lands later migrates them.
- One reviewer who wrote neither design nor code. After the first round, every repair is designed, implemented, reviewed and tested as its difference only, by the same agents (DECISIONS Q33); the whole is checked once, in the window.
- The commit gives the net size per area (DECISIONS Q5) and the `Working-time:` trailer. Evidence is associated with `scripts/verify-commit.ps1`, the branch is pushed, and the queue row names the branch head, the Unit check classes and the expected moves.
- Nobody waits for a long check (DECISIONS Q43; WORKFLOW, Long checks): the unit's agent commits locally, writes the checks that are left as one script and hands back; the session runs it in the background.
- An implementer who finds this plan wrong stops and reports to the planning session.

**U0: pin the rows the change must not move (test-only, 45 min)**

1. Base programs (10 min). Put §8's programs in `artifacts/units/f-icp/programs/` and run them with the Release CLI of the newest dev. If a base result differs from §8, stop and report to the planning session, which relabels the table before any code.
2. Rows (30 min). Add the rows whose "Test row" cell says U0 (§8), each citing its SPEC section and label: in JIP, HOwned, the rooted parents, BInt, SSealed, NPay, CopyNode, Sel, Cond, E, F and Of-self; in `ContractBindingTest`, beside `ARefutedPartKeepsItsRecordBesideTheChecksOwnRecords`, a theory by lines (`AssertBindingRecordsAtLines`) with F-owned, F-children, F-user-rev, F-dup-user (§10.1) and X-hcopy (§8.3), each with its valid twin; in a new `ObjectPayloadTest` theory, Both, Inh and Inh3; in `IntrinsicCapabilityTest`, Pos and Pos-n; in CST beside rev-own, rev-sealed, rev-sealed-v and rev-transferable-v.
3. Check (5 min). `-Class ContractBindingTest,ObjectPayloadTest,IntrinsicCapabilityTest,ComponentSummaryTest`.

Reviews: the Front's reviewer; the Middle reviews the CST hunk, whose rows are R7-M258's (DECISIONS R7-M2).

Done when every row passes on the base.

**U1a: the library writes Copy and Owned as parents (Minor, 45 min)**

1. Library (5 min). `Core.kimi`: `public contract Position: Equatable, Utf8Format, Copy, Owned` and `public contract PositionRange: Equatable, Utf8Format, Copy, Owned`, each without its two body lines. `Platform.kimi`: `public contract Platform: Copy` without its body line. Doc comments are unchanged.
2. Pins (5 min). `KimiLibraryShapeTest.ContractShapesAreFixed`, rows Position (677), PositionRange (678) and Platform (682): the new header, the body lines removed. The commit names the owner's decision as the reason (AGENTS: an expectation changed by an owner decision).
3. Rows (10 min). Position in `KeyedIndexingTest` (a `P is Position` value read from `ref/P` and returned twice). The Platform twin in `AProgramsBoardConformsToTheLibrarysPlatform`: `x86_64-unknown-none` with a Board that lacks `Self is Copy`, expected `UnsatisfiedConstraint_Kd` at `Self is Platform`. The theory asserts a single issue there; if the twin gives more records (for example from a use of the Board as a value), the row goes to a theory that lists records instead.
4. Evidence (25 min of agent time).
   - `-Class KimiLibraryShapeTest,KimiLibraryConcurrencyTest,KeyedIndexingTest,ContractBindingTest,StartupBindingTest,EffectBoundImplementationTest,MirEffectsTest,TyCtxtTest,MirDumpTest,MirCensusTest`. The three rows without `terminate` in each board theory (Platform-m, §8.3) must stay green: the Copy parent adds no record to a Board that fails.
   - The diagnostic snapshot, expected unchanged except positions inside `Core.kimi` and `Platform.kimi`.
   - The fixture IR, from two whole-suite runs, one of the head and one of its starting commit (both heavy; a run keeps only the fixtures that its own tests generate, and the shared base keeps none). The base run may be the evidence directory that the shared base's `README.txt` names, if it still holds `fixtures-Release`. `./scripts/compare-fixtures.ps1 -Baseline <base run> -Candidate <head run>` lists the files that differ; it normalizes nothing. IR embeds library positions such as `compiler://Kimi/0.0.2/Core.kimi:406:24` in its `__kimi_location` constants, so compare the listed files again after mapping each `Core.kimi` line by 0, −2 or −4 and each `Platform.kimi` line by 0 or −1 (a constant's length may change with a digit). Expected: no other difference. In an older stored run 167 of 6,363 fixtures held such a position; those cannot reuse the base's native results.
   - The semantic snapshot: `SemanticSnapshotTest` with `KIMI_SEMANTIC_SNAPSHOT=check`, `KIMI_SEMANTIC_BASELINE` on the starting commit's `semantic/` (the shared base may lack it; then write one there first with `KIMI_SEMANTIC_SNAPSHOT=write`), `KIMI_SEMANTIC_HIR=1` and `KIMI_SEMANTIC_MIR=1` (VERIFICATION, Behavior-preserving commits). The commit states the difference, confined to the three declarations and the shifted positions of the library case. Any other difference stops the unit.

Done when the checks pass, the Back's review is ACCEPT, and the U3 part 1 request is on the board.

**U1b-1, U1b-2, U1b-3: tests write incidental intrinsic requirements as parents (test-only)**

Each line in §9.3 changes only the spelling: the clause line goes and the parent joins the Contract's header. The expected records stay the same, except that a line number in an expectation moves by the removed lines. Do not change a row whose result changes when migrated: leave it in the body form and report it to the planning session, which assigns it to U2 as a moved row with its own label. The reviewer ran 53 of these programs in both forms, with the same records in every one; §9.3 marks the five that were not run, and the unit runs them in both forms first.

- **U1b-1 (50 min):** the 25 lines and one clause parameter of §9.3's first group. In `FailedDeclarationUseTest`, `Contracts` loses a line, so the expected `UnresolvedBinding_Kd@6:5` becomes `@5:5`.
  - `ConformanceConvergenceTest.ANominalProofReadsNoCoinductiveAssumption`'s line lists drop by one: h-own-first-n `6 7 8`, k-a1o-own-n `6 8`, h-other-first-n `6 7 10 11`, h-other-last-n `6 7 11`, h-own-first-gen-n `7 8 9`.
  - `ObjectPayloadTest.ObjectReceiversInAContractNeedTheObjectPayloadClause`'s parameter becomes the parent (`contract Shape: ObjectPayload`, row Speaker). `AnInheritedObjectPayloadClauseHoldsForTheRefiningSelf`'s two `Payload` rows become row Pay-anc; its comment is reworded.
  - `RecursiveContractTest`: cp1 repeats cp1a once migrated (AGENTS: no duplicate cases), so delete cp1 and relabel cp1a from `guard` to `g1407`. Migrate cp1c to the parent form; it gives the same `InvalidConstraint_Kd` at `func probe`. Delete `SelfCopies`.
- **U1b-2 (35 min):** `ResultPremiseTest.Formations.cs` (17 lines) and `PairVarianceTest`'s row "owned, refined", which expects no record (DECISIONS R7-M710) and keeps that.
- **U1b-3 (40 min):** the 14 lines of the third group. The two positions `@8:5` of `MirEffectsTest.RequirementTargets.cs`'s row `RefusedOwnerUnderConfined` become `@7:5`. MIR summaries, IR and native assertions of these rows were not checked by the review; the class run is their check.

Checks: the classes of the unit's group in §9.3. Reviews: the Front's reviewer; the Middle on its hunks in `ResultPremiseTest`, `RetentionTest`, `MirBorrowsTest.HiddenWritable`, `MirEffectsTest` (with `.Witnesses` and `.RequirementTargets`) and `VirtualEffectSelectionTest`; the Back on `FunctionCodegenTest.Virtuals` and `VirtualModuleTest` (DECISIONS R7-M2).

Done when the classes pass and the diff shows only spelling changes, shifted line numbers, the cp1 deletion and reworded test comments.

**U2: a Contract-wide positive intrinsic `Self` clause is `InvalidConstraint_Kd` (Major)**

0. Before the prototype: the Middle's consent to decision 10, with the record it removes, is on the board (§7.3). Without it, the planning session asks the owner (WORKFLOW Owner decisions) and U2 waits.

Prototype, which is the implementation (DECISIONS Q31; 55 min), in two commits:

1. The rule (15 min). The sites of §7.2 but `SuppliesOwned`: delete the column and its setters; rename `IsSelfRequirement` to `IsObjectPayloadNegation` and keep only its negation branch; change `FailAncestorLimit`'s test to `!IntrinsicContract.Of(ancestor.Intrinsic).Judged`; reword the comments.
2. The dead walk (5 min). Delete `SuppliesOwned`; `PublishIdentityClauses` sets `ImpliesOwned` from the Contract and its Ancestors; reword its comments. This commit preserves behavior: no test moves between commits 1 and 2.
3. Probe (5 min). Run every §8 program with the head's CLI against the Expected column.
4. Convert (10 min). Repeat §9.3's scan on the newest dev and migrate what landed in the body form since U1b. `ContractBindingTest.cs:1027` (`"contract C\n    Self is Copy\nstruct S\n    Self is C\n    var x: i32"`): from `UnsatisfiedConstraint_Kd` to `InvalidConstraint_Kd` (Dependent). `UseLookupTest.cs:578` (`"contract A\n    Self is Copy\nstruct S…"`): from valid to `InvalidConstraint_Kd`; its struct writes its own `Self is Copy`, so it has Dependent-own's shape. `ContractSelfTest.AContractWideSelfClauseBindsConformersNotReferences`: after U1b-1 its Copy and Owned rows use parents; add a row with `Self is Copy` in the Contract's body, expected `InvalidConstraint_Kd`, beside the remaining negation row.
5. Moved rows (20 min). BCopy, BOwned, BPay, BPay-objref, BGen, BNest, Sel2, A, B, C, Dup, Dependent, Dependent-own, X-bcopy, X-bowned in `ContractBindingTest`, and rev-transferable in CST, each labelled from the revised SPEC.
6. Checks on the prototype's head: the whole suite, and the classes `ContractBindingTest,UseLookupTest,ContractSelfTest,ComponentSummaryTest,RecursiveContractTest,ObjectPayloadTest,ResultPremiseTest,KimiLibraryShapeTest`. `ResultPremiseTest`'s R11 rows cover `ImpliesOwned`. The whole suite is also the check that no body form was missed by §9.3's scan.

Design phase (45 min): the design is §7 and §8 of this plan, updated with the prototype's facts: its commits, its measured size, the sites it touched, every test row it moves and the rows' results (DECISIONS Q23 rule 3, Q31). It also has the DECISIONS draft (§5.2) with commit ids, and the U3 part 2 request rows (§4.3-§4.6, §4.8, §5.2-§5.4). The planning session logs any design revision in its notes.

Before the queue row (agent time not counted while heavy runs execute), started together with the implementation review:

- Design review, then implementation review, by one reviewer (§7.7). The Middle reviews the `FailAncestorLimit` hunk and the CST rows, the Back the `KimiLibraryKinds.cs` hunk.
- The combined A5 oracle on the head merged with the newest dev (DECISIONS Q23 rule 2). The queue row states its result.
- The Middle's RP17 consent: it labels each differing program from SPEC, builds three adversarial invalid twins and runs MIR codegen of the moved programs.
- The Unit run of step 6's classes and the diagnostic snapshot. Expected: only programs with a positive body form, and rev-transferable's shape, move. The corpus has none. The sessions' own program lists (`artifacts/units`) hold some hundred: a script separates them by their `InvalidConstraint_Kd` at a Contract's own `Self is X` line, their move is the expected one, and each session writes the parent in its lists after the window.
- The queue row names the branch head, U3 part 2's docs commit, the Unit check classes, and the expected moves: acceptance (programs with a positive Contract-wide intrinsic `Self` clause become rejected) and records (rows Dependent, X-bcopy, X-bowned, L3).

Done when the reviews are ACCEPT, the oracle and the consent report no unexpected difference, and the checks pass.

**U3: documents (Coordinator)**

- Part 1, with U1a: §4.1, §4.2, §4.7, §4.9 and §5.1.
- Part 2, with U2: §4.3-§4.6, §4.8, §5.2, §5.3 and §5.4.
- SPEC changes need an independent review (AGENTS, Documentation). Each part is one docs commit in its unit's window. PLAN G1451 closes with part 1.

### 9.3. Test lines by unit

Found by scanning `tests/`, `src/Benchmark`, `src/Playground`, `docs/examples`, `scripts/` and `src/kimi-ext` at `d940abf9f4` for a Contract body line `Self is [not] X`, with X an intrinsic, in any spelling, C# string literals included. Only `tests/xUnitTest/Tests` has any: 59 positive lines in 23 files, one clause parameter, 5 pinned lines in 3 rows, 4 negations, and one row that is already invalid. The heads that W-690 merges add none. The unit repeats the scan on its own base before it starts.

| Unit | File: line | Contract | Note |
| --- | --- | --- | --- |
| U1a | `KimiLibraryShapeTest.cs:677, 678, 682` | Position, PositionRange, Platform | Pins |
| U1b-1 | `AdaptationTargetBindingTest.cs:17` | Payload | |
| U1b-1 | `BindingReportTest.cs:226` | HasPair (Copy) | cf-ref; new since r3; the same records in both forms |
| U1b-1 | `ConformanceConvergenceTest.cs:463-466, 468, 495-497` | C (Owned) | Line lists of the first five change |
| U1b-1 | `ContractBindingTest.cs:176` | Keyed (Copy) | |
| U1b-1 | `ContractSelfTest.cs:23, 136` | C (Copy, Owned) | U2 adds the body-form row |
| U1b-1 | `FailedDeclarationUseTest.cs:240` | Pc (Copy) | New since r3; `6:5` becomes `5:5`; the same records in both forms |
| U1b-1 | `InheritedConformanceTest.cs:316` | Reader | |
| U1b-1 | `IntrinsicCapabilityTest.cs:649` | Dup (Copy) | t-dupc-R |
| U1b-1 | `ObjectPayloadTest.cs:221, 228, 245, 246` and the clause parameter of `ObjectReceiversInAContractNeedTheObjectPayloadClause` (236) | Shape, Payload | 221: not yet run in both forms |
| U1b-1 | `RecursiveContractTest.cs:138` and rows cp1 (607), cp1c (612) | CP | cp1 is deleted |
| U1b-1 | `TypeIdentityTest.ContractReferences.cs:594` | Dup (Copy) | c-dep-ctor-i |
| U1b-1 | `UserArithmeticOperatorTest.cs:357-359` | K | k2n, k2r, k2v |
| U1b-2 | `ResultPremiseTest.Formations.cs:342-350, 352, 353, 356, 358, 359, 418-420` | Q, Q0, D (Owned) | R11 rows |
| U1b-2 | `PairVarianceTest.cs:627` | K (Owned) | "owned, refined" |
| U1b-3 | `FunctionCodegenTest.Virtuals.cs:37, 72` | Reader | |
| U1b-3 | `MirBorrowsTest.HiddenWritable.cs:221, 222` | PutRc | |
| U1b-3 | `MirEffectsTest.RequirementTargets.cs:399` | Consume (Copy) | Row 770's positions change |
| U1b-3 | `MirEffectsTest.Witnesses.cs:75` | Speaker | |
| U1b-3 | `MirEffectsTest.cs:778` | Getter | Not yet run in both forms |
| U1b-3 | `RetentionTest.cs:1545, 3138, 3139` | Own (Owned), PutRc | |
| U1b-3 | `VirtualEffectSelectionTest.cs:38, 63, 73` | Getter | 63 and 73: not yet run in both forms |
| U1b-3 | `VirtualModuleTest.cs:190` | Reader | Not yet run in both forms (two modules) |
| U2 | `ContractBindingTest.cs:1027` | C (Copy) | The equivalence row; becomes Dependent |
| U2 | `UseLookupTest.cs:578` | A (Copy) | Becomes `InvalidConstraint_Kd` |
| stays | `ContractSelfTest.cs:135`, `RecursiveContractTest.cs:136` | C, NP | `Self is not ObjectPayload` |
| stays | `NormalizedConstraintProofBindingTest.cs:127, 128` | M | `Self is not Copy`, already invalid |
| stays | `IntrinsicCapabilityTest.cs:118` (q17) | Sent | `Self is Transferable`, already invalid; the parent form would make it valid |

Groups: U1b-1 has 25 lines in 12 files, U1b-2 18 in 2, U1b-3 14 in 8.

## 10. The exposure, and what is out of scope

### 10.1. A failed clause gave a false record at another valid clause (closed)

SPEC 8.8.3, revised since r2's base, says of a path through a child Contract: "it has its own verification, which does not rest on the child's, while the child's conformance rests on it." At `cd6bcd1430` the compiler reported the failure of that path at another valid clause of the Type that reaches the same ancestor, as `InvalidConstraint_Kd`. At `d940abf9f4` every program below gives SPEC's record only (§0.4, N1).

| Row | Program | SPEC's record | `cd6bcd1430` |
| --- | --- | --- | --- |
| F-copy | `contract HC: Copy` with `func get(self: ref/Self) -> i32`; `struct S` with `Self is Copy`, `Self is HC`, no `get` | `MissingContractImplementation_Kd` at `Self is HC` | that, and `InvalidConstraint_Kd` at `Self is Copy` |
| F-copy-v | The same with `get` | valid | valid |
| F-copy-type | F-copy with a `get` of a wrong result Type | `IncompatibleContractImplementation_Kd` | that, and `InvalidConstraint_Kd` at `Self is Copy` |
| F-owned | F-copy with Owned for Copy, `Self is Owned` written | the missing implementation only | that, and `InvalidConstraint_Kd` at `Self is Owned` |
| F-user | `contract A`; `contract B: A` with `get`; `Self is A`, `Self is B`, no `get` | the missing implementation only | that, and `InvalidConstraint_Kd` at `Self is A` |
| F-user-member | F-user with a member `name` in `A`, implemented | the missing implementation only | the same false record |
| F-children | `contract B: A` with `get`, `contract C: A` with `put`; `get` implemented, `put` missing | the missing implementation at `Self is C` only | that, and `InvalidConstraint_Kd` at the valid `Self is B` |
| F-sealed, F-payload, F-transferable | Two Contracts with the same Sealed, ObjectPayload or Transferable parent, the second one lacking a member | the missing implementation only | that, and `InvalidConstraint_Kd` at the first |
| F-order | F-copy with `Self is HC` written first | the missing implementation only | same |
| F-user-rev | F-user with `Self is B` written first | the missing implementation only | that, and `InvalidConstraint_Kd` at the valid `Self is A` |
| F-dup-copy | `contract HC: Copy`; `Self is Copy`, `Self is HC`, `Self is HC`; `get` implemented | `DuplicateBinding_Kd` at the repeated clause only | that, and `InvalidConstraint_Kd` at `Self is Copy` |
| F-dup-user | F-user with `Self is B` twice and `get` implemented | `DuplicateBinding_Kd` only | that, and `InvalidConstraint_Kd` at `Self is A` |
| F-both | F-children with both members missing | both missing implementations | same |
| F-inherited | The base struct conforms to `A`, the derived one to `B: A` and lacks `get` | the missing implementation only | same |
| X-hcopy, X-howned | §8.3 | `UnprovenConstraint_Kd` at HC's clause only | that, and `InvalidConstraint_Kd` at `Self is Copy when T is Copy` |

- `VerifyConformance`'s guard still reads `HirTables.ClauseFailed(conformance.Declaration)` for every path of a clause (DECISIONS R7-M243 B2). The Error that it answers names the failed clause as its cause, so what rests on it is not reported. No unit changes the guard.
- `ContractBindingTest`'s row c1-k-m-copy pins F-copy at SPEC's record. U0 adds five more rows.
- The parent form has exactly the records of the body form, the duplicate rows included.

### 10.2. Other

- A repair candidate "move to the parent list": decision 4. A later unit under DIAGNOSTIC_WORKFLOW can add one for user and intrinsic Contracts together.
- A struct's conditional Copy (`Self is Copy when T is Copy`) is the Type's own declaration and does not change.
- PLAN G1451 is fixed on `d940abf9f4` and closes (§5.4).

## 11. Readings

| Reading | Source |
| --- | --- |
| For an intrinsic parent X too, `T is C` supplies `T is X`. | SPEC 8.3.2, Contract refinement: "`T is C` supplies each ancestor conformance". BU-152: a judged intrinsic is a parent without members. Probed: rows Pos and Position. |
| Sealed, PrimitiveInteger and Transferable as parents are already valid. | SPEC 8.4.3: a parent is a bound Contract reference; only Callable is forbidden. BU-152. Existing rows in `ContractBindingTest` and `IntrinsicCapabilityTest`. |
| `Self is Copy` inside `#if false` still gets no record after the change. | SPEC 19.4: "Excluded syntax contributes no declaration, item, Constraint or Attribute". `InvalidConstraint_Kd` is a semantic record, not a source check. |
| A judged intrinsic ancestor's conformance is the capability judgment, not a verification with a verdict of its own. | BU-152 ("a conformance to K on any path, an ancestor's or an inherited one, is that judgment"); R7-M258 (inside a capability work, a limit joins the combined answer). Decision 10 rests on it. |
| An ancestor path of a failed clause is still evidence for the ancestor. | SPEC 8.8.3: the parent's path "has its own verification, which does not rest on the child's". The labels of §10.1 rest on it. |

## 12. The start (OQ1, answered)

r3 asked when this work starts: after the phase of repairs (A), UF in that phase and the rest after it (B), or all of it in that phase (C). The owner's order of 2026-12-26, 21:22, on this plan and on Origin Brace Notation, verbatim: 「独立レビューを通してください。Acceptされたら、docs/implementingフォルダーに保存し、実装作業を開始してください。」 So all of it starts now, (C). The order goes before DECISIONS Q44 ("nothing new begins") for these two plans, and their units go before PLAN's items (DECISIONS Q42).

```kimi
contract Shape
    Self is Copy            // Valid until U2 lands, an error after it.
```
