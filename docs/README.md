# Documentation map

Where each document lives, what it owns, when it changes, who edits it and whether it is frozen. Who edits and who reviews is in
[AGENTS](../AGENTS.md#documentation), how a change is requested in [WORKFLOW](dev/WORKFLOW.md#documents). Only the Coordinator
edits files under `docs/`, except `examples/`, which belongs to the implementing unit.

## Upkeep

- **Update scope.** The table below owns document maintenance policy, including where an older document asks for routine updates. A specific document row takes precedence over the general README/usage row. Auto means update only the affected facts when its condition holds in the current task; being related to a change is not a condition. Explicit means the user's request includes revising that document or its subject; an implementation request alone does not authorize policy changes, translation or history maintenance. An authorized revision needs no separate permission for each affected file.
- Read only the relevant owning sections. Do not scan every document to prove that no update is needed. Keep current facts in short rows; unit history, test lists, measurements and verification evidence belong in commits and artifacts, without copying them into several documents. Unlisted documents require explicit instruction, except correcting usage instructions directly invalidated by the current change. Add no management document for routine bookkeeping.
- The update conditions, [Agent Rule](../AGENTS.md#agent-rule) on SPEC, and any rule that a unit records something in PLAN, STATUS or another of these documents, say when a document changes, not who edits it.

## Current documents

| Document | Owns | Update condition |
| --- | --- | --- |
| [SPEC](SPEC.md) → [spec/](spec/), [IMPL](IMPL.md) → [impl/](impl/), their chapters, appendices and schemas | Normative. Language rules / implementation contracts; IMPL never overrides SPEC; drafts are not authority. | Explicit specification or contract revision, and the SPEC changes that go ahead without asking ([Agent Rule](../AGENTS.md#agent-rule); [WORKFLOW](dev/WORKFLOW.md#documents)). Update affected authoritative definitions together. |
| [LIBRARY](LIBRARY.md) | Public declarations and guarantees, following SPEC (§4.9.1 naming pairs). | Auto when public declarations or guarantees change within the authorized scope. |
| [STATUS](STATUS.md) | Verified support boundaries, known defects and remaining limits. | Auto when a supported boundary or known limit changes. Edit its existing area row; no session records or test inventories. Never claim unverified support. |
| [UNSETTLED_CODE](UNSETTLED_CODE.md) | Problems of unrealistic code without harm, which are not fixed ([Agent Rule](../AGENTS.md#agent-rule)); one entry per cause, in neither PLAN nor STATUS. | Auto when a defect is recorded under Agent Rule, when harm or realistic code is found for an entry (it moves to PLAN), or when a change solves it (it leaves). |
| [SPECJ](SPECJ.md) | Translation. | Explicit translation; no automatic synchronization. Record the source revision when updated; use SPEC/IMPL for implementation decisions. |
| [GUIDE](GUIDE.md) | Non-normative explanation, in short; use SPEC/IMPL for implementation decisions. Section 11: how a person works with an AI agent through `kimi csp --Mcp`. | Auto with each revision of SPEC (DECISIONS Q188): the change that revises SPEC also brings what GUIDE says or shows of the rule to the new text and renews its source revision, in the same landing; where SPEC lands before its unit, GUIDE follows with the unit. Every form that changes is run. Section 11: auto with a change of these tools after which the person does or sees something else; what the agent sends stands in the tools themselves (`src/Kimi/Mcp`), what they do not do yet in STATUS. Other changes: explicit instruction. The compiler holds this text and gives it to AI agents (`src/Kimi/Csp/Guide.cs`), so a form in it that the language no longer has is a defect. |
| [AGENTS](../AGENTS.md), [WORKFLOW](dev/WORKFLOW.md), [STYLE](STYLE.md), [SETTLED](SETTLED.md), [terminology](SPECJ_TERMINOLOGY.md), [Library policy](../src/Kimi/Library/README.md), [DIAGNOSTIC_WORKFLOW](dev/DIAGNOSTIC_WORKFLOW.md) | Work policy, conventions, rejected language changes and authoring procedures. | Explicit revision of the relevant policy or document. Consult relevant SETTLED entries before design reviews; reopen only when a reason no longer holds. |
| [VERIFICATION](dev/VERIFICATION.md) | Commands, the details of AGENTS's verification table, measurements and evidence procedures. | Auto when changed tooling invalidates a documented procedure. Verification policy changes require explicit instruction. |
| [COMPILER_ARCHITECTURE](dev/COMPILER_ARCHITECTURE.md) | Phases, dependencies, components, structure limits, vocabularies, standing rules, temporary structures and the stage ledger. | Auto when an authorized change alters a recorded contract, responsibility or stage state. Policy, limits and exceptions retain their owner-approval rules. |
| [DIAGNOSTICS](dev/DIAGNOSTICS.md), [HOVER](dev/HOVER.md), [SHARED_OBJECT_RUNTIME](dev/SHARED_OBJECT_RUNTIME.md) | Their area's implementation contracts. | Auto when a documented contract changes; no implementation diary or unrelated audit. |
| [CODEMAP](dev/CODEMAP.md) | Navigation to owners, entry points and representative tests. | Auto only when an area's owner file, entry point or representative test changes; no entry for each new method or test. |
| [PLAN](dev/PLAN.md) | Current scope, order, completion conditions, next actions and open issues. Live holds are on the board (`artifacts/board/BOARD.md`, not in Git). | Auto when position, next actions or blockers change, including a new open issue. No per-unit progress, session timestamps or test counts. Deferred features belong in SPEC Appendix D. An open issue keeps its current facts, citing commits and DECISIONS for history; a closed one leaves PLAN for a line in PLAN_HISTORY naming its closing commit, and one judged unrealistic and without harm moves to UNSETTLED_CODE. |
| [DECISIONS](dev/DECISIONS.md) | Compiler decisions, reasons and rejected options; authoritative over planning/handoff files. Completed stages (R2b to R6) are in [decisions/](dev/decisions/) and take no new entries. | Auto for decisions required by AGENTS (Implementation Design); a superseded entry stays and names its replacement. No entry for ordinary progress. A fully superseded entry becomes a short line naming its replacement and the commit with its full text; review rounds, measurements and evidence paths stay in commits, not entry bodies. |
| [Open proposals](proposals/) | Proposals not yet closed. The [lifecycle](archive/INTEGRATED.md#proposal-lifecycle) states how one is created, integrated, frozen and closed. | Explicit instruction only. |
| [Plans being implemented](implementing/README.md) | Rules for `docs/implementing`; each plan's order, session, remaining work and blockers. Their units go before PLAN's items (DECISIONS Q42). | Auto for the progress at each landing or answer of the owner that changes it; the rules and the plans' text only on explicit instruction. |
| [Frozen work](frozen/) | Reports (Japanese) on units that the owner stopped: what they were to do, how they went, what is left. Nothing is built from them until the owner takes one up again. | Explicit instruction only. |
| Docs map (this page) | Where each document lives, what it owns, when it changes, its editor and whether it is frozen. | Auto when a document is added, moved or removed, or its kind changes (normative, frozen, its editor); everything else on this page only on explicit instruction. |
| [Examples](examples/) | Runnable programs used by tests (test inputs). | With the implementing unit, to which they belong. |
| [LICENSE.Full](LICENSE.Full.md) | Kimigayo's license and the third-party notices it carries. | Explicit instruction only. |
| README and usage instructions | Commands and operation of the documented component. | Auto only where this change invalidates a command, path or instruction. |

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

- Frozen text is never changed, typos included; corrections are recorded in INTEGRATED ([lifecycle](archive/INTEGRATED.md#proposal-lifecycle)).
- PLAN_HISTORY owns selected historical summaries and existing evidence references. Update condition: explicit history maintenance, besides the line a closed PLAN open issue leaves; no per-session entry. Preserve historical records and links during ordinary work.
