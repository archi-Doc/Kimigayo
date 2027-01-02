# 10. Overload resolution and inference

[Specification index](../SPEC.md)

This chapter selects the declaration that a call, function reference or construction uses and infers its own Type, Semantics, length and Origin arguments. Container qualifiers are resolved first ([§9.7.1](09-names-signatures-and-access.md#971-bound-container-paths)); omitted outer Container Type arguments are never inferred, and a later failure never reopens qualifier lookup. Argument adaptation, expected-result compatibility and acquisition legality are separate judgments ([§3.8](03-types-and-values.md#38-type-relations-and-operations)). Associated-Type inference ([§8.5.5](08-generics-constraints-and-contracts.md#855-inference)) does not change the rules of this chapter.

## 10.1. Candidate applicability

Resolution first checks that the committed function group satisfies the parameter acquisition shape ([§7.4](07-functions-and-callable-values.md#74-parameter-acquisition-shape)). Each declaration is then checked:

1. Check the count and kinds of the explicit Type arguments.
2. Match arguments to parameters and record the defaults used ([§10.1.1](#1011-argument-matching)).
3. Infer Type arguments from the receiver and the arguments, including call-signature matching ([§10.8](#108-generic-argument-inference)).
4. Let an independently known expected result Type fill the remaining Type arguments, without changing fixed ones.
5. After substitution, check the argument adaptations ([§10.2](#102-common-adaptation)), including the Copy proof a bare Place's by-value acquisition needs ([§3.5](03-types-and-values.md#35-copy-and-move)), the Constraints and any conditional-member premises ([§7.5](07-functions-and-callable-values.md#75-function-constraints), [§8.8](08-generics-constraints-and-contracts.md#88-conditional-conformance)).
6. With an expected result, reject a candidate whose result the use position cannot admit ([§10.3](#103-expected-results)).

Arguments are checked by their kind ([§10.5.1](#1051-argument-kinds)): an independently typable argument is typed once for every candidate, and an argument checked against the expected Type is checked at each remaining candidate's expected Type, as that section states.

**Selection reads no Origin.** Until a candidate is selected, Types that differ only in Origins that no signature in them quantifies ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)) count as one Type, in premises and declarations as in arguments. An identity `X is U` of two Types that so count as one therefore holds, and `X is not U` is Refuted, whatever their Origins are; the selected candidate owes the identity at the Origins of the use. Likewise a conformance to `C<A>` whose own condition holds by this rule is one to `C<B>` where `A` and `B` so count as one, and refutes `X is not C<B>`. A condition on an Origin itself (`Owned`) is left open. Premises, conformances and candidates that only so count as one stay several. No Origin relation is asked: a path head's and a signature comparison's ([§10.7](#107-callable-signature-compatibility)) are taken to hold. An Origin counts as `static` only where the declaration of a struct or enum leaves a use no other: in its bases, fields and payloads, projections in them resolved, and in a slot or a Type argument that it requires to be so (`outlives static`, `Owned`); never because the use writes `static`. What this leaves open is Unknown; so is, as an exception to the above, a condition that the premises in scope state of one Type and deny of another that counts as the same, which is no contradictory evidence ([§8.3.2](08-generics-constraints-and-contracts.md#832-proof-rules)). The rule governs steps 3 to 6, except the Copy proof of a bare Place, one for every candidate ([§7.4](07-functions-and-callable-values.md#74-parameter-acquisition-shape)), and likewise the selection of a nested call, of a function reference and of an arithmetic or index conformance, and the conditions of an erasure. A premise about an abstract Type in scope, such as `T is Owned`, keeps its force: it holds for every argument alike.

**Unknown applicability.** A Constraint, a premise or a condition of an erasure ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)) that is Unknown at step 5 leaves the candidate's applicability unproven. Unproven candidates are compared as though applicable. If one candidate is strictly best ([§10.4](#104-best-candidate)), it is selected; each of its conditions, each relation taken to hold and each fit of an argument or a result that rests on Types counted as one is then an obligation at the Origins of the use, in each admitted Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)), and an error unless Proven under Finality ([§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof)). If no candidate is strictly best, the call is ambiguous (error). Selection is never deferred or retried, and an unproven candidate is never dropped so that another wins.

No applicable candidate is an error. Checking a candidate performs no Copy, Move, borrow or default evaluation. A declaration error stays an error even when another candidate succeeds. The acquisition mode of a bare Place argument never depends on which candidates remain ([§7.4](07-functions-and-callable-values.md#74-parameter-acquisition-shape)). Callable effect bounds neither filter nor rank candidates; the selected call or function reference discharges them ([§8.11.4](08-generics-constraints-and-contracts.md#8114-callable-effect-bounds)), and a failure never reselects.

```kimi
func keep<T is Owned, U>(value: T, other: U) -> () => ()
func keep<T>(value: T, other: T, tag: i32 = 0) -> () => ()
func store(view: ref/i32)
    keep(view, view)     // The first is strictly best (fewer defaults); Error: T is Owned is not proven.
    keep(view, view, 1)  // The second: the only candidate with three parameters.

func put<T is not Owned, U>(value: T, other: U) -> () => ()
func put<T>(value: T, other: T, tag: i32 = 0) -> () => ()
func lend(view: ref{static}/i32)
    put(5@i32, 6@i32)    // The second: i32 holds no Origin, so T is not Owned is Refuted.
    put(view, view)      // The first, as for every ref/i32; Error: T is not Owned is Refuted at static.

func differ<T is not U, U>(first: T, second: U) -> i32
    return 0
func differ<T>(first: T, second: T) -> i32 => 1
func ask(p: ref/i32, q: ref/i32) -> i32 => differ(p, q)   // The second: both are ref/i32, so T is not U is Refuted, whatever p and q are.
```

```kimi
contract Eats<A>
    func eat(self: ref/Self, a: A) -> i32

func pick<s2/U> {origin q} (a: s2{q}/U, b: ref{q}/i32) -> ref{q}/i32
    s2 is owner or ref
    U is Eats<ref{q}/i32>
    return $abort("no")

func everyCase<s/T> {origin o} (p: ref{static}/i32, x: s{o}/T) -> i32
    s is owner or ref
    T is Eats<ref{o}/i32>
    let t = pick<s/T>(x@move, p)      // Error: where s is owner, q is static, and T is Eats<ref{static}/i32> is not proven.
    let w: ref{o}/i32 = t
    return 0

func pickNot<s2/U> {origin q} (a: s2{q}/U, b: ref{q}/i32) -> ref{q}/i32
    s2 is owner or ref
    U is not Eats<ref{q}/i32>
    return $abort("no")

func conjunction<s/T> {origin o} (p: ref{static}/i32, x: s{o}/T) -> i32
    s is owner or ref
    T is Eats<ref{o}/i32>
    let t = pickNot<s/T>(x@move, p)   // Error: whatever q is, T is Eats<ref{q}/i32> by structure, so U is not Eats<ref{q}/i32> is Refuted and no candidate applies.
    return 0
```

### 10.1.1. Argument matching

- A call writes the task argument first exactly when its callee has a task slot ([§24.2.2](24-suspension-and-asynchronous-tasks.md#2422-passing)); otherwise it is an error. The task argument binds no parameter.
- Positional arguments precede named arguments and bind parameters in declaration order, only before the `!` boundary of a direct call ([§7.2.1](07-functions-and-callable-values.md#721-argument-name-boundary)). Positional matching never skips a name-required parameter, a parameter with a default or one supplied later by name, and never searches by Type. A method call ([§7.3.3](07-functions-and-callable-values.md#733-method-calls)) first removes its receiver position.
- Named arguments use external names, may be reordered and bind a parameter at most once. Unknown labels and excess positional arguments are errors.
- An unbound parameter takes its default, or the call is an error. Defaults supply no inference evidence.
- Explicit arguments are evaluated in source order, then the defaults in parameter order ([§7.2.3](07-functions-and-callable-values.md#723-default-evaluation)). A function-value call passes all arguments positionally.

```kimi
func scale(value: i32 ! by as factor: i32) -> i32 => value * factor
scale(by: 4, value: 3) // by is evaluated before value.

func configure(! mode: i32 = 0, count: i32 = 1) => ()
configure(count: 3)    // mode takes its default.
configure(3)           // Error: mode requires its name; matching does not skip to count.
```

## 10.2. Common adaptation

Common adaptation fits a value to a fixed expected Type: at arguments, annotated initializers, assignment sources, by-value results, aggregate elements, enum payloads, defaults and the sources of a fixed Target Result Type ([§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type)). The expected Type is never derived backward from a borrow or a value read, except that an owner value (neither a Place nor a borrow value, [§3.4.1](03-types-and-values.md#341-access-paths-and-value-kinds)) at an expected `ref/U` whose `U` has no borrow value's outer Semantics ([§10.2.2](#1022-inference-and-adaptation-classes) item 2) is checked against `U` ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)): it is the temporary that the second row borrows. Positions without one use bare acquisition ([§3.5](03-types-and-values.md#35-copy-and-move)).

`U` is the complete expected Type. The shared-reference and value-read rows may follow several layers, including qualifying pair layers ([§3.4.3](03-types-and-values.md#343-reference-path-selection), [§13.5.5](13-operators-and-assignment.md#1355-follow)).

| Input | Expected | Operation |
| --- | --- | --- |
| Readable Place storing `U`, except a reference or handle slot | `ref/U` | New shared borrow |
| Owner `U` temporary, whatever expression forms it | `ref/U` | Materialize once at the position and shared-borrow |
| Safe value-reference layers ending in `U` | `ref/U` | One shared reference to `U` |
| `uniq/U` | `uniq/U` | Exclusive Reborrow |
| Readable `obj/U`, `rc/U` or `arc/U`, whatever expression forms it | `objref/U` | Shared object borrow; no count change; a temporary is materialized once at the position |
| `objuniq/U` | `objuniq/U` or `objref/U` | Object Reborrow |
| Safe value-reference layers ending in a read Type `U` | `U` | Value read ([§3.5.3](03-types-and-values.md#353-value-read)) |
| Function Item or concrete Closure | Common Function Type `U` | Erasure ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)) |
| Any other value or Place | Its complete Type | Bare acquisition or transfer ([§3.5](03-types-and-values.md#35-copy-and-move)) |

A **reference or handle slot** is a Place whose Type is a reference (`ref`, `uniq`, `objref`, `objuniq`) or an owning object handle (`obj`, `rc`, `arc`). The first row never borrows it implicitly; write `handle@ref`. The other rows still adapt its referent or object, for example `obj/U` to `objref/U`. Other named Types, including `Weak<S>`, take the first row.

Explicit acquisition runs before implicit adaptation. `@move` transfers the value and responsibility and marks a source Place Moved; no later adaptation replaces or undoes that transfer. A transferred exclusive reference that directly fits the expected Type is passed unchanged, without Reborrow. Otherwise, select one row using the acquired value's complete Type and category; for a bare input, use its original Type and category. At most one implicit adaptation runs: a stored `uniq/U` at `ref/U` takes the shared-reference row directly. Explicit acquisition does not count as an implicit adaptation. The ordinary temporary lifetime, Loan and erasure rules apply, and Origin relations are judged after selection ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)).

**One shared reference through layers.** With a `ref` layer, the innermost `ref` is Copied, each `uniq` layer below it is shared-Reborrowed, and the Origin is the meet of those layers' Origins; outer layers add no dependency. Without one, the result is a shared Reborrow through every layer. Every layer is checked for initialization, capability and Loans. The shared-reference and Reborrow rows add no dependency on a temporary slot holding the reference.

**No other implicit operation.** There is no implicit object payload follow, `rc`/`arc` duplication, exclusive borrow of a temporary, object upcast, numeric or user conversion. A bare Non-Copy or Copy-unproven Place is never acquired by value, except that bare acquisition Reborrows a stored exclusive reference; a candidate that needs that Copy is inapplicable. A new exclusive borrow of an owned Place needs `@uniq` or `@objuniq`, except for a Receiver Expression ([§7.3](07-functions-and-callable-values.md#73-receivers)), the Place of `@exchange` and `@swap` ([§15.7](15-ownership-and-lifetime-analysis.md#157-whole-value-updates)) and the operand of a checked cast to `objuniq` ([§13.6.5](13-operators-and-assignment.md#1365-checked-casts-and-target-completion)), so a bare owned Place, or one reached through an exclusive reference ([§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition)), never fits a `uniq` or `objuniq` parameter. An annotation never adds lifetime or capability.

**Temporaries.** At a `ref/U` whose `U` has no borrow value's outer Semantics ([§10.2.2](#1022-inference-and-adaptation-classes) item 2) and at `objref/U`, every owner value, whatever its form (a literal of any kind, a fill, a position, a range, a call returning a value, or a selection, `do` or `loop` that [§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type) step 3 makes one value), is one owner temporary at its position, materialized once and borrowed once: at `ref/U` it has the Type `U` and the second row shared-borrows it; at `objref/U`, where no single handle Type is expected, it keeps its own handle Type and the fifth row borrows its object. At `uniq/U` no temporary is borrowed, as above. An owner temporary is evaluated once into a Temporary Place with the lifetime of its position ([§3.6](03-types-and-values.md#36-temporaries)): an argument's lasts through the call, and a local keeps the one of its initializer, so `view` is valid after `let view: ref/Node = makeNode()`.

```kimi
func validate(node: ref/Node) -> () => ()
func normalize(node: uniq/Node) -> () => ()

func work(node: uniq/Node)
    validate(node)              // Shared Reborrow.
    normalize(node)             // Exclusive Reborrow.
    let transferred: uniq/Node = node@move // Transfers the reference; no Reborrow.

var node = Node.init()
validate(node)                  // Shared borrow of the owned value.
normalize(node@uniq)
// normalize(node)              // Error: no implicit exclusive borrow.
validate(node@move)             // Transfer, then borrow the temporary; node is Moved.
validate(if ready => makeNode() else => Node.init()) // One Node temporary at the argument, borrowed once.
```

### 10.2.1. Literals

Literals at an argument's positions fit a candidate's Type under the fitting rules of [§12.3](12-expressions.md#123-literal-typing); position and range forms keep their own rules. Narrower widths are not preferred.

Literal defaults (`i32`, `f64`, and `isize` in length contexts; [§12.3](12-expressions.md#123-literal-typing)) apply only to a literal that no expected Type reaches ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)), and in a call only after Best Candidate selection, only to the selected candidate. During applicability and comparison, a slot that neither evidence nor a split range binds, reached only by arguments checked against the expected Type ([§10.5.1](#1051-argument-kinds)) such as literals, stays unbound ([§10.8](#108-generic-argument-inference), Unbound slots), so step 2 of [§10.4](#104-best-candidate) makes the pair incomparable. A default never breaks an ambiguity of the call whose argument it types. The Type that it gives another source or operand ([§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type) step 3) is an expected Type like any other: `over(1) + 1` is resolved at `i32`. A literal argument, or a literal part of one, is checked during applicability as far as the structure of the Type at its position decides without its unbound slots ([§10.8](#108-generic-argument-inference), Unbound slots), and a candidate at which it fails is inapplicable ([§10.5.1](#1051-argument-kinds)): `5` fits neither `(T) -> i32` nor `Array<T>`, whatever T is. Inside a pair layer, the Type a literal meets is the layer's target for a literal at the layer ([§10.8](#108-generic-argument-inference), Semantics), or the Type at its position for a part of a Tuple, array, fill or Dictionary literal. After selection, the arguments that reach a still-unbound slot bind it as [§10.5.1](#1051-argument-kinds) states; the selected candidate's checks that needed the slot (fits, Constraints) then use the Type bound there. A slot still unbound after that is an error.

An expression without an expected Type uses the defaults directly. `null`, empty collections and untyped functions have no fallback Type.

```kimi
func choose(value: i32) -> () => ()
func choose(value: i64) -> () => ()
choose(1)        // Error: ambiguous; both integer Types fit.
choose(1@i64)    // choose(i64).

func f(value: i32) -> () => ()
func f<T>(value: T) -> () => ()
f(1)             // Error: ambiguous; T is unbound while candidates are compared.
f(1@i32)         // f(i32): T = i32 is evidence, and step 3 prefers the non-generic function.

func g<T>(value: T) -> () => ()
g(1)             // The only candidate; T defaults to i32 after selection.

func identity<T>(value: T) -> T => value@move
let wide: [2 of i64] = [2 of identity(1)] // The expected i64 reaches 1 through T: no default.
let narrow = [2 of identity(1)]           // No expected Type reaches 1: the default; [2 of i32].
g(identity(1))                            // After selection identity(1) is resolved alone: identity<i32>, T = i32.
```

### 10.2.2. Inference and adaptation classes

Inferring a Type performs no Copy, Move or borrow.

1. Explicit Type arguments bind first; the rest are inferred together from the original complete Types of the receiver and the arguments, never by traversal order. A bare `T` binds the argument's Type, except that a parameter of a read Type ([§3.5.3](03-types-and-values.md#353-value-read)) binds the terminal referent of reference layers, and the argument is value-read. A declared `ref/T` or `uniq/T` binds `T` to an owned argument's Type or to the referent of a borrow's outermost layer; a declared `objref/T` or `objuniq/T` binds it to the View Target of an object handle or an object borrow ([§3.3.1](03-types-and-values.md#331-object-views-and-identity)). A pair layer ([§13.5.5](13-operators-and-assignment.md#1355-follow)) is not a borrow: for an element Type `s/U`, `inspect(c[i])` binds `T = s/U` and borrows the slot, while `inspect(c[i]@follow)` binds `U`.
2. An independently known expected result fills still-unbound parts by Type matching; it never inverts a borrow or value read and never changes an established Type. At an expected `ref/U`, a returned value (a result whose declared outer Semantics is neither a borrow value's, [§3.4.1](03-types-and-values.md#341-access-paths-and-value-kinds), nor a Semantics parameter, such as a bare `T` that evidence leaves unbound) is matched against `U`, the Type of the temporary that [§10.2](#102-common-adaptation) borrows, where `U` has no borrow value's outer Semantics (a pair `s/X` has one exactly when the admitted set of `s` lies within `borrow`, decided once from that set, [§8.3.4](08-generics-constraints-and-contracts.md#834-semantics-admitted-set)): only there is such a temporary. Otherwise it is matched against `ref/U` by structure, as a returned `ref/T` or `s/T` is at every `ref/U` (a bare `T` binds `T = ref/U`; a `ref/T` or `s/T` binds `T = U`, and `s = ref`); neither is an inversion.
3. Each argument's acquisition and adaptation are planned under [§3.5](03-types-and-values.md#35-copy-and-move) and [§10.2](#102-common-adaptation). A directly fitting exclusive reference is Reborrowed when bare and transferred under `@move`.

```kimi
// n: ref/i32; r: uniq/Node; identity<T>(value: T) -> T; double<T> with T is PrimitiveInteger.
let a = identity(n)        // T = ref/i32.
let b = identity<i32>(n)   // Value read at the fixed i32.
let c = identity(r)        // T = uniq/Node; an exclusive Reborrow, like let saved = r.
let e = double(n)          // T = i32; n is value-read.
```

```kimi
// g<T>(a: ref/i32, b: ref/i32) -> T: its result is a returned value (item 2).
let h: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = func (a, b) => g(a, b) // Error: T = i32; the body returns a borrow of g's temporary.
```

Adaptations are ranked by class, best first, with no preference within a class:

| Class | Meaning |
| --- | --- |
| Exact | No adaptation operation, including no borrow or Reborrow |
| Expected-Type fitting | Fitting an argument checked against the expected Type ([§10.5.1](#1051-argument-kinds)), whatever its form, or a value join ([§10.4](#104-best-candidate) step 1), directly to the candidate's Type; when an acquisition such as borrowing a temporary is also needed, that acquisition's class applies |
| Same-Semantics Reborrow | A Reborrow that preserves the input's outer Semantics |
| Cross-Semantics adaptation | Any other borrow or Reborrow, one shared reference through several layers, or a value read |

Exact concerns Types: a by-value argument still Copies when bare or transfers under `@move`, with no preference between them, and a required exclusive Reborrow is never Exact. Permissions and the Place-versus-temporary form are checked during applicability; initialization and Loan conflicts after selection ([§10.6](#106-usage-legality-and-operators)), with call borrow reservations ([§15.6.7](15-ownership-and-lifetime-analysis.md#1567-call-reservations)). A generic body checks acquisition and ranking from its declared Constraints at definition; instantiation never reselects. Erasure belongs to no class: two erasures at one argument are equal, and an erasure and any other row are incomparable.

## 10.3. Expected results

An expected result may complete inference (step 4 of [§10.1](#101-candidate-applicability)) and excludes a candidate only when the use position admits no acquisition or adaptation of its known result. It never ranks candidates. Only the structural part of the fit is judged before selection ([§10.1](#101-candidate-applicability)); Origin relations are judged after ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). No conversion is inserted to keep a candidate. Discarding a call supplies no Unit expectation ([§14.2](14-control-flow.md#142-bodies-and-evaluation-contexts)).

| Use position | Rule applied to the known result |
| --- | --- |
| Fixed expected Type | Common adaptation ([§10.2](#102-common-adaptation)); the position's lifetime check follows selection |
| No expected Type | Bare acquisition ([§3.5](03-types-and-values.md#35-copy-and-move)) |
| Explicit operation or discard | That operation's rule |

An unknown result `T` is never inferred backward from the adapted Type; at an expected `ref/U`, matching a returned value as [§10.2.2](#1022-inference-and-adaptation-classes) item 2 states is no such inference.

```kimi
func fetch(value: i32) -> string => "text"
func fetch(value: i64) -> i64 => value
let text: string = fetch(1) // fetch(i32): only its result fits.
fetch(1)                    // Error: discarding leaves both candidates.

func read(x: i32, from: ref/i32) -> ref/i32 => from
func read(x: i64, from: ref/i32) -> i32 => 0
// let other: i32 = read(1, limit@ref) // Error: both results fit, by a value read or exactly.
```

## 10.4. Best candidate

Pairwise comparison yields better, worse, equivalent or incomparable; only equivalent pairs proceed to the next step. A candidate is selected only if it is better than every other applicable candidate:

1. For each explicit source argument, and for each part of a Tuple, array, fill or Dictionary literal argument and each boundary of a range that [§10.5.1](#1051-argument-kinds) splits, recursively, as an argument at that position, compare the adaptation classes ([§10.2.2](#1022-inference-and-adaptation-classes)), except at a position within such an argument when an unbound slot of either candidate takes that argument whole ([§10.5.1](#1051-argument-kinds)); the receiver is excluded ([§7.3](07-functions-and-callable-values.md#73-receivers)). A selection, `do` or `loop` argument that [§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type) step 3 makes one value ranks as the one value it is, by the Expected-Type fitting row of [§10.2.2](#1022-inference-and-adaptation-classes) (at `ref/U` or `objref/U` the borrow of its one temporary is the acquisition that row names), never by the operations inside its sources; one whose sources other than Never are all Places or borrow values ranks by the least favourable of its sources' operations, since each path performs its own. A dominates B when it is no worse everywhere and better somewhere; opposing advantages are incomparable. Named arguments are matched by source expression. Defaults are excluded, and costs are never summed.
2. For each source argument, compare the substituted parameter Types that step 1 matched to it by their structural part (Origins ignored, quantified ones too); parameters filled by defaults are not compared. If all are identical, the premises in scope read as [§10.1](#101-candidate-applicability) reads them, go to the next step; otherwise the candidates are incomparable.
3. Prefer a function with no generic parameters of its own, including length parameters; a generic enclosing Type does not count.
4. Prefer fewer defaults used.
5. Otherwise the call is ambiguous (error).

Widths, Constraint strength, pattern generality and declaration order never rank candidates, and a later step never rescues an earlier incomparability. The two `inspect` keys below do not overlap ([§7.4](07-functions-and-callable-values.md#74-parameter-acquisition-shape)).

```kimi
func inspect(value: uniq/uniq/Node) -> () => ()
func inspect(value: ref/Node) -> () => ()
func work(x: uniq/uniq/Node)
    inspect(x)          // The first: a same-Semantics Reborrow beats a cross-Semantics reference.
    inspect(x@follow)   // The second: only it adapts the selected uniq/Node Place.

func g<T, U>(x: T, y: U) -> () => ()
func g<T>(x: T, y: T, z: i32 = 0) -> () => ()
g(1@i32, 2@i32)         // The first: steps 1–3 tie on x and y; step 4 prefers fewer defaults.

// identity<T>(value: T) -> T.
func measure(pair: (i32, i32)) -> () => ()
func measure(pair: ref/(i64, i64)) -> () => ()
measure(if ready => (1, 2) else => (3, identity(4))) // measure((i32, i32)): the one value beats the borrow of its one temporary.
```

## 10.5. Inference boundaries

- A stored Property states its Type ([§11.6](11-properties.md#116-property-types-and-origins)). Local Types are fixed at their declaration; fixed-array annotation holes ([§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes)) are resolved from that initializer.
- Named functions have a written result or Unit ([§7.1](07-functions-and-callable-values.md#71-declarations-bodies-and-results)); bodies and callers never infer their signatures. Anonymous functions are inferred ([§7.7.1](07-functions-and-callable-values.md#771-syntax-and-inference)).
- Explicit specializations take no part in inference or applicability; one is chosen after the original declaration and its arguments are determined.
- Substitution preserves bound Origins, including nested ones, and creates no borrow ([§15](15-ownership-and-lifetime-analysis.md#15-ownership-and-lifetime-analysis)).
- A `try` operand has no expected Type ([§17.3](17-failure-handling.md#173-try-propagation)), nor does an explicitly discarded expression ([§14.2.4](14-control-flow.md#1424-explicit-discard)).

### 10.5.1. Argument kinds

Each argument of a call is exactly one of the following kinds, except three forms that are not classified themselves. A Tuple, array, fill or Dictionary literal argument is not classified: each of its parts (an element, the fill value, a key or a value) is, one by one and recursively, as an argument at its position. Nor is a selection, `do` or `loop` argument: each of its result sources ([§14.9.1](14-control-flow.md#1491-result-sources)) other than those of Type Never is classified as the same expression would be as that argument (where [§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type) step 3 makes the argument one value, its expected Type is the one that the step gives the sources), and the parts its sources hold at one position meet there as the parts of one literal argument at one position do; how such an argument ranks is stated in step 1 of [§10.4](#104-best-candidate). Nor is a range ([§4.6.2](04-arrays-indexing-and-slices.md#462-ranges)) with one literal-only boundary and one that is not: it is **split**, each boundary being classified as an argument at the `S` or `E` of the Type at the range's position. Where evidence and the expected result leave that Type, or that `S` or `E`, unbound and the other boundary has an established integer Type, the literal-only boundary takes its Type by rule 2 of [§4.6.2](04-arrays-indexing-and-slices.md#462-ranges), which is no literal default; the boundary's Type binds that `S` or `E`, or the range's Type the slot that takes the range, or a literal that holds it, whole, before candidates are compared ([§10.4](#104-best-candidate)). Where the other boundary gets its Type only after selection, the literal-only one takes its Type from it then, before any default. Where no call takes it, such a range counts as independently typable, with the Type that [§4.6.2](04-arrays-indexing-and-slices.md#462-ranges) gives it.

- **Independently typable**: an argument whose complete Type is fixed with no expectation from the call and depends on no literal default (`count(5)` of result `usize` depends on none, whatever `T` is), such as a typed value or Place (with any explicit `@` operation) or a function reference that does not need `S` ([§10.5.3](#1053-function-references)). A nested call qualifies only when it has exactly one applicable candidate without an expected result. An anonymous function never qualifies. An independently typable argument is typed once for every candidate, and its Type is evidence for the outer candidate's slots.
- **Checked against the expected Type**: every other argument, such as an untyped literal or a literal-only expression ([§12.3](12-expressions.md#123-literal-typing)), a nested call that is not independently typable, an anonymous function or a function reference that needs `S`. It is checked against the expected Type at its position ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)) under each remaining candidate, except that an anonymous function is checked against an expectation the remaining candidates share, or that of the selected candidate, as [§10.5.4](#1054-anonymous-functions) states. A candidate at whose expected Type such an argument does not check is inapplicable ([§10.1](#101-candidate-applicability)). A nested call that is ambiguous at that expected Type, or a function reference that is ambiguous at a closed `S` ([§10.5.3](#1053-function-references)), does not check there; what its selected candidate owes ([§10.1](#101-candidate-applicability)) does not count. Such an argument is ranked by the Expected-Type fitting row of [§10.2.2](#1022-inference-and-adaptation-classes), unless its fit is an erasure, which belongs to no class, and is never evidence for an outer slot, except that an anonymous function's written header arity and Types filter candidates and are evidence by call-signature matching ([§10.5.4](#1054-anonymous-functions), [§10.8](#108-generic-argument-inference)); its body and completed Closure never are. At a position whose expected Type contains a slot the candidate leaves unbound ([§10.8](#108-generic-argument-inference), Unbound slots), it is still no evidence while candidates are compared. After selection, the untyped literals and literal-only expressions ([§12.3](12-expressions.md#123-literal-typing)) at such positions first take their defaults ([§10.2.1](#1021-literals)), which bind the slots still unbound there; a literal without a default (`null`, an empty collection) binds nothing, and neither does an integer literal-only expression ([§12.3.3](12-expressions.md#1233-literal-only-expressions)) at a `Wrapping` Type, since no default is a wrapping Type ([§3.1.1](03-types-and-values.md#311-wrapping-integer-types)). Then each nested call of this kind (a construction, `Option.None` included, is a nested call; a leading-dot Case is not, [§6.5.2](06-declarations-and-containers.md#652-case-references); any other expression formed from operands or a receiver, such as `1 << n` or `Vec.init(1, 2).x`, that is neither independently typable nor literal-only counts as one, here and in [§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes)) at a position whose expected Type contains a slot the candidate still leaves unbound after those defaults takes its own Type, if it takes one, resolved with no expected result, its own literals defaulting, and that Type binds those slots. Where such a nested call is among the parts that one argument holds at one such position, as a selection's sources or a literal's elements, those parts bind the slots together, by the Type that [§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type) step 3 gives them as sources, if it gives one: with the defaults where a literal among them takes one there, otherwise with the nested calls; the parts of the literals that a slot takes whole do so from every argument, at the places of [§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes). Bindings of one slot made at the same step must agree, whatever the order of the arguments; none is the expected Type of another's parts. Every other argument of this kind at such positions, a nested call that takes no Type alone, a literal without a default, an integer literal-only expression ([§12.3.3](12-expressions.md#1233-literal-only-expressions)) at a `Wrapping` Type and an anonymous function included ([§10.5.4](#1054-anonymous-functions)), is checked against its expected Type, now fixed. A failure is an error and never reselects.

A Tuple, array, fill or Dictionary literal argument is fitted per candidate ([§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes), [§12.4.1](12-expressions.md#1241-names-literals-and-grouping)): a part checked against the expected Type is checked against the Type at its position, and an independently typable part is evidence for the slots at its position. The parts at one position meet as the parts at one place do ([§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes)); where their own Types do not meet at a position `ref/U` or `objref/U`, the borrows that each of them would be there as the only part ([§10.2](#102-common-adaptation), [§10.2.2](#1022-inference-and-adaptation-classes) item 1) meet instead. That meet, not each part's own Type, is the evidence there, a literal still being none of its own; if neither those Types nor those borrows meet, a candidate that does not fix the position's Type is inapplicable, as conflicting evidence makes it ([§10.8](#108-generic-argument-inference)). After selection, each part of a literal that no unbound slot takes whole is bound or checked as an argument at its position would be (the second bullet above). A slot that takes literals whole gathers them, from every argument and in any order, with its other bindings at the places of [§4.3.1](04-arrays-indexing-and-slices.md#431-array-literals-and-annotation-holes) before any of them is checked; it is bound from them only when every place that holds no Tuple, array, fill or Dictionary literal of the whole holds an independently typable part or a binding. So with `consume<T>(x: Array<T>)` and `n: ref/i32`, `consume([n, 1])` binds `T = i32`, as `let a = [n, 1]` and then `consume(a)` does; with `y: i32` and `identity<T>(value: T) -> T`, `identity([[2 of y], [y, y]])` binds `T = Array<[2 of i32]>`, the Type of `let b = [[2 of y], [y, y]]`; and `consume([n, "x"])` has no applicable candidate. Where the candidate fixes the position's Type, each element is still fitted to it (`f(x: Array<ref/i32>)` takes `[n, 1]`). While a slot that takes a literal whole stays unbound ([§10.8](#108-generic-argument-inference), Unbound slots), step 1 of [§10.4](#104-best-candidate) does not compare its candidate with another at any position within the literal: the fits there that need the slot are judged after selection, as the fit of an argument checked against the expected Type at an unbound slot is ([§10.2.1](#1021-literals)), so the other positions and step 2 decide.

A nested call checked against the expected Type is resolved at each remaining outer candidate's expected Type; an independently typable one is resolved once. Eliminated candidates are not revived. Checking a part at each remaining candidate searches no combination: each such part is checked once per distinct expected Type it receives, and no anonymous function's Body is checked again ([§10.5.4](#1054-anonymous-functions)).

```kimi
func identity<T>(value: T) -> T => value@move
func take(value: i64) -> () => ()
func makeValue() -> i64 => 1
func inspect<T>(value: ref/T) -> () => ()
func makeBox<T>(value: T) -> Box<T> => Box.init(value@move)  // Box<T>: an application struct.
func outer<U>(value: Box<U>) -> () => ()
func choose(value: i32) -> () => ()
func choose(value: i64) -> () => ()
func pair<T>(first: T, rest: (T, T)) -> () => ()

inspect(makeValue())            // Independently typable: T = i64.
take(identity(1))               // Checked against the expected i64, which fixes the inner T.
outer(makeBox(1))               // After selection makeBox(1) is resolved alone: makeBox<i32>, U = i32.
pair(1, (makeValue(), identity(2))) // Parts one by one: T = i64 from makeValue(); 1 and identity(2) are checked against i64.
take(if ready => 1 else => 2)   // Each source is checked against the expected i64.
choose(if ready => 1 else => 2) // Error: ambiguous; the sources fit both candidates' expected Types.
choose(identity(1))             // Error: ambiguous; identity(1) is checked against i32 and i64 and fits both.
```

```kimi
func pick(x: i32) -> Option<i32> => .None
func pick(x: i64) -> Option<i64> => .None
func ko2(m: ref/i64, y: ref/Option<i32>) -> i32 => 1
func ko2<T>(m: ref/i64, y: ref/Option<T>) -> i32 => 0

// Valid: ko2 is selected and use() returns 1. At ref/Option<i32> only pick(x: i32) fits; at ref/Option<T> both pick
// candidates fit by structure, so pick(1) is ambiguous there, does not check, and ko2<T> is inapplicable.
func use() -> i32
    let b: i64 = 2
    return ko2(b@ref, pick(1))
```

```kimi
// identity<T>(value: T) -> T; same<T>(first: T, second: T); keepPair<V>(values: ref/[2 of V]);
// store(values: ref/[2 of i64]) and store(flag: bool); fixed: [2 of i32]; item: i32.
same(fixed, [item, item])                                  // T = [2 of i32].
same(fixed, if ready => [item, item] else => [item, item]) // Each source is classified as [item, item] is: T = [2 of i32].
keepPair(if ready => [2 of identity(1)] else => [2 of identity(2)]) // After selection identity(1) and identity(2) are resolved alone: V = i32.
store(identity([2 of 1]))                                  // Checked under each candidate: only store(values) fits.
```

```kimi
// inspectAll<T>(values: Array<ref/T>); inspectView<T>(value: objref/T) with T is ObjectPayload; identity<T>(value: T) -> T;
// node: Node; nodeRef: ref/Node; counter: obj/Counter; view: objref/Counter.
inspectAll([node, nodeRef])                   // T = Node: each element is a ref/Node there.
inspectView(if ready => counter else => view) // T = Counter: each source is an objref/Counter there.
// identity([node@move, nodeRef])             // Error: at the elements of T they are Node and ref/Node, which do not meet.
```

```kimi
func identity<T>(value: T) -> T => value@move
func fail() -> Never => $abort("no value")
func pick(ready: bool, large: i64) -> i64
    let both = identity(if ready => (large, (return 1)) else => (large, 5))         // T = (i64, i32) after selection.
    let one = identity(if ready => 1 else => fail())                                // 1 takes its default: T = i32 after selection.
    return both.0
```

### 10.5.2. Call signatures

The **known call signature** of a Type is the signature a value of it is called with ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)): a Function Item's declaration signature with bound arguments substituted, a concrete Closure's internal signature, a common Function Type's structure, or, for a generic parameter, the one signature its `Callable` Constraints give ([§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)). An anonymous function supplies only the parameter and result Types written in its header, and has a task slot exactly when it writes one ([§24.2.1](24-suspension-and-asynchronous-tasks.md#2421-form)).

A position has a **fixed expected call signature** `S` when its expected Type is a common Function Type (then `S` is that Type), or is `F`, `ref/F` or `uniq/F` for an unbound slot `F` whose `Callable` Constraints all give one signature `S`. With several outer candidates, an anonymous function uses only an `S` common to all ([§10.5.4](#1054-anonymous-functions)), and a function reference each remaining candidate's `S` ([§10.5.3](#1053-function-references)). The slots in `S` are unknowns for [§10.8](#108-generic-argument-inference); only parts without unbound slots guide the argument.

```kimi
func make<T>(action: () -> T) -> T => action()
func makeLarge() -> i64 => 2
let large = make(makeLarge)               // T = i64 from makeLarge's signature; then erased.
let written = make(func () -> i64 => 2)   // T = i64 from the written result Type.
// let open = make(func () => 2)          // Error: only the body could fix T.
```

### 10.5.3. Function references

A reference's candidates are its group's declarations that pass step 1 of [§10.1](#101-candidate-applicability); a Type-qualified instance reference takes `self` as an ordinary parameter ([§7.3](07-functions-and-callable-values.md#73-receivers)). It **needs `S`** when two or more candidates remain or a candidate has own slots that explicit arguments do not bind. Without `S`, such a reference is an error; one that does not need `S` is independently typable ([§10.5.1](#1051-argument-kinds)).

A reference that needs `S` is selected once `S` has no unbound slot; at a call argument, `S` is the parameter's under each remaining candidate, and the reference is selected under each ([§10.5.1](#1051-argument-kinds)). Each candidate binds its own slots by matching its parameter and result Types against those of `S` ([§10.8](#108-generic-argument-inference)), without adaptation. It is applicable when all slots are bound, its Constraints and premises pass step 5 of [§10.1](#101-candidate-applicability) (an Unknown judgment follows the Unknown applicability rule there), and its substituted signature is compatible with `S` ([§10.7](#107-callable-signature-compatibility)). Candidates are compared by [§10.4](#104-best-candidate), where steps 1 and 4 tie.

Until then the reference waits, and the outer candidate stays applicable on its other checks ([§10.8](#108-generic-argument-inference), Unbound slots). Where no candidate of the reference fits `S` with its unbound slots left open, the reference does not check there. A candidate fits when some binding of its own slots, a pair binder's within its admitted set ([§8.3.4](08-generics-constraints-and-contracts.md#834-semantics-admitted-set)), makes its signature compatible with all the rest of `S` at once, and no Constraint whose slots that rest binds is Refuted.

After selection, the unsafe and `drop` prohibitions and the erasure conditions ([§7.6](07-functions-and-callable-values.md#76-unsafe-functions), [§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)) are checked and never reselect. At `F`, `ref/F` or `uniq/F`, `F` binds to the Function Item Type without erasure; at `ref/F` the temporary is borrowed.

A requirement referenced through a constrained Type, such as `T.compare` under `T is Comparable`, is the requirement's Function Item with `Self` and associated Types substituted; its calls reach the implementation ([§8.6](08-generics-constraints-and-contracts.md#86-conformance)). It stays the requirement's Function Item after instantiation. `Comparable.compare` is invalid.

A Constraint that names an Origin which the signature quantifies ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)) is judged, with the Types that it names, where that Origin is solved: in each contract comparison of the value, that with `S` included ([§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison)), and at each call of the value ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)). The reference itself is an error only where the Constraint is Refuted for every such Origin.

```kimi
func show(value: i32) -> () => ()
func show<T>(value: T) -> () => ()
func identity<T>(value: T) -> T => value@move

let a: (i32) -> () = show         // show(i32): step 3 prefers the non-generic function.
let b: (i32) -> i32 = identity    // T = i32 from S; then erased.
// let e = show                   // Error: no S and two candidates.
// let f = identity               // Error: no S and T is unbound.
// let g: (ref/Node) -> ref/Node = identity // Error: T would hold a per-call Origin.

func f(a: i32, b: i32) -> () => ()
func f(a: bool) -> () => ()
func run<T>(p: (T, i32, i32) -> (), x: T) -> () => ()
func run(p: (i32, i32) -> (), x: i32) -> () => ()
func empty<U>() -> Option<U> => .None
func wrap<V>(value: V) -> Option<V> => .Some(value@move)
func orElse<T>(value: T, make: () -> T) -> T => value@move
run(f, 1)                        // The second run: no f takes three arguments, whatever T is.
let c = orElse(wrap(5), empty)   // empty waits until T = Option<i32> is known; then U = i32.
```

### 10.5.4. Anonymous functions

Explicit Types, independently typable arguments ([§10.5.1](#1051-argument-kinds)) and Constraints are processed before an anonymous body, in any argument order. Header arity and Types may filter candidates and are evidence. The body is checked against its written signature, a common remaining expectation, or the selected candidate's signature. At `F`, `ref/F` or `uniq/F`, the fixed expected call signature ([§10.5.2](#1052-call-signatures)) guides omitted parameter Types and `F` binds the concrete Closure Type without erasure. When candidates share no expectation, they are compared without the body. A part the body needs but no expectation supplies requires an annotation. Bodies never select candidates and are never retried, and parameters are never inferred from later uses.

If the return Type is Unit before the body is checked, a single-item body is discarded ([§7.1](07-functions-and-callable-values.md#71-declarations-bodies-and-results)); otherwise the body is in Value Context; a return Type inferred from it belongs to the anonymous function only and is no evidence for the call whose argument the function is ([§10.5.1](#1051-argument-kinds)). Unit fixed by another argument before the body is checked counts; a body is never reinterpreted after later inference, and a typed function value never erases its return to Unit.

```kimi
func run(action: () -> ()) => action()
func run(action: () -> i32) => action()
run(func () => compute())        // Error: the candidates differ in expectation; the body never selects.
run(func () -> i32 => compute()) // The written result Type selects the second.
```

### 10.5.5. Constraints after inference

Constraints are judged by [§8.3](08-generics-constraints-and-contracts.md#83-constraint-proof), before selection as [§10.1](#101-candidate-applicability) reads Origins: Proven satisfies, Refuted rejects, Error reports invalid evidence, and Unknown follows step 5 of [§10.1](#101-candidate-applicability). Generic capabilities are proven when the definition is checked ([§8.15](08-generics-constraints-and-contracts.md#815-generic-body-checking)); failing to prove `T is C` never proves `T is not C`. Members keep their definition environment, never the caller's imports ([§18](18-modules-and-dependencies.md#18-modules-and-dependencies)). There is no theorem proving, Type enumeration or Constraint-strength ranking. Declarations in excluded syntax never enter candidate sets ([§19.4](19-compile-time-directives.md#194-excluded-syntax)); conditional members stay in lookup and affect applicability only ([§7.5](07-functions-and-callable-values.md#75-function-constraints), [§8.8](08-generics-constraints-and-contracts.md#88-conditional-conformance)).

## 10.6. Usage legality and operators

After selection, unsafe permission, initialization, Move state, Loans, lifetimes, accessor access and write capability are checked. A failure is an error and never changes the selection, so adding a better overload can invalidate existing calls.

An implementation may bound resolution work; exceeding the bound is an error, never a selection.

Built-in operations, comparison mappings ([§13.4.1](13-operators-and-assignment.md#1341-contract-comparison-mapping)) and the arithmetic Contracts ([§13.3.4](13-operators-and-assignment.md#1334-route-selection)), which own their selection, define operator candidates. The Indexable Contracts define index-expression candidates; the key selects one conformance by unique fit, without ranking or expected-result filtering ([§4.7.1](04-arrays-indexing-and-slices.md#471-index-expression-resolution)).

```kimi
unsafe func inspect(value: i32) -> () => ()
func inspect(value: i64) -> () => ()
let number: i32 = 1
inspect(number) // Error: inspect(i32) is selected, then rejected outside an Unsafe Block.
```

## 10.7. Callable signature compatibility

Common Function Type erasure ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)) and `Callable<r, S>` ([§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)) use this rule. An implementation `(A1, ..., An) -> R` is compatible with a required `(P1, ..., Pn) -> Q` when both or neither have a task slot ([§24.2.4](24-suspension-and-asynchronous-tasks.md#2424-compatibility)), the arities are equal, `Pi <: Ai` ([§3.8](03-types-and-values.md#38-type-relations-and-operations)) at every position, and `R` is result-compatible with `Q`. Labels and defaults cannot bridge a mismatch.

**Result compatibility.** An implementation result `R` is compatible with a required result `Q` when `R <: Q` or `R` is Never. Contract implementation matching, refinement conflict checks, Callable compatibility and common Function Type erasure all use this one relation. A value of one common Function Type relates to another only by subtyping, and Never fitting ([§3.8](03-types-and-values.md#38-type-relations-and-operations)) is a separate relation from subtyping.

Origins and Loans are compared by canonical Origin contracts ([§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison)): required quantifiers are rigid, and only the implementation's call-time Origins are inferred. Compatibility inserts no borrow, conversion or erasure. A direct match and an erasure are incomparable ([§10.2.2](#1022-inference-and-adaptation-classes)).

```kimi
contract Empty
    func empty() -> Self

struct Impossible
    Self is Empty
    public func empty() -> Never => $abort("no value")   // OK: Never satisfies Self.
```

## 10.8. Generic argument inference

Explicit arguments bind first. Type, Semantics, length ([§4.4](04-arrays-indexing-and-slices.md#44-function-length-parameters)) and Origin constraints are then collected together from the receiver, the independently typable arguments ([§10.5.1](#1051-argument-kinds)) and the written headers of anonymous function arguments ([§10.5.4](#1054-anonymous-functions)), and the expected result fills only unbound parts. A slot bound by any of these gives the parts at its positions their expected Type ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)), so an argument checked against the expected Type there takes it. A call without explicit Type arguments to a group whose validity relies on correlated slots must establish each correlation as [§7.4](07-functions-and-callable-values.md#74-parameter-acquisition-shape) requires.

**Call-signature matching.** A parameter of a common Function Type `S` matches `S` against the known call signature ([§10.5.2](#1052-call-signatures)) of its argument. A slot `F` whose `Callable` Constraints all give one signature `S` matches `S` against the known call signature of the Type bound to `F`, whatever binds it, such as an argument at `F`, `ref/F`, `uniq/F` or a larger Type that holds `F` (`ref/Job<F>`), or the receiver. A Closure Type bound to `F` counts complete, its inferred result included, unless [§10.5.1](#1051-argument-kinds) classifies its anonymous function as an argument of this call, alone, in a literal or as a source of a selection, `do` or `loop`: it then gives no more than its written header ([§10.5.4](#1054-anonymous-functions)). Task-slot presence, structure and Semantics match by normalized identity and Origins by limited inference ([§15.3.6](15-ownership-and-lifetime-analysis.md#1536-origin-inference)), without adaptation or search. Only parts containing an unbound slot are matched this way; other parts must fit as [§10.7](#107-callable-signature-compatibility) requires (erasure at a common Function Type, the Callable Constraint at `F`), so header Types need only be compatible. A known result that is Never itself is matched against no part of `S` where it need only be compatible ([§10.7](#107-callable-signature-compatibility)): like an argument of Type Never, it supplies no evidence. A value of a common Function Type relates to a parameter's common Function Type by subtyping alone ([§3.8](03-types-and-values.md#38-type-relations-and-operations)), so its result Never is matched there as any other result is: `() -> Never` at `() -> T` gives `T = Never`. A per-call Origin cannot itself be the solution of an Origin inside a slot. Bounds obtained through its instantiation in a signature comparison contribute to inference under the ordinary rules of [§15.3.6](15-ownership-and-lifetime-analysis.md#1536-origin-inference). Thus `(T) -> ()` against `(ref/i32) -> ()` gives `T = ref/i32` with its Origin left to other evidence. For `(T) -> U` against `(ref/i32) -> ref/i32`, where the result has the input's Origin, instantiating that Origin from `T` gives an upper bound on the Origin of `U`.

**Solving.** A failed match, or conflicting structure or Semantics evidence, makes the candidate inapplicable; Origin evidence never does ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). An explicit Type argument is kept. Otherwise the slot's solution has the structure and Semantics its bindings agree in, and each of its Origins is an inference variable of [§15.3.6](15-ownership-and-lifetime-analysis.md#1536-origin-inference), solved by that section's table at its composed polarities: each binding places it at the polarity ([§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins)) of its position, with that binding in place of the slot, in the parameter Type or the call signature `S` ([§10.5.2](#1052-call-signatures)) that holds the slot, and gives it an equality where that polarity is invariant, an upper bound where it is covariant and a lower bound where it is contravariant. That the slot also appears in the result Type gives these Origins no further position or polarity, but the fit of the result to a fixed expected Type bounds them ([§15.3.6](15-ownership-and-lifetime-analysis.md#1536-origin-inference)); an Origin of the callee's own signature keeps its position in the result Type. Each argument's Origin fit to the solution is judged after selection. Where that fit bounds an Origin of the solution, it also places it at the polarity of its position, as a binding does, so an Origin that evidence bounds and that an argument checked against the expected Type ([§10.5.1](#1051-argument-kinds)) also bounds is solved from both, the meet of their upper bounds; so is a written Origin of the callee that both positions name; an argument that gives no bound, such as `.None`, places nothing. Origin well-formedness conditions required by conformance evidence ([§8.6.1](08-generics-constraints-and-contracts.md#861-conformance-declarations-and-identity)), and the Origin relations that proving a path's `when` condition needs ([§8.8.2](08-generics-constraints-and-contracts.md#882-verification-and-use)), do not supply bounds for choosing an inferred Origin of a Type argument, inferred or explicit. They are checked against the solution determined by ordinary inference and never cause that solution to be shortened, revised or reselected. An unresolved associated projection such as `T.Element` is never inverted: an argument of Type `i32` at `value: T.Element` binds no `T`, and another parameter such as `witness: Tag<T>` must bind it. Traversal order, conversion chains, common-base search and Constraint strength never choose a solution. An argument or element of Type Never supplies no evidence, as Never supplies no candidate in [§14.9.2](14-control-flow.md#1492-target-result-type-and-expression-type); it still fits its position ([§3.8](03-types-and-values.md#38-type-relations-and-operations)). In a Tuple, array, fill or Dictionary literal that a slot takes whole, the other parts still bind the slot as [§10.5.1](#1051-argument-kinds) states; a part of Type Never is none of the independently typable parts that it asks of each place.

```kimi
func same<T>(x: Option<T>, y: T) => ()

func typeArgument(p: ref/i32, q: ref/i32) -> i32
    same(.Some(p), q)                 // Valid: T's Origin is bounded by both arguments, so it is the meet of p and q.
    return 0

func both {origin c} (x: Option<ref{c}/i32>, y: ref{c}/i32) => ()

func writtenOrigin(p: ref/i32, q: ref/i32) -> i32
    both(.Some(p), q)                 // Valid: c too is bounded by both arguments.
    return 0
```

```kimi
struct Inv<T>                                                 // T is invariant.
    public let g: Option<(T) -> T>
    public init() => self.g = .None

func inSlot<T>(f: (T) -> i32) -> Inv<T> => Inv<T>.init()
func written<T> {origin q} (f: (ref{q}/T) -> i32) -> Inv<ref{q}/T> => Inv<ref{q}/T>.init()
func take {origin z} (w: ref/Inv<ref{z}/ref/i32>, y: uniq/ref{z}/i32) -> i32 => 0

func slotInResult {origin e} (x: ref/i32, y: uniq/ref{e}/i32) -> i32
    x outlives e
    let w = inSlot(func [] (p: ref/ref{x}/i32) -> i32 => 0)    // T's outer Origin has only the input position: the call leaves it open.
    return take(w@ref, y)                                      // Valid: this use makes it e.

func originInResult {origin e} (x: ref/i32, y: uniq/ref{e}/i32) -> i32
    x outlives e
    let w = written(func [] (p: ref/ref{x}/i32) -> i32 => 0)   // q also has the written invariant position: the call fixes it at x's Origin.
    return take(w@ref, y)                                      // Error: x's Origin and e are not proven equal.
```

```kimi
// Maker and Two are those of §8.6.1: the conformance of Two{a: x, b: y} to Maker publishes x outlives y.
func one<T is Maker>(t: ref/T) -> i32
    return 0

func two<T is Maker>(t: ref/T, u: ref/T) -> i32
    return 0

func checkedAfter(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/Two{a: p, b: q}, z: ref/Two{a: p, b: r}) -> i32
    p outlives r
    let i = two(s, z)    // Valid: T is Two over p and (q and r), and p outlives r.
    return one(s)        // Error: T is Two over p and q; q is not shortened to prove the condition.
```

**Semantics.** Under an expected `s/T`, an operand of `n@s` that is literal-only, or a selection, `do` or `loop` whose sources other than Never are, fits `T` (not for object targets, [§13.6.2](13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle)); a typed operand keeps its Type. An unbound `s` is inferred with no conversion search from the outer Semantics of the evidence matched, at any depth, against the original `s/T`, against `s/V` whose `V` is a Type slot the inference solves (`y: s/V` beside the pair `s/T`), or against `s/U` whose `U` is a constructed Type with no components ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises); `y: s/i64`), an enclosing declaration's slot that the call's qualifier or receiver fixes to such a Type included ([§9.7.1](09-names-signatures-and-access.md#971-bound-container-paths), [§7.5](07-functions-and-callable-values.md#75-function-constraints)). Where `s` admits one Semantics `k`, such an `s/V` or `s/U` is `k/V` or `k/U`, and for `owner` `V` or `U` ([§13.5.5](13-operators-and-assignment.md#1355-follow)): whatever is matched there is evidence `k` for `s`. The outer Semantics of an abstract Type as evidence is the one a Proven premise fixes for it, as `owner` for `X is PrimitiveInteger` or `X is ObjectPayload` ([§8.7.3](08-generics-constraints-and-contracts.md#873-objectpayload), [§8.7.4](08-generics-constraints-and-contracts.md#874-primitiveinteger)). The original `s/T` needs no such premise: it takes an abstract Type whole ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)), and `s` is that Type's outer Semantics, whichever it is. Any other pair layer of `s` ([§13.5.5](13-operators-and-assignment.md#1355-follow)), such as `s/(ref/i32)`, `s/(t/i32)`, a target with components (`s/(i64, i32)`, `s/Option<i32>`, `s/(Outer<i32>.Leaf)`), `s/U` over another pair's target or `s/V` over an enclosing declaration's slot fixed to any other Type, gives no evidence for `s`. Once `s` is bound (by the evidence above, else by the expected result, else after selection by the Type [§10.5.1](#1051-argument-kinds) gives an argument checked against the expected Type (a literal its default, [§10.2.1](#1021-literals)) at the original, at such an `s/V` or at such an `s/U`), such a layer is formed ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters), [§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations); under `owner`, as its target itself even when the target is a reference), the parameter Type so formed is read as any other: its argument is evidence for each slot in it ([§10.2.2](#1022-inference-and-adaptation-classes)), which must agree with all other evidence for that slot in any order, and fits it by common adaptation ([§10.2](#102-common-adaptation)). Where the target of the original, of such an `s/V` or of such an `s/U` is already fixed, a literal there fits that target, as at a parameter of that Type (`y: s/i64` takes `6` as `i64`, [§12.3.1](12-expressions.md#1231-expected-types-and-defaults)), and binds a still-unbound `s` to `owner` when the literals take their defaults ([§10.5.1](#1051-argument-kinds)); at the original `s/T`, a target whose outer Semantics is not `owner` makes no such pair ([§8.1.1](08-generics-constraints-and-contracts.md#811-type-slots-and-pair-parameters)), so the candidate is inapplicable there. A Tuple, array, fill or Dictionary literal or a split range there gives the target alone, whether or not another argument fixes it, and is no evidence for `s` beside another argument that is. Where no other argument is, a literal whose parts bind the target by [§10.5.1](#1051-argument-kinds) (an independently typable part at every place that holds no further literal of it) binds `s` to `owner` with it; for every other literal and for a split range the expected result is read first. `owner` and `ref` evidence for one `s` conflict in any argument order, and the expected result fills `s` only through the original `s/T`, an `s/V` over a Type slot the inference solves, or such an `s/U`, in the candidate's result Type, and only when no evidence binds it. `s is reference` checks the Semantics projection and the pair's `T is C` its target projection; an ordinary `T` keeps its complete Semantics.

**Unbound slots.** A slot that neither evidence nor a split range ([§10.5.1](#1051-argument-kinds)) binds once steps 3 and 4 of [§10.1](#101-candidate-applicability) are complete (the Types [§10.5.1](#1051-argument-kinds) gives after selection, literal defaults among them, are not yet applied), such as one that only arguments checked against the expected Type reach ([§10.5.1](#1051-argument-kinds)), is not a mismatch: the candidate stays applicable on its other checks, and Constraints needing the slot are not judged. A parameter Type containing it is identical to, and a subtype of, no other Type. A `Callable` Constraint whose `S` keeps a slot unbound is still judged on its receiver access ([§8.10](08-generics-constraints-and-contracts.md#810-callable-constraints)) and on the closed parts of `S` ([§10.7](#107-callable-signature-compatibility)), arity and task-slot presence included; a candidate that this refutes is inapplicable. A parameter `F`, `ref/F` or `uniq/F` bound by an anonymous function or a function reference that needs `S` is not such a slot: equal forms compare equal in step 2 of [§10.4](#104-best-candidate). Infinite substitutions such as `X = ref/X` are errors, and cycles supply no evidence.

```kimi
func both<T, F is Callable<() -> T>, G is Callable<() -> T>>(first: ref/F, second: ref/G) -> T
    return first()

func makeSmall() -> i32 => 1
func makeLarge() -> i64 => 2
func identity<T>(value: T) -> T => value@move
func stop() -> Never => $abort("stop")
// let mixed = both(makeSmall, makeLarge)  // Error: conflicting evidence for T.
let one = both(makeSmall, stop)            // T = i32 from makeSmall; stop's result Never supplies nothing.
// let two = both(stop, stop)              // Error: T is unbound.
// let s = identity(stop())                // Error: T is unbound; Never supplies no evidence.
let t: i32 = identity(stop())              // T = i32 from the expected result.
let wide: [2 of i64] = identity([2 of 1])  // T = [2 of i64] from the expected result; then 1 is checked against i64.
let small: i32 = 1
let some = identity([small, stop()])       // T = Array<i32> from small; stop() supplies nothing.
// let none = identity([stop()])           // Error: T is unbound; the element's place holds only Never.
// let narrow: [2 of i32] = identity([small, small]) // Error: the literal's evidence binds T; the expected result fills only unbound parts.
```

```kimi
struct Job<F>
    public let work: F
    public init(work: F) => self.work = work@move

func run<T, F is Callable<() -> T>>(job: ref/Job<F>) -> T
    return job.work()

func makeSmall() -> i32 => 1
func stop() -> Never => $abort("stop")
let kept = Job.init(makeSmall)
let small = run(kept)                      // T = i32: ref/Job<F> binds F, and makeSmall's signature gives T.
let made = run(Job.init(func () => 5))     // T = i32: the closure is Job.init's argument, not run's, so its inferred result counts.
// let none = run(Job.init(stop))          // Error: T is unbound; stop's result Never supplies nothing.
```

```kimi
func put<s/W, V>(m: s/W, y: s/V) -> i32
    s is owner or ref
    return 0

func call<X is PrimitiveInteger>(x: X) -> i32
    let a: i32 = 1
    return put(a@move, x@move)        // Valid: X is PrimitiveInteger fixes X's outer Semantics, so x is owner evidence for s.

func noPremise<X>(x: X) -> i32
    let a: i32 = 1
    return put(a@move, x@move)        // Error: with no evidence for its outer Semantics, x's Type does not fit s/V.
```

### 10.8.1. Constructor Type inference

Construction applies [§10.8](#108-generic-argument-inference) to the selected structure's own slots after its declaration and environment are fixed ([§9.7](09-names-signatures-and-access.md#97-type-name-selection)). An expected result supplies slots only by direct structural match with an owner Type of the same declaration, never by inverting a borrow, object creation, upcast, conversion or associated projection. At an expected `ref/U` whose `U` has no borrow value's outer Semantics ([§10.2.2](#1022-inference-and-adaptation-classes) item 2), the expected result is `U` ([§12.3.1](12-expressions.md#1231-expected-types-and-defaults)), which inverts nothing. Defaults, Field initializers and constructor bodies supply no evidence. Untyped literals and literal-only expressions fit and default as in [§10.2.1](#1021-literals). Enum Cases follow [§6.5.2](06-declarations-and-containers.md#652-case-references).

**Fixed-binding check.** An inferred construction is accepted only if fixing its inferred construction Type explicitly would select the same constructor from the original group, with the original argument mapping and untyped literals. Otherwise explicit Type arguments are required; candidates are never switched. An anonymous function argument that needs another context ([§10.5.4](#1054-anonymous-functions)) also requires them; being checked against the expected Type never rejects a single candidate by itself.

```kimi
func wrap<T>(value: T) -> Box<T>
    return Box.init(value@move)   // T from the argument.

func inspectBox(box: ref/Box<i64>) -> () => ()

func takeBox(box: Box<i64>) -> () => ()

inspectBox(Box.init(1))           // T = i64: at ref/Box<i64> the expected result is Box<i64>.
takeBox(Box.init(1))              // T = i64 from the expected Box<i64>.
// For C<T>.init(x: ref/i32, y: ref/T) and init(x: ref/T, y: ref/T),
// C.init(x, y) with x: ref/(ref/i32) and y: ref/i32 is an error:
// inference picks the first, but with C<i32> fixed both are ambiguous.
```

## 10.9. Excluded forms

Implementations must not add constructor-own generic parameters, structure length parameters, implicit adaptations beyond [§10.2](#102-common-adaptation), operator candidates beyond those of [§10.6](#106-usage-legality-and-operators), or explicit overload-selection syntax; other generic forms outside this revision are listed in [§D.2](appendices/D-deferred-features.md#d2-declarations-functions-and-generics).
