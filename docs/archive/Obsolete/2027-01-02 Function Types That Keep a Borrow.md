# Function Types That Keep a Borrow (借用つき型消去)

Date: 2027-01-02. Scope: whether a common Function Type such as `() -> i32` may hold a closure that keeps a borrow which is not `static`; a study, no implementation. Baseline: dev c68d6690d (W-799).

Status: 完了 (closed without integration, 2027-01-02; set aside by the owner). The owner's words: 「言語的に複雑になって、あまり筋が良い案じゃないね。」 and 「「借用つき型消去」は見送りにしましょう。」 Nothing was taken into SPEC, IMPL or the compiler.

**[run]**: built and run, or checked, on the baseline or on W-798. **[read]**: read in SPEC or the source alone.

## 1. The question

```kimi
func capture(x: ref/i32) -> () -> i32
    return func [x] () => x@follow      // Error today [run]
```

The closure keeps the borrow `x`. Its own concrete Type says so, but `() -> i32` does not: it says only what goes in and what comes out. When a closure becomes a value of a common Function Type (erasure, [SPEC 7.7.4](../../spec/07-functions-and-callable-values.md#774-function-references-and-erasure)), its environment must therefore be `Owned`: what it captures may contain no Origin but `static` (one that only the call signature of a captured function names does not count). Without that rule a caller of `make` would read storage that has ended, and nothing in the Type of `make` would show it (an Error today [run]):

```kimi
func make() -> Array<(i32) -> bool>
    let limits = Limits.init(1, 10)
    let l = limits@ref
    var checks: Array<(i32) -> bool> = []
    checks.append(func [l] (v: i32) => v >= l.low)
    return checks@move                  // limits ends here; the function in the list still borrows it
```

The rule refuses safe programs too: a list that ends before what its functions borrow.

## 2. The proposal that was studied

A common Function Type gets one Origin for its environment.

- **Written** in braces behind the Type, as in `Slice<T>{x}`: `(() -> i32){x}`. Today `OriginBracesTarget_Kd` [run].
- **Erasure** asks that every Origin in OwnedOrigins of the captures outlives that Origin, instead of `static`.
- **Left out**, it is inferred in a local, follows in a result the result default ([SPEC 15.4.3](../../spec/15-ownership-and-lifetime-analysis.md#1543-result-defaults)) as 戻り値Originの入れ子推論, a proposal of the same day that this one needs first, would extend it, and is `static` in a Field, a parameter and static storage, as today.
- The Type is covariant in it; `OwnedOrigins` contains it; Loans, liveness and destruction judge it as an Origin slot of a struct.
- At run time nothing changes: the value owns its environment already.

It looked sound, since the Type would show the dependency [read]. No trial was built, and no search for programs that read ended storage was made.

## 3. Where it would help, and what does the work today

It helps only where all three hold: functions of different code share one place (a list, a variable chosen at run time, a Field without a generic parameter, a result); they keep a borrow that is not `static`; and they only read.

| Wanted (refused today [run]) | Today, each [run] with the right result |
| --- | --- |
| A list of checks over one borrowed setting | The setting as an argument (below); its small values copied first; `rc` shared by clones |
| A function that gives back a test over a borrowed setting | A struct with an Origin slot and a method |
| One of two functions, chosen at run time | One closure with the choice inside |
| A function kept in a Field | `struct Filter<F is Callable<(i32) -> bool>>` |
| A function handed on once | `F is Callable<..>`, which keeps the concrete Type and so its borrows |

```kimi
// The shortest way for a list: the functions keep nothing, and their inputs take the Types of the list.
let checks: Array<(ref/Limits, i32) -> bool> = [func (l, v) => v >= l.low, func (l, v) => v <= l.high]
```

**What it would not give.** A handler that changes what it borrowed stays refused: a common Function Type is called with Shared access alone, so a closure whose call is Exclusive does not fit it, whatever it captures [run]. That is another feature, deferred in [Appendix D](../../spec/appendices/D-deferred-features.md) ("Borrowed, Exclusive and Consuming erased callable Types"). Today the state goes in as an argument: `(uniq/i32, i32) -> ()` [run].

**Signs of need.** None in the library, the examples and the milestones, and none in the report of five newcomers of the same day. 715 stored programs are refused for the environment; they are tests and studies of the compiler.

## 4. The cost

- A second meaning for every function Type: each one that a signature, a Field or an error shows has an Origin, written or left out. This is what the owner weighed.
- The Type's representation, identity and fits, erasure, `OwnedOrigins`, Loans and destruction: the rules that keep memory safe [read].
- By a scan of the text, which sees named functions alone, about 316 stored programs that the compiler accepts get another contract for a returned function, and about 203 have to write the Origin. These are estimates; no compiler was changed.
- DECISIONS Q130 (the owner's O-1386: a Function value keeps nothing of what it is given) gives as its reason that the environment is `Owned`. The reason would fall, and the decision would have to be proven anew.

## 5. What else was looked at

- **A capture entry with a value of its own**, `func [low = limits.low] (v: i32) => v >= low`, as `let low = limits.low` would: no new Type and no new rule of Loans, one line less for each value. Deferred in Appendix D ("capture aliases, initializers and parts"); not decided, a proposal of its own.
- **Capturing `limits.low` alone where no list is written:** rejected in the study. It would turn a live view into a snapshot in programs of today without a word.
- **Objects behind a Contract** (`obj/Shape` over a payload with borrows): the same question for objects, deferred in Appendix D. Not studied.

## 6. When to take it up again

When everyday programs meet the case of section 3 and none of its ways serves them. The study begins then with a trial, the programs that must stay refused (section 1) and Q130. Programs, scans and the owner's words: `artifacts/units/k-owner/lifetime/` (`erasure/`, `answers.md`), on the owner's machine alone.
