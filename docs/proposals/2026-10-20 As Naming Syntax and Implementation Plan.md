# As Naming Syntax and Implementation Plan

Specification change and implementation plan — 2026-10-20; revised 2026-12-26 (§8). Baseline: dev `9aecf1dfde`.

## 1. Authority, scope and start gate

- **Decision.** The owner adopts `external as internal` for parameter names and, on 2026-12-26, `alias Name = Target`
  for named aliases in place of the earlier `alias Name as Target`. For the changes stated here, this plan takes
  precedence over [SPEC](../../docs/SPEC.md) and its referenced documents; existing specifications govern everything
  else. Two rules still need the owner's approval (§7): a parameter clause must rename (§2.3), and the former spelling
  has a defined recovery (§2.4). This text changes no specification or source and claims no support.
- **Start gate.** R9 is complete ([stage ledger](../../docs/dev/COMPILER_ARCHITECTURE.md#stage-ledger)), so no compiler
  stage blocks this plan. Implementation starts when the owner moves the plan to `docs/implementing` with the answers of
  §7 and the instruction to change SPEC (DECISIONS Q42); at most four plans stand there at once
  ([rules](../implementing/README.md)).
- **Order.** This plan lands before the [Named Alias Declarations plan](2026-10-16%20Named%20Alias%20Declarations.md),
  which uses the new separator and changes the meaning of a named alias. Until that plan lands, `alias Name = Target`
  has exactly today's meaning: a document-local name for a group or a Kotonoha.

## 2. Language changes

### 2.1. Forms

| Existing form | Replacement | Meaning (unchanged) |
| --- | --- | --- |
| `external => internal: T` | `external as internal: T` | Callers write `external`; the declaration binds `internal`. |
| `alias Name => Target` | `alias Name = Target` | Introduces `Name` for `Target`. |
| `name: T`, `alias Path` | Unchanged | One name for both roles; an opening alias. |

The two forms are different operations and have different separators:

- **`as` gives a second name.** As in the imports of Python, Rust and TypeScript, `X as Y` makes `Y` the local name of
  `X`: `by as factor` is `by` outside and `factor` inside.
- **`=` defines a name.** As in `let x = 1`, the new name stands on the left and what it stands for on the right.

```kimi
alias Output = Kimi.Console
func scaled(value: i32 ! by as factor: i32 = 2) -> i32 => value * factor
```

### 2.2. Grammar

All referenced productions and context restrictions remain.

```ebnf
ParameterName    := Name ("as" Name)?
PlainParameter   := ParameterName ":" Type | ReceiverShorthand   // RequirementParameter and SpecializationParameter
AliasDeclaration := "alias" (Name "=")? ContainerReference OriginClauses?
```

RequirementParameter and SpecializationParameter are already equal; intake merges them as `PlainParameter`, a change
independent of the separators. The Named Alias plan later replaces `AliasDeclaration`.

### 2.3. Rules

- **`as`.** It stays a reserved word ([F.3.1](../../docs/spec/appendices/F-syntax-summary.md#f31-reserved-words)) with
  one use, the parameter clause: never an alias separator, a cast, or an expression, Pattern, Type or continuation
  operator. Recognition uses tokens alone; `aspect` is an ordinary Name.
- **`=` in an alias.** It is part of the declaration, never an assignment or an initialization, and its right side is a
  reference, not an expression. After `alias`, a Name followed by `=` makes a named alias; anything else is an opening
  target. A qualified left side, as in `alias A.B = Kimi.Console`, is an error.
- **A parameter clause renames.** Its two Names differ: `x as x` is an error; write `x`. A clause is then written
  exactly when the names differ, so the existing two-name representation is exact, and parsing, writing and parsing
  again gives the same structure. The rule is the parameter's only: `alias G = G` keeps its meaning under the alias
  contract.
- **Receivers.** [§7.3.1](../../docs/spec/07-functions-and-callable-values.md#731-instance-functions-and-receiver-types)
  forbids renaming the receiver. `this as self` stays that error, and `self as self` becomes one by the rule above.
- **Anonymous parameters.** F.9's `AnonymousParameter` admits no clause, and none is accepted: `x as y` and `x as x` are
  each one error, that of the anonymous parameter (`FunctionExpressionParameter`).
- **Contexts.** Named functions (overrides included), constructors, Contract function requirements, foreign declarations
  and explicit specialization headers, wherever their grammar admits `ParameterName`. Function Types and calls through
  function values gain no names or defaults.
- **Unchanged.** The `!` boundary, external-name uniqueness, internal-name scope, the task slot, argument order, `K`,
  defaults evaluated in the declaration's internal names, and the restrictions on specializations, requirements and
  foreign declarations. Renaming works on either side of `!` and alone requires no label. Alias legality, identity,
  access, placement, resolution and Origins follow the alias contract in force.
- **Errors.** A missing Name, a chained `as` or a forbidden clause is a located Language syntax error.

```kimi
func flexible(by as factor: i32) -> i32 => factor
func options(! count as n: i32 = 2, limit: i32 = n) -> i32 => limit
func same(x as x: i32) -> i32 => x       // Error: the clause does not rename; write x: i32.

scaled(3, by: 4)                         // Valid: 12.
scaled(3)                                // Valid: the default is 2.
scaled(3, 4)                             // Error: by requires its name.
scaled(3, factor: 4)                     // Error: factor is the internal name.
flexible(4)                              // Valid: renaming alone requires no label.
let twice = func (x as y: i32) => y * 2  // Error: an anonymous parameter has no clause.

struct Meter
    var measured: i32 = 0
    func read(self) -> i32 => self.measured
    // func peek(this as self: ref/Self) -> i32 => 0   // Error: the receiver cannot be renamed.
```

```kimi
alias Output = ::Kimi.Console            // Output names the group; Console is not introduced.
alias Kimi as K                          // Error: an alias takes no `as`; write alias K = Kimi.
```

### 2.4. Layout and the former spelling

- **Layout.** Neither separator adds a layout, continuation or Body rule. Inside parameter parentheses, breaks around
  `as` follow the delimiter rule. Outside delimiters a trailing `=` continues nothing
  ([F.4.3](../../docs/spec/appendices/F-syntax-summary.md#f43-delimiters-and-continuation)), so an alias's Name, `=` and
  the start of its target share one line.

  ```kimi
  func identity(
      value as
      item: i32
  ) -> i32 => item          // Valid: inside the parameter delimiter.
  ```

  ```kimi
  alias Output =
      Kimi.Console          // Error: the line end does not continue the alias.
  ```

- **Body-only `=>`.** A valid `=>` then only introduces a single-item Body, with its existing rules. No flag,
  version-selected parser or retry accepts the naming arrow.
- **Former spelling.** After a parameter's external Name or a named alias's Name, `=>` is never valid. The parser
  reports the arrow once as a misplaced token and reads the clause as written. The form is never accepted.
  - *Both parts present.* The alias or parameter is declared under its Name, so its uses report nothing for the arrow.
    The same-name, anonymous and receiver rules add no second report for the clause. The target of an alias is judged as
    ever: `alias N => i32` also reports that `i32` is no target, an independent failure.
  - *A part missing.* The missing target or Name has its own record, and the item is left out as today, so its uses can
    report as they do today.
- **Repair.** The report offers a `Repair.ReplaceToken` candidate only where the repaired clause is valid syntax:
  - `=` where the alias's Name, the arrow and the start of the target share one line;
  - `as` for a parameter of a named list whose two Names and arrow share one line, whose Names differ and whose internal
    Name is not `self`.

  Otherwise (`x => x`, an anonymous clause, a possible receiver, a missing part, an arrow that starts or ends a
  line) it offers none.
- **Wrong separator.** `as` in an alias and `=` between parameter Names get the ordinary syntax error at that token,
  with no candidate: `alias Kimi as K` follows the import order, so replacing its token would name `Kimi`, not `K`.
- The recovery is permanent, like `from`, unless the owner decides otherwise.

## 3. Implementation design

### 3.1. Cause and sites

Required meaning: each clause has its own separator, and `=>` only introduces a Body → the shared arrow makes the
tokenizer search back for `alias` when a line ends with `=>` → the parameter and alias parsers own their clauses, and
the tokenizer keeps only Body layout → the back-scan becomes unnecessary. Separately, once `as` has a declaration
meaning, the dormant expression-`as` rows contradict F.3.1. Binding's names, targets and representation do not change.

Paths are relative to `src/Kimi/`, except the editor row.

| Area | Site | Work |
| --- | --- | --- |
| Parameter clause | `Compiler/Parsing/Parser.Functions.cs`: `TryParseParameter` | Consume `TokenKind.As`; the same-name check; the former-spelling report, which records the parameter as a recovery (`RecordRecovery`) so that `ValidateReceiverParameters` (`Parser.Syntax.cs`) adds no second record. Receiver-shorthand, anonymous and duplicate-name checks keep their owners. |
| Alias clause | `Compiler/Parsing/Koto/Declarations/DeclarationContainers/GroupKoto.cs`: `ParseRootItem` | Two-token lookahead on `TokenKind.Equals`; the former-spelling report, made after the target is read (its candidate depends on it) and after the target's own failure key is taken. The alias is no recovery: that would hide the independent record of an invalid target. |
| Writers | `FunctionKoto`'s parameter writer, `AliasKoto.WriteTo` | Write ` as ` and ` = `. Hover and documentation headers use these writers: verify only. |
| Layout | `Compiler/Lexing/Tokenizer.cs`: `PreviousLineStartsBody` | Delete the backward `TokenKind.Alias` search; keep the header and delimiter scan. A trailing `=` starts no Body there already. The rule that lets a line start with `=>` one level deeper stays: a Body arrow there has its own error. |
| Token | `TokenKind.As` and its `TokenHelper` row | Reuse; no new token kind. |
| Dead expression `as` | `KotoKind.As`, its `KotoHelper.Operators` row, `BinaryKoto`'s text row, the `As` test in `Binding.Operators.cs` | No parser path produces it (`1 as i64` stops at `as`). Delete the four; keep the token. |
| Diagnostics | `Compiler/Parsing/SyntaxForm.cs`, `Diagnostics/DiagnosticRequirement.tinyhand` | Two rows: misplaced naming arrow, non-renaming clause (names fixed in S0), each with a case in `tests/diagnostics/syntax.json`. No new DiagnosticCode or repair kind. The same-name error offers no repair: the closed repair kinds have no deletion. |
| Unchanged | `Parser.Origins.cs`: `ParseOriginBraces`; every Body consumer | Their `=>` recovers a rejected Origin form or introduces a Body; never a naming clause. |
| Editor | `src/kimi-ext/syntaxes/kimi.tmLanguage.json` | Alias lookahead `(?=\s*=(?!>))`; `as` leaves the expression-operator group for a naming keyword scope ([extension AGENTS](../../src/kimi-ext/AGENTS.md)). |

Observed on the baseline with `kimi check` (each program re-run in S0):

| Program | Baseline | Required after the cutover |
| --- | --- | --- |
| `alias O = Kimi.Console` | Read as the opening target `O`, then an error at `=` | Accepted |
| `alias A = i32` | The same two records | One `InvalidTypeFormation_Kd`, as `alias A => i32` has today |
| `func f(x => x: i32)`, `self => self` | Accepted | Error: the arrow; `x as x` and `self as self` are the same-name error |
| `func (x => x) => x` | Accepted, though F.9 does not admit it (no PLAN row) | Error |
| `alias O =>` with an indented target, then a use of `O` | `Missing Type` and the use | The arrow as well, no candidate |
| `alias O`, then `=> Kimi.Console` on an indented line | Accepted | The arrow, no candidate |
| `value`, then `=> item: i32` on a deeper line in a parameter list | Accepted | The arrow, no candidate |
| `alias N => i32` | `InvalidTypeFormation_Kd` | The arrow and `InvalidTypeFormation_Kd` |

### 3.2. Design and alternatives

Selected: change the token in the two existing owners, keep the two-name and alias-target representations, add the
same-name rule and the recovery through the existing `TokenReader.Unexpected` and `ReplaceToken`, and delete the
back-scan and the dead rows. No new AST kind, HIR or MIR operation, parameter mode, side table, flag or Binding
responsibility. The two `SyntaxForm` rows are recorded in [DECISIONS](../../docs/dev/DECISIONS.md) when they land.

| Alternative | Decision |
| --- | --- |
| `alias Target as Name` | Rejected: `as` would introduce its right side in both forms, but the name would end the declaration, after a long target, while every other declaration is name-first; and `alias Kimi.Console` and `alias Kimi.Console as Output`, which open and do not open the members, would look like one form with an option. |
| `alias Name as Target` (the earlier text) | Rejected by the owner: `as` introduces its right side in a parameter and its left side in an alias. |
| `internal as external` for parameters | Rejected: it reverses the import reading of `as` and puts the callers' name second. |
| `external internal: T` without a separator | Rejected: a forgotten comma (`a b: i32`) would silently rename. |
| A shared naming-clause node or parser, or a layout record classifying each arrow | Rejected: the clauses have different contracts; the tokens separate them. |
| Accept the former spelling as well | Rejected: two canonical forms, and the layout ambiguity stays. |
| Accept `x as x` | Rejected: two spellings of one meaning and a writer that changes source. |
| Generic syntax errors for the former arrow | Rejected: the skipped parameter or alias makes every use of its names fail again. |

### 3.3. Size and speed

- **Deleted:** the alias back-scan and the four dead expression rows.
- **Added:** one name comparison, one former-spelling report in each owner and two `SyntaxForm` rows.
- **Effect:** no extra syntax storage, allocation or runtime work. The removed scan is bounded and rare, so no
  measurable speed change is expected or claimed. The net size is recorded by area (DECISIONS Q5).

## 4. Implementation units

The Front (Parsing) plans every unit except S6 (the Coordinator); the Back consents to and reviews
S2a's library hunks. Each phase of a unit is sized to at most one hour of
working time ([limit](../../docs/dev/WORKFLOW.md#working-time-limit)); long checks do not count. Minutes are planning
estimates. "D" is design, "I" implementation.

| Unit | Work | Files | Done when | D / I | After |
| --- | --- | --- | --- | ---: | --- |
| S0 — Baseline | Re-run §3.1's table; list every parameter clause and named alias by syntax span with a disposable probe outside the tree; census of `KotoKind.As` and of numeric or serialized uses of `KotoKind`; fix the two `SyntaxForm` names; label §5's programs from SPEC and this plan before reading output. | None in the tree | The span manifest and the labelled programs are stored; the design is accepted. | 45 / – | Start gate |
| S1 — Dead rows | Delete the four expression-`as` rows. Behavior-preserving. | `KotoKind`, `KotoHelper.Operators.cs`, `BinaryKoto.cs`, `Binding.Operators.cs` | No producer or reader is left; the behavior-preserving comparisons report no difference. | – / 20 | S0 |
| S2a — Parameter clause | `as`, the writer, and the library's three clauses (`Intrinsics.kimi`, `Slice.kimi`), so that every program can still compile. | `Parser.Functions.cs`, `FunctionKoto.cs`, `src/Kimi/Library` | New rows in `ParameterNameDefaultTest` fail before and pass after; `KimiLibraryShapeTest` passes. | – / 35 | S0 |
| S2b — Parameter errors | The same-name rule, the former-spelling report and candidate, both `SyntaxForm` rows and phrases. | `Parser.Functions.cs`, `Parser.Syntax.cs`, `SyntaxForm.cs`, `DiagnosticRequirement.tinyhand`, `syntax.json` | §3.1's and §5's parameter rows pass in `ParameterSyntaxDiagnosticTest` and `syntax.json`. | – / 45 | S2a |
| S3 — Parameter inputs | Migrate the parameter clauses of the test sources and of `docs/examples` from the manifest. | About 24 files | Every edit is in the manifest; the migrated classes pass with no expectation changed but syntax ones. | – / 45 | S2b |
| S4a — Alias clause | `=`, the former-spelling report and candidate, the writer, deletion of the tokenizer back-scan; the rows of `NamedAliasTest`. | `GroupKoto.cs`, `AliasKoto.cs`, `Tokenizer.cs` | `NamedAliasTest` and the layout classes pass; `alias A = i32` has one record. | – / 50 | S2b |
| S4b — Alias inputs | Migrate the other alias inputs of the tests and `docs/examples` from the manifest. | About 27 files | Every edit is in the manifest; the migrated classes pass with no expectation changed but syntax ones. | – / 40 | S4a |
| S5 — Editor | The two grammar changes and their unit tests. | `src/kimi-ext` | The extension's workflow checks pass; `as` keeps a keyword scope, as the F.3.1 test requires. | – / 25 | S0 |
| S6 — Documents | §6's SPEC intake with an independent review; LIBRARY, STYLE and, if instructed, GUIDE and SPECJ. Prepared beside S2–S5, landed with them. | `docs/**` | Every rule and example of §2 has its SPEC place; no active document keeps a naming arrow outside history. | 30 / 45 | §7's answers |
| S7 — Completion | §5's evidence, the final reading of every item by a session that built none of them, net sizes, STATUS and CODEMAP facts that changed. | – | §5 is complete; the Coordinator reports to the owner. | – / 40 | Landing |

- **Landing.** S1 may land alone. S2–S6 are commits of one branch and land together, since dev must never hold two
  spellings or a SPEC whose examples the compiler rejects (the SPEC chapters are test inputs). S5 may run in parallel.
- **Between commits.** After S2a and S4a the inputs not yet migrated fail; the failures must equal the manifest's rows,
  no more. S2a, S2b and S3 are verified and pushed together, and so are S4a and S4b. The diagnostic snapshot reads
  SPEC's examples, so it is judged after S6.
- **Review.** S0's design was reviewed with this plan; the rebased difference needs one review. S2a–S5 take one
  implementation review of the joint difference (DECISIONS Q33). A departure from §3.2 takes the full Major flow.
- **Shared files.** The [Introduction-Site Requirements
  plan](2026-10-21%20Introduction-Site%20Requirements%20and%20Implementation%20Plan.md) also changes the parser.
  Whichever starts first records the hold that its §4 describes.
- **Migration by span.** Edit the manifest's spans, never every textual `=>`. A census at the baseline finds about 105
  lines with a named alias in 30 files and 55 lines with a parameter clause in 31 files, SPEC, guides, library, tests
  and examples together; S0's manifest replaces these counts and flags each arrow that starts or ends a line. Body
  arrows, strings of other languages, comments and frozen documents stay. Negative cases of the old spelling become
  former-spelling tests; a row keyed by source text is renamed one-to-one.
- **Positions.** ` => ` → ` as ` keeps every position. ` => ` → ` = ` moves the rest of the alias's line one column
  left and every later offset by one; line and column of later lines do not move.

## 5. Verification

This revision is documentation only: diff, reference and independent review. The implementation uses the existing owning
tests at the lowest public layer.

| Rule or risk | Required evidence |
| --- | --- |
| Naming | Both sides of `!`; defaults present and absent; duplicate external and internal names; ordinary, constructor, override, requirement, foreign and specialization contexts; inherited `K`. |
| Clause rules | `x as x` in every parameter context; receivers (`this as self`, `self as self`, shorthand `self`); anonymous clauses, `func (x => x)` included; missing or chained `as`; `aspect`; no expression `as`. |
| Alias clause | `alias G = G`; `::` targets; a qualified left side; `alias Kimi as K` and a parameter `a = b: i32` rejected without a candidate; an alias with Origin clauses. |
| Former spelling | One record for the arrow at both positions, and none for uses or the next item where both parts are present and the target is valid; an invalid or missing part keeps its own records; an arrow that starts a line; every candidate's repaired source is accepted by the parser; no candidate for §2.4's other cases; a line-ending `=>` after the back-scan's removal. |
| Layout | Single-line and multiline lists; breaks around `as`; a trailing `=`; comments, CRLF and LF; nested default bodies; the existing Body-arrow, Origin-recovery and indentation regressions. |
| Source and services | Parse, write and parse gives the same structure; Hover shows the new spelling; published spans of both parameter names and the alias target; a repair names its snapshot and is rechecked after application. |
| Preserved semantics | The migrated inputs give equal IR and MIR dumps. Diagnostics are equal in code, line and evidence, and in column except on a migrated alias's own line, where columns after the arrow are one less; the former-spelling cases are the only other difference. |

- **Suites.** `ParameterNameDefaultTest`, `ParameterSyntaxDiagnosticTest`, `NamedArgumentBoundaryTest`,
  `NamedAliasTest`, `ModuleBindingTest`, `SyntaxDiagnosticTest`, `HeaderDelimiterContinuationTest`,
  `LayoutRecoveryTest`, `LexicalLayoutRecoveryTest`, `ParserRegressionTest`, `ParserOptimizationTest`,
  `HoverSyntaxTest`, `HoverRenderingTest` and `KimiLibraryShapeTest`.
- **Performance.** `ParseBenchmark`, `FrontEndBenchmark` and `TokenReaderBenchmark` alternate baseline and candidate
  under fixed conditions; the `Purpose=Allocation` regressions are unchanged. No new benchmark or relaxed baseline.
- **Completion.** The window's Session ([VERIFICATION](../../docs/dev/VERIFICATION.md)) with the native fixtures of the
  migrated sources; NativeAOT only on explicit instruction. `docs/proposals` and `docs/implementing` are outside the
  Verify manifest, so S0 and S7 record this file's Git blob.

## 6. Integration map

Formal intake, when explicitly instructed, updates the authoritative definitions together.

| Proposal scope | Specification targets |
| --- | --- |
| `as` | F.3.1 (`as` moves to "Bindings and functions"; the "Reserved for future use" row goes); F.6.1–F.6.3 (`ParameterName`, `PlainParameter`); §7.2.1 (the reading of §2.1 and the same-name rule), §7.2.2's example, §7.3.1, §7.7.1, §8.13.2; §13.8, whose list of absent operators ends with "`as` is reserved"; the examples of §10.1.1, §15.7 and F.6.3. |
| `=` in an alias | §1.2's notation table (the `=` row gains a named alias's target, the `=>` row keeps only the Body); F.6.1 (`AliasDeclaration` and its note); §18.2.1's table, rules and examples, whose last line `alias Number = i32` loses its "no Type-alias syntax" reason and merges with the Core case; §22.1's example. |
| Body-only `=>` | F.4 and F.10's Body production; §2.1's examples. |
| Diagnostics and services | The two syntax rows and the recovery in [DIAGNOSTICS](../../docs/dev/DIAGNOSTICS.md); no schema or capability change. |

- **With the cutover:** [LIBRARY](../../docs/LIBRARY.md)'s two declarations; [STYLE](../../docs/STYLE.md)'s `[Advice]`
  on `external => internal` under its explicit revision scope.
- **Explicit only:** [GUIDE](../../docs/GUIDE.md) and [SPECJ](../../docs/SPECJ.md) keep the old spelling until an
  instructed update. They would then teach a rejected form, so the start instruction should include them.

## 7. Owner questions

Each answer is needed before the start; the recommendation is (A).

**Q1 — May a parameter clause repeat its name (§2.3)?**

```kimi
func f(x as x: i32) -> i32 => x
let g: (i32) -> i32 = func (x as x) => x
```

- (A) Both are errors. One spelling, and the writer keeps every source.
- (B) `f` is accepted as `x: i32`, `g` is rejected. The writer drops the clause unless the tree stores that it was
  written.

**Q2 — Does the former arrow keep a recovery (§2.4)?**

```kimi
alias O => Kimi.Console
O.writeLine("x")
```

- (A) One error, at the arrow, with the repair `=`.
- (B) Ordinary syntax errors and no repair: one at the arrow and, as `alias O = …` shows on today's compiler, an
  unresolved `O` as well. A parameter `by => factor` likewise loses `factor`, and each use of it in the body is an
  error. Less code.

**Q3 — Do GUIDE and SPECJ change with the cutover (§6)?**

```kimi
func scaled(value: i32 ! by => factor: i32) -> i32 => value * factor   // In GUIDE and SPECJ today.
```

- (A) Yes: every document teaches an accepted form.
- (B) No: they teach a rejected form until their next instructed update.

## 8. Revision notes

### Revision (2026-10-20)

Added the same-name rule, the former-spelling recovery, position-preserving migration and wider coverage.

### Revision (2026-12-26)

| Finding | Principle / rule | Correction |
| --- | --- | --- |
| `as` introduced its right side in a parameter and its left side in an alias. | One Concept, One Canonical Form; Local Reasoning | `alias Name = Target` (the owner); `as` is the parameter clause's alone; the alternatives and the wrong-separator errors are stated. |
| The start gate named R9, which is complete, and work for R7's alias parser, which R7 did not write. | Stage ledger; DECISIONS Q42 | The gate is the owner's move to `docs/implementing`; the plan lands before the Named Alias plan. |
| Sites had moved: `TryParseParameter` is in `Parser.Functions.cs`, the `As` test in `Binding.Operators.cs`; `Constants.AsKeyword` does not exist. | Current source | §3.1 restated from the baseline, with observed programs. |
| "Every position is kept" is false for `=`. | Verifiable Changes | §4 and §5 state which columns move. |
| A candidate was promised for every alias, also without a target. | SPEC §23.1.3 | Only where the whole clause stands on one line. |
| "PLAN G173" is not a row of dev. | INTEGRATED, 2026-10-21 | The accepted `func (x => x)` is stated as an observation. |
| Units were stages without sizes, and SPEC was to follow the cutover. | Working-time limit; SPEC chapters are test inputs | S0–S7 with files, conditions and sizes; S6 lands with the code. |
| Principles were restated in a section of their own. | Short | Removed; the rules carry them. |
| Independent review: round 1 REVISE (five blocking findings), round 2 ACCEPT. | – | Candidates only on one line; an alias under the former arrow stays an ordinary declaration; the records of a missing part stated; aliases first in the examples; §13.8; S2 split; what may fail between commits. |
