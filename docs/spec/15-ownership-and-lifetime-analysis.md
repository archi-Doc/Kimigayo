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
- A Non-Copy referent reached through a borrow, or a part of it, is never Moved; use `exchange` or `swap` ([§15.7](#157-whole-value-updates)).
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
- A new exclusive borrow is written `@uniq` or `@objuniq`, whatever the access path, except for a Receiver Expression, which is acquired implicitly ([§7.3](07-functions-and-callable-values.md#73-receivers)).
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

`match E` and `for` evaluate `E` once into an internal **Subject Place** by ordinary acquisition ([§3.5](03-types-and-values.md#35-copy-and-move), [§13.5](13-operators-and-assignment.md#135-explicit-operations)), except that a bare Place is borrowed in place:

| Subject `E` | Subject Place |
| --- | --- |
| A bare Place, including a standard projection of a temporary ([§3.4](03-types-and-values.md#34-places-and-storage)) | A shared borrow of the Place; when the Place stores `ref/T` or `uniq/T`, a Reborrow of that reference in its own mode, bounded to Shared by any shared layer on the path, including a layer the Place's own Type stores: a Place storing `uniq/(ref/T)` gives a shared borrow |
| Any other expression (`E@ref`, `E@uniq`, `E@move`, `E@copy`, a temporary, ...) | The value it produces |

The **Subject mode** is the access the Subject Place grants past its safe-reference layers: Shared (`ref`, `objref`), Exclusive (`uniq`, `objuniq`) or ByValue (owned). For a qualifying pair layer it is the weakest mode of the admitted cases ([§13.5.5](13-operators-and-assignment.md#1355-follow)), never ByValue; any other pair layer, such as one admitting Object Semantics, is no safe-reference layer, so a Binding takes its slot by value. A shared layer anywhere on the path bounds the mode to Shared. The path includes the reference layers the Place stores. In a Closure body, a Subject mode is decided with no Call Receiver layer on a path from an environment binding ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)). The mode never depends on `var`, Copy capability, conformances or the body. An explicit borrow applies to the written slot, so `values@uniq` on `let values: uniq/Array<T>` is an error; write `values` or `values@follow@uniq`. `for` selects its iteration entry from the mode ([§14.6.2](14-control-flow.md#1462-iteration-protocol)); Patterns select Places as in [§14.8.1](14-control-flow.md#1481-patterns).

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
- Binding a whole borrowed Subject binds a reference to the original Place; for a Subject that Reborrows a stored `ref/E` or `uniq/E`, that Place is the referent, bound as `ref/E` in a Shared Subject and `uniq/E` in an Exclusive Subject. Binding a whole owned Subject transfers it.
- Through a reference, parts are bound with that path's capability and never Moved out. Unbound parts of an owned Subject stay with the Subject. Payload Copy capability changes no binding Type.

**Lifetime.** Subject temporaries live until the construct finishes ([§3.6](03-types-and-values.md#36-temporaries)). A result or outward transfer value is secured first, then the arm scope is cleaned up (body bindings in reverse order), then the Subject's remaining parts are destroyed. An outward transfer from a guard cleans guard temporaries before the Subject ([§16.2.1](16-scope-exit-and-destruction.md#1621-cleanup-order)). A borrow through a borrowed Subject depends on the referent and the original Loan, not the internal slot. A new borrow into an owned Subject's payload cannot escape the match.

```kimi
match message                        // Shared borrow; Message is Non-Copy.
    .Write(let text) => inspect(text)  // text: ref/string
    _ => ()
match counter@uniq                   // Exclusive Subject.
    .Count(let n) => n@follow += 1   // n: uniq/i32
    _ => ()

// holder.p has a computed getter returning (s/T, i32); s is owner or uniq.
match holder.p
    (let x, _) => use(x)             // Error: in the owner case x would be uniq/T into the getter result.
```

## 15.2. Origins

[§3.7](03-types-and-values.md#37-origins-and-loans) gives the overview of Origins and Loans.

### 15.2.1. Origin expressions

An **Origin** is a symbolic lifetime: a name, a projection (`x.source`), `static`, or an intersection `(a and b)` (grammar: [§F](appendices/F-syntax-summary.md#appendix-f-grammar)). Each Origin denotes a **region**, `region(o)`: the set of program points where a borrow is valid. Type identity compares Origin bindings by their normalized symbolic form ([§15.2.2](#1522-ordering-and-intersection)); `outlives` and `==` constrain regions.

A concrete Origin (`x`, `self`) is the outer borrow Origin of a parameter, receiver or local (on an owning raw layer, `self` names the value holding it, [§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)); an abstract one (`source`) is a Type slot or an implicitly introduced signature Origin; a projection (`x.source`, `set.source`) selects a slot.

- A safe-borrow value used as an Origin denotes the outer Origin of the borrow it holds, never its storage; a borrow of its slot ([§13.5.5](13-operators-and-assignment.md#1355-follow)) has an inferred Origin. A value without an outer safe-borrow Origin is not an Origin.
- `x.source` projects the slot `source` of `x`'s Type. Local values supply Origins only inside their lexical scope, never in public signatures.

```kimi
struct View<T> {source}
    let data: ref/T during source
    func get(self: ref/Self) -> ref/T during self.source => self.data
```

### 15.2.2. Ordering and intersection

`origin a outlives b` requires `region(a) ⊇ region(b)`; it is reflexive and transitive, and `static` outlives every Origin. `origin a == b` requires equal regions and merges no Loans. `a and b` is the meet: `region(a and b) = region(a) ∩ region(b)`.

Intersections are commutative, associative and idempotent, and `a and b = b` when `a outlives b` is proven ([§15.3.6](#1536-origin-inference)). They are compared after flattening, treating proven-equal Origins as one operand, and removing duplicates and every operand proven to outlive a different remaining operand; a singleton intersection is its operand. Two intersections are equal when the resulting operand sets are equal. Proofs use only the premises of the declaration being checked, the input conditions of its enclosing declarations included ([§6.1.4](06-declarations-and-containers.md#614-constraint-roles)); when two contracts are compared ([§15.3.7](#1537-contract-comparison)), each is normalized under its own declared premises. Operand order is not observable. Simplifying an Origin expression never removes a distinct input's Loan dependency.

### 15.2.3. `static` and `Owned`

A borrow during `static` must satisfy [§11.8](11-properties.md#118-static-storage). A new safe borrow of mutable static storage has a finite Origin ([§15.6.5](#1565-judging-origin-relations)). No `uniq` or `objuniq` reference, or `Loan` over one, has the Origin `static`: safe code cannot form one, and unsafe code and foreign declarations must not form, take, read or return one, under any binding of their contracts' Origins. A `uniq` or `objuniq` layer, but not a pair layer, written `during static` is an error; a slot may be bound to `static` whatever its Type stores behind it.

`Owned` is a Type Constraint for independence from non-static lifetimes, not ownership or permission to allocate. A complete Type `T` is `Owned` exactly when every Origin in **OwnedOrigins(T)** equals `static`. After expanding aliases and substituting bindings, OwnedOrigins(T) collects:

- the outer Origin and the Semantics target (referent, payload or View Target, raw pointee Type);
- all instantiated Type and Origin arguments, including unused and inherited ones ([§6.1.3](06-declarations-and-containers.md#613-inherited-environments-and-declaration-references));
- bases, stored Fields, payloads of every Case, Tuple components, array elements and concrete Closure captures;
- a Function Item's bound arguments, a concrete Closure's fixed signature Origins, and the fixed Origins in a common Function Type's input and result Types, OwnedOrigins(U) of an abstract Type `U` there included; only the per-call Origins that the signature itself quantifies ([§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)) are excluded. The hidden environment of a common Function Type, and the payload of a base or runtime-Contract view, were certified at erasure ([§15.8.1](#1581-object-payload-erasure)).

Recursive Types follow [§15.3.5](#1535-variance-loan-requirements-and-phantom-origins). These dependencies imply no Loan; empty containers and unselected Cases do not exempt them, so `raw/(ref/i32 during local)` is not Owned. `a outlives static` proves `a` equal to `static`. An unproven Origin gives Unknown under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)); in an executable body a local region, such as a `var` local's, is read there as its candidate ([§15.3.6](#1536-origin-inference)); a generic definition proves `Owned` only from its declared Constraints ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)).

```kimi
func fromParameter<U>(g: ref/((U) -> i32) during q, x: ref/i32 during q) -> i32
    let w: Option<ref/U during q> = .None     // Valid: g's Type is well formed, and OwnedOrigins((U) -> i32) includes OwnedOrigins(U), so it outlives q.
    return 0

func writtenInput<U>(x: ref/i32 during q, y: ref/i32 during b) -> i32
    let w: Option<ref/((ref/U during b) -> i32) during q> = .None   // Error: the input Type's fixed Origin b must outlive q, and no premise gives it.
    return 0
```

**Unresolved projections.** For an unresolved projection `P.(C).A(o…)` ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), if every Origin in OwnedOrigins(P) and every Origin argument `o…` outlives `q`, then every Origin in OwnedOrigins(P.(C).A(o…)) outlives `q`. For a reference `C` to a Contract that declares or inherits an associated Type, directly or indirectly, wherever `P is C` is proven, if every Origin in OwnedOrigins(P) outlives `q`, so does every Origin in OwnedOrigins of each Type argument and every Origin argument of the bound reference `C`, including unused arguments and those inherited from enclosing declarations ([§6.1.3](06-declarations-and-containers.md#613-inherited-environments-and-declaration-references)), whether or not a projection is written; an argument need not be passed to the ancestor that declares the associated Type. Neither implication holds in reverse. A conformance determines its associated-Type binding in its path's head scope, with the associated Type's Origin parameters ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)); at a use, every Origin in OwnedOrigins of the binding and of the bound Contract reference's Type arguments, and every Origin argument of that reference, is `static`, one of those parameters, an Origin in OwnedOrigins of the conforming Type, or a meet of such Origins. The implications give Origin relations only: even with `static` for `q`, neither proves the Constraint `is Owned` of the projection or of a Type argument.

```kimi
contract K
    associate X
    func x(self: ref/Self) -> ref/Self.(K).X

func throughSubject<T>(t: ref/T) -> i32
    T is K
    let y: ref/T.(K).X = t.x()                     // Valid: OwnedOrigins(T) outlives t's Origin, so OwnedOrigins(T.(K).X) does.
    return 0

func unrelated<T>(t: ref/T, b: ref/i32) -> i32
    T is K
    let w: Option<ref/T.(K).X during b> = .None    // Error: no premise makes OwnedOrigins(T) or OwnedOrigins(T.(K).X) outlive b.
    return 0
```

```kimi
contract Lender<E>
    associate View(a) is ref/E during a

func lent<T, E>(t: ref/T during o) -> i32
    T is Lender<E>
    let w: Option<T.(Lender<E>).View(o)> = .None   // Valid: OwnedOrigins(T) outlives o, so OwnedOrigins(E) does, which View(o) needs (§8.5.4).
    let v: Option<ref/E during o> = .None          // Valid by the same proof: View(o) is this Type.
    return 0
```

`Owned` is required by static storage, payload erasure into views, Function Type environment erasure, cyclic-factory payloads ([§13.6.2](13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle)), exclusive lending through shared access ([§15.5](#155-exclusive-origins)), a value taken past a shared layer ([§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places)) and declared Constraints only. It discharges no acquisition, Loan, destruction-order, unsafe or concurrency check. A failed `Owned` proof, also in a Function Type conversion ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)), is a Constraint failure ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)), never a Type mismatch or an Origin relation failure.

```kimi
func see(r: ref/i32) => ()

func erasure(x: ref/i32 during static)
    var s = x
    let c = func [s] () => s
    let f: () -> ref/i32 during static = c@move   // Valid: s's region reads as its candidate, x's static.
    see(f())
```

```kimi
func needOwned<T>(value: T) -> T
    T is Owned
    return value@move

unsafe func example(p: raw/i32)
    unsafe
        let u = (*p)@ref
        let a = needOwned(u)                      // Error: u's Origin has no candidate, so its equality with static is not proven.
        let v: ref/i32 during static = (*p)@ref
        let b = needOwned(v)                      // Valid: v has the Origin static; the unsafe function must guarantee its validity (§5.2.2).
```

### 15.2.4. `Transferable`

`Kimi.Transferable` is a compiler-intrinsic Contract ([§8.7.1](08-generics-constraints-and-contracts.md#871-compiler-intrinsic-contracts)), with no parameters or members. Its written name follows ordinary lookup; only the Kimi declaration has these rules. Conformance is determined structurally, never granted by a user declaration. It decides which values structured workers may receive ([§22.3.6](22-core-execution-and-foreign-functions.md#2236-structured-worker-offload)), the only worker boundary, and which immutable statics a `confined` implementation may read ([§8.11.2](08-generics-constraints-and-contracts.md#8112-confined)). It requires no `Owned`: borrows of caller storage may qualify, with their Loans kept until join. It supplies no synchronization and permits no concurrent foreign reentry.

- It visits the components of OwnedOrigins ([§15.2.3](#1523-static-and-owned)), including concrete object payloads; a callable signature alone stores no component here, though the fixed Origins of its Types still count in OwnedOrigins ([§15.2.3](#1523-static-and-owned)). Empty containers and inactive Cases do not exempt their component Types.
- Any reachable `rc`, Weak of an `rc` or raw pointer refutes it, even behind `ref` or `arc`, and so do common Function Types, runtime-Contract views and base-object views.
- The only exception is the raw pointers inside the Kimi collection Types `Array`, `Dictionary`, `Slice` and `UniqSlice` and the standard iterators of [§22.2.2](22-core-execution-and-foreign-functions.md#2222-standard-adapters-and-iterators); the implementation keeps them sound under worker use. Every other raw pointer, including the internal state of `Async.Sender` and `Async.Receiver`, refutes `Transferable`; user code cannot claim the exception.
- Recursive Types follow [§15.3.5](#1535-variance-loan-requirements-and-phantom-origins); a cycle hides no excluded component. Abstract Types need premises ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)).

```kimi
func pass<T>(value: T) -> T
    T is Transferable and Owned
    return value@move

func caller(local: ref/i32)
    let a = pass((1, "x"))                                  // Valid.
    // let b = pass(local)                                  // Error: ref/i32 during local is not Owned.
    // let c = pass(Kimi.Intrinsics.makeRc(Item.init(7)))   // Error: rc refutes Transferable.
```

## 15.3. Origin schemas, names and relations

A **binding set** maps a Type occurrence's schema slots to Origins. There are no function Origin parameter lists and no Type Origin mappings; associated Types may declare Origin parameters ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)).

### 15.3.1. Borrow annotations and binding sets

`ref/T during o` sets the Origin of one borrow layer, attached as in [§3.3.2](03-types-and-values.md#332-nested-semantics-and-origin-annotations). `during` is accepted only on `ref`, `uniq`, `objref`, `objuniq`, `raw` and a pair binder; on a pair binder it is a conditional slot, present only in the borrow cases of its admitted set ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)), and on `raw` it is the owning mark `during self`, only where [§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers) allows it. Its argument is one Origin atom (a name, `value.slot`, `set.slot`, `static` or a parenthesized expression, so `during (a and b)`). An annotation creates no Loan, extends no lifetime and performs no acquisition or conversion.

- **Binding sets.** `{name}` after a named Type names that occurrence's set. The Type's schema must be nonempty and known at definition; a duplicate name, empty braces and a set used as a scalar Origin are errors. Braces only name a set: they never apply Origins, positionally or by mapping such as `{source => x}`, and there is no whole-set equality or call-site application such as `f{a}(...)`. Positional Origin application exists only for associated Types ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)). Unused set names change no contract.
- **Single-slot binding.** For a Type whose known schema has exactly one slot, `Slice<T> during source` means `Slice<T>{v}` with `origin v.source == source`. It adds no borrow layer; in a signature, an unbound name there is quantified ([§15.3.4](#1534-names-scope-and-quantification)). Other Types reject it. A bound container qualifier `(P during o)` is this binding in a qualifier ([§F.5](appendices/F-syntax-summary.md#f5-types)): `(S during y).Item` means `(S{v}).Item` with `origin v.s == y`, under the same rules, so a qualifier Type without exactly one slot rejects it. It is a Type form; in a body, `let c: S during y = S.init(a)` fixes the slot.
- **Projection.** `value.source` selects a declared slot of the value's Type, peeling only consecutive safe-borrow layers, never Fields, Type arguments or raw pointers; `set.source` selects a slot of the named occurrence. An unknown slot is an error. A projection reads Type information only.

```kimi
func identity<T>(value: View<T>) -> View<T>{result}
    origin result.source == value.source
    return value@move

func tail<T>(values: Slice<T> during source) -> Slice<T> during source
    return values[1..]
```

```kimi
contract Source
    associate Item

struct Cursor {at}
    Self is Source
    associate Item is ref/i32 during at
    public let item: ref/i32 during at
    public init(item: ref/i32 during at) => self.item = item

struct Pair {a, b}
    Self is Source
    associate Item is ref/i32 during a

struct Window {w}
    Self is Source
    associate Item is (Cursor during w).Item     // (Cursor{v}).Item with origin v.at == w.

func peek<T>(value: ref/T, y: ref/i32) -> i32
    T is Source
    T.(Source).Item is (Cursor during y).Item
    // T.(Source).Item is (Pair during y).Item   // Error: Pair has two slots.
    return 0

func start(r: ref/i32) -> i32
    let c: Cursor during r = Cursor.init(r)      // The body's form of a fixed slot.
    // let d = (Cursor during r).init(r)         // Error: an expression qualifier takes only a binding set.
    return 0
```

### 15.3.2. Type schemas and storage

A struct or enum declares its own Origin slots in a header after its generic parameters: one or more fresh simple names. Duplicates, empty braces and redeclared inherited names are errors. Without a header the Type has no own slots, which does not make it Owned. Groups and Contracts declare no slots.

- **Names in storage** (Fields, payloads, bases) resolve to a declared slot or a visible enclosing Origin ([§15.3.4](#1534-names-scope-and-quantification)); on a raw layer the only name is `self`, the owning mark ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)); an undeclared name is an error. Nested Types inherit enclosing slots lexically.
- **Fragments** follow [§6.1.2](06-declarations-and-containers.md#612-container-fragments), including the shared Constraint region and generated members; enums cannot be split.
- **Stability.** Slot names are API ([§15.3.7](#1537-contract-comparison)). A slot that no storage uses stays a Phantom Origin ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)).
- **Storage completion.** Every stored borrow layer and aggregate slot is completed from the Type's public Origins, `static`, complete Type arguments, annotations and relations; initializers never infer it, and no hidden slot is created. A Field-local set is visible only in that Field and its clauses. Remaining Origin well-formedness conditions of stored Types (Fields, payloads and the base Type), expressed in terms of the declaring Type's slots and abstract Types, are published as part of its well-formedness. They are assumed in its declaration and proven at each use after substitution. This includes the substituted Origin well-formedness conditions that a stored Type itself publishes, the base Type's included. The conditions of a conformance's bound reference and associated-Type bindings belong to the conformance ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)).

```kimi
struct Renamed<T> {buffer}
    let data: ref/T during buffer
    let other: ref/T during souce       // Error: souce is not declared.

func forward<T>(value: Renamed<T>) -> Renamed<T>{result}
    origin result.source == value.source   // Error: Renamed has no slot source.
    return value@move
```

```kimi
struct R<T> {b}
    public let d: ref/T during b

struct S {a, c}
    public let d: ref/(ref/i32 during c) during a   // Valid: c outlives a is published as S's well-formedness.

func fieldUse(o: ref/i32, x: ref/i32 during q) -> i32
    let w: Option<R<ref/i32 during o> during q> = .None   // Error: R's well-formedness needs o outlives q, which is not proven here.
    return 0

open struct Holder<T>
    public let t: T
    public init(t: T) => self.t = t@move
struct Heir<T> {z} : Holder<ref/T during z>               // Valid: the base's condition, OwnedOrigins(T) outlives z, is published as Heir's.
    public init(t: ref/T during z) : base(t) => ()
func baseUse(o: ref/i32, x: ref/i32 during q) -> i32
    let w: Option<Heir<ref/i32 during o> during q> = .None   // Error: as for R.
    return 0
```

### 15.3.3. Declaration-attached relations

`origin a == b` and `origin a outlives b` each state one relation; several clauses are conjunctive, and there are no chains, disjunctions, negations or runtime tests. A function's or Type's clauses are in its leading region ([§7.5](07-functions-and-callable-values.md#75-function-constraints)). Fields, locals, enum Cases, associated-Type specifications and Container aliases attach clauses indented under the declaration, before any accessors or bodies; every name must be visible there.

| Owner | Obligation |
| --- | --- |
| Public function or Type | Check the definition for every admitted binding; prove the substituted premises at each use |
| Field, payload, base Type | Publish remaining Origin conditions as the Type's well-formedness ([§15.3.2](#1532-type-schemas-and-storage)); prove them at each use after substitution |
| A conformance's bound Contract reference and associated-Type bindings | Publish remaining Origin conditions as the conformance's well-formedness ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)); prove them at each use of the conformance after substitution ([§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)). Conditions on a family's Origin parameters follow [§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters) |
| Local or Container alias | Check against established evidence and the initializer; assume nothing |

A closed condition that depends on no declaration parameter is a definition-time obligation; a false one is an error.

### 15.3.4. Names, scope and quantification

In a named callable signature, an unbound simple name in a borrow annotation introduces a universally quantified Origin, also when it appears only in the result. Relations and local annotations only reference names. Specializations and inherited stored accessors keep the original contract.

| Name owner | Visible in |
| --- | --- |
| Callable signature Origin or set, or a set named in a Constraint or in a signature's or Constraint's Function Type or Callable | Its declaration's scope (the bullet below), in any order |
| Type slot | Type declaration and inherited members |
| Field, Case or associated-specification set | That declaration and its clauses |
| Base occurrence set | The Constraint region of the fragment that writes the base clause ([§6.1.2](06-declarations-and-containers.md#612-container-fragments)) |
| Associated-Type Origin parameter | Its right-hand side, formation Type and clauses ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)) |
| Local set | Its Type, clauses and the following scope |
| Container alias set | Its clauses and the document's alias scope |

- Lookup searches scopes inside out and stops at the first scope with an Origin-context candidate; a same-scope conflict among value, Origin and set roles is an error, and a wrong-role match never falls back outward. Bare Fields are no candidates without a receiver. Type-parameter names are a separate namespace.
- A new Origin or set name cannot hide a visible Origin, set, parameter or local; duplicates are errors, but mutually invisible names may repeat (Field-local sets, the sets of two `when` lists). Resolution does not depend on declaration order.
- A set named in a Constraint belongs to the declaration whose Constraint it is ([§8.2.1](08-generics-constraints-and-contracts.md#821-constraint-clauses)):
  - a function's, constructor's or function requirement's, as its signature's sets: its signature, clauses and body;
  - a struct's or enum's: its clauses and the members of every fragment, and nested Types lexically, as a Type slot is seen. In storage, such as a Field Type, the set's slot is valid only where a relation makes it a public Origin, as `origin s.at == h` does; an unrelated one is a hidden Origin, which storage completion rejects ([§15.3.2](#1532-type-schemas-and-storage));
  - a `when` list's: that conditional conformance and its implementation block ([§8.8.1](08-generics-constraints-and-contracts.md#881-conditions-and-implementation-blocks));
  - a Contract-wide clause's: that clause alone, since a Contract has no Origins.

  A set that no relation relates quantifies every choice of its Origins.
- A named nested function's signature may name visible Origins of enclosing functions. Such a name is a fixed Origin of the nested function, not a new universal one, and captures nothing at run time; a function value of the nested function depends on those Origins like any value whose Type names them. The nested function is a definition and no nested signature (below): what its signature and clauses need of these Origins is its own premise, which each use of the function proves and the declaration alone does not ask of the body around it ([§15.6.1](#1561-origin-relations-and-well-formedness)).

```kimi
// Source and Cursor as in §15.3.1; Marker and Shown are Contracts without members.
func check<T, U>(value: ref/T, other: ref/U, y: ref/i32) -> i32
    origin k.at == y                            // k is the set of the Constraint below.
    T is Source
    U is Source
    T.(Source).Item is (Cursor{k}).Item
    // U.(Source).Item is (Cursor{k}).Item      // Error: a second set k of check.
    let z: ref/i32 during k.at = y              // The body sees k.
    return 0

struct Holder<T, U, V, W> {h}
    origin s.at == h
    T is Source
    U is Source
    T.(Source).Item is (Cursor{s}).Item
    U.(Source).Item is (Cursor{j}).Item         // No relation relates j.
    Self is Marker when V is (Cursor{m}).Item   // This m belongs to this conformance,
    Self is Shown when W is (Cursor{m}).Item    // so this one is no duplicate.
    public let w: ref/i32 during s.at           // Valid: s.at is h.
    // public let v: ref/i32 during j.at        // Error: j.at is a hidden Origin.
    public func item(self: ref/Self) -> ref/i32 during s.at => self.w

contract Lens
    associate Item
    Self.Item is (Cursor{n}).Item               // n belongs to this clause alone.
    // func read(self: ref/Self) -> ref/i32 during n.at  // Error: n is not visible here.
```

**Nested signatures.** Function Types, Callable and anonymous functions introduce no named Origins: they keep per-call direct-input quantification and their own result elision ([§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)), and their set names belong to the enclosing declaration. Every aggregate slot in an input, and every borrow layer nested in one, takes its Origin from a complete Type or an outer Origin expression; an omitted one is an error, except that in a local's initialized Type and an anonymous function's parameters it is a body inference variable, fixed once ([§15.3.6](#1536-origin-inference)); in a `let` local's Type too, it is an inferred region of its body ([§15.6.5](#1565-judging-origin-relations)), never read as an Origin that the local's declaration fixes ([§15.3.6](#1536-origin-inference), [§15.6.5](#1565-judging-origin-relations)). Inner per-call Origins cannot escape their binder. Nor does a written Origin in a nested signature's input, at an aggregate slot, at a direct or nested borrow layer or as a projection's Origin argument, name a per-call Origin of that signature. A nested signature's result Type, written or inferred, is a Type of the declaration that contains it: it must be well-formed where it occurs, under that declaration's premises and the nested signature's own well-formed inputs, for every choice of its per-call Origins. Its well-formedness is never a premise of the containing body. A relation among the enclosing Origins that neither the nested signature's own inputs nor that declaration's premises give is declared with an `origin` clause; a relation of a per-call Origin must follow from the nested signature's inputs.

```kimi
func useView<T>(x: View<T>, callback: (View<T>{c}) -> ())
    origin c.source == x.source   // Fixed by the outer call.
    callback(x@move)

func narrow(q: ref/i32, r: ref/i32, make: () -> Option<ref/(ref/i32 during q) during r>) -> ref/i32 during r
    origin q outlives r           // Required: make's result needs q outlives r (Error without it).
    return q                      // Valid by the clause, never by make's Type.

func use(source: uniq/i32, bound: ref/i32) -> i32
    origin source outlives bound
    func pass(value: uniq/i32 during bound) -> uniq/i32 during bound => value
    let child = pass(source)      // bound is a fixed Origin of pass.
    child@follow = 42
    return source@follow          // Valid: child has no later use.
```

```kimi
struct U {a}
    public let x: ref/i32 during a
    public init(x: ref/i32 during a) => self.x = x

func nested(p: ref/i32) -> i32
    let c1 = func [] (x: ref/i32, y: U during x) -> i32 => 0                               // Error: y's set names x's per-call Origin.
    let c2 = func [] (x: ref/i32, y: ref/(ref/i32 during x) during static) -> i32 => 0     // Error: a nested layer names x's per-call Origin.
    let c3 = func [] (x: ref/i32, y: ref/i32 during x) -> i32 => 0                         // Error: y names x's per-call Origin.
    let c4 = func [] (x: ref/i32, y: ref/(ref/i32) during static) -> i32 => 0              // Valid: the nested layer's Origin is omitted.
    return 0
```

### 15.3.5. Variance, Loan requirements and Phantom Origins

**Variance.** A safe borrow is covariant in its outer Origin. `uniq`, `obj`, `objuniq` and `raw` are invariant in their target; every other Semantics is covariant in its target, because `ref`, `objref`, `rc` and `arc` grant no mutation ([§15.6.2](#1562-place-overlap-and-conflicts)). In declaration variance the original `s/T`, annotated or not, counts as covariant whatever its binder admits, because it carries the argument `W`'s own layers ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)), which give the variance; an `s/U` for another `U` ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)) has no such argument. Every other pair layer, and the original in a generic body, is invariant in its target when the admitted set of its binder ([§8.3.4](08-generics-constraints-and-contracts.md#834-semantics-admitted-set)) contains one of these invariant Semantics, and covariant otherwise. Function parameters reverse polarity. A concrete Closure Type's instantiation Origins and Type arguments take their variance from their occurrences in its call signature ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)): equal occurrences keep their variance, and one named at different variances or not named is invariant; a Function Item Type's instantiation Origins and Type arguments are invariant. A Type derives its variance from its storage and, for a struct, its virtual slots. There are no variance annotations.

**Virtual slots.** For variance alone, each virtual slot that a struct declares contributes as a stored Function Type with the original's signature without its receiver parameter, whose Origin stays a per-call one. The rules of Input premises, below, also apply to the Origin premises that the original's `origin` clauses and Constraints and the well-formedness of its result give its body; a Constraint `P is C` from which [§15.2.3](#1523-static-and-owned) bounds an Origin `x` of the reference `C` gives the premise that `x` outlives the meet of OwnedOrigins(P). An inherited slot contributes through the base Type; an override adds no occurrence. These rules preserve the contract of the implementation that the Dynamic Type selects ([§6.4.3](06-declarations-and-containers.md#643-calls-and-conditional-slots)).

**Projections.** An associated-Type projection that Type identity makes one with another Type, by a selected binding or by a premise ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), has that Type's variance. Where only unresolved projections are identified with each other, each is invariant in its own subject and arguments. Any other is invariant in its subject, its bound Contract's arguments and its Origin arguments. Where an instance of a declared Type resolves a projection that the declaration stores, the instance takes the variance of the Type stored there; in every other respect variance is one per declaration (Fixed points and Phantom Origins, below). The declaration itself is checked from its own premises alone ([§8.15.1](08-generics-constraints-and-contracts.md#8151-universal-verification)).

**Input premises.** Variance preserves the Origin premises that a call signature's inputs supply to its body. Each such premise `L outlives R` contributes a covariant occurrence of `L` and a contravariant occurrence of `R` in that signature. Equality contributes both directions. When `L` is a meet, the premise counts only as one premise `a outlives R` for each operand `a` of `L` ([§15.3.6](#1536-origin-inference)). Premises that hold unconditionally, including `a outlives a`, `static outlives a` and `a outlives (a and b)`, contribute no occurrences; a premise holds unconditionally exactly when the solver rules of [§15.3.6](#1536-origin-inference) prove it from no premises, neither itself nor any other. A meet `R` remains one end, and each of its operands takes `R`'s occurrence. These occurrences combine with all other occurrences under the ordinary variance rules. The premises include the inputs' well-formedness conditions ([§15.6.1](#1561-origin-relations-and-well-formedness)) and the declared Origin relations of their Types after substitution ([§15.3.3](#1533-declaration-attached-relations), [§15.6.4](#1564-calls)), including those supplied through Type parameters. A premise supplied by an argument of one of the declaration's own Type parameters contributes no occurrence if it is already required for that argument's own well-formedness or by its declared Origin relations when the instance is formed. The same rule applies to common Function Types and the call signatures of concrete Closure Types.

**Fixed points.** Variance, Phantom status, OwnedOrigins, `Transferable` and the published Origin conditions, a Type's ([§15.3.2](#1532-type-schemas-and-storage)) and a conformance's ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), are computed once per declaration (Phantom status and the conditions once per admitted Semantics case of its pair binders), in terms of its own Type parameters and slots, never by expanding instantiations. Each is the least fixed point from the bottom value (unused, Phantom, empty set, no exclusion, no condition), so recursive Types, including non-regular ones such as a Field `rc/Nest<(T, T)>?`, terminate.

**Phantom Origins.** A slot is **Phantom** when no chain of stored Fields, including slots of nested Types bound to it, reaches a stored safe reference or a `Loan<T>` Field. It keeps its dependency but grants no validity, Loan, Copy or access. An owning raw layer's pointee counts as stored content of its Type ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)). A Type argument counts as stored where its generic declaration stores the Type parameter it binds: such a chain passes through the argument only where a chain of that declaration reaches the parameter, and there it reaches the argument's Origins that this occurrence of the parameter keeps (`s/T during b` keeps `b` in place of the argument's outer Origin, [§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)). Variance stays one per declaration: a slot that is Phantom in every admitted case is invariant, unless such a chain reaches it in a stored Function Type's signature or in a stored concrete Closure's call signature or instantiation Origins and Type arguments; then it takes its variance like any other slot (Variance, Virtual slots and Input premises, above). A virtual slot is not storage for determining Phantom status and does not by itself remove the invariance of a Phantom slot.

**`Kimi.Loan<T>`** is a zero-sized compiler-managed struct that expresses a dependency without storage. `T` must be a borrow Type with outer `ref`, `uniq`, `objref` or `objuniq`. A `Loan<T>` Field counts as storing a `T` for all slot properties and on a lending path ([§15.5](#155-exclusive-origins)); it is Copy when `T` is, has no address and grants no access. `Loan<T>.init(value: T)` is safe and keeps the borrow's dependency; destroying it ends only its own responsibility, and the Loan stays live while the values that carry it are used ([§15.6](#156-borrow-checking)). The Field also stands for storage that its holder reaches by a raw pointer and whose Places no Type shows: a borrow of any Type that is given out through a borrow of the holder, `during self`, counts as formed through that borrow ([§15.5](#155-exclusive-origins), [§15.6.4](#1564-calls)); given out under the holder's own slot Origin, `during self.a`, it does not, and the code that forms it answers for its exclusivity and for its storage ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)). `Slice<T>` ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)), `UniqSlice<T>` (invariant, [§4.8.4](04-arrays-indexing-and-slices.md#484-views-and-uniqslice)) and `Array<T>` ([§4.5](04-arrays-indexing-and-slices.md#45-array-ownership)) take slot properties from their own rules; `Weak<S>` counts as storing an `S` ([§3.2.2](03-types-and-values.md#322-weak-references)) and `Dictionary<K, V>` as storing a `K` and a `V` ([§4.9](04-arrays-indexing-and-slices.md#49-dynamic-collections)).

```kimi
struct Window<T> {source}               // Covariant in T and source.
    let loan: Loan<ref/T during source>
    let data: raw/()

struct Node<T> {a}
    let value: ref/T during a
    let next: Option<rc/Node<T>{n}>
        origin n.a == a                 // Recursion adds nothing; a is covariant.

struct Callback {input}                 // Contravariant in input, a Phantom slot only call's parameter names.
    let call: (ref/i32 during input) -> i32

struct Hook {input}                     // Contravariant in input, a Phantom slot only the stored Closure's parameter names.
    let call = func [] (y: ref/i32 during input) -> i32 => 0

struct Reader<T>
    let call: (T) -> i32

struct Feed {f}                         // Contravariant in f, a Phantom slot only Reader's call parameter reaches.
    let reader: Reader<ref/i32 during f>

struct Marker<T>
    let count: i32

struct Tagged {a}                       // Invariant in a, a Phantom slot no chain reaches.
    let marker: Marker<ref/i32 during a>

open struct Sink<T>                     // Invariant in T: last gives a covariant occurrence, accept's parameter a contravariant one.
    public let last: Option<T>
    public init() => self.last = .None
    public virtual func accept(self: objref/Self, value: T) -> () => ()

func narrowed(v: objref/Sink<ref/i32 during static>, x: ref/i32 during w) -> ()
    let s: objref/Sink<ref/i32 during w> = v   // Error: an override written for static would receive x as a static reference.
    s.accept(x)
```

```kimi
struct Holder<s/T> {a}
    s is owner or uniq
    let item: s/T during a          // a is Phantom in the owner case only.

func cached(h: Holder<i32> during static) => ()              // Valid: the owner case stores no reference.
func lent(h: Holder<uniq/i32 during r> during static) => ()  // Valid, but no such h exists (§15.2.3).
```

### 15.3.6. Origin inference

Inference variables are placed only at unresolved positions, constrained by variance, relations and uses.

| Position | Candidate |
| --- | --- |
| Covariant | Unless fixed by equality, the meet of all upper bounds |
| Invariant | The proven equality; otherwise the covariant, else the contravariant candidate |
| Contravariant | A lower bound proven to outlive every other lower bound |

Variables connected by a cycle of `outlives` relations are equal and solved as one, except that a `let` local's region whose declaration fixed no candidate is not merged with another variable for candidate formation by a cycle formed by later uses. It retains no candidate and may itself be a bound in another variable's candidate under the rules below. In a Semantics case where the upper bounds of a `var` local's covariant region, own relations aside, lead through upper bounds alone to the region of a shared Borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) and to no fixed or finite Origin, as u's do after `var u = (*p)@ref`, that region is in every rule a `let` local's region whose declaration fixed no candidate. For a per-call Origin of a callable signature in a call or a contract comparison, a position's polarity is the direction of the bound it gives: a position that gives an upper bound is covariant and an input position that gives a lower bound is contravariant; a result reverses the bound, so its contravariant positions are covariant. A lower bound that a result gives makes no variable contravariant; a variable at no covariant or contravariant position takes the covariant candidate, else the contravariant candidate. A variable at both covariant and contravariant positions is solved as invariant. A variable's positions are only those at which the declaration, call, contract comparison or other expression that introduces it places it; a later use, also one that names the variable, gives it bounds and no position ([§15.4.4](#1544-locals-and-independent-type-expressions)). A relation of a callee's contract that holds unconditionally as declared, such as `static outlives a` ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)), gives no bound. A variable's positions are counted in each Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)): a pair layer's outer Origin is a position only in the cases where its binder is a borrow ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)), while the variance of a declared Type's slots stays one per declaration ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)). Each remaining variable takes its candidate from its row using only bounds of that row's kind; an invariant one without a proven equality uses its upper bounds for the covariant candidate, else its lower bounds for the contravariant candidate. Each variable's other bounds are then checked against its candidate. A contract comparison ([§15.3.7](#1537-contract-comparison)) is solved in each admitted Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)) alone, from the positions, bounds and premises of that case. An `origin` clause counts in every case, also where an Origin that it names belongs to a pair layer that is no borrow in the case ([§15.4.3](#1543-result-defaults)). The lower bounds of a per-call Origin of the implementation there, also in an executable body, are those recorded and every fixed Origin and meet that the comparison's relations lead to from it through other per-call Origins, a meet once for each choice of its operands ([§15.6.5](#1565-judging-origin-relations)). Where a position gives such an Origin no bound, its pair layer being no borrow in the case or the Origin an operand of a meet, the fixed Origin or meet that the requirement has at that position joins its upper bounds, for the forming of candidates alone, if the premises of the case prove it to outlive every fixed Origin and meet among those lower bounds. Where the contravariant row gives such an Origin no candidate, the covariant row is used. To determine whether a candidate exists, follow only the bounds that the variable's row uses to form a candidate. At each variable reached, apply that variable's own row in turn; a variable at no covariant or contravariant position follows its upper bounds, else, where they give no candidate, its lower bounds. If no fixed or finite Origin ([§15.6.5](#1565-judging-origin-relations)) or `static` is reached, the variable has no candidate. A bound in the other direction only checks the candidate's fit and cannot establish its existence ([§15.6.5](#1565-judging-origin-relations)). The candidate is formed from the bounds as recorded, so following decides only whether one exists: a bound that is another variable stays that variable, whose own candidate is read in turn (variables solved as one being one); where reading in turn comes back to a variable whose candidate is being read, every variable on that reading cycle (variables solved as one counting as one) takes its own candidate, in which a bound that is another of them stays that variable, its candidate not read in turn, and is neither a proven lower bound nor one of the other lower bounds that a contravariant candidate is proven to outlive, so no candidate depends on the order of reading. In an executable body the lower bounds of a variable solved from its lower bounds, other than a `let` local's region, are instead every fixed Origin, finite Origin, meet and `let` local's region without a candidate that the body's relations lead to from it through the inner nodes of a chain, a meet once for each choice of its operands ([§15.6.5](#1565-judging-origin-relations)), where a `let` local's region without a candidate, and any other region without a candidate whose own row is upper bounds, one of which reaches the region of a shared Borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)), such as a call's fresh region for an argument `(*p)@ref`, also give themselves as a choice; a meet that then names the variable itself is none of them, nor is the Origin of an inferred result ([§15.8.2](#1582-closure-dependencies)), nor a `let` local's region that the rule below makes no bound in the variable's candidate, through which the relations still lead on. Where these rules leave such a variable no lower bound, it has no candidate. Any other inferred region that such a variable outlives, such as a `var` local's with a candidate, is only an inner node there: it gives neither itself nor its candidate, which it gives as an operand of a meet alone ([§15.6.5](#1565-judging-origin-relations)); a region that a call has fixed is read as that value, as stated below. Giving itself as a choice for candidate formation does not make the region a fixed or finite Origin or an end of a chain, and gives no premise for proving other relations ([§15.6.5](#1565-judging-origin-relations)). A `let` local's region has only the candidate its declaration fixes ([§15.4.4](#1544-locals-and-independent-type-expressions)). A variable of that declaration, the local's or one that its initializer or Subject forms, is no bound in the candidate of another variable of that declaration or of an earlier one when, in every admitted Semantics case, its own bounds present in that case, followed without passing that other or the variable itself, reach nothing, or only regions of `let` locals without a candidate; it is checked against that candidate as the other's other bounds are, and it stays an operand of a meet that names it. Where that other is one variable in some Semantics cases and several in others, it is in each case the one in whose candidate the variable would otherwise be a bound, whatever the order of declaration, and each of them where there are several. A meet that is a lower bound in that candidate and whose operands are all variables so excluded from it is no bound in it either; like them, it is checked against the candidate. It stays a bound where the body's relations lead from one of its operands, through the inner nodes of a chain ([§15.6.5](#1565-judging-origin-relations)), to a fixed or finite Origin or to another meet that stays a bound in the candidate; meets that lead only to one another do not stay. Each choice of its operands ([§15.6.5](#1565-judging-origin-relations)) that names any other Origin, such as the region of a `let` local without a candidate that is declared before the candidate's variable, stays a bound. Once a call made by the declaration has fixed a region, every other candidate reads that region as the value fixed by the call, before determining whether to exclude it as a bound. This applies even when the fixed value is itself a region without a candidate. For this exclusion, where the variable is the local's region and that other belongs to an earlier declaration, every bound that the body's relations give the region in that case is followed, its lower bounds as well as its upper bounds, not only those its row uses to form a candidate; otherwise, and at each variable reached, only the bounds of the variable's own row are followed, as above. A variable whose bounds reach anything else in some case is excluded by this rule in no case; each case keeps its own bounds and the premises of its proofs ([§15.6.5](#1565-judging-origin-relations)). Where a variable and another are fresh regions of one call ([§15.6.4](#1564-calls)) or per-call Origins of one contract comparison ([§15.3.7](#1537-contract-comparison)), also outside a `let` local's declaration, the rule is instead applied in each admitted Semantics case alone: the variable is no bound in that other's candidate in each case where its own bounds present in that case, followed as above, reach nothing, or only regions of `let` locals without a candidate, whatever they reach in another case. This forms candidates only: in every case each relation that names the variable still bounds the variable's own candidate and must hold, and this exclusion never replaces the variable by `static` or another Origin. In the body that declares the local, outside a contract comparison made there ([§15.3.7](#1537-contract-comparison)), a bound that is that region is instead that candidate, or, where there is none, the region itself, which then counts as reached. There, two lower bounds of a contravariant candidate are ordered as the solver below proves from the premises and these two rules alone. A fixed Origin outlives a finite one whose bound is that body ([§15.6.5](#1565-judging-origin-relations)). Where one of the two is such a region without a candidate or a finite Origin whose bound excludes only `static` ([§15.6.5](#1565-judging-origin-relations)), alone or as an operand of a meet, the body's Proven relations ([§15.6.5](#1565-judging-origin-relations)), with the premises, also prove the one they lead from to outlive the other; they are no premise, and never prove a relation between fixed Origins ([§15.6.1](#1561-origin-relations-and-well-formedness)). If its row has no candidate, the variable is a local region in an executable body ([§15.6](#156-borrow-checking)), never replaced by `static`; elsewhere an annotation is needed. In this section, a stored Property's declaration initializer and a parameter's default ([§7.2.3](07-functions-and-callable-values.md#723-default-evaluation)) each count as an executable body of their own for the inference variables they introduce. A local region formed there never becomes an Origin of the stored Property's Type ([§15.3.2](#1532-type-schemas-and-storage), [§11.6](11-properties.md#116-property-types-and-origins)): where that Type is taken from the initializer, it must not name the region. Inference is judged after overload selection and never makes a candidate inapplicable.

**Equalities of a local declaration or call.** In a local declaration, an equality that follows from its attached Origin relations and the Origin conditions that the declared Types in its written or inferred Type publish ([§15.6.1](#1561-origin-relations-and-well-formedness)) after substitution, taken together, fixes the corresponding inference variable just as a written equality does. Except in a projection that counts as one outside it ([§15.6.1](#1561-origin-relations-and-well-formedness)), a declared Type in a nested signature's input gives none: its conditions are premises of that signature ([§15.3.4](#1534-names-scope-and-quantification)). In particular, a slot required to outlive `static` is equal to `static` ([§15.2.3](#1523-static-and-owned)). A call's fresh regions are fixed in the same way by the callee's substituted Origin relations and the conditions that the declared Types in its instantiated parameter and result Types publish ([§15.6.4](#1564-calls)). A borrow layer's own well-formedness ([§15.6.1](#1561-origin-relations-and-well-formedness)), in a local's Type or in the callee's parameter and result Types, fixes no variable. In a local's Type, a relation of a borrow layer's own well-formedness, or an Origin condition that a declared Type there publishes ([§15.3.2](#1532-type-schemas-and-storage)) other than in such an equality, is an own relation of the local if it mentions an inference variable introduced for the local's Type. Whether a variable has a candidate in a Semantics case, and from its upper or its lower bounds, and whether it is excluded as a bound, is determined without own relations, also where they close a cycle; such a cycle merges no variable without a candidate with another for candidate formation. Own relations then join the candidate's bounds of the same side by the rules for bounds in the paragraph on candidates; if the row then gives none, the candidate of the remaining bounds stays. Each own relation is checked against the candidates or, where there is none, judged on the inferred regions ([§15.6.5](#1565-judging-origin-relations)). A well-formedness relation in a local's Type that mentions no such variable contributes bounds to candidate formation under the ordinary rules for uses of existing Origins ([§15.4.4](#1544-locals-and-independent-type-expressions), [§15.6.5](#1565-judging-origin-relations)). Here a variable that an equality fixes is the Origin it is fixed to, and a nested signature's input gives none of these relations, with the exception above. These relations stay obligations: all relations of the declaration or call, including those from the initializer or the arguments, must hold with the variable so fixed. A later use establishes no such equality for the declaration ([§15.4.4](#1544-locals-and-independent-type-expressions)).

```kimi
func needOwned<T>(value: T) -> ()
    T is Owned

struct Kept {s}
    Self is Copy
    origin s outlives static
    public let p: Option<ref/i32 during s>
    public init(p: Option<ref/i32 during s>) => self.p = p

unsafe func keptBorrow(p: raw/i32)
    unsafe
        let h = Kept.init(.Some((*p)@ref))
        needOwned(h)                              // Valid: Kept publishes s outlives static, so h's slot is static; the unsafe function must guarantee the borrow's validity (§5.2.2).
        needOwned(Kept.init(.Some((*p)@ref)))     // Valid: the call's region is fixed in the same way.
```

```kimi
struct D {s}
    public let v: ref/i32 during s

func wellFormedOnly(q: ref/i32, w: ref/i32 during a) -> i32
    let b: (Option<D{y}>, Option<ref/(ref/i32 during q) during y.s>) = (.None, .None)
    let e: Option<ref/i32 during y.s> = .Some(w)   // Valid: q outlives y.s alone gives y.s no candidate, and a outlives y.s holds on its inferred region.
    return 0

func layerJoins(w: ref/(ref/i32 during c) during a, u: ref/(ref/i32 during c) during o) -> i32
    let y: ref/(ref/i32 during o) = w              // Valid: w gives y's outer Origin the bound a, and the layer's bound o joins it: (a and o).
    return 0

func laterPosition(a: ref/i32) -> i32              // C as in perCase.
    var k: Option<C{v}> = .None                    // v.s is at a contravariant position only.
    let g: Option<ref/(ref/i32 during a) during v.s> = .None   // A later use: the upper bound a, and no position.
    let d = func [k@move] (w: ref/i32 during a) -> ref/i32 during v.s => w   // Error: v.s has no lower bound, so no candidate, and a outlives v.s is not proven.
    return 0
```

The solver uses exactly these rules: reflexivity; transitivity; `static` outlives every Origin; substitution of `==`; the laws of [§15.2.2](#1522-ordering-and-intersection); the implications of [§15.2.3](#1523-static-and-owned); `a outlives (a and b)` and `b outlives (a and b)`; and `(a and b) outlives c` exactly when `a outlives c` and `b outlives c`. A meet on the right is never split into separate requirements, but `x outlives a` proves `x outlives (a and b)`. Entailment does not depend on the order or repetition of premises and forms no Origin beyond the queried expressions, the premises and their subexpressions. Unknown is distinct from Refuted and is decided under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)).

```kimi
func choose<T>(x: ref/T, y: ref/T) -> ref/T  // Result Origin: (x and y).
    return x                                 // Valid: x outlives (x and y).

// later(w: ref/i64 during a) -> (ref/i64 during a) -> i32: a is covariant; both positions give an upper bound.
```

```kimi
struct C {s}
    public let call: (ref/i32 during s) -> i32
    public init(call: (ref/i32 during s) -> i32) => self.call = call@move

func perCase<s/T>(hr: C, z: ref/i32) -> i32
    s is owner or ref
    origin z outlives hr.s
    var b: (C{x}, Option<s/i32 during x.s>) = (hr@move, .None)
        origin z outlives x.s
    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during z => w   // Error: where s is owner, x.s's candidate is hr.s, and hr.s outlives z is not proven.
    return 0
```

```kimi
func g3(x: ref/i32 during q, e: Option<Option<ref/i32 during q>>) -> ref/i32 during q => x

func earlierLet(y: ref/i32) -> i32
    let e: Option<ref/i32> = .None   // e's region has no candidate.
    let t = g3(y, .Some(e))          // q's bounds are y and e's region, which counts as reached: q's candidate is (y and e's region).
    let w: i32 = 3
    let m: ref/i32 during t = w@ref  // Valid: no chain from e's region reaches a fixed or finite Origin, so in judging this borrow that operand offers no choice.
    return m@follow

func earlierLetInClosure(y: ref/i32) -> ref/i32 during y
    let e: Option<ref/i32> = .None
    let t = g3(y, .Some(e))
    let k = func [t] () -> ref/i32 during y => t   // Error: in k, e's region is a fixed Origin with no premise, so it is not proven to outlive y.
    return k()
```

```kimi
// C and D as in perCase and letNoCandidate.
func twoCases<s/T>(a1: ref/i32) -> i32
    s is owner or ref
    var h: Option<C{x}> = .None
    let b: Option<D{u}> = .None
    let g1: Option<s/(ref/i32 during a1) during u.s> = .None      // Where s is ref, a1 outlives u.s; where s is owner, u.s reaches nothing.
    let e1: Option<ref/(ref/i32 during x.s) during u.s> = .None   // u.s is a lower bound of x.s in both cases.
    let d = func [h@move] (w: ref/i32 during u.s) -> ref/i32 during x.s => w   // Valid: u.s is excluded in no case, so x.s is u.s in both.
    return 0
```

```kimi
func pick<s/T>(w: ref/i32 during p0, v: s/T during a0) -> ref/i32 during q
    s is owner or ref
    origin p0 outlives q
    origin a0 outlives q
    return w

func perCaseCall<s/T>(w: ref/i32 during p, v: s/i32 during a, x: ref/i32 during c) -> i32
    s is owner or ref
    origin c outlives a
    let t = pick<s/i32>(w, v@move)                // Where s is owner, a0's bounds, q aside, reach nothing: a0 is no bound in q's candidate, so t is p.
    let e: Option<ref/i32 during t> = .Some(x)    // Error: where s is owner, c outlives p is not proven.
    return 0
```

```kimi
// C and D as in perCase and letNoCandidate.
func ordered(z: ref/i32) -> i32
    var h: Option<C{x}> = .None
    let b: Option<D{u}> = .None                                  // u.s has no candidate.
    let g2: Option<ref/(ref/i32 during u.s) during z> = .None    // A later use: u.s outlives z, Proven in this body.
    let e1: Option<ref/(ref/i32 during x.s) during u.s> = .None  // u.s is a lower bound of x.s.
    let e2: Option<ref/(ref/i32 during x.s) during z> = .None    // z is a lower bound of x.s.
    let d = func [h@move] (w: ref/i32 during u.s) -> ref/i32 during x.s => w   // Valid: g2 proves u.s to outlive z, so x.s is u.s.
    return 0
```

```kimi
struct H {a}
    public let n: i32
    public init(x: ref/i32 during a) => self.n = 1

enum E {a}
    A(ref/i32 during a)
    B

struct Stored
    public let n = H.init($abort("x")).n    // Valid: the call's region is a local region of the initializer; n's Type is i32.
    public let e = E.B                      // Error: e's Type would keep the initializer's local region as E's slot a; annotate it (§11.6).
```

### 15.3.7. Contract comparison

Well-formedness is a definition premise and a use-site obligation ([§15.6.1](#1561-origin-relations-and-well-formedness)). Slots have declaration-bound identity.

- **Equality** compares normalized structure, quantification, conditions, bindings and guarantees, each side normalized under its own premises. Origin or set spelling alone distinguishes neither overloads nor specializations. Slot names are API.
- **Compatibility** admits every call the requirement allows and gives at least its result guarantees. Required universal Origins are rigid; only the implementation's instantiable call Origins may be solved, in each admitted Semantics case ([§15.3.6](#1536-origin-inference)). A body inference variable ([§15.3.4](#1534-names-scope-and-quantification)) on either side is solved too: each position of the comparison gives it the bound its polarity gives at a use ([§15.3.6](#1536-origin-inference)), on the required side as on the implementation's, and the comparison's relations on it hold when its candidate satisfies them; it is never judged from premises. Inputs are checked as `required <: implementation` and results as `implementation <: required` ([§3.8](03-types-and-values.md#38-type-relations-and-operations)), and implementation conditions are proven from the requirement's premises, in a conformance from those of its conformance scope ([§8.8.2](08-generics-constraints-and-contracts.md#882-verification-and-use)), except as [§15.6.1](#1561-origin-relations-and-well-formedness) judges a comparison made in an executable body. Receivers, environments, authority and Loans are checked separately, in every admitted Semantics case.

```kimi
func use(p: ref/i32, q: ref/i32) -> i32
    let h = func [] (o: Option<ref/i32>) -> i32 => 0           // o's inner Origin w is a body inference variable (§15.3.4).
    let k: (Option<ref/i32 during p>) -> i32 = h@move          // Valid: p outlives w, and w is solved.
    let f = func [] (o: Option<ref/i32 during p>) -> i32 => 0
    let g: (Option<ref/i32>) -> i32 = f@move                   // Valid: g's omitted Origin v outlives p, and v is solved.
    let s: (Option<ref/i32 during q>) -> i32 = func [] (o: Option<ref/i32 during p>) -> i32 => 0
                                                               // Error: q outlives p is not proven (fixed Origins).
    return 0
```

```kimi
contract Picker
    func pick<s/T>(self: ref/Self, value: s/i32 during q, other: ref/i32, note: Option<s/T>) -> ref/i32
        s is owner or ref

struct First
    Self is Picker
    public init() => ()
    public func pick<s/T>(self: ref/Self, value: s/i32 during q, other: ref/i32, note: Option<s/T>) -> ref/i32 during (self and q and other)
        s is owner or ref
        return other                       // Valid: where s is ref, q is the requirement's q; where s is owner, nothing bounds q from above, and q is (self and other).
```

Origins have no run-time representation: they add no runtime arguments or lifetime tags.

## 15.4. Origin completion and elision

A contract is completed once, at definition: inherited complete Types are kept, names resolved, annotations and relations normalized, and the remaining omitted positions completed by the rules below. Naming a binding set does not suppress omission, and a named function's contract is never inferred from its body.

### 15.4.1. Explicit result relations

For an ordinary callable's aggregate result slots:

1. Keep established complete or inherited bindings and positions fixed by an annotation or by equality with an existing Origin expression.
2. Universally quantify the unbound result slots that remain in nontrivial `outlives` relations after the explicit `origin` clauses are normalized, subject to those relations.
3. Apply result elision ([§15.4.3](#1543-result-defaults)) to the remaining slots. Equalities that connect only unresolved result slots form one class, and every position in a class must receive the same default. If the defaults differ, or a position has no default, the declaration is an error and needs an explicit result relation.

Well-formedness alone never makes an omitted slot universal. Tautologies such as `static outlives x` and `x == x` change neither omission nor quantification.

### 15.4.2. Position rules

After aliases, grouping and redundant owner prefixes are normalized, an omitted Origin of a safe-borrow layer or aggregate slot is completed by its position; a raw layer states no Origin, so none is completed for it ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)).

| Position | Omitted Origin |
| --- | --- |
| Direct borrowed parameter or receiver | An independent Origin for that input's outer layer |
| Aggregate or nested borrow layer in an input of a named callable ([§15.3.4](#1534-names-scope-and-quantification) for a nested signature) | An independent universal Origin per unresolved slot and per nested layer |
| Function result | [§15.4.3](#1543-result-defaults); an omitted whole result Type is Unit |
| Local with an initializer | Inferred ([§15.4.4](#1544-locals-and-independent-type-expressions)) |
| Local without an initializer, Field, payload | Must be complete from explicit information |
| Type in a Constraint, outside a Function Type | Must be complete from explicit information |
| Static storage | Requires `Owned` and [§11.8](11-properties.md#118-static-storage); shared layers and aggregate slots default to `static`; an exclusive layer is an error |
| Accessor or specialization | The inherited contract first; getter results use the getter receiver |
| Adaptation Target, test or cast target | From the operand ([§13.5.1](13-operators-and-assignment.md#1351-forms-and-adaptation-targets), [§13.6.5](13-operators-and-assignment.md#1365-checked-casts-and-target-completion)) |

Input completion recurses through Type arguments, Tuple and array elements and Semantics targets, not through Fields, complete Types or callable boundaries; distinct inputs, slots and layers stay independent. Constructors keep the Type's result contract. An original `s/T` ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)) keeps its bindings, and a reconstructed `s/U` keeps conditional slots ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)).

```kimi
func isFive(x: Option<ref/i32>) -> bool      // Valid: the nested layer gets an independent Origin.
    return match x
        .Some(let v) => v@follow == 5
        .None => false

func store(target: uniq/(ref/i32), value: ref/i32)
    target@follow = value                    // Error: two independent Origins; name them and add an `origin` clause.
```

### 15.4.3. Result defaults

Each remaining omitted result Origin is completed independently:

1. With direct borrowed inputs, including borrowed receivers, use the meet of all their outer Origins, never those of nested layers or aggregate slots.
2. Otherwise a shared layer defaults to `static`, and an exclusive layer needs an explicit contract.
3. Otherwise an aggregate slot defaults to `static` only when every input Type is provably `Owned` (true with no inputs); else it needs an explicit contract.

Conditional direct-borrow inputs are evaluated in every admitted Semantics case. In each case only the inputs that are direct borrows in that case contribute their outer Origins: a conditional direct-borrow input contributes none in a case where its binder is not a borrow, even where its Type writes one (`a: s2/i32 during q`). The Origin so written and the Origin relations written on it still exist in that case ([§15.3.4](#1534-names-scope-and-quantification)). Elision never adds an `Owned` Constraint. For `func f<T>(x: ref/T? during a) -> ref/T`, `x` is not a direct borrowed input, so the result is `static`.

```kimi
func first<T>(x: ref/T) -> ref/T => x                 // during x
func choose<T>(x: ref/T, y: ref/T) -> ref/T => y      // during (x and y)
func view<T>(x: ref/T) -> View<T> => makeView(x)      // source: x
func invalid<T>(x: View<T>) -> View<T> => x@move      // Error: a result relation is required.

func pq<s2/U>(a: s2/U during q, b: ref/i32) -> ref/i32   // during (q and b) where s2 is ref; during b where s2 is owner
    s2 is owner or ref
    return b
```

### 15.4.4. Locals and independent Type expressions

A local's declaration fixes its Type and inference variables; later uses constrain them without reopening inference, and later assignments must fit the same contract. Without an initializer, equalities or established proofs must fix every slot. Unresolved obligations are decided under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)); uncertainty never becomes an invented `static` or an erased dependency. Attached clauses are collected with the Type annotation; in them, `view.source` names the declared Type's slot. A Type expression in a body is bound by attaching relations to its declaration; set names in an initializer's written Type expressions belong to the local declaration, and an intermediate Container qualifier is named `(Outer<T>{o}).Inner<U>`. Leading function clauses cannot name body Type occurrences. A Container alias's clauses cannot reference runtime values or another file's bindings.

Ordinary storage keeps complete Types and actual Loans through acquisition, Move, Copy, calls and destruction, with no blanket `Owned` requirement; heap placement never extends a referent's lifetime.

## 15.5. Exclusive Origins

An exclusive borrow is unique because of the conflict rules ([§15.6.2](#1562-place-overlap-and-conflicts)) and Reborrow containment ([§15.6.3](#1563-reborrowing-and-region-splitting)), not because of its Origin. Hence a `uniq` result Reborrowed through an exclusive receiver must lie within that receiver's Origin; a violation is an error.

The signature `(self: uniq/Self) -> uniq/T during self.source` is valid, but a body cannot satisfy it by Reborrowing a stored Field through `self`: such a Reborrow is contained in `self`'s Origin, so returning it is an error at the return. Raw storage splitting implements this signature with an unsafe `uniq` borrow of a raw Place ([§15.6.3](#1563-reborrowing-and-region-splitting)).

```kimi
struct View<T> {source}
    let data: ref/T during source

    func get(self: ref/Self) -> ref/T during self.source
        return self.data          // Copy of the stored reference keeps source.

struct UniqView<T> {source}
    let data: uniq/T during source

    func getUniq(self: uniq/Self) -> uniq/T during self
        return self.data          // Reborrow through self; self stays borrowed.

    func intoUniq(self: Self) -> uniq/T during self.source
        return self.data@move     // Consumes the view, so the capability is not reused.

    func detach(self: uniq/Self) -> uniq/T during self.source
        return self.data          // Error: a Reborrow through self stays within self.
```

**Exclusive lending through shared access.** Where a body lends storage exclusively from an input through a shared layer (ref, objref, rc or arc), the referent Type of the exclusive borrow must be Proven Owned ([§15.2.3](#1523-static-and-owned)). This requirement applies also to storage lent through a borrow held in a result or written value, and to an exclusive borrow formed by unsafe code. An exclusive borrow supplied independently of that shared access is unaffected. A body lends a borrow when it gives the borrow, or a value that keeps its Origin, to its result, to storage the body does not own ([§15.6](#156-borrow-checking)) or to a call. It lends storage from an input through a shared layer when the exclusive borrow refers to a Place of storage that a value reached from that input past a shared layer ([§15.6.2](#1562-place-overlap-and-conflicts)), also through a raw pointer, answers for: that value's own Places, a handle's payload, or storage it owns through an owning raw layer ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)), whose values only code acting for it ends or takes and which only such code releases. The pointer through which the borrow is formed, and the write authority that an operation contract gives that pointer ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)), change nothing: a Place of such storage to which a foreign function returns a pointer is still lent from the input, and an exclusive borrow is supplied independently of the shared access only when no such value answers for its storage, as for storage reached from an exclusive input through no shared layer, storage the body owns, or storage that no value owns.

The requirement is judged on the contract, as its callers read it ([§15.6.4](#1564-calls)): a function, constructor, accessor, `drop`, Closure or foreign function, a requirement included, whose result or a part of it at any depth, or storage it may write, has an exclusive layer that [§15.6.4](#1564-calls) lets an input, a call receiver ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)) included, lend past a shared layer and lets no input lend through no shared layer is an error unless that layer's referent Type is proven `Owned`. Where an input may also lend that layer through no shared layer, the contract does not show lending through a shared layer. An input may also lend whole an exclusive layer that it reaches through no shared layer, as `exchange` hands it out ([§15.7](#157-whole-value-updates)); the path's lifetime bound is then that layer's own Origin. Lent whole, a layer counts for the result and for the storage of another input, not for the storage of the input that holds it: that a storage already holds a borrow does not show where a borrow written there comes from. No input is asked for lending past a shared layer into its own storage. A callable that the contract hands the callee's body ([§15.6.4](#1564-calls)) lends whole, to the result and to any storage, an exclusive layer that its result shows and that its own contract lets none of its inputs, its call receiver included, lend; how the callable is held does not matter, since its result borrows nothing from a hidden receiver ([§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)).

An input can lend an exclusive layer of a result or written storage only through a permitted lending path ([§15.6.4](#1564-calls)) that provides exclusive access to a Place of the layer's referent Type, subject to the ordinary Type and Origin compatibility rules ([§15.6.1](#1561-origin-relations-and-well-formedness)). A lending path stops at a non-owning raw layer. It follows an owning one ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)) to the storage behind it, whose Places are of the pointee Type or parts of such Places, Origins included, and no others. Crossing an owning raw layer grants no additional access authority and preserves the restrictions of every preceding shared layer; its pointee, stored content of the holding value, keeps the bound of the path to that value. This check creates no Loan.

The layer's own Origin determines which of those paths meet its lifetime requirement. Sharing an Origin alone establishes no lending path.

The required access, Type compatibility and lifetime must hold on the same path. Different inputs cannot supply separate parts of this proof. For example, a `uniq/i32 during p` can lend an `i32` Place, but cannot by itself lend a Place holding a `ref/i32 during p`, even when both layers of the requested result have Origin `p`.

A shared layer counts only where the input's Type shows it, as `k: ref/K` or a Field `peer: ref/Buf<T>` does; one that an abstract Type or a View Target that is not Sealed may hold inside it counts as none, as inside the elements of `xs: uniq/Array<T>`, but the owning raw layer that such a Type may hold behind a shown shared layer counts, as for `k: ref/K` ([§15.6.4](#1564-calls)). A body that lends storage from an input through a shared layer where its contract does not show it, such as to a callable it is handed, meets the requirement as the obligation of the code that forms the borrow ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)), and breaks its contract where it lends a borrow that its contract does not admit ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)).

```kimi
// grant(cellar: raw/u8) -> raw/u8 is a foreign import whose operation contract gives a new Place of cellar, readable and writable until cellar is released.
struct Cells {a}
    let cellar: raw/u8 during self
    let first: ref/i32 during a

    func slot(self: ref/Self) -> uniq/(ref/i32 during self.a) during self   // Valid: cellar shows Places of u8 alone, and first does not lend past the shared self. The body lends a slot from self all the same and breaks the obligation of §5.2.2.
        unsafe
            let p: raw/(ref/i32 during self.a) = grant(self.cellar)@raw/(ref/i32)
            Raw.initialize(p, self.first)
            return (*p)@uniq             // grant's write authority exempts nothing.

    func slotOf(self: ref/Self, w: uniq/(ref/i32 during self.a) during u) -> Option<uniq/(ref/i32 during self.a) during (self and u)>   // Valid: w lends the layer through no shared layer; a body that lent it from self would break the obligation of §5.2.2.
        return .Some(w)

    func slotUniq(self: uniq/Self) -> uniq/(ref/i32 during self.a) during self   // Valid: lent through the exclusive self.
        unsafe
            let p: raw/(ref/i32 during self.a) = grant(self.cellar)@raw/(ref/i32)
            Raw.initialize(p, self.first)
            return (*p)@uniq

struct Config
    let cells: ref/(Cells during static) during static

func shift<T>(to: uniq/Option<uniq/T during u>, from: uniq/Option<uniq/T during u>, config: ref/Config) => to@follow = Kimi.Intrinsics.exchange(from, with: .None)   // Valid: each slot may lend the other its layer whole.

func clear<T>(list: uniq/Array<uniq/T during u>, config: ref/Config) => list.clear()   // Valid: config's cellar shows Places of u8 alone, and where T is u8 it is Owned.
```

```kimi
struct Vault
    let cells: ref/(Cells during static) during static

func lendSlot(vault: ref/Vault during s, value: ref/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u => $abort("unused")   // Valid: vault's cellar shows Places of u8 alone, and the shared value does not lend its own referent.
```

```kimi
struct Shelf {a}
    let items: raw/(ref/i32 during a) during self

    func item(self: ref/Self) -> uniq/(ref/i32 during self.a) during self => $abort("unused")   // Error: the shared self may lend a Place that items shows, and ref/i32 during self.a is not proven Owned.

    func put(self: ref/Self, out: uniq/Option<uniq/(ref/i32 during self.a) during self>) => ()   // Error: the shared self may lend what the call writes into out.

struct Walk {a}
    let at: raw/(ref/i32 during a)
    let loan: Loan<uniq/i64 during a>

func step(walk: uniq/(Walk during a) during u, shelf: ref/(Shelf during a) during u) -> uniq/(ref/i32 during a) during u => $abort("unused")   // Valid: loan stands for Places of any Type, so walk may lend the result through no shared layer. Without loan it is an error: the path to at stops, and only the shared shelf may lend the result.

func item<T>(shelf: ref/(Shelf during a) during u) -> uniq/T during u => $abort("unused")   // Error: T may be bound to ref/i32 during a, so the shared shelf may lend the result, and T is not proven Owned.

func ownItem<T>(shelf: ref/(Shelf during a) during u) -> uniq/T during u   // Valid: T is Owned.
    T is Owned
    return $abort("unused")
```

```kimi
func head<T>(xs: uniq/Array<T>) -> uniq/T during xs    // Valid: a shared layer that T may hold inside an element counts as none.
    return xs[0]@uniq

func lend<T>(t: ref/T) -> uniq/T during t               // Error: t's shown ref may reach an owning raw layer that T may hold, and T is not proven Owned.
    unsafe => return (*(t@follow@raw))@uniq
```

## 15.6. Borrow checking

A **program point** is a position immediately before or after an operation. A static Field's storage ([§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)) is a Place root like a local ([§15.6.2](#1562-place-overlap-and-conflicts)); non-standard accessors are call boundaries. Local regions are inferred, signature Origins denote universal regions, and `static` is the maximum region.

**Loans.** A **Loan** has a Place, named by its access path ([§15.6.2](#1562-place-overlap-and-conflicts)), and a mode, `ref` or `uniq`. It is identified by its Borrow site and Semantics case ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)): every execution of one site in one case forms the same Loan. Implicit Borrows (Receiver Expressions, argument adaptations, comparison inspections, capture entries) have the site of their operation; a call's caller-side Loans ([§15.6.4](#1564-calls)) have the call's; the Borrows of a default evaluated at a call ([§7.2.3](07-functions-and-callable-values.md#723-default-evaluation)) are identified by that call and the default's operation. The Loans a body receives through its parameters' Origins have no access path in it; they are checked where the body is called, against what the call may reach ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use)) and its effects on static storage ([§15.6.4](#1564-calls)). A Loan's **anchor** is the lending point of the borrow that creates it ([§3.4](03-types-and-values.md#34-places-and-storage)). A Loan is **anchored in static storage** when its access path starts there and passes no dereference ([§15.6.2](#1562-place-overlap-and-conflicts)).

- The values that carry a Loan are the borrow itself, its Copies, references derived from it, and every aggregate, Closure or storage that holds one of these. After a call, its results and the writable storage its public contract lets it write carry the Loans of the arguments they may retain ([§15.6.4](#1564-calls)). Raw pointers, and the values read or stored through them, follow [§5](05-raw-pointers-and-unsafe-memory.md#5-raw-pointers-and-unsafe-memory).
- **Holders** are locals, parameters and temporaries. A holder carries the Loans of the values stored in every part of it. A value read, Copied or Moved from a part carries every Loan the holder carries, and so does a Borrow through a reference stored in a part, as its parent Loans ([§15.6.3](#1563-reborrowing-and-region-splitting)); a destruction of a part that may observe a Loan ([§15.6.6](#1566-destruction-lifetime-checking)) uses the whole holder. A holder that is completely replaced, by `=` to the whole holder or by the start or end of its storage, no longer carries the Loans of its old value. Writing or Moving a part ends none of them, and a written value's Loans are added to the holder. Storage the body does not own (next item) follows the holder as Loans do: a value derives from a reference that reaches such storage when the value is a Copy or Reborrow of one, a value a call may retain from one, a read of a borrowed argument included ([§15.6.4](#1564-calls)), or a value read from a part of a holder that holds one, directly or through a reference to that holder.
- A write through a reference, a non-path index or a dynamic container adds the written value's Loans to every holder it may reach and ends none. A call writes the storage its contract lets it write the same way, so `replace`, `exchange` and `swap` ([§15.7](#157-whole-value-updates)) completely replace no holder; `replace` ends Loans only as [§15.6.3](#1563-reborrowing-and-region-splitting) states. A reference reaches the holders named by its own Loan and by the own Loans of the references it was Reborrowed through, where their access paths have no dereference ([§15.6.2](#1562-place-overlap-and-conflicts)). Copied or Moved, it reaches the same holders wherever it is stored or read: another Loan it carries, such as a view's when it is read through the view, names no holder it reaches. A reference in a value that a call returns or writes counts as each reference that [§15.6.4](#1564-calls) lets the call retain there: one that an argument holds, one that a read through it gives, or a borrow formed through either; a borrow that the call forms within an argument's storage ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) counts as formed through that argument. A view or another value with a `Loan<T>` Field ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)) counts as a reference here. It also reaches **storage the body does not own** when it comes from a parameter or capture or from static storage, or derives from such a reference (above). A value stored there may be used after every point. An exclusive layer that a call gives, in its result or in storage it writes, also one that a value of an abstract Type may hold, reaches such storage only through an input, a call receiver included, that may lend the layer ([§15.5](#155-exclusive-origins)). Where it reaches neither such storage nor a holder through such an input, as where no input may lend it, it is supplied independently of the inputs: it and every reference that derives from it (above) reach the holders that hold it or an exclusive layer derived from it. Once no holder holds such a layer, no Loan is kept for its storage ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)). A read through a reference carries the Loans of what it reaches. A read, of the referent or of a part of it, through a reference that a call returns as its result or as a part of the result (a Case payload, a Tuple element or a Field), directly or from a local that holds only such a reference or such a result, carries none of the Loans of what that reference reaches when no value of the referent's Type can carry a Loan, that is, when no part of it, through its own storage, its Type arguments and the storage its `obj`, `rc` and `arc` handles and owning raw layers own, is a borrow ([§3.3](03-types-and-values.md#33-semantics)), a callable value other than a Function Item, or a value of an abstract Type: `v[0]` of a `UniqSlice<i32>` view and `s.nRef()@follow` of a method `nRef(self: ref/Self) -> ref/i32 during self` give an `i32` that carries no Loan, though the reference reaches `v` or `s` ([§4.7.1](04-arrays-indexing-and-slices.md#471-index-expression-resolution), [§15.6.4](#1564-calls)); a read of a referent whose Type can carry a Loan, such as an `Array<ref/i32>` element, carries the Loans of what the reference reaches, and a reference the body forms, a Reborrow of such a reference included, is read by the rule above. A value Moved or Copied out of a Case payload that a holder reaches through Case payloads alone, or out of a part of that payload, carries, on each path to the Move or Copy on which the holder holds only calls' results, values calls write ([§15.6.4](#1564-calls)) and Case payloads of these, only the Loans those values hold through that Case: of each call whose result or written value the holder may hold on that path, those [§15.6.4](#1564-calls) gives a result or storage whose Type is the payload's, and none of an argument whose Type can carry a Loan when no value of the payload's Type can; on any other path, every Loan the holder carries on it (previous item). A call's result Moved or Copied whole stays one; a value stored in a holder, like its Loans, leaves it only when the holder is completely replaced; the bound holds for a read through a shared reference the body forms to the holder or to such a payload as for a direct read; and a Case payload that the holder reaches through any other step of its access path ([§15.6.2](#1562-place-overlap-and-conflicts)), a Field, a base subobject, a Tuple element, an index, an own step or a dereference, other than within a payload this bound covers, carries every Loan the holder carries (previous item). So `e` in the `.Err(let e)` arm of `match mk(a@uniq)`, for `mk(x: uniq/i32) -> Result<uniq/i32, u64>`, carries no Loan, and `a = 2` in that arm is valid though `e` is used after it. A compound assignment writes its destination through its reservation ([§13.7.2](13-operators-and-assignment.md#1372-compound-assignment)), so it ends none of the Loans the destination carried.
- A Loan is **live** at a point P when a value that carries it may be used after P, including an observation by its destruction ([§15.6.6](#1566-destruction-lifetime-checking)). A value is also used wherever a value that carries a Loan on a Place overlapping the first value's holder is used. An operation at P is checked against the Loans carried before P by the values used after P, other than those P replaces, and by the values P stores into a holder used after P or into storage the body does not own. These values decide, never a Loan's identity: a Borrow is not checked against the Loan it forms, which no value carries before it, but it is checked against an earlier execution of its own site that such a value carries. The activation of a reservation ([§15.6.7](#1567-call-reservations)) is checked against the values live into its call other than its own argument.
- Liveness is a may-analysis: after a join a Loan is live if it is live on any incoming path, and loops use the least fixed point.
- Origin regions and `outlives` relations only check that lifetimes are compatible; they never keep a Loan live.

```kimi
var a = 1
var b = 2
var r = a@ref
r = b@ref       // r no longer carries the Loan on a.
a = 3           // Valid.
inspect(r)
```

A complete write through a reference ends none of the referent's earlier Loans:

```kimi
var a = 1
var b = 2
var slot: ref/i32 = a@ref
let r = slot@uniq
r@follow = b@ref    // A write through r: slot may now carry b's Loan, and a's Loan is not ended.
// a = 3            // Error: slot may still carry a's Loan and is used below.
inspect(slot)
```

A Copy of a reference does not reach the holder it is read from; a borrow formed through a view does:

```kimi
func throughView(y: uniq/Array<i32>) -> i32
    let q: i32 = 3
    var a0 = [q@ref]
    a0[0] = y@follow[0]@ref
    var v0 = a0.sliceUniq()
    let s = v0[0]@follow       // The copied reference does not reach a0 through v0, so s carries no Loan.
    y@follow = [5, 6, 7, 8]    // Valid: a0 is not used below.
    return s

func intoView() -> i32
    let q: i32 = 3
    var b: i32 = 4
    var a0 = [q@ref]
    var v0 = a0.sliceUniq()
    v0[0] = b@ref              // The element reference is formed through v0, so it reaches a0, which now carries b's Loan.
    b = 5                      // Error: a0 is used below.
    return a0[0]@follow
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

**Well-formedness.** For every safe borrow layer `B/V during o`, where `B` is `ref`, `uniq`, `objref` or `objuniq`, or a pair binder in its admitted borrow cases, every Origin in OwnedOrigins(V) ([§15.2.3](#1523-static-and-owned)) must outlive `o`. For an object borrow, `V` is the View Target with its Type and Origin arguments. The rule is judged per admitted Semantics case: a pair layer's outer Origin is part of OwnedOrigins only in the cases of its binder that have one ([§15.6.5](#1565-judging-origin-relations)). A Type is well-formed only when the relations that its declaration and its containers declare ([§15.3.3](#1533-declaration-attached-relations)) and the Origin conditions of every conformance that its formation uses as evidence, for a Constraint or for a projection ([§8.5.2](08-generics-constraints-and-contracts.md#852-projections), [§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), also hold after substitution. Every written or inferred Type must be well-formed. A definition may assume that the Types of its signature (parameters, receiver, result and `Self`) and the Types its Constraints name, except in a conformance `Self is C` ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), are well-formed, except a nested signature inside them: its inputs are premises of that signature, proven at each of its calls, and its result is judged where it occurs ([§15.3.4](#1534-names-scope-and-quantification)); each call proves this for the instantiated Types, read before their projections are resolved ([§15.6.4](#1564-calls)). For well-formedness, a projection in an input of the innermost nested signature around it also counts as one outside every nested signature: once it is resolved ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), no call can see its conditions ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters), [§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)). Such a condition on a per-call Origin must instead follow from the inputs of the signature that quantifies it ([§15.3.4](#1534-names-scope-and-quantification)).

**Published conditions.** An Origin well-formedness condition is published by the contract that needs it, assumed where that contract is verified and proven at each use of that contract; a use that another contract needs makes it a condition of that contract. What each contract needs is stated with it: for a function's signature above, for a nested signature in [§15.3.4](#1534-names-scope-and-quantification), for a declared Type in [§15.3.2](#1532-type-schemas-and-storage) and [§15.3.3](#1533-declaration-attached-relations), for a Contract's associated Type in [§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters) and for a conformance in [§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity). The conditions of a nested signature's result Type are published by none and are proven where it occurs; a condition that only a body needs is published by none either: the body proves it.

**Conditions of a conformance path.** When determining the remaining conditions of a conformance path ([§8.9.2](08-generics-constraints-and-contracts.md#892-merging-paths-and-cycles)), only independently established premises may discharge a condition; a condition that the same declaration publishes because of conformance evidence is no such premise. A condition that holds without premises is established: one that the solver derives from none ([§15.3.6](#1536-origin-inference)), and one that requires a fixed Origin to outlive a finite Origin whose bound is the body ([§15.6.5](#1565-judging-origin-relations)). This determination adds no region constraints and uses neither provisional inference results nor obligations that depend on the judgment itself. The resulting conditions are ordinary conjunctive Origin relations. Region inference is neither branched nor repeated for individual paths.

**Origin relations.** A fit of a value to a destination Type ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)) has a structural part, normalized Type identity with Origins treated as equal ([§3.8](03-types-and-values.md#38-type-relations-and-operations)); only its failure is a Type mismatch, and then no Origin relation forms. Once it holds, each Origin position yields a relation by its variance: `outlives` at covariant and contravariant positions, `==` at invariant ones. Declared relations, relations substituted at a call, Type well-formedness and the Origin well-formedness conditions of a conformance used as evidence ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)) are Origin relations too; the static-storage rule of [§11.8](11-properties.md#118-static-storage) is a fit to `static`. Applicability ([§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability)) and expected-result filtering ([§10.3](10-overload-resolution-and-inference.md#103-expected-results)) use only structural parts; Origin relations are judged after selection ([§15.6.5](#1565-judging-origin-relations)) and never change it. Checking a conformance's Origin conditions may constrain local regions under [§15.6.5](#1565-judging-origin-relations) but does not reopen generic argument inference ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). When equalities make a call's fresh Origin equal to several fixed Origins, those must be equal.

Constraints whose proof involves Origins (`Owned`, Callable, Type identity, [§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)) are separate requirements that take part in applicability. The Origin part of a whole-contract comparison ([§3.8](03-types-and-values.md#38-type-relations-and-operations) for common Function Types, [§8.6](08-generics-constraints-and-contracts.md#86-conformance), [§8.13](08-generics-constraints-and-contracts.md#813-explicit-full-function-specialization), [§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility)) is judged under [§15.3.7](#1537-contract-comparison) from premises alone, apart from the body inference variables that [§15.3.7](#1537-contract-comparison) solves, so it is Proven or Unknown, except as the next sentence judges a comparison made in an executable body; Unknown is an error of the Proof category, or a Constraint failure inside a Callable Constraint. In a comparison made in an executable body, a relation that requires an Origin to outlive the Origin of a Borrow of a local of that body also follows from every Origin stored in that local, every Origin in OwnedOrigins of its Type ([§15.2.3](#1523-static-and-owned)), outliving that Borrow's Origin, also for a Borrow of a part of the local, and in turn for each such stored Origin that is the Origin of a Borrow of another local of that body, or of a part of one, as `x outlives z` after `let z = x@ref`; a meet on the left is judged operand by operand ([§15.3.6](#1536-origin-inference)); a relation with, at either end, a local region ([§15.6](#156-borrow-checking)) of that body or of a body enclosing it, such as a body inference variable ([§15.3.4](#1534-names-scope-and-quantification)) or a slot of a local's Type, or with a meet on its right that has such an operand, is, unless the requirement's own premises prove it, one of that body's relations and is judged with them, each Origin read there as [§15.6.5](#1565-judging-origin-relations) reads it: it constrains a region of that body as a later use does ([§15.4.4](#1544-locals-and-independent-type-expressions)), and a body inference variable is solved as [§15.3.7](#1537-contract-comparison) states; in the body that declares a `let` local, that local's region when it has a candidate, which [§15.3.6](#1536-origin-inference) reads outside the comparison as the Origin the declaration fixes, is no such region, but is read as that Origin, so a relation that requires that region to outlive an Origin is one of that body's relations where the Origin the declaration fixes is such a region, and a relation that requires an Origin to outlive that region or a meet that has it as an operand is not one of that body's relations; every other relation not on a body inference variable ([§15.3.7](#1537-contract-comparison)), a relation between fixed Origins among them, follows from premises alone. A relation that requires a per-call Origin of the required signature ([§15.3.4](#1534-names-scope-and-quantification)) to outlive a region outside that signature, or a meet that has one as an operand, is neither a relation of that body nor one on a body inference variable: it follows from premises alone, and no such region takes that Origin as a bound. In such a comparison a relation between fixed Origins is never proven by a chain through a local region of the body, even where the body's relations give one. Where the requirement's premises are read, a region that the call or local declaration forming it makes equal to a fixed Origin, by a cycle of relations or an equality ([§15.3.6](#1536-origin-inference)) and not by its candidate alone, is that Origin; the relations that make it equal stay that body's relations and are judged with them.

**Errors.** A Refuted Origin relation is an error. One still Unknown under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)) is an error of the Proof category: not proven, not false. A failed relation adds no constraint to region inference, so it causes no Loan conflict or result mismatch of its own. Clauses and well-formedness a body must establish are obligations, never premises: no proof from premises ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof), [§15.3.6](#1536-origin-inference)) uses them, except as the comparison sentence above, which proves a relation between fixed Origins only from the requirement's premises, and the ordering of two lower bounds in [§15.3.6](#1536-origin-inference), which never proves one, allow, so none proves itself or a chain between fixed Origins, also in a named nested function or a nested signature ([§15.3.4](#1534-names-scope-and-quantification)). A chain requiring an Origin to outlive a finite Origin is never Unknown or Refuted ([§15.6.5](#1565-judging-origin-relations)), so the well-formedness of the Type of a Borrow whose Origin is finite, such as a body-local one, needs no premise and constrains the body's region inference like every Proven relation.

```kimi
// Holder<T> is a struct with the Field value: T.
func get(b: objref/Holder<ref/i32 during c> during o) -> ref/i32 during o
    return b.value   // Valid: b's Type is well-formed, so c outlives o.
```

```kimi
func relay(p: ref/i32, q: ref/i32) -> ref/i32 during q
    let r = p
    let rr = r@ref   // Valid: the Origin of r@ref is body-local, so its Type is well-formed.
    return rr@follow // Error: p outlives q is not proven; no relation the body establishes is a premise.
```

```kimi
func layerFromPremises(p: ref/i32 during a, anchor: ref/i32 during s, sink: (Option<ref/(ref/i32 during a) during s>) -> ()) -> i32
    let g: (Option<ref/(ref/i32 during a)>) -> () = sink@move   // Error: sink's input needs a outlives s, which no premise gives; no chain through g's omitted Origin proves it.
    return 0

func layerWithPremise(p: ref/i32 during a, anchor: ref/i32 during s, sink: (Option<ref/(ref/i32 during a) during s>) -> ()) -> i32
    origin a outlives s
    let g: (Option<ref/(ref/i32 during a)>) -> () = sink@move   // Valid: the premise gives a outlives s.
    return 0
```

```kimi
contract Viewed
    associate View(a, b)
        origin a outlives b

struct Plain
    Self is Viewed
    associate View(a, b) is i32
    public init() => ()

func shorten<X>(q: ref/i32, w: ref/i32, x: X) -> (ref/i32 during q, Option<X.(Viewed).View(q, w)>) -> ref/i32 during w
    X is Viewed
    X is Owned
    return func [] (y: ref/i32 during q, v: Option<X.(Viewed).View(q, w)>) -> ref/i32 during w => y

func related(q: ref/i32, w: ref/i32) -> ref/i32 during w
    origin q outlives w
    let f = shorten(q, w, Plain.init())      // Valid.
    return f(q, .None)

func unrelated(q: ref/i32, w: ref/i32) -> ref/i32 during w
    let f = shorten(q, w, Plain.init())      // Valid: the call owes View's condition, so what f gives lasts no longer than q.
    // return f(q, .None)                    // Error: q outlives w is not proven. f's Type, with Option<i32>, no longer shows it.
    return w

func hold<X>(a: uniq/(ref/i32 during q), b: uniq/(ref/i32 during w), x: X, f: (Option<X.(Viewed).View(q, w)>) -> i32) -> i32
    X is Viewed
    return 0

func exclusive(a: uniq/(ref/i32 during q), b: uniq/(ref/i32 during w)) -> i32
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
- A Loan whose path is a prefix of an operation's path is reached by the operation, so an access through a reference reaches a Loan on the Place that holds it. A Loan whose path extends the operation's path is reached by a read, write or destruction only when no dereference lies between them; a Move or Borrow reaches it across dereferences, except the Borrow of a target that the operation destroys in place ([§15.7](#157-whole-value-updates): `replace`), and so does a destruction that may observe a Loan ([§15.6.6](#1566-destruction-lifetime-checking)), up to the first shared dereference.
- Runtime comparisons such as `i != j` and integer proofs prove nothing. Array-derived Slices keep the whole-array footprint ([§4.8.1](04-arrays-indexing-and-slices.md#481-slice)). Accessor calls other than standard ones use their whole receiver.

Each operation is checked against every Loan it reaches among those checked at its point ([§15.6](#156-borrow-checking)):

| Operation | Live `ref` | Live `uniq` |
| --- | --- | --- |
| Read, create `ref` | Allowed | Error |
| Write, Move, create `uniq`, destroy the Place | Error | Error |

**Shared access grants no mutation.** A Place is written, Moved, exclusively borrowed or destroyed only through a direct path or an exclusive reference ([§3.4](03-types-and-values.md#34-places-and-storage)), or by raw access within its authority ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)). Past a shared layer (`ref`, `objref`, `rc`, `arc`) only reads and shared borrows are possible; through a raw pointer read there, any other access is undefined behavior rather than an error ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)); reference counts and Weak tables are not Places.

### 15.6.3. Reborrowing and region splitting

Borrowing through an exclusive borrow creates a child Loan anchored on the referent; its values also carry the Loans of every reference dereferenced to reach it, its parent Loans. A Borrow past a shared dereference ([§15.6.2](#1562-place-overlap-and-conflicts)) forms no Loan of its own; it derives only from the reference of its last shared dereference and the references it dereferences after that one, and carries their Loans. While the child is live, access through the parent is suspended, and no prefix of the child's access path, such as the Place that holds the parent, can be Moved or borrowed, except shared while the child is shared or as a target that the operation destroys in place ([§15.7](#157-whole-value-updates): `replace`).

Destroying in place a Move Path ([§15.1.3](#1513-move-paths-and-partial-move)) ends every Loan whose access path it exactly prefixes, once the destruction of the old value there is checked ([§15.6.6](#1566-destruction-lifetime-checking)): by `=`, at the end of its storage, or as a `replace` target. The Move Path's steps are compared one by one, so a constant index matches only the same constant and never a runtime index; the access path may continue past it with any steps, dereferences included. No value carries an ended Loan any longer, and the values that carried an ended child keep its parent Loans. So a Reborrow of a parameter may be returned, and replacing an outer reference ends the children formed through its old value, whose parent Loans still protect the old referents. Any other child ends when no value that carries it may be used. The child is contained in the Origin of the parent and of each safe borrow through which the parent is reached, such as a receiver ([§15.5](#155-exclusive-origins)) or a Closure's call receiver ([§15.8.2](#1582-closure-dependencies)), up to and including the first shared layer. A shared Borrow through a shared reference is thus contained only in that reference's Origin.

```kimi
// Tree has `var value: i32` and `var children: Array<Tree>`.
func deepest(root: uniq/Tree) -> uniq/Tree during root
    var cursor = root
    while cursor.children.length > 0
        let next = cursor.children[0]@uniq  // Keeps indexUniq's receiver Loan: path cursor.*.children.
        // cursor.children.clear()          // Error: reaches the Loan that next keeps, and next is used below.
        cursor = next                       // Assigning cursor ends that Loan; cursor keeps root's Loans.
    return cursor
```

Moving or exchanging a prefix of a live child's access path, or borrowing it other than shared while the child is shared, is an error; `replace` ends the child as `=` does:

```kimi
var x = 1
var y = 2
var r = x@uniq
let c = r@follow@uniq                                       // A child Loan: path r.*.
// let moved = r@move                                       // Error: Moves r while c is live.
// let old = Kimi.Intrinsics.exchange(r@uniq, with: y@uniq) // Error: borrows r exclusively while c is live.
Kimi.Intrinsics.replace(r@uniq, with: y@uniq)               // Valid: destroys r's old value in place, ending c's Loan.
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

**Region splitting** derives several child Loans from one parent the same way. Exclusive children and the parent's remainder must be pairwise non-overlapping, by [§15.6.2](#1562-place-overlap-and-conflicts) or by the obligation of a `uniq` borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)); shared children may overlap. A Reborrow through a child stays within that child. A value a call returns from its receiver's Origins, such as an item split from an Iterator or remainder, carries what the per-argument retention of [§15.6.4](#1564-calls) gives it. Destroying the Iterator or remainder does not end published child Loans. A library splits raw storage in ordinary code: the remainder keeps the parent Loan in a `Loan<uniq/… during source>` Field and points to the storage by a raw Field that does not own it ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)), each child is a `uniq` borrow of a raw Place returned `during state.source`, and every child carries the obligation of [§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places).

```kimi
// Take is the contract of §8.11.1.
func takeFirst<S>(h: uniq/(uniq/S during s, i32)) -> Option<S.Item>
    S is Take
    var r = h@follow@uniq
    let first = r.0.take()  // Returned from the receiver r.0's Origins: keeps what a read through it carries (§15.6.4), not r's Loan on h.*.
    h.1 = 5                 // Valid: no live value carries r's Loan.
    return first@move
```

A result may be kept across later calls on the same receiver when its Type does not depend on its call's receiver Loan and no later call's effects conflict with the Loans it keeps, whether the callee is concrete or abstract ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use)).

### 15.6.4. Calls

A call is checked as follows:

1. creates fresh regions for the callee's abstract Origins;
2. instantiates the parameter Types and fits the arguments; a pair slot bound to an abstract original `s/T` keeps its Origins, and the conditional slot of `s/U` binds the argument's outer-Origin slot ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations));
3. instantiates the result Type and proves the substituted declared relations, the well-formedness of every instantiated parameter and result Type and the Origin conditions of every conformance that proves the callee's Constraints or premises ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), solving the fresh regions by [§15.3.6](#1536-origin-inference), where a conformance's conditions bound no Origin of a Type argument of the call ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)) but do bound an Origin of the callee's own signature; a call that its callee value, receiver or an argument makes is solved first, by its own contract, and this call never reopens that solution: a region that call fixed is read as the value the call fixed, also where a cycle of `outlives` relations makes it one variable with a region of this call, with each region that value names read in turn under its own rules, and a relation of this call on it is a relation on the Origin so obtained;
4. collects the Origins it depends on; a result that names a borrowed input's Origin, including a Closure's call receiver ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)), also depends on every Origin in OwnedOrigins of that input's referent Type; which Loans it carries is decided by retention, below;
5. creates the caller-side Loans, which stay live while the values that carry them are used.

```kimi
struct View<T> {source}
    public let item: ref/T during source
    public init(item: ref/T during source) => self.item = item
    public func touch(self: uniq/Self, w: View<T> during source) => ()

func viewB(r: ref/(ref/i32 during b) during s) -> View<ref/i32 during b> during s => $abort("no")

func mkB(q: ref/i32 during b) -> View<ref/i32 during b> during s => $abort("no")

func touchB(h: uniq/(View<ref/i32 during b> during x), w: View<ref/i32 during b> during x) => ()

func nested(q: ref/i32 during c) -> i32
    let r = q
    touchB(mkB(q)@uniq, viewB(r@ref))   // Error: mkB's s is c, so x is c, and the borrow of r cannot outlive c.
    mkB(q).touch(viewB(r@ref))          // Error: the same at the receiver: the receiver's source is c.
    return 0
```

```kimi
contract Keeper
    associate Kept

struct Pair {a, b}
    Self is Keeper
    associate Kept is ref/(ref/i32 during a) during b   // Well-formed only where a outlives b.
    public let first: ref/i32 during a
    public let second: ref/i32 during b

struct Shelf<T>
    T is Keeper
    public let item: Option<T>

func look(shelf: Option<Shelf<Pair{t}>>, first: ref/i32, second: ref/i32) -> i32
    origin t.a == first
    origin t.b == second
    return 0

func both(p: ref/i32, q: ref/i32) -> i32 => look(.None, p, q)   // Valid: second's Origin is the meet of p's and q's, as Pair's conformance needs.
```

An exclusive Loan stays exclusive while a result depends on it; Origin equalities neither create nor release Loans. Protection begins when a Borrow is formed, in evaluation order (eligible exclusive borrows start as reservations, [§15.6.7](#1567-call-reservations)), and lasts through the whole call, including callee cleanup. Which results and writable storage, including storage reached through a Closure's captures, may retain an argument is determined at the call by the callable's **instantiated signature**: its public contract with its Type arguments, Origins and other bindings applied as the call fixes them. The same holds for direct calls, for indirect calls and for calls that the callee's body may make through a callable the call hands it. The contract of a handed callable is its own public one: a Function Item's or Closure's signature, a Function value's Function Type, for a requirement the Contract's signature at the bound `Self`, never that of the implementing member ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), and for a virtual function the original's signature at the receiver's static Type, never that of an override ([§6.4.1](06-declarations-and-containers.md#641-declarations)); where the call does not fix the function, it is the signature of the Callable bound. An unproven absence of retention never permits access. The relations between Origins that decide it are the premises under which the callable's body is checked ([§15.6.1](#1561-origin-relations-and-well-formedness)): those that its own contract states or assumes, those of the declarations that enclose it and, for a requirement at a `Self` that the call fixes, its Contract reference and the published conditions of the conformance ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)). A relation that only the caller knows adds none, nor does a call that binds two of its Origins or Type parameters to one; where the body is visible, what those premises do not prove is absent. Whether a storage can hold a value, in every rule of this section, is asked apart from these relations, of the Types as the call binds them, their Origins set aside. Where the body is not visible (a requirement on a Type that is still abstract as the call binds it, a Function value), the callable's implementation may relate the Origins of its Type, those of its Contract reference and the callable's fixed Origins as it likes, but by no relation that the call makes Refuted ([§15.6.5](#1565-judging-origin-relations)); no other absence of such a relation is proven. Storage that a borrow lends, directly or through further borrows, keeps the Loan of that borrow, or of one it was formed under, only where the relations so read let it retain that borrow's Origin. A destruction retains as a call of each `drop` it runs, whose `self` is a `uniq/Self` receiver referring to the destroyed part ([§16.3.1](16-scope-exit-and-destruction.md#1631-destruction-receiver)), and a callee that destroys a by-value input or the elements of its receiver includes that cleanup in its own contract, as it does its effects ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)); for an operation of [§4.6](04-arrays-indexing-and-slices.md#46-positions-and-ranges) to [§4.9](04-arrays-indexing-and-slices.md#49-dynamic-collections), that cleanup is the destruction its row lists, composed at the call, never a library body's own ([§4.9.6](04-arrays-indexing-and-slices.md#496-loans-dependencies-and-call-effects)). Retention is decided per argument, never per Origin: a result or storage that may retain an Origin inside a borrowed argument's referent Type, including a Closure's call receiver, carries every Loan that a read through the argument carries ([§15.6](#156-borrow-checking)), whichever of those Origins it names, where it can hold a value that such a read gives, a part that value holds by value or a borrow formed through it; one that may retain any other Origin of an argument carries the argument's Loans where it can hold a value of its Type, of a part it holds by value, or a borrow formed through it, and those of such a read too when the argument is a borrow. A borrow that an argument holds by value, directly or in a stored part, is a source of reads as well, and the argument need not itself be a borrow: a result or storage that may retain an Origin of the argument carries the Loans of a value read through that borrow, or in turn through a borrow so read, where it can hold that value, a part it holds by value or a borrow formed through it. An `rc` or `arc` handle holds its payload's parts by value here, as storage it owns, although past it only reads and shared borrows are possible ([§15.6.2](#1562-place-overlap-and-conflicts)). A raw layer is no borrow here, in an argument or in what may retain it: a result or storage holds a value through a raw layer only at an owning raw layer's pointee, which counts as stored content of the holding value ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins); Calls, [§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)). The rules in this section for retention and reach through raw layers do not limit the examination of lending paths under [§15.5](#155-exclusive-origins). In this section, the Origins that an argument's Type states are those carried by what the argument stores or by what a read through it reaches: the Origin of each safe reference and `Loan<T>` Field there, and OwnedOrigins ([§15.2.3](#1523-static-and-owned)) of each abstract Type there, whether the signature writes them or a declaration fixes them, as in the Type of a stored Field. Those inside a borrowed argument's referent Type are those of its referent. What counts as stored is decided as for Phantom Origins ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)); an Origin that nothing stored carries, such as one named only by a Phantom slot, a callable's signature or the pointee of a non-owning raw layer, grants no Loan and is none of them. The hidden environment of a common Function Type and an erased payload retain no argument: an `Owned` value ([§15.2.3](#1523-static-and-owned)) needs no Loan. No other result or storage is exempt this way: an Origin inside a borrowed argument's referent Type that is `static`, or that the premises make `static`, such as one in OwnedOrigins(U) under the premise `U is Owned`, is one of the Origins the per-argument rule above names, so that rule applies to a result or storage that may retain it. The argument's own value, with its Loans, is retained only by a result or storage that can hold a value of its Type, of a part it holds by value, or a borrow formed through it ([§15.6.3](#1563-reborrowing-and-region-splitting)), or by a result or written storage that can hold a borrow the call forms within the argument's storage ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places), [§5.6](05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations)). A borrow formed through an argument must be permitted by the access path's authority ([§3.4.1](03-types-and-values.md#341-access-paths-and-value-kinds), [§15.6.3](#1563-reborrowing-and-region-splitting)). In particular, a shared borrow cannot supply an exclusive borrow through that path. A raw Place has no access path, and the contract does not state its pointer's authority ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)): where the argument's Type holds an owning raw layer ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)), also behind a borrow or handle, a borrow of a Place of its pointee Type, or of a part of one, counts as possible there in either mode, and so does a borrow of `u8`, of a fixed array of `u8` or a `Slice<u8>`, which can be formed in storage of any Type; where it holds a `Loan<T>` Field ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)), also behind a borrow or handle, or may hold either, as an abstract Type or a View Target that is not Sealed ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)) may, it holds storage whose Places no Type shows, and a borrow of any Type formed there counts as possible in either mode. Formed through the argument, it retains the argument's own Loan, in that Loan's mode: what a guard lends through `uniq/Self` excludes a second lend, and what it lends through `ref/Self` excludes an exclusive use of the guard. Given out at the Origin of a borrow that a read or an exchange through the argument gives whole, as a body gives out what a guard lends after an iterator gave it the guard, it carries the Loans that a read through the argument carries. A view ([§4.8](04-arrays-indexing-and-slices.md#48-slices-and-views)) shows its Places, its elements. Exclusive lending through a shared layer is subject to [§15.5](#155-exclusive-origins). Such lending gives the shared input no additional writable storage for retaining non-`static` dependencies. A result's Origin alone makes it retain neither an argument's Loan nor a Loan that a read through the argument carries. For an argument whose Type states an Origin, a result or storage that may retain none of those Origins by the contract, such as an `i32` result, retains neither its value nor its Loans. Storage of an abstract Type can hold such a value only where the premises make it one, or where a callable the instantiated signature hands the callee's body (a Callable bound, a requirement of a Contract premise, a callable value an input holds, or a virtual function of a Type the contract names) may retain the argument there by this section applied to that callable's instantiated signature, through its result or its writes, or where such a callable lends that storage exclusively, as follows. Where the result of such a callable, or a part of it, may lend storage exclusively from an input of that callable, its call receiver ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)) included, under [§15.5](#155-exclusive-origins) and this section applied to its instantiated signature, that storage counts as storage of each argument of the call being checked from which the callee's body may form that input: whatever the callee's body, or a callable it is handed, may write there, that argument's storage may hold. These rules compose through any number of such calls. The same holds of each part of an abstract Type ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) in a result or storage, whether the value is supplied directly, read through borrows or a borrow formed through such a read, and whatever the per-argument rule above would retain there. A `static` Origin satisfies the lifetime requirement but establishes neither Type identity nor the ability to hold the value. For a part that is no borrow, an implementation that the call does not fix (a requirement on such a Type, a Function value, a Callable bound or a virtual function) may be written for one binding of the abstract Types and length slots that the callee's own signature does not declare, so the part may hold a value that fits in some such binding the premises admit; for borrows see below. None of this proves that a value of an abstract Type itself holds no Loan or owning raw layer. Conversely, a value of an abstract Type ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), also as a handle's payload, reaches what a reference with any of its holder's Loans as its own reaches ([§15.6](#156-borrow-checking)), a payload's holder being that of the handle it is reached through. Of what it reaches, a call or destruction through it writes, by provenance:

1. the holders its exclusive Loans name, and what is reached on from them by reads through no shared layer ([§15.6](#156-borrow-checking)), never a holder that only a shared Loan names;
2. storage the body does not own that it reaches from a parameter or a capture, or by a read through an exclusive borrow, since its binding may hold an exclusive reference with Origins of its own ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters), [§8.15.1](08-generics-constraints-and-contracts.md#8151-universal-verification));
3. static storage, a Place root like a local's ([§15.6](#156-borrow-checking)), through an exclusive Loan on it.

What it reaches only through a shared Loan or a shared borrow, or derives by a read through one, it reaches for reads only ([§15.6.2](#1562-place-overlap-and-conflicts)). A raw layer adds no reach, and an owning one's pointee is reached with the holding value ([§5](05-raw-pointers-and-unsafe-memory.md#5-raw-pointers-and-unsafe-memory)).

A raw argument retains nothing, however many raw layers it has, and neither does a destruction whose `drop` stores through a raw layer:

```kimi
func keep(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()

func twoLayers(y: uniq/i32)
    let w = y@follow@ref
    var cell: raw/u8 = null
    var hop: raw/(raw/u8) = cell@raw
    keep(hop@raw, w@raw@raw/u8)     // Retains nothing: neither argument holds an owning raw layer.
    y@follow = 5                    // Valid, though cell and hop are used below.
    inspect(hop)
    inspect(cell)
```

```kimi
func second(p: (ref/i32 during a, i32)) -> i32 => p.1

func originFree() -> i32
    var x: i32 = 1
    return second((x@ref, 1))         // Valid: the i32 result names no Origin of p, so it carries none of p's Loans.
```

A `static` Origin inside a borrowed argument's referent, a Closure's call receiver included, is retained like any other:

```kimi
func ownedCapture<U>(x: ref/i32 during q, z: U) -> ref/i32 during q
    U is Owned
    let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y
    return c(x)     // Error: c's result may retain OwnedOrigins(U), `static` by `U is Owned`, inside its receiver's referent, so it carries the capture's Loan on z past z's destruction.
```

A borrow that an argument holds by value is read through too:

```kimi
struct Route {a}
    public let stop: ref/(ref/i32 during a) during a
    public init(stop: ref/(ref/i32 during a) during a) => self.stop = stop

func labelOf(route: Route during a, label: ref/Array<i32> during a) -> ref/Array<i32> during a => label

func stopOf(route: Route during a) -> ref/i32 during a => route.stop@follow

func heldReads(names: ref/Array<i32>)
    var first: i32 = 1
    var second: i32 = 2
    let start = first@ref
    let end = second@ref
    let label = labelOf(Route.init(stop: start@ref), names)
    first = 3                       // Valid: label can hold no value that a read through the Route's stop gives.
    inspect(label)
    let current = stopOf(Route.init(stop: end@ref))
    second = 4                      // Error: current can hold the `ref/i32` read through stop, so it carries second's Loan.
    inspect(current)
```

```kimi
struct Table
    public var slots: [4 of i32]
    public init() => self.slots = [0, 0, 0, 0]
    public func place(self: uniq/Self, index: ref/i32) -> uniq/i32 => self.slots[index@follow]@uniq

func heldPlace()
    var table = Table.init()
    var index: i32 = 1
    let place = table.place(index@ref)
    index = 2                         // Valid: place names index's Origin, but no exclusive borrow is formed through a shared one.
    place@follow = 7
```

A value of an abstract Type writes only by the routes above, never through a shared Loan, and its calls and destruction store within that reach ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)):

```kimi
func count<S>(items: S) -> i32
    S is Iterable
    var n: i32 = 0
    for _ in items                  // Valid: the Iterator's Loan on items is shared, so next and its destruction write only its own holder.
        n += 1
    return n
```

The Loans of what is written through an exclusive layer that no input lends end with the holders that hold the layer ([§15.6](#156-borrow-checking)), whether the caller's Types show it or an abstract Type hides it; where an input lends the layer, that input's storage carries them:

```kimi
// slot() -> uniq/(ref/i32 during a) during c has no input; consume<T>(value: T) destroys value.
// whole(x: uniq/(ref/i32 during a) during c) -> uniq/(ref/i32 during a) during c may lend x's storage.
func supplied(count: uniq/i32)
    var place = slot()
    place@follow = count@follow@ref
    // count@follow = 2             // Error: place carries count's Loan and is used below.
    consume(place@move)
    count@follow = 2                // Valid: no value that carries count's Loan is left.

func hidden<S>(items: S) -> i32
    S is Iterable
    var it = items.iterate()
    consume(it.next())
    consume(it@move)
    return 0                        // Valid: a Loan that next wrote through a layer hidden in it ended with it.

func tied(count: uniq/i32)
    var spare: i32 = 1
    var target = spare@ref
    var place = whole(target@uniq)
    place@follow = count@follow@ref // target may now carry count's Loan.
    consume(place@move)
    count@follow = 2                // Error: target may still carry count's Loan and is used below.
    inspect(target)
```

```kimi
func inspect<T>(value: ref/T) => ()

func put(slot: uniq/(ref/u8 during a) during q, x: ref/i32 during a)
    unsafe => slot@follow = (*(x@follow@raw@raw/u8))@ref

func storedBorrow() -> ()
    var v: i32 = 1
    var w: u8 = 0
    var s = w@ref
    put(s@uniq, v@ref)
    v = 2                             // Error: s may keep a borrow formed in v's storage, and it is used below.
    inspect(s)
```

A raw pointer that a value of an abstract Type is given or stores adds nothing to that reach:

```kimi
// consume<T>(x: T) destroys x.
contract MakeS
    func make(p: raw/(raw/u8)) -> Self
    func setQ(self: uniq/Self, q: raw/u8)

func later<T>(y: uniq/i32)
    T is MakeS
    let w = y@follow@ref
    var slot: raw/u8 = null
    var x = T.make(p: slot@raw)     // make retains nothing of a raw argument, so x keeps none of slot.
    x.setQ(q: w@raw@raw/u8)         // setQ retains nothing of q: a raw argument retains nothing.
    consume(x@move)
    y@follow = 5                    // Valid: no value used below carries w's Loan.
    inspect(slot)
```

```kimi
struct Holder<T>
    public var v: T
    public init(v: T) => self.v = v@move

func store(h: uniq/(ref/i32 during o), v: ref/i32 during o) => h@follow = v@move

func pass<S, T0>(slot: uniq/T0, y: rc/Holder<S>, set: (uniq/T0, S) -> ())
    S is Copy
    set(slot, y.v)

func rcPayload()
    var x = 1
    var k: i32 = 0
    var y = 2
    var h = x@ref
    pass(h@uniq, Holder.init(y@ref)@rc, store)
    y = 3                             // Error: the rc payload's part is held by value, so h may keep y's Loan.
    k = h@follow
```

```kimi
func inspect<T>(value: ref/T) => ()

struct Cell<T>
    public var v: T
    public init(v: T) => self.v = v@move

func slot(s: uniq/Cell<ref/i32 during a> during u) -> uniq/(ref/i32 during a) during u => s@follow.v@uniq

func writeAt<S>(at: (uniq/S during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: uniq/S during u)
    origin a outlives u               // at's result needs it (§15.3.4).
    let p = at(s)
    p@follow = v                      // Valid: at lends a place of s's storage.

func lentPlace()
    var x: i32 = 1
    let q: i32 = 7
    var z = Cell.init(q@ref)
    writeAt(slot, x@ref, z@uniq)
    x = 2                             // Error: at may lend storage of z, and v may be written there, so z may keep x's Loan.
    inspect(z@ref)
```

**Borrows of abstract Types.** Where a result, storage or a part of either is a borrow, it can hold any borrow of its own kind, value or object ([§13.5.6](13-operators-and-assignment.md#1356-borrow-and-reborrow)), whose referent's Type may be the same Type as its own referent's. The abstract Types and length slots that the two name take any one binding that the premises admit: a `ref/T` can hold a `ref/i32`. This holds in the instantiated signature of every call, whether or not it fixes the callee. For such a borrow, only a positive identity ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) or a closed Contract ([§8.7.5](08-generics-constraints-and-contracts.md#875-closed-contracts)) among an abstract Type's premises excludes a binding. A pair layer is a borrow in its binder's admitted borrow cases ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)). Repair: give the other argument an Origin of its own, as `pickApart` does:

```kimi
func pick<T>(score: ref/i32 during q, item: ref/T during q) -> ref/T during q => item

func pickApart<T>(score: ref/i32, item: ref/T during q) -> ref/T during q => item

func picked<K>(scores: uniq/Array<i32>, item: ref/K)
    K is Copy
    let apart = pickApart(scores@follow[0]@ref, item)
    scores@follow.append(1)         // Valid: apart cannot retain score's Origin.
    inspect(apart)
    let held = pick(scores@follow[0]@ref, item)
    scores@follow.append(2)         // Error: K may be i32, so held may be the borrow of the element.
    inspect(held)
```

Only the relations in the callable's premises let a storage keep an argument:

```kimi
struct Quiet {a, b}
    public init() => ()
    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a) => ()

func calls(s: ref/Quiet{t}, m: ref/i32 during q, c: uniq/Array<i32> during p)
    origin t.a == p
    origin t.b == q
    origin p outlives q
    var r: ref/i32 during q = m
    s.put(r@uniq, c@follow[0]@ref)
    c@follow = [1, 2]               // Valid: Quiet states no relation of a and b, so r cannot keep c's Loan. With `origin a outlives b` in Quiet: Error.
    inspect(r)

func nested(m: ref/i32 during q, c: uniq/Array<i32> during p)
    origin p outlives q
    var r: ref/i32 during q = m
    func store(o: uniq/(ref/i32 during q), x: ref/i32 during p) => o@follow = x    // Its body assumes nested's premise.
    store(r@uniq, c@follow[0]@ref)
    c@follow = [1, 2]               // Error: r may retain c's Loan.
    inspect(r)
```

**Effect summaries.** A callable's **effect summary** lists the static Fields ([§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)) whose storage, handle payloads included, it may access with its reads, borrows, writes, replacements, destructions and first-access initializations. It includes the effects of its callees, of every implementation in its closed explicit-specialization set ([§12.7.2](12-expressions.md#1272-implementation-families)), and of defaults, accessors, lazy initialization and cleanup. It is computed once per declaration, in terms of its own Type parameters, as the least fixed point over recursive calls. Its **parameter-dependent effects** are those it keeps in terms of a Type parameter or an associated-Type projection: destructions of such a Type not proven Copy ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)), the user-code effects of published operations on such a Type ([§4.9.6](04-arrays-indexing-and-slices.md#496-loans-dependencies-and-call-effects), [§22.10.1](22-core-execution-and-foreign-functions.md#22101-writer-adapter)) and calls through Callable inputs. When a summary would keep one on a projection one of whose bases (its base, that base's base, and so on) the premises of the summary's declaration prove to conform to a recursive Contract ([§8.3.3](08-generics-constraints-and-contracts.md#833-recursion-and-finality)), it has unknown environment effects instead. The other parameter-dependent effects have a bounded projection depth, so the fixed point is finite. Calls through Callable inputs are recorded once per input and receiver mode and composed with the actual arguments at each use. Conformance effect bounds are checked against the completed summaries ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use)).

- A call or direct static access that conflicts with a live Loan ([§15.6.2](#1562-place-overlap-and-conflicts)) is an error. A slot that a call or direct static access reaches is proved initialized there exactly when every path to the call or access passes a Borrow of that slot ([§22.4.3](22-core-execution-and-foreign-functions.md#2243-static-initialization-and-shutdown); one slot per storage key, [§22.4.4](22-core-execution-and-foreign-functions.md#2244-static-storage-keys)).
- A call with unknown environment effects, or an erased destruction ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)), conflicts with every live Loan anchored in mutable static storage, shared or exclusive, regardless of the Field's visibility. Loans anchored in immutable static storage are never affected. A task call always has unknown environment effects ([§24.3](24-suspension-and-asynchronous-tasks.md#243-task-calls)).
- Requirement and Callable-constrained calls take their effects from effect bounds ([§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use), [§8.11.4](08-generics-constraints-and-contracts.md#8114-callable-effect-bounds)).

**Mutable-static Loans.** A Borrow of mutable static storage is bounded by the body ([§15.6.5](#1565-judging-origin-relations)), so no value that carries its Loan leaves the body, and every call takes its results' dependencies from the public contract alone.

```kimi
group State
    public var text: string = ""
    public var count: i32 = 0
    public let limit: i32 = 10

func current(anchor: ref/i32) -> ref/string during anchor
    return State.text@ref              // Error: a borrow of mutable static storage never leaves the body.

func leak(anchor: ref/i32, target: uniq/(ref/string during anchor))
    target@follow = State.text@ref     // Error: nor through a parameter.

func run(g: () -> ())
    let c = State.count@ref
    let l = State.limit@ref
    g()           // Error: g's unknown effects conflict with c, used below.
    inspect(c)
    inspect(l)    // l alone would not conflict.
```

A widened effect conflicts as an unknown call does, even where the caller's premises would classify every effect it replaces:

```kimi
contract Tree
    associate Child is Tree       // Recursive (§8.3.3).
    func child(self: ref/Self) -> Option<Self.Child>
        effect confined

contract CopyTree: Tree, Copy
    Self.(Tree).Child is CopyTree // Every U.Child… of a CopyTree U is Copy.

group Trees
    public func walk<T>(node: T, depth: i32)
        T is Tree
        if depth == 0 => return
        match node.child()
            .Some(let next) => Trees.walk(next@move, depth - 1)
            .None => return
// walk's summary has unknown environment effects: T.Child has the recursive base T.

group Counters
    public var count: i32 = 0

func visitCopies<U>(node: U)
    U is CopyTree
    let c = Counters.count@ref
    Trees.walk(node, 2)           // Error: walk's environment effects are unknown and conflict with c.
    inspect(c)
```

### 15.6.5. Judging Origin relations

A body must work for every caller of its universally quantified signature. An Origin relation is judged Proven, Refuted or Unknown ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)). Origins are of three kinds:

- A **fixed Origin** is fixed by the body's contract: a universal Origin, a parameter or receiver Origin, a projection of one, or `static`. A fixed Origin contains every point of the body. A shared Borrow anchored in initialized immutable static storage has the Origin `static` ([§11.8](11-properties.md#118-static-storage)).
- A **finite Origin** belongs to a Borrow with an upper bound; each such Borrow has its own.
  - A **body-local Origin** belongs to a Borrow anchored in a local, parameter or temporary root of the body, or in the receiver of a constructor or `drop` ([§6.3.4](06-declarations-and-containers.md#634-the-construction-receiver), [§16.3.1](16-scope-exit-and-destruction.md#1631-destruction-receiver)), reached by Field, element or owning-layer projections, never through a borrow or raw pointer; its bound is the body. Implicit Borrows and capture-entry Borrows ([§7.7.2](07-functions-and-callable-values.md#772-captures)) are included. A Closure's environment bindings are Fields of its call receiver's referent ([§15.8.2](#1582-closure-dependencies)), so borrowing them through a borrowed receiver is not body-local; in a Consuming call it is.
  - A Borrow anchored in mutable static storage ([§15.6](#156-borrow-checking)) is bounded by the body too: a relation that carries it to a fixed Origin, such as returning it or storing it through a parameter or a capture, is Refuted ([§15.6.4](#1564-calls)).
  - An exclusive Borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)), or of a payload reached from one through owning layers, has in its own body a bound that excludes only `static` ([§15.2.3](#1523-static-and-owned)) and an Origin that the solver ([§15.3.6](#1536-origin-inference)) proves equal to it; elsewhere its Origin is an inferred region with no candidate.
- An **inferred region** is any other local Origin, such as a slot of an unannotated `var` local's Type. In a Closure body, an enclosing body's inferred region that an environment binding's Type carries ([§7.7.2](07-functions-and-callable-values.md#772-captures)), the binding being captured in the region's own body or in a Closure body that carries the region in turn, is a fixed Origin equal to its candidate ([§15.3.6](#1536-origin-inference)) when it has one, and a fixed Origin with no premise from its candidate otherwise, except that a region solved from its lower bounds, other than a `let` local's, outlives each fixed or finite one, a meet of such Origins included; each region that candidate reaches, or that lies on a path from the region to that candidate, is read in turn, also where only the nested signature names it; in any other nested body, as where a nested signature names a region that no such candidate reaches ([§15.3.4](#1534-names-scope-and-quantification)), its candidate gives no premise unless it is a `let` local's, or a `var` local's that an equality of its declaration ([§15.3.6](#1536-origin-inference), Equalities of a local declaration or call) fixes (below); an equality that only the fit of the declaration's initializer gives is none of these. A path from the region to its candidate runs only in the direction its candidate is formed in ([§15.3.6](#1536-origin-inference)): through upper bounds for a candidate of the covariant row, through lower bounds for one of the contravariant row; a bound in the other direction only checks the candidate's fit and lies on no such path. It may use a relation between fixed Origins that the solver derives from the premises of the region's own body, such as the equality of two enclosing regions that are fixed Origins equal to the same candidate there. A region whose candidate a Closure body or a Constraint proof takes as its value ([§15.3.6](#1536-origin-inference), read in turn) outlives that candidate in its own body: the relation is one of that body's relations. A Closure body assumes the well-formedness of the Types of its environment bindings as part of its receiver's well-formedness ([§15.6.1](#1561-origin-relations-and-well-formedness), [§15.8.2](#1582-closure-dependencies)), including where a captured region has no candidate. The enclosing body must establish that well-formedness independently of this assumption. Capturing a value supplies no other premises from the enclosing body's inferred relations. A relation that a nested body forms gives a region of a body around it no bound, also where the nested body stands in the declaration that infers the region; only the nested body's signature and its result are fitted in the body around it and bound the region there. That result is published from its sources ([§15.8.2](#1582-closure-dependencies)), also where the expected Type states it. A shared Borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) has no upper bound of its own, so its Origin is not finite; it is an inferred region. So is the Origin of a Borrow reached through a borrow: it has no bound of its own, and its containment in the borrows it is reached through follows [§15.6.3](#1563-reborrowing-and-region-splitting). A bound that a later use ([§15.4.4](#1544-locals-and-independent-type-expressions)) or the well-formedness of the Borrow's own Type ([§15.6.1](#1561-origin-relations-and-well-formedness)) gives the Origin of a shared Borrow of a raw Place constrains it but takes no part in its candidate.

A `let` local's region with a candidate, or a `var` local's that an equality of its declaration fixes, is no kind of its own: in its own body it is read as its candidate, the Origin its declaration fixes ([§15.3.6](#1536-origin-inference), [§15.4.4](#1544-locals-and-independent-type-expressions)), also where a cycle of `outlives` relations makes it one variable with another `let` local's region, and in a nested body it is a fixed Origin equal to that candidate. A region that the declaration, or a call in its initializer, makes equal to another inferred region remains that region. A region fixed by a call is read as the value the call fixed ([§15.6.4](#1564-calls)), with each region that value names read in turn under its own rules ([§15.3.6](#1536-origin-inference)). A relation that a later use ([§15.4.4](#1544-locals-and-independent-type-expressions)) gives the local's region is a relation on the Origin so obtained. A `let` local's region with no candidate, in a case, is an inferred region of its own body, an inner node of the chains through it; that it counts as reached in another's candidate ([§15.3.6](#1536-origin-inference)) makes it no end of a chain.

Every relation the body checks is judged, including unreachable result sources ([§14.9](14-control-flow.md#149-result-validation)) and the assumed-path state of [§14.10.3](14-control-flow.md#14103-unreachable-code); judging uses neither liveness nor reachability. Each relation `a outlives b` is an edge from `a` to `b`, and `a == b` is edges both ways. A **chain** is a path whose ends are fixed or finite Origins and whose inner nodes are inferred regions or finite Origins; it requires its first end to outlive its last. Meets are read here in their normal form ([§15.2.2](#1522-ordering-and-intersection)): an operand that it removes gives no choice. A relation with a meet on its right requires, for each choice of one fixed or finite Origin per operand that a chain from it reaches (only itself if fixed, itself included if finite), that its left outlive their meet. The relations may also lead from an operand, through the inner nodes of a chain, to a meet. Each choice of one for every operand of that meet, found in the same way, then gives their meet as a choice; so a meet of fixed Origins gives itself, and a meet with an operand that has no choice gives none. An operand whose choices are being read, or the variable whose bounds are being read, gives none there. An operand that is an inferred region with a candidate ([§15.3.6](#1536-origin-inference)) also gives that candidate as a choice, as one Origin, the regions it names read in turn. The meet of a choice is judged as a finite Origin where one of its Origins is finite, and as a fixed Origin otherwise. Chains are judged by reachability, not by enumerating paths:

- **Refuted:** a chain requiring a finite Origin to outlive a fixed Origin outside its bound. This is the only rule that refutes an Origin relation.
- **Proven:** a chain between fixed Origins that the solver ([§15.3.6](#1536-origin-inference)) derives from the premises; or a chain with a finite Origin or inferred region at one end that is not Refuted, which then constrains region inference.
- **Unknown:** a chain between fixed Origins that the solver cannot derive.

With pair binders, the well-formedness premises are those of each Semantics case's Types ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)); a pair layer's outer-Origin slot exists only in cases that have an outer Origin ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)), and a relation is judged in each case that requires it, where it is Proven only from premises that hold in that case. A use beyond a local Place's lifetime is a Loan conflict at its destruction or Move ([§15.6.6](#1566-destruction-lifetime-checking)), never an Origin relation failure; returning a borrow of a local or temporary is the Refuted relation at the returned value.

A Loan conflict on the Loan of a Borrow whose finite Origin Refuted chains carry to fixed Origins is caused only by the Refuted relations of those chains ([§23.1.2](23-compiler-services.md#2312-reporting)) when every value that carries the Loan and may be used after the access is the result or storage the body does not own and received the Loan only as the borrow or a Copy or Reborrow of it ([§15.6](#156-borrow-checking)), stored into a part with a fixed Origin; a call's result, or storage the call writes, that may retain such a value as an argument counts as a Copy of it ([§15.6.4](#1564-calls)), and a read through a reference to a whole value counts as a Copy of that value.

```kimi
func bad(x: ref/i32) -> ref/i32 during x
    let local: i32 = 1
    return local@ref      // Error: the borrow of local cannot outlive x.

func f(x: ref/i32, y: ref/i32) -> ref/i32 during y
    let r = x
    return r              // Error: r's region is x, the Origin its declaration fixes, and x outlives y is not proven.

// Box<E> has the Field item: E.
func pick<s/T>(b: ref/Box<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c
    s is owner or ref
    return x              // Error: a outlives c holds only in the ref case.
```

```kimi
struct D {s}
    public let v: ref/i32 during s
    public init(v: ref/i32 during s) => self.v = v

func letNoCandidate(p: ref/i32, o: ref/i32) -> ref/i32 during p
    origin o outlives p
    let b: Option<D{y}> = .None
    let k: ref/i32 during y.s = o
    return k                          // Valid: y.s has no candidate; the chain o -> y.s -> p is judged from its fixed ends.
```

```kimi
func g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort("no")

func fixedByCall(y: ref/i32, a1: ref/i32, ts: Option<ref/i32 during y>) -> i32
    let s = g4(ts)                                               // The call fixes q at y, so s's region is read as y.
    let g1: Option<ref/(ref/i32 during a1) during s> = .None     // Error: a1 outlives y is between fixed Origins and is not proven.
    return 0
```

```kimi
func throughVar(p: ref/i32) -> i32
    var b = p
    var r = b
    let g = func [r] () -> ref/i32 during b
        return r              // Valid: r's candidate is b's region, so inside g r's region is b's.
    return g()@follow

func throughLet(p: ref/i32) -> i32
    let b = p
    let r = b
    let g = func [r] () -> ref/i32 during b
        return r              // Valid: in g, r's and b's regions are both fixed Origins equal to p, the Origin that b's declaration fixes.
    return g()@follow

func throughLocalBorrow() -> ()
    let one: i32 = 1
    let b = one@ref
    let g = func [] (x: ref/i32) -> ref/i32 during b => x   // Error: in g, b's region is a fixed Origin, and x's own Origin is not proven to outlive it.
```

```kimi
func throughEquality(p: ref/i32) -> i32
    var a = p
    var u = p
    let d = func [a, u] (target: uniq/(ref/i32 during a)) -> i32
        var x = a
        target@follow = x         // x's and a's regions form a cycle, so a's region is x's candidate.
        x = u                     // u's region is an upper bound of x's region.
        let e = func [x] () -> ref/i32 during u
            return x              // Valid: in d, a's and u's regions both equal p, so u's region lies on a path from x's region to its candidate and is read in turn.
        return 0
    return 0

func noBound(p: ref/i32) -> i32
    var a = p
    var u = p
    let d = func [a, u] (target: uniq/(ref/i32 during a)) -> i32
        var x = a
        target@follow = x
        let e = func [x] () -> ref/i32 during u
            return x              // Error: u's region is no upper bound of x's region, so it lies on no such path and gives no premise in e.
        return 0
    return 0

func lowerPath(p: ref/i32) -> i32
    var a = p
    var v = p
    let d = func [a, v] (target: uniq/(ref/i32 during a), sink: uniq/(ref/i32 during v)) -> i32
        var x = a
        target@follow = x
        sink@follow = x           // v's region is a lower bound of x's region: it only checks the candidate's fit.
        let e = func [x] () -> ref/i32 during v
            return x              // Error: v's region is in the other direction, so it lies on no such path and gives no premise in e.
        return 0
    return 0
```

```kimi
func store(target: uniq/(ref/i32 during a))
    var local: i32 = 1
    target@follow = local@ref   // Error: the borrow of local cannot outlive a.
    local = 2                   // Error: caused only by that relation, since only target.* keeps the Loan.

func keep(x: ref/i32) -> ref/i32 during x
    var value: i32 = 1
    let r = value@ref
    value = 2                   // Error: independent of the relation below, since r keeps the Loan and is used after.
    return r                    // Error: the borrow of value cannot outlive x.
```

```kimi
func laterBound(w: ref/i32, u1: ref/i32, p: raw/i32) -> i32
    origin u1 outlives w
    unsafe
        let u = (*p)@ref
        let b: Option<ref/(ref/i32 during u1) during u> = .None    // A later use: u1 outlives u's region.
        let g = func [u] () -> ref/i32 during w
            return u              // Error: b gives the Origin of the Borrow of `*p` no candidate, so u's region gives no premise in g.
        let v: ref/i32 during u1 = (*p)@ref
        let h = func [v] () -> ref/i32 during w
            return v              // Valid: v's Type states u1, and u1 outlives w.
    return 0

func declBound(w: ref/i32, u1: ref/i32, p: raw/(ref/i32 during u1)) -> i32
    origin u1 outlives w
    unsafe
        let u = (*p)@ref          // The well-formedness of u's Type gives u1 outlives u's region, and no candidate.
        let g = func [u] () -> ref/(ref/i32 during u1) during w
            return u              // Error: u's region has no candidate, so it gives no premise in g.
        let v: ref/(ref/i32 during u1) during u1 = (*p)@ref
        let h = func [v] () -> ref/(ref/i32 during u1) during w
            return v              // Valid: v's Type states the outer Origin u1, and u1 outlives w.
    return 0
```

### 15.6.6. Destruction lifetime checking

Destruction responsibility and order follow [§16.2](16-scope-exit-and-destruction.md#162-scope-exit) and [§16.3](16-scope-exit-and-destruction.md#163-destruction-declarations). Every Origin and Loan that destruction may observe must be valid there. A user-defined `drop` is assumed to observe all reachable Origins, even if its body uses none, and the check applies recursively to Field destruction; destruction that observes no Origin adds no requirement.

A destruction that may observe a Loan is an exclusive use of the destroyed Place and of the Places reached from it, across `obj`, `rc` and `arc` payloads and exclusive dereferences up to the first shared dereference ([§15.6.2](#1562-place-overlap-and-conflicts)), at `=`, at the end of storage and in a call that destroys a target, such as `replace`; it is checked before it ends any Loan ([§15.6.3](#1563-reborrowing-and-region-splitting)). A destruction that observes nothing accesses only the destroyed Place.

```kimi
// Log is a group with observe(value: ref/Writer).
struct Logger {sink}
    let out: uniq/Writer during sink
    drop
        Log.observe(self.out)    // sink must be valid here, even for an empty drop.
```

```kimi
// S has the Field r: uniq/i32 and a drop that writes through it.
var x = 1
var y = 2
var s = S(r: x@uniq)
let c = s.r@follow@uniq          // A child Loan: path s.r.*.
s = S(r: y@uniq)                 // Error: the old s's drop may write through s.r while c is live.
c@follow = 1
```

### 15.6.7. Call reservations

A **call reservation** delays exclusive access, not evaluation or lifetime protection. An exclusive Borrow or Reborrow that produces a receiver or argument of an invocation starts a reservation instead of a live Loan. This covers the written forms `@uniq`, `@uniq/T`, `@follow@uniq` and `@objuniq`, and the implicit ones: the exclusive acquisition of a Receiver Expression ([§7.3](07-functions-and-callable-values.md#73-receivers)), the exclusive Reborrow of a borrow value at a `uniq` or `objuniq` parameter ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)), permitted exclusive payload follows, and generic adaptations whose resolved effect is exclusive. The path from the root through standard Field and element projections that call no user code, up to that receiver or argument, is one preparation and ends at the lending point ([§3.4](03-types-and-values.md#34-places-and-storage)), even when it contains written exclusive borrows; no exclusive Loan on that path is live before the invocation. So `holder@uniq.items.append(x)`, `holder.items@uniq.append(x)` and `holder.items.append(x)` are the same call.

- Parentheses are transparent. A getter or another invocation on the path activates at its own call. Every invocation kind follows the rule. Overload selection comes first; reservation legality never changes it.
- An assignment target starts no call reservation; compound assignment protects its destination as [§13.7.2](13-operators-and-assignment.md#1372-compound-assignment) states.
- No reservation passes through local or aggregate storage, captures, nested invocations, results of control-flow expressions, compound assignment or index expressions. A Reborrow saved in storage, including the bare acquisition of a stored exclusive reference, is live when formed.

**Reservation and activation.** The target is evaluated, located and checked once, and its Place, owner and the references it was reached through are protected: shared reads and Borrows may coexist; any write, Move, destruction, reallocation or other exclusive operation on it is an error. A child reservation keeps its parent's authority. The receiver is located first, then explicit arguments are evaluated in textual order and defaults in parameter order ([§7.2](07-functions-and-callable-values.md#72-parameters)); defaults may inspect reserved inputs through shared Loans that end before entry. An activation does not conflict with its reservation's own Loan that a recursive default's value carries ([§7.2.3](07-functions-and-callable-values.md#723-default-evaluation)). Then every reservation must be able to become live at once, with retained dependencies, captures, effects on static storage and cleanup effects; overlapping arguments that are both exclusive, or one shared and one exclusive, are errors even if the callee would not use them. Arguments overlap where the activation of one reaches a Loan that the value of the other carries ([§15.6](#156-borrow-checking), [§15.6.2](#1562-place-overlap-and-conflicts)): a Borrow past a shared dereference forms no Loan of its own ([§15.6.3](#1563-reborrowing-and-region-splitting)), so `g(s@uniq, s.r@follow@ref)` with `r: ref/i32` is valid. No temporary is destroyed early to make activation possible. A control transfer keeps reservation protection while its operand is evaluated and acquired; then only the reservations of the invocations it abandons end, without activation, before the abandoned preparation's remaining cleanup. A transfer caught inside an argument abandons nothing.

```kimi
// tasks: Array<Task>.
var p: i32 = 1
Kimi.Intrinsics.replace(p@uniq, with: p + 1)  // Valid: p is read during the reservation.
tasks.insert(tasks.length, Task.init(9))      // Valid: a shared read during the reservation.
// tasks.append(tasks.remove(0))             // Error: two exclusive acquisitions of tasks overlap.

struct Inventory
    var newest: Item
    func newestItem(self: uniq/Self) -> ref/Item during self => self.newest

var inventory = makeInventory()
let item = inventory.newestItem()             // inventory stays exclusively borrowed while item is used.
// inventory.newest = makeItem()              // Error.
inspect(item)
```

## 15.7. Whole-value updates

These `Kimi.Intrinsics` declarations ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)) impose no `Sealed`, `Copy` or `Owned` Constraint. They are safe functions with bodies: a body Takes a target's value and places a value in it through a raw Place of the target ([§5.2.3](05-raw-pointers-and-unsafe-memory.md#523-taking-from-raw-places), `Raw.initialize` of [§5.6](05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations)), and the unsafe obligations of those accesses ([§5.2](05-raw-pointers-and-unsafe-memory.md#52-raw-places), [§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)) are the body's, met by the rules below: each target is the complete, Initialized referent of a live exclusive borrow, and `swap`'s targets are disjoint ([§15.7.2](#1572-static-non-overlap)). A call is checked against this section's rules, which belong to the declarations' identities ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)), never against a body.

```kimi
group Intrinsics    // Kimi.Intrinsics
    public func replace<T>(target: uniq/T ! with => value: T) -> ()
    public func exchange<T>(target: uniq/T ! with => value: T) -> T
    public func swap<T>(first: uniq/T, second: uniq/T) -> ()
```

| Operation | Old contents | New contents | Result |
| --- | --- | --- | --- |
| `replace` | Destroyed in place | Installed after destruction completes | Unit |
| `exchange` | Transferred | The acquired value | The old value |
| `swap` | Both transferred | Exchanged | Unit |

These rows are the operations' public contract for [§15.6.4](#1564-calls): a transferred value keeps its Loans, so `exchange`'s result carries what a read through its target carries and retains nothing of `value`, `replace` and `exchange` add `value`'s Loans to the target, and each target of `swap` gains what a read through the other carries; no target is completely replaced ([§15.6](#156-borrow-checking)).

- Each target must be fully Initialized, exclusively writable and permitted a whole-value update. `T` is fixed by the targets (`uniq/T` is invariant in `T`), and `value` is fitted to `T` as an ordinary argument ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)).
- Each target is the complete storage of a `T`: ordinary owner storage may contain an open Core, while object payload storage needs the complete-target proof of [§13.5.5](13-operators-and-assignment.md#1355-follow); a base subobject or an open object View never qualifies.
- Targets are arguments: an owned Place is lent with `@uniq`, a borrow value is Reborrowed without a spelling ([§15.1.5](#1515-access-operations-and-acquisition)), and an object payload is selected with `handle@follow@uniq`. For a borrow Type `T`, the reference moves, not its referent.
- They cannot repair Uninitialized or partially Moved storage or Move out through a borrow. Replacing a whole value with `let` Fields permits no write to those Fields.

### 15.7.1. Evaluation and transfer

Argument evaluation, reservation and activation follow [§15.6.7](#1567-call-reservations); acquisition and fitting finish before any update, and an argument that does not complete leaves the target unchanged. `replace` destroys the old value in place in the normal `drop`, Field and base order; an Abort or divergence there prevents placement. Placement runs no constructor, initializer or setter. `exchange` and `swap` run no user code, destruction or Aborting operation.

```kimi
var p: i32 = 0
Kimi.Intrinsics.replace(p@uniq, with: p + 1)
let old = Kimi.Intrinsics.exchange(p@uniq, with: 5)
var q: i32 = 9
Kimi.Intrinsics.swap(p@uniq, q@uniq)
// Kimi.Intrinsics.swap(p@uniq, p@uniq)            // Error: overlapping targets.
// Kimi.Intrinsics.exchange(x@uniq, with: x@move)  // Error: transfers reserved storage; write x = x@move.
```

### 15.7.2. Static non-overlap

`swap` requires its targets to be proven disjoint by [§15.6.2](#1562-place-overlap-and-conflicts); live exclusive inputs `a: uniq/T, b: uniq/T` qualify, while runtime comparisons do not.

### 15.7.3. Storage update dependencies

These rules apply to every whole-value update of a Place: `=`, compound assignment, `replace`, `exchange` and `swap`. The lifetime of storage is distinct from the lifetime of its contents ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)), and raw pointers cannot substitute for Loan evidence.

- Every Loan and Origin needed by incoming, returned or surviving values, and the operation's exclusive Loan and parent chain, must be kept.
- An update that would invalidate live borrows anchored in the old contents is an error; placing a new value at the same address never restores them. Independent external dependencies survive: a Copy of a stored `ref/Data` keeps only its external Loan, whereas a borrow of the Field depends on the Field.
- Updating an object payload keeps the object's Identity, allocation, Dynamic Type and ownership mode; it is not final release. An empty or destroying payload is never exposed. An exchanged old value carries its own destruction obligation.
- Facts about the old contents are invalidated; object Identity and Dynamic Type refinements are kept ([§14.10.1](14-control-flow.md#14101-refinable-bindings-and-effective-types)). Handle replacement follows [§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release).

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

A Closure body is checked against its call receiver ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)) as an instance function's body is against its receiver: its environment bindings are Fields of the receiver's referent, so its result Origins, containment ([§15.6.3](#1563-reborrowing-and-region-splitting)) and retention ([§15.6.4](#1564-calls)) follow the receiver rules. Each environment binding's permissions stay those of [§7.7.2](07-functions-and-callable-values.md#772-captures), and retention into the environment follows them, since no Closure body can replace its environment: an Exclusive call may retain an argument in its `var` bindings and in the referents of its captured exclusive references. The table restates the receiver rules for each source of a result:

| Result source | Contract |
| --- | --- |
| Borrow of environment-owned data | Depends on the call receiver borrow |
| Captured shared reference, or a shared Borrow through it | Keeps its external Origin |
| Reborrow of a captured exclusive reference | Keeps its external Origin and Loans and, in a Shared or Exclusive call, depends on the call receiver ([§15.6.3](#1563-reborrowing-and-region-splitting)) |
| Reference moved out by a Consuming call | Transfers its Origin and capability |
| Borrowed argument | Follows the parameter's Origin contract |

When the result Type is omitted, each Origin in the inferred result is a per-call Origin of the internal call contract, outlived by every source of the returned values by the receiver rules. A **source** of a region is the Origin, other than the region itself, of a value that the body, a nested body or a callable that either calls, hands on or converts may supply, a callable by its contract ([§15.6.4](#1564-calls)), at the region or at a meet that names it, each Origin there read as [§15.6.5](#1565-judging-origin-relations) reads it; a relation that a Type or an `origin` clause only states bounds the region and is no source. Each such Origin is published from the sources: at a covariant position, and likewise at a contravariant one such as a callback's input slot ([§15.3.5](#1535-variance-loan-requirements-and-phantom-origins)), it is the meet of their Origins, which at a contravariant position must outlive each source's Origin; at an invariant position several returned values require equal Origins. At a covariant position the sources are those of every admitted Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)), so that Origin is one for all cases, as a written one is. At a contravariant position in an inferred result, a region solved from its lower bounds has the candidate determined by [§15.3.6](#1536-origin-inference); if it has none, proving that an argument's Origin outlives each of those lower bounds does not establish that it outlives the region itself, and the lower bounds are not published as separate requirements on the argument. A region at a contravariant position in an inferred result, alone or as an operand of a meet, that has no candidate, whatever its row, a `let` local's region and the region of a shared Borrow of a raw Place ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)) included, and is not published as one per-call Origin (below), is published as the meet of the fixed Origins that lead to it: each fixed Origin, other than one of the inferred result, from which the body's relations, those of later uses included ([§15.4.4](#1544-locals-and-independent-type-expressions)), lead to the region through the inner nodes of a chain ([§15.6.5](#1565-judging-origin-relations)), and the candidate ([§15.3.6](#1536-origin-inference)), read in turn, of each inferred region from which they so lead, where that candidate is a fixed Origin or a meet of them. Here and below, `static`, itself or as such a candidate, leads to a region only as a source of it, or in turn of a region among its sources; a relation that only states that `static` outlives the region changes nothing. An argument whose Origin outlives that meet outlives the region ([§15.6.5](#1565-judging-origin-relations)); where no fixed Origin leads to it, it is published as a fixed Origin of its own, which outlives what the body proves the region to outlive and which only `static` is proven to outlive. A region at any position in the inferred result, alone or as an operand of a meet, that has no source, from which the body's relations lead to no fixed or finite Origin through the inner nodes of a chain ([§15.6.5](#1565-judging-origin-relations)) and, at a contravariant position, to which no fixed or finite Origin leads as above, is published as one per-call Origin, a fresh region at each call ([§15.6.4](#1564-calls)); a nested body reads the region itself as [§15.6.5](#1565-judging-origin-relations) states. A region whose sources are all regions so published, named in the result or not, is published as the meet of their per-call Origins; regions that are sources only of one another count as one. A region has one published Origin at every position where the inferred result names it, also where it is a source of another region there; where one of these positions is contravariant, the rules above for a contravariant position decide that Origin. An Origin of an inferred result is a fixed Origin outside the body, and only the sources are judged against it: it is no end of a chain of a region that the result names ([§15.6.5](#1565-judging-origin-relations)). So a source whose Origin is body-local, such as a Borrow of call-local storage or of an environment consumed by the call, is Refuted at the returned value, not a Loan conflict at the storage's destruction ([§15.6.5](#1565-judging-origin-relations)), while a source of Origin `static`, such as a Borrow of an immutable static Field, outlives it. A shared Borrow of a raw Place that the body forms is no source at its own Origin; that its accesses meet the conditions of [§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions) while the result is used is that body's obligation ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)).

An annotated result, or a fixed expected call signature ([§10.5](10-overload-resolution-and-inference.md#105-inference-boundaries)), uses ordinary result elision ([§15.4.3](#1543-result-defaults)) without the hidden receiver, which no Origin expression names. The receiver stays hidden because common Function Types and Callable Constraints never return results that depend on it ([§3.2.1](03-types-and-values.md#321-callable-value-types), [§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)). Origin names in a Closure's parameter and result annotations resolve among its parameters and enclosing scopes, never to its own environment bindings; an enclosing Closure's environment binding is a binding of an enclosing scope, so a nested Closure's annotations may name it ([§7.7.2](07-functions-and-callable-values.md#772-captures)).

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
struct C {s}
    public let call: (ref/i32 during s) -> i32
    public init(call: (ref/i32 during s) -> i32) => self.call = call@move

func unordered(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
    origin q outlives hz.s
    origin q outlives y
    let make = func [hz@move, y] ()
        var zk: C{z} = hz@move                                                // z.s outlives hz.s.
        let p: (ref/i32 during z.s) -> ref/i32 during y = func [] (w: ref/i32 during z.s) -> ref/i32 during z.s => w    // The conversion needs z.s outlives y.
        return func [p@move] (w: ref/i32 during z.s) -> ref/i32 during y => p(w)
    let c = make@move()
    return c(q)         // Error: neither lower bound of z.s is proven to outlive the other, so z.s has no candidate; they are fixed Origins, so z.s is not published per call, and no fixed Origin leads to it.

func stated(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y
    origin q outlives hz.s
    origin q outlives y
    let make = func [hz@move, y] ()
        var zk: C{z} = hz@move
            origin z.s == q                                                   // The order of hz.s and y need not be known.
        let p: (ref/i32 during z.s) -> ref/i32 during y = func [] (w: ref/i32 during z.s) -> ref/i32 during z.s => w
        return func [p@move] (w: ref/i32 during z.s) -> ref/i32 during y => p(w)
    let c = make@move()
    return c(q)         // Valid: c's input is ref/i32 during q.

func bounded(x: ref/i32, hz: C) -> i32
    origin x outlives hz.s
    let make = func [hz@move] ()
        var zk: C{z} = hz@move                                       // z.s outlives hz.s; hz.s is z.s's candidate.
        let u0: Option<C{u}> = .None                                 // u.s has no source and no lower bound.
        let b0: Option<ref/(ref/i32 during z.s) during u.s> = .None  // z.s outlives u.s.
        return func [] (y: ref/i32 during u.s) -> i32 => 0
    let g = make@move()
    return g(x)         // Valid: u.s has no candidate; z.s leads to it, so it is published as z.s's candidate hz.s, which x outlives.

func perCall(o: ref/i32) -> i32
    let make = func [o] ()
        let u0: Option<C{u}> = .None
        let b0: Option<ref/(ref/i32 during o) during u.s> = .None    // o outlives u.s.
        return func [] (w: uniq/(ref/i32 during u.s)) -> i32 => 0
    let g = make@move()
    var m = o
    return g(m@uniq)    // Valid: u.s is at an invariant position with no source and no lower bound, so it is a fresh region at each call.

func unbounded(x: ref/i32) -> i32
    let make = func [] ()
        let u0: Option<C{u}> = .None
        return func [] (y: ref/i32 during u.s) -> i32 => 0
    let g = make@move()
    return g(x)         // Valid: u.s has no source and no bound, so even at this contravariant position it is a fresh region at each call.
```

```kimi
func anchoredResult(y: ref/i32, p: raw/i32) -> ref/i32 during y
    let c = func ()
        unsafe
            let u = (*p)@ref
            return u              // Valid: the Borrow of `*p` gives c's result Origin no bound; that the Borrow's accesses stay valid while r is used is c's obligation (§5.2.2).
    let r: ref/i32 during y = c()
    return r
```

```kimi
struct Sink {kept}
    public var into: Option<uniq/Array<ref/i32 during kept> during kept>
    public init() => self.into = .None

func emptySink(x: ref/i32) -> Sink during x
    let empty = func [] () => Sink.init()
    // let owned = needOwned(empty())   // Error: kept has no source and is never replaced by static.
    return empty()                      // Valid: the call fixes kept, here at x.
```

Retention into the environment follows the binding's permissions:

```kimi
func update(z: uniq/i32, x: ref/i32, out: uniq/i32)
    origin z outlives x
    let first: ref/i32 during x = x
    var copyOut = func [first, out] (value: ref/i32 during x) => out@follow = value@follow + first@follow
    copyOut(z@follow@ref)   // An Exclusive call; first is a let binding and out's referent an i32, so neither keeps value.
    z@follow = 42           // Valid.
    copyOut(x)

    var last: ref/i32 during x = x
    var remember = func [var last] (value: ref/i32 during x) => last = value
    remember(z@follow@ref)  // last may keep value.
    // z@follow = 43        // Error: remember is used below.
    remember(x)
```

A bare entry naming an enclosing local Reborrows it with that local's Origin ([§7.7.2](07-functions-and-callable-values.md#772-captures)):

```kimi
var x: i32 = 1
let u = x@uniq
let t = makeText()
let take = func [u, t@move] () -> uniq/i32 during u
    consumeText(t@move)     // A Consuming call.
    return u                // Valid: the binding has u's Origin, and a Reborrow through it may be returned (§15.6.3).
let a = take@move()
a@follow = 3
```

### 15.8.3. Escape and retention

Returned values, stored Fields, other Closures and indirect callees are checked against the destination's lifetime and capability contracts. Borrow capture is not inherently non-escaping, Move capture keeps nested borrow dependencies, and moving or heap-allocating a Closure never extends a referent's lifetime. Neither `ref/F` nor Callable promises that an environment-derived value is not saved. `Owned` grants no thread transfer ([§D.5](appendices/D-deferred-features.md#d5-concurrency)).
