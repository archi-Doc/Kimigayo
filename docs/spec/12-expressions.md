# 12. Expressions

[Specification index](../SPEC.md)

Expressions produce values or transfer control. Their syntax is in [§F.9](appendices/F-syntax-summary.md#f9-expressions).

## 12.1. Classification and contexts

A normally completing expression produces a typed result, possibly Unit ([§3.1.3](03-types-and-values.md#313-unit-and-never)). Value and Discard Contexts ([§14.2](14-control-flow.md#142-bodies-and-evaluation-contexts)) decide how a result is used; a discarded result keeps its effects and all Type, ownership and destruction checks.

An indented body is not an expression; use a selection or `do` expression to get a value from several operations. `defer`, `require` and `_ = expression` are statements. `let` and `var` declarations are neither expressions nor condition bindings ([§14.2.3](14-control-flow.md#1423-conditions)).

```kimi
_ = compute()           // Discard: effects and checks are kept.
// let x = (let y = 1)  // Error: a declaration is not an expression.
```

## 12.2. Evaluation order

Operands are evaluated once, left to right, unless a construct states otherwise.

| Expression | Order |
| --- | --- |
| `a() + b() * c()` | `a`, `b`, `c`, `*`, `+` |
| `receiver().method(a(), b())` | receiver, callee resolution, `a`, `b`, call |
| `array()[index()]` | target, index, element access |
| `(a(), b())`, `[a(), b()]` | elements in source order |
| `[key(): value()]` | per entry: key, duplicate check, value, insertion ([§12.4.3](#1243-dictionary-literals)) |
| `start()..end()` | start, end; an omitted boundary evaluates nothing; no boundary is checked |
| `"\(a()) \(b())"` | each substitution evaluated and written in order; a failure stops the rest |

`and`, `or` and selections evaluate only the operands or branches they need. Assignment evaluates its right-hand side first ([§13.7](13-operators-and-assignment.md#137-assignment)). Type arguments, length arguments and adaptation targets, except the argument of `@exchange` and `@swap`, are not evaluated at run time.

An abrupt Completion, divergence or Abort skips the later operands and the enclosing operation. Skipped syntax is still checked for names, Types and transfer targets; syntax excluded by `#if`/`#switch` follows [§19](19-compile-time-directives.md#19-compile-time-directives).

```kimi
let ok = ready() and check()  // check() runs only when ready() is true.
```

## 12.3. Literal typing

### 12.3.1. Expected Types and defaults

Every fixed expected Type of [§10.2](10-overload-resolution-and-inference.md#102-common-adaptation), a declared Type of a binding, parameter or result included, is an expected Type. An expected Type propagates into the expression by one rule, whatever its form: into every part of a Tuple, array, fill or Dictionary literal (each element, the fill value, each key and value), both range boundaries ([§4.6.2](04-arrays-indexing-and-slices.md#462-ranges)), the operand of prefix `^` as the `T` of an expected `FromEnd<T>` ([§4.6.1](04-arrays-indexing-and-slices.md#461-positions)), every source of a selection, `do` or `loop` ([§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type)), the operands of a built-in arithmetic or bitwise operator, of a unary `+` or `-` and the left operand of a shift, on the built-in route ([§13.3.4](13-operators-and-assignment.md#1334-route-selection)), where none of them has a Type of its own ([§13.4](13-operators-and-assignment.md#134-comparison-and-logical-operators)) and the expected Type is built-in numeric, and a generic call's result, which fills only the slots its evidence leaves unbound ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)); at a call argument it is the parameter Type under each remaining candidate ([§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)). Otherwise a Type comes from the operands. Built-in numeric operations need operands of one numeric Type: widths, signedness, and integer and floating-point Types never mix implicitly. There are no implicit conversions between `bool`, `char` and numbers, and a condition must be `bool`.

An untyped integer literal adopts an expected integer Type if its value fits; a floating-point literal adopts an expected `f32` or `f64`. At an expected `ref/U` whose `U` has no borrow value's outer Semantics ([§10.2.2](10-overload-resolution-and-inference.md#1022-inference-and-adaptation-classes) item 2), every owner value (neither a Place nor a borrow value, [§3.4.1](03-types-and-values.md#341-access-paths-and-value-kinds)), whatever its form (a literal of any kind, a fill, a position, a range, a call returning a value, or a selection, `do` or `loop` that [§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type) step 3 makes one value), is the owner temporary that [§10.2](10-overload-resolution-and-inference.md#102-common-adaptation) borrows and is checked against `U` as at an expected `U`, at a parameter, a declared Type or any other fixed expected Type. Where no expected Type reaches a literal, integer literals default to `i32` (also a literal-only range boundary or `^` operand with no other source of its Type, [§4.6.2](04-arrays-indexing-and-slices.md#462-ranges)), floating-point literals to `f64`, and literals in length contexts to `isize` ([§4.2](04-arrays-indexing-and-slices.md#42-length-expressions)); a literal that does not fit the default needs an explicit Type. In a call, defaults apply only after candidate selection ([§10.2.1](10-overload-resolution-and-inference.md#1021-literals)), never during candidate comparison or conformance selection ([§4.7.1](04-arrays-indexing-and-slices.md#471-index-expression-resolution)). Integers never fit floating-point Types implicitly.

```kimi
let a: i64 = 10
let b = a + 20       // 20 adopts i64.
let c: i32 = 3
let d = a + c@i64    // A typed operand is converted explicitly.
let e = a + c        // Error: i64 and i32 do not mix.
```

```kimi
// identity<T>(value: T) -> T; takeEntry(entry: (i64, ref/Dictionary<string, i64>)).
let wide: ref/[2 of i64] = [2 of identity(1)] // The fill is checked against [2 of i64]: identity<i64>.
takeEntry((1, ["a": identity(1)]))            // The Dictionary at the ref element is checked against Dictionary<string, i64>.
```

### 12.3.2. Direct literals

A **direct literal** is a numeric literal, optionally with one prefix sign `+` or `-` applied directly to it (whitespace may separate them), the whole optionally enclosed in any number of parentheses. A direct literal fits a Type when the signed value it denotes is a value of that Type; whether the Type defines unary `+` or `-` does not matter. A sign applied to anything else, such as `-(1)`, is the unary operator, and a `-` between two operands is binary.

```kimi
let a: i8 = -128              // Direct literal: fits.
let b: i8 = ((- 128))         // The same direct literal.
let c: i8 = -(128)            // Error: 128 does not fit i8.
let d: u32 = -0               // The value 0 fits.
let e: u32 = -1               // Error: -1 is not a u32 value.
let f: Wrapping<u8> = -(1)    // Unary - of Wrapping<u8> applied to 1.
```

### 12.3.3. Literal-only expressions

Literal-only expressions are a typing classification:

- **Integer:** an untyped integer literal, or parentheses, unary `+`/`-`, arithmetic, bitwise or shift operations on integer literal-only operands. It fits integer and wrapping integer Types.
- **Floating-point:** an untyped floating-point literal, or parentheses, unary `+`/`-` or binary `+`, `-`, `*`, `/` on floating-point literal-only operands. It fits `f32` and `f64`.
- **Position/range:** `^a` with an integer literal-only operand ([§4.6.1](04-arrays-indexing-and-slices.md#461-positions)), or a range whose written boundaries are integer or from-end literal-only ([§4.6.2](04-arrays-indexing-and-slices.md#462-ranges)).

Nothing else is literal-only, and the classes never mix: `1 + 1.0` is invalid.

A literal-only expression fits a Type when every direct literal fits the Type it receives and every operator is defined for that Type; an integer literal fits a wrapping integer Type when it fits its integer argument. The Type flows to both operands of arithmetic and bitwise operators, to a unary operand, to each range boundary as its `S` or `E` ([§4.6.2](04-arrays-indexing-and-slices.md#462-ranges)), to the operand of prefix `^` as the `T` of `FromEnd<T>`, and only to the left operand of a shift; a shift count is typed on its own ([§13.3.1](13-operators-and-assignment.md#1331-built-in-numeric-operators)). In a numeric conversion only a direct literal fits the target ([§13.5.4](13-operators-and-assignment.md#1354-numeric-wrapping-and-bit-conversions)), so `(200 + 100)@u8` computes in `i32`.

Fitting changes only typing: it checks leaves and operators, never the computed value, and the value never decides between candidates. The expression is evaluated at run time in its fitted Type, operation by operation: `127 + 1` fitted to `i8` Aborts at run time; fitted to `Wrapping<i8>` it is `-128`, and floating-point operations round at every step. Required constant evaluation keeps its own rules, so `[(4 / 0) of u8]` is a compile-time error. Length forms ([§4.2](04-arrays-indexing-and-slices.md#42-length-expressions)), ConstantIndexExpression ([§15.1.3](15-ownership-and-lifetime-analysis.md#1513-move-paths-and-partial-move)) and Literal Patterns ([§14.8.1](14-control-flow.md#1481-patterns)) are not extended.

```kimi
func choose(value: i32) -> () => ()
func choose(value: i64) -> () => ()
choose(2 * 5)                            // Error: both candidates fit in the same way.
let wide: Range<i64, i64> = 0..(1 << 40) // 1 is i64; the count 40 is i32.
let f = (1.0 + 1.0)@f32                  // Computed in f64, then converted.
```

## 12.4. Primary expressions

### 12.4.1. Names, literals and grouping

| Form | Meaning |
| --- | --- |
| `name` | A visible binding, function or other named entity. |
| `Self.member`, `isize.MaxValue` | Static member of the current or a primitive Type ([§9.6](09-names-signatures-and-access.md#96-qualified-and-inherited-lookup)). |
| `123`, `1.5`, `true`, `'€'`, `"text"` | Literals ([§2](02-source-and-lexical-structure.md#2-source-and-lexical-structure)). |
| `"value = \(value)"` | Interpolated string ([§12.4.2](#1242-interpolated-strings)). |
| `null` | Contextually typed raw null pointer ([§5.1](05-raw-pointers-and-unsafe-memory.md#51-null-and-equality)). |
| `()` | Unit value. |
| `(value)` | Grouping; preserves a Place. |
| `(value,)`, `(a, b)` | Tuple. |
| `[a, b]`, `[]` / `[key: value]`, `[:]` | Array / Dictionary literal. |

An array has one element Type, a Dictionary one key and one value Type. A Dictionary literal's keys and values are checked against the expected key and value Types wherever one exists ([§12.3.1](#1231-expected-types-and-defaults)), at the positions of a call argument too, as array elements are ([§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)). Without an expected key or value Type, its keys and its values take their Types at its key place and its value place by the place rule of [§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes): with `n: ref/i32`, `[1: n, 2: 3]` constructs `Dictionary<i32, i32>`. An empty literal needs an expected Type. Array and Dictionary literals use the required Kimi declarations ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)), except for an expected fixed array ([§4](04-arrays-indexing-and-slices.md#4-arrays-indexing-and-slices)); an unresolved element Type never falls back to a universal object Type.

```kimi
let pair = (10, "ten")
let names = [1: "one", 2: "two",]
let empty: Array<i32> = []
let unknown = []        // Error: an empty literal needs an expected Type.
```

```kimi
// identity<T>(value: T) -> T; inspectWideTable(table: ref/Dictionary<string, i64>).
inspectWideTable(["a": identity(1)]) // The value is checked against i64: identity<i64>.
```

### 12.4.2. Interpolated strings

An interpolated literal produces an owning `string`. Each substitution fits the shared input of `Utf8Writer.write` ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)) and needs `Utf8Format` for the selected referent Type; borrow Types do not forward it. A bare Place in a substitution is not Moved. Evaluation and formatting follow [§22.10](22-core-execution-and-foreign-functions.md#2210-formatting-and-interpolation); `$tryWrite(writer, literal)` follows [§22.10.4](22-core-execution-and-foreign-functions.md#22104-trywrite).

```kimi
let name = "Ada"
let count = 3
let line = "name = \(name), count = \(count)"
```

### 12.4.3. Dictionary literals

Equivalent duplicate keys in a Dictionary literal are an error.

**Static check.** Boolean, integer, `char`, plain string and Unit literal keys, grouped or not (integer keys may be direct literals, [§12.3.2](#1232-direct-literals)), are fitted to the key Type and compared by value at compile time, across all entries and in unreachable syntax too. No other key is, not even a constant `let` binding or an operator expression, and optimization never extends the set.

**Runtime check.** Other entries are processed in source order: evaluate the key once; if an equivalent key is already inserted, Abort ([§17.4](17-failure-handling.md#174-abort-termination)) before evaluating this value or any later entry; otherwise evaluate the value once and insert. An entry that does not complete normally is not inserted, no later entry is processed, and no partial Dictionary results; completed effects stay, and the inserted entries are cleaned up as [§16.2.1](16-scope-exit-and-destruction.md#1621-cleanup-order) orders an interrupted construction's components.

**Key equality** is the Equatable mapping, with the stored key as `self` and the searched key as `other`; the key Type needs no Hash conformance. The order and number of equality calls are unspecified, and each call keeps its effects. For `f32` and `f64` keys, all NaN values of one Type are equivalent, and so are both zeros; this does not change `==` ([§13.4.1](13-operators-and-assignment.md#1341-contract-comparison-mapping)). User key equality must be an equivalence relation that does not change for a key while the Dictionary holds, checks or inserts it; a violation may make results unspecified or Abort, but never breaks memory safety.

```kimi
let x: i32 = getKey()
let map = [x: first(), x: second()] // Aborts at the second key; second() is not called.
let bad = [1: "a", (1): "b"]        // Error: duplicate literal key.
```

## 12.5. Access and invocation

### 12.5.1. Member access

`expression.name` selects a member by qualified lookup ([§9.6](09-names-signatures-and-access.md#96-qualified-and-inherited-lookup)), which never inserts `self`. When a value reference lacks the member, selection continues in its referent ([§3.4.3](03-types-and-values.md#343-reference-path-selection)). After `.` comes a member Name or an in-range decimal integer that selects a Tuple element. There is no dynamic member lookup. Type qualifiers are bound Container paths ([§9.7.1](09-names-signatures-and-access.md#971-bound-container-paths)) and create no value; `.init(...)` is a construction expression ([§6.3](06-declarations-and-containers.md#63-constructors)), never a value-member call.

Property access follows [§11.1](11-properties.md#111-property-kinds). Raw pointers are not followed implicitly: write `(*pointer).name` in an Unsafe Block.

```kimi
let first = (10, "ten").0
var collection = makeCollection()
collection.count = 10   // Needs a setter and write permission.
```

### 12.5.2. Invocation and generic application

`callee(a, b)` calls a function, method or function value; a trailing comma is allowed. A task call writes the task first: `callee(task; a)` ([§24.3](24-suspension-and-asynchronous-tasks.md#243-task-calls)). Explicit generic arguments follow [§8.1.3](08-generics-constraints-and-contracts.md#813-type-arguments). Whether `<` begins Type arguments is decided by [§F.9.3](appendices/F-syntax-summary.md#f93-type-arguments-or-less-than).

Argument mapping and candidate selection follow [§10](10-overload-resolution-and-inference.md#10-overload-resolution-and-inference); named arguments and omission follow [§7.2](07-functions-and-callable-values.md#72-parameters). Function values take positional arguments only, and unsafe calls keep [§7.6](07-functions-and-callable-values.md#76-unsafe-functions). Generic arguments fill Type slots and length slots ([§4.4](04-arrays-indexing-and-slices.md#44-function-length-parameters)) only, within [§10.5](10-overload-resolution-and-inference.md#105-inference-boundaries). After resolution a matching explicit specialization is selected ([§8.13](08-generics-constraints-and-contracts.md#813-explicit-full-function-specialization)). `T(args)` is not a constructor; write `T.init(args)` ([§6.3](06-declarations-and-containers.md#63-constructors)).

```kimi
let a = largest<i64>(1, 2)
let c = i<n            // A comparison: no matching >.
let d = Point(1, 2)    // Error: write Point.init(1, 2).
```

## 12.6. Object member calls

The member, overload, access and public contract are selected from the receiver's Type. A nonvirtual call uses that implementation; a virtual call uses the Dynamic Type's implementation of the same slot ([§6.4.3](06-declarations-and-containers.md#643-calls-and-conditional-slots)). The receiver is adjusted to the selected declaration's subobject ([§9.6.1](09-names-signatures-and-access.md#961-base-subobject-receiver-projection)). A projection to an `objref/Self` or `objuniq/Self` receiver that hides the complete derived Type needs the Owned erasure proof of a View upcast, checked after selection, except for operations on lexical `self` in an override body ([§6.4.5](06-declarations-and-containers.md#645-receiver-safety)).

On a **complete Sealed payload**, where the View Target is exactly the receiver's complete Sealed Type, a `ref/Self` or `uniq/Self` receiver is acquired by the payload follow ([§13.5.5](13-operators-and-assignment.md#1355-follow)), implicitly ([§7.3](07-functions-and-callable-values.md#73-receivers)) or as `handle@follow.method()`, for an ordinary complete-value call (an exclusive one also needs [§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition)); through any other object borrow it may refer to a part of the object ([§12.7](#127-exclusive-receivers-of-open-structs)). An argument always needs an explicit `@follow`. Open Views and base subobjects never undergo whole-value replacement or a Move that leaves them incomplete.

## 12.7. Exclusive receivers of open structs

Where `Self` is an open struct, a `uniq/Self` receiver may refer to a part of a larger object: a base subobject ([§9.6.1](09-names-signatures-and-access.md#961-base-subobject-receiver-projection)) or the payload of an open View ([§12.6](#126-object-member-calls)). A function, setter or specialization with such a receiver therefore uses exclusive access to the whole of `self` only to reach a part of it or as the receiver of an instance function (also written `Type.f(self)`, [§7.3.4](07-functions-and-callable-values.md#734-unbound-references)), an accessor, an element access or an iteration entry. Any other exclusive use, such as a write of `self@follow` or a local binding, `match` Subject, capture, argument, payload or result that would hold it, also as the source of a selection ([§14.9.1](14-control-flow.md#1491-result-sources)), is an error in the declaration. A function that writes or hands on the whole object takes it as a parameter without being its receiver, such as `func renew(target: uniq/Counter)`: only a receiver is projected, so an argument is always a complete object. An unsafe body keeps the same limit through raw pointers, as part of its contract ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)). An `objuniq/Self` receiver needs no such rule: an open View is never a whole-value target ([§15.7](15-ownership-and-lifetime-analysis.md#157-whole-value-updates)).

```kimi
open struct Counter
    public var count: i32 = 0
    public init() => ()
    public func bump(self: uniq/Self) => self.count += 1                 // Valid: reaches a part of self.
    public func bumpTwice(self: uniq/Self)
        self.bump()                                                      // Valid: self is a receiver.
        Counter.bump(self)                                               // Valid: the same receiver.
    public func reset(self: uniq/Self) => self@follow = Counter.init()   // Error: writes the whole of self.
    public func chained(self: uniq/Self) -> uniq{self}/Self => self      // Error: the result would hold the whole of self.
    public func half(self: uniq/Self)
        let me = self                                                    // Error: a local would hold the whole of self.
        let view: ref/Self = self                                        // Valid: a shared use.
        self.count = view.count / 2
    public func renew(target: uniq/Counter) => target@follow = Counter.init()   // Valid: an argument is a complete Counter.

struct Named : Counter

func use(named: uniq/Named)
    named.bump()             // Valid: the receiver is the base subobject.
    // Counter.renew(named)  // Error: an argument has no base projection.
```
