# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. [Origin Brace Notation](<../archive/Changes/2026-11-29 Origin Brace Notation.md>) landed with W-700 and is closed. The simplification of SPEC (DECISIONS Q48, Q49, Q51) is complete with W-708, so the three plans go on (DECISIONS Q56), with two lines of repair beside them in each session until the three have landed, then one (DECISIONS Q62); until then their runs go first on the machine (DECISIONS Q63). Their branches (Q-1666, Q-1694c, Q-1695), and those of Q-1585, Q-1589, Q-1631 and Q-1633, are written in the old notation; the tool on the branch `tool/b-rel` converts each when its work goes on.

Updated: 2026-12-28 (W-708). None of the three plans is complete.

| Order | Plan | Session | What is left |
| --- | --- | --- | --- |
| 1 | [G170 PlanB](<2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) | Front | Q-1666, then the last check and measurement |
| 2 | [G172](<2026-10-20 G172 Associated Value Inference Plan.md>) | Front, Middle | Q-1694c, one item that is met only in part, and Q-1717 |
| 3 | [Expected Types and Argument Temporaries](<2026-11-15 Expected Types and Argument Temporaries.md>) | Back | Q-1722, then the plan can close |

## 1. G170 PlanB

**Left**

- **PLAN G3285, Q-1666:** its second commit, together with the third and the fourth. It is built. Its third review refused it on 2026-12-28 for one cause: a premise read through a projection is filed under one of its two names, so VALID programs that dev accepts were refused. The owner lets the repair go on (O-1319, 2026-12-28, verbatim 「O-1319 進めて」); then the same reader, the join with dev, the whole suite.
- **The end:** the last check of every item, and the last measurement.

**Done**

- Q-1612 and the leak repair Q-1637, which it needed first (W-672); Q-1609 and Q-1613 (W-678).
- PLAN G3285: the first commit (Q-1476, W-685). The fifth is not needed: the rule of the second covers it.
- The missing tests and the measuring tool (Q-1655, W-681), and the first check of every item.

## 2. G172 Associated Value Inference

85 of the 86 items are met. Item 4.4, that a chain does not grow the stack, is met except for a chain whose every link gives its value only below a projection of another shape (PLAN G3780).

**Left**

- **Q-1694c**, being built: surplus records in a circle that is still undecided (PLAN G3725), a surplus `CyclicBinding_Kd` where a requirement's argument is decided by its own conformance (PLAN G3719), and, as a commit of its own, the chain of item 4.4 (PLAN G3780).
- **Q-1717**, begun on 2026-12-28 by the owner's order (DECISIONS Q61): a comparison with itself needs no value, so 138 VALID programs that end in a limit today are accepted (PLAN G3554 (b) and (d)). It follows Q-1694c's commits.

**Done**

- Q-1611 (W-682), Q-1655 (W-681, W-684), Q-1662 (W-687) and Q-1668 (W-688).
- Q-1670 (W-690, W-693, DECISIONS R7-M725, R7-M739); its remaining limits are PLAN G3554.
- Q-1694a (W-697) and Q-1694b (W-699, DECISIONS R7-M752).

## 3. Expected Types and Argument Temporaries

**Left**

- **Q-1722** (Back), found by the check of 2026-12-29 (`artifacts/units/k-owner/w709/et-last/check.md`): a selection with a waiting call at a Type that the call infers from a reference (PLAN G3925, G3948); at written and declared Types the check found no difference left. Then its check, and the plan can close.

**Done**

- Principles A and B and the SPEC text (DECISIONS BU-224, BU-244, BU-252 to BU-254).
- Q-1602, Q-1603 and Q-1604 (W-687); ranges such as `w..10` through a branch (O-1256 (A), W-689); Q-1673 (W-690, DECISIONS R7-M733 to R7-M735); Q-1684 (W-693, DECISIONS R7-M737); Q-1693 (W-695, DECISIONS R7-M746).
- The check of every item; what it found last was Q-1695 (W-709, DECISIONS R7-M748). Its limits are PLAN G3925 to G3929.

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
