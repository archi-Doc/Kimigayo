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

**The following numbers are old.** They are older than the present inference (PLAN G172) and cover the first eight axes, `refused` and `views` excepted, without `retainedBytes`, `components` or a CPU mask. The final 2026-10-08 Windows x64/.NET 10.0.12 run is retained as `artifacts/benchmarks/associated-inference-20261008/measurements-final.json`, with `inputs-final.json` identifying the source snapshot. All 240 warm samples allocated zero bytes. Inferred-input median whole-Bind times ranged from 6.77 to 8.20 ms; most explicit and inferred medians were near 7 ms. These are observations of one run including bundled-library work, not an isolated inference cost or evidence of a speedup. Cold timings include runtime startup effects. Larger graphs and different applications require their own measurements. The earlier pre-repair measurement remains in the same directory.

`AssociatedInferenceTest` and `AssociatedInferenceBoundaryTest` separately enforce warm zero allocation for successful/rejected inference, stable capacities through repeated binds and edit/recovery, and unchanged outcomes for the shared workloads. Session verification includes those regressions; the associated native fixtures compare generic calls, Function Items and Vec2 operations at O0/O2.
