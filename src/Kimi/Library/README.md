# Embedded Kimi sources

These files ship as resources in the compiler assembly. They are the source of
the currently implemented Kimi declarations, not the complete required library.
SPEC Chapter 22 and its references remain authoritative. The public API is
summarized in [LIBRARY.md](../../../docs/LIBRARY.md); this file covers how the sources are
embedded and implemented.

- Put ordinary types, Contracts and method bodies in `.kimi` files, subject to the
  Text implementation policy below. Add new source
  files to `KimiLibrarySources.Sources.All`; the project embeds `Library/*.kimi`.
  Root-level functions follow ordinary startup parsing, so library helper
  functions belong inside declaration containers such as groups or structs.
- `Slice.kimi` and `Array.kimi` declare the compiler-managed sequence Types; their storage and
  metadata are supplied by the compiler. Array's operations are Kimigayo bodies over
  `Storage.ArrayRepr<T>` (DECISIONS R8-M2, R8-M3, R8-M5); its two constructors take theirs from `initCapacity` and `initRepeating`.
  The internal group `Kimi.Storage.FixedArray` in `Storage.kimi` holds the fixed-array receiver
  functions. The `length` and `indices` of a fixed array stay compiler sequence metadata, shared
  with Array and Slice: a group declares functions, not Properties, and the fixed length folds to `N`.
- A single-position operation that calls an internal `isize` operation passes a resolved position on its
  own path (`match index.tryResolve(length)`, with `-1` on the `None` path) rather than a merged
  `PositionSyntax.resolved` value, where LLVM cannot relate the merged value to the length (as for
  the one-element move of `insert(^1, value)`). `swap` passes both positions merged: `swapAt` checks
  both before its equal-position shortcut, so `-1` still fails its one check.
- Array and fixed-array read APIs retain small Kimigayo wrappers over the same Position/PositionRange
  resolution used by Slice. Their required equivalence is observable behavior, not a fixed internal
  call graph: delegation through a full Slice would create a whole-sequence view before a failed try
  lookup. Keep the native API-equivalence, receiver-once and Partial Move checks when changing this
  choice, and measure any claimed benefit before replacing the wrappers.
- `Comparison.kimi` declares Equatable and Comparable as ordinary Contracts with
  recognized identities, and the group `Comparison`, whose `compare` calls the Contract's.
  Primitive witnesses use compiler lowering; user witnesses use ordinary calls with the
  same ownership and effect checks.
- Array's two sorting overloads use the same heapsort traversal in Kimigayo. The
  default overload calls Comparable directly: a generic anonymous Callable adapter
  is not supported yet. The child-index calculation is bounded by the internal-node
  test before multiplication. Both overloads swap initialized elements without
  Copy, destruction or allocation; stored concrete callbacks execute through the
  ordinary value-call path.
- Dictionary algorithms belong in Kimigayo sources; see the implementation
  boundary below. Private storage functions are not public library APIs.
- `Windows.kimi` contains ordinary `#LibraryImport` declarations; `Time.kimi` contains Duration,
  Stopwatch and the counter conversion algorithms. Both join `KimiLibrarySources.Sources.All`
  and follow normal Binding, ownership analysis and lowering. Only reachable library imports
  are emitted. The private `counterFrequency` is initialized by the ordinary first-access static
  protocol; it has no compiler-recognized name or special startup hook.
- `Iteration.kimi` declares the public `Kimi.Iteration` adapters (`owning`, `borrowing`, `OwningIterator<I>`, `BorrowingIterator<I>`) as ordinary Kimigayo.
- A declaration the compiler implements is written in its container without a Body and carries `#Intrinsic` (or
  `#Unsupported`; a linked constructor carries `#Lang`, as does `Storage.viewStart`, a function whose calls the compiler
  writes as a form, never as a call): `Console.writeStdout` in `Formatting.kimi`, the object
  factories and strong `clone` in `Operations.kimi` (with the three `#Unsupported` ones over a `Weak`), Array's two constructors in
  `Array.kimi`, the storage operations in `Storage.kimi`, the raw operations in `Raw.kimi` and `Test.tempDirectory` in
  `Test.kimi`.
  A catalog link may instead name an internal source function of the same
  struct as a bodiless constructor's definition (`Array.init(! capacity:)` → `Array.initCapacity` and
  `Array.init(! repeating:count:)` → `Array.initRepeating`, SPEC 22.1); calls select and present the public constructor and
  execute the implementation. Ordinary
  helpers in these containers use the normal compilation pipeline; this is not
  public syntax for declaring a user intrinsic or omitting a function body.
