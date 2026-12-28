# Accessor Result Contracts and Implementation Plan

Specification change and implementation plan — 2026-10-20; revised 2026-12-28 against dev `95974d834` (after W-706).
Open: nothing of it is integrated or frozen, and it claims no support.

## 1. Position

- **Decision.** The owner's own text of 2026-10-20 (commit `e307e9f924`): "The owner adopts result-free getter and
  setter signatures: the Property supplies the getter result, and every setter returns Unit." It stands. For this change
  the plan takes precedence over [SPEC](../SPEC.md); every other rule of SPEC stands.
- **In one sentence:** the Type behind a Property's `:` is the only place where the result of its `get` is written.
- **One question is open** (§9): a computed Property's `origin` clause of its own goes. Everything else can be built
  without the answer.
- **Start gate.** R9 is complete. By the owner's order of 2026-12-28 (DECISIONS Q56, landing with W-708) the simplification of
  SPEC comes first, then the three plans of [docs/implementing](../implementing/README.md) beside one line of repair in each
  session, then the open proposals in four steps; this plan is the Front's in step 2 (DECISIONS Q57; §5.2). No unit of §5 begins
  before the owner orders it built and the file moves to that folder. Until then this text changes no SPEC, source or test.
- **Notation.** The plan is written for the end state of the simplification: a relation is `a outlives b`, and `origin` only
  declares (DECISIONS Q51, unit Q-1713); a clause has no `==`, and two `outlives` make two Origins equal (Q48 (5), Q49 (b),
  unit Q-1703). Programs that were run on today's compiler write `origin a outlives b`.

**Decided since the first text**, so no part of this plan any more:

| Point of the first text | Where it stands today |
| --- | --- |
| A computed or required header is completed as its getter's result; `self` in it is the getter's receiver | SPEC 11.4, 11.9; the compiler binds the header once, in the getter's scope |
| New Origin names in a header | Gone: a Property's Type declares no Origin (`a7-i`, `b9-i`) |
| Only stored Properties have Property-level clauses | Reversed: a stored Property has none (DECISIONS Q48 (3), R7-M761; SPEC 15.3.3). The rest is §9 |
| Storage Types inferred from an initializer | Gone: a stored Property states its Type (11.6) |
| `has set` reads `T` as an input's Type | SPEC 11.9 |
| "PLAN G174" | A wrong number: G174 was the Transferable summary, now closed. Of the two observations under it, the one on header-only names is void, and the one on a requirement's clause is AR1 |

## 2. Language design

### 2.1. Rules

1. **No accessor writes a result.** No `->` stands after the parameter list of `get` or `set`: not on a custom accessor, not
   on a required one, not with the same Type, and not `-> ()`. There is no second spelling, flag or transition.
2. **The result of `get` is its Property's Type:** the storage Type of a stored Property, or the header of a computed Property
   or a requirement as SPEC 11.4 completes it. It is this Type itself, not a second one that is compared with it.
3. **The result of `set` is Unit.**
4. **Nothing is inferred from a body.** The rule of 7.1 that a named function without `->` returns Unit does not apply to `get`.
5. **Inputs stay written.** The receiver may be omitted or written (11.3.1), and `set` writes `value: U`. For a stored Property
   `U` must be the storage Type; for a computed Property and an explicit requirement it may differ.
6. **Bodies are unchanged.** A getter's body is checked against its result as a function's body is; a setter's body gives Unit.

| Property | Result of `get` | Input of `set` | Result of `set` |
| --- | --- | --- | --- |
| `let` / `var p: T` | `T`; a custom `get` needs `T is Copy` proven | `var`: written, equal to `T`; `let` has no `set` | Unit |
| `computed p: T` | `T`, completed (11.4) | written, may differ from `T` | Unit |
| requirement `property p: T` | `T`, completed (11.4) | written, may differ; `has set`: `T` as an input's Type (11.9) | Unit |

Also unchanged: bare `get` and `set`, `has get, set`, access words (11.3.2), standard access and its witnesses (11.2, 11.9.2),
getter temporaries (11.5), construction (11.7), the Origins that an accessor's parameters declare, and an accessor's own clauses.

### 2.2. Grammar (F.7)

```ebnf
GetterSignature     := "get" "(" AccessorReceiver? ")"
SetterSignature     := "set" "(" (AccessorReceiver ",")? "value" ":" Type ")"
ComputedDeclaration := Access? "computed" Name ":" Type IndentedList<CustomAccessor>   // with §9's yes
```

