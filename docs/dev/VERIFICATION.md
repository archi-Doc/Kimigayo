# Verification workflow

## Continuous integration

`.github/workflows/test.yml` runs only on pushes to `main`, including merge updates, as recorded in [SETTLED.md](../SETTLED.md#running-full-ci-before-integration-into-main). Ubuntu checks the
managed solution with warnings as errors. Windows uses the ordinary Session verifier for all functional/allocation
regressions and every regenerated native fixture at O0/O2, then runs the native-worker PowerShell regressions, CLI
integration, and extension unit/integration tests with the managed compiler. The `kimi` job publishes `kimi.exe` (NativeAOT)
with `scripts/build-kimi.ps1` and its product check. `linux-elf-build`
builds the Linux programs (`tests/linux-elf`) and the natively verified milestones on Windows with `scripts/build-linux-elf.ps1`,
and `linux-elf` runs them on `ubuntu-latest`, printing the kernel. These jobs run beside the others, so each failure is reported
on its own.

The Windows job downloads the adopted LLVM archive only on a toolchain-cache miss, checks its pinned SHA-256, extracts it
and calls the backend setup script with `-LlvmRoot <the extracted archive>`, which also builds `tatara.dll`; the cache key
covers `profile.json`, `setup.ps1`, the backend's sources and builders (`src/backend/windows-x64/src/**`, `build.ps1`,
`kernel32.ps1`) and `src/Tatara`, so a change to any of them reruns setup, which must reproduce the committed libraries.
Explicit toolchain verification checks cached installations too.
The archive fetch is one composite action, `.github/actions/llvm-archive`, which publishes the extracted root as its output:
the Windows job runs it on a toolchain-cache miss, the `kimi` job on every run. A red `kimi` job is the Back's to
answer; a break from a `src/Tatara`-only change is found at the next `main` push, not in its window. The job checks the
runner's SDK (setup-dotnet 10.0.x), not a local one.
Update the archive version and digest together with an adopted profile change. Logs, source manifests and result records are uploaded even
when a later step fails. A configured lane is not evidence of a successful hosted run; inspect that run's results.

## Verification scope

Select checks by the files and behavior changed. Mixed changes combine the applicable rows; documentation accompanying
an executable change does not make that change documentation-only.

| Change | Completion checks |
| --- | --- |
| Documentation only | Review diffs and affected references. Do not run builds, tests, native fixtures or milestone harnesses. |
| Compiler, Kimi library or compiler tests | Unit verification of the related checks (library changes add `KimiLibraryShapeTest`) with relevant native fixtures and milestones, all selected explicitly, plus the common `ArchitectureRulesTest` that Verify adds; a successful Session at the end of the working session. |
| Benchmark or Playground code | Session verification, including the whole-solution build, before completion; execute the affected scenario or relevant fixed-condition measurements. |
| Verification scripts, CI or other tooling | Related script regressions and affected build/execution paths. Native-runner changes require `NativeFixtureRunnerTest.ps1`. Changes affecting the managed build or test pipeline also require Session. A local check does not certify a hosted CI run. |
| VS Code extension, including its build/distribution scripts | Follow [the extension instructions](../../src/kimi-ext/AGENTS.md). |

Keep the selected checks and their results in the commit and `artifacts/verify/`; do not run unrelated suites merely
because a non-documentation file changed. Performance changes retain the measurement requirements below. NativeAOT
still requires explicit instruction.

## Code rules

The Code Rules Analyzer, its configuration/baseline and CompilerSizeBudgetTest were removed in
`2e341155`. DECISIONS CR-R1 retires their Report, SARIF-marker and commit-approval workflow.
`verify.ps1` still builds nonincrementally with warnings as errors, validates every requested
test selector against the new assembly, rejects zero executed tests and a requested selector
that executed none, and checks source/NuGet input stability. An unconfigured semantic comparison appears as a skip in
both the summary and result XML. Every other skip fails verification. `verify-commit.ps1` still
requires a successful run and exact committed inputs.
`ArchitectureRulesTest` retains its existing no-growth assertions and joins every Unit selection.

The structure, dependency and vocabulary rules in COMPILER_ARCHITECTURE remain review
obligations; code size has no caps (DECISIONS Q5). Report net size changes and exceptions in
commits/artifacts; do not claim automated coverage for the removed analyzer.

## Feedback and completion

During edits, build the test project incrementally and run the relevant methods. These commands do not establish warning-free completion:

```powershell
dotnet build tests/xUnitTest/xUnitTest.csproj --no-restore -c Release
dotnet tests/xUnitTest/bin/Release/net10.0/xUnitTest.dll -method XunitTest.FunctionCodegenTest.OnlyRuntimeReachedBlocksAreGenerated -failSkips
```

Choose an existing method from the test source or runner discovery (`-list methods`). For fast functional feedback within a class, use `-class <class> -trait- Purpose=Allocation`. Direct runner selections of a moved allocation method use `<outer-class>+AllocationTests.<method>`.

Before a formal run, Verify's build flags catch analyzer and StyleCop failures in minutes; the result is feedback, not evidence:

