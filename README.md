# Kimigayo

Kimigayo is a pre-alpha programming language.

Native builds target Windows x64 and Linux x64 (static ELF, built on Windows); `run` and `test` run Windows x64 programs on Windows x64. See [STATUS.md](docs/STATUS.md) for verified capabilities and remaining limitations.

- [Repository layout](#repository-layout)
- [Getting started](#getting-started)
- [Using kimi](#using-kimi)
- [Toolchain setup](#toolchain-windows-x64)
- [Development and verification](#development-and-verification)
- [Visual Studio Code](#visual-studio-code)

## Repository layout

| Folder | Purpose |
| --- | --- |
| `src/` | Product code and supporting development projects. |
| `src/Kimi/` | C# compiler, command-line interface and language server. |
| `src/Kimi/Library/` | Core library implemented in Kimigayo and embedded in the compiler. |
| `src/Benchmark/` | Performance benchmarks and reviewed measurement data. |
| `src/Playground/` | Small programs for compiler development and experiments. |
| `src/kimi-ext/` | VS Code extension source, tests and packaging configuration. |
| `src/backend/` | Native backend sources, target profiles and verification scripts. |
| `src/third_party/` | Vendored source code and its licenses. |
| `tests/` | Regression tests and milestone acceptance programs. |
| `tests/xUnitTest/` | Managed regression tests and test data. |
| [`tests/milestones/`](tests/milestones/README.md) | 44 independent acceptance programs numbered in compiler implementation order; catalog, status and expected output. |
| [`docs/`](docs/README.md) | Specifications, guides, library reference and development documents; the map lists every document. |
| `docs/spec/` | Language specification chapters, indexed by [SPEC.md](docs/SPEC.md). |
| `docs/impl/` | Implementation contracts, indexed by [IMPL.md](docs/IMPL.md). |
| `docs/examples/` | Runnable examples and their instructions. |
| `docs/dev/` | Current compiler architecture, workflow, verification, plan and decisions. |
| `docs/proposals/` | Open proposals. |
| `docs/archive/` | Frozen proposals, earlier designs and prototypes, the intake register and the plan history. |
| `scripts/` | Repository-wide verification entry point. |
| `.github/` | CI and package publishing workflows. |
| `.vscode/` | Shared VS Code tasks and extension debugging configuration. |
| `toolchain/` | Locally installed LLVM tools, `tatara.dll`, and the installed copy of the compiler's two libraries. |
| `temp/` | Disposable scripts, shared fixtures and intermediate build or test files. |
| `artifacts/` | Retained verification evidence, measurements and distribution packages. |

The root contains the solution, shared build settings, license and contributor instructions in [AGENTS.md](AGENTS.md). Public library declarations are listed in [LIBRARY.md](docs/LIBRARY.md); coding conventions are in [STYLE.md](docs/STYLE.md).

### Generated files and retention

`temp/`, `artifacts/` and `toolchain/` are excluded from Git. You may delete `temp/` when no build or test is running; scripts recreate the directories they need. Keep `artifacts/` when retaining verification history or release packages. Git does not back it up.

- `artifacts/verify/`: logs, test results, source identities and replay inputs. Milestone bundles retain their reports and the programs and outputs needed to investigate a result.
- `artifacts/benchmarks/`: generated measurements and comparison reports.
- `artifacts/packages/`: Published Kimi binaries, NuGet packages and VSIX files.
- `artifacts/backend/`: native backend candidates and verification reports.
- `artifacts/legacy/`: older records retained during the output-directory migration.
- `artifacts/migrations/`: inventories mapping old output locations to their new locations. Existing raw logs keep their original paths as historical evidence.

Each .NET project keeps its standard `bin/` and `obj/` directories. Kimi applications also keep their documented project-local `bin/` output paths. These are separate from the repository's `temp/` and `artifacts/` directories.

## Getting started

Install the .NET 11 SDK. Run the following commands from the repository root:

```powershell
dotnet restore Kimigayo.slnx
dotnet build src/Kimi/Kimi.csproj -c Release
dotnet src/Kimi/bin/Release/net11.0/Kimi.dll check docs/examples/Strings/main.kimi --Target x86_64-pc-windows-msvc
```

Checking source and emitting LLVM IR do not need LLVM installed. To build and run a native program, prepare the [Windows x64 toolchain](#toolchain-windows-x64), then run:

```powershell
dotnet src/Kimi/bin/Release/net11.0/Kimi.dll run docs/examples/Hello/Hello.kimiproj
```

## Using kimi

### Build, run and emit

Use `kimi <command> [project.kimiproj | solution.kimisln | directory] [options]`.
Omitting the path searches the current directory for a solution or projects.

- `build`: check product sources and write a successful build record. Applications
  also compile and link an executable, requiring the LLVM toolchain above;
  Libraries need no LLVM tools and produce only the record.
- `run`: build the current source, then run the resulting executable and forward
  its output and exit code. Requires the LLVM toolchain; a failed build does not run.
  Add `--no-build` to run the existing executable without compiling or requiring LLVM.
- `emit`: write LLVM IR (`.ll`) and a link manifest (`.link.json`) without
  invoking LLVM or linking.

Examples from the repository root, with `kimi` available on `PATH`:

```powershell
kimi build docs/examples/Hello/Hello.kimiproj
kimi run docs/examples/Hello/Hello.kimiproj
kimi run docs/examples/Hello/Hello.kimiproj --no-build
kimi emit docs/examples/Hello/Hello.kimiproj
kimi build docs/examples/Hello/Hello
kimi emit docs/examples/Hello/Hello.kimi
kimi run docs/examples/Hello/bin/x86_64-pc-windows-msvc/Hello.O2.exe
```

The direct `.exe` form of `run` executes that binary without building and needs no
project, build record or LLVM toolchain.
For `build`, `emit`, and `run`, an extensionless input `A` selects the exact path
first, then `A.kimiproj`, then `A.kimi`. Explicit extensions select only that file.
A selected `.kimi` becomes an in-memory Application project using only that source,
the host target (currently Windows x64), and O2. No `.kimiproj` is created and sibling
sources are not included. `--Target` overrides the implicit target. Artifacts go to
`bin/<target>/` beside the source; `run A.kimi` builds that source before executing
it. Invalid selected inputs fail without trying another candidate.

Each loaded project prints a one-line summary of its name, project/source file,
Targets, OutputKind, and Optimization before the command proceeds. Implicit projects
are marked `implicit`; an explicit `--Target` selection is shown separately.

For a source checkout, replace `kimi` in these examples with `dotnet src/Kimi/bin/Release/net11.0/Kimi.dll`.

### Check source and restore dependencies

`check` accepts the same input paths as `emit` and requires no LLVM installation. It checks source semantics, including all Project dependency bodies, without generating artifacts or running the program. Direct dependency names and aliases resolve in each defining module's environment.

`check <input> --Format json` checks every selected project, whatever another gives, through the same entry the language server uses and writes a single JSON document (`kimi.check/3`, schema in [docs/spec/schemas/check-output.schema.json](docs/spec/schemas/check-output.schema.json)) to standard output: the command's outcome and acceptance, then for each project its outcome, the files that its check read with their SHA-256, and the diagnostic records with their source table and their repair candidates, which are structured edits with their verified and required conditions. Everything else goes to standard error, and the exit code follows the command's acceptance as in the text form.

Run `restore <project.kimiproj>` before checking a project with dependencies. Restore resolves exact local Project references and writes deterministic product/test partitions to `<project>.kimi.lock.json`. Source commands validate the required lock and never rewrite it; `--locked` is supported. Source edits require rechecking, but no restore. Supported source-module bodies share final Application generation. Library `build` records successful product checks; Library `emit` produces inspection IR with no OS entry. Source `run` and `build --Manifest` require Applications. Package inputs and full module/native supply records remain unfinished.

See the [transitive source dependency example](docs/examples/SourceDependencies/README.md).

The [UTF-8 formatting example](docs/examples/Utf8Formatting/README.md) covers owning interpolation, user formatters, short-circuit writes and allocation-free fixed buffers.

### Let an AI agent check and change your project

`kimi csp --Mcp` serves AI agents over the Model Context Protocol (revisions 2026-07-28 and 2025-11-25) on standard input and output. It has four tools. `look` shows what a project declares and how Kimigayo is written (below); it only reads. `try` checks a project
as `kimi check` does, with its tests, on the files as they are on the disk at that moment, or with edits that the agent sends along and has not written yet; it only reads. `apply` writes such a tried change to the files. `run` builds and runs your project's tests, which the other three never do. What the agent is told of `try` ends with some lines of Kimigayo that are often written wrongly, each beside its wrong form.

Tell the agent's program to start the command in your project's folder. For Claude Code, run there once:

```text
claude mcp add kimi -- kimi csp --Mcp
```

Another client needs the same command, `kimi`, with the arguments `csp` and `--Mcp`. From a source checkout, give the full path of `Kimi.dll` behind `dotnet` in place of `kimi`.

`look` needs no check, so it also answers on code with errors, and it says nothing about whether the code is valid. Without more it lists the project's sources, each with its outermost declarations; with a `place` what a document, a group, a struct, an enum or a contract declares:

```json
{"project": "App", "place": {"declaration": "Box"}}
```

```text
Box.kimi:13-14 "declaration":"Box.describe", under Self is Describe when T is Describe
  /// What the value says of itself.
  public func describe(self: ref/Self) -> string
```

Each entry has its lines, its comment, its signature, its Constraints and its access, says where `#if` or `#switch` leaves it out for the target, and gives the name by which an edit of `try` can point at it. `"want": "text"` shows the text of a place, `"name": "total"` finds every declaration whose Name holds these letters, and `at` asks for a state that an answer showed, a candidate too.
`{"want": "guide"}` lists the sections of [the guide](docs/GUIDE.md) and of SPEC, and `{"want": "guide", "section": "7.5"}` gives one, both of the compiler's own version. `{"place": {"module": "Kimi"}}` lists what the library of this compiler offers, and a dependency's name in place of `Kimi` what that does, as far as your code can use it; `{"place": {"declaration": "Array.append"}}` shows one function of it. Who uses a declaration, and what a type has from its Contracts, are not told yet. `{"want": "tests"}` lists the project's tests by their full names, each with its line; `name` narrows the list as `kimi test --filter` does. For this list alone the tests are checked, and where the check does not accept them, the answer says why in place of a list.

`try` answers with

- the verdict, and a list of what was **not** checked: other targets, the other `--Debug` setting where the code asks for it, projects that use this one, and that nothing was built or run;
- each diagnostic once, with its place, its source line and its repairs;
- the files that changed since the agent was last told of them;
- a number for the state of the files that were checked. With this number as `base` the agent can check the same files again with another `target`, `mode` or `debug`, whatever was changed since. The eight states last asked for are kept.

With `base` and `edits` the agent tries a change before it writes it:

```json
{"project": "App", "base": "0570a0227154", "edits": [[{"document": "main.kimi", "quote": "=> 1", "new": "=> 2"}, {"document": "Util.kimi", "create": "public group U\n"}]]}
```

An edit replaces a quotation, which must stand in the document exactly once, by `new`, or it gives a document a whole new text (`content`), makes one (`create`), deletes one (`delete`) or gives it what it has in
another kept state (`as`). In place of a quotation an edit can name a declaration, from the outermost one on, and then quotes nothing: `{"declaration": "Resource.init", "new": "..."}` replaces it, an empty `new` deletes it, and `part` names what of it `new` takes
(`signature`, `body`) or where `new` is put (`before`, `after`, or at the `end` of its body). Where several declarations have the name, nothing is edited, and the answer gives each one the name that means it alone, where there is one, such as `total(ref/Array<T>)`. A repair that a diagnostic offers is an edit, too: the answer gives each one the text to send, `{"repair": "0570a0227154:x86_64-pc-windows-msvc:false:Product:17:1"}`, with the `base`, `target` and `debug` that
the text names; what the repair requires is told again with the candidate, and only the check of the candidate says whether it is right. The edits are made in memory. The answer is the verdict on that candidate, with the lines that differ and the candidate's own number, on which the agent can go on; where one edit cannot be made, none is, and
the answer says why for each. Each diagnostic is marked as one that stayed or is new since the base, and those that are no longer reported are listed; `from` names another kept state to compare with, also without edits.
Up to four alternatives go in one call, each in a list of its own, `[[a],[b]]`: each is made and checked by itself, and the answer shows their verdicts side by side. Only the project's own sources in its folder can be edited. When the agent has written the change with its own editor, a call without `base` tells whether the disk is the same as the candidate, or is not.

The answer on a candidate ends with the request by which `apply` writes it to the files, ready to send:

```json
{"project": "C:/Work/App/App.kimiproj", "from": "0570a0227154", "candidate": "9c1f7a22b0e4", "documents": {"write": ["main.kimi", "Util.kimi"], "delete": []}, "answer": 2}
```

If your agent's program asks you before it uses a tool, `documents` shows which files would be written and deleted; no other is. All of them are written, or none: where one is no longer as the agent knew it, since you have edited it or taken a change back, the answer is a conflict,
which shows what stands there now, and nothing is written. Only where the system fails in the middle (a full disk, say) or another program comes between may a part be written; then the first line says PARTLY APPLIED and names what was. Save your files first: text that stands only in your editor is not seen, and your editor will ask you at its next save which version to keep. The first line of the answer says what was done and whether the files are the candidate now; a change of yours in another file does not keep it from being written, but is told. A candidate with errors is written, too, if the agent asks for it.

`run` builds the tests and runs them, on the files as they are on the disk or on a tried change that is in no file yet; the answer on a candidate hands out the request for it, too:

```json
{"project": "C:/Work/App/App.kimiproj", "kind": "test", "target": "x86_64-pc-windows-msvc", "at": "9c1f7a22b0e4", "documents": ["main.kimi"]}
```

**This starts your project's code with your own rights and without a sandbox,** so choose in your agent's program whether it asks you before it uses this tool: one permission covers building and running. `documents` tells you which files the candidate has otherwise than yours, also where you took back what was written. The tests run in the project's folder, as `kimi test` runs them; what they write there is not taken back.
The first line of the answer says whether all of them passed, and how many there are, were selected, ended by themselves and passed. Each one that did not pass follows with its place, its source line, what was compared, its message and the end of its output. `filter` takes some of them by a part of their full names.
An answer comes after 30 seconds at the latest; tests that take longer go on, and the agent asks for their result by the run's number, or ends them with `stop`. Meanwhile it can use the other tools. The same request is not run twice: the agent is given the earlier result and told so, and `again` runs the tests anew where something besides the sources has changed, such as a data file.
When the server ends, so do its runs.

On Linux leave the files alone while an `apply` runs, and run no git command beside it: for about a millisecond a file that is replaced or deleted has no name there. An `apply` whose process is killed while it writes may leave files that end in `.old` beside your sources, with their text from before.

An editor may be open beside the agent. Its unsaved text is not checked: each answer on the files as they are now names those that an editor has otherwise than the disk, and `apply` writes nothing while one of its files is among them; save it, undo it or close it, and the agent sends the same request again.

A long answer is cut at 20,000 characters and names the request for the rest. The server ends when its input is closed, without waiting for a check that is still running, but not before an `apply` that has begun to write has written all; so a shell pipe such as
`echo … | kimi csp --Mcp` shows no answer of a longer check: keep the input open until the answer has come.

### Native library requirements

A module declares the native libraries its `#LibraryImport` functions need per target.
Checking reads only these settings, never the `.lib` files:

```text
NativeRequirements=
  "x86_64-pc-windows-msvc"=
    codec={ Kind="static" ContractId="example.codec.v1" }
```

A `NativeLibraries` entry of the same project declares the requirement and its supply
together (`Kind` is required there unless a matching requirement supplies it; overlapping
`Kind`, `ContractId` and `Sha256` values must agree):

```text
NativeLibraries=
  "x86_64-pc-windows-msvc"=
    observer={ Kind="static" Input="native/observer.lib" }
```

`kernel32` and `kimi_backend` are reserved supplies, supplied by the compiler; a
NativeLibraries entry for either is an error, and an import of a reserved supply is
limited to its catalog: the reviewed project-owned kernel32 definition or the backend's
provided symbols.
The old `NativeBindings` setting is rejected with migration guidance. Imports are
checked for requirement names, declaration shape and the initial Windows C ABI Types.
Declarations of one external symbol must also agree on their physical signature and on
the requirement `Kind` that selects dllimport generation, and an import of a kernel32 API
the runtime itself declares must use the reserved `kernel32` supply with that exact
signature. Calls inside an `unsafe` block are generated for integer, `f32`/`f64` and
raw-pointer signatures, with a `dllimport` declaration for `import` supplies. `build`
links the project's own `NativeLibraries` supplies that its imports require and checks
`Sha256` assertions against a staged copy that is linked instead of the original;
actual archive member kinds are not checked yet. Raw pointers can be passed, returned,
stored, compared with `==`/`!=` (including `null`), converted with `@` to other pointer
Types or `usize`, and displaced with `p + n`, `p - n`, `p += n` or `p -= n` (`n: isize`);
`*p` reads and writes non-`bool` scalar and pointer pointees; compound writes through
pointers, indexing and C layout are not generated yet. Any external symbol spelling is
supported, including MSVC-mangled names; supplies required by dependency modules are not.

A target may instead list `Name`/`Input` records. A record with `Package=` supplies a
native name required by that dependency module; it cannot declare `Kind`, and when the
module's requirement has a `ContractId` the record must assert the same one (a `Sha256`
assertion must also agree). Several supplies of one module's name, from any project in the
graph, must not assert different `ContractId` or `Sha256` values. A supply for a name that
module does not require stays unused:

```text
NativeLibraries=
  "x86_64-pc-windows-msvc"=
    {
      Package={ PackageId="example.codec" PackageVersion="1.0.0" }
      Name="codec"
      ContractId="example.codec.v1"
      Input="native/codec.lib"
    }
    { Name="observer" Kind="static" Input="native/observer.lib" }
```

## Toolchain (Windows x64)

Use LLVM **22.1.8**, as specified in [profile.json](src/backend/windows-x64/profile.json).
Place `toolchain/` at the repository root (the development scripts' default); the compiler reads no toolchain root.

Setup installs the development toolchain:

```text
toolchain/
  clang.exe
  opt.exe
  llc.exe
  lld-link.exe
  llvm-nm.exe
  llvm-readobj.exe
  llvm-dlltool.exe
  llvm-lib.exe
  llvm-objdump.exe
  tatara.dll
  installation.json
```

Setup and `check-toolchain.ps1` use the complete tool set above. A build reads no toolchain root and runs no LLVM tool: it runs
Tatara, which the compiler carries (a build of Kimi copies the repository's `toolchain/tatara.dll` beside `Kimi.dll`, so set up the
toolchain first and build Kimi again after setup changes `tatara.dll`), and the compiler carries the adopted `kernel32.lib` and
backend archive and stages them as it stages a program's library; the scripts read those committed files too. No Windows SDK or
extra Clang headers are required to build Kimi applications. `llvm-dlltool.exe` must match the hash in `profile.json`.

From the repository root, with the LLVM 22.1.8 release archive (`clang+llvm-22.1.8-x86_64-pc-windows-msvc.tar.xz`) extracted,
copy its tools, build and test the backend library, and build and install `tatara.dll` with:

```powershell
./src/backend/windows-x64/setup.ps1 -LlvmRoot 'C:/path/to/clang+llvm-22.1.8-x86_64-pc-windows-msvc'
```

Without `-LlvmRoot`, setup and `scripts/build-kimi.ps1` look in the checkout's `artifacts/llvm/`. The folder
`clang+llvm-22.1.8-x86_64-pc-windows-msvc` there is used as it is; else the archive's `.tar.xz` there is checked against the SHA-256
in `profile.json` and extracted there (about 4 GB); with neither they ask for the path, or stop where no console is there to answer.
They download nothing. A path may stand in quotation marks.

Setup builds `tatara.dll` from the archive's `lib` and `include`, so it also needs Visual Studio's C++ x64 tools, a Windows SDK
and the DIA SDK that Visual Studio installs ([src/Tatara](src/Tatara/README.md)). It writes no file whose installed copy already has
the same SHA-256, so an unchanged rerun writes nothing.

To rebuild and check the backend's candidates later, run `./src/backend/windows-x64/build.ps1`.
Setup installs no library: it fails unless the backend archive and `kernel32.lib` it builds reproduce the committed ones (`src/backend/windows-x64/`, pinned by `profile.json`), and an existing root's `windows_x64/` is left in place and read by nothing. `kimi toolchain verify` checks what the compiler carries; `./src/backend/windows-x64/check-toolchain.ps1` checks a development toolchain root (setup runs it last).

Building the C# compiler itself (`dotnet build`) does not require this LLVM toolchain; without `toolchain/tatara.dll` the compiler's
native builds fail and name setup.

### Toolchain path resolution

No `kimi` command selects a toolchain root: the options `--ToolchainRoot` and `--LlvmBin` are errors naming their
removal, Kimi reads no `KIMI_TOOLCHAIN_ROOT`, and `kimi toolchain verify` checks only what the compiler carries. The
development scripts (`setup.ps1`, `check-toolchain.ps1`, the backend builders and tests) select the root they use in
this order:

1. `-ToolchainRoot <path>`.
2. The checkout's `toolchain/`.

While `KIMI_TOOLCHAIN_ROOT` is set they fail naming its removal; unset it. Relative paths use the current working
directory. An explicit root does not fall back if missing. No script searches `PATH`; adding LLVM to `PATH` is only
for direct tool use.

A native build selects no root: it runs Tatara (LLVM and LLD in one library), which the published
`kimi.exe` carries linked in and a development `Kimi.dll` loads from the `tatara.dll` beside it, never one
on `PATH`; it checks Tatara's ABI and LLVM version before generating and starts no LLVM executable.
A project's `LlvmBin` setting and a link manifest's
`toolchain.llvmBin` are errors (Kimi carries its toolchain): remove the setting, and re-emit such a manifest.
The reserved libraries are the compiler's: a build stages them under `<output>.native/<sha256>.lib`
and records their hashes; a link manifest whose backend entry names an input asks for a re-emit.

### Add toolchain to PATH

From the repository root, run this in PowerShell to use the tools in the current session:

```powershell
$env:Path = "$(Join-Path $PWD 'toolchain');$env:Path"
```

For a permanent setting, open Windows **Environment Variables**, edit your user
**Path**, add the full path to `toolchain`, and open a new terminal.

## Development and verification

To publish the Windows x64 NativeAOT Release `kimi.exe`, run
`./scripts/build-kimi.ps1`, or `./scripts/build-kimi.ps1 -LlvmRoot 'C:/path/to/clang+llvm-22.1.8-x86_64-pc-windows-msvc'` (a relative
path uses the current directory) where the archive is not in `artifacts/llvm/` ([as for setup](#toolchain-windows-x64)).
It requires the .NET SDK, Visual Studio's C++ x64 tools and the DIA SDK, and
writes to `artifacts/packages/kimi/win-x64/` with debug symbols and XML documentation disabled. The published folder is
`Kimi.exe` alone: it links Tatara on the static UCRT, and the script checks that product (one file, no CRT DLL import,
`kimi toolchain verify` reporting this checkout's Tatara).
Both build scripts resolve their own paths from their own location and stop on command failures.

Restore dependencies with `dotnet restore Kimigayo.slnx` after a fresh checkout or a project change. During edits, use an incremental test-project build and selected methods for feedback. Use the verification script at Unit completion; a direct `dotnet build` is not completion evidence. Unit builds Kimi + tests, while Session builds the whole solution. See [the verification workflow](docs/dev/VERIFICATION.md) for commands and the three test purposes.

```powershell
# Focused verification for one change.
./scripts/verify.ps1 -Class XunitTest.NativeToolchainTest

# Include the related native fixtures and milestone when needed.
./scripts/verify.ps1 -Class XunitTest.ContainerNestingTest -Fixtures 'ContainerNestingExample.ll' -Milestone 1

# Once at session end: Release build and all managed tests.
./scripts/verify.ps1 -Mode Session

# Debug is opt-in in either mode.
./scripts/verify.ps1 -Configuration Debug -Class XunitTest.NativeToolchainTest
./scripts/verify.ps1 -Mode Session -Configuration Debug
```

Milestones use only original checked-in programs, building and directly executing each once at O0 and O2. Dedicated feature tests cover variants/rejections; CLI tests cover `run` and `--no-build`. The development toolchain is checked by `check-toolchain.ps1` at setup/update, and `kimi toolchain verify` checks what the compiler carries (`--Report <path>` saves evidence). Add `-VerifyToolchain` to run both once before tests; ordinary verification records it as not performed.

Both modes default to Release and use one compiler configuration for the build, tests, fixtures and milestone harnesses. Add `-Fixtures` and `-Milestone` to a session run for the native checks relevant to the change. These checks require the LLVM toolchain and retain O0/O2 coverage regardless of the compiler configuration. NativeAOT tests are separate and are not run by these commands.

Functional and allocation/reuse regressions both run in every Session. Unit defaults to both; `-TestPurpose Functional` or `Allocation` narrows a focused check. Timing measurements live in Benchmark and run explicitly. Native fixtures run up to four at a time (`-NativeParallel 1` for serial execution), retaining per-fixture logs and completed O0/O2 results.

LSP tests require directory-listing access from the OS temporary directory through every
ancestor to the filesystem root: project discovery must distinguish an unreadable directory
from one containing no projects (SPEC §23.4). Session verification and selections of the
implicit-source LSP test classes check this access before building. If the preflight fails,
inspect `lsp-discovery-access.log` in the evidence directory and rerun in a process with the
required access, outside a restricting sandbox. Do not treat an unreadable directory as empty
or skip the tests; otherwise missing diagnostics appear as assertion failures or timeouts.

Each run records results in `artifacts/verify/<run>/`, including failed runs. Native scratch files go to `temp/verify/<run>/`. Fixture inputs and their expected results stay with the evidence so they can be replayed after scratch files are deleted. Do not edit sources or remove working directories during verification.

The [current plan](docs/dev/PLAN.md) describes ongoing work; [session history](docs/archive/PLAN_HISTORY.md) links to retained evidence. Extension-specific checks are listed under [Visual Studio Code](#extension-development).

## Visual Studio Code

The [kimi-ext](src/kimi-ext/) extension provides syntax highlighting, diagnostics, quick fixes for the repair candidates of diagnostics (VS Code's **Quick Fix** on a diagnostic, applied to the document version the check saw), and build/run/check commands. It shares the compiler and toolchain described in this README.

### QuickStart

1. Install .NET 11, Node.js LTS and VS Code 1.138 or later (1.x). From the repository root, [prepare the toolchain](#toolchain-windows-x64) for native builds and build the compiler (in this order: the build copies `toolchain/tatara.dll` beside `Kimi.dll`):

   ```powershell
   ./src/backend/windows-x64/setup.ps1 -LlvmRoot 'C:/path/to/clang+llvm-22.1.8-x86_64-pc-windows-msvc'
   dotnet build src/Kimi/Kimi.csproj -c Release
   ```

   Use `src/Kimi/bin/Release/net11.0/Kimi.exe` with its accompanying files, `tatara.dll` among them. Diagnostics and Check need no LLVM tools.

2. Package and install the extension from the repository root:

   ```powershell
   ./scripts/install-extension.ps1
   ```

   The script runs `build-extension.ps1`, then installs `artifacts/packages/kimi-ext.vsix` using the VS Code `code` CLI on PATH. Use `-CodeCommand 'C:/path/to/VS Code/bin/code.cmd'` for another installation, or `-ExtensionsDirectory 'C:/path/to/test-extensions'` for an isolated extension directory. Run `./scripts/build-extension.ps1` when only a VSIX is needed. Both scripts keep the current version; locked npm dependencies include the packaging tool. Packaging compiles the extension and includes this section and the root MIT license. After updating, run **Developer: Reload Window** in VS Code.

3. Run **Preferences: Open User Settings (JSON)** and set your actual compiler path:

   ```json
   {
     "kimi.serverPath": "C:/path/to/Kimigayo/src/Kimi/bin/Release/net11.0/Kimi.exe"
   }
   ```

   Current Kimi builds sources in `run`. The default `kimi.runBuilds: true` invokes it once, avoiding a duplicate build. Set this option to `false` only for older executables whose `run` requires an existing build. If you previously set it to `false`, remove that override or enable it when using current Kimi.

4. Open a trusted source folder and a saved `.kimi` or `.kimiproj`. Press **Ctrl+F5** or **F1 > Kimi: Build and Run**. If asked, choose **Kimi (Run Without Debugging)**. An unambiguous target runs without a picker; `.kimiproj` is optional. Diagnostics appear in the editor and Problems panel.

### Commands and targets

With the settings above:

| F1 command | Action |
| --- | --- |
| Kimi: Build | Save inputs and build. |
| Kimi: Run / Build and Run | Save inputs, then invoke `kimi run` once to build and run. |
| Kimi: Check | Save inputs and check without building. |
| Kimi: Select Target and ... | Choose a target explicitly for any of the four actions. |

Palette commands and Ctrl+F5 prefer the active `.kimiproj`, then a project beside the active source, then a project in the active editor's workspace folder. Without an active folder, all workspace folders and open project tabs are candidates. One project is selected automatically; multiple projects show a picker. With no project, the active saved `.kimi` is used. Outside-workspace sources search only their own directory. **Select Target and ...** always allows a manual choice or Browse; no selection is remembered.

The editor play button and **Kimi** context menus use the clicked file exactly. A single `.kimi` includes only that source. Build and Run keeps one target throughout execution.

Output and input use task terminals. **Stop / Shift+F5** stops a Ctrl+F5 session; **Tasks: Terminate Task** stops palette tasks. Commands sharing a target directory cannot overlap. Execution is supported; breakpoints, stepping and application arguments are not.

Ctrl+F5 needs no `launch.json`. If another language's configuration is selected, choose a **Kimi: Build and Run** configuration instead. Its optional `program` accepts an exact `.kimi` or `.kimiproj` path, `${file}`, or a path relative to its workspace folder. Omit it for automatic selection.

### Highlighting and editing

The extension colors `.kimi` files and ```` ```kimi ```` fenced blocks in the Markdown editor with a TextMate grammar; no Kimi executable is needed. Keywords, comments and documentation, strings with interpolation, numbers, Attributes, directives, Semantics such as `ref/` and explicit operations such as `@move` are recognized from the text. Contextual keywords such as `origin`, `get` and `of` are colored only in their usual positions, and UpperCamelCase names are colored as Types, following the naming conventions in [STYLE.md](docs/STYLE.md); an UpperCamelCase enum Case declaration is therefore shown as a Type, while a `.Case` reference is shown as a Case. The grammar does not resolve names. The Markdown preview is not colored.

Kimi files indent with four spaces, as SPEC §F.4.1 requires; Enter indents after a header such as `func`, `if` or `match` without `=>`, and continues `///` documentation. Indented blocks fold.

### Settings and troubleshooting

- **`kimi.serverPath`**: absolute executable path or a name on PATH, without arguments. Invalid paths and server errors offer **Open Settings** and **Show Output** once per unchanged setting during an extension session, shared by diagnostics and build/run/check commands. Repeated failures remain in the **Kimi** Output channel. Changing the setting allows a new notification and restarts the server; **Kimi: Restart Language Server** retries the same setting without repeating the popup. A failed connection does not automatically restart in a loop.
- **`kimi.runBuilds`**: `true` by default for current Kimi; Run and Build and Run save inputs and invoke `run` once. Set `false` only for older run-only executables: Build and Run uses `build` then `run`, while Run invokes `run` without saving inputs.
- **`kimi.trace.server`**: `off` (default), `messages`, or `verbose`; see the **Kimi** Output channel.

Before compilation, the extension saves the selected source, or all dirty open Kimi files for a project. Untitled files are skipped. VS Code separately saves editors through its task/debug settings; `task.saveBeforeRun: "never"` disables task-wide saving for all extensions.

Tasks need an open folder; diagnostics and Hover also work in standalone editor windows. Hover shows declarations, contextual Copy/effect information and documentation, including supported links. It uses the diagnostic check's quiet period; while an update is pending, untouched tokens may show labeled previous analysis. New information appears on the next Hover request. Completion and definition navigation are not included. Avoid `%` in native build paths with the verified Windows linker. Kimi.exe manages the toolchain.

VS Code 1.139.1 can emit `DEP0169` (`url.parse()`) from its own CLI marketplace metadata request after installing a local VSIX ([upstream issue](https://github.com/microsoft/vscode/issues/326998)). This is outside the extension; the install script preserves the warning while awaiting an upstream fix.

The `vsce` 4.0.0 message that `extension.js` is **large** means that this one file accounts for more than 85% of the unpacked package, not that it exceeds an absolute size limit. A minified single bundle naturally dominates this small VSIX (about 97 KB compressed). Keep the bundle; splitting it or adding filler only to change this ratio would not improve loading or download size.

### Extension development

Run from the repository root:

```powershell
npm --prefix src/kimi-ext ci
npm --prefix src/kimi-ext test
$env:KIMI_TEST_SERVER_PATH = (Resolve-Path src/Kimi/bin/Release/net11.0/Kimi.exe).Path
npm --prefix src/kimi-ext run test:integration
```

The unit tests also check the grammar against the reserved words of SPEC §F.3.1, the repository's Kimi sources and the Kimi examples in `docs/spec` and `docs/impl`. Integration tests use isolated VS Code profiles. Set `VSCODE_EXECUTABLE_PATH` to reuse an installed VS Code; otherwise the test runner downloads it. Compiler-dependent cases are skipped without `KIMI_TEST_SERVER_PATH`. Open this repository and select **Kimi Extension** in Run and Debug to launch its development host.

The npm override for Mocha selects supported `glob` 13 while `@vscode/test-cli` still depends on Mocha 11. Keep integration tests passing when updating this override, and remove it when the upstream dependency no longer selects deprecated `glob` 10. Packaging uses the locally installed, locked `@vscode/vsce` rather than an independent `npx` download. The prepublish step bundles the extension and its runtime dependencies with esbuild, retaining license notices; the VSIX excludes tests, build tools and `node_modules`.

Edit this README section and the root `LICENSE`; packaging generates ignored copies under `src/kimi-ext/`. For a new release, run `npm --prefix src/kimi-ext run version:patch` once (updates the package and lockfile without a Git tag), update `src/kimi-ext/CHANGELOG.md`, test and package with `npm --prefix src/kimi-ext run package`. Only the final number increments automatically; major/minor changes require explicit user instruction. See [maintenance rules](src/kimi-ext/AGENTS.md).
