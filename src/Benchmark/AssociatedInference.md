# Associated-Type inference measurements

After a whole-solution Release build, run from the repository root, without other builds or measurements, pinned to a few CPUs and with a fresh filename for each report:

```powershell
$env:DOTNET_TieredCompilation = '0'
[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity = [IntPtr][long]4026531840 # CPU 28 to 31; the child inherits it
dotnet src/Benchmark/bin/Release/net10.0/Benchmark.dll --associated-inference > artifacts/benchmarks/<folder>/associated-inference.json
```

`tests/Workloads/AssociatedInferenceWorkloads.cs` supplies both regression and measurement inputs. Ten axes vary declarations, requirements, overload candidates, nominal depth, shared Type graphs, converging refinement paths, external projection chains, refused chains, bound references of one Contract and unrelated edits. Each axis has three sizes and explicit/inferred variants: 60 inputs in total. Depth and shared graphs use 2/4/6 levels; the other axes use 1/8/24 items. Two axes need a word:

- `refused` closes the chain of `external` into a ring. Without bindings each value reads itself around the ring, so each definition is refused with one `AssociatedTypeInferenceFailed_Kd`; with them the program is accepted.
- `views` lets one struct conform to one Contract at n bound references, `C<Tag0>` and on, each with a value of its own.

Each input records one fresh Compilation preparation/parse/Bind, then 16 fixed warm-ups and five samples of 16 whole-Bind iterations. GC collection is outside samples. The unrelated-edit axis also records adding one source and rebinding it. Every Bind must have its input's outcome, or the run fails. Reports retain all samples, input SHA-256, runtime/OS, build configuration, CPU mask, compiler/benchmark module identities, retained collection capacities (`storage`) and `retainedBytes`. Capacities sum logical entries, not bytes. `retainedBytes` is the managed heap that one more fresh Compilation retains after its Bind, syntax included: compare an input with its explicit twin. Cold and edited runs include allocations. Save a verification input manifest alongside the report to identify the source snapshot.

The report's second part, `components`, measures the cost of one held state of the inference's evaluation: rings of 4, 6 and 8 definitions with two values each, one dependency component, and chains of 30 and 1,000 definitions with one value, each a component of its own. Each entry has a cold Bind and three warm ones, with the time, the states evaluated (`Binding.InferenceStates`) and the time per state. The states do not depend on the machine. The time per state divides a whole Bind, so only inputs with many states say something about one.

The 2026-12-26 run (Windows x64, .NET 10.0.16, CPUs 28 to 31, `TieredCompilation` off, compiler of dev W-682) is retained as `artifacts/benchmarks/associated-inference-20261226/measurements.json`; `inputs.json` beside it identifies the source snapshot. All 300 warm samples allocated zero bytes. The largest input of each axis, as the median whole Bind and the retained bytes of one Compilation, with explicit bindings (E) and inferred (I):

| Axis | Size | E ms | I ms | E KiB | I KiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| `declarations` | 24 | 0.43 | 0.47 | 401 | 554 |
| `requirements` | 24 | 0.29 | 0.37 | 294 | 317 |
| `candidates` | 24 | 0.22 | 0.23 | 294 | 309 |
| `depth` | 6 | 0.08 | 0.09 | 134 | 143 |
| `shared` | 6 | 0.33 | 0.36 | 204 | 215 |
| `refinement` | 24 | 0.79 | 4.01 | 614 | 1197 |
| `external` | 24 | 0.68 | 0.82 | 587 | 891 |
| `refused` | 24 | 0.75 | 2.23 | 624 | 1097 |
| `views` | 24 | 1.34 | 6.33 | 842 | 1355 |
| `unrelated` | 24 | 0.43 | 0.46 | 401 | 554 |

Inference costs most in `refinement`, `refused` and `views`. From size 8 to 24, three times the input, their inferred time grows 7.7, 4.7 and 8.0 times, their explicit twin's 3.1, 2.8 and 4.1 times. The components: 364 states at 36 µs each for the ring of 4, 4,122 states at 25 µs each for the ring of 6, 41,080 states at 18 µs each for the ring of 8; 31 states at 48 µs each for the chain of 30, 1,001 states at 52 µs each for the chain of 1,000. These are observations of one run, bundled-library work included. The run of 2026-10-08 beside it measured an earlier inference on other inputs and is not comparable.

`AssociatedInferenceTest` and `AssociatedInferenceBoundaryTest` separately enforce warm zero allocation for successful/rejected inference, stable capacities through repeated binds and edit/recovery, and unchanged outcomes for the shared workloads. Session verification includes those regressions; the associated native fixtures compare generic calls, Function Items and Vec2 operations at O0/O2.