```powershell
dotnet build tests/xUnitTest/xUnitTest.csproj --no-restore --no-incremental -c Release -warnaserror -p:EmitCompilerGeneratedFiles=false
```

At Unit completion, `scripts/verify.ps1` builds the test project and its Kimi dependency non-incrementally with warnings as errors. At Session completion it builds the entire solution, including Benchmark and Playground, then runs all managed regressions. Both modes retain the installed build analyzers and warnings-as-errors policy. Changes to Benchmark or Playground need the Session build before completion. Neither mode runs NativeAOT.

The build uses parallel project builds and the shared compiler server; the script regressions run while it compiles. Tests run up to eight collections at once (`-TestParallel`). The test host uses Server GC without dynamic heap-count adaptation and with a 64 MB gen0 budget per heap (`xUnitTest.csproj`): under the workstation GC, raising the threads from 4 to 14 made each test 2.7 times slower, so the run shrank only from 756 s to 622 s.

```powershell
./scripts/verify.ps1 -Class DeferredEmissionTest -Fixtures 'Deferred*.ll'
./scripts/verify.ps1 -Class XunitTest.DeferredEmissionTest -TestPurpose Allocation
./scripts/verify.ps1 -Mode Session
```

Unit Verify adds the common compiler check `ArchitectureRulesTest` to every class or
method selection, once; the purpose filter applies to them too. Purpose-filtered runs such as the allocation example
supplement, rather than replace, the remaining required checks. Commit each unit after its checks pass, associate the
evidence (below) and push; run the final Session at the end of the working session. A unit that lands in a window runs no Session of its own: the
window's Session is its final Session (DECISIONS Q20). Ordinary Verify does not check
native-toolchain identity: check it at setup/update or with `-VerifyToolchain`. CLI tests use `run --no-build` for
built CLI artifacts, except when testing automatic builds.

For the last unit, a successful Session can replace a separate Unit run if it verifies the same source/configuration
and covers every required Unit check. Session runs all managed regressions, but native fixtures and milestones still
need explicit `-Fixtures` and `-Milestone` arguments. Include any required diagnostic snapshot or other additional checks
as well; external checks remain required. An unselected check is not covered merely because the mode is Session.

Prepare implementation, tests and affected documentation first, run the combined final verification, then commit,
associate the evidence as described below and push. Record that the Session also satisfied the final Unit. Do not repeat
either mode solely to obtain a second mode label. Missing checks must pass against the same inputs; changes to covered
inputs invalidate their evidence and require reverification. PLAN/history bookkeeping retains the manifest exception below.

Verify accepts both `ClassName` / `ClassName.Method` and their fully qualified forms; short names use the repository's `XunitTest` namespace. A wildcard `*` may occur at the beginning or end. Invalid pattern syntax is rejected before building. Verify expands outer selections to include nested `AllocationTests`, so focused selections retain their allocation coverage.

After the build, Unit verification discovers methods from that exact assembly, checks **every** requested class and method, and records the effective selection in `selected-methods.json` before running tests. A misspelled selector cannot be hidden by another selector that matches. Class selections are ORed, method selections are ORed, and those two groups intersect; the runner also applies the purpose filter. The common checks join each nonempty group, as `Class.*` among methods, so they add to the selection rather than narrowing it. Discovery never checks an older assembly against newly edited test sources. Both zero-method and zero-executed-test selections fail. After the run, every requested class and method must also match a test the run executed, read from its per-test results (`tests-*.xml`), even when the common checks or another selector execute tests: a selector fails when it matches only Explicit methods, which discovery lists and xUnit reports Not Run, or when the class/method intersection or the purpose filter leaves it no test.

R4's MIR-builder merges run the default checks and select the affected native families and O2 kernels (DECISIONS R5-M8, ask A-10).

A unit that the A5 step 2 plan marks +cen (DECISIONS R4-M74, OQ1) also runs the census test that the plan's unit 2x-T1 adds (its prerequisite, plan §4): no problem of any MIR analysis in the library and the 44 milestone programs (DECISIONS R4-M12), the 31 `tests/mir` goldens or the accepting `tests/diagnostics/spec-cases.json` variants. The census is `MirCensusTest`, which the normal suite runs and `-Class MirCensusTest` selects; it asserts no validator finding and no A5 problem in any program of those sets (R4-M12), and no MIR construction record and no problem of any analysis in those Binding accepts (R4-M47), and `KIMI_MIR_PROBLEMS=<directory>` makes it write each set's problems there as `census-<set>.tsv`.

`-TestPurpose All` is the default; `Functional` and `Allocation` restrict deliberate Unit checks. Session rejects either restriction, and class or method selections. Select relevant native fixtures and milestones explicitly as before. Selector rules, the common checks and optional allocation companions are regression-checked by `./tests/scripts/VerificationSelectionTest.ps1`.

## Source identity and commit association

Verify writes `inputs-before.json` and `inputs-after.json`. The manifest covers tracked and nonignored untracked files, including new source files, configuration, scripts and specification documents. It excludes `docs/proposals/` and `docs/archive/` (not authoritative compiler input; the archive holds `PLAN_HISTORY.md`) and `docs/dev/PLAN.md` (post-verification bookkeeping); ignored build outputs are excluded. Restored `obj/project.assets.json` and NuGet-generated project props/targets are hashed separately. Changed, added or deleted inputs between the two observations fail the run, even if its tests passed. Keep the no-source-edits rule: endpoint comparison does not detect a transient edit that is reverted between observations.

