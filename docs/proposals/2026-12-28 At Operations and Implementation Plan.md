# At Operations and Implementation Plan

Specification change and implementation plan — 2026-12-28. Baseline: dev after W-702 (`1f61477ec3`).
Independent review: accepted 2026-12-28 after two rounds by one reader who took no part in the design
(`artifacts/units/k-owner/intrinsics/rv/review.md`); every finding is taken in.

## 1. Authority, scope and start gate

- **Decision.** On 2026-12-28 the owner decided that the group `Kimi.Intrinsics` goes and that its operations take the
  `@` form, and ordered this design with its work plan. The owner also agreed that cyclic construction becomes a function
  of `Weak`. The other rules of §2 are derived; §9 lists both kinds. For the changes stated here this plan takes
  precedence over [SPEC](../SPEC.md); all other rules stand. This text changes no specification, source or test and
  claims no support.
- **Scope.** The twelve functions of `Kimi.Intrinsics`, their places in SPEC, the Library, the compiler, the tests and the
  documents. PLAN G2609 (`replace` goes and the updates are judged by their signatures; the owner's O-978 (A)) becomes the
  first unit.
- **Out of scope.** The groups `Raw`, `Async`, `Console`, `Text` and `Time` stay (§2.6). Weak references stay unsupported
  until PLAN P41; this plan only fixes how they are written.
- **Start gate.** After the running simplification of SPEC (Q-1701 to Q-1707, Q-1713, Q-1714) and the three plans of
  [docs/implementing](../implementing/README.md), when the owner moves this plan there.

**In one sentence:** what is done to one object handle or one Place is written on it with `@`, and `Kimi.Intrinsics` is
gone.

## 2. Language design

### 2.1. Forms

`h` is a counted handle (`rc` or `arc`), `w` a `Weak`, `P` a Place that stores a `T`.

| Today | New form | Result | State today |
| --- | --- | --- | --- |
| `makeObj(v)`, `makeRc(v)`, `makeArc(v)` | `v@obj`, `v@rc`, `v@arc` | the new object's handle | the forms exist; the functions duplicate them |
| `clone(h@ref)`, `clone(w)` | `h@clone`, `w@clone` | one more handle to the same object | strong: built; `Weak`: P41 |
| `downgrade(h@ref)` | `h@downgrade` | `Weak<s/T>` | P41 |
| `upgrade(w)` | `w@upgrade` | `Option<s/T>` | P41 |
| `replace(P@uniq, with: v)` | `P = v` | `()` | the form exists |
| `exchange(P@uniq, with: v)` | `P@exchange(v)` | the old value | built as a function |
| `swap(a@uniq, b@uniq)` | `a@swap(b@uniq)` | `()` | built as a function |
| `makeRcCyclic(build)`, `makeArcCyclic(build)` | `Weak<rc/T>.cyclic(build)`, `Weak<arc/T>.cyclic(build)` | the strong handle | P41 |

```kimi
// Today
let old = Kimi.Intrinsics.exchange(items[1]@uniq, with: Resource.init(4))
let copy = Kimi.Intrinsics.clone(shared@ref)
Kimi.Intrinsics.swap(self.front@uniq, self.back@uniq)

// New
let old = items[1]@exchange(Resource.init(4))
let copy = shared@clone
self.front@swap(self.back@uniq)
```

### 2.2. Rules

1. **Syntax.** `clone`, `downgrade`, `upgrade`, `exchange` and `swap` are keywords directly after `@`, as `move`, `copy`
   and `follow` are, and ordinary Names elsewhere. `exchange` and `swap` take exactly one Expression in parentheses,
   without a label. The five forms bind as `@move` does (level 3 of F.9.2), and a postfix chain may follow them:
   `cell@exchange(Leaf.init(2)).n`.
2. **Handle operations.** The operand of `@clone` and `@downgrade` is a strong `rc/T` or `arc/T`, or a pair `s/T` with
   `s is rc or arc`; that of `@clone` and `@upgrade` is a `Weak<s/T>`. Outer `ref` and `uniq` layers of the operand are
   followed to the handle, so `node@clone` works in `for node in nodes`; a layer of a pair is not followed: write `@follow`.
   The handle is lent shared for the operation alone; it stays Initialized, and the result keeps no Loan on its slot. A
   Temporary Value is materialized, as for `@ref`.
3. **`P@exchange(v)`** puts `v` into `P` and returns the old value.
   - `P` is a Place expression, as the target of `=` is. A Temporary Value, also in parentheses, is an error, and so is a
     Property access whose `get` or `set` is not standard.
   - `P@uniq` must be valid, and `P` must be the complete, fully Initialized storage of a `T`.
   - `P` is the Place that is written: for `r: uniq/T`, `r@exchange(v)` changes the reference in `r`, and
     `r@follow@exchange(v)` the value it points to.
   - `P` is located and reserved first; then `v` is evaluated with the expected Type `T` and fitted as an argument; then
     the values change places. `=` evaluates its value first.
4. **`P@swap(q)`** exchanges the values of `P` and of the Place that `q` points to. `P` is as in rule 3. `q` is an
   ordinary argument of Type `uniq/T`: `b@uniq`, or a borrow value, which is Reborrowed without a spelling. The two Places
   must be proven disjoint.
5. **Loans.** For Loans, both updates are checked as calls of functions with these signatures; no rule knows them by name:
   `func <T>(target: uniq/T, value: T) -> T` and `func <T>(first: uniq/T, second: uniq/T) -> ()`.
6. **Effects.** None of the five forms runs user code or a destruction. `@downgrade` may allocate; a failed allocation Aborts,
   and so does a count at its maximum. The forms themselves fail in no other way; evaluating the operand or the argument may.
7. **`Weak<s/T>.cyclic(build)`** is a function of the struct, for the `s` that its Type names:
   `func cyclic<F>(build: F) -> s/T` with `T is ObjectPayload`, `T is Owned` and
   `F is Callable<owner, (Weak<s/T>) -> T>`. It returns the strong handle. Its steps are those of today's factories.
8. **What goes.** The group `Kimi.Intrinsics` and all its functions. No `@` form is a function value; a Closure that
   writes the form takes its place.

### 2.3. Examples

```kimi
struct Slot
    var held: Resource?
    var done: bool

    public func take(self: uniq/Self) -> Resource? => self.held@exchange(.None)
    public func first(self: uniq/Self) -> bool => not (self.done@exchange(true))   // Parentheses: rule 3.

func share(nodes: ref/Array<rc/Node>) -> Array<rc/Node>
    var out: Array<rc/Node> = []
    for node in nodes => out.append(node@clone)      // node: ref/(rc/Node)
    return out@move

func flip<T>(a: uniq/T, b: uniq/T) -> () => a@follow@swap(b)

let build = func [] (own: Weak<rc/Tree>) -> Tree => Tree.init(own@move)
let tree = Weak<rc/Tree>.cyclic(build)               // rc/Tree
let parent = tree@downgrade                          // Weak<rc/Tree>
match parent@upgrade
    .Some(let strong) => visit(strong@objref)
    .None => ()
```

### 2.4. Errors that the rules make

| Written | Read as | Verdict and repair |
| --- | --- | --- |
| `not done@exchange(true)` | `(not done)@exchange(true)` | Error: a Temporary Value is no Place. Write `not (done@exchange(true))`. |
| `r@exchange(v)`, `r: uniq/T`, `v: T` | an update of the slot `r` | Error: `v` is no `uniq/T`. Write `r@follow@exchange(v)`. |
| `a@swap(b)`, `b` an owned Place | a bare argument at `uniq/T` | Error, as at any `uniq` parameter. Write `b@uniq`. |
| `x@exchange(x@move)` | a transfer out of reserved storage | Error. The form has no use: the value is in `x` already. |
| `self.n@exchange(self.bump())`, `bump` with a `uniq/Self` receiver | an exclusive call during the reservation | Error. Bind the value first. |
| `boxes@clone`, an `Array` or another value that is no counted handle | — | Error: `@clone` adds a handle; it copies no value. |
| `func [h@clone] () => ..` | — | Error, as today: a Capture is `@move`, `@ref` or `@uniq`. Bind the clone first. |

Without the Place condition the first line would be accepted and change nothing: the call that it stands for,
`exchange((not done)@uniq, with: true)`, is accepted by dev, returns `not done` and leaves `done` as it was.

### 2.5. What falls, with its way out

All uses of the group are rewritten (§6). Beyond the spelling, these programs that dev accepts lose something:

| Program | Way out |
| --- | --- |
| Inference of the payload from the expected Type: `let a: obj/i64 = makeObj(1)`; `let a: obj/Option<i32> = makeObj(.None)` | `1@i64@obj`; `Option<i32>.None@obj` |
| A collection literal: `let a: rc/Array<i64> = makeRc([1, 2])` | name it: `let items: Array<i64> = [1, 2]`, then `items@move@rc` |
| Erasure of a Closure: `makeRc<(i32) -> i32>(func ..)` | name it at the Function Type, then `f@move@rc` |
| A function as a value: `apply(makeObj<Leaf>)` | `func [] (x: Leaf) => x@move@obj` |
| A Type named by one of the five words, after a bare `@`: `x@clone` | `x@(clone)` |
| A pair binder with such a name: `x@clone`, `x@clone/U` | rename the binder |
| `T` inferred from the builder: `makeRcCyclic(build)` | `T` is written once, in `Weak<rc/T>`; the builder's parameter then needs no Type |
| A Closure literal as the value: `makeRc(func [] () => x)` | `(func [] () => x)@rc`, with the parentheses |
| Named arguments in another order: `exchange(with: f(), target: P@uniq)` | `let v = f()`, then `P@exchange(v@move)` |
| `replace(P@uniq, with: v)` where both parts have an effect, or where `v` changes what locating `P` reads (`*p`, `items[i]`) | `P = v` evaluates `v` first and locates `P` after it; bind what must come first |

The first four and the Closure literal have been checked on dev in both spellings. Milestone 41 infers `T` from the builder,
and Milestone 17 replaces an element, where the order changes nothing that it prints; no other Library source, Milestone or
example uses any of these.

Every old spelling of the group is an error, because its name is gone. Rewritten without care, the last three rows alone can
change what a program does without an error: the Closure because the `@rc` then belongs to its body, the other two by the order
of evaluation. §6 has their uses done by hand.

### 2.6. When something is an `@` operation

`@` is for a safe, built-in step on the one Place, reference or handle that it stands on, which runs no user code. A
method is for what a Type's own value offers. A function is for a callback, an effect outside the program or an unsafe
contract. `$` is for operations of which the call site itself is a part. So `Raw` (unsafe contracts), `Async` and
`Weak.cyclic` (callbacks) and `Console` (an outside effect) stay functions.

`@exchange` and `@swap` are the only operations with an argument. Both change the Place that they stand on; `@swap` also
writes the Place of its argument, which is why that argument shows its `@uniq`.

### 2.7. Principles

- **One Concept, One Canonical Form.** Creation has one spelling instead of two, and so has replacement. Everything done
  to a handle or to the value of a Place uses one notation: `@move`, `@copy`, `@obj`, `@clone`, `@exchange`.
- **Local Reasoning.** The forms name built-in operations; no lookup, overload or alias takes part.
- **Explicit Semantics.** One more reference, the end of one, and an exchange are written where they happen. No count and
  no value changes without a word for it.

### 2.8. Rejected forms

- **`swap` as a function `Kimi.swap(a@uniq, b@uniq)`.** It treats both operands alike, but it would be the only function
  at the root of `Kimi`, and the owner wants one notation.
- **Methods `w.upgrade()` and `Weak.init(h@ref)`.** Possible, for a `Weak` shows no payload member. It would split the
  operations on handles between two notations; a strong handle cannot have methods, because `.` reaches its payload.
- **`@weak` and `@strong`.** After `@`, a noun names the result's Semantics or Type. There is no `weak/T`, and `@strong`
  would return an `Option`.
- **`@replace(v)`.** `P = v` is that operation. They differed in evaluation order alone.
- **`@exchange` at the level of `@follow`.** `not done@exchange(true)` would then work, but `*p@exchange(null)` in an unsafe
  context, with `p: raw/raw/T`, would silently change `p` instead of `*p`.
- **`@clone` on the handle slot alone** (`node@follow@clone`). A reference has no clone, so nothing is ambiguous, and borrowed
  handles are the usual operand.
- **An expected Type for `@obj`.** The input of an object target is fixed first (13.6.2). An exception for literals would
  make one `@` different from all others.

## 3. Specification revision

The text below replaces the sections named. It is written against the baseline; the simplification's own changes are merged
first.

### 3.1. §13.5 to §13.5.7

**§13.5, first paragraph:**

> `@` is a built-in operation. It cannot be overloaded, searches no conversion chains and applies to its direct operand;
> `@exchange` and `@swap` also take one argument. It calls no user code itself, although evaluating the operand or the
> argument may. Only object creation ([§13.6.2]) and `@downgrade` ([§13.6.3]) may allocate; no form boxes, duplicates ownership
> or increments a count implicitly. Origin restriction fits the result ([§3.8]) and never substitutes another operation.

**§13.5.1, two rows after `E@follow`:**

> | `E@clone`, `E@downgrade`, `E@upgrade` | Operations on counted handles ([§13.6.2], [§13.6.3]) |
> | `P@exchange(v)`, `P@swap(q)` | Whole-value updates ([§15.7]) |

In the same section, "`x@(copy)` is no operation" becomes "`x@(copy)` and `x@(clone)` are no operations", and **Bare target
names** begins: "In `E@X`, the operation names of [§F.9.4] and the built-in Semantics names are recognized first".

**§13.5.2:** "borrow, `@follow`, `@copy`, `@move` and object targets take the reference itself" becomes "borrow, `@follow`,
`@copy`, `@move`, `@exchange`, `@swap` and object targets take the reference itself; `@clone`, `@downgrade` and `@upgrade`
follow its `ref` and `uniq` layers to the handle ([§13.6.2])".

**§13.5.3, Copy:** "`move`, `copy` and `follow` take no Type, `?` or Origin braces" names the five words too.

**§13.5.7, one row:** "Strong or weak count at its maximum; failed allocation of `@downgrade` | Abort".

### 3.2. §13.6.2 and §13.6.3

The paragraph on the functions of `Kimi.Intrinsics` and its table go, and so do the sentences on strong clone in **Creation**,
which gains: "A new `rc` or `arc` object has the strong count one; `arc` counts atomically." Its sentence that moving or
borrowing an object never changes a count stays. In place of what goes:

> **Handle operations.** `h@clone` takes a strong handle, `rc/T`, `arc/T` or a pair `s/T` with `s is rc or arc`, and returns
> one more strong reference to the same object, with its View and mode. The operand's outer `ref` and `uniq` layers are
> followed to the handle, which is borrowed shared for the operation alone; a Temporary Value is materialized
> ([§3.6]). The handle stays Initialized, and the result keeps its dependencies but no Loan on its slot, so the source may be
> Moved or replaced afterwards. It allocates nothing. Any other operand, `obj/T` included, is an error: `@clone` duplicates a
> handle, never a value.

The rows of §13.6.3's table become `h@downgrade` (`s/T → Weak<s/T>`), `w@upgrade` (`Weak<s/T> → Option<s/T>`) and `w@clone`
(`Weak<s/T> → Weak<s/T>`), with the operand rule above; its first sentence begins "Each operation requires". The sentence on
the two `clone` overloads goes. "`downgrade` accepts only a strong handle and may allocate" stays, in the new spelling.

**Cyclic construction** names `Weak<s/T>.cyclic(build)` with rule 7's signature; its four steps stay.

### 3.3. §15.7 Whole-value updates

Its head, table and first list become the text below. §15.7.1 and §15.7.2 keep their headings and take its last two paragraphs.

> `P = v` ([§13.7.1]), `P@exchange(v)` and `P@swap(q)` update the whole value of a Place. They need no `Sealed`, `Copy` or
> `Owned`.
>
> | Operation | Old contents | New contents | Result |
> | --- | --- | --- | --- |
> | `P = v` | Destroyed in place | Installed after destruction completes | Unit |
> | `P@exchange(v)` | Transferred | The acquired value | The old value |
> | `P@swap(q)` | Both transferred | Exchanged | Unit |
>
> `P@exchange(v)` and `P@swap(q)` are invocations whose first argument is `P@uniq`. They are checked as calls of functions
> with these signatures ([§15.6.4]), which no Name reaches:
>
>     func exchange<T>(target: uniq/T, value: T) -> T
>     func swap<T>(first: uniq/T, second: uniq/T) -> ()
>
> - `P` is a Place expression, as an assignment target is ([§13.7.1]). A Temporary Value, also parenthesized, and a Property
>   access whose `get` or `set` is custom, computed or required are errors. `P@uniq` must be valid, so a raw Place needs an
>   unsafe context, and the Place of an owning raw layer ([§5.7]) is an error.
> - `P` is fully Initialized and the complete storage of a `T`: ordinary owner storage may contain an open Core, while object
>   payload storage needs the complete-target proof of [§13.5.5]; a base subobject or an open object View never qualifies.
> - `T` is the Type of `P`. `v` has the expected Type `T`, and `v` and `q` are fitted as ordinary arguments ([§10.2]).
> - Neither repairs Uninitialized or partially Moved storage, nor Moves out through a borrow. Exchanging a whole value with
>   `let` Fields permits no write to those Fields.
>
> **Evaluation.** `P` is located and reserved, then the argument is evaluated and fitted ([§15.6.7]), then the values are
> transferred. An argument that does not complete leaves `P` unchanged. Neither operation runs user code, a destruction, a
> constructor, a setter or an Aborting operation.
>
> **Disjoint targets.** The two Places of `@swap` must be proven disjoint ([§15.6.2]); live exclusive inputs
> `a: uniq/T, b: uniq/T` qualify, runtime comparisons do not.

§15.7.3 keeps its number, heading and rules, without `replace`; four other sections point to it.

### 3.4. Appendix F

- **F.3.2:** the row of `move` names the five words. `exchange` and `swap` are keywords there with or without a following `(`.
- **F.9.2:** level 3 stays "`@` operations other than `@follow`"; one row in the table of groupings:
  `not x@exchange(v)` is `(not x)@exchange(v)`.
- **F.9.4:**

```ebnf
ClosedTarget     := "move" | "copy" | "clone" | "downgrade" | "upgrade" | BuiltinSemantics   // not followed by "/" or OriginBraces
                  | ("exchange" | "swap") "(" Expression ")"
                  | (Semantics OriginBraces? "/")* DelimitedTarget
```

Its prose: "`move`, `copy`, `follow` and the five words `clone`, `downgrade`, `upgrade`, `exchange` and `swap` are never names
there"; "a `/` after `move`, `copy`, `clone`, `downgrade` or `upgrade` is a syntax error, and after `follow` or the `)` of
`@exchange` and `@swap` it is division". A grouped target always names a Type, so `x@(clone)` is an adaptation to a Type
`clone`.

### 3.5. Single sentences and examples

| Section | Change |
| --- | --- |
| 1, table of symbols | "`@`: an adaptation, or an operation such as `@move`, `@clone` or `@exchange`" |
| 3.2.2 | "duplicated with `@clone`"; "A Weak has no instance member"; the example |
| 3.5.1 | "a target that the operation destroys in place (`=`)" |
| 3.5.2 | "Duplicating an `rc`, `arc` or Weak uses `@clone`" |
| 4.7.4 | "`@swap` needs static non-overlap" |
| 4.8.5 | `pair.0@follow@swap(pair.1)` |
| 5.7 | the exclusive borrow of an owning raw layer "(also by `@exchange` or `@swap`)"; two examples |
| 6.3.4, 15.6.7 | the examples with `replace` become `=`; one example of a reservation uses `@exchange` |
| 8.7.3, 8.11.2, 15.2.4 | three uses of `makeObj` and `makeRc` in examples |
| 10.2 | "The first row never borrows it implicitly; write `handle@ref`." |
| 12.2 | "Type arguments, length arguments and adaptation targets, except the argument of `@exchange` and `@swap`, are not evaluated at run time." |
| 12.7.1 | `=` and `@exchange` are a Replacement, `@swap` an Exchange |
| 15.1.3, 16.3.1 | "use `@exchange` or `@swap`"; the examples |
| 15.5 | "as `@exchange` hands it out"; the example `shift` becomes `to@follow = from@follow@exchange(.None)` |
| 16.4 | "by `=` is an error"; "`@upgrade` of a Weak"; the example |
| 15.6, 15.6.2, 15.6.3, 15.6.6, 15.7.3 | the sentences on `replace` name `=` alone; the examples |
| 15.7.1 | the example block, in the new forms; its line on `replace` becomes `p = p + 1` |
| 15.6.7 | `P` of `@exchange` and `@swap` is one of the implicit forms that start a reservation |
| 22.1 | the row of `Intrinsics` goes; `Weak` names `cyclic`; the paragraph on Placement takes its example from `Time` |
| 22.5.2 | the Abort codes for a count and for a failed allocation name the forms |
| Appendix D | the links |

IMPL has no rule on the group. LIBRARY, STYLE and the other documents: §8.

## 4. Library and programs

- **`Intrinsics.kimi` becomes `Operations.kimi`** with an `internal group Operations`: `exchange` (without its label), `swap`,
  `makeObj`, `makeRc`, `makeArc`, `clone`, `cloneWeak`, `downgrade` and `upgrade`. The compiler binds the `@` words to them by their
  `#Lang` names, as it binds `@obj` to `makeObj` today; `downgrade`, `upgrade` and `cloneWeak` get such a name. The
  two clones have different names because a pin carries every overload of its name. The bodies do not change.
- **`Weak`** declares `cyclic`, `#Unsupported` until P41. `makeRcCyclic` and `makeArcCyclic` go.
- **`Array.swapAt`** (internal) writes `data[first]@swap(data[second]@uniq)`.
- **Milestones** 14, 17, 29, 39, 40, 41, 43 and 44 and the example `WholeValueReplacement` change their spelling. No expected
  output changes.

## 5. Implementation design

### 5.1. Owners

| Fact | Owner |
| --- | --- |
| The words, whether one takes an argument, its Library function, and its borrow (`ref` or `uniq`) | one classification of the words after `@`; today four places test them, each with its own copy |
| The syntax | `Parser.Expressions.cs`, where `@` is parsed |
| Whether an operand is a Place expression | `IsBarePlace`, the Place half of the check of `=`; the rest is what `P@uniq` checks |
| Everything after the callee | the ordinary call |

### 5.2. Lowering

The parser builds an invocation. `P@exchange(v)` gets the word as its callee and two arguments, the adaptation of `P` by the
word and `v`; `h@clone` gets the first argument alone.

- **The operand.** Binding reads the adaptation as `P@uniq`; for a handle operation as `@ref` over one `@follow` for each outer
  `ref` or `uniq` layer. These steps have no written node: Binding forms them below the borrow, and AT2's design names their owner.
- **The function.** Binding pins the invocation to the Library's function (`CallTarget`, `Unrestricted`), as `@obj` is pinned to its
  factory: the target is fixed by identity, and no access is judged. For `@clone` the followed operand already says which of the two
  functions it is, `clone` or `cloneWeak`. The choice reads the operand's Type after the Type identities of the scope; an operand
  that is neither gets the record of §5.3 and no pin. The contract of `InvocationKoto`, that a pinned call has no
  written callee, changes with it.
- **The rest is the ordinary call:** inference, fit, reservation, Loans, MIR and code are those of today's call. Nothing in MIR, the
  borrow analysis or code generation knows the forms.

**Rejected.** (a) The way of `@obj`, a hidden call pinned behind an adaptation node: it has no child for the argument.
(b) A node and a MIR operation of its own: 52 places in 20 files read an adaptation's kind, and the fit, the reservation and
the Loans would be written twice.

### 5.3. Diagnostics

- An operand that is no Place expression gets the record that `=` gives for such a target. Its Advice is the grouping
  `not (x@exchange(v))` where the operand is a prefix operation over a Place.
- A missing or a second argument, a label, and `/` or braces after a word are syntax records at the word.
- A handle operation on an operand that is no counted handle gets one record at the operand. The record is chosen in unit
  AT2 from those that exist.
- The help text of `ExclusivePathTake_Kd` ("exchange or replace the value with Kimi.Intrinsics") names `@exchange` and `=`.
- Hover explains each word, as it explains `@move`.

### 5.4. Size and speed

Read from the code, without a prototype (`artifacts/units/k-owner/intrinsics/cost.md`):

| Part | Lines |
| --- | --- |
| Words, parser, callee, Binding, hover: shared by the five forms | +110 |
| The forms themselves | +40 |
| `replace` with its rule "destroys its target in place" | −65 |
| Rules that know `exchange` and `swap` by identity | −30 |
| **Together** | **about +55** |

So the gain is not a smaller compiler: it is one notation and one spelling for each operation. The factories stay, internal,
because `@obj`, `@rc` and `@arc` call them. Generated code does not change. Compile time should not change either; it is
measured, not assumed.

## 6. Units

| Unit | Content | Kind | Area | Lands |
| --- | --- | --- | --- | --- |
| **AT1** | `replace` goes (PLAN G2609): its uses become `P = v`; `exchange` and `swap`, still functions, are judged by their signatures; the rule for destruction in place goes. SPEC: every sentence and example on `replace` (3.5.1, 5.7, 6.3.4, 12.7.1, 15.6, 15.6.2, 15.6.3, 15.6.6, 15.6.7, 15.7, 15.7.3, 16.4, 22.1). With it `WholeValueReplacement`, Milestone 17, `spec-cases.json` and LIBRARY 5.1. | Major | Back | alone |
| **AT2** | First commit: the four readers of the words after `@` get one classification, behavior unchanged. Then the five forms beside the functions: words, parser, Binding, the three new `#Lang` names, records, hover, the extension's grammar. Rows for §2.2 and §2.4. A twin test compares each form with today's call. | Major | Front | with AT3 and AT4 |
| **AT3** | A tool rewrites the uses by tokens, and every rewritten program is compared with its old text: verdict, records, MIR. What the tool cannot write is listed and done by hand. | tests and documents' examples only | Front, Middle | with AT2 and AT4 |
| **AT4** | The group goes: `Operations.kimi`, `Weak.cyclic`, `KimiLibraryShapeTest` (it asserts that `Weak` has no member and that the two clones share a name), SPEC (§3), Milestones, examples, the extension, and LIBRARY, STYLE, STATUS and CODEMAP (§8). | Major | Front | with AT2 and AT3 |
| **AT5** | The measurements of §7, the closing check against this plan, the other documents of §8. | Minor | Coordinator | after AT4 |

- **Order.** AT1 first: it removes the use that has no new spelling and the rules that AT2 would otherwise carry over. AT2 to
  AT4 land in one window, so that dev never has two spellings for one operation.
- **SPEC.** The Coordinator writes AT1's text before AT1 (it still has the functions) and the text of §3 before AT2, each on a
  branch; an independent reader checks it; each unit carries its own part, because the tests compile the examples of SPEC.
- **Reviews.** AT1, AT2 and AT4 each get a design page, one reader who wrote none of it, and one attack: programs that a rule
  of §2.2 should refuse and does not. AT3's reader checks the hand-made list and a sample of the tool's.
- **Uses to rewrite** (text search, function values included; the search knows no Types, so the counts are estimates):

| | tests `.cs` | tests `.kimi` | examples | SPEC | Benchmark |
| --- | --- | --- | --- | --- | --- |
| `makeObj`, `makeRc`, `makeArc` | 467 | 16 | 0 | 3 | 4 |
| `clone` | 89 | 6 | 0 | 3 | 5 |
| `replace` | 158 | 4 | 5 | 6 | 0 |
| `exchange` | 139 | 9 | 1 | 10 | 4 |
| `swap` | 114 | 3 | 2 | 4 | 1 |

- **By hand, as far as known:** 20 uses of the factories (12 function values, 7 with a Type argument that matters, 1 with an
  expected Type), 22 Closure literals that need parentheses, about 25 other function values, 37 lines of
  `DiagnosticPrecisionTest` that use the group to test overloads and need another one, each call with named arguments out of
  order, and each `replace` whose target is more than a Name with Fields, unless its value is a literal or a Name, since `=`
  evaluates the value first and locates the target after it.

### 6.1. Meeting other work

| Work | Meeting point | Rule |
| --- | --- | --- |
| P41 (`Weak`) | the four `Weak` operations and `cyclic` | AT4 before P41. If P41 comes first, it builds these forms and AT4 takes them over. |
| [As Naming](<2026-10-20 As Naming Syntax and Implementation Plan.md>) | the clause `with => value` in `Intrinsics.kimi` | It goes with AT4. That plan's S2a meets three such library clauses today, two after AT1, one after AT4. |
| [Named Conditions](<2026-12-26 Named Conditions and Implementation Plan.md>) | Milestones 39 and 43, §4.1's program | The second to land rewrites the lines. |
| [Introduction-Site Requirements](<2026-10-21 Introduction-Site Requirements and Implementation Plan.md>) | the clauses of `cyclic` and of the group's functions | Independent; the parser files are serialized. |
| PLAN G2609 | — | Closed by AT1. |

## 7. Verification

| Check | Unit |
| --- | --- |
| Unit verification of the related classes, `KimiLibraryShapeTest`, a strict build | each |
| Rows: each rule of §2.2 with a valid and an invalid form; each line of §2.4 with its record; each way out of §2.5 | AT2, AT4 |
| **Twins**, on the branch before AT4: for each form, today's call and the new form give the same verdict, the same records at mapped positions and the same MIR: Fields, elements, statics, object payloads, raw Places, references, pairs `s/T`, Views; temporaries for the handle operations alone, since an update refuses them. The programs stay as rows of AT2 with verdicts labelled from SPEC, not from the twin: two ways into one call find no wrong rule | AT2 |
| **No silent change:** a program in which the operand is a prefix operation, a getter result or a call's owned result is refused | AT2 |
| All programs of the lists: a program that names none of the functions keeps its verdict and records; a rewritten one keeps them at mapped positions | AT1, AT3 with AT4 |
| Evaluation order: two calls that write a log, for `P@exchange(v)` and `P = v` | AT1, AT2 |
| Native: Milestones 14, 17, 29, 39, 40, 44, `WholeValueReplacement`, and the object fixtures | AT4 |
| Allocation: a warm rebind of each form allocates nothing new | AT2 |
| Compile time and O2 run time, by the ordinary window measurement | AT1, AT4 |

**Acceptance.** No program that this plan does not name changes its verdict. Any other valid program that dev accepts and a
unit refuses goes to the owner by name before it lands.

**Done** when no source, test or current document names `Kimi.Intrinsics` (records such as DECISIONS apart, and GUIDE and
SPECJ, which wait for the owner's order), the rows of §7 are green, and PLAN G2609 is closed.

## 8. Other documents

| Document | Change |
| --- | --- |
| [LIBRARY](../LIBRARY.md) 5.1 to 5.3, and `Intrinsics` as the example of a group at its head | whole-value updates and handle operations point to SPEC; `Weak` lists `cyclic` (AT1, AT4) |
| [STYLE](../STYLE.md) | "Keep `makeObj` / `makeRc` / `makeArc` when .." goes; `@clone` and `@exchange` get one line each (AT4) |
| [STATUS](../STATUS.md) | the row "Ownership and objects" in the new spelling (AT4) |
| [DECISIONS](../dev/DECISIONS.md), [CODEMAP](../dev/CODEMAP.md), [HOVER](../dev/HOVER.md) | entries of the units; `Operations.kimi`; the words (AT2, AT4) |
| [PLAN](../dev/PLAN.md), [Library README](../../src/Kimi/Library/README.md) | P41 (its sentence on inference from `build`) and G4 name the new forms; the list of declarations that the compiler implements (AT4) |
| [SETTLED](../SETTLED.md) | the rejected forms of §2.8, on the owner's order |
| GUIDE, SPECJ | only on the owner's order |

## 9. Decisions and derived rules

| Point | Source |
| --- | --- |
| `P@exchange(v)` in place of the function | the owner, 2026-12-28 |
| `Kimi.Intrinsics` goes; its operations take the `@` form | the owner, 2026-12-28 |
| Cyclic construction is `Weak<s/T>.cyclic(build)`, since it calls the user's function | proposed by the Coordinator, agreed by the owner, 2026-12-28 |
| `replace` goes; the updates are judged by their signatures | the owner's O-978 (A), 2026-12-19 |
| The build waits for the simplification and the three plans | the owner, 2026-12-28 |
| `@swap(b@uniq)`: the second Place is an ordinary `uniq/T` argument | derived: the write to it stays visible |
| `@clone`, `@downgrade` and `@upgrade` follow references | derived: a reference has no clone; borrowed handles are the usual operand |
| The operand of an update is a Place expression, never a Temporary Value | derived: otherwise `not x@exchange(v)` is accepted and changes nothing |
| `P` first, then the argument | derived: today's order; `p@exchange(p + 1)` reads `p` during the reservation |
| The words `clone`, `downgrade`, `upgrade`, `exchange`, `swap` | derived: today's names |
| One window for AT2 to AT4 | derived: one spelling at every point of dev |

The study behind this plan: `artifacts/units/k-owner/intrinsics/` (`cost.md`, `skeptic.md`, programs in `p/` and `sk/`) and
`artifacts/units/k-owner/at-exchange/page.md`.
