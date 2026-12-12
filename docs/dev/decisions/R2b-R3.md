# DECISIONS: R2b and R3 (completed stage)

It is part of DECISIONS, with the same authority. This completed stage takes no new entries; an amendment or
superseding line naming one of its entries is appended here, under that entry. The index of where each entry lives
is in [DECISIONS](../DECISIONS.md).

## R2b (2026-10-11)

- **R2b-D1** `BoundType` stays the Type representation until R7; `TyCtxt` owns interning and `Subst` converts.
- **R2b-D2** The HIR publisher runs lazily, at most once per Binding pass. R7 writes the columns inline and deletes it. Refined by BU-81: eager at the end of each Final pass.
  - Superseded in part by R7-M7: the HIR publisher walk stays a lasting component; R7 writes no column inline.
- **R2b-D3** The declaration-table views (`ImplTable`, `VTableDef`, `UniversalRelations`, `EffectBoundTable`,
  `AvailableBounds`) are built by their first reader (R4, R5).
  - Superseded for `EffectBoundTable` by R7-M164: the `EffectBounds` DeclQuery kind's output, not a view built by its first reader.
- **R2b-D5** `BoundMatch` and `BoundClosure` keep their names (the plan's PatternPlan and ClosureDef) until R6.
  - Amended: until R7 (the owner, 2026-11-06, verbatim 「R7 に送る」; H15, R5-M194).
- **R2b-D7** `HirAdjust` = `HirAcquire` + `HirAdaptation`: `@move` and `@copy` are operand Adjusts, `@ref`, `@uniq` and
  `@raw` are `Op = Borrow`, `@follow` is `Deref`, and numeric conversions are `Op = Convert`.
- **R2b-D9** The HIR snapshot is a separate `.hir.txt` per case (`KIMI_SEMANTIC_HIR=1`).
- D4, D6, D8, D10 and D11 set R2b's budget, published views and unit order; their results are in the stage ledger at 4fb6fcdb1
  and PLAN_HISTORY.

## R3 (2026-10-11; R3-9 and R3-10 by the owner)

- **R3-1** MIR records (construction `Unsupported_Kd`, validator `InternalInvariant_Kd`) are published only under the
  `mir` pipeline, in the ControlFlow partition. Superseded by R5-M156 (R6-gen G2): they publish on every pipeline, still in the
  ControlFlow partition.
- **R3-2** The R3-exit `-Pipeline mir` Session is a measurement; the gate is the plan's R3 gate.
- **R3-3** Tests read analysis and generation through the `Compilation` entry points. `TryPrepare(out var module)` reads
  wait for R5, and `Ownership.Bodies` and control-flow structure reads for the R4 dump goldens, under ratchets.
  - Amended by R5-M161 (G5): the `TryPrepare(out var module)` reads are deleted; no test reads `Compilation.Emission`.
- **R3-4** R3 budget: superseded by Q5 (2026-10-16); full text: 4fb6fcdb1.
- **R3-5** A built-in form without an intrinsic row gets an interim row mapping it to an existing compiler function or
  legacy helper, each with its R8 disposition.
- **R3-6** `MirDefKey` is keyed by `BindingSymbol` until R7's declaration table. Superseded in part by R7-M138 (the owner's
  O-558 (c); R7-V3 retired): "until R7's declaration table" is dropped; the key stays `BindingSymbol`.
- **R3-7** `Problem(Code, SourceRef Subject)` stays minimal until R6.
- **R3-8** Default expansion stops at 65,536 MIR statements per expanded body with the Resource code
  `DefaultExpansionLimit_Kd` (IMPL §21.3.2, plan §16-10). Amended by R4-M176 (PLAN G427 U2): one body budget for default and defer
  copies, `ExpansionLimit_Kd`.
- **R3-9** (owner) An Array's or Dictionary's `capacity` is the temporary `IntrinsicId.Capacity`
  (`Call(Intrinsic(Capacity), [&handle])`). R5 reads the field under the current layout rules; R8 removes it with the
  representation structs. Rejected: deferring to R5 (the same choice later, plus an R3 gate exception); pulling R8's
  representation structs forward.
- **R3-10** (owner) An owning interpolation uses the temporary intrinsics `FormatBuffer` (named `FormatCapacity` until
  U16), `FormatHint` and `FormatFinish`. `FormatBuffer` creates the private buffer, where R5 chooses stack or heap;
  `FormatFinish` consumes the adapter. The estimates take the literal byte count and a TypeToken of the values' Types and
  are computed per instance in R5; the failure check reads each write's own Result. Rejected: internal library
  declarations with three more `CompilerFunctionKind` members (grows the vocabulary R8 shrinks); deferring with an R3
  gate exception. R8 removes all three; with R3-9 the `IntrinsicId` limit returns from 34 to 30.
  - `FormatHint` is renamed `FormatSegment`, which carries the segment's literal text beside the estimates that "take the literal byte
    count and a TypeToken of the values' Types", and a literal segment is no write, so "the failure check reads each write's own Result"
    holds for value writes: R5-M133.
  - Amended by R8-M44 (R8-W2 c2b): "R8 removes all three" is done. `FormatHint`/`FormatSegment` went at R8-W2 c2b, after
    `FormatBuffer` (c3b) and `FormatFinish` (c3a; R8-M24's amendments).
