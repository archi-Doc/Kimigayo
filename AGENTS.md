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
- **First from zero, then by difference** (DECISIONS Q33). A unit's first design, implementation, review and attack cover the whole unit. Every repair after that, whatever asks for it, is designed and implemented, and where possible tested, as its difference only, by the same agents; review and attack read the difference only. The whole is checked once, in the joint test before landing ([WORKFLOW](docs/dev/WORKFLOW.md#implementation), Repairs).
- **Owner questions.** Every question to the owner ([WORKFLOW](docs/dev/WORKFLOW.md#owner-decisions)) shows example code: a minimal Kimigayo program on which the options differ and what each option makes of it (acceptance and records, behavior, or generated code and compile or run time, where they differ); where the options agree on every program, as in a question of process, scheduling, tooling, structure or an exception, the Kimigayo program or the compiler, script or extension code the decision concerns.
- **Record decisions.** New representations, components, vocabulary entries, temporary structures and responsibilities moved between phases are decided by the planning session (or the owner where COMPILER_ARCHITECTURE says so) and recorded in [DECISIONS](docs/dev/DECISIONS.md) in the window that lands the unit first implementing them: the implementer drafts the entry and the Coordinator lands it. Read the area's DECISIONS and SETTLED entries first; departing from one adds a superseding entry naming the reason that no longer holds.
- **Fix causes in shared structure,** even across phases; other findings become open issues or separate units. Each decision is made once, by its owning phase; a consumer lacking a fact has the owning component publish it. Each IR has one validator, owned by its producer (MIR: `MirValidator`); consumers trust validated IR, and a broken contract is `InternalInvariant_Kd` without recovery.
- **Share by meaning.** Decisions with the same meaning and contract share one owning component; a similar shape under another contract stays separate. A new concept answers a recurring decision or an unowned responsibility, states what it removes, takes a SPEC name and a contract, replaces every existing use in the same unit and becomes a canonical component. Under a canonical table a new form adds a row, not a case.
- **Symptom fixes** (stop and redo the analysis): a clause or switch arm for one form; a bool, mode or optional parameter steering a function; a side table for one feature; a consumer deciding by syntax what its owning component should publish; suppressing duplicate reports afterwards; a second copy of a rule, a `Supports*` gate or a shape allowlist; a try-then-fallback chain; a catch-all, silent default or fallback that hides a failure; one more case of an open family; a temporary structure without a removal condition.
- Before the first fix of a defect, sweep its family: every path and form into the same decision ([WORKFLOW](docs/dev/WORKFLOW.md#design)), fixed together by one rule in the component that owns it. A second fix for a related symptom means the cause was missed: analyze one level higher and replace both. Close an open family with a representation every path passes through (a Type, an IR form, a published column) or a whitelist, every other operation a located `Unsupported_Kd`. If the common fix exceeds the unit, keep the `Unsupported_Kd` or open issue and record the proposed change in PLAN. A local patch is allowed only for wrong code that cannot wait, with its removal condition.
- **Structure.** A responsibility's code lives in its owning component's files (`Owner.Concern.cs`). Follow COMPILER_ARCHITECTURE's structure, not a temporary structure that it lists. Split a member by responsibility before it exceeds a structure limit. Each canonical component's entry file begins with its contract: responsibility, inputs, outputs, invariants and prohibitions.
- **Separate commits.** When a change does not fit the current structure as one row or function, first commit the restructuring with behavior unchanged ([VERIFICATION](docs/dev/VERIFICATION.md#behavior-preserving-commits)), then the behavior change. Remove what the change makes redundant in the same unit, or record the later removal in a PLAN row.
- Write core libraries, including Iterator and Dictionary, in Kimigayo. An intrinsic or hand-written IR needs inexpressibility in Kimigayo or a measured O2 need; a temporary one names the PLAN row that removes it. Follow [STYLE](docs/STYLE.md); `[Kimi]` rules are required in `src/Kimi/Library` and `docs/spec/` examples.

# Performance and Compiler Structure

- A compiler allocation is allowed when it makes equivalent work faster or removes code at a reasonable memory cost; measure time, allocations and retained memory, and update the affected allocation regressions in the same commit.
- Follow [COMPILER_ARCHITECTURE](docs/dev/COMPILER_ARCHITECTURE.md) for dependencies, closed vocabularies, canonical components, structure limits, standing rules and temporary structures; review enforces them (DECISIONS CR-R1). New vocabulary entries, new or larger exceptions and a temporary structure that outlives the PLAN row it names need owner approval recorded in the commit. Mechanical splitting, argument-only bags and renaming to evade a limit fail review.
- At each milestone and at the end of the phase of repairs, record area sizes, change hotspots and duplication candidates in `artifacts/benchmarks/`; the planning session schedules restructurings from them (DECISIONS Q9).
- Timing-only benchmarks stay in `src/Benchmark`. Measure equivalent workloads under fixed conditions, keep failed evidence and never add warm-up or relax native allocation assertions to pass.

# Documentation

- Write documentation in concise, clear English; Japanese documentation uses concise, clear Japanese and [SPECJ_TERMINOLOGY](docs/SPECJ_TERMINOLOGY.md).
- **Editor.** Only the Coordinator edits AGENTS and `docs/**`; other sessions request changes ([WORKFLOW](docs/dev/WORKFLOW.md#documents)). `docs/examples/**` are test inputs and belong to the implementing unit. AGENTS, SPEC and IMPL changes need an independent review; other documents need none. The update conditions below, and any rule that a unit records something in PLAN, STATUS or another of these documents, say when a document changes, not who edits it.
- **Update scope.** This table owns document maintenance policy, including where an older document asks for routine updates. A specific document row takes precedence over the general README/usage row. Auto means update only the affected facts when its condition holds in the current task; being related to a change is not a condition. Explicit means the user's request includes revising that document or its subject; an implementation request alone does not authorize policy changes, translation, guide synchronization or history maintenance. An authorized revision needs no separate permission for each affected file.
- Read only the relevant owning sections. Do not scan every document to prove that no update is needed. Keep current facts in short rows; unit history, test lists, measurements and verification evidence belong in commits and artifacts, without copying them into several documents. Unlisted documents require explicit instruction, except correcting usage instructions directly invalidated by the current change. Add no management document for routine bookkeeping.

| Document | Owns | Update condition |
| --- | --- | --- |
| [SPEC](docs/SPEC.md), [IMPL](docs/IMPL.md), their chapters, appendices and schemas | Language rules / implementation contracts; IMPL never overrides SPEC; drafts are not authority. | Explicit specification or contract revision. Update affected authoritative definitions together. |
| [COMPILER_ARCHITECTURE](docs/dev/COMPILER_ARCHITECTURE.md) | Phases, dependencies, components, structure limits, vocabularies, standing rules, temporary structures and the stage ledger. | Auto when an authorized change alters a recorded contract, responsibility or stage state. Policy, limits and exceptions retain their owner-approval rules. |
| [DIAGNOSTICS](docs/dev/DIAGNOSTICS.md), [HOVER](docs/dev/HOVER.md), [SHARED_OBJECT_RUNTIME](docs/dev/SHARED_OBJECT_RUNTIME.md) | Their area's implementation contracts. | Auto when a documented contract changes; no implementation diary or unrelated audit. |
| [Plans being implemented](docs/implementing/README.md) | Rules for `docs/implementing`; each plan's order, session, remaining work and blockers. | Auto for the progress at each landing or answer of the owner that changes it; the rules and the plans' text only on explicit instruction. |
| [Docs map](docs/README.md) | Where each document lives, its kind, its editor and whether it is frozen. | Auto when a document is added, moved or removed, or its kind changes. |
| [DECISIONS](docs/dev/DECISIONS.md) | Compiler decisions, reasons and rejected options; authoritative over planning/handoff files. Completed stages (R2b to R6) are in [decisions/](docs/dev/decisions/) and take no new entries. | Auto for decisions required by Implementation Design; a superseded entry stays and names its replacement. No entry for ordinary progress. A fully superseded entry becomes a short line naming its replacement and the commit with its full text; review rounds, measurements and evidence paths stay in commits, not entry bodies. |
| [VERIFICATION](docs/dev/VERIFICATION.md) | Commands, the details of the verification table below, measurements and evidence procedures. | Auto when changed tooling invalidates a documented procedure. Verification policy changes require explicit instruction. |
| [CODEMAP](docs/dev/CODEMAP.md) | Navigation to owners, entry points and representative tests. | Auto only when an area's owner file, entry point or representative test changes; no entry for each new method or test. |
| [PLAN](docs/dev/PLAN.md) | Current scope, order, completion conditions, next actions and open issues. | Auto when position, next actions or blockers change, including a new open issue. No per-unit progress, session timestamps or test counts. Deferred features belong in SPEC Appendix D. An open issue keeps its current facts, citing commits and DECISIONS for history; a closed one leaves PLAN for a line in PLAN_HISTORY naming its closing commit. |
| [STATUS](docs/STATUS.md) | Verified support boundaries, known defects and remaining limits. | Auto when a supported boundary or known limit changes. Edit its existing area row; no session records or test inventories. Never claim unverified support. |
| [LIBRARY](docs/LIBRARY.md) | Public declarations and guarantees, following SPEC (§4.9.1 naming pairs). | Auto when public declarations or guarantees change within the authorized scope. |
| README and usage instructions | Commands and operation of the documented component. | Auto only where this change invalidates a command, path or instruction. |
| [SPECJ](docs/SPECJ.md), [GUIDE](docs/GUIDE.md) | Translation / non-normative explanation. | Explicit translation or guide update; no automatic synchronization. Record the source revision when updated; use SPEC/IMPL for implementation decisions. |
| [PLAN_HISTORY](docs/archive/PLAN_HISTORY.md) | Selected historical summaries and existing evidence references. | Explicit history maintenance, besides the line a closed PLAN open issue leaves; no per-session entry. Preserve historical records and links during ordinary work. |
| AGENTS, [WORKFLOW](docs/dev/WORKFLOW.md), [STYLE](docs/STYLE.md), [SETTLED](docs/SETTLED.md), [terminology](docs/SPECJ_TERMINOLOGY.md), [Library policy](src/Kimi/Library/README.md), [DIAGNOSTIC_WORKFLOW](docs/dev/DIAGNOSTIC_WORKFLOW.md) | Work policy, conventions, rejected language changes and authoring procedures. | Explicit revision of the relevant policy or document. Consult relevant SETTLED entries before design reviews; reopen only when a reason no longer holds. |

- Never narrow the specification to fit missing implementation: report Unsupported and record a changed boundary in STATUS; update PLAN only under its condition above. If implementation work reveals a specification gap or proposed improvement, report it without rewriting the rules; a contradiction or a simplification by unifying concepts suspends the unit for the owner's decision ([WORKFLOW](docs/dev/WORKFLOW.md#owner-decisions)). An explicitly requested specification revision states the rationale and how the Principles hold, and updates affected authoritative chapters, examples, tests and milestone programs together; translations, guides and history still need their own explicit scope. Pre-alpha changes need no version bump.
- Create or change proposal text only on explicit instruction, in `docs/proposals` (prototypes on a pushed `proto/…` branch). A proposal that the owner orders built moves to `docs/implementing`; its units go before PLAN's items, and the seats left go to class 1 and leaks (DECISIONS Q42). [Its README](docs/implementing/README.md) holds the rules, the order and the progress. Record each intake and its proposal-to-spec mapping in `docs/archive/INTEGRATED.md` in the same commit. An open proposal is 一部取り込み (partially integrated); its integrated text is frozen. A closed proposal moves to `docs/archive/Changes` as 取り込み済み (integrated) if anything was incorporated, otherwise to `docs/archive/Obsolete` as 完了 (closed).
- Never change frozen text, including typos; record corrections in INTEGRATED. Moving a file may rewrite only relative link targets, in the file and in files that link to it, so that each still resolves to the same file. Integration and closure never imply support.

# Diagnostics

- Specification violations are Language diagnostics, valid but unimplemented forms the single location-only `Unsupported_Kd`, and internal contract violations Internal errors. A valid form that no common rule covers yet stays `Unsupported_Kd`: never accept a narrow subset of it or report a conservative Language error for it.
- Report every independent failure (SPEC 23.1.2). Suppress a dependent record only where a check reads a failed or resting input directly (a node's own verdict over a failed child, a derived failure) whose record, or the record it rests on, is reported; otherwise report it. Never build an analysis that decides dependence beyond those inputs. Record differences are regressions only as [WORKFLOW](docs/dev/WORKFLOW.md#review) states (DECISIONS Q13); its other blocking findings stand.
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

- Feedback uses incremental builds and selected test methods; completion uses `scripts/verify.ps1` as VERIFICATION describes. Native fixtures and milestones need explicit selection, even in Session. Run NativeAOT tests only on explicit instruction.
- Nobody waits for a long check: agents, managing sessions and the Coordinator hand it over as one script or run it in the background ([WORKFLOW](docs/dev/WORKFLOW.md#long-checks)).
- Tests reuse the owning class and shared helpers and assert each rule at the lowest public layer that observes it (acceptance, diagnostics, IR or MIR). No duplicate cases; native fixtures only for generated-code behavior; scaling checks for affected analyses; another form under the same rule and an invalid counterpart where relevant. Tag allocation/reuse tests `Purpose=Allocation`. A defect fix adds a regression that fails before the fix and passes after it.
- Never weaken an expectation, assertion, ratchet or baseline to make a check pass; a change required by a SPEC revision or an owner decision states that reason in the commit.
- Commit each unit after its required checks pass (locally before its [long checks](docs/dev/WORKFLOW.md#long-checks)), associate its evidence with `scripts/verify-commit.ps1`, then push the branch to `origin`; never force-push. A Session covering the last unit's checks on the same inputs replaces its Unit run; do not repeat checks on unchanged inputs. A failed required check leaves the work incomplete and unpushed. Every commit message states its net size change per area (DECISIONS Q5).

# Artifacts

- `temp/`: disposable files, deleted only when no build or test is running. Preserve project-local `bin/` and `obj/`.
- `artifacts/verify/`: verification evidence, including failures; `artifacts/benchmarks/`: measurements; `artifacts/packages/`: packages. `temp/` and `artifacts/` are Git-ignored; back up evidence that must be kept.