F.4.3: a leading `->` line continues a function header alone. An arrow inside a Function Type stays, as in
`set(value: (i32) -> i32)`.

### 2.3. Examples

```kimi
struct Gauge
    public var level: i32 = 0
        get() => storage
        set(value: i32)
            storage = if value > 100 => 100 else => value

    public computed isEmpty: bool
        get() => self.level == 0

    public computed adjusted: i32
        get() => self.level
        set(value: i64) => self.level = value@i32

contract ReplaceableItem
    property item: ref/Resource
        get()
        set(value: Resource)

struct Two {origin a, origin b}
    let x: ref{a}/i32
    let y: ref{b}/i32
    public init(x: ref{a}/i32, y: ref{b}/i32)
        self.x = x
        self.y = y
    public computed first: ref{b}/i32
        get()
            a outlives b        // The getter's own clause; each read proves it.
            return self.x
```

The three were run in today's spelling and are accepted (`b1-v`, `b2-v`, `a3-v`).

### 2.4. What falls, with its way out

Every accessor that writes a result is refused. Each valid one has a way out that says the same, because its result must
equal the header today (11.1, 11.4), and both are read in the getter's scope. All but the fourth row are plain deletions.

| Valid and accepted today | Way out | Program |
| --- | --- | --- |
| `get(...) -> T`, `set(...) -> ()` | delete from behind `)` to the end of the Type | `b1-v` |
| The arrow on its own line | delete the line | `c5-v` |
| The result in another spelling than the header: a projection, or a name that the receiver declares (`get(self: ref{origin a}/Self) -> ref{a}/i32` under `ref/i32`) | delete it; the header's spelling stays | `c2-v`, `b7-v` |
| A result that declares an Origin which a clause ties to another (`-> Option<ref{origin r}/i32>` with `r` equal to `a`) | delete the result and the clause; where the body names `r`, write `a` there | `b8-v`; `r4e-v` → `r4d-v` |
| With §9's yes: a computed Property's clause that the Type's definition already proves: by its own clauses, one or several, by a Field's Type, or because it always holds | delete the line | `b4-v`, `v2-v`, `s9-v`, `s2-v`, `v1-v` |

The fourth row has a condition. A clause has no `==` after Q-1703, and today's compiler refuses the same getter when two `outlives` tie
`r` to `a` (`r4a-v`, `TypeMismatch_Kd`). Whether such a getter is still accepted on AR2's base depends on Q-1703; AR0 looks.

**Invalid and accepted today**, refused with AR1: a clause below a Property requirement and before its accessors, which F.7 does not
have (`a4-i`). It is deleted, or written below the accessor (`a5-v`).

**Valid and refused today**, with a way to write it afterwards:

- With AR2, a getter whose written result SPEC holds equal to the header while the compiler compares by reference (PLAN G3824): a Function
  Type with an omitted Origin (`a13-v`), two Origins that a relation makes equal (`b13-v`), and a Type identity that a Constraint
  states (`r2-v`: header `T.(Has).Item`, result `i32`, under `T.(Has).Item is i32`).
- With §9's yes, a computed Property's clause that the Type does not prove moves into each accessor that needs it (`a2-v` → `a3-v`).

**Nothing is lost in what can be said.** A result that alone declares an Origin (`-> Option<ref{origin s}/i32>`) cannot be a Property's
Type today either (`b9-i`); a function says it (`b9f-v`).

### 2.5. Principles

| Principle | How it holds |
| --- | --- |
| One Concept, One Canonical Form | One place for each result; one form of an accessor's header |
| Local Reasoning | The result stands in the Property's first line, above its accessors, and is complete before any body is read |
| Explicit Semantics | The Property's Type, each setter's input and each relation stay written; the omission is unambiguous, since no other result is legal |
| Compiler Server Protocol | A former arrow gets one located record; the rewriting is mechanical and is checked program by program |

## 3. Text of SPEC

The Coordinator writes it on a branch before AR2, and an independent reader checks it. It lands with AR2 to AR4, since the tests
compile SPEC's examples. Quotations are of dev `95974d834`; they are read again on the base of AR2, after Q-1703 and Q-1713.

