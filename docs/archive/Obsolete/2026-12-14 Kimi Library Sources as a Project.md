# Kimi Library Sources as a Project (G2179)

Date: 2026-12-14. Scope: the design for opening the Kimi library's own sources (`src/Kimi/Library/*.kimi`) in the editor with the
same experience as any project; no implementation. Baseline: dev 80b3c1f95.

Status: 完了 (closed without integration, 2026-12-14). The owner cancelled G2179: the cost exceeds the gain, and it interacts with the
library's freeze. Nothing was implemented.

Code is cited as `File.cs:line` at the baseline. Probes and measurements ran on windows-x64 at the baseline.

## 1. The problem

### 1.1 The request

The owner reported that opening a `.kimi` file of `src\Kimi\Library` in VS Code (kimi-ext) shows `MissingStartupBody_Kd` and the file is
not checked normally; a build may keep that behavior, but a file that is only viewed should show no errors. Find the cause and a remedy.

### 1.2 The cause

A library source opened in the editor is checked alone, as a user Application, not as a source of the Kimi Kotonoha:

1. kimi-ext sends every `file:` document of language `kimi` to the server (`extension.ts:125-126`).
2. `WorkspaceCheck.Discover` (`WorkspaceCheck.cs:600`) lists `.kimiproj` candidates in the document's directory and every ancestor
   (`TryListCandidates`, :464). `src/Kimi/Library` and its ancestors hold none, so no loaded project includes the file.
