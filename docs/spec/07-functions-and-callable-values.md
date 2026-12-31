# 7. Functions and callable values

[Specification index](../SPEC.md)

## 7.1. Declarations, bodies and results

A function declaration is `func`, one unqualified Name, optional generic parameters, an optional Origin header, a parenthesized parameter list and an optional `->` result Type (grammar: [§F.6](appendices/F-syntax-summary.md#f6-declarations)). A named function without `->` returns Unit (`()`). The Origin header, as in `func empty<T> {origin s} () -> Slice<T>{s}`, declares Origins of the signature ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)).

A function belongs to the Container or executable scope in which it is written; a qualified declaration name such as `func View.get(...)` is an error.

The result Type comes from the declaration alone. A generic body is checked under its declared Types and Constraints and is not reinterpreted at instantiation.

Bodies supply results under [§14.2](14-control-flow.md#142-bodies-and-evaluation-contexts), and every `return` must fit the result Type ([§14.9](14-control-flow.md#149-result-validation)).

```kimi
func direct(left: i32, right: i32) -> i32 => left + right
func indented(left: i32, right: i32) -> i32
    return left + right
func unused() => 123            // Valid: a Unit function discards 123.
func bad(left: i32, right: i32) -> i32
    left + right                // Error: the structural end supplies Unit.
```

**Lending existing Storage.** A function lends existing Storage only through the reference it returns: `ref/T` for shared and `uniq/T` for exclusive access, with that reference's Origin ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification), [§15.4.3](15-ownership-and-lifetime-analysis.md#1543-result-defaults)); returning, fitting, inference, effects and Origins follow the rules of every result. The caller receives the reference as a value, and nothing follows it implicitly: `let r = f()` keeps it, an expected Type adapts it ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)), and `f()@follow` selects its referent without Copy or Move, with Read and, through `uniq/T`, Write, but never Take ([§13.5.5](13-operators-and-assignment.md#1355-follow)). A borrow through the referent depends on the referent and the parent Loan, not on the temporary holding the reference ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation), [§13.5.6](13-operators-and-assignment.md#1356-borrow-and-reborrow), [§15.6.3](15-ownership-and-lifetime-analysis.md#1563-reborrowing-and-region-splitting)). A result `{self}` depends on the receiver's borrow; `{self.source}` or another Origin makes it independent of that borrow only where the declaration and the body's checks prove it. Only an index expression follows the reference that `index` or `indexUniq` returns ([§4.7.1](04-arrays-indexing-and-slices.md#471-index-expression-resolution)).

```kimi
func first<T>(values: ref/Array<T>) -> ref{values}/T
    return values[0]@ref                    // Shared borrow of the element.
func slot(values: uniq/Array<i32>) -> uniq{values}/i32
    return values[0]@uniq                   // An exclusive borrow is written.

// resources: Array<Resource>, Resource Non-Copy; counts: var Array<i32>.
let view = first(resources@ref)             // ref/Resource: the reference is kept.
inspect(first(resources@ref))               // The reference fits a ref/Resource parameter.
slot(counts@uniq)@follow += 1               // Updates counts[0].
// slot(counts@uniq) += 1                   // Error: an assignment target is never redirected.
// let value = first(resources@ref)@follow  // Error: a Non-Copy referent cannot be read bare.
```

## 7.2. Parameters

Explicit parameters, including anonymous-function, constructor and receiver parameters and a setter's `value`, are initialized, immutable `let`-like bindings; there is no `var` parameter. A parameter may be transferred once with `@move`, but its storage cannot be reassigned, reinitialized or newly borrowed exclusively. A `uniq/T` or `objuniq/T` parameter still permits exclusive access to its referent. Construction and destruction receivers keep their own privileges ([§6.3.4](06-declarations-and-containers.md#634-the-construction-receiver), [§16.3.1](16-scope-exit-and-destruction.md#1631-destruction-receiver)).

```kimi
func grow(items: uniq/Array<i32>, extra: Array<i32>)
    items.appendAll(extra@move)   // Valid: exclusive access to the referent; one transfer.
    // extra = Array.init(capacity: 0)  // Error: a parameter cannot be reassigned.
```

### 7.2.1. Argument-name boundary

The parameter list of a named function, constructor or Contract function requirement may contain one `!` in place of a comma. Ordinary parameters before it accept positional or named arguments; those after it need their external names. Without `!`, every ordinary parameter accepts both. The left section may be empty; the right one needs at least one ordinary parameter; a receiver may stand in either section but does not count, so `(! self)` and `(self !)` are invalid. A trailing comma may end only the whole list, never touch `!`. The suffixes `name?` and `name!` are errors. A task slot ([§24.2](24-suspension-and-asynchronous-tasks.md#242-task-slots)) precedes both sections: `func pause(task; ! delay: Time.Duration)`.

An **`as` clause**, `external as internal: T`, renames a parameter in either section: callers write `external`, and the declaration binds `internal`. A parameter with one Name uses it for both. As in the imports of other languages, `X as Y` makes `Y` the local name of `X`. The two Names differ: `x as x` is an error; write `x`. Renaming alone does not make the name required. `as` has one other use, to name a term of a condition ([§14.10.1](14-control-flow.md#14101-named-terms)): it is no alias separator, no operator and no part of a Pattern or Type. External names are unique across the whole list, including the receiver; internal names follow [§9.3](09-names-signatures-and-access.md#93-local-scopes-and-contextual-names).

No other list has a boundary, and specialization and override headers write none. Foreign declarations allow it but no defaults ([§22.6](22-core-execution-and-foreign-functions.md#226-foreign-function-imports)).

### 7.2.2. Name contract and defaults

Let `N` be the number of ordinary parameters and `K` the number before the boundary (`K = N` without one); the receiver and the task slot count in neither. Parameter `i`, from zero, may be supplied positionally exactly when `i < K` ([§10.1.1](10-overload-resolution-and-inference.md#1011-argument-matching)). The ordered external names and `K` form the **argument-name contract**; Types, receiver position and defaults are not part of it, so `(self ! x: i32)` and `(! self, x: i32)` have the same contract. Specialization headers inherit it ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract)). It affects applicability, not overload identity or ranking ([§9.1](09-names-signatures-and-access.md#91-signatures)).

A parameter with `= default` may be omitted; one without needs an argument on either side of the boundary. Omission also gives a function further Signatures, by which two functions of one scope may be duplicates ([§9.1](09-names-signatures-and-access.md#91-signatures)). Defaulted parameters may precede required ones, which callers then name. A call uses the name contract and defaults of the statically selected declaration, never those of an override or specialization; calls through Contract requirements follow [§8.4.2](08-generics-constraints-and-contracts.md#842-function-requirements). A function value has no argument names or defaults: its calls supply every parameter positionally ([§7.7](#77-function-expressions)).

```kimi
func scale(value: i32 ! by as factor: i32 = 1) -> i32 => value * factor
func options(mode: i32 = 0 ! count: i32) => ()
func flexible(by as factor: i32) -> i32 => factor
func capped(! count as n: i32 = 2, limit: i32 = n) -> i32 => limit   // A default uses the internal name n.
func same(x as x: i32) -> i32 => x                                   // Error: the `as` clause does not rename; write x: i32.

scale(3, by: 4)
scale(3, factor: 4)   // Error: factor is the internal name.
scale(3, 4)           // Error: by requires its name.
options(count: 3)     // mode uses its default.
options(3)            // Error: 3 supplies mode, and count is missing.
flexible(4)           // Valid: renaming alone requires no label.
```

### 7.2.3. Default evaluation

At each call, the explicit arguments are acquired in source order into pending slots; then each omitted default is evaluated once, in parameter order, in the declaration's scope; it may use preceding parameters, but not later parameters or the caller's locals. In the default, the parameter itself and every later parameter still count as bound for the rule of [§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification) that a declared Origin hides no name, so no Origin declared there repeats their names. A use there, as a value or as an Origin, skips them: the name selects what lookup finds without them, or, if that is nothing, it is an error. The signature's Origins are visible in the default: those of its header, and also one that a later parameter's Type declares. It may Copy a preceding Copy value or inspect it through temporary shared access (also a reserved exclusive input, [§15.6.7](15-ownership-and-lifetime-analysis.md#1567-call-reservations), without its exclusive access), but cannot Move or modify that slot. Its result cannot keep a new Borrow or Reborrow of a preceding argument, but may Copy an existing shared borrow. Inspection Loans end before callee entry, and so do a default's temporaries: a default is an outermost expression of its own ([§3.6](03-types-and-values.md#36-temporaries)), whose temporaries are destroyed in reverse creation order once its value is in its pending slot, before the next default is evaluated. A default is **recursive** when its evaluation may evaluate it again through the defaults that the calls in it omit; for its Loans, the value of an omitted recursive default is the result, at its parameter's Type, of a call with every preceding argument of its call ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)). Transfers inside a default target only constructs inside it.

A default is checked at its declaration like a generic body ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)): it must fit its parameter Type for every binding that satisfies the Constraints, and it is no evidence for inference. That check also requires its inspection Loans to end before callee entry: a default that passes one to an Origin of the signature or to `static` keeps that Loan live past entry ([§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking)), so the default is invalid at its declaration, with the error at that operation, even where no call evaluates the default. An operation from which no Runtime Reachability path ([§14.9.3](14-control-flow.md#1493-reachability)) completes the default normally, as when an Abort follows it on every path ([§17.4](17-failure-handling.md#174-abort-termination)), keeps no Loan live past entry, so it is no such error. Each evaluation instantiates it with the call's bindings; beyond the call's ordinary argument and Loan checks, it can make the call invalid only through the effects it contributes to effect bounds ([§8.11](08-generics-constraints-and-contracts.md#811-effect-bounds)).

A transfer that interrupts argument evaluation skips the callee; prepared values and temporaries are cleaned up under [§16.2.1](16-scope-exit-and-destruction.md#1621-cleanup-order). Abort does not unwind. After preparation, the pending slots become the parameters, cleaned up by the callee in reverse parameter order.

```kimi
func inc(value: i32) -> i32 => value + 1
func label(x: string, y: string = Text.toString(x)) => ()  // Borrows x; y is independent.
func bad(x: string, y: string = x) => ()                   // Error: a default cannot Move x.
func erased(action: (i32) -> i32 = inc) => ()              // Valid: inc is erased.
func run<F>(action: F = inc)                               // Error: inc's Type is not every such F.
    F is Callable<(i32) -> i32>
    return
```

```kimi
struct Cursor {origin at}
    public let item: ref{at}/i32
    public init(item: ref{at}/i32) => self.item = item

func laterParameter(a: ref/i32, k: i32 = label w: do
    let c: Cursor{origin z} = Cursor.init(a)   // Error: the later parameter z is bound inside the default, so the Origin z repeats it.
    // let d: Cursor{z} = Cursor.init(a)       // Error: the default does not see the later parameter z, and there is no other z.
    exit to w 0
, z: ref/i32) -> i32 => k
```

## 7.3. Receivers

### 7.3.1. Instance functions and receiver Types

A function declared directly in a struct or enum, or a Contract function requirement, is an **instance function** exactly when one parameter's internal Name is `self`; otherwise it is a **Type function**. At most one parameter has the internal Name `self`: the receiver. It may stand at any position after the task slot ([§24.2.1](24-suspension-and-asynchronous-tasks.md#2421-form)) and has neither an `as` clause nor a default.

The receiver's normalized Type is `S/Self` for one concrete Semantics `S` other than `raw`: `Self`, `ref/Self`, `uniq/Self`, `obj/Self`, `rc/Self`, `arc/Self`, `objref/Self` or `objuniq/Self`, under the ordinary Type formation rules (object Semantics need `Self` to be an ObjectPayload). Origin braces follow the ordinary parameter rules. Any other receiver Type is an error: `raw/Self`, a generic Semantics `s/Self` whether or not `s` is constrained, extra reference layers such as `ref/(ref/Self)`, or another target. Virtual functions use object-borrow receivers ([§6.4.1](06-declarations-and-containers.md#641-declarations)).

Every other function (at the source root, local, or in a group or rootgroup) has no receiver: a parameter whose internal Name is `self` is an ordinary parameter there. The enclosing function's contextual `self` is not visible inside a local named function, which captures nothing.

**Shorthand.** A bare `self` means `self: ref/Self`, fixed before the body is checked. It is allowed only at the receiver position of an instance function, including Contract requirements and full specializations; every other parameter of a named function or constructor needs a Type. Accessor receivers have their own shorthand ([§11.3](11-properties.md#113-accessor-functions)).

```kimi
struct Meter
    var measured: i32 = 0
    public func read(self) -> i32 => self.measured    // ref/Self
    public func update(self: uniq/Self, value: i32) => self.measured = value
    func total(self) -> i32
        func helper(self: ref/Meter) -> i32 => 1      // Valid: an ordinary parameter.
        return helper(self)
    // func f<s/T>(self: s/Self) => ()                // Error: generic receiver Semantics.
    // func peek(this as self: ref/Self) -> i32 => 0  // Error: the receiver cannot be renamed.

var meter = Meter.init()
let shown = meter.read()     // Shared receiver: implicit borrow.
meter.update(5)              // Exclusive receiver: meter is borrowed implicitly.
```

### 7.3.2. Receiver shape

A receiver's **shape** is its Semantics; one function group ([§9.6](09-names-signatures-and-access.md#96-qualified-and-inherited-lookup)) has one shape, counting only functions with a receiver. Among a Type's declarations or a Contract's requirements ([§8.4.2](08-generics-constraints-and-contracts.md#842-function-requirements)) a violation is a declaration error, whatever the parameters, labels or `when` conditions; a group gathered from Constraints is checked at the use. A full specialization keeps its original's shape ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract)). The `get` and `set` of a Property are separate operations, exempt from this rule; their shapes are fixed by [§11.3](11-properties.md#113-accessor-functions). So the Name fixes the receiver acquisition before overload resolution, and Best Candidate comparison covers only the explicit arguments ([§10.4](10-overload-resolution-and-inference.md#104-best-candidate)). A group also has one task-slot shape ([§24.2.3](24-suspension-and-asynchronous-tasks.md#2423-not-a-parameter-one-shape-per-function-group)).

```kimi
struct Counter
    var value: i32 = 0
    func peek(self) -> i32 => self.value
    func next(self: uniq/Self) -> i32
        self.value += 1
        return self.value
    // func next(self, by: i32) -> i32 => by   // Error: next would have two shapes.
```

### 7.3.3. Method calls

In `receiver.method(arguments)`, the receiver is evaluated and acquired first and passed at the declared position of `self`. It is a Receiver Expression ([§3.4](03-types-and-values.md#34-places-and-storage)), acquired as if the table's operation were written on it. The explicit arguments match the remaining parameters; no label supplies `self`, and the task argument binds no parameter ([§24.2.2](24-suspension-and-asynchronous-tasks.md#2422-passing)). Exclusive preparation follows [§15.6.7](15-ownership-and-lifetime-analysis.md#1567-call-reservations).

| Receiver Type | Value-kind input `p` | Object-kind input `p` |
| --- | --- | --- |
| `ref/Self`, `uniq/Self` | Owned Place or temporary: `p@ref`, `p@uniq`; borrow value: `p@follow@ref`, `p@follow@uniq` on the path of [§3.4.3](03-types-and-values.md#343-reference-path-selection) | `p@follow@ref`, `p@follow@uniq` when the View Target is exactly the complete Sealed Type ([§13.5.5](13-operators-and-assignment.md#1355-follow)); otherwise `p@objref`, `p@objuniq` |
| `objref/Self`, `objuniq/Self` | Not applicable | `p@objref`, `p@objuniq` |
| Declared in a base `B` | The projection of [§9.6.1](09-names-signatures-and-access.md#961-base-subobject-receiver-projection) | The same |
| `Self`, `obj/Self`, `rc/Self`, `arc/Self` | Temporary as is; owned Place Copied when Copy, otherwise not acquired (write `p@move.m()`); a reference to a read Type ([§3.5.3](03-types-and-values.md#353-value-read)) gives the value read, otherwise nothing is acquired (write `p@follow.m()` to Copy a Copy referent) | Temporary as is; owned Place needs `p@move`; an object borrow supplies nothing (no read) |

A pair layer ([§13.5.5](13-operators-and-assignment.md#1355-follow)) on the path is followed like a borrow value; through it a by-value receiver gets only the value read of a read Type.

The call is an error unless, in order: (1) the supplied operation is legal under its explicit rules (static storage, generic Semantics, shared-only `rc`/`arc`, Property permissions, getter-result storage, exclusive acquisition: [§15.2.3](15-ownership-and-lifetime-analysis.md#1523-static-and-owned), [§8.14](08-generics-constraints-and-contracts.md#814-generic-access-effects), [§13.5.5](13-operators-and-assignment.md#1355-follow), [§11.2](11-properties.md#112-standard-access), [§11.5](11-properties.md#115-getter-results), [§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition)); (2) the path's receiver compatibility holds: on a value-kind path the complete Type fits the required Type; object-borrow and base-projection paths follow [§12.6](12-expressions.md#126-object-member-calls), [§12.7](12-expressions.md#127-object-receiver-compatibility) and [§9.6.1](09-names-signatures-and-access.md#961-base-subobject-receiver-projection), so `objuniq/T` satisfies `uniq/Self` by the path rule, not by conversion; (3) after selection, a protected object borrow or base projection is ObjectCallCompatible Proven ([§12.7](12-expressions.md#127-object-receiver-compatibility)), and a missing proof never reselects.

A failed check never falls back to another acquisition, so a Copy is never modified and discarded. Writing the table's operation explicitly means the same; a different one means what it says (`tasks@uniq.length` lends `tasks` exclusively, then reads it). In a chain, each call acquires the previous result by the table.

```kimi
struct Point
    Self is Copy
    var x: i32
    func normalize(self: uniq/Self) => self.x = 0
    func view(self) -> ref/Self => self

var q = makePoint()
q.normalize()                   // Supplies q@uniq.
makePoint().normalize()         // A temporary is borrowed exclusively.
// q.view().normalize()         // Error: no exclusive acquisition from a ref result.
let p = makePoint()
// p.normalize()                // Error: p is a let binding; no Copy is modified instead.
```

### 7.3.4. Unbound references

A Type-qualified instance function reference such as `Meter.update` is unbound. A call through it supplies every parameter; the receiver is supplied positionally at its declared position when every preceding parameter is supplied positionally, or as a named `self:` argument. The other parameters keep their name contract ([§7.2.2](#722-name-contract-and-defaults)); only a function value formed from the reference is called positionally. The receiver is an ordinary argument, not a Receiver Expression, so an owned Place at `uniq/Self` needs `@uniq`; an unbound function value captures no receiver. `value.method` without a call forms no bound-method value.

```kimi
struct Meter
    func update(self: uniq/Self, value: i32) => ()
    func mark(x: i32 ! y: i32, self) => ()

var meter = makeMeter()
Meter.update(meter@uniq, value: 5)    // The receiver is positional; value may also be positional.
Meter.mark(1, y: 2, self: meter@ref)  // The receiver cannot be positional after y.
// Meter.update(meter, 5)             // Error: an owned Place at uniq/Self needs @uniq.
```

## 7.4. Parameter acquisition shape

In one function group, how an argument is acquired follows from the Name and the position, never from the candidate that other arguments select.

### 7.4.1. Acquisition modes and admitted cases

The **acquisition mode** of a parameter is what it requires of a bare owned Place argument, judged on the outer Semantics of its normalized Type (aliases expanded, grouping and redundant `owner` removed). The names are those of the Subject modes ([§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)).

| Mode | Outer Semantics |
| --- | --- |
| ByValue | `owner` (a Core, Tuple, fixed array or Function Type), `obj`, `rc`, `arc`, `raw` |
| Shared | `ref`, `objref` |
| Exclusive | `uniq`, `objuniq` |

A parameter whose outer Semantics is bound by substitution has one **admitted case** per Semantics it may take, each judged as if written with it: for `s/U` with a pair binder `s`, the admitted set of `s` ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)); for a Type parameter `T` of the function or an enclosing Type, or an associated projection that does not normalize, every Semantics ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)).

Inference binds a function's own slot to the argument's complete Type; for a bare owned Place, only explicit Type arguments bind it to a Semantics other than `owner` ([§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability), [§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). Explicit Type arguments reach only declarations whose generic lists have the same length and kinds, so against any other declaration a function slot that admits `owner` has the `owner` case alone. A projection of a slot is bound from other arguments and keeps every case.

### 7.4.2. Corresponding parameters

A declaration has two parameter sequences: the bound call `value.f(...)` without the receiver, and the unbound call `Type.f(...)` with it at its written position. A function without a receiver has only the unbound sequence. Two parameters of two declarations **correspond** when, in the same sequence, both can be supplied positionally at the same position number, or they have the same external name. In the unbound sequence, the receiver can be supplied positionally exactly when every parameter before it can ([§7.3.4](#734-unbound-references)); otherwise it is supplied only as `self:` and corresponds only by that name. Bound-call receivers follow [§7.3.2](#732-receiver-shape). Defaults, counts, the position of `!`, labels, Constraints and `when` conditions do not change correspondence; a task slot corresponds to nothing and shifts no numbering.

### 7.4.3. Matching keys and overlap

| Parameter Type | Matching key |
| --- | --- |
| `U` (that is, `owner/U`), `ref/U`, `uniq/U` | `Value(U)` |
| `obj/U`, `rc/U`, `arc/U`, `objref/U`, `objuniq/U` | `Object(U)` |
| `s/U` for a pair binder `s` | The keys of the admitted cases of `s`, each formed as if written with that Semantics (a `raw` case gives `Value(raw/U)`) |
| A bare Type parameter `T`, an original `s/T`, a pair target alone, an associated projection that does not normalize | Any: it overlaps every key |
| Anything else (`raw/U`, a Core, Tuple, fixed array or Function Type) | `Value` of the Type itself |

Two matching keys overlap when the unification of [§8.9.1](08-generics-constraints-and-contracts.md#891-direct-conformance-collisions) steps 2-4 unifies them (without the Constraint normalization of step 1). Only a mismatch of fixed structure proves non-overlap: different heads of [§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)'s structure (different nominal Types, Tuple element counts or Function Type shapes, different determined Semantics such as `uniq/Node` and `Node`), or two lengths that are both constants with different values. Slots, unresolved associated projections and non-constant lengths overlap with anything they could bind to; Origins are ignored. Slots inferred at a use are independent per candidate, and fixed outer slots are shared; distinct slots can unify, so `Array<A>` and `ref/Array<B>` overlap for enclosing slots `A` and `B`. Type Constraints are never consulted. Overlap is judged on completed headers ([§8.6](08-generics-constraints-and-contracts.md#86-conformance)).

### 7.4.4. Declaration and call contracts

For each pair of corresponding parameters of two declarations in one group:

1. Check every combination of admitted cases with independently bound slots. If all overlapping combinations have the same mode, the pair is valid.
2. Otherwise, repeat assuming the permitted correlations: the same construction-target slot, or same-numbered slots of two function generic lists of the same length and kinds (equal projections from equal sources). If the pair now has one mode wherever keys overlap, it is valid with a contract relying on those correlations.
3. Otherwise the declarations are invalid together.

A violation among the same-name declarations of one scope, including a Contract's inherited requirements ([§8.4.3](08-generics-constraints-and-contracts.md#843-refinement)), is a declaration error; in a group gathered at a use ([§9.5.1](09-names-signatures-and-access.md#951-aliases), [§9.6](09-names-signatures-and-access.md#96-qualified-and-inherited-lookup)) it is an error at that use, whatever its arguments. Counts, labels, defaults and `when` conditions exempt no pair; a full specialization keeps its original's contract. Built-in operator, index and comparison candidates obey the rule (`index` and `indexUniq`).

**Call contract.** A call without explicit Type arguments to a group whose declaration-time validity relies on correlated slots (step 2) must establish each relied-on correlation before candidates are filtered by count, labels, defaults, Constraints, conditions or expected results. A correlation holds when every compared candidate binds the slot from the same evidence: the same fixed explicit or environment binding; the same independently typable argument ([§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)), untyped literal or literal-only expression ([§12.3](12-expressions.md#123-literal-typing)), or a Tuple, array, fill or Dictionary literal, a split range, or a selection, `do` or `loop`, from which [§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds) binds the slot or whose parts or sources other than Never are all such, recursively, at corresponding parameters, matched by the same inference step of [§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability) (structural or call-signature matching) along the same structural path (the Type constructors and argument indices from the parameter Type to the slot); or the call's expected result along the same structural path of the result Types. Evidence at a bare `T` whose Type has a `ref` or `uniq` layer is not the same where `T` is a read Type ([§3.5.3](03-types-and-values.md#353-value-read)) in one candidate and not in another: the one binds what those layers end in and reads it, the other binds the borrow ([§10.2.2](10-overload-resolution-and-inference.md#1022-inference-and-adaptation-classes) item 1). The argument's Type need not be resolved yet: a shared unresolved literal argument correlates the slot within the limit below, and literal fitting and defaulting then proceed as usual ([§10.2.1](10-overload-resolution-and-inference.md#1021-literals)). An argument filled by a default gives no evidence. One source of evidence that all compared candidates have in this way, a **common source**, is enough if it fixes the slot, since whatever else binds the slot in a candidate then agrees with it in structure and Semantics or makes that candidate inapplicable ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). These do not fix it: an untyped literal, a literal-only expression, a Tuple, array, fill or Dictionary literal or a split range that the slot takes whole, whatever its parts ([§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes), [§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)), and a selection, `do` or `loop` with no result source but these and Never. If every common source is one of these and some candidate has a source for the slot that is not common, the correlation fails for an argument that two corresponding parameters take and that is not itself a common source. An expected result is a source only where it fills the slot ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). Showing from this evidence that the overlapping positions get the same acquisition mode is sufficient; equal complete Types are not required. Candidate elimination, conversion search, associated-Type solving and the check of any other argument against the expected Type never establish a correlation. A call that cannot establish it is an error unless it writes explicit Type arguments.

**Consequence.** Where keys overlap, every candidate acquires the argument the same way, and within a candidate a reference argument is acquired as its own Type decides ([§10.2.2](10-overload-resolution-and-inference.md#1022-inference-and-adaptation-classes)). A forgotten `@uniq` is an error at the only candidate ([§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition)), never a silent selection of a by-value candidate. The single-mode guarantee holds only where keys overlap; for non-overlapping keys the argument's Type selects the candidate, as in `inspect(value: uniq/uniq{origin a}/Node)` versus `inspect(value: ref/Node)`.

```kimi
func bump(score: Score ! flag: bool) => ()
func bump(score: uniq/Score ! flag: i32) => ()  // Error: ByValue and Exclusive at position 0.
func g<T>(value: T) => ()
func g(value: uniq/Node) => ()                  // Error: T may be Node.

func show(value: Node) => ()
func show(value: objref/Node) => ()             // Valid: Value(Node) and Object(Node).
func f(value: Node) => ()
func f<T>(value: T) => ()                       // Valid: T has the owner case alone.
func inspect(value: uniq/uniq{origin a}/Node) => ()
func inspect(value: ref/Node) => ()             // Valid: different determined Semantics.

struct Item<T>
    public var value: T
    public init(value: T, code: i32) => self.value = value@move
    public init(value: T, name: string) => self.value = value@move

let item = Item.init(42, 0)   // Item<i32>: both candidates bind T from the same argument.

func record<T>(value: T, code: i32) -> (T, i32) => (value@move, code)
func record<T>(value: T, name: string) -> (i64, T) => (0, value@move)
let entry = record([1, 2], 0)  // (Array<i32>, i32): both candidates bind T from the same literal.

func put<T>(value: T, at: i32) -> ()
    T is PrimitiveInteger
    return ()
func put<T>(value: T, at: string) -> () => ()
// n: ref/i32. put(n, "a") is an Error: T = i32 in one, ref/i32 in the other. put(n@follow, "a") binds i32 in both.

func largest<T>(a: T, b: T) -> T
    T is PrimitiveInteger
    return if a > b => a else => b
func largest<T>(a: T, b: T, c: T) -> T
    T is PrimitiveInteger
    return largest(largest(a, b), c)
let top = largest(3, 7, 5)     // The second: a and b are themselves the common sources.

func note<s/T>(value: s/T, last: s/Option<i32>) -> i32
    s is owner or ref
    return 1
func note<s/T>(value: s/T, last: s/Option<i32>, next: s/T) -> i32
    s is owner or ref
    return 2
// n: ref/i32; last: Option<i32>. note(n, last, 1) takes the second: n fixes s = ref in both, so both borrow last.
// note(1, last, n) is an Error: only the literal 1 is common, so last would be copied in the first and borrowed in the second.
```

If these constructors also took a second parameter, `witness: Tag<T>` before `code` and `witness: Tag<ref/T>` before `name`, `Item.init(n, w@move, "a")` with `n: i32` and `w: Tag<ref/i32>` would need no explicit Type arguments: `n` binds `T = i32` in both, and `w` disagrees with it in the one with `code`, which is inapplicable.

## 7.5. Function constraints

The indented body of a function, constructor, destructor or accessor begins with a **leading region**: the longest leading sequence of unparenthesized Constraint Clauses ([§8.2](08-generics-constraints-and-contracts.md#82-constraints-and-requirement-expressions); each with its indented Callable effect list, [§8.11.4](08-generics-constraints-and-contracts.md#8114-callable-effect-bounds)), Origin clauses ([§15.3.3](15-ownership-and-lifetime-analysis.md#1533-declaration-attached-relations)) and, in an original virtual function only, effect items ([§8.11.1](08-generics-constraints-and-contracts.md#8111-declarations)), in any order. Blank lines and comments do not end it; a parenthesized test such as `(value is Dog)` is an executable item and ends it; items inside compile-time directives count by their own kinds, in every arm ([§19.4](19-compile-time-directives.md#194-excluded-syntax)). A later Constraint Clause whose subject is rooted in a generic parameter is a misplaced-Constraint error, and any other later one is an executable item; an Origin clause or an effect item elsewhere is an error. An accessor's leading region may hold only Origin clauses; a destructor body has no leading region items.

Each subject is rooted in a generic parameter of the function or of the declaring Type. A subject is rooted in a generic parameter when it names that parameter or is an associated projection ([§8.5](08-generics-constraints-and-contracts.md#85-associated-types)) whose projection chain's base names it: `U.(C).X` and `U.(C).X.(D).Y` are rooted in `U`, while `Box<U>.(C).X` and `(U, i32).(C).X` are rooted in no parameter, since a projection of a constructed Type is that Type's conformance binding ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) and a premise on it would re-spell a premise on the binding. The signature, including the result Type, may rely on the leading Constraints; identity premises follow [§8.2](08-generics-constraints-and-contracts.md#82-constraints-and-requirement-expressions). Function requirements have their own indented region ([§8.4.2](08-generics-constraints-and-contracts.md#842-function-requirements)).

Every generic argument at a call must satisfy the clauses, and the body may rely on them. Constraints are not part of the Signature: declarations that differ only in Constraints conflict.

A member function or constructor whose clauses constrain a generic parameter of its declaring Type is a **conditional member**. Its premise is those clauses and any enclosing `when` condition, with the receiver's or qualifier's Type arguments substituted, and it decides applicability as in [§8.8.2](08-generics-constraints-and-contracts.md#882-verification-and-use): a Refuted premise makes the member inapplicable without changing lookup, a premise error of its identity atoms ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) is reported at the member, and a generic caller must prove the premise. A conditional member needs no target Contract and grants no conformance.

```kimi
func pick<T>(a: ref/T, b: ref/T) -> ref{a}/T
    b outlives a
    T is Copy                         // Still in the leading region.
    return a

struct Box<E>
    public var item: E
    public init(item: E) => self.item = item@move
    public func same(self, other: ref/Self) -> bool
        E is Equatable
        return self.item == other.item

let yes = Box<i32>.init(1).same(Box<i32>.init(1))  // Valid: i32 is Equatable.
// For a non-Equatable Point, same is inapplicable on Box<Point>.
```

## 7.6. Unsafe functions

An **unsafe function**, declared `unsafe func`, has a safety contract: memory-safety conditions that its caller must satisfy and its Types cannot express, documented with the `safety` item ([§2.3](02-source-and-lexical-structure.md#23-documentation-comments)). Calling it requires an Unsafe Block ([§14.3](14-control-flow.md#143-do-and-unsafe)); violating the contract is undefined behavior. `unsafe func` does not make its own body an unsafe context. The implementation of an unsafe requirement ([§8.6.3](08-generics-constraints-and-contracts.md#863-implementation-matching)) relies on the requirement's safety contract alone.

`unsafe` is not part of the Signature; overload resolution ignores it and the caller's unsafe context, and the requirement is checked after selection. An unsafe function supports direct calls only: taking it as a value, passing it or converting it is an error. Unsafe Function Types are deferred ([§D](appendices/D-deferred-features.md#appendix-d-deferred-features)).

```kimi
/// - safety: pointer refers to a live, initialized, readable i32 for the call.
unsafe func read(pointer: raw/i32) -> i32
    unsafe => return *pointer

unsafe func invalidRead(pointer: raw/i32) -> i32
    return *pointer      // Error: the body is not an unsafe context.

let reader = read        // Error: an unsafe function is not a value.
```

## 7.7. Function expressions

### 7.7.1. Syntax and inference

An anonymous function is `func`, an optional Capture List, an optional Origin header ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), parameters, an optional result annotation and a body (grammar: [§F.9](appendices/F-syntax-summary.md#f9-expressions)). There is no bare `(x) => x` form, and there are no labels, `as` clauses, defaults, `!` boundaries or generic anonymous functions. It has a task slot exactly when its header writes one ([§24.2.1](24-suspension-and-asynchronous-tasks.md#2421-form)). Every parameter needs an argument, and calls are positional.

An omitted parameter Type needs a fixed expected call signature ([§10.5.2](10-overload-resolution-and-inference.md#1052-call-signatures)), which supplies the Types aligned after any task slot; where there is one, an Origin that a written input omits ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)) is the one at the same position of the expected signature, once that signature's slots are solved ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). Parameter Types are never inferred from the body or later uses. An omitted result Type comes from that expectation, as the expected Type of what the body gives, or, once the parameters are fixed, from the body. Either way the Origins and Loans of the result are those that the body gives ([§15.8.2](15-ownership-and-lifetime-analysis.md#1582-closure-dependencies)); whether they fit the expected result is judged where the two signatures are compared ([§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility)). A written result Type is the function's own contract, which the body proves. A body's result is never evidence for the Type slots, pair parameters or length slots of the call whose argument the function is: the function is checked against the expected Type ([§10.5.1](10-overload-resolution-and-inference.md#1051-argument-kinds)), and its completed Closure Type fills no slot of that call but the one bound to it ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). Its fit still bounds that call's Origins ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference), [§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). A `try` failure supplies no result Type candidate ([§17.3](17-failure-handling.md#173-try-propagation)); success values are never wrapped.

Creation evaluates only the captures. A call runs the body under its own Function Boundary, with no outer transfer targets and no inherited Unsafe permission.

```kimi
let twice = func (value: i32) => value * 2              // Result: i32.
let positive: (i32) -> bool = func (value) => value > 0
let invalid = func (value) => value * 2                 // Error: no fixed input signature.
let renamed = func (x as y: i32) => y * 2               // Error: an anonymous parameter has no `as` clause.

func pick(p: ref/i32)
    let same: (ref{p}/i32) -> ref{p}/i32 = func [] (x: ref/i32) -> ref{p}/i32 => x   // Valid: x's Origin is p.
    let other = func [] (x: ref/i32) -> ref{p}/i32 => x   // Error: x's Origin is new for each call.
```

### 7.7.2. Captures

| List or entry | Creation effect |
| --- | --- |
| No list | Copies each outer runtime binding the body uses; each must be Copy |
| `[]` | No runtime captures |
| `[x, y]` | Exactly the listed bindings |
| `x` / `var x` | Initializes the environment binding `x` as `let x = x` / `var x = x` would |
| `x@op` / `var x@op` | As `let x = x@op` / `var x = x@op` would; `op` is `move`, `ref` or `uniq` |

Captures resolve by Binding Identity. Without a list, no Move, Borrow, Reborrow ([§3.5](03-types-and-values.md#35-copy-and-move)) or partial capture is inferred, so a Non-Copy root is rejected even when only a Copy Field is read; an existing `ref/T` is Copied with its dependencies, and Copy that depends on generic parameters needs declared evidence.

An explicit entry names one binding and acquires it at creation exactly as its initialization would ([§3.5](03-types-and-values.md#35-copy-and-move), [§13.5](13-operators-and-assignment.md#135-explicit-operations), [§8.14](08-generics-constraints-and-contracts.md#814-generic-access-effects)): a bare entry Reborrows a binding holding `uniq/T` or `objuniq/T`, its child's Origin being the meet of the Origins that contain it ([§15.6.3](15-ownership-and-lifetime-analysis.md#1563-reborrowing-and-region-splitting)), and rejects other Non-Copy bindings, and `x@ref` or `x@uniq` borrows the outer slot, on which the Closure then depends ([§15.8](15-ownership-and-lifetime-analysis.md#158-captured-and-erased-dependencies)).

Only outer runtime locals and parameters are captured. Type names, Containers, static storage (static Fields and Properties, whose direct use is a static access, [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)) and named functions, including local named functions, are not captures. Top-level locals are ordinary locals and are captured like any other. Contextual `self` and a setter's `value` are never captured implicitly; explicit captures of them obey the receiver and accessor rules. In a constructor or `drop`, no entry captures `self` ([§6.3.4](06-declarations-and-containers.md#634-the-construction-receiver), [§16.3.1](16-scope-exit-and-destruction.md#1631-destruction-receiver)). The contextual `storage` binding cannot be captured by name. A static Property's `storage` is static storage, so a Closure in its accessor uses it as a static access; an instance Property's `storage` is never captured.

```kimi
group Totals
    public var count: i32 = 0
        get()
            let read = func () -> i32 => storage   // Valid: a static Property's storage is a static access.
            return read()
```

Explicit entries execute left to right, unused ones included; duplicates and names of parameters are errors. Inferred captures execute once each, in order of first occurrence in selected source.

A capture without `var` is a `let`-like environment binding, whatever its source's mutability; a value capture is a snapshot, and `var` changes only the binding's mutability: with or without it, the binding has the Type of the value that it acquires, its Origins included, and, unlike a `var` local ([§15.4.4](15-ownership-and-lifetime-analysis.md#1544-locals-and-independent-type-expressions)), no region of its own is inferred for it. In a call, each environment binding acts as a local of the call with its capture's `let`/`var` mutability: a Shared call only reads it, an Exclusive call may also assign a `var` binding and use the environment, captured `uniq` referents included, with exclusive access ([§7.7.3](#773-call-receiver)), and only a Consuming call may move a capture out. A consumed `let` capture cannot be reinitialized. Environment bindings are not parameters, so the owned-Type parameter restriction of [§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition) does not apply to them. No environment may borrow its own owned capture through another capture.

**Nested Closures** acquire through every enclosing environment: a binding used only by the inner Closure must also be captured by the outer one, and each omitted list requires Copy on its own. Moving an outer environment value into an inner Closure makes the outer call Consuming. An inner `[x@uniq]` borrows the outer environment binding `x`: an error when it is `let`, otherwise judged by the outer call's permission ([§7.7.3](#773-call-receiver)).

```kimi
let number: i32 = 10
let copied = func () => number              // Copy capture.
let text = makeText()                       // string: Non-Copy.
// let bad = func () => text                // Error: an explicit list is required.
let holder = func [text@move] () => ()      // The transfer happens even if unused.

var value: i32 = 1
let r = value@uniq
var bump = func [r] () => r@follow += 1     // [r] Reborrows r as uniq/i32.
bump()                                      // An Exclusive call.
```

### 7.7.3. Call receiver

Each concrete Closure has one minimum **Call Receiver Requirement**, from all resolved operations of its body in selected source:

| Requirement | Receiver | Body access |
| --- | --- | --- |
| Shared | `ref/Self` | Only reads the environment and what it reaches |
| Exclusive | `uniq/Self` | Mutates the environment, or uses it or what it reaches with exclusive access |
| Consuming | `owner/Self` | Moves values out of the environment |

A Move on any possible path requires Consuming. Where a conditional acquisition plan ([§8.14](08-generics-constraints-and-contracts.md#814-generic-access-effects)) gives admitted cases different effects, each case has its own requirement, and every use is checked in every case ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)); for example, a bare acquisition of a captured value whose Type is a pair layer makes the call Exclusive exactly in the cases where it Reborrows.

The requirement comes from the operations, never from the receiver they would run under: deciding it, a path from an environment binding has no receiver layer. Exclusive access includes an exclusive Borrow or Reborrow, a `uniq/Self` receiver and a `match` or `for` Subject in Exclusive mode, which a Subject reached from an environment binding takes from that binding's own layers ([§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects)), also when the arms or the loop body only read and whatever the iteration entry does. What the environment reaches ends at a raw layer: an access through a raw pointer, by the body or by a call's operation contract ([§5.2](05-raw-pointers-and-unsafe-memory.md#52-raw-places)), is no use of the environment. Whether it is defined is decided by [§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions) alone: in a Shared call the environment lies past `ref/Self`, so the address of a binding taken there is read-only (condition 3), while a pointer read from a binding keeps its authority.

A direct call acquires the receiver like a method receiver ([§7.3.3](#733-method-calls)). An owned Closure Place is borrowed shared for a Shared call and exclusively for an Exclusive call when its lending point is exclusively writable ([§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition)); `uniq/F` and `ref/F` values are Reborrowed, and `ref/F` cannot supply an Exclusive call. A Consuming call Copies a Copy Closure and otherwise needs `c@move()`.

The call signature keeps task-slot presence, receiver, parameter and result Types, Origins and result Loan dependencies; a call through a signature with a task slot is a task call ([§24.3](24-suspension-and-asynchronous-tasks.md#243-task-calls)). Receiver protection starts before later arguments are evaluated ([§15.6.7](15-ownership-and-lifetime-analysis.md#1567-call-reservations)), also in indirect and Callable calls. Generic calls follow the declared Callable receiver ([§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)).

```kimi
let count: i32 = 0
var next = func [var count] () -> i32
    count += 1
    return count
let first = next()        // 1: an Exclusive call; the outer count stays 0.

let item = makeResource() // Non-Copy.
let take = func [item@move] () => item@move
let taken = take@move()   // Consuming: transfers item out.
// take()                 // Error: take was consumed.
```

```kimi
var cell: i32 = 0
let p = cell@raw
let peek = func [p] () -> i32
    unsafe => return *p              // Shared: a read through a pointer read from the environment.
let poke = func [p] ()
    unsafe => *p = 1                 // Shared: an access through a raw pointer leaves the requirement unchanged.
let fresh = Raw.allocate<i32>(1)
let fill = func [fresh] ()
    unsafe => Raw.initialize(fresh, 1)   // Shared: so does an access the operation contract performs.
var values: Array<i32> = [1, 2]
let all = values@uniq
let total = func [all] () -> i32
    var sum: i32 = 0
    for v in all => sum += v         // Exclusive: an Exclusive-mode Subject, although the body only reads.
    return sum
let first = peek()
poke()                              // Valid: cell is writable, and p keeps that authority in a Shared call (§5.2.1 condition 3); no Loan of cell is live.
fill()                              // Valid: fresh points to Raw.allocate storage, which is writable and holds no value yet.
// let sum = total()                // Error: an Exclusive call of a let Closure.
```

### 7.7.4. Function references and erasure

A function reference is resolved under [§10.5](10-overload-resolution-and-inference.md#105-inference-boundaries) and has its Function Item Type, including bound generic arguments and Origin contract; different declarations have distinct Types. `drop` cannot be taken as a value. Requirement references, including built-in witnesses ([§13.3.3](13-operators-and-assignment.md#1333-arithmetic-contracts)), follow the same rules. A safe compiler-implemented function is referenced the same way, and a requirement value keeps its selected implementation.

At a position whose fixed expected Type ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)) is a common Function Type, a Function Item or concrete Closure is erased implicitly exactly when:

- its signature fits, with the same task-slot presence ([§24.2.4](24-suspension-and-asynchronous-tasks.md#2424-compatibility)), its minimum receiver is Shared, and its result contract does not depend on its receiver;
- its **environment** is Owned;
- all public Origin and Loan contracts hold, and ordinary acquisition of the source is legal.

The **environment** of a Closure is its captures; a Function Item has none. It is Owned when each capture is a Function Item, a common Function value (its environment was Owned at its own erasure), a concrete Closure whose environment is Owned, or a value of another Type whose complete Type is Owned ([§15.2.3](15-ownership-and-lifetime-analysis.md#1523-static-and-owned)). Nothing else is part of it: no generic argument of the callable or of a declaration around it ([§6.1.3](06-declarations-and-containers.md#613-inherited-environments-and-declaration-references)), used or not, and no Origin that only the body or its own call signature names. A callable that is itself a capture brings none of the Origins that its call signature names; a callable inside a value of another Type, such as a Tuple, an Option, a struct or an `rc`, does, since there the complete Type of the capture must be Owned. So with a `ref{a}/i32` for `T`, `func f<T>(v: T) => ()` may become a `(ref{a}/i32) -> ()`, and `func size<T>() -> i32` a `() -> i32`.

**Calls after an Origin has ended.** A function value may be called after a fixed Origin of its body has ended: a Function Item or a concrete Closure when no capture names the Origin and its signature names it at contravariant positions alone or not at all ([§15.2.3](15-ownership-and-lifetime-analysis.md#1523-static-and-owned), [§15.8.2](15-ownership-and-lifetime-analysis.md#1582-closure-dependencies)), and an erased function also when its Function Type names it, for a conversion can drop it and a function that captures the value can hide it. The body reads each fixed Origin as if it contained the whole call. Every relation it was checked with still holds, and the environment holds no borrow of such an Origin. Storage borrowed with that Origin may be gone: unsafe code that reaches it through a capture answers for every call ([§5.2.1](05-raw-pointers-and-unsafe-memory.md#521-access-conditions)).

Erasure is never chained with another implicit adaptation: a borrowed Closure is not erased ([§3.2.1](03-types-and-values.md#321-callable-value-types)), an erased value is not then borrowed, and nothing inside an existing structure is erased. Explicit acquisition may precede erasure ([§10.2](10-overload-resolution-and-inference.md#102-common-adaptation)). The common-Type search of [§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type) never erases. A qualified Case construction erases its payload like the leading-dot form ([§6.5.2](06-declarations-and-containers.md#652-case-references)).

Erasure is an owning conversion, distinct from a Copy or Move of the source; it acquires the source ordinarily ([§3.5](03-types-and-values.md#35-copy-and-move)) and never repeats captures. The erased value is Non-Copy. Its layout, allocation count and inlining are implementation-defined; an omitted allocation preserves values, Moves, Loans and cleanup ([§15](15-ownership-and-lifetime-analysis.md#15-ownership-and-lifetime-analysis)) and cannot fail. If erasure allocates and the allocation fails, the program Aborts, with no Move rollback (location: [§22.5.1](22-core-execution-and-foreign-functions.md#2251-abort-location)). Passing a concrete Closure where a `Callable` is expected is not erasure.

```kimi
func inc(value: i32) -> i32 => value + 1
func twice(action: ref/((i32) -> i32), value: i32) -> i32 => action(action(value))

let text = "hello"
let closure = func [text@move] () => ()
let erased: () -> () = closure@move                    // Transfer, then erasure; closure is Moved.
// let view: ref/(() -> ()) = func () => ()             // Error: erasure cannot then borrow.

var handler: (i32) -> i32 = inc                        // Erased: Non-Copy.
handler = inc                                          // Erased again; the old value is destroyed.
let next = handler@move
// let mixed = if ready => next@move else => inc       // Error: no common Function Type.
// let result = twice(inc, 1)                          // Error: erasure and a borrow are two operations.

struct H {origin q}
    public let r: ref{q}/i32
    public init(r: ref{q}/i32) => self.r = r
    public func count(self: ref/Self) -> () -> i32 => func [] () => 0      // Valid: nothing is captured, and q is no part of the environment.
    public func value(self: ref/Self) -> () -> i32
        let r = self.r
        return func [r] () => r@follow                                     // Error: the capture r is a borrow with the Origin q, which is not proven static.

contract Reads
    func read(self: ref/Self) -> i32

func later<T>(x: T) -> () -> i32
    T is Reads
    return func [x@move] () => x.read()                                    // Error: the capture has the Type T, which is not proven Owned.

func reversed<T>(order: (ref/T, ref/T) -> i32) -> (ref/T, ref/T) -> i32
    return func [order@move] (a: ref/T, b: ref/T) -> i32 => order(b, a)    // Valid: the capture is a common Function value.
```
