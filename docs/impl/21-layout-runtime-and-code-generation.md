# 21. Layout, runtime, and code generation

[Implementation specification index](../IMPL.md)

This chapter defines the windows-x64, linux-x64 and x86_64-unknown-none target profiles: the layout and foreign-function guarantees that programs may rely on, the code generation policy and the observable runtime behavior. Everything else about generated code is implementation-defined.

## 21.1. Storage layout

### 21.1.1. Common rules

For a storable Type `T`, `size(T)` is the number of inline bytes it reserves, including padding; `alignment(T)` is a positive power of two; and `stride(T)` is the size rounded up to the alignment. These are notation, not source operators. On windows-x64 sizes, strides and Field offsets must not exceed 2^63 − 1; a larger layout is a Language error at the use that needs it ([§8.15.3](../spec/08-generics-constraints-and-contracts.md#8153-concrete-layout-and-representation)).

- Every component meets its natural alignment, and an aggregate's alignment is at least the maximum of its components'. An aggregate's size is a multiple of its alignment, so its stride equals its size. Positive-sized components never overlap, and padding of a nested component is never reused.
- Padding has no defined content. Byte transfers may copy it; typed reads and comparisons never treat it as a value.
- Zero-sized values keep their evaluation, initialization, ownership, Loans and destruction. Distinct zero-sized Places may share an address; a raw Place designates a Place, not an address ([§5.2](../spec/05-raw-pointers-and-unsafe-memory.md#52-raw-places)).
- Physical layout never changes Field identity, initialization order, Partial Move, Loans or destruction order.
- The same compiler, target, settings and selected sources produce the same layout.

A struct stores its own Fields and its direct inline base; computed members add no storage. Borrows, raw pointers and object handles do not embed their referents. An inline storage cycle is a Language error at its declaration ([§6.2](../spec/06-declarations-and-containers.md#62-structure-declarations)).

### 21.1.2. Layout modes

`#Layout` acceptance is defined in [§6.7](../spec/06-declarations-and-containers.md#67-attributes).

**Kimigayo mode.** The physical Field order, padding and alignment sorting are implementation-defined, subject to the common rules. Tuples, enum Case payloads and Closure captures are laid out the same way. No offsets, C compatibility or ABI stability across compiler versions are promised.

**C mode** follows the Windows x64 MSVC layout with packing 16 (`/Zp16`), without `pragma pack`, explicit alignment or bit-fields. Fields are placed in written order, each at the next offset aligned to `min(alignment(F), 16)`; the struct's alignment is the maximum Field alignment, and its size and stride are the end offset rounded up to that alignment. Nested Types keep their own modes. C layout describes the struct's own storage, not an object handle or its header.

**C-mode restrictions.** The restrictions of [§6.7.1](../spec/06-declarations-and-containers.md#671-layout) apply.

```kimi
#Layout("C")
struct NativeRecord
    var kind: u8       // offset 0
    var value: u64     // offset 8
    var flags: u8      // offset 16; size and stride 24, alignment 8

#Layout("C")
struct Tagged
    var tag: u8
    var nothing: ()

func keep(value: Tagged) -> Tagged => value@move   // Error: Tagged's C layout has a zero-sized Field.
```

The C equivalent of `NativeRecord` is `struct { uint8_t kind; uint64_t value; uint8_t flags; }`. C mode alone defines no native export, aggregate argument passing or serialization.

### 21.1.3. Scalars, borrows and handles

windows-x64 is little endian with 64-bit pointers; the built-in Condition `pointerWidth` ([§19.2](../spec/19-compile-time-directives.md#192-conditions)) is 64.

| Type | Size / alignment / stride, bytes |
| --- | --- |
| `i8` / `u8`, `bool` | 1 / 1 / 1 |
| `i16` / `u16` | 2 / 2 / 2 |
| `i32` / `u32`, `f32`, `char` | 4 / 4 / 4 |
| `i64` / `u64`, `isize` / `usize`, `f64` | 8 / 8 / 8 |
| `i128` / `u128` | 16 / 16 / 16 |
| `raw/T`, `ref/T`, `uniq/T`, object handles, `Weak<S>` | 8 / 8 / 8 |
| `Array<T>`, `string` | 24 / 8 / 24 |
| `Slice<T>` | 16 / 8 / 16 |
| `Dictionary<K, V>` | 56 / 8 / 56 |
| Unit, `Loan<T>`, Never, Function Items | 0 / 1 / 0 |

- A `char` stores a Unicode scalar value as an unsigned 32-bit integer. Neither `char` nor `bool` corresponds to C `char`, `WCHAR` or Windows `BOOL`.
- A Type that stores Never inline is laid out as if Never were zero-sized, so the C-mode restriction on zero-sized Fields applies to it.
- `ref/V` and `uniq/V` are one nonnull pointer to the immediate storage of `V`, with no length, count or Loan data. A borrow of a zero-sized `V` holds a nonnull address aligned for `V`.
- **Nonnull Option representation.** `Option<R>`, where `R` is `ref/T`, `uniq/T`, `obj/T`, `rc/T`, `arc/T`, `objref/T` or `objuniq/T`, is one pointer-sized word: null is `None`, and every valid value of `R` is `Some`. It does not extend to `Option<Option<R>>`, to structs or Tuples containing references, or to other enums.
- A Function Item stores none of its bound arguments; they are part of its Type ([§3.2.1](../spec/03-types-and-values.md#321-callable-value-types)).
- A common function value is 16 bytes with alignment 8. An environment of at most 8 bytes and alignment at most 8 is stored inline; a larger one is allocated when the value is formed ([§7.7.4](../spec/07-functions-and-callable-values.md#774-function-references-and-erasure)).
- **Handles.** The one component of an `Array<T>`, a `Slice<T>` or a `string` is a Place of an internal `#Layout("C")` struct of the Kimi Kotonoha at the value's address, and a `Dictionary<K, V>`'s is a `DictionaryStorage.Handle`:

  | Type | Component | Fields |
  | --- | --- | --- |
  | `Array<T>` | `Storage.ArrayRepr<T>` | `data: raw/T`, `length: isize`, `capacity: isize` |
  | `Slice<T>` | `Storage.SliceRepr<T>` | `data: raw/T`, `length: isize` |
  | `string` | `Storage.StringRepr` | `data: raw/u8`, `length: isize`, `releaseKind: u8` |

  The component is Initialized from the start of the value's construction, or from the operation that otherwise creates the value, until the value is destroyed or leaves the Place; a Move, Take or relocation of the value carries it. Its Fields hold no valid value until the construction has written them, and it is complete when the value is ([§3.4](../spec/03-types-and-values.md#34-places-and-storage), [§15.1.2](../spec/15-ownership-and-lifetime-analysis.md#1512-construction-and-completeness)). A raw Place of the component's Type at the value's address designates it, so its Fields are ordinary Places of their Field Types; a Field read or written at another Type is a punned access ([§5.2](../spec/05-raw-pointers-and-unsafe-memory.md#52-raw-places)).

  A pointer read from `data`, at its Field's Type or punned at another raw pointer Type, and every pointer derived from it, has this guarantee ([§5.5](../spec/05-raw-pointers-and-unsafe-memory.md#55-integer-addresses)), which a body of the Kimi Kotonoha that writes these Fields restores before the value is used again:

  - **`Array<T>`.** `data` is null while `capacity` is 0, and otherwise a zero-byte `Raw.allocate` result or the start of an unreleased allocation of `capacity` elements, which `Raw.release` accepts as an `allocate` result. The pointer has that storage as provenance, a zero-byte result its own zero-length provenance, and has an `allocate` result's read and write authority within the limits of [§5.2.1](../spec/05-raw-pointers-and-unsafe-memory.md#521-access-conditions). The storage stays live until the capacity changes or the Array releases it. Each `data[i]` below `length` designates a distinct Place holding a complete element, and the storage holds no other value.
  - **`Slice<T>`.** With a positive `length`, `data` is nonnull and aligned, each `data[i]` below `length` designates a distinct Place of the viewed region, and the pointer has those Places as provenance, read authority and no write authority. With `length` 0 it has no provenance and may be null.
  - **`string`.** With a positive `length`, `data` is nonnull, each `data[i]` below `length` designates a distinct complete `u8` Place, and the pointer has those bytes as provenance, read authority and no write authority; they stay live while the string does. With `length` 0 it has no provenance and may be null. `releaseKind` is 0 for bytes no value owns and 1 for a heap block that the string's destruction frees.

  Only the Kimi Kotonoha's own sources rely on this bullet. For any other source these layouts and guarantees are implementation-defined, module-local and no external ABI.
- The layout of enums other than the nonnull Option, the string representation, object headers, reference-count storage, weak side tables, the maximum reference count, and all runtime metadata (type descriptors, value metadata, virtual-dispatch tables) are implementation-defined, module-local and not an external ABI. The lifecycle of counted objects, including the Abort at the count maximum, is defined in [§13.6.2](../spec/13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle) and [§13.6.3](../spec/13-operators-and-assignment.md#1363-weak-references).

```kimi
let some: Option<ref/i32> = .None   // One 8-byte word holding null.
let pair: (u8, u64) = (1, 2)        // Layout implementation-defined.
```

## 21.2. Foreign function ABI

The allowed `#LibraryImport` signature Types and their C meanings are defined in [§22.6](../spec/22-core-execution-and-foreign-functions.md#226-foreign-function-imports). On windows-x64 an import uses the Windows x64 C calling convention (LLVM `ccc`) with no `signext`, `zeroext`, `inreg`, `byval` or `sret`:

- `i8` and `i16` are passed at their own width, never widened by vararg promotion; unused upper register bits have no meaning.
- `ref/T`, `uniq/T` and `raw/T` pass the referent's address. `Option<ref/T>` and `Option<uniq/T>` use the nonnull Option representation ([§21.1.3](#2113-scalars-borrows-and-handles)): `None` is the null pointer.
- A Unit result is C `void`.
- `dllimport` and the native supply follow the library kind ([§20.4](20-compilation-configuration.md#204-native-libraries)).

At every call into and return from foreign code, the floating-point control state is the Windows x64 default: round to nearest even, denormals not flushed (DAZ and FTZ off), FP exceptions masked. Foreign code that changes it restores it before returning; the runtime never repairs it. Status flags left by Kimigayo code are unspecified. Generated code has no exception handlers (see [§22.6](../spec/22-core-execution-and-foreign-functions.md#226-foreign-function-imports) for the no-unwinding promise).

On linux-x64 an import uses the System V x86-64 C calling convention (LLVM `ccc`) with no `inreg`, `byval` or `sret`; the borrow, `Option` and Unit rules above apply. An `i8` or `i16` parameter or result is sign-extended, and a `u8` or `u16` one zero-extended, to 32 bits (`signext`, `zeroext`), as C compilers for that ABI expect. Each call extends by the Types of the import it calls, so two imports of one symbol that differ only in an 8- or 16-bit Type's signedness share one external declaration and each extend by their own Types. The floating-point control state at every foreign call is the same as on windows-x64.

On x86_64-unknown-none an import uses the same System V x86-64 C calling convention (LLVM `ccc`) under the profile's ABI ([§21.6.7](#2167-native-imports-and-backend-support)), with no `inreg`, `byval` or `sret`; the borrow, `Option` and Unit rules above apply. Every function of the module disables MMX, SSE and AVX and enables soft float, so a floating-point argument or result passes as an integer of its size holding its bits: the first `f64` argument in `rdi`, the second in `rsi`, the result in `rax`. Generated code reads or writes no floating-point register at a foreign call. No floating-point control state crosses the call: generated code and `kimi_backend` read and write none, and `kimi_backend`'s routines round to nearest even (compiler-rt's generic `fp_mode.c` in B9e's pinned source, DECISIONS T-M58).

The names `_fltused`, `__chkstk`, `main`, `memcmp`, `memcpy`, `memmove` and `memset`, the names x86_64-unknown-none's `kimi_backend` defines ([§21.6.7](#2167-native-imports-and-backend-support)), and names starting with `__kimi_` or `llvm.`, are reserved on every target. A `#LibraryImport` of a reserved name is an error at native resolution, and so are imports of one external symbol that disagree in signature or providing library (one reserved supply, or one native logical name of one Kotonoha, [§20.4](20-compilation-configuration.md#204-native-libraries)). Signatures agree when their parameters and results agree in physical form: integer Types of one width count as equal, as do all pointers. On every target an import is also compared with each profile's runtime import of its symbol ([§21.4.7](#2147-native-imports-and-backend-support)): `#LibraryImport("codec", "GetLastError")` is an error for linux-x64 too.

```kimi
group Native
    #LibraryImport("observer", "inspect")
    public func inspect(value: Option<ref/i64>, mode: i16) -> i32
// C: int32_t inspect(const int64_t *value, int16_t mode);
// Native.inspect(.None, 1) passes NULL.
```

## 21.3. Code generation

### 21.3.1. Generation policy

The implementation monomorphizes: after explicit-specialization selection ([§8.13](../spec/08-generics-constraints-and-contracts.md#813-explicit-full-function-specialization)) it generates a separate body for each closed instantiation that the output requires. Checks cover the whole checked set of [§8.15](../spec/08-generics-constraints-and-contracts.md#815-generic-body-checking), whether or not code is generated for it.

The internal function ABI (parameter passing, hidden arguments, result storage, calling conventions between Kimigayo functions), symbol names and optimization attributes are implementation-defined and may change between builds; independently generated modules have no binary compatibility. A `public` declaration is not a native export. The O0 and O2 optimization levels never change acceptance, results, effects, Abort codes or locations, cleanup or nontermination.

```kimi
func identity<T>(value: T) -> T => value@move

let a = identity(1)       // Generates identity<i32>.
let b = identity("x")     // Generates a separate body, identity<string>.
```

A volatile access of `i128` or `u128` (`Raw.readVolatile`, `Raw.writeVolatile`, [§5.6](../spec/05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations)) is two 8-byte accesses in an unspecified order.

### 21.3.2. Limits

Analysis and generation limits (a Compilation's module count, syntax depth, a syntax node's distance from its module root, a Type's height ([§A.4](appendices/A-compiler-requirements.md#a4-implementation-limits)), resolution work ([§10.6](../spec/10-overload-resolution-and-inference.md#106-usage-legality-and-operators): the checks of nested calls and leading-dot Cases against an expected Type ([§10.5.1](../spec/10-overload-resolution-and-inference.md#1051-argument-kinds)) that one outermost call's resolution starts, those of its nested resolutions included, each part once per distinct expected Type, and at most once more at each Type that a premise states of an application of an associated Type at its position ([§15.3.6](../spec/15-ownership-and-lifetime-analysis.md#1536-origin-inference), Applications)), instantiation growth, context depth, the closure of a declaration's premises ([§8.3.3](../spec/08-generics-constraints-and-contracts.md#833-recursion-and-finality): the premises of one scope ([§A.4](appendices/A-compiler-requirements.md#a4-implementation-limits)), the uses of one associated-Type binding along a chain), the conformances that the proof of one asks, a function body's size under default and `defer` expansion, analysis storage, string-interpolation nesting) are implementation-defined. Exceeding one is a Resource diagnostic ([§23.1.1](../spec/23-compiler-services.md#2311-categories)) at the affected declaration, call, statement or token (a Type's height: at the expression, written Type or conformance clause that forms the Type; resolution work: at the outermost call; the closure of premises: once for its declaration, at the declaration itself or, where a use is the first to reach the limit on the uses of a binding, at that use; the conformances of a proof: at the clause, the use or the call whose proof reaches the limit; the module count: at the root Project's project file); it never makes the program semantically invalid and does not stop independent checks. A Compilation over the module count analyzes none of its modules: its configuration is still checked, its sources are not, and its result is Completed ([§23.2.2](../spec/23-compiler-services.md#2322-results-and-acceptance)). A Compilation in which a directive outside excluded syntax cannot complete its selection, because a Condition is an Error only through parts that the syntax depth limit cut and no other part of the directive is in error, analyzes no semantic check ([§19.3](../spec/19-compile-time-directives.md#193-evaluation-and-selection)); its source checks run, and its result is Completed ([§23.2.2](../spec/23-compiler-services.md#2322-results-and-acceptance)). The body-size limit is checked where an expansion's copy would begin: no copy begins past it, and a copy of known size never ends past it; a refused copy is not built, and the omitting call or the `defer` statement reports it. Other layout failures are classified by [§8.15](../spec/08-generics-constraints-and-contracts.md#815-generic-body-checking) and [§23.1.1](../spec/23-compiler-services.md#2311-categories); inline storage cycles are not generation limits ([§21.1.1](#2111-common-rules)).

### 21.3.3. Checked operations

Arithmetic, conversion, shift, indexing and range checks Abort as the language rules require ([§13.3.1](../spec/13-operators-and-assignment.md#1331-built-in-numeric-operators), [§13.5.4](../spec/13-operators-and-assignment.md#1354-numeric-wrapping-and-bit-conversions), [§17.4.1](../spec/17-failure-handling.md#1741-causes)), with the codes of [§22.5.2](../spec/22-core-execution-and-foreign-functions.md#2252-abort-codes). A check is omitted only when its success is proven; a check whose failure is proven is replaced by the Abort.

**128-bit subset.** `i128`/`u128` storage, comparisons, bit operations, shifts, integer conversions and checked add, subtract, negate and multiply are supported. Division, remainder and conversions to or from `f32`/`f64`, including compound assignments, are Unsupported ([§23.1.1](../spec/23-compiler-services.md#2311-categories)), reported at the concrete use for every instantiation of the checked set ([§8.15](../spec/08-generics-constraints-and-contracts.md#815-generic-body-checking)), including unexecuted branches. Required compile-time evaluation ([§17.4.4](../spec/17-failure-handling.md#1744-builds-and-compile-time-evaluation)) and direct literal conversions ([§13.5.4](../spec/13-operators-and-assignment.md#1354-numeric-wrapping-and-bit-conversions)) of these operations are supported.

```kimi
func half(value: i128) -> i128 => value >> 1    // Supported.
func third(value: i128) -> i128 => value / 3    // Unsupported on windows-x64.
```

Floating-point operations use IEEE semantics without fast-math, reassociation or fusion. Stack exhaustion is detected with stack probes ([§17.4.3](../spec/17-failure-handling.md#1743-termination-and-cleanup)), except on x86_64-unknown-none ([§21.6.1](#2161-target)).

### 21.3.4. Kimi implementation Attributes

The Kimi Kotonoha this compiler provides ([§22.1](../spec/22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)) uses four implementation Attributes, recognized only in that Kotonoha's own sources. Their arguments are non-interpolated string literals:

| Attribute | Identifies |
| --- | --- |
| `#Lang("Name")` | the one declaration the compiler knows as `Name`: a required row of §22.1; a published operation ([§4.9.6](../spec/04-arrays-indexing-and-slices.md#496-loans-dependencies-and-call-effects), [§22.10.1](../spec/22-core-execution-and-foreign-functions.md#22101-writer-adapter)); an internal declaration the compiler calls, lays out or links; or an internal function whose calls the compiler writes as a form, never as a call (below). Each Name is declared once |
| `#Intrinsic("Name")`, `#Intrinsic("Family", "Member")` | a function whose definition the compiler generates; the family form's second argument names its case: for `Fail`, the fixed code of [§22.5.2](../spec/22-core-execution-and-foreign-functions.md#2252-abort-codes) with which it Aborts; for `Instruction`, the instruction of a row of [§21.6.8](#2168-machine-instructions)'s table by its AT&T mnemonic (`rdtsc`, `inb`), a control register's read or write by `rdcr` or `wrcr` and the register's number (`rdcr3`), and `sti` directly followed by `hlt` by `stihlt`; for `InterruptEntry`, the entry's variant, `plain` for `entry` or `code` for `errorCodeEntry` ([§21.6.9](#2169-interrupt-entries)) |
| `#CallerLocation` | a function whose failures report the invoking user expression ([§22.5.1](../spec/22-core-execution-and-foreign-functions.md#2251-abort-location)), which its private ABI carries |
| `#Unsupported` | a declaration whose every use this implementation reports as Unsupported at the use ([§23.1.1](../spec/23-compiler-services.md#2311-categories)) |

A Kimi function or constructor without a definition (§22.1: its Body omitted or holding only its leading region) is one of these: it carries `#Intrinsic` or `#Unsupported`; it is a constructor whose `#Lang` Name the compiler links to an internal function with the same parameters and premises, whose body defines it; or it is a `#Lang` function whose calls the compiler writes as a form, never as a call (`ViewStart`: the address `storage + start` ([§5.3](../spec/05-raw-pointers-and-unsafe-memory.md#53-pointer-arithmetic-and-indexing)) at which a view ([§4.8.4](../spec/04-arrays-indexing-and-slices.md#484-views-and-uniqslice)) starts, whether or not the view has an element there). Imports (`#LibraryImport`, §22.6) and Containers with empty bodies ([§6.1.1](../spec/06-declarations-and-containers.md#611-source-root-and-nested-containers)) are bodiless by their own rules.

## 21.4. Windows x64 runtime

### 21.4.1. Target

The windows-x64 profile targets `x86_64-pc-windows-msvc` with the baseline x86-64 CPU and SSE2; no other CPU feature is assumed. Generated functions carry Windows x64 unwind information for operating-system stack walking; it implements no language exception or cleanup. The toolchain is resolved as [§20.3.2](20-compilation-configuration.md#2032-builds-and-artifacts) describes.

### 21.4.2. Process entry and exit

An Application defines the external entry `__kimi_start` (linked with `/entry:__kimi_start`) and uses no C runtime startup. It performs runtime initialization, runs the program body ([§22.4](../spec/22-core-execution-and-foreign-functions.md#224-program-startup-and-static-storage)) and calls `ExitProcess(0)`. A Library defines no entry.

An Abort ([§17.4.3](../spec/17-failure-handling.md#1743-termination-and-cleanup)) writes one report to standard error and then calls `ExitProcess(1)`:

```text
path:line:column: abort CODE: Reason
```

Write the `path:line:column: abort CODE: ` prefix, the Reason bytes unchanged, and a final LF. A message may contain line breaks or NUL; neither is escaped or removed. When the operating system supplied an error code, append ` (win32=N)` after the Reason and before the final LF.

- `line:column` follows [§2.1](../spec/02-source-and-lexical-structure.md#21-source-text-and-lines); the code and reason come from [§22.5.2](../spec/22-core-execution-and-foreign-functions.md#2252-abort-codes), and the location from [§22.5.1](../spec/22-core-execution-and-foreign-functions.md#2251-abort-location).
- The logical source path is displayed with non-ASCII and control characters escaped as `\u{HEX}` and backslash as `\\`.
- If writing to standard error fails, the report is truncated and the process still exits with code 1.

```kimi
group Counter
    public func next(value: i32) -> i32 => value + 1

let n = Counter.next(2147483647)
// Main.kimi:2:44: abort KIMI_E_INT_OVERFLOW: Integer overflow
```

### 21.4.3. Memory

Allocation uses the runtime's allocator over memory pages that the platform maps (`VirtualAlloc` and `VirtualFree` on windows-x64). A block of up to 1,008 bytes is a slot of one of 22 size classes in a 4 KiB page of a 1 MiB region. A released slot is kept for reuse, by the releasing thread or in a kept batch; a page returns to its region once all its slots have come back to it, and a region whose pages have all returned is unmapped when its group, one of 16, already keeps four such regions. A block above 1,008 bytes that fits in 256 KiB with its 16-byte header takes a power-of-two size from a 1 MiB area and is kept for reuse after it is released; its pages are never unmapped. A larger block is mapped alone; when released, one of at most 1 MiB is kept in place of any block kept before, which is unmapped; one above 1 MiB is unmapped. A later block of the kept block's number of pages takes it instead of being mapped. Every heap allocation, including every `Raw.allocate` result of nonzero size, is aligned to 16 bytes. The largest alignment `Raw.allocate` supports is 16 ([§5.6](../spec/05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations)). The maximum object size is 2^63 − 1 bytes. A zero-byte `Raw.allocate` does not allocate. Allocation, release and size failures Abort with the codes of [§22.5.2](../spec/22-core-execution-and-foreign-functions.md#2252-abort-codes).

```kimi
let p = Raw.allocate<u64>(4)    // 32 bytes, 16-byte aligned on windows-x64.
unsafe => Raw.release(p)
```

### 21.4.4. Console output

`Console.writeLine` ([§22.7](../spec/22-core-execution-and-foreign-functions.md#227-console-output)) writes to the standard output handle (`GetStdHandle`) with `WriteFile`, without a NUL terminator. Redirected files and pipes receive the bytes unchanged; how a console displays non-ASCII text depends on its configuration. Writing to a standard handle opened for overlapped I/O has implementation-defined results (the test runner uses synchronous handles, [§20.6.3](20-compilation-configuration.md#2063-case-execution)).

```kimi
Console.writeLine("ありがとう")   // A pipe receives 15 UTF-8 bytes and LF.
```

### 21.4.5. Elapsed time and timers

`Time.Stopwatch` ([§22.8.2](../spec/22-core-execution-and-foreign-functions.md#2282-stopwatch)) and the task timers use `QueryPerformanceCounter` through the `Kimi.Windows` imports ([§22.8.3](../spec/22-core-execution-and-foreign-functions.md#2283-windows-counter-functions)). The counter frequency is cached in a Kimi-internal static `let` initialized on first use. On windows-x64 a failed `QueryPerformanceCounter` or `QueryPerformanceFrequency` call, or a negative counter value, is a clock failure (`KIMI_E_CLOCK`, [§22.5.2](../spec/22-core-execution-and-foreign-functions.md#2252-abort-codes)).

### 21.4.6. Tasks

How tasks are compiled and scheduled is implementation-defined within the guarantees of [§22.3](../spec/22-core-execution-and-foreign-functions.md#223-asynchronous-tasks) and [§24](../spec/24-suspension-and-asynchronous-tasks.md#24-suspension-and-asynchronous-tasks). This implementation runs one executor per thread, kept across `run` calls, with one I/O completion port; ready tasks resume in FIFO order (resume order is unspecified, [§22.3.2](../spec/22-core-execution-and-foreign-functions.md#2232-running-and-structured-operations)).

I/O waits realize the commit rules of [§22.3](../spec/22-core-execution-and-foreign-functions.md#223-asynchronous-tasks) with the completion port. A handle is associated with `FILE_SKIP_COMPLETION_PORT_ON_SUCCESS` where possible; an operation that completes immediately on such a handle commits at the call, and otherwise its completion packet commits the wait. A cancellation request calls `CancelIoEx`; the wait keeps its registration until the packet arrives and commits to cancellation only when the packet reports `ERROR_OPERATION_ABORTED`.

In steady state, task calls, waits, timers, channel operations, `shield` and repeated `run` calls allocate no heap memory; started children use pooled records.

### 21.4.7. Native imports and backend support

The runtime imports `kernel32` functions such as `VirtualAlloc`, `VirtualFree`, `GetStdHandle`, `WriteFile`, `GetLastError` and `ExitProcess`; the reserved `kernel32` supply is defined in [§20.4](20-compilation-configuration.md#204-native-libraries).

Every module defines `memcmp`, `memcpy`, `memmove` and `memset`, which generated code may call ([§21.2](#212-foreign-function-abi) reserves the names). A member of a supplied library that is linked into the program and gives a non-weak definition of one of them is an error at the link whatever the library's name ([§20.4](20-compilation-configuration.md#204-native-libraries): never resolved by link order); a weak definition there yields to the module's. The profile's backend support archive supplies only `__chkstk`. Every module defines `_fltused`. Toolchain adoption verifies that generated code needs no unsupplied backend helper; a missing helper fails adoption, never the linking of an individual program.

## 21.5. Linux x64 runtime

A linux-x64 Application is a static ELF executable for `x86_64-unknown-linux-musl` ([§20.3.2](20-compilation-configuration.md#2032-builds-and-artifacts)); storage is laid out as on windows-x64 ([§21.1](#211-storage-layout)). `emit` and `build` produce it whatever the host's profile target; `run` and running tests need it to be the host's profile target ([§20.3](20-compilation-configuration.md#203-commands)). This section describes the runtime of the modules the compiler generates for it.

### 21.5.1. Target

The linux-x64 runtime targets `x86_64-unknown-linux-musl` with the baseline x86-64 CPU and SSE2; no other CPU feature is assumed. Code is generated for a static ELF executable without position-independent code or an interpreter. Generated functions carry unwind tables (`.eh_frame`) for stack walking; they implement no language exception or cleanup. Generated functions probe the stack inline ([§21.3.3](#2133-checked-operations)). The minimum kernel is Linux 5.10; no version is checked at run time.

### 21.5.2. Process entry and exit

The runtime calls no C function: its platform operations (process setup, memory pages, writing, the clock and exit) are Linux system calls. An Application whose modules declare no `#LibraryImport` ([§22.6](../spec/22-core-execution-and-foreign-functions.md#226-foreign-function-imports)) defines the external entry `__kimi_start` and uses no C runtime startup. An Application whose modules declare any `#LibraryImport`, called or not, also requires the reserved supply `c` ([§20.4](20-compilation-configuration.md#204-native-libraries)) and defines `main` instead, which the C library's startup calls after initializing the C library. Either start ignores `SIGPIPE`, so a write to a closed pipe fails with `EPIPE`, then runs the program body ([§22.4](../spec/22-core-execution-and-foreign-functions.md#224-program-startup-and-static-storage)) and ends with exit status 0: `__kimi_start` calls `exit_group(0)`, and `main` returns 0 to the C library, whose `exit` runs `atexit` handlers. A Library defines no entry. An Abort writes the report of [§21.4.2](#2142-process-entry-and-exit) to standard error (file descriptor 2), with ` (errno=N)` in place of ` (win32=N)`, and calls `exit_group(1)` on either path, so no `atexit` handler runs.

### 21.5.3. Memory

Allocation follows [§21.4.3](#2143-memory) over anonymous private pages that `mmap` maps and `munmap` releases. A mapping that starts below 64 KiB is released and treated as a failed allocation.

### 21.5.4. Console output

`Console.writeLine` ([§22.7](../spec/22-core-execution-and-foreign-functions.md#227-console-output)) writes to file descriptor 1 with `write`, without a NUL terminator. A partial write continues after the bytes written, and an interrupted one (`EINTR`) is retried.

### 21.5.5. Elapsed time

`Time.Stopwatch` ([§22.8.2](../spec/22-core-execution-and-foreign-functions.md#2282-stopwatch)) reads the `clock_gettime` system call's `CLOCK_MONOTONIC` clock as a counter of nanoseconds, with frequency 10^9. A failed read or a negative value is a clock failure (`KIMI_E_CLOCK`, [§22.5.2](../spec/22-core-execution-and-foreign-functions.md#2252-abort-codes)).

### 21.5.6. Native imports and backend support

The runtime defines `memcmp`, `memcpy`, `memmove` and `memset` as on windows-x64: a member of a supplied library that the link loads and that gives a non-weak definition of one of them is an error at the link, and a weak one yields to the module's ([§21.4.7](#2147-native-imports-and-backend-support)). linux-x64 has no backend support archive: generated functions probe the stack inline ([§21.5.1](#2151-target)), and a module defines no `_fltused`. `c` is defined in [§20.4](20-compilation-configuration.md#204-native-libraries); a program that links it starts through its startup files ([§21.5.2](#2152-process-entry-and-exit)).

## 21.6. x86_64-unknown-none runtime

An x86_64-unknown-none Application is a static ELF executable for `x86_64-unknown-none`, which a boot loader starts without an operating system; storage is laid out as on windows-x64 ([§21.1](#211-storage-layout)). Its program supplies its platform ([§22.4.5](../spec/22-core-execution-and-foreign-functions.md#2245-platform)). No host runs its executables, so `run` and running its tests are Unsupported ([§20.3](20-compilation-configuration.md#203-commands)). This section describes the runtime of the modules the compiler generates for it.

### 21.6.1. Target

The x86_64-unknown-none runtime targets `x86_64-unknown-none` with the baseline x86-64 CPU without MMX or SSE; `f32` and `f64` addition, subtraction, multiplication, division, comparisons and conversions call the backend support archive's routines (soft float). Code is generated for the kernel code model and a static ELF executable linked at 0xFFFFFFFF80000000. Generated functions use no red zone and no stack check or probe: stack exhaustion is undefined behavior ([§17.4.3](../spec/17-failure-handling.md#1743-termination-and-cleanup)'s freestanding exception). Unwind tables are as on linux-x64 ([§21.5.1](#2151-target)).

### 21.6.2. Entry and boot

The executable follows the Limine boot protocol, base revision 6 (Limine's `PROTOCOL.md` at limine-protocol commit c5a7f597a,
implemented by Limine v11.2.1): it carries the base-revision tag and the higher-half direct map and memory map requests, and its entry is
`__kimi_start`, which expects 64-bit mode with the image mapped as linked and `.bss` zeroed, on the stack the loader provides (at least
64 KiB), which the entry realigns. If the loader did not accept the revision or left either request unanswered, the processor halts with
interrupts disabled before `start`. Otherwise `Boot.directMapOffset` is the direct map's offset, and `Boot.regions` points to
`regionCount` pointers, each to one entry of the loader's memory map, a `Boot.Region` whose `address`, `length` and `kind` are the
entry's `base`, `length` and `type` as Limine numbers them. The stack, the loader's page tables and its responses, the memory map's
entries included, lie in bootloader-reclaimable memory: a platform must not return them from `mapPages` or otherwise reuse them while
the program runs. The loader leaves the interrupt descriptor table undefined: until the program installs one, the effect of a processor
exception is undefined.

### 21.6.3. The platform

The runtime calls the program's platform members with these meanings:

- `mapPages(bytes)`: the start of a run of at least `bytes` bytes (the runtime passes a multiple of 4,096), 4,096-aligned, readable and
  writable, which nothing else uses until `releasePages` releases it; null, a result below 64 KiB and a result not 4,096-aligned are a
  failed allocation, and the runtime does not release such a result.
- `releasePages(run, bytes)` and `write(stream, text)`: 0 is a success; −1 a failure without a code; any other result a failure whose
  code, when it is positive, the Abort report prints as ` (platform=N)`; a negative code prints no number. `releasePages` receives a
  whole run that `mapPages(bytes)` returned, with the same `bytes`; `write` returns 0 only after writing every byte of `text`.
- `clock()`: monotonic nanoseconds; a negative result is a failure.
- `terminate(status)`: never returns.

While a member runs, an allocation, the runtime's call of a member for `Console` output or a clock read, and an Abort halt the
processor with interrupts disabled, without a report; a release (whose run may reach `releasePages`) and a member's own call of
another member are ordinary, except that `mapPages` releases no heap block while the allocator calls it: the allocator may hold
what that release needs, which could then wait forever.

The runtime keeps the platform value that `start` returns, called once before the startup body with the loader's `Boot`
([§21.6.2](#2162-entry-and-boot)), in storage of the platform struct's layout, which is not a static slot and is never destroyed
([§22.4.5](../spec/22-core-execution-and-foreign-functions.md#2245-platform)); every other member is called on that value, as its
`self`. `write`'s `text` is the bytes the runtime writes, as a `Text.Utf8Slice`.

### 21.6.4. Memory

Allocation follows [§21.4.3](#2143-memory) over the runs that the platform's `mapPages` maps and its `releasePages` releases
([§21.6.3](#2163-the-platform)).

### 21.6.5. Console output and elapsed time

`Console.writeLine` ([§22.7](../spec/22-core-execution-and-foreign-functions.md#227-console-output)) writes with the platform's
`write` to stream 1. An Abort writes the report of [§21.4.2](#2142-process-entry-and-exit) with `write` to stream 2, with
` (platform=N)` in place of ` (win32=N)`, and then calls `terminate(1)`; a failed write truncates the report. `Time.Stopwatch`
([§22.8.2](../spec/22-core-execution-and-foreign-functions.md#2282-stopwatch)) reads the platform's `clock` as a counter of
nanoseconds, with frequency 10^9; its failure is a clock failure (`KIMI_E_CLOCK`,
[§22.5.2](../spec/22-core-execution-and-foreign-functions.md#2252-abort-codes)).

### 21.6.6. Integer addresses

On x86_64-unknown-none, a raw pointer converted from an integer address reaches the memory or device at that address, with the provenance and authority the program's platform documents ([§5.5](../spec/05-raw-pointers-and-unsafe-memory.md#55-integer-addresses)). Every value a read of a device location of an integer Type gives is an initialized value of that Type, within that provenance. The guarantee names the storage an access reaches and the values placed within it; it does not fix the number or order of accesses ([§5.6](../spec/05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations)'s volatile accesses do).

### 21.6.7. Native imports and backend support

The runtime imports no function and the profile has no C library: the runtime's platform operations call the program's platform ([§21.6.3](#2163-the-platform)). The runtime defines `memcmp`, `memcpy`, `memmove` and `memset`, which generated code may call ([§21.2](#212-foreign-function-abi) reserves the names), and a module defines no `_fltused`. The profile's backend support archive ([§21.6.1](#2161-target)) is `kimi_backend` ([§20.4](20-compilation-configuration.md#204-native-libraries)), a static library built from compiler-rt 22.1.8's soft-float builtins for the profile's ABI (soft float, no red zone, the kernel code model), with no MMX, SSE or x87 instruction. It defines only the routines that generated floating-point operations call, the comparison routines their members define beside them, and the rounding-mode and inexact-flag helpers their members call: `__adddf3`, `__addsf3`, `__subdf3`, `__subsf3`, `__muldf3`, `__mulsf3`, `__divdf3`, `__divsf3`, `__cmpdf2`, `__cmpsf2`, `__eqdf2`, `__eqsf2`, `__nedf2`, `__nesf2`, `__ltdf2`, `__ltsf2`, `__ledf2`, `__lesf2`, `__gtdf2`, `__gtsf2`, `__gedf2`, `__gesf2`, `__unorddf2`, `__unordsf2`, `__extendsfdf2`, `__truncdfsf2`, `__fixdfsi`, `__fixdfdi`, `__fixsfsi`, `__fixsfdi`, `__fixunsdfsi`, `__fixunsdfdi`, `__fixunssfsi`, `__fixunssfdi`, `__floatsidf`, `__floatdidf`, `__floatsisf`, `__floatdisf`, `__floatunsidf`, `__floatundidf`, `__floatunsisf`, `__floatundisf`, `__fe_getround` and `__fe_raise_inexact`. `kimi_backend` is linked by need: the link loads a member only when a file it loads whole, or a member it has already loaded, references a routine the member defines. A program's static library must be compiled for the same ABI. The executable is linked through a linker script the compiler carries, and a project cannot supply one: it is laid out from [§21.6.1](#2161-target)'s address in three 4,096-aligned loadable segments, code (readable and executable), read-only data (readable) and writable data (readable and writable), and its writable data holds [§21.6.2](#2162-entry-and-boot)'s base-revision tag and requests between Limine's start and end markers.

### 21.6.8. Machine instructions

The group `Kimi.X86` declares x86-64 processor instructions as functions ([§22.1](../spec/22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)). It is declared where the Condition `arch == "x86_64"` holds ([§19.2.1](../spec/19-compile-time-directives.md#1921-built-in-conditions)): `pause`, `readTimestamp` and `cpuid`, with the struct `CpuidResult` that `cpuid` returns, wherever `X86` is declared, since those functions also run in user mode; the other functions, privileged, only where `os == "none"` also holds, since each faults in user mode. Elsewhere `X86` declares no such function. Each call executes its instruction once, and the compiler keeps it in program order with every memory access and every other function's call (a compiler barrier, not a processor fence).

| Function | Instruction | Safety |
| --- | --- | --- |
| `pause()` | `pause`, the spin-wait hint | safe |
| `readTimestamp() -> u64` | `rdtsc`, the time-stamp counter | safe |
| `cpuid(leaf: u32, subleaf: u32) -> CpuidResult` | `cpuid`, the processor's identification and feature information for `leaf` and `subleaf`; `CpuidResult` is a `#Layout("C")` Copy struct of `eax`, `ebx`, `ecx` and `edx: u32` | safe |
| `halt()` | `hlt` | safe |
| `disableInterrupts()` | `cli` | safe |
| `enableInterrupts()` | `sti` | safe |
| `readPort8(port: u16) -> u8`, `readPort16(port: u16) -> u16`, `readPort32(port: u16) -> u32` | `in` of one, two or four bytes | `unsafe` |
| `writePort8(port: u16, value: u8)`, `writePort16(port: u16, value: u16)`, `writePort32(port: u16, value: u32)` | `out` of one, two or four bytes | `unsafe` |
| `enableInterruptsAndHalt()` | `sti` directly followed by `hlt` | safe |
| `readCr0() -> u64`, `readCr2() -> u64`, `readCr3() -> u64`, `readCr4() -> u64` | `mov` from a control register | safe |
| `writeCr0(value: u64)`, `writeCr3(value: u64)`, `writeCr4(value: u64)` | `mov` to a control register | `unsafe` |
| `loadInterruptTable(descriptor: raw/u8)`, `loadDescriptorTable(descriptor: raw/u8)` | `lidt`, `lgdt` from the 10-byte limit and base at `descriptor` | `unsafe` |
| `loadTaskRegister(selector: u16)` | `ltr` | `unsafe` |
| `invalidatePage(address: raw/())` | `invlpg` of the page that holds `address` | `unsafe` |
| `readMsr(index: u32) -> u64`, `writeMsr(index: u32, value: u64)` | `rdmsr`, `wrmsr` of the model-specific register `index` | `unsafe` |

A function of the table is `unsafe` exactly when it accesses a device or changes the processor's address translation, descriptor tables or model-specific state; the others change no storage. `readMsr` is `unsafe` since a model-specific register's read may change the state it reports. `enableInterruptsAndHalt` is the idle wait: with interrupts disabled at the call, `sti` holds them off for one more instruction, so one pending at the call ends the `hlt` instead of running before it, which `enableInterrupts()` followed by `halt()` does not guarantee. `loadInterruptTable` and `loadDescriptorTable` read the storage their operand addresses and `invalidatePage` accesses none at its; none of them stores through its operand, and no other function has a raw operand. Each `- safety:` item of an `unsafe` function other than a port function is its caller's obligation: `loadInterruptTable`'s and `loadDescriptorTable`'s, that the 10 bytes at `descriptor` are live and the table they name stays live and unchanged while the processor may use it; `loadTaskRegister`'s, that `selector` names an available task-state segment descriptor and the segment stays live and unchanged while the processor may use it; `invalidatePage`'s, that the translation that follows keeps the program's storage within the program's platform contract; `writeCr3`'s, that the page tables at `value` stay live while the processor uses them and each translation they give, including after a later edit and its invalidation, keeps the program's storage within that contract; `writeCr0`'s and `writeCr4`'s, that the mode or extensions that follow keep the program's storage and execution within that contract; and `readMsr`'s and `writeMsr`'s, that `index` names a model-specific register the processor implements and, for `writeMsr`, that the state that follows keeps the program's storage and execution within that contract ([§21.6.6](#2166-integer-addresses)). A port function's `- safety:` item is its caller's obligation: the device at `port` may change any storage it can reach, and the caller keeps that storage within the program's platform contract ([§21.6.6](#2166-integer-addresses)). Calling a function of the table above is an environment effect ([§8.11.2](../spec/08-generics-constraints-and-contracts.md#8112-confined)): it accesses processor state outside the program. A `confined` implementation calls none of them, `pause`, `readTimestamp` and `cpuid` included. Calling `entry` or `errorCodeEntry` ([§21.6.9](#2169-interrupt-entries)) is no environment effect.

### 21.6.9. Interrupt entries

`Kimi.X86` declares, wherever it is declared ([§21.6.8](#2168-machine-instructions)), the frame the processor pushes on an interrupt in 64-bit mode and the two Contracts of interrupt handler Types. They execute nothing, so they are not under `os == "none"`.

| Declaration | Meaning |
| --- | --- |
| `#Layout("C") public struct InterruptFrame`, `Self is Copy`, with `public let` `ip`, `cs`, `flags`, `sp`, `ss: u64` | The frame as it lies in memory from its lowest address: 40 bytes, alignment 8, the Fields at offsets 0, 8, 16, 24 and 32 ([§21.1.2](#2112-layout-modes)). The Fields hold the interrupted code's `rip`, `cs`, `rflags`, `rsp` and `ss`. It declares no constructor and has no implicit one ([§6.3.6](../spec/06-declarations-and-containers.md#636-implicit-constructor)), so a program never constructs one. |
| `public contract InterruptHandler` with `func handle(frame: ref/InterruptFrame)` | The Contract of a handler for a vector without an error code. |
| `public contract ErrorCodeHandler` with `func handle(frame: ref/InterruptFrame, code: u64)` | The Contract of a handler for a vector that pushes an error code, which `code` receives. |

A handler Type conforms to them by the ordinary rules ([§8.6.3](../spec/08-generics-constraints-and-contracts.md#863-implementation-matching)).

The processor enters an interrupt through a gate of the interrupt descriptor table, whose code address the program supplies. Where `os == "none"` also holds ([§21.6.8](#2168-machine-instructions)), `Kimi.X86` declares the two `unsafe` functions that return it:

| Function | Handler Contract | Vectors |
| --- | --- | --- |
| `entry<H is InterruptHandler>() -> usize` | `InterruptHandler` | those that push no error code |
| `errorCodeEntry<H is ErrorCodeHandler>() -> usize` | `ErrorCodeHandler` | those that push one: 8, 10 to 14, 17, 21, 29 and 30 |

A call returns the code address of the interrupt entry of `H` for that function: a function the compiler generates, one for each handler Type and variant, which the program writes into a gate ([`loadInterruptTable`](#2168-machine-instructions)). The entry calls `H.handle` with the frame the processor pushed and, for `errorCodeEntry`, the error code, and returns to the interrupted code with `iretq`. It preserves the interrupted code's general-purpose registers, saves no XMM register (soft float, [§21.6.1](#2161-target)), and realigns the stack to 16 bytes before any call. `H.handle` may be a function body or a `#LibraryImport` function ([§22.6](../spec/22-core-execution-and-foreign-functions.md#226-foreign-function-imports)): the entry calls either, and the rules below bind an import's code as they bind a body.

`H.handle` must:

1. not allocate or release storage (a destruction that releases storage included), write to `Console`, Abort on purpose, or start or wait for a task;
2. access only static storage whose slots were Initialized before interrupts were enabled (a handler's access of a slot the interrupted code is initializing Aborts with `KIMI_E_STATIC_CYCLE`, [§22.4.3](../spec/22-core-execution-and-foreign-functions.md#2243-static-initialization));
3. share storage with the code it interrupts only through volatile accesses ([§5.6](../spec/05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations)) on both sides, or while that code has interrupts disabled.

These rules are the `- safety:` obligation of the `unsafe` call of `entry` or `errorCodeEntry`, not a checked rule. A call of either returns an address and runs nothing: `H.handle`'s effects enter no caller's summary ([§15.6.4](../spec/15-ownership-and-lifetime-analysis.md#1564-calls)), because the processor, not the program, calls the entry, and the call is not an environment effect ([§8.11.2](../spec/08-generics-constraints-and-contracts.md#8112-confined)), so a `confined` implementation may make it.

The none runtime runs each platform member with interrupts disabled (RFLAGS saved before the member and restored after it). A handler runs during a member only after a processor exception raised inside it, a non-maskable interrupt, or a maskable interrupt the member enabled itself (`X86.enableInterrupts`, `X86.enableInterruptsAndHalt`), and [§21.6.3](#2163-the-platform)'s rules while a member runs then hold for it: its clock read or Abort halts the processor with interrupts disabled, without a report. Otherwise a handler's clock read is ordinary, and an Abort inside it (a failed check) is an ordinary Abort. The runtime's exit begins with `cli`, so an ordinary end and every Abort end with interrupts disabled.
