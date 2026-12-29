# Documentation map

Where each document lives, what kind it is, who edits it and whether it is frozen. Maintenance rules are in
[AGENTS](../AGENTS.md#documentation); the change workflow is in [WORKFLOW](dev/WORKFLOW.md#documents). Only the Coordinator
edits files under `docs/`, except `examples/`, which belongs to the implementing unit.

## Current documents

| Kind | Documents | Notes |
| --- | --- | --- |
| Language specification (normative) | [SPEC](SPEC.md) → [spec/](spec/) | Authority for language rules |
| Implementation contracts (normative) | [IMPL](IMPL.md) → [impl/](impl/) | Never overrides SPEC |
| Library reference | [LIBRARY](LIBRARY.md) | Public declarations and guarantees |
| Conventions | [STYLE](STYLE.md), [SETTLED](SETTLED.md) | Coding style; changes deliberately not made |
| Support status | [STATUS](STATUS.md) | Verified boundaries and known limits |
| Translation and guide | [SPECJ](SPECJ.md), [SPECJ_TERMINOLOGY](SPECJ_TERMINOLOGY.md), [GUIDE](GUIDE.md) | Non-normative; updated on explicit request |
| License | [LICENSE.Full](LICENSE.Full.md) | Kimigayo's license and the third-party notices it carries |
| Examples (test inputs) | [examples/](examples/) | Runnable programs used by tests |
| Compiler contracts | [dev/COMPILER_ARCHITECTURE](dev/COMPILER_ARCHITECTURE.md), [dev/DIAGNOSTICS](dev/DIAGNOSTICS.md), [dev/HOVER](dev/HOVER.md), [dev/SHARED_OBJECT_RUNTIME](dev/SHARED_OBJECT_RUNTIME.md) | Phases, components, limits and area contracts |
| Navigation | [dev/CODEMAP](dev/CODEMAP.md) | Owners, entry points and representative tests |
| Process | [dev/WORKFLOW](dev/WORKFLOW.md), [dev/VERIFICATION](dev/VERIFICATION.md), [dev/DIAGNOSTIC_WORKFLOW](dev/DIAGNOSTIC_WORKFLOW.md) | Who does what; checks and evidence |
| Current plan | [dev/PLAN](dev/PLAN.md) | Position, next actions and open issues; live holds are on the board (`artifacts/board/BOARD.md`, not in Git) |
| Decisions | [dev/DECISIONS](dev/DECISIONS.md), [dev/decisions/](dev/decisions/) (completed stages) | Compiler decisions and rejected options |
| Open proposals | [proposals/](proposals/) | Edited only on explicit instruction |
| Plans being implemented | [implementing/](implementing/README.md) | Before PLAN's items (DECISIONS Q42); the list in its README is current, the plans' text changes only on explicit instruction |
| Frozen work | [frozen/](frozen/) | Reports (Japanese) on units that the owner stopped: what they were to do, how they went, what is left; nothing is built from them until the owner takes one up again |

## Archive (not read in ordinary work; frozen but for INTEGRATED and PLAN_HISTORY)

| Kind | Location |
| --- | --- |
| Intake register (editable) | [archive/INTEGRATED](archive/INTEGRATED.md) |
| Plan history (edited on explicit history maintenance) | [archive/PLAN_HISTORY](archive/PLAN_HISTORY.md) |
| Closed proposals with integrated content; implementation records | [archive/Changes/](archive/Changes/) |
| Closed proposals not integrated | [archive/Obsolete/](archive/Obsolete/) |
| Proposals set aside by the owner, neither adopted nor rejected; nothing is built from them until the owner takes one up again | [archive/Pending/](archive/Pending/) |
| Earlier designs and decision records | [archive/Design/](archive/Design/), [archive/Decisions/](archive/Decisions/) |
| Earlier prototypes | [archive/Sketches/](archive/Sketches/) |