| Place | Old | New |
| --- | --- | --- |
| 3.4 | "Custom, computed and required `get` produce their declared result" | "Custom, computed and required `get` produce a value of their Property's Type" |
| 11.1, table | "`get` result exactly `T`, proven Copy; `set` input exactly `T`, result Unit" | "`get` produces exactly `T`, proven Copy; `set` takes exactly `T` and returns Unit" |
| 11.3, first sentence | "Custom and computed accessors write their parameter and result Types; only the receiver may be omitted." | "An accessor writes no result Type: `get` produces its Property's Type and `set` returns Unit, so a `->` after its parameter list is an error. Custom and computed accessors write their parameters with their Types; only the receiver may be omitted." |
| 11.3.1 | "as in `get(self: ref{static}/Self) -> T`" | "as in `get(self: ref{static}/Self)`" |
| 11.4 | "In its header Type, `self` in Origin braces is the getter's receiver, as in the getter's result, and an omitted Origin is completed as one there (§15.4.2); its getter result matches the header Type after this completion. The optional setter returns Unit and may take another input Type;" | "Its header Type is its getter's result: `self` in Origin braces is the getter's receiver, and an omitted Origin is completed as in a function's result (§15.4.2). The optional setter may take another input Type;" |
| 11.6, last paragraph | "A stored custom accessor's `value` and result inherit omitted Origins from the storage Type `T`" … "Computed and required accessors use ordinary function elision: a getter with a borrowed receiver may elide its result Origin to `self`." | "A stored custom setter's `value` inherits omitted Origins from the storage Type `T`" … "The inputs of computed and required accessors use ordinary function elision." |
| 11.9 | "`has get` requires `get(self: ref/Self) -> T` by value, and `has set` requires `set(self: uniq/Self, value: T) -> ()`, where" | "`has get` requires `get(self: ref/Self)`, which gives `T` by value, and `has set` requires `set(self: uniq/Self, value: T)`, where" |
| 15.4.2, row "Function result" | "§15.4.3; an omitted whole result Type is Unit" | Row "Function result; the header of a computed Property (§11.4) or of a Property requirement, as its getter's result (§11.9)": "§15.4.3; a function's omitted whole result Type is Unit" |
| 15.4.2, row "Accessor, specialization or override" | "for a stored accessor its storage Type (§11.3); otherwise a getter's result uses its receiver" | "for a stored setter's `value` its storage Type (§11.6)" |
| F.4.3 | "continues a function or accessor header only where" | "continues a function header only where" |
| F.7 | the two signatures | §2.2 |
| Examples | 6.5.1, 7.7.2, 9.4.6, 11.1, 11.2.2, 11.3, 11.3.1, 11.3.3, 11.4, 11.9, 13.7.1 (a comment), F.7 | the result deleted |

In the window of AR1, whatever §9's answer, since F.7 has no such clause and 15.3.3 can be read two ways:

| Place | Old | New |
| --- | --- | --- |
| 15.3.3 | "those of a requirement, a computed Property or an associated Type are indented under the declaration" | "those of a function requirement, a required accessor, a computed Property or an associated Type are indented under the declaration" |

With §9's yes, in the same window:

| Place | Old | New |
| --- | --- | --- |
| 11.6 | ", and a computed Property's own clauses precede its accessors" | deleted |
| 15.3.3 | ", a computed Property" in the sentence above; "A Field, an enum Case and a local take none: the Type's clauses and the local's braces state the relation." | deleted; "A Property, an enum Case and a local take none: the clauses of the Type or of an accessor and the local's braces state the relation." |
| F.7 | `IndentedList<OriginRelation \| CustomAccessor>` | `IndentedList<CustomAccessor>` |

