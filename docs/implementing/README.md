# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. [Origin Brace Notation](<../archive/Changes/2026-11-29 Origin Brace Notation.md>) landed with W-700 and is closed. The simplification of SPEC (DECISIONS Q48, Q49, Q51) is complete with W-708, so the three plans go on (DECISIONS Q56), with two lines of repair beside them in each session until the three have landed, then one (DECISIONS Q62); until then their runs go first on the machine (DECISIONS Q63). Their branches (Q-1666, Q-1694c, Q-1695), and those of Q-1585, Q-1589, Q-1631 and Q-1633, are written in the old notation; the tool on the branch `tool/b-rel` converts each when its work goes on.

Updated: 2026-12-29 (W-712). None of the three plans is complete.

| Order | Plan | Session | What is left |
| --- | --- | --- | --- |
| 1 | [G170 PlanB](<2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) | Front | Q-1666 (held, the owner is asked), then the last check and measurement |
| 2 | [G172](<2026-10-20 G172 Associated Value Inference Plan.md>) | Front, Middle | Q-1724, then the plan can close |
| 3 | [Expected Types and Argument Temporaries](<2026-11-15 Expected Types and Argument Temporaries.md>) | Back | A small check of Q-1722 (W-712), then the plan can close |

## 1. G170 PlanB

**Left**

- **PLAN G3285, Q-1666:** its second commit, together with the third and the fourth. It is built and joined with W-708. The fault of its third refusal (a premise read through a projection was filed under one of its two names) is mended, by the owner's O-1319. Its fourth review refused it on 2026-12-29: a declaration under a premise that no Type can meet, because a Contract's own statements make `Self` a Type without that Contract, is accepted (`artifacts/units/f-repairs/g170c2/rv7.md`; no leak). It is held; the owner is asked (`morning.md` beside it).
- **The end:** the last check of every item, and the last measurement.

**Done**

- Q-1612 and the leak repair Q-1637, which it needed first (W-672); Q-1609 and Q-1613 (W-678).
- PLAN G3285: the first commit (Q-1476, W-685). The fifth is not needed: the rule of the second covers it.
- The missing tests and the measuring tool (Q-1655, W-681), and the first check of every item.

## 2. G172 Associated Value Inference

The last check (2026-12-29, `artifacts/units/k-owner/w709/g172-last/check.md`) finds rows 30, 53 and 74 met, the chains of 4.4 with them, and three left.

**Left**

- **Q-1724** (Middle): a ring of about 8,000 definitions overflows the compiler's stack (row 58); some VALID programs whose value stays undecided get a Language record or an internal error beside the limit or in its place (row 78; PLAN G3554 (d), G3939, G3940, G3946); one record does not name the value that failed (row 81; PLAN G3941). Then its check, and the plan can close.

**Done**

- Q-1611 (W-682), Q-1655 (W-681, W-684), Q-1662 (W-687) and Q-1668 (W-688).
- Q-1670 (W-690, W-693, DECISIONS R7-M725, R7-M739); its remaining limits are PLAN G3554.
- Q-1694a (W-697), Q-1694b (W-699, DECISIONS R7-M752) and Q-1694c (W-710, DECISIONS R7-M769, R7-M770).
- Q-1717 (W-710, DECISIONS R7-M771, R7-M772), by the owner's order (DECISIONS Q61): a comparison needs no value that both sides name; its limits are PLAN G3554 and G3939 to G3946.

## 3. Expected Types and Argument Temporaries

**Left**

- A small check of Q-1722, then the plan can close.

**Done**

- Principles A and B and the SPEC text (DECISIONS BU-224, BU-244, BU-252 to BU-254).
- Q-1602, Q-1603 and Q-1604 (W-687); ranges such as `w..10` through a branch (O-1256 (A), W-689); Q-1673 (W-690, DECISIONS R7-M733 to R7-M735); Q-1684 (W-693, DECISIONS R7-M737); Q-1693 (W-695, DECISIONS R7-M746).
- The check of every item; what it found last was Q-1695 (W-709, DECISIONS R7-M748). Its limits are PLAN G3926, G3927 and G3952 to G3955; Q-1721 (W-711) closed two.
- **Q-1722** (W-712, DECISIONS R7-M748, BU-104), found by the check of 2026-12-29 (`artifacts/units/k-owner/w709/et-last/check.md`): a selection with a waiting call at a Type that the call infers from a reference. Left, both "later" by the owner's rules of that night: whole literals alone at a slot (PLAN G3958) and one closure beside a borrow in a Tuple payload (G3961).

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
