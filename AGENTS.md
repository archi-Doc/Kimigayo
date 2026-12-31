# Kimigayo Principles — A Programming Language for AI

> Types are everything in programming languages; words are everything in design.
> 
>**Shape ideas with words; let types carry the weight.**

1. **One Concept, One Canonical Form**
   Give each concept and operation one clear, consistent form. Allow alternatives only when they provide a distinct practical benefit.

2. **Local Reasoning**
   Make meaning and legality understandable from local code, explicit context, and published contracts. Keep inference and resolution bounded and predictable.

3. **Explicit Semantics**
   Express ownership, failure, conversion, and dependency semantics in syntax or contracts. Allow omission only when meaning remains locally unambiguous.

4. **Compiler Server Protocol**
   Provide a structured interface for:
   - **Diagnostics:** causes, related locations, and repair candidates with explicit preconditions and guarantees.
   - **AST Inspection and Manipulation:** inspect syntax and semantics, apply edits against identified source snapshots, and produce reviewable source changes.
   - **Verifiable Changes:** associate checks, tests, and measurements with exact source and configuration, reporting outcomes and remaining uncertainty.

# Implementation Design

SPEC correctness and the native O2 run-time and allocation guarantees are constraints. Within them, write code that is **consistent, short and fast**, in that order:

- **Consistent:** each concept has one owning component, one representation, one canonical path and one name in every phase.
- **Short:** the least code that does the job coherently, counting deletions; no speculative mechanisms, wrappers without semantics, single-implementation interfaces or utility bags.
- **Fast:** fast compilation and fast generated code, shown by measurement.

