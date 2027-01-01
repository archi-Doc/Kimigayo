# 15. Ownership and lifetime analysis

[Specification index](../SPEC.md)

This chapter decides which uses of Places ([§3.4](03-types-and-values.md#34-places-and-storage)), borrows and Origins are valid. An implementation may elide transfers and temporaries only when values, Place identity and lifetime, Move state, Loans, Origins, destruction responsibility and failures are unchanged; optimization never changes which programs are valid.

## 15.1. Initialization and Move analysis

### 15.1.1. Initialization state

| State | Meaning | Read, borrow, Copy, Move | Write to `let` | Write to `var` |
| --- | --- | --- | --- | --- |
| Uninitialized | Holds no value | Error | Only if never initialized | Initialization |
| Initialized | Holds a value | Type and access rules | Error | Replacement |
| Moved | Its value and responsibility were transferred | Error | Error | Reinitialization |

- A `let` permits one initialization per binding lifetime on each path; a Move does not reset that. State grants no permission by itself.
- A read, borrow, Copy or Move requires the Place to be Initialized on every incoming Runtime Reachability path ([§14.9.3](14-control-flow.md#1493-reachability)). Unreachable code is checked in the assumed-path state of [§14.10.3](14-control-flow.md#14103-unreachable-code); the absence of a path never makes an unusable value usable.

```kimi
var number: i32
if condition
    number = 1
else
    number = 2
inspect(number)           // Valid: both paths initialize number.

let resource: Resource
resource = makeResource()
consume(resource@move)
resource = makeResource() // Error: a let is initialized only once.
```

### 15.1.2. Construction and completeness

A **complete value** has both **construction completion** (its construction finished) and **current completeness** (every stored component is Initialized and complete). A struct's components are its base subobject and its own Fields, with completion tracked per layer; an enum's components are the active Case's payloads, and inactive Cases need no initialization. Every stored Field must be initialized; computed Properties are not components.

Only construction commits completion: the constructor phases ([§6.3](06-declarations-and-containers.md#63-constructors)), Case construction ([§6.5.2](06-declarations-and-containers.md#652-case-references)), Tuple and array construction, `noinit` ([§4.3.4](04-arrays-indexing-and-slices.md#434-noinit)) and construction that an operation contract states; a punned Place holds a complete value, and relocation keeps a value's completion ([§5.2](05-raw-pointers-and-unsafe-memory.md#52-raw-places)). No other operation commits or resets it, and an incomplete exit or an Abort never commits. A constructor commits after success is validated and cleanup finishes with the storage alive, before the value is exposed or transferred.

- A Place without construction completion (never initialized, or its whole value Moved) can be initialized only by placing a whole value; writing, reading or borrowing a part of it is an error. The only exception is the construction receiver's own stored Fields ([§6.3.4](06-declarations-and-containers.md#634-the-construction-receiver)); a nested part such as `self.inner.x` is not one of them.
- While a value is incomplete, whole-value reads, Copy, borrows, Move and exposure are errors, also through accessors that take the whole `self`.
- A Partial Move changes only current completeness. Reinitializing every missing part restores it without running a constructor; otherwise the value stays incomplete, and its Initialized parts can still be used and cleaned up. A whole-value Move transfers the construction-completion fact; a whole replacement takes the new value's fact.
- Tuple and array construction places elements in increasing index order. An element gains its initialization and responsibility when its placement completes, and the aggregate commits after all elements are placed. A transfer out of an unfinished construction cleans up the placed elements under [§16.2.1](16-scope-exit-and-destruction.md#1621-cleanup-order); nothing is rolled back.
- A fixed array needs whole initial construction ([§4.3.2](04-arrays-indexing-and-slices.md#432-initial-construction)). After `noinit`, giving elements valid values before they are read is the programmer's obligation.

```kimi
var pair: (string, i32)
// pair.0 = "a"           // Error: pair was never constructed.
pair = ("a", 1)           // Whole initialization.
let name = pair.0@move    // Partial Move: pair is incomplete.
// let all = pair@move    // Error: incomplete.
pair.0 = "b"              // Reinitializes a Move Path; pair is complete again.
let all = pair@move
```

### 15.1.3. Move Paths and Partial Move

A **Move Path** is a statically trackable path with its own initialization state and responsibility: a Field reached through statically known base-subobject paths, a Tuple element, a fixed-array element at a constant index, or a combination of these. Runtime indices, dynamic containers and user indexers never form Move Paths, and constant propagation and integer proofs add none.

**Constant index.** A constant index is one nonnegative integer literal (any base, digit separators allowed, [§2.6](02-source-and-lexical-structure.md#26-number-literals)) in optional grouping parentheses; it must fit `i32` ([§4.6.2](04-arrays-indexing-and-slices.md#462-ranges)). It forms an element Move Path of `[N of T]` only when its value `n` satisfies `0 <= n < N`; identity uses the value, so `1`, `0x1` and `(1)` name one element. `1 + 1`, `-1`, `3@isize`, names, selections and `^1` are not constant indices. An out-of-range literal forms no path but is not itself an error; its bounds check Aborts if executed ([§17.4.4](17-failure-handling.md#1744-builds-and-compile-time-evaluation)). An operation that needs a Move Path is an error when none exists. Placing a value that is not complete needs one: such a write where none exists, as to an indexed element, a Slice or Dictionary element or through `r@follow`, is an error at the write.

- An element reached through an index that forms no Move Path is Initialized only when the whole array is complete; reading, borrowing, Copying or writing it while any element is Moved or Uninitialized is an error.
- Inside an owned match Subject, selected Case payload positions are Move Paths too ([§15.1.6](#1516-match-and-for-subjects)).
- A Move Path sets tracking granularity, not permission: `@move` transfers an element, or a stored Property under [§11.2](11-properties.md#112-standard-access); a bare read Copies a Copy value.
- A Non-Copy referent reached through a borrow, or a part of it, is never Moved; use `@exchange` or `@swap` ([§15.7](#157-whole-value-updates)).
- A Field path never bypasses an intervening computed getter.

**Partial Move and `drop`.** Completeness is required immediately before every whole-value use, including a call that receives the whole value, and before a user-defined `drop` runs. An ancestor's `drop` does not forbid a Partial Move; completeness must instead be restored on every path that reaches such a point: normal completion, `return`, `try` propagation, `exit`, `continue`, `yield` and `defer` bodies. If the restoring value comes from `try`, the failure return must be able to destroy the value. Abort does not unwind. Restoration through `defer` or an inner destructor is checked in execution order, and nothing is destroyed twice.

```kimi
var items: [2 of Resource] = [Resource.init(), Resource.init()]
let i: isize = 1
let first = items[0]@move  // Partial Move: items is incomplete.
inspect(items[1])          // Valid: literal index, element 1 is Initialized.
// inspect(items[i])       // Error: a runtime index needs a complete array.
items[0] = Resource.init() // Complete again.
inspect(items[i])          // Valid.
```

```kimi
func fail() -> Never => $abort("fail")

func pathless()
    let y: i32 = 5
    var s: Array<(i32, i32)> = [(y, y)]
    s[0] = (y, fail())                // Error: an incomplete value is placed where no Move Path exists.

func complete()
    let y: i32 = 5
    var s: Array<(i32, i32)> = [(y, y)]
    s[0] = (y, y)                     // Valid.
```

### 15.1.4. Consume checks

**Consume** is the static check that a use site may perform an access operation of [§15.1.5](#1515-access-operations-and-acquisition). **Eligibility** is structural: the Place kind, ownership path, Move Path, Field declaration and `drop` restrictions supply the operation. **Legality** is per use site: access is permitted, the target is Initialized on every incoming path and complete, required receiver construction completed, no Loan conflicts, Origins are valid, and the actual ancestors allow it. Constraints prove structural facts only; unknown ones follow generic Access Effects ([§8.14](08-generics-constraints-and-contracts.md#814-generic-access-effects)). An ancestor may be incomplete when the target is Initialized, complete and located without whole-value access to that ancestor. A user `drop` can make a path ineligible, so actual ancestors are checked at each use. State, responsibility, completion and completeness are tracked across branches, loops, transfers and `defer`.

### 15.1.5. Access operations and acquisition

A **Movable Place** offers Take. A tracked Place must also be complete and reached by a trackable owned path. A raw Place, and its Fields and elements, offer Take without state tracking; completeness is the author's obligation ([§5.2](05-raw-pointers-and-unsafe-memory.md#52-raw-places), [§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places)). Owned roots, permitted inline Fields and Tuple elements, and constant-index fixed-array elements offer Take; borrowed referents, object payloads, static storage, dynamic-collection elements, other indices and hidden Property storage never offer Take; `remove` and owning iterators extract elements under their own contracts.

| Operation | Required conditions |
| --- | --- |
| Copy | Read; complete; the complete Type is Copy |
| Shared borrow | Read; complete; a valid Place and dependencies |
| Exclusive borrow | Read and Write; complete; an exclusively writable lending point (below) |
| Move | Take; for a tracked Place, complete and a trackable owned path |
| Initialize | Uninitialized; the declaration's initialization permission |
| Replace | Write; the old value can be destroyed; no dependency of the old or new value is broken |

Every operation also checks access, Origins and Loan conflicts. The first initialization of a `let` and initialization during construction are dedicated permissions, not Write or Take. A Moved `let` cannot be reinitialized, and Uninitialized storage cannot be borrowed as `uniq/T`. A generic owned value may be Moved whole without a Contract; an unknown `T` is acquired as `T`. A raw Place keeps the obligations of [§5.2](05-raw-pointers-and-unsafe-memory.md#52-raw-places) and [§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions).

**Lending rule.**

- `@move` requires a Movable Place and transfers even a Copy value: it marks the source Moved and transfers the complete Type, dependencies and responsibility. Moving a reference moves its capability, not its referent. Restoring a Moved `var` needs write permission. An owned temporary transfers without a spelling.
- A new exclusive borrow is written `@uniq` or `@objuniq`, whatever the access path, except for a Receiver Expression, which is acquired implicitly ([§7.3](07-functions-and-callable-values.md#73-receivers)), the Place of `@exchange` and `@swap` ([§15.7](#157-whole-value-updates)) and the operand of a checked cast to `objuniq` ([§13.6.5](13-operators-and-assignment.md#1365-checked-casts-and-target-completion)).
- A borrow value needs no spelling: it is Reborrowed in the mode a fixed expected Type requires, or acquired by bare acquisition, never stronger than its own mode or its path's authority. `@ref` or `@uniq` on it borrows its slot ([§13.5.6](13-operators-and-assignment.md#1356-borrow-and-reborrow)).
- Elsewhere (arguments, initializers, assignment sources, results, defaults, elements, payloads) a value is acquired by the common adaptation ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)) when the expected Type is fixed and by bare acquisition ([§3.5](03-types-and-values.md#35-copy-and-move)) otherwise. Getter results are acquired as results, never by moving hidden storage.

**Exclusive acquisition.** Exclusive acquisition, explicit or implicit, of an owned Place, an owned temporary or a reference slot borrowed with explicit `@uniq` requires its lending point ([§3.4](03-types-and-values.md#34-places-and-storage)) to be exclusively writable:

- Writable roots are a `var` local, mutable static storage, an owned temporary, the initialized own Fields of a construction receiver ([§6.3.4](06-declarations-and-containers.md#634-the-construction-receiver)) and the destruction receiver ([§16.3.1](16-scope-exit-and-destruction.md#1631-destruction-receiver)).
- A standard projection inherits its root's permission and adds the Property permissions of [§11.2](11-properties.md#112-standard-access) and the Loan restrictions.
- Storage rooted in a `let` binding or an owned-Type parameter, and an owned getter result with its inline parts ([§11.5](11-properties.md#115-getter-results)), cannot be exclusively acquired. A Closure environment binding is not an owned-Type parameter; its `let` or `var` mutability decides ([§7.7.2](07-functions-and-callable-values.md#772-captures)).

The condition applies to the borrowed storage: a referent reached through a returned reference has its own permission, and a `uniq` value held in a `let` or a parameter can still be Reborrowed exclusively.

```kimi
// describe: ref/Array<Task>; consume: Array<Task>; modify: uniq/Resource.
var tasks: Array<Task> = []
tasks.append(Task.init(1))      // Receiver: implicit exclusive acquisition.
describe(tasks)                 // Argument: shared borrow.
var first = makeResource()
// let bad = first              // Error: a bare Non-Copy Place never Moves.
let r = first@uniq              // Exclusive borrows need a spelling.
modify(r)                       // Reborrow of a borrow value in a let.
consume(tasks@move)
```

### 15.1.6. Match and for Subjects

`match E`, `for` and the term `E as x` ([§14.10.1](14-control-flow.md#14101-named-terms)) evaluate `E` once into an internal **Subject Place** by ordinary acquisition ([§3.5](03-types-and-values.md#35-copy-and-move), [§13.5](13-operators-and-assignment.md#135-explicit-operations)), except that a bare Place is borrowed in place:

| Subject `E` | Subject Place |
| --- | --- |
| A bare Place, including a standard projection of a temporary ([§3.4](03-types-and-values.md#34-places-and-storage)) | A shared borrow of the Place; when the Place stores `ref/T` or `uniq/T`, a Reborrow of that reference in its own mode, bounded to Shared by any shared layer on the path, including a layer the Place's own Type stores: a Place storing `uniq/(ref/T)` gives a shared borrow |
| Any other expression (`E@ref`, `E@uniq`, `E@move`, `E@copy`, a temporary, ...) | The value it produces |

The **Subject mode** is the access the Subject Place grants past its safe-reference layers: Shared (`ref`, `objref`), Exclusive (`uniq`, `objuniq`) or ByValue (owned). For a qualifying pair layer it is the weakest mode of the admitted cases ([§13.5.5](13-operators-and-assignment.md#1355-follow)), never ByValue; any other pair layer, such as one admitting Object Semantics, is no safe-reference layer. A shared layer anywhere on the path bounds the mode to Shared. The path includes the reference layers the Place stores. In a Closure body, a Subject mode is decided with no Call Receiver layer on a path from an environment binding ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)). The mode never depends on `var`, Copy capability, conformances or the body. An explicit borrow applies to the written slot, so `values@uniq` on `let values: uniq/Array<T>` is an error; write `values` or `values@follow@uniq`. `for` selects its iteration entry from the mode ([§14.6.2](14-control-flow.md#1462-iteration-protocol)); Patterns select Places as in [§14.8.1](14-control-flow.md#1481-patterns).

- The Subject Place is initialized before arm selection. A Property with a custom, computed or required `get` is read once, and the Subject Place is that Temporary Place, with the restriction of [§11.5](11-properties.md#115-getter-results).
- Exclusive mode, also past a pair layer, grants exclusive access only where the lending point can be exclusively acquired ([§15.1.5](#1515-access-operations-and-acquisition)); a binding or `for` entry that needs exclusive access elsewhere is an error, never a shared binding.
- During Pattern testing and guards, [§14.8.3](14-control-flow.md#1483-guards) applies. After arm selection, a borrowed Subject's Loan follows the uses of its bindings, so an arm without a live borrowed binding may replace the original Place.

**Bindings.** A guarded arm is selected only after a true guard whose cleanup completed. The selected arm's locals are initialized left to right:

| Selected Place | Value bound |
| --- | --- |
| A part of an owned Subject or iteration item | The stored complete Type `T` and its responsibility, transferred |
| Reached with shared access | `ref/T`, also for a Copy `T` |
| Reached with exclusive access | `uniq/T` |
| `_` | Nothing; the Subject keeps the responsibility |

- `let` and `var` decide only whether the local may be reassigned; on a borrowed path a `var` binding is a reassignable reference.
- Binding a whole Subject that is a bare Place binds a reference to that Place; where the Place stores `ref/E`, `uniq/E` or a qualifying pair layer `s/E`, it binds `ref/E` in a Shared Subject and `uniq/E` in an Exclusive Subject. Binding any other whole Subject takes the value that it holds as it is, a pair layer included, with its responsibility.
- Through a reference, parts are bound with that path's capability and never Moved out. Unbound parts of an owned Subject stay with the Subject. Payload Copy capability changes no binding Type.

**Lifetime.** Subject temporaries live until the construct finishes ([§3.6](03-types-and-values.md#36-temporaries)). Those of a named term, and what is left of its Subject, live until its condition ends ([§14.10.2](14-control-flow.md#14102-evaluation-transfer-and-cleanup)). A result or outward transfer value is secured first, then the arm scope is cleaned up (body bindings in reverse order), then the Subject's remaining parts are destroyed; of an enum for which the arm's Pattern names a Case, the Subject or a part of it, these are the remaining payloads of that Case alone. An outward transfer from a guard cleans guard temporaries before the Subject ([§16.2.1](16-scope-exit-and-destruction.md#1621-cleanup-order)). A borrow through a borrowed Subject depends on the referent and the original Loan, not the internal slot. A new borrow into an owned Subject's payload cannot escape the match.

```kimi
match message                        // Shared borrow; Message is Non-Copy.
    .Write(let text) => inspect(text)  // text: ref/string
    _ => ()
match counter@uniq                   // Exclusive Subject.
    .Count(let n) => n@follow += 1   // n: uniq/i32
    _ => ()

// holder.o has a computed getter returning s/Option<i32>; s is owner or uniq.
match holder.o
    .Some(let x) => use(x)           // Error: in the owner case x would be uniq/i32 into the getter result.
    .None => ()
```

## 15.2. Origins

[§3.7](03-types-and-values.md#37-origins-and-loans) gives the overview of Origins and Loans.

### 15.2.1. Origin expressions

An **Origin** is a symbolic lifetime: a name, a projection (`x.source`), `static`, or an intersection `a and b` (grammar: [§F](appendices/F-syntax-summary.md#appendix-f-grammar)). Each Origin denotes a **region**, `region(o)`: the set of program points where a borrow is valid. Type identity compares Origin bindings by their normalized symbolic form ([§15.2.2](#1522-ordering-and-intersection)); `outlives` constrains regions.

A concrete Origin (`x`, `self`) is the outer borrow Origin of a parameter, receiver or local; an abstract one (`source`) is a Type slot or an Origin declared with `origin`; a projection (`x.source`) selects a slot.

- A safe-borrow value used as an Origin denotes the outer Origin of the borrow it holds, never its storage; a borrow of its slot ([§13.5.6](13-operators-and-assignment.md#1356-borrow-and-reborrow)) has an inferred Origin. A value without an outer safe-borrow Origin is not an Origin.
- `x.source` projects the slot `source` of `x`'s Type. Local values supply Origins only inside their lexical scope, never in public signatures.

```kimi
struct View<T> {origin source}
    let data: ref{source}/T
    func get(self: ref/Self) -> ref{self.source}/T => self.data
```

### 15.2.2. Ordering and intersection

`a outlives b` requires `region(a) ⊇ region(b)`; it is reflexive and transitive, and `static` outlives every Origin. Two Origins are **equal** where each outlives the other, also through others. `a and b` is the meet: `region(a and b) = region(a) ∩ region(b)`.

Intersections are commutative, associative and idempotent, and `a and b = b` when `a outlives b` is proven ([§15.3.6](#1536-origin-inference)). They are compared after flattening, treating proven-equal Origins as one operand, and removing duplicates and every operand proven to outlive a different remaining operand; a singleton intersection is its operand. Two intersections are equal when the resulting operand sets are equal. Proofs use only the premises of the declaration being checked, the input conditions of its enclosing declarations included ([§6.1.4](06-declarations-and-containers.md#614-constraint-roles)); when two contracts are compared ([§15.3.7](#1537-contract-comparison)), each is normalized under its own declared premises. Operand order is not observable.

### 15.2.3. `static` and `Owned`

A borrow whose Origin is `static` must satisfy [§11.8](11-properties.md#118-static-storage). A new safe borrow of mutable static storage has a finite Origin ([§15.6.5](#1565-judging-origin-relations)). No `uniq` or `objuniq` reference, or `Loan` over one, has the Origin `static`: safe code alone cannot form one, and unsafe code ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) and foreign declarations must not form, take, read or return one, under any binding of their contracts' Origins. A `uniq` or `objuniq` layer, but not one that a pair binder writes, written `{static}` is an error; a slot may be bound to `static` whatever its Type stores behind it.

`Owned` is a Type Constraint for independence from non-static lifetimes, not ownership or permission to allocate. A complete Type `T` is `Owned` exactly when every Origin in **OwnedOrigins(T)** equals `static`. After expanding aliases and substituting bindings, OwnedOrigins(T) collects:

- the outer Origin and the Semantics target (referent, payload or View Target, raw pointee Type);
- all instantiated Type and Origin arguments, including unused and inherited ones ([§6.1.3](06-declarations-and-containers.md#613-inherited-environments-and-declaration-references)), but none of a Function Item or a concrete Closure;
- bases, stored Fields, payloads of every Case, Tuple components, array elements and concrete Closure captures;
- for a callable (a Function Item, a concrete Closure or a common Function Type), OwnedOrigins of the input and result Types of its call signature as instantiated, an inferred result Type included, and the Origins that an Origin clause written in the signature names; the Origins that the signature itself quantifies ([§15.3.4](#1534-names-scope-and-quantification)) are excluded. The hidden environment of a common Function Type, and the payload of a base or runtime-Contract view, were certified at erasure ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure), [§15.8.1](#1581-object-payload-erasure)).

Whether `T`, or a Type that its storage writes, meets the Constraints of its declaration has no part in this: it is judged where that Type is written. Recursive Types follow [§15.3.5](#1535-variance-loan-requirements-and-phantom-origins). Empty containers and unselected Cases do not exempt these dependencies, so `raw/ref{local}/i32` is not Owned. `a outlives static` proves `a` equal to `static`. An unproven Origin gives Unknown under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)); in an executable body a local region, such as a `var` local's, is read there as its candidate, each region that the candidate names read in turn ([§15.3.6](#1536-origin-inference)); one that no equality fixes and that has no candidate stays unproven, although an identity or a signature comparison may constrain it ([§15.6.5](#1565-judging-origin-relations)); a generic definition proves `Owned` only from its declared Constraints ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)). A proof of `Owned` makes no region equal to `static`: where the candidate is another Origin, the Constraint fails at the declaration or expression that forms the Type; where it is `static`, the region has to outlive it ([§15.6.5](#1565-judging-origin-relations)).

```kimi
func fromParameter<U>(g: ref/((U) -> i32), x: ref{g}/i32) -> i32
    let w: Option<ref{g}/U> = .None           // Valid: g's Type is well formed, and OwnedOrigins((U) -> i32) includes OwnedOrigins(U), so it outlives g's Origin.
    return 0

func writtenInput<U>(x: ref/i32, y: ref/i32) -> i32
    let w: Option<ref{x}/((ref{y}/U) -> i32)> = .None   // Error: the input Type's fixed Origin y must outlive x, and no premise gives it.
    return 0
```

**Unresolved projections.** For an unresolved projection `P.(C).A{o…}` ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), if every Origin in OwnedOrigins(P) and every Origin argument `o…` outlives `q`, then every Origin in OwnedOrigins(P.(C).A{o…}) outlives `q`. For a reference `C` to a Contract that declares or inherits an associated Type, directly or indirectly, wherever `P is C` is proven, if every Origin in OwnedOrigins(P) outlives `q`, so does every Origin in OwnedOrigins of each Type argument and every Origin argument of the bound reference `C`, including unused arguments and those inherited from enclosing declarations ([§6.1.3](06-declarations-and-containers.md#613-inherited-environments-and-declaration-references)), whether or not a projection is written; an argument need not be passed to the ancestor that declares the associated Type. Neither implication holds in reverse. A conformance determines its associated-Type binding in its path's head scope, with the associated Type's Origin parameters ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)); at a use, every Origin in OwnedOrigins of the binding and of the bound Contract reference's Type arguments, and every Origin argument of that reference, is `static`, one of those parameters, an Origin in OwnedOrigins of the conforming Type, or a meet of such Origins. The implications give Origin relations only: even with `static` for `q`, neither proves the Constraint `is Owned` of the projection or of a Type argument. In a proof of `is Owned`, a projection `P.(C).A{o…}` in the call signature of a callable's Type also counts as Owned when every Origin in OwnedOrigins(P) and every one of `o…` is `static` or quantified by the signature; where `P` is itself such a projection, the same is asked of its own subject and arguments. This proof gives no premise.

```kimi
contract K
    associate X
    func x(self: ref/Self) -> ref/Self.(K).X

func throughSubject<T is K>(t: ref/T) -> i32
    let y: ref/T.(K).X = t.x()                     // Valid: OwnedOrigins(T) outlives t's Origin, so OwnedOrigins(T.(K).X) does.
    return 0

func unrelated<T is K>(t: ref/T, b: ref/i32) -> i32
    let w: Option<ref{b}/T.(K).X> = .None          // Error: no premise makes OwnedOrigins(T) or OwnedOrigins(T.(K).X) outlive b.
    return 0
```

```kimi
contract Lender<E>
    associate View{origin a} is ref{a}/E

func lent<T is Lender<E>, E>(t: ref/T) -> i32
    let w: Option<T.(Lender<E>).View{t}> = .None   // Valid: OwnedOrigins(T) outlives t's Origin, so OwnedOrigins(E) does, which View{t} needs (§8.5.4).
    let v: Option<ref{t}/E> = .None                // Valid by the same proof: View{t} is this Type.
    return 0
```

```kimi
func keep<F is Owned>(callback: F) -> i32
    return 1

contract Items
    associate View{origin a}
    func items(self: ref/Self) -> Self.(Items).View{self}

func use<T is Items and Owned>(value: T, b: ref/i32) -> i32
    let f = func (x: ref/T) => x.items()            // The result Type is T.(Items).View{x}, and the signature quantifies x.
    let g = func [] (y: ref{b}/i32) -> ref{b}/i32 => y
    // return keep(g)                               // Error: the signature names the fixed Origin b, which is not proven static.
    return keep(f)                                  // Valid: f captures nothing, and T is Owned.
```

`Owned` is required by static storage, payload erasure into views, the environment of an erased function ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), payloads of cyclic construction ([§13.6.2](13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle)), exclusive lending through shared access ([§15.5](#155-exclusive-origins)), a value taken past a shared layer ([§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places)), declared Constraints and Contracts that refine it ([§8.7.1](08-generics-constraints-and-contracts.md#871-compiler-intrinsic-contracts)) only. It discharges no acquisition, Loan, destruction-order, unsafe or concurrency check. A failed `Owned` proof, also in a Function Type conversion ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), is a Constraint failure ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)), never a Type mismatch or an Origin relation failure.

```kimi
func see(r: ref/i32) => ()

func erasure(x: ref{static}/i32)
    var s = x
    let c = func [s] () => s
    let f: () -> ref{static}/i32 = c@move         // Valid: s's region reads as its candidate, x's static.
    see(f())
```

```kimi
func needOwned<T is Owned>(value: T) -> T
    return value@move

unsafe func example(p: raw/i32)
    unsafe
        let u = (*p)@ref
        let a = needOwned(u)                      // Error: u's Origin has no candidate, so its equality with static is not proven.
        let v: ref{static}/i32 = (*p)@ref
        let b = needOwned(v)                      // Valid: v has the Origin static; the unsafe function must guarantee its validity (§5.2.2).
```

### 15.2.4. `Transferable`

`Kimi.Transferable` is a compiler-intrinsic Contract ([§8.7.1](08-generics-constraints-and-contracts.md#871-compiler-intrinsic-contracts)), with no parameters or members. Its written name follows ordinary lookup; only the Kimi declaration has these rules. Conformance is determined structurally, never granted by a user declaration. It decides which values structured workers may receive ([§22.3.6](22-core-execution-and-foreign-functions.md#2236-structured-worker-offload)), the only worker boundary, and which immutable statics a `confined` implementation may read ([§8.11.2](08-generics-constraints-and-contracts.md#8112-confined)). It requires no `Owned`: borrows of caller storage may qualify, with their Loans kept until join. It supplies no synchronization and permits no concurrent foreign reentry.

- It visits what OwnedOrigins collects ([§15.2.3](#1523-static-and-owned)), concrete object payloads included, except call signatures: a callable counts by its captures, each with its complete Type. Empty containers and inactive Cases do not exempt their component Types.
- Any reachable `rc`, Weak of an `rc` or raw pointer refutes it, even behind `ref` or `arc`, and so do common Function Types, runtime-Contract views and base-object views.
- The only exception is the raw pointers inside the Kimi collection Types `Array`, `Dictionary`, `Slice` and `UniqSlice` and the standard iterators of [§22.2.2](22-core-execution-and-foreign-functions.md#2222-standard-adapters-and-iterators); the implementation keeps them sound under worker use. Every other raw pointer, including the internal state of `Async.Sender` and `Async.Receiver`, refutes `Transferable`; user code cannot claim the exception.
- Recursive Types follow [§15.3.5](#1535-variance-loan-requirements-and-phantom-origins); a cycle hides no excluded component. Abstract Types need premises ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)).

```kimi
func pass<T is Transferable and Owned>(value: T) -> T
    return value@move

func caller(local: ref/i32)
    let a = pass((1, "x"))                                  // Valid.
    // let b = pass(local)                                  // Error: ref{local}/i32 is not Owned.
    // let c = pass(Item.init(7)@rc)                        // Error: rc refutes Transferable.
```

## 15.3. Origin schemas, names and relations

Origins are written in braces after the layer or Type name they bind to ([§15.3.1](#1531-origin-braces)). An **Origin header** declares Origins, one `origin` for each name, as `{origin a, origin b}`: a struct's or an enum's declares the slots of the Type, and that of a callable signature Origins of the signature ([§15.3.4](#1534-names-scope-and-quantification)). A multi-slot Type names its slots in its braces, and associated Types may declare Origin parameters ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)).

### 15.3.1. Origin braces

Braces after a Semantics word or pair binder set the Origin of that borrow layer ([§3.3.2](03-types-and-values.md#332-nested-semantics-and-origin-annotations)); after a Type name they supply the slots that its own header declares; after an associated Type's name they supply its Origin parameters ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)). An entry is an Origin expression, a declaration `origin Name`, or, for a multi-slot Type, `slot: entry`. In a body, the braces of a local's Type fix a slot for Origin relations ([§15.6](#156-borrow-checking) says which Loans the local has). A bare name in an entry is a **reference** to a visible Origin, and an unbound one is an error. `origin a` **declares** the Origin `a` where [§15.3.4](#1534-names-scope-and-quantification) permits it and uses it in that entry; inside braces `origin` always begins a declaration. Braces create no Loan, extend no lifetime and perform no acquisition or conversion.

- **Layers.** A layer's braces hold exactly one entry, without `slot:`. A raw layer has no braces ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-raw-pointers-that-a-value-keeps)). On a pair binder the braces are a conditional slot, present only in the borrow cases of its admitted set ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)); an Origin of a signature's header that is written there, or one declared there, exists in every case ([§15.4.3](#1543-result-defaults)).
- **Single-slot Types.** A Type whose own header declares exactly one slot takes one entry without `slot:`: `Slice<T>{source}`.
- **Multi-slot Types.** A Type whose own header declares several slots takes `slot: entry` entries, each slot at most once, in any order: `Join{left: a, right: b}`. An unwritten slot is completed as if the braces were omitted ([§15.4.2](#1542-position-rules)). Writing the same Origin for two slots makes them equal; one that the header declares and the result alone names, or that the result declares, is caller-chosen ([§15.4.1](#1541-explicit-result-relations)).
- **Path segments.** Each segment of a path takes braces for the slots its own header declares, as in `Outer<T>{a}.Inner<U>{b}`; the count, the names and the completion of unwritten slots use those slots only. Inherited slots come from the enclosing environment or from the braces of the segment that declares them ([§9.7.2](09-names-signatures-and-access.md#972-origins-on-paths)); where the path of a Type or an expression gives a segment other than `Self` no braces for the slots that its header declares, they are omitted Origins at the path's position ([§15.4.2](#1542-position-rules)), as in a parameter `w: Outer.Own{y}`. A Contract declares no slots, so its own name takes none, as in `Outer{a}.K` for a Contract `K` of `Outer`. `Self` of a struct or enum takes braces as the Type's own name does, as in `Self{self.source}`, but an unwritten slot keeps the binding that `Self` has ([§6.1.5](06-declarations-and-containers.md#615-self)); in a Contract, `Self` takes none.
- **Associated Types.** Braces after an associated Type's name supply its Origin parameters positionally ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)); after one without Origin parameters they are an error, since a specification never rebinds its Type's Origins ([§8.5.1](08-generics-constraints-and-contracts.md#851-declaration-and-specification)).
- **Projection.** `value.source` selects a declared slot of the value's Type, peeling only consecutive safe-borrow layers, never Fields, Type arguments or raw pointers. An unknown slot is an error. A projection reads Type information only.

The Type's schema must be known at definition. Braces on a Type without own slots or on an associated Type without Origin parameters, braces on `raw`, empty braces, several entries or `slot:` for a single-slot Type, a positional entry or an unknown slot name for a multi-slot Type, a repeated slot, and a declaration where [§15.3.4](#1534-names-scope-and-quantification) permits none are errors.

```kimi
func identity<T>(value: View<T>) -> View<T>{value.source}
    return value@move

func tail<T>(values: Slice<T>) -> Slice<T>{values.source}
    return values[1..]
```

```kimi
contract Source
    associate Item

struct Cursor {origin at}
    Self is Source
    associate Item is ref{at}/i32
    public let item: ref{at}/i32
    public init(item: ref{at}/i32) => self.item = item

struct Pair {origin a, origin b}
    Self is Source
    associate Item is ref{a}/i32

struct Window {origin w}
    Self is Source
    associate Item is Cursor{w}.Item

func peek<T is Source>(value: ref/T, y: ref/i32) -> i32
    T.(Source).Item is Cursor{y}.Item
    // T.(Source).Item is Pair{y}.Item       // Error: Pair's slots are named, as in Pair{a: y, b: y}.
    // T.(Source).Item is Pair{a: y}.Item    // Error: a Constraint leaves no slot unwritten.
    return 0

func start(r: ref/i32) -> i32
    let c: Cursor{r} = Cursor.init(r)
    let d = Cursor{r}.init(r)                 // An expression path takes references only.
    return 0
```

### 15.3.2. Type schemas and storage

A struct or enum declares its own Origin slots in a header after its generic parameters: one or more declarations `origin Name`, as in `struct Pair {origin left, origin right}`. Duplicates, empty braces, bare names and redeclared names of an enclosing Type are errors. Without a header the Type has no own slots, which does not make it Owned. Groups and Contracts declare no slots. The header's order is not part of the Type's contract ([§15.3.7](#1537-contract-comparison)).

- **Names in storage** (Fields, payloads, bases) resolve to a declared slot or a visible enclosing Origin ([§15.3.4](#1534-names-scope-and-quantification)); an undeclared name is an error. Nested Types inherit enclosing slots lexically.
- **Fragments** follow [§6.1.2](06-declarations-and-containers.md#612-container-fragments), including the shared Constraints and generated members; enums cannot be split.
- **Stability.** Slot names are API ([§15.3.7](#1537-contract-comparison)). A slot that no storage uses stays a Phantom Origin ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)).
- **Storage completion.** Every stored borrow layer and aggregate slot is completed from the Type's public Origins, `static`, complete Type arguments and Origin braces; initializers never infer it, and no hidden slot is created. Outside the header of a nested signature ([§15.3.4](#1534-names-scope-and-quantification)), Fields and payloads declare no Origins; they reference the Type's public Origins. Remaining Origin well-formedness conditions of stored Types (Fields, payloads and the base Type), expressed in terms of the declaring Type's slots and abstract Types, are published as part of its well-formedness. They are assumed in its declaration and proven at each use after substitution. This includes the substituted Origin well-formedness conditions that a stored Type itself publishes, the base Type's included. The conditions of a conformance's bound reference and associated-Type bindings belong to the conformance ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)).

```kimi
struct Renamed<T> {origin buffer}
    let data: ref{buffer}/T
    let other: ref{souce}/T             // Error: souce is not declared.

func forward<T>(value: Renamed<T>) -> Renamed<T>{value.source}   // Error: Renamed has no slot source.
    return value@move
```

```kimi
struct R<T> {origin b}
    public let d: ref{b}/T

struct S {origin a, origin c}
    public let d: ref{a}/ref{c}/i32                 // Valid: c outlives a is published as S's well-formedness.

func fieldUse(o: ref/i32, x: ref/i32) -> i32
    let w: Option<R<ref{o}/i32>{x}> = .None         // Error: R's well-formedness needs o outlives x, which is not proven here.
    return 0

open struct Holder<T>
    public let t: T
    public init(t: T) => self.t = t@move
struct Heir<T> {origin z} : Holder<ref{z}/T>        // Valid: the base's condition, OwnedOrigins(T) outlives z, is published as Heir's.
    public init(t: ref{z}/T) : base(t) => ()
func baseUse(o: ref/i32, x: ref/i32) -> i32
    let w: Option<Heir<ref{o}/i32>{x}> = .None      // Error: as for R.
    return 0
```

### 15.3.3. Declaration-attached relations

An **Origin clause** `a outlives b` ([Appendix F](appendices/F-syntax-summary.md#f8-origins)'s `OriginRelation`) states one relation; several clauses are conjunctive, and there are no chains, disjunctions, negations or runtime tests. No clause writes an equality: `a outlives b` and `b outlives a` together state it ([§15.2.2](#1522-ordering-and-intersection)). The clauses of a function, an accessor or a Type are in its leading region ([§7.5](07-functions-and-callable-values.md#75-function-constraints)), those of a function requirement, a required accessor or an associated Type are indented under the declaration; every name must be visible there. A Property, an enum Case and a local take none: the clauses of the Type or of an accessor and the local's braces state the relation.

The definition of a function or Type is checked for every admitted binding, and each use proves the substituted premises; of the relations that name an Origin which a conformance clause declares ([§15.3.4](#1534-names-scope-and-quantification)), it proves only what follows from them between other Origins.

A closed condition that depends on no declaration parameter is a definition-time obligation; a false one is an error.

```kimi
struct Ends {origin a, origin b}
    a outlives b
    public let first: ref{a}/i32
    public let last: ref{b}/i32
        // a outlives b                 // Error: a Field takes no clause; an enum Case takes none either.

func rename {origin p} (slot: uniq/ref{p}/i32, x: ref/i32) -> uniq{slot}/ref{x}/i32
    p outlives x
    x outlives p                        // p and x's Origin are equal, as the invariant position needs.
    // p == x                           // Error: a clause has no `==`.
    return slot
```

### 15.3.4. Names, scope and quantification

A bare name in Origin braces or in an Origin clause only references an Origin. A declaration `origin a` introduces `a` ([§15.3.1](#1531-origin-braces)); each name is declared once in its scope, and within that scope references may precede the declaration. A **named callable signature** is a function's, constructor's, explicit accessor's, function requirement's or Property requirement's; a **nested signature** is an anonymous function's, a Function Type's or that of a `Callable`. An Origin that a named callable signature declares, or the header of a nested one, is universally quantified, per call in a nested signature, also when it appears only in the result, as in `func empty<T> {origin s} () -> Slice<T>{s}`. The Contract reference of a conformance clause (`Self is C` in a Type, [§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), its path included, and a local's annotation may declare Origins too. No Origin is named `origin`, and a value so named is no Origin; `self` may be declared where no receiver is visible. An Origin clause is a premise in every Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)), also where an Origin that it names belongs to a pair layer that is no borrow in the case, and a use proves it there. In such a case the Origin is still one of the declaration's, a fixed Origin in its body ([§15.6.5](#1565-judging-origin-relations)): only the layer that is no borrow gives no relation of it, while its clauses and the other Types that name it do, and a meet that names it keeps it ([§15.2.2](#1522-ordering-and-intersection)). So `d outlives (c and m)` proves `d outlives c` there only where `m outlives c` is proven. Specializations and inherited stored accessors keep the original contract; a specialization or override header references the inherited names and declares none ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract)).

The **Origin header** of a callable signature stands right before the `(` of its inputs, behind the Name, the generic parameters or the Capture List where there are any. A specialization and an override have none: their original declares the Origins ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract)).

The Name of an input, a receiver's `self` included, **reaches** its outer layer where that is written with `ref`, `uniq`, `objref` or `objuniq`, or is an `s/U` that is such a layer since `s` admits one Semantics ([§13.5.5](13-operators-and-assignment.md#1355-follow)), as `{x}`, and a slot of its own struct or enum Type, also behind consecutive safe-borrow layers, as `{x.source}` ([§15.2.1](#1521-origin-expressions), [§15.3.1](#1531-origin-braces)). It reaches no other place: no outer layer of an original `s/T`, whose Origin has no name ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)), or of any other pair, no deeper layer, no Type argument, Tuple or array element, and no Origin argument of an associated Type. The Type of an input may name an Origin through the Name of another input, but never in a circle: neither its own Name nor that of an input whose Type leads back to it. Where two layers or slots of one input, or of inputs that would name each other, share an Origin, the header declares it.

**Superfluous declarations.** An Origin that the header of a callable signature declares is an error in these cases, which are read from the declaration alone, by the places where its name stands for it; what a specialization or an override names does not count.

1. It stands in no input and not in the result.
2. It stands in the inputs exactly once, at a place that the input's Name reaches, or would reach if the input had one. The input omits it there, and `{x}` or `{x.source}` stands for it wherever else the input is visible; an input of a Function Type without a Name gets one for that.
3. It stands in the inputs exactly once, at another place where an Origin may be omitted ([§15.4.2](#1542-position-rules)), and nowhere else in the declaration, its result, clauses, Constraints and body included. The input omits it.

No place of case 2 or 3 is an operand of a meet, or one where the omission means another Origin: inside a nested signature in the input, where it is that signature's own; a slot written on `Self`, which keeps the binding of `Self` ([§15.3.1](#1531-origin-braces)); the outer layer of an original `s/T`, which keeps its own ([§15.4.2](#1542-position-rules)); and the `value` of a stored Property's setter ([§11.6](11-properties.md#116-property-types-and-origins)). Nor is a layer that a pair binder writes, or a slot behind one, a place of case 2, whatever the binder admits: `x: s{a}/Card` and `x: s/View{a}` keep their declaration.

```kimi
struct Prices
    public let milk: i32
    public init(milk: i32) => self.milk = milk

func milkOf(p: ref/Prices, name: ref/string) -> ref{p}/i32 => p.milk@ref
// func milkOf {origin a} (p: ref{a}/Prices, name: ref/string) -> ref{a}/i32 => p.milk@ref   // Error: p's Name says it.

func first {origin a} (shops: ref/Array<ref{a}/Prices>) -> ref{a}/i32 => shops[0]@follow.milk@ref
                                                                      // Valid: no Name reaches an element.
func clearAll {origin a} (listeners: uniq/Array<(ref{a}/string) -> ()>) => listeners.clear()
                                                                      // Valid: `(ref/string) -> ()` is another Type, new for each call.
func note {origin a} (list: uniq/Array<ref{a}/i32>, p: ref{a}/Prices) => list.append(p.milk@ref)
                                                                      // Valid: two inputs share a.
func same<s/T> {origin a} (x: s{a}/T, n: ref{static}/i32) -> ref{a}/i32   // Valid: where s is owner, x is no borrow.
    s is owner or ref
    return n
// func count {origin a} (list: ref/Array<ref{a}/i32>) -> isize => list.length                // Error: `ref/Array<ref/i32>` means the same.
// func add {origin a} (x: i32, y: i32) -> i32 => x + y                                       // Error: a stands nowhere.
// func inner(x: ref/ref{x}/i32) -> i32 => 0                                                  // Error: x names its own Origin; `{origin a} (x: ref{a}/ref{a}/i32)` ties the layers.
```

| Declared in | Visible in |
| --- | --- |
| A named callable signature, in its header or its Types, also inside its Function Types | Its signature, the nested ones in it included, its clauses and its body, in any order |
| The Origin header of an anonymous function | Its signature, the nested ones in it included, and its body |
| The Origin header of a Function Type or of a `Callable`'s signature | That signature, the nested ones in it included |
| A struct or enum header (a Type slot) | Type declaration. A base clause brings no slot name of the base into the derived struct; in an inherited member the base path gives what stands for them |
| An associated-Type declaration or specification (an Origin parameter) | Its right-hand side, formation Type and clauses ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)) |
| A conformance clause's Contract reference | Type declaration, nested Containers included; for a conditional conformance, that conformance with its `when` list and its implementation block ([§8.8.1](08-generics-constraints-and-contracts.md#881-conditions-and-implementation-blocks)) |
| A local's annotation, also inside its Function Types | Its Type and the following scope, but not the local's own initializer, as for its Name ([§9.3](09-names-signatures-and-access.md#93-local-scopes-and-contextual-names)) |

Constraints other than a conformance clause, Fields, a Property's Type, payloads, base clauses, parent lists, alias targets, expressions, and the right-hand side and formation Type of an associated Type declare no Origins; they reference visible ones, and a nested signature in them may have a header. An associated Type's own Origins are the parameters of its family ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)). What an accessor's signature declares is not visible in its Property's Type.

- Lookup searches scopes inside out and stops at the first scope with an Origin-context candidate; a same-scope conflict between value and Origin roles is an error, and a wrong-role match never falls back outward. Bare Fields are no candidates, inside a method neither: a bare Name finds a slot of the Type there, never a Field, and `{self.source}` selects a slot through the receiver ([§15.3.1](#1531-origin-braces)). Type-parameter names are a separate namespace.
- A declared Origin cannot hide a visible Origin, parameter or local. For this rule a local is visible not only after its declaration ([§9.3](09-names-signatures-and-access.md#93-local-scopes-and-contextual-names)) but also in its own annotation, where a lookup does not find it, so it bars no Origin of a nested function declared before it or inside its initializer. The converse is allowed: a local may have the Name of an Origin visible before it, and a parameter that of a visible Origin that its own signature does not declare. The rule holds for a nested signature's header too, and the Name of an input of a nested signature may be a visible Name that its own header does not declare: inside the signature it is the input. Duplicate declarations are errors, but mutually invisible names may repeat (the declarations of two conditional conformances). Except for locals, resolution does not depend on declaration order.
- A conformance whose Contract reference names an Origin that a conformance clause declares is declared for every choice of it that the relations of the declaration allow. A member's signature that names it holds for every such choice too, and each call of the member chooses one. Where the conformance's `when` list names the Origin too, that condition is about the same choice: the one at which a use asks for the Contract reference, or the one that a call of a member of the implementation block makes. In storage, the base Type included, and in any other Constraint of a Type's header or Constraint region, a nested Type's included, such an Origin is valid only where the relations make it equal to a public Origin; any other is a hidden Origin there, an error ([§15.3.2](#1532-type-schemas-and-storage)).
- Of the names around it, a named nested function, in its signature, defaults, Constraints and body, uses in Origin expressions only those that a named callable signature or a Type, its conformance clauses included, declares: none of an outer local or its annotation, of a `for` or Pattern binding, or of a Closure's header, parameter or written capture entry ([§7.7.2](07-functions-and-callable-values.md#772-captures)), whatever Origin stands behind the name. For a document-local function a top-level binding is an outer local ([§6.1.1](06-declarations-and-containers.md#611-source-root-and-nested-containers)). A name so used is a fixed Origin of the nested function, not a new universal one, and captures nothing at run time; the Type of a function value of the nested function names those Origins, but the value carries no Loan in them, and for Loans each call has Origins of its own in their place ([§15.6](#156-borrow-checking)). The nested function is a definition and no nested signature (below): what its signature and clauses need of these Origins is its own premise, which each use of the function proves and the declaration alone does not ask of the body around it ([§15.6.1](#1561-origin-relations-and-well-formedness)).

```kimi
// Source and Cursor as in §15.3.1.
func check<T is Source> {origin k} (value: ref/T, y: Option<ref{k}/i32>) -> i32
    T.(Source).Item is Cursor{k}.Item              // The header declares k; a Constraint only names it.
    // T.(Source).Item is Cursor{origin n}.Item    // Error: a Constraint declares no Origin.
    let z: Option<ref{k}/i32> = y                  // The body sees k.
    return 0

// The omitted Origin is new for each call.
func apply<F is Callable<(ref/i32) -> i32>>(call: ref/F, x: ref/i32) -> i32
    return call(x)

// func named<F is Callable<(ref{origin k}/i32) -> i32>>(call: ref/F) => ()   // Error: as above.

contract Keeper<T>
    func keep(self: ref/Self, value: T) -> i32

struct Holder<T is Source> {origin h}
    T.(Source).Item is Cursor{h}.Item
    Self is Keeper<ref{origin n}/i32>              // Declared for every n.
    public let w: ref{h}/i32
    // public let v: ref{n}/i32                    // Error: n is a hidden Origin.
    public func keep(self: ref/Self, value: ref{n}/i32) -> i32 => value@follow

contract Lens
    associate View{origin n} is Cursor{n}          // The family declares n.
    // associate Item is Cursor{origin n}          // Error: a right-hand side declares no Origin.
    func read(self: ref/Self) -> Self.View{self}
```

```kimi
// Cursor as in §15.3.1.
func outer(p: ref/i32) -> i32
    let r = p
    func same(v: ref{p}/i32) -> ref{p}/i32 => v                   // Valid: p is a parameter of outer.
    // func make(v: ref{r}/i32) -> Cursor{r} => Cursor.init(v)    // Error: r is a local of outer.
    func make(v: ref/i32) -> Cursor{v} => Cursor.init(v)          // Valid: make's own signature gives the Origin.
    let some = func () -> i32
        func low(v: ref{p}/i32) -> i32 => v@follow                // Valid: outer's p. With the list [p], p is the Closure's: an error.
        return low(p)
    return same(r)@follow + make(r).item@follow + some()
```

**Nested signatures.** The Origins that a nested signature's header declares, and those that its inputs omit ([§15.4.2](#1542-position-rules)), a slot that written braces leave unwritten included, are its per-call Origins, unless an expected call signature supplies the omitted one ([§7.7.1](07-functions-and-callable-values.md#771-syntax-and-inference)); the input's Name means that one where it reaches the place. Every other Origin that it names, also as a projection's Origin argument, is `static` or belongs to a declaration or a signature around it and is fixed for every call; so is one that the braces of a Function Type declare with `origin`, which belongs to the enclosing declaration (a named signature, a conformance clause or a local's annotation), while those of an anonymous function's Types declare none. The inputs of a Function Type may have Names, each of them or some, used or not; they are treated as the Names of an anonymous function's parameters ([§7.7.1](07-functions-and-callable-values.md#771-syntax-and-inference), [§9.3](09-names-signatures-and-access.md#93-local-scopes-and-contextual-names)), are no labels and are no part of the Type ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)). Two inputs of one signature have different Names. A nested signature has no Origin clause. Results have their own elision ([§15.4.3](#1543-result-defaults)): `(Option<ref/i32>) -> Option<ref/i32>` returns `static`. Inner per-call Origins cannot escape their binder. A nested signature's result Type, written or inferred, is a Type of the declaration that contains it: it must be well-formed where it occurs, for every choice of its per-call Origins, under that declaration's premises and the well-formed inputs of the nested signature (where several paths give or may give a conformance there, only what each gives, [§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)) and of every nested signature around it, and an input gives only what it needs outside the nested signatures in it. In a Type that a conformance publishes for, a condition that those premises and inputs do not give, and that is not on a per-call Origin, is published by the conformance instead ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)). The result Type's well-formedness is never a premise of the containing body. Elsewhere, a relation among the enclosing Origins that none of these gives is declared with an Origin clause; a relation of a per-call Origin must follow from the inputs of the signature that quantifies it.

```kimi
func run(test: (Option<ref/i32>) -> bool) -> bool
    let one: i32 = 1
    return test(.Some(one@ref))   // Valid: the nested Origin is new for each call.

func clearBoth(names: uniq/Array<ref/string>, tags: uniq/Array<ref/string>)
    let empty = func [] (list: uniq/Array<ref/string>) => list.clear()
    empty(names)
    empty(tags)                   // Valid: a second call, with a second nested Origin.
    let add = func [] (list: uniq/Array<ref{item}/string>, item: ref/string) => list.append(item)   // Valid: the list's Origin is item's.
    // let bad = func [] (list: uniq/Array<ref/string>, item: ref/string) => list.append(item)
                                  // Error: item's Origin and list's nested one are independent.
```

```kimi
func useView<T>(x: View<T>, callback: (View<T>{x.source}) -> ())
    callback(x@move)

func narrow(q: ref/i32, r: ref/i32, make: () -> Option<ref{r}/ref{q}/i32>) -> ref{r}/i32
    q outlives r                  // Required: make's result needs q outlives r (Error without it).
    return q                      // Valid by the clause, never by make's Type.

func use(source: uniq/i32, bound: ref/i32) -> i32
    source outlives bound
    func pass(value: uniq{bound}/i32) -> uniq{bound}/i32 => value
    let child = pass(source)      // bound is a fixed Origin of pass, and an Origin of use's signature.
    child@follow = 42
    return child@follow           // `return source@follow` is valid too: child has an Origin of its own, which bound only bounds, and is not used again (§15.6).
```

```kimi
struct U {origin a}
    public let x: ref{a}/i32
    public init(x: ref{a}/i32) => self.x = x

func nested(p: ref/i32) -> i32
    let c1 = func [] (x: ref/i32, y: U{x}) -> i32 => 0                    // Valid: y's slot is x's per-call Origin.
    let c2 = func [] {origin a} (x: Option<ref{a}/i32>, y: Option<ref{a}/i32>) -> i32 => 0   // Valid: one per-call Origin.
    // let c3 = func [] (x: Option<ref{origin a}/i32>) -> i32 => 0        // Error: a declaration stands in the header.
    let f: (x: ref/i32, y: ref/i32) -> ref{x}/i32 = func [] (a: ref/i32, b: ref/i32) -> ref{a}/i32 => a   // Valid: Names are no part of the Type.
    // let g: (x: ref/i32, y: ref/i32) -> ref{x}/i32 = func [] (a: ref/i32, b: ref/i32) -> ref{b}/i32 => b   // Error: g's result comes from x.
    return 0
```

### 15.3.5. Variance, Loan requirements and Phantom Origins

**Variance.** A safe borrow is covariant in its outer Origin. `uniq`, `obj`, `objuniq` and `raw` are invariant in their target; every other Semantics is covariant in its target, because `ref`, `objref`, `rc` and `arc` grant no mutation ([§15.6.2](#1562-place-overlap-and-conflicts)). In declaration variance the original `s/T`, with Origin braces or not, counts as covariant whatever its binder admits, because it carries the argument `W`'s own layers ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)), which give the variance; an `s/U` for another `U` ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)) has no such argument. Every other pair layer, and the original in a generic body, is invariant in its target when the admitted set of its binder ([§8.3.4](08-generics-constraints-and-contracts.md#834-semantics-admitted-set)) contains one of these invariant Semantics, and covariant otherwise. Function parameters reverse polarity. A concrete Closure Type's instantiation Origins and Type arguments take their variance from their occurrences in its call signature ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)) and, beside these, in the Types of its captures, which count as Fields do: equal occurrences keep their variance, and one named at different variances or not in the signature is invariant; a Function Item Type's instantiation Origins and Type arguments are invariant. A Type derives its variance from its storage and, for a struct, its virtual slots. There are no variance annotations.

**Virtual slots.** For variance alone, each virtual slot that a struct declares contributes as a stored Function Type with the original's signature without its receiver parameter, whose Origin stays a per-call one. The rules of Input premises, below, also apply to the Origin premises that the original's Origin clauses and the well-formedness of its result give its body. Every Type parameter and Origin that a Constraint of the original or of an enclosing `when` names, at any depth, with `Self` written out and an enclosing declaration's included, occurs invariantly. Where that Constraint names no Origin that each call of the original chooses, only the quantification of its Type parameters' arguments is invariant: each Function Type in such an argument, at any depth, keeps its per-call Origins, also where another declaration passes its own parameter on there; an override seen through a base view runs on an object whose complete Type is `Owned` ([§15.8.1](#1581-object-payload-erasure)). An inherited slot contributes through the base Type; an override adds no occurrence. These rules preserve the contract of the implementation that the Dynamic Type selects ([§6.4.3](06-declarations-and-containers.md#643-calls-and-conditional-slots)).

**Projections.** An associated-Type projection that Type identity makes one with another Type, by a selected binding or by a premise ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), has that Type's variance. Where only unresolved projections are identified with each other, each is invariant in its own subject and arguments, but between two identical ones these positions yield no Origin relation. Where an associated Type has an equivalent ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises), **Equivalents**), both sides of a fit are read as the same equivalent, with its Origin positions and variance. Any other is invariant in its subject, its bound Contract's arguments and its Origin arguments. Where an instance of a declared Type resolves a projection that the declaration stores, the instance takes the variance of the Type stored there; in every other respect variance is one per declaration (Fixed points and Phantom Origins, below). The declaration itself is checked from its own premises alone ([§8.15.1](08-generics-constraints-and-contracts.md#8151-universal-verification)). For Loans ([§15.6](#156-borrow-checking)), a projection that a declaration's storage names, itself or by a Type that it names, the signature of a callable included, counts as one more Type argument of it, standing where the storage names it, unless it names an Origin that such a signature quantifies: the Type that the projection is at the value's Type, its raw layers counted as a Field's (Phantom Origins, below), or, where it stays unresolved there, an abstract Type of its own, in which its Origin arguments stand too. What it names, its subject, the arguments of its Contract and its Origin arguments, stands there too.

**Input premises.** Variance preserves the Origin premises that a call signature's inputs supply to its body. Each such premise `L outlives R` contributes a covariant occurrence of `L` and a contravariant occurrence of `R` in that signature. Equality contributes both directions. When `L` is a meet, the premise counts only as one premise `a outlives R` for each operand `a` of `L` ([§15.3.6](#1536-origin-inference)). Premises that hold unconditionally, including `a outlives a`, `static outlives a` and `a outlives (a and b)`, contribute no occurrences; a premise holds unconditionally exactly when the solver rules of [§15.3.6](#1536-origin-inference) prove it from no premises, neither itself nor any other. A meet `R` remains one end, and each of its operands takes `R`'s occurrence. These occurrences combine with all other occurrences under the ordinary variance rules. The premises include the inputs' well-formedness conditions ([§15.6.1](#1561-origin-relations-and-well-formedness)) and the declared Origin relations of their Types after substitution ([§15.3.3](#1533-declaration-attached-relations), [§15.6.4](#1564-calls)), including those supplied through Type parameters. A premise supplied by an argument of one of the declaration's own Type parameters contributes no occurrence if it is already required for that argument's own well-formedness or by its declared Origin relations when the instance is formed. The same rule applies to common Function Types and the call signatures of concrete Closure Types.

**Fixed points.** Variance, Phantom status, OwnedOrigins, `Transferable` and the published Origin conditions, a Type's ([§15.3.2](#1532-type-schemas-and-storage)) and a conformance's ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), are computed once per declaration (Phantom status and the conditions once per admitted Semantics case of its pair binders), in terms of its own Type parameters and slots, never by expanding instantiations. Each is the least fixed point from the bottom value (unused, Phantom, empty set, no exclusion, no condition), the conditions, a conformance's for each of its paths, as [§8.3.3](08-generics-constraints-and-contracts.md#833-recursion-and-finality) states, so recursive Types, including non-regular ones such as a Field `rc/Nest<(T, T)>?`, terminate.

**Phantom Origins.** A slot is **Phantom** when no chain of stored Fields, including slots of nested Types bound to it, reaches a stored safe reference or a `Loan<T>` Field. It keeps its dependency, and Loans as [§15.6](#156-borrow-checking) states, but grants no validity, Copy or access. What a raw layer points to is no stored content, so a slot that only such pointees name is Phantom. But code may write through a pointer that a value keeps. So in [§15.6](#156-borrow-checking) and its subsections, a raw layer that the declaration of a Field or a payload element writes, or that a projection written there stands for, counts as a `uniq` layer for each Origin and Type that stands behind it, whatever the other Fields show; where it stands past a shared layer, they stand past that layer. A raw layer that stands only in a Type argument of the value's own Type, such as the `raw/T` of a `Kept<raw/T>`, does not count ([§15.6](#156-borrow-checking)). A Type argument counts as stored where its generic declaration stores the Type parameter it binds: such a chain passes through the argument only where a chain of that declaration reaches the parameter, and there it reaches the argument's Origins that this occurrence of the parameter keeps (`s{b}/T` keeps `b` in place of the argument's outer Origin, [§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)). Variance stays one per declaration: a slot that is Phantom in every admitted case, and a Type parameter that the declaration stores nowhere, is invariant, unless such a chain reaches it in a stored Function Type's signature; then it takes its variance like any other slot (Variance, Virtual slots and Input premises, above). A virtual slot is not storage for determining Phantom status and does not by itself remove the invariance of a Phantom slot.

**`Kimi.Loan<T>`** is a zero-sized compiler-managed struct that expresses a dependency without storage. `T` must be a borrow Type with outer `ref`, `uniq`, `objref` or `objuniq`. A `Loan<T>` Field counts as storing a `T` for all slot properties and for the obligation of [§15.5](#155-exclusive-origins); it is Copy when `T` is, has no address and grants no access. `Loan<T>.init(value: T)` is safe and keeps the borrow's dependency; destroying it ends only its own responsibility. The Field also stands for storage that the value that holds it reaches by a raw pointer and whose Places no Type shows: a borrow of any Type that is given out through a borrow of that value, `{self}`, counts as formed through that borrow ([§15.5](#155-exclusive-origins)); given out under that value's own slot Origin, `{self.a}`, it does not, and the code that forms it answers for its exclusivity and for its storage ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)). `Slice<T>` ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)), `UniqSlice<T>` (invariant, [§4.8.4](04-arrays-indexing-and-slices.md#484-views-and-uniqslice)) and `Array<T>` ([§4.5](04-arrays-indexing-and-slices.md#45-array-ownership)) take slot properties from their own rules; `Weak<S>` counts as storing an `S` ([§3.2.2](03-types-and-values.md#322-weak-references)) and `Dictionary<K, V>` as storing a `K` and a `V` ([§4.9](04-arrays-indexing-and-slices.md#49-dynamic-collections)). `ArrayIterator<T>` and `ArrayUniqIterator<T>` ([§22.2.2](22-core-execution-and-foreign-functions.md#2222-standard-adapters-and-iterators)) count as storing a `Loan<ref{source}/T>` and a `Loan<uniq{source}/T>`, `DictionaryIterator<K, V>` and `DictionaryUniqIterator<K, V>` the same with `(K, V)` for `T`, and `SliceIterator<T>` its `Slice<T>`; `source` is the Origin slot of each.

```kimi
struct Window<T> {origin source}        // Covariant in T and source.
    let loan: Loan<ref{source}/T>
    let data: raw/()

struct Node<T> {origin a}
    let value: ref{a}/T
    let next: Option<rc/Node<T>{a}>     // Recursion adds nothing; a is covariant.

struct Callback {origin input}          // Contravariant in input, a Phantom slot only call's parameter names.
    let call: (ref{input}/i32) -> i32

struct Reader<T>
    let call: (T) -> i32

struct Feed {origin f}                  // Contravariant in f, a Phantom slot only Reader's call parameter reaches.
    let reader: Reader<ref{f}/i32>

struct Marker<T>
    let count: i32

struct Tagged {origin a}                // Invariant in a, a Phantom slot no chain reaches.
    let marker: Marker<ref{a}/i32>

open struct Sink<T>                     // Invariant in T: last gives a covariant occurrence, accept's parameter a contravariant one.
    public let last: Option<T>
    public init() => self.last = .None
    public virtual func accept(self: objref/Self, value: T) -> () => ()

func narrowed(v: objref/Sink<ref{static}/i32>, x: ref/i32) -> ()
    let s: objref/Sink<ref{x}/i32> = v         // Error: an override written for static would receive x as a static reference.
    s.accept(x)
```

```kimi
struct Holder<s/T> {origin a}
    s is owner or uniq
    let item: s{a}/T                // a is Phantom in the owner case only.

func cached(h: Holder<i32>{static}) => ()                    // Valid: the owner case stores no reference.
func lent(h: Holder<uniq/i32>{static}) => ()                 // Valid, but no such h exists (§15.2.3).
```

### 15.3.6. Origin inference

Inference variables are placed only at unresolved positions, constrained by variance, relations and uses.

| Position | Candidate |
| --- | --- |
| Covariant | Unless fixed by equality, the meet of all upper bounds |
| Invariant | The proven equality; otherwise the covariant, else the contravariant candidate |
| Contravariant | A lower bound proven to outlive every other lower bound |

**Positions.** Variables connected by a cycle of `outlives` relations are equal and solved as one. For a per-call Origin of a callable signature in a call or a contract comparison, a position's polarity is the direction of the bound it gives: a position that gives an upper bound is covariant and an input position that gives a lower bound is contravariant; a result reverses the bound, so its contravariant positions are covariant. A lower bound that a result gives makes no variable contravariant; a variable at no covariant or contravariant position takes the covariant candidate, else the contravariant candidate. A variable at both covariant and contravariant positions is solved as invariant. A variable's positions are only those at which the declaration, call, contract comparison or other expression that introduces it places it; a later use, also one that names the variable, gives it bounds and no position ([§15.4.4](#1544-locals-and-independent-type-expressions)). A variable's positions are counted in each Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)): a pair layer's outer Origin is a position only in the cases where its binder is a borrow ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)), while the variance of a declared Type's slots stays one per declaration ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)).

**Applications.** Where one side of a fit is an application of an associated Type that has no equivalent ([§8.2.3](08-generics-constraints-and-contracts.md)), its Origins are equal to those of the application that the other side's Type is, or, where it is none, of the only application that a premise makes one with a Type through which the fit holds. Applications whose Origins are proven equal count as one.

**Candidate.** A variable that no equality fixes takes its candidate from its row using only bounds of that row's kind; an invariant one uses its upper bounds, or its lower bounds where the upper ones give no candidate. A variable has a candidate in a Semantics case where its row gives one from bounds that lead, each variable met followed by the bounds of its own row in turn, to a fixed or finite Origin ([§15.6.5](#1565-judging-origin-relations)) or to `static`; this does not depend on the variable that it bounds. The candidate is formed from the bounds as recorded: a bound that is another variable stays that variable, whose own candidate is read in turn (variables solved as one being one); where reading in turn comes back to a variable whose candidate is being read, every variable on that reading cycle (variables solved as one counting as one) takes its own candidate, in which a bound that is another of them stays that variable, its candidate not read in turn, and is neither a proven lower bound nor one of the other lower bounds that a contravariant candidate is proven to outlive, so no candidate depends on the order of reading. A lower bound that shares a reading cycle with the variable it bounds gives that variable's candidate nothing, even where it leads to a fixed or finite Origin or to `static`; a variable that no other bound of its row gives a candidate has none, and is read as what its row forms from such lower bounds as recorded (**No candidate**, below). A region that a call has fixed is read as the value the call fixed ([§15.6.4](#1564-calls)), also where that value is only what it is read as without a candidate. A `let` local's region has only the candidate its declaration fixes ([§15.4.4](#1544-locals-and-independent-type-expressions)): a bound that a later use gives it takes no part there, nor in the candidate of a variable that a cycle makes it one with, unless its own declaration makes the two equal ([§15.6.5](#1565-judging-origin-relations)). In the body that declares the local, outside a contract comparison made there ([§15.3.7](#1537-contract-comparison)), a bound that is that region is instead its candidate, if it has one.

**What a bound gives.** An enum Case without a payload, qualified or with a leading dot, records no bound beyond the Origins that its qualifier's Type keeps ([§6.5.2](06-declarations-and-containers.md#652-case-references)). In each admitted Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)), a bound that is a region without a candidate, save the one that **Lower bounds in an executable body** names last, gives the candidate nothing, and so does a meet of such regions alone. In a meet that is an upper bound, such an operand gives nothing as well: the other operands give the candidate, as which a `let` local's region is read in its own body too ([§15.6.5](#1565-judging-origin-relations)). A relation with a meet on its right, in normal form ([§15.2.2](#1522-ordering-and-intersection)), bounds none of the meet's operands. Where a nested body reads the variable as that candidate, or the variable is a region of a `let` local or of a call, the operand must outlive the candidate too: after `let t = e`, where e's outer Origin is `(x and o)` and x has no candidate, a Closure that captures t reads its region as o, and x must outlive o. For the region R of a `let` local, R's contravariant candidate must be proven to outlive each lower bound that R's declaration records, also one that gives nothing, which counts as recorded, not as what it is read as (**No candidate**). Two do not count: a region without a candidate from which the relations of R's declaration alone, own relations left out, lead on (**Lower bounds in an executable body**), and a region, a `var` local's included, that shares a reading cycle with R. Each case keeps its own bounds and the premises of its proofs ([§15.6.5](#1565-judging-origin-relations)). A relation of a callee's contract that holds unconditionally as declared, such as `static outlives a` ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)), gives no bound. Where the well-formedness of a borrow layer or a condition that a declared Type publishes from its storage asks a relation of every Origin in the OwnedOrigins of a Type ([§15.2.3](#1523-static-and-owned)), each of them after substitution is an upper bound; the OwnedOrigins of a Type that stays abstract are one bound together.

**What is only checked.** Every bound of a variable, a meet as a whole, is checked against its candidate; one that gives nothing, or that the variable's row does not use, never establishes one. These rules form candidates only: in every case, each relation that names a region still bounds that region's own candidate and must hold, and no region is replaced by `static` or another Origin.

**No candidate.** A variable without a candidate is a local region in an executable body ([§15.6](#156-borrow-checking)), never replaced by `static`; elsewhere an annotation is needed. Where its row has bounds and none gives anything, it is read as what the row forms from them as recorded, if it forms one, as if that were its candidate: after `let t = e`, where `e` is a local initialized with `.None`, t's region is e's, in a nested body both are the same fixed Origin, without a premise ([§15.6.5](#1565-judging-origin-relations)). To another variable's candidate it still gives nothing. A variable solved from its lower bounds, other than a `let` local's region, has in an executable body only the lower bounds that the next rule names; a region without a candidate is none of them, so it is not read as that region. In this section, a stored Property's declaration initializer and a parameter's default ([§7.2.3](07-functions-and-callable-values.md#723-default-evaluation)) each count as an executable body of their own for the inference variables they introduce. Inference is judged after overload selection and never makes a candidate inapplicable.

**Lower bounds in an executable body.** There the lower bounds of a variable solved from its lower bounds, other than a `let` local's region, are instead every fixed Origin, finite Origin and meet that the body's relations lead to from it through the inner nodes of a chain, a meet once for each choice of its operands ([§15.6.5](#1565-judging-origin-relations)); a meet that then names the variable itself is none of them, nor is the Origin of an inferred result ([§15.8.2](#1582-closure-dependencies)). An inferred region that such a variable outlives, such as a `var` local's with a candidate, is only an inner node there: it gives neither itself nor its candidate, which it gives as an operand of a meet alone ([§15.6.5](#1565-judging-origin-relations)); where the body's relations lead on from it to that candidate ([§15.6.5](#1565-judging-origin-relations)), the candidate is reached as any other Origin. There, two lower bounds of a contravariant candidate are ordered as the solver below proves from the premises and these two rules alone. A fixed Origin outlives a finite one whose bound is that body ([§15.6.5](#1565-judging-origin-relations)). Where one of the two is a region without a candidate, alone or as an operand of a meet, the body's Proven relations ([§15.6.5](#1565-judging-origin-relations)), with the premises, also prove the one they lead from to outlive the other; they are no premise, and never prove a relation between fixed Origins ([§15.6.1](#1561-origin-relations-and-well-formedness)). A `let` local's region has, besides the lower bounds that its declaration records, those that the relations of its declaration alone, own relations (below) left out, lead to as above, in place of the body's relations; a recorded region without a candidate from which the declaration's relations lead on is only an inner node. From a call's fresh region, the body's relations lead on through the call's result only at an Origin where its fit gives a bound (below); through the arguments they lead on as above. Where they lead from such a region without a candidate to none of the bounds of this rule, but to an inferred region outside the call that has a candidate, the region stays itself, an inferred region, as an operand of the candidate that the other bounds of another fresh region of that call give.

**Contract comparison.** A contract comparison ([§15.3.7](#1537-contract-comparison)) is solved in each admitted Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)) alone, from the positions, bounds and premises of that case. An Origin clause counts in every case, also where an Origin that it names belongs to a pair layer that is no borrow in the case ([§15.4.3](#1543-result-defaults)). The lower bounds of a per-call Origin of the implementation there, also in an executable body, are those recorded and every fixed Origin and meet that the comparison's relations lead to from it through other per-call Origins, a meet once for each choice of its operands ([§15.6.5](#1565-judging-origin-relations)). Where a position gives such an Origin no bound, its pair layer being no borrow in the case or the Origin an operand of a meet, the fixed Origin or meet that the requirement has at that position joins its upper bounds, for the forming of candidates alone, if the premises of the case prove it to outlive every fixed Origin and meet among those lower bounds. Where the contravariant row gives such an Origin no candidate, the covariant row is used. One that neither row gives a candidate is, in a comparison made in an executable body, a local region of that body (**No candidate**), one for each comparison and not one for each call of the value. A chain ([§15.6.5](#1565-judging-origin-relations)) through a local region ends at a per-call Origin of the required signature as at a fixed Origin.

**Equalities of a local declaration or call.** In a local declaration, an equality that follows from the Origin conditions that the declared Types in its written or inferred Type, those in a projection's subject and arguments included, publish ([§15.6.1](#1561-origin-relations-and-well-formedness)) after substitution, taken together, fixes the corresponding inference variable. Except in a projection that counts as one outside it ([§15.6.1](#1561-origin-relations-and-well-formedness)), a declared Type in a nested signature's input gives none: its conditions are premises of that signature ([§15.3.4](#1534-names-scope-and-quantification)). In particular, a slot required to outlive `static` is equal to `static` ([§15.2.3](#1523-static-and-owned)). A call's fresh regions are fixed in the same way by the callee's substituted Origin relations and the conditions that the declared Types in its instantiated parameter and result Types, those in a projection's subject and arguments included, publish ([§15.6.4](#1564-calls)). These relations, and the well-formedness of the borrow layers in those parameter and result Types, the own relations of a Type argument (below) aside, also give bounds to the fresh regions that they name, by the rules above (**What a bound gives** included), and so does, beside the arguments, the fit of the call's result to a fixed expected Type ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)), at each Origin of that Type but one inferred for what takes the result: for the Type of a local that the call initializes, for an enclosing call, for a common Type ([§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type)) or for an inferred result ([§15.8.2](#1582-closure-dependencies)). At an Origin so inferred, neither the result nor a later use of it gives them a bound, except where the call is not independently typable and is checked against that expected Type, as a source, an argument or a part of a literal ([§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type), [§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds), [§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes)): there the candidate that the Origin has without this call joins the bounds of the fresh region fitted to it, for the forming of candidates alone, if it is proven to outlive every other lower bound of that region. An Origin relation that a Constraint needs because it identifies two Types or compares the arguments of a Contract reference other than `Callable` ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) fixes no variable, makes no two variables one and takes no part in a candidate; it is judged on the solution that the other relations give ([§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability)). Where [§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises) makes it a relation of an executable body, it is judged with all the others of that body ([§15.6.5](#1565-judging-origin-relations)): a region with a candidate, a `var` local's included, is read in it as that candidate, each region that this names in turn, and then has to outlive it ([§15.6.5](#1565-judging-origin-relations)), and one without stays an inferred region, through which it forms chains with the others. The own relations below are those of every Type that has inference variables of its own, such as a local's Type, a common Type ([§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type)) or a Type argument of a call, inferred or explicit ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)); what the callee itself writes, such as the layer `ref{q}/T` in `Inv<ref{q}/T>`, gives none. A borrow layer's own well-formedness ([§15.6.1](#1561-origin-relations-and-well-formedness)), in whatever Type, fixes no variable, and a cycle that only it closes passes no equality from one variable to another. In such a Type, a relation of a borrow layer's own well-formedness, or an Origin condition that a declared Type there publishes ([§15.3.2](#1532-type-schemas-and-storage)) other than in such an equality, is an own relation of that Type if it mentions an inference variable introduced for it. Whether a variable has a candidate in a Semantics case, and from its upper or its lower bounds, what it gives another's candidate and what it is read as without one, is determined without own relations, also where they close a cycle; such a cycle merges no variable without a candidate with another for candidate formation. Own relations then join the candidate's bounds of the same side by the rules for bounds above; if the row then gives none, the candidate of the remaining bounds stays. Each own relation is checked against the candidates or, where there is none, judged on the inferred regions ([§15.6.5](#1565-judging-origin-relations)). A well-formedness relation in a local's Type that mentions no such variable contributes bounds to candidate formation under the ordinary rules for uses of existing Origins ([§15.4.4](#1544-locals-and-independent-type-expressions), [§15.6.5](#1565-judging-origin-relations)). Here a variable that an equality fixes is the Origin it is fixed to, and a nested signature's input gives none of these relations, with the exception above. These relations stay obligations: all relations of the declaration or call, including those from the initializer or the arguments, must hold with the variable so fixed. A later use establishes no such equality for the declaration ([§15.4.4](#1544-locals-and-independent-type-expressions)).

```kimi
func needOwned<T is Owned>(value: T) -> () => ()

struct Kept {origin s}
    Self is Copy
    s outlives static
    public let p: Option<ref{s}/i32>
    public init(p: Option<ref{s}/i32>) => self.p = p

unsafe func keptBorrow(p: raw/i32)
    unsafe
        let h = Kept.init(.Some((*p)@ref))
        needOwned(h)                              // Valid: Kept publishes s outlives static, so h's slot is static; the unsafe function must guarantee the borrow's validity (§5.2.2).
        needOwned(Kept.init(.Some((*p)@ref)))     // Valid: the call's region is fixed in the same way.
```

```kimi
struct D {origin s}
    public let v: ref{s}/i32

func wellFormedOnly(q: ref/i32, w: ref/i32) -> i32
    let b: (Option<D{origin y}>, Option<ref{y}/ref{q}/i32>) = (.None, .None)
    let e: Option<ref{y}/i32> = .Some(w)           // Valid: q outlives y alone gives y no candidate, and w outlives y holds on its inferred region.
    return 0

func layerJoins {origin c} (w: ref/ref{c}/i32, u: ref/ref{c}/i32) -> i32
    let y: ref/ref{u}/i32 = w                      // Valid: w gives y's outer Origin the bound {w}, and the layer's bound {u} joins it: {w and u}.
    return 0

func ownCycle(x: D, p: ref/i32) -> i32             // C as in perCase.
    let b: (D{origin w}, Option<C{origin k}>, Option<ref{w}/ref{k}/i32>) = (x@move, .None, .None)
                                                   // The layer needs k outlives w: k has no candidate, so it gives w's nothing.
    let e: Option<ref{w}/i32> = .Some(p)           // Error: w is x.s, and p outlives x.s is not proven.
    return 0

func laterPosition(a: ref/i32) -> i32              // C as in perCase.
    var k: Option<C{origin v}> = .None             // v is at a contravariant position only.
    let g: Option<ref{v}/ref{a}/i32> = .None       // A later use: the upper bound a, and no position.
    let d = func [k@move] (w: ref{a}/i32) -> ref{v}/i32 => w   // Error: v has no lower bound, so no candidate, and a outlives v is not proven.
    return 0
```

```kimi
struct Step<T>
    public let run: (T) -> T
    public init(run: (T) -> T) => self.run = run@move

func step<T>(run: (T) -> T) -> Step<T> => Step<T>.init(run@move)

func argumentLayer(w: ref/i32) -> i32              // needOwned as above.
    let v = w
    let s = step(func [] (x: ref/ref{w}/i32) -> ref/ref{w}/i32 => x)   // The layer in T alone gives T's outer Origin no candidate; step<ref/ref{w}/i32>(..) is the same.
    let o = step(func [] (x: ref/ref{static}/i32) -> ref/ref{static}/i32 => x)
    // needOwned(o@move)                           // Error: for the same reason, o's outer Origin is not proven static.
    return s.run(v@ref)@follow@follow              // Valid: the use decides.
```

The solver uses exactly these rules: reflexivity; transitivity; `static` outlives every Origin; substitution of equal Origins; the laws of [§15.2.2](#1522-ordering-and-intersection); the implications of [§15.2.3](#1523-static-and-owned); `a outlives (a and b)` and `b outlives (a and b)`; and `(a and b) outlives c` exactly when `a outlives c` and `b outlives c`. A meet on the right is never split into separate requirements, but `x outlives a` proves `x outlives (a and b)`. Entailment does not depend on the order or repetition of premises and forms no Origin beyond the queried expressions, the premises and their subexpressions. Unknown is distinct from Refuted and is decided under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)).

```kimi
func choose<T>(x: ref/T, y: ref/T) -> ref{x and y}/T
    return x                                 // Valid: x outlives (x and y).

// later(w: ref/i64) -> (ref{w}/i64) -> i32: {w} is covariant; both positions give an upper bound.
```

```kimi
struct C {origin s}
    public let call: (ref{s}/i32) -> i32
    public init(call: (ref{s}/i32) -> i32) => self.call = call@move

func perCase<s/T> {origin z} (hr: C, v: Option<s{z}/T>) -> i32
    s is owner or ref
    z outlives hr.s
    var b: (C{origin x}, Option<s{x}/T>) = (hr@move, v@move)    // v gives z outlives x where s is ref.
    let d = func [b@move] (w: ref{x}/i32) -> ref{z}/i32 => w   // Error: where s is owner, x's candidate is hr.s, and hr.s outlives z is not proven.
    return 0
```

```kimi
func newest {origin q} (own: ref{q}/i32, other: Option<ref{q}/i32>) -> ref{q}/i32 => own
func first {origin b} (own: ref/i32, other: Option<ref{b}/i32>) -> ref{own and b}/i32 => own

func noOther(value: ref/i32) -> ref{value}/i32
    let other: Option<ref/i32> = .None                          // other's region has no candidate.
    let best = newest(value, other)                             // It gives q nothing, as `.None` written here does: best is {value}.
    let get = func [best] () -> ref{value}/i32 => best          // Valid.
    let same = first(value, other)                              // It gives (own and b) nothing either: same is {value} too.
    let getSame = func [same] () -> ref{value}/i32 => same      // Valid.
    return get()

func nearOther(value: ref/i32) -> ref{value}/i32
    let near: i32 = 3
    let other: Option<ref/i32> = .Some(near@ref)
    let best = newest(value, other)                             // q's candidate is the meet of value and the borrow of near.
    let get = func [best] () -> ref{value}/i32 => best          // Error: the borrow of near is not proven to outlive value.
    return get()
```

```kimi
func pick<s/T> {origin a0, origin q} (w: ref/i32, v: s{a0}/T) -> ref{q}/i32
    s is owner or ref
    w outlives q
    a0 outlives q
    return w

func perCaseCall<s/T> {origin a} (w: ref/i32, v: s{a}/i32, x: ref/i32) -> i32
    s is owner or ref
    x outlives a
    let t = pick<s/i32>(w, v@move)                // Where s is owner, v gives a0 no bound, so nothing shortens q: t is {w}.
    let e: Option<ref{t}/i32> = .Some(x)          // Error: where s is owner, x outlives w is not proven.
    return 0
```

```kimi
struct H {origin a}
    public let n: i32
    public init(x: ref{a}/i32) => self.n = 1

struct Stored
    public let n: i32 = H.init($abort("x")).n    // Valid: the call's region is a local region of the initializer.
```

### 15.3.7. Contract comparison

Well-formedness is a definition premise and a use-site obligation ([§15.6.1](#1561-origin-relations-and-well-formedness)). Slots have declaration-bound identity.

- **Equality** compares normalized structure, quantification, conditions, bindings and guarantees, each side normalized under its own premises. Origin spelling alone distinguishes neither overloads nor specializations. Slot names are API; a header's slot order is not. An associated Type's Origin parameter order is API.
- **Compatibility** admits every call the requirement allows and gives at least its result guarantees. Required universal Origins are rigid; only the implementation's instantiable call Origins may be solved, in each admitted Semantics case ([§15.3.6](#1536-origin-inference)). Inputs are checked as `required <: implementation` and results as `implementation <: required` ([§3.8](03-types-and-values.md#38-type-relations-and-operations)), and implementation conditions are proven from the requirement's premises, in a conformance from those of its conformance scope ([§8.8.2](08-generics-constraints-and-contracts.md#882-verification-and-use)), except as [§15.6.1](#1561-origin-relations-and-well-formedness) judges a comparison made in an executable body. Receivers, environments, authority and Loans are checked separately, in every admitted Semantics case.

```kimi
func use(p: ref/i32, q: ref/i32) -> i32
    let h = func [] (o: Option<ref/i32>) -> i32 => 0           // o's inner Origin w is a per-call Origin (§15.3.4).
    let k: (Option<ref{p}/i32>) -> i32 = h@move                // Valid: w is solved as p.
    let f = func [] (o: Option<ref{p}/i32>) -> i32 => 0
    let g: (Option<ref/i32>) -> i32 = f@move                   // Error: g's omitted Origin is new for each call, f's is p. Write `{p}`, or no Type.
    let s: (Option<ref{q}/i32>) -> i32 = func [] (o: Option<ref{p}/i32>) -> i32 => 0
                                                               // Error: q outlives p is not proven (fixed Origins).
    return 0
```

```kimi
contract Src
    associate V{origin p}

struct Fr
    Self is Src
    associate V{origin p} is ref{p}/i32

func take<K is Src, s/T> {origin q} (a: s{q}/T) -> i32
    s is owner or ref
    K.(Src).V{q} is Copy
    return 1

func same<K is Src, s/T> {origin q} (a: s{q}/T, b: ref/i32) -> i32
    s is owner or ref
    K.(Src).V{q} is ref{b}/i32
    return 1

func use(y: ref/i32) -> i32
    let f: (i32) -> i32 = take<Fr, owner/i32>               // Valid: q has no candidate, so it is a region of use's body.
    let g: (i32, ref/i32) -> i32 = same<Fr, owner/i32>      // Error: q is one region, and g's input has a new Origin for each call.
    let h: (i32, ref{y}/i32) -> i32 = same<Fr, owner/i32>   // Valid: the region is y's Origin.
    return f(1) + f(2)
```

```kimi
contract Picker
    func pick<s/T> {origin q} (value: s{q}/i32, other: ref/i32, note: Option<s/T>) -> ref{q and other}/i32
        s is owner or ref

struct First
    Self is Picker
    public init() => ()
    public func pick<s/T> {origin q} (value: s{q}/i32, other: ref/i32, note: Option<s/T>) -> ref{q and other}/i32
        s is owner or ref
        return other                       // Valid: q is the requirement's q. Where s is owner, nothing bounds q from above, but the requirement's q outlives (q and other) and is the candidate (§15.3.6).
```

Origins add no runtime arguments or lifetime tags; the only ones that show at run time are the per-call Origins in a runtime identity ([§3.3.1](03-types-and-values.md#331-object-views-and-identity)) or a static storage key ([§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)).

## 15.4. Origin completion and elision

A contract is completed once, at definition: inherited complete Types are kept, names resolved, Origin braces and relations normalized, and the remaining omitted positions completed by the rules below. A named function's contract is never inferred from its body.

### 15.4.1. Explicit result relations

For an ordinary callable's aggregate result slots:

1. Keep established complete or inherited bindings and positions fixed by a reference in braces.
2. An Origin that the header declares, or the result with `origin`, is universally quantified, subject to the explicit Origin clauses, also where the result alone names it.
3. Apply result elision ([§15.4.3](#1543-result-defaults)) to each remaining unwritten slot independently. If a slot has no default, the declaration is an error and needs an explicit Origin. Slots that should share a default write it, as in `Join{left: self, right: self}`.

Well-formedness alone, a relation that the slot's own Type declares included, neither completes an omitted slot nor makes it universal: with `s outlives static` in `struct Q {origin s}`, the Type `(ref/i32) -> Q` is an error, and `(ref/i32) -> Q{static}` is valid.

### 15.4.2. Position rules

After aliases, grouping and redundant owner prefixes are normalized, an omitted Origin of a safe-borrow layer or aggregate slot, including a slot that a multi-slot Type's braces leave unwritten, is completed by its position; a raw layer states no Origin, so none is completed for it ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-raw-pointers-that-a-value-keeps)).

| Position | Omitted Origin |
| --- | --- |
| Input or receiver, wherever its signature stands: its outer borrow layer, each unresolved aggregate slot, each nested borrow layer | An independent Origin each: universal in a named callable's signature, per-call in a nested one ([§15.3.4](#1534-names-scope-and-quantification)) |
| Function result; the header Type of a computed Property ([§11.4](11-properties.md#114-computed-properties)) or of a Property requirement ([§11.9](11-properties.md#119-contract-property-requirements)), as its getter's result | [§15.4.3](#1543-result-defaults); a function's omitted whole result Type is Unit |
| Local | Inferred ([§15.4.4](#1544-locals-and-independent-type-expressions)) |
| Field, payload, base clause, alias target, Constraint, conformance clause, an associated Type's right-hand side or formation Type; each outside a nested signature | Must be complete from explicit information |
| Static storage | Requires `Owned` and [§11.8](11-properties.md#118-static-storage); shared layers and aggregate slots default to `static`; an exclusive layer is an error |
| Accessor, specialization or override | The inherited contract first ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract)); for the `value` of a stored Property's setter, the storage Type ([§11.6](11-properties.md#116-property-types-and-origins)) |
| Adaptation Target, test or cast target, except the per-call Origins of a Function Type in it | From the operand ([§13.5.1](13-operators-and-assignment.md#1351-forms-and-adaptation-targets), [§13.6.5](13-operators-and-assignment.md#1365-checked-casts-and-target-completion)); in `@raw/U` as [§5.4](05-raw-pointers-and-unsafe-memory.md#54-addresses-and-conversions) states |
| Type argument written in a Case Pattern's qualifier, an enclosing Container's included, outside a nested signature | The one at the same position of the matched Type ([§6.5.2](06-declarations-and-containers.md#652-case-references)) |

The path of a Contract reference has no completion ([§9.7.2](09-names-signatures-and-access.md#972-origins-on-paths)).

Input completion recurses through Type arguments, Tuple and array elements and Semantics targets, not through Fields, complete Types or callable boundaries; distinct inputs, slots and layers stay independent. Constructors keep the Type's result contract. An original `s/T` ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)) keeps its bindings, and a reconstructed `s/U` keeps conditional slots ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)).

```kimi
func isFive(x: Option<ref/i32>) -> bool      // Valid: the nested layer gets an independent Origin.
    return match x
        .Some(let v) => v@follow == 5
        .None => false

func store(target: uniq/(ref/i32), value: ref/i32)
    target@follow = value                    // Error: two independent Origins; write `uniq/ref{value}/i32`, or declare one and relate them with an Origin clause.
```

### 15.4.3. Result defaults

Each remaining omitted result Origin is completed independently:

1. With a borrowed receiver (`ref/Self`, `uniq/Self`, `objref/Self` or `objuniq/Self`, at any position; `self: Self` and `rc/Self` are none), use its outer Origin alone, for every omitted layer and slot of the result.
2. Otherwise, with direct borrowed inputs (`s/T` and `s/U` alike, in the cases where `s` is a borrow) whose outer Origins the declaration's premises, the well-formedness of its result apart ([§15.4.1](#1541-explicit-result-relations)), prove equal ([§15.2.2](#1522-ordering-and-intersection)), use that Origin. Where two of them are not proven equal, the signature must write the result's Origin, as in `ref{x}/T`, `ref{x and y}/T` or `s{o}/U`; an input of a Function Type or of a `Callable` signature gets a Name for that ([§15.3.4](#1534-names-scope-and-quantification)). Only a Function Type in the target of a runtime test or a checked cast, which writes no Origin ([§13.6.4](13-operators-and-assignment.md#1364-runtime-is-tests)), uses the meet of them all; one that stands in a Type argument of a specialization's header, or in the header of a specialization or an override for a Type parameter of the original or a projection over one, has the Origin that the Type argument gives ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract)). The Origins of nested layers and aggregate slots are never used.
3. Otherwise a shared layer defaults to `static`, and an exclusive layer needs an explicit contract.
4. Otherwise an aggregate slot defaults to `static` only when every input Type is provably `Owned` (true with no inputs); else it needs an explicit contract.

These rules read an input by the Type that it is: a projection with a selected binding ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) is that binding. Where the binding is still to be inferred ([§8.5.5](08-generics-constraints-and-contracts.md#855-inference)), the default is the one that its value gives, so a result with this default is evidence for a binding of the same definition only where every value gives the same one: `v: Option<Self.Y>` leaves a shared layer of the result `static` whatever `Y` is, `v: Self.Y` does not.

Where rule 1 applies, a declaration whose body returns a borrow of an argument's storage formed through a raw pointer ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) must write that argument's Origin in its result: the omission names the receiver alone, and no check sees the difference.

Conditional direct-borrow inputs are evaluated in every admitted Semantics case. In each case only the inputs that are direct borrows in that case contribute their outer Origins: a conditional direct-borrow input contributes none in a case where its binder is not a borrow, even where its Type writes one (`a: s2{q}/i32`). The Origin so written and the Origin clauses that name it still exist in that case ([§15.3.4](#1534-names-scope-and-quantification)). Elision never adds an `Owned` Constraint. For `func f<T>(x: ref/T?) -> ref/T`, `x` is not a direct borrowed input, so the result is `static`. Where two inputs are direct borrows in one of these cases with Origins not proven equal, the Origin that rule 2 then requires is written for every case. The Origin of an input `s/T` has no name ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)): a signature whose result names it declares it in its header, as in `{origin q} (a: s{q}/T)`.

```kimi
func first<T>(x: ref/T) -> ref/T => x                 // {x}
func choose<T>(x: ref/T, y: ref/T) -> ref{x and y}/T => y      // ref/T is an error: x and y have different Origins.
func call(f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32, x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => f(x, y)   // (ref/i32, ref/i32) -> ref/i32 is an error too.
func same<T>(x: ref/T, y: ref{x}/T) -> ref/T => y              // {x}
func view<T>(x: ref/T) -> View<T> => makeView(x)      // source: x
func invalid<T>(x: View<T>) -> View<T> => x@move      // Error: the result needs an explicit Origin, as in View<T>{x.source}.

struct Prices
    var values: Array<i32> = [1]
    public init() => ()
    public func find(self: ref/Self, name: ref/string) -> ref/i32 => self.values[0]@ref   // {self}: the caller may change name while it uses the result.

func pq<s2/U> {origin q} (a: s2{q}/U, b: ref/i32) -> ref{q and b}/i32   // ref/i32 is an error: where s2 is ref, a and b have different Origins.
    s2 is owner or ref
    return b

func second<s/T, U> {origin o} (a: s/T, b: s{o}/U) -> s{o}/U            // s/U is an error: where s is ref, a and b have different Origins.
    s is owner or ref
    return b@move

func alone<s2/U> {origin q} (a: s2{q}/U) -> ref/i32                     // {q} where s2 is ref; static where s2 is owner
    s2 is owner or ref
    return $abort("no value")
```

### 15.4.4. Locals and independent Type expressions

A local's declaration fixes its Type and inference variables; later uses constrain them without reopening inference, and later assignments must fit the same contract. An Origin that its annotation declares ([§15.3.4](#1534-names-scope-and-quantification)) is one of these variables. One declared in an input of the innermost Function Type around it counts as a `var` local's region ([§15.3.6](#1536-origin-inference), [§15.6.5](#1565-judging-origin-relations)), for a `let` too. For the Origins inferred for a `let` local's Type, the assignments that initialize it count as its initializer. Unresolved obligations are decided under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)); uncertainty never becomes an invented `static` or an erased dependency. A Type written in an expression, an initializer included, takes references only, outside the header of a nested signature. An Origin that it omits outside a nested signature ([§15.3.4](#1534-names-scope-and-quantification)), an adaptation target ([§13.5.1](13-operators-and-assignment.md#1351-forms-and-adaptation-targets)) and a Case Pattern ([§6.5.2](06-declarations-and-containers.md#652-case-references)), a slot that its braces leave unwritten included, is a region of the local, `let` or `var`, where it is an Origin of that local's own Type; every other one is inferred and read as a `let` local's ([§15.6.5](#1565-judging-origin-relations)), also in the initializer of a `var`. To name an Origin of an expression's Type, give the value a local and declare the Origin in its annotation, as in `let c: Outer<T>{origin o}.Inner<U> = …`. Leading function clauses cannot name body Type occurrences.

```kimi
func either(first: bool, a: ref/i32, b: ref/i32) -> ref{a and b}/i32
    let chosen: ref/i32       // Inferred from both assignments, as from `if first => a else => b`: {a and b}.
    if first
        chosen = a
    else
        chosen = b
    return chosen             // Valid.

func eitherNear(first: bool, a: ref/i32) -> ref{a}/i32
    let near: i32 = 3
    let chosen: ref/i32       // Inferred: the meet of a and the borrow of near.
    if first
        chosen = a
    else
        chosen = near@ref
    return chosen             // Error: the borrow of near cannot outlive a.
```

Ordinary storage keeps complete Types, and with them their Loans, through acquisition, Move, Copy, calls and destruction, with no blanket `Owned` requirement; heap placement never extends a referent's lifetime.

## 15.5. Exclusive Origins

An exclusive borrow is unique because of the conflict rules ([§15.6.2](#1562-place-overlap-and-conflicts)) and Reborrow containment ([§15.6.3](#1563-reborrowing-and-region-splitting)), not because of its Origin. Hence a `uniq` result Reborrowed through an exclusive receiver must lie within that receiver's Origin; a violation is an error.

The signature `(self: uniq/Self) -> uniq{self.source}/T` is valid, but a body cannot satisfy it by Reborrowing a stored Field through `self`: such a Reborrow is contained in `self`'s Origin, so returning it is an error at the return. Raw storage splitting implements this signature with an unsafe `uniq` borrow of a raw Place ([§15.6.3](#1563-reborrowing-and-region-splitting)).

```kimi
struct View<T> {origin source}
    let data: ref{source}/T

    func get(self: ref/Self) -> ref{self.source}/T
        return self.data          // Copy of the stored reference keeps source.

struct UniqView<T> {origin source}
    let data: uniq{source}/T

    func getUniq(self: uniq/Self) -> uniq{self}/T
        return self.data          // Reborrow through self; self stays borrowed.

    func intoUniq(self: Self) -> uniq{self.source}/T
        return self.data@move     // Consumes the view, so the capability is not reused.

    func detach(self: uniq/Self) -> uniq{self.source}/T
        return self.data          // Error: a Reborrow through self stays within self.
```

**Exclusive lending through shared access.** Safe code forms no exclusive borrow past a shared layer ([§15.6.2](#1562-place-overlap-and-conflicts)). Where a body with an unsafe context, or a foreign function, lends storage exclusively from an input, a call receiver ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)) included, through a shared layer (ref, objref, rc or arc), the referent Type of the exclusive borrow must be Proven Owned ([§15.2.3](#1523-static-and-owned)). This is an obligation of the code that forms the borrow ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)): the compiler does not check it, and no contract is an error by it, since a signature does not show whether its body lends such storage or a borrow supplied independently. The obligation applies also to storage lent through a borrow held in a result or written value. An exclusive borrow supplied independently of that shared access is unaffected. A body lends a borrow when it gives the borrow, or a value that keeps its Origin, to its result, to **storage the body does not own**, which it reaches through a parameter, a capture or static storage, or to a call. It lends storage from an input through a shared layer when the exclusive borrow refers to a Place of storage that a value reached from that input past a shared layer ([§15.6.2](#1562-place-overlap-and-conflicts)), also through a raw pointer, answers for: that value's own Places, a handle's payload, or storage it owns through a raw pointer ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-raw-pointers-that-a-value-keeps)), whose values only code acting for it ends or takes and which only such code releases. The pointer through which the borrow is formed, and the write authority that an operation contract gives that pointer ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)), change nothing: a Place of such storage to which a foreign function returns a pointer is still lent from the input, and an exclusive borrow is supplied independently of the shared access only when no such value answers for its storage, as for storage reached from an exclusive input through no shared layer, storage the body owns, or storage that no value owns.

```kimi
// grant(cellar: raw/u8) -> raw/u8 is a foreign import whose operation contract gives a new Place of cellar, readable and writable until cellar is released.
struct Cells {origin a}
    let cellar: raw/u8
    let first: ref{a}/i32

    func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32   // The declaration is valid. The body lends a slot from the shared self, and ref{self.a}/i32 is not Proven Owned: it breaks this obligation and condition 5 of §5.2.1.
        unsafe
            let p: raw/ref{self.a}/i32 = grant(self.cellar)@raw/(ref/i32)
            Raw.initialize(p, self.first)
            return (*p)@uniq             // grant's write authority exempts nothing.

    func slotOf(self: ref/Self, w: uniq/ref{self.a}/i32) -> Option<uniq{self and w}/ref{self.a}/i32>   // Valid: w is supplied independently of the shared self.
        return .Some(w)

    func slotUniq(self: uniq/Self) -> uniq{self}/ref{self.a}/i32   // Valid: lent through the exclusive self.
        unsafe
            let p: raw/ref{self.a}/i32 = grant(self.cellar)@raw/(ref/i32)
            Raw.initialize(p, self.first)
            return (*p)@uniq
```

## 15.6. Borrow checking

A **program point** is a position immediately before or after an operation. A static Field's storage ([§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)) is a Place root like a local ([§15.6.2](#1562-place-overlap-and-conflicts)); non-standard accessors are call boundaries. Local regions are inferred, signature Origins denote universal regions, and `static` is the maximum region.

**Loans.** A **Loan** has a Place, named by its access path ([§15.6.2](#1562-place-overlap-and-conflicts)), and a mode, `ref` or `uniq`. It is identified by its Borrow site and Semantics case ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)): every execution of one site in one case forms the same Loan. Implicit Borrows (Receiver Expressions, argument adaptations, comparison inspections, capture entries) have the site of their operation; the Borrows of a default evaluated at a call ([§7.2.3](07-functions-and-callable-values.md#723-default-evaluation)) are identified by that call and the default's operation. The Loans a body receives through its parameters' Origins have no access path in it; they are checked where the body is called, against what the call may reach ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use)) and its effects on static storage ([§15.6.4](#1564-calls)). A Loan's **anchor** is the lending point of the borrow that creates it ([§3.4](03-types-and-values.md#34-places-and-storage)). A Loan is **anchored in static storage** when its access path starts there and passes no dereference ([§15.6.2](#1562-place-overlap-and-conflicts)).

- **An Origin keeps its Loans.** The Loan of a Borrow is in the Borrow's own Origin, and every Origin relation of the body ([§15.6.5](#1565-judging-origin-relations)) passes Loans on: with `a outlives b`, each Loan in `a` is in `b` too, so equal Origins have the same Loans; a meet has those of its operands. A value put into a part that a Type stores at a meet of its own slots gives its Loans to each operand, for the part is read with the Loans of all of them; a value that a call takes at a meet gives them to what stands at the same meet, a result for one, and else only along the relations of the call ([§15.6.4](#1564-calls)). A relation holds from its operation on, so a Loan that enters `a` later enters `b` too. Only where `b` takes a value or a Borrow at a covariant position does `b` get just the Loans that `a` has at that moment; the Origins of an abstract Type that is not proven `Copy` stand at no such position, for the Type may hold an exclusive reference ([§15.6.2](#1562-place-overlap-and-conflicts)); for Loans, those of one that is proven `Copy`, an unresolved projection included, have the variance of the position where the Type stands, while a comparison of Types keeps a projection invariant ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)). A declared relation, one that a Type declares by an Origin clause or by a nested body ([§15.6.5](#1565-judging-origin-relations)) included, holds on between the own Origins of the call that asks for it ([§15.6.4](#1564-calls)), which the braces of its callee's path only bound, a `drop` included. Between the own Origins of a value it is required, but passes none, nor does the well-formedness of the value's Type. Nor does one pass any at the construction of an enum's Case, qualified or with a leading dot, which must satisfy the enum's declared and published relations but only puts its payloads into a value, as a Tuple literal does its elements. An `init` is a call and passes them. One that a local's annotation states by a reference in braces only bounds the local's own Origins. A name that the annotation declares denotes the own Origin at the position that carries `origin`; its other occurrences in the annotation only bound theirs, except that all its occurrences in one callable's Type are one Origin (below). A relation that fails passes none. Nothing else passes a Loan on, neither what a Type can hold nor what a body does.
- Into an argument or a receiver a call passes no Loan, then or later, at an Origin that stands in it only in the target of a shared layer. This is judged for each argument alone, in its own Type after its adaptation ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)); one that gets the Loan is enough. Each way to the Origin that the Types show through storage, by inline parts, elements (of a fixed array, an Array, a Dictionary, a Slice or a UniqSlice), own steps, borrow layers ([§15.6.2](#1562-place-overlap-and-conflicts)) and the raw layers of Fields and payload elements, each of which counts as a `uniq` ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)), passes a `ref`, an `objref`, an `rc`, an `arc` or a Slice before any `uniq`, `objuniq` or UniqSlice, so a call puts nothing new there. A slot or Type argument to which the Fields show no way through storage stands where the value that has it stands, unless the declaration's Fields, followed through the slots and Type arguments of their Types, name it only in the signature of a callable. A `Loan` counts as the borrow that it names, and a pair layer in each Semantics case as the layer that it is there. An Origin that stands anywhere else too gets the Loan. The signature of a Closure stands where the Closure stands, so behind a shared layer it is no such place; that of a Function Type, whose environment was Owned at its erasure ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), or of a Function Item, which has none, is one only if it gives a value at an Origin that each call of it chooses; what a callable inside that signature gives goes to the function called and is no value that the signature gives; a virtual slot alone is none. The Origins of an abstract Type stand where that Type stands and are judged there as any other: past a shared layer the argument gets no Loan at them, but the call's own Origins for that Type do and pass it on, as do those for the Type of a Function value that is held past a shared layer ([§15.6.4](#1564-calls)). The body of such a call keeps nothing borrowed there ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)).
- A value **carries** the Loans in the Origins of its Type: those of its layers, its slots and its Type arguments, a base's included, and all OwnedOrigins ([§15.2.3](#1523-static-and-owned)) of an abstract Type. What a declaration does with a slot or an argument is not asked, except that a value carries nothing at one that the declaration's Fields, so followed, name only in the signature of a callable: a `Slice<ref{w}/i32>` carries the Loans in `w`, though it stores its elements behind a raw pointer. Of a Closure the Origins of its captures count; of a Function Item, which has no environment, and of a Function Type, whose environment was Owned at its erasure ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), none do. An Origin that only a callable's signature fixes is in OwnedOrigins, and its region reaches the callable's uses ([§15.6.1](#1561-origin-relations-and-well-formedness)), but the callable carries no Loan in it. Nor does an Origin count that the value's own Type, not a Field's, writes under a `raw/` layer; no Loan passes to or from it. A part of a value carries by the part's own Type, and an argument by its own, not its parameter's.
- For Loans, each Origin in the Type of a local that is no parameter, of a temporary, of a call (what its callee's path writes in braces included), or of a Closure (what its header writes included) is an Origin of its own, however [§15.3.6](#1536-origin-inference) solves or reads it, also where it has no candidate or a nested body reads two of them as one ([§15.6.5](#1565-judging-origin-relations)). In these Types an abstract Type that is identical with a constructed one ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) counts as that Type written out, with the names that it writes. A name that a callable's Type writes more than once, in its signature or in its captures, is one Origin there. A named Origin that such a Type references only bounds the value's own one, by variance; that bound passes no Loan, nor does one that a premise of the body gives a call by naming an Origin of the body; and a capture of the local names the local's own Origin. A local's begin anew whenever the whole local receives a value, by its initialization, `=` or an iteration of its loop, and a call's with each call; every relation formed before stays with the old ones. A Type that names a local's Origin names the one that the local has there, and keeps it when the local's begins anew. Writing or Moving a part, or writing through a reference, begins none of them anew.
- A Loan is **live** at a point P when a value that carries it may be used after P, including an observation of that Loan by its destruction ([§15.6.6](#1566-destruction-lifetime-checking)); a destruction that does not observe it is no use, and an access through a reference uses the reference. A Tuple component, a Field or a fixed-array element at a constant index ([§15.1.3](#1513-move-paths-and-partial-move)) is used alone, and a write of one is no use of it; its value ends when it is Moved or written whole, and what is put there later is another value, with the same Origins. A Tuple or a fixed array is used as its parts; a struct or an enum carries its slots and Type arguments itself. Any other index, read or written, or a non-standard accessor uses the whole value, and a borrow uses the value that it borrows. A Loan in a fixed Origin of the body ([§15.6.5](#1565-judging-origin-relations)), such as an Origin of its signature or `static`, is live to the end of the body, as if a value that carries it were used there.
- An operation is checked against each Loan that a value carries before it if the value is used after it, or if what the operation makes of it is: its Move, its Copy, a borrow of it or one through it. Its other uses of a value do not count, and a value that it replaces is not used after it. A call uses its arguments to its end. A destruction, also that of a replaced value, is one operation for each own `drop`, a call whose receiver is the destroyed value, and for each component, in the order of [§16.3.2](16-scope-exit-and-destruction.md#1632-component-destruction). The Origins decide, never a Loan's identity: a Borrow is not checked against the Loan it forms, which is in no Origin before it, but it is checked against an earlier execution of its own site. The activation of a reservation ([§15.6.7](#1567-call-reservations)) is checked as its borrow would be if it were formed there.
- Liveness is a may-analysis: after a join an Origin has each Loan that it has on any incoming path, and a Loan that enters it later goes on as the relations of one incoming path, taken together, bring it: two relations that hold on different paths alone make no chain. A Loan is live if it is live on any of them, and loops use the least fixed point; a path through a loop has the relations of all its rounds.

```kimi
var a = 1
var b = 2
var r = a@ref
r = b@ref       // r's Origin begins anew, with b's Loan alone.
a = 3           // Valid.
inspect(r)
```

A write through a reference ends none of the referent's earlier Loans:

```kimi
var a = 1
var b = 2
var slot: ref/i32 = a@ref
let r = slot@uniq   // uniq is invariant in its target: the inner Origins of r and slot are equal.
r@follow = b@ref    // slot's Origin now has b's Loan as well as a's.
// a = 3            // Error: slot is used below.
inspect(slot)
```

The same through a view:

```kimi
func intoView() -> i32
    let q: i32 = 3
    var b: i32 = 4
    var a0 = [q@ref]
    var v0 = a0.sliceUniq()
    v0[0] = b@ref              // v0's Type has the Origin of a0's elements.
    b = 5                      // Error: a0 is used below.
    return a0[0]@follow
```

A Loan in a named Origin of the signature lasts to the end of the body, but a named Origin that a local's Type references only bounds the local's own one:

```kimi
func grow(xs: uniq/Array<i32>)
    let first = xs@follow[0]@ref                // An Origin of its own.
    inspect(first)
    xs@follow.append(1)                         // Valid: first is not used below.
    let last: ref{xs}/i32 = xs@follow[0]@ref
    inspect(last)
    xs@follow.append(2)                         // Valid: last has an Origin of its own too, which that of xs only bounds.
```

The last use of a value is no conflict with a Loan that the value itself carries where nothing that the use makes of it is used later ([§15.6.2](#1562-place-overlap-and-conflicts) also allows reads through a shared reference in it); its destruction may come later:

```kimi
// Guard {origin s} has the Field r: ref{s}/i32 and a drop.
func link {origin w} (t: uniq/(ref{w}/i32, uniq/ref{w}/i32)) => t@follow.1@follow = t@follow.0

func lastUse() -> i32
    let q: i32 = 3
    var t: (ref/i32, Array<i32>) = (q@ref, [7, 8, 9])
    do
        let r = t@uniq
        var c = (r@follow.1[0]@ref, r@follow.0@uniq)
        link(c@uniq)            // t.0 now carries r's exclusive Loan on t.
    let m = t.0@follow          // Valid, though t.0 is used below: a read through it.
    let n = t.0@follow
    t.1 = [5, 6, 7, 8]          // Valid: nothing uses t.0 after this write.
    return m + n

func ownBorrow() -> i32
    let q: i32 = 3
    var t: (ref/i32, Array<i32>) = (q@ref, [7, 8, 9])
    t.0 = t.1[0]@ref
    let r = t@uniq              // Error: r is used below, and t's value carries the Loan on t.1. `read(t@uniq)` and `t@move` are errors in the same way.
    r@follow.1 = [5, 6, 7, 8]
    return r@follow.0@follow

func ownPart()
    var t: (Option<Guard>, Array<i32>) = (.None, [7, 8, 9])
    t.0 = .Some(Guard.init(t.1[0]@ref))
    // Error at the end of t: t.1 is destroyed before t.0, whose drop may read it.
```

A borrow of a temporary cannot outlive it, wherever the temporary belongs ([§3.6](03-types-and-values.md#36-temporaries)):

```kimi
// identity<T>(value: T) -> T; inspectPair(values: ref/[2 of i32]); passPair(values: ref/[2 of i32]) -> ref/[2 of i32];
// inspectWide(value: ref/i64); passWide(value: ref/i64) -> ref/i64.
inspectPair(if ready => [2 of identity(1)] else => [2 of identity(2)])          // The Loan on the argument temporary ends with the call.
let view = passPair(if ready => [2 of identity(1)] else => [2 of identity(2)])  // view carries the Loan on passPair's argument temporary.
// inspectPair(view)                                                            // Error: that temporary ended with the statement above.
// inspectWide(if ready => passWide(identity(1)) else => passWide(identity(2))) // Error: each source's value borrows its own temporary.
```

### 15.6.1. Origin relations and well-formedness

**Liveness.** If a value whose Type contains Origin `o` may be used after P, then P belongs to `region(o)`.

**Well-formedness.** For every safe borrow layer `B{o}/V`, where `B` is `ref`, `uniq`, `objref` or `objuniq`, or a pair binder in its admitted borrow cases, every Origin in OwnedOrigins(V) ([§15.2.3](#1523-static-and-owned)) must outlive `o`. For an object borrow, `V` is the View Target with its Type and Origin arguments. The rule is judged per admitted Semantics case: a pair layer's outer Origin is part of OwnedOrigins only in the cases of its binder that have one ([§15.6.5](#1565-judging-origin-relations)). A Type is well-formed only when the relations that its declaration and its containers declare ([§15.3.3](#1533-declaration-attached-relations)) and the Origin conditions of every conformance that its formation uses as evidence, for a Constraint or for a projection ([§8.5.2](08-generics-constraints-and-contracts.md#852-projections), [§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), also hold after substitution. A projection is well-formed only when its subject and the arguments of its Contract reference are, whatever it resolves to ([§8.5.2](08-generics-constraints-and-contracts.md#852-projections)). Every written or inferred Type must be well-formed. The Constraints of a Type's declaration and of its containers ([§8.2.1](08-generics-constraints-and-contracts.md#821-constraint-clauses)) must hold for each written or inferred Type at its own Origins: for the inferred Type of a local at the local's regions ([§15.4.4](#1544-locals-and-independent-type-expressions)), whatever its initializer's Type has proven. A definition may assume that the Types of its signature (parameters, receiver, result, for a getter its Property's header Type ([§11.4](11-properties.md#114-computed-properties)), and `Self`) and the Types its Constraints name, except in a conformance `Self is C` ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), are well-formed, except a nested signature inside them: its inputs are premises of that signature, proven at each of its calls, and its result is judged where it occurs ([§15.3.4](#1534-names-scope-and-quantification)); each call proves this for the instantiated Types, read before their projections are resolved ([§15.6.4](#1564-calls)); what a call proves is what the definition assumes, substituted: a condition that the definition took from a conformance ([§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)) is owed as the definition took it, whatever paths the instantiated Types have. Where a signature is compared with a Function Type or with the signature of a Callable Constraint, and several paths give or may give a conformance in the inputs of that required signature, only the relations that each path which is not Refuted there gives, with the premises of the body in which the comparison is made, are premises: the Type states no condition, and whoever calls the value later proves the inputs for its own Types, by any path that it has. The compared function owes there every relation that it takes from its own inputs ([§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)), whether its body uses it or not. For well-formedness, a projection in an input of the innermost nested signature around it also counts as one outside every nested signature: once it is resolved ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), no call can see its conditions ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters), [§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)). Such a condition on a per-call Origin must instead follow from the inputs of the signature that quantifies it ([§15.3.4](#1534-names-scope-and-quantification)).

**Published conditions.** An Origin well-formedness condition is published by the contract that needs it, assumed where that contract is verified and proven at each use of that contract; a use that another contract needs makes it a condition of that contract. What each contract needs is stated with it: for a function's signature above, for a nested signature in [§15.3.4](#1534-names-scope-and-quantification), for a declared Type in [§15.3.2](#1532-type-schemas-and-storage) and [§15.3.3](#1533-declaration-attached-relations), for a Contract's associated Type in [§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters) and for a conformance in [§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity). The conditions of a nested signature's result Type are proven where it occurs and published by none, except in a Type that a conformance publishes for: there the conformance publishes them instead ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)); a condition that only a body needs is published by none either: the body proves it.

**Conditions of a conformance path.** When determining the remaining conditions of a conformance path ([§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)), only independently established premises may discharge a condition; a condition that the same declaration publishes because of conformance evidence is no such premise. This includes a condition that a Type of the declaration has only through a conformance that its formation uses as evidence. In a body, every condition that its definition assumes is such a premise. A condition that holds without premises is established: one that the solver derives from none ([§15.3.6](#1536-origin-inference)), and one that requires a fixed Origin to outlive a finite Origin whose bound is the body ([§15.6.5](#1565-judging-origin-relations)). This determination adds no region constraints and uses neither provisional inference results nor obligations that depend on the judgment itself. The resulting conditions are ordinary conjunctive Origin relations. Region inference is neither branched nor repeated for individual paths.

**Origin relations.** A fit of a value to a destination Type ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)) has a structural part, normalized Type identity with Origins treated as equal ([§3.8](03-types-and-values.md#38-type-relations-and-operations)); only its failure is a Type mismatch, and then no Origin relation forms. Once it holds, each Origin position yields a relation by its variance: `outlives` one way at covariant and contravariant positions, both ways at invariant ones. Declared relations, relations substituted at a call, Type well-formedness and the Origin well-formedness conditions of a conformance used as evidence ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)) are Origin relations too; the static-storage rule of [§11.8](11-properties.md#118-static-storage) is a fit to `static`. Applicability ([§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability)) and expected-result filtering ([§10.3](10-overload-resolution-and-inference.md#103-expected-results)) use only structural parts; Origin relations are judged after selection ([§15.6.5](#1565-judging-origin-relations)) and never change it. Checking a conformance's Origin conditions may constrain local regions under [§15.6.5](#1565-judging-origin-relations) but does not reopen generic argument inference ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). When equalities make a call's fresh Origin equal to several fixed Origins, those must be equal.

The Origin part of a whole-contract comparison ([§3.8](03-types-and-values.md#38-type-relations-and-operations) for common Function Types, [§8.6](08-generics-constraints-and-contracts.md#86-conformance), [§8.13](08-generics-constraints-and-contracts.md#813-explicit-full-function-specialization), [§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility)) is judged under [§15.3.7](#1537-contract-comparison) from premises alone, so it is Proven or Unknown, except as the next sentence judges a comparison made in an executable body; Unknown is an error of the Proof category, or a Constraint failure inside a Callable Constraint. In a comparison made in an executable body, a relation that requires an Origin to outlive the Origin of a Borrow of a local of that body also follows from every Origin stored in that local, every Origin in OwnedOrigins of its Type ([§15.2.3](#1523-static-and-owned)), outliving that Borrow's Origin, also for a Borrow of a part of the local, and in turn for each such stored Origin that is the Origin of a Borrow of another local of that body, or of a part of one, as `x outlives z` after `let z = x@ref`; a meet on the left is judged operand by operand ([§15.3.6](#1536-origin-inference)); a relation with, at either end, a local region ([§15.6](#156-borrow-checking)) of that body or of a body enclosing it, such as a slot of a local's Type, or with a meet on its right that has such an operand, is, unless the requirement's own premises (what the comparison itself assumes: the well-formedness of the required signature, its several paths read as above for a Function Type or a Callable and as the declaration takes them for a requirement ([§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)), and of each comparison around it, a required definition's result clauses and, for a conformance, its scope ([§8.8.2](08-generics-constraints-and-contracts.md#882-verification-and-use)); not a premise of the body in which it is made) prove it, one of that body's relations and is judged with them, each Origin read there as [§15.6.5](#1565-judging-origin-relations) reads it: it constrains a region of that body as a later use does ([§15.4.4](#1544-locals-and-independent-type-expressions)), or, if the comparison stands in the declaration or call that introduces the region, as a bound of that declaration or call ([§15.3.6](#1536-origin-inference)), except where [§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference) lets it supply none; elsewhere in the body that declares a `let` local, that local's region when it has a candidate, which [§15.3.6](#1536-origin-inference) reads outside the comparison as the Origin the declaration fixes, is no such region, but is read as that Origin, so a relation that requires that region to outlive an Origin is one of that body's relations where the Origin the declaration fixes is such a region, and a relation that requires an Origin to outlive that region, or a meet that has it as an operand, is judged as if the Origin that the declaration fixes were written in its place, each local region with a candidate that this Origin is or names read in turn as its candidate; every other relation, one between fixed Origins among them, follows from premises alone. An Origin, other than a local region of that body or of a body enclosing it, that the premises of that body prove equal to `static` ([§15.2.3](#1523-static-and-owned)) is read as `static` in such a comparison: a relation that requires it to outlive such a region needs no premise, so, as with `static` written in its place, it is none of that body's relations and gives that region no bound. A relation that requires a per-call Origin of the required signature to outlive a region outside that signature, or a meet that has one as an operand, is no relation of that body: it follows from premises alone, and no such region takes that Origin as a bound. In such a comparison a relation between fixed Origins is never proven by a chain through a local region of the body, even where the body's relations give one. Where the requirement's premises are read, a region that the call or local declaration forming it makes equal to a fixed Origin, by a cycle of relations or an equality ([§15.3.6](#1536-origin-inference)) and not by its candidate alone, is that Origin; the relations that make it equal stay that body's relations and are judged with them.

**Errors.** A Refuted Origin relation is an error. One still Unknown under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)) is an error of the Proof category: not proven, not false. A failed relation adds no constraint to region inference, so it causes no Loan conflict or result mismatch of its own. Clauses and well-formedness a body must establish are obligations, never premises: no proof from premises ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof), [§15.3.6](#1536-origin-inference)) uses them, except as the comparison sentence above, which proves a relation between fixed Origins only from the requirement's premises, and the ordering of two lower bounds in [§15.3.6](#1536-origin-inference), which never proves one, allow, so none proves itself or a chain between fixed Origins, also in a named nested function or a nested signature ([§15.3.4](#1534-names-scope-and-quantification)). A chain requiring an Origin to outlive a finite Origin is never Unknown or Refuted ([§15.6.5](#1565-judging-origin-relations)), so the well-formedness of the Type of a Borrow whose Origin is finite, such as a body-local one, needs no premise and constrains the body's region inference like every Proven relation.

```kimi
// Holder<T> is a struct with the Field value: T.
func get(b: objref/Holder<ref/i32>) -> ref{b}/i32
    return b.value   // Valid: b's Type is well-formed, so the Origin in it outlives b.
```

```kimi
// Window {origin data, origin frame} declares data outlives frame; its Source.Item is ref{data}/i32.
func first(d: ref/i32, f: ref/i32) -> Window{data: d, frame: f}.(Source).Item => d
// The definition assumes d outlives f, which only the subject states, and each call proves it.
```

```kimi
func relay(p: ref/i32, q: ref/i32) -> ref{q}/i32
    let r = p
    let rr = r@ref   // Valid: the Origin of r@ref is body-local, so its Type is well-formed.
    return rr@follow // Error: p outlives q is not proven; no relation the body establishes is a premise.
```

```kimi
func layerFromPremises(p: ref/i32, anchor: ref/i32, sink: (Option<ref{anchor}/ref{p}/i32>) -> ()) -> i32
    var at = anchor
    let g: (Option<ref{at}/ref{p}/i32>) -> () = sink@move   // Error: sink's input needs p outlives anchor, which no premise gives; no chain through at's region proves it.
    return 0

func layerWithPremise(p: ref/i32, anchor: ref/i32, sink: (Option<ref{anchor}/ref{p}/i32>) -> ()) -> i32
    p outlives anchor
    var at = anchor
    let g: (Option<ref{at}/ref{p}/i32>) -> () = sink@move   // Valid: the premise gives p outlives anchor.
    return 0
```

```kimi
contract Viewed
    associate View{origin a, origin b}
        a outlives b

struct Plain
    Self is Viewed
    associate View{_, _} is i32
    public init() => ()

func shorten<
    X is Viewed and Owned,
>(q: ref/i32, w: ref/i32, x: X) -> (ref{q}/i32, Option<X.(Viewed).View{q, w}>) -> ref{w}/i32
    return func [] (y: ref{q}/i32, v: Option<X.(Viewed).View{q, w}>) -> ref{w}/i32 => y

func related(q: ref/i32, w: ref/i32) -> ref{w}/i32
    q outlives w
    let f = shorten(q, w, Plain.init())      // Valid.
    return f(q, .None)

func unrelated(q: ref/i32, w: ref/i32) -> ref{w}/i32
    let f = shorten(q, w, Plain.init())      // Valid: the call owes View's condition, so what f gives lasts no longer than q.
    // return f(q, .None)                    // Error: q outlives w is not proven. f's Type, with Option<i32>, no longer shows it.
    return w

func hold<
    X is Viewed,
> {origin q, origin w} (a: uniq/ref{q}/i32, b: uniq/ref{w}/i32, x: X, f: (Option<X.(Viewed).View{q, w}>) -> i32) -> i32
    return 0

func exclusive(a: uniq/ref/i32, b: uniq/ref/i32) -> i32
    // return hold(a, b, Plain.init(), func [] (v: Option<i32>) -> i32 => 1)   // Error: q outlives w is not proven, though hold never calls f.
    return 0
```

### 15.6.2. Place overlap and conflicts

Places overlap as [§3.4](03-types-and-values.md#34-places-and-storage) defines. Loan checking compares the access paths ([§3.4.1](03-types-and-values.md#341-access-paths-and-value-kinds)) of an operation and a Loan step by step. A path starts at a root (a local, parameter or temporary, the keys of a static Field, or the fresh anchor of a raw Place borrow) and steps through inline parts (Fields, base subobjects, Tuple elements, indices and Case payloads), **own** steps and **dereferences**. A dereference is a step through a `ref`, `uniq`, `objref` or `objuniq` reference, **shared** through `ref` or `objref`; examples write it `.*`, so `r.*.x` is the Field `x` of `r`'s referent. A step into the payload of an `obj`, `rc` or `arc` handle is an own step, not a dereference: the payload's paths extend the handle's, whatever access [§3.4.1](03-types-and-values.md#341-access-paths-and-value-kinds) grants through it. A dereference matches only a dereference, and an own step only an own step. Two paths overlap unless these rules prove them disjoint:

| Paths | Result |
| --- | --- |
| Identical paths, or a path and an extension of it | Overlap, reached as stated below |
| Paths from distinct roots, through dereferences included | Disjoint: the Loans each reference carries cover its aliases ([§15.6](#156-borrow-checking)) |
| Distinct inline Fields, Tuple elements or constant indices of one aggregate, and their extensions | Disjoint |
| Payloads of distinct Cases of one enum, and their extensions | Disjoint, although they may share bytes: a Case changes only by a write of the enum, which reaches every Loan on its payloads |
| A raw Place borrow's fresh anchor ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) and a Place not derived from it | Not compared; an unsafe obligation ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)) |
| Anything else, such as indices other than distinct constant ones | Unproven: an operation that needs a proof is an error |

- All keys of one static Field are one root, whatever the enclosing Type arguments; keys of different Field declarations are distinct roots ([§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)).
- A Loan whose path is a prefix of an operation's path is reached by the operation, so an access through a reference reaches a Loan on the Place that holds it. A Loan whose path extends the operation's path is reached by a read, write or destruction only when no dereference lies between them; a Move or Borrow reaches it across dereferences, and so does a destruction that may observe a Loan ([§15.6.6](#1566-destruction-lifetime-checking)), up to the first shared dereference.
- Runtime comparisons such as `i != j` and integer proofs prove nothing. Array-derived Slices keep the whole-array footprint ([§4.8.1](04-arrays-indexing-and-slices.md#481-slice)). Accessor calls other than standard ones use their whole receiver.

Each operation is checked against every Loan it reaches among those checked at its point ([§15.6](#156-borrow-checking)):

| Operation | Live `ref` | Live `uniq` |
| --- | --- | --- |
| Read, create `ref` | Allowed | Error |
| Write, Move, create `uniq`, destroy the Place | Error | Error |

**A holder that lends to itself.** The local or value that stores a reference, its holder, may carry a Loan on itself. Reading or borrowing (by a shared Borrow) through a shared reference stored in it, or copying or so borrowing that reference, does not conflict with such a Loan unless a value that carries the Loan and is used after the operation may hold an exclusive reference at an Origin that has the Loan; a Loan in a fixed Origin counts as carried by such a value. A borrow of the holder itself conflicts where it is more than that reference alone, also the one of the whole value that an index makes ([§4.7.1](04-arrays-indexing-and-slices.md#471-index-expression-resolution)). A value may hold an exclusive reference where its Type shows one at any depth, in stored content, in what a raw layer of a Field points to ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)) or in a capture, or has an abstract Type that is not proven `Copy`, or a View Target that is not Sealed there, which may hold one at each Origin of that Type. Such a raw layer itself counts as one only where it stands past no shared layer, at each Origin that its pointee names, itself or through a Type argument, so a `raw/()` as none. A view, or another value with a `Loan<T>` Field, counts here as a reference of the strongest mode that its Fields show; a Copy value that stores a shared reference and may hold no exclusive one counts as a shared reference.

**Shared access grants no mutation.** A Place is written, Moved, exclusively borrowed or destroyed only through a direct path or an exclusive reference ([§3.4](03-types-and-values.md#34-places-and-storage)), or by raw access within its authority ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)). Past a shared layer (`ref`, `objref`, `rc`, `arc`) only reads and shared borrows are possible, except through a raw pointer read there: it keeps its authority, and what may be stored, taken or lent exclusively through it is limited by [§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions) (condition 5), [§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places) and [§15.5](#155-exclusive-origins). Reference counts and Weak tables are not Places.

### 15.6.3. Reborrowing and region splitting

Borrowing through an exclusive borrow creates a child Loan anchored on the referent. The Loans that the child's containment (below) brings it are its **parent Loans**. A Borrow past a shared dereference ([§15.6.2](#1562-place-overlap-and-conflicts)) forms no Loan of its own; it derives only from the reference of its last shared dereference and the references it dereferences after that one, and takes their Loans. While the child is live, conflicting access through the parent is suspended, and no prefix of the child's access path, such as the Place that holds the parent, can be Moved or borrowed, except shared while the child is shared.

Destroying in place a Move Path ([§15.1.3](#1513-move-paths-and-partial-move)) ends every Loan whose access path it exactly prefixes, once the destruction of the old value there is checked ([§15.6.6](#1566-destruction-lifetime-checking)): by `=` or at the end of its storage. The Move Path's steps are compared one by one, so a constant index matches only the same constant and never a runtime index; the access path may continue past it with any steps, dereferences included. An ended Loan is in no Origin any longer; its parent Loans stay. So a Reborrow of a parameter may be returned, and replacing an outer reference ends the children formed through its old value, whose parent Loans still protect the old referents. The child is contained in the Origin of the parent and of each safe borrow through which the parent is reached, such as a receiver ([§15.5](#155-exclusive-origins)) or a Closure's call receiver ([§15.8.2](#1582-closure-dependencies)), up to and including the first shared layer. A shared Borrow through a shared reference is thus contained only in that reference's Origin.

```kimi
// Tree has `var value: i32` and `var children: Array<Tree>`.
func deepest(root: uniq/Tree) -> uniq{root}/Tree
    var cursor = root
    while cursor.children.length > 0
        let next = cursor.children[0]@uniq  // Carries indexUniq's receiver Loan: path cursor.*.children.
        // cursor.children.clear()          // Error: conflicts with that Loan, and next is used below.
        cursor = next                       // Assigning cursor ends that Loan; cursor keeps root's Loans.
    return cursor
```

Moving or exchanging a prefix of a live child's access path, or borrowing it other than shared while the child is shared, is an error; `=` ends the child:

```kimi
var x = 1
var y = 2
var r = x@uniq
let c = r@follow@uniq                                       // A child Loan: path r.*.
// let moved = r@move                                       // Error: Moves r while c is live.
// let old = r@exchange(y@uniq)                             // Error: borrows r exclusively while c is live.
r = y@uniq                                                  // Valid: destroys r's old value in place, ending c's Loan.
c@follow = 3                                                // c keeps the parent Loan on x.
```

Replacing an outer reference ends a child formed through two dereferences in the same way, while its parent Loans protect the old route; a Borrow that would keep the old route beside the child is rejected while the child is live:

```kimi
var x = 1
var z = 3
var slot = x@uniq
var slot2 = z@uniq
var rr = slot@uniq
let c = rr@follow@follow@uniq   // A child Loan: path rr.*.*, with parent Loans on slot and x.
// let w = rr@follow@ref        // Error: Borrows rr.*, a prefix of c's path, while c is live.
rr = slot2@uniq                 // Destroys rr's old value in place, ending c's Loan.
rr@follow@follow = 7            // Valid: writes z through the new value.
// slot@follow = 2              // Error: c keeps the parent Loan on slot.
c@follow = 1                    // Writes x.
```

**Region splitting** derives several child Loans from one parent the same way. Exclusive children and the parent's remainder must be pairwise non-overlapping, by [§15.6.2](#1562-place-overlap-and-conflicts) or by the obligation of a `uniq` borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)); shared children may overlap. A Reborrow through a child stays within that child. Destroying the Iterator or remainder does not end published child Loans. A library splits raw storage in ordinary code: the remainder keeps the parent Loan in a `Loan<uniq{source}/…>` Field and points to the storage by a `raw/…` Field ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-raw-pointers-that-a-value-keeps)), each child is a `uniq` borrow of a raw Place returned with the Origin `state.source`, and every child carries the obligation of [§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places).

```kimi
// Take is the contract of §8.11.1.
func takeFirst<S is Take>(h: uniq/(uniq/S, i32)) -> Option<S.Item>
    var r = h@follow@uniq
    let first = r.0.take()  // It carries the Loans of S's Origins, not r's.
    h.1 = 5                 // Valid: no live value carries r's Loan.
    return first@move
```

A result may be kept across later calls on the same receiver when its Type does not depend on its call's receiver Loan and no later call's effects conflict with the Loans it keeps, whether the callee is concrete or abstract ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use)).

### 15.6.4. Calls

A call, and each read or write that calls an accessor ([§11.3](11-properties.md#113-accessor-functions)), is checked as follows:

1. creates fresh regions for the callee's abstract Origins, the slots and the Type arguments' Origins of the Type that declares it included, which a receiver bounds by its fit as any argument does;
2. instantiates the parameter Types and fits the arguments; a pair slot bound to an abstract original `s/T` keeps its Origins, and the conditional slot of `s/U` binds the argument's outer-Origin slot ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations));
3. instantiates the result Type and proves the substituted declared relations, the well-formedness of every instantiated parameter and result Type and of every Type that the callee's Constraints name, and the Origin conditions of every conformance that proves the callee's Constraints or premises ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), solving the fresh regions by [§15.3.6](#1536-origin-inference), where a conformance's conditions bound no Origin of a Type argument of the call ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)) but do bound an Origin of the callee's own signature; a call that its callee value, receiver or an argument makes is solved first, by its own contract as [§15.3.6](#1536-origin-inference) states, and this call never reopens that solution: a region that call fixed is read as the value the call fixed, also where a cycle of `outlives` relations makes it one variable with a region of this call, with each region that value names read in turn under its own rules, and a relation of this call on it is a relation on the Origin so obtained.

```kimi
struct View<T> {origin source}
    public let item: ref{source}/T
    public init(item: ref{source}/T) => self.item = item
    public func touch(self: uniq/Self, w: View<T>{source}) => ()

func viewB {origin b} (r: ref/ref{b}/i32) -> View<ref{b}/i32>{r} => $abort("no")

func mkB {origin s} (q: ref/i32) -> View<ref{q}/i32>{s} => $abort("no")

func touchB {origin b, origin x} (h: uniq/View<ref{b}/i32>{x}, w: View<ref{b}/i32>{x}) => ()

func nested(q: ref/i32) -> i32
    let r = q
    touchB(mkB(q)@uniq, viewB(r@ref))   // Error: mkB's s is {q}, so x is {q}, and the borrow of r cannot outlive q.
    mkB(q).touch(viewB(r@ref))          // Error: the same at the receiver: the receiver's source is {q}.
    return 0
```

```kimi
struct Two {origin a, origin b}
    public let x: ref{a}/i32
    public let y: ref{b}/i32
    public init(x: ref{a}/i32, y: ref{b}/i32)
        self.x = x
        self.y = y
    public computed first: ref{b}/i32
        get()
            a outlives b
            return self.x

func firstOf(p: ref/i32, q: ref/i32) -> i32
    let two = Two.init(p, q)
    return two.first@follow             // Valid: the read's own regions for a and b may both be shorter than two's.

func firstAs(two: ref/Two) -> ref{two.b}/i32
    return two.first                    // Error: the result needs two.a to outlive two.b.
```

```kimi
contract Keeper
    associate Kept

struct Pair {origin a, origin b}
    Self is Keeper
    associate Kept is ref{b}/ref{a}/i32   // Well-formed only where a outlives b.
    public let first: ref{a}/i32
    public let second: ref{b}/i32

struct Shelf<T is Keeper>
    public let item: Option<T>

func look(shelf: Option<Shelf<Pair{a: first, b: second}>>, first: ref/i32, second: ref/i32) -> i32
    return 0

func both(p: ref/i32, q: ref/i32) -> i32 => look(.None, p, q)   // Valid: second's Origin is the meet of p's and q's, as Pair's conformance needs.
```

Steps 2 and 3 ask for every Origin relation that the callee's body may use as a premise ([§15.6.1](#1561-origin-relations-and-well-formedness)), read with the Type arguments of the call, and each of them passes Loans ([§15.6](#156-borrow-checking)). Among them are the well-formedness of the Types of the signature and of those that its Constraints name, as the call instantiates them, so also the relations that a Type bound to a parameter declares or publishes, whether or not the body can name them, for a Function Item that the callee's Constraints let its body call also those that prove the Constraints of its function, the relations of the declarations around the callee (of a nested body as stated below), and those that prove its Constraints, which bound a fresh region only as [§15.3.6](#1536-origin-inference) states: the identity of two Types, as stated below where one is an unresolved projection, the subject and the arguments of a Contract reference as far as anything that the reference gives the callee's body relates them (an argument that stands nowhere in what the reference gives, the members and Constraints of the Contracts that it refines included, but in Constraints that name neither the subject nor another argument is related with nothing by it), in one step or several, as stated below where the call knows the conformance, and the comparison of a callable's signature with the one asked for, also where it leads through a per-call Origin of either signature, read as solved at that comparison ([§15.3.7](#1537-contract-comparison)), and where the call is given a value that holds such a callable, past a shared layer too; and, for a requirement at a `Self` that the call fixes, the published conditions of the conformance ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)) and what the conditions of its `when` clause state and supply ([§8.3.2](08-generics-constraints-and-contracts.md#832-proof-rules)). A Callable Constraint of that clause or of the conforming Type supplies the callable itself, which may keep only what its own contract lets it keep. Where one member serves several paths of that conformance ([§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)), what these paths bring counts only where each of them proves it, whether or not the path is available there; a path that another member serves takes none away. Of a conformance that the call knows, also one that proves a Constraint of the callee, a relation counts alike whether it is published as a condition or follows from the declaration of `Self`: beside what an identity brings as stated below, two arguments, or the subject and an argument, are related only by (1) a relation between two different Origins or Type parameters of its `Self`, those inside its Type arguments included, that its scope proves, and (2) the signatures of its requirements at that `Self`. The scope proves what follows from the declaration of `Self` (its Origin clauses, those of its base, its Fields, its Constraints), from the path's `when` condition, from the evidence for the Constraints of the declaration and for this condition, and from the published conditions; where a Type is `Owned` there, each of its Origins outlives `static`. Names count here as declared: two Origins or Type parameters of `Self` are different also where the scope proves them equal, and so are two Origins inside one Type argument. `static` is one more name only where the conformance writes it, and an argument gives no Loan to the Origin `static` by standing there. Where the scope proves any name of `Self` to outlive `static`, also one that no argument of the Contract reference has, each of these arguments at such a name, or at `static`, gives its Loans to every place of these arguments, its own included, with another name, and a Loan so got goes on by the same rule, also back to a place with the first name; else `static` relates nothing. But a Loan that (1), (2) or another rule of this section brings to a place where the callee's Contract reference writes `static` is in the Origin `static`. One name relates two arguments, or an argument and the subject at this name, only by (2), also where the scope relates the name with another: the subject carries no Loan from the one argument to the other, while a third argument that has the other name does. So `put(self: ref/Self, best: uniq/B, x: A)` passes a Loan of `x` to `best` at a `Self` that is `Rule<V, V>`, not at one that is `Rule<V, W>`. Beyond this, premises that only a Type argument of the call joins relate nothing: where `T.X is A` and `T.Y is B`, a `T` whose `X` and `Y` are one Type passes no Loan between `A` and `B`. The **asking body** is the one that makes the call and whose Loans are asked, not the callee's; what is called proven below, also of an Origin of the callee's signature, is proven at this call by the premises of the asking body.

An unresolved projection may hold what its subject holds, also where the callee writes the subject as a generic parameter of its own: an implementation of a requirement or a specialization ([§8.13](08-generics-constraints-and-contracts.md#813-explicit-full-function-specialization)) may know what the projection is, and the callee may call one. So for Loans each Origin that a projection names, where it is unresolved with the Type arguments of the call, outlives an Origin `q` other than `static` if, read with these arguments, (1) a relation that steps 2 and 3 ask for requires every Origin in OwnedOrigins of the projection to outlive `q` ([§15.2.3](#1523-static-and-owned)), or (2) the callee's premises (of a nested body as stated below) prove the projection identical with a Type that has `q` in its OwnedOrigins. A projection names its own Origin arguments, those of its bound Contract reference, and every Origin in OwnedOrigins of its subject and of each Type argument of that reference; where the subject or such a Type argument is or contains an unresolved projection that the asking body does not prove `Owned`, also each Origin that this one names, in turn. An Origin argument, of the projection or of an unresolved projection that its subject is, in turn, brings nothing where the callee's premises or those of the asking body prove the projection identical with one Type whatever Origin stands in its place, as they do where a Contract states the Type for its whole family; the other Origins of that subject are named as before. No relation is proven by this. A projection that the asking body proves `Owned` brings no Loan to `q` by this; but where every call or some caller is asked ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract), [§8.6.3](08-generics-constraints-and-contracts.md#863-implementation-matching)), such a call counts as one that passes these Loans, for each Origin that the projection then shows is `static`. That the projection is identical with any other Type, another projection included, takes no Loan away: it tells which Type it is, not which of their Origins are one.

Beyond what the paragraph above says of the callee's premises, a proven identity of an unresolved projection P with a Type T, which may be a projection too, by itself relates the Origins of T neither with one another nor with those of P's subject and arguments: a Loan goes between all these only where P reads as T, at a callable that names P in its signature, or in its Constraints otherwise than to state this identity, and at a callable whose premises prove the identity, those of the declarations around it included (of a nested body as stated below) and, in turn, those of the conformance scope ([§8.8.2](08-generics-constraints-and-contracts.md#882-verification-and-use)) of each conformance that proves one of them: its body, itself or through such a conformance, may call each such callable, so a call of it, and a proof that rests on its signature, relates the Origins of T with those of P's subject and arguments as the asking body's own call of each, with the same Type arguments, would. Where the identity is proven only for some choice of the Origins that the signature quantifies and P names, the signature is read once more for each such choice, alone, with the chosen Origins everywhere in it in place of the quantified ones, and not as quantified. So with `M.G{a} is Sl<ref{b}/i32>{a}`, a requirement `lock(self: ref/Self, x: ref/i32) -> Self.G{x}` passes a Loan at `a` on to `b`, and so does a call of a function that has this premise and an input at `a`, with or without such a requirement; where the asking body alone has the premise, none goes there without such a requirement. From a per-call Origin of the signature asked for, at which the callable gives its result or may write (behind the raw layer of a Field or a payload element as behind an exclusive layer, [§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)), a Loan goes on to each Origin of the callee's own signature that is outlived by every Origin above it in the asked signature, those that this signature chooses itself aside, for the callee may choose any of these for it; with none above it, no Loan of the call comes there, and `static` takes none there either. The Loans meant are those at Origins that the asked signature does not choose itself; one at an Origin that it chooses goes on by the relations of the callee's own signature alone. A projection that names an Origin which the asked signature chooses, as `F.Place{e}` below, is not aside, for an implementation may learn from it a relation that the caller does not see: where it stands above, it outlives an Origin of the callee's own signature if the callee's premises prove this with some Origin in the place of each one so named. Where the callable gives its result or may write at such a projection, the Loan goes on to each Origin of the callee's own signature, those of its projections included, that the projection outlives in this sense. So **the signature and the Type arguments of the call alone say where Loans go**: what a call may keep of an argument, in its result or in an argument, is what these relations pass on, whether or not its body does it or could; [§15.6](#156-borrow-checking) says at which Origins an argument gets none; the Fields of its Type decide that. Of a nested body alone, the relations that it forms between Origins of the bodies around it count too. What the declarations around a nested body state or assume, and what its reading of the regions around it gives, equalities included ([§15.6.5](#1565-judging-origin-relations)), is a premise of its body but no part of its contract, wherever its callable goes: at a call of it, or of what is given it, such a relation passes a Loan only where the nested body forms it. Two Types or two Origins that such a declaration makes one are one here too. For the Origins with which an inferred result is published ([§15.8.2](#1582-closure-dependencies)) all these relations count, formed or not. A Type argument brings its Origins with it: `T` stands for all of them.

The signature is the callable's own public one: a Function Item's or Closure's signature, a Function value's Function Type, a requirement's signature at the bound `Self`, never that of the implementing member ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), for a virtual function the original's at the receiver's static Type, never that of an override ([§6.4.1](06-declarations-and-containers.md#641-declarations)), and that of the Callable bound where the call does not fix the function. A Function value and a value of an abstract Type show no body: a call of the one, or through a Constraint of the other, a requirement or a Callable bound, may give what it is given anywhere in its result and keep it anywhere in its inputs, its receiver among them, but past a shared layer it keeps nothing ([§15.6](#156-borrow-checking)). A Function value keeps nothing in itself, for its environment is Owned ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)): an Origin that a signature has only in the signature of a Function Type, written there or counted so by the Fields of a declared Type ([§15.6](#156-borrow-checking)), keeps no Loan by that signature but hands it on, as far as the relations of the call lead, only to the result of the function that is given it and to what that function writes. Where the function stands in an input, this comes to the signature's own body, and the Loan stays only at an Origin that the signature has outside a Function Type too; where it stands in the result, it comes to whoever holds the result. For Loans, each Origin that the signature, its Constraints included, or the bound Contract reference has there, those of the abstract Type among them, and that the signature does not quantify itself outlives each other such Origin, at such a call, at a proof that rests on that signature and, for a common Function value or a requirement given as a callable, at a call that is given it by an argument, itself or in a value that holds it, a Closure that captures it included (these are the Origins of its own signature; between them and those of the Type asked for, a Loan goes only as the comparison of the two relates them, in its directions; another Function Item or a Closure gives none, also where this call erases it ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), nor does a Function Type in a parameter of its signature, for a value comes there only when that item or Closure is called); such a pair with an Origin that only the Type argument of a generic parameter of the signature's own brings there counts only where the signature's Constraints relate this parameter with the Type that has the other, in one step or several, each through a Type that has an Origin or that is or contains an abstract Type, also between an unresolved projection and its subject (from the subject to its projection by itself; from the projection into its subject as a proven identity relates the two, above, but where the subject, the identities applied, is a generic parameter of the signature's own or again such a projection, only as a callable that takes one leads) and, only as far as stated above, between the subject and the arguments of a Contract reference, for no implementation knows more of it. An identity relates here two Types that it makes, once taken apart, one, or one a part of the other, never two parts of one Type with each other, also not over the whole, unless the signature's Constraints make a Type that has both as parts identical with an unresolved projection, over whose subject the two are related; an unresolved projection and its subject are no parts of one another ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), so two of one subject are related through it. A requirement's body is not seen, so it may use each callable that these Constraints state, and one call of such a callable leads a Loan, as this rule relates the Origins of its own signature, from what stands in an input to what stands in the result, and to what stands in an input, the same one included, past no shared layer, at an invariant position ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)) or in an abstract Type that the premises of the asking body do not prove `Copy`; what an input gives by value, the callable may also keep in another input that stands past no shared layer. From the result it leads one back to such a place of an input only from such a place of the result. Each parameter is asked for by itself, whatever Type the call gives it; a Callable bound relates a parameter only as the comparison of the callable's signature with the bound does (above): `put<X>(self: uniq/Self, x: X)` keeps nothing of `x` in `self`, with `X is Self.It` it may; an Origin that stands in the signature's inputs past a shared layer alone (where a callable among them takes a value, the body gives it: such an Origin hands the Loan on, as said above), and in no result, takes no Loan by this, unless a generic parameter of the signature's own that the Constraints relate with the Type that has it stands in a result or, outside every shared layer, in an input, for else nothing is kept there ([§15.6](#156-borrow-checking)), though it counts all the same as standing above each Origin that it outlives; `static`, or an Origin proven equal to it, takes none by this either, while an Origin clause of the callee or the well-formedness of its Types passes Loans on to it as to any other Origin; one of two regions of the asking body's own locals and temporaries outlives the other only where relations of that body lead from the one to the other, directly or through other Origins. The comparison of a callable's signature with the one asked for ([§15.3.7](#1537-contract-comparison)) brings no Loan to an Origin that the latter has, the signatures of Function Types aside, nowhere but in its inputs past a shared layer, with no exclusive layer before it, for the callable can keep nothing there; where a Function Type of that signature has the Origin too, written there or counted so, in an input or in its result, the callable keeps nothing there by it either, and a Loan is only handed on, as said above. The way to the Origin is read whole, through the Type that the call gives for a part ([§15.6](#156-borrow-checking)); two names of the callee stay two here also where the call gives them one Type. Where the abstract Type is a projection `M.G{a}` and the family `G`, in the Contract that declares it or in one that refines that Contract and to which `M` is proven to conform, states the bound Contract reference that has the requirement or one that refines it, the requirement holds for every `a`, with all that the stated Contract supplies: by this rule `a`, and so each Origin argument of a projection with several, then relates to no other Origin, and the others relate as before. That does not hold where a premise of the asking body that holds for this `a`, not for every one, makes an associated Type that the requirement names, in its signature or its Constraints as read at the bound `Self`, itself or in the definition of another, the same as a Type that has an Origin or that is or contains an abstract Type, or proves it to conform to a Contract reference with an argument that has an Origin or is or contains an abstract Type: then all Origins relate as before, `a` with those of `M` too. Every relation counts for this, also one that only bounds or passes Loans at its moment alone; any two fixed Origins of the body count as related, and so do two Origins that a nested body relates. A destruction asks for no relation but the well-formedness of the `Self` of each `drop` that it runs.

Protection begins when a Borrow is formed, in evaluation order (eligible exclusive borrows start as reservations, [§15.6.7](#1567-call-reservations)), and lasts through the whole call, including callee cleanup.

An input that the result must not keep has an Origin of its own:

```kimi
func pick {origin q} (score: ref{q}/i32, item: ref{q}/string) -> ref{q}/string => item

func pickApart(score: ref/i32, item: ref/string) -> ref{item}/string => item

func second(p: (ref/i32, i32)) -> i32 => p.1

func picked(scores: uniq/Array<i32>, item: ref/string)
    let apart = pickApart(scores@follow[0]@ref, item)
    scores@follow.append(1)         // Valid: apart's Type does not name score's Origin.
    inspect(apart)
    let held = pick(scores@follow[0]@ref, item)
    scores@follow.append(2)         // Error: score enters the call at q, an Origin of held's Type. That a `ref/string` cannot hold an i32's borrow is not asked.
    inspect(held)

func originFree() -> i32
    var x: i32 = 1
    return second((x@ref, 1))       // Valid: an i32 names no Origin.
```

```kimi
struct Table
    public var slots: [4 of i32]
    public init() => self.slots = [0, 0, 0, 0]
    public func place(self: uniq/Self, index: ref/i32) -> uniq{self}/i32 => self.slots[index@follow]@uniq

func heldPlace()
    var table = Table.init()
    var index: i32 = 1
    let place = table.place(index@ref)
    index = 2                         // Valid: place's Type names self's Origin alone.
    place@follow = 7
```

A storage takes a Loan in the same way, also through a callable argument:

```kimi
func put {origin a} (slot: uniq/ref{a}/u8, x: ref{a}/i32)
    unsafe => slot@follow = (*(x@follow@raw@raw/u8))@ref

func storedBorrow()
    var v: i32 = 1
    var w: u8 = 0
    var s = w@ref
    put(s@uniq, v@ref)
    v = 2                             // Error: x enters the call at a, which is s's Origin.
    inspect(s)

func store(h: uniq/ref{v}/i32, v: ref/i32) => h@follow = v

func pass<S, T>(slot: uniq/T, value: S, set: (uniq/T, S) -> ()) => set(slot, value@move)

func passed()
    var x = 1
    var y = 2
    var h = x@ref
    pass(h@uniq, y@ref, store)
    y = 3                             // Error: store fits set only where S's Origin outlives T's, so h carries y's Loan.
    inspect(h)

contract Grouped
    associate Place{origin a}

contract Viewer<F is Grouped, U>
    func view {origin e} (self: ref/Self, index: ref{e}/i32, place: ref/F.Place{e}, other: U) -> ref{place}/i32

func viewed<
    C is Viewer<F, U>,
    F is Grouped,
    U,
> {origin e} (c: ref/C, family: ref/F, index: ref{e}/i32, place: ref/F.Place{e}, other: U) -> ref{place}/i32
    return c.view(index, place, other@move)

func kept<
    C is Viewer<F, ref{values}/i32>,
    F is Grouped,
> {origin e} (c: ref/C, family: ref/F, index: ref{e}/i32, place: ref/F.Place{e}, values: uniq/Array<i32>)
    let first: ref{values}/i32 = values@follow[0]@ref
    let r = viewed(c, family, index, place, first)
    values@follow = []                // Error: F.Place{e} may be a `ref{values}/i32`; then values outlives place and C's view may return other, so r carries first's Loan.
    inspect(r)
```

Without a relation, nothing is passed:

```kimi
struct Quiet {origin a, origin b}
    public init() => ()
    public func put(self: ref/Self, o: uniq/ref{b}/i32, x: ref{a}/i32) => ()

func calls(m: ref/i32)
    var c: i32 = 1
    var r = m
    Quiet.init().put(r@uniq, c@ref)
    c = 2                             // Valid: Quiet states no relation of a and b. With `a outlives b` in Quiet: Error.
    inspect(r)
```

**Effect summaries.** A callable's **effect summary** lists the static Fields ([§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)) whose storage, handle payloads included, it may access with its reads, borrows, writes, replacements, destructions and first-access initializations. It includes the effects of its callees, of all its explicit specializations ([§8.13.3](08-generics-constraints-and-contracts.md#8133-selection)), and of defaults, accessors, lazy initialization and cleanup. It is computed once per declaration, in terms of its own Type parameters, as the least fixed point over recursive calls. Its **parameter-dependent effects** are those it keeps in terms of a Type parameter or an associated-Type projection: destructions of such a Type not proven Copy ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)), the user-code effects of published operations on such a Type ([§4.9.6](04-arrays-indexing-and-slices.md#496-loans-dependencies-and-call-effects), [§22.10.1](22-core-execution-and-foreign-functions.md#22101-writer-adapter)) and calls through Callable inputs. Their projection depth is bounded, since a recursive Contract is an error ([§8.3.3](08-generics-constraints-and-contracts.md#833-recursion-and-finality)), so the fixed point is finite but for the keys of first accesses. The summary keeps a first-access initialization as the slot with its key ([§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)), whose initializer's effects are composed at that key as a call's are; there are none where the slot is proved initialized. A recursion that enlarges a key has no finite summary: it is valid, its effects do not count as unknown for that, and a check that needs the summary may reach a resource limit ([§8.15.3](08-generics-constraints-and-contracts.md#8153-concrete-layout-and-representation), [§23.1.1](23-compiler-services.md#2311-categories)). Calls through Callable inputs are recorded once per input and receiver mode and composed with the actual arguments at each use. Conformance effect bounds are checked against the completed summaries ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use)).

- A call or direct static access that conflicts with a live Loan ([§15.6.2](#1562-place-overlap-and-conflicts)) is an error. A slot that a call or direct static access reaches is proved initialized there exactly when every path to the call or access passes a Borrow of that slot ([§22.4.3](22-core-execution-and-foreign-functions.md#2243-static-initialization); one slot per storage key, [§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)).
- A call with unknown environment effects, or an erased destruction ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)), conflicts with every live Loan anchored in mutable static storage, shared or exclusive, regardless of the Field's visibility. Loans anchored in immutable static storage are never affected. A task call always has unknown environment effects ([§24.3](24-suspension-and-asynchronous-tasks.md#243-task-calls)).
- Requirement and Callable-constrained calls take their effects from effect bounds ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use), [§8.11.4](08-generics-constraints-and-contracts.md#8114-callable-effect-bounds)).

**Mutable-static Loans.** A Borrow of mutable static storage is bounded by the body ([§15.6.5](#1565-judging-origin-relations)), so no value that carries its Loan leaves the body.

```kimi
group State
    public var text: string = ""
    public var count: i32 = 0
    public let limit: i32 = 10

func current(anchor: ref/i32) -> ref{anchor}/string
    return State.text@ref              // Error: a borrow of mutable static storage never leaves the body.

func leak(anchor: ref/i32, target: uniq/ref{anchor}/string)
    target@follow = State.text@ref     // Error: nor through a parameter.

func run(g: () -> ())
    let c = State.count@ref
    let l = State.limit@ref
    g()           // Error: g's unknown effects conflict with c, used below.
    inspect(c)
    inspect(l)    // l alone would not conflict.
```

### 15.6.5. Judging Origin relations

A body must work for every caller of its universally quantified signature. An Origin relation is judged Proven, Refuted or Unknown ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)). Origins are of three kinds:

- A **fixed Origin** is fixed by the body's contract: a universal Origin, a parameter or receiver Origin, a projection of one, or `static`. A fixed Origin contains every point of the body; where a function value is called after the Origin has ended, this is only how it is read ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)). A shared Borrow anchored in initialized immutable static storage has the Origin `static` ([§11.8](11-properties.md#118-static-storage)).
- A **finite Origin** belongs to a Borrow with an upper bound; each such Borrow has its own.
  - A **body-local Origin** belongs to a Borrow anchored in a local, parameter or temporary root of the body, or in the receiver of a constructor or `drop` ([§6.3.4](06-declarations-and-containers.md#634-the-construction-receiver), [§16.3.1](16-scope-exit-and-destruction.md#1631-destruction-receiver)), reached by Field, element or owning-layer projections, never through a borrow or raw pointer; its bound is the body. Implicit Borrows and capture-entry Borrows ([§7.7.2](07-functions-and-callable-values.md#772-captures)) are included. A Closure's environment bindings are Fields of its call receiver's referent ([§15.8.2](#1582-closure-dependencies)), so borrowing them through a borrowed receiver is not body-local; in a Consuming call it is.
  - A Borrow anchored in mutable static storage ([§15.6](#156-borrow-checking)) is bounded by the body too: a relation that carries it to a fixed Origin, such as returning it or storing it through a parameter or a capture, is Refuted ([§15.6.4](#1564-calls)).
- An **inferred region** is any other local Origin, such as a slot of an unannotated `var` local's Type. In a nested body, a Closure's or a named nested function's, every inferred region of a body around it is a fixed Origin: equal to its candidate ([§15.3.6](#1536-origin-inference)) when it has one, each region that the candidate names read in turn; with no premise from a candidate otherwise, except that a region solved from its lower bounds outlives each fixed or finite one, a meet of such Origins included. Whether the nested body captures a value whose Type carries the region or only names the region, and whether it is a `let` or a `var` local's, makes no difference to this reading. Statements after the nested body count for a candidate as those before it do. Regions that their own body solves as one variable ([§15.3.6](#1536-origin-inference)) are one fixed Origin, except a `let` local's region that only later uses ([§15.4.4](#1544-locals-and-independent-type-expressions)) make one with another. A finite Origin of a body around it is a fixed Origin there too, and a fixed Origin of that body, other than `static`, has no relation to it there beyond what these candidates and the well-formedness below give. The nested body may use a relation between fixed Origins that the solver derives from the premises of the region's own body. A region outlives its candidate, each region that this names read in turn, in its own body where a Closure captures a value whose Type carries the region, whatever its body does with the value ([§15.3.6](#1536-origin-inference), **What a bound gives**), and where a nested body or a Constraint proof needs the candidate for a relation of its own, not only to read another region's in turn: the relation is one of that body's relations, but like a name that a local's Type references it only bounds and passes no Loan. A Closure body assumes the well-formedness of the Types of its environment bindings as part of its receiver's well-formedness ([§15.6.1](#1561-origin-relations-and-well-formedness), [§15.8.2](#1582-closure-dependencies)), including where a captured region has no candidate. The enclosing body must establish that well-formedness independently of this assumption. Naming a region or capturing a value supplies no other premises from the enclosing body's inferred relations. A relation that a nested body forms gives a region of a body around it no bound, with one exception. Where the nested body stands in the local declaration or the call that infers the region, an Origin that the relation requires to outlive the region, each operand of a meet by itself, bounds the region, unless it belongs to a function nested in the region's own body, as its per-call Origins and its receiver's do, or the premises of the nested body prove that it outlives the region. They prove `static outlives a` and what the well-formedness of its inputs gives, and are read here without the candidates that such bounds give. In every case the relation passes Loans there at each call of the nested body's callable ([§15.6](#156-borrow-checking)), and the nested body's signature and its result are fitted in the body around it and bound the region there. That result is published from its sources ([§15.8.2](#1582-closure-dependencies)), also where the expected Type states it. A Borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)), or of a payload reached from one through owning layers, has no upper bound of its own, so its Origin is not finite; it is an inferred region. So is the Origin of a Borrow reached through a borrow: it has no bound of its own, and its containment in the borrows it is reached through follows [§15.6.3](#1563-reborrowing-and-region-splitting). A bound that a later use ([§15.4.4](#1544-locals-and-independent-type-expressions)) or the well-formedness of the Borrow's own Type ([§15.6.1](#1561-origin-relations-and-well-formedness)) gives the Origin of a Borrow of a raw Place constrains it but takes no part in its candidate.

**What a nested body forms.** A relation that a nested body forms between two Origins of the bodies around it, a region and its candidate included, directly or through its own regions, by a call or a destruction in it too, belongs to the Type of its callable as an Origin clause belongs to a declared Type, for each value of that Type and each call of it ([§15.6](#156-borrow-checking)). An Origin that the Type does not have is there the one that its name means. What a call of a value of the nested function's own Type parameter could do there is no such relation: the callable that each use gives for the parameter says it, as for any function ([§15.6.4](#1564-calls)). For Loans it forms only a relation that passes them in its own body ([§15.6](#156-borrow-checking)), also where the comparison of a callable that a call is given or the proof of a Constraint asks for it. One that only bounds there, as an Origin that a signature or a Contract reference names bounds the call's own, is none, but counts for a call whose body is not seen ([§15.6.4](#1564-calls)).

A `let` local's region with a candidate, or a `var` local's that an equality of its declaration fixes, is no kind of its own: in its own body it is read as its candidate (a bound in it that is another variable stays that variable), the Origin its declaration fixes ([§15.3.6](#1536-origin-inference), [§15.4.4](#1544-locals-and-independent-type-expressions)), also where a cycle of `outlives` relations makes it one variable with another `let` local's region, or a later use makes it one with a `var` local's. An equality fixes by itself only a variable that is one whole side of it. A region that the declaration, or a call in its initializer, makes equal to another inferred region remains that region. A region fixed by a call is read as the value the call fixed ([§15.6.4](#1564-calls)), with each region that value names read in turn under its own rules ([§15.3.6](#1536-origin-inference)). A relation that a later use ([§15.4.4](#1544-locals-and-independent-type-expressions)) gives the local's region is a relation on the Origin so obtained. A `let` local's region with no candidate, in a case, is read in its own body too as what [§15.3.6](#1536-origin-inference) (No candidate) reads it as; where that is nothing, it is an inferred region of that body, an inner node of the chains through it.

Every relation the body checks is judged, including unreachable result sources ([§14.9](14-control-flow.md#149-result-validation)) and the assumed-path state of [§14.10.3](14-control-flow.md#14103-unreachable-code); judging uses neither liveness nor reachability. Each relation `a outlives b` is an edge from `a` to `b`. A **chain** is a path whose ends are fixed or finite Origins and whose inner nodes are inferred regions or finite Origins; it requires its first end to outlive its last. Meets are read here in their normal form ([§15.2.2](#1522-ordering-and-intersection)): an operand that it removes gives no choice. A relation with a meet on its right requires, for each choice of one fixed or finite Origin per operand that a chain from it reaches (only itself if fixed, itself included if finite), that its left outlive their meet. The relations may also lead from an operand, through the inner nodes of a chain, to a meet. Each choice of one for every operand of that meet, found in the same way, then gives their meet as a choice; so a meet of fixed Origins gives itself, and a meet with an operand that has no choice gives none. An operand whose choices are being read, or the variable whose bounds are being read, gives none there. An operand that is an inferred region with a candidate ([§15.3.6](#1536-origin-inference)) also gives that candidate as a choice, as one Origin, the regions it names read in turn. The meet of a choice is judged as a finite Origin where one of its Origins is finite, and as a fixed Origin otherwise. Chains are judged by reachability, not by enumerating paths:

- **Refuted:** a chain requiring a finite Origin to outlive a fixed Origin outside its bound. This is the only rule that refutes an Origin relation.
- **Proven:** a chain between fixed Origins that the solver ([§15.3.6](#1536-origin-inference)) derives from the premises; or a chain with a finite Origin or inferred region at one end that is not Refuted, which then constrains region inference.
- **Unknown:** a chain between fixed Origins that the solver cannot derive.

With pair binders, the well-formedness premises are those of each Semantics case's Types ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)); a pair layer's outer-Origin slot exists only in cases that have an outer Origin ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)), and a relation is judged in each case that requires it, where it is Proven only from premises that hold in that case. A use beyond a local Place's lifetime is a Loan conflict at its destruction or Move ([§15.6.6](#1566-destruction-lifetime-checking)), never an Origin relation failure; returning a borrow of a local or temporary is the Refuted relation at the returned value.

Of a chain that is Refuted or Unknown, the relation that leads into its last end fails, each Origin read as above: the error stands there, and that relation passes no Loan ([§15.6](#156-borrow-checking)).

```kimi
func bad(x: ref/i32) -> ref{x}/i32
    let local: i32 = 1
    return local@ref      // Error: the borrow of local cannot outlive x.

func f(x: ref/i32, y: ref/i32) -> ref{y}/i32
    let r = x
    return r              // Error: r's region is x, the Origin its declaration fixes, and x outlives y is not proven.

// Box<E> has the Field item: E.
func pick<s/T>(b: ref/Box<s{x}/T>, x: ref/i32) -> ref{b}/i32
    s is owner or ref
    return x              // Error: x outlives b holds only in the ref case.
```

```kimi
struct D {origin s}
    public let v: ref{s}/i32
    public init(v: ref{s}/i32) => self.v = v

func letNoCandidate(p: ref/i32, o: ref/i32) -> ref{p}/i32
    o outlives p
    let b: Option<D{origin y}> = .None
    let k: ref{y}/i32 = o
    return k                          // Valid: y has no candidate; the chain o -> y -> p is judged from its fixed ends.
```

```kimi
func g4 {origin q} (x: Option<ref{q}/i32>) -> ref{q}/i32 => $abort("no")

func fixedByCall(y: ref/i32, a1: ref/i32, ts: Option<ref{y}/i32>) -> i32
    let s = g4(ts)                                 // The call fixes q at y, so s's region is read as y.
    let g1: Option<ref{s}/ref{a1}/i32> = .None     // Error: a1 outlives y is between fixed Origins and is not proven.
    return 0
```

```kimi
func throughVar(p: ref/i32) -> i32
    var b = p
    var r = b
    let g = func [r] () -> ref{b}/i32
        return r              // Valid: r's candidate is b's region, so inside g r's region is b's.
    return g()@follow

func throughLet(p: ref/i32) -> i32
    let b = p
    let r = b
    let g = func [r] () -> ref{b}/i32
        return r              // Valid: in g, r's and b's regions are both fixed Origins equal to p, the Origin that b's declaration fixes.
    return g()@follow

func throughLocalBorrow() -> ()
    let one: i32 = 1
    let b = one@ref
    let g = func [] (x: ref/i32) -> ref{b}/i32 => x   // Error: in g, b's region is a fixed Origin, and x's own Origin is not proven to outlive it.
```

```kimi
func named(p: ref/i32) -> i32
    var r = p
    let g = func [] (v: ref{r}/i32) -> ref{p}/i32 => v     // Valid: r's region equals p here, although g does not capture r.
    let h = func [r] (v: ref{r}/i32) -> ref{p}/i32 => v    // Valid in the same way.
    return g(p)@follow

func namedLater(p: ref/i32, x: ref/i32) -> i32
    var r = p
    let g = func [] (v: ref{r}/i32) -> ref{p}/i32 => v     // Error: r's region is (p and x), and x is not proven to outlive p.
    r = x
    return g(p)@follow
```

```kimi
func store(target: uniq/ref/i32)
    var local: i32 = 1
    target@follow = local@ref   // Error: the borrow of local cannot outlive the Origin of target's reference.
    local = 2                   // No error: the failed relation passed no Loan.

func keep(x: ref/i32) -> ref{x}/i32
    var value: i32 = 1
    let r = value@ref
    value = 2                   // Error: independent of the relation below, since r carries the Loan and is used after.
    return r                    // Error: the borrow of value cannot outlive x.
```

```kimi
func laterBound(w: ref/i32, u1: ref/i32, p: raw/i32) -> i32
    u1 outlives w
    unsafe
        let u = (*p)@ref
        let b: Option<ref{u}/ref{u1}/i32> = .None    // A later use: u1 outlives u's region.
        let g = func [u] () -> ref{w}/i32
            return u              // Error: b gives the Origin of the Borrow of `*p` no candidate, so u's region gives no premise in g.
        let v: ref{u1}/i32 = (*p)@ref
        let h = func [v] () -> ref{w}/i32
            return v              // Valid: v's Type states u1, and u1 outlives w.
    return 0

func declBound(w: ref/i32, u1: ref/i32, p: raw/ref{u1}/i32) -> i32
    u1 outlives w
    unsafe
        let u = (*p)@ref          // The well-formedness of u's Type gives u1 outlives u's region, and no candidate.
        let g = func [u] () -> ref{w}/ref{u1}/i32
            return u              // Error: u's region has no candidate, so it gives no premise in g.
        let v: ref{u1}/ref{u1}/i32 = (*p)@ref
        let h = func [v] () -> ref{w}/ref{u1}/i32
            return v              // Valid: v's Type states the outer Origin u1, and u1 outlives w.
    return 0
```

### 15.6.6. Destruction lifetime checking

Destruction responsibility and order follow [§16.2](16-scope-exit-and-destruction.md#162-scope-exit) and [§16.3](16-scope-exit-and-destruction.md#163-destruction-declarations). Every Origin and Loan that destruction may observe must be valid there. What an operation of a destruction ([§15.6](#156-borrow-checking)) observes is decided for it alone, whatever stands beside the part that it destroys. A user-defined `drop` is assumed to observe every Origin whose Loans its receiver carries, even if its body uses none; an erased destruction, and that of an abstract Type not proven Copy ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)), every one whose Loans the destroyed handle or value carries. Destroying a library value observes what destroying the values in its row does ([§4.9.6](04-arrays-indexing-and-slices.md#496-loans-dependencies-and-call-effects)). Every other operation observes none and adds no requirement.

An operation of a destruction that may observe a Loan is an exclusive use of the Place that it destroys and of the Places reached from it, across `obj`, `rc` and `arc` payloads and exclusive dereferences up to the first shared dereference ([§15.6.2](#1562-place-overlap-and-conflicts)), at `=`, at the end of storage and in a call that destroys a value through an exclusive input, such as an Array's `clear`; it is checked before it ends any Loan ([§15.6.3](#1563-reborrowing-and-region-splitting)). One that observes nothing accesses only the Place that it destroys.

```kimi
// Log is a group with observe(value: ref/Writer).
struct Logger {origin sink}
    let out: uniq{sink}/Writer
    drop
        Log.observe(self.out)    // sink must be valid here, even for an empty drop.
```

```kimi
// Log has the Field count: ref/i32 and a drop that reads it.
var n = 1
let m = 7
let both = (n@ref, Log.init(m@ref))
n = 2                            // Valid: at the end of both, the drop of Log is given the Loan of m alone.
```

```kimi
// S has the Field r: uniq/i32 and a drop that writes through it.
var x = 1
var y = 2
var s = S.init(x@uniq)
let c = s.r@follow@uniq          // A child Loan: path s.r.*.
s = S.init(y@uniq)               // Error: the old s's drop may write through s.r while c is live.
c@follow = 1
```

### 15.6.7. Call reservations

A **call reservation** delays exclusive access, not evaluation or lifetime protection. An exclusive Borrow or Reborrow that produces a receiver or argument of an invocation starts a reservation instead of a live Loan. This covers the written forms `@uniq`, `@uniq/T`, `@follow@uniq` and `@objuniq`, and the implicit ones: the exclusive acquisition of a Receiver Expression ([§7.3](07-functions-and-callable-values.md#73-receivers)), the exclusive Reborrow of a borrow value at a `uniq` or `objuniq` parameter ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)), the Place of `@exchange` and `@swap` ([§15.7](#157-whole-value-updates)), permitted exclusive payload follows, and generic adaptations whose resolved effect is exclusive. The path from the root through standard Field and element projections that call no user code, up to that receiver or argument, is one preparation and ends at the lending point ([§3.4](03-types-and-values.md#34-places-and-storage)), even when it contains written exclusive borrows; no exclusive Loan on that path is live before the invocation. So `holder@uniq.items.append(x)`, `holder.items@uniq.append(x)` and `holder.items.append(x)` are the same call.

- Parentheses are transparent. A getter or another invocation on the path activates at its own call. Every invocation kind follows the rule. Overload selection comes first; reservation legality never changes it.
- An assignment target starts no call reservation; compound assignment protects its destination as [§13.7.2](13-operators-and-assignment.md#1372-compound-assignment) states.
- No reservation passes through local or aggregate storage, captures, nested invocations, results of control-flow expressions, compound assignment or index expressions. A Reborrow saved in storage, including the bare acquisition of a stored exclusive reference, is live when formed.

**Reservation and activation.** The target is evaluated, located and checked once, and its Place, owner and the references it was reached through are protected: shared reads and Borrows may coexist; any write, Move, destruction, reallocation or other exclusive operation on it is an error. A child reservation keeps its parent's authority. The receiver is located first, then explicit arguments are evaluated in textual order and defaults in parameter order ([§7.2](07-functions-and-callable-values.md#72-parameters)); defaults may inspect reserved inputs through shared Loans that end before entry. An activation does not conflict with its reservation's own Loan that a recursive default's value carries ([§7.2.3](07-functions-and-callable-values.md#723-default-evaluation)). Then every reservation must be able to become live at once, with the Loans its arguments carry, captures, effects on static storage and cleanup effects; overlapping arguments that are both exclusive, or one shared and one exclusive, are errors even if the callee would not use them. Arguments overlap where the activation of one reaches a Loan that the value of the other carries ([§15.6](#156-borrow-checking), [§15.6.2](#1562-place-overlap-and-conflicts)): a Borrow past a shared dereference forms no Loan of its own ([§15.6.3](#1563-reborrowing-and-region-splitting)), so `g(s@uniq, s.r@follow@ref)` with `r: ref/i32` is valid. No temporary is destroyed early to make activation possible. A control transfer keeps reservation protection while its operand is evaluated and acquired; then only the reservations of the invocations it abandons end, without activation, before the abandoned preparation's remaining cleanup. A transfer caught inside an argument abandons nothing.

```kimi
// tasks: Array<Task>.
var p: i32 = 1
_ = p@exchange(p + 1)                         // Valid: p is read during the reservation.
tasks.insert(tasks.length, Task.init(9))      // Valid: a shared read during the reservation.
// tasks.append(tasks.remove(0))             // Error: two exclusive acquisitions of tasks overlap.

struct Inventory
    var newest: Item
    func newestItem(self: uniq/Self) -> ref{self}/Item => self.newest

var inventory = makeInventory()
let item = inventory.newestItem()             // inventory stays exclusively borrowed while item is used.
// inventory.newest = makeItem()              // Error.
inspect(item)
```

## 15.7. Whole-value updates

`P = v` ([§13.7.1](13-operators-and-assignment.md#1371-simple-assignment)), `P@exchange(v)` and `P@swap(q)` update the whole value of a Place. They need no `Sealed`, `Copy` or `Owned`.

| Operation | Old contents | New contents | Result |
| --- | --- | --- | --- |
| `P = v` | Destroyed in place | Installed after destruction completes | Unit |
| `P@exchange(v)` | Transferred | The acquired value | The old value |
| `P@swap(q)` | Both transferred | Exchanged | Unit |

`P@exchange(v)` and `P@swap(q)` are invocations whose first argument is `P@uniq`. They are checked as calls of functions with these signatures ([§15.6.4](#1564-calls)), which no Name reaches:

```kimi
func exchange<T>(target: uniq/T, value: T) -> T
func swap<T>(first: uniq/T, second: uniq/T) -> ()
```

In `P@exchange(v)` and `P@swap(q)`, `T` is one Type for the targets, the value and the result, so the targets and the result take the value's Loans, and no target's Origins begin anew ([§15.6](#156-borrow-checking)).

- `P` is a Place expression, as an assignment target is ([§13.7.1](13-operators-and-assignment.md#1371-simple-assignment)). A Temporary Value, also parenthesized, and a Property access whose `get` or `set` is custom, computed or required are errors. `P@uniq` must be valid, so a raw Place, and a Field or payload element that keeps a raw pointer ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-raw-pointers-that-a-value-keeps)) or a component of it with a raw layer, need an unsafe context. The operand's result decides, not its syntax: `*p` is a Place, `not x` is none.
- `P` is the Place that is written: for `r: uniq/T`, `r@exchange(v)` updates the reference in `r`, and `r@follow@exchange(v)` its referent.
- `P`, and for `@swap` also the Place that `q` borrows, is fully Initialized and the complete storage of a `T`: ordinary owner storage may contain an open Core, while object payload storage needs the complete-target proof of [§13.5.5](13-operators-and-assignment.md#1355-follow); a base subobject or an open object View never qualifies.
- `T` is the Type of `P`, its Origins included. `v` has the expected Type `T`, and `v` and `q` are fitted as ordinary arguments ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)), so `count@exchange(r)` with `count: i32` and `r: ref/i32` reads the referent, as `count = r` does. `q` may borrow a Temporary Value, though `P` may not be one: after `a@swap(make()@uniq)`, the old value of `a` is destroyed with that temporary ([§3.6](03-types-and-values.md#36-temporaries)).
- Neither repairs Uninitialized or partially Moved storage, nor Moves out through a borrow. Exchanging a whole value with `let` Fields permits no write to those Fields.

### 15.7.1. Evaluation and transfer

`P` is located and reserved, then the argument is evaluated and fitted ([§15.6.7](#1567-call-reservations)), then the values are transferred. An argument that does not complete leaves `P` unchanged. Neither `@exchange` nor `@swap` runs user code, a destruction, a constructor, an initializer, a setter or an Aborting operation.

```kimi
var p: i32 = 0
p = p + 1
let old = p@exchange(5)
var q: i32 = 9
p@swap(q@uniq)
// p@swap(p@uniq)            // Error: overlapping targets.
// _ = x@exchange(x@move)    // Error: transfers reserved storage; write x = x@move.
```

### 15.7.2. Static non-overlap

The two Places of `@swap` must be proven disjoint by [§15.6.2](#1562-place-overlap-and-conflicts); live exclusive inputs `a: uniq/T, b: uniq/T` qualify, while runtime comparisons do not.

### 15.7.3. Storage update dependencies

These rules apply to every whole-value update of a Place: `=`, compound assignment, `@exchange` and `@swap`. The lifetime of storage is distinct from the lifetime of its contents ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)), and raw pointers cannot substitute for Loan evidence.

- Every Loan and Origin needed by incoming, returned or surviving values, and the operation's exclusive Loan and parent chain, must be kept.
- An update that would invalidate live borrows anchored in the old contents is an error; placing a new value at the same address never restores them. Independent external dependencies survive: a Copy of a stored `ref/Data` keeps only its external Loan, whereas a borrow of the Field depends on the Field.
- Updating an object payload keeps the object's Identity, allocation, Dynamic Type and ownership mode; it is not final release. An empty or destroying payload is never exposed. An exchanged old value carries its own destruction obligation.
- Facts about the old contents are invalidated; the object's Identity and Dynamic Type are kept. Handle replacement follows [§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release).

```kimi
var data = makeData()
var other = makeData()
var slot: ref/Data = data@ref
let copy = slot                 // Depends on data only.
let inner = slot@ref            // Borrows the slot itself.
slot = other@ref                // Error: inner is used below.
inspect(inner)
```

## 15.8. Captured and erased dependencies

### 15.8.1. Object payload erasure

Erasing a concrete payload behind a base or runtime-Contract view requires its complete data Type to be `Owned` ([§15.2.3](#1523-static-and-owned)); the handle's own Origin is not part of the test, so a local object borrow keeps a local Origin. Creating an object requires [§8.7.3](08-generics-constraints-and-contracts.md#873-objectpayload). An erased view certifies the proof; later upcasts and casts inherit it, as does lexical `self` in an override body ([§6.4.5](06-declarations-and-containers.md#645-receiver-safety)). Only proof-covered fixed bindings may be supplied as `static` in the Target completion of runtime tests and casts ([§13.6.5](13-operators-and-assignment.md#1365-checked-casts-and-target-completion)). The proof lasts for the object's lifetime because `obj` and `objuniq` are invariant in their View Target, other handles grant no mutation, and a struct's variance counts its virtual slots ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)).

### 15.8.2. Closure dependencies

A Closure keeps every captured value's Origin and Loan dependencies, not merely the lifetime of its creation Block. Moving in an owned value without borrowed contents borrows nothing, and an entry that borrows an outer slot ([§7.7.2](07-functions-and-callable-values.md#772-captures)) keeps its Loan on that slot.

A Closure body is checked against its call receiver ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)) as an instance function's body is against its receiver: its environment bindings are Fields of the receiver's referent, so its result Origins, containment ([§15.6.3](#1563-reborrowing-and-region-splitting)) and Loans ([§15.6.4](#1564-calls)) follow the receiver rules. Each environment binding's permissions stay those of [§7.7.2](07-functions-and-callable-values.md#772-captures). The table restates the receiver rules for each source of a result:

| Result source | Contract |
| --- | --- |
| Borrow of environment-owned data | Depends on the call receiver borrow |
| Captured shared reference, or a shared Borrow through it | Keeps its external Origin |
| Reborrow of a captured exclusive reference | Keeps its external Origin and Loans and, in a Shared or Exclusive call, depends on the call receiver ([§15.6.3](#1563-reborrowing-and-region-splitting)) |
| Reference moved out by a Consuming call | Transfers its Origin and capability |
| Borrowed argument | Follows the parameter's Origin contract |

When the result Type is omitted, each Origin in the inferred result is a per-call Origin of the internal call contract, outlived, where the result names it at a covariant or an invariant position, a capture's Type included, by each of its sources by the receiver rules. A returned value that is the only one gives the result its own Origins; several give each position of the result one region, and the inferred result names that region. A **source** of a region is the Origin, other than the region itself, of a value that the body, a nested body or a callable supplies at the region or at a meet that names it, each Origin there read as [§15.6.5](#1565-judging-origin-relations) reads it. That holds at a covariant position ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)). At a contravariant one it is the other way round: the Origin of a value supplied there is no source but a lower bound ([§15.3.6](#1536-origin-inference)), and an argument that enters there goes on to it, so the sources of the region are sources of that Origin. At a region that the inferred result names at such a position, or at any meet, fixed or finite Origin there, named by the result or not, an argument enters with that Origin: for each value supplied there, stored, handed on or returned, that region, meet, fixed or finite Origin is itself a source of the value's Origin. At an invariant position both hold. A nested body supplies what its body returns or stores, called or not. A callable that the body or a nested body calls, hands on, assigns or converts, a nested body among them, also supplies each Origin from which the relations of its contract ([§15.6.4](#1564-calls)) lead to the region or to a meet that names it, whatever its body does. A region among these sources, alone or in a meet, brings its own sources in turn, whichever body stores them, also where it is read as its candidate ([§15.3.6](#1536-origin-inference)); a relation that a Type or an Origin clause only states bounds the region; it supplies a source only as part of the contract of a callable counted here ([§15.6.4](#1564-calls)), the well-formedness of its captures included. A region among the sources that has no source of its own counts as its candidate, a `var` local's region too, each region that this names read in turn; one without a candidate is no source, unless an argument enters at it or at a meet that names it. At a covariant or an invariant position the region is published as the meet of the Origins of its sources; at a contravariant one, such as a callback's input slot, as its candidate. For that candidate, a finite Origin whose bound is the body gives nothing, and a region with a candidate of its own that a returned value, a value that a returned selection, `do` or `loop` gives, or a part of a returned literal has there counts as its own candidate. At an invariant position, and at a contravariant one too, several returned values require equal Origins. A region without a candidate can take that equality, and at an invariant position a `var` local's region too; at a contravariant one it counts there as its candidate, where it has one. A returned value's Origin is read as [§15.6.5](#1565-judging-origin-relations) reads it: one that a call fixed keeps the value that the call fixed. At a covariant position the sources are those of every admitted Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)), so that Origin is one for all cases, as a written one is. Where a region at a contravariant position has no candidate, proving that an argument's Origin outlives each of its lower bounds does not establish that it outlives the region itself, and the lower bounds are not published as separate requirements on the argument. A region at a contravariant position in an inferred result, alone or as an operand of a meet, that has no candidate, whatever its row and with or without a source, a `let` local's region and the region of a Borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) included, or that is solved from its upper bounds and has no source, and is not published as one per-call Origin (below), is published as the meet of the fixed Origins that lead to it: each fixed Origin, other than one of the inferred result, from which the body's relations, those of later uses included ([§15.4.4](#1544-locals-and-independent-type-expressions)), lead to the region through the inner nodes of a chain ([§15.6.5](#1565-judging-origin-relations)), and the candidate ([§15.3.6](#1536-origin-inference)), read in turn, of each inferred region from which they so lead, where that candidate is a fixed Origin or a meet of them. Here and below, `static`, itself or as such a candidate, leads to a region only as a source of it, or in turn of a region among its sources; a relation that only states that `static` outlives the region changes nothing. An argument whose Origin outlives that meet outlives the region ([§15.6.5](#1565-judging-origin-relations)); where no fixed Origin leads to it, it is published as a fixed Origin of its own, which outlives what the body proves the region to outlive and which only `static` is proven to outlive. A region at any position in the inferred result, alone or as an operand of a meet, that has no source, from which the body's relations lead to no fixed or finite Origin through the inner nodes of a chain ([§15.6.5](#1565-judging-origin-relations)) and, at a contravariant position, without a candidate from its lower bounds and with no fixed Origin leading to it as above, is published as one per-call Origin, a fresh region at each call ([§15.6.4](#1564-calls)); a nested body reads the region itself as [§15.6.5](#1565-judging-origin-relations) states. At a contravariant position a finite Origin counts for nothing in these rules, as a source or otherwise: where it leads to the region, where the region leads to it, and where a returned value, also one of several, has it there itself, which is then read as a region without a source. At every other position it stays a source: of the same region, and in turn of each region of which that region is a source. An Origin of an inferred result is fixed outside the body and outlives each finite Origin of the body ([§15.6.5](#1565-judging-origin-relations)), so the returned value fits the Type so published. A region whose sources are all regions so published, named in the result or not, is published as the meet of their per-call Origins; regions that are sources only of one another count as one. A region has one published Origin at every position where the inferred result names it, also where it is a source of another region there; where one of these positions is contravariant, the rules above for a contravariant position decide that Origin; where another is not, every source of the region must outlive it too, one supplied at a meet that meet. An Origin of an inferred result is a fixed Origin outside the body, and only the sources and the lower bounds are judged against it: it is no end of a chain of a region that the result names ([§15.6.5](#1565-judging-origin-relations)). So, at a covariant or an invariant position, a source whose Origin is body-local, such as a Borrow of call-local storage or of an environment consumed by the call, is Refuted at the returned value, not a Loan conflict at the storage's destruction ([§15.6.5](#1565-judging-origin-relations)), while a source of Origin `static`, such as a Borrow of an immutable static Field, outlives it. A Borrow of a raw Place that the body forms is no source at its own Origin; that its accesses meet the conditions of [§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions) while the result is used is that body's obligation ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)).

An annotated result, and the result Type of a fixed expected call signature ([§10.5](10-overload-resolution-and-inference.md#105-inference-boundaries)), complete their omitted Origins by ordinary result elision ([§15.4.3](#1543-result-defaults)) without the hidden receiver, which no Origin expression names. An expected result Type gives an inferred result no Origin itself: the Origins are published from what the body gives, as above, the Origins that such a Type supplies to the inputs of an anonymous function there included, and [§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility) compares the two Types ([§7.7.1](07-functions-and-callable-values.md#771-syntax-and-inference)). The receiver stays hidden because common Function Types and Callable Constraints never return results that depend on it ([§3.2.1](03-types-and-values.md#321-callable-value-types), [§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)). Origin names in a Closure's parameter and result annotations resolve among its header's Origins, its parameters and enclosing scopes, never to its own environment bindings; an enclosing Closure's environment binding is a binding of an enclosing scope, so a nested Closure's annotations may name it ([§7.7.2](07-functions-and-callable-values.md#772-captures)).

```kimi
let text = makeText()
let get = func [text@move] () => text@ref   // Result depends on the call receiver.
let view = get()
// let moved = get@move                     // Error: view is used below.
inspectText(view)

let other = makeText()
let invalid = func [other@move] () -> ref/string => other@ref
// Error: the annotated result defaults to static, not the environment borrow.
```

```kimi
struct C {origin s}
    public let call: (ref{s}/i32) -> i32
    public init(call: (ref{s}/i32) -> i32) => self.call = call@move

func unordered(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
    q outlives hz.s
    q outlives y
    let make = func [hz@move, y] ()
        var zk: C{origin z} = hz@move                                         // z outlives hz.s.
        let p: (ref{z}/i32) -> ref{y}/i32 = func [] (w: ref{z}/i32) -> ref{z}/i32 => w    // The conversion needs z outlives y.
        return func [p@move] (w: ref{z}/i32) -> ref{y}/i32 => p(w)
    let c = make@move()
    return c(q)         // Error: neither lower bound of z is proven to outlive the other, so z has no candidate; they are fixed Origins, so z is not published per call, and no fixed Origin leads to it.

func stated(q: ref/i32, y: ref/i32, hz: C) -> ref{y}/i32
    q outlives hz.s
    q outlives y
    let make = func [hz@move, y] ()
        var zk: C{q} = hz@move                                                // The order of hz.s and y need not be known.
        let p: (ref{q}/i32) -> ref{y}/i32 = func [] (w: ref{q}/i32) -> ref{q}/i32 => w
        return func [p@move] (w: ref{q}/i32) -> ref{y}/i32 => p(w)
    let c = make@move()
    return c(q)         // Valid: c's input is ref{q}/i32.

func bounded(x: ref/i32, hz: C) -> i32
    x outlives hz.s
    let make = func [hz@move] ()
        var zk: C{origin z} = hz@move                                // z outlives hz.s; hz.s is z's candidate.
        let u0: Option<C{origin u}> = .None                          // u has no source and no lower bound.
        let b0: Option<ref{u}/ref{z}/i32> = .None                    // z outlives u.
        return func [] (y: ref{u}/i32) -> i32 => 0
    let g = make@move()
    return g(x)         // Valid: u has no candidate; z leads to it, so it is published as z's candidate hz.s, which x outlives.

func perCall(o: ref/i32) -> i32
    let make = func [o] ()
        let u0: Option<C{origin u}> = .None
        let b0: Option<ref{u}/ref{o}/i32> = .None    // o outlives u.
        return func [] (w: uniq/ref{u}/i32) -> i32 => 0
    let g = make@move()
    var m = o
    return g(m@uniq)    // Valid: u is at an invariant position with no source and no lower bound, so it is a fresh region at each call.

func unbounded(x: ref/i32) -> i32
    let make = func [] ()
        let u0: Option<C{origin u}> = .None
        return func [] (y: ref{u}/i32) -> i32 => 0
    let g = make@move()
    return g(x)         // Valid: u has no source and no bound, so even at this contravariant position it is a fresh region at each call.
```

```kimi
func anchoredResult(y: ref/i32, p: raw/i32) -> ref{y}/i32
    let c = func ()
        unsafe
            let u = (*p)@ref
            return u              // Valid: the Borrow of `*p` gives c's result Origin no bound; that the Borrow's accesses stay valid while r is used is c's obligation (§5.2.2).
    let r: ref{y}/i32 = c()
    return r
```

```kimi
struct Sink {origin kept}
    public var into: Option<uniq{kept}/Array<ref{kept}/i32>>
    public init() => self.into = .None

func emptySink(x: ref/i32) -> Sink{x}
    let empty = func [] () => Sink.init()
    // let owned = needOwned(empty())   // Error: kept has no source and is never replaced by static.
    return empty()                      // Valid: the call fixes kept, here at x.
```

An argument that enters at an Origin of the environment is kept there, whatever the body does with it:

```kimi
func update(z: uniq/i32, x: ref/i32, out: uniq/i32)
    z outlives x
    var copyOut = func [x, out] (value: ref/i32) => out@follow = value@follow + x@follow
    copyOut(z@follow@ref)   // value has an Origin of the call.
    z@follow = 42           // Valid. With `value: ref{x}/i32` in copyOut: Error, though copyOut stores no value.
    copyOut(x)

    var last: ref{x}/i32 = x
    var remember = func [var last] (value: ref{x}/i32) => last = value
    remember(z@follow@ref)
    // z@follow = 43        // Error: the Loan is in last, which the next call uses.
    remember(x)
```

A bare entry naming an enclosing local Reborrows it with that local's Origin ([§7.7.2](07-functions-and-callable-values.md#772-captures)):

```kimi
var x: i32 = 1
let u = x@uniq
let t = makeText()
let take = func [u, t@move] () -> uniq{u}/i32
    consumeText(t@move)     // A Consuming call.
    return u                // Valid: the binding has u's Origin, and a Reborrow through it may be returned (§15.6.3).
let a = take@move()
a@follow = 3
```

### 15.8.3. Escape and retention

Returned values, stored Fields, other Closures and indirect callees are checked against the destination's lifetime and capability contracts. Borrow capture is not inherently non-escaping, Move capture keeps nested borrow dependencies, and moving or heap-allocating a Closure never extends a referent's lifetime. Neither `ref/F` nor Callable promises that an environment-derived value is not saved. `Owned` grants no thread transfer ([§D.5](appendices/D-deferred-features.md#d5-concurrency)).
