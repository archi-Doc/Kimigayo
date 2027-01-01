# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. Closed: [Origin Brace Notation](<../archive/Changes/2026-11-29 Origin Brace Notation.md>) (W-700), [Expected Types and Argument Temporaries](<../archive/Changes/2026-11-15 Expected Types and Argument Temporaries.md>) (W-712), [Unlabeled Exit from Do](<../archive/Changes/2026-10-17 Unlabeled Exit from Do B.md>) (W-720), [As Naming](<../archive/Changes/2026-10-20 As Naming Syntax and Implementation Plan.md>) (W-722), [G172 Associated Value Inference](<../archive/Changes/2026-10-20 G172 Associated Value Inference Plan.md>) (its last unit W-722), [Accessor Result Contracts](<../archive/Changes/2026-10-20 Accessor Result Contracts and Implementation Plan.md>) (its last unit W-733), [At Operations](<../archive/Changes/2026-12-28 At Operations and Implementation Plan.md>) (its last unit W-741), [Published Copy Verdicts](<../archive/Changes/2026-11-03 Published Copy Verdicts Plan.md>) (its last unit W-732), [Named Alias Declarations](<../archive/Changes/2026-10-16 Named Alias Declarations.md>) (W-765), [G170 PlanB](<../archive/Changes/2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) (its last unit W-767) and [Named Conditions](<../archive/Changes/2026-12-26 Named Conditions and Implementation Plan.md>) (W-776). By the owner's order of 2026-12-29 the eight plans of DECISIONS Q57 have begun (DECISIONS Q82): steps 1 to 3 are here, the others wait in [proposals](../proposals/). The branches of Q-1585, Q-1631 and Q-1633 are written in the old notation; the tool on the branch `tool/b-rel` converts each when its work goes on.

Updated: 2027-01-01 (W-784).

| Plan | Session | What is left |
| --- | --- | --- |
| [Origin Headers](<2026-12-31 Origin Headers and Input Names.md>) | Front | Ordered on 2026-12-31 (DECISIONS Q152). HO-A, the header on functions, requirements, constructors and accessors, HO-B, Function Types and anonymous functions, and HO-E, Q136 for Function Types, are in, and HO-C, the respelling, in part; then the rest of HO-C, the refusal of the old form (HO-D) and the check of every item (HO-F). HO-C never runs beside the units T1 to T3 of Introduction-Site |
| [Introduction-Site Requirements](<../proposals/2026-10-21 Introduction-Site Requirements and Implementation Plan.md>) | Front (S1: Back) | The last of the eight plans of DECISIONS Q82. Landing 1 (H1 and H2: a requirement may stand on its Type slot; library, milestones and documents in that form) is in, W-782. Left: S1, the short names of a list (Q-1925, W-784); T1 to T3, about 13,800 clauses of `tests/**` by a tool, behind HO-C of Origin Headers; R1, the refusal of a clause on a slot in the body (landing 2; PLAN G4332); the check of every item. |

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
