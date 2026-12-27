# Plans being implemented

The plans in this folder are implemented before the items of [PLAN](../dev/PLAN.md). Their progress is recorded on this page only. Origin Brace Notation comes first (the owner, 2026-12-26 and 2026-12-27).

Updated: 2026-12-27 (W-699). None of the four plans is complete.

| Order | Plan | Session | What is left |
| --- | --- | --- | --- |
| 1 | [Origin Brace Notation](<2026-11-29 Origin Brace Notation.md>) | Front, with free seats of Middle and Back; the Coordinator writes the SPEC text | The last compiler repairs, the converted tests, one question to the owner, the landing |
| 2 | [G170 PlanB](<2026-10-20 G170 Premise Dependencies and Inference PlanB.md>) | Front | Q-1666, then the last check and measurement |
| 3 | [G172](<2026-10-20 G172 Associated Value Inference Plan.md>) | Front, Middle | Q-1694c, and one item that is met only in part |
| 4 | [Expected Types and Argument Temporaries](<2026-11-15 Expected Types and Argument Temporaries.md>) | Front | Q-1695, then the plan can close |

## 1. Origin Brace Notation

`during` and the `{name}` after a Type are replaced by the single form `ref{a}/T`. The plan has 50 units (its section 14.5). It started on 2026-12-26 (DECISIONS Q45), after two independent reviewers had accepted it. The compiler is built on branches of its own; the conversion tool never reaches dev.

**Left**

- **Compiler (N):** N8 (Origins in the results of closures), the rest of N10 (Origin slots on qualifiers), and N18, a unit added on the way (headers of specializations and overrides). Each is being repaired or reviewed.
- **Tests and examples (C):** C3 to C6, the second half of C7, and the texts that a person has to write. In the rehearsal of 2026-12-27, 2,591 of 69,554 converted tests failed; they are repaired by cause.
- **Tool (T):** T12, which converts the remaining branches, is in review.
- **Documents (S):** S9.
- **Question to the owner:** before the landing, the list of programs that dev accepts and the new version refuses.
- **Landing (D):** the rehearsal again on the final version (D1), then everything in one window (D2).

**Done**

- On dev: the part of N9 that closes the leak PLAN G3683 (Q-1691, W-694, DECISIONS R7-M743), and the first part of N10 (Q-1692, W-696, DECISIONS R7-M745).
- On the plan's branches: S1 to S8; N1 to N7, N9, N11 to N13 and N15 to N17 (N14 is part of N8); C1, C2 and the first half of C7; T1 to T11.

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
