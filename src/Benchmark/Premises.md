# Premise supply measurements

`Benchmark --premises` measures what it costs to bind a program whose premises supply an answer (SPEC 8.3.2).
After a whole-solution Release build, run from the repository root, without other builds or measurements, pinned to a few
CPUs and with a fresh filename for each report:

```powershell
$env:DOTNET_TieredCompilation = '0'
[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity = [IntPtr][long]4026531840 # CPU 28 to 31; the child inherits it
dotnet src/Benchmark/bin/Release/net11.0/Benchmark.dll --premises > artifacts/benchmarks/<folder>/premises.json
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

No input declares a recursive Contract (`contract Tree` with `associate Child is Tree`), an Error at its declaration (SPEC 8.3.3),
so every premise supplies finitely many facts.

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

## 2026-12-31 (each scope's premises one finite list, DECISIONS R7-M849)

Windows x64, Release, .NET 11.0.1, `dev` at 94ce3bcf4, three runs beside other work on the machine, in turn with three of
d3ca78470 (before that list; .NET 10.0.16). Times are the smallest and the largest of the three medians, so a comparison with
another compiler runs both side by side. Cold allocation and the index work are equal in all three runs, retained bytes (the
smallest of three) to 17 KB.

| Axis | n | Cold ms | Warm ms | Cold bytes | Retained bytes | Index work |
| --- | --- | --- | --- | --- | --- | --- |
| `depth` | 1 | 1.2 to 1.4 | 0.4 to 0.4 | 170,288 | 160,928 | 10 |
| `depth` | 8 | 1.9 to 2.1 | 0.9 to 1.0 | 384,256 | 310,536 | 66 |
| `depth` | 24 | 4.1 to 4.4 | 3.0 to 4.1 | 1,263,264 | 913,792 | 378 |
| `width` | 1 | 1.2 to 1.3 | 0.3 to 0.6 | 190,824 | 177,640 | 15 |
| `width` | 8 | 2.6 to 2.7 | 1.6 to 1.7 | 548,816 | 407,352 | 428 |
| `width` | 24 | 12.2 to 12.9 | 10.8 to 13.2 | 3,369,928 | 2,235,936 | 3,580 |
| `shared` | 1 | 1.1 to 1.3 | 0.3 to 0.3 | 169,160 | 158,688 | 20 |
| `shared` | 8 | 3.1 to 3.2 | 2.2 to 2.3 | 587,776 | 448,960 | 370 |
| `shared` | 24 | 32.5 to 38.9 | 31.9 to 45.2 | 3,254,832 | 2,143,944 | 2,826 |
| `identity` | 1 | 1.4 to 1.7 | 0.4 to 0.5 | 188,144 | 174,728 | 19 |
| `identity` | 8 | 1.9 to 2.2 | 1.0 to 1.3 | 419,384 | 332,184 | 82 |
| `identity` | 24 | 4.5 to 5.5 | 3.6 to 5.5 | 1,377,624 | 954,984 | 410 |
| `uses` | 1 | 1.8 to 2.4 | 0.8 to 1.1 | 384,256 | 318,784 | 66 |
| `uses` | 8 | 2.7 to 3.6 | 1.7 to 2.2 | 393,896 | 327,632 | 66 |
| `uses` | 24 | 4.6 to 5.7 | 3.6 to 5.0 | 420,872 | 350,496 | 66 |
| `edit` | 1 | 1.8 to 2.3 | 0.9 to 1.0 | 402,424 | 334,192 | 76 |
| `edit` | 8 | 2.3 to 2.7 | 1.3 to 1.9 | 509,312 | 400,352 | 216 |
| `edit` | 24 | 3.4 to 3.5 | 2.4 to 3.6 | 816,976 | 613,544 | 536 |
| `exhausted` | 1 | 1.3 to 1.4 | 0.4 to 0.5 | 194,408 | 181,608 | 13 |
| `exhausted` | 8 | 2.5 to 2.6 | 1.5 to 2.5 | 543,536 | 413,592 | 300 |
| `exhausted` | 24 | 10.0 to 10.9 | 9.0 to 10.5 | 2,825,056 | 1,939,968 | 2,428 |

- Every warm sample allocates 0 B. The edit and its rebind take 1.4 to 3.0 ms.
- From n = 8 to n = 24 the warm time of `shared` grows 15 times and its cold allocation 6 times, for 25 and 73 Contracts.
  `width` and `exhausted` grow 6 to 7 times for 72 and 600 facts, `depth` and `identity` 4 times.
- `exhausted` costs what `width` costs. The index work of `uses` does not grow: the later uses index nothing.
- Beside d3ca78470 at n = 24: the warm time of `width`, `shared`, `identity` and `exhausted` is 0.2 to 0.3 of it, that of `depth` 0.7,
  that of `uses`, the one axis that became slower there, 1.4. Cold, `shared` allocates a fifth, and `depth`, `width`, `identity` and
  `exhausted` 1.3 to 1.7 times as much, since the whole list is formed where one premise is asked once.

Evidence: `artifacts/benchmarks/premises-20261231/`: the reports `new1.json` to `new3.json` and, of d3ca78470, `old1.json` to
`old3.json`; the inputs' SHA-256 stand in them.
