# 取り込み済み記録一覧

Open proposals live in `docs/proposals`; this register and the frozen records live in `docs/archive`. Integration into `docs/SPEC.md` and its referenced chapters is one-way: the formal specification is self-contained, does not depend on proposal or archive files, and is not copied back into them. The lifecycle rules are [below](#proposal-lifecycle).

| Status | Meaning |
| --- | --- |
| 一部取り込み | Partially integrated. Record the integrated proposal sections, their specification targets and the unresolved items. The integrated scope is frozen; unresolved content may be edited only when explicitly instructed. |
| 取り込み済み | Integrated and closed. At least one proposal item was incorporated, and every item has a recorded disposition: incorporated, rejected with a reason, or transferred to an identified separate proposal. The whole file is frozen. This does not imply implementation or test completion. |
| 完了 | Closed without integration. All proposal items were rejected with reasons or transferred to identified separate proposals. The whole file is frozen. |
| 実装記録 | A historical implementation record, not a specification proposal. The file is frozen. |
| 保留 | A legacy status for proposals not adopted into the specification. Existing files with this status remain frozen; it does not mean they are editable unresolved proposals. |

Existing historical entries and their evidence are retained. This policy change does not reopen frozen files or reclassify existing records. The exceptional historical status 原案取り込み済み・改訂未反映 records an explicitly requested revision after the original intake; it is not the workflow for new revisions.

## Folders

Folders separate working documents from frozen ones; the document type is recorded in this register and in each document's heading.

| Folder | Contents | New files |
| --- | --- | --- |
| `docs/proposals` | Proposals that are not yet closed, whether changes or designs, including 一部取り込み. The working folder for proposal text. | Every new proposal |
| `docs/implementing` | Proposals that the owner has ordered built, until they close; [its README](../implementing/README.md#rules) holds the rules. | Moved from `docs/proposals` on the owner's instruction |
| `docs/archive/Changes` | Closed proposals with integrated content (取り込み済み), and legacy implementation records. Frozen. | Moved from `docs/proposals` or `docs/implementing` when closed as 取り込み済み |
| `docs/archive/Obsolete` | Closed documents that were not integrated (完了, 保留, withdrawn or superseded). Frozen. | Moved from `docs/proposals` or `docs/implementing` when closed as 完了 |
| `docs/archive/Design`, `docs/archive/Decisions` | Archives of earlier design documents and decision records. Frozen. | None; record decided non-changes in `docs/SETTLED.md` |
| `docs/archive/Sketches` | Prototype `.kimi` sources and other non-document files from before 2026-12. Frozen. | None; prototypes live on pushed `proto/…` branches |

The archive folders are siblings, so links between frozen files stay valid. Moving a file, by the relocation from `draft/`, to `docs/implementing` or by a closure, rewrites only relative link targets, in the file and in files that link to it, so that each still resolves to the same file. This register and PLAN_HISTORY are the archive's only files that are not frozen.

## Changes

| 文書 | 状態 | 取り込み先・証跡 |
| --- | --- | --- |
| `2026-10-07 User-Defined Arithmetic and Implementation Plan.md` | 取り込み済み | 2026-10-08: §2.1–2.3 → SPEC arithmetic-contracts §§1–2, §3.1.1.1, §7.6.4, §8.4.7/§8.4.7.3, §22.1 and LIBRARY; §2.4–2.5 → arithmetic-contracts §2, §3.5.3, §10.2/§10.6, §12.3.1; §2.6–2.8 → arithmetic-contracts §§3–5, §13.2–4/§13.7–8 and §17.3; §3–4 → arithmetic-contracts §§5–6, §23.5.3 and DIAGNOSTICS; §5 → dev/ARITHMETIC A0–A5, PLAN G84, STATUS and existing VERIFICATION (Program 43 reserved); §6 → SPEC index, Appendices D/E/F, LIBRARY and STYLE. §1 and the draft-only restrictions in §§5–6 are superseded by the user's intake/implementation instruction. All language rules incorporated; none rejected or transferred. Frozen text is moved unchanged to Changes. Integration is complete, implementation is not. |
| `2026-10-06 LSP Hover Implementation Plan.md` | 取り込み済み | 2026-10-06: §2–4 → SPEC §23.4.11 (`docs/spec/lsp-hover.md`), linked from SPEC and Chapter 23; §5's sharing, opt-in collection, isolation and lifetime requirements → §23.4.11.6; §6 → the active Hover H0–H6 track in PLAN, with required coverage/lifetime and measurement conditions in §23.4.11 and the existing verification workflow. §7's decisions are preserved by the normative scope/complete-evidence rules and SETTLED's Hover entry. §1's draft-only authority/work boundary is superseded by this explicitly requested formal intake. No language rule was rejected or left unresolved; implementation and verification remain pending in STATUS/PLAN. All items have a disposition; move the unchanged proposal to Changes and freeze it. Integration does not imply implementation support. |
| `2026-10-05 Fixed Arrays and Slices.md` | 取り込み済み | 2026-10-06: §3.1 → SPEC §4.3.1 / §10.5; §3.2 → §4.3.4 / §2.5 / §5.2, §5.6 / §12 / §14.3.3 / §15.1 / §16.3.2 / IMPL §21.5; §3.3 → §3.5.1 / §4.6.11 / §15.3.5 / §22.1; §3.4 → §4.6.6.1. §1–2 are superseded background; §4–5 rationale and scope are reflected in the intake; §6 documentation plan is completed in SPEC, LIBRARY, STYLE and Appendices D/E/F; §7 implementation/verification plan is retained as active work in PLAN and pending support in STATUS. All proposed language rules are incorporated, with no rejected or transferred items. The unchanged proposal moves to Changes and is frozen; integration does not imply implementation support. |
| `2026-09-10 Core Terminology.md` | 取り込み済み | 2026-09-14 の SPEC 分割時点で反映（第 3 章） |
| `2026-09-10 Property Semantics.md` | 取り込み済み | 第 11 章（`Design/2026-09-10 Properties.md` を経由） |
| `2026-09-11 Branch Body Syntax and Match Exhaustiveness.md` | 取り込み済み | 後続の `Design/2026-09-12 Control flow.md` を経て第 14 章 |
| `2026-09-11 Enum Ownership.md` | 実装記録 | 列挙構築の所有権検証（実装増分） |
| `2026-09-11 Match Binding.md` | 実装記録 | パターン束縛と網羅性（実装増分） |
| `2026-09-11 Match Ownership.md` | 実装記録 | match の所有権検証（実装増分） |
| `2026-09-12 Automatic Dereference.md` | 保留 | 安全な `*` は追加しない（§13.3 は `*` を生ポインター専用とする）。2026-10-02 に `Obsolete/` へ移動（本文は変更なし） |
| `2026-09-12 Result Copy and Static Inheritance.md` | 取り込み済み | 文書自体が「SPEC.md 反映済み」と記録 |
| `2026-09-12 Runtime Type Tests.md` | 実装記録 | 実行時 `is` の Binding（実装増分） |
| `2026-09-12 Unreachable Ownership.md` | 実装記録 | 到達不能コードの検査継続（実装増分） |
| `2026-09-13 Compiler Review.md` | 実装記録 | コンパイラー見直しと生成準備 |
| `2026-09-13 Emission Preparation.md` | 実装記録 | 生成パイプライン準備 |
| `2026-09-13 Minimal Executable.md` | 実装記録 | 最小実行ファイル（Program 1） |
| `2026-09-17 Declaration Container Nesting.md` | 取り込み済み | §6.1.1、§8.4.9、名前解決（旧 PLAN_HISTORY の記録索引、`git show 32324537:PLAN_HISTORY.md`） |
| `2026-09-17 Kimi Library and Named Aliases.md` | 取り込み済み | §18.1、§9.4.1、Kimi ライブラリ（同上） |
| `2026-09-17 Whole Value Replacement.md` | 取り込み済み | Sealed、payload projection、受け手互換（同上） |
| `2026-09-19 Test Execution Profile.md` | 取り込み済み | 文書自体が「仕様反映済み」と記録（§6.5.1、§17.5、§18.8、§20） |
| `2026-09-20 Call Borrow Reservations.md` | 取り込み済み | §15.6.7（PLAN_HISTORY 2026-09-20） |
| `2026-09-20 Origin Syntax and Elision.md` | 取り込み済み | 第 15 章（PLAN_HISTORY 2026-09-20 / 2026-09-21） |
| `2026-09-20 Parameter Names and Defaults.md` | 取り込み済み | §7.2（PLAN_HISTORY 2026-09-20） |
| `2026-09-21 Named Argument Boundary.md` | 取り込み済み | §7.2、§20（PLAN_HISTORY 2026-09-22、言語版 0.0.2） |
| `2026-09-23 Explicit Transfer and Exclusive Borrow.md` | 取り込み済み | 第 2–4、6–8、10–17、22 章と付録 A/D/E/F（コミット `3dcb401d`、実装 `4bdea22d`） |
| `2026-09-23 Borrow Origin Suffix.md` | 取り込み済み | 第 1–4、6、8–9、11、13–15、21–22 章、付録 A.12/A.22/F.2/F.4/F.7（後置 `during`、結合・Optional・Adaptation・診断） |
| `2026-09-23 Implicit Exclusive Receiver.md` | 取り込み済み | SPEC.md の要約、§3.4、§4.7、§6.2.2、§7.3、§7.6.3、§8.4.1、§8.6、§8.8.2、§9.1、§9.5、§9.5.1、§10.2、§10.4、§11.2、§12.4.4、§13.1、§13.5.5.1、§13.7、§14、§15.1.5、§15.6.7、§15.7、utf8-formatting §5、付録 A/E/F（PLAN_HISTORY 2026-09-24） |
| `2026-09-23 Object Payload.md` | 取り込み済み | §3.2.2、§3.3、§3.3.6、§6.1.3.1、§6.2.2、§8.1.1、§8.1.2、§8.2、§8.4.4、§8.4.7、§8.4.7.1、§8.4.7.2（新設）、§8.5、§8.7、§8.10、§13.5.5.1、§13.5.7、§13.5.8、§13.6、§15.3、§15.8.1、§21.3.4、§22.1、utf8-formatting §1.1、付録 A.19/E/F（PLAN_HISTORY 2026-09-24） |
| `2026-09-24 Complete Types and Static Contracts.md` | 取り込み済み | `Design/2026-09-25 Places Borrowing and Iteration.md` に統合され、同文書の取り込み（2026-09-26）で §8.4、§8.4.3、§8.4.5、§8.4.9 へ反映 |
| `2026-09-26 Follow Copy and Specification Split.md` | 取り込み済み | SPEC と実装仕様の分離（`b71eba3b`）、実装 `d0acea79`（`@follow`）、`95cb6f4f`（`@copy`）、`80f74a75`（単一スロット束縛）。本書は事後の変更記録として作成 |
| `2026-09-25 Shared Place Results.md` | 取り込み済み | 同上。§7.1.1、§4.6.9、§10.3 へ反映 |
| `2026-09-28 Integer Ranges.md` | 取り込み済み | 2026-09-28 取り込み。§3.5.1、§3.5.3、§4.2、§4.6（§4.6.3 を `Range<T>`・`IndexRange`・`ResolvedRange` の 3 型へ再編、§4.6.4 を解決・評価・失敗へ改題）、§8.4.7（§8.4.7.3 `PrimitiveInteger` 新設）、§10.2、§10.8、§12.3.1（リテラル式）、§13.2–13.5、§14.6.2、§14.9.1、§17.3.1、§22.1、SPEC.md の宣言索引、付録 E、IMPL §21.5.3 と付録 A.13、STYLE |
| `2026-09-29 Redesign Ranges B.md` | 取り込み済み | 2026-09-29 取り込み（統合前の修正は `8afde300`）。§3.3.6・§3.4.1・§3.5.1、§3.5.3（Scalar read を値の読み取りへ改題、読み取り型を定義）、§4.5、§4.6.1、§4.6.2（Index を位置へ改題）、§4.6.3（`Range<S, E>`・`ClosedRange<S, E>`・`ResolvedRange`・反復へ再編）、§4.6.4、§4.6.6、§4.6.8、§4.6.9（位置の正規化）、§4.7.2、§5.3、§7.3、§8.2・§8.3（型同一性）、§8.4.7（閉じた Contract、「Intrinsic and closed contracts」へ改題）、§8.4.7.3、§8.4.8.1、§8.7、§10.2・§10.2.1（推論の例外）、§12.1–12.3.1、§13.1、§14.6.2、§14.9.1、§15.2、§17.3.1、§17.4.4（新設）、§22.1、utf8-formatting §4.2、SPEC.md の宣言索引、付録 D・E、IMPL §21.5.3 と付録 A.13、STYLE |
| `2026-09-24 Exclusive Iteration and Iterable Modes.md` | 保留 | `Obsolete/` へ移動済み。後続の `Design/2026-09-25 Places Borrowing and Iteration.md` が三つの列挙入口として置き換えた |
| `2026-09-30 Contextual Labels and Named Transfers.md` | 取り込み済み | 2026-09-30、改訂を含む全決定を作業ブランチの正式仕様へ統合：§1.2・§2.5.1・§12.1・§13.1・§13.5.1・§14.4–14.5、付録 F、実装仕様 §21・付録 A.15、STYLE と関連例。原案の `c3d9fe5b` に対し、転送値の共通省略判定、Primary 文法、宛先と値の非隣接、括弧保存を反映。無条件のコロン削除による意味保存は不採用。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-09-30 Drop Declaration and Defer.md` | 取り込み済み | 2026-09-30、全決定を統合：§2.5.1、§3・§6–8・§14–17、§16.3 の制約一覧、付録 E/F、実装仕様と関連例を `drop` へ改名。`init`・`defer` の意味と既存の破棄制約は維持。`finally` への改名、クロージャー化、制約緩和は不採用。将来の契約案は今回の採用範囲外。本文を凍結し、古い節アンカーは正式仕様側で更新済み。実装・検証の完了は意味しない。 |
| `2026-09-29 Verification Performance.md` | 取り込み済み | 2026-09-30: §20.8.2.4–§20.8.8, SPEC index, verification workflow, compiler/toolchain and original-source milestone harnesses. |
| `2026-10-01 Explicit Acquisition in Overload Resolution.md` | 取り込み済み | 2026-10-01 取り込み。本書 1–3（取得競合の定義、検査順序、Copy 条件を順位付け前に置く理由、適用範囲、ジェネリック）を §10.1、§10.2、§10.2.1、§10.2.2（新設）、§10.4、§10.5 へ、4（診断と回復）を §10.6 へ反映し、§3.5、§8.9、§13.5.3、付録 E、SPEC.md 索引、STYLE §3.2 を整合。5（Uniform Borrow Acquisition 案との関係）：取り込み順は本案が先。相手案は未取り込みで、その「Copy による値渡し候補の優先は変更しない」という文は合流後の仕様に残さない。相手案の receiver・capture の採否は本案から推定しない。6–8（実装計画・文書更新計画・設計判断）は計画と判断理由であり仕様項目ではない。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-01 Uniform Excluded Syntax Checking.md` | 取り込み済み | 2026-10-01 取り込み。本書 1（問題と方針）・2（期待する動作）・3.1–3.3（除外構文の定義、検査の範囲と環境非依存の保証、Condition の検証と選択）を §19.1、§19.3、§19.5 と用語表へ、3.4（位置と個数の規則）を §19.5 と §7.4、§11.3、§15.3.3、§18.1.1、§6.1.1、付録 F へ、3.5（Condition Name の不変条件）を §19.2 と impl §20.4 へ、3.6（文書コメント）を §2.3.3 へ、3.7（CSP）を §23.5.3 へ、4.1（診断）を §19.5 と §23.3.6.2 へ（本書 6 は §23.3.6.3 としたが、Related 欄を定める §23.3.6.2 に置いた）、4.2（回復）を §19.5 と §6.5 へ反映し、impl 付録 A.2、A.21.2、B.2 と付録 E を整合。5（実装計画）・6（文書更新計画）・7（設計判断）は計画と判断理由であり仕様項目ではない。DIAGNOSTICS・CODEMAP・STATUS は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。注記（2026-10-01、実装時）：本書 3.1 の「ディレクティブの前の Attribute は選ばれた構文に付く」を精密化し、単一の宣言を対象とする `#if` ではその宣言に付いて選択を共有し、ディレクティブのブロックや `#switch` の前では宙に浮いた Attribute とした（§19.5、§6.5）。 |
| `2026-10-01 Requirement Effect Bounds.md` | 取り込み済み | 2026-10-01 取り込み。本書 1（問題と方針）・2（期待する動作）・3.1–3.6（構文、宣言、`confined`、`preserves results`、検査と利用、委譲）を §8.4.10（新設、§8.4.10.1–§8.4.10.5）と付録 F へ、3.7（標準宣言）を §22.1.2.1 と utf8-formatting §1・§1.2 へ、3.8（既存の節の改訂）を §8.4.1、§8.4.5、§8.4.7、§12.4.4.2、§15.6.3、§15.6.4、§22.1 の表、§22.1.2.1、§22.1.2.4、§22.1.2.5、付録 D・E・F へ、4（診断と回復）を §8.4.10.6（新設）へ反映し、6 の STYLE（効果節の並びと宣言方針）を更新。LIBRARY・CODEMAP・DIAGNOSTICS・STATUS・PLAN は実装時に更新する。5（実装計画）・7（設計判断）は計画と判断理由であり仕様項目ではない。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 注記（2026-10-02）：`2026-10-02 Effect Bound Refinements.md` の取り込みで、本書 3.2 の 3（祖先がすでに宣言した上限の再宣言をエラーとする規則）、3.3 の環境への効果の列挙と unsafe の一文、3.6（単一 Field の委譲規則と `zip`・`chain` の除外）、4 の重複と Advice を、正式仕様の §8.4.10、§8.4.10.1、§8.4.10.2、§8.4.10.5、§8.4.10.6、§22.1.2.4、付録 E で補正した。本文は変更しない。 |
| `2026-10-01 Uniform Borrow Acquisition.md` | 取り込み済み | 2026-10-01 取り込み（Explicit Acquisition in Overload Resolution 案 `868ce9f8` の後）。本書 1（目的と方針）・2.1（既定の値取得：表、適用位置、再借用の対象と範囲、`@copy`・`@move` との区別、`_ = r`、保存した再借用の即時の有効化）を §3.5 へ集約し、§3.3.6、§3.5.1、§3.8、§13.5.5.2（例）、§14.2.4（discard の再借用）、§15.1.5（Lending rule と値種別の取得表）、§15.1.6（Subject の記述）、§15.6.7（保存した再借用は予約を経ず即時に有効）を整合。2.2（期待型への適応：元の完全 Type への一度だけの適応、注釈の同値性、`let saved = r` の例）を §10.2・§10.2.1 へ、2.3（Place の選択）を §3.4.1（選択した Place の取得）、§4.6.1、§4.6.9（最終取得計画による `index`／`indexUniq` の選択、合成した `indexUniq` の受信側の取得）へ、2.4（ジェネリック）を §8.9（有限な条件付き取得計画）、§8.10、§8.4.8 へ、2.5（Capture、C1）を §7.6.2（環境束縛の初期化として再定義、参照用の表を削除、`var x@ref`／`var x@uniq` を許可、スロット借用の寿命、入れ子の `[x@uniq]`）、§15.8.2、付録 F の Capture 文法へ反映。2.6（変更しない規則）は §7.3、§7.6.3、§13.7、§15.1.6 の in-place 規則などを維持し、§7.1.1 の Place 利用の文を既定の再借用に整合。3（Explicit Acquisition 案との関係）は §10.2 の文面調整（排他的参照を除く）と §10.2.2（既定の再借用は値取得にも新規共有借用にも当たらない、Copy の場合を含む条件付き計画は競合検査に参加）へ反映。6（文書更新計画）に従い SPEC.md 索引、付録 E（Bare acquisition、Lending rule、Capture）、impl §21.3.3.1、impl 付録 A.8・A.12・A.13・A.23、GUIDE を同期。STYLE は矛盾する記述がなく変更しない。4（実装計画）・5（検証・診断計画）・7（設計判断）は計画と判断理由であり仕様項目ではない。LIBRARY・Library・docs/examples・milestone・CODEMAP・DIAGNOSTICS・STATUS・PLAN・PLAN_HISTORY は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-02 Effect Bound Refinements.md` | 取り込み済み | 2026-10-02 取り込み（Raw Pointers and Unsafe Boundary 案より先）。本書 1（問題）・2（理想的な動作）を方針として、3.1（権限を得る時点での分類、表、unsafe と raw pointer、例 `DeviceSink`・`Adder`）を §8.4.10 冒頭（unsafe は上限を免除しない）、§8.4.10.2、§8.4.5 へ、3.2（委譲を規則 3 と結果の Loan の由来で扱う、経路・値の同一性・それ以外の Loan、例 `Drain`・`Numbered`・`Merge`・`Topped`）を §8.4.10.5 と §22.1.2.4 へ、3.3（祖先の上限の再指定を許可、同じ Contract 内の重複はエラー）を §8.4.10.1 と STYLE へ、3.4（診断の Reason・関連位置、hover の宣言元と前提）を §8.4.10.6 へ反映し、付録 E の `confined` を整合。3.5（変更しないこと）は維持。§8.4.10.1 の再指定の例は、祖先が後の版で上限を得た場合として `Feed` の名前で示した（既存の `Source`・`StableSource` の例と衝突させないため）。§8.4.10.6 の hover の例は `SafeSource` を用いた。4（評価）・5（実装計画）・6（文書更新計画）は計画と判断理由であり仕様項目ではない。7（raw pointer の案との関係）は同案の取り込みで扱う。8（呼出しの間の経路の置換）は仕様項目ではなく、U3 の再現例による確認事項として PLAN に移した。DIAGNOSTICS・STATUS・PLAN は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-02 Raw Pointers and Unsafe Boundary.md` | 取り込み済み | 2026-10-02 取り込み（Effect Bound Refinements 案の後）。本書 1（問題）・2（理想的な動作）を方針として、3.1（位置づけ）を §5 冒頭へ、3.2（`unsafe/T` から `raw/T` への改名、字句、分類、用語）を §2 の文脈語表、§3 の型の木・Semantics 表・分類・§3.3.6・§3.4・§3.5.1、§7.5、§8.1.1、§8.4.7.2、§14.3.1、§15、§22、付録 D・F、impl §21.1.4 へ、3.3（unsafe 文脈の基準と表）を §5 の表、§13.5.3、§14.3.3 へ、3.4（raw アクセスの条件、格納の生存、依存の保持）を §5.2.1 と impl §21.5.5 へ、3.5（`@raw` と `@raw/U`）を §5.4、§13.5.1、§13.5.3、付録 F へ、3.6（raw Place の借用と新しい anchor）を §5.2.2、§13.5.5.2、§15.2.3、§15.6.2 へ、3.7（raw Place の Take）を §5.2.3、§15.1.5 へ、3.8（領域の分割と効果上限）を §15.6.3 と §8.4.10.2 へ、3.9（`Kimi.Raw`）を §5.6（「Raw pointer API design boundaries」を置き換え）、§22.1 の表、SPEC.md 索引、impl §21.5.3 へ、3.10（`raw/T` の分散、`Kimi.Loan<T>`、共変な view、標準型の移行）を §15.3.5、§3.5.1、§22.1 の表、§22.1.2.5、utf8-formatting §1.1、impl §21.1.4 へ、3.11（外部関数の宣言の約束、`unsafe func` の基準、効果、借用と Option の ABI、C-exchangeable、Windows）を §22.3.1、§22.3.2、§7.5、§8.4.10.2、§22.7.1、impl §21.1.6・§21.5.5 へ、3.12（境界 primitive の整理）を §22.1.2.5 へ、3.13（`UnnecessaryUnsafeBlock_Kd`、既存診断、CSP の一覧）を §14.3.3 と §23.5.3 へ、本書 4 の例を §5.6 と §22.7.1 へ反映し、付録 E に用語を追加、impl 付録 A の FFI とポインター操作のテスト要件を拡充。3.14（変更しないこと）は維持。6（範囲外）は付録 D の行へ反映。取り込み時の調整：Effect Bound Refinements 案の分類表に `@raw`（Place へのアクセス、可変 static では環境への効果）、ポインター型間と `usize` への変換、raw アクセス（§5.2.2 の anchor 規則で照合）、外部関数の呼出し（環境への効果）の行を加え、「分類できない効果」の行から外部関数を外した。§22.3.1 の import の拒否対象「Origin parameters」を「親の Container から継承した Origin パラメーター」に限定し、借用の注釈は通常どおりシグネチャの Origin を導入すると明記した（本書 3.11 と旧本文の矛盾の解消）。0 バイトの `Raw.allocate` の結果は、型変換後も `Raw.release` が識別できるよう、全ての `T` に共通の 16 バイト整列の静的代替アドレスとした（impl §21.5.3）。§5.4 の変換の例は、演算だけが unsafe 文脈を要することを示す形にした。5（評価）・7（実装計画）・8（文書更新計画）・9（精査の記録）は計画と判断理由であり仕様項目ではない。LIBRARY・STYLE・GUIDE・Library README・STATUS・CODEMAP・DIAGNOSTICS・PLAN は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-01 Declared Origin Slots.md` | 取り込み済み | 2026-10-02 取り込み。本書 1（問題）・2（理想的な動作：公開契約の名前は公開面でのみ導入する）を方針として、3.1（ヘッダーの有無と自前スロット、空の波括弧の禁止、省略は Owned を意味しない）を §15.3.2、§1.2 の表、§2.4、§15.3.1、付録 F.2 へ、3.2（格納の Origin 名の解決、入れ子の型）を §15.3.2 へ、3.3（分割 struct、Mod による追加、enum）を §6.1.2、§6.3.1、§15.3.2 へ、3.4（スロットの安定性と Phantom）を §15.3.2 と §15.3.7 へ、3.5.1–3.5.4（未宣言の格納 Origin、別の役割、`during self`、存在しないスロットの射影と派生記録、空のヘッダー、型全体への記録の廃止）を §15.3.2 の Diagnostics へ反映。3.5.5（構造化された修復候補）は既存の §23.5.3 の要件で扱う。3.6（変更しないこと）は維持。7 の文書更新計画に従い §3.3.6（「closed header」）、§9.1（OriginArity）、§11.3（`during source` の省略）、§15.2.3（「inherited explicit Origins」）、§15.3.7、impl 付録 A.12（空ヘッダーの保持の削除、ヘッダーからのスキーマ確定とテスト要件、Origin の「bounds」と「forward binder references」を宣言に付く relation の記述へ修正）を同期。§15.3.2 の例 `View`・`Typo`・`Inner` は本書 3.1–3.2 の形に改め、本書 3.1・3.4・3.5 の例を追加した。4（評価）・5（範囲外）・6（実装計画）は計画と判断理由であり仕様項目ではない。STATUS・CODEMAP・PLAN は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-02 Accessor Receiver Shapes.md` | 取り込み済み | 2026-10-03 取り込み。本書 1（問題と方針）・2（期待する動作）を方針として、3.1（受け手形状の規則と表）を §11.2「Accessor receiver shape」へ、3.2（getter の共有取得）・3.3（setter の排他取得）・3.4（Non-Copy の結果と消費）を §11.2.2 へ（例 `Meter`・`Point`・`Holder.intoResult`）、3.5（Contract の `property` 要件）を §11.4 へ、3.6（命名規約）を §4.7.1 と STYLE §1.2 へ反映し、3.7（変更しない事項）は維持。4.1（診断 `AccessorReceiverShape_Kd`：単位・位置・Reason・Advice）を §11.2 と §7.3 の診断表へ、4.2（回復と相互作用）を §11.2 へ反映。8 の文書更新計画に従い §7.3（例の `nextReading`、exempt の補足）、§11.2.3（「or getter」の削除、`ref/T` の例）、§13.7.1（例と取得モード）、§3.4（経路表）、付録 F.6、STYLE §3.3（`[Advice]` を `[Language]` に昇格、`into` 命名の `[Kimi]` 規則）、GUIDE、SETTLED（「Exclusive or owning accessor receivers」）、Milestone24（`Parcel.intoResult()`）と README を更新。5.1：`Changes/2026-09-23 Implicit Exclusive Receiver.md` から §7.3・§11.2・§11.2.2 に入った `uniq/Self` getter の暗黙排他取得は本書で置き換えた（受信者式の暗黙取得の規則自体は不変。同提案の本文は変更しない）。5.2・5.3 は整合の確認。6（既存コードへの影響）・7（実装計画）・9（設計判断）は仕様項目ではない。STATUS・PLAN・CODEMAP・DIAGNOSTICS は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-02 Parameter Acquisition Shape.md` | 取り込み済み | 2026-10-03 取り込み（Accessor Receiver Shapes 案の後）。本書 1（問題と方針）・2（期待する動作）を方針と例として、3.1（取得モードと許容ケース）・3.2（束縛・非束縛の列と対応するパラメーター）・3.3（照合キーと重なり：§8.4.9.1 の手順 2–4 による単一化）・3.4（規則とグループ形成の表）・3.5（適用の効果）・3.7（ジェネリック：Constraints を使わない保守的判定）を §7.3.1「Parameter acquisition shape」（新設）へ、3.6（取得競合の削除）を §10.1（Copy の証明を適用可能性へ戻す）・§10.2・§10.2.1・§10.5 の整合と §10.2.2 の削除へ、4.1（診断 `ParameterShapeMismatch_Kd`：単位・位置・Reason・Note・Advice・使用時のエラー）と 4.2（回復、`AcquisitionRequired_Kd` の削除）を §7.3.1 の Diagnostics と §10.6 へ反映。8 の文書更新計画に従い §9.1（Signature とは別の共存規則）、§9.4.1・§9.5（集めたグループの使用時の判定）、§10.4（`inspect` の例を `uniq/(uniq/Node)`／`ref/Node` に、`bump` の例を `bumped`／`bump` に）、§10.6（unsafe の検査順の例を `i32`／`i64` に、診断の段落）、§3.5、§8.9、§13.5.3、§12.3.1（`take` の例）、§4.7.1（引数でも別名が要る旨）、§22.1 の表と §22.1.2.5（`borrowStorageUniq`）、SPEC.md 索引（Lending rule の要約、Parameters and arguments、Storage の宣言）、付録 E（「Acquisition conflict」を「Acquisition mode」「Parameter acquisition shape」に）、STYLE §3.2（`[Kimi]` を `[Language]` に）を更新。5.1：`Changes/2026-10-01 Explicit Acquisition in Overload Resolution.md` の 3.1–3.5 と 4 から正式仕様に入った取得競合の規則（§10.2.2、Copy 証明の保留、§10.6 の診断）は本書で置き換えた。`Changes/2026-10-01 Uniform Borrow Acquisition.md` の 3 が §10.2.2 に加えた記述も同じく失効した。いずれの本文も変更しない。5.2 は整合の確認。6（既存コードへの影響）・7（実装計画）・9（設計判断）は仕様項目ではない。LIBRARY・CODEMAP・DIAGNOSTICS・STATUS・PLAN は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-02 Structured Repair Candidates.md` | 取り込み済み | 2026-10-03 取り込み（Parameter Acquisition Shape 案の後）。本書 1（問題）・2（理想的な動作）を方針として、3.1（修正候補の構成・条件と判定・編集の規則・提示の規則）と 3.7（候補の目録：取得、構造と構文、破棄と伝播、候補を定めない診断）を §23.3.6.9「Repair candidates」（新設）へ、3.2（レコード表の `Repairs` 行、制限と Omissions `repair candidates`、等価性、契約違反）を §23.3.6.2・§23.3.6.5–§23.3.6.7 へ、3.3（Advice との関係）を §23.3.2・§23.3.6.1 へ、3.4（コマンドの候補描画、`kimi check --Format json` の文書形 `kimi.check/1`、共有の検査入口、スキーマ版）を §23.3.6.8 と新設の `docs/spec/schemas/check-output.schema.json`、IMPL §20.8 の `kimi check` 行へ、3.5（code action：機能の条件付き広告、範囲の照合、結果の有効性、応答、contributor）を §23.4.1 と §23.4.8「Code actions」（新設。旧 §23.4.8・§23.4.9 は §23.4.9・§23.4.10 に繰り下げ）へ、3.6（CSP との分担）を §23.5.2・§23.5.3 と付録 D へ反映。3.7 のとおり §7.3（受信者式の修正は Advice）、§7.3 の `@uniq`/`@objuniq`（候補）、§7.6.2（Capture エントリの `x@move`・`x@ref`）、§14.3.3（`Repair.RemoveUnsafe` の提示条件）、§14.5.1（コロンは Advice）、§17.2.4（代替案は Advice）、§17.4.2（候補なし）、§17.4.3（伝播と明示破棄の候補）、§2.4（`&&`・`||` の候補）、§3.3.6（`from` の候補 `during`）、§3.5（`TransferRequired_Kd` の `@move`）を書き改め。付録 E に Repair candidate・Repair condition、SPEC.md 索引に候補・JSON・code action、AGENTS.md の Review に候補か Advice かの判断を追加。3.8（変更しない事項）は維持。5（評価）・6（既存提案との関係：Parameter Acquisition Shape 案の取り込み済みを前提とし、Language Server and Compiler Services 案と Diagnostics 案の将来項目を実現）は確認。7（実装計画 U1–U7）・9（設計判断・未確認事項）は仕様項目ではなく、制限値と費用は実装時に定める。README・DIAGNOSTICS・PLAN・CODEMAP・STATUS・PLAN_HISTORY は実装時に更新する。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-03 Shared Object Ownership Plan.md` | 取り込み済み | 2026-10-03 取り込み。本書 1（現仕様の問題）を方針として、2.1（強参照を受け取る API と `Weak` の pair 形 `<s/T>` と `s is rc or arc`）を §3.2.2、§13.5.8、§13.5.9、§22.1、§22.1.1、SPEC.md 索引、LIBRARY.md 5.2・5.3 へ、2.2（`KIMI_E_REF_COUNT`）を §22.5.4 と IMPL §21.2.3.1 へ、2.3（オブジェクト層のメンバー選択）を §3.4.1 へ、2.4（採用する遷移表、検証の手段、オブジェクトの公開の範囲）を IMPL §21.2.3.3 へ反映。2.5（変更しない事項）は確認。3（実装計画 U0–U8）・4（調査の記録）・5（文書の更新）は仕様項目ではなく、作業単位は PLAN の共有オブジェクト・トラックへ移した。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-04 Milestone Completion Decisions.md` | 取り込み済み | 2026-10-04 取り込み（本書 7 の判断はすべて推奨案どおりにユーザーが決定）。本書 1（一覧）・2（方針）を方針として、3.1（Q01 既知の呼出しシグネチャーと固定された期待呼出しシグネチャーの照合による推論、Q02 関数参照の選択と要件の参照、Q03 共通 Function Type への消去を §10.2 の一行に）を §10.1 step 3、§10.2、§10.2.1、§10.5（Call signatures・Function references・Requirement references と waiting argument の定義）、§10.6、§10.7、§10.8、§7.6.1、§7.6.4、§6.3.2、§8.4.6、§3.8、§15.8.2、§17.2.4、§13.5.9 の例（`selfWeak@move`・`weak@move`）へ、3.2（Q26 Origin 関係）を §15.6.1（Origin relations・Reporting）、§15.6.5（Judging Origin relations、fixed・finite・body-local Origin）、§15.2.3（Owned failures）、§15.3.2、§10.2、§10.3、§3.8、§4.6.1、§11.3.2、§23.3.6.5 と `check-output.schema.json`（値の種類 `Origin`）へ、3.3（Q10）を §9.4（No implicit receiver or inheritance、`QualificationRequired_Kd`）、§9.5、§6.2.2、§10.6、§23.3.6.9（条件 `Selection`、`Repair.Qualify`、スキーマ）、IMPL §21.3.4.1、SETTLED.md へ、3.4（Q12・Q13）を §13.6.1、§13.6.2（Target completion）、§14.10.1、§14.10.2、§15.4.2、§15.8.1、IMPL 付録 A.3・A.9 へ、3.5（共通の前提・Q19・Q18・Q09）を §15.6.2（Shared access grants no mutation）、§15.3.5、§3.2.2、§13.5.5.1、§16.3.3（Handle destruction and Loans）、§15.7.3、§8.4.10.4、§12.4.4.2（Potentially affected roots・Exclusive input bound）、§11.2.1、§15.6.4、付録 D の表と D.5.1、IMPL §21.5.5・付録 A.8 へ、3.6（Q20・Q22・Q23・Q25）を Milestone36.kimi（`2 =>` の腕と注釈）、PLAN §5 と tests/milestones/README.md の再表記の規定、§22.2.3（四つの状態と var、let の順の終了処理）、§22.2.4、§22.5.4（`KIMI_E_STATIC_CYCLE`・`KIMI_E_STATIC_SHUTDOWN`）、§17.3.1、§11.3.2、§15.6（`static-key`）、§15.6.2、§15.6.4、§15.7.2、§3.4、IMPL 付録 A と B.3 へ反映。用語は付録 E、`is` の対象の文法注記は付録 F へ加えた。4（マイルストーン別の対応）と 7.2 の計画上の項目（要件の参照の実装時期、OCC-S・OCC-X の位置など）は PLAN §1・§3・§4・§6・§7（G10、G56、G71、G72）、docs/dev/prompts/implementation-execution.md、DIAGNOSTICS.md へ移した。6.2 の編集上の項目は、Q07 を PLAN G72、Q28 を付録 D と STATUS、Q29 を SPEC.md・README・STATUS で処理し、Q08 は文言が規範でないため採らない。7.2 の 16・23（任意の警告）は採らず、22（Abort 目録の見直し）は本書の範囲外として PLAN G71 に記録した。取り込み時の調整：G68 は使用済みのため G71・G72 を使った。§22.5.4 の例は §22.2.4 の `Cache<i32>.Statistics.count` に合わせた。§10.8 の照合相手から明示型引数の分岐を除いた（§8.1.3 により到達しない）。§8.4.6 は §10.5 を参照する一文にした。JSON 文書 `kimi.check/1` は pre-alpha として同じ版で改訂した。全項目の扱いが確定し本文を凍結。実装・検証の完了は意味しない。 |
| `2026-10-04 Async Tasks.md` | 取り込み済み | 2026-10-04 取り込み（提案の改訂 `4159a681` の後）。本書 1–3（要約・問題・方針）を方針として、4（用語、規則 1 タスクスロット、規則 2 タスク呼出し、帰結、誤用例）を第 24 章（新設）§24.1–§24.4 へ、11 の診断（`TaskSlotPosition_Kd`・`TaskArgumentMismatch_Kd`・`TaskSlotShapeMismatch_Kd`、`ComparisonLoanConflict_Kd` の Reason、`Repair.PassTask`）を §24.5、§15.6.4、§23.3.6.9 へ、CSP の中断点一覧を §23.5.3 へ、5（タスク境界、四つの内部操作、信頼基盤、義務 1–5 と確定点の表）・6（`Kimi.Async` の宣言、構造化操作、取消し、チャネル、列、対象操作）・7（所有権）・8（後始末と構築）・9.1 の `run` の定義を §22.1.3（新設）と §22.1・§22.1.1 の表へ、9（実行時方針）・10（コード生成）を IMPL §21.6（新設）、§20.8.4、§20.8.6、§21.5.1 と IMPL.md 索引へ、13.1 の各箇所の参照を §1.2、§2.2、§2.4、§2.5.1、§3.2、§3.2.1、§3.2.3、§3.8、§6.2.3.1、§6.5.1、§7.2.1、§7.2.2、§7.3、§7.3.1、§7.6.1、§7.6.3、§7.6.4、§8.4.1、§8.4.5、§8.4.6、§8.4.10.2、§8.4.10.4、§8.4.10.6、§8.6、§8.8.1、§8.8.2、§9.1、§9.4.1、§9.5、§10.1、§10.5、§10.7、§10.8、§12.4.2、§15.6.2、§15.6.4、§15.9、§16.1、§16.2.3、§22.2.2、§22.2.3、§22.3.1、§22.4、付録 D.2・E・F、SPEC.md 索引へ、13.2 を STYLE へ、13.3（`task` と `open` の文脈キーワード化、`;` の分類）を §2.4・§2.5.1・付録 F へ、15.2 の主要な不採用案を SETTLED（Futures and `async`/`await`、A no-leak guarantee、Detached tasks and join handles、Deferred Blocks that suspend、Overloads with and without a task slot）へ、宣言を LIBRARY.md §8 へ、未実装の範囲を STATUS と PLAN へ反映。取り込み範囲（12 以外のすべて）を凍結。未解決: 12（スレッドへの構造化 offload、第 3 段階）は `2026-10-04 Callable Effect Bounds.md` の採用に依存する。14 の段階計画は PLAN へ移管し、14 の「別の将来提案」（Console のタスク形式、`for` で使える同期ジェネレーター、複数送信者のチャネルと `select`、決定的スケジューラー、Origin 付き消去、非同期 `main`、外部関数の効果宣言）はそれぞれ別提案とする。実装・検証の完了は意味しない。 |
| `2026-10-03 Async Tasks.md` | 完了 | 2026-10-04 に `Obsolete/` へ移動済み（`dac3fd78`）。全項目を `2026-10-04 Async Tasks.md` へ移管したものとして閉鎖を記録（同書が置き換えると明記）。本文は変更なし。 |
| `2026-10-03 Async Tasks2.md` | 完了 | 同上（`dac3fd78`）。第二版の改善案は `2026-10-04 Async Tasks.md` に統合済みのため、全項目を移管として閉鎖を記録。本文は変更なし。 |
| `2026-10-06 G75 Common Ownership Analysis C.md` | 取り込み済み | 2026-10-06 取り込み（S1–S9）。§7.6.3、§8.1.1、§8.1.2、§8.9、§8.10（Semantics cases 新設）、§13.5.5.1、§15.3.5、§15.6.4、§23.3.6.4、§23.3.6.5、付録 E（Semantics case）。S7 は診断コード（仕様文なし）。実装は U0–U6（PLAN G75）。原稿は固定。 |
| `2026-10-06 G75 Common Ownership Analysis.md` | 完了 | 計画 A。2026-10-06 に計画 C が置き換え（U0–U7 の共通モデル再設計は採用せず、ケース実行で代替）。`Obsolete/` へ移動（本文は変更なし）。 |
| `2026-10-06 G75 Common Ownership Analysis B.md` | 完了 | 計画 B。2026-10-06 に計画 C が置き換え（`W` への `o_s` 付与と単一パスの条件付きルートは採用せず、`o_b` アクセサとケース実行で代替）。`Obsolete/` へ移動（本文は変更なし）。 |
| `2026-10-17 Unlabeled Exit from Do.md` | 完了 | 案 A。2026-10-20 に案 B が置き換え（対象の決定規則は案 B に移管、結果を捨てる `do` へのラベルなし `exit` の受理は不採用）。`Obsolete/` へ移動（本文は変更なし）。詳細は 2026-10-20 の節。 |

## Design

| 文書 | 状態 | 取り込み先・証跡 |
| --- | --- | --- |
| `2026-09-20 UTF-8 Formatting and String Interpolation.md` | 取り込み済み | `spec/utf8-formatting.md`、第 2、4、7–8、12–13、15、17、21–22 章、付録 A/D/E/F、SPEC 宣言索引。原稿は固定。 |
| `2026-09-13 Dependencies and Artifacts.md` | 取り込み済み | 第 18 章、§20.8、§21.3（旧 PLAN_HISTORY の記録索引） |
| `2026-09-13 Testing.md` | 取り込み済み | §6.5.1、§17.5、§18.8、§20（同上） |
| `2026-09-17 Documentation Comments.md` | 取り込み済み | §2.3.1、§2.3.6、付録 A.21（同上） |
| `2026-09-19 Documentation Markdown.md` | 取り込み済み | §2.3.4、付録 A.21（同上） |
| `2026-09-21 Origin System Redesign.md` | 取り込み済み | 第 15 章（PLAN_HISTORY 2026-09-21） |
| `2026-09-22 Optional Types Try and Explicit Discard.md` | 取り込み済み | §14.2.4、第 17 章（PLAN §3、STATUS §3.1） |
| `2026-09-25 Places Borrowing and Iteration.md` | 取り込み済み | 2026-09-26 取り込み。§2.5.1、§3.2.3、§3.3.6、§3.4（§3.4.1 新設）、§3.5（§3.5.3 新設）、§3.6.2、§3.8、§4.5、§4.6.1、§4.6.3–4.6.4、§4.6.6–4.6.8、§4.6.9（新設）、§4.7.3、§4.7.7、§6.1、§6.1.2、§7.1（§7.1.1 新設）、§7.3、§7.6.2、§8.4、§8.4.3（§8.4.3.1–2 新設）、§8.4.4–8.4.5、§8.4.7、§8.4.9、§8.9–8.10、§9.5、§9.6.1.2、§10.2（§10.2.1 新設）、§10.3、§10.6、§10.8–10.9、§11.1、§11.2.3、§12.2、§12.4.1、§12.4.4、§13.1、§13.4、§13.5.1、§13.5.3、§13.5.5（§13.5.5.1 Dereference 新設）、§13.5.7、§13.7、§14.6.1–14.6.2、§14.8、§14.8.1–14.8.3、§15.1.3、§15.1.5–15.1.6、§15.6.3、§15.6.7、§15.7、§15.9、§16.3.2、§18.7.2、§21.1.5、§21.2.4、§21.3.3.1、§21.4.4、§21.5.5、§22.1（§22.1.2 新設）、utf8-formatting §4、付録 A.4/A.10/A.13/A.19/A.22/A.23（新設）、D、E、F、SPEC.md 索引。設計資料 `2026-09-25 Storage Provision and Projection.md`、`2026-09-26 Places Borrowing and Iteration Review.md`、`Changes/2026-09-24 Complete Types and Static Contracts.md`、`Changes/2026-09-25 Shared Place Results.md` は本文書経由で反映済み（固定） |
| `2026-09-26 Semantics-Generic Follow.md` | 取り込み済み | 2026-09-27 取り込み。§3.4.1、§3.5.3、§7.3、§8.1.2、§8.9、§10.2、§13.4、§13.5.5.1（Pair layers 新設）、§14.6.2、§14.8.1、§15.1.6、付録 A.23、D、E、SPEC.md 索引。原稿は固定。 |
| `2026-09-29 Diagnostics.md` | 取り込み済み | 2026-09-30 取り込み（旧 `Plan/DIAGNOSTICS_PLAN.md`、D0）。§23.2、§23.3.2–§23.3.4、§23.3.6（新設）、§23.4.7、§23.5、SPEC.md 索引、付録 D・E、`docs/dev/DIAGNOSTICS.md`（新設：内部モデル・共通規則・移行規則・評価・改善手順の詳細）、AGENTS.md（Diagnostic Development Workflow）、`docs/dev/prompts/implementation-execution.md`、PLAN の Diagnostics track（D0–D4）。取り込み時にユーザーが採用した修正：仕様先行と D0 での凍結、表示方針に依存しない公開診断、フェーズ単位の一つの退避規則、Faulted を `CheckFaulted_Kd` 一件で説明、JSON は準備のみで公開出力しない、D2a/D2b 中の P31 停止、要求（Requirement）への用語統一、Context と順序の規則。実装は D1 以降。原稿は固定。 |
| `2026-09-28 Language Server and Compiler Services.md` | 取り込み済み | 2026-09-28 取り込み（旧 `LSP_PLAN.md`）。第 23 章（新設）、SPEC.md 索引、§20（コンパイル構成）、付録 D、E（`7d4bae75`）。実装は `68e91287`、`b330c039`、`39663352`。原稿は固定。 |
| `2026-10-01 Integer Arithmetic and Conversions.md` | 取り込み済み | 2026-10-01 取り込み。§2.5.1、§3（分類図）、§3.1、§3.1.1.1（新設）、§3.5.1、§3.5.3、§3.8、§8.4.7.3、§10.2.1、§12.3.1、§12.3.4、§13.1、§13.2、§13.3、§13.4、§13.4.1、§13.5.1–§13.5.3、§13.5.4（§13.5.4.1–4 新設）、§13.7.2、§14.8.1、§17.3.1、§17.3.4、§22.1、§22.5.4、utf8-formatting §4.2・§5.1、付録 E・F、SPEC.md 索引、impl §21.5.3、testing-profile、`docs/LIBRARY.md` §1.1・§1.4、`docs/STYLE.md` §3.4、`docs/GUIDE.md`、`docs/examples/ElementUpdates`。同日の前稿「Wrapping Integers」「Integer and Float Bit Conversions」（`659d0db7` で追加）は本稿に統合され、`bff31c91` で削除された。提案 §10.2 の Dictionary ハッシュ化は別提案（未作成）へ移管。実装は PLAN の P42。原稿は固定。 |
| その他の 2026-09-10 〜 2026-09-20 の設計文書 | 取り込み済み | 2026-09-14 の SPEC 分割時点で反映。個別の証跡は git 履歴（`git log -- SPEC.md spec/`） |

## Decisions と Obsolete

`Decisions` は判断の記録、`Obsolete` は取り込まれずに閉じた文書であり、いずれも固定。仕様への取り込み対象ではない。`Decisions` には新しい文書を加えず、「行わない」と決めた判断は `docs/SETTLED.md` に記録する。`Obsolete` にあった試作ファイル（`.kimi`、`.token`）は、2026-10-02 に `Sketches/` へ移した。

## Review note: Redesign Ranges B (2026-09-30)

The frozen `Changes/2026-09-29 Redesign Ranges B.md` remains unchanged. Its §§2.6.2, 3.5 and 3.6 proposed two `tryGet` overloads. The subsequent formal-specification revision in `278a3091` retained `tryGet<P>` for positions and `trySlice<R>` for ranges (SPEC §4.6.6 and STYLE), because Constraints and return Types cannot distinguish their otherwise identical overload signatures (§9.1). Appendix A.13 now uses those names too. This records the later revision, not a change to the frozen proposal. SPEC §4.6.2 also clarifies that the no-arithmetic/no-Comparable rule applies to non-integer positions; integer positions retain integer operations. The incomplete follow-up audit and outstanding proposal §3.4 diagnostic requirements are tracked in `docs/dev/RANGES_REVIEW.md`.

Follow-up intake (2026-09-30): proposal §3.4's diagnostic requirements are explicit in SPEC §4.6.1 (qualified Kimi Type display and conditional range-shape advice, with body verification before automatic repair) and §4.6.3.4 (selected iteration entry, boundary Types and the resolution/conversion repairs). Hover remains a required display behavior when provided, not a claim that the current diagnostic-only language server implements hover. The frozen proposal and its closed disposition remain unchanged.

Second review (2026-09-30): the frozen proposal remains unchanged. Its §5 listed §15.1.3, which the intake had left assuming `isize` literal indexes; §15.1.3 now states that a ConstantIndexExpression, as a literal-only key, must fit its `i32` Type, and that a typed index such as `3_000_000_000@isize` forms no Move Path (proposal §2.4.2, §4.3, §4.4). The intake also changed §13.2's prefix `^` row without listing it. Proposal §2.2 rules 3 and 4 (a range means the same wherever it is used, retains no Origin or Loan and has no Comparable, arithmetic or implicit conversion) are restored for ranges in §4.6.3; §4.6.3.4 applies the proposal §3.4 condition that an automatic repair needs a verified body; §17.4.4 states that a warned try operation returns `None`; and utf8-formatting §4.2 no longer calls a `FromEnd` offset "as written". §4.5 no longer says a shared view needs explicit slicing only.

Diagnostics review clarification (2026-09-30): the frozen `Design/2026-09-29 Diagnostics.md` remains unchanged. Its prerequisite model (§4.3), also recorded in `docs/dev/DIAGNOSTICS.md` §4.3, is explicit in SPEC §23.3.6.4: a prerequisite identifies a check independently of codes and must account for every Error at that check. A direct Error cannot hide an unresolved or cyclic Error at the same check.

## Proposal lifecycle

1. Create every dated proposal, whether a change or a design, in `docs/proposals` when explicitly instructed. Unfrozen draft content also requires explicit instructions to edit.
2. Incorporate finalized content into `docs/SPEC.md` and its referenced chapters. Update this register in the same commit, identifying the integrated proposal sections and target specification sections or commit. Do not wait for implementation or test completion.
3. If proposal items remain unresolved, use 一部取り込み and list both the integrated scope and the open items. Freeze the integrated scope immediately; explicit instructions may authorize edits to the remaining content only.
4. Close the whole file when every proposal item is recorded as incorporated, rejected with a reason, or transferred to an identified separate proposal. Record closure in the same commit as the final disposition and any final specification changes; the whole file is frozen at that point. Use 取り込み済み if any item was incorporated, otherwise 完了. In the same commit, move the file from `docs/proposals`, or from `docs/implementing` once Rule 4 of [its README](../implementing/README.md#rules) is met, to `docs/archive/Changes` (取り込み済み) or `docs/archive/Obsolete` (完了), rewriting only relative link targets, in the file and in files that link to it, so that each still resolves to the same file. Transferred items are tracked in the destination proposal and no longer prevent closure of the source file.
5. Preserve frozen text, including typos. Append corrections and explanatory notes here, identifying the affected file and scope. Make later specification changes in the formal specification and create separate draft files for new proposals. This register remains editable for status updates and appended notes; it is not frozen with the proposal files.

### 2026-10-06: Callable effects and completion of Async intake

- `2026-10-04 Callable Effect Bounds.md`: 取り込み済み. §§1–3 are incorporated in SPEC §8.4.10.7, with §8.4.10.1–.2 and §8.6–.7 updated; §4 maps to §7.4, §10, §12.4.4.2, §15.6.4, §18.7.2, §23, Appendix D/F and STYLE §2.2; §5 is the implementation/test scope of this session. §6's rejected alternatives are retained as the boundaries of §8.4.10.7 and Appendix D (no inferred declarations, effect-based overload selection, new effect vocabulary or erased Function bounds). All scope is frozen; moved unchanged to `Changes/`. Intake does not imply implementation completion.
- `2026-10-04 Async Tasks.md`: the previously open §12 is incorporated in SPEC §22.1.3.7 (operations, cancellation, obligation 6, result delivery, synchronization, static initialization and deferred extensions), §15.2.4 (Transferable), §8.4.10.2 (static rc/Weak authority), §22.2.3, IMPL §21 and LIBRARY §8. §12.8's foreign effects, per-thread I/O and cross-thread channels remain explicit deferred designs in Appendix D.2. Clarifications: hidden input payloads fail Transferable; signatures alone do not store hypothetical values; R has no transfer bound because worker access ends at join; cross-thread static wait cycles may deadlock, without an additional detection guarantee. The earlier §12-open note is superseded; all proposal text remains unchanged and frozen, and the file is moved to `Changes/`.
- User instruction defers **all Async implementation**, because the design may change: the A1–A4 plan is transferred from PLAN to Appendix D.5.2, alongside subsequent task/worker stages. No Async syntax, runtime or Transferable implementation is part of Callable effects. Existing frozen scope is not reopened. The proposals' historical status lines describe their original state; this register records closure.

### 2026-10-07: Callable and local-region implementation intake

- `Proposals/2026-10-06 Callable and Local Region Implementation Plan.md`: 一部取り込み. §3 (D1) is integrated in SPEC §7.6.4 / §22.5.1 and IMPL §21.4.2 before N27c implementation; only this scope is frozen. The actual indirect invocation supplies standard-operation Abort context, separately from immutable entry context and erasure allocation. U1–U10 implement existing rules within the verified STATUS boundaries; final Unit/Session evidence and fixed allocation/scaling measurements are recorded in PLAN_HISTORY (2026-10-07). No additional normative change was needed. Proposal §7.5 remains open for composition through G65 premise-only fixed-input retention: the four InputDependentValueCallTest reproducers stay located UnsupportedBinding until argument Loans are retained for the fixed Origin region; PLAN records that next action. This boundary is not claimed complete. Only §3 is frozen; the proposal text is unchanged and remains in Proposals until every item has a disposition.

- `Changes/2026-10-07 Constructor and General Type Inference.md`: 取り込み済み (2026-10-07). §§1–2.2 are integrated in SPEC §8.1.3 / §10.1 / §10.8 / §10.8.1; §2.3 in §7.3.1 and the pre-filter check of §10.1; §§3.1–3.2 in §6.2.3.2 / §9.6 / §10.8.1; §§3.3–3.4 in §6.2.3.2 / §10.8.1 and their examples; §4 in IMPL §21.3.1.1; §5 in SPEC §23.3.6.5 and dev/DIAGNOSTICS; §§6–7 in dev/PLAN (U0–U6), CODEMAP and the verification/measurement obligations of IMPL §21.3.1.1; §8 is this integration mapping. SPEC.md links the owning sections. The proposal's restriction to editing itself described its drafting stage; this explicit intake supersedes that historical work scope. All contents have a disposition and the unchanged text is frozen and moved from Proposals to Changes. Formal integration does not claim implementation or verification completion; STATUS/PLAN retain that boundary.

### 2026-10-08: Generic default instantiation clarification

- `Changes/2026-10-08 G82 Generic Default Context Repair Plan.md`: 取り込み済み (closed 2026-10-09). §3.4 is integrated in SPEC §7.2.3 (b75a1de2) as a cross-reference to the existing §8.10 rule; it changes no acceptance. §§1–3 (purpose, evidence and oracle) are the basis of that intake and of the repair classification. §§4–5 and the U0/U2–U7 units of §6 are implemented without further language change (the interpretation context, composed substitution, proof anchor and context-resolved consumers; PLAN_HISTORY G82 entries). §7's generated replica matrix and measurements are `GenericDefaultTest.ReplicasAgreeWithTheirBody` and `Benchmark --generic-defaults`; §8's decision (inline replicas kept, instance evaluation deferred with reopening triggers) is recorded in SETTLED; §9's conditions are evidenced by the U8 Session and `artifacts/verify/g82-u8`. §§10–11 are fulfilled by this closure. No item was rejected or transferred. The whole file is frozen and moved unchanged from Proposals to Changes; integration does not imply general generic-default support beyond the verified matrix.
## 2026-10-07 — Virtual Override

- **取り込み済み:** [Virtual Override](Changes/2026-10-07%20Virtual%20Override.md). The whole proposal is frozen and moved unchanged from Proposals to Changes. Integration is complete; compiler implementation and verification are separate and remain in progress (PLAN G81).
- §§1, 3–6: SPEC §6.2.4 and `spec/virtual-dispatch.md`, with references/corrections in §§2, 7–10, 12, 15–16, 24 and Appendices D/E/F. Original slot contracts, preserved inherited groups, direct-base calls, Owned erasure, independent OCC proofs, public effect bounds and slot-based conformance are incorporated without adopting runtime Contract Views.
- §2: SPEC §§3.5, 10.8, 13.5.3/13.5.8 and 22; shared operation selection, independent object-input inference, Never, acquisition and retained factory APIs. STYLE/LIBRARY describe the same public creation contract.
- §§7–8: IMPL §21.2.2 and `impl/virtual-dispatch.md`; SPEC §§18.7.2 and 23.2 plus the virtual semantic records. Header/handle size, slot-prefix layout, shared dispatch/creation, dependencies, diagnostics and invalidation are incorporated.
- §9: accepted execution and verification sequence remains in the frozen plan, tracked by PLAN/STATUS and repository verification rules. Existing task/CSP and OCC dependencies are explicit, not removed from completion conditions. §10: the integration mapping is fulfilled by this entry. No normative item was rejected or silently deferred; unsupported implementation paths do not narrow the specification. SETTLED contained no conflicting adopted decision.
- Intake clarification: the proposal's alias cases use existing Container aliases and resolved target identities; they add no transparent source Type-alias syntax, which remains deferred under SPEC Appendix D. The shared adaptation table is unchanged; this avoids implicitly adding an unrelated declaration concept.
- C1 clarification (2026-10-08): proposal §2's shared adaptation rule also replaces the stale `@s` acquisition summary in SPEC §8.9. `@s`, `@s/T` and `@Type` select through §13.5; value cases use ordinary Copy, explicit Move or temporary transfer, and borrow cases use Borrow/Reborrow. This removes a conflicting blanket Copy requirement without adding an exception. The frozen proposal is unchanged.

- Header clarification (2026-10-08): SPEC virtual-dispatch §2 defines the common bound premise environment used before input matching, explicit Contract qualification for names it cannot identify, and selected-premise result/Origin completion. This resolves the circular dependency between unqualified associated names and target selection without candidate-specific name guessing or condition-based overload ranking. Normalized associated Types govern correspondence and shared Item/entry signatures. The frozen proposal is unchanged; this is a bounded local-reasoning rule, not a replacement of unsupported language forms by implementation limits.

## 2026-10-08 — LSP Hover Improvements

- `Changes/2026-10-07 LSP Hover Improvements.md`: 取り込み済み. §§1–2 are integrated in SPEC §23.4.11.2–3 (container, contract, provenance, source footer and heading rules); §3 in §23.4.11.1–3 (locals, parameters, complete Types, Semantics, Core/View target and classified parameter items); §4 in §23.4.11.1–2 (parser-established operations and token ownership); §5 in §23.4.11.3–6 and dev/PLAN H1–H4 (limits, agreement, reuse and verification); §6 is fulfilled by this mapping and SPEC.md's navigation. The explanations defer to existing §§3, 5 and 13.5 without changing language legality. Every item is incorporated; the proposal is moved unchanged to Changes and frozen. Integration does not claim compiler support or completed verification. The existing settled scheduler decision is preserved.
- Intake clarification: a complete generic Type parameter does not establish concrete owner Semantics or a concrete Core. Its declaration and constraints remain visible without a guessed value; normalized Semantics/target pairs retain their `s/T` spelling. This follows Explicit Semantics and Local Reasoning and adds no new language rule. Runtime Contract Views remain deferred by §8.5 and Appendix D; their required Hover presentation is not an implementation claim.


## 2026-10-08 — Actual fixed-Origin Loan retention

- `Changes/2026-10-07 G65 Fixed Origin Loan Retention Implementation Plan.md`: 取り込み済み. The user-approved revision replaces unconditional fixed-region pinning with actual Loan transport to public-contract results and storage, followed by ordinary last-holder recovery. §§1–3 map to SPEC §15.6.4, existing §15.6.3 acquisition/reborrow rules and IMPL §21.2.4 (no runtime Loan/ABI change); SPEC.md supplies navigation. §§4–6 map to the shared implementation, tests and measurements named in CODEMAP, STATUS and PLAN G65; detailed evidence belongs in PLAN_HISTORY and verification artifacts. All items are incorporated or assigned to the independent G65 boundaries identified in §1. The finalized proposal is moved to Changes and frozen; integration is independent of implementation verification.
- Correction to the 2026-10-07 Callable/Local Region intake above: its §7.5 fixed-input retention prerequisite is fulfilled by this rule, not by keeping Loans for an entire fixed Origin. Its four original reproducers remain as regression inputs with contract-based valid/conflicting outcomes. The older proposal's frozen §3 and text are unchanged; this entry supersedes the earlier description of that prerequisite.
- Rationale: one Loan propagation rule serves local fits, calls, stores and cleanup. Published contracts determine possible destinations; Origin proof spelling never changes storage identity or authority. This preserves Local Reasoning and Explicit Semantics without adding runtime bookkeeping or a second lifetime rule.


### 2026-10-08 — Developer audit record locations

The earlier `docs/dev/RANGES_REVIEW.md` reference records a historical checkpoint. Its pending intake was completed in `ae55e615`, with second-review corrections in `d7ba81f5` / `f4a9c43b`. The user-requested developer-document cleanup retires that working-tree report; [PLAN_HISTORY](PLAN_HISTORY.md#ranges-audit) links its immutable full text and verification evidence, and [DIAGNOSTICS §11](../dev/DIAGNOSTICS.md#11-audit-findings-d1) retains residual findings. This location note changes no specification or proposal disposition and leaves frozen proposal text unchanged.

## 2026-10-08 — Bounded associated-Type inference

- `Changes/2026-10-08 Bounded Associated Type Inference and Implementation Plan.md`: 取り込み済み. §§1–4 and §8.2 map to SPEC §8.4.3/§8.4.5/§8.7 and `spec/associated-type-inference.md` §§1–5; boundaries also update arithmetic Contracts and Appendices D/E/F. §5 maps to that chapter §6, SPEC §18.7.2/§23.4.11 and Hover's shared source/provenance rules. §§6–7 map to `impl/associated-type-inference.md`, IMPL Appendix A.16 and PLAN G84/U0–U4. §8.1 is fulfilled by these changes, SPEC/IMPL navigation and STYLE; LIBRARY needs no change because no public declaration changes. CODEMAP, examples, STATUS and implementation evidence are updated with verified compiler units. The whole proposal is moved unchanged to Changes and frozen; its historical drafting-only/status statements do not describe this later intake. Integration does not claim completed implementation or tests.
- Rationale: one declaration-completion rule reuses ordinary identity, matching and proof. Frozen nominal units prevent order-dependent chaining, source-premise checks prevent evidence escape, and complete Types retain Origins. Explicit and inferred contracts share representation. No new syntax, runtime behavior or general constraint search is introduced. SETTLED has no conflicting adopted decision.

- 2026-10-08 associated-Type inference follow-up: SPEC §8.4.8.2 now explicitly separates path-wide associated binding completion from requirement-specific compatibility premises, removing the older blanket wording. This clarifies the intake of proposal §§3.1/3.4 without changing frozen proposal text.

## 2026-10-09 — Origin proof universe

- `Changes/2026-10-08 G74 Origin Proof Solver Implementation Plan.md`: 取り込み済み (closed 2026-10-09). §6 S1 is integrated in SPEC §15.3.6 (a98337da): entailment is independent of premise order and repetition, and every consequence is derivable from the Origin expressions of the query and the premises with their subexpressions; it changes no acceptance, since U2–U3 express every catalog rule (I1–I5 and R1–R5, pair-layer admission included) as plain edges of one environment, the SPEC-rule oracle agrees with the closure, and the whole Functional suite agreed with the previous search. §§1–2 are the evidence of U0 (`artifacts/benchmarks/g74-u0`). §3 is implemented by U1–U5 (PLAN_HISTORY G74 entries): §§3.1–3.2 by pure, version-checked proof with fits owning initializer bounds; §3.3 by `OriginPremiseRule`, R5's basis being the well-formedness of a borrow Type (§15.6.1) whose region is inferred (§15.6); §§3.4–3.5 by one environment and closure per request, where *not ready* is a construction that nests beyond its bound and no request met an incomplete enclosing contract; §3.6 by the closure's first-reach witnesses; §3.7 by the per-closure assertions and linear environment growth; §3.8 by `OriginDischarge` and one verdict per obligation, `WellFormed` remaining the record-source classification; §3.9 by query-local environments. §3.10 stands. §§4–5 are executed: workloads A–G in `OriginProofWorkloads`, H in `OriginPremiseLifecycleTest`, the oracle and metamorphic properties in `OriginPremiseClosureTest`, extraction in `OriginPremiseCatalogTest`, and the comparison-mode runs of U3 and U4, after which U6 removed the mode and the previous search. §7 is evidenced by the final G74 Session; §8's triggers are recorded in PLAN G74; §9 is fulfilled. Two capabilities are rejected with reasons: §3.6's evaluation under hypothetical edges, which the plan itself leaves unused, and reusing one closure for failed-operand selection, which runs only on the failure path with one bounded closure per operand and would need a second judgment entry with a precomputed proof. Nothing is transferred. The whole file is frozen and moved unchanged from Proposals to Changes; integration does not imply support beyond STATUS.

## 2026-10-09 — Element Place borrowing

- `Obsolete/2026-10-08 G59 Element Place Borrowing Implementation Plan.md`: 完了 (closed 2026-10-09). An implementation plan with no specification change: its §4.1 finds the observed behavior inconsistent with existing rules, and none was integrated. §§1–5 (problem, contracts and design D1–D7) are implemented by U0–U7 (PLAN_HISTORY G59 entries): element routes for parts of Array, Slice and runtime fixed-array elements, owned or through references, path-based capability, and an unconditional emission check against snapshot borrows. §§6–8 are executed; §9's criteria are evidenced by the units' Unit runs and the final G59 Session (PLAN_HISTORY). §10's F1/F2 are outside the plan by its own scope and remain tracked in PLAN G59. No item was rejected or transferred to another proposal. The whole file is frozen and moved unchanged from Proposals to Obsolete; closure does not imply support beyond STATUS.

## 2026-10-09 — Input well-formedness at uses

- `Proposals/2026-10-09 G34 G73 G80 Fix Plan.md`: 一部取り込み. Scope W1 (§6.3; F1 and the §15.6.4 item of F24) is integrated in SPEC §15.6.4 step 3 (the intrinsic well-formedness of every instantiated parameter Type is proven at the use against the caller's facts, and the fresh regions are solved so that it holds wherever the arguments allow), §15.6.1 Location and No cascade (the record is located at the argument; an argument whose fit fails is no instance of its parameter Type, so that Type's well-formedness is not judged there) and §23.3.6.5 (`wellFormed` at the argument, a Type's own clause `declared`, and a `borrow` end that another argument supplies related at that argument's Borrow); only this scope is frozen. Two deviations from the §6.3 wording: the callee's parameter Type occurrence is not a related location (diagnostic enrichment left to a diagnostic review), and the No-cascade exception above is added. G80-S, G73-S, G34-S and the implementation units remain open.
- Rationale: §15.3.7 already made intrinsic well-formedness a definition premise and a use-site obligation, but §15.6.4 named only the result Type, and calls whose fresh region is shared between an input's inner position and another input read dead locals. The rule keeps a call's legality decidable from the callee's published contract (Local Reasoning), states the obligation where call semantics are specified (Explicit Semantics), and locates each failure at the argument whose instantiated Type fails, without a derived record for an argument that does not fit (Compiler Server Protocol).
- `Obsolete/2026-10-09 G34 G73 G80 Repair Plan 2.md`: 完了 (closed 2026-10-09). An independent alternative to the fix plan above for the same PLAN items. Seven judges preferred the fix plan and the user adopted that plan as the base. The alternative's cross-cutting invariant list and its finding that exclusive receiver proofs need a staged Binding/ownership lifecycle are transferred to the fix plan (revision 2, §2.4 and §3.5). Every other item is superseded by the fix plan's units, which own the same findings. Nothing from it was integrated into the specification.

## 2026-10-09 — Pair-slot premises

- `Proposals/2026-10-09 G34 G73 G80 Fix Plan.md`: 一部取り込み, scope G34-S added (§6.2 items 1–3 and the §6.5 G34 entries). §6.2.1 is integrated in SPEC §15.6.5 (in a body with pair binders, well-formedness premises are those of each Semantics case's Types, a pair layer's outer-Origin slot, `o` included, exists only in its binder's admitted cases with an outer Origin, and a relation is Proven only from premises that hold in every case that requires it, with the `pick` example); §6.2.2 in the §15.6.1 Advice bullet (an end that is a pair binder's implicit outer Origin is never written into Advice; the Advice suggests an annotation `s/T during name`, an owned or Copied value, or a bound by an existing borrowed input); §6.2.3 in §8.4.3.1 (a pair layer publishes its slot's formation conditions only for those cases, which a use proves in the cases of its substituted binding). SETTLED records the two §6.5 G34 entries. §6.2.4 (F25, §15.3.5) is deferred to PLAN G86. Only this scope and W1 are frozen; the implementing units are G34-2/G34-4 (§15.6.5), G34-7 (§15.6.1) and G34-9 (§8.4.3.1).
- Rationale: these are clarifications. Per-case validity already follows from §8.1.2, §8.10 and §13.5.5.1, so F2 and F14 are mismatches against existing rules; the texts make the premise side visible where relations are judged (Explicit Semantics), keep a generic body's legality decidable from its declarations without favorable instantiations (Local Reasoning), and give an unwritable Origin an Advice that can be applied (Compiler Server Protocol). No §8.1.2 or §13.5.5.1 example contradicts them.

## 2026-10-09 — Implicit constructors, compiler-managed Types and inherited bridges

- `Proposals/2026-10-09 G34 G73 G80 Fix Plan.md`: 一部取り込み, scope G80-S added (§6.1 items 1–4 and the §6.5 G80 entry). §6.1.1 is integrated in SPEC §6.2.3.6 (existence by the omitted base clause's selection; ordinary selection from the derived declaration under its Constraints; no constructor for no applicable or an ambiguous candidate; an Unknown premise leaves the selection unproven, reported at a construction, with dependent syntheses derived; behavior as `init() => ()`; generic structures; the `Tally`/`Picked` example), §6.1.2 in §6.2.3.3, §6.1.3 in §22.1 and §6.1.4 in §11.4.2. SETTLED records the conditional implicit constructor. Only this scope, W1 and G34-S are frozen; the implementing units are G80-P1–P4 and K0–K4.
- Deviation from §6.1.3: LIBRARY §3.5 lists no `Dictionary<K, V>.init()` (only `[:]` and literals), so the premise of keeping it does not hold. SPEC §22.1 states that a compiler-managed Kimi Type has exactly the constructors its Kimi declaration declares and that an empty Dictionary is written `[:]`; G80-K1 moves the three `CallReservationTest` rows that call `Dictionary<i32, i32>.init()` to `[:]`. One canonical form for an empty Dictionary upholds Principle 1.
- Rationale: the old §6.2.3.6 left the access context, the selection rule, conditional premises and invalid bases open, and its "generic obligations are retained until instantiation" contradicted §8.4.8.2 and §8.10; §22.1 did not say which constructors a compiler-managed Type has (F23); §11.4.2 did not name an inherited bridge's receiver. The texts decide constructor existence from declarations (Local Reasoning), state the inherited bridge's receiver and premises (Explicit Semantics), and route Unknown and invalid-base failures to one located problem with derived dependents (Compiler Server Protocol).
- Note (G80-K0 implementation, 2026-10-09): SPEC §8.4.8.2 now states when an Unknown premise can affect selection: an applicable candidate that is strictly best (§10.4) with every candidate whose applicability is unproven compared as though applicable is selected; otherwise the decision is deferred. This makes the existing deferral rule locally checkable (F26); §6.2.3.6 refers to it unchanged. No proposal text is frozen by it.
- `Proposals/2026-10-09 G34 G73 G80 Fix Plan.md`: 一部取り込み, scope G73-S added (§6.4 items 1–4 and the §6.5 G73 entry). §6.4.1 is integrated in SPEC §4.7.2 (the repeating row cites §4.7.4, and zero allocates nothing); §6.4.2 in §4.7.4 (`init(repeating: v, count: n)` behaves as `init(capacity: n)` followed by `n` appends of a Copy of `v`: `v` acquired once even when `n` is zero, a negative `n` Aborts before any element is placed, at most one allocation, no exact capacity promised); §6.4.3 in the §4.7.5 "None" row (Array `init(capacity:)` and `init(repeating:count:)`; the general rule for every §4.7.2 member remains a separate decision); §6.4.4 in §22.1.2.5 (repeating construction reserves through `init(capacity:)`, places the Copies with `Raw.initialize` and publishes the length through `setArrayLength`). SETTLED records the §6.5 G73 entry, citing §22.1's synthesized definitions with identical contracts. STATUS records that the constructor is specified but not declared. Only this scope, W1, G34-S and G80-S are frozen; the implementing units are G73-1–G73-4.
- Note (G80-C, 2026-10-09): the G80 units S, P1–P4 and K0–K4 are complete; the §3.5 boundary transfers to the PLAN OCC-X row with its staged-lifecycle design input. No further proposal text is frozen by it.
- Note (G73-C, 2026-10-09): the G73 units S and 1–6 are complete; the optional G73-6 ran and its gate held (capacity construction uses the same constructor link, O2 inlines it). No further proposal text is frozen by it.
- `Changes/2026-10-09 G34 G73 G80 Fix Plan.md`: 取り込み済み (closed 2026-10-09). Its specification items are integrated by the W1, G34-S, G80-S and G73-S entries above, with the G80-K0 note. §8's units are executed (PLAN_HISTORY): U0, W1, G80-P1–P4, G80-K0–K4 and G80-C; G73-S, G73-1–6 and G73-C; G34-S, G34-1–9 and G34-C. Transferred: the G80 exclusive remainder (§3.5) to PLAN OCC-X; the function-reference K0 gap to PLAN G10; F22 (G34-10) to PLAN G10 with its trace (enum-case construction completes an unbound header slot from the local's initializer Origin solution, while a constructor forms its declaring Type with the open slot and fails selection); F25 to PLAN G86. Deviations: G34-10 takes neither the root fix nor the located Unsupported conversion, since the failing selection offers no reliable detection point; A.15 runs with an inferred ref instance, since its written Type argument's omitted Origin is the same G10 limit; G34-6 also derives a read of an unformed Field, and G34-8 also derives a use whose Constraint fails on the conformance. §16 lists observations outside the plan, which are not plan items. The whole file is frozen and moved unchanged from Proposals to Changes; integration does not imply support beyond STATUS.

## 2026-10-09 — Debugging approach

- `Obsolete/2026-10-07 LLDB Debugging and Implementation Plan.md`: 完了 (closed 2026-10-09). The user chose a Kimi-owned debug adapter on the Win32 Debug API, planned in `Proposals/2026-10-09 Kimi Debug Adapter Plan.md` (new plan). Nothing from this proposal was integrated into the specification. Dispositions by section:
  - §1: the intake order is transferred (new plan §1.2): a prototype before P38, then intake after its results, with Appendix D, PLAN, STATUS and INTEGRATED in the same commit. The (A)/(B) layering and the "(A) only" fallback are rejected. The Kimi adapter owns both generation and debugging, so no separate debugger layer remains.
  - §2.1: rejected. The Kimi adapter owns DAP, the session, display and Windows process control, instead of LLDB, lldb-dap and the official extension.
  - §2.2: transferred with changes (new plan §§2.1–2.2). Output goes to the Debug Console, and interactive stdin is deferred. Ownership/Loan visualization and partial display after a partial Move stay out of scope (§2.2).
  - §2.3, row by row:
    - The CodeView/PDB format is transferred (§6.1, §6.4).
    - The DWARF-in-PE fallback is rejected, because the adapter reads PDB on Windows.
    - Names and identifiers become debug names (§6.1, §6.3).
    - The `ref`/`uniq`/`raw` distinction and the basic-type name table move to the side table's views (§7, §8.9).
    - The formatter medium, debug component source, Python, stdio route and official-extension version rows are rejected, because no LLDB component is used.
    - Among the checks: object invariance (1) → §6.5; line 0 (2) → KD0-P2 and §6.2; Pause positions (6) → §8.5 (KD-Q3); stopOnEntry (6) → §9.1; hover by variable path (5) → path expressions (§8.10); closure locals (8) → §2.1 and the KD7 scenarios.
    - The sourceMap (3), name-breakpoint (4), lldb-dap environment (7) and clean-machine (9) checks are rejected for the same reason. Abort stops are handled inside the adapter (§8.6).
  - §3: transferred with changes (§5):
    - `DebugInfo` is CLI-only and limited to O0; `.kimiproj` support is deferred as KD-Q8.
    - `debug` and `debugInfo` fields are written only when they differ from the default.
    - `optimization` is no longer a launch key.
    - The rejection of settings for `run <path.exe>` is transferred to new plan §5.2, which keeps it out of scope and records it as a PLAN issue at intake.
  - §4.1: the preamble (`EmissionModule` boundary, nothing collected when `DebugInfo=false`) and the table's logical `DIFile` paths with SHA-256, debug names, artificial runtime functions at line 1 and cleanup positions are transferred with changes (§§6.1–6.2, §10). Rejected:
    - logical paths for the whole IR and for Abort strings, because `DebugInfo=false` output stays unchanged;
    - DI type identity and the struct, internal-representation and enum DI shapes, because Kimi types are shown from the side table and DI types stay minimal.
  - §4.2: transferred with changes (§6.3):
    - When `DebugInfo` is true, every named binding has a fixed slot; only scalar parameters change machine code.
    - Validity is taken from the side table, with the final choice at KD7. Joins with uncertain initialization are unavailable.
    - A partially moved binding is unavailable as a whole, and `noinit` arrays are shown without a validity guarantee.

    Always-present slots are rejected, because `DebugInfo=false` output stays unchanged.
  - §4.3: transferred with changes (§6.5). DI-only invariance is checked by stripping DI from the same IR. Always-explicit `/opt` is rejected for the same reason as in §4.2.
  - §4.4: transferred with changes (§6.4). `-disable-auto-upgrade-debug-info` applies only when `DebugInfo=true`, and the readobj check joins the build-time link check.
  - §4.5:
    - Transferred with changes (§5.3, §6.4, §8.1): the PDB link line, `/pdbaltpath`, RSDS pairing and the publication order (temporary names, then PDB, EXE and record). The manifest/record `debug` and `debugInfo` fields are also transferred, written only when they differ from the default. Immutable records are transferred to new plan §5.3, which keeps them out of scope and records them as a PLAN issue at intake.
    - Rejected: record directories, the latest view, pins, collection, removal of fixed paths, `sources/` copies, `debugFormat`, the schema bump and the old-schema failure, and removal of O2 redaction. `DebugInfo=true` builds use a separate `Name.debuginfo.*` artifact set with a session lock; the new fields need no schema change; and `DebugInfo=false` output stays unchanged.
  - §4.6: rejected. The extension builds with the existing task, and the adapter verifies the build record like `run --no-build`.
  - §5.1: rejected. No debug toolchain component, `locate` or Python is needed.
  - §5.2: transferred with changes (§§8.6, 8.11, 9.1–9.3):
    - the existing `kimi` type, removal of `noDebug`, and the key rules;
    - `stopOnAbort` becomes the `abort` exception filter;
    - `stopOnEntry` stops at the first statement of the entry body;
    - `cwd` is decided by Kimi.

    LLDB-specific keys and the extension-dependency question are rejected.
  - §5.3: transferred with changes (§4.2, §8.1, §8.6): trust, selection, saving, building with the existing task, `DebugAdapterExecutable`, verification and Stop. The lldb-dap launch, `locate`, `--PinOwner` and `startDebugging` are rejected.
  - §5.4: transferred with changes. The stale-source notice and the `source` requests for library and package sources move to §§8.3 and 8.11; `justMyCode` replaces step-avoid (§8.4, §9.1).
  - §5.5: transferred with changes (§§8.5, 8.10–8.11). Pause now stops in the user's thread, and evaluation is limited to path expressions. `--no-lldbinit` is rejected, because LLDB is not used.
  - §§6.1–6.3: transferred with changes (§§8.8–8.9). The adapter implements the views from the side table.
  - §6.4: rejected. The adapter owns the views, and compatibility is checked with the side table's compiler identity.
  - §6.5: transferred (§11).
  - §7: replaced by KD0–KD9 (§11).
  - §8: transferred with changes (§10). Debugger scenarios run as ordinary functional tests in Session, on Windows only, with no opt-in category.
  - §9.1: replaced by new plan §14. Of the SETTLED candidates:
    - "no own DAP" and "no LLDB fork" are rejected by new plan KD-R1;
    - "no Kimigayo expression evaluation" is replaced by path expressions (§8.10) plus the Appendix D and SETTLED split in §2.2;
    - "no runtime initialization bitmap" is transferred to §6.3 (no runtime flags are read).

    The toolchain, `locate`, `debugFormat`, record and report rows are rejected for the reasons given for §4.5 and §5.1.
  - §9.2, row by row:
    - Transferred with changes (§5.2, §9.1): `run --no-build` verification, `run --` arguments, the `noDebug` migration, and Ctrl+F5 use of `debug`, `args` and `env` (without `optimization`).
    - The `run <path.exe>` row follows §3.
    - Rejected for §4.5's reasons: the fixed-path, old-schema, real-path and O2-redaction rows.
    - Rejected for §§4.1–4.3's reason (`DebugInfo=false` output unchanged): the IR logical-path, fixed-slot and explicit-`/opt` rows.
  - §10: background.
  - Any remaining item that depends on LLDB, lldb-dap, the build report or record directories, or that changes `DebugInfo=false` output, is rejected for the reasons above.

  The whole file is frozen and moved unchanged from Proposals to Obsolete; closure does not imply support beyond STATUS.

## 2026-10-10 — Compiler size reduction

The user adopted `Proposals/2026-10-10 Compiler Size Reduction and Single MIR Plan.md` (semantic tables, one MIR built once per definition, one location-only `Unsupported_Kd`, library algorithms in Kimigayo) and closed the two sibling plans written for the same request. The adopted plan is a working proposal; nothing is integrated into SPEC or IMPL yet, and its specification revisions are recorded here when each stage makes them. The 2026-10-09 Compiler Semantic IR and Responsibility Reorganization Plan was deleted by the user in `3f6897ab` and is replaced under decision D1; it is not restored.

- `Obsolete/2026-10-10 Compiler Reduction and MIR Plan.md`: 完了 (closed 2026-10-10). Superseded by the adopted plan.
  - §§1–5 (conclusion, survey, measurements, root causes, principles): transferred to the adopted plan §§0–4.
  - §6 and §8 (target architecture, per-phase reorganization): transferred to §§5 and 8–9, with the changes below.
  - §7 (MIR design): transferred to §5.4–§5.6 with changes. Statement case masks are rejected for type-directed `PairLayer`/`PairAcquire` and per-case views; the Scope interpretation context is rejected for fold-at-expansion default templates with recursive SCC evaluators (§16-15); the `CheckOnly` terminator and the `Call` abort target are rejected for the `CheckTarget` terminator attribute with a two-pass solver and abandonment through `EndBorrow` and drop trees.
  - §§9–10 (one Unsupported, diagnostic separation and reduction): transferred to §§6–7.
  - §11 (migration M0–M9): replaced by stages R0–R9 (§12); the D5 freeze and the shadow-then-cutover approach are transferred.
  - §§12–13 (verification, completion): transferred to §§13–14.
  - §14 (decisions D1–D6): transferred unchanged to §1.3 and §18.
  - §15–§16 (risks, relationships): transferred to §§15 and 17. The 82,000-line budget is rejected for the like-for-like target of §10.
- `Obsolete/2026-10-10 Compiler Simplification and MIR Redesign Plan A.md`: 完了 (closed 2026-10-10). Superseded by the adopted plan.
  - §§1–3 (direction, measurements, structural problems, complexity that must remain): transferred to §§0–5; the §3.1 list of irreducible distinctions is kept by §§4–5.
  - §§4–6 (target structure, Kimi MIR, Analysis/Emission reduction): transferred to §§5 and 8–9.
  - §7 (one Unsupported): transferred to §6.
  - §8 (deletion ledger and units): the incremental replacement starting from the call and update path is rejected for the shadow pipeline with a single cutover (§12); the net-reduction check after the first replacement is transferred to the stage gates and the size ratchet (§10.4, §12).
  - §§9–10 (verification, completion): transferred to §§13–14.

  Both files are frozen and moved unchanged from Proposals to Obsolete; closure does not imply support beyond STATUS.

- `Proposals/2026-10-10 Compiler Size Reduction and Single MIR Plan.md`: 一部取り込み (R1a, 2026-10-10). Integrated and frozen scope:
  - §6.2 rule 1 and §11 rows 1–2 (one location-only `Unsupported_Kd`): SPEC §23.3.6.1 (the single code, its location-only record, the exception to one code per requirement, the first phase reporting once), §23.3.6.2 (no instance argument) and §23.3.6.4 (one problem per location).
  - §11 row 3, the D6 part: SPEC §8.10 Diagnostics (an instance the implementation cannot analyze or generate is the location-only `Unsupported_Kd`). The IMPL §21.3.5 outcome of a representation the profile cannot generate stays open until R5/R6.
  - §11 row 5 (IMPL appendix A.8): a use whose ObjectCallCompatible status is not yet computed is one location-only `Unsupported_Kd`. The witness location at the implementation is integrated by R1f (below).
  - §6.3 renames: `UnsupportedEscape_Kd` → `InvalidEscape_Kd`, `UnsupportedImportSignature_Kd` → `InvalidImportSignature_Kd` (Language codes; no spec text named them).
  - §7 (D3) and §11 row 4, the Advice part (R1b-1, 2026-10-10): no diagnostic carries prose Advice. SPEC §23.3.2, §23.3.6.1, §23.3.6.2 (no Advice field), §23.3.6.5, §23.3.6.8 (`kimi.check/2`; the schema has no `advice`), §23.3.6.9 (a fix the facts do not settle is not offered) and §23.4.7; the Advice sentences of §2.2.2, §2.3.6, §4.6.1, §4.6.3.4, §4.7.4, §7.3, §7.3.1, §8.4.10.6, §8.4.10.7, §10.6, §11.2, §13.3, §13.5.3, §14.3.3, §14.5.1, §14.5.2, §14.9.2, §15.1.6, §15.3.2, §15.4.3, §15.6.1, §15.6.5, §15.6.7, §17.2.4, §17.4–§17.4.3, §19.5, §24.5, arithmetic-contracts §6, associated-type-inference §6, utf8-formatting §4.2 and §5.3, and IMPL appendix A §A.12, §A.13, §A.22 and §A.23, following the R0 audit rows F1–F11, A1–A81 and S1–S4. No audit row is kept as Advice. The audit's proposed `Repair.Interpolate` kind, the new typed Reason facts and the related location at an implicitly introduced Origin are not adopted. SETTLED "Signature Origin names are introduced implicitly" and "A string concatenation operator" keep their decisions, with reasons that no longer rely on Advice.
  - IMPL appendix A §A.8 (R1f, 2026-10-10): from §6.2 rule 2 (the OCC sentence), §6.3 (the PendingExclusive set; the OCC branch of the `OmittedBaseOutcome` distinction) and §11 row 5, the implementation location. A conformance whose only unproven part is a witness of uncomputed ObjectCallCompatible status is one location-only `Unsupported_Kd` at its declaration (an inherited conformance at the derived Type's base clause, once a failing check needs it); the checks resting on it are derived; a use that reaches no conformance reports at the use. An unused inherited conformance reports nothing. The SPEC is unchanged (§23.3.6.1 and §23.3.6.4 already state the rule). The `ImplDecl` state is not yet read by other conformances' verification or agreement, which keep the Unknown proof until R7. `OmittedBaseOutcome.Unsupported` remains for its non-OCC sources until the §6.2 rule 3 unit.

  Open: the remaining §11 rows, including the D3 Note reduction (R1b-2), IMPL §21 generation-time reporting (R1, R6) and the later stages.

## 2026-10-13 — R4 completion plan and budget draft

`Obsolete/2026-10-13 R4 Completion Plan and Budget.md`: 完了 (closed, 2026-10-16). The owner withdrew the plan with the
work after A4 (DECISIONS R4-M33): the adopted envelope is reverted to R4-M25's caps, and every remaining item is rejected
because the implementation stalled; R4's remaining scope is replanned separately. History of the earlier intake: the owner approved option C
on 2026-10-13. Section 5's C numeric envelope, other-cap preservation and item 1's forecast/overrun policy map to
COMPILER_ARCHITECTURE's token caps, DECISIONS R4-M31 and CompilerSizeBudgetTest; these adopted clauses are frozen.
The historical proposal text still describes the request before approval; this register and DECISIONS record its disposition.
No SPEC or IMPL language rule changes. M39 redesign is authorized, but its technical contracts, vocabulary/configuration
decisions and per-unit Binding exceptions remain open; no implementation support is claimed. The remaining scope and
conditional designs/estimates are planning inputs, not adopted representations. The original 2026-10-10 proposal is unchanged.

## 2026-10-12 — Code Rules Analyzer

- `Changes/2026-10-11 Code Rules Analyzer.md`: 取り込み済み (A0–A8, owner instruction 2026-10-12).
  Integrated policy: §§1.2–1.4, 3.2–3.7, 4 and 9 map to COMPILER_ARCHITECTURE's Structure limits and Code rules;
  the decision is DECISIONS CR-A0. Before intake, the owner narrowed §4.3 KR3003 to all-new-local `var (...)`
  declarations; existing-variable assignments and their capture/dependency analysis were removed because exceptions
  and ref aliases invalidate the claimed sequential equivalence. These integrated policy clauses are frozen.
  No SPEC/IMPL language rule changes. Intake does not claim build enforcement or new language support.
  A0 measurements are recorded in PLAN_HISTORY and its evidence directory.
  A1 integrates §5 into COMPILER_ARCHITECTURE's token caps, AGENTS and CompilerSizeBudgetTest (DECISIONS CR-A1);
  §5 is now frozen. Q1's entry-file contracts are recorded with their canonical components.
  A2 maps §3's configuration, identities, baseline reconciliation, suppression and complete-report workflow to
  Kimi.Analyzers, CODEMAP and VERIFICATION (DECISIONS CR-A2). It introduces no KR1–KR3 detection.
  A3 maps §4.1 KR1001–1003 and §3.9's dependency/member/vocabulary test replacement to CodeRulesArchitecture and
  COMPILER_ARCHITECTURE (DECISIONS CR-A3, CR-A3a). Corrections to the frozen examples: lists use commas because Roslyn
  truncates at semicolon comments; the MIR builder allow list also names CallPlan's already-published
  BoundArgumentOperation. Koto's existing current-Binding predicate moved to HirTables without changing behavior.
  A4 maps §4.1 KR1004–1006/KR1008 and the two §3.9 ratchets to CodeRulesArchitecture.Structure and the initialized
  baseline (DECISIONS CR-A4); declared symbols cover explicit and inferred bindings through one path.
  A5 maps §4.3 to CodeRulesDensity and the shared source/Report pipeline (DECISIONS CR-A5), removes Mir density
  violations in evaluation order and initializes 2,115 density keys outside Mir. No language behavior is changed.
  A6 maps §4.2 and §3.7 to CodeRulesAccretion and CodeRuleAnnotation through one file walker and observation merge
  (DECISIONS CR-A6–CR-A6b). Mir uses explicit arguments, separate condition obligations and a measured flat-dispatch
  exception; 1,050 new baseline keys are outside Mir. Redundant Effect dispatch and three KR1006 keys are removed.
  Frozen-text implementation correction: Report exempts stale KR9002 warnings from MSBuild's logger promotion so
  Prune can acquire a successful complete Report; Verify still reports them as errors.
  A7 maps §4.1 KR1007 and §4.5 to the shared annotation/Report pipeline, Conditional Transitional attribute and built-in
  unused-code errors (DECISIONS CR-A7). The initial inventory marks 49 declarations; unused fields/parameters and their
  pure arguments are removed. Frozen-text name correction: FormatCapacity is the current FormatBuffer intrinsic;
  LegacyRuntimeHelpers does not yet exist and its future producer must add the R8 annotation. Invalid transitional
  uses share KR9005; out-of-scope exceptions are invalid rather than omitted from the approval inventory.
  A8 maps §3.6's approval comparison to verify-commit and the shared complete-Report producer (DECISIONS CR-A8);
  §7's process rules map to AGENTS and VERIFICATION. A7's final operational checks and unchanged outputs are
  recorded in PLAN_HISTORY and its evidence. All §6.4 later-stage obligations transfer to COMPILER_ARCHITECTURE's
  Code rules and stage ledger; R4 remains unstarted. The frozen proposal moves unchanged to Changes. Future policy
  corrections belong in the owning architecture/decision documents; closure does not widen language support.

## 2026-10-16 — Zero-sized raw operations

`Proposals/2026-10-16 Zero-Sized Raw Operations.md`: 完了（2026-10-16、取り込み済み範囲なし）。
2026-10-16の依頼により、日本語の仕様提案として作成。正式仕様・実装への取り込みは未着手。
対応予定：§2.1 → SPEC §5.2.1・§5.3・§5.5、§2.2 → §3.4・§4.1・§5.2・§5.6、
§2.3・§3 → §5.2.2–§5.2.3・§5.6・§15.1・§15.6・§16、§5の表 → IMPL §21.1.1・§21.1.3・§21.4.3とLIBRARYのRaw契約。
未解決範囲は提案全体の採否と取り込み。§4は仕様例、§5–§6は設計理由・反映先・Rust公式資料との比較。
既存の `2026-10-15 Raw Storage as Storage.md` は未統合の比較対象であり、本文・状態とも変更しない。
2026-10-16、オーナーの決定により完了。同じ問題は `Changes/2026-10-15 Raw Storage as Storage.md` が取り込み済みとして解決した。
ファイルはオーナーが `8ffc296b` で削除しており、復元しない（本文は `076a14fe` に残る）。

## 2026-10-16 — Raw storage as Storage

- `Changes/2026-10-15 Raw Storage as Storage.md` (revision of 2026-10-16): 取り込み済み (2026-10-16). Mapping:
  - §4.1 N1–N3 → SPEC §3.4; N4 → §15.6.2, §15.6.3.
  - §4.2 N5, N8 → §5.2 (provenance, raw Places, Designation); N6 → §5.2.1 conditions 1–3; N7 → §3.4.1, §5.3, §5.4,
    §5.5, §15.1.5.
  - §4.3 N9 → §5.2 (Placement); N10 → §5.2.1 Local variables; N11 → §5.2.3; N12 → §5.6; N13 → §15.1.2, §15.1.5.
  - §4.4 N14 → §5.2 (Type-punned access); §4.5 N15 → §5.2 (Relocation), N16 and N17 → §5.6.
  - §4.6 N18 → §5.2.1 condition 4; N19 → §5.2.2; N20 → §5.6; N21 → §22.3.7.
  - §4.7 N22 → Appendix E; N23 → IMPL §21.1.1; N24 → LIBRARY §5.4; N25 → `RawOperations.kimi`; N26 →
    `StorageOperations.kimi`, `Storage.kimi` and the Library README.
  - §4.8 N27 → SETTLED; N28 → PLAN §7 row RZ, to which RZ1–RZ8 (section 7) are transferred.
  - Not inserted: E1–E6 (section 4) and the explanatory sentence after N8, which lies outside the quoted text.
  - Section 2.3 reproducers D1–D5 ran at O2 with one drop per value. D1, D2, D3 and D5 are the native regression
    `RawStorageTest.ZeroSizedValuesOccupyTheirOwnPlaces`; `DisjointArrayPairTest` and `ZeroSizedArrayTest` already cover
    D4. D6 waits for RZ4–RZ6. STATUS records the verified boundary in its raw-pointer row, although section 4.8 expected
    no STATUS change.
- Owner amendments at intake (2026-10-16), which govern where the frozen text differs:
  - **Closed classification.** N9's "an operation whose contract states construction, such as a foreign function",
    N13's "construction that a contract states" and N15's "An operation whose contract states that it copies the bytes …,
    such as a foreign function" become what an **operation contract** states: the `- safety:` conditions of a foreign
    import (§22.6) or the contract of a Kimi function that the implementation supplies without a body, such as
    `transferBytes` and `placeEntry`. A function with a body places only through the operations it performs, so
    documentation never changes what a body does. E5's "Copies `count` bytes" belongs in its `- safety:` conditions, the
    place RZ2 names. `Raw.initialize` is one such contract, so the Placement rule names construction and relocation that
    an operation contract states instead of listing three producers.
  - **Provenance and authority** (not in the proposal, decided after the intake review): §5.2.1 condition 1 takes the
    provenance of other pointers from §5.5 or the operation contract of the operation that produced the pointer, and
    condition 3 takes their authority from §5.5's guarantee or that operation contract, replacing "the producing
    function's contract" and "a foreign function has the authority its contract states".
  - **Whole-value relocation.** N15 relocates only whole values: a component of a value that does not relocate, for
    example because the value's Place extends beyond the source range, stays (section 2.3, "a component moves only with
    its value").
  - **Collection element storage.** N1 names the element storage of a dynamic collection (§4.9) as raw storage, so the
    placements of `Array.kimi:179`, `:197` and `Dictionary.kimi:61` create Places; RZ6's last bullet is resolved.
  - **§22.6 and relocation** (not in the proposal): the restriction to constructing or overwriting values whose Type has
    no user `drop` does not cover relocation, which moves values; E5 stays valid.
- Corrections to the frozen text: N1's raw storage reads "such as a `Raw.allocate` result or the element storage of a
  dynamic collection", since a zero-sized Array's element storage is a fixed substitute address rather than an
  allocation, and N22's Raw storage row names that storage too. N25's `release` comment states its `storage`
  obligation under `- safety:` (STYLE §4.5).
- Not refreshed, by the owner's decision: SPECJ and SPECJ2 keep the replaced rules that section 5 lists. GUIDE states
  none. The Japanese edition `Proposals/2026-10-15 Raw Storage as StorageJ.md` was deleted at intake (owner decision).
- Unverified, as section 7 states: the section 3.2 argument, closed-set designation across workers, the Dictionary
  layout and the missing windows-x64 §5.5 guarantee. No compiler, IR or runtime code changed.

## 2026-10-16 — Place result removal

- `Changes/2026-10-16 Place Result Removal.md` and `Changes/2026-10-15 Place Result Removal.md`: 取り込み済み (2026-10-16).
  The 2026-10-16 edition governs where they differ (its header). Mapping of the 2026-10-16 edition:
  - §2.1 rule 1 (results are Types) → SPEC §7.1, §6.4.1, §8.4.2, §8.5.4, §8.5.5, §8.6.3, §8.10, §9.1, §10.2, §10.3,
    §10.7, §10.8, Appendix F (§F.6 grammar and the contextual keyword list).
  - §2.2 rule 2 (the caller follows with `@follow`) → §7.1 "Lending existing Storage", §13.5.6, §15.1.5, §15.6.1.
  - §2.3 rule 3 (the index expression follows the selected call's reference) → §4.7.1, §4.7.2, §22.1, Appendix E.
  - §2.4 → the §7.1 and §4.7.1 examples; §2.5 → SPECJ, SPECJ2, LIBRARY §2.4, §3.2, §3.2.1 and §3.5, STYLE §4.2, GUIDE.
  - §3 and §4 → the U2/U3 test, fixture and golden migration, the library (Indexable, Dictionary, UniqSlice) and
    Milestones 27 and 28 (recorded in `tests/milestones/README.md`).
  - §5 and §7 → DECISIONS PR-1, three SETTLED entries, PLAN, CODEMAP, STATUS, DIAGNOSTICS and VERIFICATION.
  - Dispositions: §1.3 timing — the owner chose implementation before R6, with a D5 exception, on 2026-10-16. §5.3
    hypotheses — `-> place ref/T` gets two records (an unknown Type Name, then unexpected tokens; syntax corpus
    `place-result-removed`); a value-result `index` is `IncompatibleContractImplementation_Kd`, as stated. §7's
    out-of-scope items — the `ref/(ref/T)` temporary lifetime defect was fixed before U2 (`b8aa64ef`, `bfb049c4`); the
    message text built in `VirtualOverrides` stays an open issue (PLAN §7).
  - The 2026-10-15 edition's §9 English text was the starting point of the SPEC text; its staging S1/S2 and its rejection
    of deferral are not adopted (DECISIONS PR-1, timing).
- `Proposals/2026-10-06 Callable and Local Region Implementation Plan.md` stays 一部取り込み. Its design point that Function
  contracts carry a Value/PlaceRef/PlaceUniq result category is superseded by this removal and needs no further work; its
  frozen text is unchanged.

## 2026-10-16 — Named alias declarations

- [Named Alias Declarations](Changes/2026-10-16%20Named%20Alias%20Declarations.md): 取り込み済み (closed 2026-12-31, W-765).
  Intake: the owner requested an English specification-change and implementation plan after approving ordinary named
  alias declarations and their boundary rules. No section is integrated or frozen; implementation is unverified.
- By the owner's explicit instruction, this plan takes precedence over SPEC and its references for its stated changes;
  existing specifications govern everything else. This intake changes no current specification.
- Revision 2026-10-17, at the owner's request after a readiness review: an opening target never resolves through a
  named alias; alias access is the ordinary §9.4.4 API-signature rule at every access level; A1–A2 form a unit of R7's
  resolver consolidation. The text was restructured and duplicated policy removed.
- Revision 2026-12-26, by the owner's instruction: the separator is `=` (`alias Name = Target`); the start waits for the
  owner's move to `docs/implementing`, after the As Naming plan, since R7 ended without this work; SPEC §9.5.1's resting
  rule decides an opening target that reaches a named alias through a base clause; documentation comments and the owning
  mark are covered; implementation units of at most one hour a phase. The owner answered its §6's three questions with (A) on 2026-12-26. Added to
  the mapping: SPEC §§1.2, 2.3, 5.7, 9.5.1, 15.3.4, 22.1. Its landing A waits for PLAN G3309's closer.
- Closed on 2026-12-31: the last entry of that day.
- Planned mapping: §2.1–2.2 → SPEC §§1, 6.1, 6.7, 9.1–9.3, 9.7.1, 18.2 and Appendix F; §2.3 → §§9.2, 9.5–9.6,
  18.1–18.2, 18.4.1; §2.4 → §§3.3.2, 8.1, 9.7.2, 15.3–15.4 and Appendix F; §2.5 → §§6.3.2, 6.5.2, 9.1, 9.7, 10.8;
  §2.6 → §§9.4, 18.2–18.3 and Appendix D; §2.7 → §§18.2.1, 19.1, 19.4; §3 → affected examples; §§4–5 → implementation,
  services, verification and conditional maintenance listed in the plan. Formal integration requires a later
  instruction; no support claim follows from this intake.

## 2026-10-16 — Complete Polonius A5 plan

- [Complete Polonius A5 Plan](Changes/2026-10-16%20Complete%20Polonius%20A5%20Plan.md): 一部取り込み (open). The owner
  adopted it for R4's remaining scope on 2026-10-16 and 2026-10-17 (its decisions OD1–OD13: the direction in its status line, the
  2026-10-17 outcomes in its §10; DECISIONS R4-M35) and approved its step 0 design A3 (`Sketches/A5 Step 0/design-A3.md`, §9) on 2026-10-17. It is a working plan:
  no section is integrated into SPEC or IMPL, and no text is frozen.
- Its SPEC change items go separately: S1, S2 and S5 as proposals, S3 and S4 as clarifications (plan §5.2, OD7), and each approved
  list of precision losses as one SPEC revision before the R4 exit (OD13); each is recorded here when it lands. Adoption implies no
  implementation support.

## 2026-10-17 — A5 SPEC simplifications and Loan identity by base

The owner's request is OD12 of the Complete Polonius A5 Plan (DECISIONS R4-M35): simple, then fast, then precise, never
trading soundness, with each precision loss written as a decidable SPEC rule clause before the R4 exit (plan §5.3). The
owner approved design A3's losses, relaxations and clarification c1 on 2026-10-17 (`Sketches/A5 Step 0/design-A3.md` §9),
adopted S1 the same day (「S1採用します」, DECISIONS R4-M39) and confirmed S4 (OD11).

- `Changes/2026-10-16 Loan Identity by Base.md`: 取り込み済み (text of `61b1abf2`). Mapping of its §2.3:
  - §15.6 line 450 → the §15.6 Loans paragraph. Its last clause ("through static anchors") now reads "they are checked
    where the body is called, against what the call may reach and its effects on static storage", since P6 below leaves
    no result anchors to name.
  - §15.6 line 453 → the §15.6 liveness bullet: the check by value, never by Loan id (A3's own-site check); a stored
    value counts when stored "into a holder used after P" (P1's holders) rather than "into a Place".
  - §15.6.2 line 495 → the §15.6.2 lead paragraph (access paths, own steps, dereferences) and its distinct-roots row;
    line 500 → the reach bullet (A3's P3, both forms, with the `replace` exemption) and the comparison bullet.
  - §15.6.3 line 513 → the first two §15.6.3 paragraphs, split before the base ("It is contained" now names the child);
    the end never crosses a dereference (the plan's `within`).
  - §15.6.6 line 596 → the second §15.6.6 paragraph; §13.5.5 line 353 and §3.5.1 line 359 → as written; Appendix E →
    the Loan row and the new Base row.
  - §3 and §4.1 → examples: `deepest` in §15.6.3 with `deepestCleared`'s `clear()` as its commented error (the plan §5.2
    form); one §15.6.3 block for the base operations (the `replace` program, with the `exchange` program's line and §4.1's
    Move as commented errors on the same `r`); §15.6.6's observing destruction, with `x` and `y` declared. §3's `touch`
    join program and the list-walk prose are not added.
  - §2.2, §4 to §9: rationale, losses, evidence and rejected options, unchanged. §10's test list → the `OldRule` tags
    below; its new rule tests belong to A5's units.
  - Every item is integrated; none is rejected or transferred. The file moved to `Changes` with only its status sentence
    replaced at closure (adopted, DECISIONS R4-M39, and integrated); its links to files that stay in `Proposals` (S2, the
    A5 plan, PLAN10) are not rewritten. `Sketches/LoanIdentityByBase.mjs` names the new path.
- [Complete Polonius A5 Plan](Changes/2026-10-16%20Complete%20Polonius%20A5%20Plan.md): 一部取り込み. Integrated and
  frozen: §5.2's S4 and its Optional row "Mutable-static borrows never leave the body" (P6). The other clauses are
  §5.3's first list as design A3 §2 and §9 word them. The rest of the plan stays a working plan.
  - S4 → the second §15.6 example (`slot`, `r@follow = b@ref`).
  - P1 → the §15.6 Holders bullet. P10 → the §15.6 write-through bullet (holders named by the reference's Loans with no
    dereference, its parents' included). P11 → that bullet's last sentence and §13.7.2's Writeback protection.
  - P3 → S1's reach bullet above. P4 → §15.6.4's retention sentence (per argument, never per Origin; a Closure's call
    receiver included) and §15.6.3's descent sentence.
  - P5 → the §15.6 introduction, the §15.6.2 key bullet, §15.6.4's effect summaries (static Fields; no open key) and
    §22.4.4.
  - P6 → §15.6.4's Mutable-static Loans (replacing Mutable-static anchors), §15.6.5's finite Origins and §11.8. Its rules
    for results that carry an anchor are deleted as vacuous: §6.4.6 (virtual slots), §7.7.4 (erasure), §8.6's result row,
    §8.11.6 (Callable binding), §12.7.1 and §15.6.7. In the §15.6.4 example `current` becomes an error, `leak` stores
    `State.text@ref` directly and stays an error, and `let f = current` is removed. A3 §2 said `leak` and `f` keep their
    verdicts, but under P6 no call result carries a mutable-static Loan, so `current(anchor)`'s result depends on
    `anchor` alone and both old lines would be valid.
  - P9 → §7.2.3's recursive defaults.
  - Relaxation (a) → §15.6.2's distinct-roots row, replacing the distinct-anchors row and "Distinct reference variables
    … prove nothing"; (b) → the Case-payload row.
  - c1 → §15.6.5's inferred regions.
  - Consequential: §12.7.1 relates a referent through the Places its reference's Loans name, since "Follow Loan
    provenance" left §15.6.2; §15.6.7 protects "the references it was reached through" instead of its provenance; §13.5.5's
    pair-layer table names `P` as the base of a `uniq` layer's child (S1); §3.4 says §15.6.2 states when Loan checking
    treats Places as disjoint, since distinct Case payloads may share bytes (relaxation (b)); Appendix E's Access path row
    points to §15.6.2, and a Holder row is added.
  - Clarified at intake, after the independent review: a call writes the storage its contract lets it write as a write
    through a reference, so `replace`, `exchange` and `swap` completely replace no holder (A3 §5 adds to a store target;
    S4). S1 §2.1's `replaced(X,P)` sketch also listed their targets; the SPEC follows A3 and S4, and `replace` ends only
    the children of §15.6.3. "Storage the body does not own" is decided as A3's `Φ_E` is: a reference from a parameter
    or capture, static or raw storage, or a call result its contract ties to no argument. Paths include base subobject
    steps, and examples write a dereference as `.*`.
  - Not integrated: S2 (closed as 完了 on 2026-10-22, superseded by Abstract Calls Reach by Paths; DECISIONS R4-M106), S3, S5,
    the root-most kill and relaxation (c) (not adopted).
- Principles. One Concept, One Canonical Form: one Loan identity (the Borrow site), one Place name (the access path), one
  carrying unit (the holder) and one retention unit (the argument). Local Reasoning: a verdict depends on one body's
  paths, published contracts and finite facts; no clause needs value identity or unbounded Places. Explicit Semantics:
  every operation that keeps an old reference alive is a visible conflict at its site, and the event that ends a child
  is written at its base. Compiler Server Protocol: a conflict names the operation, the Borrow site and the base.
  Soundness: each loss only adds conflicts or keeps Loans longer (A3 §2); the relaxations rest on P3 and the caller's
  activation rule (A3 §3, §9).
- Usage: none of the clauses changes a library or milestone verdict (A3 §2, S1 §7, rechecked at intake). The default
  pipeline keeps the earlier rules until R6-check (plan §9.2, OD5; STATUS). Tests that expect an earlier rule carry
  `[Trait("OldRule", "<id>")]` with a comment naming their rows: S1 in `StoredReferenceLoanTest`, `OwnedStoredReferenceTest`
  (locations), `ContentUpdateTest` (`replace` now valid) and `DictionaryStoredReferenceTest`; P1 in
  `LocalRegionCompositionTest` and `FixedOriginRetentionTest`; P4 (a by-value argument, with P1's holders) in
  `FixedOriginRetentionTest`; S4 in `LocalRegionCompletionTest` (the old path's strong update through a reference).
  S1 §7 counted no accepted test for its §4.2 form; the `DictionaryStoredReferenceTest` rows are such forms (an exclusive
  Borrow of the Dictionary while a Borrow through a stored reference, which carries the `index` or `tryGet` result's
  Loan, is live; Rust rejects them too). `tests/diagnostics/pair-cases.json` row `B12-parent-move` becomes an error in
  its `uniq` case (a Move of the base) and is not tagged here. Not refreshed: SPECJ and GUIDE.

## 2026-10-17 — Loan ending by exact Move-Path prefix, P12 and two clarifications

The owner decided on 2026-10-17 (DECISIONS R4-M52, design A3 §9 item 11): the case 23a proposal as option (c), 「(c)
base なしで採用」, and its SPEC revision, with P12's and the reported gaps, 「別セッションで実施」. P12 (A3 §2, §9 item
10, `desc(c)`) was approved the same day (「承認します。」, DECISIONS R4-M35) as plan §5.3's next loss. This revision is
that session's work. Item ids for `OldRule` traits and corpus `Old` entries (DECISIONS R4-M50, R4-M60): **E8** (the
ending) and **P12**.

- `Changes/2026-10-17 Loan Termination Across Borrow Dereferences.md`: 取り込み済み. Mapping:
  - §1, §3.1 → §15.6.3's ending sentences, as option (c): destroying in place a Move Path ends every Loan whose access
    path it exactly prefixes, compared step by step (a constant index only with the same constant, never a runtime
    index), the path continuing with any steps, dereferences included (A3 §12 E8). This replaces S1's base before the
    last dereference, its "contains it with no dereference between them" and the sentence for a base behind a
    dereference. The proposal's first-dereference base (option (b)) is not adopted: the owner chose the same verdicts
    without the term (R4-M52; review-23a N1). Rule 2 (no ending base for a Loan without a dereference) has no
    counterpart: ending a direct Loan is unobservable, since a live one is reached by the destruction and reported
    first. Rule 4 is the existing list of destroying operations and §15.6's transfer rules, unchanged.
  - §3.2 → existing rules, unchanged: P3 (§15.6.2's reach bullet), parent Loans (§15.6.3), checks before the end
    (§15.6.3, §15.6.6), the check by value (§15.6) and owning handles (§13.5.5, §16.3.3).
  - §3.3 → a new §15.6.3 example: 23a, with the competing alias as `let w = rr@follow@ref` (a Borrow of `rr.*`, a prefix
    of `c`'s path, in place of the proposal's `q`/`s`/`o` program) and the old-route write `slot@follow = 2` as
    commented errors.
  - §2 → the rationale's evidence below (prototype rounds 8–10, review-23a, rustc), not SPEC. §4 → the safety argument
    below, amended as review-23a C3 requires. §5 → the rejected options below (R4-M52).
  - §6 → transferred to A5's implementation (A3 §12 E8 and §10's units; PLAN), not SPEC.
  - §7 → §15.6.3 (the ending, its examples and the base-operation sentence, now "Moving or exchanging a prefix of a live
    child's access path, or borrowing it other than shared while the child is shared"), Appendix E (the Base row
    deleted; the Loan row names the ending), §13.5.5's borrow-handle sentence ("when it is a Move Path, ends the child
    Loans whose access paths it exactly prefixes", so `views[i] = w` ends nothing) and its pair-layer `uniq` cell ("the
    child Loan's access path runs through `P`", review-23a C4: `P` may lie behind a dereference). Consequential: §15.6's
    write-through bullet and §15.6.6 say Loan for child Loan, and the examples of §15.6.3 and §15.6.6 drop "base". The
    DECISIONS entry is R4-M52, which supersedes R4-M39's ending rule.
  - Every item is incorporated, rejected with a reason or transferred. The file moved to `Changes` with only its status
    sentence replaced; its link to the A5 plan, which stays in `Proposals`, is not rewritten.
- `Proposals/2026-10-16 Complete Polonius A5 Plan.md` stays 一部取り込み: P12 is the next row of its §5.3 list, as A3 §2
  and §9 item 10 word it.
  - P12 → §15.6.3's descent sentence ("descends from a call's receiver, such as an Iterator or remainder"), §15.6.4's
    retention sentence and a new §15.6.3 example (`takeFirst`, 36f with the holder reached through a parameter, whose
    storage end ends the parent Loan): a value that descends from the receiver of a requirement call without a known
    concrete callee or of a call through a Callable-constrained value (A3's `abstract(c)`) also carries every Loan of
    the receiver argument except the call's receiver Loan. A dynamic virtual call, whose effects also follow §8.11.4's
    rules (§6.4.6), is not such a call.
- Clarifications reported by A5 step 1 (`Sketches/A5 Step 1/choice-1b.md` §5), stating the reading the implementation
  follows; neither changes a verdict.
  - SPEC 14.10.3 → a Never form's assumed completion initializes nothing it is placed into (`let y: i32 = fail()` leaves
    `y` uninitialized), with two lines added to its example. `MirInitTest.CheckOnlyCodeKeepsItsOwnState` expects this;
    the default pipeline reports `Unsupported_Kd` there, which is no verdict.
  - SPEC 15.6.7 → overlap between arguments is judged through the Loans their values carry, as §15.6 checks every
    activation: `g(s@uniq, s.r@follow@ref)` with `r: ref/i32` is valid, by §15.6.3's "forms no Loan of its own". The
    default pipeline accepts it. Rust rejects `g(&mut s, &*s.r)` (E0502) and accepts the method form `s.h(&*s.r)`.
  - Dropped, with no SPEC change: the third gap, the fold on a shared input's path (`inspect(holder@uniq.items)` read as
    `inspect(holder.items)`). It would change verdicts: §7.3.3 states that `tasks@uniq.length` "lends `tasks`
    exclusively, then reads it", so `let r = tasks[0]@ref; let n = tasks@uniq.length; inspect(r)` is an error under the
    current text, and the default pipeline rejects it and `let r = holder.count@ref; inspect(holder@uniq.items);
    inspect(r)`, while the fold accepts both. The revision stopped on it, and the planning session decided, following
    SPEC (the owner's (b2) answer concerned reservations, which only exclusive inputs have), that the fold applies only
    on a reserved input's path (DECISIONS R4-M52 corrected; PLAN G92).
- Rationale.
  - E8 recovers outer-holder replacement: 23a, 30d (a `uniq`-linked traversal reading through the new link), and 35a and
    35b (keeping a Borrow of each node while advancing), which S1's last-dereference base rejected; rustc accepts 23a,
    35a and 35b. 34c (`refs = other` ending a child through `refs[i]`), which S1's text already ended, stays valid under
    the exact prefix, where A3's matcher had refused a runtime index after the Move Path. It also makes the one-step
    form agree with the two-step `t = rr@follow@uniq; c = t@follow@uniq`, which S1 already accepted (case 37). It only
    removes errors: on review-23a's 158 cases the rule reports no error that S1's does not, and on prototype round 10
    (246 cases) there is no unsound acceptance and no unlisted rejection. Census (grep proxies): library, milestones,
    xUnit literals and SPEC examples 0 verdict changes.
  - Rejected (R4-M52, the proposal §5): keeping the last-dereference base (23a, 30d, 35a, 35b and 11 review cases stay
    errors); the term "base" (option (b), one more concept for the same verdicts); a separate outer ending relation (two
    representations of one decision); tracking referents or value versions (new state); ending on writes through
    references (needs a definite-update rule); a 23a exemption or an exemption by Loan identity (repeated-site
    unsoundness).
  - P12 is needed for soundness. The Loans that a requirement call's result may keep on what its receiver reaches
    (§8.11.3, §8.11.4 rule 1) run through the receiver's dereferences, and distinct roots are disjoint only because a
    value that carries a Loan through a reference also carries that reference's Loans (§15.6.2). A descending result
    that kept only what a read through the receiver carries was accepted unsoundly in prototype round 9: after `first =
    cur.inner.take(); cur = b`, `a.inner.clear()` met nothing (36c; also 36e, 36g). Keeping the receiver Loan itself
    would reject §8.11.1's `takeTwo`. The cost is 36f, `var r = h@uniq; let first = r.inner.take(); h.other = 5; return
    first`, and a write to the receiver's Field by another name (`h.inner = src2`): rustc accepts both. Census: library
    0 (its abstract descending calls reach the receiver through `self`, `Iteration.kimi:32, 59`), milestones 0
    (`cursor.next()` is concrete), xUnit 0. Concrete calls keep §15.6.4's per-argument rule.
  - P12's cost also covers the end of that local holder's storage while the result is live, a return included: under
    §15.6.5 (a use beyond a local Place's lifetime) and §16.2.2 (borrows in the result stay valid after cleanup), 36f
    without its write is an error at `return first` (found by this revision's review; rustc accepts it). So the SPEC
    example reaches its holder through a parameter. The census class is the same (a receiver reached through a local
    reference), so its counts stay 0. Design A3 §5's partition row, whose lemma calls over-approximated Loans harmless
    to exclude, would exclude that conflict at the return and accept 36f without its write; the same may hold for other
    Loans a result carries only by a simplification, such as P1's holders (H). Reported to the planning session (PLAN
    G113).
- Safety of E8 (the proposal's §4, amended by review-23a C3). When the in-place destruction of a Move Path `K` ends a
  Loan `L` on a path `K…`, assuming, as §15.6.3 and P12 make true, that every value carrying `L` also carries its parent
  Loans:
  - Through `K`: the old value was destroyed in place, not transferred. While `L` was checked, P3 rejected every Move or
    Borrow of a prefix of its path in either order, `exchange` and `swap` targets and implicit receivers, arguments and
    captures included, and no transferring operation ends a Loan. After the destruction the path names the new value's
    referents, which `L` never protected.
  - The new value of `K` cannot reach `L`'s old storage except through values that carry `L`'s parent Loans. Every other
    route needs a Borrow of a holder on the old route (`slot`, `x` in 23a) or a reborrow through `K`, and each conflicts
    with the parent Loans that `L`'s values keep (review cases 87, 94) or with `L` before the end (51, 53, 62–64). A
    value derived from `L`, even one stored into `K` itself (89), carries the parents.
  - The holders after `K`: each lies in the referent of the preceding holder's reference, whose Loans are `L`'s parent
    Loans, so every other route to that storage conflicts while `L`'s values are used. A parent Loan that ends at the
    same point ends for its own holder's destruction, and the argument applies to it in turn. Siblings under `K` end
    together; they were checked against each other while both were live.
  - `rc` and `arc` own steps between `K` and a dereference: a surviving clone keeps the payload, so its storage is not
    destroyed. Soundness rests instead on shared-only access past `rc` and `arc` (§15.6.2: the child is `ref`, and the
    clone cannot write) and on the check of a release that may be final, which observes the payload and is checked
    before the end (§15.6.6, §16.3.3; review cases 78–80).
  - Reservations: a reservation reached through `K` relies on §15.6.7's protection of the references it was reached
    through, checked at the write or destruction before any end (A3 E1, PLAN G119; review cases 84, 85).
  - Guards: a value derived from a guard candidate depends on the guard-local Origin `g` (§14.8.3), which ends at guard
    cleanup whatever Loans end earlier (A3 E7; review cases 92, 93).
  - Checks precede the end on the incoming state, values in transit included (§15.6, §15.6.6; review case 91). The
    argument is reviewable, not a completed proof; mutation runs (review-23a N4) show each safeguard is needed.
- Principles. One Concept, One Canonical Form: one ending rule for every Loan, with no second term for its prefix, and
  one carrying rule for descending results. Local Reasoning: an ending is decided by the destroyed Move Path and the
  Loan's access path, and P12 by the receiver argument's carried Loans, both visible in one body. Explicit Semantics:
  the ending event is a written destruction (`=`, a storage end, a `replace` target), and the clarifications state
  readings the text left implicit. Compiler Server Protocol: conflicts stay located at the operation and the Borrow
  site; no new code or diagnostic.
- Usage: no test expects a rule this revision replaces (the census above), so no `OldRule` trait is added. The default
  pipeline keeps the earlier rules until R6-check (STATUS): `tests/diagnostics/spec-cases.json` rows
  `15.6.3-outer-replacement` and `15.6.3-abstract-descent` state the SPEC verdicts with class (d) `Old` entries naming
  E8 and P12, and `14.10.3-unreachable` adds `use(y)`. Not refreshed: SPECJ and GUIDE.

## 2026-10-18 — R5 and R6 implementation plan

- [R5 and R6 Implementation Plan](Changes/2026-10-17%20R5%20and%20R6%20Implementation%20Plan.md): 一部取り込み (open). The
  owner adopted it on 2026-10-18 as the formal plan for R5, R6-gen and R6-check, with its three exit gates, and answered its
  questions OQ1–OQ17 (its status line and §2.2 record the outcomes; DECISIONS R5-M1–R5-M13). It is a working plan: no
  section is integrated into SPEC or IMPL, and no text is frozen.
- Its specification work goes separately: the SETTLED "Instance-evaluated generic defaults" revision at H15 (R5-M11) and
  any SPEC or IMPL change H0's check-only pass finds, each as an explicit revision recorded here when it lands. Adoption
  implies no implementation support.
  - SETTLED "Instance-evaluated generic defaults" revised at H15 (2026-11-06; R5-M11, the owner's OQ15 decision of
    2026-10-18): its "Why not applied" mechanism text and reopening conditions now state the inline fold
    (`MirBuilder.Defaults`); its Problem, Example, Proposed fix, decision and reason stay. No SPEC or IMPL change.

## 2026-10-19 — A5 step 2 implementation plan

- [A5 Step 2 Implementation Plan](Changes/2026-10-18%20A5%20Step%202%20Implementation%20Plan.md): 一部取り込み (open). The
  owner adopted it on 2026-10-19 as R4's formal plan for A5 step 2, A6 and R4's exit, with its exit gate, and answered all of
  its questions OQ1–OQ13 at once (its status line and §2.2 record the outcomes; DECISIONS R4-M74). It is a working plan: no
  section is integrated into SPEC or IMPL, and no text is frozen.
- Its specification work goes separately, each as an explicit revision recorded here when it lands: S3's SPEC 15.3.6
  clarification before 2a0-3b (OQ12); S2's revision and integration (2f-S2, if round 2x-P6 shows it sound, OQ3; superseded:
  S2 closed on 2026-10-22, DECISIONS R4-M106); S5's
  proposal (2x-S5) and, after its review, its SPEC integration (OQ13); each family's approved losses as SPEC clauses (OQ8).
  Adoption implies no implementation support.

## 2026-10-19 — Effect atoms widen, Origin inference bounds, P1's completion and the zero-length fill

The owner's request of 2026-10-19, 「SPEC の改訂、Copy の証明の問題の登録、推奨の作業を行ってください。」, includes the SPEC
session the R4 planning session recommended: four items already decided, integrated together. S5 (the owner's OQ13 answer
made precise as form (c), DECISIONS R4-M74 and R4-M76), S3 (OQ12 (a) of the A5 step 2 plan, R4-M74), S1-a (R4-M76 (a)) and
the Loans of a zero-length fill (the owner's answer of 2026-10-19 to the planning session's question Q2, 「持つ (推奨)」).

- `Changes/2026-10-19 Effect Atoms Widen.md`: 取り込み済み (text of `dd6feebf`). Mapping of its §2.5 and §10:
  - §8.3.3 line 162 → §8.3.3's Recursion paragraph as written: a Contract is recursive when `T is C` supplies, directly
    or through the Constraints of the Contracts so supplied, a conformance of a projection of `T` to `C`'s declaration, with
    any Type arguments, or to a Contract that refines it (form (c)'s proof-rule definition, R4-M76). It replaces "When a
    Contract's associated-Type Constraint leads back to the same Contract"; the `Tree`/`Node` example stays.
  - §15.6.4 line 596 → §15.6.4's Effect summaries paragraph, after the fixed-point sentence, as written: a summary's
    parameter-dependent effects, and unknown environment effects in place of one on a projection one of whose bases the
    premises of the summary's declaration prove to conform to a recursive Contract.
  - §15.6.4 after line 622 → a new §15.6.4 block, `visitCopies` as written, after one introducing sentence. Spec case
    `15.6.4-widened-effects` (family F5): `ComparisonLoanConflict_Kd` at `Trees.walk(node, 2)`; the old path records
    Binding's `InvalidAssignment_Kd` for the static Borrow, class (b) (PLAN G100, P42), as `15.6.4-static-anchors` does.
  - §16.3.3 line 196 and §4.9.6 line 568 → ", unless §15.6.4 widens it", as written. Appendix E → the rows
    Parameter-dependent effect and Recursive Contract, with links in place of the bare section numbers.
  - §10's gap (1) → §8.3.2's Contract refinement row: `T is C` supplies `C`'s own and inherited Constraints, an
    associated-Type declaration's requirement included (`associate X is R` in `C` supplies `T.(C).X is R`), the supply the
    definition and every generic body under `T is C` rely on.
  - §10's gap (2) → a clarification in §8.5.3's first paragraph, before its Loan-independence sentence: a Contract may
    constrain a deeper projection of `Self` (`Self.(A).X.(B).Y is A`), each step needing §8.5.2's evidence, and as a
    condition on the conforming Self it is an implementation requirement (§6.1.4) that `T is A` supplies; the example notes
    that it makes `A` recursive (§8.3.3). No new rule: Appendix F's `ConstraintSubject` admits the form, §8.5.2 lets a
    projection's base be another projection and §6.1.4 gives the role. Binding accepts it at this
    session's base: rv-G's `f` proves `g`'s premise `U.(B).Y is A` from it (without the clause the call is
    `UnprovenConstraint_Kd`), and a conformance checks it (`Root: A` with `Root.X.Y` bound to `i32` is
    `UnsatisfiedConstraint_Kd`). No verdict changes.
  - §1–§7 and §9–§11 → the rationale, losses, census, rejected options and evidence below, unchanged.
  - §8 → transferred: A4's widening, Binding's recursive-Contract view and their tests go to the S5 implementation unit that
    the planning session places after this session (OQ9's S5 item in PLAN); the `MirBorrowsTest.Effects` row for a growing
    call against a live static Loan goes to 2b-3. Until that unit the MIR keeps today's verdicts: a growing atom reaches
    G128's Limit, a located `Unsupported_Kd` (PD30; the unit switches it to the Language code), and the non-growing forms
    of the proposal's §4 item 2, which the SPEC now rejects, stay accepted, only in code no concrete Type can instantiate.
    §10's side finding → PLAN G170.
  - Every item is incorporated, rejected with a reason or transferred. The file moved to `Changes` with only its status
    sentence replaced; its links to the plans that stay in `Proposals` are not rewritten. The two `Sketches/A5 Step 2`
    files that name it (`S5EffectWidening.cs`, `S5Probe.cs`) name the new path.
  - Rationale. A summary is a least fixed point (§15.6.4), and under polymorphic recursion through an associated Type its
    parameter-dependent effects grow without bound (`walk`, cleanup cycles included); P5 removed the open-key cut for
    static keys and nothing replaced it. The rule needs no notion of recursion or of summary dependencies: it reads one
    Type and the declaration's premises, and the remaining effects have bounded projection depth (proposal §2.3, argued
    and model-checked on 50,000 random programs). Its losses (§4) are all in declarations whose premises name a recursive
    Contract, which no concrete Type can instantiate. Rejected (§6, R4-M76): form (a), which keeps "grows" but needs a
    SPEC definition of summary dependencies, their cycles and a self-map rule; a depth limit whose excess is a Resource
    failure; the open-key form, which widens instantiable programs; exact summaries, a second effect representation; a
    list of Constraint kinds (two blocking review rounds); a hold.
  - Principles. One Concept, One Canonical Form: the widened effect is the existing unknown environment effects, and
    "recursive" reuses the proof rule. Local Reasoning: the test reads one Type and the premises of one declaration and
    makes the fixed point finite without a work budget. Explicit Semantics: the widening and its losses are SPEC text,
    and gap (1) names the supply generic checking relies on. Compiler Server Protocol: the conflict is reported at the
    call with existing codes and facts.
  - Usage: library, milestones, SPEC examples and xUnit 0 (proposal §4 and §5, H: a grep-level scan). The default
    pipeline keeps its verdicts (OD5); no implementation is claimed. Not refreshed: SPECJ (its §15.6.4 still has the
    pre-P5 open key) and GUIDE.
- [Complete Polonius A5 Plan](Changes/2026-10-16%20Complete%20Polonius%20A5%20Plan.md): 一部取り込み. Integrated and
  frozen: §5.2's S3, the clarification the A5 step 2 plan's OQ12 requested before its unit 2a0-3b.
  - S3 → §15.3.6's candidate paragraph, as the plan words it, with a link to §15.6.5 for fixed and finite Origins: a
    variable's bounds are followed through other variables to fixed or finite Origins and `static`, and a variable that
    reaches none has no candidate, so it is a local region in an executable body and needs an annotation elsewhere.
  - Rationale: without the sentence, a variable whose only bounds are other variables, such as a covariant variable bounded
    by a contravariant one, had no defined candidate (plan §5.2). No verdict changes: it states the reading the solver
    already follows (`LocalRegionInferenceTest`, `CallOriginRelationTest`, `OriginPremiseClosureTest` and
    `ResultOnlyOriginTest` pass unchanged on both pipelines) and the one 2a0-3b implements on the MIR.
  - Principles. Local Reasoning: a candidate is found by a finite walk over the body's own bounds. Explicit Semantics: the
    case with no fixed, finite or `static` bound is named, and its outcome is the existing local-region rule.
  - P1, completed (S1-a, R4-M76 (a); the wording and cases of `Sketches/A5 Step 2/spec-readings.md` §2, option (a)) → the
    last sentence of the §15.6 Holders bullet, P1's home: storage the body does not own follows the holder as Loans do, and
    a value derives from a reference that reaches such storage when the value is a Copy or Reborrow of one, a value a call
    may retain from one (a read of a borrowed argument included, §15.6.4) or a value read from a part of a holder that holds
    one, directly or through a reference to that holder. The write-through bullet's "derives from such a reference" points to
    it ("(above)"). This writes down A3's P1, which carries `Φ_E` per holder like a Loan, and the 2026-10-17 intake's
    decision that storage the body does not own "is decided as A3's `Φ_E` is". The letter read narrower: §15.6 separates
    "references derived from" a borrow from "aggregates … that hold one", so it accepted g5 and r3.
  - R4-M76 kept A5's Language code for g5 until this sentence was integrated, an exception to PD30 and to R4-M35's interim
    (a violation of an approved loss is a located `Unsupported_Kd`). The exception ends with this intake (R4-M76's S1-a
    bullet records it): the code now states this rule.
  - Test: `MirBorrowsTest.StorageTheBodyDoesNotOwnFollowsItsHolder`, the cases of spec-readings §2: g5, r3, r1 and g6 are
    errors at `v@follow = 9`, g4 and r4 are valid. A5 already gives these verdicts (A5 is unchanged), so the test pins the
    rule. The default pipeline accepts g5, r1 and r3 (spec-readings probes) and keeps its rules until R6-check (OD5).
    Census: library 0 and milestones 0 (the 1b-5 census); no test row has the form, by reading (H).
  - Rationale and rejected options (R4-M76): one carrying unit, the holder, for Loans and for storage the body does not own.
    `Φ_E` per part (b) would give a second carrying unit and two verdicts for one data shape (r2, a struct built by `init`,
    stays an error while its tuple twin r3 would become valid); a hold (c) leaves A5 with a rejection no SPEC clause
    states. Principles: One Concept, One Canonical Form (one carrying rule); Local Reasoning (a holder's parts, as written
    in the body, decide); Explicit Semantics (the derivation that "derives" left undefined is listed).
- The Loans of a zero-length fill (no proposal; the owner's answer Q2 of 2026-10-19, 「持つ (推奨)」, to a question of the
  planning session from unit 2x-E1's design) → one sentence in §4.3.3: the array carries `value`'s Loans at every length,
  so `[0 of v]` keeps them too; and three lines in its block (`let none = [0 of x@ref]`, the commented error `x = 2`,
  `inspect(none)`).
  - Rationale: §4.3.3 already acquires `value` exactly once even for length zero, and a generic `[N of v]` must carry the
    Loans whatever `N` is (§4.4.2); §15.6's "every aggregate … that holds one" alone left the constant zero length open.
    The old path keeps the Loans; the MIR's fill of constant length zero drops its operand. One rule for every length.
  - Spec case `4.3.3-fill-loans` (F1): the block is valid; uncommenting `x = 2` is `ComparisonLoanConflict_Kd` there. The
    old path agrees. The MIR records nothing today, a class (b) `Mir` difference that names 2x-E1's fill form, which keeps
    the operand (the MIR side is 2x-E1's, in flight; when it lands, the difference goes).
  - Principles. One Concept, One Canonical Form: one Loan rule for fills of every length, constant or generic. Local
    Reasoning: the acquisition, not the length, decides. Explicit Semantics: the edge case is stated.
  - Usage: library 0, milestones 0 (a grep finds no fill of literal length zero, H); no default-pipeline verdict changes.

## 2026-10-20 — Unlabeled `exit` from `do` (plan B)

The owner's instruction of 2026-10-20: "Commit plan B, push it to dev, and register its intake in INTEGRATED. Move plan A
to Obsolete as superseded."

- [Unlabeled Exit from Do B](Changes/2026-10-17%20Unlabeled%20Exit%20from%20Do%20B.md): 一部取り込み (open, intake
  only). An unlabeled `exit` targets the innermost `for`, `while`, `loop`, `do` or Deferred Block (`do` added), chosen
  independently of label, operand, Type and context; one whose target is a `do` in Discard Context is an error, as an
  unlabeled `yield` to a discarded selection already is. Implementation starts after R9 (plan A's decision, kept). No
  section is integrated into SPEC or IMPL, and no text is frozen. Plan B claims no precedence over SPEC; its rules take
  effect at formal integration, which its U0 checks. Intake implies no implementation support.
- Planned mapping (its §5): §2.1 → SPEC §14.5.2's table; §2.2 → §14.5.2's text and §14.3; §2.3 → §14.2.2's table; §2.5 →
  §16.1.1. §14.1, §14.9, Chapter 15, §16.2 and Appendix F stay unchanged. The diagnostic rename of its §4.1
  (`UnlabeledYieldTarget_Kd`) needs the owner's approval in the implementing commit.
- `Obsolete/2026-10-17 Unlabeled Exit from Do.md` (plan A): 完了, text unchanged (the blob of `78d8fdd6`, whose intake
  record never reached dev). Its target rule is transferred to plan B. Its acceptance of an unlabeled `exit` to a
  discarded `do` is rejected: such an `exit` silently retargeted existing Unit transfers and departed from the `yield`
  rule (plan B §1.3, §3.3). Its other sections (results and ownership, nesting, Deferred Block, migration,
  implementation plan, mapping) transfer to plan B, which revises them. Its §1 precedence over SPEC lapses with its
  closure.

## 2026-10-20 — As naming syntax

- [As Naming Syntax and Implementation Plan](Changes/2026-10-20%20As%20Naming%20Syntax%20and%20Implementation%20Plan.md):
  一部取り込み (open), registered 2026-12-26 with its revision. No section is integrated or frozen; implementation is
  unverified, and no support claim follows from this registration.
- Revision 2026-12-26, by the owner's instruction: `external as internal` stays for parameter names, and a named alias takes
  `=` in place of `as`. Its precedence covers only its stated changes. Its "PLAN G173" is gone; the accepted
  `func (x => x)` is PLAN G3543. The owner answered its §7's three questions with (A) on 2026-12-26.
- Planned mapping: `as` → SPEC §§7.2.1, 7.2.2, 7.3.1, 7.7.1, 8.13.2, 10.1.1, 13.8, 15.7, F.3.1, F.6.1–F.6.3; `=` in an alias → §§1.2, 18.2.1,
  22.1, F.6.1; Body-only `=>` → §§1.2, 2.1, F.4, F.10. Formal integration requires a later instruction.

## 2026-10-21 — Implementation-defect plans: M69, S3, premise supply and Transferable, G170 PlanB, G172 (R4's evaluation)

The owner's commit `e307e9f9` added seven plans to the reset dev (DECISIONS R4-M86), and the owner instructed R4 at its
resume (verbatim): 「これらの文書は、実装上の問題点の修正計画書です。どのような内容か確認し、有用ならR4、R5、Binding Unitへ通達し、共有・利用してください。実装完了後は、通常通りdraft/Changesに移動してください。有用でなければ、理由を表示して、Obsoleteに移動してください。」
for the five below (Accessor Result Contracts and As Naming Syntax are outside it). R4's planning session evaluated each
against dev with an independent fact check (2026-10-21, probes at dev `4b36db41`; its summary, probe sources and outputs are
copied to `artifacts/verify/20261021-r4-plans-eval/`, main checkout, Git-ignored). All five are
useful and stay in `Proposals` as 一部取り込み (open) until implemented; none moves to `Obsolete`. No section is integrated into
SPEC or IMPL, and no text is frozen; their text is unchanged, and the corrections below apply to it. Intake implies no
implementation support and no owner adoption: the adoptions and holds their texts name ("adopted (PLAN)", R4-M83, R4-M84,
R4-M85) are rolled-back records not in force on dev (R4-M86), and each plan's design choice is taken again in the design its row
names, with the owner's package approval (R4-M74 OQ2) or under BU's planning.

- **Common corrections.** Not on dev: DECISIONS R4-M82–R4-M85; the INTEGRATED entries for these five plans; `Loan.Statement`
  (M69-1); the edit of SPEC 8.5.5 and 23.1.2; the baselines `a415c755`, `bc3fcd3f`, `8400ce72`, `3a272f3e`, `0c8ec470`,
  `f373cd67`, `64649f97`, `338831f7`, `0ccf13ce`, `71984552`, `37184417` (all on `origin/backup/rollback-20261020-origin-dev`,
  as are the linked `draft/Sketches/A5 Step 2/S3-M69/` option designs and review record); `artifacts/verify/20261020-g170-plan-revision/`
  and `-g172-inference-plan/` exist nowhere. Binding and SPEC chapter 8 at dev equal those at the plans' baselines, so their
  Binding observations carry over; line numbers drift where the rolled-back history split files.
- **PLAN numbers.** G171, G172 and G174 are registered on dev with the meanings the evaluated plans cite. G173 is not: no
  evaluated plan cites it (the rolled-back row's G173, `TestDiagnostics.Collect`'s first document by path, tied to S3's same-path
  donor edit whose evidence head `74c3b8b5` is not on dev, is registered as G175), and As Naming Syntax cites "PLAN G173" for
  another issue. Accessor Result Contracts cites "PLAN G174" for an issue other than the evaluated plans' G174; R4 or the owner
  numbers those two plans' issues when they are taken up.
- [M69 Default Loan Correspondence](Proposals/2026-10-20%20M69%20Default%20Loan%20Correspondence%20Plan.md) — useful (R4,
  A5). Its A5 facts hold at dev (`Report`'s access-scope Inlined fact, `MirReport.Add`'s drop, `Conflict`'s first-clean
  selection, an empty `Accessing.Effect`); `Loan` carries `Site`, not `Statement`. Correction: G171 is already an unsound MIR
  acceptance, not only an integration hazard: `add(c: uniq/Counter, x: i32 = State.poke(counter@uniq))` called as
  `State.add(counter@uniq)` in its group is accepted on the MIR, while the explicit twin reports `CallReservationConflict_Kd`
  (shadow; the default pipeline reports `Unsupported_Kd`). The cause is R4-M69's Inlined drop; Binding's binding of an unqualified
  group-storage borrow makes the route reachable, against R4-M69's premise. Use: PLAN G171. Option 3 is a candidate for 2e-D's copy
  disposition (PD15 (ii)); because M69-2 must land before or with 2b-3 and PD1 puts F5 before F9, R4 proposes to take that item
  into 2b-D's package, for the owner's approval (OQ2); it supersedes part of R4-M69, an owner-approved design, so it takes the full
  process. An additional prototype round with G171's shapes (round 20; R4 proposes the unit name 2x-P11, not yet in the step 2 plan, which gains
  it with its next edit) serves M69-0's proof obligation before that design
  review; M69-1 is redone from dev if the design adopts it.
- [S3 Closure Origin Publication](Proposals/2026-10-20%20S3%20Closure%20Origin%20Publication%20Plan.md) — useful (R4's
  Binding views, BU reviewing). §3's probe gives the stated verdicts on dev, §2's anchors exist as described and its planned
  components are absent; the mir pipeline also records an unpublished A5 `ComparisonLoanConflict_Kd` at `g`'s `let m = 8`
  (a storage end, PD11's merge in 2a-2). Use: design input to 2a0-D (body-relative atom classes of captured Origins) and 2c-D
  (C2's result formals and source rows). S3-2, S3-3, S3-4a, S3-4b and S3-5 refine 2a0-2, 2c-2, 2c-3 (with 2c-5's OQ4 gate), 2c-4
  and 2c-6; S3-0 (gate R's source-backed prototype, taking 2x-P4's prototype and 2x-P7's cases as inputs; 2x-P7 has not run and
  stays 2c-D's prerequisite) and S3-1 (a restructure) have no step-2 unit and run inside 2a0-D's and 2c-D's preparation; S3-6
  (S3's closing review) is the F7 group's final review, after 2c-6; they open no separate series. Option 3 is chosen again in those designs.
  2a0-D (DECISIONS R4-M94) took S3's body-relative atom classes (an atom whose binder lies in an enclosing body is Fixed;
  environment bindings Finite until 2c-6) and modelled S3's `f` and `g` in its prototype; S3-0's gate R and S3-1 did not run
  there and stay in 2c-D's preparation.
- [Canonical Premise Supply and Transferable](Changes/2026-10-20%20Canonical%20Premise%20Supply%20and%20Transferable%20Plan.md)
  — useful (R4's 2b; the Binding producer with BU's review). At dev no Transferable producer exists, `Core.kimi` lacks
  `contract Transferable` while SPEC 22.1 and LIBRARY declare it, and a written `T is Transferable` is `UnresolvedBinding_Kd` (a
  Language error for a valid form); `HoldsRaw` has one production reader (`StaticRoot`); `Register` falls through for an
  unlisted intrinsic; G174 holds as stated. Use: T0 → 2b-D's Transferable contract (PD5): the finite per-declaration summary, the
  site census, the default-pipeline disposition (D5/O3), the per-case proof anchor and the choice for G174; T1 → 2b-4, T2 → 2b-5,
  T3 → 2b-8; PLAN G124's note and G174. 2b-4 and 2b-5 follow 2b-D (the step 2 plan's prerequisites), whose package needs the
  owner's approval, so neither starts before it; R4-M86's interim hold ends with this evaluation; whether they also wait for
  G170's supply (the rolled-back R4-M83) goes to the owner in that package. Its §§2–4 stay replaced by G170 PlanB.
- [G170 PlanB](Changes/2026-10-20%20G170%20Premise%20Dependencies%20and%20Inference%20PlanB.md) — useful (BU; R4 reviews the
  A1/A4 consumers). The defect is broader than dev's PLAN G170 said: Binding's `ProveCopy` is Unknown or false for the deep
  projection, so the default pipeline rejects `(value, value)` too (`TransferRequired_Kd`, `MovedPlace_Kd`); the unused stronger
  spelling makes both pipelines accept; a non-recursive Contract shows the same; §2's cause sites and the six callers exist as
  described (the causal explanation is the plan's C0 to confirm). `S5Probe.cs`'s helper chains are not G170's (no Copy-proof
  evidence; the Transferable plan §5.3). Use: PLAN G170 restated and STATUS's Types and Contracts row; the candidate plan for
  BU's planning (C0–C4).
- [G172 Associated Value Inference](Changes/2026-10-20%20G172%20Associated%20Value%20Inference%20Plan.md) — useful (BU).
  SPEC 8.5.5's PA/PB example is rejected in both declaration orders; requirement order has no effect today, so the plan's
  order-dependent step 2 of §1 is not needed to explain the failure (whole-batch withholding is consistent with it; untested);
  `alt` is accepted with E first (D.X = E.W = `i32`) and rejected with D first; the exclusion chains' diagnostics change with
  declaration order; the collecting-conformance guard is unreachable by code reading; the `InferenceProblem.Dependency` reason
  text is truncated mid-phrase. Use: PLAN G172 and STATUS's Inference row; the candidate plan for BU's planning (G0–G4); its G1
  fixes "depends" from SPEC 8.5.5 and 8.3.3 or reports the gap for the owner's reading (the rolled-back R4-M85 is not in force).
- Shared on 2026-10-21 with R5's and BU's planning sessions by cross-session messages; their confirmations: BU takes G170, G172
  and G174's Binding part after its unsound-acceptance units (bu11, G163; G170's C0 may run beside them) and will have 2b-6 treat
  the unqualified in-group borrow as it treats the qualified one (2b-6's row names only `InvalidAssignment_Kd`); R5 reviews 2b-5's
  MIR consumption with `StaticRoot` (AR-2) and M69's scope query in the shared `MirBody`, and its E lane takes G175.

## 2026-10-21 — Introduction-site requirements for generic parameters

The owner's instruction of 2026-10-20 (translated): write the formal plan, specification and implementation plan, for the
generic-parameter constraint draft "R1"; implementation starts after R9; the plan takes precedence over SPEC and its
references for the matters it changes, and existing specifications govern the rest; SPEC is not changed by this task;
record the intake in INTEGRATED at commit.

- [Introduction-Site Requirements and Implementation Plan](Changes/2026-10-21%20Introduction-Site%20Requirements%20and%20Implementation%20Plan.md):
  一部取り込み (open, intake only). A requirement on an ordinary Type slot is written on the slot (`<T is R>`), the
  introduction-site concept `associate X is R` already uses; each Constraint Clause has one place, decided by its shape;
  requirements on one slot are one `and` requirement, and a Constraint is a conjunct. Implementation starts after R9
  (units GR0–GR6). By the owner's instruction, the plan takes precedence over SPEC and its references for its stated
  changes.
- Planned mapping (its §6): §2.1 → F.5, F.2.1, §8.1.1, §8.2.2, §13.6.4, Appendix E; §2.2–§2.3 → §7.5, §8.2.1,
  §8.4.1–§8.4.2, §8.11.6, F.6.2–F.6.3, §6.1.4; §2.4 → §8.3.1, §8.10, §8.11.6, §10.5.2, §10.8; §2.5 → §6.1.2, §6.1.4,
  §7.5, §8.2.3, §8.5.2, §9.1, §9.4.4, §9.5, §15.3.4; §2.6 → §8.4.1, §8.5.1, §8.5.3, §8.5.4; §2.7 → §19.1, §19.4; §2.8 →
  §23.1.3 and the check output schema; §2.9 → F.4.3; 63 example lines in 53 declarations. Formal integration needs the
  owner's explicit instruction and lands only inside the GR3–GR5 group merge (its §1, §4).
- No section is integrated into SPEC or IMPL, no text is frozen, and no compiler support is claimed. Its §7 requests the
  owner's decisions: the rules it adds to the draft, option (ii) for effect-bearing Callable parameters (the owner's
  preliminary preference was (i)), the `length` keyword, the SyntaxForm row and repair kind, and the scope of the
  integration instruction; it also lists open issues for PLAN after a check on the current tree.

## 2026-10-21 — G160 raw storage plan

- `Obsolete/2026-10-21 G160 Raw Storage Kept by Declarations.md`: 完了 (closed 2026-10-21; see the next section). The
  record of its intake follows unchanged. The planning session's plan for PLAN G160, selected from designs A and B (`Sketches/G160/`) and plan X
  (`2026-10-21 G160 Stored Loan Destinations.md`, branch `codex/g160-storage-loan-plan`, `e76e03ae`, not on dev), after seven
  independent review rounds (`Sketches/G160/review-1.md` to `review-7.md`, the last a records check). The in-body read side
  became PLAN G184, and the interim for one class went to the owner after three rounds, as AGENTS requires. Nothing is integrated into SPEC or IMPL, and no
  text is frozen. It awaits the owner's answers Q1–Q5. Q1's recommended answer adopts X's §5 declaration contract (or its minimal
  core) as an explicit SPEC revision, which will be recorded here when it lands. Adoption implies no implementation support.

## 2026-10-21 — Raw reach and raw Origins (G160, G184)

The owner's request of 2026-10-21 on PLAN G160 and G184 asked for common rules instead of more cases (「とにかく、場合分けを
増やすと実装の難易度が極度に上がる。共通の規則で対処したい。」), allowed raw SPEC changes for simplicity and speed, rejected the
G160 plan's declaration statement and confirmed the planning session's recommendations (「推奨の仕様で結構です。」,
「残りの判断事項はすべて推奨どおりで確定します。」, 「案aで決定します。」), then asked for the documents, their review and their
integration (「推奨の進め方の通り、文書の作成、レビュー、反映処理を行ってください。」). DECISIONS R4-M95 records the decisions and
the owner's confirmation of C1–C3; the review is `Sketches/G160/raw-origins-review-1.md` and its re-check `raw-origins-review-2.md`.

- `Changes/2026-10-21 G160 Raw Reach and Raw Origins.md`: 取り込み済み. Mapping:
  - §3.1 (reach and addresses) → §15.6's new Addresses bullet (a raw dereference counts as a dereference), the write-through
    bullet (a reference also reaches the holders it addresses; a raw pointer that reaches no holder reaches storage the body does
    not own; "from static or raw storage" becomes "from static storage") and the liveness bullet (an address of the holder);
    §5.2.1 condition 4 (Loan liveness follows the uses of values, raw pointers included); §5.2.2 (a raw Place borrow carries what
    the pointer reaches; its anchor recovers no owner or Loan); Appendix E's Address and Holder rows.
  - §3.2 (raw Origins) → the new §5.7 with its `Lens` example; §5's opening paragraphs (a raw layer may state an Origin; a claim
    needs an unsafe context); §5.2.2 and §5.6's `slice` (within the pointer's Origin); §5.3 (a displacement keeps the Origin);
    §5.4's `P@raw` row, the new `E@(raw/U during o)` row and its conversion sentence; §13.5.1 (a grouped target may state an outer
    `raw` layer's Origin) and §13.5.3's raw conversion row; §15.2.1 (`self` on a raw layer); §15.3.5's Variance and Loan
    requirements; §15.6.1's Liveness (a raw pointer's uses add no point to its Origin's region); §15.6.5's inferred region (a raw
    Place borrow is contained in the pointer's Origin); Appendix E's Claim and Raw pointer Origin rows; LIBRARY's `Raw.slice` row.
  - §3.3 (no write past a shared layer, with C1) → §5.2.1 condition 3's first limit and §15.6.2's Shared access paragraph.
  - §3.2's Authority and §3.4 (own steps and Move) → §5.2.1 condition 3's second and third limits and §5.7's Authority item.
  - §3.5 (calls) → §15.6.4's retention paragraph, §5.7's Origins and Calls items (the borrow an Origin belongs to), §5.2.1's
    Retained dependencies (rewritten: where a stored value's Loans go, and a function stores through raw storage only what its
    contract lets it retain) and condition 5 (C2); §8.11.4 rule 1 (raw layers, inside abstract parts too).
  - §3.6 (integer addresses) → §5.5.
  - §3.7 (Types and syntax) → §3.3.2 (`during` on `raw`; `raw/ref/T during a` annotates the raw layer), §3.8 (an unstated raw
    Origin is outlived by every Origin), §8.1.2's raw row, §15.2.3 (OwnedOrigins), §15.3.1, §15.3.2 (`self` in storage), §15.4.2
    and §22.6 (raw Origins in an import's safety contract).
  - §4 (examples) → §5.6's `Buffer` (`data: raw/T during self`, the claim in `init`) and `BufferView` (`data: raw/T during
    source`, no claim) with the prose after them, and §15.6.3's region-splitting sentence (a raw Field `during source`).
  - §0–§2 and §5–§8 → the rationale, verdicts, Principles, rejected options and costs. §9 → transferred to PLAN G147 (1), G160,
    G184 and §3's next actions (units G160-0 to G160-5, R4's exit), DECISIONS R4-M95 and COMPILER_ARCHITECTURE's R4 row.
    §10–§11 → records.
  - Every item is incorporated, transferred or recorded. The file was written in `Proposals`, revised after the review (§11) and
    moved to `Changes` as 取り込み済み.
  - Principles. One Concept, One Canonical Form: the relation between a pointer and the Loans that protect its storage is an
    Origin, as for every borrow, and the Loan's mode stays the `Loan<T>` marker's. Local Reasoning: a raw Field's class is in
    its Type and a call's effect on raw storage in its signature. Explicit Semantics: ownership and dependency are written,
    omission is sound, and every claim is a visible unsafe operation. Compiler Server Protocol: located errors with repair
    candidates (a write through a shared Origin, a Phantom slot a raw layer states, a missing claim).
  - No implementation is claimed (STATUS): until unit G160-0 the parser rejects `during` on a raw layer and the claim with
    Language errors; the ungrouped `E@raw/U during o` stays a syntax error. Not refreshed: SPECJ and GUIDE.
- `Obsolete/2026-10-21 G160 Raw Storage Kept by Declarations.md`: 完了. Nothing was integrated. Q1's declaration statement was
  rejected by the owner; its shapes, probes (`Sketches/G160/probes/`) and call-side analysis are taken over by the design above,
  which answers Q1–Q5 (DECISIONS R4-M95). The file moved with only its status paragraph replaced.

## 2026-10-21 — Closure calls as receiver calls (R4)

The owner's instruction of 2026-10-21, after R4's list of SPEC improvement candidates in its area: 「候補1（クロージャを受け手つき呼び出しとして定義）と候補3（派生失敗の定義）を、2c-D・2g-D の前に判断できるよう draft/Proposals に提案書として書いてください。」
Its independent review is `Sketches/R4 Proposals 2026-10-21/review-1.md`; the second proposal's round 2 is reviewed in
`review-2.md`.

- [Closure Calls as Receiver Calls](Changes/2026-10-21%20Closure%20Calls%20as%20Receiver%20Calls.md): 一部取り込み (open,
  intake only); adopted by the owner (OQ-C1 (a), OQ-C2 (a); DECISIONS R4-M99). One sentence in §15.8.2: a Closure body is checked
  against its call receiver as an instance function's body is, its environment bindings being Fields of the receiver's referent,
  so results, containment and retention follow the receiver rules; the five-row table becomes a restatement. §7.7.2, §7.7.3 and
  the Closure Type are unchanged; the receiver stays out of an annotated result's elision, and `{environment}` stays in Appendix
  D.2. Meant to change no verdict. The owner answered on the round-1 text; the review's narrower formulation, used now, keeps
  option A's intent and removes two verdict changes the round-1 definition had (its §9). Planned mapping (its §5): §15.8.2,
  §15.6.5, §7.7.4. The SPEC text lands only after 2x-P7's derivation column agrees (its §8), before 2c-D's design review.
  (Superseded: integrated and closed as 取り込み済み on 2026-10-25, below.)
- [Failures Caused Only by Other Failures](Changes/2026-10-21%20Failures%20Caused%20Only%20by%20Other%20Failures.md):
  一部取り込み (open, intake only), candidate 3. Round 1 ("Escapes and Derived Failures", not kept) and round 2 (a general
  definition of "caused only by" in §23.1.2) were not accepted by their reviews. After two rounds on one family the owner chooses
  between W, one concrete §15.6.5 sentence for a Loan conflict on the Loan of a Borrow refuted to a fixed Origin, R, the same rule
  as an implementation contract of A6, and H, 2a0-D §7 as approved; the owner chose W (2026-10-22, 「P2は、W：個別規則に決定します」).
  Round 3 writes W out; it passed its review with fixes, a re-check and a confirmation
  (`Sketches/R4 Proposals 2026-10-21/review-p2r3.md`), and DECISIONS R4-M104 adopts it. Planned mapping, after the prototype round
  and a SPEC session: §15.6.5, §14.8.3, §15.8.2. The owner's answers to round 1 are not applied. (Superseded: integrated and closed
  as 取り込み済み on 2026-10-24, below.)
- Nothing is integrated into SPEC or IMPL, no text is frozen, and no support is claimed.

## 2026-10-22 — Static slots, layout requirements and lifecycle receivers (R4)

The owner's instruction of 2026-10-21: 「この勢いで、先ほどの新しく挙げる候補 2、4、5、6の提案書も書いてください。」 R5's and BU's
planning sessions checked the facts; the independent review is `Sketches/R4 Proposals 2026-10-21/review-3.md`. Candidate 4 (raw
pointer rules left open by G160) was not accepted in that review and was redone (round 2, reviewed in `review-rp2.md`).

- [Static Slots for P42](Changes/2026-10-22%20Static%20Slots%20for%20P42.md): 一部取り込み (open, intake only), candidate 2.
  No SPEC change: SPEC §22.4 and §15.6 already state one model (the key for storage, state and destruction; the Field for Loans and
  effects). Proposes one static slot key, (Field, `TyCtxt.Erase` of the enclosing Subst), owned by `TyCtxt`, and one full-process
  P42 design package before P42's units; the A5 plan's two narrowings are not adopted. Adopted by the owner (OQ-S1 (a), OQ-S2 (a),
  DECISIONS R4-M103). Integrated: none (no SPEC change); open: the key and the package, transferred to P42's package file when it
  exists.
- `Obsolete/2026-10-22 Layout Requirements on Type Parameters.md`: 完了 (closed 2026-10-22), candidate 6. The owner chose D, no
  change (OQ-Y1 (d), DECISIONS R4-M103): A′ (an intrinsic Contract for a C-layout Field that is not zero-sized) is rejected (locality
  for one record kind at the price of a narrowing and a vocabulary entry; the collector stays at `check` for its other records), the
  first draft's Resource reclassification was withdrawn (it reversed R5-M52 and IMPL 21.1.1), and the A5 plan's optional candidate
  is not adopted. Nothing is integrated; the file moved with only its status line replaced.
- `Changes/2026-10-22 Lifecycle Receivers.md`: 取り込み済み (2026-10-22), candidate 5. The owner chose option B (OQ-L1 (b), DECISIONS
  R4-M103). Mapping: §2's root → SPEC §15.6.5's body-local bullet ("or in the receiver of a constructor or `drop`", citing §6.3.4 and
  §16.3.1); §6.3.4, §16.3.1, §7.7.2 and §5.7 unchanged; its §5 (consequences) is transferred to 2a0-2 (2a0-D §3 row 3, DECISIONS
  R4-M101) and to BU's G166. Option A (a unified "lifecycle receiver" definition) is rejected (editorial, with the rule drift
  review-3 found); option C (no change) is rejected (the classification G161, G165 and G166 need would stay a reading of §6.3.4 and
  §16.3.1). No support is claimed (STATUS unchanged); SPECJ and GUIDE are not refreshed.
- `Changes/2026-10-22 Raw Pointer Rules Left Open by G160.md`: 取り込み済み (2026-10-22), candidate 4, round 2 (review-rp2: ACCEPT WITH
  FIXES, applied; BU checked §2.1 against B′+). The owner chose OQ-R1 (a), OQ-R2 (a), OQ-R3 (b) and OQ-R4 (a) (DECISIONS R4-M105).
  Mapping: 2.1 A → SPEC §5.7's new "Writing a Field" bullet (through a dereference, the Origin reading gives; through no
  dereference, reads, shared borrows and `null` writes only; the repair through a borrow; Case payloads), without §2.1's sketch (a
  new SPEC example is a diagnostic-corpus case); 2.2 A → §5.7 "Origins" (a written `o` is one atom; a formed raw Origin is the
  outer Origin of the borrow it is formed through, whatever its form), which "Reading a Field", "Typed paths" and "Calls" read
  unchanged. Transferred: 2.3 B to G160-4's full-process design (the own-step marker, whose change to the address representation
  the owner approved with (b); the Warning's sentence in §5.2.1 condition 3 with that design); 2.4 A to BU's implementing unit as
  a DIAGNOSTICS Information code, not SPEC text (the SPEC requires warnings only; other diagnostics and their codes are the
  implementation's, §23.1.1). Rejected: a Place Origin (2.1 B), the located `Unsupported_Kd` kept (2.1 C), no Origin or an error
  for a formed intersection (2.2 B, C), an error for an own-step pointer's later use (2.3 A), a broader Warning (2.4 B). No
  support is claimed (STATUS unchanged); SPECJ and GUIDE are not refreshed.
- Integrated: the lifecycle receivers' root (SPEC §15.6.5) and the raw pointer rules' 2.1 A and 2.2 A (SPEC §5.7); no support is
  claimed.

## 2026-10-22 — Abstract calls reach by paths (`preserves results` removed)

The owner asked on 2026-10-22 for a scrutiny of design C (unify concrete and abstract calls under the ordinary borrowing
rules, including the removal of `preserves results`), then: 「推奨の通り修整し、bの移行方法で進めます。正式な変更案を書き、独立レビューにかけて下さい」,
and after the review: 「Q1 (a) P12も削除、Q2 (a) CallEffectConflict_Kdを廃止、で採択します。提案をdevにコミット・pushしてください。」
Two independent reviewers (soundness and design; SPEC text, completeness and plan) reviewed it in three rounds; every finding is
applied (its §13). The owner then instructed the R4 planning session: 「この計画書を採用し、処理してください。3回の独立レビューに通っています。処理の流れは、推奨の通りでOKです。」

- [Abstract Calls Reach by Paths](Changes/2026-10-22%20Abstract%20Calls%20Reach%20by%20Paths.md): 取り込み済み (2026-10-22,
  unit U0). Adopted with Q1 (a), Q2 (a) and migration (b) (DECISIONS R4-M106). An abstract call reaches what a concrete call
  reaches; SPEC 8.11.4 rule 1's "an abstract input may reach every Loan its Origins may denote" and everything that excused or
  completed it are deleted, and `confined` is the only effect bound. Mapping by its §5 site:
  - §5.1 → §8.11 (the vocabulary is `confined`). §5.2 → §8.11.1's example (`QuietTake` with `confined`; `takeTwo` moved) and its
    deleted Take-only sentence. §5.3 → §8.11.2's two unclassifiable rows ("a conflict under `confined`") and its foreign-call
    sentence.
  - §5.4 → §8.11.3 (`preserves results`) deleted; §8.11.4 renumbered §8.11.3 "Checking and use": rule 1 without the Origin reach
    and with "As for any call, an input reaches a Loan only through these Places", rule 3 deleted, "an error at the call", and
    the Take-only `takeTwo` example after `Feed` with its sentence on a result whose Type depends on the receiver Loan.
  - §5.5 → §8.11.5 (delegation, `Drain`, `Merge`) deleted; §8.11.6 renumbered §8.11.4: `confined` at most once, "the
    Constraint's bound", the table's slot and requirement rows, "rules 1 and 2 of §8.11.3".
  - §5.6 → §15.6's Loans link; §15.6.3: P12's sentence deleted, the region-splitting obligation citing §5.2.2's promise, the
    `takeFirst` example with `h.1 = 5` valid, the kept-result sentence for concrete and abstract callees; §15.6.4: P12's second
    sentence deleted.
  - §5.7 → §6.4.6 (rules 1 and 2 of §8.11.3; the slot `preserves results` paragraph deleted). §5.8 → §12.7.1's anchor, its text
    unchanged; §16.3.3's generic destruction sentence (a destruction that may observe a Loan, with unknown environment effects).
  - §5.9 → §22.2.1 (Iterator's `effect` line deleted; the LendingIterator bullet), §22.2.2's adapter sentence, §22.2.3's second
    paragraph and `nextPair`'s comment. §5.10 → Appendix D.4's vocabulary item, Appendix E's Effect bound row (the `preserves
    results` row deleted), Appendix F.3.2's `effect` row and F.6.2's `EffectBound := "confined"`. §5.11 → LIBRARY's Iterator
    contract, its paragraph (citing §22.2.3) and the library-file sentence; IMPL Appendix A's anchor.
  - Anchors, with their link text, in `docs/spec`, `docs/impl` and `docs/LIBRARY.md`: `#8114-checking-and-use` → `#8113-checking-and-use`
    (15 links before, 13 after the deletions of §8.11.5 and P12's sentence, plus 2 new in §15.6.3 and §22.2.3) and
    `#8116-callable-effect-bounds` → `#8114-callable-effect-bounds` (10 before, 9 after); the 6 links to `#8113-preserves-results`
    went with their text or were replaced (§15.6.3, §22.2.3, LIBRARY). Only frozen draft files still name the old anchors.
    Numeric citations outside SPEC follow in U3.
  - §0–§4 and §6–§9 → the rationale, soundness argument, examples, verdicts, Principles and rejected options (DECISIONS R4-M106);
    §10 → DECISIONS R4-M106 and its superseded entries, COMPILER_ARCHITECTURE's freeze exception, PLAN (§3's position, §6 item 5,
    G78, G106) and this record; §11 → units U1–U5 (PLAN, DECISIONS R4-M106); §12–§13 → its record. Appendix A stays as the record
    of Q1 (b), not adopted. Every §5 item is integrated; nothing is rejected. The file moved to `Changes` with only its status
    paragraph replaced.
  - Test data the intake invalidates (U0): `tests/diagnostics/spec-cases.json` loses `8.11.3-preserves-results` (its block is
    gone), renames `8.11.6-callable-effect-bounds` to `8.11.4-callable-effect-bounds`, and drops `15.6.3-abstract-descent`'s
    `h.1 = 5` variant with its Old (d) note, the case taking family F3 (Calls: rule 9's descent; landed) for the retired F6;
    `classification.tsv`'s clause cells of `a4-x2` (8.11.3), `a4-callable-preserves` (8.11.4) and `a4-binding-limit` (8.11 F.6.2).
    The case `8.11.3-checking-and-use` for `takeTwo` comes with U1, since the old Analysis rejects it until then.
  - Principles (its §8): one call rule for concrete and abstract callees; a call is judged by its arguments, its published
    contract and its environment effects, with no relation between calls; a result's dependence on its receiver is stated by its
    Type, retention by the contract and the unsafe obligation by §5.2.1 and §5.2.2; a rejection is an ordinary located Loan conflict.
- Safety of E8, restated without P12 (its §4.3; the 2026-10-17 entry above stays as written). That note assumes, "as §15.6.3 and
  P12 make true", that every value carrying a Loan `L` also carries `L`'s parent Loans. Without P12 the assumption rests on
  §15.6.3's Borrow rule (the values of a child Loan carry the Loans of every reference dereferenced to reach it) and §15.6.4's
  per-argument retention (a result that may retain an Origin inside a borrowed argument's referent Type carries every Loan a read
  through the argument carries). A descending result carries no child Loan of its receiver's route, since the call's receiver
  Loan is excluded, so it carries no `L` without `L`'s parents (H). The note's other steps are unchanged.
- Unsafe audit (its §4.4; the test, milestone and kind-B halves; the library half is the proposal's own reading). Searched for code
  that acts, through the authority a raw lend was taken from, on a Place it lent (a raw borrow of a raw Place whose result leaves
  the body by return, store or capture, then a raw or safe access, Take, Move, reset, clear, the Type's `drop` or a re-lend in
  another method while the lent Origin may be used), in code that only abstract calls reach.
  - Kind-B programs: the 197 ledger sources of the affected rows (effect-bound, `IncompatibleImplementation`, `CallEffectConflict`
    and Binding `Unsupported` requirements in the mir ledger `artifacts/verify/mir-diff/bu18-head`) and the 16 test classes its §7
    names, grepped for raw constructs, every hit read. Hits: four ledger sources and the classes' `confined` cases (a raw write
    through `self`, integer-made pointers, a pointer to a mutable static, a foreign call) and `Counted`'s body-local raw borrow;
    none lends a raw Place out of its body.
  - Tests and milestones generally: all 52,225 C# string-literal fragments of `tests/xUnitTest` (adjacent literals joined) and the
    44 milestones, filtered mechanically for an unsafe context with a borrow of a dereferenced, indexed or followed Place: 22
    C# fragments, Milestones 7 and 27, and one interpolated borrow, each read. Raw lends that leave their body: `FunctionDefaultTest`'s `leak` (two
    programs), `LoanFieldTest`'s `Window.get`, `RawPlaceAccessTest`'s `get` (three forms), `view` and `generic<T>`, and
    `MirBorrowsTest.Defaults`' `rawRef` (into a default). Each is called concretely or only bound; none is a conformance witness,
    override, Closure or runtime-Contract implementation, and none is followed by code acting on the lent Place through the lend's
    authority (`Window.get` re-lends shared only).
  - Native fixtures and milestones that run a kind-B program: none (a fixture needs default-pipeline acceptance, which no kind-B
    program has; the 39 fixture emission sites of those classes run accepted programs, two with unsafe code that reads; the
    milestones change no verdict, and Milestones 7 and 27's `unsafe` blocks fill `noinit` arrays through safe borrows).
  - Result: no code found that only abstract calls reach and that acts on a Place it lent; nothing in the tests, milestones or
    kind-B programs relied on rule 1's reach.
- `Obsolete/2026-10-16 Preserves Results by Receiver Place.md` (S2): 完了 (closed 2026-10-22). Nothing was integrated; it existed to
  excuse the reach the proposal above deletes (DECISIONS R4-M106), which also answers the open questions of its revision sketch
  `Sketches/A5 Step 2/preserves-revision.md` (G3 moot, G4 by §16.3.3). The file moved with only its status sentence replaced.
- Integrated: the proposal's §5 (SPEC §6.4.6, §8.11, §12.7.1, §15.6, §15.6.3, §15.6.4, §16.3.3, §22.2, Appendices D, E and F,
  LIBRARY, IMPL Appendix A). No support is claimed: the default pipeline changes with U1 and U2, STATUS with U2. Not refreshed:
  SPECJ (being retranslated on `codex/specj-from-source`, whose source revision predates this change) and GUIDE.

## 2026-10-22 — Type identity by structural decomposition (G170; intake only)

The owner wrote two proposals on 2026-10-22 and combined them into proposal B; G170 C1 (merged on 2026-10-23, `draft/Sketches/G170/C1/`)
follows B's section 3. Recorded by the R4 planning session on 2026-10-23, when the owner asked it to check the documents and merge C1.

- [Type Identity by Structural Decomposition B](Changes/2026-10-22%20Type%20Identity%20by%20Structural%20Decomposition%20B.md): 一部取り込み
  (intake only, as its status line said). Not integrated into SPEC then: §8.2.3 still stated non-decomposition; B's section 6 left
  Q1–Q4 (with recommendations) and Q5–Q7 (decidability) for the owner. G170 C1's executable design cites it as B 3.x. Its link to the
  original Structural Decomposition proposal does not resolve on dev (that file is not on dev). (Superseded: closed as 取り込み済み on
  2026-10-23, below.)
- [Type Identity Normalization](Changes/2026-10-22%20Type%20Identity%20Normalization.md) (案 G′): 提案 (not adopted, its status line);
  B takes its rules where they agree and lists the differences in B's section 6. (Superseded: closed as 取り込み済み on 2026-10-23,
  below.)

## 2026-10-23 — Type identity by structural decomposition integrated (proposal B; R4 unit spec-tid)

The owner, 2026-10-23, verbatim: 「proposal B を Q1〜Q7 の推奨どおり（Q1 本案、Q2 入れない（§8.5.5 の改訂として別に扱う）、Q3 採用、
Q4 本案、Q5 採用、Q6 採用、Q7 経路等式を残す）採択します。R4 で SPEC へ取り込んでください（独立レビューつき）。」 DECISIONS R4-M115.

- `Changes/2026-10-22 Type Identity by Structural Decomposition B.md`: 取り込み済み (closed 2026-10-23); the file moved from
  `Proposals/` with only its status sentence replaced. Mapping by B section:
  - 3.1 (grounds and relation; Q1 kept), 3.2 (the structure table, constructed Type, head), 3.3 (decomposition, Refuted), 3.4
    (compared attributes), 3.5 (projections), 3.6 (proper part, cycles) and 3.10 (premise errors, reporting, display, the AddPremise
    repair's precondition and guarantee) → SPEC §8.2.3; 3.3's proposition → §8.3.1; 3.1 and 3.9 → §8.3.2 (Contract refinement and
    identity rows).
  - 3.7 → §8.5.1 (specification atoms determine only), §8.5.5 (frozen premises); 3.8 → §8.8.2 and §7.5 (conditions), §8.9.1 steps
    1–4 and §7.4.3 (heads of the structure); overloads (§10) need no text.
  - 3.10's Resource and Q7 → §8.3.3 Limits; Q3 → §8.3.3 Finality and §8.5.5; Q5 → §8.3.3 Expanding recursion (G′ 4.6's edges); Q6 →
    §8.3.3 Unbounded Types (G′ 4.9's criterion, stated without its normal-form procedure, as B 7.2 requires).
  - 3.10's repair kinds → `schemas/check-output.schema.json` (`Repair.AddPremise`, `Repair.RemovePremise`; no new condition value).
  - Appendix D (the deferred decomposition of identity premises removed), Appendix E (Constructed Type / head, Proper part, Type
    identity).
  - §4 examples → §8.2.3 (`same`, `conflict`, `otherView`, `independent`, `cyclic`), §8.3.3 (`Nested`, `Stream`, `Window`, from G′
    5.3 and 5.4), §8.5.1 (`Number`, `Pack`) and §8.8.2 (`Either`, `Slot`/`plain`/`fill`), each registered in
    `tests/diagnostics/spec-cases.json` with the implementation's records as a (b) difference. The §4 examples not carried are
    covered by the integrated rules: `tuplePart`, `arrayPart`, `functionPart` and `sameView` (decomposition, compared attributes),
    `escape` (quantified Origins), `loopy` (truth by Semantics case), `optional` (closed world, unchanged), `reconstructed`
    (projections of a constructed subject), `twice` (Constraints for every projection) and the `show` overload (identity as
    written premises).
  - Not integrated: Q2 (§8.5.5's extraction does not enter Function Types; a separate §8.5.5 revision, PLAN G170) and Q4's G′
    alternative; B 3.4's gap (an omitted Origin in a layer of a Constraint's Type outside a Function Type has no §15.4.2 row) is not
    filled (DECISIONS R4-M115, open).
  - OldRule id `B3.3` (DECISIONS R4-M50): `NormalizedConstraintProofBindingTest.NormalizationDoesNotAddLogicalRulesOrEraseTypeStructure`
    (its `[3 of i32]` and `i32` rows are Refuted under B 3.3).
  - Corrections (B's and G′'s bodies are frozen): the link to the Structural Decomposition proposal in B's header and G′'s section 6.3
    does not resolve (that file is not on dev); after the move, the PlanB links in B 1.2 and G′ 1.1 resolve at
    `../Proposals/2026-10-20%20G170%20Premise%20Dependencies%20and%20Inference%20PlanB.md`.
  - Not implemented: STATUS (Types and Contracts) states the default pipeline's old rule until PLAN G170's C2–C4.
- `Changes/2026-10-22 Type Identity Normalization.md` (案 G′): 取り込み済み (closed 2026-10-23), not adopted as a whole; the rules B
  shares with it, and its 4.6 and 4.9 criteria through B's Q5 and Q6, are integrated as above. Its own items: Q1's proven-conformance
  rule, rejected by the owner's Q1; Q2's Function-Type extraction, transferred to a separate §8.5.5 revision (PLAN G170); Q4/Q9's
  declaration errors for unsatisfiable conditions, rejected by Q4; 4.7 and 4.10's representative order, completion and its limits, and
  the decision procedure (normal forms), not in SPEC (B 7.2). The file moved from `Proposals/` with only its status sentence replaced.

## 2026-10-24 — AGENTS restructuring and workflow document closed

The owner, 2026-10-24, verbatim: 「1と2の修正のみ行なって、廃案にして」, on the planning session's comparison of the proposal with
the current AGENTS (1 and 2 are the two corrections below).

- `Obsolete/2026-10-12 AGENTS Restructuring and Workflow Document.md`: 完了 (closed 2026-10-24); the file moved from `Proposals/`
  with only its status sentence replaced. It was never applied. Dispositions:
  - §3's allocation table and Appendix A: rejected. Their base (`ec7585f7`) and rewritten rows predate the owner's later AGENTS
    revisions and carry rules since retired or replaced (KR rules as build errors, DECISIONS CR-R1; size caps, forecasts and the
    net-size priority, DECISIONS Q5); AGENTS shrank from 20,861 to about 19,100 characters through those revisions. C4's
    restructuring rule was removed by DECISIONS Q9, whose sentence on C4 is moot.
  - §4 (`docs/dev/WORKFLOW.md`), §7's application and Appendix B: rejected; AGENTS' revisions since (DECISIONS Q4–Q6) keep the
    design, delegation, review and commit-record rules in short rows, and no procedure document is added.
  - §5 (prompts): rejected. Of the four statements its §1 cause 4 names, only the planning template's input "Minimize allocations as
    much as possible" remains, and it stays the owner's input.
  - Two defects its §7 references table lists were corrected in the closing commit as fixes of current documents, not as
    adoption of its structure: links to removed AGENTS anchors in `docs/dev/DIAGNOSTIC_WORKFLOW.md` and
    `docs/dev/DIAGNOSTICS.md` (`#diagnostic-development` → `#diagnostics`; `#implementation-workflow`, which the proposal
    pointed at WORKFLOW, → `#verification-and-delivery`), and COMPILER_ARCHITECTURE's allocation citation
    "(AGENTS, `8071549f`)" → DECISIONS Q3.
  - Correction (the file is frozen): after the move, its header link to the PLAN Size Budget proposal resolves at
    `../Proposals/2026-10-12%20PLAN%20Size%20Budget%20and%20Issue%20Register.md`. That proposal, this one's precondition, stays open.

## 2026-10-24 — Failures caused only by other failures integrated (rule W; R4 unit spec-w)

The owner, 2026-10-24, verbatim answers to the R4 planning session's questions after the prototype round that DECISIONS R4-M104
ordered: 「(a) 今、W だけで開く (推奨)」 and 「(a) SPEC の W の文に書く (推奨)」 (DECISIONS R4-M122).

- `Changes/2026-10-21 Failures Caused Only by Other Failures.md`: 取り込み済み (closed 2026-10-24); the file moved from `Proposals/`
  with only its status sentence replaced. Mapping:
  - §2's sentence → SPEC §15.6.5, a paragraph after the sentence on locals, unchanged, with the owner's clause appended ("and a read
    through a reference to a whole value counts as a Copy of that value", the prototype round's item 6). §8's citations → §14.8.3 (one
    sentence in Candidates) and §15.8.2 (its sentence on a returned body-local borrow). Example: §15.6.5's `store` and `keep` (§3's
    m-write4 and m-write rows), registered in `tests/diagnostics/spec-cases.json` as `15.6.5-derived-conflict`.
  - §1, §2's explanation and bullets, §5 and §7 → DECISIONS R4-M104 and R4-M122 (rationale, Principles, what the sentence leaves
    unchanged, and which supersessions take effect now and which with 2a-2 and 2g-5).
  - §3 and §6 item 1 → the prototype round of 2026-10-24 (every row that reaches a reading matches; no acceptance change). §4
    (implementation direction, H), §6 item 3 (R5's review of the publication part) and §9 → 2a-2's full-process design and R5's H3
    (R4-M104's order). Nothing is rejected and nothing stays open.
  - Corrections (the file is frozen), from the prototype round: §3's m-36f row is vacuous (P12 was deleted by Abstract Calls Reach by
    Paths, DECISIONS R4-M106, so the program has no conflict); the note after §3 expects m-write3's storage-end conflict to be derived,
    but there is none (the write `x = 2` ends x's Loans first, SPEC §15.6.3), only the independent write conflict; round 3's B1 (b) row
    (keepA) lists one conflict, but the program has a second, at local's storage end, derived from the relation at `v` (`p.*` receives
    v's value, a Copy of `local@ref`, at `a`); review-2's B1 (a) row lists one conflict, but the program has a second, at local's storage
    end, which the sentence derives per part (`p.*.0` receives a Copy of `local@ref` at `a`) and the prototype, without per-part facts,
    reads independent (SPEC-legal); §4 does not state the read-through rule SPEC now has. The prototype round's record:
    `Sketches/A5 Step 2/W prototype round/`.
  - Not implemented: A5's derivation is 2a-2's. No verdict changes, so STATUS is unchanged (its Diagnostics row already states that a
    Binding Origin failure stops ownership, the example's (a) difference). SPECJ and GUIDE are not refreshed.

## 2026-10-25 — Closure calls as receiver calls integrated (R4 unit spec-closure)

The owner, 2026-10-25, verbatim answers to the R4 planning session's questions after the 2x-P7 derivation round that DECISIONS R4-M99
ordered: 「(a) §7.7.2 の許可で決める (推奨)」 (D1), 「(a) 本体局所の源に限る (推奨)」 (D2), 「(a) 今開き、2c-D の設計と並行 (推奨)」 (timing) and,
on the round's F3, 「以下で決定します。(b) BU-28 を SPEC の読みにする（元の Origin）: 借り直しの子が親と同じ長さを持てる、と SPEC を直します。」
(DECISIONS R4-M123).

- `Changes/2026-10-21 Closure Calls as Receiver Calls.md`: 取り込み済み (closed 2026-10-25); the file moved from `Proposals/` with only
  its status sentence replaced. Mapping:
  - §2's sentence → SPEC §15.8.2, a paragraph before the table, its §15.6.5 citation dropped (the Fields statement is made there and
    §15.6.5 cites it), followed by the permissions and retention sentence (§2's first bullet, worded by 2x-P7's m-rc1 and m-rc2 and by
    D1). §2's bullets: §7.7.2's permissions and §7.7.3's receiver unchanged; the Closure Type unchanged; "per the table" → "by the
    receiver rules" (§15.8.2's second paragraph); the third paragraph kept with its reason and elision stated without the hidden
    receiver (§15.4.3; OQ-C2 (a)).
  - §3 → the table as a restatement; its last row (the catch-all) → D2's derived statement, merged into the second paragraph's sentence
    on a returned body-local borrow. §3's other bullets → §15.6.5 (the fixed-Origin sentence deleted, the body-local sentence citing
    §15.8.2) and §7.7.4 ("its result contract does not depend on its receiver"), as §5 maps them.
  - §4: option A adopted; B rejected (OQ-C2 (a)); C and D rejected (DECISIONS R4-M99). §6 and §8's step 2 → 2c-D's design (A5 step 2
    plan §4.5) and DECISIONS R4-M123's "2c-D implements". §7 → R4-M123's Principles. §8's step 1 → the 2x-P7 round
    (`Sketches/A5 Step 2/2x-P7 round/p7-round.md`): no difference but D1 and D2, both answered. §9 answered; §10 → p7-round §8.
  - Examples: §15.8.2's `update` (D1) and `take` (F3 and §3's Consuming row), registered in `tests/diagnostics/spec-cases.json` as
    `15.8.2-environment-retention` (the old path's conflict, (a)) and `15.8.2-bare-entry-origin` (R1's `Unsupported_Kd`, (b)).
  - Not the proposal's: F3 → SPEC §3.5.1 ("possibly the parent's own") and §7.7.2 (a bare entry's child has the meet of the Origins
    that contain it), DECISIONS R4-M123 and BU-28's note.
  - Corrections (the file is frozen): §5's "No example changes (H)" — two examples were added; §6's 2c-2 Exclusive row "the
    environment and captured exclusive referents" reads, by D1, `var` bindings and captured exclusive referents, since no Closure body
    can replace its environment; §3's catch-all row "is an error" holds only for a source whose Origin is body-local (D2); after the
    move, the links to the A5 step 2 plan and the S3 plan resolve at `../Proposals/2026-10-18%20A5%20Step%202%20Implementation%20Plan.md`
    and `../Proposals/2026-10-20%20S3%20Closure%20Origin%20Publication%20Plan.md`.
  - Not implemented: 2c-D (A5-F7). STATUS records the default pipeline's rejection of D1's `let`-binding form as an old-path limit until
    R6-check. SPECJ and GUIDE are not refreshed.

## 2026-11-03 — R7, R8 and R9 implementation plan

- [R7, R8 and R9 Implementation Plan](Changes/2026-11-03%20R7%20R8%20R9%20Implementation%20Plan.md): 一部取り込み (open). The owner
  adopted it on 2026-11-03 as the formal plan for R7 (Binding consolidation), R8 (library algorithms in Kimigayo, 28 intrinsics) and R9
  (the front-end remainder, the Documentation and toolchain moves, the final documents), with its exit gates and its three-session
  arrangement, and answered its questions RQ1–RQ17 as recommended (verbatim 「RQ1〜RQ17 を推奨どおりで承認します」; its status line, §0 and
  §2.2 record the outcomes; DECISIONS R7-M1–R7-M3). It is a working plan: no section is integrated into SPEC or IMPL, and no text is frozen.
- Its specification work goes separately, each as an explicit revision recorded here when it lands, its text shown to the owner first
  (RQ10): R7-SP1 (SPEC §10.1 step 5 or §8.1.3, §10.8, §15.3.4: Origins out of applicability, T1–T4), R7-SP2 (SPEC 8.2.3, only if C3 finds
  a gap), R8-SP1 (SPEC §22.1, §22.7, §22.9.1, §22.10.5, IMPL §21.1.3 and §21.4.4, the sections after the 72fb4b791 rewrite: the representation structs,
  the private primitives and intrinsics, `writeLine` as a body), R8-SP2 (§6.7 and §22.1: the lang attributes as identification), R8-SP3
  (§15.7 and §15.7.1: the whole-value updates as bodies), R8-SP4 (SETTLED's entry on representation structs), R9-B1 (IMPL §20.8.3's
  manifest); SPEC §8.4.4's OCC revision is proposed at R9's exit (RQ14). Adoption implies no implementation support.
- Revision 1 (2026-11-03, plan §14): R8-L0a's census corrected §5.2's unit parts and `.ll.in` dispositions, the allocation inventory and
  SP1–SP4's citations; the plan stays 一部取り込み (open), nothing frozen.
- Revision 3 (2026-11-06, plan §14, R6-check's exit H15): the R6-check items the owner moved to R7 are recorded with each decision:
  H7 and `BaseReferenceKoto.BasePath` (2026-11-05, verbatim 「推奨どおり」), R2b-D5's rename (2026-11-06, verbatim 「R7 に送る」), H11b-0
  and H11b into the Problem records (2026-11-06, verbatim 「Cで決定します」) with their named exceptions (R4-M108's twins with
  `IsTwinRecord` and MirSide's filter, OriginRecoveryTest's two pins, D-1, D-2); the plan stays 一部取り込み (open), nothing frozen.
- Revision 4 (2026-11-06, plan §14, R6-check's exit H15; the owner, verbatim 「一括承認します。」): §5.4's middle list takes G318,
  G258's W with G263 item 4, G289 (5), G220 (M's C-47 consented) and G157 (39) (R5's own row, no consent needed); `JudgeChains`
  and BU-72's three R4 tags are retagged R7 (M's C-47 consented to `JudgeChains`' retag, F's C-48 to the retags: `JudgeChains`'
  with G318, and BU-72's three); row 3 names
  H11b's two `UntilH11` test methods. With Revision 3 this fixes R6-check's exit list to R7 (DECISIONS R5-M194); the plan stays
  一部取り込み (open), nothing frozen.
- Revision 5 (2026-11-06, plan §14, the owner's workflow revision, DECISIONS Q14 and R7-M4): a Coordinator session takes the windows,
  the numbering and the project documents; the Full and Owner classes end, so §5.5's units run as Major units with one prototype-first
  candidate unless the owner instructs otherwise, and RP7 and RP21 end; RQ10's owner preview of SPEC text ends (SPEC and IMPL get an
  independent review). The plan stays 一部取り込み (open), nothing frozen.
- Revision 6 (2026-11-07, plan §14, DECISIONS Q15): RP11's and §3.2's window rules move to WORKFLOW "Windows" with the owner's size
  (at most five record- or acceptance-moving units, one acceptance mover per area, eight in all); the plan stays 一部取り込み (open),
  nothing frozen.
- Revision 7 (2026-11-07, plan §14, the R7 restart; the Middle's D-46 and the owner's O-21 「(ii) で決定」): Y2 takes G251 (5) with the
  explicit SPEC §7.7.3 revision and drops `EffectBounds.PlaceAccess`; Y3 and the Y1–Y5 line drop G233; §5.4 drops X-1a. The plan
  stays 一部取り込み (open), nothing frozen.
- Revision 8 (2026-11-07, plan §14, the R7 restart; the Front's D-47): phases A and B become one queue, since H5, H10, H12 and H14 are
  passed; I3, D1 and D3 state where they stand; G416 joins the Front's lane; the Position Rows links point to `draft/Changes/`. No
  unit's rule changed. The plan stays 一部取り込み (open), nothing frozen.
- Revision 9 (2026-11-07, plan §14; the owner's request to check the plan against dev, verbatim 「精査して、今後の作業に支障がある箇所があれば、
  Implementation Planを修正してください。」): the position, arrangement, order, gates and unit states follow dev `efe7f0b6c`; the Full and Owner
  labels became Major; §5.1 and §5.4 follow each issue's state; the mir ledger's rows go. No unit's rule changed. The plan stays 一部取り込み
  (open), nothing frozen.
- Revision 10 (2026-11-07, plan §14; the Front's D-49): §5.1 names the units revision 9 left open. The plan stays 一部取り込み (open), nothing
  frozen.
- Revision 11 (2026-11-07, plan §14; the Middle's D-51): §5.4 and §7.1 follow PLAN G396 and the A5 oracle's new place. Nothing frozen.
- Revision 12 (2026-11-07, plan §14; the owner's O-39 and O-40, verbatim 「(a) GO」 and 「(a) walk を恒久の部品として残す」): the HIR publisher stays; Y1 shrinks; G339 goes ahead with
  G338. Nothing frozen.
- Revision 13 (2026-11-07, plan §14; the owner's O-42, verbatim 「O-42はaで決定します」): §5.1 gains N7. Nothing frozen; SPEC 8.2.1 registers when it lands.
- Revision 14 (2026-11-07, plan §14; the owner's O-44, verbatim 「(a) 有効とする」): §5.1 gains V5. Nothing frozen.
- Revision 15 (2026-11-07, plan §14; the Back's D-60): R8-S1's first stop and split. Nothing frozen.
- Revision 20 (2026-11-07, plan §14; the owner's O-50, verbatim 「(A) 候補 A を採用する」): R8-S1's adopted design. Nothing frozen.
- Revision 21 (2026-11-07, plan §14; the Front's D-72): G416 U0 and U1's landing. Nothing frozen.
- Revision 22 (2026-11-07, plan §14; the owner's O-51 and O-52; the Middle's D-83): O2's row removes G553's conservative limit. Nothing frozen.
- Revision 23 (2026-11-07, plan §14; the Front's D-88): R7-I1's rows. Nothing frozen.
- Revision 24 (2026-11-07, plan §14; the owner's O-44 and O-54; the Front's D-90): V5's row; V5b added. Nothing frozen.
- Revision 25 (2026-11-08, plan §14; the Back's D-92): P5's row after R8-S1a. Nothing frozen.
- Revision 26 (2026-11-08, plan §14; the Front's D-94): N2's row splits; G250 leaves N2. Nothing frozen.
- Revision 27 (2026-11-08, plan §14; the Middle's D-96): rows Y1, Y2, Y3. Nothing frozen.
- Revision 28 (2026-11-08, plan §14; the Front's D-98): E1's row. Nothing frozen.
- Revision 29 (2026-11-08, plan §14; the Middle's D-99): row Y1. Nothing frozen.
- Revision 30 (2026-11-08, plan §14; the Back's D-100): A1's row; `IntrinsicId` 27. Nothing frozen.
- Revision 31 (2026-11-08, plan §14; the Middle's D-103): O2's row. Nothing frozen.
- Revision 32 (2026-11-08, plan §14; the Front's D-106): rows N2 and N3. Nothing frozen.
- Revision 33 (2026-11-08, plan §14; the Back's D-110): rows S1 and P5. Nothing frozen.
- Revision 34 (2026-11-08, plan §14; the Front's D-113): row N3 split into N3a, N3b, N3c. Nothing frozen.
- Revision 35 (2026-11-08, plan §14; the Middle's D-117): row F5. Nothing frozen.
- Revision 36 (2026-11-08, plan §14; the Middle's D-119): row F1, naming review 1's Q2 (the Body<Item> entries have no loops). Nothing frozen.
- Revision 37 (2026-11-08, plan §14; the Middle's D-127): row F2. Nothing frozen.
- Revision 38 (2026-11-08, plan §14; the owner's O-68, verbatim 「O-68はeでお願いいたす」; the Back's D-133): rows RQ11, K1 and §6's representation-struct row. Nothing frozen.
- Revision 39 (2026-11-08, plan §14; the Front's D-144): row N3b. Nothing frozen.
- Revision 41 (2026-11-08, plan §14; the owner's O-85 (a); the Middle's D-150): row F3. Nothing frozen.
- Revision 42 (2026-11-09, plan §14; the Front's D-152): rows V2, D2 and C2. Nothing frozen.
- Revision 43 (2026-11-09, plan §14; the owner's O-80 (b), O-82 and O-89 (a); the Front's D-148): row C8. Nothing frozen.
- Revision 44 (2026-11-09, plan §14; the owner's answer to the Coordinator's slot-gap proposal): §3.2 and §9, a 15-minute build gap
  between quiet slots. Nothing frozen.
- Revision 45 (2026-11-09, plan §14; the owner's answer to the Coordinator's review of the caps): §3.3, designers and reviewers at
  most three together per session; watchers wake only on rows that need an answer. Nothing frozen.
- Revision 46 (2026-11-09, plan §14; the Front's D-168): §5.0's N1 row, e split into e1, e2 and e3. Nothing frozen.
- Revision 48 (2026-11-09, plan §14; the Back's message): W2t lands before W1's remaining units. Nothing frozen.
- Revision 49 (2026-11-09, plan §14; the owner's 「Adopt now」): quiet slots by one guard (`quiet_guard.py`) and a begin handshake. Nothing frozen.
- Revision 50 (2026-11-09, plan §14; the owner's 「Adopt all three」): R7 spread over the three sessions (DECISIONS Q18). Nothing frozen.
- Revision 47 (2026-11-09, plan §14; the Front's D-186): P5's row after G589's `EffectsLimit` removal. Nothing frozen.
- R8-SP3 (2026-11-09; the Back's D-181; drafted by R8-U1's designer, independent review ACCEPT): SPEC §15.7's first sentence
  states `replace`, `exchange` and `swap` as safe functions with bodies whose unsafe obligations the section's rules meet, and
  a call is checked against those rules, never a body. §15.7.1 is unchanged (the reviewer chose the draft's second option). No
  rule changes; SPECJ follows (RQ10). Nothing frozen.
- R8-SP2 and R8-SP4 (2026-11-09; the Back's D-214; drafted by R8-G1's designer, independent reviews ACCEPT, SP2's after the owner's
  O-121 (a)): PLAN10's (`Proposals/2026-10-10 Compiler Size Reduction and Single MIR Plan.md`) §5.8 「識別」 and its §11 row "SPEC §6.5,
  §22.1, IMPL §21" go into SPEC §6.7, §6.3.1, §14.2.1, §22.1, Appendix F and IMPL §21.3.4: some Kimi declarations have no Kimigayo
  definition and may omit their Body; the Kimi Kotonoha's own sources may carry implementation Attributes, which identify a declaration
  and add no rule or form; IMPL §21.3.4 names `#Lang`, `#Intrinsic`, `#CallerLocation` and `#Unsupported`; Appendix F's
  `ForeignFunctionDeclaration` becomes `BodilessFunctionDeclaration`. SETTLED's constructor entry states that the Attributes grant no
  rule, and RQ11's entry (the managed Types as ordinary structs) is added. No user program changes validity or record; SPECJ follows
  (RQ10). Frozen: 「識別」's first three sentences (its implementation sentences stay plan text); the R7/R8/R9 plan's text is not.
- Revision 51 (2026-11-09, plan §14; the Middle's D-209): F4's row after R9-F4's landing (DECISIONS R9-M5). Nothing frozen.
- Revision 52 (2026-11-10, plan §14; the Front's D-273): I2's row after I2-core's store landed (DECISIONS R7-M18; O-129 (a)). Nothing frozen.
- Revision 53 (2026-11-11, plan §14; the Middle's D-311): M2's row after R9-M2 landed (DECISIONS R9-M6); B1's row gains R9-M2's notes. Nothing frozen.
- Revision 54 (2026-11-11, plan §14; the Front's D-317): C2's parts and order after the owner's O-148 (b) (part e first, e1 then a1). Nothing frozen.
- Revision 55 (2026-11-11, plan §14; the Front's D-319): C2's part b keeps its own part after c2; §4.4 names C2e1. Nothing frozen.
- Revision 56 (2026-11-11, plan §14; the Middle's D-323): M1's row after R9-M1 part 1 landed (DECISIONS R9-M7), with parts 2 and 3, the splits of Documentation's members over a structure limit, as new §5.3 rows. Nothing frozen.
- Revision 57 (2026-11-11, plan §14; the Middle's D-371): M1 part 2's row after R9-M1 part 2 landed (no DECISIONS entry); M1 part 3's row corrected (`ParseInlines` nesting 6, `IndexParentheses` dropped) and given `SetInlineText`'s and `TryEntity`'s nested conditionals. Nothing frozen.
- Revision 58 (2026-11-11, plan §14; the Back's D-379): RQ13's outcome: R8-L1 adopted by the owner's O-170 (a) on the Back's T-122 measurement (Hello cold Bind +54.7% over R8's start); §5.2's L1 row updated. Nothing frozen.
- Revision 59 (2026-11-11, plan §14; the Front's D-332): C2's row after R7-C2e1 landed (DECISIONS R7-M20; RP8 by the owner's O-176 (a)). Nothing frozen.
- Revision 60 (2026-11-11, plan §14; the owner's decision in K's session): RP8 scoped: an open-issue fix books no timing slot; timing stays for a hot-path change, a back unit's generated code and the plan's units; a checkpoint after every fifth landed window (DECISIONS R7-M21). Nothing frozen.
- Revision 61 (2026-11-11, plan §14; the owner's decision in K's session): §3.3's seat caps: the Front 4 implementers and 4 designers and reviewers, the Middle and the Back 2 and 2 each; one Front implementer and one designer seat kept on R7's core chain. Nothing frozen.
- Revision 62 (2026-11-12, plan §14; the Back's D-462): after R8-S2b2 (DECISIONS R8-M30) `formatInteger128`'s two defines are `FormatInteger128Runtime.ll.in`'s, so W2 deletes `Utf8FormatRuntime.ll.in` whole (§5.2's W2 and X1 rows, §10.2's item 3). Nothing frozen.
- Revision 63 (2026-11-12, plan §14; the owner's decision in K's session): RP8 for a behaviour-preserving R7 unit: no per-unit timing slot; the deterministic checks and the checkpoints after every fifth landed window (DECISIONS R7-M22). Nothing frozen.
- Revision 64 (2026-11-13, plan §14; the Middle's D-514, the Front's D-503): M1 part 3's row after R9-M1 part 3 landed (no DECISIONS entry; `MarkdownUnicode.IsWhitespace` deferred to PLAN G818); the O3 row's G195 item done. Nothing frozen.
- Revision 65 (2026-11-13, plan §14; the Back's D-518): after R8-S2d2 (DECISIONS R8-M30) §5.2's S2 row records S2d2 done (the shim's removal), and the L0 and S2 rows name `formatInteger128`'s runtime as `FormatInteger128Runtime.ll.in`'s `__kimi_format_integer128` and `__kimi_decimal_div10` (since R8-S2b2). Nothing frozen; the R8, S2 and W2 rows name `FormatKind` by S2d2's name, `StringFormatKind`.
- Revision 66 (2026-11-13, plan §14; the owner's approval of K's slot proposals (1) and (2) in K's session, verbatim 「(1) と (2)を適用して下さい」): §3.2 and §3.3's build gap between two quiet slots is 5 minutes (was 15) and none between one session's consecutive slots; a slot still starts only when quiet_guard reports FREE. Nothing frozen.
- Revision 67 (2026-11-13, plan §14; the Middle's D-545): §5.3 gains the F6 row, R9-F6 "parser member limits" (twelve behaviour-preserving units in four batches; batch A done with R9-F6 batch A). Nothing frozen.
- Revision 68 (2026-11-13, plan §14; the Back's D-540): after R8-W2 c1 (DECISIONS R8-M39) §5.2's W2 row records part c's c0 and c1 done, next c3b and c3a. Nothing frozen.
- Revision 69 (2026-11-13, plan §14; the owner's adoption of K's three R7 proposals in K's session, verbatim 「O-244 a O-245 a R7 の 3 案（A・B・C） ABC全て で決定します。」): §3.3's R7 core seats are two and two, open issues during R7 are fixed at once only for class 1, wrong code or a blocker (the others go to the R7 unit rewriting their component or after R7's exit), and small fixes in one component are bundled into one unit. Nothing frozen.
- Revision 70 (2026-11-13, plan §14; the Back's D-557): after R8-W2 c3b (DECISIONS R8-M24's amendment) §5.2's W2 row records part c's c3b done, next c3a. Nothing frozen.
- Revision 71 (2026-11-13, plan §14; the Back's D-558): after R8-W2 c3a (DECISIONS R8-M24's c3a amendment) §5.2's W2 row records part c's c3a done, next c2a and c2t, c2b, c4. Nothing frozen.
- Revision 72 (2026-11-13, plan §14; the Front's D-559, its planning decision after C2b's design): §4.2 and §5.0's C2 row: b1 stays C2b, b1' joins c2's part 3, b2 and V5b-2 join e2 as the nominal re-entry rule's first reader, b3 follows e2 and c3; PLAN G588/G629 name e2. Nothing frozen.
- Revision 73 (2026-11-13, plan §14; the Front's D-571): after R7-C2a a1 (DECISIONS BU-199; the owner's O-246 (a), verbatim 「a」) §5.0's C2 row states part a (`Enumerate`, a1 landed, its RP8 recovery condition on c3 and e2), a0 as C9's (§5.1 moves it from C2's row to C9's; revision 42's sentence superseded), c2 as its own Major unit, c3's added condition, and e2 and f as later Major units with their own design reviews; §5.0 gains the C2 census table; §4.2 reads "C2" as C2a1 for C3-C6 and P3. Nothing frozen.
- Revision 74 (2026-11-13, plan §14; the owner's O-248 (b) in K's session, verbatim 「O-248 b」, with the Front's D-573): §4.2 and §5.0's C2 row: R7-C2 c1' withdrawn, its row (2) fix in c2-2 and its six lookups in c2-3. Nothing frozen.
- Revision 75 (2026-11-13, plan §14; the owner's adoption of the Middle's combined oracle in the Middle's session, verbatim "Yes, adopt it", the Middle's D-584): §3.3's RP17 bullet and §7.1's Acceptance row: one A5 oracle per window for the units landing together. Nothing frozen.
- Revision 76 (2026-11-14, plan §14; the Front's D-619, with R7-C2c2 c2-2): §5.0's e2 entry: e2-3 extends only depth-1 requests (c2-2), restating c2's design review note B. Nothing frozen.
- Revision 77 (2026-11-14, plan §14; the Front's D-635, with R7-C2e2 e2-1 and the owner's O-281 (a)): §5.0's e2 entry in six parts with e2-1's lifetime; §4.2's e2-1 order. Nothing frozen.
- Revision 78 (2026-11-14, plan §14; the Middle's D-638, with R9-F6 batch B): §5.3's F6 row marks batch B done. Nothing frozen.
- Revision 79 (2026-11-14, plan §14; the Middle's D-639, with R9-F6 batch C): §5.3's F6 row marks batch C done. Nothing frozen.
- Revision 80 (2026-11-14, plan §14; the Middle's D-640, with R9-F6 batch D): §5.3's F6 row marks batch D done. Nothing frozen.
- Revision 81 (2026-11-14, plan §14; the Front's D-641 and D-633, with R7-C2e2 e2-2): §5.0's e2 entry (e2-2 in three parts, e2-2c closed), c2's arithmetic part, c3's `IsRecursive`, the C2 table's rows. Nothing frozen.
- Revision 82 (2026-11-14, plan §14; the Back's D-649, from R8-W3's design census): §5.6's R8-W3 hold row names the files W3 edits
  (`MirBuilder.Expansions.cs`, and `Binding.Sequences.cs`, `Binding.Hir.Adjust.cs`, `HirVocabulary.cs` beside `ExpansionPlan.cs`);
  §5.2's W3 row's kernel and size (about −70 in src); RP20's shim count (three). Nothing frozen.
- Revision 83 (2026-11-14, plan §14; the owner's removal of every line, character and size limit, DECISIONS Q19): the statement,
  token and line-length limits, PLAN's 500 lines and the commit message's length are gone; F6's and M1's rows stand as records; X1's
  structure check reads the remaining limits; D1-D3 drops G438 (closed) and §5.4's G289 (5) its 171-character clause. Nothing frozen.
- Revision 84 (2026-11-15, plan §14; the Front's D-659, with R7-C2c2 c2-3): §5.0's C2 row: e2 also completes name discovery through
  the view's identity closure (dm1); c2-5's and c2-4's completion conditions (c2-3b's staged removal, the Callable rows' identity
  normalization); e2-2c's entry (e2-2's index takes c2-3b's `RowKind`); c2-3's Semantics part is c2-3e. Nothing frozen.
- Revision 88 (2026-11-17, plan §14; the Back's D-750): R8-SP1 is absorbed with no SPEC or IMPL text. PLAN10 §11's SP1 row went as
  follows: the layout into IMPL §21.1.3 (DECISIONS R8-M1, O-41 (a)); the private primitives and intrinsics into SPEC §22.1's
  paragraph and IMPL §21.3.4 (R8-SP2), with no per-section statement since no section claims a supplied definition; `writeLine` a
  body with no text, §22.7 stating behaviour only. §22.9.1, §22.10.5 and IMPL §21.4.4 already match the bodies; W2 kept §22.10.5's
  closed list. Nothing frozen; no SPECJ change.
- Revision 89 (2026-11-18, plan §14; the Back's D-754, with R8-I1): §5.2's I1 row records the landing (DECISIONS R8-M52); RQ16
  takes its else branch, since R8's formatter does not format i128, so `FormatInteger128` is removed in a post-reduction unit by
  measurement; RQ16's rows unchanged. Nothing frozen.
- Revision 90 (2026-11-18, plan §14; the Back's D-752): §10.2 item 3 names `IntrinsicDisposition.Of` and `Effect`, which R8-M45
  deleted, as RP20 does; the record stays. Revision 30's `IntrinsicId` 27 replaces the 28 left in §0's summary, §1.1's R8 row and
  §12's COMPILER_ARCHITECTURE row; RQ9 and RP18 unchanged. Nothing frozen.
- Revision 91 (2026-11-18, plan §14; the Middle's D-773): B1's row after R9-B1 landed in W-256 (DECISIONS R9-M11), with its true size.
  Nothing frozen.
- Revision 92 (2026-11-18, plan §14; the Back's D-788, with G949 Stage 2's U0b-P3): Y4's row counts 32 properties, since U0b-P3
  deleted the four call and conversion currency getters with `HirTables.HasCurrentBinding`'s forwarding, `Koto.HasCurrentBinding`
  (DECISIONS R8-M51). Nothing frozen.
- Revision 93 (2026-11-19, plan §14; the Front's Q-499, with R7-I4): I4's row after its landing in W-261, its stale text corrected:
  `Binding.Interpolation` never tested `EvaluatedKoto`, `ExpansionPlan`'s part landed with R5 Q15 (c2005bd44), and I4's size is +5/−2,
  not +40/−60. Nothing frozen.
- Revision 94 (2026-11-19, plan §14; the Front's Q-503, with R7-V2d): V2's row records V2d's landing in W-262 (DECISIONS R7-M37,
  `FnSig`); the 71 syntax reads of a declared parameter Type and the name contract's receiver read it staged go to P3's row (the call
  forms' 47) and Y4's row (the other 25). Nothing frozen.
- Revision 95 (2026-11-19, plan §14; the Front's Q-516, with R7-I2 c): §5.0's I2 row records c's landing in W-266 (DECISIONS R7-M40,
  superseding R7-M18 in part): a candidate's trial owns a frame and the invariant mark is a frame column, in place of candidate
  evaluation through snapshot and rollback. Nothing frozen.
- Revision 96 (2026-11-19, plan §14; the owner's hand-over, verbatim 「(a) Yes, hand them over」): §3.1 names the R7 units
  that run outside the Front (the Back: T2, N5, T1, E2, P2; the Middle: O1, O2) and §5.1 marks their ids; the Front reviews
  them. Nothing frozen.
- Revision 97 (2026-11-19, plan §14; the Back's T2 and N5 designs, C-402 and C-403): T2's row counts ten units (U10
  `ArithmeticContracts`), N5's row 79 matches in 54 files. Nothing frozen.
- Revision 98 (2026-11-19, plan §14; the Back's R7-N5 B1a and R7-T2 U1, U2): N5's count 76 after B1a, its O6 and O3
  as PLAN G1069 and G1070; T2's U1 and U2. Nothing frozen.
- Revision 99 (2026-11-19, plan §14; the Middle's R7-O1 design Revision 0 and Q-O1-1, agreed by the Front): H11b's remainder
  becomes O1's phases H1-H2 (the Middle implementing, the Front reviewing every Binding hunk); O1's row: `LocalRegions` stays,
  Begin/Keep/End already gone, size about −700/+300. Nothing frozen.
- Revision 100 (2026-11-19, plan §14; the Front's Q-518, e2-3a with e2-3b-cached): §5.0's e2 entry names e2-3a and
  e2-3b-cached as landed (DECISIONS R7-M46, R7-M47), e2-5a's temporaries removed, the inferred half PLAN G1001's.
  Nothing frozen.
- Revision 101 (2026-11-19, plan §14; the Back's R7-N5 B4 and B5b): N5's count 70 after B4 and 67 after B5b; G1077 closed.
  Nothing frozen.
- Revision 102 (2026-11-19, plan §14; the owner's orders in K's dialog, DECISIONS Q22; the Middle's D-872 and the Front's D-874):
  the 90% rule is abolished; §10.1's new item 6 makes G396's remaining items (§5.4) R7 exit conditions; §5.1's stream Z (Z1–Z24,
  Z14 unused; DECISIONS R7-M53) holds G396 (1), (3) and (4) and G147 (2) as R7 exit units; Z24 is settled by SPEC 4.7.1 step 3
  and 5.4 (the owner's O-445 (A)), one test row remaining. Nothing frozen.
- Revision 103 (2026-11-19, plan §14; the Back's R7-P2 design review ruling 10 and P2's commit 1, Q-544): §5.0's P3 row, §5.1's
  P2 row and §6 name the code's `CallEvaluation` and `EvaluatedCandidate`; P2's row records commit 1 (DECISIONS R7-M52).
  Nothing frozen.
- Revision 104 (2026-11-22, plan §14; the Front's Q-632, with R7-V2c): V2's row records V2c's landing in W-306 (DECISIONS R7-M74,
  `ImplTable.Builtin`, the built-in conformance rows keyed on the Type and the Contract declaration's identity); C9's row names the
  Composed row's proof and the primitive refutation as Prove's and SPEC 8.7.4's supplies as one statement with it (PLAN G1235).
  Nothing frozen.
- Revision 105 (2026-11-22, plan §14; the Front's D-1032 and D-1033, F's P1 ruling 1, R7-P1's census on dev 43fc18f6c): P8's
  row drops G274, P9's G51 and P10's G265, and §5.1's absorbed table all three (PLAN G51 closed as not a defect, SPEC 12.3.1 and
  12.3.3; G274 and G265 closed, no longer reproducing; R7-P1 keeps their programs as guard rows). Nothing frozen.
- Revision 106 (2026-11-22, plan §14; the Front's D-1034, R7-C8's state check): C8's row records U-D3 as landed in substance
  with G647 (`2f7d4a10d`, DECISIONS BU-175) and names what is left: U-D3r's fail-first rows, G140 U3 and G309-R. Nothing frozen.
- Revision 107 (2026-11-22, plan §14; the Front's D-1044, F's V2e/V2f/V1c ruling 1, R7-V2f's state check): V2's row
  records V2f as done with V2a and its DeclQuery kind as moved to C9 (a bound reference to a library Contract carries the
  frozen library declaration; completing such a query throws in `SetQueryState`); C7's prerequisite is met; C9's row takes
  the kind. Nothing frozen.
- Revision 108 (2026-11-22, plan §14; the Front's Q-643 and D-1053, F's V2a2/C3b rulings 1 and 2, R7-V2a2's landing): V2's
  row records V2a2 as landed in W-309: `ImplTable.Find` and `TryPath` hand out only what the running pass registered
  (DECISIONS R7-M16's R7-V2a2 amendment); e6 and t1, valid programs the Bind after an edit rejected, are accepted. Nothing
  frozen.
- Revision 109 (2026-11-22, plan §14; the Front's Q-645 and D-1055, F's C8 rulings 1 and 2, R7-D3 D3-1's landing): D3's row
  records D3-1 as landed in W-309: ClosureType's `FixedAtoms` walk no longer crosses a Closure's signature, so a closure chain's
  formations are linear (DECISIONS BU-73's R7-D3 D3-1 amendment; PLAN G348 F1); D3-2 takes `UnimagedClosure` and
  `ClosureArgumentVariance`. Nothing frozen.
- Revision 110 (2026-11-22, plan §14; the Back's D-1063, the owner's O-486 1 (a) and 2 (b), R8-X1's review of exceptions):
  §10.2 item 3 excepts Array `appendAll` from the A4-summary agreement, R8's decided exception at X1 (PLAN G400); §5.2's X1 row
  names L2 (PLAN G597) as R8's exit work before X1's exit run. Nothing frozen.
- Revision 111 (2026-11-22, plan §14; the Front's Q-646 and D-1058, F's V2e rulings 1-3, R7-V2e's landing): V2's row
  records V2e as landed in W-310: SPEC 9.1's duplicate check compares only functions of one `SignatureHash` over `FnSig`
  (DECISIONS R7-M77, superseding R7-M37's `SignatureKey` clause: no key type); the group checks left pairwise are PLAN
  G1249. Nothing frozen.
- Revision 112 (2026-11-22, plan §14; the Front's Q-647 and D-1059, F's C8 rulings 1 and 4, R7-C8 U-D3r's landing): C8's
  row records U-D3r as landed in W-311: fail-first rows for InputOrigins and SameExceptOmittedOrigins;
  AddTypeClauseObligations, Mentions and SolveOmittedOrigins stay reading only past their old counts. Nothing frozen.
- Revision 113 (2026-11-22, plan §14; the Front's Q-648 and D-1062, F's P1 ruling 1, R7-P1's rows): P1's row records its rows
  as complete, landed in W-311 (Q-648) (fail-first for P2, P3, P4 T4, R1e and I3; the cost rows; SP1's T rows labelled from D-1042's
  text); its Explicit open row ix-mis (two `Indexable` conformances, an index fitting neither) is PLAN G1252. Nothing frozen.
- Revision 114 (2026-11-22, plan §14; the Back's Q-663 and D-1093, B's U10 rulings 4 and 6, R7-T2 U10's landing): T2's row records
  U10's split of the root `ArithmeticContracts` by owner: `Supports` into `TyCtxt.HasBuiltinArithmetic`, `IsArithmetic` and `IsLeft`
  into `KimiLibraryCatalog.IsArithmeticContract` and `IsLeftContract`; the compiler root holds only P3's `StrictBestCandidate.cs`.
  Nothing frozen.
- Revision 115 (2026-11-22, plan §14; the Front's Q-667 and D-1103, F's D2 rulings 1, 2, 4 and 5, R7-D2 c's landing): D2's rows
  record c as landed in W-317 (`IndexWalk`, one iterative walk over the child slots replacing `IndexVisitor`, `RowReset` and
  `TestSyntaxVisitor`; DECISIONS R7-M79) and b as a census line that closes when the N5 batch holding `shapeJudgments` lands; N5's
  row: the census gains `shapeJudgments` (Koto-keyed through `ShapePair`'s fields, invisible to the line-regex ratchet; 24 → 25 on
  dev), converted or deleted in one N5 batch with a type-aware ratchet row (PLAN G1069). Nothing frozen.
- Revision 116 (2026-11-23, plan §14; the Front's Q-693 and D-1143, F's V2a2/C3b rulings 1, 3 and 4 and ruling (A), R7-C3 b's
  landing): C3's row records b as landed in W-322 (`SelectConformance`, one selection of a Type's conformance by a Contract;
  DECISIONS R7-M82) and its remainder C3b-2 (PLAN G1300: a specification whose qualifier names a conformance of several members)
  as next. Nothing frozen.
- Revision 117 (2026-11-23, plan §14; the Back's D-1179, B's X1 ruling 3, R8-X1 U4's records): §5.2's L1 row records L1 as
  landed whole (DECISIONS R8-M51, R8-M53-M55); X1's row records that L2 landed before the exit run (U1 Q-661 W-317, U2 Q-671
  W-319, U3 Q-677 W-322; DECISIONS R8-M58, R8-M59) and that X1's exit run was at 6e8ffd3b4; §10.2 item 3 reads `IntrinsicId` 27
  for R8's set, 29 with OSF2's `VolatileRead` and `VolatileWrite` (the owner's O-489; DECISIONS T-M23). Nothing frozen.
- Revision 118 (2026-11-23, plan §14; the Back's D-1186, the owner's O-513 (c) and O-514 (a), R8's exit): X1's row records
  that R8 exited 2026-11-23 (DECISIONS R8-M60; the owner's O-513 (c), O-514 (a)). No other decision changes. No SPEC or IMPL
  text. Nothing frozen.
- Revision 119 (2026-11-24, plan §14; the owner's adoption of the Coordinator's three process proposals in K's dialog, verbatim
  「3案とも採用します。作業を開始してください。各セッションに意見を聞き、問題なければ適用してください。」; DECISIONS Q23): §3.3's RP17 bullet: an A5 or acceptance mover runs
  the combined A5 oracle on its head merged with the newest dev before its Ready line; the Middle's consent labels the differing
  programs from SPEC, builds at least three adversarial invalid twins and runs MIR codegen, without reading the change's code; the
  window's G-O stays. §9: board cells and log lines of about three or four lines, linking files for detail. The rest of Q23 is
  WORKFLOW's. For new units. No SPEC or IMPL text. Nothing frozen.
- Revision 120 (2026-11-25, plan §14; the Back's D-1257, R7-N5 B7's landing): §5.0's D2 row closes b's census line
  (`shapeJudgments` is a pass memo keyed by `SourceRef`s; DECISIONS BU-220's R7-N5 B7 line); §5.1's N5 row's exit reads
  ArchitectureRulesTest's `NodeKeyedTablesStayAtTheirSites`, which replaced the line regex, at 0 for Binding's types. No SPEC or
  IMPL text. Nothing frozen.
- Revision 121 (2026-11-26, plan §14; the Middle's D row, R7-P5's census on dev 0ed650c96): §5.1's P5 row splits into P5a (A4
  reads `TyCtxt.Witness`; the legacy comparison composition, E7 and A4's Limit class with Z7's M5 and M6) and P5b (the materializer
  and the standard Property witness bridges), both before P3; P6 and P11 need P5b; §4.2's chain and gate, §4.3, §5.6's hold row and
  the Z7 row follow. P5's "after H11b" (R5-M182, R4-13: A-12 does not land before H11) is read as §4.2's gate, R7-E1 and H11b-0,
  both landed, with H11b's remainder (O1 H1-H2). No SPEC or IMPL text. Nothing frozen.
- Revision 122 (2026-11-27, plan §14; the Middle's D-1330, R7-O1 c+f's landing): §5.0's O1 row marks c done (Q-818) and
  keeps f with its reason (DECISIONS R7-M120). No SPEC or IMPL text. Nothing frozen.
- Revision 123 (2026-11-28, plan §14; the Middle's D-1356 item 5, R7-O2 A4-L's landing in W-392): §5.1's O2 row drops
  "through I2's OriginVar" (O-442 (a), R7-M89), reads "`SolveLocalBounds` goes" (a declaration-time candidate stays,
  `FixDeclaredRegions`'), marks A4-L landed (R7-M128) and A4-P dropped (SPEC 14.8.3, 14.6.2), and depends on A1+A2, O1 H
  and G230 (A) (landed) for I2 and O1. No SPEC or IMPL text. Nothing frozen.
- Revision 124 (2026-11-28, plan §14; the owner's O-553 (b), K's question with the R7 census on dev c76f8d461): §3.1 moves
  R7-P6, P3, P7-P11 and T3 to the Back and C5, C7 and C9 to the Middle (after its own units); §5.1's rows carry (B) or (M);
  the revision 96 paragraph's Front list drops them. No SPEC or IMPL text. Nothing frozen.
- Revision 125 (2026-11-28, plan §14; the Middle's D-1363, the owner's O-554 (a)): §5.1's Z13 row's "no spec variant" reads
  SPEC 14.10.3's second block, the case `14.10.3-abandoned-comparison`. SPEC 14.10.3 gains an example block (D-1363); no rule
  text changes. Nothing frozen.
- Revision 126 (2026-11-28, plan §14; the Back's D-1373, R7-P8's census on dev ea330577d, the Front's rulings F 14:05 (2) and P8-F1 (c), R7-P8a's
  landing in W-398): §5.1's P8 row drops G396 (9) (closed on dev by 5ab3f441e and 8d743e1ce8), takes G356 (P8b) and G343
  (P8a) without E, and marks P8a landed (Q-855, DECISIONS R7-M135); I3, §4.1, §4.3 and the absorbed-issue table drop G356
  from I3 (the table moves it to P2–P11 and drops G396 (9)), and the table drops G343's adapter from E; §5.6's N3 and E2–E4
  row drops P8. No SPEC or IMPL text. Nothing frozen.
- Revision 127 (2026-11-28, plan §14; the Middle's D-1374, the owner's O-558 (c)): §5.1's V3 row retires with no code change
  (DECISIONS R7-M138, superseding R3-6's "until R7's declaration table"): `MirDefKey` stays keyed by `BindingSymbol`. §1.1's R7
  row marks the input retired; §3.1's Middle row, §4.1, §4.2's Middle chain and §4.3 drop V3, §5.6 its row and §6 its
  `MirDefKey(DeclId)`. No SPEC or IMPL text. Nothing frozen.
- Revision 128 (2026-11-28, plan §14; the Back's D-1378, R7-P10's census on dev 6ad5db1203, B's runs on dev 5b04b1bec, the
  Front's yes F 20:33 and its P10-A read F3): §5.1's P10 row is renamed "G267's Binding remainder" and keeps G267's A, B and F
  (no P3 file); the Dictionary items are G980's and G858's; PLAN G267 drops the annotated arm and the `let` Closure's hidden
  conflict (both reported on dev) and reads Capture's Type-source fact as BU-234's `TypeSource`. No SPEC or IMPL text. Nothing
  frozen.
- Revision 129 (2026-11-28, plan §14; F's SE-1, the R7 small exit seat's `artifacts/units/r7-small-exit/f-ruling.md`): §5.1's Z24 row
  reads done (its test row landed, 692a320fa4 and 4dcc0c3c0a); SP2's row gains its halves (`cyclic` verified by reading, decision
  10's half waiting on G302, the MIR half C3 e and Y5's); the E1-E6 row drops G239's display (its one home is the O3 row). No
  SPEC or IMPL text. Nothing frozen.
- Revision 130 (2026-11-29, plan §14; F's C2E24-1, `artifacts/units/r7-c2e24/design.md` §4): the C2 row reads "e2-4 closed by R7-C3
  C3-1 and C3d (DECISIONS R7-M63, R7-M108)"; the census row "source-state `Invalid` writers" reads "stay (the validation's
  published verdict, read by the consult; R7-M63)"; the proof census row reads `PathEvidence` (R7-M63) in place of
  `ResolveConformance`'s Invalid walk. No SPEC or IMPL text. Nothing frozen.
- Revision 131 (2026-11-29, plan §14; the Middle's R7-C7, `artifacts/units/m-c579/design-c7.md`): §5.1's C7 row records its
  landing (DECISIONS R7-M133). No SPEC or IMPL text. Nothing frozen.
- Revision 132 (2026-11-29, plan §14; the Middle's D-1408, R7-C9's re-census `artifacts/units/m-c579/census-c9.md` on dev
  c53e811d84, K's rulings 11-29 05:31 and 07:14): §5.0's and §5.1's C9 rows replace part a ("`BoundContracts` folded", moot:
  G705's canonical reference path) with V2f's `EffectBounds` DeclQuery kind on Contract declarations, a bound reference keeping
  no table, after C7; part b's design places the collision unifier; §5.1's counts follow dev (14 of 15 entries; 5 of 8 cycle
  guards gone and 2 no guards, so `normalizingAssociated` is the one left; the fixed points no one memo, each loop going in or
  after its named part; `IdentityPremise`'s closure gone), and its Prereq cell adds C6 b/c and D2 d3 and f; §6's `ImplTable`
  row names the three folded files. No SPEC or IMPL text. Nothing frozen.
- Revision 133 (2026-11-29, plan §14; the Middle's R7-C9 census row 7, Q-898, `artifacts/units/m-c579/d-row-ct.md`): §5.1's C9
  row records that `batch.CheckedTypes` became a `visitedParts` query (a209f8d440). No SPEC or IMPL text. Nothing frozen.
- Revision 134 (2026-11-29, plan §14; the Middle's Q-903, R7-C9 V2f's landing, `artifacts/units/m-c579/design-c9v2f.md` r2): §5.1's
  C9 row marks V2f's part landed (DECISIONS R7-M164); §1.1's R7 row and §5.1's V2 row read `EffectBoundTable` as the `EffectBounds`
  DeclQuery kind's output, no longer an R2b-D3 view waiting for readers. No SPEC or IMPL text. Nothing frozen.
- Revision 135 (2026-11-28, plan §14; R7-P3's core design, `artifacts/units/r7p3/design-core.md` r2.1, independent review ACCEPT
  WITH CONDITIONS, F's agreement): §5.0's P3 row names the parts (a2-0 to a2-3, a3, b-k, e2, m; l dropped); §5.1's P3 row gets the
  step order (SPEC 7.4.4's call contract before completion) and I2 d1 as the prerequisite of a2-3 and the later parts only; the
  order rows P3 against C5 and I2 against P3 follow (DECISIONS R7-M132). No SPEC or IMPL text. Nothing frozen.
- Revision 136 (2026-11-29, plan §14; R7-N6's remainder moves to the Back, the Front's census and the Back's agreement): the
  phase row A/B and the Next row list N6 (N6b, N6c) under the Back; N6a landed as Q-875. No SPEC or IMPL text. Nothing frozen.
- Revision 137 (2026-12-01, plan §14; R7-P3's empty parts and the closed units, B's censuses `artifacts/units/r7p3/census-rest.md` §1
  and §5 and `artifacts/units/b-census-1130/startable.md`): §5.0's P3 family row records b, f, h, i and k closed empty with no seat, c
  folded into a3, e into e2, d as P3's base part and l dropped; §5.1's P2, P6, P10, E2, T1 and T2 rows record their landings
  (DECISIONS R7-M52, R5-M36, R7-M145, R7-M156, R7-M61, R7-M62, R7-M54, R7-M56, R7-M70). No SPEC or IMPL text. Nothing frozen.
- Revision 138 (2026-12-01, plan §14; R7-V2b withdrawn, F's ruling V2B-1 `artifacts/units/r7-v2b/f-ruling.md`): §5.1's V2 row
  records V2 done with V2b withdrawn (its state part R7-D2 d3's verdict row, no `Kind`, the record keeps SPEC's name, path, not
  `ImplDecl`); §5.0's D2 row gives d3 the verdict row; §6's row names `ImplTable` (paths); DECISIONS R7-M16 amended. No SPEC or
  IMPL text. Nothing frozen.
- Revision 139 (2026-12-01, plan §14; R7-C2 c3's K stack landed as Dec, Q-949, F's draft `artifacts/units/r7-c2c3/docs-draft-k16.md`):
  §5.0's C2 row records c3-1 and c3-2a landed with Dec (R7-M187), c3-2b's fills 1, 2 and 8 moved into c3-3 (F's C2C3-42) and c3-3 as
  c3's next step; DECISIONS R7-M187; PLAN G1633-G1635. No SPEC or IMPL text. Nothing frozen.
- Revision 140 (2026-12-01, plan §14; R7-I2 d1 landed, Q-953, F's rulings I2D1-2 S1 and I2D1-3 `artifacts/units/r7-i2d1/f-ruling.md`):
  RP2, §5.5's I2 row and §6's `InferCtxt` row name J as `JoinFormation`'s `Target` (one writer), not an `InferCtxt` variable, and
  `Awaiting` as the published fact each binder of held parts republishes; DECISIONS R7-M189 (BU-87 and R7-M18 superseded in part,
  BU-254 amended); BU-156's Removal names O2. No SPEC or IMPL text. Nothing frozen.
- Revision 141 (2026-12-02, plan §14; the C plan before new R7 units, O-604 (B), the owner, verbatim 「(B) F と M は新規 R7 単位を始めず、C 計画の全単位を今進める。」):
  revision 69 (B)'s hold gains a pause: the Front and the Middle start no new R7 unit until the C plan (PLAN G1136) completes;
  units already started land; the Back's R7 units continue; PLAN §3 item 4 and G1136. No SPEC or IMPL text. Nothing frozen.
- Revision 142 (2026-12-02, plan §14; R7-P11's census and re-cut, `artifacts/units/r7p11/census.md`, `design-recut.md`): §5.1's P11
  row is re-cut into P11a (a pinned requirement callee's group), P11b (the call's target as a pipeline input), P11d (the synthesized
  call and its classes go) and P11e (TryKoto's arms), with P11-D's E2 staged (`design-p11d.md`); its Prereq cell orders them after the
  C plan's C1a, C1b and B1a where they share files, and it carries U7's sentence on one receiver column. No SPEC or IMPL text. Nothing
  frozen.
- Revision 143 (2026-12-02, plan §14; R7-T3 c closed by a read, `artifacts/units/r7t3/t3c-read.md`): §5.0's and §5.1's T3 rows mark
  c closed with nothing to remove; PLAN10's mutable caches on `BoundType` went with R2a U9b (fb5903f300) before the plan. No SPEC or
  IMPL text. Nothing frozen.
- Revision 144 (2026-12-03, plan §14; R7-P11d's stage 2 and 3 ruling, `artifacts/units/r7p11/design-p11d-s3.md`, B's ruling on S1):
  §5.1's P11 row's P11d sentence drops stage 3's record carriage (`design-p11d.md` §6 step 3: the call node keeps its records) and
  splits P11d into P11d-1 (Type arguments and group to the pin), P11d-2 (the Method-less pinned call; the callee classes go) and
  P11d-3 (prepared operands); DECISIONS R7-M210. No SPEC or IMPL text. Nothing frozen.
- Revision 145 (2026-12-03, plan §14; R7-P8c landed, Q-1003): §5.1's P8 row closes G356 gt3, G957 and G1596 (DECISIONS R7-M212); P8
  is done. No SPEC or IMPL text. Nothing frozen.
- Revision 146 (2026-12-03, plan §14; R7-P11d-3b, the owner's O-630 (A), verbatim 「質問の回答は、すべて推奨どおりでお願いします」;
  `artifacts/units/r7p11/design-p11d-s3.md` "P11d-3b: options"): §10.1 item 2's synthetic-Kotos row gains its one exception,
  EvaluatedKoto and FormattingKoto's Storage and Capacity operations, `[Transitional("R9")]` until R9's ArgumentPart units; §5.1's
  P11 row splits P11d-3 into P11d-3a (prepared operands by position) and P11d-3b (the postponement); §5.1's X1 row, §0's exit
  measurements and §6's synthetic-Koto row name the same exception; DECISIONS R7-M214. No SPEC or
  IMPL text. Nothing frozen.
- Revision 147 (2026-12-03, plan §14; R7's landed Back units and O-617 (a)'s re-staging, the Back's census
  `artifacts/units/b-census-1203/startable.md` on dev b2a9cf678): §5.1's N5, N6, P3, P7, P9 and P11 rows record their landings
  (DECISIONS R7-M132, R7-M136, R7-M137, R7-M147, R7-M150, R7-M151, R7-M153, R7-M171, R7-M176, R7-M181, R7-M182, R7-M190, R7-M191,
  R7-M197 to R7-M201, R7-M203, R7-M204, R7-M207, R7-M209 to R7-M211, R7-M213, R7-M214); N6 and P7 are done, P9's units are done, P3
  keeps g and P11 keeps P11e. §10.1 item 2, §5.1's P7 and X1 rows, §6 and §0 name `EnclosingInstance`'s group-static Closure member
  as P42's (the owner's O-617 (a), D-1553). No SPEC or IMPL text. Nothing frozen.
- Revision 148 (2026-12-03, plan §14; the Front's unrecorded closings, F's census `artifacts/units/f-census-1203/startable.md` on dev
  5d66094d85): §5.1's Z22, Z23 and Z9 rows read closed (Q-615, R7-M72; Q-564, BU-233 and R7-M59; R7-M148). The Y4 row records a, i, i2
  and j (Q-911) and names its open phases. The E5 row records rest-0 and c2-0 (Q-876, Q-888; R7-M152). PLAN G1406 is removed (fixed by
  R7-C2e2 e2-7, Q-865). No SPEC or IMPL text. Nothing frozen.
- Revision 149 (2026-12-04, plan §14; R7-Y4 b landed, Q-1066, W-468): §5.1's Y4 row: b moves from open to landed. No SPEC or IMPL text.
  Nothing frozen.
- Revision 150 (2026-12-05, plan §14; R7-Y4 f landed, Q-1070, W-471): §5.1's Y4 row: f moves from open to landed; 26 Koto forwarding
  members. No SPEC or IMPL text. Nothing frozen.
- Revision 151 (2026-12-05, plan §14; R7-Y4 c1 landed, Q-1071, W-472): §5.1's Y4 row: c1 moves from open to landed; 16 Koto
  forwarding members. No SPEC or IMPL text. Nothing frozen.
- Revision 152 (2026-12-05, plan §14; R7-Y4 g landed, Q-1074, W-473): §5.1's Y4 row: g moves from open to landed; 15 Koto forwarding
  members. No SPEC or IMPL text. Nothing frozen.
- Revision 153 (2026-12-05, plan §14; R7-Y4 e landed, Q-1075, W-474): §5.1's Y4 row: e moves from open to landed; 13 Koto forwarding
  members. No SPEC or IMPL text. Nothing frozen.
- Revision 154 (2026-12-05, plan §14; R7-Y4 h landed, Q-1077, W-475): §5.1's Y4 row: h moves from open to landed; 8 Koto forwarding
  members. No SPEC or IMPL text. Nothing frozen.
- Revision 155 (2026-12-05, plan §14; R7-Y4 d landed, Q-1078, W-476): §5.1's Y4 row: d moves from open to landed; 4 Koto forwarding
  members. No SPEC or IMPL text. Nothing frozen.
- Revision 156 (2026-12-05, plan §14; the C plan's U10 landed, W-478): §5.1's Z6 row: closed with PLAN G148 (1) (F confirms; the C
  plan). No SPEC or IMPL text. Nothing frozen.
- Revision 157 (2026-12-05, plan §14; R7-Y4 s1 landed, Q-1080, W-481): §5.1's Y4 row: s1 moves from open to landed; HirTables.In. No
  SPEC or IMPL text. Nothing frozen.
- Revision 158 (2026-12-05, plan §14; R7-Y4 s2 landed, Q-1082, W-483): §5.1's Y4 row: s2 moves from open to landed; the HIR store on
  the module's Kotonoha. No SPEC or IMPL text. Nothing frozen.
- Revision 159 (2026-12-05, plan §14; R7-Y4 c2 landed, Q-1089, W-483): §5.1's Y4 row: c2 moves from open to landed; MIR designates a
  Property write target through the published Group. No SPEC or IMPL text. Nothing frozen.
- Revision 160 (2026-12-05, plan §14; R9 G1733 (S)-op-2 landed, Q-1101, W-487): §10.1 item 2: the EvaluatedKoto/FormattingKoto
  exception ends (both deleted; R7-M214 superseded). No SPEC or IMPL text. Nothing frozen.
- Revision 161 (2026-12-06, plan §14; R7's landed Back units, closing D row 2, the Back's census
  `artifacts/units/b-census-1206/startable.md` row R1 on dev 3b45464e3): §5.1's N5, P3, P11, T2, T3 and E3 rows and §5.0's T3 row
  record their landings (DECISIONS R7-M75, R7-M152's R7-N5r amendment, R7-M226, R7-M227, R7-M229, R7-M234, R7-M236, R9-M37; BU-216
  amended); N5, P11, T2, T3 and E3 are done and P3 keeps g's rest behind R7-C2 b3 and G382.
  §5.0's and §5.1's N1 rows and §5.1's N3c row record N1's parts and N3c (BU-122, BU-131, BU-226, BU-238, BU-239, BU-144,
  BU-151, BU-160, BU-185, BU-249, BU-247, R7-M231, R7-M239); N1 and N3c are done. No SPEC or IMPL text. Nothing frozen.
- Revision 162 (2026-12-07, plan §14; R7-Y4 k0-k5 landed, Q-1133, W-507): §5.1's Y4 row: k0-k2, k0b and k3-k5 move from open to
  landed; semantic reads go through HirTables' accessors and a declared input's declaration-side reads through ParameterOf. No SPEC
  or IMPL text. Nothing frozen.
- Revision 163 (2026-12-07, plan §14; R7-E6 checked and closed, W-509): §5.1's E6 row: done; DIAGNOSTICS's one spelling of the
  ControlFlow partition aligned. No SPEC or IMPL text. Nothing frozen.
- Revision 164 (2026-12-08, plan §14; R7-I2 e's order and holes, F's I2D2-43 items 1-2, I2D2-47 item 2 and I2D2-48 item 1):
  §5.0's I2 row: part e is e1, the collecting literal as a whole's root with d2 U34 in one unit before G1841 r3, then e2, the holes
  as places, each with a bp commit first. §5.1's I2 row: `_` holes read their SPEC 4.3.1 places, not `InferCtxt` variables
  (R7-M189's reason). No SPEC or IMPL text. Nothing frozen.
- Revision 165 (2026-12-08, plan §14; R7-I2 h closed empty, K's Q-h1 on B's 05:07, `artifacts/units/r7-i2f/step0.md` §3): §5.0's
  I2 row: h is closed empty with no seat (its re-judges went in 5162d66be, 5230ca579 and df40cb50f). §5.1's I2 row: Diagnostics'
  unifier leaves the deletion list. No SPEC or IMPL text. Nothing frozen.
- Revision 166 (2026-12-12, plan §14; R7-I2 f2 landed, Q-1162, DECISIONS R7-M289): §5.1's I2 row: f is f2; f1 is dropped, f3 waits
  for PLAN G1884. No SPEC or IMPL text. Nothing frozen.
- Revision 167 (2026-12-12, plan §14; the owner's O-719, verbatim 「O-719 A」): §5.0's and §5.1's I2 rows and §10.1 item 4: part e2
  is parked and its removals are postponed past R7's exit to its restart (PLAN G1947), no standing exception. No SPEC or IMPL text.
  Nothing frozen.
- Revision 168 (2026-12-12, plan §14; R7-I2 i's step 0 and i-1, Q-1170, DECISIONS R7-M296): §5.0's I2 row: i is the three commits
  i-1 (landed), i-2 and i-3. No SPEC or IMPL text. Nothing frozen.
- Revision 169 (2026-12-12, plan §14; R7-I2 g-1 and the narrowed g, Q-1171, DECISIONS R7-M297; the owner's O-723 (A)): §5.0's I2
  row: g is g-1 (landed), g-1a, g-1b, g-0, g-2 and g-3. No SPEC or IMPL text. Nothing frozen.
- Revision 170 (2026-12-24, plan §14; R7-Y4 k19 and z landed, Q-1526, W-645, DECISIONS R7-M37): §5.1's Y4 row: k19 and z are
  landed. C9's saving of 1,500 lines and its part c do not exist (DECISIONS R7-M16). No SPEC or IMPL text. Nothing frozen.
- Revision 171 (2026-12-25, plan §14; the owner's O-1172, O-1186 and O-1188, verbatim 「7つとも (A) でお願いします」; DECISIONS Q41):
  §10.3 item 1 and §5.3's X1 row: R9's exit counts the `[Transitional]` marks of R0 to R9 alone. PLAN G886 (R) and G1842's last step
  leave R7 for the phase of repairs. No SPEC or IMPL text. Nothing frozen.
- R7-SP1 (2026-11-22; the Front's D-1042, F's P1 ruling 1; R7-P1's census
  `artifacts/handoff/2026-11-13-weekly-pause/front/notes/P1/sp1-census.md` on dev 43fc18f6c, its forms run on dev a763e10f7;
  independent review under RQ10, ACCEPT WITH CONDITIONS, applied): T1-T3 are absorbed with no SPEC text, already stated on dev: T1
  by 15.6.1's "Origin relations" (declared and substituted relations are judged after selection; applicability and expected-result
  filtering use only structural parts), 10.8's "Solving" (Origin evidence never makes a candidate inapplicable; each argument's
  Origin fit is judged after selection) and 15.3.6 (inference is judged after selection); T2 by 10.3 (only the structural part of
  the fit before selection), with 10.2's erasure row, 10.7 and 15.6.1's structural part of a fit; T3 by 10.3, 15.6.1 and 10.8 (the
  expected result fills only unbound parts, its Origins 15.3.6 inference variables). T4 goes into SPEC 15.3.7's Compatibility
  bullet (a body inference variable of 15.3.4 on either side is solved, each position giving it the bound its polarity gives at a
  use, 15.3.6; never judged from premises) with its example, 15.6.1 (the whole-contract comparison from premises alone, "apart
  from the body inference variables that 15.3.7 solves", and the body sentence's "every other relation" gains "not on a body
  inference variable") and 10.7 (only the implementation's call-time Origins "and the body inference variables of either side" are
  inferred). The plan's row cites §10.1 step 5 or §8.1.3, §10.8 and §15.3.4; the text is in 15.3.7, 15.6.1 and 10.7, and P4
  implements it. Only t4-short moves (rejected on dev with `UnprovenOriginContract_Kd`, valid); t4-long (valid) and t4-fixed
  (invalid, between fixed Origins) are unchanged. SPECJ follows (RQ10), not in this commit. The wording is the census's, not the
  plan's: nothing frozen.
- Revision 16 (2026-11-07, plan §14; the owner's O-41 and O-43, verbatim 「推奨の内容でOKです。処理を継続してください。」): R1 splits into R1a, R1b and R1c, and the structs' contract is IMPL §21.1.3's (DECISIONS
  R8-M1). Nothing frozen.
- Revision 17 (2026-11-07, plan §14; the Front's D-64): C1 done; C2 takes G563; G187 closed. Nothing frozen.
- Revision 18 (2026-11-07, plan §14; the Front's D-67): N7's row follows its landing. Nothing frozen. SPEC 8.2.1 and Appendix F's `ConstraintSubject`, an explicit revision on the owner's O-42 (a) (DECISIONS BU-119), take the sentence and the production no rule changes under: Appendix F
  and §7.5 already excluded a constructed subject, and SPECJ follows.
- Revision 19 (2026-11-07, plan §14; the owner's O-48, verbatim 「全部 (a)」): V1's landing; G375's remainder goes to R7-C2 and V5. Nothing frozen.

## 2026-11-03 — G216 (a) position rows

- [G216 (a) Position Rows](Changes/2026-11-03%20G216%20%28a%29%20Position%20Rows.md): 一部取り込み (open). The owner approved the design
  and its two SPEC readings in the G216 planning session (verbatim 「推奨の内容でOKです。」), fixed the policy (「その方針で確定します。」:
  start after the flip group's sweep, this session leads the design and U0, R4 reviews, DECISIONS under BU numbers, U0 before H5) and
  chose its placement (「設計書はdraft/Proposalsに保存してください。健全性優先の計画でお願いします。」: option A, the R7 plan's revision 2,
  I3's content and I1's G216 (a) part). It is an implementation design: no section is integrated into SPEC or IMPL, and no text is
  frozen. The two readings (SPEC 15.6.4 step 3 with 10.3: Result exempts only a position whose instantiated sub-Type is a slot the
  expected result solved; SPEC 10.5.1 with 14.9.2 step 2: a control-flow argument supplies child positions by structure whether or not
  the join waited) are readings of the current text; if U6 finds that 10.5.1 needs a sentence for the second, that revision is proposed
  separately and recorded here. Adoption implies no implementation support.
- Revision 1 (2026-11-03, U0's review B1 by the middle): §3.1's mk2 record is `UnprovenOriginRelation_Kd` (two fixed ends, Unknown), not
  Unsatisfied; the oracle and the U2 rows follow. No other text changed; the proposal stays 一部取り込み (open), nothing frozen.
- Revision 2 (2026-11-03, U0's re-review R1 by the middle): rule 6 (§3) covers well-formedness rows; a fit relation keeps DIAGNOSTICS'
  site, the result's fit at the call (BU-51's pin). No other text changed; the proposal stays 一部取り込み (open), nothing frozen.
- Revision 3 (2026-11-05, U2's design by the planning session, `artifacts/verify/g216a-oracle/U2-design.md`): the Result per position
  is the premise visits' stop at a slot pattern (the pattern beside the instantiated Type; a layer's stored premise ranges over the
  slot's solution), so the Result column value and `ResultSolved` are superseded (§4, §5, §6's U2 row). No other text changed; the
  proposal stays 一部取り込み (open), nothing frozen.
- Revision 4 (2026-11-05, U3's design by the planning session, `artifacts/verify/g216a-oracle/U3-design.md`, designed before U2's
  landing on the owner's decision, verbatim 「設計の先行を開始して下さい」): U3 composes a candidate's child rows once at its solve and
  retains them (an `Index` column; `Type` the reader's), judges by rows wherever a root has child rows, composes a composite beneath a
  slot with a null pattern (M's N8) and gives value calls rows; rule 5 (one formation), the Join record as a waiting fact, the survey
  path and q20 move to U6 (§6's U3 and U6 rows). No other text changed; the proposal stays 一部取り込み (open), nothing frozen.
- Revision 5 (2026-11-05, U3's design review 1 by the middle, N3 and N5): U6 retires the Join record, the survey path and one
  formation itself, before and independently of R7-I2 parts d and i; U3 is implemented in two parts, U3a (the retained composition,
  the judgment by rows, value calls) and U3b (composition beneath a slot), one review each (§6's U3 and U6 rows). No other text
  changed; the proposal stays 一部取り込み (open), nothing frozen.
- Revision 6 (2026-11-05, the planning session): U5 is closed without an implementation: the flip (R6-check H5) made the MIR decide
  and it gives DIAGNOSTICS' Unsatisfied for G392's forms on both pipelines; the rows hold it (§6's U5 row). No other text changed;
  the proposal stays 一部取り込み (open), nothing frozen.
- Revision 7 (2026-11-05, the owner, verbatim 「U4 を落とす」, after U4's two design reviews did not converge under Q11): U4 is dropped;
  rule 6's argument site for a payload's failed fit (D-1) is deferred to its own item after R5's H11b, since the one record is then
  A5's row and a cross-phase report Site would be needed; the site stays DIAGNOSTICS' failed node; Decided is not published (§6's
  U4 row). No other text changed; the proposal stays 一部取り込み (open), nothing frozen.
- Revision 8 (2026-11-05, U6's design review 1 by the middle, B1–B3): the retirements of the Join record, `ClassifiedByCall`,
  `ConflictWaits` and `PartContribution` are withdrawn (the record is a fact of its own, a waiting join classified position by
  position, differing from the Waiting outcome; the rows replaced its membership readers only); the survey stays as a classifier
  that forms no Type; U6 is rule 5's one formation in `SelectCommonType` plus the closing records; SPEC 10.5.1 is no contradiction
  (its last paragraph states the structure; reading 2 adds explicitness, reported to the owner). No other text changed; the
  proposal stays 一部取り込み (open), nothing frozen.
- Revision 9 (2026-11-05, the owner, verbatim 「G216 (a) を締めくくる で決定します」, after U6's two design reviews did not converge under
  Q11): the lane closes after U3 lands; U6 is not implemented (rule 5's array case is an open PLAN row for the join formation's
  owner); the proposal moves to `draft/Changes` as 取り込み済み when U3 has landed and the closing records are written. No other text
  changed; the proposal stays 一部取り込み (open) until then, nothing frozen. (Superseded: closed as 取り込み済み on 2026-11-06, below.)

## 2026-11-03 — Published Copy verdicts plan (R6-check Q8-3b)

- [Published Copy Verdicts Plan](Changes/2026-11-03%20Published%20Copy%20Verdicts%20Plan.md): 一部取り込み (open). A working plan, not a
  specification proposal: the owner decided Q8-3's cost, verbatim 「Binding の判定結果を公開して、検証器はそれを読むだけにする」, and then, verbatim
  「R9後でもいい？そしたら、draft/Proposalに計画書を書いて、今後の予定としてください。」. Binding publishes its Copy verdicts and the MIR validator,
  MirEffects, MirTypes.Destruction and code generation read them (units U0–U3b, after R9). No SPEC or IMPL mapping; nothing frozen; PLAN G406.
  Adoption implies no implementation support.
- Revision (2026-12-28, the owner, verbatim 「推奨の通り（「項目ごとの判断」の通り）追記して、統合した計画書としてください。」): the plan is written again on dev
  3cc74f1d33 and joined with the owner's paper "Published Copy Verdicts とコンパイラーの簡素化" of 2026-12-27. One rule for the prover and its readers (form, declaration, parts), whose leaves
  the premises decide; rows for the leaves that the builder and the validator meet and for a composed Type that a premise names, the library's frozen with it; one named question left to the analyses, for the owner to decide; code generation's question deleted instead of published; the validator's independence stated; the walk over
  specializations as a unit of its own (U4); not taken: facts for instantiated Types, an index for the duplicate check, published Owned, Sealed and Transferable. An
  implementation plan (§5). It stays 一部取り込み (open), nothing frozen, not begun; no SPEC or IMPL mapping.

## 2026-11-04 — Abstract-part reach integrated (G264 (S) S0)

- No proposal file: the owner's instruction (R4's dialog, verbatim 「G264 U1に対する根本解決を、以下の手順で行ってください。」, the plan
  「抽象部分の到達規則（(S)）」) maps to SPEC 15.6.4 (a value of an abstract Type reaches what its holder's Loans and addresses
  reach, writing by provenance, never through a shared Loan, an untied result's E included (the owner's 「Yes, writable」); examples
  `count<S>`, `later<T>`, `laterAlloc<T>` and `chain<T>`), 16.3.3 (such a part's destruction
  stores within that reach; a handle payload whose View Target is an abstract Type is erased unless proven Sealed, Copy not emptying
  it) and 5.7 (an access through a hidden raw layer beyond that reach is the declaring code's, 5.2.1); DECISIONS R4-M170, which
  overrides Q1 (a) by (S), neither (a) nor (b). SPECJ follows in this unit (RQ10 (a)); GUIDE is not refreshed. Integration implies no
  implementation support (S1′, S2). Revised after the one SPEC review's REVISE (B1–B5, N1) and its re-check (B6), with the owner's answer on untied results, and its re-check 2 (B7). Round 4 adds the owner's 15.6.4 sentence on raw layers an argument holds by value (the Q11 ruling on S1′'s
  B2′, verbatim 「この方針で」; DECISIONS R4-M170), and `chain<T>` shows B7's reach through retention (its store
  while another Loan lives is 5.2.1's raw access). The owner read the text (RQ10 (a)), verbatim 「SPEC改訂、推奨どおりでOKです」
  (2026-11-04); round 5's alignments change no meaning.

## 2026-11-05 — docs/dev reduction (PLAN G420)

- Correction (the files are frozen): the owner's 「Q-a： 削除して」「Q-c： promptsも削除して」 deleted `G55_G60.md`,
  `BINDING_REVIEW.md`, `PARSING_REVIEW.md`, `P34_REMAINING.md` and `prompts/` from docs/dev; their text is in git history at
  4fb6fcdb1. 「Q-b： draft に移して」 moved `LLVM_OPTIMIZATION.md` from docs/dev to [Design](Design/LLVM_OPTIMIZATION.md). The links,
  paths and item citations to them in `Changes/2026-10-09 G34 G73 G80 Fix Plan.md`, `Design/2026-09-29 Diagnostics.md`,
  `Obsolete/2026-10-12 AGENTS Restructuring and Workflow Document.md`, `Proposals/2026-10-12 Pre-R5 Work Items.md`,
  `Proposals/2026-10-12 Post-Reduction Work Items.md` (P34_REMAINING's R3, now in PLAN's U7 row), `Sketches/R5 Step 0/C-design-2.md`,
  `C-package.md`, `deep-dives/q2-codegen-shape.md` and `Sketches/R6-gen/G8-design.md`, and the older entries above, are unchanged and read at that commit or at the new path.

## 2026-11-06 — G216 (a) position rows closed

- `Changes/2026-11-03 G216 (a) Position Rows.md`: 取り込み済み (closed 2026-11-06, revision 10). The file moved from `Proposals/`
  with a closing status paragraph added and its R7 plan link following the move; the whole file is now frozen. Dispositions: U0
  (the oracle and its rows, `claude/g216a-u0` revision 17, never on dev), U1 (W-15, 37a0c05a6), U2 (W-20, 9324178a0) and U3a
  (W-30, 5029f7941) implemented; U3b closed without a unit (the owner, verbatim 「U3b なしで閉じる」: M's ruling C-52 by SPEC alone
  makes its target forms valid under 10.8 and 15.3.5, and the bare forms' false rejection is PLAN G452); U4 dropped (revision 7);
  U5 closed (revision 6); U6 not implemented (revision 9; rule 5's array case is PLAN G443). No section is integrated into SPEC or
  IMPL: §3's two readings stay readings of the current text, and two SPEC observations are reported to the owner without a change:
  10.5.1 (reading 2: a control-flow argument supplies child positions by structure, whether or not the join waited) and 10.8
  (C-52: Solving names invariant and covariant bindings only, and does not say what a call-signature match at a parameter position
  contributes beyond its structure when covariant bindings exist). The old path in the R7 R8 R9 plan's I3 row and in DECISIONS
  (Binding units, 2026-10-18) reads this one. Closure implies no support beyond STATUS.

## 2026-11-06 — Proposals: two deleted, four reviewed

- Deleted on the owner's instruction (R5's dialog, verbatim 「以下を削除してください：」):
  - `Proposals/2026-10-12 PLAN Size Budget and Issue Register.md` (accepted 2026-10-12, never applied);
  - `Proposals/2026-10-02 Semantic Tokens.md` (undecided).

  Their text is in git history at f69d55e12. The links and mentions to them in `Obsolete/2026-10-12 AGENTS Restructuring and Workflow Document.md`, `Obsolete/2026-10-03 Async Tasks.md`, `Proposals/2026-10-07 LSP Completion and Implementation Plan.md`, `Proposals/2026-10-10 Compiler Size Reduction and Single MIR Plan.md` and the 2026-10-12 entry above are unchanged and read at that commit. Neither was integrated into SPEC or IMPL.
- Reviewed for completion on the owner's instruction (「以下を精査して、完了していたらChangesに移動、未完了だったら完了していない作業をここに表示してください」): `Proposals/2026-10-18 A5 Step 2 Implementation Plan.md`, `Proposals/2026-10-16 Complete Polonius A5 Plan.md`, `Proposals/2026-10-12 Pre-R5 Work Items.md` and `Proposals/2026-10-12 Post-Reduction Work Items.md`. None is complete, so all four stay in `Proposals/`, unchanged:
  - the two A5 plans' remaining units are PLAN G396's (R4's exit under R4-M165);
  - Pre-R5's D3 has no record of its backup;
  - Post-Reduction has 13 of its 18 items still open on dev.

  The review records are in `artifacts/handoff/2026-11-05-r5/proposals-review/`. Its probe of R1g-1 found a constructor's `self.helper()` accepted: PLAN G454.

## 2026-11-06 — Pre-R5 Work Items closed

- `Changes/2026-10-12 Pre-R5 Work Items.md`: 取り込み済み. It moved from `Proposals/` on the owner's instruction (verbatim
  「2026-10-12 Pre-R5 Work Items.md を、Changesに移動してください。」), after the review recorded in the entry above.
  - The file gained a closing status paragraph, and its two links to `Proposals/` follow the move. The whole file is now frozen.
  - Dispositions:
    - §2 was superseded and met by DECISIONS R5-M2.
    - §3's R1 was met by R5's E9 and R5-M158, and R2 is rejected by A5.
    - §4 was met by G87.
    - §5's D1 and D2 are done.
    - D3, the backup, has no record and is left undone.
  - The old path in DECISIONS R5-M2, in `Proposals/2026-10-17 R5 and R6 Implementation Plan.md`, in `Proposals/2026-10-12
    Post-Reduction Work Items.md` and in `Sketches/R5 Step 0/deep-dives/q4-evidence-metrics.md` reads this file.
  - No SPEC or IMPL text came from it.

## 2026-11-15 — Expected Types and argument temporaries (O-331)

(Entered 2026-12-25; the intake was not recorded when it happened.)

- `Proposals/2026-11-15 Expected Types and Argument Temporaries.md`: 一部取り込み. The owner's direction on O-331: (A) an argument is
  checked against its parameter's Type as its expected Type, which flows by one rule into join sources, literal parts and generic call
  results; (B) a value given at `ref/U` or `objref/U` is one temporary at its position, borrowed once. Readings R2 (a), R3 (a), R5 (a),
  R6 (b) (O-333) and R9 (a) (O-339).
  - Integrated with the units' landing (2026-11-18, SPEC revisions 10-12; DECISIONS BU-224): §1 and §6 into SPEC 3.4.1, 3.6, 4.3.1, 4.6.2,
    6.5.2, 8.3.4, 10.1, 10.2, 10.2.2, 10.4, 10.5.1, 10.5.4, 10.8, 10.8.1, 12.3.1, 14.9.2 and 23.1.2. SPEC 10.5.1 was amended after it by
    the owner's O-492 (a).
  - Open 2026-12-25: ranges, fills that hold a reference, and parts of different reference depth (PLAN G3385 to G3387, G924). The integrated text is frozen.

## 2026-11-19 — R5 and R6 implementation plan closed

- `Changes/2026-10-17 R5 and R6 Implementation Plan.md`: 取り込み済み. It moved from `Proposals/` on the owner's instruction (verbatim
  「上記の3ファイルは完了しましたか？完了していたら、Changesフォルダーに移動してください。」, 2026-11-19); of the three files the owner asked about it is the one that is
  complete. The two A5 plans stay in `Proposals/`.
  - The file gained a closing status paragraph, and its two links to `Proposals/` (the reduction plan and the Polonius A5 plan) follow
    the move; its link to `Changes/2026-10-12 Pre-R5 Work Items.md` reads that file again. The whole file is now frozen.
  - Dispositions:
    - R5 is done (DECISIONS R5-M148).
    - R6 is done: R6-gen (R5-M167) and R6-check (R5-M194).
    - What R6-check left moved to R7 (R5-M194; the R7, R8 and R9 plan's revision 3): PD30 to R7-T1 (RQ12); PD21 is superseded by
      DECISIONS Q9.
    - Leftovers live in PLAN: H13's V1 review N1, and the Back's rows G121, G153 (2), G157, G311, G337, G156 and RZ.
  - The old path is repointed where a link reads it: PLAN (the R5 and R6 line), COMPILER_ARCHITECTURE (the R5 stage row), DECISIONS
    (the "R5 and R6 (adopted 2026-10-18)" section's link, the link only), twelve Sketches links (`R5 Step 0/`: `audit.md`,
    `C-design-2.md`, `README.md`; `R6-check/`: `H0-design.md`, `H0a-publication.md`, `H0b-flip.md`, `H0c-deletions.md`; `R6-gen/`:
    `G0-design.md`, `G4-design.md`, `G7-design.md`, `G8-design.md`, `G9-design.md`) and one code path (`R5 Step 0/F-design-2.md`). The
    open `Proposals/2026-10-18 A5 Step 2 Implementation Plan.md` keeps its sibling link, which no longer resolves (its text is frozen),
    and the 2026-11-06 entry above keeps the old path as written.
  - No SPEC or IMPL text came from it; the SETTLED revision at H15 is recorded under its intake entry.

## 2026-11-19 — Complete Polonius A5 plan and A5 step 2 implementation plan closed

- `Changes/2026-10-16 Complete Polonius A5 Plan.md` and `Changes/2026-10-18 A5 Step 2 Implementation Plan.md`: 取り込み済み. They moved from
  `Proposals/` on the owner's instruction (verbatim 「PLAN G396 に移ったものとして、「取り込み済み」で draft/Changes に移してください」, 2026-11-19): their
  remaining units are PLAN G396's (the 2026-11-06 review above found neither complete, and the R5 and R6 plan's closure above left them
  in `Proposals/`).
  - Each file gained a closing status paragraph. The A5 plan's link to PLAN10, which stays in `Proposals/`, follows the move; the step
    2 plan's links to the A5 plan and to the R5 and R6 plan resolve in `Changes/` unchanged. The R5 and R6 plan's link to the A5 plan
    follows this move too, and its status paragraph's last sentence says so. Both files are now frozen.
  - Dispositions:
    - SPEC items, as the entries above record them: S1 (Loan Identity by Base) and S5 (Effect Atoms Widen) integrated through their
      proposals, both in `Changes/`; S2 closed as 完了 (superseded by Abstract Calls Reach by Paths, DECISIONS R4-M106); S3 and S4
      integrated as clarifications; relaxation (c) and the root-most kill not adopted.
    - The exit rules (the A5 plan's §6.2, the step 2 plan's §5.4) are superseded by the owner's 90% rule (DECISIONS R4-M165); the step
      2 plan's PD21 and §3.7 by DECISIONS Q9.
    - The remaining units moved to PLAN G396 (and the R7, R8 and R9 plan's §5.4, "G396's items in the owner's order (R4-M165)"): F7's
      2c-6 and 2c-7, F8 with the A5 plan's Appendix B U8s, F10, A6's 2g-1 to 2g-7 with G105 and Appendix B's U11, the 25
      `Unsupported_Kd` producers without a removal stage, G103, G124, G126, G147 (2), G160's remainder, G263, X-5's notes and the step
      2 plan's OQ8 condition.
    - 2g-1 remains the removal condition of H3-2's interim records (PLAN).
  - The old paths are repointed where a live link reads them: PLAN (the A5 and A5 step 2 lines), DECISIONS (the links in R4-M35 and
    R4-M74, the links only) and the Sketches (`A5 Step 0/README.md`, `A5 Step 1/README.md`, `A5 Step 2/f4-census.md`, `origins.md`,
    `spec-readings.md` and `step2-base-ledger.md`, and the code paths in `A5 Step 2/preserves-revision.md` and `R5 Step
    0/deep-dives/q4-evidence-metrics.md`). This file's intake and entry links (2026-10-16, 2026-10-17, 2026-10-19 twice) follow the
    move, text kept; the old path written in the 2026-10-17 entry and in the 2026-11-06 entries reads the new path.
  - Not edited (frozen or open text), recorded here: the sibling links to the two plans in `Changes/2026-10-16 Loan Identity by
    Base.md`, `Changes/2026-10-17 Loan Termination Across Borrow Dereferences.md`, `Changes/2026-10-19 Effect Atoms Widen.md` and
    `Changes/2026-10-21 Closure Calls as Receiver Calls.md` now resolve (the 2026-10-25 entry's correction no longer applies to the
    step 2 plan link); `Obsolete/2026-10-16 Preserves Results by Receiver Place.md`'s link to the A5 plan resolves at
    `../Changes/2026-10-16%20Complete%20Polonius%20A5%20Plan.md`; the open `Proposals/2026-10-20 M69 Default Loan Correspondence
    Plan.md` and `Proposals/2026-10-20 S3 Closure Origin Publication Plan.md` link the step 2 plan as a sibling, which resolves at
    `../Changes/2026-10-18%20A5%20Step%202%20Implementation%20Plan.md`; the code path in `Changes/2026-10-22 Abstract Calls Reach by
    Paths.md` reads the new path.
  - No SPEC or IMPL text came from them beyond the items the entries above record.

## 2026-11-19 — Tatara implementation plan

- [Tatara Implementation Plan](Proposals/2026-11-19%20Tatara%20Implementation%20Plan.md): 一部取り込み (open). The owner approved it in
  T's dialog on 2026-11-19 (relayed verbatim by T, board D-876: decisions 1–5 「→推奨の内容でOKです。」, decisions 6–11
  「すべて推奨どおり」, decisions 12–13 and the start 「推奨どおりで開始」, the plan 「下書きを承認します。作業を続けて下さい。」 with one
  addition, now its §6, 「LLVMがバージョンアップすることもある。それに合わせて更新できるように、道を準備しておいてください。」; DECISIONS
  T-M1, T-M2). It is adopted as a working plan: nothing is implemented, no section is integrated into SPEC or IMPL, and no text is
  frozen. The adopting commit adds the Tatara lane to AGENTS, WORKFLOW and COMPILER_ARCHITECTURE (decision 12).
- Its specification work goes separately, each as an explicit revision recorded here when it lands: IMPL §20.3 gains a `tatara` row
  with unit A3; IMPL §20.3.2's Toolchain wording changes with unit A4; IMPL §20.3.2 and §20.4 change again with B5 and B6, each after
  its owner question. Nothing in SPEC changes before B7. Adoption implies no implementation support.
- Revision 1 (2026-11-20, the Middle's design review of unit A1, C-420's C1 and C6b; T's D-878): §5 A1's Build and Done when: setup,
  `installation.json` and CI take `tatara.dll` in A4, since every worktree shares one `toolchain` directory through a junction; A1's
  check is `build.ps1`'s own load, not a managed test. §5 A4 gains a bullet for setup, the record and CI, and judges its budget on
  A1's series run at A4 as an interleaved paired A/B. §6's last rule: `src/Tatara`'s README states the settings a source build must
  reproduce; none is exercised while the prebuilt archive fits. No decision of the owner changes. Nothing frozen.
- Revision 2 (2026-11-20, the Middle's design review of unit A2, C-423, and the owner's budget answer O-452 「(b) と (m2)」; T's
  D-928): §2 gains decision 14 (A4's budget); §3 item 4: A2's first commit stops writing `.inspection.txt` on the old path too;
  §4: the executor's four calls (optimize, emit, inspect, link) and the nine-export `tatara.h` sketch; Tatara's rules: in stage A
  every failure is the toolchain's (internal errors with stage B's unit), the `tatara_abi` start check, crash recovery on the
  tools' stack as the only process-wide state; §5 A2: three commits in one window, the comparisons `Explicit` until A4; §5 A4's
  budget names decision 14; §10's fatal-error row; §11's A1 and A2 rows answered. Nothing frozen.
- Revision 3 (2026-11-20, the Middle's design review of unit A3, C-425, and the owner's answers O-454 (b) and O-455 (a); T's
  D-955): §2 gains decisions 15 and 16; §5 A3: a line is a command line (the lexical rule goes), a scope per line, Ctrl+C's one
  owner and its states (the plan's "while a child runs, it goes to the child" is revised: the program's console is hidden), the
  session's ends; "terminal input to the child" leaves Done when (decision 15). Nothing frozen.
- IMPL §20.3's `tatara` row (2026-11-21, unit A3, Q-589; T's D-955): the first of decision 9's two stage-A IMPL revisions, an
  explicit contract revision with an independent review. The commands table gains `tatara` after `run`: a session's lines, its
  ends, its exit code and Ctrl+C. The plan gives the decision (decision 9; §5 A3's Documents), not the text: the row's wording is
  the unit's and its review's, so no plan text is frozen.
- IMPL §20.3.2's Toolchain paragraph (2026-11-21, unit A4, Q-604; T's D-981): the second of decision 9's two stage-A IMPL
  revisions, an explicit contract revision with an independent review. The paragraph names `tatara.dll` in the toolchain root,
  what a native build loads and checks, which `LlvmBin` is read, and what `toolchain verify` checks. The plan gives the decision
  (decision 9; §5 A4), not the text: the paragraph's wording is the unit's and its review's, so no plan text is frozen.
- IMPL §20.3's second Ctrl+C (2026-11-21, unit A4, Q-604; T's D-981): a third stage-A IMPL revision, beyond decision 9's two,
  authorized by the owner's O-460 (a) (「(a) as recommended」; the plan's decision 17), an explicit contract revision with an
  independent review. The exit-code bullet gains the second Ctrl+C and its exception; the `tatara` row's Ctrl+C clause gains the
  prompt and awaited redirected input beside the running line. The wording is the unit's and its review's, so no plan text is
  frozen.
- Revision 4 (2026-11-21, the Middle's reviews of unit A4, C-427 (design), C-428 and C-429 (implementation), and the owner's
  O-460 (a) 「(a) as recommended」; T's D-981): §2 gains decision 17 (a second Ctrl+C); §5 A4 as built: setup's input
  (`-LlvmRoot`) and writes, the record's `tatara` member with `schemaVersion` 1, `LlvmBin` accepted and unread until B6, the
  second Ctrl+C, the gate's head, and "the tool-launching code" becomes "the build's tool launching". Stage A is complete with
  A4's window. Nothing frozen.
- IMPL §20.4's reserved supplies and §20.3.2's Toolchain paragraph (2026-11-21, unit B6a, Q-617; T's D-1004): the B6 revision the
  plan's entry above names, after its owner question (the owner's decision 20, O-469 (a), (a), (a)), an explicit contract revision
  with an independent review. `kernel32` and `kimi_backend` are supplied by the compiler, and a `NativeLibraries` entry for either
  is an error; the toolchain root's contents lose the backend library. The plan gives the decision (§7's B6, §11), not the text:
  the wording is the unit's and its review's, so no plan text is frozen.
- Revision 5 (2026-11-21, the Middle's design review of unit B6a, C-434 C3, and the owner's decision 20, O-469 (a), (a), (a); T's
  D-1004): §6's last sentence: after B6a the compiler carries the link material, so an LLVM update also adopts the reproduced
  `kernel32.lib`'s hash (`kernel32.sha256`) beside the backend's `artifactSha256` and commits both reproduced `.lib` files under
  `src/backend/windows-x64/` ("the procedure does not change" goes). No decision of the owner changes. Nothing frozen.
- Revision 6 (2026-11-21, the owner's 「Tataraの席を 2+1に増やしてください。」 in K's dialog, 19:1x, relayed by K; T's D-1009): §2 decision 11: the
  T lane's seats 1+1 (one implementer, one designer or reviewer seat) are raised to 2+1, two implementers and one designer or
  reviewer; the one-implementer-per-toolchain-root rule stands. Decision 11 changes by the owner's own instruction; no other decision
  changes. Nothing frozen.
- Revision 7 (2026-11-21, the owner's answers O-467 (a), O-468 (a), O-469 (a) (a) (a) and O-473 (Q1 changed to (d)), and
  the owner's approvals in T's dialog (「推奨の組み合わせで結構です」, decisions 23 and 24); T's D-1018): §2 gains decisions 18-24;
  §7: B6's and B7's rows name the units they land as, and a new row B9 (a freestanding target, decision 22) follows B8;
  §11: the questions before B5, B6 and B7 are answered, and one before B9 is added. No earlier decision changes. Nothing frozen.
- Revision 8 (2026-11-22, the owner's answers O-478 (i)-(iv) (a), (ii) confirmed in T's dialog 「(a) のまま」, and O-479 (B8 a
  future plan); T's D-1035): §2 gains decisions 25-28 (the Linux clock as a 28th intrinsic `MonotonicClock`; the musl 1.2.6
  download; `KIMI_E_PROCESS_HEAP` removed in B7r2; decision 23's memory gate); §7: B7's row names B7b's group B7r and its
  order, B8's row records the owner's deferral; §11: the question before B7b is answered. No earlier decision changes.
  Nothing frozen.
- Revision 9 (2026-11-22, the B7b and B7r design's Revision 2 accepted by the Middle's review C-445 (N4), as Revision 2.1; T's
  D-1061): §7: B7's row states the order B7 lands in, in eight windows: B7a1 and B7a2, then B7b1 (W1), B7r4 (W2), B7r1-B7r3
  (W3, all or none), B7b2, B7b6 and B7b5 (W4), B7r5 and B7b4 (W5), B7b7 (W6), B7b8 (W7) and B7b9 (W8), replacing revision 8's
  order (the group B7r first, from the design's Revision 1). No decision of the owner changes. Nothing frozen.
- Revision 10 (2026-11-22, the owner's answers to O-488 in T's dialog, verbatim 「O-488 (a) a (b) a (c) a (d) a (e) a (f) 全てa」,
  and in the same message 「さらに、「言語側の OS 機能」の設計も開始してください。」; T's D-1065): §2 gains decisions 29-35 (B9's
  platform contract: a root struct `Self is Platform` judged as startup selection is, the runtime-held platform value and its
  members, the Limine boot protocol with the compiler's linker script, the Condition value `os == "none"`, compiler-rt's soft-float
  builtins, the SPEC §22 and IMPL §21.6 statements and no new vocabulary entry; and the language-side OS features in design);
  §7: B9's row names decisions 29-34 and its design outline, and a new row B10 (the language-side OS features, design only);
  §11: the question before B9 is answered, and one before B10's units is added. Decision 22's "not started" for the OS features
  is superseded by decision 35; no other decision changes. No SPEC or IMPL text: B9's units carry it, each with an independent
  review. Nothing frozen.
- Revision 11 (2026-11-22, the owner's answer to O-489 in T's dialog, verbatim 「O-489 全てa」; T's D-1068): §2 gains decisions
  36-43 (B10's forms: fixed intrinsics in a Kimi group `X86`, one per instruction, general inline assembly an Appendix D line; one
  family id `Instruction` over a Backend table `InstructionRows`; privileged `X86` members only where `os == "none"`;
  `Raw.readVolatile`/`writeVolatile` for `PrimitiveInteger` on every target; interrupt entries through the Contracts
  `X86.InterruptHandler`/`ErrorCodeHandler` and an entry intrinsic returning an `x86_intrcc` thunk's code address; sections
  deferred, with an Appendix D line; the order OSF2, OSF1a before B9h, OSF1b and OSF3a, OSF3b after B9h; `IntrinsicId`'s limit
  28 → 32, each raised by its own unit, the documents listed, no download); §7: B10's row names decisions 35-43 and its units
  OSF2, OSF1a, OSF1b, OSF3a and OSF3b; §11: the question before B10's units is answered. No other decision changes. No SPEC, IMPL
  or COMPILER_ARCHITECTURE text: each OSF unit carries its own, with K's independent review. Nothing frozen.
- Revision 12 (2026-11-22, the owner's answer to O-494 (the Middle's design review of B9, C-458 M1 and M2) in T's dialog,
  verbatim 「O-494 M1 b, M2 a」 and 「O-494 M1 b が正しいです」, replacing T's first record of 「M1 a, M2 a」, and in K's dialog
  「O-494 M1 b に修正します」; T's D-1084): §2 gains decisions 44-45 (SPEC §17.4.3's freestanding exception: on
  `x86_64-unknown-none` stack exhaustion is undefined behaviour, with no stack check or probe, an explicit SPEC revision landed
  with B9b and K's independent review; a `Platform` member, and every function it calls, must not access static storage,
  rejected at its declaration); decision 34 gains a closing sentence: its stack sentence stands, stated by SPEC §17.4.3 as the
  freestanding exception; §11: the question before B9-W1 is answered. No other decision changes. No SPEC or IMPL text: B9's
  units carry it, each with K's independent review. Nothing frozen.
- Revision 13 (2026-11-22, the owner's answer to O-495 (B9c2's record, from B9 design Revision 2 §3.3.1 and §11 item 2) in T's
  dialog, verbatim 「O-495 a」; T's D-1089): §2 gains decision 46 (decision 45's record is the existing Language code
  `UnsatisfiedEffectBound_Kd` at the member's declaration with a new requirement `Ownership.PlatformStatic`, `OwnershipRequirement`
  +1, this answer its approval under the enum's rule; no new code); §11: the question before B9c2 is answered. No other decision
  changes. No SPEC or IMPL text: B9c2 carries DIAGNOSTICS' requirement row. Nothing frozen.
- Revision 14 (2026-11-22, T's D-1115; a wording correction): §7's B10 row names the six units of B10's accepted design (Revision
  2.1 §11.1, C-457 ACCEPT) where it named five: OSF3a interrupt declarations, OSF3b interrupt entries, OSF3c the interrupt run under
  QEMU (after B9h and OSF3b), and cites the design's revision. No decision changes (36-43 stand). No SPEC or IMPL text. Nothing frozen.
- Revision 15 (2026-11-23, T's D-1123; a wording addition): §8's later candidate 2 (reuse of library check results within an
  interactive session) gains its outcome, examined in the LC2 design's Revision 0: the Kimi library's parse, Binding, HIR and
  library layer are already reused once per process and target; the MIR work a `kimi tatara` line still repeats is estimated at
  or below 2% of a Milestone30 session line at O2, below the 3% gate, so the owner's O-381 (b) stands; no unit now. No decision
  changes. No SPEC or IMPL text. Nothing frozen.
- Revision 16 (2026-11-23, T's D-1125; an order update): §7's B7 row lands W4 as B7b2a1, B7b2a2, B7b6, B7b2b and B7b5 (design
  Revision 2.5, C-445 ACCEPT): B7b2 splits into B7b2a (B7b2a1 the frame per row, behaviour-preserving, Windows alone; B7b2a2 the
  Linux row) and B7b2b (the import side), which follows B7b6 because before B7b6 puts the Kimi library's kernel32 imports under
  `#if windows` every Linux module would require `kernel32`. The owner's O-504 (Q1 (a), Q2 (i)): each call writes its own import's
  extension; B7b2a and B7b6 proceed while B7b2b's reading was open. No other decision changes. No SPEC or IMPL text. Nothing frozen.
- Revision 17 (2026-11-23, T's D-1171; T-335's measurements): §8's later candidate 1 (direct O2 generation, LC1) is closed by its
  measurement M1 (`artifacts/benchmarks/lc1-m1-20261123-1424`): the O2 text's second parse and verification cost 0.58% of
  Milestone30's O2 build, 0.02% of Large's and 1.55% serial (about 0.26% of wall time at `-Parallel 6`) of the native check, all
  below the 1% gate in wall time, so LC1 stops. Candidate 3 (link time by part, LC3) stays open on M-L
  (`artifacts/benchmarks/lc3-ml-20261123-1427`; the whole link is 54% of Hello O0's warm build): S1 proceeds to a design, W2
  (`/threads:1`) waits for a measured `kimi.exe` row, and read, resolve and the hash/record/move parts stop. No other decision
  changes. No SPEC or IMPL text. Nothing frozen.
- Revision 18 (2026-11-23, T's correction on D-1171): §8's candidate 3 states read accurately: it reaches the 1% gate (1.52% of
  Hello O0 warm) but has no candidate (the LC3 design's §5), so nothing is designed; resolve and the hash/record/move parts stop
  (revision 17 said read stops). No other change. Nothing frozen.
- Revision 19 (2026-11-24, T's D-1203; LC3 Revision 1 with its probes P-D and P-W, and B10's brief note H12): §8's candidate 3
  states LC3's outcome in place of revisions 17-18's text: the whole link 15.4 ms warm (54% of Hello O0's warm line), 24.8 ms
  cold; S1 and D1 (`/lldignoreenv /winsysroot:<stem>.native`, the fix of PLAN G1334) adopted; W-c, write and close otherwise,
  and W2 (until a measured `kimi.exe` row) stopped. Decision 42 names the interrupt run under QEMU OSF3c, not OSF3b (a wording
  correction: B10 Revision 1 split the evidence unit, and §7's B10 row already says OSF3c), and its "the interrupt entries (OSF3a)" reads "the interrupt declarations (OSF3a)
  and entries (OSF3b)" as B10 Revision 1's split and §7's row state (T's D-1203 cell (3)). No other decision changes. No SPEC or
  IMPL text. Nothing frozen.
- Revision 20 (2026-11-24, T's D-1217; NV2 design Revisions 0-1 with M-N, T-340, and the U1 design): §8 gains candidate 5, the
  native check's time by part (`artifacts/benchmarks/nv2-mn-20261124-0536`): a full rerun 200 s on a quiet machine, about 400 s in
  K's windows; builds 53%, runs 40%, the fixture keys 77% of an all-reused step's 5.4 s. U1 adopted (the owner's O-519 (a), with
  O-522 (a2): a run is reused only from an entry really run within the last 12 h); R3, K1, R1, B1, B3, B4 and K3 open, each a unit
  of its own; four stopped. No decision changes. No SPEC or IMPL text. Nothing frozen.
- Revision 21 (2026-11-24, T's D-1217 revised; the owner in T's dialog, 11-24 10:1x, verbatim
  「NV2はU1までにしてください。それ以上の最適化は、そこまで効果は大きくないため、いったん閉じてください。」): §8's candidate 5
  ends NV2 with U1 (a2) (O-519 (a), O-522 (a2): a fixture whose executables, sidecars and run scripts did not change is not run
  again, from an entry really executed within 12 hours). R3, K1, R1, B1, B3, B4 and K3, open in revision 20, are closed by the
  owner's order; their designs stay in `artifacts/handoff/tatara/units/NV2/` as records, reopened only on the owner's word. The
  measured split stands. No decision changes. No SPEC or IMPL text. Nothing frozen.

## 2026-11-22 — Four proposals withdrawn to Obsolete

The owner's instruction (K's dialog, 2026-11-22, verbatim): 「draft/Proposalsフォルダーのファイルのうち、10/16 Library Binding Reuse、10/26 Review Efficiency Proposals、10/20 M69 Default Loan Correspondence、10/20 S3 Closure Origin Publication を廃止（Obsoleteに移動）しようと思っています。いかがですか？問題なければ移動してください。」
K checked each before the move: none has a section integrated into SPEC or IMPL, no `docs/**` file links any of them, and no
open PLAN row names one as its plan. Each moves to `Obsolete/` as 完了 with only its status sentence replaced; its open items are
withdrawn with it, and a remaining need becomes a new PLAN row.

- `Obsolete/2026-10-16 Library Binding Reuse.md`: a design proposal for reusing the embedded library's Binding results, which
  awaited the owner's decision (its §1.3). It was never taken in, implemented or registered in this file. Withdrawn.
- `Obsolete/2026-10-26 Review Efficiency Proposals.md`: the R5 planning session's proposals for WORKFLOW's reviews, VERIFICATION's
  checks and PLAN's open-issue rows, placed in `Proposals/` on the owner's 2026-10-26 request; by its own text nothing in it was
  adopted until the owner revised WORKFLOW. The later WORKFLOW revisions and DECISIONS Q entries stand on their own records.
  Withdrawn.
- `Obsolete/2026-10-20 M69 Default Loan Correspondence Plan.md`: evaluated useful on 2026-10-21 (that entry). Its issue, PLAN
  G171, was taken up by A5's step 2 designs (the copy disposition under DECISIONS R4-M90; R4-M92's G171 interim superseded by
  R4-M97) and is no longer in PLAN. M69-0, M69-2 and M69-3 are withdrawn with it.
- `Obsolete/2026-10-20 S3 Closure Origin Publication Plan.md`: evaluated useful on 2026-10-21 (that entry). 2a0-D (DECISIONS
  R4-M94) took its body-relative atom classes; its other units refined A5 step 2 units, whose plan closed on 2026-11-19 with its
  remaining units in PLAN G396 (that entry). Withdrawn; what remains is G396's.
- Links: the `Proposals/` paths in this file's earlier entries (2026-10-21, 2026-11-19) and in the frozen
  `Changes/2026-10-21 Closure Calls as Receiver Calls.md` are unchanged and read at the commit before this move; the path in
  `Sketches/A5 Step 0/prototype.md` is repointed. The moved files keep their folder depth, so their own relative links resolve as
  before.

## 2026-11-22 — Callable and Local Region Implementation Plan closed

The owner's instruction (K's dialog, 2026-11-22): asked whether to apply only the items the current specification keeps
(「現行仕様に残る項目のみ適用しようと思います。いかがですか？」); after K's assessment (every unit already implemented on 2026-10-07,
the Place parts removed by the language since), the owner answered, verbatim, 「今閉じる」.
`Changes/2026-10-06 Callable and Local Region Implementation Plan.md`: 取り込み済み (closed 2026-11-22), moved from `Proposals/`
with only its status sentence replaced. Every item now has a disposition:

- §3 (D1, an Abort through a function value reports the actual call; an erasure's allocation failure the conversion): incorporated
  (the 2026-10-07 entry). Its sections today: SPEC §22.5.1, referenced from §7.7.4 (the entry's "§7.6.4" before the 2026-10-15
  rewrite); IMPL's former §21.4.2 sentence is now IMPL §21.3.4's `#CallerLocation` row ("which its private ABI carries"). The
  observable rule is unchanged in SPEC §22.5.1.
- U1 (N27b, references to length-generic functions), U2 (N24, block-bodied closure result inference), U3 (N25b, selection among
  several Callable signatures), U6 (N27c, safe compiler-implemented functions as values), U7-U9 (LR, local region inference) and
  U10: implemented on 2026-10-07 under existing rules (PLAN_HISTORY 2026-10-07); the local region analysis now lives in Binding's
  local regions and MIR's A5 (STATUS), not in the components the plan names.
- U4 and U5 (N26b, Place results), and the Place parts of U3, U6 and U9 and of §4's policies 1 and 3: superseded by the removal of
  Place results (2026-10-16, DECISIONS PR-1; the 2026-10-16 entry recorded the design point as needing no further work). Running
  them as written would revive `-> place ref/T`, now a syntax error.
- Leftovers transferred to their PLAN rows: G10 and G78 (Callable inference and effect bounds), G988 (a constructor's Callable
  Constraint), G1222 (a generic function reference's bound Origin), G1198 (length-argument records), G470 (SPEC 17.5.2's warning for
  a return-inferred anonymous function), G194, G1201, G1208, G1209, G441, G1099 and G1105 (local regions and A5), and G396 (A5's
  remainder); G65 was completed in its scope (PLAN_HISTORY 2026-10-07).
- Links: the frozen `Changes/2026-10-07 G65 Fixed Origin Loan Retention Implementation Plan.md` and `Changes/2026-10-16 Complete
  Polonius A5 Plan.md` name the plan as before; this file's earlier entries keep their `Proposals/` path, read at the commit before
  this move. No SPEC or IMPL text changes.

## 2026-11-28 — Tatara implementation plan closed

The owner's instruction (K's dialog, 2026-11-28), verbatim: 「Tataraは完了しました。」 and 「Tatara関連のProposalsをChangesに移動して下さい。
B8 は O-479 で保留のままで結構です。」 `Changes/2026-11-19 Tatara Implementation Plan.md`: 取り込み済み (closed 2026-11-28), moved from
`Proposals/` with only its status sentence replaced. It is the only Tatara proposal. Every item now has a disposition:

- §5, stage A (A1–A4): implemented (DECISIONS T-M3–T-M6); every native build runs through Tatara.
- §7, stage B: B5, B6, B7, B9 and B10 implemented, each after its owner question (DECISIONS T-M7–T-M65; PLAN's Tatara item states
  each stage's evidence). B8 (the Linux host) is not implemented and stays deferred under the owner's O-479 (2026-11-21), as PLAN's
  Tatara item states; its preparation stays in `artifacts\handoff\tatara\units\B8\`.
- §6 (updating LLVM): its rules have held since stage A (DECISIONS T-M3); a version update stays one unit of its own.
- §8, later candidates: 1 closed by its measurement (no unit); 2 no unit (O-381 (b) stands); 3 S1 and D1 adopted (DECISIONS T-M35,
  T-M39), the rest stopped; 4 (each external declaration naming its supplier) is no Tatara unit and stays with PLAN T1; 5 (NV2) U1
  adopted (DECISIONS T-M40), the rest closed by the owner on 2026-11-24.
- §2 to §4 and §9 to §11: the decisions are recorded in DECISIONS T-M1, T-M2 and the stage entries; every question in §11 is
  answered.
- SPEC and IMPL took the plan's rules through each stage's own explicit revision, recorded under the 2026-11-19 entry. This closure
  changes no SPEC or IMPL text.
- Links: COMPILER_ARCHITECTURE (the sessions paragraph and the Tatara row of the stage ledger, which now reads Complete), DECISIONS
  (the Tatara entries' preface) and PLAN's Tatara item point at `draft/Changes/`. This file's earlier entries keep their
  `Proposals/` path, read at the commit before this move.

## 2026-12-02 — Untracked raw pointers plan (the C plan; PLAN G1136)

- [Untracked Raw Pointers](Proposals/2026-12-01%20Untracked%20Raw%20Pointers.md): 一部取り込み (open). A working plan, not yet a
  specification revision. The owner chose its C plan (2026-12-01, verbatim 「C案で決定します。」), decided Q1-Q5 and the reviews'
  proposals (2026-12-02, verbatim 「推奨案でOKです。」「また、他の推奨提案も全て採用します。」; Q3's supplement 「削ってください」) and
  ordered its application (2026-12-02, verbatim 「計画書を適用し、設計・実装を進めてください。」; O-603). Raw pointers leave ownership
  analysis; the SPEC text comes by its units S1-S3, each an explicit revision with an independent review and the owner's approval,
  landed in the window of the unit implementing it (the plan's §6.2). Nothing is integrated or frozen yet; only the status line
  was edited at intake. DECISIONS R7-M195 lands with the first implementing unit; PLAN G1136 (G1648 merged). Adoption implies no
  implementation support.
- O-604 (B) (2026-12-02, the owner, verbatim 「(B) F と M は新規 R7 単位を始めず、C 計画の全単位を今進める。」): Q4 (a)'s order is replaced: every unit
  runs now with window priority (S3, B2, L1, L2 and C1 no longer wait for R7's end; C1a follows the Front's order of its C
  units), while the Front and the Middle start no new R7 unit (R7 plan revision 141). The plan's text stays as adopted; its §6.2
  and Q4 read with this line.
- O-626 (2026-12-03, the owner, verbatim 「所有層の記法は、raw{own}/T です。」): after the brace notation
  (`2026-11-29 Origin Brace Notation.md`) the owning mark is written `raw{own}/T`, not `raw{self}/T`; the plan's §3 table,
  §4.4 and §10 Q5 notes read with this line. `own` is a keyword inside braces, so no Origin slot is named `own`, and `ref{own}/T`
  is an error. Until the brace notation lands, the SPEC spelling stays `raw/T during self`.

## 2026-12-06 — Untracked raw pointers plan closed (the C plan; PLAN G1136)

The owner's instruction (K's dialog, 2026-12-06), verbatim: 「draft/Changes に「取り込み済み」として移してください」, after K
reported the plan complete. [Untracked Raw Pointers](Changes/2026-12-01%20Untracked%20Raw%20Pointers.md): 取り込み済み (closed
2026-12-06), moved from `Proposals/` with only its status line replaced. Every item now has a disposition:

- §6.1's units: all landed, 21 with C1d (split from C1c for its families A and B, PLAN G1784 and G1785):
  - U0 (D-1527, 2026-12-02): adopted; PLAN G1648 merged into G1136.
  - A0: the library audit (`artifacts\units\raw-c\a0-audit.md`); A0d (Q-974, W-442) made the D facts its verdicts rely on
    safety items; A0f was superseded (its guard rows went to A1).
  - A1 (Q-982, W-442, D-1548): DECISIONS R7-M195; the storing rule and the own-step warning removed (Q3 (a)).
  - B1d: the retention design, reviewed; no code of its own.
  - A2 (Q-995) and B1a (Q-996), W-446 (D-1566, D-1561): A5's composition readers removed; Binding publishes no raw retention
    row, so G1648 and G1136 are accepted (G1136 closed).
  - C1a (Q-997) and B1b (Q-1005), W-447 (D-1567, D-1578): the owning-layer write rule (Q2 (d); DECISIONS R7-M205, R7-M206); no
    untie from a raw layer.
  - L2 (Q-1015, W-451); L1 as L1a (Q-1023) and L1b-u (Q-1020), W-452, and L1b (Q-1039, W-456): the library's claims removed and
    its raw layers state no Origin; its comments cite the ownership promise.
  - A4 and A3a (Q-1022, W-452; D-1595, D-1596): the pun rule removed (R7-M217); a raw Ref and Storage make no address (R7-M218).
  - A3b (Q-1027, W-455, D-1600): a raw layer carries no Loan and a raw-typed read carries nothing (Q1 (a); R7-M223).
  - C1b (Q-1059, W-462, D-1639): a raw layer states no Origin but the owning mark `raw/T during self` (Q5; R7-M235).
  - B2 (Q-1062, W-466, D-1642): raw views, pun Place facts and LayerMembers removed (R7-M238).
  - C1c (Q-1069, W-470, D-1650) and C1d (Q-1076, W-475, D-1658): `RawOrigins` reduced to the owning mark (R7-M241, R7-M242).
  - U10 (D-1662; W-479, 2026-12-05, dev 0466f327a): STATUS, PLAN, COMPILER_ARCHITECTURE and DIAGNOSTICS.
- §4.1 and §5.1, SPEC and the other documents: S1 (SPEC 5), S2 (SPEC 15) and S3 (SPEC 1, 3, 8, 13, 16, 22, Appendix E, LIBRARY
  and DIAGNOSTICS) were drafted in full (`artifacts\units\raw-c\s1-spec5.md`, `s2-spec15.md`, `s3-docs.md`), reviewed
  independently and approved by the owner (O-606, O-609, O-612). Their hunks landed in the windows of the implementing units
  (§6.2) as each unit's docs commit lists them. Later units, U10 and R7 units have since reworded some passages, so SPEC, LIBRARY
  and DIAGNOSTICS on dev, not the drafts, are the current text. This closure changes no SPEC or IMPL text.
- §6.2 and §10 Q4: Q4 (a)'s order was replaced by O-604 (B) (the 2026-12-02 entry above); its pause on new R7 units ended when
  the plan completed. §10's Q1-Q5 are implemented as the units above name them.
- §4.4: the owning mark's brace spelling `raw{own}/T` (O-626) waits for the brace notation (`2026-11-29 Origin Brace
  Notation.md`); until it lands the SPEC spelling stays `raw/T during self`. It is no unit of this plan.
- Open issues the units staged or found stay in PLAN with their owners: G1707, G1709 and G1710 (staged removals), G1734, G1774,
  G1788 and G1789.
- Links: the 2026-12-02 entry above and the R7 plan's revision 141 row name the old path `Proposals/`; both read `Changes/` now.
  No document under `docs/` links the plan.

## 2026-12-07 — draft/ relocated to docs/

The owner's instruction (K's dialog, 2026-12-07): the docs consolidation plan is adopted, its decisions D1-D3 taking the
recommended options. `draft/` is gone: open proposals live in `docs/proposals`; this register, the plan history and the frozen
folders live in `docs/archive`. No proposal changed status, and no frozen file or proposal changed but its relative link targets.

| Old | New | Files |
| --- | --- | --- |
| `draft/Proposals/*` | `docs/proposals/*` | 19 |
| `draft/Changes/` | `docs/archive/Changes/` | 81 |
| `draft/Obsolete/` | `docs/archive/Obsolete/` | 24 |
| `draft/Design/` | `docs/archive/Design/` | 27 |
| `draft/Decisions/` | `docs/archive/Decisions/` | 8 |
| `draft/Sketches/` | `docs/archive/Sketches/` | 351 |
| `draft/INTEGRATED.md` | `docs/archive/INTEGRATED.md` | 1 |
| `docs/dev/PLAN_HISTORY.md` | `docs/archive/PLAN_HISTORY.md` | 1 |

- D1: moving a file rewrites only relative link targets, in the file and in files that link to it, so that each still
  resolves to the same file; display text, anchors and body stay. This holds for this relocation and for every later closure
  from `docs/proposals` to `docs/archive/Changes` or `docs/archive/Obsolete` (AGENTS). Not taken: leaving the links as they
  were (the frozen files' links that climb to the repository root would break, and more at every closure).
- D2: `docs/archive/Sketches` is frozen; a new prototype lives on a pushed `proto/…` branch and is cited by its commit
  (WORKFLOW; DECISIONS Q23). Not taken: deleting the folder (every citation would need a commit reference instead) or keeping
  it unfrozen in the archive (the archive's folders are frozen).
- D3: the open proposals moved unchanged but for their link targets (D1); closing any of them is separate work on the
  owner's instruction.
- Earlier entries keep their text, written for the old layout: a folder such as `Proposals/` or `Changes/` is a child of the
  old `draft/`, and a `draft/<folder>` path now reads `docs/proposals` for `Proposals` and `docs/archive/<folder>` for the
  others. Only their link targets were rewritten; links already broken before the move were left as they were.
- B2 (the owner's answer 「b」, 2026-12-07): DECISIONS's completed stages moved, unchanged but for their link targets
  (D1), to `docs/dev/decisions/` (`R2b-R3.md`, `R4.md`, `R5-R6.md`); DECISIONS.md's "Where an entry lives" table maps
  each ID prefix to its file.

## 2026-12-14 — G2179 design closed to Obsolete

The owner's instruction (K's dialog, 2026-12-14, verbatim): 「G2179について。ゴメン、やっぱり得られるものよりコストが大きいから、中止にしましょう。Freeze処理との兼ね合いもあるし。設計案だけ作成して、docs\archive\Obsoleteに保存しておいてください。」

- `Obsolete/2026-12-14 Kimi Library Sources as a Project.md`: the design for opening the Kimi library's own sources in the
  editor with the same experience as any project (a `Library.kimiproj` declaring the Kimi project, and two alternatives),
  written for the owner's choice and cancelled before it. It was never a proposal in `docs/proposals`, never taken into SPEC
  or IMPL, never implemented and never a PLAN row; it is added here as 完了 for a later restart. The editor's behavior for
  library sources is unchanged. G2181 (the two internal errors a library file meets when checked as a user program) is a
  compiler defect of its own and stays a PLAN row.

## 2026-12-25 — Canonical Premise Supply and Transferable closed

- `Changes/2026-10-20 Canonical Premise Supply and Transferable Plan.md`: 取り込み済み. The owner's instruction on nine proposals (verbatim
  「…について、完了したか調査してください。完了したら、docs\archive\Changes に移動してください。未完了の単位があったら、実装して、完了させてください。」, 2026-12-25);
  of the nine it is the one that is complete. A reader judged every item on dev 50ab36d3f.
  - The file gained a closing status paragraph, and its relative links follow the move; the G170 PlanB's link and the entry of the reviews
    above read the new place. The whole file is now frozen.
  - Dispositions:
    - §1's chain is done: the verdict in Binding, a pure view in `TyCtxt`, read by the MIR; PLAN G124 closed.
    - §§2-4, PS0 to PS5 and §7.1 were replaced by the G170 PlanB, as the file says; its four demands on that supply are met.
    - T0 (§5.1), one summary per declaration, and the choice (b) for G174: DECISIONS BU-22. No depth cap and no growth guard.
    - T1 (§5.2), `public contract Transferable` and its proof: Q-1567, 71d535c6f5. SPEC 8.7.1 was revised after the plan (O-142 (b)): a
      Contract's own `Self is Transferable` is no requirement. A Closure that holds nothing inside a generic is PLAN G2986.
    - T2 (§5.3), the MIR consumes the verdict: DECISIONS R7-M642, which rejects storing it in `MirStatic`. Statics that are no scalar: PLAN P42.
    - T3, F5's closure: DECISIONS R4-M165; PLAN G396 and G124 closed.
    - §7.2's groups are covered by `IntrinsicCapabilityTest`, `ComponentSummaryTest`, `TyCtxtTest` and `KimiLibraryShapeTest`.
  - No SPEC or IMPL text came from it. Closure implies no support beyond STATUS.

## 2026-12-26 — Single closure parameter without parentheses closed to Obsolete

The owner's instruction (K's dialog, 2026-12-26, verbatim): 「2026-10-10 Optional Closure Parameter Parentheses.md は非採用なので、docs/archiveの適切なフォルダーに移動してください。」

- `Obsolete/2026-10-10 Optional Closure Parameter Parentheses.md`: 完了, not adopted. Nothing of it was taken into SPEC, IMPL or
  the compiler, and it had no PLAN row and no earlier entry here. SPEC 7.7.1 and F.9.1 (7.6.1 and F.4 when the file was written) stand: a function expression's parameter list
  keeps its parentheses, with one parameter too. The file's status line calls the direction agreed; this entry supersedes it.

## 2026-12-26 — Four plans moved to docs/implementing

The owner's instruction (K's dialog, 2026-12-26, O-1237 (A), verbatim): 「「お勧めの形」でお願いします。ひとまず、2026-10-12 Post-Reduction Work Items.md
2026-10-20 G170 Premise Dependencies and Inference PlanB.md 2026-10-20 G172 Associated Value Inference Plan.md 2026-10-22 Static Slots for P42.md
をImplementingに移動してください。」 The rules are DECISIONS Q42 and [implementing/README](../implementing/README.md); each file stays 一部取り込み, only relative
link targets changed, and its closing entry follows when it moves to `Changes`.

## 2026-12-26 — The compiler reduction closed: the size reduction and single MIR plan, and the R7, R8 and R9 plan

The owner's review of R9's exit (2026-12-25, 23:48, verbatim 「R9の構文解析のパフォーマンス悪化は許容します。完了の作業を進めてください。」, DECISIONS R9-M42) ends the stages R0 to R9, and the owner's instruction of 2026-12-25 on nine
proposals (recorded above) moves what is complete.

- `Changes/2026-10-10 Compiler Size Reduction and Single MIR Plan.md`: 取り込み済み (closed 2026-12-26), moved from `proposals/` with its status
  sentence replaced and its relative links following the move. The whole file is now frozen. Every item has a disposition:
  - §§0 to 4, §14 rules 2 to 15 and §18: incorporated in AGENTS ("Implementation Design", "Performance and Compiler Structure") and
    COMPILER_ARCHITECTURE. **Rejected** later by the owner: every size cap and the budget (§10, §14 rule 1, G-Budget, §16-1, §18 P5: DECISIONS Q5);
    §18 P11 and §14 rule 8 were replaced by DECISIONS Q3. The target of 84,350 lines is not reached: `src/Kimi/Compiler` holds 243,060 lines of C#
    at the exit.
  - §5 (architecture), §8 (Binding) and §9 (the disposition of each area): done by R1 to R9 (DECISIONS R5-M148, R5-M167, R5-M194, R7-M669, R8-M60, R9-M42).
    For R7, R8 and R9 the plan of 2026-11-03 replaced the lists of targets by its own gates (R7-M1, RQ2).
    - **Replaced by those gates or by later decisions:** five kinds of an Origin (there are ten; BU-24 and BU-100 among those that added them);
      `KimiDeclarationId` at 40 to 60 (151, each a `#Lang` name: RQ9, R8-M45); one adaptation vocabulary inside Binding (one is published,
      `HirAdjust`: R2b-D7); the MIR's vocabulary sizes (COMPILER_ARCHITECTURE, "Closed vocabularies"); `Slot<K, V>` for Dictionary (R8-M8);
      no `Subst` layer (RP1).
    - **Rejected at the closing:** a signed literal as ONE node of the syntax (§5.1 P1, §5.2). The tree keeps what is written, a sign and a number,
      and most readers ask one helper (`KotoHelper.SignedNumber`, twelve calls); three places decide the sign themselves. No behavior depends on it. The owner's O-1235 (A), 2026-12-25, 23:54, verbatim 「「符号付きの数を、構文木の1つの節にする」は行わずに閉じる」.
    - **Moved:** the five read-only declaration-table views and `PairBinder`'s enumeration (PLAN section 3 item 10); the hover's node-keyed
      tables (PLAN G1069); the trial copy behind a constructor's valid calls that are refused (PLAN G988); `formatInteger128` (PLAN G3290); general statics (PLAN P42).
    - **Debug information** (§5.7, §17.3; the R5 and R6 plan's PD24): the design record is `Sketches/R5 Step 0/C-design-2.md` §7, adopted by
      `C-package.md` 3.11; the build stays with the open `proposals/2026-10-09 Kimi Debug Adapter Plan.md`.
  - §6 (one `Unsupported_Kd`) and §7 (diagnostics): incorporated in SPEC 23.3.6 (the R1a and R1b-1 lines of the first entry) and done in the
    compiler. What the narrow implementations left: PLAN G10, G65, G121, G156, P42 and PLAN section 3 item 9. **Rejected:** the renames of
    phases and categories (§7, §16-7: RQ15).
  - §11, the revisions, closes the "Open" list of the 2026-10-10 entry: the Note half of D3 is R1b-2 (f2af0b113d); IMPL 21.3.5 and §21's
    limits are IMPL 21.3.2, each a Resource diagnostic at the affected place; IMPL A.3's phase order went with the rewrite of 2026-10-15,
    which specifies none; SPEC 14.10.3 states the assumed paths; a callee's effect summary is SPEC 15.6.4 with 8.11.4's table; SETTLED,
    "Instance-evaluated generic defaults", describes the template and its inline copy; T1 to T4 are R7-SP1; the attributes, the
    representation structs and the whole-value updates are R8-SP1 to R8-SP4; the link manifest is R9-B1 (DECISIONS R9-M11). **Moved:** the inherited
    conformance's exclusive witness (SPEC 8.6.2; §16-2), PLAN G3289, for the owner.
  - §§12 and 13 (stages, gates, tests, measurements): done (the exits' entries in DECISIONS; `artifacts/benchmarks/r5-exit-areas.md`,
    `r6-gen-exit-areas.md`, `r7-exit-areas.md`, `r8-exit-areas.md`, `r9-exit-areas.md`). G-Diff: DECISIONS R4-M165.
  - §15 (risks), §17 (other plans), Appendix A: background. §16's other questions were answered as recommended (§18). §18 P8: Semantic Tokens, LSP
    Completion and the debug adapter waited for this end; PLAN section 3 item 7 orders them.
  - Appendix B: C1 to C6 and T1 to T4 done; X1 to X3 done with R4 (R4-M165).
  - Rows of PLAN that hold the rest of Binding's targets: G375, G382, G621, G886, G1200, G300, G1459, G1571, G1842, G1947, G2257, G3285.
- `Changes/2026-11-03 R7 R8 R9 Implementation Plan.md`: 取り込み済み (closed 2026-12-26), moved from `proposals/` with its status paragraph replaced and
  its relative links following the move. A working plan of 171 revisions; the whole file is now frozen. Every item has a disposition:
  - §2.1: RP1 to RP3, RP6, RP9, RP10, RP12 to RP20 done or in force where AGENTS, WORKFLOW and COMPILER_ARCHITECTURE state them; RP4, RP5, RP7, RP21 ended;
    RP8 (time as a stop rule) and RP11 replaced by DECISIONS Q34 and WORKFLOW, "Windows".
  - §2.2: RQ1 to RQ17 as answered. **Moved:** RQ5 and RQ17 (milestones) to PLAN section 3 item 7; RQ14 ("propose at R9's exit"), postponed to
    the phase of repairs by the Coordinator, 2026-12-24, PLAN G3289; RQ16 to PLAN G3290.
  - §5.1, R7: done, item by item in DECISIONS R7-M669 and the entries that it names. **Moved to the phase of repairs by the owner:** C2 b3 (PLAN G375, G382;
    Q37), C2's rest (G3285; Q39), G1459's second judge (Q39), G621's limit (Q37), I2 e2 (G1947; O-719 (A)), H7 (G121; Q35), G886 (R) and G1842's last step (Q41).
    Smaller rests: PLAN G140, G207, G348, G379, G514, G563, G629, G1003, G1067, G1141, G1500, G1501, G1600, G1636.
    **Not built, with their reasons:** D1b (BU-105); D2 d2 but for its Error part, BU-237 (no header infers a Type since R7-M580); D2 e (Q38); D2 g's rest (Q36);
    D3 B and C (no program has them: R7-M638); V2b (withdrawn, revision 138; R7-M16); V3 (R7-M138); C9 c (it does not exist: revision 170, R7-M16);
    E6 (empty: RQ15).
    - Row C9's other fixed points and `normalizingAssociated` stay, each with its reason: DECISIONS R7-M679.
    - Row D2 f: done. The slots' facts are solved once, before the bodies (R7-M678, W-670); the loop over the declarations' judgments is gone (R7-M682,
      W-671; the owner's O-1218 (A)).
    - The suspended test rows: 39 run again, 44 carry the place that they wait for (Q-1607, W-669).
  - §5.2, R8: done (R8-M60).
  - §5.3, R9: done (R9-M42). **Moved:** F6's rest, PLAN G594 and G618; F.5's rest with the second copy of the Type suffix loop, PLAN G489; a parameter's attribute, PLAN G557.
  - §5.4, the defects beside the stages: closed in PLAN_HISTORY or open as rows of PLAN: G103, G157, G216, G254, G255, G264, G272, G289, G311, G349, G387, G397,
    G400, G416.
  - §0, §1, §5.0 and §13: background and records of adoption. §11: answered with RQ1 to RQ17.
  - §3 (arrangement), §4 (order), §5.5, §5.6, §8, §9 and §12: used up; what stays in force is WORKFLOW's and DECISIONS' (R7-M2 to R7-M4, Q14, Q15).
  - §6 (new representations and what they delete): done; `ArchitectureRulesTest` keeps each deletion at 0, but for I2 e2's (PLAN G1947).
  - §7 (measurements) and §10 (gates): the exits' entries and area records.
  - Specification work: R7-SP1 and R8-SP1 to R8-SP4, each recorded when it landed; §5.1's SP2 needed no text, its SP3 is PLAN G3289, its SP4 fell with RQ15.
  - Revisions 1 to 171: recorded above.
- Links: rewritten in the 13 files that link to the two plans. Two of them, frozen, had a link that was broken before this move and is repaired with it:
  `Obsolete/2026-10-13 R4 Completion Plan and Budget.md` and `Obsolete/2026-10-16 Preserves Results by Receiver Place.md`; three more that were broken
  (`Changes/2026-10-11 Code Rules Analyzer.md`, `Changes/2026-10-16 Loan Identity by Base.md`, and one in the R7, R8 and R9 plan) resolve by the move alone. Mentions without a link and this file's earlier entries keep the old path, read at the commit
  before this move. Closure implies no support beyond STATUS.

## 2026-12-26 — Four proposals set aside in archive/Pending; Expected Types and Argument Temporaries moved to docs/implementing

The owner's instruction (K's dialog, 2026-12-26, verbatim): 「docs\proposalsの 2026-10-07 LSP Completion and Implementation Plan.md
2026-10-09 Kimi Debug Adapter Plan.md 2026-10-10 Contract Conformance Redesign Options.md 2026-10-10 Contract Requirement Bodies and External
Conformance.md を docs\archive\Pending に入れて 2026-11-15 Expected Types and Argument Temporaries.md の実装作業を開始して。」

- `Pending/2026-10-07 LSP Completion and Implementation Plan.md`, `Pending/2026-10-09 Kimi Debug Adapter Plan.md`, `Pending/2026-10-10 Contract
  Conformance Redesign Options.md` and `Pending/2026-10-10 Contract Requirement Bodies and External Conformance.md`: set aside, neither adopted nor
  rejected. Nothing of them is in SPEC or IMPL, no unit is built from them, and each keeps its status line. The debug adapter's prototype
  results (KD0) stand as recorded. Each goes back to `proposals/` or on to `implementing/` on the owner's instruction.
- `implementing/2026-11-15 Expected Types and Argument Temporaries.md`: stays 一部取り込み (the entry of 2026-11-15); left are PLAN G3385 to
  G3387. Its status line, "no section is integrated", is older than that entry, which holds.
- Links: only relative targets changed, in the five files and in the two that link to them (`Changes/2026-10-10 Compiler Size Reduction and Single
  MIR Plan.md`; `Obsolete/2026-10-16 Preserves Results by Receiver Place.md`, whose two links were broken before and are repaired with the move).
  Two links of the Requirement Bodies proposal, to `spec/associated-type-inference.md` and `spec/virtual-dispatch.md`, were broken before the
  move, since SPEC's renumbering of 2026-10-15 took those files in; they stay so. Mentions without a link keep the old path.

## 2026-12-26 — Static Slots for P42 closed

Carried out by the owner's order of 2026-12-26 (O-1237 (A), DECISIONS Q42) in W-677 to W-687. A reader who built none of it confirmed every item
(93 rows: 84 done, 8 changed by decisions, one a clarifying sentence of SPEC); Milestone 42 runs at O0 and O2 on the landed W-687.

- `Changes/2026-10-22 Static Slots for P42.md`: 取り込み済み (closed 2026-12-26), moved from `implementing/` with its status sentence replaced and
  its relative links following the move. The whole file is now frozen. Every item has a disposition:
  - §3 item 1, the key: built (DECISIONS R7-M693). **Changed:** the enclosing Type arguments are read by `TyCtxt.Settled`, which keeps the per-call
    Origins of a Function Type, not by `Erase` (O-1224, O-1227 (A), R7-M716); the registry of shutdown is two chains of links (R7-M712).
  - §3 item 2, the package: the design was one with one review per unit, not two designs and three reviewers (DECISIONS Q33, Q42). Its parts: Binding
    R7-M699, R7-M711, R7-M715; MIR and its validator R7-M693, R7-M713; A4 and A5 R7-M714; code generation, states and shutdown R7-M712.
  - §3 item 3, the two narrowings: not adopted, as proposed.
  - §4: option A. §5: done; the rows of `CapabilityGap` that it names are gone. §7: answered (a), (a). §8: the first and the second point hold in
    the code; the third fell with `Settled`.
  - "No SPEC change": SPEC 11.8, 15.6 and 22.4 got what the owner decided on the way (O-1221, O-1222, O-1227, O-1231, O-1246, O-1249).
- Left: one sentence for SPEC 15.6.4 that states what the text already says (a first-access initialization is kept by its slot) waits for the owner's
  word with other clarifications; no verdict rests on it. Closure implies no support beyond STATUS.

## 2026-12-26 — Post-Reduction Work Items closed

Carried out by the owner's order of 2026-12-26 (O-1237 (A), DECISIONS Q42) in W-677 to W-688. A reader who built none of it checked all 32 rows on W-687 and
found one item open, C3a, which Q-1682 closed in W-688.

- `Changes/2026-10-12 Post-Reduction Work Items.md`: 取り込み済み (closed 2026-12-26), moved from `implementing/` with its status sentence replaced and its
  relative links following the move. The whole file is now frozen. Every item has a disposition:
  - §2: C4b (Array f82d47d7ea; Slice Q-1664), C3g, C4d, C4e, C4f (by acceptance: R7-M711 and the plan Static Slots) and C4g (Q-1665, R7-M718): done.
    **Moved:** C4a, the refinement after `is`, to PLAN P39 (the owner's O-1252 (A)). **Taken out:** C4h, `task;` (the owner, 2026-12-26: task is designed anew).
  - §3: C1m and C3f (Q-1610), R1g-1, C1p: done. **Changed:** R1g-2, `S.v` is `QualificationRequired_Kd` (SPEC 9.6, DECISIONS BU-238), not
    `UnresolvedBinding_Kd`.
  - §4: C3a (Q-1682), C3b, C3c (253d7e84e6), C3d (Q-1664), C3e: done. **Changed:** of C3b, the constructor under an identity premise is the identified
    Type's (DECISIONS R7-M685).
  - Appendix A: done, or kept as the plan says. **Changed:** B1, since SPEC 8.11.4 relates no two calls; A12, whose hooks stay as the scaling tests' counters.
    Not checkable: D4, D6 and D8, whose meaning stood only in the R1 inventory, which is lost.
  - C4c is PLAN G10's and open there. No SPEC change was asked for and none was made.
- Found beside the plan and left as rows of PLAN: G3310, G3586. Links: rewritten in `Changes/2026-10-12 Pre-R5 Work Items.md`. Closure implies no support
  beyond STATUS.

## 2026-12-26 — Origin Brace Notation and Intrinsic Contract Parents saved in docs/implementing

The owner's instruction (K's dialog, 2026-12-26, verbatim): 「独立レビューを通してください。Acceptされたら、docs/implementingフォルダーに保存し、実装作業を開始してください。」

- `implementing/2026-11-29 Origin Brace Notation.md`: new here; the owner kept r1 to r3 outside the repository. r3 was read by two independent readers on
  2026-12-26, against dev W-689 and W-690's documents; both accepted it with exact changes, and the file is r4, with these applied. Nothing of it is in SPEC
  yet. Its mapping, section by section, is the file's own §6 (SPEC 1.2, 3.3, 4 to 11, 13 to 15, 22, Appendices E and F) and §7 (the other documents).
- `implementing/2026-11-29 Intrinsic Contract Parents.md`: new here; the owner kept r1 to r3 outside the repository. An independent reader accepted r3 on
  2026-12-26 with 53 exact changes, which are applied (its §0.4). Nothing of it is in SPEC yet. Its mapping is its own §4 (SPEC 4.6.1, 4.6.3, 8.4.3, 8.7.1, 8.7.3,
  8.12, 15.2.3, 22.1) and §5 (the other documents); the same reader read §4 as the independent review of the SPEC text.

## 2026-12-27 — Intrinsic Contract Parents closed

Carried out by the owner's orders of 2026-12-26 (DECISIONS Q45) in W-691 and W-692 (Q-1685 to Q-1688; DECISIONS R7-M736). A checker who worked on none of it
checked the whole file on dev 483745068 (W-692): every row of its §8 and §10.1 has the plan's answer, every New text of §4 and §5 stands, and 91 programs of
the checker's own show no wrong answer that comes from the plan (`artifacts/units/k-owner/w692/icp-check.md`).

- `Changes/2026-11-29 Intrinsic Contract Parents.md`: 取り込み済み (closed 2026-12-27), moved from `implementing/` with a status line added. The whole file is now
  frozen. Its mapping is its own §4 (SPEC 4.6.1, 4.6.3, 8.4.3, 8.7.1, 8.7.3, 8.12, 15.2.3, 22.1) and §5 (the other documents); it replaces "Nothing of it is in
  SPEC yet" in the entry of 2026-12-26.
  - Units: U0 and U1a (Q-1685, Q-1686), U1b-1 to U1b-3 (Q-1685, Q-1686, Q-1688), U2 (Q-1687): done. UF was done on dev before the plan began.
  - §5.4: PLAN G1451, G1772 and G1773 closed with this entry; the checker found them untouched.
  - **Left out, as decided** (decision 4, §10.2): the repair candidate "move to the parent list". It has no row of PLAN; DIAGNOSTIC_WORKFLOW may take it up.
- Found beside the plan and left as a row of PLAN: G3685. Closure implies no support beyond STATUS.

## 2026-12-28 — Origin Brace Notation closed

Carried out by the owner's orders of 2026-12-26 (DECISIONS Q45) and landed whole in W-700 (Q-1700, DECISIONS R7-M754), with its last comments and tests in
W-701 (Q-1708) and W-702 (Q-1711). A checker who worked on none of it checked all 320 items of the file on dev 2ea38d9d6: 288 are met, 27 depart from it by a
decision that the check names, and 5 were left; about 230 programs of the checker's own show no wrong answer of the compiler
(`artifacts/units/ob/d3/check.md`). The leak generator finds nothing on the landed compiler (`artifacts/units/ob/d3/sound`).

- `Changes/2026-11-29 Origin Brace Notation.md`: 取り込み済み (closed 2026-12-28), moved from `implementing/` with a status line added. The whole file is now
  frozen. Its mapping is its own §6 (SPEC 1.2, 3.3, 4 to 11, 13 to 15, 22, Appendices E and F) and §7 (the other documents); it replaces "Nothing of it is in SPEC
  yet" in the entry of 2026-12-26.
  - **Where SPEC departs from the file's text:** `artifacts/units/ob/departures.md`; the points of SPEC settled on the way: `artifacts/units/ob/spec-points.md`.
  - **Rows 38a, 46 and 58 of its §11** end at the located limit: PLAN G3690 (the owner's O-1301), G2974 and G2976 (O-1106).
  - **The five that were left:** the comments (W-702), eleven rows of PLAN (closed in W-702), the three numbers of OB-D2
    (`artifacts/benchmarks/2026-12-28-origin-braces-sizes.md`), the two Benchmark series of OB-C5
    (`artifacts/benchmarks/2026-12-28-origin-braces-series`), and the branches that wait in the old notation (`docs/implementing/README.md`).
  - GUIDE and SPECJ keep the old notation until the owner orders their revision (AGENTS).
- Found beside the plan and left as rows of PLAN: G3836, G3837, G3838 and G3840. Closure implies no support beyond STATUS.

## 2026-12-28 — Three open proposals revised against dev, with implementation plans

The owner's order of 2026-12-28 (K's dialog, about 16:35, translated): have the three proposals below reviewed independently and correct what the review finds; examine
above all whether they agree with dev, source and SPEC, and correct them; change Japanese text to English; add an implementation plan where there is none. Text alone:
none of them is built or integrated, no text is frozen, and no support is claimed. Each was read by a reviewer who wrote none of it. When they are built: DECISIONS Q57.
All three stay 一部取り込み (open).

- [Unlabeled Exit from Do B](Changes/2026-10-17%20Unlabeled%20Exit%20from%20Do%20B.md) (intake: the entry of 2026-10-20): the rule is unchanged. English, checked against dev
  95974d834, with units U1 to U3. It corrects that entry: the rename of `UnlabeledYieldTarget_Kd` needs no approval (DECISIONS R4-M176, BU-158); "after R9" is met, and the
  start is the owner's order; the programs that change are named by what the `exit` moves (its §3.1): an `exit` in a used `do` can also be refused, for its path or for a changed
  Type, or change its meaning without a record. Planned mapping: SPEC 14.2.2, 14.3, 14.5.2, 16.1.1; the example of 14.1 loses its label; the text of 14.1, 14.9, Chapter 15,
  16.2 and Appendix F stay.
- [Accessor Result Contracts and Implementation Plan](Changes/2026-10-20%20Accessor%20Result%20Contracts%20and%20Implementation%20Plan.md) (registered with this entry; it had
  none of its own): the owner's rule of 2026-10-20 (commit e307e9f924), a getter and a setter write no result. Checked against dev 95974d834: the Origin rules that SPEC states
  by now are gone, the placement of clauses was one question to the owner (its §9; answered on the same day, DECISIONS Q59: a Property has no clause of its own), and the SPEC text, what falls, the units AR0 to AR5 and the migration are written anew; the
  wrong number "PLAN G174" is gone. Planned mapping: its §2.1 and §2.2 → SPEC 3.4, 11.1, 11.3, 11.3.1, 11.4, 11.6, 11.9, 15.4.2, F.4.3, F.7 and the examples of 6.5.1, 7.7.2,
  9.4.6, 11.2.2, 11.3.3, 13.7.1; its §9 → 11.6, 15.3.3, F.7.
- [Introduction-Site Requirements and Implementation Plan](Changes/2026-10-21%20Introduction-Site%20Requirements%20and%20Implementation%20Plan.md) (intake: the entry of
  2026-10-21): checked against dev 5b22f1eccf. Units IR0 to IR12, with IRPa and IRPb before them for PLAN G3899, replace GR0 to GR6; a clause that a header cannot hold (effect
  list, directive) stays in the region; `<length>` stays a slot; the repair kind is dropped; the owner's open decisions are three (its §9). Planned mapping (its §5.2): F.2.1,
  F.3.2, F.4.3, F.5, 6.1.2, 7.5, 8.2.1, 8.4.1, 8.4.2, 8.5.2, 8.11.4, 9.4.4, 15.3.2, 15.3.4, 19.1, 19.4, 22.1, 22.3.6, Appendix E; 8.5.1 only with its decision 2.
- Found beside the plans and left as rows of PLAN: G3894 to G3902 and a line in G3412.

## 2026-12-29 — Expected Types and Argument Temporaries closed

Carried out by the owner's direction of 2026-11-15 (O-331) and the orders of 2026-12-26 and 2026-12-28 (DECISIONS Q56), last with Q-1722 (W-712). Checkers who
worked on none of it went through the whole file: 63 items on 2026-12-27 (`artifacts/units/k-owner/w693/et-final.md`), then what was left on dev 726985681
(W-709, `artifacts/units/k-owner/w709/et-last/check.md`) and Q-1722's head (`artifacts/units/k-owner/w712/et/check2.md`: 2,061 programs, none lost beside dev).

- `Changes/2026-11-15 Expected Types and Argument Temporaries.md`: 取り込み済み (closed 2026-12-29), moved from `implementing/` with a status line added. The whole file is now
  frozen. Its §1 and §6 are in SPEC as the entry of 2026-11-15 lists them; what came after that entry:
  - O-1254 (A), the operand of `^` (SPEC 4.6.1, 10.2, 10.5.1, 12.3.1; DECISIONS R7-M720); O-1256 (A), a range with one literal boundary (SPEC 4.6.2, 7.4.4, 10.4, 10.5.1,
    10.8; R7-M727); O-1272 (A), a source at `objref/U` (SPEC 12.3.1, 14.9.2); joins at declared Types, of Places and of borrow values (SPEC 3.4.1, 3.6, 10.2, 10.2.2,
    10.5.1, 14.9.2; R7-M733 to R7-M735, R7-M737); a waiting source where the join binds it (R7-M746); the parts of one place, a selection's sources among
    them (SPEC 4.3.1, 10.2.1, 10.3, 10.5.1, 10.8, 14.9.2; R7-M748).
  - The ranges, fills and depths that the entry of 2026-11-15 calls open are done: PLAN G3385 to G3387 by Q-1602 to Q-1604, G3555 by Q-1673, G954 and G1967 by Q-1684.
  - Changed, each by a named answer of the owner: O-451, O-492, O-679, O-733, O-741 (a), O-948, O-1144 and O-1254 changed sentences of the plan.
- Outside the plan by the Coordinator's decision of 2026-12-29 (the owner's rules of that night), and shown to the owner: whole array and Tuple literals alone at a
  slot whose Type the call infers, `byv([kr, same(1)])` (PLAN G3958).
- Found beside the plan and left as rows of PLAN: G3561, G3583, G3608, G3610, G3618, G3648, G3695, G3910, G3926, G3927, G3952 to G3955, G3961. Closure implies no
  support beyond STATUS.

## 2026-12-29 — Step 1 of the eight plans moved to docs/implementing

The owner's instruction (K's dialog, 2026-12-29, verbatim): 「すぐにproposalsの8計画を始めて下さい。」 (DECISIONS Q82; the four steps are Q57's.)

- Moved from `proposals/`, nothing of them in SPEC yet: `2026-10-17 Unlabeled Exit from Do B.md` (its mapping: its §7), `2026-10-20 As Naming Syntax and Implementation Plan.md` (its §6),
  `2026-11-03 Published Copy Verdicts Plan.md` (no language rule; its §8) and `2026-12-28 At Operations and Implementation Plan.md` (its §3). Only relative link targets changed, in the four and in the files that link to them.
- Their start gates ("after the three plans") and the sessions that they name are older than this order; `implementing/README.md` holds the sessions and units.
- The other four (Named Alias, Accessor Result Contracts, Introduction-Site Requirements, Named Conditions) stay in `proposals/` until their step.

## 2026-12-29 — Unlabeled `exit` from `do` (plan B) in SPEC

Built by Q-1746 (W-720; DECISIONS R7-M782) on the owner's order of the same day (DECISIONS Q82). The plan was checked and closed on the same day (the next entry).

| Plan | SPEC |
| --- | --- |
| §2.1 targets | 14.5.2, the table and the paragraph below it; 14.2.2, the row `if`, `match`, `do` |
| §2.2 a discarded `do` | 14.3, 14.5.2 (the rule and the example); 14.2.2, a single-item body among the Discard Contexts |
| §2.3 results, ownership and cleanup | no sentence of its own: 14.9.1 and 16.1 hold as they stand; 14.5.2 says that a refused transfer supplies no result (DECISIONS BU-101) |
| §2.4 nesting | 14.5.2, the example; 14.1, the example of `exit 100` |
| §2.5 Deferred Blocks | 16.1.1 |
| §5.2 the diagnostic | `DiscardedTransferTarget_Kd`, row 10 of the lints; no sentence of SPEC names it |

## 2026-12-29 — Unlabeled `exit` from `do` (plan B) closed

An agent that wrote nothing of the plan or of Q-1746 went through the whole file on dev 3ea96b570 (`artifacts/units/k-owner/w720/exit-last/check.md`): 62 items, 60 met, no defect found.

- `Changes/2026-10-17 Unlabeled Exit from Do B.md`: 取り込み済み (closed 2026-12-29), moved from `implementing/` with a status line added; the whole file is now frozen. Its rules are in SPEC as the entry above lists them.
- Four wordings of SPEC differ from the plan's §7, clarifications alone: 14.2.2 (a single-item body among the Discard Contexts), 14.3 ("only a named `exit`"), 14.5.2 (a refused transfer
  supplies no result) and 16.1.1 (`exit to`).
- Beyond the plan: PLAN G3894, an `exit` that leaves a verification's message (DECISIONS R7-M782).
- The two items not met hold nothing open: the owner is told of the new name `DiscardedTransferTarget_Kd` with the report on this closure, and GUIDE and SPECJ wait for an explicit order, as the plan's §8 says.

## 2026-12-29 — As Naming in SPEC

Built by Q-1747 (S1 in W-718, S2 to S6 in W-721; DECISIONS R7-M783) on the owner's order of the same day (DECISIONS Q82). A reader who wrote none of it checked every changed sentence
(`artifacts/units/f-repairs/q1747/review-docs.md`). The plan was checked and closed on the same day (the last entry of the day).

| Plan | SPEC |
| --- | --- |
| §2.1, §2.3 `as` between a parameter's Names | 7.2.1 (the clause, its two Names differ, no other use of `as`), 7.2.2 (examples), 7.3.1 (receivers), 7.7.1 (anonymous parameters), 13.8; the examples of 8.13.2, 10.1.1, 15.7 and F.6.3 |
| §2.1, §2.3 `=` in a named alias | 1.2 (row `=`), 18.2.1 (the rule and the examples), F.6.1 with its note; the example of 22.1 |
| §2.2 grammar | F.3.1 (`as`), F.6.1 (`AliasDeclaration`), F.6.2 and F.6.3 (`ParameterName`; `PlainParameter` in the place of `RequirementParameter` and `SpecializationParameter`) |
| §2.4 a Body alone has `=>`; layout | 1.2 (row `=>`), F.10.1 (`Body`), F.4.3 with its two examples |

- LIBRARY and STYLE change by their two arrows each; GUIDE and SPECJ in the same commit, by the owner's answer on the plan's Q3. DIAGNOSTICS has the two syntax forms (§4.4).
- Departed from the plan in one site: its 3.1 made the parameter under a former arrow a recovery (DECISIONS R7-M783 has the reason).
- With the reader's wording, two older sentences of 7.3.1: the receiver is the parameter whose internal Name is `self`, and every function that is no member has none. No rule moves.

## 2026-12-29 — At Operations, AT1: no `replace` in SPEC

Built by Q-1750 (W-721; DECISIONS R7-M784) on the owner's order of the same day (DECISIONS Q82; the owner's O-978 (A)). A reader who wrote none of it checked every changed sentence
(`artifacts/units/q1750/rv1.md`). The plan stays in `implementing/`: 一部取り込み; `exchange` and `swap` become `@` forms with AT2.

| Plan (§3.3, the part of AT1) | SPEC |
| --- | --- |
| The declaration `replace` goes; `P = v` replaces in place | 15.7 (the declarations and the table), 15.7.1 with its example, 22.1 |
| `exchange` and `swap` by their signatures | 15.7 (head, Loans, the bullets), 15.7.3 |
| The rules that named `replace` | 3.5.1, 5.7, 6.3.4 (example), 12.7.1, 15.6.2, 15.6.3 with its example, 15.6.6, 15.6.7 (example), 16.4 |

- LIBRARY 5.1, STATUS and DIAGNOSTICS change with it; `docs/examples/WholeValueReplacement` and Milestone 17 are in the unit. GUIDE and SPECJ wait for the owner's order.

## 2026-12-29 — As Naming closed

An agent that wrote nothing of the plan or of Q-1747 went through the whole file on dev f3e97fbd2 (`artifacts/units/k-owner/w722/asname-last/check.md`): 91 items, 88 met, 3 not applicable, no defect found.

- `Changes/2026-10-20 As Naming Syntax and Implementation Plan.md`: 取り込み済み (closed 2026-12-29), moved from `implementing/` with a status line added; the whole file is now frozen. Its rules are in SPEC as the entry of the same day above lists them.
- After the first reading: six clause rules had no stored test (S2b); they have one now (W-722). The parser benchmarks of §5 ran beside other work and show nothing; the quiet slot of W-721 (warm and cold, all within) stands for them.
- Departure: §3.1's `RecordRecovery` was not built (DECISIONS R7-M783).
- GUIDE and SPECJ have the new forms already.

## 2026-12-29 — G172 Associated Value Inference closed

An agent that built nothing of the plan went through the whole file on dev 924990821 (`artifacts/units/k-owner/w723/g172-last/check.md`), with about 5,400 stored programs: 90 items, 78 met, 10 replaced by a decision, 1 no longer applies, 1 not met whole. No INVALID program was accepted and nothing crashed.

- `Changes/2026-10-20 G172 Associated Value Inference Plan.md`: 取り込み済み (closed 2026-12-29), moved from `implementing/` with its status line changed; the whole file is now frozen. Its units: Q-1611 (W-682), Q-1655 (W-681, W-684), Q-1662 (W-687), Q-1668 (W-688), Q-1670 (W-690, W-693), Q-1694a, b, c (W-697, W-699, W-710), Q-1717 (W-710), Q-1724 (W-715, W-722).
- Not met whole: row 78, a false `IncompatibleContractImplementation_Kd` beside a value at its limit; 15 stored programs of one form, refused either way: PLAN G3554.
- Its cost: small dense rings of definitions take longer since Q-1724: UNSETTLED_CODE UC10.
- What the plan leaves as limits: PLAN G3554, G3934 to G3936, G3938, G3537, G3697, G3725, G3932, G3933, G3968, G3969, G3973, G1392, G1908, G1909, G838, G3781; UNSETTLED_CODE UC10 to UC17.

## 2026-12-30 — Accessor Result Contracts: a Property has no Origin clause, in SPEC

Built by Q-1752 AR1 (W-728; DECISIONS R7-M804) on the owner's answer O-1316 (DECISIONS Q59) and the order of 2026-12-29 (Q82). The plan stays open: 一部取り込み, its §9 and the second table of its §3 integrated and frozen. The accessor
results (§2.1 to §2.3 and the first table of §3) are not in SPEC yet; they come with AR2 to AR4.

| Plan | SPEC |
| --- | --- |
| §9 the owner's decision; §3, second table, first row | 11.6: the words on a computed Property's own clauses go |
| §9; §3, second table, second row | 15.3.3: which declarations hold their clauses below them, and which take none |
| §9; §3, second table, third row | F.7, `ComputedDeclaration` |

The file moved from `proposals/` to `implementing/` with this entry (step 2 of DECISIONS Q57, by the owner's order Q82); only relative link targets and its state line changed.

## 2026-12-30 — Accessor Result Contracts: an accessor writes no result, in SPEC

Built by Q-1752, AR2 to AR4 (W-730; DECISIONS R7-M814) on the owner's orders (DECISIONS Q57, Q82). A reader who wrote none of it checked every changed sentence (`artifacts/units/q1752/spec-rv.md`). The plan stays 一部取り込み until AR5, its §2, §3 and §9 integrated and frozen.

| Plan | SPEC |
| --- | --- |
| §2.1 rule 1, no result is written | 11.3, first sentence; 11.3.1 (`get(self: ref{static}/Self)`) |
| §2.1 rules 2 and 3, what the results are | 3.4; 11.1, the table; 11.3, first sentence; 11.4, the header Type; 11.9, `has get` and `has set` |
| §2.1 rule 4, nothing is inferred from a body | no sentence of its own: 11.3 states the result, and 7.1 speaks of named functions |
| §2.1 rule 5, inputs stay written | 11.3, second sentence; 11.6, a stored setter's `value` and the inputs of the others |
| §2.1 rule 6, bodies are unchanged | no change: 11.3, 14.2, 14.9 |
| §3, how an omitted Origin is completed | 11.4; 15.4.2, two rows |
| §2.2 grammar | F.7 (`GetterSignature`, `SetterSignature`); F.4.3 |
| §3, the examples | 6.5.1, 7.7.2, 9.4.6, 11.1, 11.2.2, 11.3, 11.3.1, 11.3.3, 11.4, 11.9, 13.7.1, F.7 |

- Four sentences are worded otherwise than in the plan's §3, clarifications alone: 11.3, 11.9 and the two rows of 15.4.2. The clauses below a Property (§3, second table; §9) came with AR1.
- DIAGNOSTICS has the record of a former arrow (§4.3); STATUS loses the known limit of PLAN G1916. GUIDE, SETTLED and SPECJ wait for the owner's word (§8).

## 2026-12-30 — Accessor Result Contracts closed

An agent that built nothing of the plan went through the whole file on dev 191dab428 (`artifacts/units/k-owner/plan-check/accessor.md`), with 25 programs of its own: 45 items, 33 met, 5 settled otherwise by a decision, 7 missing. Q-1790 (W-733) and the documents of W-731 to W-734 did what was missing, but for the two points below.

- `Changes/2026-10-20 Accessor Result Contracts and Implementation Plan.md`: 取り込み済み (closed 2026-12-30), moved from `implementing/` with its status line changed; the whole file is now frozen. Its rules are in SPEC as the two entries of the same day above list them. Its units: Q-1752 AR1 (W-728), AR2 to AR4 (W-730), Q-1790 (W-733; PLAN G3909).
- GUIDE and SETTLED show the new form (DECISIONS Q113). SPECJ still shows the old one; it waits for the owner's order.
- Left, older than the plan, no harm: PLAN G4049 (a getter's clause is judged more strictly than a method's), G3908 and G1354; UNSETTLED_CODE UC85.

## 2026-12-30 — At Operations: SPEC names the `@` forms alone

Laid with Q-1802, AT3 (W-735), for the forms that Q-1751, AT2, built (W-731; DECISIONS R7-M820, R7-M821), on the owner's orders (DECISIONS Q53, Q82). A reader who wrote none of it checked every changed sentence (`artifacts/units/at3/spec-rv.md`). The plan stays 一部取り込み until AT5; its §2 and §3 are integrated and frozen.

| Plan | SPEC |
| --- | --- |
| §2.1, §2.2 rule 1, §3.1, §3.4: the forms, the words and their extent | 13.5, 13.5.1 to 13.5.3, 13.5.7; F.3.2, F.9.2, F.9.4 |
| §2.2 rules 2, 6, 7, §3.2: `@clone`, `@downgrade`, `@upgrade`, `Weak<s/T>.cyclic(build)` | 13.6.2, 13.6.3; 3.2.2, 3.5.2 |
| §2.2 rules 3 to 6, §3.3: `P@exchange(v)`, `P@swap(q)` | 15.7, 15.7.1 to 15.7.3; 15.6.7 |
| §2.2 rule 8: the group goes | 22.1 |
| §3.5, single sentences and examples | 1.2, 3.4.3, 3.5, 4.7.4, 4.8.5, 5.7, 6.3.4, 8.7.3, 8.11.2, 10.2, 12.2, 12.7.1, 15.1.3, 15.1.5, 15.2.3, 15.2.4, 15.6.3, 16.3.1, 16.4, 17.4.1, 22.5.2 |

- Two rows of §3.5 have no sentence left: 3.5.1 (no borrow destroys in place since AT1, DECISIONS R7-M784) and 15.5 (its rule went with DECISIONS Q88).
- Worded otherwise than in the plan's §3, clarifications alone: 13.5.7 (allocation of an object or by `@downgrade`), 13.6.2 (a pair layer is not followed), 15.7 (the Place of an owning raw layer needs an unsafe context; `T` with its Origins).

## 2026-12-30 — At Operations closed

An agent that built nothing of the plan went through §2, §3, §7 and §8 row by row (`artifacts/units/at5/check.md`), with 16 programs of its own. No sentence of SPEC is missing and no verdict or output was wrong; four test rows were missing (added since: 85ce2fcbd2).

- `Changes/2026-12-28 At Operations and Implementation Plan.md`: 取り込み済み (closed 2026-12-30), moved from `implementing/` with a status line added; the whole file is now frozen. Its rules are in SPEC as the entries of 2026-12-29 (AT1) and 2026-12-30 above list them. Its units: Q-1750 AT1 (W-721; DECISIONS R7-M784; PLAN G2609, G1710), Q-1751 AT2 (W-731; R7-M820, R7-M821), Q-1802 AT3 (W-735), Q-1803 AT4 (W-739; R7-M828), Q-1829 AT5, its closing check and four test rows (W-741).
- Otherwise than the plan: AT2, AT3 and AT4 landed in three windows, not in one. Milestones 39 and 41 have no native run, for a limit refuses them. The MIR of a call of `replace` beside its assignment was not compared; natives stand for it.
- Left: the operations over a `Weak` and `cyclic` are `Unsupported_Kd` until PLAN P41; G4005, G4050 and a sentence of G907. SETTLED, GUIDE and SPECJ wait for the owner's order.

## 2026-12-31 — Published Copy Verdicts closed

An agent that did not work on the plan checked it on dev 191dab428 (`artifacts/units/k-owner/plan-check/copy.md`), with 20 programs of its own: 71 items, 48 done, 19 settled otherwise by a decision, 4 missing, no defect. The four are done since: two test rows of a composed Copy premise through a projection (Q-1785, W-732); the old/new compile check of U4 (113,033 programs, 0 moved); the time warm after an edit of U1 and U2 (nothing above 3 %; U2's MIR allocates 13.0 % more over 51 programs, which the policy of memory for speed allows; `artifacts/units/q1748/edit/time/result.txt`); the count for Milestone26 (`artifacts/units/q1748/`).

- `Changes/2026-11-03 Published Copy Verdicts Plan.md`: 取り込み済み (closed 2026-12-31), moved from `implementing/` with its status line changed; the whole file is now frozen. It maps to no SPEC or IMPL section. Its units: U0 (evidence, no landing), U1 Q-1748 (W-725; DECISIONS R7-M793), U2 Q-1748 (W-729; R7-M802), U3 Q-1749 (W-720), U4 Q-1748 (W-719). PLAN G406 and G2181 are closed.
- Otherwise than the plan: U2 is built without the plan's step and rows of published answers (R7-M802 gives the reason).
- What the plan foresaw as left of G2181 (PLAN G4029) is closed since by Q-1795 (W-737).

## 2026-12-31 — Named Alias closed

An agent that did not work on the plan checked it on dev 3f3115072 (`artifacts/units/k-owner/plan-check/named-alias.md`): 103 items, 79 done, 15 settled otherwise by a decision, 9 missing, which were four things, and one defect without harm (PLAN G4170). All are done since: Q-1863 (W-765) gives Hover an alias's completed target, the extension's grammar test its two rows and the warm Bind over aliases of Types a test that it allocates nothing; G4170 is closed by Q-1794 (W-763).

- `Changes/2026-10-16 Named Alias Declarations.md`: 取り込み済み (closed 2026-12-31), moved from `implementing/` with a status line added; the whole file is now frozen. Its rules are in SPEC, the declaration in 18.2.1. Its units: landing A Q-1787 (W-748; DECISIONS R7-M818), landing B Q-1788 (W-754; R7-M819), Q-1863 (W-765).
- Otherwise than the plan: DECISIONS Q107 to Q109 depart from its 2.7; the form with Origin clauses of its 2.1 went with Origin Brace Notation (W-700).

## 2027-01-01 — G170 Premise Dependencies and Inference closed

An agent that did not work on the plan checked it on dev de6a395c6 (`artifacts/units/k-owner/plan-check/g170.md`), with 35 programs of its own and 20 stored ones: 113 items, 78 done (9 of them with a part still open), 25 settled otherwise by a decision or by SPEC (D6 a has no entry), 10 open, which were seven things, and no harm. Done since: the two false sentences of STATUS and COMPILER_ARCHITECTURE and the items of DECISIONS R7-M852 (Q-1762, W-764); the test row one premise past the limit, the numbers of today's premise supply in `src/Benchmark/Premises.md` and PLAN G3285 (Q-1890, W-767); the amendments of BU-59 and R7-M100. The last run of Front (the leak generator, natives, Debug and the rewriting check, the programs beside dev d3ca78470f): `<n>`.

- `Changes/2026-10-20 G170 Premise Dependencies and Inference PlanB.md`: 取り込み済み (closed 2027-01-01), moved from `implementing/` with its status line changed; the whole file is now frozen. Its units: Q-1476 (W-685), Q-1612 with Q-1637 (W-672), Q-1609 and Q-1613 (W-678), Q-1655 (W-681), Q-1759 and Q-1765 (W-725, W-726), Q-1761 and Q-1767 (W-727), Q-1760 and Q-1766 (W-728), Q-1482 and Q-1768 (W-730), Q-1796 (W-739), Q-1774, Q-1777, Q-1780 and Q-1666 (W-751), Q-1762 (W-764), Q-1890 (W-767).
- Otherwise than the plan: the owner's design of 2026-12-29 (DECISIONS Q95) replaced its sections 4 and 6 in part (R7-M849, R7-M852; Q70, Q98, Q104).
- Left: PLAN G3913 and G4041, which the check counts as not done, and G776, G3284, G3899 and G4071.

## 2027-01-01 — Named Conditions closed

An agent that did not work on the plan checked it on dev fd02acf8b (`artifacts/units/k-owner/plan-check/named-conditions.md`), with 60 programs of its own: 103 items, 76 done, 13 settled otherwise by a decision, 14 missing, and no harm. All of the 14 are done since but one that needs no run of its own: U8 (the script of milestone 39, the native run of inherited Fields, nine test rows, the text at `as n: i32`) and this unit's documents; the measurement of W-764 is its timing slot, within.

- `Changes/2026-12-26 Named Conditions and Implementation Plan.md`: 取り込み済み (closed 2027-01-01), moved from `implementing/` with a status line added; the whole file is now frozen. Its units: Q-1800 (the map), U1 Q-1804 (W-737), U4a Q-1805 (W-746), U2 to U5 with SPEC (W-764; DECISIONS R7-M861, R7-M872 to R7-M876), U8 (W-776).
- Otherwise than the plan: DECISIONS Q116 departs from its `CastTarget`; `ObjectUpcastResult` was split with U4.

## 2027-01-02 — Origin Headers and Introduction-Site Requirements closed

An agent that worked on neither plan checked both on dev 770ac5423 (`artifacts/units/f-repairs/plans-check.md`), with 198 programs: 376 items, 356 done, 19 settled otherwise by a decision, 1 left, a row of PLAN that had to close (G4197, closed in the window of this entry). No harm and no defect. The owner was told on the same day.

- `Changes/2026-12-31 Origin Headers and Input Names.md`: 取り込み済み (closed 2027-01-02), moved from `implementing/` with a status line added; the whole file is now frozen. Ordered by DECISIONS Q152. Its units: HO-A Q-1873 (W-766; BU-317), Q136 at functions Q-1848 (W-772; R7-M890), HO-B Q-1879 (W-771), HO-C Q-1880 (W-772) and Q-1978 (W-789, all tests in one go by Q191), HO-E Q-1882 (W-775; R7-M899), HO-D Q-1881 (W-793; R7-M948), HO-F the check, with Q-2010 (W-793).
- `Changes/2026-10-21 Introduction-Site Requirements and Implementation Plan.md`: 取り込み済み (closed 2027-01-02), moved from `proposals/` with its status line changed; the whole file is now frozen. Ordered by DECISIONS Q133; the last of the eight plans of Q82. Its units: landing 1 Q-1960 (W-782; R7-M920), the short names of a list Q-1925 (W-784), the clauses of the tests Q-1978 (W-789), landing 2 Q-2003 (W-792; R7-M947), Q-2010 (W-793).
- Otherwise than the plans: the 19 items name their decisions in the check (Q133 with the owner's answers O-1390 to O-1394, Q152, Q163, Q188, Q191, Q192, R7-M920, R7-M926, R7-M947, BU-316).
- Beside them: a header in a condition, `{_}` and `{origin x}`, comes by DECISIONS Q192 and Q197 (Q-2011).

## 2027-01-02 — Function Types That Keep a Borrow closed to Obsolete

The owner's instruction (the dialog of the session Lifetime, 2027-01-02, verbatim): 「「借用つき型消去」は見送りにしましょう。今回の検討を文書にして、docs\archive\Obsolete に保存してください。」

- `Obsolete/2027-01-02 Function Types That Keep a Borrow.md`: 完了, not adopted; written for this entry, and frozen. The study of an Origin for the environment of a common Function Type, `(() -> i32){x}`: where it helps, the ways that do the work today, each run, the cost and when to take it up again. It was never a proposal in `docs/proposals`, a PLAN row or a unit, and nothing of it was taken into SPEC, IMPL or the compiler.

## 2027-01-02 — A study of Codegen Units and ThinLTO in archive/Pending

The owner, 2027-01-02: 「Codegen UnitsとThinLTOについて 今回の検討結果、将来の見通しを、Studyとして保存してください。」

- `Pending/2027-01-02 Codegen Units and ThinLTO (Study).md`: a study that the owner asked for, neither adopted nor rejected. Nothing is built from it until the
  owner says so.
