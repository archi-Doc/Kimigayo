# Named Conditions and Implementation Plan

Specification change and implementation plan for P39 — 2026-12-26. Baseline: dev `364c2fdceb`.
Independent review: ACCEPT in its third round, 2026-12-26; its last remarks, all non-blocking, are applied.
Status: 取り込み済み (closed 2027-01-01; dispositions in `docs/archive/INTEGRATED.md`).

## 1. Authority, scope and start gate

- **Decision.** On 2026-12-26 the owner decided the forms and the points listed in §9 and ordered this plan, with the
  revision of [SPEC](../../SPEC.md) and of Milestones 39 and 43. The other rules of §2 are derived from them; §9 lists these
  too. For the changes stated here this plan takes precedence over SPEC; all other rules stand. This text changes no
  specification, source or test and claims no support.
- **Scope.** The language part of [PLAN](../../dev/PLAN.md) P39, item C4a of the Post-Reduction Work Items (the owner's
  O-1252), and the native run of Milestone 39. P39's other parts are in dev already: `obj` and `objuniq` are invariant in
  their View Target (DECISIONS BU-296), an `is` target that is a Type parameter is an error, and inherited fields are read
  and written through views (`check`; natively in U8).
- **Start gate.** P39's place in PLAN (after R7's exit), or earlier when the owner moves this plan to
  `docs/implementing` ([rules](../../implementing/README.md)).

**In one sentence:** a condition can name what it finds, `if pet as dog: objref/Dog`, and in return Type refinement and
Effective Types leave the language before they were ever implemented.

## 2. Language design

### 2.1. Forms

| Form | Holds when | `x` |
| --- | --- | --- |
| `E as x` | `E`, an `Option`, is `Some` | the payload |
| `E as x: T` | the object of `E` is a `D`, where `T` is `s/D` | the object, at the Type `T` |
| `E is D`, `E is not D` | the object of `E` is, or is not, a `D` | none; a plain `bool`, as today |

```kimi
if find(id) as user                              // The payload of an Option.
    print(user.name)
if pet as dog: objref/Dog and dog.legs > 2       // A shared view; a later term uses the name.
    dog.bark()
if pet as dog: objuniq/Dog => dog.legs += 1      // An exclusive view.
if pet@move as dog: obj/Dog                      // The object itself; pet keeps it when the test fails.
    kennel.append(dog@move)
require view as dog: objref/Dog else => return 0 // dog is in scope from here on.
while items.pop() as item => sum += item
if pet is Dog => count += 1                      // No name is needed.
let age = if find(id) as user => user.age else => 0
```

### 2.2. Rules

1. **Where.** Conditions of `if`, `else if`, `while` and `require`; terms are joined by `and` alone. A named term is no
   expression, so no path reads a name that has no value.
2. **`E as x`** binds as the arm `.Some(let x)` of `match E` does. Only an `Option` qualifies: a `Result` would lose its
   error value silently.
3. **`E as x: T`** is the checked cast that SPEC §13.6.5 defines without a spelling. A written Type always means a cast,
   so `find(3) as n: i32` is an error.
4. **Access.** The Semantics written in `T` decides how the object is taken, as the target of `@` does in an upcast:
   `objref` borrows shared, `objuniq` borrows exclusively without a further `@objuniq`, and `obj`, `rc` and `arc` take
   the handle and need `@move` or a temporary. This holds inside an `Option` too: with `var slot: obj/Animal?`,
   `slot as dog: objuniq/Dog` borrows the object in `slot` exclusively. An access that the path does not grant is an error,
   never a weaker one.
5. **References and one `Option`.** The object is found through safe value references and in one `Option`, so
   `pets.tryGet(0) as dog: objref/Dog` and, in `for pet in pets`, `pet as dog: objref/Dog` need no extra operation.
   `E is D` reads through the same references.
6. **Failed transfer.** `P@move` tests `P` in place and moves only when its own term holds.
7. **Cleanup.** Temporaries of the condition die before the body, as today. A guard that must live longer gets a `let`.
8. **Scope.** The later terms and the body, or after a `require` the rest of the block; never an `else`.
9. **No refinement.** A test changes the Type of no name.
10. **Layout.** A named condition stands on one line and takes no parentheses around it. A longer one becomes nested `if`s,
    which share no `else`, or several `require`s.

### 2.3. Principles

| Principle | How it holds |
| --- | --- |
| One Concept, One Canonical Form | One form names a tested value for an `Option` and for a cast. `is` keeps one meaning, a `bool`. The upcast table also serves the cast. |
| Local Reasoning | A name has one Type from its declaration to its end; no reader follows facts through joins and loops. |
| Explicit Semantics | Borrow, exclusive borrow and transfer are written in `T` and `@move`. |
| Compiler Server Protocol | A named term's name and Type have their own node; a failed one reports a cause at a written place. |

### 2.4. Rejected forms