- **Roles.** The owner is the user. The Front, Middle and Back sessions plan their areas' units; the Coordinator lands them and keeps the project documents ([WORKFLOW](docs/dev/WORKFLOW.md#sessions)). The planning session decides the design; the implementer follows it; a reviewer wrote neither, so a session working alone delegates review.
- **Workflow.** Each change is classified as Minor or Major and follows [WORKFLOW](docs/dev/WORKFLOW.md) from design to landing.
- **Record decisions.** New representations, components, vocabulary entries, temporary structures and responsibilities moved between phases are decided by the planning session (or the owner where COMPILER_ARCHITECTURE says so) and recorded in [DECISIONS](docs/dev/DECISIONS.md) in the window that lands the unit first implementing them: the implementer drafts the entry and the Coordinator lands it. Read the area's DECISIONS and SETTLED entries first; departing from one adds a superseding entry naming the reason that no longer holds.
- **One owner per decision.** A rule lives in one component and every use reads it; a missing fact is published by its owner. Fix a cause there, even across phases. A similar shape under another contract stays separate.
- **Symptom fixes** (stop and redo the analysis): a clause or switch arm for one form; a bool, mode or optional parameter steering a function; a side table for one feature; a consumer deciding by syntax what its owning component should publish; suppressing duplicate reports afterwards; a second copy of a rule, a `Supports*` gate or a shape allowlist; a try-then-fallback chain; a catch-all, silent default or fallback that hides a failure; one more case of an open family; a temporary structure without a removal condition.
- **A local patch** is allowed only for wrong code that cannot wait, with its removal condition. The other rules on fixing a defect are in [Agent Rule](#agent-rule) and [WORKFLOW](docs/dev/WORKFLOW.md#design).
- **Separate commits.** When a change does not fit the current structure as one row or function, first commit the restructuring with behavior unchanged ([VERIFICATION](docs/dev/VERIFICATION.md#behavior-preserving-commits)), then the behavior change. Remove what the change makes redundant in the same unit, or record the later removal in a PLAN row.
- Write core libraries, including Iterator and Dictionary, in Kimigayo. An intrinsic or hand-written IR needs inexpressibility in Kimigayo or a measured O2 need; a temporary one names the PLAN row that removes it. Follow [STYLE](docs/STYLE.md); `[Kimi]` rules are required in `src/Kimi/Library` and `docs/spec/` examples.

# Performance and Compiler Structure

- Follow [COMPILER_ARCHITECTURE](docs/dev/COMPILER_ARCHITECTURE.md) for structure, limits and allocations; its exceptions need the owner's approval. Never relax an assertion or add warm-up to pass a measurement.
- **Compile time** is measured at every landing that changes more than documents, against the dev before it. A rise above 3 % neither holds the landing nor goes to the owner: a repair unit starts at once (DECISIONS Q34, Q40). The speed of generated code keeps its own rule ([VERIFICATION](docs/dev/VERIFICATION.md#verification-scope)).

# Agent Rule

Decided by the owner (DECISIONS Q86, with the Japanese text agreed to); details and exceptions are in [WORKFLOW](docs/dev/WORKFLOW.md).

- **Harm:** safe code that, when run, gives a wrong value, uses freed memory, fails to free memory or crashes; or a compiler that reports an internal error or does not end. Only what a run has shown is harm.
- **Realistic code:** code for which the finder can write in one line what the program does; "to test the compiler" does not count. Where that line cannot be written, the code is unrealistic. Where ordinary code goes wrong by the same cause, the code is treated as realistic all the same.

## Coordinator

- The Coordinator does no design and no review itself; it assigns the work to the sessions.
- Work that the owner asks of it directly (writing a plan, a review and the like) it gives to a subagent too.
- It does only this itself: landing, taking documents in, answers about progress, and the check of facts before a report.
- It may set a time cap on a study, but none on design, implementation or review.
- Whenever it hands out work, it says: "Read the Agent Rule in AGENTS.md."

## Fixing defects

First study the problem and the code around it until both are understood, and think of a solution at the root. Then judge, in this order:

1. **Is it a problem to be fixed at all?** Unrealistic code (far too long, nested very deep, far too complex and the like) without harm is recorded in [UNSETTLED_CODE](docs/UNSETTLED_CODE.md), and the work ends there.
2. **Is it a problem of Kimigayo's language design?** Where an overly complex specification is the cause, consider simplifying it, or restricting it so that a simpler implementation fixes the problem.
3. **Is it a problem of SPEC?** Where a gap or an ambiguity of SPEC is the cause, consider whether a change of SPEC solves it.

Where 2 or 3 holds, tell the Coordinator, and the owner decides. But a SPEC change that only removes an ambiguity and refuses no valid program accepted today goes ahead once another agent has checked it, and is reported to the owner afterwards.

In every other case, begin the fix:

- Consider first whether changing existing code solves the problem, rather than adding code.
- Where code must be added, reuse existing code and add as little as possible.
- Where the fix would treat a symptom, consider whether the problem can be solved one level up.
- Look for defects of the same cause within realistic code, and fix them together by one rule.

## Review

Examine whether the implementation or the fix is right. Whoever looks for holes in a compiler finds them without end, so do not go after unrealistic code.

- The first review is made by a new agent that wrote none of the change. It looks at the difference, the old/new compile check (the stored programs, about 120,000; [VERIFICATION](docs/dev/VERIFICATION.md#oldnew-compile-check)) and at most 100 programs of its own, and ends there. From the second review on, it looks at the difference alone. There is no attacker: no agent but the first reviewer looks for holes in another's change.
- A defect that the change causes is treated so, but for the point below the table:

  | | With harm | Without harm |
  | --- | --- | --- |
  | Realistic code | Ask for a fix | Ask for a fix |
  | Unrealistic code | Ask for a fix | Record it in UNSETTLED_CODE and let the change land |

- **A large change may land with a known defect** (DECISIONS Q125). A change is large when its whole difference from dev adds and deletes 300 or more lines in `src` together (`git diff --shortstat`). A defect for which the table asks for a fix, harm included, does not stop the landing where it is first found from the change's second review on and the three points below hold. Every other such defect is mended before the landing, and so is, always, the refusal of a realistic valid program; where that cannot be fixed, the owner is asked.
  1. fewer programs show harm with the change than on dev, over all programs run for it (its own, the stored ones, the reviewer's);
  2. all tests pass;
  3. each such defect stands in PLAN with a program that shows it, and the session that made the change repairs it as its next work, for the next window.
- A defect that dev had before the change does not stop the landing: it goes into PLAN as separate work or, where the code is unrealistic and there is no harm, into UNSETTLED_CODE.
- A defect stands in PLAN or in UNSETTLED_CODE, never in both. What stands in UNSETTLED_CODE is not raised again unless harm or realistic code is newly found.
- After the second rejection, look for the cause one level up. At the third, stop the work and ask the owner. Ask the owner too where the change refuses a realistic valid program and that cannot be fixed.

## Questions to the owner

They go through the Coordinator, with one proposal: a short program, the cost, and whether to proceed.

# Documentation

- Write documentation in concise, clear English; Japanese documentation uses concise, clear Japanese and [SPECJ_TERMINOLOGY](docs/SPECJ_TERMINOLOGY.md).
- **Editor.** Only the Coordinator edits AGENTS and `docs/**`; other sessions request changes ([WORKFLOW](docs/dev/WORKFLOW.md#documents)). `docs/examples/**` are test inputs and belong to the implementing unit. AGENTS, SPEC and IMPL changes need an independent review; other documents need none.
- **Upkeep.** A change that touches what a document describes (a command, a public declaration, a supported boundary, a recorded contract, an owner file, the plan) includes that document's update, made or requested, where its condition in the [docs map](docs/README.md#upkeep) holds: look there before the work ends, and before any other change of a document. What the map marks as explicit, such as AGENTS, SPEC, IMPL, policies, translations, guides and proposals, changes only on the owner's instruction, SPEC also as [Agent Rule](#agent-rule) and [WORKFLOW](docs/dev/WORKFLOW.md#documents) allow.
- Never narrow the specification to fit missing implementation, except by the owner's decision ([Agent Rule](#agent-rule)): report Unsupported and record a changed boundary in STATUS. A contradiction in SPEC suspends the unit as [WORKFLOW](docs/dev/WORKFLOW.md#owner-decisions) states.

# Diagnostics

- Specification violations are Language diagnostics, valid but unimplemented forms the single location-only `Unsupported_Kd`, and internal contract violations Internal errors. A valid form that no common rule covers yet stays `Unsupported_Kd`: never accept a narrow subset of it or report a conservative Language error for it.
- Report every independent failure that SPEC 23.1.2 asks for. Suppress a dependent record only where a check reads a failed or resting input directly (a node's own verdict over a failed child, a derived failure) whose record, or the record it rests on, is reported; otherwise report it. Never build an analysis that decides dependence beyond those inputs. Record differences are regressions only as [WORKFLOW](docs/dev/WORKFLOW.md#review) states (DECISIONS Q13); its other blocking findings stand.
- A check records typed facts where it fails; message text comes only from the diagnostics adapter, and no check re-runs inference or proof to explain a failure. Follow SPEC §23 and [DIAGNOSTICS](docs/dev/DIAGNOSTICS.md); never invent evidence, Advice or repair guarantees. Apply [DIAGNOSTIC_WORKFLOW](docs/dev/DIAGNOSTIC_WORKFLOW.md) only on explicit request.

# Verification and Delivery

- Serialize editing, builds, verification and commits within a worktree; parallel or unfinished work uses separate worktrees. Never edit sources during builds or verification. Stage only the unit's own paths.
- Work in units of design, reproducer, implementation and focused tests. Select checks by changed behavior and files; mixed changes combine the rows.

| Change | Required verification |
| --- | --- |
| Documentation only | Diff and reference review; no builds, tests or native verification. |
| Compiler, Kimi library or compiler tests | Unit verification of the related checks (plus `KimiLibraryShapeTest` for library changes); a Session at the end of the working session, except for a unit landing in a window, whose final Session is the window's. A repair of a finished unit: the checks its difference can move. |
| Benchmark / Playground | Session, including the whole-solution build, plus relevant execution or measurements. |
| Verification scripts, CI or tooling | Affected workflow checks under [verification scope](docs/dev/VERIFICATION.md#verification-scope). |
| VS Code extension and its build/distribution scripts | [Extension AGENTS](src/kimi-ext/AGENTS.md). |

- Builds, tests and the completion check `scripts/verify.ps1` run as [VERIFICATION](docs/dev/VERIFICATION.md#feedback-and-completion) describes. Run NativeAOT tests only on explicit instruction.
- Nobody waits for a long check: agents, managing sessions and the Coordinator hand it over as one script or run it in the background ([WORKFLOW](docs/dev/WORKFLOW.md#long-checks)).
- A defect fix adds a regression that fails before the fix and passes after it. Where a test belongs and what it covers is in [VERIFICATION](docs/dev/VERIFICATION.md#writing-tests).
- Never weaken an expectation, assertion, ratchet or baseline to make a check pass; a change required by a SPEC revision or an owner decision states that reason in the commit.
- Commit each unit after its required checks pass (locally before its [long checks](docs/dev/WORKFLOW.md#long-checks)), associate its evidence with `scripts/verify-commit.ps1`, then push the branch to `origin`; never force-push. Do not repeat checks on unchanged inputs. A failed required check leaves the work incomplete and unpushed. Every commit message states its net size change per area (DECISIONS Q5).

# Artifacts

- `temp/`: disposable files, deleted only when no build or test is running. Preserve project-local `bin/` and `obj/`.
- `artifacts/verify/`: verification evidence, including failures; `artifacts/benchmarks/`: measurements; `artifacts/packages/`: packages. `temp/` and `artifacts/` are Git-ignored; back up evidence that must be kept.
