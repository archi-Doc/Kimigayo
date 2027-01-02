# Kimi Library

A concise reference to the public Kimi APIs required by the language specification.

- **Authority:** [SPEC.md](SPEC.md) and its chapters define required behavior and take precedence over this reference.
- **Support:** [STATUS.md](STATUS.md) records implemented and verified support. Inclusion here does not imply implementation.
- **Implementation:** [Kimi/Library/README.md](../src/Kimi/Library/README.md) describes source embedding and implementation policy.
- **Conventions:** [STYLE.md](STYLE.md) defines coding and API conventions.

Names are relative to `Kimi`. The default alias opens its root, but not nested groups such as `Text` or `Time`. Use group-qualified names for their members.

Tables omit `public` and may omit `func`. Each signature includes its receiver and result; `Self` denotes the containing Type. Properties are read-only unless stated otherwise. An argument Type written as `A or B` abbreviates two overloads, not a union Type. Origin braces identify result dependencies; they never extend storage lifetimes.

This reference lists required constructors and named operations, and describes common conformances once. Concrete iterator constructors and compiler-internal helpers are not required APIs. Current source-only interfaces are noted in §11. Detailed syntax, effect bounds and compiler operations remain in the linked specification.

## 1. Foundational Types and Contracts

### 1.1. Intrinsic Contracts

These are compiler identities, not user-implementable replacements.

