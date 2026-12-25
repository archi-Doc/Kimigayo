# Premise supply measurements

`Benchmark --premises` measures what it costs to bind a program whose premises supply an answer (SPEC 8.3.2, PLAN G170).
After a whole-solution Release build, run from the repository root, without other builds or measurements, pinned to a few
CPUs and with a fresh filename for each report:

```powershell
$env:DOTNET_TieredCompilation = '0'
[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity = [IntPtr][long]4026531840 # CPU 28 to 31; the child inherits it
dotnet src/Benchmark/bin/Release/net10.0/Benchmark.dll --premises > artifacts/benchmarks/<folder>/premises.json
```

`tests/Workloads/PremiseWorkloads.cs` supplies the inputs, shared with
`AssociatedRefinementCapabilityBindingTest.PremiseWorkloadsKeepTheirOutcomeAndRebindWithoutAllocation`. In each, one generic
function asks whether its parameter's Type is the Contract `Mark`. Seven axes, each at sizes n = 1, 8 and 24:

| Axis | What n scales |
| --- | --- |
| `depth` | the links of associated Types between the premise's subject and the asked Type |
| `width` | the associated Types that one premise supplies, and those below each of them: n + n² facts, the last one asked |
| `shared` | refinement diamonds one above the other: 2ⁿ paths from the premise to the Contract that answers |
| `identity` | `depth`'s chain, its facts asked at another subject that an identity premise joins to the chain's |
| `uses` | the same question in one body, at depth 8 |
| `edit` | the premises of one function, each on its own subject; the last one is asked at depth 8, and edited |
| `exhausted` | `width`'s facts, none of which answers: the one refused program, with one `UnprovenConstraint_Kd` |

No input declares a recursive Contract (`contract Tree` with `associate Child is Tree`), so every premise supplies finitely
many facts, and the inputs stay comparable when such a Contract becomes an error at its declaration (PLAN G2978).

Every Bind must have the axis's outcome, or the run fails. Each input reports, after 16 unmeasured fresh compilations:

- `cold`: five fresh compilations, each prepared, parsed and bound;
- `retainedBytes`: the managed heap that one more fresh compilation retains after its Bind (`GC.GetTotalMemory(true)` around it);
- `warm`: after 16 unmeasured Binds of that compilation, five samples of 16 whole Binds, and `warmRetainedGrowthBytes` after them;
- `edited` (`edit` only): five times, the last premise `is L0` is exchanged with `is Narrow`, a Contract that refines L0, or
  back, and the retained compilation is bound again;
- `closureIndexWork`: the fact pairs that the supply indexes in one warm Bind (`Binding.ClosureIndexWork`), which no machine
  load moves.

A time is a whole Bind, bundled-library work included, not the supply alone: compare one axis's sizes, or one input on two
compilers under the same conditions. Collections are outside the intervals. The report names the runtime, the build, the
CPU mask, the module identities and each input's SHA-256.

## 2026-12-26 (before PLAN G3285's commit 2)

Windows x64, Release, .NET 10.0.16, `dev` at 775ee0bcf, three runs beside other work on the machine. Times are the smallest
and the largest of the three medians; one input's median differs up to 2.8 times between runs, so a comparison with another
compiler runs both side by side. Cold allocation and the index work are equal in all three runs, retained bytes to 8 KB.

| Axis | n | Cold ms | Warm ms | Cold bytes | Retained bytes | Index work |
| --- | --- | --- | --- | --- | --- | --- |
| `depth` | 1 | 0.8 to 1.4 | 0.2 to 0.4 | 177,128 | 166,528 | 8 |
| `depth` | 8 | 1.3 to 2.3 | 0.6 to 1.3 | 350,032 | 296,488 | 71 |
| `depth` | 24 | 3.7 to 6.6 | 3.0 to 6.9 | 736,344 | 581,152 | 399 |
| `width` | 1 | 0.7 to 1.5 | 0.2 to 0.5 | 199,840 | 184,088 | 14 |
| `width` | 8 | 1.6 to 3.6 | 1.1 to 2.5 | 496,576 | 381,688 | 133 |
| `width` | 24 | 24.1 to 40.2 | 22.0 to 39.0 | 2,616,256 | 1,765,064 | 773 |
| `shared` | 1 | 0.6 to 1.2 | 0.1 to 0.3 | 183,320 | 169,128 | 20 |
| `shared` | 8 | 2.4 to 4.3 | 1.8 to 3.6 | 1,011,208 | 660,752 | 370 |
| `shared` | 24 | 81.2 to 119.0 | 111.1 to 118.5 | 16,141,544 | 8,586,064 | 2,826 |
| `identity` | 1 | 1.1 to 1.6 | 0.3 to 0.5 | 211,024 | 193,152 | 38 |
| `identity` | 8 | 2.8 to 3.8 | 1.7 to 2.5 | 433,152 | 351,096 | 346 |
| `identity` | 24 | 10.7 to 17.7 | 10.4 to 16.2 | 961,608 | 705,840 | 2,154 |
| `uses` | 1 | 1.3 to 2.1 | 0.6 to 1.3 | 350,032 | 296,488 | 71 |
| `uses` | 8 | 1.8 to 3.4 | 1.2 to 2.2 | 359,656 | 305,296 | 71 |
| `uses` | 24 | 4.1 to 5.2 | 3.9 to 4.6 | 386,608 | 328,232 | 71 |
| `edit` | 1 | 2.1 to 2.3 | 1.2 to 1.3 | 367,800 | 310,840 | 74 |
| `edit` | 8 | 2.4 to 2.7 | 1.5 to 2.0 | 414,816 | 343,600 | 200 |
| `edit` | 24 | 3.4 to 3.7 | 2.4 to 3.0 | 493,336 | 403,136 | 488 |
| `exhausted` | 1 | 1.3 to 1.3 | 0.4 to 0.5 | 197,224 | 182,360 | 12 |
| `exhausted` | 8 | 3.1 to 3.2 | 2.2 to 2.4 | 474,280 | 376,208 | 124 |
| `exhausted` | 24 | 31.6 to 59.3 | 32.0 to 45.9 | 2,091,920 | 1,474,800 | 748 |

- Every warm sample allocates 0 B. The edit and its rebind take 1.5 to 3.6 ms and allocate 12 to 25 KB.
- From n = 8 to n = 24 the warm time of `shared` grows 32 to 62 times and its cold allocation 16 times, for 25 and 73 Contracts.
  `width` and `exhausted` grow 15 to 20 times for 72 and 600 facts, `depth` 5 to 6 times, `identity` 6 to 7 times.
- `exhausted` costs what `width` costs. The index work of `uses` does not grow: the later uses index nothing.

Evidence: `artifacts/benchmarks/premises-20261226/`: the reports `run1.json` to `run3.json`, `run.ps1`, which pins and starts
them, and `inputs.json`, the source snapshot.