Each source entry records SHA-256 of the actual bytes and the Git-normalized blob identity. After committing a unit verified by Unit or Session Verify, associate its evidence with the commit before pushing:

```powershell
./scripts/verify-commit.ps1 -Evidence artifacts/verify/<run> [-Commit HEAD]
```

The association requires a successful Verify summary and exact path/blob equality with the committed tree under the same manifest policy; missing untracked inputs and additional committed sources fail. `commit-match.json` records the full commit and manifest hash. Git line-ending/filter normalization is explicit: it is not a claim that a checkout's raw bytes equal a commit's bytes. Later PLAN/history bookkeeping can share the same verified source manifest. The manifests are evidence, not an isolated or hermetic build: SDK/runtime, external package contents and tools outside the repository remain external; use `-VerifyToolchain` for the separately recorded native-toolchain identity check. Manifest and commit-matching regressions run with `./tests/scripts/VerificationInputsTest.ps1`.

## Behavior-preserving commits

A restructuring commit (AGENTS, Implementation Design) shows that behavior is unchanged against the run of the commit
before it, on the same inputs and configuration:

- the diagnostic snapshot: `-DiagnosticSnapshot -DiagnosticBaseline <previous run>/diagnostic-snapshot.json`, which must
  report no difference;
- the semantic snapshot: `SemanticSnapshotTest` with `KIMI_SEMANTIC_SNAPSHOT=check` against the previous baseline
  (`KIMI_SEMANTIC_BASELINE`), with `KIMI_SEMANTIC_HIR=1` and `KIMI_SEMANTIC_MIR=1` when Binding or MIR code changes;
- the generated IR: `./scripts/compare-fixtures.ps1 -Baseline <previous run> -Candidate <run>` reports the `.ll` files
  under `fixtures-<Configuration>`, their expectation sidecars and the native results identical (regression:
  `tests/scripts/FixtureComparisonTest.ps1`); fixture IR records no checkout path, so runs from any worktree compare
  equal byte for byte.

A difference means the commit changes behavior: split it, or treat it as a behavior change with its own tests. Do not
compare `Kimi.dll` bytes instead: its informational version embeds the commit id (`0.1.1+<commit>`) and its PDB path
depends on the worktree, so the DLL changes between commits even when behavior does not.

