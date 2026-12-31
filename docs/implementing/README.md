# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. Closed: [Origin Brace Notation](<../archive/Changes/2026-11-29 Origin Brace Notation.md>) (W-700), [Expected Types and Argument Temporaries](<../archive/Changes/2026-11-15 Expected Types and Argument Temporaries.md>) (W-712), [Unlabeled Exit from Do](<../archive/Changes/2026-10-17 Unlabeled Exit from Do B.md>) (W-720), [As Naming](<../archive/Changes/2026-10-20 As Naming Syntax and Implementation Plan.md>) (W-722), [G172 Associated Value Inference](<../archive/Changes/2026-10-20 G172 Associated Value Inference Plan.md>) (its last unit W-722), [Accessor Result Contracts](<../archive/Changes/2026-10-20 Accessor Result Contracts and Implementation Plan.md>) (its last unit W-733), [At Operations](<../archive/Changes/2026-12-28 At Operations and Implementation Plan.md>) (its last unit W-741) and [Published Copy Verdicts](<../archive/Changes/2026-11-03 Published Copy Verdicts Plan.md>) (its last unit W-732). By the owner's order of 2026-12-29 the eight plans of DECISIONS Q57 have begun (DECISIONS Q82): steps 1 to 3 are here, the others wait in [proposals](../proposals/). The branches of Q-1585, Q-1631 and Q-1633 are written in the old notation; the tool on the branch `tool/b-rel` converts each when its work goes on.

Updated: 2026-12-31 (W-763).

| Plan | Session | What is left |
| --- | --- | --- |
| [G170 PlanB](<2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) | Front | Its last unit, Q-1666, is done by the owner's design of 2026-12-29 (DECISIONS Q95; W-751); left is Q-1762, the last measurement and check |
| [Named Alias](<2026-10-16 Named Alias Declarations.md>) | Front | Step 3, begun beside step 2, for no function that landing A changes is touched by it: landing A (Q-1787: syntax, declaration, lookup, SPEC) is done (W-748); landing B (Q-1788: Type targets) is done (W-754); the check of the whole plan is made (`artifacts/units/k-owner/plan-check/named-alias.md`, dev 3f3115072: 103 items, 94 done or settled otherwise, no harm); Q-1863 (W-764) closed the rest of the check: Hover shows an alias's completed target (NB8), the extension's grammar test has aliases of Types with an access word and inside a struct (NB9), a warm Bind over aliases of Types is tested to allocate nothing (NB10). The owner's answers DECISIONS Q107 to Q109 depart from its 2.7 |
| [Named Conditions](<2026-12-26 Named Conditions and Implementation Plan.md>) | Middle | Step 3, begun on 2026-12-30 (DECISIONS Q57, Q82), before the unit NB6 of Named Alias: the map of its units is made (Q-1800); U1 is done (Q-1804, W-737; `ObjectUpcastResult` is split with U4), U4a (Q-1805, `is` through value references) is done (W-746); U2 to U5 with SPEC (U7) landed, W-764 (DECISIONS R7-M861, R7-M872 to R7-M876); U8 is left. DECISIONS Q116 departs from its `CastTarget` |
| [Origin Headers](<2026-12-31 Origin Headers and Input Names.md>) | Front | Ordered on 2026-12-31 (DECISIONS Q152). HO-A, the header on functions, requirements, constructors and accessors, is being built; HO-B (Function Types and anonymous functions) waits for it and for Q-1472; then the respelling (HO-C), the refusal of the old form (HO-D), Q136 for Function Types (HO-E) and the check of every item (HO-F). HO-C never runs beside the units T1 to T3 of Introduction-Site |

## 1. G170 PlanB

Frozen on 2026-12-29 (DECISIONS Q83), and taken up again on the same day by the owner's own design (DECISIONS Q95).

**Left** (PLAN G3285): Q-1762, the last measurement and check.

**Done of it:** Q-1759, the owner's commit (W-725); Q-1765 (W-726); Q-1761, one entrance for the readers of premises, and Q-1767, a projection's Origin is that of its class's key (W-727); Q-1760, several Origin correspondences of one Type (a Contract's law that makes them is an Error; DECISIONS Q98, R7-M800), and Q-1766, a Contract that no Type can meet is an Error (DECISIONS Q70, R7-M803) (W-728); Q-1482, the double Semantics, and Q-1768, one form of Function Types (W-730); Q-1796, two identities that the switch meets on dev (W-739); Q-1774 and Q-1777, how a use and a declaration ask the premises, Q-1780, a body always has cases, and Q-1666, the declaration's table and the switch to it (W-751, DECISIONS R7-M849).

**Done before:** Q-1612 with Q-1637 (W-672); Q-1609 and Q-1613 (W-678); Q-1476, the first commit of PLAN G3285 (W-685); the missing tests and the measuring tool (Q-1655, W-681), and the first check of every item.

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
