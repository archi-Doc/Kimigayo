# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. Closed: [Origin Brace Notation](<../archive/Changes/2026-11-29 Origin Brace Notation.md>) (W-700), [Expected Types and Argument Temporaries](<../archive/Changes/2026-11-15 Expected Types and Argument Temporaries.md>) (W-712), [Unlabeled Exit from Do](<../archive/Changes/2026-10-17 Unlabeled Exit from Do B.md>) (W-720) and [As Naming](<../archive/Changes/2026-10-20 As Naming Syntax and Implementation Plan.md>) (W-722). By the owner's order of 2026-12-29 the eight plans of DECISIONS Q57 have begun (DECISIONS Q82): step 1 is here, steps 2 to 4 wait in [proposals](../proposals/). The branches of Q-1585, Q-1631 and Q-1633 are written in the old notation; the tool on the branch `tool/b-rel` converts each when its work goes on.

Updated: 2026-12-29 (W-722).

| Plan | Session | What is left |
| --- | --- | --- |
| [G170 PlanB](<2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) | Front | Its last unit, Q-1666, by the owner's design of 2026-12-29 (DECISIONS Q95) |
| [G172](<2026-10-20 G172 Associated Value Inference Plan.md>) | Middle | Nothing is left to build; the last check, then the plan closes |
| [Published Copy Verdicts](<2026-11-03 Published Copy Verdicts Plan.md>) | Middle, Back | U4 (W-719), U3 (Q-1749, W-720) and U0, the comparison of the new rule with today's answers, are done; Q-1748: U1, being built, and U2 |
| [At Operations](<2026-12-28 At Operations and Implementation Plan.md>) | Back | AT1 is done (Q-1750, W-721, DECISIONS R7-M784); AT2 to AT5 are step 2, after Accessor Result Contracts |

## 1. G170 PlanB

Frozen on 2026-12-29 (DECISIONS Q83), and taken up again on the same day by the owner's own design (DECISIONS Q95).

**Left** (PLAN G3285, G3490, G3500, G3573; G2467 with the first step), in the design's order: Q-1759 and Q-1482, the double Semantics and the ground that a proof shares with its conditions; Q-1760, several Origin correspondences of one Type; Q-1761, one entrance for the readers of premises; Q-1666, the declaration's table and the switch to it; Q-1762, the last measurement and check.

**Done:** Q-1612 with Q-1637 (W-672); Q-1609 and Q-1613 (W-678); Q-1476, the first commit of PLAN G3285 (W-685); the missing tests and the measuring tool (Q-1655, W-681), and the first check of every item.

## 2. G172 Associated Value Inference

The last check (2026-12-29, `artifacts/units/k-owner/w709/g172-last/check.md`) finds rows 30, 53 and 74 met, the chains of 4.4 with them, and three left.

**Left**

- The check of the whole plan by a reader who built none of it; then it closes.

**Done**

- Q-1611 (W-682), Q-1655 (W-681, W-684), Q-1662 (W-687) and Q-1668 (W-688).
- Q-1670 (W-690, W-693, DECISIONS R7-M725, R7-M739); its remaining limits are PLAN G3554.
- Q-1694a (W-697), Q-1694b (W-699, DECISIONS R7-M752) and Q-1694c (W-710, DECISIONS R7-M769, R7-M770).
- Q-1717 (W-710, DECISIONS R7-M771, R7-M772), by the owner's order (DECISIONS Q61): a comparison needs no value that both sides name; its limits are PLAN G3554.
- Q-1724, part 1 (W-722, DECISIONS R7-M787, R7-M788): a ring of about 8,000 definitions overflowed the compiler's stack (row 58); what stays slow or loses a record in rings that nobody writes is UNSETTLED_CODE UC10 to UC17.
- Q-1724, part 2 (W-715, DECISIONS R7-M774, R7-M775): the false records and the internal error beside a limit (rows 78 and 81), and an omitted result Origin in every header; what is left of its limits is PLAN G3554, G3968, G3969, G3973.

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
