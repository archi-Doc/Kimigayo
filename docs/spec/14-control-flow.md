# 14. Control flow

[Specification index](../SPEC.md)

The control-flow expressions are `if`, `match`, `for`, `while`, `loop`, `do`, `unsafe` and the transfers `return`, `exit`, `continue` and `yield`. `defer`, `require` and explicit discard are statements: they cannot be initializers, arguments or operands. Test bodies also admit `$expect` and `$require` ([§17.6](17-failure-handling.md#176-test-verification-operations)).

An **Iteration Construct** is a `for`, `while` or `loop`; an **iteration** is one execution of its body. A **selection** is one `if` chain or one `match`. Parentheses only group: they create no scope, transfer target or lookup barrier.

## 14.1. Completions

Evaluation ends in a **Completion**, in **divergence** (it never finishes) or in **Abort** (the process ends without a Completion or Scope Exit, [§17.4](17-failure-handling.md#174-abort-termination)). **Normal completion** `Normal(result)` returns to the evaluator; a statement completes with Unit without becoming an expression. An **abrupt completion** is `Return(target, result)`, `Exit(target, result)`, `Continue(target)` or `Yield(target, result)`; the transfer expression itself never completes normally.

After the required Scope Exit ([§16.2](16-scope-exit-and-destruction.md#162-scope-exit)), a construct receives a transfer addressed to it and propagates any other outward:

| Target | Receives | Action |
| --- | --- | --- |
| Iteration or `do` | `Exit(self, result)` | Complete with `result`. |
| Selection | `Yield(self, result)` | Complete with `result`. |
| Deferred body | `Exit(self, ())` | End the body; the pending Scope Exit resumes. |
| Iteration | `Continue(self)` | Start the next iteration. |
| Function | `Return(self, result)` | Deliver `result` to the caller. |

Never is a Type, not a Completion; it is inferred under [§14.9](#149-result-validation).

```kimi
func clamp(value: i32) -> i32
    if value < 0 => return 0                   // Return passes through the if.
    let size = do
        if value > 100 => exit 100             // Exit completes the do with 100.
        exit value
    return size
```

## 14.2. Bodies and evaluation contexts

### 14.2.1. Body forms

Every executable body is a **Body** (grammar: [§F.10](appendices/F-syntax-summary.md#f10-statements-bodies-and-patterns)):

- A **single-item body**, `=> item`, holds one expression or statement starting on the header's line; it may continue by ordinary expression continuation or a match arm list.
- An **indented body** holds declarations, expressions, statements and permitted directives, run in order. It needs at least one complete source item (blank lines and comments do not count); write `()` to do nothing. A missing body is an error and does not absorb the next item.

Selection clauses and arms, iterations, `do`, `unsafe`, `defer`, `require` failure bodies, functions, anonymous functions, Closures, specializations, accessors, `init` and `drop` have Bodies, except an import ([§22.6](22-core-execution-and-foreign-functions.md#226-foreign-function-imports)) and a Kimi function or constructor without a Kimigayo definition ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)), which may omit its Body. Container bodies and match arm lists are layout bodies ([§F.4.2](appendices/F-syntax-summary.md#f42-layout-events)) but not Bodies. Each Body is its own scope. The value a Body supplies to a selection, `do` or `loop` leaves the Body as that expression's value, while the temporaries the Body creates do not ([§3.6](03-types-and-values.md#36-temporaries)). Declarations and directives need the indented form, and each position keeps its declaration restrictions ([§7.5](07-functions-and-callable-values.md#75-function-constraints)).

Nonemptiness is checked before directive selection, so a complete directive counts even when it selects nothing. After selection the ordinary Type, transfer and result checks apply.

```kimi
defer => ()               // Explicit no-op.
defer
    #if windows
        closeHandle()     // Valid even if nothing is selected.
defer
    // Error: no source item.
nextOperation()
```

```kimi
// identity<T>(value: T) -> T; takeWide(value: i64); inspectWide(value: ref/i64); passWide(value: ref/i64) -> ref/i64; wideRef: ref/i64.
takeWide(if ready => passWide(identity(1)) else => wideRef)       // The i64 read in the first source leaves it.
// inspectWide(if ready => passWide(identity(1)) else => wideRef) // Error: the first source's value borrows its own temporary.
```

### 14.2.2. Evaluation contexts and body results

**Value Context** covers initializers, arguments, conditions, `match` and `for` Subjects, and operator and transfer operands. **Discard Context** covers standalone expressions, the direct expressions of indented bodies and a single-item body that the table below discards. Parentheses keep the context and expected Type. None of an expected Unit, non-use, reachability or optimization makes a Value Context a Discard Context. A Place in Discard Context is acquired by bare acquisition, as at a value position ([§3.5](03-types-and-values.md#35-copy-and-move)), and the acquired value is discarded. Discarding destroys the result at its normal lifetime; it is not a conversion to Unit, and every check still applies, including the discarded-`Result` warning ([§17.5](17-failure-handling.md#175-warnings)).

The direct expressions of an indented body, including the last, are discarded; **structural end arrival**, the normal completion of the body's item sequence, supplies Unit where the owner uses the body result. A single-item body follows this table; these rules are fixed before the body is checked:

| Owner | Single-item expression | Result transfer |
| --- | --- | --- |
| Function, `get` | Return Type fixed as Unit: discard and complete with Unit; otherwise return the value | `return` |
| `if`, `match`, `do`, `unsafe` | Use the value in Value Context; discard it and complete with Unit in Discard Context | `yield`; `exit` for `do`; none for `unsafe` |
| `for`, `while`, `loop` | Discard; continue the iteration | `exit` |
| `defer`, `set`, `init`, `drop` | Discard; complete with Unit | `exit` (`defer`), `return` (`set`, `init`, `drop`) |
| `require` failure | Discard; must not continue ([§14.11](#1411-require)) | none |

A statement in a single-item body supplies Unit only if it can complete normally. Discarded values need no common Type, but every value supplied to a target must fit its **Target Result Type** ([§14.9.2](#1492-target-result-type-and-expression-type)), even when the target's result is discarded. It is Unit for `for`, `while`, `defer`, `set`, `init`, `drop`, and for `if`, `match`, `do` and `loop` in Discard Context. Receiving a transfer supplies no implicit body result.

```kimi
if ready => visited.insert(id)   // The bool is discarded.
let bad: i32 = if ready
    compute()                    // Error: discarded; the implicit Unit does not fit i32.
else => 0
loop => exit 1                   // Error: a discarded loop requires Unit exits.
```

A discarded Place is acquired as at a value position:

```kimi
func show(count: i32, r: uniq/i32, title: string)
    count               // A Copy, discarded (the effect-free value warning, §17.5.3).
    r                   // Reborrows a child of r and drops it.
    // title            // Error: a bare Non-Copy Place.
    title@move          // Transfers title; the value is destroyed.
```

### 14.2.3. Conditions

The condition of `if`, `else if`, `while` and `require` is a `bool` expression or a named condition ([§14.10.1](#14101-named-terms)); a match guard is a `bool` expression. There is no `if let`, `var` condition or condition Pattern. A body-bearing expression in a header expression follows the header-expression rule of [§F.4.4](appendices/F-syntax-summary.md#f44-header-expressions-and-delimiter-regions).

A test evaluates its condition once, secures the `bool`, or the outcome and the names of a named condition, destroys the remaining condition temporaries in reverse creation order, ends guard-local temporary Loans and then branches; cleanup effects do not reevaluate it. A transfer, divergence or Abort ends the test on that path. Match Subjects, iterators and bindings keep their own scopes.

```kimi
let guard = registry.lock()
if guard.contains(id) => work()   // A guard created in the condition would be destroyed before work().
```

### 14.2.4. Explicit discard

`_ = Expression` is a statement (not assignment, not an expression, no compound form) that completes with Unit. The operand is checked in Value Context without an expected Type, introduces no local, is acquired by bare acquisition ([§3.5](03-types-and-values.md#35-copy-and-move)) or transfer, and is destroyed at statement temporary cleanup. An operand `P@move` of a raw Place, or of a Field or element of one, transfers nothing: the value is destroyed in that Place at statement temporary cleanup, before the statement's temporaries, and the Place then holds no value ([§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places)). A bare Non-Copy Place is an error unless it stores `uniq/T` or `objuniq/T`: then `_ = r` Reborrows a child and drops it, and `_ = r@move` consumes `r`. Explicit discard suppresses only the discard warnings for that result ([§17.5](17-failure-handling.md#175-warnings)); discarding a `Result` destroys its error payload and does not catch Abort.

```kimi
_ = prepare()          // Ignore the whole Result, including Err.
_ = try prepare()      // Propagate failure; discard success.
_ = resource@move      // Destroy a Non-Copy value early.
_ = r                  // r: uniq/Node; r stays usable.
// _ = resource        // Error: a bare Non-Copy Place.
// _ = .None           // Error: no Type information.
// consume(_ = prepare())   // Error: not an expression.
```

## 14.3. `do` and `unsafe`

`do Body` is an expression that runs once, under [§14.2.2](#1422-evaluation-contexts-and-body-results). An `exit` that targets it completes it with the operand ([§14.5.2](#1452-targets-and-barriers)). In Discard Context only a named `exit` may target it.

An **Unsafe Block**, `unsafe Body` (`unsafe func` is a modifier), is a `do` whose Body has lexical permission for the unsafe operations of [§5](05-raw-pointers-and-unsafe-memory.md#5-raw-pointers-and-unsafe-memory) and for `noinit` ([§4.3.4](04-arrays-indexing-and-slices.md#434-noinit)), which uses the permission even when nothing is read. It takes no label and is no transfer target or barrier: a transfer in it goes to a construct around it, so an indented Body supplies only the Unit of its end. Whatever else this specification says of a `do` holds for it. The permission ends with the Body; it reaches nested deferred bodies but not across Function Boundaries, and it relaxes no Type, ownership or Loan check. An operation uses the innermost Unsafe Block. An `unsafe func` grants none inside itself ([§7.6](07-functions-and-callable-values.md#76-unsafe-functions)). An Unsafe Block whose permission no operation uses is the warning `UnnecessaryUnsafeBlock_Kd`.

`defer` is a statement of executable scopes: it registers its Body for Scope Exit ([§16.1](16-scope-exit-and-destruction.md#161-deferred-blocks)).

```kimi
let result = do
    if cached() => exit cachedValue()
    exit compute()
do
    let resource = openResource()
    defer => close(resource)
    use(resource)
label scope: do
    if skip => exit to scope           // Ends the discarded do.
    work()
defer => unsafe => releaseRaw(pointer)
unsafe
    let address = pointer@usize        // Warning: nothing needs unsafe permission.
let sum = 1 + unsafe => p[0] + p[1]    // The Body reaches as far as an expression can: 1 + (p[0] + p[1]).
if (unsafe => *p) > 0 => work()        // In a header it is grouped (§F.4.4).
let last = do
    unsafe
        let end = p + (count - 1)
        exit *end                      // Completes the do: an Unsafe Block is no target.
// let bad: i32 = unsafe
//     *p                              // Error: the indented Body discards *p, and its Unit does not fit i32.
```

## 14.4. Labels

`label Label:` names the `if`, `match`, `for`, `while`, `loop` or `do` that follows on the same physical line (grammar: [§F.10](appendices/F-syntax-summary.md#f10-statements-bodies-and-patterns)). It adds no scope or binding and prefixes nothing else. Recognition of the prefix follows [§F.3.2](appendices/F-syntax-summary.md#f32-contextual-keywords).

Labels have their own namespace and are visible only inside their construct's bodies, not its conditions, Subject or guards. Equal labels with overlapping scopes in one function are an error. A label adds no grouping: `return (label c: if ready => a else => b) + 1` adds on both paths, while without the parentheses only the `else` path adds.

```kimi
consume(label choice: if ready => 1 else => 0)   // Labeled positional argument.
return label work: do => compute()
let label: bool = true
let accepted: bool = label label: do
    exit to label label   // Label namespace target; Value namespace operand.
```

## 14.5. Control transfers

### 14.5.1. Syntax and operands

The forms are `return [E]`, `exit [to Label] [E]`, `continue [to Label]` and `yield [to Label] [E]` (grammar: [§F.10](appendices/F-syntax-summary.md#f10-statements-bodies-and-patterns)). Transfers have Type Never. An omitted operand is `()`, checked against the target's Target Result Type; delivery follows [§16.2.2](16-scope-exit-and-destruction.md#1622-results-and-transfers).

- `to` is contextual directly after `exit`, `continue` or `yield` and commits to the named form; `return to` returns the value `to`. The Label is exactly one Name, never a computed destination.
- An omitted operand is decided by [§F.10.2](appendices/F-syntax-summary.md#f102-control-constructs); a full expression is never retried.

```kimi
exit to search score(item)
continue to outer
yield to choice match mode
    .Fast => 1
    _ => 0
// [exit: value]            // Error: ':' does not omit the operand.
// [exit to work x: value]  // A Dictionary: the colon follows the complete operand.
```

### 14.5.2. Targets and barriers

| Transfer | Unlabeled target | Named target | Lookup barrier |
| --- | --- | --- | --- |
| `return` | function | none | `defer` |
| `exit` | iteration, `do` or `defer` | iteration or `do` | function; named also `defer` |
| `continue` | iteration | iteration | function, `defer` |
| `yield` | `if` or `match` | `if` or `match` | function, `defer` |

The nearest target is resolved first and checked afterwards; a mismatch never resumes the search. A missing or wrong-kind target is an error, and so is an unlabeled `yield` or `exit` whose target, a selection or a `do`, is in Discard Context. A transfer that has no target by these rules, or whose target they refuse, supplies no result. A construct is a target or barrier only inside its bodies; `unsafe` and `require` are neither. A transfer targets only an enclosing construct of the same function and never crosses a function or deferred body.

**Function Boundaries** are named functions, methods, anonymous functions, Closures, specializations, accessors, `init` and `drop`. A function declared in `defer` has its own `return` target. `return` in `drop` does not skip Field destruction ([§16.3.2](16-scope-exit-and-destruction.md#1632-component-destruction)). A named function keeps its declared or default Unit result even if its body never finishes ([§7.1](07-functions-and-callable-values.md#71-declarations-bodies-and-results)).

```kimi
let result = label choice: if enabled
    if cached() => yield to choice cachedValue()   // Unlabeled, it would target the discarded inner if.
    yield compute()
else => 0
label outer: for row in rows
    for cell in row
        if skipRow(cell) => continue to outer
// loop
//     do
//         if stop() => exit         // Error: the target is the do, whose result is discarded.
//         work()
label worker: loop
    do
        if stop() => exit to worker
        work()
defer => exit ()     // Ends the deferred body.
// defer => return   // Error: defer is a barrier for return.
```

## 14.6. Iteration constructs

Each iteration has a fresh body scope, cleaned up before the next. The body's normal result is discarded.

### 14.6.1. `for` and `while`

`for` acquires its Subject once and takes successive items; `while` tests its condition before each iteration. Both complete with Unit on exhaustion, a false condition or a self-targeted `exit`. `while` keeps a static false path even for `true` ([§14.9.3](#1493-reachability)); use `loop` to repeat unconditionally.

A `for` binding is one slot or a parenthesized Tuple of slots (grammar: `ForBinding`, [§F.10](appendices/F-syntax-summary.md#f10-statements-bodies-and-patterns)), never a general Pattern: `(a, b)` decomposes a pair, `(a,)` a one-element Tuple, and `(x)` is invalid. A slot is a Name (immutable), `var Name` (a reassignable local; [§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects) covers reference items) or `_` (an unnamed binding that cannot be used). `var _` is invalid; named slots are distinct.

```kimi
for (key, value) in dictionary => process(key, value)
for (only,) in singles => use(only)   // singles: Array<(i32,)>
for var number in numbers@move
    number += 1                       // Updates only the iteration local.
while ready => process()
// for (x) in xs => use(x)            // Error: write `for x in xs`.
```

### 14.6.2. Iteration protocol

`for` uses only `LendingIterator` ([§22.2.1](22-core-execution-and-foreign-functions.md#2221-iterator-contracts)) and the three iteration entries ([§22.2.1](22-core-execution-and-foreign-functions.md#2221-iterator-contracts)). The Subject is acquired under [§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects); its mode selects the entry, called once on a receiver acquired by reference-path selection ([§3.4.3](03-types-and-values.md#343-reference-path-selection)), which bounds the Origins of the conforming Type by its fit, as any receiver does ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)). Each step calls `LendingIterator.next` on a short exclusive reborrow of the iterator, finishes on `None` and binds the `Some` payload.

| Subject mode | Typical Subjects | Entry |
| --- | --- | --- |
| Shared | `values`, `values@ref`, a `ref/C` value | `Iterable.iterate` |
| Exclusive | `values@uniq`, a `uniq/C` value | `UniqIterable.iterateUniq` |
| ByValue | `values@move`, a temporary, `range@copy` | `IntoIterable.intoIterator` |

ByValue never takes ownership of a referent. A missing or ambiguous conformance is an error; nothing else is tried. An iterator value is enumerated through `Kimi.Iteration.owning(it@move)` or `Kimi.Iteration.borrowing(it@uniq)` ([§22.2.2](22-core-execution-and-foreign-functions.md#2222-standard-adapters-and-iterators)). Standard iterator bookkeeping, owned storage and element costs follow [§4.8.6](04-arrays-indexing-and-slices.md#486-costs).

The item Type is `LendingIterator.LentItem{step}`, or `Iterator.Item` for an Iterator. A single slot binds it unchanged. A parenthesized binding requires a Tuple item with exactly as many elements as slots, or a safe reference to one ([§14.8.1](#1481-patterns)), and decomposes it under [§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects): `ref/(A, B)` binds `ref/A` and `ref/B`. `_` still takes and cleans up the item.

| Enumerated value | `Iterable` item | `UniqIterable` item | `IntoIterable` item |
| --- | --- | --- | --- |
| `Array<E>`, `[N of E]` | `ref{a}/E` | `uniq{a}/E` | `E` |
| `Dictionary<K, V>` | `(ref{a}/K, ref{a}/V)` | `(ref{a}/K, uniq{a}/V)` | `(K, V)` |
| `Slice<E>` | `ref{s}/E` | `ref{s}/E` | `ref{s}/E` |
| `Range<T, T>`, `ClosedRange<T, T>` (`T is PrimitiveInteger`) | `T` | `T` | `T` |
| `ResolvedRange` | `isize` | `isize` | `isize` |

`a` is the Subject borrow's Origin and `s` the Slice's `source`; element Origins stay nested (`ref{a}/ref{b}/Node`). Arrays and Slices go in index order, Dictionaries in insertion order. A range with an omitted, from-end or mixed-Type boundary is not enumerable ([§4.6.4](04-arrays-indexing-and-slices.md#464-range-iteration)).

**Loans and cleanup.** The Subject Loan is live while the iterator or an escaped item needs it, and a Loan that conflicts with the next `next` makes the back edge an error. Fall-through and `continue` to this loop clean up the iteration scope before the next `next`. Every transfer that leaves the loop (`exit`, `return`, `try` propagation, outward `yield`, and `continue` to an outer loop) cleans up the iteration scope, then the iterator, then the internal Subject ([§16.2.2](16-scope-exit-and-destruction.md#1622-results-and-transfers)). An early exit consumes no further items. Bindings clean up last to first, after body locals and defers ([§16.2](16-scope-exit-and-destruction.md#162-scope-exit)).

```kimi
for item in items => inspect(item)            // ref/Item; items stays usable.
for item in items@uniq => update(item)        // uniq/Item
for item in items@move => store(item@move)    // Item
for (a, b) in pairs => total += a + b         // pairs: Array<(i32, i32)>; a, b: ref/i32
// for x in counter => use(x)                 // Error: counter: Counter, a LendingIterator with no entry conformance; write Kimi.Iteration.owning(counter@move).
```

### 14.6.3. `loop`

`loop` repeats its body; the body end and `continue` restart it. Only a self-targeted `exit` supplies its result: inferred under [§14.9](#149-result-validation) in Value Context, Unit in Discard Context.

```kimi
let found: i32 = label search: loop
    for item in items[..]
        if accepts(item) => exit to search score(item)   // Unlabeled, exit would end the for.
    exit -1
loop => work()
```

## 14.7. `if` and `yield`

`if` runs the first clause whose condition is true, or `else`. An `else if` chain is one selection. An omitted `else` is exactly `else => ()`, including its Unit result in Value Context. Each clause and arm chooses its Body form independently. `yield` ends its selection ([§14.5.2](#1452-targets-and-barriers)); to end a discarded selection early, name it and supply Unit.

```kimi
let value = if ready
    prepare()
    yield 1
else => 0
let unit: () = if ready => ()   // Valid, with the omitted else.
// let bad = if ready => 1      // Error: i32 and Unit conflict.
label action: match event@ref
    .Save
        if readOnly => yield to action
        save()
    _ => ()
```

## 14.8. `match`

The Subject is evaluated once and acquired under [§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects), which fixes its mode. The first arm, in source order, whose Pattern matches and whose guard is true is selected, and only its body runs. A match has at least one arm; arm lists contain no directives ([§19.1](19-compile-time-directives.md#191-placement-and-structure)). A match is exhaustive in every context ([§14.8.4](#1484-coverage-and-unreachable-patterns)).

```kimi
func positiveOrZero(value: Option<i32>) -> i32
    return match value
        .Some(let n) if n > 0 => n   // n: ref/i32, value-read at the i32 result.
        .Some(_) => 0
        .None => 0
```

### 14.8.1. Patterns

Patterns occur only in `match` arms.

| Pattern | Example | Meaning |
| --- | --- | --- |
| Wildcard | `_` | Accept without testing or acquiring. |
| Literal | `0`, `-1`, `true`, `'A'`, `"ok"` | Compare with a built-in value. |
| Enum Case | `.None`, `.Some(let x)`, `FileError.NotFound` | Test the Case, then its payload. |
| Binding | `let x`, `var x` | Accept and bind an arm-local name. |
| Unit / Tuple | `()`, `(let x,)`, `(let x, 0)` | Match the exact arity and elements. |
| Grouping | `(.Some(let x))` | The enclosed Pattern. |

A nested Case Pattern takes its expected Type from its position; a qualified Case Pattern's qualifier is a plain Container path without Origin braces: its own and inherited Origin slots are bound from the matched Type, and its omitted enum arguments follow the Pattern rule of [§6.5.2](06-declarations-and-containers.md#652-case-references). Names, constants, Properties, calls and other expressions are not Patterns; compare with a value through a guard. Pattern testing calls no constructor, getter, conversion or user operator.

**Structural Patterns** (Case, Tuple, Unit, Literal) on a safe value reference (`ref/T`, `uniq/T` or a qualifying pair layer, [§13.5.5](13-operators-and-assignment.md#1355-follow)) without the needed structure select its referent, repeatedly ([§3.4.3](03-types-and-values.md#343-reference-path-selection)); Wildcard and grouping never do, a Binding does only as stated below, and Object Semantics and raw pointers are never selected. Each position selects independently: below `ref` everything is shared, below `uniq` access is exclusive only if the Subject mode and every enclosing layer allow it, and a pair layer gives the weakest access over its cases. A Binding reached with by-value access at a qualifying pair layer, which offers no Take ([§13.5.5](13-operators-and-assignment.md#1355-follow)), binds a reference to the layer's selected Place in the mode past it: `ref/T` when `ref` is admitted, else `uniq/T` ([§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)); elsewhere a Binding selects nothing.

Arity and payload count must match exactly. `(P)` groups and `(P,)` is a one-element Tuple: `.Some((let x, let y))` matches one Tuple payload, `.Pair(let x, let y)` two. Testing goes outside in, left to right, stops at the first mismatch and Copies or Moves nothing.

**Literal Patterns** are `bool`, integer, `char` and non-interpolated `string` literals. A negative integer Pattern is `-` and a literal, fitted after the sign (`-128` fits `i8`, `128` does not); `Wrapping<T>` takes literals that fit `T`. Characters compare by Unicode scalar value and strings by exact UTF-8 content. Floating-point values, `null`, interpolated strings and Ranges are not Patterns.

```kimi
enum Box {origin source}
    Value(uniq{source}/Option<i32>)

match box@uniq
    .Value(.Some(let x)) => x@follow += 1   // x: uniq/i32
    _ => ()
match box
    .Value(.Some(let x)) => use(x)          // Shared Subject: x: ref/i32
    _ => ()
```

### 14.8.2. Binding scopes

`let name` and `var name` always match and create a non-reassignable or reassignable body local; `var` grants no access to the payload ([§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)). Names in one Pattern are distinct. `let _` and `var _` are invalid; `_name` is an ordinary binding. A name is visible only in its arm: as a candidate in the guard and as a separate local, with its own Binding Identity, in the body. The body cannot redeclare it, though a nested block may shadow it. Further Pattern forms are deferred ([§D.3](appendices/D-deferred-features.md#d3-enums-patterns-and-failure)).

```kimi
match pair                     // pair: (i32, i32)
    (let x, let y) if x == y => same(x)
    (let x, _) => other(x)
// (let x, let x) => ()        // Error: duplicate name, not an equality test.
```

### 14.8.3. Guards

Each Binding position designates a **Candidate Place**, initialized storage in the Subject or its referent. In the guard, the candidate name has Type `ref{g}/T`, whatever the Subject mode, where `T` is the stored complete Type with its own Origins unchanged and `g` is a guard-local Origin that ends at guard cleanup. In the body the binding is `T`, `ref/T` or `uniq/T` for an owned, shared or exclusive path ([§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)). Reads and comparisons follow reference layers ([§3.5.3](03-types-and-values.md#353-value-read), [§13.4](13-operators-and-assignment.md#134-comparison-and-logical-operators)). Guard and body resolve with their own Types, and guard facts do not carry to the body.

A guard is one `bool` expression and a header expression ([§F.4.4](appendices/F-syntax-summary.md#f44-header-expressions-and-delimiter-regions)); there are no `let` conditions or guard chains. If the Pattern matches, the guard runs once. Then, on either result, the candidate references, guard temporaries and new Loans are cleaned up. On `true` the body locals are initialized from the Candidate Places and the body runs; on `false` the next arm is tried with the Subject unchanged.

**Candidates.** Whether a value obtained in the guard may be stored or used after it follows from the ordinary Origin and Loan checks against `g`: a value that depends on `g` cannot leave the guard, while a value read or copied out of the candidate keeps only the Origins of the stored value. Calls are judged by the callee's signature (its Origins and effect bounds), never by its body. Candidate names cannot be Moved, reassigned, exclusively borrowed or captured; a value read into an ordinary local may be captured under the ordinary rules.

```kimi
// Packet.Data stores Data; Packet.Link stores ref{a}/Data.
// keep(slot: uniq/ref{value}/Data, value: ref/Data) -> bool
var saved = fallback@ref                                  // fallback: Data
match packet
    .Data(let d) if keep(saved@uniq, d) => ()               // Error: d's Origin ends at guard cleanup, but saved is used below
    .Link(let r) if keep(saved@uniq, r@follow@copy) => ()   // Valid: the copied reference keeps Origin a
    _ => ()
use(saved)
```

**Subject protection.** From the start of Pattern testing until guard cleanup completes, a shared Loan is live on the Subject Place and on every referent that Pattern testing reaches through a reference. Conflicts with this Loan are judged by the ordinary Place-overlap and call rules ([§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts), [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)); a guard may change only Places that do not overlap the protected ones, and such changes are not rolled back when the guard is false.

```kimi
// var state: State; var pair: (Option<i32>, i32)
match state
    .Idle if restart(state@uniq) => ()                // Error: state is protected during the guard
    _ => ()
match pair
    (.Some(let a), _) if bump(pair.1@uniq) => ()      // Error: the whole Subject is protected, Wildcard positions included
    _ => ()
```

If the guard or its cleanup does not complete normally, no body binding is initialized and no later arm runs. An ordinary transfer out of the guard follows the match cleanup rules ([§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)) and the order for interrupted expressions ([§16.2.1](16-scope-exit-and-destruction.md#1621-cleanup-order)). A guard is no transfer target or barrier, but it cannot `yield` to its own match.

### 14.8.4. Coverage and unreachable Patterns

Exhaustiveness is proven only from **unguarded** arms. Guarded arms (even `if true`), guard logic, constant Subjects, a body of Type Never and a Never payload never supply coverage; every declared Case is possible.

A **whole-position Pattern** is a Wildcard, a Binding, `()` at a Unit position, or a Tuple Pattern of whole-position Patterns (grouping is transparent); a Literal or Case Pattern never is.

| Matched domain | Covered when |
| --- | --- |
| Any | one arm has a whole-position Pattern |
| `bool` / Unit | `true` and `false` / `()` appear |
| Enum | each Case is covered: a Case with one payload element when the Patterns that its arms write at that element cover it by this table, any other Case when one of its arms has a whole-position Pattern at every payload element |
| Tuple, integer, `char`, `string`, other | a whole-position Pattern; partial Patterns are not combined |

Literals compare by fitted value (`0`, `-0` and `0x00` coincide). The domain matched at a position is its Type past the reference layers that a structural Pattern selects there ([§14.8.1](#1481-patterns)). The payload element of a Case that has only one is judged like a Subject, at any depth: `.Some(true)` with `.Some(false)` covers `.Some` of an `Option<bool>` and of an `Option<ref/bool>`. What arms write at the elements of a Case with several payload elements, or of a Tuple, is never combined.

A warning is required when one earlier unguarded Pattern contains a later Pattern: a Wildcard or Binding contains anything at its position; equal fitted Literals and Unit contain themselves; same-Case or equal-arity Tuple Patterns contain another when each child does. Binding names, `let`/`var` and grouping are ignored, the later arm may be guarded, and earlier arms are not combined. The warning never removes an arm from checking or result collection, and optional lints never change acceptance.

```kimi
match flagOption              // Valid: `true` and `false` cover the one element of Some.
    .Some(true) => 1
    .Some(false) => 0
    .None => -1
match step                    // Error: `Move(bool, i32)` has two payload elements, so its arms are not combined.
    .Move(true, _) => 1
    .Move(false, _) => 0
    .Stay => -1
match r                       // r: Result<i32, Never>
    .Ok(let v) => use(v)
    .Err(_) => ()             // Still required.
match value
    .Some(_) => 1
    .Some(0) => 2             // Warning: the earlier Pattern contains it.
    .None => 0
```

## 14.9. Result validation

After directive selection, three responsibilities apply. **Result-source collection** gathers every value supplied to a target. **Structural Completion** finds normal-completion candidates from syntax ([§14.9.3](#1493-reachability)). **Runtime Reachability** applies initialization, Move, Loans and cleanup to the same paths. Unreachable items are checked in the assumed-path state ([§14.10.3](#14103-unreachable-code)).

### 14.9.1. Result sources

| Source | Supplies |
| --- | --- |
| Explicit transfer | each self-targeted `return`, `yield` or `exit` operand, reachable or not; omitted: Unit |
| Single-item body | its value where [§14.2.2](#1422-evaluation-contexts-and-body-results) uses it; Unit from a statement or discarding body that can complete |
| Indented body | Unit on structural end arrival, where the owner uses it |
| Implicit completion | Unit from an omitted `else`, `for` exhaustion and the `while` false path |

Every body is assumed entered. A sequence with no structural continuation supplies no end Unit. Loop body ends are not loop results. Runtime Reachability never adds or removes sources or changes inferred Types.

```kimi
let conflict = loop
    continue
    exit 1
    exit "x"      // Error: unreachable results must also fit.
```

### 14.9.2. Target Result Type and Expression Type

The **Target Result Type** is found independently of source order:

1. Use the declared Type, the Type fixed by [§14.2.2](#1422-evaluation-contexts-and-body-results) or another fixed expected Type of the position ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)), at a call argument the parameter Type under each remaining candidate ([§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)).
2. Otherwise find one common Type of the independently typable sources ([§10.5](10-overload-resolution-and-inference.md#105-inference-boundaries)). Source Types are compared by their structural part only ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)): the common Type's Origins are local regions, and each source's fit to it yields ordinary Origin relations, never a Type mismatch. Never supplies no candidate, nor does a selection, `do` or `loop` none of whose sources supplies one. A selection, `do` or `loop` with a Tuple, array, fill or Dictionary literal source ([§4.3.3](04-arrays-indexing-and-slices.md#433-fill-construction)), directly or through a nested selection, `do` or `loop`, takes the Type its sources other than Never form as one whole, a fill or a source of fixed-array Type fixing the kind at a place, as [§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes) states. Sources that differ only in safe reference layers over one read Type, or are literals of it ([§12.3](12-expressions.md#123-literal-typing)), have that common Type and are value-read ([§3.5.3](03-types-and-values.md#353-value-read)). A selection, `do` or `loop` used as a call argument is classified through its sources ([§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)).
3. Propagate the Type to sources checkable against it (such as `0..3` beside `0..n`); literal defaults apply as [§10.2](10-overload-resolution-and-inference.md#102-common-adaptation) states. Where steps 1 and 2 give no Type, a source that its literals' defaults alone complete (`5`, `make(1)`, `1 << n`; never an anonymous function) has the Type that it takes alone. The one Type that the untyped literals have is propagated where every other source checks at it; otherwise the one Type that another source has and at which all the others check, where sources whose own Types are safe reference layers over one read Type meet as in step 2, and literals that fit that read Type ([§12.3](12-expressions.md#123-literal-typing)) meet with them (a reference layer inside a Type argument or a component is a difference). So `5` beside `wrap(5)`, whose result is `Wrapping<T>`, is checked at `Wrapping<i32>`. Where neither gives one Type, each source that does not check at the literals' Type is an error, and without such a Type the selection is. A selection, `do` or `loop` with a source not of Type Never that is an owner value (neither a Place nor a borrow value, [§3.4.1](03-types-and-values.md#341-access-paths-and-value-kinds)), directly or through a nested selection, `do` or `loop`, is one value, the selected source's. At a Target Result Type `ref/U` whose `U` has no borrow value's outer Semantics ([§10.2.2](10-overload-resolution-and-inference.md#1022-inference-and-adaptation-classes) item 2) it propagates `U` instead: every source is checked against `U` as at an expected `U` ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)), so a reference to a read Type is value-read ([§3.5.3](03-types-and-values.md#353-value-read)), a bare Non-Copy Place is not acquired by value (write `@move`), and a reference to a referent not of a read Type does not fit (`@follow@copy` copies a Copy referent); but no source is itself erased, as an erased value is not then borrowed ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)). At `objref/U` the position's Type only excludes candidates by their results in every source, as at the position itself ([§10.3](10-overload-resolution-and-inference.md#103-expected-results)); the value's Type is then the one that the same expression has without an expected Type, each source taken by bare acquisition ([§3.5](03-types-and-values.md#35-copy-and-move)), and it reaches each source as its expected Type ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)). At either, the value is moved into one owner temporary at the expression's position, borrowed once ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation); its lifetime, [§3.6](03-types-and-values.md#36-temporaries)). A selection, `do` or `loop` whose sources other than Never are all Places or borrow values is no such value: it fits `ref/U` or `objref/U` source by source.
4. Check every source. A call, anonymous function or empty literal that still lacks a Type needs an annotation.

Nested results propagate the same way, and a literal result is not fixed before outer constraints. A typed binding is never reinferred from later uses. Inference never searches combinations by rechecking bodies ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). Checking a source at each remaining candidate's expected Type ([§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)) is not such a search.

The **Expression Type** is the Target Result Type, or Never when every source (if any) is Never and Structural Completion has no normal candidate. Never does not excuse a mismatch or missing result, and Runtime Reachability never makes a Type Never. An anonymous function without a declared or expected result infers its return Type by these rules.

```kimi
let large: i64 = 10
let second = if ready => large else => 1   // i64; no early default to i32.
var x = 1
var y = 2
let r = if ready => x@ref else => y@ref   // r: ref/i32; its Origin covers both Loans
x = 3                                      // Error: the Loan of x is still live
use(r)
let a = loop => continue                   // Never
let b = loop
    continue
    exit 1                                 // i32: an unreachable source still counts.
```

```kimi
// keep<T>(value: T); item: i32; itemRef: ref/i32; fixed: [2 of i32].
let joined = if ready => [2 of item] else => [item, item]       // [2 of i32]: the fill fixes the kind at the place.
keep(if ready => [2 of item] else => [item, item])              // T = [2 of i32], as for joined.
let typed = if ready => [item, item] else => fixed              // [2 of i32]: fixed fixes it.
let grown = if ready => [item] else => [item, item]             // Array<i32>: nothing fixes the kind.
// let bad = if ready => [2 of item] else => [item, item, item] // Error: the place is [2 of i32]; one source has 3 elements.
let tuple = if ready => (itemRef, 1) else => (2, 3)             // (i32, i32): 2 beside itemRef takes its read Type; itemRef is value-read.
```

```kimi
struct Counter
    public var count: i32
    public init(count: i32) => self.count = count

// identity<T>(value: T) -> T; inspectWide(value: ref/i64); inspectPair(values: ref/[2 of i32]);
// inspectTable(table: ref/Dictionary<string, i32>); inspectCounter(counter: objref/Counter); wideRef: ref/i64;
// pair: [2 of i32]; pairRef: ref/[2 of i32]; table: Dictionary<string, i32>; tableRef: ref/Dictionary<string, i32>;
// first, second: obj/Counter.
inspectWide(if ready => identity(1) else => identity(2))                    // One i64 temporary at the argument: T = i64 in both sources.
inspectPair(if ready => [identity(1), 2] else => [2 of identity(3)])        // Each source is checked against [2 of i32], in either order.
inspectWide(if ready => wideRef else => identity(1))                        // One value: wideRef is value-read into the temporary.
inspectPair(if ready => pair else => pair)                                  // Places only: the selected source is borrowed.
inspectPair(if ready => pairRef@follow@copy else => [2 of identity(1)])     // One value: pairRef's referent is copied explicitly.
inspectCounter(if ready => Counter.init(1)@obj else => Counter.init(2)@obj) // One obj/Counter temporary, its object borrowed once.
inspectCounter(if ready => first else => second)                            // Places only: the selected source's object is borrowed.
// inspectPair(if ready => pairRef else => [2 of identity(1)])              // Error: [2 of i32] is not a read Type, so pairRef does not fit.
// inspectTable(if ready => table else => ["b": 2])                         // Error: table is not acquired by value; write table@move.
// inspectTable(if ready => tableRef else => ["b": 2])                      // Error: a Dictionary is not of a read Type, so tableRef does not fit.
// inspectCounter(if ready => Counter.init(1)@obj else => first)            // Error: first is not acquired by value.
// inspectCounter(if ready => Counter.init(1)@obj else => Counter.init(2)@rc) // Error: no common Type of obj/Counter and rc/Counter.
```

```kimi
func pick(ready: bool, large: i64) -> i64
    let both = if ready => (large, (return 1)) else => ((return 2), large)   // (i64, i64): formed part by part.
    return both.0   // Error: unreachable, and only the first arm places both.0 (14.10.3).
```

```kimi
func pickFill(ready: bool, large: i64) -> i64
    let fills = if ready => [2 of (large, (return 1))] else => [2 of ((return 2), large)]  // [2 of (i64, i64)].
    // let mixed = if ready => [2 of (large, (return 3))] else => [3 of ((return 4), large)]   // Error: two lengths.
    return fills[0].0   // Error: unreachable, and only the first arm places fills[0].0 (14.10.3).
```

### 14.9.3. Reachability

**Structural Completion** is conservative: no path is pruned by `bool` literals, condition values, constants, Pattern containment, Type contradictions or callee bodies, and divergence, Never calls, Abort and any other expression of Type Never, such as a read or an explicit acquisition of a Place of Type Never, supply no normal candidate.

| Construct | Paths |
| --- | --- |
| Sequence | evaluation order; continue only after normal completion |
| `if`, `require` | both true and false |
| `match` | every arm, both outcomes of each guard; no unmatched path |
| `and`, `or` | evaluating and skipping the right operand |
| `for`, `while` | an iteration and immediate completion |
| `loop` | only a self-targeted `exit` completes |
| Transfer | operand, then the target; nothing continues at the source |
| `defer`, local function | registered or declared, not run |

Structural Completion ignores cleanup. **Runtime Reachability** follows the same paths with the actual cleanup, which may block delivery, and checks that `require` failure bodies do not continue. `while true`, also with `(true)`, gets a warning that it keeps a static false path. Optimization never changes acceptance.

```kimi
func incomplete() -> i32
    if true => return 1          // Error: the false path supplies Unit.
var port: i32
while true
    port = tryBind()
    if port > 0 => exit
use(port)                        // Error: the false path need not initialize port.
let stopped: i32 = label work: do
    defer => loop => ()
    exit to work 1               // Type i32; the cleanup blocks delivery.
```

## 14.10. Named conditions and unreachable code

### 14.10.1. Named terms

A **named condition** joins terms with `and`, and at least one of them is **named**: `E as x` or `E as x: T` (grammar: `Condition`, [§F.10.2](appendices/F-syntax-summary.md#f102-control-constructs)). Every other term is a `bool` expression. A named term is no expression and has no value: it never stands under `or`, `not` or parentheses, in a match guard, in a test verification or in another expression.

| Named term | Holds when | `x` |
| --- | --- | --- |
| `E as x` | `E` is `Some` | The payload, as the arm `.Some(let x)` of `match E` binds it ([§14.8.1](#1481-patterns), [§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)) |
| `E as x: T` | The checked cast of `E` to `T` succeeds ([§13.6.5](13-operators-and-assignment.md#1365-checked-casts-and-target-completion)) | The object, at the Type `T` |

In `E as x`, `E` is an `Option`, also behind safe value references; a `Result` is an error (use `match` or `try`), and so is a `Never` expression, which gives `x` no Type.

`x` is a `let` local. It is visible in the later terms and in the Body; after a `require`, in the following items of the enclosing block, whose Names it joins ([§9.3](09-names-signatures-and-access.md#93-local-scopes-and-contextual-names)). Its own `E`, an `else` and a failure body see the outer scope. The names of one condition are distinct, and the Body cannot redeclare them, though a nested block may shadow them.

```kimi
if find(id) as user and user.active => greet(user)   // find: (i32) -> Option<ref/User>
if pet as pet: objref/Dog => pet.bark()              // Valid: the inner pet shadows the outer one.
let age = if find(id) as user => user.age else => 0
// if pet as dog => dog.bark()                       // Error: pet: objref/Animal is no Option.
// if find(id) as user or ready => ()                // Error: a named term joins with `and` only.
// if (find(id) as user) => ()                       // Error: a named term is no expression.
// if not ready as user => ()                        // Error: `not ready` is a bool, no Option.
```

### 14.10.2. Evaluation, transfer and cleanup

Terms are evaluated left to right, each `E` once; the first term that does not hold ends the condition as false.

In `P@move as x` and `P@move as x: T`, where `P` is a Place, the term tests `P` in place and transfers it only when the term holds; otherwise `P` is unchanged. A later term that fails returns nothing, so `P` may be Moved where the condition is false.

When the condition ends, its temporaries are destroyed ([§14.2.3](#1423-conditions)), so a name cannot keep a borrow from one past the condition. When it is false, the names already bound are destroyed next, in reverse order, before the `else` or the failure body. A transfer out of a term cleans up in the same order. When the condition is true, the names live until the exit of the Body or, after a `require`, of the enclosing block. Each test of a `while` binds new names.

```kimi
func keep(pet: obj/Animal, kennel: uniq/Array<obj/Dog>)
    if pet@move as dog: obj/Dog
        kennel.append(dog@move)
    else => pet.rest()                               // Valid: pet still owns the object.
if queue.lock().pop() as job => run(job@move)        // Valid: the lock is released before run.
if registry.lock().find(id) as user => greet(user)   // Error: user borrows from the released lock.
if pet@move as dog: obj/Dog and dog.legs > 2 => ()
else => pet.rest()                                   // Error: pet may be Moved.
```

### 14.10.3. Unreachable code

An item that no Runtime Reachability path reaches is still checked, in the state of its **assumed paths**: paths of reached code ([§14.9.3](#1493-reachability)), cleanup included, on which Never forms are also taken to complete. A transfer, `$abort` and a call whose result Type is Never continue after their operands are evaluated and before any cleanup, at their own lexical scope; any other expression of Type Never continues after it is evaluated, its explicit acquisition taking effect (`x@move` Moves `x`); a `loop` without a self-targeted `exit` continues with its iteration-entry state. Such a form still has no value, so its assumed completion initializes nothing it is placed into: after `let y: i32 = fail()`, `y` is uninitialized. A selection, `do` or `loop` that is not of Type Never is completed only by its result sources ([§14.9.1](#1491-result-sources)) that are not of Type Never either. An item uses its incoming paths with the fewest assumed completions, joined as real paths are, so real ones alone where it has any; a selection, `do` or `loop` completed by a Never form inside it adds none. Loans that only a comparison abandoned by a control transfer ([§14.5](#145-control-transfers)) needed end before that transfer's assumed continuation. All checks apply in this state: reading an uninitialized or Moved value, a second Move and a Loan conflict are errors. Assumed paths add no implicit result, no normal completion and no Runtime Reachability edge; explicit result sources in unreachable code still count ([§14.9.1](#1491-result-sources)).

```kimi
func scoreInBranch(animal: objref/Animal) -> i32
    if animal as dog: objref/Dog
        return 0
        return dog.score()   // Valid: unreachable, but dog is bound here.
    return 0
func scoreAfterReturn(animal: objref/Animal) -> i32
    return 0
    require animal as dog: objref/Dog else => return 1
    return dog.score()       // Valid: bound in the unreachable region.

func title(label: string, numbers: Array<i32>) -> string
    $abort("not written yet")
    for n in numbers => return join(label@move, n)
    return label@move   // Valid: behind one Never form alone, checked as where it is reached.

var p: i32
label w: do
    defer => loop => ()
    exit to w          // Delivery is blocked by the cleanup.
use(p)                 // Error: p is uninitialized on the assumed path.

consume(x@move)
fail()                 // fail: () -> Never
consume(x@move)        // Error: x was Moved.
let y: i32 = fail()
use(y)                 // Error: y is uninitialized; fail() places no value.
if fail() as dog: objref/Dog => dog.bark() // Error: dog is uninitialized, as y is.

func pass(x: Never, y: Never) => ()
func absurd(x: Never)
    pass(x@move, x)    // Error: x was Moved; the read of x is checked on the assumed path.
```

```kimi
// fail: () -> Never; pick: (string, string) -> string; poke: (uniq/string) -> string
func compareAbandoned() -> i32
    var s = "s"
    _ = s == pick((return 1), poke(s@uniq))   // Valid: return abandons the comparison, so its Loan on s ends first.
    // _ = s == pick(fail(), poke(s@uniq))
    // Error: fail() is a Never call, not a control transfer, so the comparison's Loan on s stays live.
    return 0
```

## 14.11. `require`

`require Condition else Body` evaluates its condition once ([§14.2.3](#1423-conditions)), continues when it is true and runs its failure body when it is false. The `else` is on the condition's last line or the next line, aligned with `require`. `require` has no result, label, target or barrier; it is not an `if`.

The failure body is always assumed entered, and a `false` condition keeps the static true path. No path through the failure body, including cleanup, may continue normally after the statement. Outward transfers, Never calls, divergence and Abort satisfy this; nothing is inserted implicitly.

```kimi
let answer = if enabled
    require ready else => yield 0       // Targets the outer if.
    yield compute()
else => 0
defer
    require needsCleanup else => exit   // Ends this deferred body.
    cleanup()
require true else => logFailure()        // Error: normal continuation.
require ready else => while true => ()   // Error: the static false path completes.
require ready else => loop => ()         // Valid.
```
