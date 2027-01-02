# Kimigayo Style

Coding conventions for Kimigayo source. [SPEC.md](SPEC.md) takes precedence. Style cleanup must preserve
specified API and Contract signatures.

## 0. Scope and rule levels

| Tag | Meaning | Kimi library and specification examples | Other Kimigayo code |
| --- | --- | --- | --- |
| `[Language]` | A language requirement, summarized for context | Required by SPEC | Required by SPEC |
| `[Kimi]` | A library coding convention | Required | Recommended |
| `[Advice]` | A recommendation | Explain deviations when reviewing changes | Recommended |

The Kimi scope is `src/Kimi/Library` and examples in `spec/`; other code includes user programs, `docs/examples/`,
milestones and tests. A tag covers its paragraph and any table, list or example it introduces.

Apply conventions to changed declarations, without unrelated formatting or behavior changes. Examples
may omit context, bodies and documentation, or use explicit syntax for teaching; they need not be complete
programs. Hypothetical APIs do not imply support; see [STATUS.md](STATUS.md).

[Kimi] Write `value@obj`, `value@rc` or `value@arc` for ordinary object creation, with `@move` for a Non-Copy Place.

[Kimi] Write `handle@clone` for another owner of the same object, without `@ref` before it.

[Kimi] Write `place@exchange(value)` where the old value is used, and `place = value` where it is not.

## 1. Naming

### 1.1. Names and files

`[Kimi]` Use these forms:

| Declaration | Form | Examples |
| --- | --- | --- |
| struct, enum, group | UpperCamelCase noun; a group names its domain | `ResolvedRange`, `Option`, `Text` |
| Contract | UpperCamelCase capability adjective or role noun | `Equatable`, `Indexable`, `Iterator`, `BufferWriter` |
| enum Case, associated Type | UpperCamelCase noun or adjective | `Some`, `None`, `Item` |
| Type parameter | One capital letter, or an UpperCamelCase role | `T`, `E`, `K`, `V`, `F`, `Key` |
| length parameter | One capital letter | `N`, `M` |
| Semantics parameter | One lowercase letter | `s` |
| Origin | lowerCamelCase noun naming the borrowed source | `source`, `target` |
| function | lowerCamelCase operation name; see the variants below | `append`, `validateUtf8`, `toString` |
| Property | lowerCamelCase noun; Boolean names use `is`, `has` or `can` | `length`, `capacity`, `isEmpty` |
| parameter, local | lowerCamelCase name describing its role | `index`, `destination` |
| file | UpperCamelCase `.kimi`, named for its main declaration or topic | `Array.kimi`, `DictionaryStorage.kimi` |