3. The implicit branch (`WorkspaceCheck.cs:735-754`) gives an open document that no loaded project owns a Product unit and a Test plan
   of its own. This loop is the one place where the server decides which unit owns an unselected document ([SPEC
   §23.4](../../spec/23-compiler-services.md#234-language-server): when a document forms an implicit project is
   implementation-defined). Hover, code actions and the Test unit derive from the units it makes.
4. `WorkspaceCheck.RunCheck` (:289-300) calls `Project.Load` (`Project.cs:140`), which forms [IMPL
   §20.3.1](../../impl/20-compilation-configuration.md#2031-input-resolution-and-implicit-projects)'s implicit project: the one source,
   `OutputKind.Application`, `O2` (`Project.cs:164`).
5. `Compilation.Check` (`Compilation.Pipeline.cs:141`) binds the file as an ordinary source module beside the embedded, frozen Kimi
   library, then runs the Application startup rule (:155): no runtime body and no `main` give `MissingStartupBody_Kd`
   (`Binding.Startup.cs:132-135`).
6. `AttributeKoto.Classify` (`UnaryKoto.cs:161-172`) recognizes `#Lang`, `#Intrinsic`, `#CallerLocation` and `#Unsupported` only
   where the node's Kotonoha is the library's (`Syntax.IsLibrary`, set only by `SyntaxTable.ForLibrary`, `SyntaxTable.cs:96`, for the
   embedded sources `KimiLibrary.LoadSources` parses), as [IMPL
   §21.3.4](../../impl/21-layout-runtime-and-code-generation.md#2134-kimi-implementation-attributes) states. Elsewhere such an
   Attribute is Unknown and binds as an unresolved Name (`Binding.BindUnreadAttribute`, `Binding.Attributes.cs:94-104`):
   `UnresolvedBinding_Kd` at `#Lang("Iterator")`. For the same reason a bodiless function, which only the Kimi Kotonoha may declare
   ([SPEC §22.1](../../spec/22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)), is a Language error, names
   declared in sibling library files are unresolved, and declarations the real Kimi Kotonoha already makes are re-declared beside it.

The library's own check today is its freeze over the **embedded** copy. `Kimi.csproj:35` embeds `Library\*.kimi`;
`KimiLibrarySources.Sources.All` (`KimiLibrarySources.cs:14-40`) reads the 24 resources in a hand-written order as
`compiler://Kimi/<version>/<name>`. `KimiLibrary.Of(target)` (`KimiLibrary.Process.cs:46-47`) freezes them once per process and target:
a compilation over an empty program binds the library pass, and Binding's `FreezeLibrary` (`Binding.Passes.cs:217`) freezes the library
or refuses it on any record. Every reading compilation publishes a refused library's records as `InternalInvariant_Kd`
(`Compilation.PublishRefusal`, `Compilation.Publication.cs:151-159`) and stops after Binding (`Compilation.Pipeline.cs:150-153`).
`KimiLibraryShapeTest` gates the embedded library; no test checks a library file as a program.

### 1.3 The records

Each of the 24 files checked alone is Completed and rejected: 943 records over 17 codes.

| Code | Records | Files | Why, for a user program |
| --- | ---: | ---: | --- |
| `MissingStartupBody_Kd` | 24 | 24 | an implicit Application has no startup body |
| `UnresolvedBinding_Kd` | 476 | 22 | implementation Attributes outside the library's Kotonoha; names declared in sibling library files |
| `InvalidConstraint_Kd` | 269 | 13 | Contracts and requirements re-declared beside the real Kimi Kotonoha (`Core.kimi`: 173) |
| `TypeMismatch_Kd` | 50 | 3 | re-declared Types against the real library's (`Core.kimi`: 46) |
| `MissingSyntax_Kd`, `FunctionFallthrough_Kd` | 47, 10 | 7, 3 | bodiless library functions (`X86.kimi`: 26 missing bodies) |
| ten other codes | 65 | 1-3 each | the same causes: `NotIndexable_Kd` 14, `InaccessibleBinding_Kd` 11, `NoApplicableOverload_Kd` 11, `Unsupported_Kd` 10, `InvalidTryReturn_Kd` 5, `TransferRequired_Kd` 4, `NotCallable_Kd` 3, `UnprovenConstraint_Kd` 3, `MisplacedSyntax_Kd` 2, `IncompatibleContractImplementation_Kd` 2 |
| `InternalInvariant_Kd` | 2 | 1 | a separate compiler defect, G2181 (§7): `UniqSlice.kimi` 48:27 and 55:27 |

`Iteration.kimi` and `Windows.kimi` get only `MissingStartupBody_Kd`; `Iterator.kimi` and `Platform.kimi` add one `UnresolvedBinding_Kd`
at `#Lang`; `Core.kimi` gets 290 records, `Array.kimi` 141. Seven files with syntax errors have Unknown test presence, so the server
also requires their Test unit.

Every record but the two `InternalInvariant_Kd` is a correct verdict on the file **as a user program**; none is a verdict on it as a
source of the Kimi Kotonoha. No record family is to be suppressed: the file is in the wrong unit.

### 1.4 The goal

After the first design (§2) was rejected, the owner set the goal (O-780): **the same IDE experience for an Application, a Library and
`src\Kimi\Library`**, with real verdicts and no hidden records, and asked for a study of a `Library.kimiproj` whose definition makes
`src\Kimi\Library`'s files legitimate sources, and of any better method. In SPEC terms:

- **G1** each library source belongs to a check unit (SPEC §23.4: a document belongs to the projects whose product sources include it);
- **G2** that unit's records equal `kimi check` of the same unit ([SPEC
  §23.2.1](../../spec/23-compiler-services.md#2321-check-units));
- **G3** they are real verdicts on the file as a source of the Kimi Kotonoha (SPEC §22.1, IMPL §21.3.4: `#Lang`, bodiless declarations
  and implementation Attributes are legal there), under their own codes, with every independent failure ([SPEC
  §23.1.2](../../spec/23-compiler-services.md#2312-reporting)), never `InternalInvariant_Kd` for a source error;
- **G4** Hover from that unit.

SPEC already allows this: "Whether a compiler accepts a Kimi Kotonoha other than its own is implementation-defined" (SPEC §22.1). No
option below changes SPEC; IMPL documents the choice ([SPEC §1.3](../../spec/01-overview.md#13-normative-status-and-wording)).

## 2. The rejected first design: I1, no server unit for library sources

**Rule.** A source of the server's own Kimi Kotonoha forms no implicit project: the language server checks it in no unit, so it gets no
diagnostics, no Hover and no Test unit. A project that includes it still owns it, and the CLI is unchanged (`kimi check <library
file>` keeps IMPL §20.3.1's verdict).

**Identity.** The build records the directory it embeds as assembly metadata `KimiLibrarySources` beside `Kimi.csproj:35`, read with
`.Single` as `CompilerRelease.Version` reads `KimigayoVersion` (`CompilerRelease.cs:10-11`); `KimiLibrary.IsSource(document)` is true
for a `.kimi` directly in that directory (the embedding glob `Library\*.kimi`, which the contract names so the two change together).
The decision sits in `Discover`'s unowned-document loop (`WorkspaceCheck.cs:735-741`). About 15 source lines added and 2 deleted; one
server Fact in `LspProjectDiagnosticTest` opens a probe in the checkout's real library directory (not the value the server reads, so a
wrong recorded directory fails it) and the same text elsewhere as the counterpart, which still gets `UnresolvedBinding_Kd` and
`MissingStartupBody_Kd`.

**Argument.** SPEC §23.4 leaves which units the server checks, and when a document forms an implicit project, implementation-defined;
with no unit the server makes no claim about the file, and every unit it does check still equals `kimi check`. The review confirmed that
`Discover` is the only constructor of server units (Hover, code actions, publication and the Test unit all derive from its units) and
accepted the design with the conditions written above. Its limits: a library file of another checkout than the one the server was built
from is still checked as a user program, and library sources get no edit-time diagnostics.

**Rejected identity I2,** content equality with an embedded source: it flips to the 943 records on the first keystroke and on every file
changed since the server's build.

**The owner rejected I1** (O-780: 「(I1)は単にエラーを隠すだけなので、到底受け入れられない。」, "I1 only hides the errors, so it is not
acceptable at all"). A library author would see nothing, not even the syntax error of a half-typed edit, while `kimi check` on the same
file reports errors.

## 3. Option A, the recommended design: `src/Kimi/Library/Library.kimiproj` with `OutputKind="Kimi"`

### 3.1 The project

```text
// src/Kimi/Library/Library.kimiproj (new; the 24 *.kimi beside it are its product sources, IMPL §20.1)
Targets=
  "x86_64-pc-windows-msvc"
  "x86_64-unknown-linux-musl"
  "x86_64-unknown-none"
OutputKind="Kimi"
```

- **The setting** ([IMPL §20.2](../../impl/20-compilation-configuration.md#202-settings)): a third `OutputKind` value, `Kimi`: "the
  project defines the Kimi Kotonoha (SPEC §22.1): its product sources are its compilation's Kimi Kotonoha, in place of the compiler's
  own; it has no startup and no artifact". IMPL §20.1's "A Project defines one Application or Library" becomes "one Application, Library
  or Kimi Kotonoha". `OutputKind` already decides what a project defines and its startup rule (`Binding.CheckStartup(OutputKind)`); a
  separate Boolean would be a second decider with an invalid combination (`Application` and Kimi). `OutputKind` is in Build's published
  API ([COMPILER_ARCHITECTURE](../../dev/COMPILER_ARCHITECTURE.md) P13), so the value is a vocabulary entry needing owner approval.
- **Configuration:** a whitelist, not a list of forbidden settings (an open family): `Targets`, `OutputKind` and a `LangVersion` equal to
  the compiler's; every other setting is one configuration note in `DependencyConfiguration.Validate` (COMPILER_ARCHITECTURE "Project
  configuration rules"). The embedded freeze prepares with Debug off and no settings (`KimiLibrary.Process.cs:81-86`); the Kimi unit's
  check is fixed to the same preparation, or the design states how a Debug check relates to the embedded freeze.
- **Commands:** `check` takes the project; `emit`, `build`, `run`, `test` and `pack` reject it as an Input error naming the OutputKind
  (as `build --Manifest` rejects a Library). The server's Test unit for it gives what `kimi test` gives, by the same OutputKind row:
  `Discover` plans a Test unit for every loaded project (`WorkspaceCheck.cs:724-731`).

### 3.2 How the check builds the library

`Project.Load` reads `OutputKind="Kimi"`. The project's compilation gets **no source module** and is given, through the existing seam
`Compilation.UseLibrary` (`Compilation.cs:137-145`, which the freeze compilation already uses), the library made by the one constructor
over the project's documents, an open document's text replacing its file (SPEC §23.4). `Compilation.Check` runs unchanged in shape: Bind
runs the library pass (the library is neither frozen nor refused, `BindsLibrary`, `Binding.Passes.cs:79`), and `FreezeLibrary` freezes
or refuses it. Refused, its records are the unit's own Language records (C3 below); frozen, the analysis takes the library module as a
root (C4) and publishes its MIR records. The startup rule for `Kimi` is the Library rule. Nothing reaches `Of`.

`#Lang`, `#Intrinsic` and bodiless declarations need no parser or Binding change: the sources are parsed into
`Kotonoha.ForKimiLibrary`, so `AttributeKoto.Classify` already recognizes them.

**User projects** keep the embedded library: their compilation is given none and reads `Of(target)` (`Compilation.cs:452`). An edit of
`src/Kimi/Library` reaches user units only through a rebuild of the compiler, as today.

**Hover:** a compilation that made its library keeps its own hover anchors (`Compilation.Hover.cs:15-17`), and the server adopts the
unit because the project includes the document (`LspSession.Hover.cs:50-66`). **Test presence:** a compilation with no source module is
Unknown today (`AnalyzesNoModule`, `CheckService.cs:108-114`); for a Kimi unit it reads the library module. **Discovery:** unchanged;
`Discover` finds `Library.kimiproj` among the document's candidates and makes its Product unit (`WorkspaceCheck.cs:703-721`).

**The compiler build:** `Kimi.csproj` keeps embedding `Library\*.kimi` (a `.kimiproj` is not embedded) and `KimiLibraryShapeTest`
keeps gating the embedded copy. Added: one Fact that `kimi check src/Kimi/Library` is Completed with no record and that the library is
accepted by `KimiLibraryShapeTest`, which with C1's one source set ties the project to the embedded freeze; and the server regression
(opening a library file publishes no record).

### 3.3 The parts the check needs

These parts are the real work; options B and C need them too.

| Part | Today | Needed |
| --- | --- | --- |
| **C1** sources as input (Binding: `KimiLibrary`) | the 24 embedded resources in a hand-written order (`KimiLibrarySources.cs:14-40`); the contract forbids "a second constructor or freeze path" (`KimiLibrary.cs:34`) | the **one** constructor takes its source set (path, text): `Of` passes the embedded set, a Kimi unit its own documents. Same freeze path (`Unfrozen`, the library pass, `FreezeLibrary`); `Of`'s process cache stays the embedded library's only. One published fact, the library's **source origin** set by this input, is the only thing C3, C4 and test presence read; `OutputKind` is read only by `Project` and the command and startup rows |
| **C2** catalog failures as records (Binding) | a malformed or duplicate `#Lang` (`KimiLibrary.cs:411`), an unknown `#Intrinsic` (:445) and a missing required row (:511) throw as compiler defects | for every library, every catalog failure a source can reach is a located, typed record of the library's refusal; C3 alone decides its code. Typing `#Lang("Itera` gives a record, not a Faulted check. Existing codes where their meaning holds (candidates: `UnresolvedBinding_Kd` for an unknown Name, `DuplicateBinding_Kd` for a second `#Lang` of one Name); a missing or misshapen required row ("compatible", SPEC §22.1) needs one new code or `Unsupported_Kd`. The constructor dereferences catalog symbols at once (`KimiLibrary.cs:68-77`), so a missing row must refuse **at construction**, before any library pass: a second refusal point. The unit's design starts with the family sweep of construction-reachable throws (`KimiLibrary.cs:288` is an enum arm no source reaches) |
| **C3** records under their own codes (Core publication) | `PublishRefusal` publishes every refused-library record as `InternalInvariant_Kd`, plus the refusal's own (`Compilation.Publication.cs:151-159`) | one rule: a refused library's records are published under their own codes, without the refusal's own `InternalInvariant_Kd` (:158), exactly when its sources are the unit's; otherwise as today (the compiler's own library stays a broken build). `LibraryLayer.Refused.Records` already hold code and requirement (`LibraryLayer.cs:68`) |
| **C4** every library body analyzed (MIR analysis) | the root range is the source modules' (`Compilation.Pipeline.cs:220-230`); library bodies only as reached instances; a refused library runs no MIR (:150-153) | the unit's roots include the library module (`SyntaxTable.LibraryModule + 1`, which `MirAnalysis.Run` supports, `MirAnalysis.cs:94-96`, and `KimiLibraryShapeTest.TheLibraryCollectsWithoutRecords` uses). This runs in the Kimi unit's own freeze compilation, never detached (`Freeze` detaches, `Check` does not): a state no test covers yet |
| **C5** speed | user units freeze once per process | a whole-library check costs about 0.2 s warm and about 2 s in a fresh process (§3.4) |

Three gaps remain in C1-C5 as written; each is an owner item (§3.6):

- **g1, MIR records behind a Binding error.** With a Binding error in one library body, the refused library part is emptied ("no reader
  sees a partial layer", `Binding.Passes.cs:187-191`) and no MIR record of any other body is reported, while an Application with a
  Binding error is still analyzed (SPEC §23.1.2). Either a first stage with a STATUS limit ("a library with a Binding error reports no
  MIR record of its other bodies") and a named removal unit (the refused layer kept for the analysis, plus the root range over it), or
  that unit in scope now. Not sized.
- **g2, shapes the freeze does not check.** 29 tests of `KimiLibraryShapeTest` (for example `OptionAndResultCasesAreFixed`,
  `RuntimeLayoutsAreFixed`, `ContractShapesAreFixed`) check required-row shapes the freeze never runs, so the Kimi unit can accept a
  library the compiler build rejects: a verdict that is not the library's real one. An edit that breaks such a shape (swapping
  `Option`'s cases) may give Internal errors or wrong records instead of a Language error. Either a STATUS limit with a removal unit
  (required-row shapes as Language records, extending C2's codes) or in scope now. Not sized.
- **g3, Warnings refuse the library.** `FreezeLibrary` refuses on any record, Warnings and lints included (`Binding.Passes.cs:226-233`),
  and `Accepts` needs a complete Binding (`Compilation.Generation.cs:48-49`), so under C3 a Kimi unit with only a Warning would be
  rejected without an Error, against [SPEC §23.2.2](../../spec/23-compiler-services.md#2322-results-and-acceptance). Forms: **W1** the
  freeze refuses only on an Error, for every library; the library pass's Warnings are kept for the Kimi unit's publication and the
  embedded library's are gated by the added Fact (the review's choice; its feasibility, given that `FreezeLibrary` takes the Binding
  partition by `TakeLocated` and the program pass's reset empties the lists, was not yet ruled). **W2** the Kimi unit adds one Error
  (a new code) for a warning-refused library.

Order of sources: freezing the 24 sources in the hand-written order, in ordinal name order (the order a project lists its sources) and
in reverse name order succeeds without refusal for all three targets, so acceptance does not depend on the order. That does not show
that behavior is unchanged: either the order change is its own commit with evidence (MIR and generated code unchanged, the library
goldens), or the order stays (the tie needs the same set, not the same order).

### 3.4 Measurements

- Freeze of the embedded library: the first in a process takes 1.49 s (cold JIT); in steady state the library's construction and parse
  take 8.6 ms (median) and `Freeze` (the library pass and the detachment) 78 ms, 87 ms in all. Each freeze allocates 17.4 MB; a frozen
  library retains about 8.7 MB.
- Every library body analyzed with the library as root (MIR build, analysis and collection, 118 roots): first 477 ms, steady state
  106 ms. This ran in a reading compilation over the frozen, detached library; C4's undetached form is to be measured in its unit.
- So a whole-library check is about 0.2 s warm and about 2 s in a fresh process, about 100 times a small user unit; acceptable behind
  the server's quiet period.
- An edited `Iteration.kimi` (adding `group G2179Probe` / `    func bad() -> i32 => "x"`) freezes **refused** with one typed record,
  `TypeMismatch_Kd` at `[3376..3379)` (69:26): the freeze already finds the Language record, which every reading compilation then
  publishes as `InternalInvariant_Kd`.
- `kimi check src/Kimi/Library` today: an Input error, "No solution or project files found in directory", exit 1.

### 3.5 Example, before and after

```kimi
// src/Kimi/Library/Iterator.kimi, unchanged, opened in VS Code
/// An iterator whose item Type is independent of an individual next call.
#Lang("Iterator")
public contract Iterator: LendingIterator
    /// The complete Type delivered by every successful next call.
    associate Item
```

| Case | Before (baseline) | After A |
| --- | --- | --- |
| Editor, `Iterator.kimi` | `UnresolvedBinding_Kd` 2:2 (`#Lang`), `MissingStartupBody_Kd` 1:1 | no record (the library project is accepted); Hover on `LendingIterator` shows its declaration and documentation |
| Editor, `Core.kimi` | 290 records | no record |
| `kimi check src/Kimi/Library` | Input error, exit 1 | Completed, accepted, exit 0: the same unit the editor shows |
| Edit `Iteration.kimi`: add `group G2179Probe` / `    func bad() -> i32 => "x"` | editor: user-program records, the edit's among them; after a compiler rebuild every user unit gets `InternalInvariant_Kd` at `Iteration.kimi` | editor and `kimi check src/Kimi/Library`: `TypeMismatch_Kd` at `Iteration.kimi` 69:26, exit 1; user units unchanged until a rebuild (then `KimiLibraryShapeTest` fails and every user unit publishes `InternalInvariant_Kd`, as today) |
| Edit: `#Lang("Iterato")` | user-program `UnresolvedBinding_Kd` | C2's record at the literal, no Faulted check |
| `kimi check src/Kimi/Library/Iterator.kimi` | IMPL §20.3.1 one-file Application: 2 records | unchanged: a selected `.kimi` forms its own implicit project, as `kimi check App/Main.kimi` does beside `App.kimiproj`; kimi-ext's Check, Build and Run use the project once one exists (README.md:359) |

### 3.6 Approvals, units and risks

Owner approvals (IMPL changes need an explicit revision and an independent review):

- **(a1)** IMPL §20.2's `OutputKind` value `Kimi`, §20.1's sentence, §20.3's command behavior (check only) and the configuration
  whitelist.
- **(a2)** IMPL §21.3.4 (or §20.1) documents SPEC §22.1's implementation-defined acceptance: "this compiler accepts a Kimi Kotonoha other
  than its own only as a Kimi project's own check unit; every other compilation binds its own".
- **(a3)** C2's codes: one new code, or `Unsupported_Kd`, for a missing or misshapen required row.
- **(a4)** g1 and g2: first stages with STATUS limits and named removal units, or both in scope now.
- **(a5)** the `KimiLibrary` contract amendment as a DECISIONS entry (sources as input, the construction-time refusal, the source
  order), and the Library policy `src/Kimi/Library/README.md`, whose lines 10-11 and 43 tell authors to add files to `Sources.All`.
- **(a6)** g3: W1 or W2.

Units (a Major; behavior-preserving restructuring first):

| Unit | Content | Area | Source lines |
| --- | --- | --- | --- |
| U1 | restructuring: the constructor takes a source set; the hand-written list replaced (or kept, §3.3's order) | Binding (`KimiLibrary`) | about 40 |
| U2 | C2: catalog failures as located records, construction-time refusal | Binding | 80-120 |
| U3 | `OutputKind="Kimi"`: the `ProjectFile` value, the whitelist, `Project` giving the compilation its library and no source module, command rejection, the Test unit row | project configuration | 80-120 |
| U4 | C3 publication by source origin, C4's root range, test presence; measure C4's undetached form | Core publication, MIR analysis | 40-60 |
| U5 | `Library.kimiproj`, the CLI and server Facts, IMPL, STATUS and README text | tests, documents | - |

About 250-350 source lines in all, before W1 and the removal units of g1 and g2. Order: U1; then U2 and U3 in parallel; U4 after both;
U5 last.

Risks:

- **r1 stale embedded copy.** User units see the library the compiler was built from, the Kimi unit the edited one; STATUS names it.
- **r2 freeze verification reachable by an edit.** `FreezeLibrary`'s remaining throws (a rerun request, incomplete query states, an open
  verification, an unsettled conformance path, a failed premise without a record; `Binding.Passes.cs:219-257`) stay compiler defects,
  but an edit can now reach them: such an edit gives a Faulted unit in the editor until the defect is fixed. Today only a compiler build
  reaches them.
- **r3 speed:** about 0.2 s per library check warm, 2 s on the server's first check (§3.4).

### 3.7 The interaction with the freeze

Most of A's cost is in the freeze, whose contract (`KimiLibrary.cs:13-35`) assumes the library is a compiler-build constant:

- C1 changes the one constructor's input; the contract's "no second constructor or freeze path" holds only because the Kimi unit reuses
  the same path, outside `Of`'s cache.
- C2 adds a refusal at construction, amending "no second check of the library's records beside FreezeLibrary's".
- C3 makes the refusal's publication depend on who owns the sources.
- g3 (W1) changes when the freeze refuses, for the embedded library too.
- g1's removal keeps a refused layer readable by the analysis, against "no reader sees a partial layer".
- C4 analyzes in an undetached freeze compilation, and r2 makes the freeze's internal checks reachable by edits.

## 4. Options B and C

### 4.1 B: the compiler's own library directory forms the Kimi unit, without a project file

The build records the directory it embeds (I1's assembly metadata); a document or input in that directory forms an **implicit Kimi
project** over every `*.kimi` there, in `Discover`'s implicit branch (`WorkspaceCheck.cs:735-754`) and in IMPL §20.3.1's implicit
project (`Project.Load`, the one load for every entry, DECISIONS R9-M30). C1-C5 and g1-g3 as in A; no `.kimiproj` and no `OutputKind`
value, but a path rule.

| Case | Before | After B |
| --- | --- | --- |
| Editor, `Iterator.kimi` (server built from this checkout) | 2 records | no record; Hover as in A |
| Editor, the same file in another checkout or worktree | 2 records | 2 records (another directory) |
| `kimi check src/Kimi/Library` | Input error | accepted, only with a `kimi` built from that directory |
| `kimi check src/Kimi/Library/UniqSlice.kimi` | 20 records, G2181's two `InternalInvariant_Kd` among them | the whole library unit, accepted: G2181's manifestation leaves the CLI (the defect stays) |

Approvals: an IMPL §20.3.1 exception (a path inside the compiler's recorded library directory forms the implicit Kimi project) and
(a2)-(a6). Size about the same as A. Risks: A's, plus a verdict that depends on which binary runs (nothing in the directory says it is
the Kimi Kotonoha, against Local Reasoning); a relocated or packaged compiler matches no directory; a second way to form the unit A's
explicit file would also give. B fails G1 outside the server's own checkout and G2 for any other `kimi`.

### 4.2 C: user projects bind a Kimi project as their `Kimi` (A extended)

A's `Library.kimiproj`, plus a setting any Application or Library may write to bind that Kimi project's sources as its Kimi Kotonoha
(SPEC §18.4.1's reserved reference name `Kimi`; SPEC §22.1's implementation-defined acceptance):

```text
// samples/Probe/Probe.kimiproj
Targets=
  "x86_64-pc-windows-msvc"
OutputKind="Application"
Kimi="../../src/Kimi/Library"     // new setting: the Kimi project this project binds as its Kimi Kotonoha
```

```kimi
// samples/Probe/Main.kimi; countItems was just added to src/Kimi/Library/Iteration.kimi and is in no compiler build yet
let n = Kimi.Iteration.countItems([1, 2, 3])
Console.writeLine("counted")
```

Library files behave as in A. In addition every referencing project is checked, built and run against the **edited** library. Before:
`UnresolvedBinding_Kd` at `countItems` in the editor and in `kimi check samples/Probe` until the compiler is rebuilt. After: accepted in
both, and `kimi run samples/Probe` runs the edited library's code.

Approvals: A's, plus the IMPL §20.2 setting `Kimi` (a path to a Kimi project); the referencing unit's inputs include the Kimi project's
sources (as dependency content, SPEC §23.2.1); a packed project may not set it (IMPL §20.5); its build records name it. Units: A's five,
plus the reference and its validation (about 100 lines), the compilation's library choice from the reference with no process cache or
one keyed by the sources' snapshot (60-100), the server's dependency of the referencing unit on the Kimi project's open documents
(about 60), and build and run of a referencing project with native fixtures: about 500-650 source lines. Risks: A's, plus a freeze per
check of every referencing project unless cached (about 0.1 s warm each), generated code resting on a library the compiler's own tests
never gated (g2 reaches code generation), and a second library per process in the server.

## 5. Methods considered and rejected

- **The server binds the on-disk library for every unit** (a development mode): the editor's user units would differ from `kimi check`
  (SPEC §23.4); an editor-only mode deciding acceptance.
- **A user `OutputKind="Library"` project over the 24 files, or the server checking an unowned file as an implicit Library** (the
  owner's counter-proposal before the study: the server defaults to an implicit Library, the build to an implicit Application). It drops
  only `MissingStartupBody_Kd` (24 of 943): `#Lang`, bodiless declarations and re-declarations are Language errors in any user project.
  It also splits the editor from the build for ordinary files: a top-level script (`let name = "Kimi"` / `Console.writeLine(...)`, no
  `.kimiproj`) is accepted as an implicit Application but gets `LibraryRuntimeBody_Kd` 1:1 as a Library.
- **I1** (§2): rejected by the owner. **I2** content identity (§2): flips on edit and on a stale build.
- **Excluding library paths in kimi-ext's `documentSelector`, or dropping `MissingStartupBody_Kd` and `UnresolvedBinding_Kd` for such
  files in the server:** an editor-only exclusion or suppression, a symptom fix; the other 919 records stay.
- **A "library unit" whose result is `KimiLibrary.Of(target)`'s records:** not a SPEC §23.2.1 check unit (no project, no equal `kimi
  check`), and stale against an edited document.
- **The library's files as read-only virtual documents** (`compiler://Kimi/...`, Hover and navigation from user code into the embedded
  library): useful later for user code, but it checks nothing the author edits.

## 6. Comparison

| | A: `Library.kimiproj` (`OutputKind="Kimi"`) | B: implicit by the build's directory | C: A plus `Kimi=` in user projects |
| --- | --- | --- | --- |
| Library files in the editor | real records and Hover (G1-G4), with g1-g3 settled | the same, only for the server's own checkout | as A |
| `kimi check` equal to the editor (SPEC §23.2.1) | `kimi check src/Kimi/Library`, any `kimi` | only a `kimi` built from that directory | as A |
| Effect of a library edit on programs | after a compiler rebuild (as today) | as A | at once, in check, build and run |
| How the unit is declared | an explicit file (Local Reasoning) | a hidden path rule | explicit files |
| Changes to the freeze (§3.7) | C1-C3, g1, g3 | as A | as A, plus a library per referencing project |
| Owner approvals | (a1)-(a6) | an IMPL §20.3.1 exception, (a2)-(a6) | (a1)-(a6), a new setting, a pack rule |
| Size | five units, about 250-350 source lines, plus g1-g3's | about the same | about 500-650, native fixtures |
| G2181 | unchanged | its CLI manifestation disappears | unchanged |

**Recommendation (the study and the review): A**, staged U1, then U2 and U3, then U4, then U5, with g1 and g2 as STATUS first stages
with named removal units unless the owner takes them in scope, and W1 for g3. A is the owner's direction and the smallest form that
meets every part of the goal: the library sources become a real project's product sources (G1), found by the server's existing
discovery, checked by the same unit on the command line (G2), with real records under their own codes from the freeze the compiler
already runs (G3), and Hover from that unit's own anchors (G4). It reuses the one constructor, the one freeze path, the `UseLibrary` seam
and `AttributeKoto.Classify`'s existing rule. B gives the same records only for the server's own build and hides the rule in a path. C
adds real value for library authors but doubles the size and puts generated code on an ungated library; it was to be the recorded next
step after A.

The owner cancelled G2179 at this point, before any approval: the cost (§3.6, §3.7) exceeds the gain (「ゴメン、やっぱり得られるものより
コストが大きいから、中止にしましょう。Freeze処理との兼ね合いもあるし。」, "Sorry, the cost is larger than what we would gain after all,
so let us cancel it; there is also the interaction with the freeze").

## 7. What remains open after the cancellation

- **Editor behavior is unchanged.** A library source opened alone still forms an implicit Application and gets the records of §1.3;
  `kimi check src/Kimi/Library` stays an Input error and `kimi check <library file>` keeps IMPL §20.3.1's verdict. No code, DECISIONS
  entry, IMPL text or STATUS row was changed for G2179.
- **G2181 stays its own PLAN row.** Its reproducer is a standalone program, not a library file: `#Foo` / `struct S<T>` /
  `    func f(p: raw/T) -> isize` / `        unsafe` / `            let e = p[0]@ref` / `        return 0` gives `InternalInvariant_Kd` at
  `p[0]` beside SPEC §6.7's error for the unknown Attribute. Its library manifestation is `kimi check src/Kimi/Library/UniqSlice.kimi`
  (two `InternalInvariant_Kd` at 48:27 and 55:27, `self.storage[key]@ref` and `...@uniq`). No option here fixes it.
- **To restart:** re-verify the citations and measurements at the new baseline; settle the owner items (a1)-(a6) with the example of
  §3.5, sizing the removal units of g1 and g2 and ruling W1's feasibility first; then U1, which is behavior-preserving and could land
  alone.
