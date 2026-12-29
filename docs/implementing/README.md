# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. Closed: [Origin Brace Notation](<../archive/Changes/2026-11-29 Origin Brace Notation.md>) (W-700) and [Expected Types and Argument Temporaries](<../archive/Changes/2026-11-15 Expected Types and Argument Temporaries.md>) (W-712). By the owner's order of 2026-12-29 the eight plans of DECISIONS Q57 have begun (DECISIONS Q82): step 1 is here, steps 2 to 4 wait in [proposals](../proposals/). The branches of Q-1585, Q-1631 and Q-1633 are written in the old notation; the tool on the branch `tool/b-rel` converts each when its work goes on.

Updated: 2026-12-29 (W-720).

| Plan | Session | What is left |
| --- | --- | --- |
| [G170 PlanB](<2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) | Front | **Frozen** (DECISIONS Q83): its last unit, Q-1666 |
| [G172](<2026-10-20 G172 Associated Value Inference Plan.md>) | Middle | Q-1724, part 1, then the plan can close |
| [Unlabeled Exit](<2026-10-17 Unlabeled Exit from Do B.md>) | Front | U1 to U3 are done (Q-1746, W-720, DECISIONS R7-M782); the last check by somebody who did not work on it |
| [As Naming](<2026-10-20 As Naming Syntax and Implementation Plan.md>) | Front | Q-1747: S0 and S1 are done (W-718); S2 to S6, being built, land in one window; S7 |
| [Published Copy Verdicts](<2026-11-03 Published Copy Verdicts Plan.md>) | Middle, Back | U4 (W-719), U3 (Q-1749, W-720) and U0, the comparison of the new rule with today's answers, are done; Q-1748: U1, being built, and U2 |
| [At Operations](<2026-12-28 At Operations and Implementation Plan.md>) | Back | Step 1 is AT1, Q-1750; AT2 to AT5 are step 2, after Accessor Result Contracts |

## 1. G170 PlanB

**Frozen** by the owner on 2026-12-29 (DECISIONS Q83).

**Left:** Q-1666 (PLAN G3285, G3490, G3500), then the last check and measurement.

**Done:** Q-1612 with Q-1637 (W-672); Q-1609 and Q-1613 (W-678); Q-1476, the first commit of PLAN G3285 (W-685); the missing tests and the measuring tool (Q-1655, W-681), and the first check of every item.

## 2. G172 Associated Value Inference

The last check (2026-12-29, `artifacts/units/k-owner/w709/g172-last/check.md`) finds rows 30, 53 and 74 met, the chains of 4.4 with them, and three left.

**Left**

- **Q-1724, part 1** (Middle): a ring of about 8,000 definitions overflows the compiler's stack (row 58). Then its check, and the plan can close.

**Done**

- Q-1611 (W-682), Q-1655 (W-681, W-684), Q-1662 (W-687) and Q-1668 (W-688).
- Q-1670 (W-690, W-693, DECISIONS R7-M725, R7-M739); its remaining limits are PLAN G3554.
- Q-1694a (W-697), Q-1694b (W-699, DECISIONS R7-M752) and Q-1694c (W-710, DECISIONS R7-M769, R7-M770).
- Q-1717 (W-710, DECISIONS R7-M771, R7-M772), by the owner's order (DECISIONS Q61): a comparison needs no value that both sides name; its limits are PLAN G3554.
- Q-1724, part 2 (W-715, DECISIONS R7-M774, R7-M775): the false records and the internal error beside a limit (rows 78 and 81), and an omitted result Origin in every header; what is left of its limits is PLAN G3554, G3968, G3969, G3973.

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