Read again and unchanged: 7.1, 7.5, 9.4.4 (an accessor's own components are then its receiver and its input), 11.2, 11.5, 11.7,
11.8, 11.9.1, 11.9.2, 14.2, 14.9, 15.3.4, 17.3, 23.

## 4. Implementation design

### 4.1. Cause and owner

SPEC gives each accessor one result → the syntax repeats it, so the parser keeps a second Type node per accessor, Binding binds
it, completes its Origins and compares it with the first, and each reader chooses between two → the owner of the fact is the
Property's bound header → the second node, its binding and the comparison go, and every reader asks one of two members:

- **Semantics:** `BoundAccessor.Result` (`Binding.Properties.Model.cs`) is `Property.Type` for a getter and Unit for a setter, for every
  accessor. That is its rule for a standard accessor already; the stored field goes.
- **Syntax:** `PropertyAccessorKoto.ResultType`, derived: the parent Property's `TypeKoto` for a getter, null for a setter. It is the
  place at which records of the result stand. It is no child of the accessor, and no node is made for it.

Most of the path exists: `has get` has no written result today, and the header is already bound in the getter's scope.

### 4.2. Sites

Below `src/Kimi/`; Binding files below `Compiler/Binding/`, syntax nodes below `Compiler/Parsing/`.

| Component | Site | Change |
| --- | --- | --- |
| Parser | `Parser.Properties.cs`: `ParseAccessor`, `ParseAccessorReturnType` | One branch for a former arrow (§4.3); `ParseAccessorReturnType`, the missing-result report and the setter's recovery go |
| Syntax | `Koto/Declarations/PropertyAccessorKoto.cs` | `ReturnType` goes with its parameter, child slot and writer branch; `ResultType` comes |
| Execution view | `Koto/Declarations/FunctionKoto.cs`, `RefreshAccessor` | `ReturnType = declaration.ResultType`. Null for a getter would be wrong: `DiscardsFunctionBody` reads a named function without a result as Unit. It stays null where the Property names no Type, an error of the parser (§7) |
| Signature | `Binding.Properties.cs`: `BindAccessorSignature`, `CompleteAccessorSignature`, `BindAccessorBody` | No result is bound or completed |
| Validation | `Binding.Properties.cs`: `ValidateAccessor`, `UsedType`, `RestatedType`, `AccessorTypeMismatch`, `PropertySignatureOwner`; `Binding.PropertyCalls.cs` | The comparison stays for a stored setter's `value` alone; the setter's Unit check, the result's access check and its "missing" arm go. The Property's own check covers its Type, at a domain at least as wide |
| Readers | `Binding.ControlFlow.cs` (`DeclaredResult`), `Binding.ValueContext.cs` (`DiscardsFunctionBody`), `Binding.Origins.SharedLending.cs` (`SharedLendingSite`), `Binding.Diagnostics.Prerequisites.cs` (`TypeSource`), `Binding.AsWritten.cs` | One arm instead of two |
| Position | `Binding.Origins.Annotations.cs` (`DeclarationContext`), `Binding.OriginDeclarations.cs` (`InSignature`) | The result arm of an accessor goes; the header's arm stays |
| Hover | `Checking/Hover/HoverBuilder.Headers.cs` | The visit goes. The details line "result: T" stays: it reads `BoundAccessor` |
| Vocabulary | `SyntaxForm.cs`, `Diagnostics/DiagnosticRequirement.tinyhand` | `SetterResult` goes; `AccessorResult` gets new words |

MIR, its analyses and code generation read `BoundAccessor.Result` and the accessor's symbol: no change, and equal output is the
proof (§7). `BindImplicitSetterInput` (`has set`) stays; PLAN G79 owns it.

**Size:** about 95 lines of `src/` go and 35 come, in 16 files beside five of the Library; AR1 is 18 more. No new node, column, state or code.

### 4.3. Diagnostics

- **A former arrow** is one `MisplacedSyntax_Kd` with the form `AccessorResult`, from the arrow to the end of the Type. An arrow without
  a Type is the same record over the arrow alone, no `MissingReturnType_Kd`. The parser reads the Type for its extent and drops it:
  the accessor binds under its Property's Type, and nothing rests on the record. Words: "an accessor writes no result Type:
  `get` gives its Property's Type and `set` gives ()"; phrase: "result Type of an accessor".
- **`get -> i32 => 1`**, without a parameter list, has two independent faults and gets both records: `MissingSyntax_Kd` for the list, and
  the arrow's. A bodyless `get -> i32` of a stored Property gets the arrow's alone, since bare `get` is legal there.
- **A misplaced clause** (AR1) is `MisplacedSyntax_Kd` with the form `OriginClause`, as below a stored Property today.
- **No repair candidate:** the closed list of repairs has no deletion.
- **Records that change on a converted program:** the `TypeMismatch_Kd` of a wrong written result goes with its cause; a fault that header
  and result shared is told once (`c10-i`, `d2-i`, `d3-i`); a record at the written result moves to the header (`e1-i`, the
  shared-lending rule); the `InternalInvariant_Kd` that a wrong written projection can give beside its mismatch goes (`t4-i`, `y2-i`).

## 5. Implementation plan

### 5.1. Units

All are in the Front's area (Syntax, Binding, diagnostics, Hover, the extension) except SPEC and AR5. Every unit is planned within the
[working-time limit](../dev/WORKFLOW.md#working-time-limit); times are design / implementation in minutes of work, without long checks.

| Unit | Content | Files | Class, review | Size | Time |
| --- | --- | --- | --- | --- | --- |
| **AR0** Tool | One rule for the conversion tool of Origin Brace Notation (`tools/OriginBrace`, branch `tool/ob-day6`, or its successor used for Q-1713): for each accessor with a written result, delete from behind `)` to the end of the Type; list each one whose result declares an Origin, with every use of that name in the body. Record the tests' programs on the base. The tool never lands | one rule in `tools/OriginBrace/Convert`, its test rows | Minor; the reader of AR3 reads it | about 60 lines, not in dev | 20 / 45 |
| **AR1** Clauses | A Property requirement and, with §9's yes, a computed Property take no clause; `PropertyKoto` is then no `IOriginClauseOwner` | `Parser.Properties.cs`, `PropertyKoto.cs`; comments in `Binding.OriginClauses.cs`; rows in `PropertyParseTest` | [Small diff](../dev/WORKFLOW.md#change-classes) (DECISIONS Q30), one reader | −15 / +3 | 15 / 30 |
| **AR2** Compiler | §4. First commit: the readers ask `ResultType`, behavior unchanged. Second commit: the grammar, the deletions, the records, and the Library's 12 results, since programs compile against it | §4.2, the Library | Major; design page, one reader with programs of their own | −95 / +35 | 45 / 60 |
| **AR3** Inputs | The tool's run over the Milestones, `tests/mir`, `tests/diagnostics`, the C# tests, the workloads, the Soundness tables, the Benchmark sources and the extension's grammar test; the tool's list by hand | §6 | Mechanical; one reader for the list and a sample. The Middle agrees to the `tests/mir` files; the Back to the Library's, in AR2 | about 1,000 deletions | 20 / 60 |
| **AR4** Rows | The rows whose subject goes, and the new ones (§7) | `PropertyBindingTest`, `PropertyProjectionApiAccessBindingTest`, `OriginRecoveryTest`, `FailedDeclarationUseTest`, `DiagnosticPrecisionTest`, `ConformanceConditionTest`, `CheckServiceTest`, `ApiAccessBindingTest`, `syntax.json`; and the C# that reads an accessor's `ReturnType` or builds an accessor: `OriginRedesignTest.OriginBraces.cs:1225`, `PropertyRevisionParseTest`, `SpecRevisionAnalysisTest`, `AccessorReceiverBindingTest` | with AR2's review | about 80 rows | 20 / 60 |
| **SPEC** | §3 | `docs/spec` | the Coordinator; an independent reader | about 35 places | – |
| **AR5** Close | The check of every item by somebody who built none of it, the measurement, the records of §8, the parked branches | documents | the Coordinator | – | – |

### 5.2. Order and landing

1. **AR1** alone, in any window after the start. Without §9's answer it does the requirement's half only, with its own sentence of 15.3.3 (§3).
2. **AR0**, then **AR2** on a branch. AR3 stands on AR2, and AR4 on the files that AR3 converted.
3. **AR2, AR3, AR4 and SPEC land in one window,** so that dev never holds two spellings or a refused example.
4. **AR5** after the landing. Parked branches are converted by the tool's `carry.py`.

**Place among other work.** Step 2 of the owner's order (DECISIONS Q57), followed at once by AT2 to AT4 of At Operations. The reasons:

- after Q-1703 and Q-1713, whose notation it uses, and after the three plans and the parked repairs: every branch that is open at the
  cutover is converted once more;
- after As Naming, which edits by a list of spans that this cutover would move;
- directly before or after AT2 to AT4 of At Operations, in a window of its own: both convert the same test texts with a tool, and one
  record of the tests' programs is then fresh for both;
- before Introduction-Site Requirements, whose plan asks for it.

### 5.3. Meeting other work

| Work | Shared | Rule |
| --- | --- | --- |
| Q-1703, Q-1713 (the simplification) | the start of a clause in `Parser.Properties.cs`; every test text with a relation; Q-1713's rows of a clause in a computed Property | They land first. AR1 rewrites those rows |
| [At Operations](<2026-12-28 At Operations and Implementation Plan.md>) | AT2 to AT4: the same test files, by a tool | One right after the other, never in one window; the second records its base anew |
| [As Naming](<2026-10-20 As Naming Syntax and Implementation Plan.md>) | its list of spans in the test texts; rows of `SyntaxForm.cs`, `DiagnosticRequirement.tinyhand`, `syntax.json` | It lands first |
| [Introduction-Site Requirements](<2026-10-21 Introduction-Site Requirements and Implementation Plan.md>) | `FunctionKoto.cs`, `SyntaxForm.cs` | This plan first; no shared rule |
| [Unlabeled Exit](<2026-10-17 Unlabeled Exit from Do B.md>) | `Binding.ValueContext.cs`, another function; a row with a setter in its tests | Any order; the row is written in, or converted to, the accessor form of the day |
| [Named Conditions](<2026-12-26 Named Conditions and Implementation Plan.md>) | rows of `SyntaxForm.cs`, `DiagnosticRequirement.tinyhand`, `syntax.json` | Independent; the later one merges |
| [Named Alias](<2026-10-16 Named Alias Declarations.md>) | none | Independent |
| [Published Copy Verdicts](<2026-11-03 Published Copy Verdicts Plan.md>) | none; the Copy proof of a stored getter stays | Independent |
| Parked branches of the three plans and of the repairs | accessors in their tests | Landed before, or converted by `carry.py` |
| PLAN G1354 (a Property's access word stays pending) | `Parser.Properties.cs` | Independent; not repaired here |

### 5.4. Stop conditions

- A program that dev accepts whose converted text is refused, or whose contracts, MIR or LLVM text differ: stop, and to the Coordinator by name.
- A converted program that is accepted where dev refused the old text, for another reason than a wrong written result or the comparison
  of PLAN G3824 in any of its kinds (§2.4: a Function Type, equal Origins, a Type identity such as `r2-v`).
- A valid result that the header cannot say. None is known; it goes to the owner by name.
- The working-time limit, or a third refusal by reviewers.

## 6. Migration

**Counts** (dev `95974d834`; a scan of accessor headers, functions named `get` excluded):

| Inputs | `get … ->` | `set … ->` | Files | By |
| --- | --- | --- | --- | --- |
| `src/Kimi/Library` | 12 | 0 | 5 | with AR2; all equal their header |
| `docs/spec` | 14 | 6 | 6 | hand (§3) |
| `docs/IMPL.md`, `docs/impl`, `docs/examples` | 0 | 0 | 0 | – |
| `tests/milestones` (26, 28, 36, 43) | 6 | 4 | 4 | tool |
| `tests/mir` (calls, expansions, order, statics) | 4 | 6 | 4 | tool; the expected `.mir` files are made anew |
| `tests/diagnostics` | 18 | 9 | 3 | tool; rows of removed rules by hand |
| C# tests | 665 | 274 | 126 | tool; AR4 by hand |
| `src/Benchmark` (`BindingBenchmark.cs`) | 1 | 1 | 1 | tool |
| `src/kimi-ext` (grammar test) | 2 | 0 | 1 | hand; the grammar itself matches keyword and list only and stays |

- **The recorded corpus** (113,296 programs of the tests, `artifacts/units/ob/d1/run/45fcd3e96c/t11/new.jsonl`): 7,624 programs write a result,
  in 9,113 getters and 2,050 setters; dev accepts 2,906 of them. None has the arrow on its own line, and none has a clause directly
  below a computed Property or a Property requirement.
- **What is not plain deletion:** in the C# tests 153 of the 665 getter results differ from the header's text. Most are templates or another
  spelling of the same Type; the rest are the tests of a wrong result (AR4). A result that
  declares an Origin may be named in the body (§2.4). In the corpus 34 programs have a `TypeMismatch_Kd` at a getter, and
  about 70 have a record inside a written result.
- **Why a tool and not a search:** the tests assemble their programs from constants, rows and interpolated pieces. The tool finds an accessor
  in the assembled program, by the old parser, and maps its characters back to the literal that wrote them.
- **Outside the tree:** the units' generators below `artifacts/units` that write accessors are changed by who uses them next.

## 7. Verification

| Rule or risk | Evidence |
| --- | --- |
| Syntax | Stored, computed and required accessors, with and without receiver, one-line and block bodies; Function Types as header and as input; a former arrow on `get`, on `set`, with `()`, on its own line, without a Type, without a list: the records of §4.3 and an untouched next accessor; parse, write and parse gives one tree |
| Result | A body that does not fit gives the function's record at the value; a Unit header discards, also one that is a projection or an alias of Unit, with the same MIR as the written `()` (`r1u-v`); `return 123` in `set` is refused; a private Type in a public Property is told once, at the Property; a Property without a Type keeps the parser's one record (`x1-i`, `x2-i`) |
| Origins | A header with `self`, `static`, an Origin of the Type and an omitted Origin; a clause in the getter that the header or the body needs, proven at each read; PLAN G3824's three getters are accepted. Not promised: a header that is itself a projection and needs the getter's clause (`u3-v`, refused today and afterwards; dev's own) |
| What stays | A stored `set` with another input Type is refused, and its uses rest on it: the rows of a wrong getter in `PropertyBindingTest` that test this rest (G296) are rewritten with a setter, never dropped |
| Clauses (AR1) | One row each below a computed Property and a requirement; the same clause in the accessor is accepted, and a read without the relation is refused |
| Nothing else moved | The tool's `TextCheck`, then its printed state of the base with the old texts against that of the head with the new ones: verdicts, records through the place map, contracts, MIR and LLVM text. Differences only as §4.3 names them, each listed |
| Hover | The header's text without a result; the details with it |

- **What is checked where.** AR0, AR1 and AR2's first commit are checked alone, and AR1 lands alone. From AR2's second commit on every input
  with a result is refused, so its checks and the reviewer's run are those of the head that holds AR3, AR4 and SPEC as well.
- **Checks:** the classes above, `PropertyParseTest`, `PropertyRecoveryTest`, `AccessorReceiverShapeTest`, `ReceiverShorthandTest`,
  `OriginRedesignTest`, `PropertyResultEmissionTest`, `PropertyWitnessEmissionTest`, `InheritedAccessorEmissionTest`, `HoverSyntaxTest`,
  `KimiLibraryShapeTest`; the allocation rows of Properties unchanged; for AR2's first commit the comparison of
  [behavior-preserving commits](../dev/VERIFICATION.md#behavior-preserving-commits); the whole suite before the landing; the window's Session.
- **Performance.** One Type node and its binding less for each custom getter, one Unit node less for each setter; no gain is claimed. The
  window's own measurement and [`--property-plans`](../../src/Benchmark/Properties.md) (Milestone 36) show that nothing became slower.

**Programs of this plan:** `artifacts/units/k-owner/prop3/accessor/` (`a.txt` to `f.txt`, results in the `.tsv` files), 83 programs, run on the
compiler of W-705 and on Q-1702's build, which is in W-706. `-v` is valid, `-i` invalid, `-q` a question; `b12`, `b5` and the three `d1` were
written or labelled wrongly and prove nothing. The reviewer's 81 programs are in `rv/` (`r…`, `s…`, `t…`, `u…`, `v…`, `x…`, `y…`), run on W-706's compiler. The new spelling cannot be run yet: `get() => …` gives `ExpectedSyntax_Kd` today (`a10-new`).

## 8. Records and other documents

| Document | Change |
| --- | --- |
| DECISIONS | One entry with AR2: the result has one owner; `ResultType`; the former arrow's record; the form that goes. AR1's rule in the entry of its window, as an extension of R7-M761 |
| PLAN | G3824 keeps its setter half (a stored `value` of a Function Type, `a13t-v`); G3825 keeps its header half; G1916 closes; G1233 keeps receiver and input; the internal error of `t4-i` (G3898) goes with AR2; `u3-v` (G3897) stays; AR1 closes G3895 (`a2-v`, with §9's yes) and G3896 (`a4-i`). G79, G1354, G1661, G1690, G3700, G1294 and OCC-X are untouched |
| DIAGNOSTICS | "Declaration shape errors": of "`get` result or stored `set` input" the input alone stays. "Recovery of a failed declaration": "a setter with a result Type other than `()` keeps the Unit result" becomes "an accessor with a written result keeps its Property's" |
| HOVER, STATUS, STYLE, LIBRARY, IMPL, CODEMAP, COMPILER_ARCHITECTURE | No change: none writes an accessor's result or names a site that moves |
| GUIDE (§5, Types, members and generics), SETTLED (the example of "Exclusive or owning accessor receivers"), SPECJ | They would show a refused form. AGENTS asks for the owner's explicit word; the order to build should name them |
| INTEGRATED | The registration, this revision and the mapping of §3 |

## 9. Decision for the owner

**Proposal: a Property has no `origin` clause of its own. A relation stands at the Type, or in the accessor that needs it.**

```kimi
struct Two {origin a, origin b}
    a outlives b
    let x: ref{a}/i32
    let y: ref{b}/i32
    public init(x: ref{a}/i32, y: ref{b}/i32)
        self.x = x
        self.y = y

    public computed first: ref{b}/i32
        a outlives b                // Accepted today, and it says nothing new. Afterwards an error: delete the line.
        get() => self.x

contract Source
    property item: ref{self}/i32
        static outlives self        // Accepted today, though the grammar has no such line. Afterwards an error: delete it.
        get()
```

- **Run** in today's spelling: `b4-v`, `b5r-q`, both accepted.
- **What else changes.** Nothing that works today. SPEC 11.6 and 15.3.3 allow the line below a computed Property, but a line that the Type does not prove is refused by today's compiler already; it goes into
  the accessor, where it works today (`a2-v` → `a3-v`).
- **Why.** Stored Properties, Cases and locals have lost this line by the owner's order (DECISIONS Q48 (3), (4)), which did not name the computed
  Property. The compiler never let an accessor rely on it.
- **Cost.** None of the 113,296 recorded programs, of the Library or of SPEC's examples has such a line. A relation that `get` and `set` both
  need is written in both (`u7-v`).

**May the line below a computed Property go?** The line below a requirement goes in any case: F.7 has no such line, so that half is a repair.

| Answer | SPEC 15.3.3 says | Built |
| --- | --- | --- |
| Yes | "A Property, an enum Case and a local take none: the clauses of the Type or of an accessor and the local's braces state the relation." | AR1 for both |
| No | "A computed Property's clauses are premises of its header and of each accessor, and each use of an accessor proves them." | AR1 for the requirement alone, which F.7 decides; a unit of its own that makes the line such a premise. The rest of the plan is unchanged |

## 10. Considered and not taken

| Proposal | Why not |
| --- | --- |
| The result may be written or left out | Two forms, and the comparison would stay |
| The result stays at the accessor and the header loses its Type | Standard access, `has get` and every reader of the Property need the header; a stored Property need not have an accessor |
| Infer the result from the getter's body | A public contract would depend on a body (Principle 2) |
| Leave out a stored setter's `value` Type too | Computed and required setters may take another Type, so `set` keeps one form |
| Drop `has get, set`, now that `get()` is as short | Not needed for this change; it is the shortest form of the usual requirement and stays |
| A Type node made for the omitted result | A second representation of one fact |
| Accept the old form for a time with a warning | Two spellings in dev; the tool converts every input in one window |
| A separate restructuring unit before AR2 | The readers' change is five arms; it is AR2's first commit |

## Revision 2026-12-28

| Changed | Why |
| --- | --- |
| §1: what is decided, the gate, the notation | R9 is complete; Origin Brace Notation is in SPEC and the simplification runs; the first text used `during` and binding sets |
| The first text's §3 (Origins) is gone | SPEC 11.4, 11.6, 11.9, 15.3.3 and 15.3.4 state it, or state the opposite |
| Clause placement is one question, turned round (§9) | A stored Property has no clause since W-706; programs show that a computed Property's clause is never a premise |
| Shorthand and scheduling are no questions any more | The first text itself kept the shorthand; DECISIONS Q56, Q57 and AGENTS settle the schedule |
| §2.4: what falls, and what becomes valid | It was missing; PLAN G3824 and G3825 are newer than the first text |
| §3: the text of SPEC, sentence by sentence | The first text named sections only; 3.4, 6.5.1 and 7.7.2 were missing |
| §4: the sites of today | `ControlFlowAnalysis.cs` is gone, and `DiscardsFunctionBody` moved from `ControlFlowContext` to `Binding.ValueContext.cs`; the parser of Properties, the value context and the Origin positions have their own files; "one header, two binders" is void |
| §4.1: two derived members, and the trap in `RefreshAccessor` | A getter's execution view without a result would be read as a Unit function |
| §5: units within the time limit, with area, size, order and stops | The first text's AR0 to AR3 followed the old review process; its structure unit is AR2's first commit |
| §6: new counts and the tool | The first text counted 346 results in 60 C# files; the tool of Origin Brace Notation did not exist |
| "PLAN G174" is gone | A wrong number (INTEGRATED, entry of 2026-10-21) |
| Links | The file moved to `docs/proposals` |
| After the independent review: §9 shows what falls today, and names the requirement's clause | The first form showed a line that is refused already |
| After the review: §2.4 (more idle clauses, a declared Origin that the body names, a third kind of G3824), §3 (15.3.3's half that needs no answer, two sentences narrowed) | Programs of the reviewer (`rv/`) |
| After the review: §5.2, §5.3 (order; Unlabeled Exit), §5.4, §7 (what is checked on the joined head; three rows), AR4's list | AR2's second commit cannot pass its classes alone; missing sites |