| Form | Reason |
| --- | --- |
| Refinement of `pet` after `pet is Dog` (SPEC today) | One name with several Types; joins, contradictions and loop fixpoints that only the compiler can follow. |
| `if let dog = E` | A second binding form beside `let`, and `=` in a condition. |
| `pet is Dog as dog`, `pet@Dog? as dog` | They hide the result's Semantics and the step through a reference. |
| `pet@objref/Dog?`, a cast that gives an `Option` | `@` makes no conversion that can fail; an owning cast would lose the object. |
| An owning cast that gives `Result<s/B, s/A>` (SPEC today) | With `P@move` tested in place, `P` keeps the object and no value is needed for a failure. |
| `as` under `or`, `not`, in a match guard; `as var x`; Type Patterns in `match` | Not needed now; each can be added without changing a valid program. |

## 3. Specification revision

Every text below replaces the quoted one; links are written for the chapter that holds the text. Sentences that are not
listed stay, among them §3.2.3 (`x@ref/T?`), §10.2 and §13.5.3 (`@` makes no dynamic cast).

### 3.1. §14.2.3 Conditions

~~~markdown
The condition of `if`, `else if`, `while` and `require` is a `bool` expression or a named condition ([§14.10.1](#14101-named-terms)); a match guard is a `bool` expression. There is no `if let`, `var` condition or condition Pattern. A body-bearing expression in a header expression follows the header-expression rule of [§F.4.4](appendices/F-syntax-summary.md#f44-header-expressions-and-delimiter-regions).

A test evaluates its condition once, secures the `bool`, or the outcome and the names of a named condition, destroys the remaining condition temporaries in reverse creation order, ends guard-local temporary Loans and then branches; cleanup effects do not reevaluate it. A transfer, divergence or Abort ends the test on that path. Match Subjects, iterators and bindings keep their own scopes.
~~~

The example stays.

### 3.2. §14.10, §14.10.1 and §14.10.2

They replace "Type refinement", "Refinable bindings and Effective Types" and "Condition facts and joins". §14.10.3 keeps
its number, which code, tests and DECISIONS cite.

~~~markdown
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

When the condition ends, its temporaries are destroyed ([§14.2.3](#1423-conditions)), so a name cannot keep a borrow from one. When it is false, the names already bound are destroyed next, in reverse order, before the `else` or the failure body. A transfer out of a term cleans up in the same order. When the condition is true, the names live until the exit of the Body or, after a `require`, of the enclosing block. Each test of a `while` binds new names.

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
~~~

### 3.3. §14.10.3 Unreachable code

- "All checks apply in this state: reading an uninitialized or Moved value, a second Move and a Loan conflict are errors,
  and Effective Types and condition facts carry over as on real paths." becomes "All checks apply in this state: reading
  an uninitialized or Moved value, a second Move and a Loan conflict are errors."
- The first two functions of the first example become:

~~~markdown
func scoreInBranch(animal: objref/Animal) -> i32
    if animal as dog: objref/Dog
        return 0
        return dog.score()   // Valid: unreachable, but dog is bound here.
    return 0
func scoreAfterReturn(animal: objref/Animal) -> i32
    return 0
    require animal as dog: objref/Dog else => return 1
    return dog.score()       // Valid: bound in the unreachable region.
~~~

### 3.4. §13.6.4 Runtime `is` tests

The third paragraph and the example become:

~~~markdown
The left side selects an object handle through safe value-reference layers ([§3.4.3](03-types-and-values.md#343-reference-path-selection)): there its Type is `obj/S`, `rc/S`, `arc/S`, `objref/S` or `objuniq/S` with a struct Core `S`. It is evaluated once, and the result is `Supports(D, T)` over runtime identity ([§3.3.1](03-types-and-values.md#331-object-views-and-identity)) for the Dynamic Type `D` of `value`, or its negation, generic arguments included. The test Copies, Moves and acquires nothing, changes no count and changes the Type of no name; a named term binds the tested object at its Type ([§14.10.1](14-control-flow.md#14101-named-terms)). A test with a statically known result is still valid and evaluates its operand.

```kimi
var dogs = 0
for pet in pets                    // pet: ref/(obj/Animal)
    if pet is Dog => dogs += 1
// if value is T => () // Error: a Type parameter is not a struct Core.
```
~~~

### 3.5. §13.6.5 Checked casts and target completion

The first two paragraphs become:

~~~markdown
A **checked cast** is the named term `E as x: T` ([§14.10.1](14-control-flow.md#14101-named-terms)), its one spelling. `T` is `s/D`, where `s` is `obj`, `rc`, `arc`, `objref` or `objuniq` and `D` is a target of [§13.6.4](#1364-runtime-is-tests). Tests and casts for Contract Views and exact-Type tests have no source syntax ([§D](appendices/D-deferred-features.md#appendix-d-deferred-features)).

**Operand.** The operand is an object handle, selected from `E` through safe value-reference layers as the left side of `is` is. When the selection ends at an `Option` instead, the operand is selected from its payload in the same way, one `Option` deep, and `None` fails the cast. Any other `E` is an error: a Type is written in a named term only for a cast. A `Never` expression is valid, as for `is`; its target is completed as an unrelated one.

**Result.** The cast succeeds exactly when the `is` test of the operand for `D` is true. It is then the upcast to `s/D` of [§13.6.1](#1361-object-upcasts) with the test in place of the static proof: the row for the operand and `s` decides the operation, its access and its Loans, and a cast to a base of the operand's View Target erases the payload and is checked for it. When `D` is that View Target itself, the operation is the same one without a change of target ([§13.5.6](#1356-borrow-and-reborrow)). The operand's own path gives the access; a bare Place is not first borrowed shared as a Subject ([§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)). An object that `s` cannot take with the access its path grants is an error, never a weaker borrow. An owning `s` takes a temporary or `P@move`, which stays in `P` when the cast fails ([§14.10.2](14-control-flow.md#14102-evaluation-transfer-and-cleanup)). A failed cast acquires nothing, keeps no Loan and never Aborts.

```kimi
func grow(pets: uniq/Array<obj/Animal>)
    if pets[0] as dog: objuniq/Dog => dog.legs += 1   // Exclusive borrow of the object.
    var slot: obj/Animal? = pets.pop()
    if slot as dog: objuniq/Dog => dog.legs += 1      // The same, one Option deep.
func firstAge(pets: ref/Array<obj/Animal>) -> i32
    if pets.tryGet(0) as dog: objref/Dog => return dog.age // tryGet gives Option<ref/(obj/Animal)>.
    // if pets[0] as dog: objuniq/Dog => ()                // Error: a shared path.
    // if pets[0] as dog: obj/Dog => ()                    // Error: a Place needs @move.
    return 0
```
~~~

In **Target completion**:

- "Runtime `is` tests, refinement and checked casts complete the bindings of a target that writes no Origin. Let `S` be the
  operand's View Target (for a refined name, that of its Effective Type, [§14.10.1]…) and `D` the target." becomes "Runtime
  `is` tests and checked casts complete the bindings of a target that writes no Origin. Let `S` be the operand's View
  Target and `D` the target."
- The table loses its column "`is` test". After it stands: "An `is` test is valid in every row."
- "Non-static bindings are never created, and the handle's Semantics, outer Origin and Loans are kept." becomes "Non-static
  bindings are never created." Semantics, Origin and Loans follow from **Result**.
- The two functions of the example become:

~~~markdown
func readValue(view: objref/Base) -> ref/i32 during static
    require view as slot: objref/Slot<ref/i32> else => $abort("Not a slot")
    // require view as slot: objref/Slot<ref/i32 during static> else => $abort("Not a slot") // Error: a target writes no Origin.
    return slot.value // slot is objref/Slot<ref/i32 during static>.

func callValue(view: objref/Base, x: ref/i32)
    require view as slot: objref/Slot<(ref/i32) -> ()> else => return
    slot.value(x)     // Valid: x has a per-call Origin.
~~~

### 3.6. Single sentences

| Section | Now | Becomes |
| --- | --- | --- |
| §3.4.3 | "The same selection applies to a borrowing `for` entry (…) and to structural Patterns (…)." | "The same selection applies to a borrowing `for` entry (…), to structural Patterns (…) and to the operand of a runtime Type test or checked cast ([§13.6.4](13-operators-and-assignment.md#1364-runtime-is-tests), [§13.6.5](13-operators-and-assignment.md#1365-checked-casts-and-target-completion))." |
| §6.2.2 | "selected statically from the receiver's Effective Type, also through object views" | "selected statically from the receiver's Type, also through object views" |
| §9.4.3 | "a receiver whose static Effective Core is `D` or derives from `D`" | "a receiver whose static Core or View Target is `D` or derives from `D`" |
| §9.3 | "Pattern scopes in [§14.8.2](…)." | "Pattern scopes in [§14.8.2](…), those of a condition's names in [§14.10.1](14-control-flow.md#14101-named-terms)." |
| §9.6.1 | "a base `B` of the receiver's static Effective Core `D`" | "a base `B` of the receiver's static Core or View Target `D`" |
| §12.6 | "are selected from the receiver's Effective Type ([§14.10.1](…))" | "are selected from the receiver's Type" |
| §13.8 | "or `<-`; `as` is reserved." | "or `<-`; `as` is no operator ([§14.10.1](14-control-flow.md#14101-named-terms))." |
| §14.6.1 | "`while` tests its `bool` condition before each iteration" | "`while` tests its condition before each iteration" |
| §14.9 | "initialization, Move, Loans, refinement and cleanup" | "initialization, Move, Loans and cleanup" |
| §14.11 | "`require Expression else Body` evaluates its `bool` condition once" | "`require Condition else Body` evaluates its condition once" |
| §15.1.6 | "`match E` and `for` evaluate `E` once" | "`match E`, `for` and the term `E as x` ([§14.10.1](14-control-flow.md#14101-named-terms)) evaluate `E` once" |
| §15.1.6 | "Subject temporaries live until the construct finishes (…)." | the same, then: "Those of a named term, and what is left of its Subject, live until its condition ends ([§14.10.2](14-control-flow.md#14102-evaluation-transfer-and-cleanup))." |
| §15.7.3 | "object Identity and Dynamic Type refinements are kept ([§14.10.1](…))" | "the object's Identity and Dynamic Type are kept" |
| §16.1.2 | "Names and Effective Types are resolved at the registration position." | "Names are resolved at the registration position." |
| §16.2.1 | "Bindings introduced at scope entry (parameters, `self`, iteration and Pattern bindings) precede the body's statements, in written order" | "Bindings introduced at scope entry (parameters, `self`, iteration and Pattern bindings, the names of an `if` or `while` condition) precede the body's statements, in written order, and a `require`'s names stand at the `require`" |
| §16.2.1 | "This includes match guard temporaries and match Subjects." | the same, then: "The temporaries of a named condition are cleaned up before its names ([§14.10.2](14-control-flow.md#14102-evaluation-transfer-and-cleanup))." |
| §17.6.1 | "no Option or Result extraction and no Type refinement" | "no Option or Result extraction and no named condition" |

### 3.7. Appendices

- **D.3** gains: "`var` and `_` in a named term, a named term in a match guard, and Patterns in conditions.
  [§14.10.1](../14-control-flow.md#14101-named-terms)". The row of Contract Views in D.1 stays.
- **E** loses "Effective Type" and gains, after "Move Path / Partial Move": "Named condition | A condition of `if`, `while`
  or `require` that names what it finds: `E as x`, `E as x: T`. | [§14.10.1](../14-control-flow.md#14101-named-terms)".
- **F.3.1**: `as` moves to "Bindings and functions"; the row "Reserved for future use" goes.
- **F.4.4**: "the condition of `if`, `else if`, `while` and `require`" gains "(a named condition is one header
  expression)".
- **F.10.1, F.10.2**: `RequireStatement`, `IfExpression` (twice) and `WhileExpression` take `Condition` for `Expression`:

```ebnf
Condition     := Expression
               | ConditionTerm ("and" ConditionTerm)*   // at least one NamedTerm
ConditionTerm := Comparison | NamedTerm
NamedTerm     := BitOr "as" Name (":" CastTarget)?
CastTarget    := ("obj" | "rc" | "arc" | "objref" | "objuniq") "/" NamedCoreType
```

`as` is no operator and has no precedence row. A named condition stands on one line except inside a delimiter of a term
(F.4.3); a longer one is written as nested `if`s or successive `require`s.

## 4. Milestone revision

Types, outputs and every line that is not shown stay. The whole of Milestone 39 in this form passes `kimi check` today
when hand-written functions that return an `Option` stand in for the casts.

### 4.1. Milestone 39

```kimi
// Milestone 39: exclusive objects, base views, checked casts and complete payload updates.

func inspect(view: objref/Base)
    require view.baseValue == 10 else => $abort("Base view read failed")
    // A later term uses the name of an earlier one.
    require view as leaf: objref/Leaf and leaf.extra == 20 else => $abort("Leaf cast failed")
    require view is not Other else => $abort("Unrelated Type test succeeded")
    let payload = leaf@follow@ref // Leaf is Sealed; this is the complete payload.
    require payload.extra == 20 else => $abort("Shared payload projection failed")
    Console.writeLine("Base view refined to Leaf.")

func replacePayload(view: objuniq/Base)
    // The cast reborrows the exclusive view it is given.
    require view as leaf: objuniq/Leaf else => $abort("Exclusive cast failed")
    do
        let old = Kimi.Intrinsics.exchange(leaf@follow@uniq, with: Leaf.init(30, 40, 2))
        require old.baseValue == 10 and old.extra == 20 else => $abort("Old payload lost")
        // The object keeps its Dynamic Type, but the old let-Field contents are gone.
        require leaf.baseValue == 30 and leaf.extra == 40 else => $abort("Payload contents were cached")
        Console.writeLine("Complete payload replaced.")
        // The old complete Leaf is destroyed independently of the living object.
    require view is Leaf else => $abort("Payload update changed Dynamic Type")
    Console.writeLine("Updated object remains a Leaf.")
```

In `main`, `require moved is Leaf and moved.extra == 40 else …` becomes
`require moved as leaf: objref/Leaf and leaf.extra == 40 else => $abort("Owning upcast lost Dynamic Type")`. The test
`require observe(owner@objref/Base) is Leaf else …` stays: it shows an `is` whose operand is evaluated once.

### 4.2. Milestone 43

```kimi
func describe(view: objref/Device) -> string
    if view as lamp: objref/Lamp
        return Text.toString(lamp@follow@ref) // The cast view exposes the complete Sealed Lamp.
    return "\(view.name) at level \(view.level)"
```

Its other blockers (`Weak`, exclusive setters: PLAN P41 and OCC-X) stay with P43.

### 4.3. Files beside the programs

- `tests/milestones/README.md`: "struct Type tests/refinement" becomes "struct Type tests, checked casts" (table and
  section of Milestone 39); the state row of 39 says what its run gives, that of 43 depends on "object accessors and OCC-X"
  only, and "the refinement, Weak and integrated-object targets" becomes "the Weak and integrated-object targets".
- `tests/milestones/stage-baselines.json`: the row of Program 39, bound to the anchor `view.extra`, goes when the program
  passes `check`.

## 5. Implementation design

### 5.1. Cause and owners

Required meaning: a test that succeeds gives a new local → SPEC gives an old name a new Type on some paths → Binding
fixes a Type per name and never sees Runtime Reachability, so refinement would need a flow analysis there → with a named
term every name keeps one Type and the existing Pattern, upcast and drop components carry the whole feature.

| Phase | Owner | Work |
| --- | --- | --- |
| Tokens | `Parser.cs` (`GetInfixBindingPower`) | `as` gets the binding power of a comparison and no expression meaning. A term's operand is read one level above, so it stops at `as`; any other expression that meets `as` reports it once, at one place, without a flag. `IsComparisonOperator` excludes `as` as it excludes `is`. |
| Syntax | `Parser.ControlFlow.cs`: one `ParseCondition` for the four constructs | A condition is a list of terms, no node, as a match arm is none. Without a name it is one `bool` term whose tree is today's. With names, each expression between the `and`s is a child of the construct, and what follows it (`as x: T`) is a `TermNameKoto` (Name, target), a binder as a Pattern is, in the `Pattern` role of its construct. The first term is kept inline, so a condition without a name allocates nothing new. The target reuses `ParseNamedCoreType` and its Origin recovery. |
| Names | `Binding.Indexing.cs`; `VisibleAt` (`Binding.ResolvePath.cs`) | For `if` and `while`, one scope per named condition, shared with its Body as a match arm shares its Pattern's. For `require`, the enclosing block's scope. `VisibleAt` already hides a local before its declaration ends; one new row hides a `require`'s names in its own failure body. |
| Binding, plan of a term | `PatternPlan` (`Binding.Patterns.Model`) | A plan holds its Subject's expression and its owner instead of a `MatchKoto`. The owner is one node per term and not the name's declaration, so two terms of one condition, or of two clauses, never share a Subject region. |
| Binding, `E as x` | `Binding.Patterns` | A `PatternPlan` with the positions Case `Some` and Binding, as `BeginIterationStep` builds one for `for`. Subject, payload, Origins and Adjust rows come from it unchanged. |
| Binding, selection of an object | `Binding.Patterns.Layers` (`SelectLayers`), `Binding.RuntimeTypeTests` | One selection of an object operand through value-reference layers serves `is` and the cast; `SelectLayers` takes the site it names instead of the plan, which an `is` does not have. The cast's plan gets the position kind `Cast` (target, layers), under `Some` when `E` is an `Option`. Target checks and completion stay in `RuntimeTypeTests`. |
| Binding, access of an object | `Binding.ObjectViews` | The table of §13.6.1 becomes one member over the handle's Type, the target and **what the Place grants**: access, Origin, owned or not, which `PatternReach` states for a position today. `@` forms that statement from its operand's node with the predicates it uses now (`IsBarePlace`, `LendsView`, `OwnedLending`, `BorrowOrigin`); a named term takes its position's. Neither asks the other's question. |
| Binding, Subject of a cast | `AcquireSubject` (`Binding.Patterns`) | The access that the construct asks of a bare Place is an input. `match`, `for` and `E as x` ask none, and §15.1.6 decides from the stored Type, as today. A cast asks that of `s`, whatever Type is stored: `pet as dog: objuniq/Dog` lends as `pet@objuniq` does, and an `objref` cast of a stored `objuniq` or `uniq` reference takes a shared Reborrow. |
| Binding, erasure | `ObjectUpcastFits`, `RequireObjectErasure` (`Binding.ObjectViews`) | A cast to `S` or a base of it is judged by them as the upcast is, the Owned proof of §15.8.1 included. `FindObjectErasure` follows a name to its term's operand as it follows a `let` to its initializer, so an override's `self as me: objref/Low` keeps its evidence. A target that is no base needs no evidence: its completed Type is Owned. |
| Binding, evaluation | `StructuralCompletion`, `Binding.ControlFlow`, `Binding.ValueContext`, `Binding.Hir.Adjust`, `Binding.Hir.Operations` (`Unconditional`) | They read a condition as one expression today and read its terms in order then. Only the first is always evaluated, and a condition completes as its first term does. |
| HIR | `Binding.Hir.*` | No new `HirOp` (its limit of 40 is reached). The construct's own Op (`If`, `While`, `Require`) states its terms, as `Match` states its guards and Patterns: each expression publishes its own Op and Completion and takes its Adjust row from the construct, a named one as the Subject of its plan. A `TermNameKoto` publishes `Syntax`, as a Pattern does, and its binding's Adjust row; `PatternPlan.Of` gains its row. So `Keeps` and the closure receivers (`TakesOf`) see each operand under a parent that evaluates it; `UseOf` gains a row for an exclusive Subject of a term, beside those of `for` and `match`. |
| MIR build | `MirBuilder.Control.cs` (`If`, `While`, `Require`, `Test`), `MirBuilder.Match.cs` (`Pattern`, `Bind`) | Every condition is lowered as its list of terms (§5.2). A term with a plan is tested by it, any other as a `bool`; no Koto is tested for its kind. |
| MIR | `MirCastKind.ObjectDowncast` beside `Upcast` | An object handle or borrow at a derived Core, built only on the true edge of the `TypeTest` of the same operand. Validator: equal Semantics, as `Upcast`. Flow: the value keeps its own layer's Loans; the payload's positions are `static` by Target completion. |
| Code generation | `FunctionCodegen.Casts.cs` | `ObjectDowncast` is the `Use` row that `Upcast` is: the same header or payload address. |
| Services | writers, Hover, `kimi.tmLanguage.json` | `x` is an ordinary local: `let dog: objref/Dog`. |

### 5.2. Lowering

A condition without a name is one `bool` term and keeps today's code. A named condition is a chain, never a stored `bool`:

1. Open a scope for the names, then one for the condition's temporaries.
2. For each term: a `bool` term is evaluated and branches; `E as x` holds its Subject, runs `Pattern` and binds; a cast
   tests the operand in its Place (or temporary) with `TypeTest` and binds `x` on the true edge. A false edge leaves both
   scopes through their drop tree (`Exit`), as a transfer out of a term does: temporaries first, then names.
3. For `P@move`, which the term's plan states, the tests read `P`, and `P` moves to the Subject on the true edge, before `x`
   is bound.
4. After the last term, clean the temporaries and enter the Body. For `if` and `while` the scope of the names closes with the
   Body, before an `else` is built.
5. For `require`, that scope is taken off, the failure body is built, and the names' cleanups then join the scope of the
   enclosing block, in their order, for the rest of the block.

A cast whose target is the operand's Core or a base of it uses `Upcast` after the same test.

### 5.3. Diagnostics

| Failure | Record |
| --- | --- |
| `as` in another expression, in parentheses, under `or`, after a comparison | `MisplacedSyntax_Kd` at `as`, new `SyntaxForm.NamedTermPosition` |
| A Type after `as x:` that is no `CastTarget` | `MisplacedSyntax_Kd` at the Type, new `SyntaxForm.NamedTermTarget`: "a Type is written here only to cast an object" |
| An Origin written in the target | `SyntaxForm.RuntimeTypeTestOrigin`, as for `is` |
| `E as x` without an `Option`, `not a as x` included, which reads `(not a) as x`; `E as x: T` without an object | `TypeMismatch_Kd` at `E`, as for `is` |
| A cast to a base whose payload is not proven Owned | `UnprovenConstraint_Kd`, as for the upcast |
| A Type parameter, an associated Type or a non-struct Core as `D` | `InvalidTypeFormation_Kd`, as for `is` |
| A bare Place with an owning `s`; a path without the access of `s` | `TransferRequired_Kd`; the borrow failure of an upcast |
| A valid form that a unit does not reach yet; an operand or target that depends on a Type parameter | the located `Unsupported_Kd` |

`BindingRequirement` stays at its limit of 94. A failed term keeps its name declared, so its uses rest on that record.
A bare owning operand gets the existing `@move` candidate. The superfluous Type gets none, since the closed repair kinds
cannot delete text; its message says to remove it.

### 5.4. Size and speed

- **Never built:** Effective Types, condition facts, their joins and the loop fixpoint in Binding.
- **Added:** one node, one parser member, one position kind, one cast kind, two `SyntaxForm` rows; the statement of
  what a Place grants and the asked access of a Subject, each an input of one member. No table, flag or analysis. No
  limit of COMPILER_ARCHITECTURE changes. DECISIONS records the entries when they land; `ObjectDowncast` counts as a
  vocabulary entry (DECISIONS R5-M83), whose SPEC basis is §13.6.5 and which the owner approved (§9).
- **Run time.** A cast costs one `is` test and no more: no count change, no `Option`, no copy of the object. `E as x` costs
  what `match` costs.
- **Compile time.** A condition without `as` builds the same nodes. `ParseBenchmark` and the allocation regressions
  confirm it.

## 6. Units

The Front plans the units; the Middle and the Back review their hunks. Each unit's phases fit the
[working-time limit](../../dev/WORKFLOW.md#working-time-limit) or are split by its planning session.

| Unit | Work | Done when | After |
| --- | --- | --- | --- |
| U0 — Baseline | Label §7's programs from the new SPEC text before any output is read. Probe the exposures below. List every reader of a condition or of `PatternPlan.Syntax`. | The labels, results and list are stored; the design is accepted. | Start gate |
| U1 — Restructure | Behavior unchanged: a condition becomes a list of terms, always one so far; `ObjectUpcastResult` is split into the table of §13.6.1 over what a Place grants and the forming of that statement from a node; `AcquireSubject` takes the asked access, `SelectLayers` its site; `PatternPlan` holds its expression and owner. | The behavior-preserving comparisons report no difference. | U0 |
| U2 — Syntax and names | `as`, `ParseCondition`, `TermNameKoto` and its writer, both `SyntaxForm` rows, the scopes. A named term is a located `Unsupported_Kd`. | The grammar, scope and recovery rows pass; parse, write and parse gives one tree. | U1 |
| U3 — `E as x` | The plan, the chain, cleanup and `P@move` in the four constructs. | §7's `Option` rows pass at `check`, in MIR and native. | U2 |
| U4 — Borrowing casts | `objref` and `objuniq`, one `Option`, `is` through references, erasure, `ObjectDowncast`. Milestones 39 and 43 rewritten, with the files of §4.3. | §7's cast rows pass; Milestone 39 passes `check`. | U3, U6 |
| U5 — Owning casts | `obj`, `rc` and `arc` from a temporary or `P@move`. | §7's transfer rows pass, native drop order included. | U4 |
| U6 — Erasure evidence | PLAN G3395: `FindObjectErasure` no longer takes the evidence of a call's receiver for the call's result. PLAN orders it before `is` targets carry Origins, which U4's casts do. | The program of G3395 is rejected and its twin, a result whose Type is proven Owned, passes. | None |
| U7 — Specification | §3's texts and `tests/diagnostics/spec-cases.json` (the row 14.10.3 loses its two known `UnresolvedBinding_Kd`). | An independent review accepts the text against this plan; no active document mentions refinement of a name. | The owner's order (given) |
| U8 — Completion | `test-milestone39.ps1` and its native run; a native run of inherited fields through views; the documents of §8; a final reading of §2 to §5 by a session that built none of it. | P39 is DONE in PLAN. | U5, U6, U7 |

- **Landing.** U1 and U6 may land alone. U2, U3, U4 and U7 land together, because SPEC's examples are test inputs and dev
  should not hold a SPEC whose main form the compiler does not know. U5 may follow: until then an owning cast is
  `Unsupported_Kd` and STATUS says so.
- **Class.** Each unit is Major except U6. U1 to U4 take one design review, since they change representations that three
  phases read.
- **Exposure.** Limits on the same paths, which U0 probes and that design decides one by one before it is accepted: G3395 (U6), G770 (`y is D` on a pair
  layer that admits objects: stays the located `Unsupported_Kd`, for the cast too), G762 (such a layer as an `objref`
  argument), G2811 (an `is` in a body read as a Constraint) and G3443 (a base with a Constraint in a virtual).

## 7. Verification

| Rule | Valid | Invalid |
| --- | --- | --- |
| Forms | the four constructs; `else if`; value `if`; single-item and block bodies; `not a and E as x` | `as` under `or`, in parentheses, after `==`; in a guard, `$require`, an argument, `#if` |
| `E as x` | temporary, Place, `@uniq`, `@move`, behind `ref` and `uniq`; Copy and Non-Copy payload | no `Option`; `Result`; writing through a shared payload; `not a as x`; `fail() as x` |
| Cast operand | five handles; behind `ref`, `uniq`, a pair layer; in one `Option`; `fail()` | `T??`; `i32?` with a Type; `ref/Dog` |
| Cast access | every row of §13.6.1; `objuniq` from `var` and `uniq`, and from a `var` `Option`; reading `view: objuniq/Animal` while its `objref` cast lives | `objuniq` from a `let` owner, a `let` `Option`, a `ref` path or `rc`; `obj` from `rc`; bare owner; use of `E` while an exclusive `x` lives |
| Cast target | equal Core, base, derived, unrelated; generic arguments; completed Origins | Type parameter, associated Type, opt-out Core, `T?`, `ref/D`, a written Origin |
| Erasure | a cast to a base of an Owned payload; in an override, `self as me: objref/Low`, then `me@objref/Base`; `self as mid: objref/Mid`, then `mid@objref/Base`, where `Mid` has an Origin slot | a cast to a base of a payload that is not Owned, alone and when cast back |
| Transfer | `P` used after its own failure; a Field as `P`; `P` an `Option` | `P` used after success; `P` used in `else` after a later term failed |
| Cleanup (native, by output) | temporaries before the Body; names after the Body; a failed later term destroys the earlier names before `else` and before the failure body; a `try` that leaves a later term; each `while` test | a name that borrows from a temporary, alone and in a chain |
| Scope | later terms, Body, rest of the block; shadowing; the outer name in `else` | the name in its own `E`, in `else` and in a failure body; a repeated name; redeclaration in the Body or the block |
| Origins | two names in one condition, and one in each of two clauses, from Subjects of different Origins | returning the name whose Origin is too short, in both forms |
| Escape | returning a borrow of `E`'s own Origin | returning `x` from a local `E`; collecting exclusive `x` in a loop; capture past the loan |
| Unreachable code | §3.3's two functions; the code after an `if` whose first term is `fail() as x: T` | reading `x` where `E` never completes |
| Closures | a captured `pet` read, cast exclusively and moved in a condition, each with the call receiver that `pet@objref`, `pet@objuniq` and `pet@move` give | an exclusive cast of a captured `pet` behind a shared call receiver |
| Services | writer round trip; Hover; one record per wrong `as`; no record for uses of a failed name | – |

- **Tests.** `RuntimeTypeTest`, `PatternBindingTest`, `RequireContinuationTest`, `MirBuildTest`, `MirDropTest`,
  `MirBorrowsTest`, `SyntaxDiagnosticTest`, `HoverSyntaxTest`, `VerifiedSpecExampleTest`, `ArchitectureRulesTest`.
- **Soundness.** Named terms add no acceptance rule of their own: a name is a `match` binding or an upcast result. Their
  one new premise is that `ObjectDowncast` follows a true test of the same operand; the attack reads that premise, a payload
  written between the test and the binding, the erasure evidence of a cast to a base, and a completed target against an
  operand with non-static bindings. `static` completion rests on the invariance of `obj` and `objuniq` (§15.8.1), whose
  tests exist for `obj`; U4 adds the row for `objuniq`.

## 8. Other documents

| Document | Change at landing |
| --- | --- |
| PLAN | P39's row and line "Objects and FFI" name this plan and lose the invariance, which is done; G3395 closes with U6; the first finding of G100 (`animal.score()` after a test) closes: a rejection is right. |
| STATUS | "Checked casts … and general flow refinement are not implemented" keeps only runtime Contract Views; the row "Object target variance", outdated since BU-296, goes. |
| DECISIONS | The owner's decisions and the derived rules (§9), the two `SyntaxForm` rows, the `Cast` position, `ObjectDowncast` and the one table of object access. |
| COMPILER_ARCHITECTURE | The row "Desugared forms": a named term has a Pattern plan. |
| DIAGNOSTICS, CODEMAP | The finding "Flow refinement …" goes; `ParseCondition` in the row of control flow. |
| [As Naming plan](2026-10-20%20As%20Naming%20Syntax%20and%20Implementation%20Plan.md) | §2.3, "with one use, the parameter clause: never an alias separator, a cast, or an expression, …" becomes "with two uses, the parameter clause and the named condition, both `X as Y` with the new name `Y`: never an alias separator or an expression, …". Its §6 drops what §3.6 (§13.8) and §3.7 (F.3.1) here already did. The two plans may land in either order. |
| GUIDE, SPECJ | Only on their own instruction. |

## 9. Decisions and derived rules (2026-12-26)

**Decided by the owner:**

1. Swift is the model: a direction, with a `bool` test, a cast that may fail and a name in the condition.
2. The name is written with `as`.
3. `E as x` and `E as x: T`; `pet as dog: objuniq/Dog` needs no `@objuniq`.
4. An object in an `Option` is taken out and cast in one step.
5. After a failed `pet@move as dog: obj/Dog`, `pet` still owns the object.
6. Temporaries of the condition are destroyed before the body, for every construct.
7. `if`, `else if`, `while` and `require`; not now `as var x`, Type Patterns in `match` and `as` in match guards.
8. `E is D` needs no `@follow`.
9. A Type is written only for a cast; `find(3) as n: i32` is an error.
10. MIR gets the cast kind `ObjectDowncast` (§5.4).

**Derived, not separately decided:**

| Rule | From |
| --- | --- |
| No refinement; Effective Types and condition facts leave SPEC | 1 and 2: Swift has none, and the name does their work |
| Only `and` joins named terms; none under `or`, `not` or parentheses | There a name could be read without a value |
| A `Result` cannot be named | `else` would drop its error unseen; `match` and `try` exist |
| The owning cast that gives a `Result` leaves SPEC | 5: a failure leaves the object in its Place |
| No name in an `else` or a failure body; the Body cannot redeclare one | There it has no value; §14.8.2 for a match arm |
| Names are destroyed after the temporaries, before an `else`, a failure body or the target of a transfer | 6, the same order on every way out |
| The Semantics of `T` decides the access inside an `Option` too | 3 and 4 |
| A named condition stands on one line and is not parenthesized | F.4.3: only a delimiter continues a header, and a named term is no expression |
| `Never`: valid in a cast, an error in `E as x` | §3.8, as for `is` and as for a `match` arm |

These reverse two older texts: conditions are `bool` expressions only (`docs/archive/Design/2026-09-12 Control flow.md`
§5.2.1), whose reason, one order of evaluation and cleanup, still holds here; and refinement with Effective Types
(`docs/archive/Changes/2026-10-04 Milestone Completion Decisions.md`, Q12 and Q13).