`-O2Metrics` also writes `o2-metrics.json`: instructions and blocks per `define` of each natively run fixture's optimized
IR (`<work>/native*/<name>.O2.ll`, so both runs' `temp/verify` work directories must remain), totalled over the whole
module and, as information, over the runtime helpers (the functions of the checkout's runtime template) and the generated
bodies; the fixtures measured in both runs ranked by candidate/baseline whole-module instruction growth, and those
without an O2 file in a run. The module is the measure because at O2 the runtime helpers are not the same text in both
runs: inlining and interprocedural constant propagation move code between them and the bodies (until 2026-10-31,
`growth` was body growth; an earlier `o2-metrics.json` keeps each fixture's `instructions`, from which module growth
follows). A fixture whose program folds to constants keeps `__kimi_start` as its only body, so it measures the runtime
helpers alone, not generated code. The metrics are information, not part of the result; R5 measured MIR code generation
against a legacy run with them (DECISIONS R5-M3).

## Shared heavy runs and bases

Sessions working in parallel on one machine share its load and their full-suite baselines (DECISIONS R4-M119). Both live in
the main checkout's `artifacts/`, which is ignored and therefore separate in every worktree: a unit in `bin/worktrees/<name>`
uses the main checkout's directories by absolute path.

A heavy run is a full Session (on any pipeline or code generator), a full `-TestPurpose Functional` run, or a native
fixture or milestone sweep; a Unit run of selected classes is not. At most three heavy
runs execute at once across the sessions. Before starting one, list `artifacts/heavy-runs/*.run` and delete those older
than four hours (stale); if three or more remain, do targeted work and check again later. Otherwise create
`<R4|BU|R5>-<unit>-<yyyyMMdd-HHmmss>.run` there, one line naming the worktree and the command, start the run, and delete
the file when the run ends, passed or failed. A script running several heavy runs in sequence keeps one file.

Every worktree reaches the main checkout's `toolchain` root through a junction, and a build of `Kimi.dll` copies that
toolchain's `tatara.dll`, the last setup's, beside it and beside the test output (`PreserveNewest`: build again after setup
changes it; a root switched to an older `tatara.dll` keeps the newer copy until a `--no-incremental` build). A native build
loads only that copy. Only a window reruns setup on it
(`src/backend/windows-x64/setup.ps1 -LlvmRoot <the pinned archive, extracted>`), after its merge and before its Session,
with no heavy run registered. A worktree whose `tatara.h` differs from the shared root's `tatara.dll` (a unit that changes
`src/Tatara`, or an older base after a window that changed `tatara.h`) gives itself a toolchain directory of its own, for
all its runs, Unit and Session included: it removes the link alone (`cmd /c rmdir toolchain`, from Git Bash
`cmd //c rmdir toolchain`; never `/s` or a recursive delete, which empties the shared root), runs setup into the new
directory, and builds Kimi again; it never runs setup through the junction. The development scripts select `-ToolchainRoot`,
else the checkout's `toolchain`, and fail while `KIMI_TOOLCHAIN_ROOT` is set (Tatara B6b4): unset it. A window that changes
`tatara.h` announces on the board that older bases fail the start check until they merge dev (or take a toolchain of their
own).

`-VerifyToolchain` runs `kimi toolchain verify` (the compiler's self-check, `toolchain.json`) and then
`src/backend/windows-x64/check-toolchain.ps1` (the development toolchain: the tools and `tatara.dll` against
`installation.json` and the catalog, `check-toolchain.log`); the summary's `toolchainVerification` is `passed` only
when both pass. Setup's last step runs `check-toolchain.ps1` on the root it wrote, and setup installs and records no
archive DLL (Tatara G1231, DECISIONS T-M11; an older setup's `supportingDlls` and its DLLs are not read). A root set up
from G1231 on has neither `windows_x64` nor that member: it serves bases from B6a on for builds, from G1231 on for
`check-toolchain.ps1` (an older base's check requires the member) and from B6b6 on for the native fixtures and the other
scripts that linked the root's libraries. Existing roots, the shared one included, keep their files (setup deletes nothing). `src/backend/windows-x64/test-toolchain-verification.ps1` tests
`check-toolchain.ps1` and takes no `-Configuration` (it runs no compiler); its rows check, in turn, one root it makes
(`artifacts/verify/toolchain/<guid>/toolchain`, removed at the end), whose tools and DLLs are hard links to the toolchain's
(never written; a hard link needs the toolchain's volume) and whose `installation.json` is a copy, the only file the rows
change.

`scripts/build-kimi.ps1 -LlvmRoot <the pinned archive, extracted>` publishes `kimi.exe` with Tatara linked in and checks the
product (CI's `kimi` job runs it on every `main` push; a unit changing the script or `Kimi.csproj`'s publish items runs it under
the tooling row, with the NativeAOT instruction in its brief); its product check includes a build of `docs/examples/Hello` by the
published `Kimi.exe` (exactly 14 bytes, empty stderr, exit 0). Tatara's objects embed the archive's absolute path, so the bytes of `tatara.dll`
and `kimi.exe` depend on where the archive is extracted: byte comparisons and start-cost runs extract it at one path.

`artifacts/verify/shared-base/<sha9>/` holds the bases of one commit, a dev commit or a branch head other units start
from: `diagnostic-snapshot.json` (the snapshot step checks its fixed corpus whatever the selection, so
`./scripts/verify.ps1 -DiagnosticSnapshot` alone, the build and that step, suffices), optionally `native-results.json` (a Session's
`native-fixtures/native-results.json`), optionally `semantic/` (`KIMI_SEMANTIC_SNAPSHOT=write`
output, with the `KIMI_SEMANTIC_HIR`/`KIMI_SEMANTIC_MIR` flags it used) and `README.txt` naming the commit, the commands, the
evidence directory and the date. Reuse an existing base for the same commit; produce a missing one and copy it there
(`mir-diff/`, the difference ledger's, ended at R6-check H10a; the last is W-17's `shared-base/382126932/mir-diff/`). Never edit a base in place: delete a wrong one whole and remake it. A unit compares
against the base of the commit it starts from; pass `-DiagnosticBaseline` an absolute Windows path (`C:/...` or `C:\...`),
since `verify.ps1` does not resolve a Git Bash path such as `/c/...`.

`test-scalars.ps1` writes `native-results.json` beside `results.json`: an environment key (hashes of the compiler's `tatara.dll`,
the backend archive, kernel32, the native build's code under `src/Kimi/Build`, the `tatara` and `build` commands and the target
profile, the runner scripts, `kernel32.def` and `profile.json`, and the deadline) and, per fixture, a key over its `.ll`,
`.stdout`, `.stderr`, `.exit` and `.observation` files, a run key over its two executables (the hash each linked record names,
which its file has), the four sidecars (`.stdout` to `.observation`), the run scripts (`test-scalars.ps1`,
`test-scalar-fixture.ps1`, `test-scalar-process.ps1`, `expected-output.ps1`) and the deadline, its status and when it last
executed. `verify.ps1 -NativeReuse <base>/native-results.json` (the runner's `-ReuseResults`) takes the base's entries with status
`passed` and an execution within `-ReuseHours` (24): a fixture whose environment and fixture keys equal its entry's is neither
built nor run; every other fixture is built, and one whose run key then equals its entry's, executed within half of `-ReuseHours`
(12), is not run (DECISIONS Q16). A reused fixture keeps its entry's execution time and log, so each fixture runs at least daily,
again at a rebuild 12-24 h after its last execution, and at once when its executables, sidecars, run scripts or deadline change.
The success line reports the split (`N fixtures run, M reused (K of them built; ...)`); a base without the file, or with entries
written before run keys, means every built fixture runs. The keys do not see machine load or the inherited environment, so a
flaky observation or deadline failure can stay hidden for up to a day.

## Specification acceptance and support boundaries

Derive expected acceptance and rejection from the owning SPEC rules before selecting an implementation path. A specification-valid form that currently reports Unsupported is an implementation boundary, not a language rejection. Name and record that boundary with its PLAN owner. When implementing it, replace the temporary rejection with native acceptance and retain the independently invalid counterpart; a passing Milestone Program alone does not close neighboring implementation work.

For acquisition, borrowing and calls, choose the applicable rows below when defining a unit's tests. Exercise each distinct compiler path and each relevant semantic interaction; do not generate an indiscriminate cross-product or duplicate whole fixtures.

| Dimension | Representative counterparts |
| --- | --- |
| Entry path | Direct entry, ordinary syntax such as a subscript, generic Contract dispatch; concrete and common Function calls where applicable |
| Stored value | Scalar, Tuple or named aggregate; Copy and Non-Copy; reference held directly or inside Option/pattern bindings |
| Access and dependency | Shared/exclusive paths; storage slot versus stored referent; independent inputs even when their Origins are equal; child Loan ending before or after a parent operation |
| Execution | Source evaluation order, one selector evaluation, zero-sized values, Move, exactly-once cleanup, abandoned arguments and independent errors |
| Reuse and publication | Reanalysis with retained capacity, failed-request recovery, exact source/configuration evidence, relevant CLI/LSP records and strict allocation checks |

Acquisition has one authority in SPEC §3.5; a returned reference follows §7.1 and §13.5.5, and indexing §4.7.1. Origin compatibility does not establish Loan identity or access authority (§15.3.5–7 and §15.6). Read those contracts together instead of introducing container-specific borrow exceptions. Record unresolved interactions in PLAN §7 and STATUS rather than broadening a completion claim.

For duration-bound sessions, record implementation start, the last unit's start, verification completion and final documentation separately. Report actual total elapsed time, including required verification after the unit-work deadline. Keep failed runs and superseded experiments with the successful evidence; do not use a serial retry or extra warming to certify a failed parallel allocation check; the helper's discarding of a window whose pooled allocations follow trims (below) is a validity rule of the measurement, not such a retry.

## Writing tests

Test code is reviewed and maintained like compiler code. Each case should add coverage that no existing case provides.

- **Placement.** Add a case to the class that already owns the feature; find it through the representative tests in [CODEMAP.md](CODEMAP.md) or by searching for the diagnostic code or SPEC section. Prefer a new `[InlineData]` row on an existing theory when the assertions are the same. Create a new class only for a feature without an owning class, and name it after the feature, never after a fix unit or issue.
- **Analysis entry points.** Run and read analysis and generation through `Compilation` (`Analyze`, `Analysis`, `Problems` with `SyntaxOf`, `ReportAnalysis`, `Generate`), never through `Ownership` or `Emission`. A Comparison Loan conflict or an unproven Origin, each reported under several codes, is matched with `IsLoanConflict` or `IsUnprovenOrigin` (`CompilationTestHelper`). `ArchitectureRulesTest` counts the reads of the old path's structure that remain until the stage that replaces them.
- **Shared helpers.** Use `CompilationTestHelper` (`Parse`, `BindSuccess`, `Reload`, `WriteIr`), `DiagnosticCorpus.Check`, `TestDiagnostics.Of`, `MinimalEmissionTest.Analyze`/`Describe`, `ScalarEmissionTest.EmitFixture` and `AllocationMeasurement.Measure`. Do not copy a helper or an inlined `Reload` round trip into a test class; extend a shared helper, or move a helper needed by two classes into a shared file.
- **Semantic facts.** Read Binding facts of a node through `SemanticQueryTestExtensions` (`TypeOf`, `SymbolOf`, `CallOf`, `StateOf`, `FailureOf` and the other `Compilation.Semantics` forwards), never through Koto semantic slots; stage a state Binding would not publish only with its `SetType`, `SetSymbol` or `SetConversion`. `ArchitectureRulesTest` counts the direct slot references that remain.
- **One layer per rule.** Assert a rule at the lowest layer that observes it. A diagnostic case checks its code, category, span and the label or Related specific to that case. Console rendering and LSP placement (`Finalize`, `DiagnosticConsole`, `WorkspaceCheck.Place`) are shared contracts covered by `DiagnosticContractTest`; repeat them only when a change affects that path or a case's own Related publication is in question.
- **Native fixtures.** Emit a fixture only when the behavior depends on generated code: runtime results, layout, ABI or cleanup order. Choose representative combinations under the dimensions above rather than a fixture per case.
- **No duplicates.** Before adding a case, search for one with the same source and expectation. Do not add a case that differs only in details irrelevant to the rule.
- **Comments.** State the rule a case checks and its SPEC section. Do not narrate earlier behavior, fix history or issue identifiers; those belong in commit messages.

## Three purposes

| Purpose | Location / selection | Required execution |
| --- | --- | --- |
| Functional regression | xUnit tests without `Purpose=Allocation` | Related Unit checks and every Session |
| Allocation/reuse regression | xUnit tests with `Purpose=Allocation` | Related hot-path Unit checks and every Session |
| Performance measurement | `src/Benchmark` | Explicit performance work and milestone completion |

Allocation/reuse regressions keep their input sizes and measure warm work in the standard window of `AllocationMeasurement.Measure`; longer searches for slow growth belong in Benchmark. Native allocation guarantees remain unchanged; compiler allocation assertions may change for a documented speed or code-size tradeoff with reasonable memory growth under AGENTS' performance policy. Measure time, allocations and retained memory for equivalent work before adopting that change; never adjust assertions merely to pass. These regressions test allocation, storage reuse or storage bounds, not timing. Timing-only loops belong in Benchmark. A test that also emits a native fixture remains selectable with its class and included in Session.

Use `AllocationMeasurement.Measure` for repeated warm compiler-allocation checks. Its standard window, owned by the helper, runs 4 warm-up and then 12 measured operations on a dedicated thread without the runner's ExecutionContext and retires the thread's allocation context with a gen0 collection before the counter interval; a full collection would also trim shared pools under concurrent measurements (owner decision, 2026-10-16). `ArrayPool<T>.Shared` empties every thread's pooled buffers when it trims under High memory pressure (from about 81% machine memory load) after a full collection, or after any collection of a pool first used in the process; the next Rent then allocates. A window is therefore invalid when the measuring thread raised pooled-buffer events in it, as `ArrayPoolEventSource` reports, and each has a cause outside the operation: an allocation of the pool and length of a buffer that a High-pressure trim dropped since the window's warm-up began, or a drop by a full pool. A window is also invalid when it allocated while the measuring thread compiled the class constructor of `EqualityComparer<T>` or `Comparer<T>` between two marker methods that it compiles around the window, in the thread's order of the runtime's JIT events (an `EventListener` on the runtime provider's JIT keyword; the helper waits at most 10 s for the end marker's event and otherwise excuses nothing): the first tier-0 run of a comparison creates that default comparer (88 bytes on .NET 10) once per process on the running thread, whenever tiering first runs it at tier 0, while optimized code needs none. Any other pooled allocation, such as storage that first grows after the warm-up, is measured with its event's allocation, and so is any allocation in a window where the thread compiled other code. A comparer whose class constructor is precompiled or shared (a reference type T) or compiled by another thread is not excused, and an invalid window excuses all its allocations, the operation's own one-time allocation in it included, as with a trim. Since G650 the test process makes no tier-0 run of its own code, so this excuse is staged for removal (PLAN G650). The helper then runs the warm-up and a window of eight operations more than it has already run, at most three windows (12, 28 and 60 measured operations), and fails, naming each window's cause, when every window was invalid. It reports the largest allocation of 12 consecutive measured operations, the whole standard window (owner decision, 2026-10-17). Call sites pass no counts and run no caller-side warm-up loop; setup that the measured operation does not repeat (another phase, a Reload's first binding) runs once before the measurement, and an assertion of retained identity or capacity runs again after it. A regression that passes only with more warm-up shows storage that does not reach steady state within the window: fix the compiler or record an owner-approved exception with its removal condition in PLAN, never more warm-up; the invalid-window rules re-measure a window whose allocations have a cause outside the operation, which can also leave the operation's own one-time allocation in that window unmeasured. After p operations on the measured state and b operations of the helper (b = 4 for the standard window), a window of b + 8 operations adds entries k(p + b) + 1 to k(p + 2b + 8) of a leak of k entries per operation; while p ≤ 8 that range doubles, so each window detects such a leak into doubling storage whose capacity after its first allocation is below k(p + 2b + 8), k(p + 16) for the standard window. Keep setup before a measurement under that bound. A cold measurement of one operation, such as a growth ladder across input sizes, reads the thread's counter around that operation. A cold series (`AllocationMeasurement.MeasureSeries`) compares runs made one after another, so they must see one process state: the test process runs without quick JIT (`xUnitTest.csproj`): code with no precompiled code, the compiler's and the tests', is compiled optimized at its first call and never recompiled, so every run of a series runs one code tier (a tier-up between two runs moved a series across its bound), while the framework's precompiled code still tiers up; verification never sets `DOTNET_TC_QuickJit` (`DOTNET_TC_QuickJit=1` would restore quick JIT), the series runs in `AllocationIsolationCollection`, else the helper refuses it, and each run, the series' unmeasured first run too, runs on a new compiler thread without the runner's ExecutionContext, whose own pooled buffers are empty, so no run finds a buffer that a trim dropped or that a pooled worker's earlier work left (G650; DECISIONS R5-M172's amending line has what this leaves). Keep result validity checks outside the interval, retaining failures from every operation. The helper's regressions check measured allocations, the standard counts, context isolation and exclusion of warm-up allocations, discarding of a window whose pooled allocations follow trims under forced High pressure, a series whose every run pays the buffer it rents with a trim between two runs under forced High pressure, measurement of any other pooled allocation, discarding of a window in which the measuring thread created a default comparer, measurement of a late allocation whose operation compiles other code, and failure when every window is invalid. A passing isolated run does not identify the cause of an earlier raw-thread failure; retain the failed evidence and report that uncertainty.

Formerly serial classes isolate their allocation tests in a nested `AllocationTests` class in the shared `AllocationIsolationCollection`, whose collection definition disables parallelization; their functional cases can run concurrently. Shared private static helpers and constants stay in the outer class. Do not remove isolation from measurements merely to increase concurrency, or share mutable compilation instances between tests. Existing allocation tests that already ran concurrently retain their execution policy, except cold series, which always run in the nested `AllocationTests` class (G650).

Measurement commands and fixed conditions belong to their dedicated documents below. Run them after a successful whole-solution Release build, use fresh evidence files under `artifacts/benchmarks/` and retain exact input/configuration identity. Shared regression workloads must still pass; allocation guarantees stay in xUnit, timing remains opt-in. Compare repeated matched runs before claiming a speedup. Documentation regressions keep allocation comparisons, not timing-only output.

| Measurement entry | Inputs / conditions |
| --- | --- |
| `Benchmark --verification` | Guard-history/live-part-loan inputs shared from `tests/Workloads/VerificationWorkloads.cs`; reports sizes, retained records, counts and timing, failing if Binding/verification fails. Save stdout to a fresh JSON file. |
| `benchmark-p42.ps1 [-Runs 5]` | [WrappingArithmetic.md](../../src/Benchmark/WrappingArithmetic.md); harness checks the first O0/O2 run before timing-only repetitions. |
| `Benchmark --pair-cases` | [PairCases.md](../../src/Benchmark/PairCases.md) |
| `Benchmark --object-plans` | [ObjectPlans.md](../../src/Benchmark/ObjectPlans.md) |
| `benchmark-object-finalization.ps1 [-Runs 7] [-Mode Rc,Arc] [-Name <n>]` | [ObjectPlans.md](../../src/Benchmark/ObjectPlans.md); uninstrumented native finalization timings; protocol coverage in [SharedObjects.md](../../src/Benchmark/SharedObjects.md). |
| `Benchmark --callable-plans`, `--local-regions`, `--fixed-origin-loans` | [CallablePlans.md](../../src/Benchmark/CallablePlans.md); `--fixed-origin-loans` also prints the `--generic-defaults` report after its own. |
| `Benchmark --property-plans` | [Properties.md](../../src/Benchmark/Properties.md) |
| `Benchmark --adaptation-plans` | [Adaptations.md](../../src/Benchmark/Adaptations.md) |
| `Benchmark --generic-defaults` | [GenericDefaults.md](../../src/Benchmark/GenericDefaults.md) |
| `Benchmark --element-places` | [ElementPlaces.md](../../src/Benchmark/ElementPlaces.md) |
| `Benchmark --origin-proof` | [OriginProof.md](../../src/Benchmark/OriginProof.md); each case in its own process with a time limit, censored cases recorded. |
| `Benchmark --view-plans`; ExclusiveViews and SliceCopies native runs | [Views.md](../../src/Benchmark/Views.md); the native runs are its `milestone-harness.ps1 -Milestone 0 ... -Runs 7` commands. |
| `Benchmark --associated-inference` | [AssociatedInference.md](../../src/Benchmark/AssociatedInference.md); shared explicit/inferred declaration workloads, cold/warm costs and retained capacities. |
| `Benchmark --constructor-inference` | [ConstructorInference.md](../../src/Benchmark/ConstructorInference.md) |
| `Benchmark --inheritance-plans`, `--inheritance-lifecycle` | [Inheritance.md](../../src/Benchmark/Inheritance.md); lifecycle adds fresh/edited snapshots. |
| `Benchmark --arithmetic-plans`, `benchmark-arithmetic.ps1` | [Arithmetic.md](../../src/Benchmark/Arithmetic.md) |
| `Benchmark --hover` | [HOVER.md](HOVER.md#responsiveness-measurements) |
| `Benchmark --compiler-pipeline`, `--compiler-pipeline-check`, `--analyze-cost`, `--collection-cost`, `--collection-cost-check` | [CompilerPipeline.md](../../src/Benchmark/CompilerPipeline.md); the checks have no timing thresholds; save their output under `artifacts/verify/`. |
| `Benchmark --build-chain` | [BuildChain.md](../../src/Benchmark/BuildChain.md): single-shot `kimi build` by process (wall time, the job's CPU time, peak committed memory judged at p95, `TotalProcesses`); one compiler, or two interleaved; in a booked quiet slot. |
| `Benchmark --named-arguments` | [NamedArguments.md](../../src/Benchmark/NamedArguments.md#reproduce) |
| `Benchmark --diagnostics` | No document; `DiagnosticMeasurements` writes its input projects under `temp/diagnostic-measurements/` and prints one JSON report to stdout: compiler and runtime versions, and per input the median and minimum microseconds and median bytes per operation. |
| `benchmark-o2-corpus.ps1` | [O2Corpus.md](../../src/Benchmark/O2Corpus.md) |

## Native fixtures

`verify.ps1 -NativeParallel <n>` controls native fixture workers independently of managed test and milestone parallelism. The default is up to four; 1 runs serially. The runner (`test-scalars.ps1 -Configuration`) writes each fixture's two IR/manifest pairs (the manifest `kimi emit` writes for this compiler, once per run) and builds them in up to that many `kimi tatara` sessions of the configuration's `Kimi.dll` (`build --Manifest`, through Tatara: the input IR verified, O2 optimized and verified again, each object inspected as `kimi build` does), then runs O0 and O2 of each fixture whose run the base does not reuse ([Shared heavy runs and bases](#shared-heavy-runs-and-bases)). stdout, stderr, exit-code and dependency oracles are checked at each level. A build whose record is not linked is a failure, whatever stopped it. Use a fresh output folder: every pending pair is rewritten and its earlier record removed before the first session.

Each fixture owns its output names and log. Workers publish status (passed, failed or incomplete), completed optimization levels and per-level execution measurements; the parent waits for every worker, preserves failure logs and fails the step if any fixture fails, is incomplete or has no result. Verify stores per-fixture logs and `results.json` under its evidence directory, with generated binaries under `temp/`. Fixture patterns are still processed in order, and parallelism is bounded within each pattern.

A nonzero .observation sidecar is a process CPU observation budget in milliseconds, written by ScalarEmissionTest's
observationMilliseconds argument. Zero or no sidecar expects completion. The separate native-runner
-ExecutionDeadlineMilliseconds (default 30000) starts before launch. A divergent process that exits fails; one still
running after sufficient observed CPU time is stopped and its output compared. If the deadline arrives first, its
status is incomplete, even for empty expected output. The measurements establish bounded execution evidence, never
a proof of nontermination. Regenerate old .timeout fixtures; their elapsed-time oracle is no longer used.
Incomplete status remains visible in results.json and the Verify summary: it fails verification. Only historical fixture
comparison accepts old ok records; it rejects incomplete results.

Native selection and its input hashes include only `.ll` files, even with a broad pattern such as `*`.
Sidecar expectation files never become compiler inputs; a pattern matching only sidecars fails as an empty selection.

After changes to native verification, run `./tests/scripts/NativeFixtureRunnerTest.ps1 [-Configuration]` with the built compiler and the installed toolchain. It checks serial/parallel equivalence, UTF-8 stdout/stderr, nonzero expected exits, mixed independent failures, CPU observation, delayed execution, insufficient observation, expected-completion deadlines, lost executable launches, a forbidden dependency, an unattempted and a lost build, a non-ASCII output path under a non-UTF-8 input code page, a session ended by its build (the next round builds the rest), invalid UTF-8, evidence failure and empty selections. Native recovery uses one fixed 5-second grace separate from the execution deadline; unavailable launch/CPU/recovery/capture is incomplete, while captured invalid UTF-8 is a failure. Logs, including intentional failure cases, remain in `artifacts/verify/`.

`scripts/build-linux-elf.ps1 [-Configuration Release] [-Output artifacts/linux-elf]` builds, with the built `Kimi.dll`, each `tests/linux-elf` project the expectations name (`<Project>-<O0|O2>`) and every milestone that has a `test-milestoneN.ps1` harness at O2 for Linux, from a work copy of the programs' sources (`*.kimi`, `*.kimiproj`, `native/*.c`). It also builds and runs each such milestone for Windows: that run must exit 0 with empty stderr, and its stdout is the Linux entry's expectation. It writes the ELFs, `expectations.json` and `builds.txt` to the output, refuses an existing output that holds no `builds.txt`, and exits 1 on any failed build or Windows run. `scripts/run-linux-elf.ps1 -Directory <ELFs> [-Expectations tests/linux-elf/expectations.json] [-Distribution Ubuntu]` runs each expectation's ELF on a Linux kernel (redirects `none`, `closed-stdout`, `closed-pipe`). On Linux it runs the file through `/bin/sh` after `chmod +x`; on Windows it runs it under WSL's distribution. It prints `uname -r` first. An entry marked `measure` runs once, under `/usr/bin/time` where present, and records its size, wall time and peak RSS (otherwise "not measured"); a measurement that fails fails the entry. The peak RSS has a floor: under WSL every measured program below about 264 KiB read 264 KiB, while one writing 4 MiB read 4096 KiB. It writes `results.json` beside the files and exits 1 on any mismatch. It never installs, updates or reconfigures WSL.

`scripts/run-none-qemu.ps1 [-QemuRoot <dir>] [-LimineRoot <dir>] [-Configuration Release] [-Expectations <file>]` (defaults `artifacts/qemu` and `artifacts/downloads/limine`; relative paths against the repository root) builds each x86_64-unknown-none program of `scripts/run-none-qemu/expectations.json` with the built `Kimi.dll`, boots it under QEMU (q35, edk2) and Limine, both pinned by SHA-256 in that file, judges its serial output and its end (an exit status through QEMU's isa-debug-exit, or a halt reached by the 30-second timeout), and exits 1 when any row fails. It is a development step, never a test and no CI job: QEMU and Limine are downloads (design decision 34); its run folder under `artifacts/verify/none-qemu/` is the evidence. A pinned file that is missing or differs, or a malformed row, stops it before any build; it downloads nothing.