- `Storage.kimi` implements contiguous shared/exclusive `splitFirst` by borrowing raw element
  Places (SPEC 5.2.2), and owning `takeFirst` by taking them with `@move`.
  Array and fixed-array `tryGetPairUniq` share its ordinary Kimigayo position resolution
  and disjoint pair splitting, using logical positions even for zero-sized elements.
  Its owning remainder destroys unreturned elements in reverse order in a concrete
  generic `drop`, then calls `Raw.release`. Only handle
  construction, capability creation and raw region release remain compiler operations.
- A recognized declaration carries `#Lang("<KimiDeclarationId member>")`, and only a declaration a C# reader names has a
  member (the owner's O-307 (a)); a `KimiLibraryCatalog` entry holds only the facts its source cannot state.
  `KimiLibraryShapeTest` fixes the shapes the compiler and the runtime rely on, so a change to them updates that test
  with its compiler consumer. `KimiDeclarationId` values are in-process indices (the catalog's members first, in the
  order of its entries, the internal declarations last); never derive them from source order. Ordinary helper
  declarations need no ID. A catalog entry without its declaration, or a `#Lang` that names no member or names one
  twice, fails library construction.
- The library declares no parameter default, a lasting rule (DECISIONS R8-M32; `KimiLibraryShapeTest.TheLibraryDeclaresNoParameterDefault`).
- Preserve reference identity through binding. Call lowering must use the
  recognized symbol (its lang item or its `Definition`), never a user-visible spelling.

Source text and successfully lexed immutable tokens are cached and shared. Source
documents, ASTs, symbols and binding state remain compilation-local; no cached
item retains a compilation. Token publication is thread-safe, and lexical errors
are reported per compilation rather than cached. Rebinding does not perform
resource IO, lexing or parsing. Keep the allocation checks in `CoreCatalogTest` and use
`KimiLibraryBenchmark` for initialization and warm-binding measurements.

Recognition does not prove runtime support. A declaration this implementation does not support is written with
`#Unsupported`; every use outside such a declaration is `Unsupported_Kd` (SPEC 22.1, IMPL 21.3.4). Every catalog entry has a
source declaration. Use `GetSymbol` for ID lookup.

## Dictionary implementation policy

[DictionaryStorage.kimi](DictionaryStorage.kimi) is compiled through ordinary
Binding, ownership analysis and generation. It implements initialization, ordered
search, insertion links, free-slot reuse, unlinking, reverse cleanup, compaction
and shrink-to-fit, reserve, checked capacity growth and append decisions. Its private `Handle` and `Links` records use explicit
C layout to agree with the backend; they do not define a public collection ABI.
Key search (`findEntry`, through `Storage.findDictionaryLink`) calls `stored.equals(search)` under `K`'s Equatable
conformance, and `Storage.destroyDictionaryEntries` destroys entries in reverse insertion order, each value before its key;
both are ordinary generic source. A Dictionary's drop glue calls `Storage.destroyDictionary`, which destroys the entries
through `destroyDictionaryEntries` and then releases the slot storage, or `Storage.releaseDictionary` when neither `K` nor
`V` needs a drop; the owning remainder's drop calls `destroyDictionary` too. The library has no callback: the MIR generator
fails at a literal's duplicate key directly.

`Dictionary.tryGet` in [Dictionary.kimi](Dictionary.kimi) searches through the standard shared storage remainder and
constructs its optional reference through ordinary generic source. `remove` shares that typed key search, unlinks one entry
and transfers its complete key/value Types into the optional pair through ordinary source. `clear` uses a private unsafe projection of the mutable
handle and entry stride, and shares typed reverse destruction with the owning remainder. The projection acquires no entries
and exposes no public ABI. The three iteration entries also use Kimigayo.
Dictionary declares `UniqIndexable<K>` with ordinary `index` and `indexUniq` bodies over those remainders.
Subscripts, direct calls and generic Contract calls share these bodies; catalog metadata adds a private caller-location pair to their
physical ABI so the missing-key primitive reports the access rather than the embedded source.
The same catalog metadata and private ABI carry the caller context through Position/range `resolve`, integer range
iteration entries and their `starting` helpers, and Array `truncate`. Their Kimigayo bodies choose the failure;
`Storage.indexBounds` reports every failure of an aborting position or range operation and `Storage.argumentOutOfRange` only a
numeric argument out of range; both at the forwarded location. Ordinary user `$abort` is unchanged.
`tryInsert` and `insertOrReplace` search through the shared storage remainder in ordinary source. The private
`DictionaryStorage.placeEntry` appends one slot and places the acquired pair, carrying the standard operation's caller location
for growth failure; `DictionaryStorage.replaceValue` moves a live entry's value out through `DictionaryStorage.valueAt` and
initializes the vacated value Place with the replacement (`Raw.initialize`), so replacement secures the old value before
placing the new one. `insertOrReplace` destroys the unused input key through ordinary cleanup.
`reserve` and `shrinkToFit` call `DictionaryStorage.reserveEntries`/`shrinkEntries`, caller-location source bodies like
`resolve`: growth, append and compaction call `Raw.allocate`/`Raw.release`, which report the forwarded location inside
such bodies, and the private `Storage.countOverflow`, `allocationSizeExceeded`, `tryAllocateBytes` and `transferBytes`
primitives (SPEC 22.2). No callback carries the location: a call through an erased or generic Callable value has
unknown environment effects, which `confined` users of `reserve`/`tryInsert`/`shrinkToFit` exclude, and a captured
location would need a heap environment.
Every Dictionary operation is a Kimigayo body over common memory/ownership
primitives (DECISIONS R8-M8, R8-M11, R8-M12); add no Dictionary algorithm as hand-written LLVM IR.
Platform allocation/release, byte transfer, physical representation and verified
typed ownership operations remain compiler responsibilities. Keep the original
operation's Abort location when bridging platform failures. Nonempty literals initialize a live empty handle, acquire
and check each key before acquiring its value, and transfer each completed pair through the same typed placement bridge
as insertion. The partial handle and pending key use ordinary temporary cleanup on an early return. Growth copies the high-water slot range,
including free links, and publishes the new buffer only after allocation succeeds. Geometric rounding saturates at the representable
entry count; it never rejects an otherwise representable minimum. The shrink path keeps its separate nullable-allocation contract.

`DictionaryLibraryTest` checks ordinary source compilation, private access,
symbol identity, record layout and omission from programs that do not use
Dictionary. The Dictionary operation, order, shrink and cost suites exercise the
source implementation at O0/O2, including allocation failure and warm compiler
allocation checks. These checks establish behavior and allocation bounds, not
an unmeasured runtime speed improvement.

## Text implementation policy

Text and UTF-8 formatting are Kimigayo bodies. Three operations still use compiler-supplied LLVM IR: float
conversion (`Storage.formatFloat`, with the [generated Ryu conversion cores](../../third_party/ryu/README.md)), i128
decimal formatting (`Storage.formatInteger128`, an interim intrinsic, RQ16) and the erased writer's reservation
(`Storage.erasedReserve`, a call through a code address) (DECISIONS R8-M16, R8-M18, R8-M22, R8-M30, R8-M34, R8-M46,
R8-M48).
This is an accepted implementation choice within Kimigayo's LLVM-based backend;
portability alone does not require a rewrite in Kimigayo. LLVM IR implementation
is not a language requirement, and retaining it does not imply that it is faster
than a Kimigayo implementation.

As Kimigayo's features mature, these operations may be considered for implementation
in Kimigayo. A port is optional: compare its compilation time and runtime performance,
including allocations, with the existing LLVM IR implementation before deciding
whether to adopt it. Use equivalent workloads, target, toolchain and optimization
settings, and include the cost of compiling the library code in the comparison.
Either implementation must preserve the specified behavior, borrowing guarantees
and allocation/copy requirements.
