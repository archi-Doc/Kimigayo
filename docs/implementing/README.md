# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. Since Origin Brace Notation landed (W-700), only the simplification of SPEC (DECISIONS Q48) is worked on; the plans 2 to 4 wait for it (the owner, 2026-12-28).

Updated: 2026-12-28 (W-700). None of the four plans is complete.

| Order | Plan | Session | What is left |
| --- | --- | --- | --- |
| 1 | [Origin Brace Notation](<2026-11-29 Origin Brace Notation.md>) | Front, Middle, Back and the Coordinator | OB-D3: a last check of every item by a reader who built none of it, then the plan can close |
| 2 | [G170 PlanB](<2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) | Front | Q-1666, then the last check and measurement |
| 3 | [G172](<2026-10-20 G172 Associated Value Inference Plan.md>) | Front, Middle | Q-1694c, and one item that is met only in part |
| 4 | [Expected Types and Argument Temporaries](<2026-11-15 Expected Types and Argument Temporaries.md>) | Front | Q-1695, then the plan can close |

## 1. Origin Brace Notation

`during` and the `{name}` after a Type are replaced by the single form `ref{a}/T`. The plan has 50 units (its section 14.5). It started on 2026-12-26 (DECISIONS Q45) and landed whole in W-700 (DECISIONS R7-M754): SPEC, compiler, library, tests, examples and the VS Code extension hold the new notation alone. The conversion tool stays on its branch, `tool/ob-day6`.

**Left (OB-D3)**

- **The check of every item** by a reader who built none of it, and the report to the owner. The plan closes with it.
- **The branches that wait:** Q-1585, Q-1589, Q-1631, Q-1633, Q-1666 and Q-1695 are written in the old notation. The tool converts each when its work goes on.
- **GUIDE and SPECJ** still show the old notation; they change when the owner orders it (AGENTS).

**Decided on the way**

- Programs that dev accepted and that end at a limit now, by three kinds: PLAN G3818, G3690, and G3687 with G3814 (the owner, O-1301). The simplification of SPEC takes most of these forms away.
- Where SPEC and the compiler depart from the plan's text: `artifacts/units/ob/departures.md`.

## 2. G170 PlanB

**Left**

- **PLAN G3285, Q-1666:** its second commit, together with the third and the fourth. It is built; its review asks for two repairs. It lands after Q-1589.
- **The end:** the last check of every item, and the last measurement.

**Done**

- Q-1612 and the leak repair Q-1637, which it needed first (W-672); Q-1609 and Q-1613 (W-678).
- PLAN G3285: the first commit (Q-1476, W-685). The fifth is not needed: the rule of the second covers it.
- The missing tests and the measuring tool (Q-1655, W-681), and the first check of every item.

## 3. G172 Associated Value Inference

85 of the 86 items are met. Item 4.4, that a chain does not grow the stack, is met except for a chain whose every link gives its value only below a projection of another shape (PLAN G3780).

**Left**

- **Q-1694c**, not designed yet: surplus records in a circle that is still undecided (PLAN G3725), and a surplus `CyclicBinding_Kd` where a requirement's argument is decided by its own conformance (PLAN G3719).

**Done**

- Q-1611 (W-682), Q-1655 (W-681, W-684), Q-1662 (W-687) and Q-1668 (W-688).
- Q-1670 (W-690, W-693, DECISIONS R7-M725, R7-M739); its remaining limits are PLAN G3554.
- Q-1694a (W-697) and Q-1694b (W-699, DECISIONS R7-M752).

## 4. Expected Types and Argument Temporaries

**Left**

- **Q-1695 (PLAN G3702):** at an `objref/U` argument, a branch without a source of known Type, and a call whose Type only the branches decide. It is built, but the whole test run showed that it refuses a valid program. The cause is known; the repair waits behind Origin Brace Notation. The plan closes after it.

**Done**

- Principles A and B and the SPEC text (DECISIONS BU-224, BU-244, BU-252 to BU-254).
- Q-1602, Q-1603 and Q-1604 (W-687); ranges such as `w..10` through a branch (O-1256 (A), W-689); Q-1673 (W-690, DECISIONS R7-M733 to R7-M735); Q-1684 (W-693, DECISIONS R7-M737); Q-1693 (W-695, DECISIONS R7-M746).
- The check of every item; what it found last is Q-1695.

## Rules

1. A plan moves here only on the owner's instruction. The decisions that it needs, and the instruction to change SPEC, are given before the move.
2. This page is updated at each landing. The text of a plan is not changed.
3. Another problem found on the way goes to PLAN. The scope of a plan does not grow.
4. A plan is complete when somebody who did not work on it has checked every item and the result has been reported to the owner. The plan then moves to `docs/archive/Changes`, gets its entry in [INTEGRATED](../archive/INTEGRATED.md), and leaves this page.