The required `struct Never` is the uninhabited compiler-intrinsic value Type ([§3.1.3](spec/03-types-and-values.md#313-unit-and-never)): no parameters, Origins, base, members or constructors. Like the Contracts below, its name uses ordinary lookup; `::Kimi.Never` always identifies the built-in.

| Declaration | Guarantee | Specification |
| --- | --- | --- |
| `contract Copy` | Bare acquisition or `@copy` duplicates a value without consuming its source, subject to access and Loan rules. | [Copy and Move](spec/03-types-and-values.md#35-copy-and-move) |
| `contract Owned` | All lifetime dependencies are `static`; qualifying static borrows are allowed. This is distinct from owner semantics. | [static and Owned](spec/15-ownership-and-lifetime-analysis.md#1523-static-and-owned) |
| `contract Transferable` | Structural eligibility for worker inputs and immutable statics read by confined code; no parameters or members, no user opt-in, and no Owned requirement. | [Transferable](spec/15-ownership-and-lifetime-analysis.md#1524-transferable) |
| `contract Callable` | `F is Callable<r, (A...) -> R>` requires a call with receiver mode `ref`, `uniq` or `owner`. Omitting `r` means `ref`. | [Callable constraints](spec/08-generics-constraints-and-contracts.md#810-callable-constraints) |
| `contract Sealed` | The outer semantics are owner and the Core is a valid, non-open, non-Never Type. It does not imply Copy or Owned. | [Sealed](spec/08-generics-constraints-and-contracts.md#872-sealed) |
| `contract ObjectPayload` | The value may become a new object payload: owner semantics, a non-Never Core, and no applicable opt-out. Open structs may qualify. | [ObjectPayload](spec/08-generics-constraints-and-contracts.md#873-objectpayload) |
| `contract PrimitiveInteger: Copy, Owned, Addable<Self>, Subtractable<Self>, Multipliable<Self>, Dividable<Self>, RemainderProvider<Self>` | Exactly the twelve owner integer Types; each binary Output is `Self`. On a Type parameter it also supplies their common operators, comparisons, shifts, checked `@` conversions, `@wrap`, the formation of `Wrapping<T>`, value read, Equatable, Comparable, Utf8Format, Position and literals 0 through 127; unary `-` is unavailable on `T` itself. | [PrimitiveInteger](spec/08-generics-constraints-and-contracts.md#874-primitiveinteger) |

### 1.2. Comparison

[Specification: comparison mapping](spec/13-operators-and-assignment.md#1341-contract-comparison-mapping).

| Contract | Member | Guarantee |
| --- | --- | --- |
| `Equatable` | `equals(self: ref/Self, other: ref/Self) -> bool` | Equality for Contract-based comparisons and Dictionary keys. |
| `Comparable: Equatable` | `compare(self: ref/Self, other: ref/Self) -> i32` | Negative, zero or positive for less, equal or greater. |

`Comparison.compare<T is Comparable>(left: ref/T, right: ref/T) -> i32` gives the order of two values of any Comparable Type, built-in ones included, for a `compare` or a `sort(by:)` of one's own.

The floating-point Equatable mapping treats all NaNs as equal and signed zeros as equal. Built-in floating-point `==` retains its IEEE behavior; floats do not conform to Comparable.

### 1.2.1. Arithmetic

[Specification: arithmetic Contracts](spec/13-operators-and-assignment.md). Every Contract declares `associate Output`. Ordinary binary requirements take `(self: ref/Self, right: ref/Rhs) -> Self.Output`; Left requirements take `(left: ref/Lhs, self: ref/Self) -> Self.Output` and compute `left op self`.

| Ordinary Contract / member | Numeric-left Contract / member | Operation |
| --- | --- | --- |
| `Addable<Rhs>` / `added` | `LeftAddable<Lhs>` / `addedFrom` | `+` |
| `Subtractable<Rhs>` / `subtracted` | `LeftSubtractable<Lhs>` / `subtractedFrom` | `-` |
| `Multipliable<Rhs>` / `multiplied` | `LeftMultipliable<Lhs>` / `multipliedFrom` | `*` |
| `Dividable<Rhs>` / `divided` | `LeftDividable<Lhs>` / `dividedFrom` | `/` |
| `RemainderProvider<Rhs>` / `remainder` | `LeftRemainderProvider<Lhs>` / `remainderFrom` | `%` |
| `Negatable` / `negated(self: ref/Self) -> Self.Output` | — | Unary `-` |

Inputs are shared without requiring Copy; Output may differ from Self or retain existing external dependencies. Conformance alone promises neither algebraic laws nor particular effects or failure behavior. Provider eligibility, built-in numeric conformances and requirement function-value compatibility are defined in the linked specification. No named members are added to numeric Types.

### 1.3. Option and Result

[Specification: required declarations](spec/22-core-execution-and-foreign-functions.md#221-required-kimi-declarations) and [try propagation](spec/17-failure-handling.md#173-try-propagation).

| Declaration | Cases, in order | Guarantee |
| --- | --- | --- |
| `enum Option<T>` | `Some(T)`, `None` | Expected absence; Copy exactly when T is Copy. |
| `enum Result<T, E>` | `Ok(T)`, `Err(E)` | Recoverable failure; Copy exactly when T and E are Copy. |

`try` propagates `None` or `Err` from a compatible enclosing function; Result propagation keeps the same error Type. Payload Origins and Loans follow ordinary enum rules.

### 1.3.1. Loan<T>

[Specification: Kimi.Loan<T>](spec/15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins).

| Declaration | Guarantee |
| --- | --- |
| `struct Loan<T>` | Zero-sized; formed only over a complete `ref`, `uniq`, `objref` or `objuniq` borrow Type `T`. A `Loan<T>` Field is analyzed as storing a `T`: the slots it uses take their variance from it and are not Phantom Origins. It has no address, reads nothing, grants no access, and is Copy exactly when `T` is Copy. |
| `Loan<T>.init(value: T)` | Safe. Keeps the dependency of `value` (a `ref` is Copied, a `uniq` transferred) and creates no authority. |

### 1.4. Wrapping integers

[Specification: wrapping integer Types](spec/03-types-and-values.md#311-wrapping-integer-types), [integer results](spec/13-operators-and-assignment.md#1331-built-in-numeric-operators) and [conversions](spec/13-operators-and-assignment.md#1354-numeric-wrapping-and-bit-conversions).

| Declaration | Guarantee |
| --- | --- |
| `struct Wrapping<T is PrimitiveInteger>` | A Scalar with the representation, signedness, order, layout, ABI, formatting and comparison of `T`, whose arithmetic wraps modulo 2ᴺ instead of Aborting; division by zero and invalid shift counts still Abort. Unary `-` exists for every `T`. No members or constructor: enter and leave through `@Wrapping<T>`/`@T` (same `T`), `@wrap<…>` or `@bits<…>`. Not PrimitiveInteger and not a Position, so it is never an index, range boundary, length or shift count. |

The wrapping conversion `@wrap<U>` and the bit conversion `@bits<U>` are language operations, not library declarations.

## 2. Iteration and Indexing

### 2.1. Iterator Contracts

[Specification: LendingIterator and Iterator](spec/22-core-execution-and-foreign-functions.md#2221-iterator-contracts) and [iterator independence](spec/22-core-execution-and-foreign-functions.md#2223-iterator-independence).

```kimi
contract LendingIterator
    associate LentItem{origin step} for uniq{step}/Self
    func next(self: uniq/Self) -> Option<Self.LentItem{self}>

contract Iterator: LendingIterator
    associate Item
    associate LendingIterator.LentItem{_} is Item
```

`next` exclusively borrows the iterator so it can advance its state. A lending item may borrow that call's receiver and prevent another call while retained. Iterator instead publishes a step-independent Item, so an item keeps no Loan of the borrow its call forms on the receiver and callers may retain earlier items across later calls ([§22.2.3](spec/22-core-execution-and-foreign-functions.md#2223-iterator-independence)). External source dependencies still apply.

`for` stops at the first `None`. A general LendingIterator, including a user Iterator, may later return `Some`. Standard collection, Slice and range iterators remain exhausted after `None`.

### 2.2. Iteration Entries and Adapters

[Specification: iteration entries](spec/22-core-execution-and-foreign-functions.md#2221-iterator-contracts) and [standard adapters](spec/22-core-execution-and-foreign-functions.md#2222-standard-adapters-and-iterators).

```kimi
contract Iterable
    associate IteratorType{origin source} is LendingIterator for ref{source}/Self
    func iterate(self: ref/Self) -> Self.IteratorType{self}

contract UniqIterable
    associate IteratorType{origin source} is LendingIterator for uniq{source}/Self
    func iterateUniq(self: uniq/Self) -> Self.IteratorType{self}

contract IntoIterable
    associate IteratorType is LendingIterator
    func intoIterator(self: Self) -> Self.IteratorType
```

These capabilities are independent. The selected entry determines how the subject is acquired, not the item's access mode. Conformance is explicit; a matching method name alone is insufficient.

The `Iteration` group provides the following adapters:

| Declaration | Guarantee |
| --- | --- |
| `struct OwningIterator<I is LendingIterator>` | Owns and forwards to an iterator; an Iterator with `I`'s Item when `I` is an Iterator. |
| `struct BorrowingIterator<I is LendingIterator> {origin source}` | Exclusively borrows and forwards to an iterator; an Iterator with `I`'s Item when `I` is an Iterator. |
| `owning<I>(iterator: I) -> OwningIterator<I>` | Transfers the iterator into an adapter. |
| `borrowing<I>(iterator: uniq/I) -> BorrowingIterator<I>{iterator}` | Creates an adapter retaining the receiver Loan. |

Both adapters conform to LendingIterator, IntoIterable and UniqIterable, and to Iterator when I does. They preserve the wrapped item's actual dependencies and exhaustion behavior, without allocation, reference-count updates or collecting items in advance.

### 2.3. Standard Iteration Modes

[Specification: for iteration](spec/14-control-flow.md#1462-iteration-protocol) and [Slice iteration](spec/04-arrays-indexing-and-slices.md#483-slice-iteration).

For an owning collection `values`, a bare subject uses Iterable, `values@uniq` uses UniqIterable, and `values@move` or an owned temporary uses IntoIterable. Below, `a` is the collection borrow and `s` is the Slice's backing source.

| Subject Type | Shared item | Exclusive item | By-value item |
| --- | --- | --- | --- |
| `Array<E>`, `[N of E]` | `ref{a}/E` | `uniq{a}/E` | `E` |
| `Dictionary<K, V>` | `(ref{a}/K, ref{a}/V)` | `(ref{a}/K, uniq{a}/V)` | `(K, V)` |
| `Slice<E>` | `ref{s}/E` | `ref{s}/E` | `ref{s}/E` |
| `Range<T, T>`, `ClosedRange<T, T>`, `T is PrimitiveInteger` | `T` | `T` | `T` |
| `ResolvedRange` | `isize` | `isize` | `isize` |

Sequence iteration uses index order; Dictionary iteration uses insertion order. Dictionary keys remain shared during exclusive iteration. Nested references are not flattened. Owning collection iterators destroy unreturned elements or entries; borrowing iterators do not destroy the collection.

### 2.4. Indexable Contracts

[Specification: Indexable contracts](spec/04-arrays-indexing-and-slices.md#471-index-expression-resolution).

```kimi
contract Indexable<Key>
    associate Element
    func index(self: ref/Self, key: ref/Key) -> ref{self}/Element

contract UniqIndexable<Key>: Indexable<Key>
    func indexUniq(self: uniq/Self, key: ref/Key) -> uniq{self}/Element
```

These Contracts return a shared or exclusive reference to the element a key selects; `receiver[key]` designates its referent, while a written `index` or `indexUniq` call returns the reference itself. The key borrow is not a result dependency. Standard out-of-bounds indexing and missing Dictionary keys Abort; optional lookup uses the named `try` operations below.

## 3. Positions, Views and Collections

### 3.1. Positions and Ranges

[Specification: positions](spec/04-arrays-indexing-and-slices.md#461-positions), [ranges](spec/04-arrays-indexing-and-slices.md#462-ranges) and [bounds](spec/04-arrays-indexing-and-slices.md#463-resolution).

The closed Contracts `Position` and `PositionRange` fix the position and range Types; no other Type can conform, and integers conform to `Position` without gaining members.

| Contract | Member | Guarantee |
| --- | --- | --- |
| `Position: Equatable, Utf8Format, Copy, Owned` | `tryResolve(self: Self, length: isize) -> Option<isize>` | Resolves to a boundary in `[0, length]`, or `None` (also when `length < 0`). `format` has the `confined` bound, which a generic `format` call on a position uses. The integer Types, `FromEnd<T>`, `Start` and `End` conform, a wide value being checked before any truncation; `T is PrimitiveInteger` implies `T is Position`. |
| `PositionRange: Equatable, Utf8Format, Copy, Owned` | `tryResolve(self: Self, length: isize) -> Option<ResolvedRange>` | Resolves to a validated interval, or `None`. `format` has the `confined` bound. `Range<S, E>`, `ClosedRange<S, E>` and `ResolvedRange` conform. |

The position and range Types are Copy, Owned and Equatable. The non-integer position Types and the range Types have no public constructor and provide neither Comparable nor arithmetic; integer positions keep their integer operations. Every one other than the integers also publishes `resolve(self: Self, length: isize)`, which Aborts where `tryResolve` returns None.

| Type | Member | Guarantee |
| --- | --- | --- |
| `FromEnd<T is PrimitiveInteger>` | `offset: T` | `^x` stores `x` unchecked; it resolves to `length - offset` when `0 <= offset <= length`. Equality compares offsets; formatted as `^offset`. |
| `Start`, `End` | (none) | Zero-sized boundaries of an omitted range start and end, resolving to `0` and `length`; all values of each are equal; formatted as nothing. |
| `Range<S is Position, E is Position>` | `start: S`, `end: E` | The half-open interval of `..`; resolves to `[s, e)` when the resolved `s <= e`. Possibly reversed; no `length` or `isEmpty`. Formatted as `start..end`. |
| `ClosedRange<S is Position, E is Position>` | `start: S`, `end: E` | The closed interval of `..=`; its end resolves as an element position `q`, giving `[s, q + 1)` when `s <= q < length`. Formatted as `start..=end`. |
| | `iterate`, `iterateUniq`, `intoIterator` | Conditional entries of both range Types, under `S is PrimitiveInteger` and `E is S`: return `RangeIterator<S>` or `ClosedRangeIterator<S>`, which copy the boundaries; a reversed range Aborts at the entry. |
| `RangeIterator<T>`, `ClosedRangeIterator<T>` | `next(self: uniq/Self) -> Option<T>` | Non-Copy Iterators from `start` upward in unit steps, the closed one ending with `end` without computing past it, even at the maximum of `T`; both stay exhausted after None. No public constructor. |
| `ResolvedRange` | `start: isize`, `end: isize`, `length: isize`, `isEmpty: bool` | Half-open interval with `0 <= start <= end <= isize.MaxValue`; length is end minus start. Only `indices`, `resolve` and `tryResolve` produce it. |
| | `tryResolve(self: Self, length: isize) -> Option<ResolvedRange>`, `resolve(self: Self, length: isize) -> ResolvedRange` | Its `PositionRange` conformance: the interval itself when `end <= length`; otherwise None, or Abort for `resolve`. |
| | `format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>` | Writes `start..end`. |
| | `iterate`, `iterateUniq`, `intoIterator` | Return `RangeIterator<isize>` over `start` through `end - 1`; they never Abort. |

Prefix `^` and range syntax are the only constructors of `FromEnd<T>`, `Start`, `End`, `Range<S, E>` and `ClosedRange<S, E>`, through the internal group `PositionSyntax`. Each boundary has its own Type; a literal-only boundary takes the `S` or `E` of an expected range, else the integer Type of the other boundary, else `i32`. Nothing is checked at construction; resolution, indexing and iteration check their inputs.

`^0` is the end boundary, not an element. Applying a ResolvedRange to storage rechecks that storage's bounds. Equality compares boundaries of one Type; ranges of different shapes or boundary Types cannot be compared.

### 3.2. Slice<T> {origin source}

[Specification: Slice operations](spec/04-arrays-indexing-and-slices.md#482-slice-operations) and [storage and permissions](spec/04-arrays-indexing-and-slices.md#481-slice).

A Copy view of contiguous elements with a shared backing Loan. Copying the handle does not copy elements. Elements cannot be written, moved or exclusively borrowed through a Slice. Slice conforms to `Indexable<isize>` (§2.4) with `Element` = `T`, stated in its source.

In the table, `source` means the backing Origin `self.source`, not a borrow of the handle.

| Member | Guarantee |
| --- | --- |
| `length: isize`, `isEmpty: bool`, `indices: ResolvedRange` | Metadata without element access. |
| `s[i]`, where i is a position | The referent of `ref{source}/T`; invalid element bounds Abort. |
| `s[r]`, where r is a range | `Slice<T>{source}`; invalid range bounds Abort. |
| `index(self: ref/Self, key: ref/isize) -> ref{source}/T` | Shared Indexable element access; invalid bounds Abort. |
| `slice(self: Self) -> Slice<T>{source}` | Copies the whole shared view, without element copies. |
| `slice<R is PositionRange>(self: Self, range: R) -> Slice<T>{source}` | Shared subview, equivalent to range subscripting. O(1), no allocation. |
| `toArray(self: Self) -> Array<T>`, `T is Copy` | Independent element storage, one ordered shallow Copy per element. O(n), at most one element-storage allocation (zero when empty), no intermediate growth. Inner element dependencies remain. |
| `tryGet<P is Position>(self: Self, index: P) -> Option<ref{source}/T>` | None unless `index` resolves to an element position. |
| `trySlice<R is PositionRange>(self: Self, range: R) -> Option<Slice<T>{source}>` | None when `range` does not resolve against the length. |
| `splitAt<P is Position>(self: Self, index: P) -> (Slice<T>{source}, Slice<T>{source})` | Splits into `[0, p)` and `[p, length)`; invalid boundaries Abort. |
| `trySplitAt<P is Position>(self: Self, index: P) -> Option<(Slice<T>{source}, Slice<T>{source})>` | The same split, returning None for an invalid boundary. |
| `contains(self: Self, value: ref/T) -> bool`, `T is Equatable` | Whether some element equals `value`; visits elements in index order and stops at the first match. |
| `firstIndex(self: Self, of: ref/T) -> Option<isize>`, `T is Equatable` | The first index whose element equals the value, or None. |
| `firstIndexWhere<F is Callable<(ref/T) -> bool>>(self: Self, predicate: F) -> Option<isize>` | The first index for which `predicate` returns true, or None. |
| `iterate(self: ref/Self) -> SliceIterator<T>{source}` | The Iterable entry: a shared enumeration in index order. Items keep `source`, not the borrow of the handle. |
| `iterateUniq(self: uniq/Self) -> SliceIterator<T>{source}` | The UniqIterable entry: exclusive access lends only the handle, so the items stay shared. |
| `intoIterator(self: Self) -> SliceIterator<T>{source}` | The IntoIterable entry: the same shared enumeration from a Slice value, such as a range selection. |

Split boundaries include zero and length. Both results retain the source dependency, including empty results. `SliceIterator<T> {origin source}` is an `Iterator` whose `Item` is `ref{source}/T`; it copies the handle and keeps a position. Indexable and the iteration modes follow §2.

Try-prefixed operations handle only their own bounds failures: `tryGet(-1)` and `tryGet(^(-1))` return None, but an Abort while evaluating an argument still Aborts.

### 3.2.1. UniqSlice<T> {origin source}

[Specification: exclusive view methods and dependencies](spec/04-arrays-indexing-and-slices.md#484-views-and-uniqslice).

A Non-Copy exclusive view with invariant complete `T`, no element ownership and no Copy/Owned constraint on `T`.
Empty views retain the source Loan. Child views borrow their parent handle; an owning local needs `var` for exclusive
operations. Formation and reslicing are O(1), with no element copies or heap allocation.

| Member | Guarantee |
| --- | --- |
| `length: isize`, `isEmpty: bool`, `indices: ResolvedRange` | Read-only metadata, sharing the handle without reading elements. |
| `index(self: ref/Self, key: ref/isize) -> ref{self}/T` | Shared Indexable element access; invalid bounds Abort. |
| `indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T` | Exclusive UniqIndexable element access; no hole-producing Move. |
| `slice(self: ref/Self) -> Slice<T>{self}` | Shared child view of the whole region. |
| `slice<R is PositionRange>(self: ref/Self, range: R) -> Slice<T>{self}` | Shared child subview, also selected by range subscripting. |
| `sliceUniq(self: uniq/Self) -> UniqSlice<T>{self}` | Exclusive child view of the whole region. |
| `sliceUniq<R is PositionRange>(self: uniq/Self, range: R) -> UniqSlice<T>{self}` | Exclusive child subview; invalid bounds Abort. |

Position subscripts normalize under §4.7.1. There is no iteration conformance or direct `toArray`; use
`view.slice().toArray()` for Copy elements. Ordinary explicit `@move` transfers the owning view.

### 3.3. Common Dynamic Collection Rules

[Specification: acquisition](spec/04-arrays-indexing-and-slices.md#491-common-rules), [capacity](spec/04-arrays-indexing-and-slices.md#495-capacity-and-allocation), [Loans](spec/04-arrays-indexing-and-slices.md#496-loans-dependencies-and-call-effects) and [costs](spec/04-arrays-indexing-and-slices.md#498-costs).

Array and Dictionary are Non-Copy owning containers. Their elements may carry borrowed dependencies; there is no blanket Owned constraint. Mutations take an exclusive receiver, even when the operation does nothing. Live element or Slice Loans, including empty views, prevent conflicting mutation, movement or destruction.

Both Types provide:

| Member | Guarantee |
| --- | --- |
| `length: isize`, `capacity: isize` | Element or entry counts with `0 <= length <= capacity`; capacity is not a byte count. |
| `reserve(self: uniq/Self, additional: isize) -> ()` | Ensures capacity for the length at call entry plus additional. Negative input, checked-size failure or required allocation failure Aborts. Never shrinks; sufficient capacity preserves placement; zero is a no-op. |
| `shrinkToFit(self: uniq/Self) -> ()` | May allocate to reduce capacity, keeping it between length and the old capacity. Exact fit and release to the OS are not guaranteed. |

If a shrink candidate's size representation or allocation fails, the operation returns normally with values, order, length, capacity and placement unchanged. This does not catch arbitrary Abort.

Typed empty literals allocate no internal storage; fixed handle-management cost is allowed. Addition within capacity, sufficient-capacity reserve, lookup, replacement, removal, clear, absence and duplicate rejection perform no internal allocation. Arguments, equality and destructors retain their own costs and effects.

Complexity bounds describe collection management for fixed Types. Allocator internals, input generation and user equality/destruction are charged separately.

### 3.4. Array<T>

[Specification: Array operations](spec/04-arrays-indexing-and-slices.md#493-array-operations) and [destruction order](spec/04-arrays-indexing-and-slices.md#497-failure-and-destruction-order).

An ordered, growable sequence constructed with `[]`, `[a, b, ...]`, `init(! capacity:)` or `init(! repeating:count:)`. Array conforms to `UniqIndexable<isize>` (§2.4) with `Element` = `T`, stated in its source.

| Member | Guarantee |
| --- | --- |
| `init(! capacity: isize)` | An empty Array with `capacity >= capacity`; a negative argument Aborts and zero allocates nothing. |
| `init(! repeating: T, count: isize)`, `T is Copy` | `count` Copies of `repeating`, placed after one reservation, so at most one allocation; `repeating` is acquired once, a negative count Aborts before any element is placed, and zero allocates nothing. |
| `indices: ResolvedRange` | The interval `[0, length)`. |
| `values[i]`, where i is a position | An element Place: shared for reads, exclusive for mutation; invalid bounds Abort. |
| `values[r]`, where r is a range | A shared Slice; invalid bounds Abort. |
| `index(self: ref/Self, key: ref/isize) -> ref{self}/T` | Shared Indexable element access; invalid bounds Abort. |
| `indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T` | Exclusive UniqIndexable element access; invalid bounds Abort. |
| `slice(self: ref/Self) -> Slice<T>{self}` | Shares the whole array without element copies. |
| `slice<R is PositionRange>(self: ref/Self, range: R) -> Slice<T>{self}` | Shares a subrange; invalid bounds Abort. O(1), no allocation. |
| `sliceUniq(self: uniq/Self) -> UniqSlice<T>{self}` | Exclusively lends the whole array without element copies. |
| `sliceUniq<R is PositionRange>(self: uniq/Self, range: R) -> UniqSlice<T>{self}` | Exclusive subview; retains the whole-array Loan. O(1), no allocation. |
| `append(self: uniq/Self, value: T) -> ()` | Adds at the end; amortized O(1). |
| `insert<P is Position>(self: uniq/Self, index: P, value: T) -> ()` | Inserts at the resolved boundary in `[0, length]`, preserving order; invalid bounds Abort. O(1 + n). |
| `pop(self: uniq/Self) -> Option<T>` | Returns the last element, or None when empty. O(1). |
| `remove<P is Position>(self: uniq/Self, index: P) -> T` | Returns the element at the resolved element position, preserving order; invalid bounds Abort. O(1 + n). |
| `clear(self: uniq/Self) -> ()` | Destroys elements in reverse index order and retains capacity. |
| `isEmpty: bool` | Whether `length` is zero. |
| `first`, `last: Option<ref{self}/T>` | The first or last element, or None when empty. |
| `tryGet<P is Position>(self, index: P) -> Option<ref{self}/T>` | A shared element reference, or None for an invalid position. O(1). |
| `trySlice<R is PositionRange>(self, range: R) -> Option<Slice<T>{self}>` | A shared Slice, or None when `range` does not resolve. O(1). |
| `splitAt<P is Position>(self, index: P)`, `trySplitAt<P is Position>(self, index: P)` | The splits of §3.2 on `self[..]`, with results at `{self}`. |
| `tryGetUniq<P is Position>(self: uniq/Self, index: P) -> Option<uniq{self}/T>` | An exclusive element reference, or None for an invalid position. O(1). |
| `tryGetPairUniq<P is Position, Q is Position>(self: uniq/Self ! first: P, second: Q)` | `Option<(uniq{self}/T, uniq{self}/T)>` in argument order; None for invalid or equal resolved positions. O(1), no allocation. |
| `swap<P is Position, Q is Position>(self: uniq/Self, first: P, second: Q) -> ()` | Exchanges two elements without Copy or destruction; positions resolving to one element change nothing; invalid positions Abort. O(1). |
| `swapRemove<P is Position>(self: uniq/Self, index: P) -> T` | Removes the element; the last element takes its position. O(1), order not preserved. |
| `truncate(self: uniq/Self, length: isize) -> ()` | Destroys the elements from `length` in decreasing index order; a negative length Aborts. |
| `appendAll(self: uniq/Self, other: Array<T>) -> ()` | Moves every element of `other` to the end in order. |
| `appendCopies(self: uniq/Self, values: Slice<T>) -> ()`, `T is Copy` | Copies each element of `values` to the end in order. |
| `reverse(self: uniq/Self) -> ()` | Reverses the order. O(1 + n). |
| `removeAll<F is Callable<(ref/T) -> bool>>(self: uniq/Self, matching: F) -> ()` | Removes matching elements, keeping the others' order. |
| `sort(self: uniq/Self) -> ()`, `T is Comparable` | Kimigayo heapsort in nondecreasing `compare` order; not stable, no allocation or element Copy/destruction. |
| `sort<F is Callable<(ref/T, ref/T) -> i32>>(self: uniq/Self, by: F) -> ()` | The same with `by` as the comparison. |
| `iterate(self: ref/Self) -> ArrayIterator<T>{self}` | The Iterable entry: a shared enumeration in index order. |
| `iterateUniq(self: uniq/Self) -> ArrayUniqIterator<T>{self}` | The UniqIterable entry: each element is lent exclusively exactly once, so earlier items stay valid across later steps. |
| `intoIterator(self: Self) -> ArrayOwningIterator<T>` | The IntoIterable entry: each element is transferred out once; the iterator destroys the unreturned elements in reverse index order and frees the buffer. |

`ArrayIterator<T> {origin source}`, `ArrayUniqIterator<T> {origin source}` and `ArrayOwningIterator<T>` are the standard Array iterators: each is an `Iterator` whose `Item` is `ref{source}/T`, `uniq{source}/T` or `T`, `next` returns the next untaken element and stays `None` once exhausted, and each keeps the internal storage boundary (SPEC §22.2) in private Fields. Capacity operations are in §3.3; indexing Contracts and iteration modes are in §2.

A fixed array `[N of T]` has no source declaration. Its members are the receiver functions of the internal group `Kimi.Storage.FixedArray`, public on any `[N of T]` receiver (SPEC §22.1). Its iteration entries are built-in conformances, used by `for` and through a Constraint such as `C is Iterable`; their witnesses, the internal group `Kimi.Storage.FixedArrayEntries`, are no members.

| Member | Guarantee |
| --- | --- |
| `slice`, `slice<R>`, `sliceUniq`, `sliceUniq<R>` | The Array view signatures and guarantees above, with `Self = [N of T]` and functions generic over T and `length N`. |
| `tryGet<P>`, `trySlice<R>`, `splitAt<P>`, `trySplitAt<P>` with `self: ref/Self` | The read operations of §3.2 on `self[..]`, with results at `{self}`. |
| `tryGetPairUniq<P is Position, Q is Position>(self: uniq/Self ! first: P, second: Q)` | `Option<(uniq{self}/T, uniq{self}/T)>` in argument order; None for invalid or equal resolved positions. O(1), no allocation, including zero-sized elements. |

| Entry witness | Guarantee |
| --- | --- |
| `iterate(self: ref/Self) -> ArrayIterator<T>{self}` | The Iterable entry: a shared enumeration in index order. |
| `iterateUniq(self: uniq/Self) -> ArrayUniqIterator<T>{self}` | The UniqIterable entry: each element is lent exclusively exactly once. |
| `intoIterator(self: Self) -> FixedArrayOwningIterator<T, [N of T]>` | The IntoIterable entry: each element is transferred out once; the iterator destroys the unreturned elements in reverse index order. Iterator operations allocate no heap storage; element movement and destruction costs are separate ([§4.8.6](spec/04-arrays-indexing-and-slices.md#486-costs)). |

`FixedArrayOwningIterator<T, A>` is the standard owning fixed-array iterator: an `Iterator` whose `Item` is `T`, holding the array `A` inline. For `A = [N of T]`, its `N * stride(T)` bytes of element storage are separate from O(1) bookkeeping. It names the array Type `A` rather than `N` because only functions have length slots (SPEC §4.4).

### 3.5. Dictionary<K is Equatable, V>

[Specification: Dictionary operations](spec/04-arrays-indexing-and-slices.md#494-dictionary-operations) and [literal duplicate keys](spec/12-expressions.md#1243-dictionary-literals).

An owning map constructed with `[:]` or `[k: v, ...]`. It preserves insertion order. Key equality must remain stable while stored; no public hashing API is required.

| Member | Guarantee |
| --- | --- |
| `index(self: ref/Self, key: ref/K) -> ref{self}/V` | The Indexable entry lends the existing value; an absent key Aborts at the access. |
| `indexUniq(self: uniq/Self, key: ref/K) -> uniq{self}/V` | The UniqIndexable entry lends the value exclusively; the search key is not a result dependency. |
| `dict[key]` | A Place for the existing value; an absent key Aborts. Indexed replacement preserves the stored key and position. |
| `tryInsert(self: uniq/Self, key: K, value: V) -> Result<(), (K, V)>` | Appends a new entry; a duplicate returns both inputs in Err and leaves the collection unchanged. |
| `insertOrReplace(self: uniq/Self, key: K, value: V) -> Option<V>` | A new entry returns None. Replacement returns the old value, retains the stored key and position, and destroys the unused input key. |
| `remove(self: uniq/Self, key: ref/K) -> Option<(K, V)>` | Returns the stored pair, or None when absent. |
| `tryGet(self: ref/Self, key: ref/K) -> Option<ref{self}/V>` | Returns a shared value reference, or None when absent. |
| `tryGetUniq(self: uniq/Self, key: ref/K) -> Option<uniq{self}/V>` | Returns an exclusive value reference, or None when absent. |
| `clear(self: uniq/Self) -> ()` | Destroys entries in reverse insertion order, each value before its key; retains capacity. |
| `iterate(self: ref/Self) -> DictionaryIterator<K, V>{self}` | The Iterable entry: a shared enumeration of the live entries in insertion order. |
| `iterateUniq(self: uniq/Self) -> DictionaryUniqIterator<K, V>{self}` | The UniqIterable entry: keys stay shared and each value is lent exclusively exactly once, so earlier items stay valid across later steps. |
| `intoIterator(self: Self) -> DictionaryOwningIterator<K, V>` | The IntoIterable entry: each entry is transferred out once as `(K, V)`; unreturned entries are destroyed with the iterator in reverse insertion order, each value before its key. |

`DictionaryIterator<K, V> {origin source}` and `DictionaryUniqIterator<K, V> {origin source}` are the standard borrowing Dictionary iterators and `DictionaryOwningIterator<K is Equatable, V>` the owning one: each is an `Iterator` whose `Item` is `(ref{source}/K, ref{source}/V)`, `(ref{source}/K, uniq{source}/V)` or `(K, V)`; `next` lends the next live entry once, stays `None` once exhausted, and keeps the internal storage boundary (SPEC §22.2) in a private Field. `for` over a Dictionary selects these entries by its Subject mode.

Duplicate literal keys in the specification's statically comparable literal forms are compile-time errors. Other duplicates Abort at runtime after evaluating the key, before its value or later entries. Capacity operations are in §3.3; iteration modes are in §2.

## 4. UTF-8 Formatting and Buffers

All lengths and capacities here are byte counts of Type `isize`. [The formatting profile](spec/22-core-execution-and-foreign-functions.md) defines validation, effects, representations and required costs.

### 4.1. Root Contracts and Error

[Specification: declarations](spec/22-core-execution-and-foreign-functions.md#2291-declarations) and [formatting](spec/22-core-execution-and-foreign-functions.md#2210-formatting-and-interpolation).

| Declaration | Member | Guarantee |
| --- | --- | --- |
| `struct BufferFull` | `init()` | Stateless Copy error for insufficient destination capacity. |
| `contract BufferWriter` | `reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>`, `effect confined` | Reserves a Window dependent on the receiver borrow. `confined` ([§8.11.2](spec/08-generics-constraints-and-contracts.md#8112-confined)) permits only authority supplied through the inputs: no mutable static, Console output or unclassified call. |
| `contract Utf8Format` | `format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>` | Writes a complete UTF-8 representation on success, with no output dependency on the input borrow. |

User formatting may allocate or have side effects. Each adapter write calls it once, without a size pre-pass or retry. Success must not abbreviate output to fit.

### 4.2. WriteWindow {origin source}

[Specification: Window operations](spec/22-core-execution-and-foreign-functions.md#2294-reservation-and-windows).

A Non-Copy reservation over a destination's uncommitted suffix. It requires an exclusive source Loan, opts out of ObjectPayload and has no public initializer.

| Member | Guarantee |
| --- | --- |
| `written: isize`, `remaining: isize` (getters, `ref/Self`) | Written bytes and remaining capacity. |
| `push(self: uniq/Self, byte: u8) -> Result<(), BufferFull>` | Appends one byte, or returns BufferFull without changes. |
| `append(self: uniq/Self, bytes: Slice<u8>) -> Result<(), BufferFull>` | Appends the entire Slice, or returns BufferFull without changes. |
| `limit(self: owner/Self, maximum: isize) -> Self` | Consumes the Window and caps capacity at the lesser of its old capacity and maximum; maximum below written Aborts. Preserves the source Loan. |
| `commit(self: owner/Self) -> isize` | Commits the written prefix and returns its length. |

Limiting neither enlarges nor commits. Dropping an uncommitted Window makes no buffer-state change. Window management allocates nothing.

### 4.3. Utf8Writer {origin target}

[Specification: adapter operations](spec/22-core-execution-and-foreign-functions.md#22101-writer-adapter) and [write failures](spec/22-core-execution-and-foreign-functions.md#22101-writer-adapter).

A Non-Copy adapter created by `Text.writer`. It exclusively borrows a BufferWriter, erases its concrete Type without owning it, and opts out of ObjectPayload.

| Member | Guarantee |
| --- | --- |
| `write<T is Utf8Format>(self: uniq/Self, value: ref/T) -> Result<(), BufferFull>` | Formats one value and records the first failure. |
| `status(self: ref/Self) -> Result<(), BufferFull>` | Returns the recorded failure, if any. |

Failure is sticky: later writes skip formatting and reservation, though ordinary call arguments are still evaluated. Earlier committed output and side effects remain. There is no reset; end the adapter's uses and create a new one to resume. Adapter management allocates nothing.

### 4.4. Text Functions and Views

[Specification: Text operations](spec/22-core-execution-and-foreign-functions.md#2292-text-operations) and [UTF-8 views](spec/22-core-execution-and-foreign-functions.md#2293-buffers-and-validation).

All names in this subsection belong to `Text`.

| Function | Guarantee |
| --- | --- |
| `fixed<length N>(destination: uniq/[N of u8]) -> FixedBuffer` | Exclusively borrows an initialized array; length zero, capacity N. The result depends on destination. |
| `heap(capacity: isize) -> HeapBuffer` | Length zero, capacity at least the request; zero starts unallocated. Negative capacity, invalid allocation size or required allocation failure Aborts. |
| `writer<W is BufferWriter>(destination: uniq/W) -> Utf8Writer` | Creates an adapter dependent on destination, with no recorded failure. |
| `utf8(text: ref/string) -> Utf8Slice` | Borrows string bytes without allocation, copying or validation; the result depends on text. |
| `validateUtf8(bytes: Slice<u8>) -> Result<Utf8Slice{bytes.source}, InvalidUtf8>` | Validates once without allocation or copying. |
| `toString<T is Utf8Format>(value: ref/T) -> string` | Formats once into an owning string; BufferFull Aborts. Also the standard string-copy operation. Private output storage needs at most one heap allocation when built-in formatting reserves the whole output once; other counts are implementation-defined, excluding user-formatter allocations ([§22.10.5](spec/22-core-execution-and-foreign-functions.md#22105-allocation)). |
| `tryFormat<T is Utf8Format, length N>(value: ref/T, destination: uniq/[N of u8]) -> Result<Utf8Slice{destination}, BufferFull>` | Formats once into the fixed array. Partial bytes may remain on failure. Source Loan rules are in §4.5. |
| `join<s/T>(parts: Slice<s/T> ! with: ref/string) -> string`, `s is value or valueborrow`, `T is Utf8Format` | The parts in order, each formatted once, with `with` between each two, in one owning string; empty for no parts. BufferFull Aborts. A generic function that calls it takes `<s/T>` with both constraints itself; a Type over `T is Utf8Format` cannot call it. |

| Type | Member | Guarantee |
| --- | --- | --- |
| `struct InvalidUtf8` | `init()` | Stateless Copy error for invalid UTF-8. |
| `struct Utf8Slice {origin source}` | `length: isize` (getter, `self: Self`) | Copy validated view; reports its byte length without owning the source; formatted as its bytes (Utf8Format) and compared by them (Comparable). |
| | `bytes(self: Self) -> Slice<u8>{self.source}` | Returns the backing bytes without copying. |
| | `split(self: Self ! at: ref/string) -> Array<Utf8Slice{self.source}>` | The parts between the separators, empty ones included: one more than separators. Allocates the Array alone; an empty separator Aborts. |
| | `trimmed(self: Self) -> Utf8Slice{self.source}` | The view without white space at its ends ([§22.9.5](spec/22-core-execution-and-foreign-functions.md#2295-operations-on-views)). |
| | `tryParse<T is PrimitiveInteger>(self: Self) -> Option<T>` | The decimal integer that the whole text spells, `+` or `-` allowed; None for any other text and for a number outside T. |

Validation accepts Unicode scalar encodings exactly; it rejects malformed UTF-8 without replacement or normalization. NUL is data. A byte subrange is not automatically a validated view.

### 4.5. Text.FixedBuffer and Text.HeapBuffer

[Specification: standard buffers](spec/22-core-execution-and-foreign-functions.md#2293-buffers-and-validation), [reservation](spec/22-core-execution-and-foreign-functions.md#2294-reservation-and-windows) and [validation and destruction](spec/22-core-execution-and-foreign-functions.md#2293-buffers-and-validation).

`FixedBuffer {origin source}` is Non-Copy, retains an exclusive array Loan and opts out of ObjectPayload. `HeapBuffer` is Non-Copy and owns its allocation. Both conform to BufferWriter and are created by Text functions, without public initializers.

| Common member | Guarantee |
| --- | --- |
| `length: isize`, `capacity: isize` (stored, set by the buffer alone) | Committed byte count and total capacity; reading one is no use of the lent array. |
| `bytes(self: ref/Self) -> Slice<u8>{self}` | Views committed bytes only. |
| `text(self: ref/Self) -> Result<Text.Utf8Slice{self}, Text.InvalidUtf8>` | Validates the unvalidated suffix without recording success. |
| `validate(self: uniq/Self) -> Result<(), Text.InvalidUtf8>` | Records validation only on complete success; failure changes nothing. |
| `clear(self: uniq/Self) -> ()` | Resets committed and validated lengths, retaining capacity; erasure is not promised. |
| `reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow{self}, BufferFull>` | Negative input Aborts. Success leaves committed data unchanged and returns a Window with written zero and remaining at least minimum. |

FixedBuffer returns BufferFull when unused capacity is insufficient. HeapBuffer grows when necessary; required allocation and size failures Abort rather than returning BufferFull. Zero alone causes no allocation.

| Type | Consuming member | Guarantee |
| --- | --- | --- |
| `FixedBuffer` | `intoText(self: owner/Self) -> Result<Text.Utf8Slice{self.source}, Text.InvalidUtf8>` | Validates the remaining suffix, then returns a view of the original source. |
| `HeapBuffer` | `intoString(self: owner/Self) -> Result<string, Text.InvalidUtf8>` | Validates the remaining suffix, then transfers the allocation and sole release responsibility without copying. |

Both conversions consume the buffer on success and failure. Failed intoString destroys the consumed buffer; FixedBuffer never frees its source. An unallocated empty HeapBuffer becomes a Static string. An allocated empty buffer retains its allocation.

Conflicting views, Windows and adapters prevent mutation, movement, growth and destruction. Already validated bytes are not rescanned. Shared results from intoText and tryFormat retain their exclusive source Loan: while live, access to the array is through the returned view.

## 5. Ownership Operations

### 5.1. Whole-Value Updates

[Specification: whole-value updates](spec/15-ownership-and-lifetime-analysis.md#157-whole-value-updates). An assignment `P = v` destroys the old value in its original slot, then stores the new value. The two operations that keep it are written on the Place and belong to no group; no function stands for them.

| Operation | Guarantee |
| --- | --- |
| `P@exchange(v)` | Stores `v` and returns the old value. |
| `P@swap(q)` | Exchanges the values of `P` and of the Place that `q: uniq/T` borrows. |

Their Places must contain complete values; they do not repair uninitialized storage, as an assignment can. They impose no Copy, Owned or Sealed constraint. Conflicting Places are rejected under ordinary Loan and non-overlap rules.

### 5.2. Object Creation and Strong Handles

[Specification: object ownership](spec/13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle). These operations are written on the value or the handle and belong to no group.

| Operation | Constraint | Guarantee |
| --- | --- | --- |
| `v@obj` | `T is ObjectPayload` | Creates a uniquely owned object, `obj/T`. |
| `v@rc` | `T is ObjectPayload` | Creates an object with strong count one and non-atomic reference counting, `rc/T`. |
| `v@arc` | `T is ObjectPayload` | Creates an object with strong count one and atomic reference counting, `arc/T`. |
| `h@clone` | `h` is `s/T`, `s is rc or arc` | Duplicates the strong handle without allocation, retaining the same object and view. |

Ordinary creation does not require Owned; payload dependencies survive in the object handle. Strong clone is not a deep copy or an obj duplicator. It borrows the handle for the operation alone. Atomic counting alone grants no payload thread-safety guarantee.

The functions that these operations and those of §5.1 and §5.3 call are declared in `src/Kimi/Library/Operations.kimi`'s internal group `Operations`; no Name reaches them.

### 5.3. Weak Handles and Cyclic Construction

[Specification: Weak values](spec/03-types-and-values.md#322-weak-references) and [Weak operations](spec/13-operators-and-assignment.md#1363-weak-references).

`struct Weak<s/T>` is a Non-Copy root Type requiring `s is rc or arc`. It always refers to a target table, has no empty initializer and does not expose the payload directly. Use `Option<Weak<s/T>>` for absence. Expiration does not erase its Type's dependencies.

| Operation | Result | Guarantee |
| --- | --- | --- |
| `h@downgrade` | `s/T → Weak<s/T>` | Creates a weak handle without retaining the payload strongly; creating the weak table may allocate. |
| `w@upgrade` | `Weak<s/T> → Option<s/T>` | Retains and returns the strong handle if the target is alive; otherwise None. |
| `w@clone` | `Weak<s/T> → Weak<s/T>` | Duplicates the weak handle. |

`Weak<s/T>.cyclic<F is Callable<owner, (Weak<s/T>) -> T>>(build: F) -> s/T` creates an object whose payload may hold a Weak to it. It requires `T is ObjectPayload` and `T is Owned`.

Cyclic construction calls build once. Upgrading its Weak returns None while construction is in progress; the object becomes alive only after the payload and required cleanup are complete. F itself need not be Copy or Owned. Required allocation failure Aborts, and a count increment at its maximum Aborts with `KIMI_E_REF_COUNT`.

### 5.4. Raw Storage

[Specification: raw storage operations](spec/05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations). All functions and `Raw.Ref` belong to `Raw`.

| Function | Guarantee |
| --- | --- |
| `allocate<T>(count: isize) -> raw/T` | Safe. Allocates raw storage for `count` elements; it holds no value. A negative count, an overflow of `count * stride(T)` or an allocation failure Aborts. Zero bytes allocate nothing and return a nonnull address aligned for `T`, with provenance of its own. An element alignment above 16 is unsupported at compile time. |
| `unsafe release<T>(storage: raw/T) -> ()` | Releases an `allocate` result at its start address without destroying any value. Null is ignored, and nothing is freed for a zero-byte result, which may be released again. Every Non-Copy value placed in the storage must already be destroyed, taken or relocated, whole or, if destroying it whole would only destroy its components, by its remaining Non-Copy components under the same rule (SPEC §5.6). |
| `unsafe initialize<T>(storage: raw/T, value: T) -> ()` | Moves `value` into a Place of `T` at `storage`, an existing one or, in raw storage, a new one, destroying nothing. The write meets the raw access conditions: `storage` is live, aligned and writable, the Place lies within its provenance, and no live Loan conflicts. The Place holds no value, and no Initialized Place other than its ancestors holds any of its bytes (SPEC §5.2, §5.2.1). |
| `unsafe slice<T> {origin s} (storage: raw/T, length: isize) -> Slice<T>{s}` | Forms a shared Slice of `length` elements at `storage` without reading them; `s` is fixed by the caller's expected Type and has a fresh anchor (SPEC §5.2.2). A positive length requires a nonnull, aligned `storage` with `length * stride(T)` fitting in `isize`, such that each `storage[i]` below `length` designates a distinct Place that holds a complete, valid value or belongs to a `noinit` array, and no element is written for `s`; a zero length accepts any storage. |
| `unsafe lend<T> {origin s} (storage: raw/T) -> Raw.Ref<T>{s}` | Keeps `storage` as a pointer into storage that is borrowed for `s` and only read; `s` is fixed by the caller's expected Type and has a fresh anchor (SPEC §5.2.2). It reads nothing and accepts any pointer, null included. Nothing writes, for `s`, a Place that is read through the result, and each such Place holds a complete value when it is read (SPEC §5.6). |
| `unsafe readVolatile<T is PrimitiveInteger>(storage: raw/T) -> T` | Reads the `T` at `storage` with one volatile access (two 8-byte accesses in an unspecified order for `i128` and `u128`), which the compiler never merges, removes, duplicates, splits further or reorders with another volatile access. The read meets the raw access conditions: `storage` is live, aligned for `T` and readable, it holds a valid, initialized value of `T` within its provenance, and no live Loan conflicts (SPEC §5.2.1, §5.6). |
| `unsafe writeVolatile<T is PrimitiveInteger>(storage: raw/T, value: T) -> ()` | Writes `value` to the Place of `T` at `storage` with a volatile access, ordered as `readVolatile`'s; the Place may hold a value or none. The write meets the raw access conditions: `storage` is live, aligned for `T` and writable, the Place lies within its provenance, and no live Loan conflicts (SPEC §5.2.1, §5.6). A volatile access is not atomic. |

`Raw.Ref<T> {origin source}` is a Copy struct that counts as a `ref{source}/T` in every check; its property `pointer: raw/T` gives the pointer, with read authority only. A view over borrowed storage keeps one in place of a `raw/T` and a `Loan`.

Elements are taken and destroyed with `@move` on raw Places (`_ = storage[i]@move`). None of these operations is an environment effect: `allocate` is an allocation and the others are raw accesses.

## 6. Console and Test Utilities

| Function | Guarantee | Specification |
| --- | --- | --- |
| `Console.writeLine(text: ref/string) -> ()` | Writes the exact UTF-8 bytes followed by one LF; no newline conversion. Output failure may leave partial output and Aborts. | [Console output](spec/22-core-execution-and-foreign-functions.md#227-console-output) |
| `Console.writeLine(text: Text.Utf8Slice) -> ()` | The same output behavior, borrowing the view's bytes without constructing a string. | [View output](spec/22-core-execution-and-foreign-functions.md#227-console-output) |
| `Test.tempDirectory() -> string` | Returns an independently owned absolute path to the active test case's directory. Available only in test-only bodies; the directory remains available through case cleanup and is reclaimed by the parent afterward. | [Test profile](impl/20-compilation-configuration.md#2063-case-execution) |

## 7. Windows and Time

[Specification: Windows APIs and elapsed time](spec/22-core-execution-and-foreign-functions.md#228-time).

`Windows` groups Windows x64 native APIs and is declared where the Condition `windows` holds (on another target `Windows` is an unknown name). Both functions are safe imports: they write the counter value through the exclusive borrow, retain no borrow, and return the native i32 success flag (nonzero on success).

| Function | Guarantee |
| --- | --- |
| `Windows.queryPerformanceCounter(value: uniq/i64) -> i32` | Calls QueryPerformanceCounter through the kernel32 supply. |
| `Windows.queryPerformanceFrequency(value: uniq/i64) -> i32` | Calls QueryPerformanceFrequency through the kernel32 supply. |

`Time` groups elapsed-time facilities. `Time.Duration` is Copy and stores whole microseconds; `Time.Stopwatch` is Non-Copy and measures a monotonic clock without heap allocation: where `windows` holds it reads the `Windows` counter, elsewhere the platform's monotonic clock in nanoseconds. Getters use shared receivers.

| Declaration | Guarantee |
| --- | --- |
| `Duration.init(! microseconds: u64)` | Stores the exact input. |
| `Duration.rawMicroseconds: u64` | Exact, immutable whole-microsecond value. |
| `Duration.seconds: f64` | Converts the value to seconds. |
| `Duration.milliseconds: f64` | Converts the value to milliseconds. |
| `Duration.microseconds: f64` | Converts the value to floating-point microseconds. |
| `Stopwatch.init()` | Stopped, zero accumulated time; no clock access. |
| `Stopwatch.isRunning: bool` | Whether an interval is active. |
| `Stopwatch.start(self: uniq/Self) -> ()` | Starts or resumes; no effect if already running. |
| `Stopwatch.stop(self: uniq/Self) -> ()` | Adds the current interval's whole microseconds and stops; no effect if stopped. |
| `Stopwatch.reset(self: uniq/Self) -> ()` | Clears time and stops; no clock access. |
| `Stopwatch.restart(self: uniq/Self) -> ()` | Clears time and starts a new interval. |
| `Stopwatch.elapsed(self: ref/Self) -> Duration` | Snapshot without state mutation; includes the running interval's whole microseconds. |

Each stopped interval discards its sub-microsecond fraction. Floating-point Properties may round; rawMicroseconds does not. Clock failure, nonpositive frequency, a negative/reversed counter and microsecond overflow Abort. Frequency initializes once on first clock use through the normal static initialization protocol.

## 8. Asynchronous Tasks

[Specification: asynchronous tasks](spec/22-core-execution-and-foreign-functions.md#223-asynchronous-tasks) and [suspension and task calls](spec/24-suspension-and-asynchronous-tasks.md).

All names in this section belong to `Async`. Implementation of this entire section is deferred (Appendix D); these are required declarations. A function that may suspend begins its parameter list with the task slot `task;`, and a call passes the task as the task argument `task;`; only such task calls suspend. The tasks of a tree share the thread of its `run`. No value represents a pending computation, a running child or a suspended task frame.

### 8.1. Types and Channel Endpoints

| Type | Member | Guarantee |
| --- | --- | --- |
| `struct Cancelled` | (none) | Fieldless, Copy and Owned report of cancellation; only Kimi creates it. |
| `enum SendFailure` | `Closed`, `Cancelled(Async.Cancelled)` | Why `send` returned its value: the receiver is closed, or cancellation. |
| `enum Raced<A, B>`, one declaration per arity | `First(A, B)`, `Second(A, B)`; one Case per child, in order | The Case names the child that completed first; every final result is kept. |
| `struct Sender<T>` | `send(task; self: uniq/Self, value: T) -> Result<(), (T, SendFailure)>` | `Ok(())` once the value has left into the buffer or to the receiver; otherwise `Err` returns the value with `Closed` or `Cancelled`. The value moves only on `Ok`. |
| `struct Receiver<T>` | `receive(task; self: uniq/Self) -> Result<Option<T>, Cancelled>` | `Ok(Some(item))` removes the earliest item in successful-send commit order (FIFO); `Ok(None)` once the channel is closed and drained, and on every later call; `Err` on cancellation removes nothing. A delivered item depends on neither the receiver borrow nor the channel storage. |

`pipe` creates every channel and lends its endpoints; they are operated only through `uniq/Self`. Each wait commits exactly once, by its operation or by cancellation, and returns what it committed to. Before `pipe` returns, remaining buffered items are completely destroyed one at a time in reverse successful-send commit order. Delivery and destruction order are independent of task resumption order ([§22.3.4](spec/22-core-execution-and-foreign-functions.md#2234-channels)).

### 8.2. Operations

| Function | Guarantee |
| --- | --- |
| `run<F is Callable<owner, (task;) -> R>, R>(root: F) -> R` | Starts `root` as the root of a new task tree on the current thread and returns its result once every task of the tree has completed. The only bridge from code without a task; inside a task it suspends every task of the enclosing trees until it returns. Accesses per-thread executor state, an environment effect. |
| `sleep(task; duration: Time.Duration) -> Result<(), Cancelled>` | `Ok(())` no earlier than `duration` after the call, by the elapsed-time counter of §7; registering the wait allocates nothing. |
| `checkpoint(task;) -> Result<(), Cancelled>` | Reports a pending cancellation request; yields only when another task is ready or after an implementation-defined budget of calls. Reads no clock. |
| `shield<F is Callable<owner, (task;) -> R>, R>(task; body: F ! grace: Time.Duration) -> R` | Runs `body` as a child and returns its result. A request that applies to the caller reaches the body only `grace` after the later of the request and the call, and stays pending for the caller's next observing wait. |
| `join<A is Callable<owner, (task;) -> RA>, B is Callable<owner, (task;) -> RB>, RA, RB>(task; first: A, second: B) -> (RA, RB)` | Runs the children concurrently and returns every result after the last completes. |
| `joinOk<A is Callable<owner, (task;) -> Result<TA, E>>, B is Callable<owner, (task;) -> Result<TB, E>>, TA, TB, E>(task; first: A, second: B) -> Result<(TA, TB), E>` | At the first `Err`, cancels the others and returns that `Err` once all complete; otherwise `Ok` of every result. Unreturned results are destroyed. |
| `race<A is Callable<owner, (task;) -> RA>, B is Callable<owner, (task;) -> RB>, RA, RB>(task; first: A, second: B) -> Raced<RA, RB>` | At the first completion, cancels the others; once all complete, returns `Raced` naming the winner with every final result. |
| `each<I is Iterator, F is Callable<(task; I.Item) -> ()>>(task; items: I, child: ref/F ! limit: isize) -> Result<(), Cancelled>` | Starts one child per item in `next` order, with at most `limit` running and no item taken before a child can start. Once a request applies it pulls no more and returns `Err` after joining every child. Destroys the Iterator after its last child; `limit < 1` Aborts. |
| `eachReceived<T, F is Callable<(task; T) -> ()>>(task; items: uniq/Receiver<T>, child: ref/F ! limit: isize) -> Result<(), Cancelled>` | The same over received items until the receiver is closed and drained; a request stops receiving. `limit < 1` Aborts. |
| `pipe<P is Callable<owner, (task; uniq/Sender<T>) -> ()>, C is Callable<owner, (task; uniq/Receiver<T>) -> R>, T, R>(task; producer: P, consumer: C ! capacity: isize) -> R` | The only channel constructor: lends one endpoint to each child and buffers `capacity` items, `0` being a rendezvous, without heap allocation in steady state. When the consumer completes, closes the receiver, cancels and joins the producer, and returns the consumer's result; buffered items are destroyed. `capacity < 0` Aborts. |
| `offload<F is Transferable, R>(task; child: F) -> R`, `F is Callable<owner, () -> R>` with `effect confined` | Runs the child to completion on a worker and joins before returning its result; retains its Loans and synchronizes parent/worker access. Does not observe cancellation. R needs neither Owned nor Transferable. Implementation deferred. |
| `offloadEach<I is Iterator, F is Transferable>(task; items: I, child: ref/F ! limit: isize) -> Result<(), Cancelled>`, `I.Item is Transferable`, `F is Callable<(I.Item) -> ()>` with `effect confined` | Pulls on the parent thread, runs at most limit workers and joins all; stops pulling on cancellation. Iterator destruction follows join; limit < 1 Aborts. Implementation deferred. |

`join`, `joinOk` and `race` have one overload per arity from two children up, and `Raced` has one declaration per arity. Every structured operation returns only after all its children complete. One-shot children (of `join`, `joinOk`, `race`, `pipe` and `shield`) are consumed and may have a Shared, Exclusive or Consuming body; `each` and `eachReceived` call their child concurrently through a shared borrow, which admits only a Shared body. Children need no Owned and may borrow the caller's locals; overlapping exclusive borrows are ordinary Loan conflicts.

Only the structured operations above request cancellation, for the children they started; no public operation makes a request. Only `sleep`, `checkpoint`, I/O waits, `send` and `receive` observe it, and `each` and `offloadEach` check before each pull. Worker computations run to completion and cannot be preempted by cancellation. Cancellation never interrupts, unwinds or destroys a task frame. Apart from their children's effects, the operations other than `run` have no environment effects and are usable in `confined` implementations. Apart from `run`, every Kimi operation that may wait takes the task slot; `Console.writeLine` stays synchronous.

## 9. Freestanding Platform

[Specification: required declarations](spec/22-core-execution-and-foreign-functions.md#221-required-kimi-declarations) and [the platform](spec/22-core-execution-and-foreign-functions.md#2245-platform).

`Platform` is the platform a freestanding program supplies (SPEC §22.4.5): a static Contract refining Copy, declared on every target. On a freestanding profile one root-level struct of the Application conforms; the runtime calls `start` once before the startup body and the other members as its platform operations, in the order below. A conforming struct's members are `public`.

| Requirement | Guarantee |
| --- | --- |
| `start(boot: Boot) -> Self` | Called once by the runtime before the startup body, with what the loader described. |
| `mapPages(self: uniq/Self, bytes: isize) -> raw/u8` | A page-aligned run of at least `bytes`, or null. |
| `releasePages(self: uniq/Self, run: raw/u8, bytes: isize) -> i64` | Releases a whole run `mapPages` returned: 0, or a nonzero platform error. |
| `write(self: uniq/Self, stream: i32, text: Text.Utf8Slice) -> i64` | Writes every byte of `text` to stream 1 (Console) or 2 (the Abort report): 0, or a nonzero platform error. |
| `clock(self: uniq/Self) -> i64` | Monotonic nanoseconds, or a negative value when there is no clock. |
| `terminate(self: uniq/Self, status: i32) -> Never` | Ends the program: status 0 after the startup body, 1 after an Abort's report. |

`Boot` is what the loader described: a C-layout Copy struct created only by the runtime (it declares no constructor). `Boot.Region` is one memory map entry, a C-layout Copy struct.

| Field | Guarantee |
| --- | --- |
| `Boot.directMapOffset: usize` | The higher-half direct map: physical address p is at p + directMapOffset. |
| `Boot.regions: raw/raw/Boot.Region` | The loader's array of `regionCount` pointers to its memory map entries, read in `unsafe`. |
| `Boot.regionCount: isize` | The number of entries. |
| `Boot.Region.address: u64` | The entry's physical start address. |
| `Boot.Region.length: u64` | The entry's length in bytes. |
| `Boot.Region.kind: u64` | The loader's entry type: 0 usable, 1 reserved, ..., 5 bootloader reclaimable, ... |

## 10. x86-64 Instructions

[Specification: required declarations](spec/22-core-execution-and-foreign-functions.md#221-required-kimi-declarations); the implementation's table is IMPL §21.6.8 ([machine instructions](impl/21-layout-runtime-and-code-generation.md#2168-machine-instructions)).

`X86` groups x86-64 processor instructions and is declared where the Condition `arch == "x86_64"` holds; its privileged functions only where `os == "none"` also holds. Every function except `entry` and `errorCodeEntry` executes its instruction once per call, which the compiler keeps in program order with every memory access and every other function's call (a compiler barrier, not a processor fence), and is an environment effect, so a `confined` implementation calls none of them.

| Function | Guarantee |
| --- | --- |
| `X86.pause() -> ()` | Safe, every x86-64 target. Hints that the caller spins in a wait loop (`pause`). |
| `X86.readTimestamp() -> u64` | Safe, every x86-64 target. The processor's time-stamp counter (`rdtsc`). |
| `X86.cpuid(leaf: u32, subleaf: u32) -> X86.CpuidResult` | Safe, every x86-64 target. The processor's identification and feature information for `leaf` and `subleaf` (`cpuid`). |
| `X86.halt() -> ()` | Safe, `os == "none"`. Stops the processor until the next interrupt (`hlt`). |
| `X86.disableInterrupts() -> ()`, `X86.enableInterrupts() -> ()` | Safe, `os == "none"`. Clears or sets the interrupt flag (`cli`, `sti`). |
| `unsafe X86.readPort8(port: u16) -> u8`, `readPort16(port: u16) -> u16`, `readPort32(port: u16) -> u32` | `os == "none"`. Reads one, two or four bytes from an I/O port (`in`). The device at `port` may change any storage it can reach; the caller keeps that storage within the program's platform contract. |
| `unsafe X86.writePort8(port: u16, value: u8) -> ()`, `writePort16(port: u16, value: u16) -> ()`, `writePort32(port: u16, value: u32) -> ()` | `os == "none"`. Writes one, two or four bytes to an I/O port (`out`), under the same obligation. |
| `X86.enableInterruptsAndHalt() -> ()` | Safe, `os == "none"`. Sets the interrupt flag and stops the processor until the next interrupt (`sti; hlt`); with interrupts disabled at the call, `sti` holds them off for one more instruction, so one pending at the call ends the halt instead of running before it. |
| `X86.readCr0() -> u64`, `readCr2() -> u64`, `readCr3() -> u64`, `readCr4() -> u64` | Safe, `os == "none"`. Reads control register 0, 2, 3 or 4. |
| `unsafe X86.writeCr0(value: u64) -> ()`, `writeCr4(value: u64) -> ()` | `os == "none"`. Writes control register 0 or 4; the mode or extensions that follow keep the program's storage and execution within its platform contract. |
| `unsafe X86.writeCr3(value: u64) -> ()` | `os == "none"`. Writes control register 3, switching the page tables to the root at `value`; the page tables stay live while the processor uses them, and each translation they give, including after a later edit and its invalidation, keeps the program's storage within its platform contract. |
| `unsafe X86.loadInterruptTable(descriptor: raw/u8) -> ()`, `loadDescriptorTable(descriptor: raw/u8) -> ()` | `os == "none"`. Loads the interrupt or global descriptor table register from the 10-byte limit and base at `descriptor` (`lidt`, `lgdt`); reads them and stores nothing there. The bytes are live, and the table they name stays live and unchanged while the processor may use it. |
| `unsafe X86.loadTaskRegister(selector: u16) -> ()` | `os == "none"`. Loads the task register (`ltr`); `selector` names an available task-state segment descriptor, and the segment stays live and unchanged while the processor may use it. |
| `unsafe X86.invalidatePage(address: raw/()) -> ()` | `os == "none"`. Invalidates the cached translation of the page that holds `address` (`invlpg`), accessing no storage there; the translation that follows keeps the program's storage within its platform contract. |
| `unsafe X86.readMsr(index: u32) -> u64`, `writeMsr(index: u32, value: u64) -> ()` | `os == "none"`. Reads or writes the model-specific register `index` (`rdmsr`, `wrmsr`); a read may change the state it reports; `index` names a model-specific register the processor implements, and the state that follows `writeMsr` keeps the program's storage and execution within its platform contract. |
| `unsafe X86.entry<H is X86.InterruptHandler>() -> usize` | `os == "none"`. The code address of `H`'s interrupt entry, for a gate of the interrupt descriptor table; the entry calls `H.handle` with the frame. Whenever the entry runs, `H.handle` meets IMPL 21.6.9's handler rules: it does not allocate or release storage, write to Console, Abort on purpose, or start or wait for a task; it accesses only static storage Initialized before interrupts were enabled; and it shares storage with the code it interrupts only through volatile accesses on both sides or while that code has interrupts disabled. |
| `unsafe X86.errorCodeEntry<H is X86.ErrorCodeHandler>() -> usize` | `os == "none"`. As `entry`, for a vector that pushes an error code (8, 10-14, 17, 21, 29, 30): the entry calls `H.handle` with the frame and the code, under the same handler rules. |

`X86.InterruptFrame` is what the processor pushes on an interrupt in 64-bit mode, as it lies in memory from its lowest address: a C-layout Copy struct that a program never constructs (it declares no constructor and has no implicit one), whose Fields hold the interrupted code's registers; an interrupt entry (`X86.entry`, `X86.errorCodeEntry`) passes it to the handler's `handle`. `X86.InterruptHandler` and `X86.ErrorCodeHandler` are the Contracts of interrupt handler Types. All three are declared on every x86-64 target and execute nothing.

| Declaration | Guarantee |
| --- | --- |
| `X86.InterruptFrame.ip: u64` | The address at which the interrupted code resumes (`rip`). |
| `X86.InterruptFrame.cs: u64` | The interrupted code's code segment selector (`cs`). |
| `X86.InterruptFrame.flags: u64` | The interrupted code's flags (`rflags`). |
| `X86.InterruptFrame.sp: u64` | The interrupted code's stack pointer (`rsp`). |
| `X86.InterruptFrame.ss: u64` | The interrupted code's stack segment selector (`ss`). |
| `X86.InterruptHandler.handle(frame: ref/InterruptFrame) -> ()` | The Contract of a handler for a vector without an error code. |
| `X86.ErrorCodeHandler.handle(frame: ref/InterruptFrame, code: u64) -> ()` | The Contract of a handler for a vector that pushes an error code, which `code` receives. |

`X86.CpuidResult` is what `cpuid` returns: a C-layout Copy struct of the four registers the instruction writes, in the order `eax`, `ebx`, `ecx`, `edx`, that a program never constructs (it declares no constructor and has no implicit one). It is declared on every x86-64 target and executes nothing.

| Field | Guarantee |
| --- | --- |
| `X86.CpuidResult.eax: u32` | The value `cpuid` leaves in `eax`. |
| `X86.CpuidResult.ebx: u32` | The value `cpuid` leaves in `ebx`. |
| `X86.CpuidResult.ecx: u32` | The value `cpuid` leaves in `ecx`. |
| `X86.CpuidResult.edx: u32` | The value `cpuid` leaves in `edx`. |

## 11. Current Source Differences

The source library currently has the following differences from the required API. These entries record public source interfaces without changing the specification.

[LendingIterator.kimi](../src/Kimi/Library/LendingIterator.kimi) declares the specified `LentItem{origin step}` formation domain and `next` signature; direct and generic calls preserve borrowed Option payloads and their Loans. [Iterator.kimi](../src/Kimi/Library/Iterator.kimi) refines it by fixing every `LentItem` to `Item`.

[Iterable.kimi](../src/Kimi/Library/Iterable.kimi) and [UniqIterable.kimi](../src/Kimi/Library/UniqIterable.kimi) declare the borrowing entries of §2: `IteratorType{origin source}` requires LendingIterator and publishes the shared or exclusive Self formation domain. Direct and generic entry calls and user `for` dispatch preserve the source borrow and the item Type returned by `next`; standard storage/adapter migration remains P29 work.

[IntoIterable.kimi](../src/Kimi/Library/IntoIterable.kimi) accepts any LendingIterator for `IteratorType`. Concrete and generic owned loops support items borrowing the iterator, including cleanup before backedges and `continue`.

| Source interface | Difference and intended treatment |
| --- | --- |
| `Slice.intoIterator(self: Self) -> SliceIterator<T>{source}` and `SliceIterator.init(values: Slice<T>{source})` in [Slice.kimi](../src/Kimi/Library/Slice.kimi) | Source convenience interfaces. The required iteration entries and item guarantees are in §2; no concrete iterator constructor is required. |

`SliceIterator<T> {origin source}` is the current public concrete Slice iterator. Its `next(self: uniq/Self) -> Option<ref{source}/T>` returns elements in order and retains the backing Loan. Source declaration shape and compiler-provided support may differ during implementation; use [STATUS.md](STATUS.md) to assess support.
