# 23. Compiler services

[Specification index](../SPEC.md)

This chapter defines diagnostic categories, what checking a program means and the external contracts of `kimi check` and the language server, and the requirements on the Compiler Server Protocol. These contracts never change which programs are valid ([§1.3](01-overview.md#13-normative-status-and-wording)). Editor diagnostics are advisory and never affect a build.

## 23.1. Diagnostics

### 23.1.1. Categories

A diagnostic has a code, a severity (Error, Warning, Information or Hint) and a category. Each code has one severity and one category. Except for the codes this specification names, such as `Unsupported_Kd`, the codes, their messages and the facts they carry are implementation-defined.

| Category | Meaning |
| --- | --- |
| `Language` | The source violates a language rule. |
| `Proof` | A required fact could not be established. |
| `Unsupported` | The form is valid but the implementation does not support it. |
| `Input` | An input, the configuration, dependency content or a lock file could not be established or is invalid. |
| `Resource` | An implementation-defined limit was reached (for example Semantics cases per definition or generated instances); the program may be valid. |
| `Internal` | A compiler defect. |

A Warning reports a valid but suspicious form. The specification requires some warnings, and an implementation may issue others. A Warning, Information or Hint never rejects a program.

A form this specification allows but the implementation does not support is reported as the Error `Unsupported_Kd` (category Unsupported) at its location, never as a Language error. An implementation may leave a valid operation unsupported for some concrete Types; it reports Unsupported at the concrete use, including an instantiation, and this changes no conformance or definition checking.

Exceeding a resource limit is reported as Resource, never as Language or Proof, and never rules the program invalid.

### 23.1.2. Reporting

Each independent failed requirement is reported, even when another check fails. Of several such failures inside one expression, one written Type or one clause of a declaration, an implementation may report only some, but at least one, until those are repaired. A Body's item ([§14.2.1](14-control-flow.md#1421-body-forms)) is a part of the expression around it only where it supplies the value of a selection, `do` or `loop` there; every other item, such as an anonymous function's, stands for itself. How failures are grouped into diagnostic records (including one failure found under several Semantics cases or instantiations), and whether a failure caused only by another reported failure is also reported, are implementation-defined; grouping never changes acceptance.

A diagnostic names a source and, optionally, a span in it, or no source for a problem outside every source. Lines and columns shown to people follow [§2.1](02-source-and-lexical-structure.md#21-source-text-and-lines); a tool protocol uses the positions its contract states.

```kimi
enum Failure
    Busy

func prepare() -> Result<i32, Failure> => .Ok(1)

func setup() -> i32
    prepare()              // Warning: Result discarded; a Warning rejects nothing.
    let text: string = 1   // Error: 1 does not fit string (Language).
    return missing         // Error: reported as well; it is independent (Language).
```

```kimi
// total(values: Array<i32>) -> i32; run(body: () -> ()) -> (); first(value: i32); second(value: i32)
let text: string = total([1, missing])   // Error: `missing`; that i32 does not fit string may be reported only after the repair.
run(func ()
    first(missing)                       // Error.
    second(absent)                       // Error: reported as well; it is another item of the body.
)
```

### 23.1.3. Repair candidates

A diagnostic may carry repair candidates: alternative structured edits of the source files the check read, each listing the conditions the check verified and those it could not decide. A candidate never lists an undecided condition as verified, and applying it yields a new input that only a new check validates. The repair kinds and conditions are the closed enumerations of the JSON schema ([§23.3](#233-json-check-output)); which candidates an implementation offers is implementation-defined.

## 23.2. Checking

### 23.2.1. Check units

A **check unit** is one project, target, mode (Product or Test) and Debug setting. Its result equals what `kimi check` (Product) or test preparation (Test) reports for the same configuration and inputs ([§20.3](../impl/20-compilation-configuration.md#203-commands), [§20.6.1](../impl/20-compilation-configuration.md#2061-selection-and-preparation)). Product and Test units are separate checks: product facts come from product inputs alone ([§18.6](18-modules-and-dependencies.md#186-product-and-test-inputs)), so test preparation can fail while the product check succeeds.

A check reads the project file, the `*.kimi` listing of the project directory ([§20.1](../impl/20-compilation-configuration.md#201-projects-and-sources)), the source files, lock files and dependency content. Source text follows [§2.1](02-source-and-lexical-structure.md#21-source-text-and-lines).

### 23.2.2. Results and acceptance

A Completed result reports the Language and Proof errors of its unit as [§23.1.2](#2312-reporting) states, including those found in the concrete instances of its checked set ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)); a Blocked result reports the Input error that stopped it. This covers concrete layouts and representation obligations.

A result has one **outcome**:

| Outcome | Meaning |
| --- | --- |
| Completed | Checked, with or without errors. |
| Blocked | An input or the configuration could not be established; an Input error explains it. |
| Faulted | The compiler failed internally; an Internal error explains it. |

A cancelled unit check reports nothing. A unit result is **accepted** when its outcome is Completed and it reports no Error. A rejected unit result reports at least one Error. Command aggregation and cancellation follow [§23.2.3](#2323-check-commands).

A program that `kimi check` accepts never fails `emit`, `build` or `run` with a Language or Proof error. Those commands can still fail on a Resource limit, on an operation the target does not support (Unsupported), or on a native-library resolution ([§20.4](../impl/20-compilation-configuration.md#204-native-libraries)), toolchain, output or launch failure. Whether `check` already reports a target's unsupported operations (for example `i128` division) is implementation-defined; when it reports them, it reports them for the same checked set.

```kimi
func divide(a: i128, b: i128) -> i128 => a / b
// No Language or Proof error. A target without 128-bit division reports Unsupported
// when building; check may report it too.
```

### 23.2.3. Check commands

`kimi check` first selects a nonempty set of project or implicit-source paths ([§20.3.1](../impl/20-compilation-configuration.md#2031-input-resolution-and-implicit-projects)), then checks one Product unit per path. Failure to select this set produces a Blocked command with an Input error; an internal selection failure produces Faulted with an Internal error. Both have no unit results. An empty selection is an Input error.

Resolve selected paths to absolute paths, remove `.` and `..` components, and use `/` separators. Repeated paths under the host's path-comparison rules select one unit, using the smallest spelling in Unicode scalar order. Sort the retained paths in that order; do not resolve symbolic links for this ordering. Unit results use this order regardless of execution order.

Once selection succeeds, check every selected unit. A project load or configuration failure produces a Blocked unit; an internal failure produces a Faulted unit. Continue with the remaining units after either failure. Each result retains its own outcome, acceptance, source table and diagnostics. If a unit's target cannot be established, `unit.target` is the `--Target` value or the empty string.

The command outcome is Faulted if any unit is Faulted, otherwise Blocked if any is Blocked, otherwise Completed. The command is accepted exactly when input selection succeeds and every selected unit is accepted. Command-level diagnostics describe selection failures only; unit diagnostics are not copied there. A Completed command can therefore be rejected. Exit codes follow [§20.3](../impl/20-compilation-configuration.md#203-commands).

Publish the JSON document only after all units finish. Cancellation before publication discards all results, writes no JSON and returns 130. Once publication starts, finish it without observing further cancellation and use the command result's exit code.

## 23.3. JSON check output

`kimi check --Format json` ([§20.3](../impl/20-compilation-configuration.md#203-commands)) writes one `kimi.check/3` command document to standard output; everything else goes to standard error. Its `units` array contains each unit result, with one element for a single selected project. The root holds the schema and compiler identities, command outcome and acceptance, and command-level sources and diagnostics; the latter two arrays are empty after successful selection. Every diagnostic, related location and repair uses the source table of its containing result, never another unit's table. The schema file [`schemas/check-output.schema.json`](schemas/check-output.schema.json) describes every field and is part of this chapter's contract. Spans are offsets and lengths in UTF-16 code units of the source text the check read; ranges are zero-based lines and characters. Cancellation follows [§23.2.3](#2323-check-commands).

The schema version changes when a field or enumeration value is removed, renamed or given a new meaning. Adding an optional field or an enumeration value keeps the version.

```json
{
  "schema": "kimi.check/3", "compiler": "example-build",
  "outcome": "Blocked", "accepted": false, "sources": [], "diagnostics": [],
  "units": [
    {
      "unit": { "project": "C:/work/App/App.kimiproj", "target": "x86_64-pc-windows-msvc", "mode": "Product", "debug": false },
      "outcome": "Completed", "accepted": true, "testPresence": "No",
      "sources": [], "diagnostics": []
    },
    {
      "unit": { "project": "C:/work/Library/Library.kimiproj", "target": "", "mode": "Product", "debug": false },
      "outcome": "Blocked", "accepted": false, "testPresence": "Unknown", "sources": [],
      "diagnostics": [
        { "code": "ExampleInput_Kd", "severity": "Error", "category": "Input",
          "message": "Project could not be loaded", "source": -1 }
      ]
    }
  ]
}
```

## 23.4. Language server

Without `--Mcp` ([§20.3](../impl/20-compilation-configuration.md#203-commands)), `kimi csp` serves the Language Server Protocol over standard input and output. This language server is the part of the Compiler Server Protocol ([§23.5](#235-compiler-server-protocol)) that editors use. It publishes check diagnostics (positions in UTF-16 code units), may offer repair candidates as quick-fix code actions and may offer Hover; its other capabilities, settings and scheduling are implementation-defined. It never writes files, restores packages or runs code; an explicit request outside this part, which the same process may serve, can change files and run code ([§23.5](#235-compiler-server-protocol)).

For the projects of open documents, the server publishes the diagnostics of check units. Each equals the `kimi check` or test-preparation result for the same unit on the inputs the server read, where an open document's text replaces its file on disk. Which units it checks, when it checks them and when it retires them are implementation-defined.

An open document belongs to the projects whose product sources or `TestSources` ([§20.1](../impl/20-compilation-configuration.md#201-projects-and-sources)) include it. How the server finds those projects, and when the document forms an implicit project ([§20.3.1](../impl/20-compilation-configuration.md#2031-input-resolution-and-implicit-projects)) instead, is implementation-defined.

## 23.5. Compiler Server Protocol

The Compiler Server Protocol (CSP) is a structured interface to the compiler for programs, including AI agents. `kimi csp` serves it. Its part for editors follows [§23.4](#234-language-server); its other operations and wire protocols are implementation-defined. Outside that part, it must:

- identify every source snapshot by durable content identity, so that each edit, result and piece of evidence names the inputs it rests on;
- apply edits, including repair candidates, only to the snapshot they name, and return reviewable source changes; a repair's undecided conditions are established by checking the edited input;
- write files, restore packages and run code only on an explicit request, and create, change or delete a source file only after checking that its content, or its absence, is still what the change was made from;
- give every fact that [§23.3](#233-json-check-output) states about a diagnostic;
- give handles, stable within their snapshot, to syntax nodes, including excluded syntax with its innermost excluding directive ([§19.4](19-compile-time-directives.md#194-excluded-syntax)), and to semantic nodes of selected syntax;
- bind every check, test and measurement to its exact source and configuration, with its outcome and remaining uncertainty;
- list the unsafe promises (Unsafe Blocks with the operations that use them, unsafe calls, `#LibraryImport` declarations and a platform's conformance, [§22.4.5](22-core-execution-and-foreign-functions.md#2245-platform)) with their obligations ([§5](05-raw-pointers-and-unsafe-memory.md#5-raw-pointers-and-unsafe-memory)), and the suspension points ([§24.1](24-suspension-and-asynchronous-tasks.md#241-tasks-and-task-frames)) with their task slot and the Loans and owned values live across them;
- state what an answer leaves out or could not decide, and never report an unknown as an absence;
- never narrow a language rule.
