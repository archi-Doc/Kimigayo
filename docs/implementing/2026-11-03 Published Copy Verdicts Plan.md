# Published Copy Verdicts Plan (R6-check Q8-3b)

Status: 一部取り込み (open): a working plan for the compiler. No section maps to SPEC or IMPL and no text is frozen. Nothing of it is built; adoption
establishes no support. Revised on 2026-12-28 ([Revision](#revision-2026-12-28)).
Request: 2026-11-03, the owner on Q8-3's cost, verbatim 「Binding の判定結果を公開して、検証器はそれを読むだけにする」, then 「R9後でもいい？そしたら、draft/Proposalに計画書を書いて、今後の予定としてください。」.
2026-12-28, the owner on joining the paper "Published Copy Verdicts とコンパイラーの簡素化" (2026-12-27, written against 15a16105ca) with this plan, verbatim
「推奨の通り（「項目ごとの判断」の通り）追記して、統合した計画書としてください。」.
Owner of the plan: the Front session (Syntax and Binding; DECISIONS R7-M2). PLAN G406, G2181, G3880 (G3880 lands with this revision).
Source: dev 3cc74f1d33 (W-705). Paths are below `src/Kimi/Compiler/`. Evidence: `artifacts/units/k-owner/copyfacts/` (2026-12-28: the page, the programs, the
probe, the review), `artifacts/verify/r6check-q8-3b/` (2026-11-03).

## 0. 要約（日本語）

- MIR の検証器と解析は、「この型は、この定義の前提で Copy か」を `TyCtxt.CopyFacts` に尋ねる。答えは、定義ごと、型ごとに、最初の問いで証明している。
  オーナーの判断は「Binding の判定結果を公開して、検証器はそれを読むだけにする」。
- ほとんどの問いは、証明しなくても型だけで決まる。**形**（`ref/T`、`i32`、`Array<T>` など）、**宣言**（条件のない `Self is Copy` など）、
  **部品**（Tuple、固定長配列、クロージャー、`Option<T>` など）を、証明器と同じ一つの決まりから読む。
- 残るのは、定義の前提だけが決める**葉**（`T` や `C.Item` など）と、部品だけでは Copy と言えない組み立て型である（前提が `(T, i32) is Copy` と直接言うことがある）。
  Binding は、コピーする場所についてだけ、その答えを定義ごとの行として公開する。
  MIR の組み立てと検証器はその行だけを読み、行がなければ内部エラーとする。証明器には戻らない。ライブラリの行は、ライブラリを凍結するときに一度だけ作る。
- 解析（借用、効果、破棄）は、コピーしない型についても尋ねる。効果の解析が尋ねる型は、呼び先の効果から組み立てたもので、呼び出し側のどこにも書かれていない。
  そのため解析には、行の代わりに Binding に尋ねる、名前の付いた入口を一つ残す。この一点はオーナーが了承した（2026-12-28、DECISIONS Q60、§4.4）。
- コード生成の問いは公開せず、なくす。答えを書き込んだ語を、生成されたコードが読まないためである。特殊化の全件列挙を一度の走査にする小さな単位を、独立に行う。
- 副次的に、拒否された属性のそばで出る余計な内部エラー（PLAN G2181）がなくなる。
- 着手は、SPEC の簡略化と `docs/implementing` の三つの計画の後。単位は U0 から U4 の五つ（§5）。

## 1. Position

- **The rule in force** (DECISIONS BU-88 and its amendments): `Checker.Operand` (`Mir/MirValidator.Rvalues.cs`) reports `MirViolation.Operation` for a `Copy`
  operand whose Type is not Copy under the premises of the body's definition. The operands of a case site (`caseSites`) are exempt.
- **The answer** is `TyCtxt.Copies(definition).Copy(type)` (`Binding/TyCtxt.Effects.cs`): whether `Binding.ProveCopy` answers Proven under
  `EffectPremises(definition)`. `CopyFacts` proves each Type at its first question and keeps a bool. It is a TyCtxt view, one per definition, which an edit
  clears (`ResetViews`); so every new compilation proves again, for the library's definitions too.
- **Nine places read it**; the plan of 2026-11-03 named four readers.

| Reader | Its question |
| --- | --- |
| `Mir/MirValidator.cs`, `Mir/MirValidator.Rvalues.cs` (one reader, two places) | the Type of each `Copy` operand |
| `Mir/Build/MirBuilder.Opaque.Uses.cs` (`Secures`) | the Type of a kept part's Place |
| `Mir/Analysis/MirBorrows.Checks.cs` (`CountsShared`) | the whole Type of a Place on an access path, in the Semantics case at hand (`cases.KnownTypeOf`) |
| `Mir/Analysis/MirBorrows.Reaching.cs` (`IsExclusive`), `Mir/Analysis/MirBorrows.Deliveries.cs` (`Runs`) | an abstract part (`OriginPlace.Hidden`), its whole Type in the case at hand |
| `Mir/Analysis/MirEffects.Solve.cs` (`AddAtom`) | an abstract Type that a destruction meets, composed from the effects of the callees too |
| `Mir/MirContracts.Formed.cs`, `Mir/MirTypes.Destruction.cs` | an abstract part that a destruction meets through the stored parts |
| `Backend/Codegen/ModuleCodegen.Objects.cs` | the Type of an object's payload, under no premise |

- **No reader asks more than "proven or not".** None tells Refuted, Unknown and Error apart, and none makes a record from the answer.

## 2. Required meaning

- SPEC §3.5.2 gives the Copy table, §8.7.2 and §16.3.3 its use in destruction. Binding is the one judge of Copy and of TransferRequired (DECISIONS BU-84).
- **The builder and the validator prove nothing.** They read what Binding owns. An absent fact is the producer's broken contract: no way back to the prover, no
  default answer, no "absent means Copy".
- The plan changes no accepted program, no generated behavior and no public API, and only the records that §4.5 names, in refused programs.
  It needs no SPEC or IMPL revision: the layout of the runtime metadata is implementation-defined (IMPL §21.1).
- **The validator stays independent of what it checks.** That the MIR says `Copy` is no evidence. The validator takes the operand's Type from the body's own
  tables and asks Binding's fact for it. The exemption of the case sites is unchanged.

## 3. Evidence

### 3.1. The milestones (2026-12-28, dev c7b226b367, check path)

The 44 milestones and Hello in one process, the fourth pass. A question is counted once per definition, Type and kind of reader (the validator, all others).

| Decided by | Validator, library bodies | Validator, programs | Builder and analyses |
| --- | --- | --- | --- |
| form, declaration or parts | 1,332 | 435 | 3 (`Secures`) |
| a leaf | 145 | 6 | 25, all abstract Types of programs |

- Today's proofs took 16.7 to 25 ms of the 600 to 720 ms of Bind and MIR, about 3 % (other work ran on the machine, and the compiled code was not at its final level: use the shares, not the times). Of 1,938
  proofs 1,674 are decided by form (6.0 ms); the other 264 took 14.7 to 20 ms, and the library's 217 among them 98 % of that.
- Each new compilation validates the library bodies that its program demands, and the first question of a definition closes its premises again: about 100 µs, where the
  same question asked a second time takes about 10 µs. The library pass had already answered 208 of these 217 questions under the same premises.
- **The rows of §4.2** are few: 73 in the library and 6 in the 45 programs together, all for leaves. The library's take about 5 ms inside the library pass, once for each
  process, since the solver still keeps the premises it closed; made after the pass they take about 17 ms. The programs' take 0.3 ms.
- **Finding their sources** by a second walk over all nodes, as the probe did, takes 18 to 29 ms for the library, once and cold, and 3.6 ms for the 45 programs. §4.2 needs no such walk.
- Rows for every leaf of every Type that a definition names, copied or not, would be 6,516 in the 45 programs and take 55 to 61 ms: more than today's proofs. Rows are made for copies alone.
- The object payload's word is asked only when code is generated, which this run does not do. No generated code reads it (the comment at the call says so).
- Beside Copy: Owned (`TyCtxt.Carries`) 683 questions, 29 distinct, 2.1 to 4.0 ms; Sealed 138, all decided by form, 0.15 ms; Transferable 2, 0.05 ms.
- Specializations: reading the list of 1,182 bodies takes 1.6 ms. For N specializations of one function three walks grow with N²:

| N | The list read by the effect analysis (§4.7) | The duplicate check at registration | The search for the original | All of Bind and MIR |
| --- | --- | --- | --- | --- |
| 500 | 14.2 ms | 7.4 ms | 2.6 ms | 92 ms |
| 2,000 | 51.8 ms | 21.3 ms | 40.4 ms | 364 ms |

  The library has seven `specialize func`, at most three of one function; the milestones have four.

### 3.2. The rule of §4.1 against today's proof

A probe asked both for every question, on 2,892 programs drawn from the units' lists and converted to today's notation (1,184 accepted, the others refused by some record), on the
milestones and Hello, on 74 programs for the hard cases (`copyfacts/fail`, and 6 in the old notation), and on 8,607 programs of the test classes. It publishes by all sources of §4.2; the 2,892 and the 3,511 were run before a compound assignment's and a selection's were added, which can only add rows.

| Programs | Questions of the builder and the validator | Without a row | Other answer than the proof |
| --- | --- | --- | --- |
| the 2,892 | 119,610, of them 9,798 for a leaf, 5 for a composed Type itself (all no) | 0 | 1: `g2245/o822/review2/p/k-holder-x`, refused; a Closure that captures an instance whose formation failed (the rule: yes, by its declaration; the proof: Unknown) |
| the milestones and Hello | 1,921, of them 151 for a leaf | 0 | 0 |
| the hard cases | 256, of them 76 for a leaf, 19 for a composed Type itself (all yes) | 1: `q1707/rv/p2/badT-two-copy2-n`, refused (a Place's Type and its node's differ under a Type identity whose premise failed; §4.2, the first source) | 9 programs of PLAN G2181 (§4.5): the rule says yes, the proof Error |
| the test classes | 94,253, of them 13,851 for a leaf, 3 for a composed Type itself (all no) | 0 | 0 |

- **The records**, with the rule in place of the proof, on 3,511 of these programs: those of the nine programs of G2181 lose their false `InternalInvariant_Kd`; no other record changes.
- **Gaps that this comparison found**: the rule by parts alone answers `cl9`, `d1` to `d3`, `d8` to `d10` and the `e` programs of §4.1 wrongly; the nodes that Copy do not show an integer literal's Pattern (`d5`, `d6`, `d7`) nor an
  omitted default (`c25`, `c27`, `c28`), and nothing notes a selection's position that a call gives (`values[conv<I>(i)]`, tests). dev accepts all of these. With these sources, and a composed Type asked where its parts do not say yes, the answers agree.
- **What the probe does not show**: it does not read whether a `Self is Copy` failed, it answers for the kinds that §4.1 lets throw, and it maps no initializer to its constructors (§4.2). U0 closes these three.
- The analyses asked 3,523 questions in the 2,892 programs.

### 3.3. 2026-11-03 (945ff363c, 77 programs; historical)

31,238 distinct questions (definition, Type), 31,226 of them the validator's; 10,681 of the 11,155 that no decision of Binding covered were decided by the outer form.
The check's cost was then +4 % warm and +22 % of the validation alone. These figures compare the trees before and after the rule and predict no gain on today's compiler.

## 4. Design

### 4.1. One rule, and what it asks the definition

One function of Binding says how the Copy of a Type is decided. The prover shares its form and its split into parts (`TryLeafCapability` and the structural case, `Binding/Binding.Capabilities.cs`) and keeps the
judgment of a clause and of an instance, with their causes. The readers after Binding read the function alone; no second table exists.

| Answer | Types |
| --- | --- |
| **Yes** or **no**, by form | those that the Copy rows of `TryLeafCapability` decide: primitives, Slice, Function Item, every Type of kind `Semantics`, Array, Dictionary, common Function, FixedBuffer, WriteWindow, Utf8Writer |
| **Yes** or **no**, by declaration | a struct or enum: yes where a valid `Self is Copy` has no condition, no where it declares no Copy or only failed ones (`copyByType`, the column that keeps a container's Copy declarations and is frozen with the library) |
| **Its parts**, and itself where they do not say yes | a Tuple, a fixed array, a Closure (its captures); an instance with one valid conditional declaration whose conditions all say `X is Copy` of its own Type parameters (its arguments for these X; a pair slot, or a parameter of an enclosing declaration, makes it a leaf), as `Option`, `Result` and `Loan`, the library's only conditional ones |
| **A leaf** | an abstract Type and a pair layer (`BoundType.IsAbstract`); an instance of any other conditional declaration |

- **A composed Type.** Where each part is Copy, it is Copy (SPEC §3.5.2). Where one is not, a premise on the Type itself can still say so, and only the definition knows it: the Type, if it has an abstract part, is then asked like
  a leaf (§4.2, §4.4). dev accepts a program for each way to such a premise (`copyfacts/fail/`):

  | Way | Premise | Programs |
  | --- | --- | --- |
  | an identity: `U is (T, i32)`, `U is Copy` | `(T, i32) is Copy`, nothing about `T` | `cl9` |
  | an override inherits its original's premises at the base's arguments (SPEC §6.4.2): `struct Derived<U> : Base<(U, i32)>` under `T is Copy` | `(U, i32) is Copy` | `d1`; `d2`, `d3`, `d8` (`Option<U>`, the program's own `P<U>`, `[2 of U]`); `d9` (a conditional block); `d10` (`T.Item is Copy` at `K<U>`) |
  | a Contract's clause on its own parameter: `T is Keeper<(V, i32)>`, and in `Keeper<K>`: `K is Copy` | `(V, i32) is Copy` | `e1`; `e9` (`K.Item is Copy`); `e10`, `e11`, `e13`, `e15`, `e18` |

  **The rule reads no premise and names no way.** A list of the ways, or a flag for them, would be a second copy of what the prover supplies; each draft that had one missed a program.
- "Its parts" and "a leaf" are no verdicts and never become `Unknown`; a leaf's answer is the definition's (§4.2, §4.4). A kind that has no value in MIR (`Open`, `OpenSlot`,
  `RestedProjection`) throws; the publishing step answers no for it, since an operand of a refused program may hold one. `Range` has no part: yes, as today.
- Judgments and diagnostics go on asking `ProveCopy`, which keeps all four answers. The rule gives it the same first step as today.
- No flag is added to `BoundType`. A flag would grow every Type and needs a measurement that asks for it.

### 4.2. Published answers

Binding publishes a row (definition, Type → yes or no) for each leaf of the Types that the definition's MIR Copies, and for each composed Type with an abstract part, among them or in them, whose parts do not say yes:

| Source | Type | Definition |
| --- | --- | --- |
| a node that Copies: the Adjust column and the plan's Adjust (`Copy`, `ByCase`, and the adaptation `ReferentRead`) | the Type of the Place that is read: the node's, or under `ReferentRead` the referent's, behind a pair layer too; where a Type identity lets the symbol's Type differ from the node's, both | the one whose body holds the node (below) |
| an operand of an Error that its form reads (`HirTables.KeptAdjust`); `Secures` asks, and the answer may be no | the operand's | the same |
| a capture Copied at a Closure's creation | the capture's | the definition that creates the Closure |
| a compound assignment's old value; a selection's position, also below `^` and at the ends of a range | the target's; the position's | the same |
| an integer literal's Pattern position (`PatternPlan.Positions`) | that of the Place that it tests, after its implicit follows; no node Copies it, for the Subject is only borrowed | the same |
| a call that omits a default | each Type that the default Copies, under the call's substitution; the Patterns in it and the defaults that a call inside it omits, too | the calling definition |

- **The definition** is the key that `MirBuilder` gives the body: a function, a Closure or an accessor's executing function; for a static Property's initializer the Property; for a Field's
  initializer every constructor of its struct, or the struct's Layer body; for a module's top-level statements none.
- **One step** makes the rows, at the end of a Final pass (`RunPass`: after Check, before the library pass's `Complete…` steps, since a proof may intern what those complete and the freeze
  seals), at the end of a re-check (`CheckBound`), and in `PublishHir` for a finished pass of another mode. It asks `ProveCopy` once per (definition, Type) **under
  `EffectPremises(definition)`** and stores the answer. It judges nothing: the pass's failures are counted by then, and it asks as MIR does today (`QuerySite.AfterPass`), so a limit
  met there fails no node and leaves no record.
- **The step walks no tree.** The publishing walk (`HirPublisher`) already meets every source. It notes a node wherever a row of its is written (`RowUses.FixAdjust`; `DiscardRow` for a Place in Discard Context; a kept operand's in `Visit`), and in `Visit`
  each Closure, compound assignment, selection, `match` with a literal and call that omits a default. The step reads the nodes' columns as the walk left them, since a later row can change them.
  - The notes of a default's expression are one range, kept with its `DefaultDecl`, so that a call finds them, in the library's part too.
  - `PublishPass` empties the list each time that it runs, and the step empties the rows: a pass can publish three times, and `CheckBound` resets nothing.
- The step asks its own question, so no decision made under another scope (a match arm's, a conformance bridge's, an override's own) is taken over, and no rule about scopes is needed.
- Nothing provisional is published: no result of a candidate, of an assumption or of an open proof. `CapabilityWork` is not kept alive. A second row for a key with another
  answer is a broken contract, never "the last one wins".
- The compound assignment's and the selection's source come from reading the builder (`MirBuilder.Expansions.cs`, `MirBuilder.Selections.cs`); without the selection's, programs of the tests have no row; no program run so far needs the compound assignment's (§3.2). The table was compared with every `MirOperand.Copy` of the builder (review 2): the rest
  Copy a scalar, a `bool`, a discriminant, a Slice, a raw pointer or a reference, which the form decides, or are the exempt case sites.

### 4.3. Where the rows live

- The rows are a member of `Binding.PassPart`, so each pass owns its own. A program pass empties its part and reuses the storage; a warm Bind allocates nothing for them. A Bind
  without an edit makes the program's rows again, where today's memo survives it: under 0.1 ms for a program (§3.1).
- **The library's rows are written once, by the library pass, and stay in the frozen layer** (`LibraryLayer.Part`), shared by every compilation for the same target. They are written before the freeze and never after.
- This replaces a reason in DECISIONS BU-88 (its R7-N5 B5b amendment: "a library definition's facts are this compilation's proofs, which the frozen library's columns
  cannot hold"). It no longer holds: since PLAN G949 Stage 2 the library is bound once per process and target, and a library definition's premises and Types are the library's alone.
- The reader takes the part by the definition's module. A body without a definition (top-level statements) reads the program part's one slot, as `topLevelCopies` is now.

### 4.4. Two doors

- **`Published`** (the builder and the validator): the rule of §4.1 over the rows. A question that needs a row (a leaf's, or that of a composed Type with an abstract part whose parts do not say yes) and finds none is a broken contract.
  - In the validator it is a finding of its own (a new `MirViolation`), published as `InternalInvariant_Kd` like the others. It is another failure than `MirViolation.Operation`, and a test tells the two apart (§5.2).
  - In the builder it throws where Binding is complete (`TyCtxt.BindingComplete`), and the check ends as `CheckFaulted_Kd` (DIAGNOSTICS §2, rule 9); in an incomplete compilation the part stays as it is,
    not secured, with no record. `Secures` asks about the operands of an Error alone, so practically only there: nobody would see such a row missing, and U0 and U2 count them over the refused programs (0 so far).
- **`Copy`** (the analyses, today's member): the same rule, but Binding answers what needs a row, under the definition's premises, each Type once. It is the only question about Copy after Binding.
- **Why the analyses keep a question.** `MirEffects` asks about Types composed from its callees' effects: to publish them, Binding would have to compose the effects itself, a second owner of that rule. The other five files
  ask about stored parts and Semantics cases of the body's own Types. Binding could publish those, but as rows for Types that are not Copied, more than today's proofs (§3.1), and `MirEffects` would keep the door anyway.
  So one door serves all six. The answers are premises read by their owner, as the analyses already read Owned, Sealed and the callable effects. In 45 programs they are 25 questions.
- **This departs from the paper's "no way back to the prover" for the analyses alone. The owner agreed on 2026-12-28 (DECISIONS Q60).** ArchitectureRulesTest allows the door to the six analysis files of §1 only.

### 4.5. A declaration that failed

- Today a Type inside a failed declaration answers Error, whatever its form. PLAN G2181 is that defect: a rejected Attribute on a struct makes `raw/T` "not Copy" in its members, and a false
  `InternalInvariant_Kd` stands beside the Attribute's record. The rule of §4.1 answers by form, and nine programs of G2181 lose the false record (§3.2).
- Two more answers turn from Error or Unknown to yes, in refused programs only: an instance whose formation failed (`k-holder-x`, §3.2), and a struct whose stored Type failed while its `Self is Copy` clause is not itself Invalid.
- These are the only changes of records that the plan wants. U1 names each such program of the three kinds beforehand, and lands G2181 as closed or narrowed to what is left.
- A leaf, or a composed Type that is asked itself, whose premise failed still answers Error, which a reader takes as "no": `q1707/rv/p2/badT-two-copy2-n` has `InternalInvariant_Kd` twice beside its two real records, on dev too. That is what may be left of G2181.
- A failed Copy clause answers "no", as today. In `Secures` a "yes" adds a read of a kept part, which can add a record of its own: U1 lists every program whose records change, not only the vanished ones.

### 4.6. Code generation

The question is deleted, not published: `ModuleCodegen.Objects` no longer asks, `ObjectCreation.Copy` goes, and the payload metadata loses its fourth word (`i64 0` or `i64 1`).
The destructor's slot moves from offset 32 to 24 in `Backend/ObjectRuntime.cs`. A later feature that needs the word adds it together with its reader.

### 4.7. The list of specializations

`Mir/Analysis/MirEffects.cs` reads every implementation of a declaration by `types.Implementation(declaration, null, i)` for i = 0, 1, …; each call starts again at
the front. Without a substitution the result is the declaration itself, then `Binding.Specializations(declaration)` in order. The analysis reads that list once, through a read-only
`TyCtxt` door. MIR gets no selection rule of its own, the declaration gets no second edge, and the list is not copied.

`Implementation` keeps its index: a closed call selects one exact body (index 0), `Binding/TyCtxt.Retention.Calls.cs` lists the bodies that `MaySelect` admits under a partial substitution, and one test lists by index.

### 4.8. Expected effect

- Structure: one rule for Copy, read before and after Binding; the builder and the validator without a proof; one word of metadata less; one defect less (G2181).
- Time: at most the 3 % of §3.1. The probe's prototype against today in turn, the last 28 rounds of the 45 programs for each, compiled code at its final level, one processor:

| MIR, ms | Median | First quarter | Best |
| --- | --- | --- | --- |
| today | 142.5 | 133.5 | 116.6 |
| the rule alone (U1) | 149.0 | 137.1 | 115.8 |
| the rule, and the library's leaves asked once (U1 and U2) | 139.8 | 127.8 | 111.6 |

  Bind stands at 92, 93 and 95 ms in the median. These differences are inside the spread of single rounds: **no gain is promised**, and U1 alone shows none. The prototype holds neither the publishing step for a program nor the library's.
  The specialization list changes only programs with many specializations of one function.

## 5. Implementation plan

### 5.1. Units

| Unit | Content | Main files | Session; review | Size (lines) |
| --- | --- | --- | --- | --- |
| **U0** | Evidence on the base of that day, no landing: the probe of §3 again on the check path, and on a generating path (milestones, native families, tests); the three gaps of the probe (§3.2); every program whose record changes by §4.5 | probe tree only | Front | 0 |
| **U1** | The rule of §4.1, read by the prover and by `CopyFacts`, which still asks the prover for what needs a row; G2181 | `Binding.Capabilities.cs`, `Binding.CopyDeclarations.cs`, `TyCtxt.Effects.cs` | Front; Major | about +70 |
| **U2** | The rows of §4.2 in `PassPart` and the frozen layer; the door `Published` for the builder and the validator; the ArchitectureRulesTest row for the other door | `Binding.Passes.cs`, `Binding.Check.cs`, a new `Binding.CopyFacts.cs`, `TyCtxt.Effects.cs`, `MirValidator*.cs`, `MirBuilder.Opaque.Uses.cs` | Front; Major, the Middle reviews `Mir/**` | about +120 |
| **U3** | The Copy word of the object metadata deleted (§4.6) | `ModuleCodegen.Objects.cs`, `ObjectRuntime.cs`, three test classes | Back; Minor | about −15 |
| **U4** | The list of specializations read once (§4.7) | `MirEffects.cs`, `TyCtxt.Effects.cs` | Front; Minor | about +5 |

Order: U0, U1, U2. U3 and U4 are free, and U3 may share a window with any unit; U4 shares `TyCtxt.Effects.cs` with U1 and U2, so it goes before or after them. After U1 nothing is
temporary: the analyses' door is the final one, and the validator reads it until U2. Each design or implementation phase keeps to one hour (DECISIONS Q12).

### 5.2. Checks

Every unit: the classes that its files own; both snapshots with 0 differences; the generated IR unchanged (`compare-fixtures.ps1`; for U3 different in the metadata constant and the destructor's offset
alone); dev against the unit over the whole program collection with **0** programs that fall, open or change a record, apart from U1's named ones.

| Unit | Besides |
| --- | --- |
| U1 | `CopyOperationTest`, the capability classes, `MirValidatorTest`, `ArchitectureRulesTest` (it pins `TryLeafCapability=2 kind`). A table test: the rule against `ProveCopy` for every row of SPEC §3.5.2, yes and no, for each kind of Type, and for each way of §4.1 to a composed Copy premise, with a Tuple, a fixed array and a conditional instance, and through a projection. G2181's programs, a failed `Self is Copy` clause |
| U2 | `MirBuildTest`, `MirValidatorTest`, `KimiLibraryShapeTest` (it wants a rule for each store of `PassPart` and names `types.copies`), the freeze tests. Two tests that tell the failures apart: a valid body whose `Move` of a struct without Copy is made a `Copy` gives `MirViolation.Operation`; a row taken away, a leaf's or a composed Type's, gives the new finding. Each source and each kind of definition of §4.2 once, among them a literal Pattern on `T`, on `ref/T` and inside `.Some(1)` of an `Option<T>`; the premises of U1; a definition with a match arm; an override with premises of its own; a discarded Place, `x` and `(x)`. An edit followed by a Bind, a `CheckBound` after a Bind, and a program whose transfer check publishes twice. An allocation test (`Purpose=Allocation`), 0 B warm. Hand-made MIR and tests that ask about a Type no node Copies use the analyses' door or publish their row |
| U3 | `FunctionCodegenTest`, `PipelineObjectTest`, `StoredObjectViewTest`, the native object families, the O2 A/B of [VERIFICATION](../dev/VERIFICATION.md) |
| U4 | A declaration with specializations has the same edges as before; a scaling test: 2,000 specializations of one function |

Measurement, on a quiet machine, before and after in turn (U1, U2): Bind, MIR and the whole check for Hello, Milestone26, the milestones and the program collection, cold, warm after an edit and
warm without one; the library pass alone (U2). The comparison of the old proof with the new reading stays in the probe tree; no build carries both.

### 5.3. Stop conditions

- A Copy that §4.2's step does not meet: stop, and add its source. Never a fallback.
- An answer that differs from today's proof, or a record that changes, outside §4.5: stop, with the program.
- Bind, or the library pass, above 1.03 of its time before the unit, outside the spread, or any warm allocation: stop and ask the owner.
- U2 moves the closing of the library's premises to the next question (Owned, effects) instead of saving it: the whole stage is measured, not the Copy questions alone. If nothing is saved, the
  units still stand by the owner's decision, and the figure is told.

## 6. Schedule and dependencies

- **Not before** the SPEC simplification (Q-1701 to Q-1707 and Q-1713) and the three plans of [docs/implementing](README.md) have landed (the owner's order of
  2026-12-28). Its place against [At Operations](../archive/Changes/2026-12-28%20At%20Operations%20and%20Implementation%20Plan.md), which waits for the same, is the owner's to state. When the owner orders it built, this file moves to `docs/implementing`.
- The number Q-1608 in PLAN G406 is this plan's; no part of it has begun.
- U0 reads the sites again on that day's base. The names in §1 and §4 may have moved; the rule (one rule, published answers, no proof in the builder and the validator) stays.
- G375 (repeated records of a failed signature), G382 and G79 (a setter's input bound again) are works of their own: their records may change.

## 7. Risks

- **A generated or native path Copies something new.** §3 is the check path. U0 covers the rest before any code.
- **A source is missing in §4.2.** The new finding shows it at once, but as an internal error in a valid program. U2 lands only after the whole collection, the tests and the native families have run with none.
- **A Type is Copy by its parts and yet not by the proof.** In an accepted program only a proof that ends at a limit can do this, and the rule's answer is then SPEC §3.5.2's; no such program is known. A premise against the parts fails its own
  declaration (`JudgeFacts`), a failed instance or stored Type is §4.5's, and the validator already refuses a `Copy` that is not proven. U0 looks for it again.
- **The analyses' door grows.** The ArchitectureRulesTest row names its files; a new reader needs a decision.

## 8. Records

- DECISIONS: a dated amendment of BU-88 per unit: the one rule and what it asks the definition (U1); the publisher, its key and place, the two doors, and the reason of B5b that no longer holds (U2); the deleted word (U3).
- COMPILER_ARCHITECTURE: the pass driver's row (the contents of `PassPart` and the new step), the "MIR validation" row, the row of TyCtxt's views (U2). CODEMAP: `Binding.CopyFacts.cs` (U2).
- PLAN: G406 until U2 lands, then its second item alone (`TyCtxt.Sealed` proves on demand); G2181 with U1; G3880 (the three N² walks) until U4 lands, then its other two walks alone.
- INTEGRATED: the entry of 2026-11-03 and its revision of 2026-12-28.

## 9. Considered and not taken

| Proposal | Why not |
| --- | --- |
| Publish the Copy of instantiated Types for code generation | Nothing reads the word (§4.6). |
| Publish each decision where the pass makes it (this plan until 2026-12-28) | A decision's scope is often not the definition's: it needs a rule for scopes, and proofs for the rest. §4.2 asks once, under the right premises. |
| A row for each whole Type that is Copied | Types that the builder forms (a default under a substitution, a case's Type) would each need a row. Leaves are few and shared; a composed Type gets a row only where its parts do not say yes (5 questions in the 2,892 programs). |
| Rows for every leaf that a definition names, so that the analyses read rows too | 6,516 rows and 55 to 61 ms in 45 programs, more than today's proofs; and a Type composed from a callee's effects could still lack one. |
| Keep the closed premises of the library pass for later questions | It makes the proof cheap and keeps it in the validator, which the owner's decision ends. |
| A Copy flag on every `BoundType` | §4.1. |
| An index for the duplicate check of specializations | At most three specializations of one function in the library (§3.1). PLAN G3880 keeps the walk and the search for the original. |
| Published facts for Owned, Sealed or Transferable | Together below 1 % of Bind and MIR, Sealed wholly by form. Measured again in U0. |
| One value "Copy, Owned, Transferable" per Type | Owned depends on the slot and on a call signature, Transferable on a limit that its reader reports. |

## Revision (2026-12-28)

| Finding | Reason | Correction |
| --- | --- | --- |
| The plan named four readers and old places | dev has nine places; `ScalarTypes`, `claude/r6-flip` and the windows of R6 are gone | §1 written again on dev |
| One form flag on each interned Type | AGENTS "one owner per decision"; no measurement asks for the memory | §4.1: one rule shared with the prover |
| Unconditional declarations and composed Types were proven per definition | The declaration column and the parts already hold the answer | §4.1 |
| Publication at each decision with a rule for scopes | The library's 9 questions decided under a match arm | §4.2: one step under the definition's premises |
| Rows cleared by each pass, the library's included | 98 % of the time outside the form is the library's | §4.3: the library's rows are frozen with it |
| Every reader reads rows | The analyses ask about Types that no node shows (review 1) | §4.4: two doors; the owner agreed (DECISIONS Q60) |
| A Copy premise on a composed Type came from an identity alone | An override inherits `(U, i32) is Copy` (review 2); a Contract's clause on its parameter gives one too (found while checking it) | §4.1: the Type itself is asked where its parts do not say yes; no way is named |
| The nodes that Copy were the only source | Captures, `ref` follows, omitted defaults (review 1), literal Patterns (review 2) | §4.2, the table |
| Code generation reads a published fact | Nothing reads the word | §4.6: deleted |
| The validator's independence was not stated | The owner's paper, its §3.3 | §2, §5.2 |
| Specializations were not part of the plan | The owner's paper, its §4 | §4.7, U4 |
| Expected gains taken from 2026-11-03 | They compare other trees | §3.3 marked historical; §4.8 |

**Reviews** (one independent reader, 2026-12-28): round 1 REVISE, 8 findings; round 2 REVISE, two of them blocking (21, 22); round 3 ACCEPT WITH NOTES, whose three notes (30 to 32) concern the text and are worked in. After round 3 the comparison was run once more with all sources (§3.2).
