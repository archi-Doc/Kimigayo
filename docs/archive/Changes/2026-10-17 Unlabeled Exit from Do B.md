# Unlabeled `exit` from `do` (Plan B) and Implementation Plan

Status: 取り込み済み (closed 2026-12-29; dispositions in `docs/archive/INTEGRATED.md`). The lines below are the status of 2026-12-28:
Status: 一部取り込み (open, intake only): nothing is integrated into SPEC or IMPL, and no text is frozen. Nothing of it is built; adoption claims no support.
Written 2026-10-19, taken in on 2026-10-20 by the owner's instruction in place of [plan A](<../Obsolete/2026-10-17 Unlabeled Exit from Do.md>), which the owner had
adopted ([INTEGRATED](../INTEGRATED.md), "2026-10-20 — Unlabeled `exit` from `do` (plan B)"). Revised on 2026-12-28 ([Revision](#10-revision-2026-12-28)).
Owner of the plan: the Front session (Syntax and Binding). Source: dev 95974d834. Paths are below `src/Kimi/Compiler/`. Evidence: `artifacts/units/k-owner/prop3/exit/`.

## 1. Position

### 1.1. Purpose

A `do` that supplies a value needs a label today, only so that `exit` can name it. The label goes:

```kimi
let size = do
    if value > 100 => exit 100
    exit value
```

A `do` whose result is discarded, written only to bound a scope, must not silently take an `exit` that was meant for the loop around it. There an unlabeled `exit` is an error.

### 1.2. The rule

1. **Target.** An unlabeled `exit` targets the innermost `for`, `while`, `loop`, `do` or Deferred Block around it. Only `do` is new.
2. **Check.** If that target is a `do` in Discard Context, the `exit` is an error. The search does not go on outward.

The second sentence is today's rule for `yield` ([§14.5.2](../../spec/14-control-flow.md#1452-targets-and-barriers)). A selection and a `do` take an unlabeled transfer only where their result is used. The context never chooses the target; it only decides whether the transfer is valid.

### 1.3. Principles

| Principle | Here |
| --- | --- |
| One Concept, One Canonical Form | The existing `exit` ends a `do`. One rule covers unlabeled transfers to every construct whose result can be discarded. |
| Local Reasoning | Nesting alone fixes the target. A new `do` written around code for its scope cannot silently change where an `exit` goes. |
| Explicit Semantics | An early end is `exit`, an outer target `exit to`, a Non-Copy result `@move`. |
| Compiler Server Protocol | One component resolves the target, and the record comes from the same judgment. |

## 2. Specification

The examples are independent fragments. A line marked `Error` must be refused.

### 2.1. Targets

| Transfer | Unlabeled target | Named target |
| --- | --- | --- |
| `exit` | iteration, **`do`** or Deferred Block | iteration or `do` |
| `continue` | iteration | iteration |
| `yield` | `if` or `match` | `if` or `match` |
| `return` | function | none |

- None of these changes the target: a label on the `do`; its Body form (`=> item` or indented); the operand of the `exit`, its Type or the expected Type; reachability; Value or Discard Context.
- The target is resolved first and checked afterwards (§2.2, §2.3); a failed check never resumes the search. `exit` is `exit ()`.
- A construct is a target only inside its Body, not in its condition, Subject or guards. A `do` written in such a position is a target inside its own Body.
- `if`, `match`, `unsafe` and `require` are no targets of `exit`.
- The barriers stay as they are: Function Boundaries, a parameter default, the message of `$expect` and `$require` ([§17.6.3](../../spec/17-failure-handling.md#1763-message-and-observed-values)) and the Deferred Block (§2.5).

### 2.2. A discarded `do`

An unlabeled `exit` whose target is a `do` in Discard Context is an error, whatever the label, the Body form and the operand.

- Discard Context is that of [§14.2.2](../../spec/14-control-flow.md#1422-evaluation-contexts-and-body-results), fixed before the Body is checked. It covers a standalone `do`, a direct item of an indented body,
  and a single-item body that its owner discards by the table of that section: the body of an iteration, a `defer`, an `unsafe`, a `require` failure, a setter, an `init` and a `drop`; of a function or getter
  whose result is fixed as Unit; and of an `if`, `match` or `do` that is itself in Discard Context. Parentheses and labels keep the context.
- An anonymous function whose result is inferred uses its single-item body, also where Unit is what is inferred (DECISIONS BU-109). One whose result is written as `()` or fixed by the expected Type discards it.
- The operand of `_ = do …` is in Value Context ([§14.2.4](../../spec/14-control-flow.md#1424-explicit-discard)), so an unlabeled `exit` ends that `do`, as an unlabeled `yield` ends the selection in `_ = if …`.
- To end a discarded `do` early, name it and write `exit to`, as [§14.7](../../spec/14-control-flow.md#147-if-and-yield) says for a discarded selection.
- Iterations and Deferred Blocks are not restricted: to end them is what an unlabeled `exit` is for.

```kimi
loop
    do
        let guard = registry.lock()
        if guard.isEmpty() => exit       // Error: the target is the do, whose result is discarded.
        guard.flushPending()
    sleep(interval)

label worker: loop
    do
        let guard = registry.lock()      // Released when the do is left.
        if guard.isEmpty() => exit to worker
        guard.flushPending()
    sleep(interval)

label scope: do
    if skip => exit to scope             // Valid: a named exit ends a discarded do.
    work()

do => exit                               // Error
func f() => do => exit                   // Error: the result is fixed as Unit, so the body is discarded.
let g = func () => do => exit            // Valid: the result is inferred, so the do is used.
```

### 2.3. Results, ownership and cleanup

[§14.2.2](../../spec/14-control-flow.md#1422-evaluation-contexts-and-body-results), [§14.9](../../spec/14-control-flow.md#149-result-validation), Chapter 15 and [§16.2](../../spec/16-scope-exit-and-destruction.md#162-scope-exit) apply unchanged.
An unlabeled `exit` to a `do` does what `exit to` does at the same place: its operand is a result source, reachable or not, and it is delivered after the cleanup of the scopes that it leaves. The end of an indented body still supplies Unit.

```kimi
func choose(ready: bool) -> i32
    return do
        if ready => exit 42
        exit 0

let unit: () = do => exit                // Valid: exit ()
let value = do => exit 42                // Valid: i32

func incomplete(ready: bool) -> i32
    return do
        if ready => exit 42
        ()                               // Error: the end of the body supplies Unit, not i32.
```

### 2.4. Nesting

The innermost iteration or `do` takes an unlabeled `exit`. An outer one is ended by its label.

```kimi
let first = do
    for value in values
        if value > 0 => exit value       // Error: the target is the for, whose result is Unit.
    exit 0

func findPositive(values: ref/Array<i32>) -> i32
    return label search: do
        for value in values
            if value > 0 => exit to search value
        exit 0                           // Ends the do named search.
```

### 2.5. Deferred Blocks

A Deferred Block stays a target with the result Unit and a barrier for every outward transfer, and it has no label. Inside a nested `do`, the `do` is the nearer target. To end the whole body from there, wrap it in a labeled `do`:

```kimi
defer
    do
        let handle = acquire()
        if handle.closed => exit         // Error: the target is the do, whose result is discarded.
        handle.flush()
    log("closed")

defer
    label cleanup: do
        do
            let handle = acquire()
            if handle.closed => exit to cleanup   // Valid: leaves both, without log("closed").
            handle.flush()
        log("closed")
```

## 3. Programs of today that change

### 3.1. What moves

- An `exit` **moves** when it has no label and a `do` lies between it and its target of today, inside the same barriers (§2.1: a closure, a parameter default and a test message are not left), the **old target**: an iteration, a Deferred Block or none.
- With it go its **path** (its target ends there, and the code after that target goes on) and its **result source** (its operand, checked at the Type of that target).
- Both leave the old target. They go to the innermost `do` around the `exit` if the result of that `do` is used. If it is discarded, they go nowhere, and the `exit` is an error.

Nothing else changes. Every other rule of SPEC is then applied to the program with the new target. So a program with such an `exit` can be refused, become valid, or stay valid with another meaning. In the last case there is no record, since nothing in it is wrong.

**Examples** of what can follow. They are the common cases, not a list of all; `items` is a `ref/Array<i32>`, and `n` and `m` are `i32` variables:

```kimi
// Valid today, refused after

loop
    do
        if stop() => exit            // Refused: the do is discarded.
        work()

loop
    let p: i32
    let s: () = do
        if stop() => exit            // Its path now goes on after the do ...
        p = 1
    use(p)                           // ... and brings no value here: refused.

let x: i32 = loop
    let s: i32 = do
        if stop() => exit 1          // Both end the loop today and only the do afterwards,
        exit 2                       // so the loop loses its ways out ...
return x                             // ... so x has no value: refused.

for item in items
    let k = if item > 3 => 1 else => do => exit   // The do is Never today, () afterwards: refused at the 1.
    use(k)

let w = loop
    let v = label b: do
        if stop() => exit n@ref      // The do now lends n as well ...
        exit to b m@ref
    n = 3                            // ... while v is still read: refused.
    read(v)
read(w)                              // Refused too: the loop lost its only way out.

let y = loop
    _ = do
        if stop() => exit some()     // The loop loses the source that gave its Type ...
        return
    exit .None                       // ... so this .None has none: refused.
_ = y

// Refused today, valid after

let v = do => exit 42                // No target today.

for item in items
    let v: i32 = do
        if item < 0 => exit 0        // Today the target is the for, which takes no i32.
        exit item
    use(v)

// Valid today and after, with another meaning

loop
    _ = do
        if stop() => exit            // Today: ends the loop. After: ends the do, and nothing ends the loop.
        work()
```

**The way out** is the same for all: name the old target and write `exit to`; in a `defer`, wrap the body (§2.5). That program is valid today, and it means the same before and after, so a program can be changed before the plan lands.

Each example was run, as were further forms (`p6`, `rv`): today's program, and its **twin**, which stands for the program after the change. In the twin the `exit` names its `do`; where that `do` is discarded, it is an `exit to` without a target.

### 3.2. How many there are

Every unlabeled `exit` in dev was checked for a `do` between it and its target of today: the `.kimi` files (Library, milestones, `tests/mir`, `docs/examples`, benchmarks), the examples of SPEC, IMPL and the guides, and the program texts in the tests (`exit-count.py`).

| Place | Hits |
| --- | --- |
| Library (no `do` at all), milestones, `tests/mir`, `docs/examples`, benchmarks, `scripts` | 0 |
| Examples of SPEC, IMPL, GUIDE and SPECJ | 0 |
| Tests, discarded `do` | `ControlFlowConformanceTest.AcceptsSpecifiedResults` (`loop`, `do`, `exit`), accepted today; the row `UnlabeledExitSkipsDo` of `DiagnosticPrecisionTest`, refused today for another reason |
| Tests, used `do`, refused after | `MirBorrowsTest.AGuardCandidatesOriginEndsAtItsCleanup`, function `g44c`: `cursor.child(label w: do …)` inside a `while`; the Unit of its `exit` does not fit the parameter |
| Tests, valid both times with another meaning | none |
| Tests that keep their verdict | `ControlFlowConformanceTest.RejectsInvalidResultsAndTargets` (`do => exit`) changes its record; `ControlFlowRevisionParseTest` (`label block: do`, `exit value`) only parses |

So the plan migrates three tests and no other source. Text that a test puts together at run time is read by hand here and by the probe of §6.2.
Frozen documents stay as they are. There is no compatibility mode, no search by Type and no lasting copy of the old rule.

## 4. Alternatives not taken

| Alternative | Why not |
| --- | --- |
| Plan A: every `do` takes an unlabeled `exit` | A `do` added for its scope silently changes the target of the `exit` in it, and the rule departs from that of `yield`. |
| Today's rule | Safe, but every `do` that supplies a value early needs a label. This plan keeps the safety for a discarded `do`. |
| Only a used `do` is a target | The context would choose the target. |
| Search outward for a target whose Type fits | The target would depend on inference, and a failure would start a second search. |
| Only an `exit` with an operand targets a `do` | `exit` and `exit ()` would differ. |
| `yield` ends a `do` | The nearest `if` would take it, so an early end under a condition would still need a label. |
| The last expression of an indented `do` is its result | An exception to [§14.2.2](../../spec/14-control-flow.md#1422-evaluation-contexts-and-body-results). |
| `exit` alone, without `yield` | `if condition => exit` could no longer leave a loop or a `do`. |
| The restriction of §2.2 for iterations too | It would refuse the ordinary use of `exit`. |

## 5. Design

### 5.1. Cause and owners

SPEC §14.1 already lets a `do` receive an `Exit`, and the compiler already builds, checks and generates it for a named one. Only two decisions keep an unlabeled `exit` away. Each has one owner.

| Decision | Owner | Change |
| --- | --- | --- |
| The target of a transfer | `KotoHelper.TransfersControl` (`Parsing/Koto/Common/ControlFlowContext.cs`) | The Body of a `do` receives an unlabeled `exit`, as an iteration's does. `IsInsideLabeledBody` holds the same test of the Body for named transfers; both read one helper. |
| Whether the transfer may go there | `Binding.TransferTarget` (`Binding/Binding.ValueContext.cs`; DECISIONS BU-101) | The clause for an unlabeled `yield` to a discarded selection becomes one for every unlabeled transfer to a discarded selection or `do`. |
| The record | Row 10 of `Binding.Lints` with `LintFacts`; `Diagnostics/DiagnosticCode.cs` and `DiagnosticCode.tinyhand` | One name and one message for the one rule (§5.2). |

The second change is one condition, and it tests no keyword, because an unlabeled transfer reaches a selection only as `yield` and a `do` only as `exit`:

```csharp
!(node is JumpKoto { Label: null } && target is IfKoto or MatchKoto or DoKoto && !IsValueContext(target))
```

**Everything else follows without a change**, because it reads these two:

- the jump's binding and its target row (`Binding.BindTransferTarget`, `HirTables.JumpTarget`), the result sources (`Binding.ResultSurvey`), Structural Completion (`StructuralCompletion.Completes`) and the message barrier (`Binding.Testing`);
- the MIR builder: `MirBuilder.Transfer` reads the target row, which names the `do` itself and not its label. A named and an unlabeled `exit` to the same `do` therefore give the same MIR and the same code.

**An invalid `exit` goes to no target** (BU-101): it supplies no result, completes no `do`, and its operand has no expected Type. `do => exit 1` in Discard Context has one record, at the `exit`, and no `TypeMismatch_Kd`. A loop that has no other `exit` gives no value, so a use of it has its own record beside this one, as with `InvalidJumpTarget_Kd` today.

**Evidence** (`exit-out*.tsv`, 230 programs with `check` and 6 with `test --list`, dev 95974d834): at each of the twelve used positions tried, the named form is accepted today and the unlabeled one refused, or taken by the loop around it.
At each of the seventeen discarded positions tried, all owners of §2.2 among them, the rule already gives its record for a selection with an unlabeled `yield`. So both halves of the new rule are judgments that the compiler makes today, for another form.

**What goes:** SPEC's sentence that an unlabeled `exit` skips `do`, and the special clause for `yield`. The compiler has no branch that excludes `do`, so there is no other code to delete.

**Speed:** the search ends at the `do` where it went on to the loop. `IsValueContext` is asked for such an `exit` alone, as for a `yield` today. No walk, column or table is added, and generated code does not change.

**Not taken:** a table of the capabilities of each target kind, since two conditions already state them all; `TransfersControl` answering null for a discarded `do`, since the lint tells a missing target from a discarded one by it (BU-101); a second check in the lint walk, which would copy the rule.

### 5.2. The diagnostic

| | Today | After |
| --- | --- | --- |
| Code, lint row | `UnlabeledYieldTarget_Kd`, `UnlabeledYieldTarget` | `DiscardedTransferTarget_Kd`, `DiscardedTransferTarget` |
| Message | An unlabeled yield cannot target a discarded selection | An unlabeled {0} cannot target a selection or do whose result is discarded |
| Argument | none | `keyword:Text`, as `InvalidJumpTarget_Kd` has |

- The code is renamed in place, so its place in the catalog, the row number and the number of codes stay. A rename adds no vocabulary entry and needs no approval; the owner is told at the landing (DECISIONS R4-M176, applied again in BU-158). This replaces the approval that the text of October and INTEGRATED asked for.
- No repair candidate is offered. Naming the loop and naming the `do` are both possible, and the compiler cannot know which was meant.

## 6. Implementation plan

### 6.1. Units

| Unit | Content | Main files | Session; class | Size (lines) |
| --- | --- | --- | --- | --- |
| **U1** The name | §5.2: the rename and the message with its keyword. Verdicts, places and the number of records stay. | `Binding/Binding.Lints.cs`, `DiagnosticCode.cs`, `DiagnosticCode.tinyhand`; the name in 7 test files (31 places) | Front; Minor | src +8 −7, tests 31 changed |
| **U2** The rule | §5.1, the migration of the three tests of §3.2, the tests of §6.2 | `Parsing/Koto/Common/ControlFlowContext.cs`, `Binding/Binding.ValueContext.cs`, comments that say "named exit" (`StructuralCompletion.cs`, `MirBuilder.Control.cs`, `Binding.Lints.cs`) | Front; Major, since it moves acceptance both ways, and a small diff (DECISIONS Q30); the Middle's consent (Q23) | src about +5 −4 without comments, tests about +130 |
| **U3** The examples | The six programs of `docs/examples` that name a `do` only to end it drop the label: `AggregateResults`, `Cleanup`, `ElementBorrowOwners`, `ElementReplacements`, `Results`, `StringResults` | these six files | Front; Minor, test inputs only | +13 −13 |

Order: U1, U2, U3. U2 is cut from U1's head, and both may land in one window; U3 needs U2 on dev. No unit leaves dev accepting something invalid, and nothing temporary is made. Each phase fits in the hour of DECISIONS Q12 (U2: design about 30 minutes, implementation about 45).

**Documents.** The Coordinator edits them; the unit requests them, and they land in its window: with U1 the name of the code in COMPILER_ARCHITECTURE, with U2 the SPEC text of §7 and the entry of DECISIONS (§8).

The named form stays valid. The labels of the milestones (5 places), of `tests/mir` (9) and of the test classes (about 750) stay: many of them test the named form, and none is wrong.

### 6.2. Checks

**U2 begins with the probe,** on the head of U1: throwaway code that holds both rules side by side and prints every `exit` that moves (§3.1), over the test suite and the program collection. Which `exit` moves is a closed fact, so this list is complete for these programs. It is made before the unit's own results, and the probe is not committed.

**The acceptance check of U2** compares the unit with the head of U1 over the same programs. Dev without U1 is no base, since U1 renames the code of every refused `yield`.

1. **A program that is not on the list** keeps its verdict and its records. That its meaning stays is shown by the rows on `continue` and by the unchanged IR of the fixtures (below).
2. **A program on the list** passes when the unit answers as the base answers on its twin (§3.1): the same verdict and the same records at the same source text, with `DiscardedTransferTarget_Kd` for the twin's `InvalidJumpTarget_Kd` at a discarded `do`. If both are accepted, their MIR is equal too, source positions aside, or their output; so a wrong meaning is seen.
3. **Where the two differ, or no twin can be written,** the program is read. A reader who does not see the unit's answer labels it from SPEC: verdict, records and meaning. The page of the unit names the program, its label and the reason for the difference.

The twin is a help and not the truth. In two cases it is known to be another program: dev accepts `read(do => 1)` for a `ref/i32` parameter and refuses `read(label a: do => 1)`; and an `exit to` without a target in a test message has `InvalidTestDefinition_Kd` too, which a discarded `do` inside the message does not give (by reading `Binding.Testing`).

| Unit | Checks |
| --- | --- |
| U1 | `ControlFlowAnalysisTest`, `ContextualLabelTest`, `DiagnosticPrecisionTest`, `HirColumnsTest`, `HirFormsTest`, `NeverContinuationTest`, `DiagnosticCatalogTest`. The diagnostic snapshot differs in the name and the text of this one code; the semantic snapshot and the generated IR do not differ. |
| U2 | The classes of U1, `ControlFlowConformanceTest`, `ControlFlowRevisionParseTest`, `CurrentControlFlowTest`, `DefaultBindingTest`, `MirBuildTest`, `MirBorrowsTest`, `DeferredEmissionTest`, `TestExecutionAnalysisTest`, `ArchitectureRulesTest`. The acceptance check above and the A5 oracle. The generated IR of all fixtures is unchanged. |
| U3 | The example fixtures: the same output; the IR differs at most in the columns of Abort locations. |

**New test rows of U2**, each rule once, at the lowest layer that shows it:

- `ControlFlowConformanceTest`, accepted: a used `do` as initializer, `return` operand, argument, single-item body, branch, arm, parameter default, `_ =` operand, body of an anonymous function with an inferred result, and in a condition and a guard; both Body forms; labeled and not; `findPositive` of §2.4. Each valid row fails before the unit and passes after it.
- `ControlFlowConformanceTest`: the examples of §3.1 that are refused or become valid, one row each; one with two overloads, which shows the new Type of a `do`; refused also `incomplete` (§2.3) and the `for` in a `do` (§2.4).
- `HirFormsTest.AnInvalidTransferHasANullTargetRow`: `do => exit` inside a `loop`.
- `HirFormsTest.AnInvalidTransferSuppliesNoSource`: every discard position of §2.2, each with its record and place; a discarded `do` inside a used one, which shows that the search does not go on; `do => exit 1` without a `TypeMismatch_Kd`; a loop whose only `exit` is refused, with the second record at its use.
  The helper prints the Type and completion of `if`, `match` and `loop` only. It gets `do` too, so that a row shows that the `do` is not completed; no row of today holds a `do`.
- `continue` passes a used and a discarded `do` and reaches the loop, one row each, valid today and after: the new clause stands in the condition that `exit` and `continue` share.
- The barriers: an `exit` in a closure, in a default and in a `$expect` message (`TestExecutionAnalysisTest`), each once to a `do` inside and once across; a discarded `do` inside a message has `DiscardedTransferTarget_Kd` alone.
- `MirBuildTest`: a named and an unlabeled `exit` to the same `do` build the same MIR: a Moved result, a `defer` between, a nested `do`, a result that a cleanup blocks. This one equality stands for ownership and cleanup, which the tests of the named form cover.

**Migrated tests of U2.** The commit names the SPEC change as the reason.

| Test | Change |
| --- | --- |
| `ControlFlowConformanceTest.AcceptsSpecifiedResults`, `loop` / `do` / `exit` | The loop is named, `exit to`; the old text moves to the refused rows. |
| `DiagnosticPrecisionTest`, `UnlabeledExitSkipsDo` | Its record becomes `DiscardedTransferTarget_Kd` instead of `FunctionFallthrough_Kd` (the loop has no valid `exit`, so its end is never reached); a twin with a named loop keeps the old assertion. |
| `MirBorrowsTest`, `g44c` | The `while` is named, `exit to`; the three expected problems stay. |

### 6.3. Stop conditions

- The probe finds a test or source of dev that §3.2 does not list: it joins the migration, by the way out of §3.1, and is named to the Coordinator; if it belongs to the Library or a milestone, the planning session looks at it first.
- A program that is not on the probe's list changes: stop.
- The label of a program that was read (§6.2) contradicts the unit: stop. A difference from the twin alone is no reason to stop.
- Code that reads the target needs to know the label or the context beside `TransferTarget`: stop. The cause was missed; no local patch.

### 6.4. Schedule and other plans

- **Gate.** The start gate of October, the end of R9, is met. The plan is not begun: after the simplification of SPEC come the three plans of [docs/implementing](../../implementing/README.md) and one line of repairs in each session (DECISIONS Q56). Then the open proposals follow in four steps, and this plan is the Front's first of step 1 (DECISIONS Q57; both of 2026-12-28).
  The owner's order to build moves this file to `docs/implementing` and includes the instruction to change SPEC as §7 states.
- **Dependencies.** None. The plan declares no Origin and no relation of Origins, so the simplification changes no line of it. It needs no other plan, and none needs it.

| Plan | Shared | Order |
| --- | --- | --- |
| [Named Conditions](<../../proposals/2026-12-26 Named Conditions and Implementation Plan.md>) | Chapter 14 (other sections: §14.2.3, §14.6.1, §14.9, §14.10); `Binding.ValueContext.cs`, `StructuralCompletion.cs` | Better first: U2 is small, and that plan rewrites these files. |
| [Accessor Result Contracts](<../../proposals/2026-10-20 Accessor Result Contracts and Implementation Plan.md>) | `DiscardsFunctionBody` in `Binding.ValueContext.cs`, another function | Any. The setter row of §6.2 is written in the accessor form of that day. |
| [At Operations](<../../implementing/2026-12-28 At Operations and Implementation Plan.md>) | The diagnostic catalog | Any |
| [As Naming Syntax](<../../implementing/2026-10-20 As Naming Syntax and Implementation Plan.md>), [Named Alias Declarations](<../../proposals/2026-10-16 Named Alias Declarations.md>), [Introduction-Site Requirements](<../../proposals/2026-10-21 Introduction-Site Requirements and Implementation Plan.md>), [Published Copy Verdicts](<../../implementing/2026-11-03 Published Copy Verdicts Plan.md>) | Nothing but the catalog and large test classes | Any |

U2 moves acceptance, so it takes the Front's place for such a unit in its window ([WORKFLOW](../../dev/WORKFLOW.md#windows)).

## 7. SPEC text

A request to the Coordinator. It lands with U2, after an independent review.

| Section | Today | After |
| --- | --- | --- |
| §14.2.2, table, row "`if`, `match`, `do`" | `yield`; named `exit` for `do` | `yield`; `exit` for `do` |
| §14.3, first paragraph | A label permits a self-targeted `exit to Label`; an unlabeled `exit` skips `do`, so an unlabeled indented `do` cannot supply a non-Unit result. | An `exit` that targets it completes it with the operand (§14.5.2); to end a `do` in Discard Context early, name it. |
| §14.3, example | `let result = label work: do` with two `exit to work` | The same without the label, and a labeled discarded `do` that is ended by `exit to` |
| §14.5.2, table, row `exit`, unlabeled target | iteration or `defer` | iteration, `do` or `defer` |
| §14.5.2, text | …, and so is an unlabeled `yield` to a selection in Discard Context. | …, and so is an unlabeled `yield` or `exit` whose target, a selection or a `do`, is in Discard Context. |
| §14.5.2, example | | The first two `loop` examples of §2.2, shortened |
| §16.1.1, first item | …, ends the body, also from nested selections, `do`, `unsafe` and `require` failure bodies. | …, ends the body, also from nested selections, `unsafe` and `require` failure bodies. Inside a nested `do`, an unlabeled `exit` targets that `do`; to end the Deferred Block from there, wrap its body in a labeled `do`. |
| §14.1, example | `let size = label measure: do` with two `exit to measure` | The same without the label |

Unchanged: §14.4, §14.5.1, §14.6 to §14.9, Chapter 15, §16.2, §17.6.3 and Appendix F (no grammar changes). IMPL does not mention the rule.

## 8. Other documents and records

All of them are requests to the Coordinator.

| Document | Change |
| --- | --- |
| DECISIONS | One entry with U2 that amends the rule of R5-M31's Q11 and BU-101: the target set, the one condition, the renamed row. |
| COMPILER_ARCHITECTURE | The row "Binding facts for MIR" names the code (U1). |
| INTEGRATED | This revision; later the integration. |
| STATUS, CODEMAP, PLAN, LIBRARY, IMPL, STYLE | None: no support boundary, owner file or public declaration changes, and no open issue belongs to the plan. |
| GUIDE, SPECJ | Only on explicit instruction. GUIDE says that a labeled `do` gives its value by `exit to target value`. That stays true but is no longer the short way. |

## 9. Decisions for the owner

None is open. What the text of October left to approve or to check is settled:

- the rename of the diagnostic: DECISIONS R4-M176 and BU-158 (§5.2);
- the body of an anonymous function whose result is inferred: DECISIONS BU-109 (§2.2);
- the records beside an invalid transfer: DECISIONS BU-101 and Q13 (§5.1).

What remains is the order to build (§6.4). It is given with this in view:

- **The change.** An unlabeled `exit` in a used `do` ends that `do`, and no longer the loop or the deferred body around it. In a discarded `do` it is refused.
- **What can follow for a program that is valid today** (examples in §3.1). It is refused, because the path now stays in the loop (a missing value, a second Move, a Loan), because a Type no longer fits, or because the loop loses its only way out and its value, or a variable set on the way, is missing after it.
  Or it stays valid and changes its meaning without a record: the loop goes on, possibly for ever. Other rules can be met too; these are the common cases.
- **In dev,** by the count of §3.2: two functions that have no error today are refused, both in tests; none changes its meaning.
- **The way out:** the loop gets a name, and the `exit` becomes `exit to`; in a `defer`, the body goes into a labeled `do`. That is valid today and keeps today's meaning.

## 10. Revision 2026-12-28

| Before | Now | Why |
| --- | --- | --- |
| Japanese | English | The owner's order of 2026-12-28 |
| `KotoHelper.ResolveTransferTarget`, `KotoHelper.IsValidTransfer`, both in `ControlFlowContext.cs` | `KotoHelper.TransfersControl` (Syntax) and `Binding.TransferTarget` (`Binding.ValueContext.cs`) | BU-101 joined the validity to the target, and H14 (R5-M193) moved it into Binding. |
| An invalid transfer still counts as a result source and as a completion | It counts as neither | BU-101 |
| `ControlFlowAnalysis` as a possible third reader | Gone | The old analysis was deleted. |
| The rename needs the owner's approval | It needs none; the owner is told | R4-M176, BU-158 |
| Two hits in the tests, both with a discarded `do`; no other form | Five test texts, three of them to migrate, among them `g44c` with a used `do` | Counted again on today's dev |
| Two groups: an error at a discarded `do`, and a silent change where the operand fits a used `do`, or where the Type of the `do` goes from Never to that of the operand | One rule for what moves, and examples of what follows (§3.1) | A used `do` can also be refused, and more becomes valid than an `exit` without a target. |
| Units U0 to U2 "after R9", with a Session of their own | U1 to U3 with files, sizes and stop conditions; the gate is the owner's order | R9 is complete; WORKFLOW's windows, Q12, Q23, Q30, Q56 |
| SPEC sections named | The text itself, and the examples of §14.1 and §14.3 | So that it can be reviewed now |

**After the first review** (2026-12-28). §3.1 sorted the programs by whether the operand fits; it now starts from what the `exit` moves. The Never case of October, which the first revision had dropped, is back among its examples. Also corrected: the list of discarded positions, the second record at a loop's value, three test rows, the documents as requests, and the order of Q56.

**After the second review** (2026-12-28). What moves is stated as a closed rule, and what follows only by examples (§3.1, §9); the check of U2 rests on the list of moved `exit`s, with the twin as a help and a reading from SPEC where the two differ (§6.2, §6.3).