- `[Language]` Names are case-sensitive and must be in NFC; `_` alone is not a Name
  ([SPEC §2.5](spec/02-source-and-lexical-structure.md#25-names)).
- `[Kimi]` Treat acronyms as words: `Utf8Writer`, not `UTF8Writer`. Use familiar abbreviations such as
  `min`, `max` and `utf8`; prefer `index` to `idx`.
- `[Kimi]` Put helpers in their domain's group or struct, not a catch-all `Utils` or `Helpers` group.
- `[Advice]` Avoid giving a control-flow label the same name as a value visible in its active scope.
  Labels and values remain separate namespaces; this recommendation changes no language validity.
- `[Advice]` Put one primary public declaration in each file. Split large Types by topic, preserving
  storage order (§2.2).

### 1.2. Related operations

`[Kimi]` Follow these naming patterns, including the pairs in
[SPEC §4.9.1](spec/04-arrays-indexing-and-slices.md#491-common-rules):

| Relationship | Pattern | Examples |
| --- | --- | --- |
| New value / in-place change | Past participle / verb | `sorted` / `sort`, `reversed` / `reverse` |
| Shared / exclusive borrowing variants | Add `Uniq` to the exclusive variant | `tryGet` / `tryGetUniq`, `index` / `indexUniq` |
| Inspect / advance or take | Different verbs; against a Property, verb + noun | `peek` / `next`, `reading` / `nextReading` |
| Observe through a Property / consume the receiver to take the value | Noun Property / `into` + noun function | `item` / `intoItem` |
| Conversion to another value Type | `toX` | `toString` |
| Borrowed view construction | A noun naming the view | `utf8` |

`[Kimi]` `Uniq` identifies exclusive receiver access; the signature determines result capabilities.
For example, `iterateUniq` need not yield exclusive references. Failure-related names follow §5.2.

## 2. Layout and organization

### 2.1. Formatting

- `[Language]` Each indentation level is four spaces; tabs are forbidden in indentation. A body is
  `=> item` on the header's ending line or an indented block
  ([SPEC §2.1](spec/02-source-and-lexical-structure.md#21-source-text-and-lines)).
- `[Kimi]` Use `=>` for a short, single-item body that fits on one line. Otherwise use a block.
- `[Kimi]` A header longer than 120 columns has one generic parameter on a line, its requirement with it and a comma behind
  each. The closing `>` starts the next line at the header's indentation and takes the rest of the signature with it, an
  Origin header first:

  ```kimi
  /// - safety: `storage` refers to `length` initialized, readable elements while `s` lives.
  unsafe func findFirst<
      T,
      F is Callable<(ref/T) -> bool>,
  > {origin s} (storage: raw/T, length: isize, matching: ref/F) -> Option<ref{s}/T>
      let values: Slice<T>{s} = unsafe => Raw.slice(storage, length)
      for value in values
          if matching(value) => return .Some(value)
      return .None
  ```
- `[Kimi]` Write the task slot and the task argument `task;` with no space before the `;` and one space after it
  when an item follows on the same line: `(task;)`, `(task; url: ref/Url)`, `fetch(task; url)`
  ([SPEC §24.2.1](spec/24-suspension-and-asynchronous-tasks.md#2421-form)).
- `[Kimi]` Write ordinary comments as `// ` followed by a sentence explaining intent or a non-obvious
  constraint. Cite rules as `SPEC 4.9.1`.

### 2.2. Declaration order and spacing

`[Kimi]` Where the container permits them, arrange declarations in this order:

1. Constraints and conformances.
2. Associated Types.
3. enum Cases.
4. Stored Properties, then computed Properties or Contract Property requirements.
5. Constructors, then `drop`.
6. Functions grouped by operation, with public API groups before helper-only groups. Keep overloads adjacent
   and shared variants before exclusive variants.
7. Nested Types.

`[Kimi]` Preserve Field order and layout contracts. Do not regroup `let` and `var` Fields or move them
across fragments for style: logical order controls initializer effects and reverse destruction
([SPEC §6.2.1](spec/06-declarations-and-containers.md#621-logical-declaration-order),
[§16.3.2](spec/16-scope-exit-and-destruction.md#1632-component-destruction)).

`[Kimi]` In a function requirement's Constraint region, write Constraint Clauses, then Origin clauses, then
`effect` clauses. In a Contract body, place `effect Ancestor.name ...` specifications after the `associate`
specifications they rely on ([SPEC §8.11](spec/08-generics-constraints-and-contracts.md#811-effect-bounds)).

`[Kimi]` Declare a requirement effect bound only where callers need it. Adding a bound obliges every implementer; removing one
breaks callers that rely on it, so treat both as API changes. Do not restate a bound that an ancestor already
declares; the restatement is valid but adds nothing.

- `[Kimi]` Separate declaration groups with one blank line. Use one blank line between constructors,
  `drop`, functions, computed Properties with bodies, and top-level declarations. Related bodyless
  signatures or simple stored declarations may stay consecutive.
- `[Advice]` Inside a body, separate logical steps with a blank line.

`[Kimi]` Declare a Callable effect bound only where the body relies on it. Adding one restricts callers and removing one admits more; treat both as API changes (SPEC §8.11.4).

## 3. API design

### 3.1. Receivers

- `[Language]` Within one function group, all functions that have a receiver share one receiver shape.
  Receiverless functions do not participate in this rule
  ([SPEC §7.3](spec/07-functions-and-callable-values.md#73-receivers)).
- `[Kimi]` Use bare `self` for read-only methods and `self: uniq/Self` for mutation. Write the full Type
  when stating an Origin or explaining a language rule.
- `[Kimi]` Use `self: Self` when consuming the value or passing a small Copy value such as a Slice handle.
  Use a Type function, without `self`, for an operation that needs no existing instance.

### 3.2. Parameters and overloads

- `[Kimi]` Name parameters by role. Leave an argument positional when the operation explains it:
  `values.append(item)`, `values.remove(2)`.
- `[Kimi]` Use `!` to require names where positions are ambiguous, especially for Booleans, counts,
  capacities or two similar inputs: `init(! start: isize, end: isize)`.
- `[Advice]` Use `external as internal` when it improves the call:
  `of as value: ref/T` permits `firstIndex(of: target)`.
- `[Kimi]` Overloads describe the same operation with different input forms. Take a position or a range as
  one generic parameter, `P is Position` or `R is PositionRange`, instead of an overload per Type; the
  generic entry only resolves it and delegates to a common `isize` or `ResolvedRange` body.
- `[Kimi]` A try-prefixed operation is the try form of the operation with the same inputs: `tryGet(k)` is
  the try form of `x[k]` for a position, as Dictionary's `tryGet` is for a key, and `trySlice(r)` for a range.
  Constraints alone never distinguish overloads (SPEC §9.1), so a position and a range entry need different names.
- `[Language]` The functions of one Name acquire corresponding parameters of overlapping Types in one mode:
  `T` and `ref/T`, or `ref/T` and `uniq/T`, cannot share a position
  ([SPEC §7.4](spec/07-functions-and-callable-values.md#74-parameter-acquisition-shape)). Give operations
  that acquire an input differently different names: `sorted` / `sort`, `index` / `indexUniq`,
  `borrowStorage` / `borrowStorageUniq`.
- `[Kimi]` Choose defaults that are common, cheap, free of observable effects and require no allocation.

### 3.3. Properties and comparisons

- `[Kimi]` Time durations expose `seconds`, `milliseconds` and `microseconds` as f64 observations;
  `rawMicroseconds: u64` is the exact integer representation. Read a running clock through `elapsed()`.
- `[Kimi]` Use a Property for a stable observation with no explicit arguments, allocation or observable
  effects, and O(1) cost: `length`, `capacity`, `isEmpty`. Use functions for work such as `sorted()`.
- `[Language]` A getter reads through `ref/Self` and a setter writes through `uniq/Self`; an operation that
  needs exclusive access to its receiver, or consumes it, is a function
  ([SPEC §11.3](spec/11-properties.md#113-accessor-functions)).
- `[Kimi]` Name a function that consumes its receiver to yield the value a Property observes `into` + noun
  (`item` / `intoItem`), and one that advances state and reports it verb + noun (`reading` / `nextReading`).
- `[Kimi]` Use `Equatable.equals` and `Comparable.compare` for equality and ordering. The latter returns
  a negative, zero or positive `i32`. Do not introduce competing comparison Contracts or Boolean
  `lessThan` callbacks for the same purpose.

### 3.4. Integer arithmetic and conversions

[Kimi] Arithmetic implementations use the canonical requirement names (`added`, `subtracted`, `multiplied`, `divided`, `remainder`, their `From` forms, and `negated`) and let the common bounded inference rule determine Output when the declared result exposes it unambiguously. Write an explicit `associate` when the public result should remain fixed independently of implementation signatures, or when inference cannot determine it. Document domain, rounding and failure guarantees; do not imply algebraic laws, Copy or allocation-free behavior from conformance alone. Use named mutation methods when callers need explicit buffer reuse. See [arithmetic Contracts](spec/13-operators-and-assignment.md).

- `[Kimi]` Make a wrapping integer Type visible on the line that introduces it: a Type annotation,
  `@Wrapping<…>` or `@wrap<Wrapping<…>>`. Inference alone hides whether a line wraps or checks
  ([SPEC §3.1.1](spec/03-types-and-values.md#311-wrapping-integer-types)).
- `[Kimi]` Write computations that are meant to wrap with `Wrapping<T>` and `@wrap`; do not avoid checks
  by masking or by computing in a wider Type.
- `[Kimi]` Enter and leave a wrapping integer Type over the same integer argument with `@`
  (`x@Wrapping<u64>`, `w@u64`); use `@wrap` only across a width or signedness boundary
  ([SPEC §13.5.4](spec/13-operators-and-assignment.md#1354-numeric-wrapping-and-bit-conversions)).

### 3.5. Tasks

- `[Language]` A function may suspend only when its parameter list begins with the task slot `task;`, and only at
  a task call, a call whose argument list begins with `task;`. One function group has one task-slot shape
  ([SPEC §24.2](spec/24-suspension-and-asynchronous-tasks.md#242-task-slots),
  [§24.3](spec/24-suspension-and-asynchronous-tasks.md#243-task-calls)).
- `[Kimi]` Give an operation that may wait a task slot and no task-free or `Async`-suffixed counterpart:
  `Io.File.open(task; path)`, not `open` beside `openAsync`. The specified exceptions are `Async.run`, the bridge
  from code without a task, and `Console.writeLine`, which stays synchronous
  ([SPEC §22.3.5](spec/22-core-execution-and-foreign-functions.md#2235-sequences-and-blocking-calls)).
- `[Kimi]` Take the bounds of concurrent work as required named arguments without defaults: `limit` for the
  children that run at once, `capacity` for buffered items and `grace` for the delay before cancellation reaches
  a shielded body, as in `Async.each(task; rows.iterateUniq(), fix@ref, limit: 16)`.
- `[Kimi]` In a body with a task slot, pass the task on: `fetchPage(task; url)`. Use `Async.run` only to bridge
  from code without a task slot; inside a task it suspends every task of the enclosing trees until it returns
  ([SPEC §22.3.2](spec/22-core-execution-and-foreign-functions.md#2232-running-and-structured-operations)).
- `[Advice]` Split CPU-heavy work into an inner loop without task calls, in a separate plain function, and an
  outer loop that calls `Async.checkpoint` between chunks. A loop that calls `checkpoint` keeps its live values in
  the task frame and is not vectorized
  ([IMPL §21.4.6](impl/21-layout-runtime-and-code-generation.md#2146-tasks)).

```kimi
func sum(values: Slice<u64>) -> u64                 // Plain: no task slot and no task call.
    var total: u64 = 0
    for index in values.indices
        total += values[index]
    return total

func sumAll(task; values: ref/Array<u64>) -> Result<u64, Async.Cancelled>
    var total: u64 = 0
    var start: isize = 0
    while start < values.length
        var end = start + 4096
        if end > values.length => end = values.length
        total += sum(values[start..end])
        start = end
        try Async.checkpoint(task;)                 // Suspends only between chunks.
    return .Ok(total)
```

## 4. Ownership and borrowing

### 4.1. Inputs

`[Kimi]` Choose input acquisition by what the operation needs:

| Need | Parameter | Caller with an owned Place |
| --- | --- | --- |
| Read a small Copy value | `T` | `f(value)` |
| Read other values | `ref/T` | `f(value)` |
| Mutate the caller's value | `uniq/T` | `f(value@uniq)` |
| Store, return or consume a value | `T` | `f(value@move)`; a Copy value may be passed bare |

`[Kimi]` Pass integers, `bool`, positions, ranges and `Slice` by value; borrow large Copy aggregates.
Do not consume a Non-Copy input merely to inspect it. Temporaries and existing references follow ordinary
acquisition and Reborrow rules.

`[Advice]` Prefer ownership and borrows to `rc`/`arc` unless sharing is part of the design. Keep borrows
short; save independent observations such as `length` before mutation when that preserves the algorithm.

### 4.2. Results and element access

`[Kimi]` Distinguish these operations:

| Intent | Result |
| --- | --- |
| Index an existing element | `ref{self}/T` or `uniq{self}/T`, following Indexable |
| Find an element that may be absent | `Option<ref/T>` or `Option<uniq/T>` |
| Copy a snapshot | `T`; state Copy constraints or explicit copying costs |
| Remove or otherwise transfer an element | `T` or `Option<T>`, with the transfer documented |

`[Kimi]` Keep a lookup's reference result independent of the element's Copy capability, as in `tryGet`.
A function lends an existing element through the reference it returns; only `receiver[key]` follows the reference of
`index` or `indexUniq`, and a caller of any other function follows it with `@follow`
([SPEC §4.7.1](spec/04-arrays-indexing-and-slices.md#471-index-expression-resolution), [§7.1](spec/07-functions-and-callable-values.md#71-declarations-bodies-and-results)).

`[Kimi]` State result Origins where permitted, including borrows inside aggregates: `{self}` for an
owning collection, `{self.source}` for a Slice. Use the actual source; a newly returned value or a
copied snapshot may still retain dependencies.

`[Kimi]` Name an Origin by the value it comes from (`{self}`, `{x}`, `{x.source}`); declare one with `origin` only when
no value supplies it, in the header of the signature.

Write an Origin header with a space on each side, `struct View<T> {origin source}`, `func first {origin a} (..)`, and
write braces directly after the layer or Type name they bind to, `ref{a}/T`, `Slice<T>{s}`.

### 4.3. Callbacks

`[Kimi]` Use generic `F is Callable<...>` by default for public callbacks. Borrow callbacks used only
during the call; take ownership when storing, returning or consuming them.

| Intent | Parameter | Constraint |
| --- | --- | --- |
| Shared invocation | `callback: ref/F` | `F is Callable<S>` |
| Allow callback state to change | `callback: uniq/F` | `F is Callable<uniq, S>` |
| Consume the callback on invocation | `callback: F` | `F is Callable<owner, S>` |

`S` stands for a signature such as `(ref/T) -> bool`. The exclusive form also accepts Shared-callable
values that can be lent exclusively. Stored callbacks use the constraint needed for later calls.

`[Kimi]` Receive the children of task operations by the same intent. A child called once is consumed,
`child: F` with `<F is Callable<owner, (task;) -> R>>`, as in `Async.join`; a child called concurrently is shared,
`child: ref/F` with `<F is Callable<(task; T) -> ()>>`, as in `Async.each`
([SPEC §22.3.1](spec/22-core-execution-and-foreign-functions.md#2231-declarations)).

`[Language]` Concrete Callable use creates no erased container, but guarantees neither monomorphization
nor zero allocation by captures or the body. Erased Function Types retain published borrow contracts;
allocation depends on representation and optimization, and the Windows profile permits inline storage
([SPEC §7.7.4](spec/07-functions-and-callable-values.md#774-function-references-and-erasure),
[§8.10](spec/08-generics-constraints-and-contracts.md#810-callable-constraints)).

For example, a search borrows its predicate:

```kimi
func firstIndex<T, F is Callable<(ref/T) -> bool>>(values: Slice<T>, matching: ref/F) -> Option<isize>
    for index in values.indices
        if matching(values[index])
            return .Some(index)
    return .None
```

### 4.4. Explicit Move and Copy

- `[Language]` Transferring a Non-Copy Place explicitly requires `@move`; bare acquisition
  copies only a proven Copy value ([SPEC §3.5](spec/03-types-and-values.md#35-copy-and-move)).
- `[Advice]` Use `@copy` to make an expensive aggregate copy, a generic Copy operation or an acquisition
  mode clear. Prefer bare acquisition for routine scalar reads.

### 4.5. Raw pointers and unsafe code

`[Kimi]` Prefer ordinary initialization. Use `noinit` only for an eligible Scalar fixed array when later code writes every value before reading it, and explain that responsibility. Choose `slice` for shared access, `sliceUniq` for exclusive access, and `slice().toArray()` for an independent shallow Copy. Do not add conversion-name aliases for these operations.

- `[Kimi]` Spell an address whose referent the code does not access as `raw/()`, and compute byte offsets
  on `raw/u8`; convert to the element pointer with `@raw/T` only where elements are accessed
  ([SPEC §5](spec/05-raw-pointers-and-unsafe-memory.md)).
- `[Kimi]` Declare a function `unsafe`, including a `#LibraryImport`, only when its callers carry obligations
  that its signature cannot express, and state each one under `- safety:`. A safe function or constructor in
  an access domain `D` states under `- safety:` each precondition that the code of `D` answers for
  ([SPEC §5.2.1](spec/05-raw-pointers-and-unsafe-memory.md#521-access-conditions), Unsafe bodies keep their
  contracts). A foreign function whose access the signature states, such as a borrow of a C-exchangeable
  referent, is a safe declaration
  ([SPEC §22.6](spec/22-core-execution-and-foreign-functions.md#226-foreign-function-imports)).
- `[Kimi]` Enclose only the operations that need an unsafe context in an `unsafe` block, and lend the result
  of a raw Place access to safe code as a borrow with a declared Origin.

## 5. Failure and construction

### 5.1. Outcomes

`[Kimi]` Choose a result by the caller's recovery needs:

| Situation | Representation | Examples |
| --- | --- | --- |
| Expected absence or completion; no reason is needed | `Option<T>` | `pop`, `next`, `tryGet` |
| Recoverable failure with a reason or rejected inputs | `Result<T, E>` | `validateUtf8`, `tryInsert` |
| Violated precondition | Abort | Invalid index, negative count |
| Unrecoverable resource failure | Abort | Required allocation failure |

- `[Kimi]` Do not use sentinel values for absence. Return `Option<isize>`, not `-1`.
- `[Kimi]` Represent error reasons with a specific enum or struct, not a string. Return rejected owned
  inputs in `Err`; their Type or a Tuple is sufficient when no separate reason is needed.
  `Dictionary.tryInsert` uses `Result<(), (K, V)>`.
- `[Kimi]` Give a domain error enum that can report cancellation exactly one cancellation Case,
  `Cancelled(Async.Cancelled)`. `try` combines no error Types, so convert a wait's `Async.Cancelled` explicitly:
  `.Err(let reason) => return .Err(.Cancelled(reason))`
  ([SPEC §22.3.3](spec/22-core-execution-and-foreign-functions.md#2233-cancellation-and-waits)).
- `[Advice]` Prefer a named enum to `Option<bool>` or `Result<(), ()>` when it makes the outcomes clearer.
  Propagate with `try`, handle with `match`, and discard intentionally with `_ =`.

### 5.2. Names, checks and constructors

- `[Kimi]` Use `try` for recoverable failure unless the name already expresses checking (`validateUtf8`) or the
  operation takes a task (below). An Aborting counterpart, as in `resolve` / `tryResolve`, is optional. Normal absence
  or completion needs no prefix (`firstIndex`, `pop`, `next`). Keep Contract names such as `reserve` and `format`.
- `[Kimi]` Give no `try` prefix to a task-taking operation that returns `Result`: the Result reports its own
  failure and, for waits, cancellation, as `WriteWindow.push` and `WriteWindow.append` report `BufferFull`
  ([SPEC §22.3.1](spec/22-core-execution-and-foreign-functions.md#2231-declarations)).
- `[Language]` A try-prefixed Kimi API recovers only from its specified outcome, not arbitrary failures
  in argument evaluation or callees
  ([SPEC §4.9.1](spec/04-arrays-indexing-and-slices.md#491-common-rules)).
- `[Kimi]` Validate entry preconditions before mutating state. Checks that require callbacks or traversal
  follow the API's specified effect order. Write `require condition else => $abort("Message")`; use a
  short capitalized phrase naming the violated condition, without a final period.
- `[Kimi]` `init` has no recoverable failure result; invalid preconditions or unrecoverable failures may
  Abort. Recoverable construction uses a Type function returning `Option<Self>` or `Result<Self, E>`.
- `[Kimi]` A constructor has no task slot, so asynchronous construction uses a factory Type function with one,
  such as `Connection.open(task; address)`. Give a waiting finalization, such as a flush or a graceful close, a
  named operation with a task slot and handle its `Result` on each path; call it through `Async.shield` when it
  must run under cancellation. `drop` and Deferred Blocks cannot pass a task, so they never wait
  ([SPEC §22.3.3](spec/22-core-execution-and-foreign-functions.md#2233-cancellation-and-waits)).

## 6. Documentation comments

### 6.1. Placement and summary

- `[Kimi]` Document new or changed public declarations with `///`; example omissions follow §0.
- `[Kimi]` Prefer documentation, then Attributes, then the declaration.
- `[Language]` Only the closest documentation candidate at the header's indentation can attach; an empty
  or misindented candidate has no fallback. Attributes may precede, separate or follow documentation
  ([SPEC §2.3](spec/02-source-and-lexical-structure.md#23-documentation-comments)).
- `[Kimi]` Start with a one-sentence summary: a noun phrase for a Type or a third-person description
  for an operation ("Returns …", "Appends …"). Explain meaning rather than repeating the signature.

### 6.2. Details and examples

`[Kimi]` Separate the summary from details with a blank `///` line. Add the items that apply, using the
[documentation Markdown profile](spec/02-source-and-lexical-structure.md):

| Item | Include when |
| --- | --- |
| `- name:` | A parameter's meaning is not obvious; replace `name` with its actual name |
| `- return:` | The result needs explanation, including retained dependencies |
| `- abort:` | The operation has a function-specific Abort condition |
| `- safety:` | An unsafe declaration imposes caller obligations, or a safe function or constructor in an access domain `D` has a precondition that the code of `D` answers for |
| `# example` with a fenced `kimi` block | A usage example clarifies the API |

`[Kimi]` Explain ownership, effects, copying, allocation and nonconstant complexity where relevant.
This hypothetical removal example omits its enclosing Type and body:

```kimi
/// Removes the element at `index` and moves the last element into its place.
///
/// Runs in O(1), allocates no storage and does not preserve order.
///
/// - return: The removed element; the caller takes ownership.
/// - abort: `index` does not resolve to an element position.
public func swapRemove<P is Position>(self: uniq/Self, index: P) -> T
```

`[Advice]` Put explanations that span several declarations on a group or in a separate Markdown document.
