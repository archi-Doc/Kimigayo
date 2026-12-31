# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. Closed: [Origin Brace Notation](<../archive/Changes/2026-11-29 Origin Brace Notation.md>) (W-700), [Expected Types and Argument Temporaries](<../archive/Changes/2026-11-15 Expected Types and Argument Temporaries.md>) (W-712), [Unlabeled Exit from Do](<../archive/Changes/2026-10-17 Unlabeled Exit from Do B.md>) (W-720), [As Naming](<../archive/Changes/2026-10-20 As Naming Syntax and Implementation Plan.md>) (W-722), [G172 Associated Value Inference](<../archive/Changes/2026-10-20 G172 Associated Value Inference Plan.md>) (its last unit W-722), [Accessor Result Contracts](<../archive/Changes/2026-10-20 Accessor Result Contracts and Implementation Plan.md>) (its last unit W-733), [At Operations](<../archive/Changes/2026-12-28 At Operations and Implementation Plan.md>) (its last unit W-741), [Published Copy Verdicts](<../archive/Changes/2026-11-03 Published Copy Verdicts Plan.md>) (its last unit W-732), [Named Alias Declarations](<../archive/Changes/2026-10-16 Named Alias Declarations.md>) (W-765) and [G170 PlanB](<../archive/Changes/2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) (its last unit W-767). By the owner's order of 2026-12-29 the eight plans of DECISIONS Q57 have begun (DECISIONS Q82): steps 1 to 3 are here, the others wait in [proposals](../proposals/). The branches of Q-1585, Q-1631 and Q-1633 are written in the old notation; the tool on the branch `tool/b-rel` converts each when its work goes on.

Updated: 2027-01-01 (W-776).

| Plan | Session | What is left |
| --- | --- | --- |
| [Named Conditions](<2026-12-26 Named Conditions and Implementation Plan.md>) | Middle | Step 3, begun on 2026-12-30 (DECISIONS Q57, Q82), before the unit NB6 of Named Alias: the map of its units is made (Q-1800); U1 is done (Q-1804, W-737; `ObjectUpcastResult` is split with U4), U4a (Q-1805, `is` through value references) is done (W-746); U2 to U5 with SPEC (U7) landed, W-764 (DECISIONS R7-M861, R7-M872 to R7-M876); U8 is left. DECISIONS Q116 departs from its `CastTarget` |
| [Origin Headers](<2026-12-31 Origin Headers and Input Names.md>) | Front | Ordered on 2026-12-31 (DECISIONS Q152). HO-A, the header on functions, requirements, constructors and accessors, and HO-B, Function Types and anonymous functions, are in; then the respelling (HO-C), the refusal of the old form (HO-D), Q136 for Function Types (HO-E) and the check of every item (HO-F). HO-C never runs beside the units T1 to T3 of Introduction-Site |

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
