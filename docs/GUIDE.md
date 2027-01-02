# Kimigayo Coding Guide

Non-normative, compressed excerpts from [SPEC.md](SPEC.md), with conventions from [STYLE.md](STYLE.md);
section 11 alone is no excerpt: it tells a person how an AI agent works with `kimi`.
SPEC and its chapters control language meaning; STYLE controls conventions only. This guide adds no rules.
Examples are independent fragments. Follow the links for omitted details. Check [LIBRARY.md](LIBRARY.md) for APIs
and [STATUS.md](STATUS.md) for compiler support. A specification rule is not a claim of implementation.
Source revision: SPEC at `407144379` (2027-01-02).

## 1. Source and programs

[Source §2](spec/02-source-and-lexical-structure.md), [modules §18](spec/18-modules-and-dependencies.md),
[startup §22.4](spec/22-core-execution-and-foreign-functions.md#224-program-startup-and-static-storage).

- UTF-8; case-sensitive NFC names. Four spaces per indent; no indentation tabs. Newlines separate items.
- Bodies use an indented block or `=> expression` on the header's ending line. No body colon or braces.
  An expression continues on the next line only inside delimiters or by a leading `.`, never after a trailing
  operator. Executable bodies cannot be empty: write `()` for no work.
- `//` comments; non-nesting `/* ... */`; `///` documentation. Strings use `"text \(expression)"`,
  chars use `'A'`; `"""raw text"""` has no escapes or interpolation. `string` has no `+` or `+=`: join strings by
  interpolation, and build text in steps in a byte buffer (`Text.heap`).
- Choose top-level executable items in exactly one file **or** root-level `public func main() -> ()`.
  Libraries have neither executable top-level items nor automatic startup.
- Kimi's direct members are open by default: `Array`, `Option`, `Console`, etc.; use `Console.writeLine(text)`.
  At the file start, `alias A.B` opens direct members for that file alone. `alias N = T` gives a module, a group or
  any Type a name, also inside a group or a struct, with an access level as every declaration has.
  External modules must be direct project dependencies. `::` starts at the compilation root.
- Top-level variables and ordinary functions are file-local and take no access modifier. No struct, enum or group
  body can use them, and no named function can use a top-level variable. Put shared functions/data in a `group`.
  Access defaults to `private`; `internal` means this module; `public` still requires accessible enclosing containers.

```kimi
public func main()
    Console.writeLine("Hello, world!")
```

## 2. Values and expressions

[Types §3](spec/03-types-and-values.md), [expressions §12](spec/12-expressions.md),
[operators §13](spec/13-operators-and-assignment.md).

- `let x: T = value` binds once; `var x: T = value` permits reassignment. An omitted initializer leaves storage
  uninitialized, never zero-filled. An omitted Type needs an initializer. Parameters are immutable bindings.
- Integers: `i8/i16/i32/i64/i128/isize`, `u8/u16/u32/u64/u128/usize`; floats: `f32/f64`; also `bool`, `char`,
  UTF-8 `string`, Unit `()`. Unconstrained integer/float literals default to `i32`/`f64`.
- A `string` has `==`, `<` and interpolation, but no members and no index. Its view `Text.utf8(text)` has members:
  `view.split(at: ",")` is an `Array` of views, `part.trimmed()` has no white space at its ends, and
  `part.tryParse<i64>()` is an `Option<i64>`; in `for part in parts` over a list that you keep, write
  `part@follow.trimmed()`. Compare views with views, `part == Text.utf8("add")`. They borrow the text: keep it in a
  local. `Text.join(parts[..], with: ", ")` makes one `string` of a list. `view.bytes()` is a `Slice<u8>`.
- Established numeric Types never mix implicitly. Convert with `x@i64`; integer range checks and invalid
  float-to-integer conversions Abort. Integer arithmetic is checked; division truncates toward zero.
- `Wrapping<u32>` is a distinct Type whose arithmetic wraps modulo 2ᴺ; enter and leave it with `x@Wrapping<u32>`
  and `w@u32` ([§3.1.1](spec/03-types-and-values.md#311-wrapping-integer-types)).
- Boolean operators are short-circuit `and`, `or`, and unary `not`; conditions require `bool` or a named
  term (section 4). Write `not (a == b)` and `a < b and b < c`. Bitwise operators: `& | ^ << >>`.
- Tuples: `(a, b)`, `(a,)`, fields `.0`, `.1`; Types `(A, B)`, `(A,)`. `(x)` is grouping.
- `T?` means `Option<T>`; `ref/T?` means `Option<ref/T>`, while `ref/(T?)` borrows an Option.
  Construct `.Some(value)` / `.None` explicitly. `null` is only for raw pointers.
- Evaluate operands and explicit arguments left to right; omitted defaults run afterwards in parameter order.
  Assignment evaluates its source before its target and returns Unit. Parenthesize adapted values before
  member access: `(x@T).member`; `@move`, `@copy`, borrow shorthand and `@follow` can chain directly.

## 3. Ownership: choose the operation

[Acquisition §15.1](spec/15-ownership-and-lifetime-analysis.md#151-initialization-and-move-analysis),
[implicit adaptation §10.2](spec/10-overload-resolution-and-inference.md#102-common-adaptation).

A **Place** is storage, such as a local or an element. `T` (= `owner/T`) owns a value;
`ref/T` shares read access; `uniq/T` grants exclusive mutable access. Type prefixes add layers.

| Need | Parameter | Call with an owned local `x` |
| --- | --- | --- |
| Read a small Copy value | `T` | `f(x)` |
| Inspect without ownership | `ref/T` | `f(x)` (implicit shared borrow) |
| Mutate | `uniq/T` | `f(x@uniq)` (`x` must permit mutation) |
| Store, return or consume | `T` | `f(x@move)`; bare `x` is allowed only if Copy |

- Bare acquisition of a Place copies only a proven Copy Type; it **never moves**. `@move` transfers and
  invalidates the source even for Copy Types. Temporaries transfer as values without spelling `@move`.
- Scalars, Unit, positions and ranges, shared references, raw pointers and Slice handles are Copy. Tuples/fixed
  arrays are Copy when all parts are. User structs/enums opt in with `Self is Copy`; all storage must qualify and
  no user `drop` is allowed. `string`, `Array`, `Dictionary`, exclusive references and owning object handles are
  Non-Copy. Copy a `string` with `Text.toString(text)`.
- `x@ref` / `x@uniq` borrow the **written slot**. `r@follow` selects one safe reference's referent.
  Thus `r@ref` adds a layer; `r@follow@ref` borrows its target; `r@follow += 1` updates its target.
  `r@move` transfers the reference, never the referent. `r@follow@copy` copies a proven-Copy referent.
- A fixed reference expectation copies/reborrows existing references as needed; passing `r: uniq/T` to
  `uniq/T` or `ref/T` needs no `@uniq`. Safe reference chains can supply one shared reference or, for scalars,
  positions and ranges only, a value read. With no expectation, `let x = sharedRef` copies the reference, not its
  target, and `let x = uniqRef` reborrows it exactly as `let x: uniq/T = uniqRef` does; `uniqRef` is usable again
  after `x`'s last use.
- New exclusive borrows are explicit except for method/accessor/callable receivers, the Place of `@exchange` and
  `@swap`, and a cast to `objuniq`: `values.append(item)` acquires its mutable receiver implicitly. `let`-owned
  storage cannot be lent exclusively; a `uniq/T` held in a `let` or parameter still permits referent mutation.
  No implicit borrowing of a reference/handle slot.
- Borrows cannot outlive their source or conflict with mutation, Move or destruction. Temporaries end
  with the full expression, but for the one that owns what a local's initializer borrows: after `let r = make()@ref` or
  `let r = list()[0]@ref` it ends with the block. Retain an owner before saving a view that a call returns
  (`list().slice()`). Copying a view extends no lifetime.
- Cannot Move out through a borrow or from dynamic collection indexing; use removal or consuming iteration.
  Behind a `uniq`, take a value by leaving another: `job.name@exchange(value)` returns the old value, `=` destroys it
  and `a@swap(b@uniq)` trades two. Each acts on the written Place: with `r: uniq/T` and `q: uniq/T`, write
  `r@follow@exchange(value)` and `r@follow@swap(q)`.
  Partial Moves require trackable owned paths and obey `drop` restrictions. A Moved `let` cannot be restored.

## 4. Functions and control flow

[Functions §7](spec/07-functions-and-callable-values.md), [control flow §14](spec/14-control-flow.md).

```kimi
func scaled(value: i32 ! by as factor: i32 = 2) -> i32 => value * factor
func doubled(value: i32) -> i32
    return scaled(value, by: 2)

let sign = if doubled(3) > 0 => 1 else => -1
let answer = do => 42
```

- Named functions without `-> T` return Unit. `=>` supplies an expression result unless Unit is fixed.
  Indented bodies discard **every** direct expression, including the last: use `return` for a function,
  `yield` for a value-producing `if`/`match`, or `exit value` for a `do`.
  Group an `if` inside another's `=>` body: `if a => (if b => 1 else => 2) else => 3`.
- `!` replaces the comma before required-name parameters. Before it, arguments may be positional or named;
  after it, names are required. `external as internal` renames a parameter. Defaults control omission separately.
- `while condition`, `for item in source`, `loop` repeat; `exit` leaves a loop, `continue` advances it.
  `for`/`while` return Unit; a value-used `loop` gets its result from `exit value`.
  Labels: `label outer: loop`, `exit to outer`, `continue to outer`, `yield to choice value`. The introducer
  `label` is contextual; named transfer operands have no colon.
  Unnamed `yield` targets the nearest `if`/`match`, even inside another selection, and unnamed `exit` the nearest loop
  or `do`. Label an outer target, and also an `if`, `match` or `do` whose result is discarded, to leave it early.
- `match` must be exhaustive. Patterns: `_`, literals, `let x` / `var x`, tuples, enum Cases; guards use `if`.
  There is no `if let`, bare-name binding Pattern or `case` keyword in runtime arms.
- A condition can name the payload of `Some`: `if find(id) as user and user.active => greet(user)`, also in
  `else if`, `while` and `require`; after `require find(id) as user else => return`, `user` stays in scope.
  Only `and` joins such terms. A `Result` needs `match` or `try`.
- `match x` / `for item in x` borrow a bare Place in place. For owned sources, `x@uniq` gives exclusive
  access; `x@move`, `x@copy` or a temporary gives by-value acquisition. A transferred reference keeps its mode.
  Match payload bindings are shared/exclusive references or transferred values according to the path.
  Guards inspect candidates through shared references before the selected arm acquires them.

```kimi
func orZero(value: Option<i32>) -> i32
    return match value
        .Some(let number) => number // Shared payload; read as the expected i32.
        .None => 0

var numbers = [1, 2, 3]
for number in numbers@uniq
    number@follow += 1
```

## 5. Types, members and generics

[Declarations §6](spec/06-declarations-and-containers.md), [contracts §8](spec/08-generics-constraints-and-contracts.md),
[Properties §11](spec/11-properties.md).

```kimi
struct Counter
    var count: i32 = 0

    public computed isEmpty: bool
        get() => self.count == 0

    public func advance(self: uniq/Self) => self.count += 1

enum Outcome<T>
    Value(T)
    Missing

func duplicate<T is Copy>(value: T) -> (T, T)
    return (value, value)
```

```kimi
contract Describe
    associate Detail
    func detail(self) -> Detail

struct Version
    Self is Describe
    Self is Equatable

    public let major: i32

    public init(major: i32) => self.major = major

    public func detail(self) -> string => "v\(self.major)" // Gives Describe.Detail is string.

    public func equals(self, other: ref/Self) -> bool => self.major == other.major

func detailOf<T is Describe>(value: ref/T) -> T.(Describe).Detail
    return value.detail()
```

- Construct structs with `Type.init(args)`, never `Type(args)` or field braces. Declare `public init(...)`
  and initialize every field. An implicit `init()`, with the Type's access, exists only without explicit constructors,
  with all own fields initialized and an accessible zero-argument base invocation; no memberwise synthesis.
- Bare `self` means `self: ref/Self`; `self: uniq/Self` mutates (in an `open struct` it reaches a part or calls a function on `self`, and never uses `self` whole: no `return self`); `self: Self` consumes/copies.
  No `self` means a Type function. Same-name receiver overloads must share one receiver shape.
  Use separate shared/exclusive names. Groups contain static members; there is no `static` modifier.
- Stored Properties use `let`/`var` and always state their Type; one in a `group` also needs an initializer.
  They optionally have `get` and a narrowed `private set`. `computed p: T` requires `get()`, whose result
  is `T`; optional `set(value: U)` may take a different Type. An accessor writes no result Type, so a `->` after its
  parameters is an error. Instance accessor receivers are always shared for get and
  exclusive for set; a written receiver can only add an Origin. Updates and consumption are functions. The result of
  a custom or computed getter is a value, never the storage: `owner.point.x = 1` is then an error.
- Enums declare `Name` or `Name(T, U)` Cases. Construct `Outcome.Value(1)`, `Outcome<i32>.Value(1)`, or `.Value(1)`
  with a known expected enum Type. Payload-free Cases have no parentheses. An enum may declare functions and
  computed Properties, but no Fields, constructors or `drop`.
- `<T>` binds a complete Type, including references. `<s/T>` binds one argument, split into Semantics `s`
  and target `T`; constrain `s` before using target-specific operations. `<length N>` is function-only.
- Put a requirement on its Type parameter: `<T is Copy>`, `<T is Equatable and Owned>`; other constraints stand
  first in the body. Generic bodies must be valid for all admitted Types. `Owned` means no non-static
  safe-borrow dependencies, not merely owning Semantics.
- `contract C` declares signatures, `property p: T has get, set`, and `associate Item`.
  A struct/enum writes `Self is C` and supplies accessible implementations; same-named members alone never conform.
  It writes `associate C.Item is T`, or omits it when an implementing function's declared result gives the Type.
  Project as `T.(C).Item` (`T.Item` when unique).
  A condition on an associated Type that has Origins holds at the one it names, `M.(Cell).Guard{m} is Slot<E>`, or for
  every one, `M.(Cell).Guard{_} is Slot<E>`. With the first, `m` stays borrowed as long as `M` may be used.
  Conditional conformance: `Self is Copy when T is Copy`. Contract refinement: `contract C: A, B`.
- `==` on your own struct/enum needs `Self is Equatable` and `equals(self, other: ref/Self) -> bool`; `<` also needs
  `Self is Comparable` and `compare(self, other: ref/Self) -> i32`. Nothing is derived. `Comparison.compare(a, b)`
  gives the `i32` for two values of any Comparable Type, in a `compare` of your own or in `values.sort(by: func (a, b)
  => Comparison.compare(a.name, b.name))`. `+` on a
  `Vec2` needs `Self is Addable<Vec2>` and its function `added`; the other arithmetic operators have such Contracts
  too ([§13.3.3](spec/13-operators-and-assignment.md#1333-arithmetic-contracts)).
- Supply all explicit generic arguments or omit the list, also at a constructor: `Box.init(1)` makes a `Box<i32>`.
  An outer Container's arguments are never inferred. Use annotations/explicit arguments when inference
  is ambiguous; later uses and callee bodies provide no evidence.
- A function lends existing storage through a returned `ref/T` or `uniq/T` (return `x@ref` or `x@uniq`); callers keep
  the reference or select its referent with `@follow`, never Move out; only `receiver[key]` follows `index`/`indexUniq`.

## 6. Borrowed results and stored views

[Origins §15.3–4](spec/15-ownership-and-lifetime-analysis.md#153-origin-schemas-names-and-relations).

```kimi
func first<T>(values: ref/Array<T>) -> ref{values}/T => values[0]@ref
func tail<T>(values: Slice<T>) -> Slice<T>{values.source} => values[1..]

func either<T>(useLeft: bool, left: ref/T, right: ref/T) -> ref{left and right}/T
    return if useLeft => left else => right

func addFirst<T> {origin item} (target: uniq/Array<ref{item}/T>, source: ref/Array<ref{item}/T>)
    target.append(source[0])

struct View<T> {origin source}
    public let value: ref{source}/T

    public init(value: ref{source}/T) => self.value = value

    public func get(self: ref/Self) -> ref{self.source}/T => self.value
```

- An Origin says what a borrow depends on. Write it in braces directly after the layer or Type name: `ref{a}/T`,
  `Slice<T>{a}`, or `Join{left: a, right: b}` for several slots. A borrowed parameter or `self` names the Origin
  of its borrow; `x.source` is the slot `source` of `x`'s Type; `{a and b}` is valid only where both are.
- `{origin a}` declares an Origin. A struct or enum declares its slots in its header; every stored borrow names a
  slot or `static`, and initializers infer none. A function declares one in its header, before its inputs, and only
  where no input's Name says it, as `item`.
- A relation is a line at the start of the body: `a outlives b` (a lasts at least as long as b). The body relies on
  it and each call proves it; both directions together make the two equal.
- An omitted input Origin is independent of all others, also inside another Type, as in `Option<ref/T>`.
  An omitted result Origin is that of a borrowed `self` alone; otherwise that of the directly borrowed inputs where it
  is one. Where they have several, write which one the result has: `ref{x}/T`, or `ref{x and y}/T` where either may
  come back. A Function Type gives its inputs Names for that: `(x: ref/T, y: ref/T) -> ref{x and y}/T`. With no
  borrowed input it is `static` for a shared borrow and an error for an exclusive one. An Origin inside an input, such as
  a Slice's `source`, is never chosen: write it.
- Locals infer their Origins. Braces only state a dependency; they never extend a lifetime.

## 7. Collections

[Arrays, indexing and slices §4](spec/04-arrays-indexing-and-slices.md),
[iteration §22.2](spec/22-core-execution-and-foreign-functions.md#222-iteration).

- `[1, 2]` normally creates `Array<i32>`; `let a: [2 of i32] = [1, 2]` creates inline fixed storage.
  `[N of value]` always creates a fixed array, evaluates value once, and requires Copy elements.
  Empty collections need element Types. No implicit fixed-array/Array/Slice conversions.
- A `length` is an `isize`: `let n: i64 = values.length@i64`. Positions are integers of any Type, `^x` (`FromEnd<T>`, counted from the end) and omitted `Start`/`End`.
  `^1` is last; `^0` is the end boundary, invalid as an element. Invalid indexing Aborts; `tryGet` returns
  an optional reference and `trySlice` an optional Slice. Constructing `^x` or a range checks nothing.
- `a..b` (`Range<S, E>`) excludes b; `a..=b` (`ClosedRange<S, E>`) includes b; omitted ends are `Start`/`End`.
  Only ranges whose two boundaries share one integer Type iterate: `0..n`, `values.indices` or
  `r.resolve(values.length)`. Reversed iteration ranges Abort; to count down, compute the index
  (`values[count - 1 - i]`) or use `while`.
- `values[range]` / `values[..]` returns a shared `Slice<T>` retaining the backing Loan. A `var` Slice or
  `uniq/Slice<T>` does not make elements mutable; for that take `var part = values.sliceUniq(range)`, a
  Non-Copy `UniqSlice<T>`. Even an empty array-derived Slice can block source mutation.
  Searches stand on a Slice: `values[..].contains(x)`, `values[..].firstIndex(of: x)`.
- Array/fixed-array iteration yields `ref/T`, `uniq/T`, or `T` for shared, exclusive, or consuming access.
  Slice iteration always yields shared elements. `for var x` changes the local binding, not referent access.
  An iterator value is itself no `for` source: write `for x in Kimi.Iteration.owning(iterator@move)`.
- Dictionaries use `[key: value]` or typed `[:]`; keys require stable Equatable equality; a duplicate key in a
  literal is an error or Aborts. Iteration is insertion-ordered; `for (key, value) in map@uniq` gives a shared key
  and exclusive value. `map[key]` and `map[key] = value` need an existing key and Abort without it: look up with
  `tryGet`, change in place with `tryGetUniq` (`if map.tryGetUniq(key) as value => value@follow += 1`), add with
  `tryInsert` or `insertOrReplace`. Check LIBRARY for exact signatures and outcomes.

## 8. Failure and cleanup

[Failure §17](spec/17-failure-handling.md), [cleanup §16](spec/16-scope-exit-and-destruction.md).

- Use `Option<T>` (`Some`, `None`) for absence; `Result<T,E>` (`Ok`, `Err`) for recoverable reasons.
  `try expression` extracts one owned Option/Result layer; failure returns from the nearest function.
  That function must return the same family, with a compatible error Type for Result. `try` is an error in `main`,
  `init`, `set`, `drop`, `defer` and top-level code: use `match` there.
- `try pending@move` consumes a stored Non-Copy result. Borrowed enums are not automatically unwrapped.
  Wrap success explicitly: `return .Ok(value)`. `try` gives no inference context to its operand.
  No exceptions, `catch`, postfix `?`, implicit error conversion or implicit Some/Ok wrapping.
- `require condition else => return ...` guards continuation; the else body must not continue normally.
  For violated preconditions: `require condition else => $abort("Invalid count")`.
  Abort ends the process and runs no cleanup; recoverable failure uses ordinary returns.
- `_ = expression` intentionally acquires and discards a value; ignored Result otherwise warns.
- `defer => cleanup()` runs on normal scope exit and transfers. Defers and remaining owned locals clean up
  in reverse combined declaration order. In a struct's body `drop => self.close()`, or `drop` with an indented body,
  adds cleanup; automatic field destruction follows.
  What a group's Field holds at the end of the program is never destroyed: where its Type has a `drop`, a warning says so; `defer` in `main` does that work.
- Tests use `#Test` on eligible parameterless Unit functions; `$expect(condition)` records a failure and
  continues; `$require(condition)` Aborts the test case without unwinding. Both statements are test-only.

```kimi
#Test
func averagesNumbers()
    require average([2, 4, 6]) as value else => $abort("A value was expected")
    $expect(value == 4)
```

## 9. Callbacks and less common features

- Closure: `func [captures] (x: T) -> U => expression`. Without a fixed expected call signature, annotate inputs.
  Omitted captures are Copy-only; `[]` forbids captures. An explicit entry `x`, `x@move`, `x@ref` or `x@uniq`,
  optionally with `var`, initializes the environment binding as `let x = x` or `let x = x@op` would, so `x@ref`
  borrows the outer slot. Captures execute at creation. Named nested functions cannot capture.
- Prefer generic callbacks: `callback: ref/F` with `<F is Callable<(T) -> U>>`; use `uniq/F` and
  `Callable<uniq, (T) -> U>` for mutation, `F` and `Callable<owner, (T) -> U>` for consumption.
  Non-Copy consuming closures need `callback@move()`. Erased `(T) -> U` values are Non-Copy, Shared-callable,
  and require an Owned environment. See [§7.7](spec/07-functions-and-callable-values.md#77-function-expressions).
- Objects: `obj/T` owns exclusively; `rc/T` / `arc/T` share ownership; `objref/T` / `objuniq/T` borrow objects.
  Create with `value@obj`, `value@rc` or `value@arc`; a Non-Copy Place needs `value@move@rc`. Only `handle@clone`
  duplicates an `rc` or `arc` handle. `if pet as dog: objref/Dog => ...` is a checked cast, `pet is Dog` the test alone.
  See [§13.6](spec/13-operators-and-assignment.md#136-object-operations-runtime-tests-and-checked-casts)
  before using views, runtime tests, casts or Weak.
- Build text in steps in a buffer: `var buffer = Text.heap(0)`, `var writer = Text.writer(buffer@uniq)`, then
  `$tryWrite(writer@uniq, "id = \(id);")` for each part and `buffer@move.intoString()` at the end. Both return a
  `Result`, with the errors `BufferFull` and `Text.InvalidUtf8`; `try` converts no error, so `match` one of the two.
- Raw pointers are `raw/T`; dereference `*p` only in `unsafe` code, which gives a value only as `=> expression`:
  `let first = unsafe => *p`. Safe references use `@follow`.
  See [§5](spec/05-raw-pointers-and-unsafe-memory.md) for validity and conversion obligations.
- Target selection uses `#if condition` or `#switch` with indented `#case condition` / `#case _` arms; conditions
  read built-in names (`windows`, `debug`, `os == "linux"`) and the project's CompileTimeSettings, never Types or
  runtime locals. See [§19](spec/19-compile-time-directives.md).
- Consult SPEC before inheritance and virtual functions
  ([§6.4](spec/06-declarations-and-containers.md#64-virtual-members-and-overrides)), specialization, custom
  indexing/iteration, FFI or buffer formatting. Do not invent extensions or runtime Contract Views;
  [Appendix D](spec/appendices/D-deferred-features.md) lists these boundaries.

## 10. Style defaults

[STYLE.md](STYLE.md) is mandatory where tagged `[Kimi]` for the Kimi library and specification examples;
elsewhere its conventions are recommended.

- UpperCamelCase Types, Contracts, groups, Cases and files; lowerCamelCase functions, Properties and locals.
  Type parameters `T`, `Key`; length `N`; Semantics `s`; Origins `source`. Acronyms are words: `Utf8Writer`.
- Short bodies use `=>`; separate declarations with one blank line.
  Order: constraints, associated Types, Cases, stored/computed Properties, constructors/drop, functions,
  nested Types. Preserve storage order; keep overloads adjacent, shared variants first.
- Use `sorted`/`sort`, shared/exclusive `tryGet`/`tryGetUniq`, conversion `toString`, Boolean `isEmpty`.
  Use required argument names for ambiguous inputs. Defaults should be cheap and free of observable effects.
- Properties are stable O(1) observations without allocation/effects; work belongs in functions.
  Borrow large inputs, pass small Copy values/Slice handles by value, consume only when needed.
  Implement comparison as `Equatable.equals` / `Comparable.compare` (negative/zero/positive `i32`); use `==`, `<`.
- Prefer typed errors to strings or sentinel values; return rejected owned inputs when recovery needs them.
  Use `try` names for recoverable failure unless the name already expresses checking; normal absence needs none.
- Document public APIs with `///` before Attributes: summary, then ownership, effects, cost and applicable
  `- name:`, `- return:`, `- abort:`, `- safety:` items. Use short capitalized Abort messages without a final period.

## 11. An AI at work on your project

This section is for the person who lets an AI agent work on a Kimigayo project; it holds no rule of the language.
The agent's program, such as Claude Code, starts `kimi` beside it. So the agent can ask, before it writes anything,
what your code declares, whether a change has errors, whether the tests pass and what the program prints. You type
none of these requests.

**Set it up** once, in the folder where you start the agent; the project lies there or below:

```text
claude mcp add kimi "--" kimi csp --Mcp
```

- The quotes keep PowerShell from dropping the `--`. `claude mcp list` must then say `✔ Connected`.
  `✘ Failed to connect` means as a rule that `kimi` was not found: take it out with `claude mcp remove kimi` and add it
  with its full path in place of the second `kimi`, written with `/`, such as `C:/path/to/Kimi.exe`.
- Where there is no command `claude`, as with Claude's desktop app alone, write a file `.mcp.json` into that folder:
  `{"mcpServers":{"kimi":{"command":"kimi","args":["csp","--Mcp"]}}}`. The app reads it for its **Code** tab, not for a
  chat. Leave **Worktree** off there, or `kimi` works on your own folder and not on the copy that the agent edits.
  Any other program that takes servers of the Model Context Protocol (MCP) needs the same, started in that folder.
- Start the agent anew and say: "Use kimi: what does this project declare?" It should use the tool `look`.

**Ask in plain words.** "`Cart.total` gives a wrong sum. Mend it and let the tests pass." What then happened:

1. The agent read `Cart.total` and ran the tests: `TESTS FAILED`, 20 where 30 was expected.
2. It tried a change that was in no file yet: `REJECTED: 1 error`, with the line and the reason.
3. It tried another one: `ACCEPTED as far as it was checked`.
4. It ran the tests on this change: `TESTS PASSED`. Your file was still the old one.
5. It wrote the change: `APPLIED: 1 document written.`

You can also say "Try it in two ways and show me both", "Run only the tests of the cart", "Run the program and tell me
what it prints", "Build it for Linux and copy it to my desktop" or "Take that back". An agent that does not know Kimigayo
finds in `kimi` this guide, the specification and the library, also in an empty folder.

**What it may do.** `kimi` asks you nothing. The agent's program does, before it uses a tool, unless you told it not to.
What the agent writes with tools of its own goes past all of this.

| Tool | What it does | Our advice |
| --- | --- | --- |
| `look` | Reads your sources, the library and this guide | Allow it always |
| `try` | Checks the project, or a change that is in no file; writes and runs nothing | Allow it always |
| `apply` | Writes, makes and deletes sources of a project | Read which project and which files, then allow it |
| `run` | Builds your tests or your program with the agent's change and runs them, **with your rights and without a sandbox**; or only builds your program, also for Linux. All of it on Windows alone | Allow it as you would a program that the agent wrote |

- The request of `apply` names the files, `"documents":{"write":["Cart.kimi"],"delete":[]}`, and their `"project"`,
  which can be any on your machine; no other file is touched. What changes in them it does not show: ask for that first.
  It writes all of them or none; also a change with errors, if the agent wants it.
- One yes to `run` covers building and running. The request says what runs: `"kind":"test"` your tests, `"program"` your
  program, `"build"` nothing. Its `documents` are the files that the change has otherwise than yours; if your tests are
  among them, ask why. Tests and program run in the project's folder, and nobody takes back what they do there. When a
  program ends, every process that it started ends, too, so a server that it started is gone then.
- What `run` built lies in a folder of `kimi`'s own, not in your project, and goes at the latest when the agent's program
  ends: say where you want a copy.
- "Take that back" gives a file its whole old text. If you wrote in it since, say "Take back only your own change", or
  what you wrote goes, too. `kimi` keeps the last eight versions of your files that it read or tried, until the agent's
  program ends. After that only git helps, so commit before a larger piece of work.

**With an editor open.** `kimi` checks the files, not what you have typed and not saved. In VS Code with Kimi's
extension it sees that there is such text: the answer says `NOT SEEN` and names the file. It does not see a second
window, an editor that it does not know, or VS Code in its first three seconds: so save before the agent writes. A saved
file that `apply` changes is new in the editor at once; Undo and Save there bring the old text back.

**When it says something odd:**

| It says | What it means | What you do |
| --- | --- | --- |
| `NOT CHECKED` | Neither an error nor a yes: what the answer did not look at, such as another target | Say what you need: "Check it for Linux, too." |
| `CONFLICT` | You, or a program, changed a file meanwhile. Nothing was written | "Do it again on my text." |
| `held by an editor` | A file is not saved in your editor; nothing was written | Save it, then "Do it again on my text." |
| `RUNNING` | Tests or program take more than 30 seconds and go on, at most until the agent's program ends. A program is ended after 30 seconds, unless the agent gives it longer | Wait, "Give it ten minutes." or "Stop the run." |
| `ENDED with exit code 0` | Your program ended by itself. Nobody has looked whether its output is right | Read what it printed, or tell the agent what is right |
| `ASKED FOR AT 19:14:49` | The agent asked for a run that had been asked for before and had not ended. What you changed in a data file since then may not be in it | "Run it anew." |
| `PARTLY APPLIED` | Rare: the disk was full, say. What was written is named | Mend the cause, then "Again.": the rest is written. A `….old` beside a source, also after a crash, is its old text |

On Linux leave the files alone while an `apply` runs, and run no git command then: for about a millisecond a file that
it replaces is not there.

**Not yet.** It measures nothing: which of two ways is faster it cannot tell. And Kimi's library cannot read arguments,
input or files yet, so a program takes nothing from you while it runs. What else is missing: [STATUS](STATUS.md),
"Language server".
