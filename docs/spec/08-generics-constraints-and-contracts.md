# 8. Generics, constraints, and contracts

[Specification index](../SPEC.md)

Constraints state what a generic body may assume and each use must prove. Contracts name capabilities and map requirements to implementations. Explicit specialization changes which implementation runs, never the call contract.

## 8.1. Generic parameters

### 8.1.1. Type slots and pair parameters

Type slots `<T>` and pair parameters `<s/T>` each consume one complete Type argument `W` and keep its Semantics, nested Types and Origins. Length slots use `<length N>` ([§4.4](04-arrays-indexing-and-slices.md#44-function-length-parameters)); a plain `<N>` is a Type slot. Origin parameters have their own schema ([§15.3](15-ownership-and-lifetime-analysis.md#153-origin-schemas-names-and-relations)).

- `<T>` binds `T` to `W`, a complete value Type, not only a Core.
- `<s/T>` splits the outer layer of `W`: `s` is the **pair binder** (the outer Semantics) and `T` is the **pair target** (the direct target). The original `s/T` still denotes `W`. When the outer layer is a safe borrow, `W` has an outer Origin `o`, which has no source name. `o` is one fixed Origin of the body ([§15.6.5](15-ownership-and-lifetime-analysis.md#1565-judging-origin-relations)) per pair binder, shared by every occurrence of the original `s/T` and present only in the admitted borrow cases of `s`.

Before splitting, aliases, projections with a selected binding ([§8.2.3](#823-type-identity-and-identity-premises)), grouping and redundant `owner/` are normalized. `ref{a}/uniq{b}/i32` gives `s = ref`, `T = uniq{b}/i32` and outer Origin `a`; `owner/ref{a}/i32` has outer Semantics `ref`.

| Outer Semantics | Pair target; requirement for applying `s` to another `U` | Outer Origin |
| --- | --- | --- |
| `owner` | `W` itself; `owner/U` is `U` | none |
| `ref`, `uniq` | Complete Referent Type; `uniq` also needs exclusive acquisition and Loans | yes |
| `obj`, `rc`, `arc` | Object Target ([§8.7.3](#873-objectpayload)) | none |
| `objref`, `objuniq` | Object Target | yes |
| `raw` | Complete pointee Type; no lifetime guarantee | none ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-raw-pointers-that-a-value-keeps)) |

A missing outer Origin erases no payload dependency: in `ref{b}/View<i32>{v}`, `v` belongs to the inner Type.

**Pair target as a value Type.** `T` may be used as a standalone value Type in the body (for example `Option<T>`) only when it is a value Type in every admitted case of `s`. It is one for `owner`, `ref`, `uniq` and `raw`. If the admitted set of `s` meets the object family, `T is ObjectPayload` must be Proven ([§8.7.3](#873-objectpayload)). Otherwise the use is an error at definition checking. This is a Type Legality check after lookup has selected `T` ([§9.2](09-names-signatures-and-access.md#92-namespaces-and-lookup-roles)).

**Object forms.** Forming an object form over a generic target requires Object Target evidence ([§8.7.3](#873-objectpayload)) in signatures and bodies. For the pair's own `T`, **pair evidence** suffices: the admitted set of `s` ([§8.3.4](#834-semantics-admitted-set)) lies in the object family (`obj`, `rc`, `arc`, `objref`, `objuniq`). Applying `s` to another `U` requires `U` to be an Object Target whenever the admitted set meets the object family, and every admitted Semantics must form a valid Type with `U`. Evidence is never derived from a written signature's well-formedness.

The names of one parameter list are distinct: `<T, T>`, `<s/T, s/U>` and `<s/s>` are errors. `<s>` is an ordinary Type slot; there are no standalone Semantics slots.

```kimi
func keep<s/T>(x: s/T)
    s is ref or uniq
    let empty: Option<T> = .None      // Valid: T is a Referent Type in both cases.

func lose<s/T>(x: s/T)
    let empty: Option<T> = .None      // Error: s may be obj, and T is not proven ObjectPayload.
```

### 8.1.2. Pair reconstruction and Origin annotations

The original `s/T` refers to `W` by its declared binding, not by Type equality after instantiation. `s/U` for another `U` applies only the Semantics kind and does not copy the outer Origin of `W`.

- **Annotation.** `s{b}/T` or `s{b}/U` binds that occurrence's outer-Origin slot, which is active only in the admitted borrow cases of `s` (a declared slot that `b` names has its Phantom status per case, [§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins)); so `Collection<s{a}/Option<T>>` is written the same whatever `s` admits. For `W = ref{a}/i32`, `s{b}/T` forms `ref{b}/i32` without relating `a` and `b` or converting a value; fitting a value to it then checks shortening, acquisition and Loans. An annotation neither creates nor removes a Reborrow.
- **Omission.** `s/U` follows the position rules for omitted Origins ([§15.4](15-ownership-and-lifetime-analysis.md#154-origin-completion-and-elision)) symbolically: a direct input gets an independent outer-Origin slot, active only when `s` is a safe borrow, and so does an `s/U` nested in an input. Fields gain no omission permission.
- **Following.** Following a pair layer ([§13.5.5](13-operators-and-assignment.md#1355-follow)) uses the outer-Origin slot of the followed occurrence; each dependency is active exactly in the Semantics cases ([§8.15.2](#8152-semantics-cases)) that produce it.

Type formation and body legality must hold for every admitted binding. Instantiation substitutes the canonical contract ([§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison)) and discovers no missing proof.

### 8.1.3. Type arguments

A Type argument is a valid complete Type or a Type depending on the definition's parameters: a primitive, struct, enum, Unit, Tuple, common Function Type, safe borrow, object Type, raw pointer or Never ([§3.1.3](03-types-and-values.md#313-unit-and-never)). A Function Item or Closure Type is supplied through inference or an existing reference form. A Contract, group, Semantics or value is not a Type argument. A Never expression alone cannot infer an unbound Type.

An explicit argument list supplies every slot in order, with an optional trailing comma; omitting the whole list uses the construct's inference ([§10.8](10-overload-resolution-and-inference.md#108-generic-argument-inference)). There are no partial lists, `_` placeholders, defaults, variadic slots or Const generics. `<s/T, U>` takes two arguments, such as `<ref{a}/i32, string>`.

A valid argument is not valid in every role: base-Type, associated-Type, layout ([§8.15.3](#8153-concrete-layout-and-representation)), Copy-derivation and payload rules still apply. Ordinary storage keeps argument dependencies without requiring Owned ([§15.4](15-ownership-and-lifetime-analysis.md#154-origin-completion-and-elision)); static storage requires Owned ([§11.8](11-properties.md#118-static-storage)).

```kimi
func choose<T>(a: T, b: T) -> T => b@move

let y = choose<Option<string>>(.None, .Some("a"))
// let z = choose<i32, i32>(1, 2)   // Error: choose has one Type slot.
```

## 8.2. Constraints and requirement expressions

### 8.2.1. Constraint clauses

A **Constraint Clause** `subject is requirement` states a condition; all clauses of a declaration's **Constraints** must hold, and the body may use what they prove. A requirement names a Contract ([§8.4](#84-contracts)) or another capability, a complete Type ([§8.2.3](#823-type-identity-and-identity-premises)), or for a pair binder a Semantics or Semantics category ([§3.3](03-types-and-values.md#33-semantics)).

**Subjects.** A subject has one of the forms marked Yes (Appendix F's `ConstraintSubject`), as the requirement's role permits. Each declaration kind restricts subjects ([§7.5](07-functions-and-callable-values.md#75-function-constraints)).

| Form | A subject? |
| --- | --- |
| A generic parameter, a pair binder or target, `Self` | Yes |
| A Type written without Type arguments: a name, a primitive Type or a path such as `Self.Inner` | Yes |
| An associated-Type projection, also where its path writes Type arguments, as in `D<Z>.Item` | Yes |
| A nested Type reached through written Type arguments, such as `W<Z>.Inner` ([§9.7.3](09-names-signatures-and-access.md#973-nested-types-and-associated-projections)) | No |
| Any other Type, such as `Option<U>` | No |

**Where a clause stands:**

| Constraint Clause | Place |
| --- | --- |
| One of the declaration's own Constraints whose subject is an ordinary Type slot of that declaration (no pair's binder or target and no length slot) | On the slot, `<T is R>`, and only there; elsewhere it is a misplaced-Constraint error, which ends no leading region ([§7.5](07-functions-and-callable-values.md#75-function-constraints)) |
| Such a clause with an effect list ([§8.11.4](#8114-callable-effect-bounds)), or below a compile-time directive of the Constraint region ([§19.1](19-compile-time-directives.md#191-placement-and-structure)) | The Constraint region, since a header cannot hold it |
| Any other of the declaration's own Constraints | The Constraint region |
| A `when` condition, which is none of the declaration's own Constraints | The `when` condition list (the comma-separated ConformanceConditions `P` of [§8.8.1](#881-conditions-and-implementation-blocks)), which holds Constraint Clauses alone |

**On a slot.** A slot takes one requirement: several are joined by `and`; a `not` that comes first, or an `or` that is one of them, then takes parentheses ([§8.2.2](#822-requirement-expressions)). The clause is the same Constraint as anywhere else, and may name every parameter of the list, earlier or later, and every Origin that the declaration's other Constraints see.

A declaration's **Constraint region** holds its Constraint Clauses that stand on no slot and its Origin clauses: a body's leading region ([§7.5](07-functions-and-callable-values.md#75-function-constraints)), a struct or enum fragment's leading Constraint items ([§6.1.2](06-declarations-and-containers.md#612-container-fragments)), a Contract's clauses among its items and a function requirement's indented region ([§8.4.2](#842-function-requirements)).

The Constraint region of a struct or enum stands before its members, an enum's Cases included; conditional conformances appear at member positions ([§8.8](#88-conditional-conformance)). In a Type declaration, `Self is C` declares conformance ([§8.6.1](#861-conformance-declarations-and-identity)); compiler-intrinsic Contracts and the one negated `Self` clause are covered by [§8.7.1](#871-compiler-intrinsic-contracts).

```kimi
contract Describe
    func describe(self: ref/Self) -> string

struct Labeled<T is Describe>
    Self is Describe         // Labeled<T> conforms; nothing is derived from T is Describe.
    var value: T
    public func describe(self: ref/Self) -> string => self.value.describe()
```

```kimi
struct Shelf<T>
    public let item: T
    public init(item: T) => self.item = item@move
    public func pair<U is Copy>(self, other: U) -> (U, U) => (other, other)   // U is a slot of pair.
    public func copied(self) -> T
        T is Copy                // Valid: T is a slot of Shelf, not of copied.
        return self.item
    // public func twice<U>(self, other: U) -> (U, U)
    //     U is Copy             // Error: U is a slot of twice; write <U is Copy>.
    //     return (other, other)
```

### 8.2.2. Requirement expressions

`subject is requirement` is a compile-time test in Constraint Clauses and associated-Type declarations and specifications. It is never a runtime test and is not allowed in `#if` or `#case`; expressions use runtime `is` tests ([§13.6.4](13-operators-and-assignment.md#1364-runtime-is-tests)). Requirements combine with `and`, `or`, `not` and parentheses (grammar: `IsRequirement`, [§F.6](appendices/F-syntax-summary.md#f6-declarations)). After `is not` stands one requirement; a combination takes parentheses. An `and` or `or` that follows it at the same level is an error that names both groupings:

| Form | Meaning |
| --- | --- |
| `T is A and B` / `T is A or B` | `T` satisfies both / either. |
| `T is not (A or B)` | `T` satisfies neither. |
| `T is (not A) or B` | `T` does not satisfy `A`, or satisfies `B`. |
| `T is (not A and B)` | `T` does not satisfy `A`, and satisfies `B`: `not` binds first, as in an expression ([§13](13-operators-and-assignment.md)). |
| `T is not A or B` | Error: write one of the two forms above. |

A Requirement Test cannot be part of a Boolean expression such as `(T is A) and enabled`.

### 8.2.3. Type identity and identity premises

`X is U` with a complete Type `U` requires `X` and `U` to be the same Type. Identity is not conversion, subtyping, Copy or conformance; the known capabilities of identical Types are used through ordinary evidence.

**Identity premises.** In a scope, **Type identity** is the smallest relation that contains the grounds below and is reflexive, symmetric, transitive, closed under replacing a Type by an identical one inside any Type (a projection's subject and Contract arguments included) and closed under decomposition. The grounds are the available positive premises `X is U` naming complete Types (conjunction elimination and the enclosing declaration's inputs included), the Constraints and associated-Type requirements that `T is C` supplies ([§8.3.2](#832-proof-rules), [§8.5.3](#853-constraints-on-inherited-associated-types)), which apply to every projection a query needs however deep, whatever its spelling and identity path, and the bindings that projections select (Projections, below). A premise is a ground whether or not the obligations of the Types it writes (their formation and a projection's conformance evidence, [§8.5.2](#852-projections)) are proven; those obligations are judged in this identity, so a premise may help prove its own (`selfSupported` below). Atoms under `or` or `not`, bodies, calls, instantiations and obligations (such as the conformances of the Type being declared) are no grounds; a conforming Type's associated-Type specifications follow [§8.5.1](#851-declaration-and-specification). The scope is the constrained declaration, or the conformance scope and block of a conditional conformance ([§8.8.1](#881-conditions-and-implementation-blocks)); an associated-Type binding's scope is its path's head scope (Projections). All Type checking in the scope treats identical Types as one Type: a Contract fact about a Type is evidence for an identical one, also where that Type is constructed, but identity creates no conformance declaration or member, and lookup follows its own rules ([§3.4.3](03-types-and-values.md#343-reference-path-selection)). A Type parameter denotes the one Type its declaration binds, never a pattern. The meaning does not depend on the side, order, direction or spelling of premises (except whether a limit is reached, [§8.3.3](#833-recursion-and-finality), and how a name is written, where [§8.5.2](#852-projections) asks for it) or on the order of checks and queries, and a contradiction derives no other identity.

**Structure.** Before comparison, aliases, grouping, a redundant `owner/` and projections with a selected binding are interpreted by their rules, and names denote their bound declarations. Every Type has the form of one row:

| Form | Head | Components | Compared attributes |
| --- | --- | --- | --- |
| Primitive Type, Never | The Type | None | None |
| Nominal Type (struct, enum, library Type, nested Type, `Wrapping<T>`) | Its declaration, with the enclosing declarations | Its own and enclosing Type arguments, unused ones included | Origins (braces) |
| Tuple (Unit has none) | The element count | The elements | None |
| Fixed array `[N of E]` | Fixed array | `E` | The length, normalized ([§4.4.2](04-arrays-indexing-and-slices.md#442-formation-obligations-and-normalization)) |
| Semantics layer `k{o}/V` (`owner/V` is `V`) | `k` | `V` | `o` |
| Pair application `s{o}/V` | The one `k` of an admitted set of one Semantics; otherwise undetermined, and applications of one `s` share it | `V` | `o` |
| Common Function Type | The task slot's presence and the parameter count | The parameter and result Types | Origins: fixed ones, and the quantification structure (the number of quantified Origins and their occurrences in parameters and result, alone or in an intersection; neither their names nor the Names of the inputs change anything, nor whether a header or an omission makes them) |
| Function Item, concrete Closure | The function declaration, the Closure expression's occurrence | The Type arguments of the instantiation its identity includes | The instantiation's length arguments and Origins |
| Abstract Type: a Type parameter, a pair target, a Contract's `Self`, an unresolved projection | None | None | None |

A Type of any row but the last is a **constructed Type** (a struct's or enum's `Self` included); its **head** and **components** are its row's. Fields, captures and method sets are no components: Types of distinct declarations are never identical, whatever their structure, layout or values, and a Function Item or Closure is not identical with a common Function Type it converts to. An abstract Type has no head, and takes the form its binding, a projection's selected binding or its admitted set fixes. A pair application with an undetermined head differs in head from another form only when its admitted set ([§8.3.4](#834-semantics-admitted-set)) is disjoint from the other's outer Semantics (`owner` for a Type that is no Semantics layer); where the heads may agree, their components correspond, so a Refuted pair of components refutes the identity (Refuted, below), except that with `owner` admitted, `s/V` may be `V` itself and meets every form. An Origin quantified inside a Function Type corresponds only within it and is never identical with an outer Origin; whole Function Types may still be identical, keeping their quantification. The target of a runtime Contract view ([§8.12](#812-runtime-contracts)) has the Contract declaration as head and its Type arguments and published associated-Type bindings as components. Decomposition, Refuted, premise errors, cycles, collisions ([§8.9.1](#891-direct-conformance-collisions)) and overlap ([§7.4.3](07-functions-and-callable-values.md#743-matching-keys-and-overlap)) read this table; extraction ([§8.5.5](#855-inference)) follows its components only where §8.5.5 enters them.

**Decomposition.** Two constructed Types whose heads are known to be one and whose compared attributes are proven to agree are identical exactly when each pair of corresponding components is: `F<A1, …, An>` and `F<B1, …, Bn>` (components only) are identical if and only if each `Ai` is identical with `Bi`. This applies to premises, to identities obtained transitively and to the bindings projections take (Projections, below) alike; several identities of one Type all hold, none preferred, and a projection takes a binding only as Projections states.

**Compared attributes.** Decomposition creates no Origin relation, length equality or Semantics fact. Where two constructed Types are identified, their compared attributes and pair heads must agree by the declaration's available premises under each domain's rules (Origins [§15.6.5](15-ownership-and-lifetime-analysis.md#1565-judging-origin-relations), lengths [§4.4.2](04-arrays-indexing-and-slices.md#442-formation-obligations-and-normalization), Semantics [§8.3.4](#834-semantics-admitted-set)), never through that identity or what depends on it: `[4 of U]` and `[(2 + 2) of i32]` agree, giving `U is i32`, but `[N of U]` and `[M of i32]` for length slots give no `N = M`, and `ref{a}/U` and `ref{b}/i32` decompose only where `a` and `b` are proven equal, never by one `outlives`. Where a use in an executable body, or a Type that the body forms, has to prove an identity, that of a premise's subject and a Constraint's included, or the arguments of a Contract reference other than `Callable`, two corresponding Origins agree also as relations of that body ([§15.3.6](15-ownership-and-lifetime-analysis.md#1536-origin-inference), **Equalities of a local declaration or call**) if one of them is, or has as an operand, an inferred region of that body ([§15.6.5](15-ownership-and-lifetime-analysis.md#1565-judging-origin-relations)) that is no Borrow's own Origin. No other relation of a body makes two Origins agree, such as one between two finite Origins, or between a Borrow of a raw Place and `static`. The agreement proves that Constraint alone: it makes no two Types one and selects no path (Projections). It selects one of several conformances or a way of an `or`, and makes a conditional conformance available ([§8.8.2](#882-verification-and-use)), only where the two Origins are proven equal by the premises alone once each region in them is read as its candidate ([§15.3.6](15-ownership-and-lifetime-analysis.md#1536-origin-inference)); a block member's use asks P as a Constraint of that use. Unproven agreement is no disagreement: a query is Unknown, a premise an unproven requirement (below), judged over all the declaration's premises, never in written order. A premise whose truth varies by Semantics case is an unproven requirement too.

```kimi
contract Hold<E>
    func put(self: uniq/Self, e: E)
struct Box {origin c}
    Self is Hold<ref{c}/i32>
    public var v: ref{c}/i32
    public init(v: ref{c}/i32) => self.v = v
    public func put(self: uniq/Self, e: ref{c}/i32) => self.v = e
func store<B is Hold<E>, E>(b: uniq/B, e: E)
    b.put(e@move)
contract Same<E>
    func same(self: ref/Self, e: E) -> bool
struct Key {origin c}
    Self is Same<ref{c}/i32>
    public let v: ref{c}/i32
    public init(v: ref{c}/i32) => self.v = v
    public func same(self: ref/Self, e: ref{c}/i32) -> bool => self.v@follow == e@follow
func ask<B is Same<E>, E>(b: ref/B, e: E) -> bool
    return b.same(e@move)
func example()
    let one: i32 = 1
    let two: i32 = 2
    var b = Box.init(one@ref)
    store(b@uniq, two@ref)     // Valid: c is a region of b, which the body infers.
    let k = Key.init(one@ref)
    let r = ask(k@ref, two@ref) // Error: the Origins of one@ref and two@ref are two finite ones.
```

**Projections.** A projection `X.(C).A{o}` is identified by its subject, the associated-Type declaration, the bound defining Contract and its Origin arguments, never by inheritance path or name. Equal projections of identical subjects, Contract arguments and Origin arguments are identical, but identical projections identify neither subjects nor Contract or Origin arguments, and Contract arguments never decompose: `T is K<U>` and `T is K<i32>` are two conformances relating no `U` and `i32`. A projection of a constructed Type is the binding its path heads select, with its Type and Origin arguments substituted, and so is a projection of a subject identical with one; a constructed result takes part in decomposition. Each conformance path (explicit, inherited, through a parent Contract or conditional) has a **path head**: its conforming Type and bound Contract reference with the premises that decide what a Type is, the identity and Semantics atoms of the Type's Constraints and of the path's conditions, and with the Origin clauses of the Type's Constraints; an identity atom under `or` or `not` is such a premise as its connective states it, read in the head scope by [§8.3.2](#832-proof-rules)'s rules with the connective's other atoms Unknown, and never a ground. Its **head scope** has those premises and clauses, and its bindings are Types of it; its bound reference is a Type of the head scope of the Type's Constraints alone, which has only their identity and Semantics atoms and Origin clauses ([§8.6.1](#861-conformance-declarations-and-identity)). A path head selects its path for a projection whose subject and Contract reference match its conforming Type and bound reference with the path's parameters substituted, where its atoms hold: identity atoms in this identity and Semantics atoms by the admitted set ([§8.3.4](#834-semantics-admitted-set)). The Origin clauses of the head select nothing: they are the subject's formation, which is judged where the subject is written or inferred ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). The projection is the binding of a path so selected once no other path of the Type to the same Contract declaration **blocks** it, and stays unresolved while one does; a path blocks the projection unless it is excluded there, proven to agree with that path by [§8.9.2](#892-merging-paths-and-cycles)'s judgment, or resting (below). A path is **excluded** at a projection when [§8.9.1](#891-direct-conformance-collisions)'s collision test between the projection's subject and Contract reference and the path's conforming Type and bound reference, normalized in this identity in place of step 1's scope, proves non-collision, with the identity atoms of the path's head that are under no `or` or `not` as further equations and each abstract Type the test compares once the path's parameters are substituted (Structure), an unresolved projection included, taking part as one variable that every Type identical with it shares, never as a binding it might take. A path is also excluded where a Semantics atom of its head is Refuted there, and so is an inherited path once found ineligible ([§8.6.2](#862-inherited-conformance)). In the inference of a definition's associated Types, a path whose head there rests on a value held pending ([§8.5.5](#855-inference)) is **resting**: whether it meets the projection is decided on completed headers ([§8.6.3](#863-implementation-matching)); a head rests on such a value when a Type on either side of its comparison with the projection contains one (a Type that only binds a parameter of the path does not count), or contains a projection one of whose paths rests on one and each of whose paths not excluded there rests on one. A judgment that reads bindings to determine associated Types ([§8.5.5](#855-inference)), to prove two paths' agreement, to identify two bound references or to decide an inherited conformance's eligibility ([§8.6.2](#862-inherited-conformance)) uses every fact that does not depend on it and none that does ([§8.3.3](#833-recursion-and-finality)); whether conformances collide or are duplicates is decided on completed headers ([§8.6.3](#863-implementation-matching)) and never decides a projection. Identity reads declarations and the results of these judgments, never a judgment made at a use. The other atoms of the Type's Constraints and of the conditions (Contract, capability and Callable atoms) are judgments: they never select a binding or make two Types one in it. The conditions are proven only through a projection's conformance evidence ([§8.5.2](#852-projections)), and the Type's Constraints where its subject is formed ([§8.6.3](#863-implementation-matching)). A projection that no selected binding answers stays unresolved. Applications with different Origin arguments (`I.LentItem{a}`, `I.LentItem{b}`) are not identified unless the grounds bind them, as Iterator's `LentItem{_} is Item` does for every `a`. A pair target's identity never recovers its complete Type or outer Semantics.

**Refuted.** An identity is Refuted, even with unbound Type arguments, when at corresponding positions heads or compared attributes (constant lengths, quantification structures) are known and differ, when the identity of corresponding components is Refuted, or when one side is identical with a proper part of the other, unless it is reached only through pair applications whose admitted sets include `owner`. Refuted never comes from assuming the identity and finding a contradiction, an unresolved projection or a distinct Type parameter is never Refuted for looking different, and a negated compound identity never chooses which component differs.

**Cycles.** A **proper part** of a Type is a Type reached by one or more steps into the components of constructed Types (pair applications with an undetermined head included), up to identity, never into a projection's subject or arguments or a nominal Type's Fields. `T is U` with `U is T` identifies them; `T is Option<T>` is an error; `T is T.(C).X` and `T is Option<T.(C).X>` are not errors alone, but the latter is with `T.(C).X is T`. Recursive nominal layouts, recursive Contracts and self-dependent evidence follow their own rules.

**Premise errors.** A declaration's premises are an error in these cases:

| Error | Category | Example | Repair |
| --- | --- | --- | --- |
| Two Types they make identical have a Refuted identity, an Origin quantified in a Function Type carried out of it included | Language | `conflict` below | Remove a premise |
| A Type is identical with a proper part of itself | Language | `cyclic` below | Remove a premise |
| Compared attributes are not proven to agree | Proof (unproven requirement) | `otherView` below; different length slots | `a outlives b` and `b outlives a`; one length slot |
| Two applications of one associated Type, on identical subjects and Contract arguments, are identical for every Origin argument, their Origin arguments are not proven equal, and no equivalent of the associated Type covers both (**Equivalents**, below) | Proof (unproven requirement) | `EitherOrder` below | One Origin at both, as in `Out{a and b}`; `_` for an Origin parameter that the Type does not use |
| The truth varies by Semantics: unproven pair heads, a cycle only through pair applications whose admitted sets include `owner` | Proof (unproven requirement) | `s/U` with `ref{a}/i32` under `s is ref or uniq` | `s is ref`, `s is owner` |

Each is reported once, at the declaration where the premises causing it first meet: a Contract for what its Constraints alone cause, otherwise the constrained declaration (a function, a Type, a conditional conformance's scope or a conditional member), never again at uses. Other contradictory evidence is an Error only for a proposition obtained directly, that is, written in the declaration or stated by a Contract that one of its clauses names (`T is C`, with `C`'s inherited Constraints), or queried, that is, judged for a requirement that has to be Proven ([§8.3.2](#832-proof-rules)); one obtained directly is reported once, at the declaration where the premises causing it first meet, never again at uses, and one that is only queried is the failure of the judgment that queries it. Where the Constraints that `Self is C` supplies in a Contract `C`, its own and inherited ones ([§8.3.2](#832-proof-rules)), make `Self` identical with a constructed Type, and that Type's conformance to `C` is Refuted with `Self is C` itself held pending ([§8.3.3](#833-recursion-and-finality)), the declaration of `C` is a premise error of category Language. Where that conformance is Unknown, the declaration is no error, and what is open remains a proof that the uses of `C` need. A premise error shows the conflicting structure or cycle and the premises that linked it, an unproven requirement the missing requirement. Diagnostics and hover show Types as written and, where a judgment used identity, the identical Type it used and its source (a premise, a Constraint, decomposition or a resolved projection); which Type is shown has no meaning. A repair adding an Unknown identity as a premise has the precondition that it is not Refuted and causes no premise error, and guarantees that the requirement is Proven and that callers prove it ([§23.1.3](23-compiler-services.md#2313-repair-candidates)).

**Equivalents.** An **equivalent** of an associated Type is another Type, another application of it included, that the grounds make identical with it for every Origin argument: a Contract's `LentItem{_} is Item` makes `Item` an equivalent of `LentItem`, and `Out{origin o, origin p} is Both{o and p}` makes `Both{o and p}` one of `Out`. An equivalent covers two applications when, with the Origin arguments of each substituted, its Origins are proven equal. Only an associated-Type declaration or specification, and a Constraint Clause at an application for every Origin ([§8.5.4](#854-origin-parameters)), give an identity for every Origin argument; any other premise `X is U` gives one for the Origins that it names. So `C.(Iterable).IteratorType{a} is J` and `C.(Iterable).IteratorType{b} is J`, or `Out{a, b} is Out{b, a}`, may stand in a function for given `a` and `b`.

```kimi
contract Picker
    associate Out{origin a, origin b}

contract EitherOrder: Picker
    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}         // Error: o and p are not proven equal.

contract Together: Picker
    associate Both{origin k}
    associate Picker.Out{origin o, origin p} is Self.(Together).Both{o and p}   // Valid: Out{a, b} and Out{b, a} have one equivalent.

func walk<C is Iterable, J>(x: ref/C, y: ref/C) -> (J, J)
    C.(Iterable).IteratorType{x} is J
    C.(Iterable).IteratorType{y} is J       // Valid: x's and y's are two given Origins.
    return (x.iterate(), y.iterate())
```

```kimi
func same<T is Option<U> and Option<i32>, U>(value: U) -> i32
    return value                    // Valid: U is i32.

func conflict<T is Option<U> and Array<U>, U>(value: T) -> i32   // Error: two different nominal Types are identified.
    return 0

func otherView<T is ref{first}/U and ref{second}/i32, U>(first: ref/U, second: ref/i32, value: T) -> i32
    // Error: first's and second's Origins are not proven equal; a repair adds first outlives second and second outlives first.
    return 0

func independent<T is Source, U is Source>(left: T, right: U) -> i32
    T.(Source).Element is U.(Source).Element
    return 0                        // The Elements are one Type; T and U are not.

func cyclic<T is Option<U>, U is Option<T>>(value: T) -> i32   // Error: T would contain itself.
    return 0
```

```kimi
contract HasItem
    associate Item

contract Marker

struct Opt<A>
    Self is HasItem when A is Marker
        associate HasItem.Item is A

func selfSupported<V, W is Marker and Opt<V>.(HasItem).Item>(value: V) -> i32
    return 0   // Valid: the head selects A, so W is V, and W is Marker proves the evidence's V is Marker.

// T is HasItem is the projection's evidence; callers prove it, and with it the condition.
func throughEvidence<T is HasItem and Opt<V>, V>(item: T.(HasItem).Item) -> V
    return item@move               // Valid: T.(HasItem).Item is V.
```

```kimi
struct Leaf
    public var v: i32
    public init(v: i32) => self.v = v

struct Other
    public var v: i32
    public init(v: i32) => self.v = v

func needNotCall<F is not Callable<(X) -> i32>, X>(f: ref/F)
    ()

func distinct<s/T>(f: ref/((s/Leaf) -> i32))
    s is obj or rc
    needNotCall<(s/Leaf) -> i32, obj/Other>(f)    // Valid: the heads may agree, so the components Leaf and Other correspond, and they differ.

func undecided<s/T, r/U>(f: ref/((s/Leaf) -> i32))
    s is obj or rc
    r is obj or rc
    needNotCall<(s/Leaf) -> i32, r/Leaf>(f)       // Error: the heads may agree and the components agree, so the identity is Unknown.
```

## 8.3. Constraint proof

### 8.3.1. Propositions and outcomes

Generic checking proves Constraints only by the rules of this section, never by SAT solving, theorem proving, enumeration of Types or optimizer facts. Fully determined concrete conditions use Boolean evaluation. Callable effect bounds are not propositions ([§8.11.4](#8114-callable-effect-bounds)).

Requirement precedence applies first: `T is (A and B)` supplies `(T is A) and (T is B)`. Propositions are identified by bound Symbols and normalized complete Types, not spelling. Parentheses are transparent, `not not P` is `P`, and an identity of two constructed Types with one head is the conjunction of their compared attributes' agreement and their components' identities ([§8.2.3](#823-type-identity-and-identity-premises)); there is no other logical normalization.

| Outcome | Meaning |
| --- | --- |
| **Proven** | The rules establish the proposition. |
| **Refuted** | The rules establish its negation; absence of proof is not enough. |
| **Unknown** | Neither polarity is established. |
| **Error** | Invalid names, subjects or declarations, or contradictory evidence. |

Evidence comes from the declaration's input Constraints, built-in capability rules and verified conformances; environment directives supply none. An input Constraint is assumed in the body and proven at each use. A required Constraint succeeds only when Proven.

### 8.3.2. Proof rules

| Rule | Derivation |
| --- | --- |
| Exact assumption | An available `P` proves `P`; an available `not P` refutes it. |
| Conjunction | An available `P and Q` supplies both; `P and Q` is Proven when both are, Refuted when either is. |
| Disjunction | `P or Q` is Proven when either is (no evidence for the other), Refuted when both are. |
| Negation | `not P` exchanges Proven and Refuted. |
| Concrete judgment | Concrete Type-identity, Semantics, category and built-in capability tests, and the closed-world rule below. |
| Admitted set | A requirement on a pair binder is decided by [§8.3.4](#834-semantics-admitted-set). |
| Verified conformance | A verified explicit, conditional ([§8.8](#88-conditional-conformance)) or inherited ([§8.6.2](#862-inherited-conformance)) conformance supplies evidence once its implementations are identified and compatible ([§8.6.3](#863-implementation-matching)); effect bounds are checked separately ([§8.11.3](#8113-checking-and-use)). |
| Contract refinement | `T is C` supplies each ancestor conformance and `C`'s own and inherited Constraints, with `T` for `Self`; an associated-Type declaration's requirement is one of them (`associate X is R` in `C` supplies `T.(C).X is R`). It applies to every projection a query needs, whatever its spelling ([§8.2.3](#823-type-identity-and-identity-premises)). |
| Type and associated-Type identity | Proven when both sides are identical ([§8.2.3](#823-type-identity-and-identity-premises)), selected bindings included; Refuted as [§8.2.3](#823-type-identity-and-identity-premises) states, also with unbound Type arguments. Proof never searches members or chooses a Type. |
| Closed implication | `T is PrimitiveInteger` supplies `T is Position` ([§8.7.4](#874-primitiveinteger)). |
| Callable compatibility | `F is Callable<r', S'>` supplies each `F is Callable<r, S>` that it satisfies ([§8.10](#810-callable-constraints)). |
| Other cases | Unknown. |

A rule that requires each of several judgments, such as a declaration's clauses or the parts a capability reads, combines them as a conjunction. Error absorbs any result, except that in a conjunction an Error operand yields to the other operands when one of them is Refuted or Unknown: the conjunction fails under every repair of the Error. Otherwise a Refuted operand refutes a conjunction and a Proven one proves a disjunction despite Unknown operands. Negation applies to the result so combined: `not (P and Q)` with `P` Error and `Q` Unknown is Unknown, although `P` Refuted would have proven it. `P or Q` with `not P` does not prove `Q`: there is no case analysis or proof by contradiction. Evidence for both polarities of a proposition that is obtained directly ([§8.2.3](#823-type-identity-and-identity-premises)) or queried is contradictory evidence (Error).

**Closed world.** Unbound Types and unresolved prerequisites are never negative results. Absence of a conformance is Refuted only when every applicable path (declaration, inherited and conditional conformances, prerequisites) is complete and ruled out; a failed lookup proves nothing. A constructed Type with unbound arguments has only the paths its head declares or inherits, so when none of them can conform, as when `Option` declares no conformance to `Mark`, `Option<U> is Mark` is Refuted for every `U`. A primitive Type's conformances are fixed (intrinsic capabilities and built-in comparison, formatting, Position and arithmetic, [§13.3.3](13-operators-and-assignment.md#1333-arithmetic-contracts)), so its conformance to any other resolved Contract is Refuted.

```kimi
func pick<T is Copy or Describe>(value: T) -> T
    return value     // Error: Copy or Describe does not prove Copy, so value needs @move.
```

```kimi
contract Mark

func needNotMark<V is not Mark>(v: ref/V)
    ()

func refuted<T is Option<U> and Mark, U>(x: ref/T)   // Error: Option declares no Mark conformance, so Option<U> is Mark is Refuted for every U.
    ()

func closed<U>(x: ref/Option<U>)
    needNotMark(x)                    // Valid: Option<U> is not Mark is Proven for every U.
```

### 8.3.3. Recursion and Finality

**Recursion.** A conformance cannot use itself as evidence: an obligation revisited while it is being proven supplies no evidence, and no coinduction is assumed. So the verification of a conformance path takes as evidence only what is Proven with that verification itself held pending (**Finality**, below): never the path itself, at whatever arguments, except that for the formation of the Contract references of conformances each declared path whose `when` condition, if any, is Proven there counts. The Constraints that the formation of an associated-Type binding needs are no part of the verification: they are proven after the conformance holds ([§8.6.3](#863-implementation-matching)). The Origin conditions that conformances publish are read once per declaration ([§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins)). A conformance or a Type's conditions **rest on** another where a path to them, needed or not, leads to it, at whatever arguments, also through a denial. In what those that rest on each other or on themselves publish or owe for their evidence in the conformance scope, a path that leads back to one of them counts as one with remaining conditions ([§8.9.2](#892-merging-paths-and-cycles)), also where it is held pending or a conformance fails only by conditions required where such a path counts; what fails otherwise leads nowhere. While these sets are determined, an input Type gives by their evidence only what is owed whichever path holds and whatever such an input gives. They are the least sets, from none, that [§8.9.2](#892-merging-paths-and-cycles) then requires; every other reader uses them alone, also a definition that assumes such a Type ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). Recursive declarations alone are valid, recursive Contracts (below) excepted; structural analyses such as Owned use [§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins).

**Recursive Contracts.** A Contract `C` is **recursive** when `T is C` supplies ([§8.3.2](#832-proof-rules)), directly or through the Contracts so supplied, a Constraint that requires a Type to conform to `C`'s declaration, with any Type arguments, or to a Contract that refines it. No concrete Type can be proven to conform to such a Contract. It is a premise error of category Language ([§8.2.3](#823-type-identity-and-identity-premises)) at each recursive Contract, related to the Constraints that form its cycle. An identity, a requirement that stays under `or` or `not` ([§8.3.1](#831-propositions-and-outcomes)), a Constraint of a function requirement and one of a declaration that encloses a Contract are no such Constraint.

**Unbounded Types.** The **expansion** of a Type replaces each abstract Type in it by a constructed Type identical with it in the scope ([§8.2.3](#823-type-identity-and-identity-premises)), again inside each replacement, entering components and the Contract arguments of projections but never a projection's subject. An abstract Type identical with constructed ones is replaced by any one of them, chosen anew at each occurrence; one identical with none stays as it is. A Type has no finite expansion exactly where every choice goes on without end. Premises, a Contract's Constraints included, under which some Type has no finite expansion are a premise error of category Language, reported as [§8.2.3](#823-type-identity-and-identity-premises) states, or an unproven requirement where every unbounded expansion repeats only through pair applications whose admitted sets include `owner`. A Type identical with a proper part of itself is one case; another is a cycle through a projection's arguments that every choice enters, as in `T is Option<U.(K<T>).X>`. A cycle through a projection's arguments, with a finite expansion or without, refutes no identity ([§8.2.3](#823-type-identity-and-identity-premises)): two path heads may meet there, and their agreement is judged as anywhere ([§8.9.2](#892-merging-paths-and-cycles)).

**Limits.** Proofs and the closure of a declaration's premises are bounded by implementation-defined limits. Reaching one keeps every identity obtained before it, so the Proven and Error results it gave stand; only a Refuted or Unknown judgment that depends on the analysis that reached the limit becomes a resource failure ([§23.1.1](23-compiler-services.md#2311-categories)), never Unknown or Refuted. A resource failure counts as Unknown where the rules of [§8.3.2](#832-proof-rules) combine it, and a judgment depends on the analysis when some result the analysis could have given would prove it: `P and Q`, with `P` resting on the limit and `Q` Unknown independently of it, is Unknown, an unproven requirement, but `not (P and Q)` is a resource failure, as `P` Refuted would prove it. Reaching a limit on the number of premises of one scope, its enclosing scopes' and those that Contracts supply included, each counted once, is a resource failure of the declaration itself, whatever its judgments gave, since contradictory evidence ([§8.3.2](#832-proof-rules)) may lie beyond the limit. Such failures are reported once, naming the limit, for the declaration that reaches it, and the resource failures of declarations depending on it are related to that report ([§23.1.2](23-compiler-services.md#2312-reporting)). Whether a limit is reached never depends on the order of checks, but may depend on declaration names and, for the number of premises, on which of two identical Types a premise names; spelling matters in no other way.

**Finality.** A judgment uses every fact of the program that does not depend on that judgment, except that a short name in a list reads what [§8.5.2](#852-projections) leaves; the order in which an implementation checks declarations never changes the result, and no use or query changes what a declaration's premises supply ([§8.3.2](#832-proof-rules)). A fact that depends on its own judgment, directly or through other declarations, supplies no evidence, except as **Recursion** states; a fact depends on a judgment when it does not hold with that judgment's result held pending, whatever derivation an implementation records. Where proof is required, Unknown is an error (unproven requirement); it is never accepted or treated as Refuted. A generic definition is judged under its declared premises when it is checked; instantiation adds no semantic use condition and never repeats lookup or overload selection, and only layout and representation obligations depend on instantiation ([§8.15.3](#8153-concrete-layout-and-representation)).

```kimi
contract Keyed
    associate Key
contract Lister
contract ByRow: Lister
contract ByRank: Lister
struct Table<I, K>
    Self is ByRow when I is Keyed
    Self is ByRank when K is Keyed
struct Page<D is Lister>

struct Name {origin p}
    Self is Keyed                                               // Publishes p outlives static.
    associate Keyed.Key is ref{static}/ref{p}/i32
struct Late {origin p}
    Self is Keyed                                               // By Table's first way the proof returns to Late, so Name's condition counts.
    associate Keyed.Key is Option<Page<Table<Late{p}, Name{p}>>>
struct Chapter {origin p}
    Self is Keyed                                               // By Table's first way the proof returns to Chapter, so Name's condition counts,
    associate Keyed.Key is Option<Page<Table<Book{p}, Name{p}>>>
struct Book {origin p}
    Self is Keyed                                               // though Table's second way proves this without a condition.
    associate Keyed.Key is Option<Page<Table<Chapter{p}, Name{static}>>>

func only<K is Keyed>(k: Option<K>)
    _ = k@move
func good(late: Option<Late{static}>)
    only(late@move)               // Valid
func bad(late: Option<Late>)
    only(late@move)               // Error: the omitted Origin of Late is not proven to outlive static.
func bound(chapter: Option<Chapter>)
    only(chapter@move)            // Error: that of Chapter is not proven to outlive static.
```

```kimi
contract Tree
    associate Child is Tree                // Error: Child would have to conform to Tree again, without end.

contract Leaf
contract Outline
    associate Child is Outline or Leaf     // Valid: or supplies neither conformance.

contract Number: Addable<Self>
    Self.(Addable<Self>).Output is Self    // Valid: an identity. With `is Number`, Number would be recursive.

contract Entity
    associate Watcher is Store<Self>.Observer    // Valid: T is Entity belongs to Store, not to Observer.
struct Store<T is Entity>
    public contract Observer
```

```kimi
contract Keyed<K>
    associate Entry

func grow<T is Option<U.(Keyed<T>).Entry>, U is Keyed<T>>(value: ref/T) -> ()   // Error: T has no finite expansion.
    ()
```

### 8.3.4. Semantics admitted set

The Semantics premises at a point give the **admitted set** of a pair binder `s`: a Semantics name contributes itself and a category its members ([§3.3](03-types-and-values.md#33-semantics)); `and`, `or` and `not` are intersection, union and complement over the nine Semantics; separate clauses intersect; without premises all nine are admitted. A Semantics premise on an abstract Type that identity ([§8.2.3](#823-type-identity-and-identity-premises)) makes one with the original `s/T` is a premise on `s`; an identity with a constructed Type gives `s` none ([§8.2.3](#823-type-identity-and-identity-premises), **Compared attributes**). `s is R` is Proven when the admitted set lies within the members of `R`, Refuted when they are disjoint and Unknown otherwise. An empty set alone is no error; over it, each requirement on `s` that is obtained directly or queried ([§8.2.3](#823-type-identity-and-identity-premises)) is Error, even one that a premise states word for word. The admitted set decides every Semantics requirement, including pair evidence, following ([§13.5.5](13-operators-and-assignment.md#1355-follow)), `Weak<S>` over a pair ([§3.2.2](03-types-and-values.md#322-weak-references)) and Origin braces on a pair binder ([§15.3](15-ownership-and-lifetime-analysis.md#153-origin-schemas-names-and-relations)).

```kimi
func peek<s/T>(value: s/T) -> i32
    s is object                         // Admitted set {obj, rc, arc}.
    let view: objref/T = value@objref   // Valid: pair evidence for T.
    return 0
```

## 8.4. Contracts

### 8.4.1. Contract declarations

A **Contract** is a Declaration Container declared with `contract` that defines a capability through function requirements, Property requirements, associated Types and Constraints, with no implementations or storage. `Self` denotes the conforming Type. Contracts are static; runtime Contract Views are [§8.12](#812-runtime-contracts). A Contract may declare Type parameters (not Origin or length parameters), each with a requirement on the slot where it has one ([§8.2.1](#821-constraint-clauses)), and inherits its enclosing environment ([§6.1.3](06-declarations-and-containers.md#613-inherited-environments-and-declaration-references)). `Indexable<isize>` and `Indexable<string>` are distinct bound Contract references ([§8.6.1](#861-conformance-declarations-and-identity)).

```kimi
contract Source
    associate Element
    func read(self: ref/Self) -> Element

contract Sized
    property count: i32 has get

contract SizedSource: Source, Sized
    func reset(self: uniq/Self) -> ()

contract Indexable<Key>
    associate Element
    func index(self: ref/Self, key: ref/Key) -> ref{self}/Element
```

### 8.4.2. Function requirements

A function requirement has a Name, optional generic parameters, an optional Origin header ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), an optional task slot ([§24.2.1](24-suspension-and-asynchronous-tasks.md#2421-form)), typed parameters (receiver shorthand: [§7.3](07-functions-and-callable-values.md#73-receivers)) and an optional result Type; an omitted result is Unit. With a receiver it is an instance function, otherwise a Type function. An optional indented region after the header holds its own Constraint Clauses that stand on no slot ([§8.2.1](#821-constraint-clauses)), Origin clauses ([§15.3.3](15-ownership-and-lifetime-analysis.md#1533-declaration-attached-relations)) and effect clauses ([§8.11.1](#8111-declarations)), with subjects rooted in its own or the Contract's generic parameters ([§7.5](07-functions-and-callable-values.md#75-function-constraints)). The requirement's Constraints, on its slots and here, are premises for compatibility ([§8.6.3](#863-implementation-matching)), not added to the implementation.

- Same-name requirements with receivers in one Contract, inherited ones included, share one receiver shape ([§7.3](07-functions-and-callable-values.md#73-receivers)); all same-name requirements share one task-slot shape ([§24.2.3](24-suspension-and-asynchronous-tasks.md#2423-not-a-parameter-one-shape-per-function-group)).
- Requirements allow the `!` boundary ([§7.2](07-functions-and-callable-values.md#72-parameters)) but no defaults. A call through a requirement supplies every ordinary argument under the requirement's name-omission permissions.
- Requirements take no access modifiers ([§9.4.6](09-names-signatures-and-access.md#946-conformance-accessibility)). Property requirements use `has` ([§11.9](11-properties.md#119-contract-property-requirements)).

```kimi
contract Factory
    func create<T is Copy>(value: T) -> Self
```

### 8.4.3. Refinement

`contract C: A, B` refines each parent, given as a bound Contract reference ([§9.7.1](09-names-signatures-and-access.md#971-bound-container-paths)) found by the Contract Reference role ([§9.2](09-names-signatures-and-access.md#92-namespaces-and-lookup-roles)), as in `contract UniqIndexable<Key>: Indexable<Key>`, and inherits its requirements, associated Types and Constraints. Parent order gives no priority, and cycles are errors. Inside a Contract, a clause `Self is C` is an error for every Contract `C`; a user Contract, or a compiler-intrinsic one other than Callable, is listed as a parent instead (Callable and `Self is not ObjectPayload`: [§8.7.1](#871-compiler-intrinsic-contracts)). Conformance to a child entails every ancestor, with `Self` the final conforming Type. A child may add but never remove or weaken. Paths to one ancestor declaration with equal bindings give one requirement ([§8.9.2](#892-merging-paths-and-cycles)); independent same-named declarations stay distinct, and one implementation may satisfy several.

A refinement is an error when its requirements can neither coexist as separate implementations ([§8.6.3](#863-implementation-matching), [§9.1](09-names-signatures-and-access.md#91-signatures)) nor be satisfied by one implementation. Labels alone never distinguish overloads, and different result Types alone prove no conflict, since result compatibility ([§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility)) applies. Unknown proves no conflict.

## 8.5. Associated Types

### 8.5.1. Declaration and specification

An associated Type denotes a complete Type. Binding, projecting or expanding it neither rebinds its Origins nor supplies `static`. `associate` declares one in a Contract and specifies one in a conforming Type, always with `is`:

| Form | Meaning |
| --- | --- |
| `associate Element` | Declares it in a Contract; in a conforming Type it is an error (use `is`). |
| `associate Element is R` | In a Contract, declares it with requirement `R`. In a conforming Type, specifies or constrains the uniquely named associated Type. |
| `associate C.Element is R` | Specifies or constrains the one declared by `C`. |
| `associate LentItem{origin step} ...` | With Origin parameters ([§8.5.4](#854-origin-parameters)). |

In a conforming Type, `associate C.X is R` specifies `X` when conjunction elimination ([§8.3.2](#832-proof-rules)) of `R` yields a Type-identity atom; otherwise it leaves `X` to be specified elsewhere or inferred ([§8.5.5](#855-inference)). In both cases the completed Type must satisfy all of `R`. A specification's identity atoms and the identity Constraints of the Contract and its ancestors are premises only for determining the conforming definition's undetermined associated Types ([§8.5.5](#855-inference)), decomposition included ([§8.2.3](#823-type-identity-and-identity-premises)); any other consequence, an identity between Types without an undetermined associated Type (two inputs, or an input and a concrete Type), is an obligation of the conformance, checked and never assumed. Each associated Type of a conformance is determined uniquely on each path by specifications, identity Constraints, inherited bindings or inference, as one Type of the path's head scope ([§8.2.3](#823-type-identity-and-identity-premises)): a specification denotes the Type it names there, and decomposition and inference's comparison and extraction of evidence ([§8.5.5](#855-inference)) read that scope's identity, with the path's frozen premises and the bindings that projections select, never the block's or the Type's judgments, which govern only the block's members and the Type's uses; one left undetermined is an error.

**Qualification.** `C` in `associate C.Element` is a direct or inherited conformance or an ancestor of one, with its Type arguments. The unqualified form is valid only when one associated Type with that name is available across the Type's conformances, inherited ones included ([§8.6.2](#862-inherited-conformance)), and their ancestors (paths to one declaration with equal bindings count once, [§8.9.2](#892-merging-paths-and-cycles)); `C<i32>.Element` and `C<i64>.Element` need qualifiers when both are available and [§8.5.2](#852-projections) leaves both.

```kimi
contract Destination
    associate Element

struct Pipe
    Self is Source
    Self is Destination
    associate Source.Element is i32
    associate Destination.Element is string
    public func read(self: ref/Self) -> i32 => 42

struct A
    Self is Source
    associate Source.Element is i32 and Copy   // Specifies i32; Copy is checked.
    public func read(self: ref/Self) -> i32 => 0

struct B
    Self is Source
    associate Source.Element is i32 or i64     // Leaves Element to inference; the result must be i32 or i64.
    public func read(self: ref/Self) -> i64 => 0
```

```kimi
contract Wrapped
    associate Inner
    associate Outer is Option<Inner>

struct Number
    Self is Wrapped
    associate Wrapped.Outer is Option<i32>     // Valid: decomposition determines Inner as i32.

contract Holder
    associate Item

struct Pack<T>
    Self is Holder
    associate Holder.Item is Option<T> and Option<i32>  // Error: T is i32 is an obligation that cannot be proven.
```

```kimi
contract Part
    associate Y

contract IntPart: Part
    Self.(Part).Y is i32

struct Held<A is Part>
    Self is Holder when A is IntPart
        associate Holder.Item is i32           // Item is i32 wherever the head selects Held<A>.

struct Kept<A is Part>
    Self is Holder when A is IntPart
        associate Holder.Item is A.(Part).Y    // Item is A.(Part).Y: i32 only where A is IntPart is proven.
```

Inside both blocks `i32` and `A.(Part).Y` are one Type, but a specification is read in its head scope, where `A is IntPart` is a judgment: under `V is Part`, `T is Holder` and `T is Held<V>`, `T.(Holder).Item` is `i32`; with `T is Kept<V>` instead it is `V.(Part).Y`.

### 8.5.2. Projections

`T.(C).Element` is the associated Type of `T`'s conformance to the bound Contract reference `C`; `T.(C).LentItem{a}` applies Origin arguments. Outside a list, below, `T.Element` is valid outside a Contract only when the associated Type is unique under the available Constraints, and inside a Contract a short name means its own or inherited one. `C` is found by the Contract Reference role ([§9.2](09-names-signatures-and-access.md#92-namespaces-and-lookup-roles)), and `T.C.Element` is an ordinary path. Conformance evidence is required and never found by name search: `T is C` must be Proven where the projection is written, by any rule of [§8.3.2](#832-proof-rules) (a premise, a refinement or a verified conformance, a conditional one proving its conditions, [§8.8.2](#882-verification-and-use)), and the evidence never decides which Type the projection is ([§8.2.3](#823-type-identity-and-identity-premises)). Once Proven, it also proves `C`'s own and inherited Constraints ([§8.3.2](#832-proof-rules)), so the projection does not query them again; the qualifiers and arguments written in `C` are judged as in any other path ([§9.7.1](09-names-signatures-and-access.md#971-bound-container-paths)). The base may be a Core, a parameter, `Self` or another projection. A projection is a Type that keeps its Semantics. A function's Constraints apply to the projections of its signature ([§7.5](07-functions-and-callable-values.md#75-function-constraints)). Distinct successful interpretations are ambiguous.

**In a list** (the Constraints of a declaration or of a `when` condition, the parents, Constraints and `associate` lines of a Contract, the conformances of a Type; each part of an `and` is a member; a signature and a conforming Type's `associate` line are in no list) a short name means the one associated Type of that name that is left when every member that writes the same short name of an identical Type, at any depth, is left out, with all that only those supply or that names what only those supply, and so on. The declaration itself and those around it supply as always.

```kimi
contract Held<V>
    associate Key

contract Table<K, V>: Held<V>
contract Store: Held<i32>, Table<Self.Key, bool>    // The Key of Held<i32>; Table writes the name.
contract Lone: Table<Self.Key, i32>                 // Error: only the member that writes the name supplies it.
contract Long: Table<Self.(Held<i32>).Key, i32>     // Valid; so is a list with Held<i32> in it.
```

```kimi
func readOne<T is Source>(source: ref/T) -> T.(Source).Element
    return source.read()

func readInt<T is Source>(source: ref/T) -> i32
    T.(Source).Element is i32
    return source.read()
```

### 8.5.3. Constraints on inherited associated Types

A child Contract may constrain an inherited associated Type with `Self.(C).Element` for an ancestor `C`, or with a short name ([§8.5.2](#852-projections)); this creates no new Type. It may refine an inherited family with `associate Parent.LentItem{origin a} is E`, which holds for every `a` in the parent's domain; when `E` does not use the parameter it is written `_`, as `Iterator` does with `associate LendingIterator.LentItem{_} is Item` ([§22.2.1](22-core-execution-and-foreign-functions.md#2221-iterator-contracts)). A Contract may also constrain a deeper projection of `Self`, such as `Self.(A).X.(B).Y is Copy` in a Contract `A` that declares `associate X is B`: each step needs the conformance evidence of [§8.5.2](#852-projections), and the Constraint, a condition on the conforming Self, is an implementation requirement ([§6.1.4](06-declarations-and-containers.md#614-constraint-roles)) that `T is A` supplies ([§8.3.2](#832-proof-rules)). Loan independence is checked separately ([§15.6.3](15-ownership-and-lifetime-analysis.md#1563-reborrowing-and-region-splitting)).

```kimi
contract OrderedSource: Source
    Self.(Source).Element is Equatable

contract IntSource: Source
    Self.(Source).Element is i32    // Conformances need not repeat the binding.
```

### 8.5.4. Origin parameters

An associated Type may declare **Origin parameters** in braces, as in `associate LentItem{origin step}`. Their scope is the declaration's right-hand side, formation Type and attached clauses, not sibling requirements; a method signature applies the family to its own Origins, as in `Self.LentItem{self}`. Names follow [§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification).

**Application.** In Type context, `LentItem{a}` substitutes Origin entries ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces)) positionally and denotes an ordinary complete Type; an intersection needs no grouping, as in `LentItem{a and b}`, and an entry may declare its Origin where the position permits it, as `View{origin k}` in a local's annotation. Counts must match. A declaration's braces hold only `origin` declarations. A specification, in a conforming Type or a refining Contract, repeats the parameter count with `origin` declarations, and writes `_` for each parameter that its right-hand side and clauses do not use, as `Iterator` does with `associate LendingIterator.LentItem{_} is Item`; in a specification a declared parameter that they do not use is an error. Its parameter names correspond to the requirement's parameters by position, and renaming them does not change the Contract. An unapplied family, `_` in any other application than one for every Origin (below) and omitted arguments are errors, and an unapplied family is neither a Type argument nor aliasable. Braces after an associated Type without Origin parameters are an error ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces)). The applied Type gets the ordinary variance, shortening and Reborrow checks.

**For every Origin.** On the projection chain of a Constraint Clause's subject ([§8.2.1](#821-constraint-clauses)), in a `when` list too, an application may stand for every Origin. Each of its entries is then `_` or `origin x`, as in a specification, and an Origin of its own: `M.(Cell).G{_} is Slot<E>`, `C.(UniqIterable).IteratorType{origin x}.(Iterator).Item is uniq{x}/i32`. A declared name is visible in its clause alone ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)); one that the rest of the clause does not use is an error. The clause states its whole requirement, `not` and `or` included, at every such Origin that the formation conditions of these applications admit, and owes none of these conditions. As a premise it holds at each of these Origins, as a specification in a refining Contract does ([§8.5.3](#853-constraints-on-inherited-associated-types)); in a Contract, `Self.(C).G{_} is R` states what `associate C.G{_} is R` states, and what follows holds of both. Of each such Origin its proof knows only which Origins have to outlive it by these conditions, never that it outlives one that is not of these applications, and no inferred Origin of the use takes one of them as its value or bound. Where the clause states a conformance or an identity, by itself or as a part of an `and`, what the other Types in it need of these Origins ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)) is neither proven beside it, by a use or by the declaration that writes it, nor assumed by a definition, and two such needs together give no relation of other Origins (`k outlives x` and `x outlives j` none of `k` and `j`); what they need of other Origins alone, and what a nested signature in them needs ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), stays as there. Behind `or` and `not`, at any depth, the declaration that writes the clause proves it from these conditions.

**Formation conditions.** The Contract and the declaration's attached Origin clauses, such as `source outlives a`, fix the domain ([§15.3.3](15-ownership-and-lifetime-analysis.md#1533-declaration-attached-relations)). A fixed right-hand side publishes its well-formedness: for `associate View{origin a} is ref{a}/E`, the Origins in OwnedOrigins(E) outlive `a` ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). A capability requirement fixes no Type, but may end with a **formation Type** `for Type`, which publishes the formation conditions of `Type`, as in `associate IteratorType{origin source} is LendingIterator for ref{source}/Self`; `Type` must be provable from the enclosing Constraints. Without right-hand side or conditions, every Origin the Contract allows is admitted.

A use proves the substituted conditions; a pair layer publishes its outer-Origin conditions only in its binder's cases with an outer Origin ([§8.1.2](#812-pair-reconstruction-and-origin-annotations)). An implementation proves the remaining conditions that involve the family's Origin parameters after binding its right-hand side and cannot add call conditions; the others belong to the conformance ([§8.6.1](#861-conformance-declarations-and-identity)). Origin parameters create no Loan and have no runtime representation.

```kimi
contract Lender<E>
    associate View{origin a} is ref{a}/E
    associate LentItem{origin step} for uniq{step}/Self
    func lend(self: uniq/Self) -> Self.LentItem{self}
    // func bad(self: ref/Self) -> Self.LentItem   // Error: the family is unapplied.
```

### 8.5.5. Inference

A struct or enum conformance may omit an associated Type that an identity Constraint of the Contract or of an ancestor determines ([§8.5.1](#851-declaration-and-specification), [§8.5.3](#853-constraints-on-inherited-associated-types)), with or without Origin parameters, and any other one without Origin parameters, which inference completes from the declared result of an implementation. Inference never runs at instantiation, and an inferred binding is the same contract as an explicit one that writes the inferred Type.

**Frozen premises.** Each conformance path's premises are frozen first: its specifications, the identity Constraints of its Contract and ancestors, its inherited bindings and their consequences ([§8.3](#83-constraint-proof)), decomposition included as far as [§8.5.1](#851-declaration-and-specification) makes them premises. Only premises valid throughout the path count; premises of one requirement or implementation never determine a binding. An associated identity is the conforming Type, the associated declaration and the bound defining Contract; equal names do not establish it, and an identity conditional on one path is not unconditional on another. Fixed identities substitute forward: Iterator's `LentItem{_} is Item` exposes `Item`.

The current definition is one struct or enum with its conformances; nested definitions are separate. No value inferred for it enters its frozen premises. A value inferred for another definition may be used, as far as the next sentence lets it, as soon as that value is determined, without waiting for the other definition's remaining values. A result is evidence for a value of the current definition only if it still determines that value with every value inferred in the current definition held pending, and with them every value of another definition, inferred or written, whose determination needs one of these; acceptance never depends on how a derivation was recorded. Held pending, a value is still the Type of its projection ([§8.2.3](#823-type-identity-and-identity-premises)): what is written or inferred as `PB.(Q).Y` is that one Type, whatever `Y` is, and this identity determines no value.

**Identification.** Each requirement's implementation is identified once by the key of [§8.6.3](#863-implementation-matching) under the frozen premises, never filtered by result, Origins, Constraints or Effects. The outcome is **pending** when some candidate's key comparison depends on a missing associated Type of the definition; otherwise it is **unique**, **missing** or **ambiguous**. Only a unique match supplies evidence. After completion, only pending identifications are identified again, for compatibility only; missing and ambiguous ones are final. Function results supply evidence, `index` and `indexUniq` among them; Property and accessor results supply none. The implementation's result is its declared result, or Unit when omitted. Bodies, call sites and instantiations supply nothing.

**Extraction.** The results, normalized in the path's head-scope identity with its frozen premises and the bindings that projections select ([§8.2.3](#823-type-identity-and-identity-premises)), are traversed only along structure leading to missing associated Types: a missing position takes the complete implementation Type (a whole Function Type included); same nominal constructions and Tuples follow corresponding arguments; fixed arrays follow elements only when lengths are already equal; concrete Semantics layers follow the same layer. Function Types, unresolved projections and unresolved Semantics applications are not entered. The extracted Type keeps everything, including Origins, and every binder in it must be valid in the conformance scope: a method's generic parameter, per-call Origin or elided receiver Origin makes it unusable. Other result parts get ordinary compatibility; there is no Origin solving, conversion, Copy judgment or search for a capable Type.

**Completion.** Evidence from another path is usable when the destination's premises prove the source's premises. All usable evidence for an identity must be one complete Type of the path's head scope, which becomes the binding; differing Types, including differing Origins and Types that only a judgment of the block or the Type makes one, are an error, and no evidence needs an explicit specification. Then all ordinary checks apply ([§8.6.3](#863-implementation-matching)); a compatibility failure never reselects. Explicit bindings keep ordinary result compatibility (under `longer outlives shorter`, `ref{longer}/T` satisfies a binding `ref{shorter}/T`), but inference never finds such a Type. Inherited bindings are not inferred again ([§8.6.2](#862-inherited-conformance)). Acceptance never depends on an inference work budget; exhausting a limit is a resource failure ([§23.1.1](23-compiler-services.md#2311-categories)).

```kimi
struct NumberSource
    Self is Source
    public func read(self: ref/Self) -> i32 => 42   // Infers Source.Element is i32.

contract P
    associate X
    associate Z
    func x(self: ref/Self) -> Self.X
    func z(self: ref/Self) -> Self.Z

contract Q
    associate Y
    associate W
    func y(self: ref/Self) -> Self.Y
    func w(self: ref/Self) -> Self.W

struct PA
    Self is P
    public func x(self: ref/Self) -> PB.(Q).Y => 0   // PA.X is i64, from PB.Y.
    public func z(self: ref/Self) -> i32 => 0

struct PB
    Self is Q
    public func y(self: ref/Self) -> i64 => 0
    public func w(self: ref/Self) -> PA.(P).Z => 0   // PB.W is i32, from PA.Z.
```

```kimi
contract Two
    associate Z
    func a(self: ref/Self) -> Z
    func b(self: ref/Self) -> Z

struct Mixed<A is IntSource>
    Self is Two                                     // Error: Z's evidence is A.(Source).Element and i32, one Type only under A is IntSource.
    public func a(self: ref/Self) -> A.(Source).Element => $abort("unused")
    public func b(self: ref/Self) -> i32 => 0

struct Fixed<A is IntSource>
    Self is Two
    associate Two.Z is i32                          // Valid: a's result is compatible with i32 in the conformance scope.
    public func a(self: ref/Self) -> A.(Source).Element => $abort("unused")
    public func b(self: ref/Self) -> i32 => 0
```

## 8.6. Conformance

### 8.6.1. Conformance declarations and identity

In a Type declaration, `Self is C` declares conformance to `C` (compiler-intrinsic Contracts: [§8.7.1](#871-compiler-intrinsic-contracts)); same-named members alone never do.

**Conformance Identity** is the pair of the complete conforming Type and the bound Contract reference: the Contract declaration together with the bindings of its own Type arguments and of its enclosing declarations, normalized in the head scope of the Type's Constraints alone with the bindings that projections select ([§8.2.3](#823-type-identity-and-identity-premises)), so a judgment never makes two references one. Two bound references of a Type are one once proven identical there, by a judgment that uses every fact not depending on it ([§8.3.3](#833-recursion-and-finality)); this decides Qualification ([§8.5.1](#851-declaration-and-specification)) and merging paths ([§8.9.2](#892-merging-paths-and-cycles)). Duplicates and collisions compare completed headers ([§8.6.3](#863-implementation-matching), [§8.9.1](#891-direct-conformance-collisions)); two references neither proven identical there nor told apart by [§8.9.1](#891-direct-conformance-collisions) steps 2 and 3 may collide, those included that differ only in a Function Type's quantification structure ([§8.2.3](#823-type-identity-and-identity-premises)). `Self is Multipliable<f64>` and `Self is Multipliable<Vec2>` are two conformances. Associated-Type bindings do not distinguish conformances, and an explicit conformance and one implied by refinement with the same bound reference are one conformance; a redundant explicit one is allowed. Contract identity ([§6.1.2](06-declarations-and-containers.md#612-container-fragments)) identifies declarations only. Equal bound references of one Type are duplicates, whatever their conditions; other direct conformances to one Contract declaration follow [§8.9.1](#891-direct-conformance-collisions).

An unconditional conformance of a generic Type is verified at definition for every binding its Constraints allow (conditional: [§8.8](#88-conditional-conformance)). Its associated-Type bindings and requirement-to-member mappings are fixed at definition. Instantiations never revalidate or reselect them. Ancestor conformances and mappings are verified. A conformance generates no implementations except intrinsic derivations ([§8.7.1](#871-compiler-intrinsic-contracts)) and Property witness bridges ([§11.9.2](11-properties.md#1192-standard-access-witnesses)). Calls through the Contract use the mapping and the bindings that the conformance fixes, never a lookup at the caller or after instantiation. There is no external registration, replacement conformance or default implementation.

**Origin conditions.** A conformance, unconditional or conditional, publishes the remaining Origin well-formedness conditions of its bound Contract reference, including its Type arguments, and of its associated-Type bindings, whether explicitly specified or inferred. On each path of a conformance ([§8.9.2](#892-merging-paths-and-cycles)), the conditions of a binding are those of the Type that each specification serving that path ([§8.8.3](#883-parent-contracts)) and each identity Constraint of the Contract that the path reaches writes for it, with the bindings that it names substituted and before other projections are resolved ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)); those of an inferred binding are those of the Type that the inference gives. A conformance also publishes the conditions of every other Type that its Contract writes in a parent reference, at an associated Type or in a Contract-wide clause, with `Self` and the Contract's Type parameters replaced, except those on an associated Type's own Origin parameters ([§8.5.4](#854-origin-parameters)): the Contract and the verification of the conformance assume them, and each use of the conformance proves them; where a generic definition uses it by a premise, they are conditions of that definition ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). In each Type that a conformance publishes for, the conditions of a nested signature's result are published like those of any other part, except those that the well-formed inputs of the nested signatures around it give; a condition on a per-call Origin must follow from these inputs ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)). What the inputs need stays a premise of their signature ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). It also publishes the substituted Origin conditions of every other conformance that its verification uses as evidence, one that a premise supplies included: for its condition `P` ([§8.8](#88-conditional-conformance)), for the Constraints and associated-Type requirements of its Contract ([§8.3.2](#832-proof-rules)), for the requirements that its own associated-Type specifications add ([§8.5.1](#851-declaration-and-specification)), for the Constraints of the declarations that enclose that Contract, for the parts of a derived Copy ([§3.5.2](03-types-and-values.md#352-copy-capability)), for the Constraints of its implementations, and for the `when` condition of the block that holds each of these, also where that block belongs to another conformance ([§8.6.3](#863-implementation-matching)). Where only the conditions of the evidence for a requirement's premises, and not the inputs of a nested signature around it ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)), prove an Origin relation that the comparison of an implementation with that requirement needs ([§8.6.3](#863-implementation-matching)), the conformance publishes that relation, not the conditions that prove it. Where that relation names an Origin `u` of the requirement, which no use can state, a relation of the conforming Type's Origins that these conditions prove is published in its place: for `a outlives u`, that `a` outlives the meet ([§15.2.2](15-ownership-and-lifetime-analysis.md#1522-ordering-and-intersection)) of the Type's Origins that are proven to outlive `u` without a relation that this rule publishes, or `static` where there is none; for `u outlives b`, that each Origin of the Type that `u` is so proven to outlive, and that these conditions prove to outlive `b`, outlives `b`. So where the evidence needs `a outlives static` and the implementation `a outlives u`, `a outlives static` is published. Of that evidence, only the paths available in that verification count ([§8.9.2](#892-merging-paths-and-cycles)), never one that only a later use's Type arguments would prove. Any other condition on an Origin of the requirement is not published: it must be proven in the conformance scope ([§8.8.2](#882-verification-and-use)). `P` and the Type's Constraints are premises there, so what their evidence needs is owed by each use alone. The Origins of a requirement are those that its signature introduces, declared or omitted, and the OwnedOrigins ([§15.2.3](15-ownership-and-lifetime-analysis.md#1523-static-and-owned)) of a Type that contains a Type parameter of the requirement, also where a Constraint makes such an Origin one of the conforming Type's arguments. A Type parameter that a Constraint fixes to a Type of the conformance, as `V is Self.E` does, stands for that Type here; an Origin that the signature introduces stays the requirement's in it. These conditions belong to the conformance and do not become well-formedness conditions of the conforming Type. Conditions involving an associated Type's own Origin parameters follow [§8.5.4](#854-origin-parameters). Closed conditions remain definition-time obligations ([§15.3.3](15-ownership-and-lifetime-analysis.md#1533-declaration-attached-relations)).

Every use of conformance evidence, directly or indirectly, must establish its substituted Origin conditions as Origin relations ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). This applies also to inherited conformances and paths through parent Contracts. Multiple paths to the same conformance contribute the obligations determined by [§8.9.2](#892-merging-paths-and-cycles). Using a conformance also uses the conformances to its Contract's ancestors, at the bound references that the Contract's header writes, and establishes their conditions. A declaration that publishes these obligations publishes their conjunction. Using a conformance as evidence includes using it to establish a compiler-intrinsic capability ([§8.7.1](#871-compiler-intrinsic-contracts)) or to satisfy a condition on that capability, even when the operation invokes no Contract member and names no associated Type. These conditions do not participate in conformance identity, path selection, associated-Type binding selection or applicability. Where selection is involved, they are judged after selection and never cause reselection.

A member does not acquire these conditions as premises merely by being declared in the conformance's implementation block. The verification of a conformance assumes them, since every use establishes them: where an implementation is compared with its requirement ([§8.6.3](#863-implementation-matching)), and where a binding proves the conditions of [§8.5.4](#854-origin-parameters). Each path of a conformance publishes the conditions of its own bound reference and of the associated Types that the Contract it reaches declares or inherits, as the specifications serving that path write them, and is verified under all that it publishes itself, never under what only another path gives; and what a Contract declares or states is verified under the conditions of the path to that Contract, never under a child's: the Type that a binding writes under those of the Contract that declares the associated Type, the evidence for a requirement under those of the Contract that states the requirement, also on a parent's associated Type. What the evidence of a conformance adds may differ by path ([§8.8.3](#883-parent-contracts), [§8.9.2](#892-merging-paths-and-cycles)).

```kimi
contract C

struct Twice<T>
    Self is C
    Self is C when T is Copy        // Error: the same bound reference twice.
```

```kimi
contract Maker
    associate Item
    func mk(self: ref/Self) -> Self.Item

struct Two {origin a, origin b}
    Self is Maker                                          // Infers Item; the conformance publishes a outlives b.
    public let x: ref{a}/i32
    public let y: ref{b}/i32
    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None

func use<T is Maker>(t: ref/T) -> i32
    let m = t.mk()
    return 0

func held(p: ref/i32, q: ref/i32, s: ref/Two{a: p, b: q}) -> i32    // Valid: Two's own well-formedness needs no relation.
    return 0

func unproven(p: ref/i32, q: ref/i32, s: ref/Two{a: p, b: q}) -> i32
    return use(s)                                          // Error: the call uses Two's conformance, and p outlives q is not proven.

func proven(p: ref/i32, q: ref/i32, s: ref/Two{a: p, b: q}) -> i32
    p outlives q
    return use(s)                                          // Valid.
```

```kimi
contract Tagged<E>
    func n(self: ref/Self) -> i32

struct S {origin a, origin b}
    Self is Tagged<ref{b}/ref{a}/i32>                      // Valid: the conformance publishes a outlives b.
    public let x: ref{a}/i32
    public let y: ref{b}/i32
    public func n(self: ref/Self) -> i32 => 0
    public func plain(self: ref/Self) -> i32 => 1

func member(p: ref/i32, q: ref/i32, s: ref/S{a: p, b: q}) -> i32
    return s.plain()                                       // Valid: no use of the conformance.

func tagged<E, T is Tagged<E>>(t: ref/T, e: Option<E>) -> i32
    return t.n()

func used(p: ref/i32, q: ref/i32, s: ref/S{a: p, b: q}) -> i32
    p outlives q                                           // Required by S's conformance and by e's Type.
    let e: Option<ref{q}/ref{p}/i32> = .None
    return tagged(s, e)                                    // Valid.
```

### 8.6.2. Inherited conformance

A verified conformance of `B` to `C` is inherited by `D : B` only when its mapping satisfies every requirement with the requirement-side `Self` replaced by `D`. `D` inherits from its direct base `B` alone, and only a conformance that `B` has, declared or inherited: one that `B` does not have is not inherited past it from a base of `B`. The inherited conformance publishes the base's conditions, with the base-path substitutions applied, and what [§8.6.1](#861-conformance-declarations-and-identity) makes a conformance publish, with `D` for the requirement-side `Self`. A member declared in `A` keeps `A` as its implementation-side `Self`, even through `A -> B -> D`, with the base-path substitutions applied. Only an eligible borrowed receiver may use base-subobject projection ([§9.6.1](09-names-signatures-and-access.md#961-base-subobject-receiver-projection)); other parameters gain no base conversion, and owning receivers no slicing. For a projected `objref/Self` or `objuniq/Self` receiver, the conformance scope ([§8.8.2](#882-verification-and-use)) must also prove `D is Owned` ([§6.4.5](06-declarations-and-containers.md#645-receiver-safety)).

| Requirement shape | Inherited by `D` |
| --- | --- |
| `Self` only in a borrowed receiver | Yes, if the other checks succeed |
| `other: ref/Self` | No: `ref/A` does not match `ref/D` |
| `func empty() -> Self` | No |
| An owning `Self` receiver | No |
| `Self.Element` normalizing to the same Type | Yes |

A failed path does not invalidate `D`; `D`'s conformance is Refuted only when every explicit, conditional and refinement path is proven to fail, and successful paths must agree ([§8.9.2](#892-merging-paths-and-cycles)). A path that fails only by conditions required where [§8.3.3](#833-recursion-and-finality) counts a path that leads back is Unknown. An explicit conformance of `D` uses ordinary lookup, and same-named declarations do not replace inherited mappings. An associated-Type specification of `D` ([§8.5.1](#851-declaration-and-specification)) outside a conditional block belongs only to the conformance to its `C` that `D` declares, itself or through a child Contract. Where `D` declares none to that bound reference, it only checks the inherited one: the inherited binding stays and must satisfy all of `R` under that conformance's conditions, and `D`'s conformance publishes the Origin conditions of the evidence, nothing else ([§8.6.1](#861-conformance-declarations-and-identity)). Where `D` does not inherit it either, the specification is an error.

```kimi
contract Same
    func same(self: ref/Self, other: ref/Self) -> bool

open struct Shape
    Self is Same
    public func same(self: ref/Self, other: ref/Self) -> bool => true

struct Circle : Shape
    Self is Same    // Error: the inherited same takes ref/Shape, not ref/Circle.
```

### 8.6.3. Implementation matching

Duplicate declarations ([§9.1](09-names-signatures-and-access.md#91-signatures)) and overlap checks ([§7.4](07-functions-and-callable-values.md#74-parameter-acquisition-shape), [§8.9.1](#891-direct-conformance-collisions)) compare completed headers, after associated-Type completion. Associated-Type inference never depends on these checks, so explicit and inferred bindings give the same result.

After substituting `Self`, the Type's arguments and the available associated Types, the implementation of a function requirement is identified by: exact name; function kind; generic parameter count, kinds and order; task-slot presence ([§24.2.4](24-suspension-and-asynchronous-tasks.md#2424-compatibility)); ordinary parameter count, order and external labels; receiver presence and structure (with the correspondence of [§8.6.2](#862-inherited-conformance)); and normalized parameter Type structure, the same as [§9.1](09-names-signatures-and-access.md#91-signatures) compares it. Type structure includes Semantics, arguments and completed associated Types; Origins are excluded, but kept for compatibility. Identification uses no contravariance or adaptation, never filters by the result and never ranks by preferences, Origins, Constraints or Effects. Zero candidates is a missing implementation; several are ambiguous. `Callable` uses [§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility) instead. An implementation's signature is formed, and must be well formed, under its own declaration's premises; the requirement's premises take part only in the compatibility obligations below.

One implementation may satisfy several requirements, including requirements of different bindings of one Contract, when it passes identification and every compatibility obligation for each requirement. Distinct implementation declarations must obey the ordinary coexistence rules ([§9.1](09-names-signatures-and-access.md#91-signatures)); result Types alone never distinguish them. Conformance collisions and agreement still follow [§8.9](#89-collisions-and-proof-paths), and distinct requirements remain distinct call candidates ([§8.6.4](#864-calls-through-requirements)).

| Aspect | Compatibility obligation |
| --- | --- |
| Constraints | The Type, conformance and requirement premises prove the implementation's clauses, the `when` condition of its block and each Origin relation that it assumes ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). |
| Inputs | Every input the requirement admits stays valid; a call-local borrow is not narrowed to `static`. |
| Result Type | Result compatibility ([§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility)). |
| Result Origins | At least the required guarantees. |
| Access | Usable throughout the conformance's domain ([§9.4.6](09-names-signatures-and-access.md#946-conformance-accessibility)). |
| Context and Effects | No stronger calling context; a safe requirement never needs unsafe. No effect outside the applicable bounds ([§8.11](#811-effect-bounds)). |

Bounds are checked against each implementation's effect summary ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)), with destruction as in [§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release); an effect the summary cannot classify is a conflict, never an empty effect. Bounds are checked when [§8.11.3](#8113-checking-and-use) states. Origin contracts use [§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison). Compatibility inserts no conversion, Copy, Borrow or erasure, and a failure is a conformance error, never a reason to try another implementation. Properties and accessor witnesses follow [§11.9](11-properties.md#119-contract-property-requirements).

**Loans that a caller is not told of.** An implementation passes on no Loan that a call of its requirement need not: it is an error where [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls), read with the implementation's input Types, passes Loans from an Origin `a` to an Origin `c`, and read with the requirement's as written, for some caller, does not. So where the Type at a projection has a function `(ref{x}/Array<i32>) -> ref{u}/i32`, the requirement states that `x` outlives `u`. Where the requirement passes a Loan from `a` to `c` only by case 3 of [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls), as names of one abstract Type or of one premise, this counts here only if the premises of the conformance scope ([§8.8.2](#882-verification-and-use)) prove that `a` outlives `c`, or if the implementation too passes it only so; else a caller may know the Type as one that does not hold `a`, such as `i32`. The signatures alone are asked.

```kimi
contract Desk
    associate Finder{origin o}
    func show {origin u} (self: ref/Self, find: ref/Self.Finder{u}) -> ref{u}/string
    // With `associate Finder{origin o} for ref{o}/Self` and `func show(self: ref/Self, find: ref/Self.Finder{self}) -> ref{self}/string` Names is valid:
    // then the requirement states that the Origins of Self outlive that of self, and each caller counts it.

struct Find {origin x, origin o}
    public let first: (ref{x}/Array<string>) -> ref{o}/string

struct Names {origin x}
    Self is Desk                                       // Error: `first` passes Loans from x to u, and a caller of show is told of none: show does not state that x outlives u.
    associate Finder{origin o} is Find{x: x, o: o}     // Valid: the specification owes nothing for the function.
    let all: ref{x}/Array<string>
    public func show(self: ref/Self, find: ref/Find{x: x}) -> ref{find.o}/string => find.first(self.all)
```

```kimi
contract Maker<T>
    func make() -> T

contract Both: Maker<i32>, Maker<string>

struct Stop
    Self is Both
    public func make() -> Never => $abort("No value") // One implementation satisfies both requirements.

struct Incomplete
    Self is Both
    public func make() -> i32 => 1                   // Error: does not satisfy Maker<string>.
    // public func make() -> string => "one"         // Error if added: duplicate Signature.

struct S
    Self is Source
    public func read(self: ref/Self) -> i32 => 1    // Infers Source.Element is i32.
    public func take(value: Self.Element) -> () => ()
    public func take(value: i32) -> () => ()        // Error: duplicate of the previous take.
```

Forming a Type written in a requirement's or an implementation's signature, or in an associated-Type specification ([§8.5.1](#851-declaration-and-specification)), is no compatibility obligation: the Constraints its formation needs ([§8.3](#83-constraint-proof)) are proven where it is written, after the conformance holds, and its Origin well-formedness follows [§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness), a binding's remaining conditions [§8.6.1](#861-conformance-declarations-and-identity). No value that inference determines ([§8.5.5](#855-inference)) waits for one of these, and none of them is evidence for a value: once the value is known, each is judged as if the value were written. So is an Origin relation that the implementation assumes, which the comparison still owes (table above). The implementation's own clauses and the `when` condition of its block are compatibility obligations like any other. An associated Type's requirement is part of the conformance's compatibility ([§8.11.3](#8113-checking-and-use)): the evidence that the specified Type meets it rests on that Type's Constraints, an instance of a generic Type's at its arguments ([§8.6.1](#861-conformance-declarations-and-identity)), and evidence that depends on the conformance being verified, directly or through other declarations, supplies none ([§8.3.3](#833-recursion-and-finality)).

```kimi
contract K

contract C
    associate Item is K

struct Box<T is C>
    Self is K

struct S
    Self is C                    // Error: Box<S> is K needs S is C, the conformance being verified.
    associate C.Item is Box<S>

contract D
    associate Item

struct Cell<T is D>

struct R
    Self is D                    // Valid: Cell<R> is judged where it is written, after R is D holds.
    associate D.Item is Cell<R>
```

```kimi
contract M
    func put<t/U>(self: uniq/Self, r: ref/i32, value: t{r}/ref{static}/i32) -> i32
        t is ref

struct H
    Self is M                       // Error: H's put, below, does not implement M's.
    public func put<t/U>(self: uniq/Self, r: ref/i32, value: t{r}/ref{r}/i32) -> i32   // Error: H's own clauses do not make value's Type well formed; M's t is ref joins only the comparison.
        return 0

struct H2
    Self is M
    public func put<t/U>(self: uniq/Self, r: ref/i32, value: t{r}/ref{r}/i32) -> i32   // Valid: its own clause makes its signature well formed.
        t is ref
        return 0
```

### 8.6.4. Calls through requirements

Under `T is C`, generic code may use the requirements and associated Types of `C` and its ancestors. A Type function is called through the Type: under `T is Empty`, where `Empty` declares `func empty() -> Self`, write `T.empty()`; `Empty.empty()` is invalid, since the Type is never inferred from the expected result. `T.compare` under `T is Comparable` is the requirement's Function Item with `Self` bound ([§10.5](10-overload-resolution-and-inference.md#105-inference-boundaries)). Distinct requirements are distinct call candidates; a call for which several remain and none is best is ambiguous ([§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability), [§10.4](10-overload-resolution-and-inference.md#104-best-candidate)). There is no qualified requirement call; call through a helper constrained by one Contract.

```kimi
contract ResetA
    func reset(self: uniq/Self)
contract ResetB
    func reset(self: uniq/Self)

func resetA<T is ResetA>(x: uniq/T)
    x.reset()          // Valid: only ResetA.reset is available.

func resetBoth<T is ResetA and ResetB>(x: uniq/T)
    x.reset()          // Error: ResetA.reset and ResetB.reset are distinct requirements.
```

## 8.7. Compiler-intrinsic and closed Contracts

### 8.7.1. Compiler-intrinsic Contracts

Copy, Owned, Callable, Sealed, ObjectPayload, PrimitiveInteger and Transferable are the **compiler-intrinsic Contracts** declared by Kimi ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)). Each has only the effects defined for it; a user Contract with the same name or members gains none. In a struct or enum declaration:

| X | `Self is X` (optionally `when P`) |
| --- | --- |
| Copy | Requests derived Copy ([§3.5.2](03-types-and-values.md#352-copy-capability)). |
| Owned | Checked assertion: the Type must be Owned ([§15.2.3](15-ownership-and-lifetime-analysis.md#1523-static-and-owned)) for every binding its Constraints (and `P`) admit. It grants nothing. |
| Sealed, ObjectPayload, PrimitiveInteger, Callable, Transferable | Error. These are decided by the Type's structure alone. |

In a struct or enum declaration, `Self is not ObjectPayload` is the only negated `Self` clause; it is the opt-out of [§8.7.3](#873-objectpayload). In a Contract, a compiler-intrinsic Contract X other than Callable is required of `Self` only as a refinement parent (`contract C: Copy`, [§8.4.3](#843-refinement)): every conforming Type must satisfy X by X's own rules, and the parent never opts a conforming Type in. A struct or enum conforming to a Contract that requires Copy is Copy only by its own `Self is Copy`, optionally `when P` ([§3.5.2](03-types-and-values.md#352-copy-capability)), and otherwise the requirement fails. Callable is written only as a requirement `Callable<r, S>` or `Callable<S>` in a Constraint ([§8.10](#810-callable-constraints)): a bare `Callable`, in a Constraint or as a refinement parent, and either form as a refinement parent are errors. The only valid Contract-wide clause whose subject is `Self` (a projection of `Self` is not one, [§8.5.3](#853-constraints-on-inherited-associated-types)) is `Self is not ObjectPayload`, which every conforming Type must satisfy by ObjectPayload's own rules. Any other is an error: a Contract is required of `Self` only by refinement, an identity premise on `Self` such as `Self is i32` would admit at most one conforming Type, and `Self is Self` states nothing.

The identities of `Utf8Format`, `BufferWriter`, `Equatable`, `Comparable`, the iteration and the Indexable Contracts are fixed by [§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations); they are ordinary Contracts with their declared bounds. The arithmetic Contracts are ordinary declarations with built-in witnesses ([§13.3.3](13-operators-and-assignment.md#1333-arithmetic-contracts)). Conformance proves only the stated requirements: documented laws such as symmetry of equality are not enforced, and nothing is proven about initialization, Loans or representation.

```kimi
struct Pair<T>
    Self is Copy when T is Copy     // Derived Copy.
    Self is Owned when T is Owned   // Checked; grants nothing.
    var first: T
    var second: T

struct Plain
    Self is Sealed                  // Error: Sealed is structural.

contract Shape: Copy                // A conforming Type is Copy only by its own Self is Copy.
    Self is not ObjectPayload       // The one Contract-wide Self clause.

contract Named
    Self is Copy                    // Error: write contract Named: Copy.
    Self is Shape                   // Error: write contract Named: Shape.
```

### 8.7.2. Sealed

`Kimi.Sealed` holds for a normalized Type exactly when its outer Semantics is `owner` and its Core is valid, not Never and not an open struct. Scalars, `string`, Unit, enums, Tuples, fixed arrays, collections, Function Items, concrete Closures and common Function Types are sealed. Only the outer Core is tested: a non-open `Cell<T>` is Sealed even when `T` is open. Sealed implies neither Copy, Owned, exclusive access nor Object Target, and `T is not Sealed` proves neither `owner` nor an open Core.

### 8.7.3. ObjectPayload

`Kimi.ObjectPayload` holds exactly when the outer Semantics is `owner`, the Core is valid and not Never, and neither the Core's declaration nor any base opts out. Only the outer Core is tested: `Box<Parser>` qualifies when `Box` does not opt out. Every Core that satisfies it can be a concrete object payload ([§3.3.1](03-types-and-values.md#331-object-views-and-identity)); object ownership needs no heap allocation ([§3.3](03-types-and-values.md#33-semantics)).

**Opt-out.** `Self is not ObjectPayload` in a struct or enum's leading Constraint region opts out. It is unconditional, stands alone, appears once and must resolve to `Kimi.ObjectPayload`. Derived structs inherit the opt-out, and nothing restores the capability.

**Proof.** With the outer Semantics, Core and opt-out determined, the judgment is direct even with unbound arguments: `Box<T>` is Proven, an opted-out `Parser<T>` and `ref/T` are Refuted. For a pair's own `s/T`, the outer Semantics is judged from the admitted set of `s` ([§8.3.4](#834-semantics-admitted-set)). Otherwise (Type parameters, pair targets, unresolved projections) the only evidence is a premise `T is ObjectPayload` or its refinement. A Proven `T is ObjectPayload` makes `T` a complete value Type with `owner` Semantics; it implies neither Copy, Owned, Sealed nor Transferable.

**Object Target.** `X` is an Object Target when `X is ObjectPayload` is Proven, when `X` is a runtime Contract View Target ([§8.12](#812-runtime-contracts)), or when `X` is a pair target with pair evidence ([§8.1.1](#811-type-slots-and-pair-parameters)). Every object form over `X` (`obj`, `rc`, `arc`, `objref`, `objuniq`, including `Weak<rc/X>`, casts and runtime `is` tests) requires an Object Target. Creating an object from a value ([§13.6.2](13-operators-and-assignment.md#1362-object-creation-clone-and-lifecycle)) requires ObjectPayload itself; operations on an existing handle re-prove nothing. An opted-out Core is never an Object Target, even in its own declaration, and cannot conform to a Contract that proves `Self is ObjectPayload`; values, borrows, storage inside other Types (`obj/Box<X>`) and captures are unaffected.

**Contracts.** A Contract whose requirement signatures form object forms over `Self` must have ObjectPayload as an ancestor ([§8.7.1](#871-compiler-intrinsic-contracts)), directly or through a user Contract; `T is C` then supplies `T is ObjectPayload`. In any Contract, ObjectPayload as an ancestor together with `Self is not ObjectPayload`, declared or inherited, is contradictory evidence.

```kimi
struct Parser
    Self is not ObjectPayload
    public var pos: i32 = 0

func boxed<T is ObjectPayload>(value: T) -> obj/T
    return value@move@obj

// let o = boxed(Parser.init())   // Error: Parser is not ObjectPayload.
```

### 8.7.4. PrimitiveInteger

`Kimi.PrimitiveInteger` declares no members of its own. It holds exactly for `owner` Semantics over the twelve integer Types (`i8` to `i128`, `u8` to `u128`, `isize`, `usize`). Its declaration ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)) refines Copy, Owned and the five binary arithmetic Contracts with counterpart `Self` and states each Output as `Self`:

```kimi
public contract PrimitiveInteger: Copy, Owned, Addable<Self>, Subtractable<Self>, Multipliable<Self>, Dividable<Self>, RemainderProvider<Self>
    Self.(Addable<Self>).Output is Self
    Self.(Subtractable<Self>).Output is Self
    Self.(Multipliable<Self>).Output is Self
    Self.(Dividable<Self>).Output is Self
    Self.(RemainderProvider<Self>).Output is Self
```

A proven `T is PrimitiveInteger` supplies these by refinement ([§8.3.2](#832-proof-rules)), and:

- Scalar, `Position` ([§4.6.1](04-arrays-indexing-and-slices.md#461-positions)) and the built-in Equatable, Comparable and Utf8Format conformances; a reference to `T` is read by value ([§3.5.3](03-types-and-values.md#353-value-read)).
- The arithmetic operators of [§13.3.3](13-operators-and-assignment.md#1333-arithmetic-contracts) and [§13.3.4](13-operators-and-assignment.md#1334-route-selection); unary `-` is unavailable.
- Checked `value@U` between PrimitiveInteger Types, `value@Wrapping<T>` and back, and `value@wrap<U>` ([§13.5.4](13-operators-and-assignment.md#1354-numeric-wrapping-and-bit-conversions)).
- Untyped literals 0 through 127, which fit all twelve Types ([§12.3](12-expressions.md#123-literal-typing)).
- `Wrapping<T>` ([§3.1.1](03-types-and-values.md#311-wrapping-integer-types)) with these capabilities and unary `-`.

The body is checked once against these capabilities; each instantiation performs the operations of its concrete Type (for example its overflow checks). `T is i8 or u8 or ...` supplies none of this, because proof has no case analysis.

```kimi
func sum<T is PrimitiveInteger>(values: Range<T, T>) -> T
    var total: T = 0
    for value in values
        total += value     // -value would be an error: unary - needs a signed Type.
    return total

let small = sum(1..5@u8)   // 10
```

### 8.7.5. Closed Contracts

`Kimi.Position` and `Kimi.PositionRange` are **closed**: their conforming Types are fixed by [§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations). `Position` is satisfied by the twelve integer Types, `FromEnd<T>`, `Start` and `End`; `PositionRange` by `Range<S, E>`, `ClosedRange<S, E>` and `ResolvedRange` ([§4.6.1](04-arrays-indexing-and-slices.md#461-positions), [§4.6.3](04-arrays-indexing-and-slices.md#463-resolution)). A conformance to them in any other Type is an error. Integers gain no members. Every `tryResolve` implementation reads only its boundaries and the length and has no other effect. Both Contracts bound `format` with `confined` ([§8.11.1](#8111-declarations)); a requirement call of `format` on a position or a range uses that bound ([§8.11.3](#8113-checking-and-use)), also where the position's Type is a `T` with `T is PrimitiveInteger` ([§8.7.4](#874-primitiveinteger)).

```kimi
struct Offset
    Self is Position    // Error: Position is closed.
```

## 8.8. Conditional conformance

### 8.8.1. Conditions and implementation blocks

A generic struct or enum may declare `Self is C when P` at a member position. The Type's Constraints `D` govern every use; `P` governs only this conformance. `P` is a comma-separated list of clauses that must all hold, with subjects among the enclosing parameters, pair binders and targets, and projections, and positive requirements joined by `and` (grammar: `ConformanceCondition`, [§F.6](appendices/F-syntax-summary.md#f6-declarations)); `or`, `not` and value tests are errors. An identity atom between enclosing parameters makes them one Type in the conformance scope ([§8.2.3](#823-type-identity-and-identity-premises)).

An optional indented **implementation block** declares members in the Type's namespace: functions, computed members and associated-Type specifications, but no Fields, Cases, constructors, `drop`, nested Types or conformances. Layout never changes. `P` is a precondition of each block member only. In the block `Self` and the Type's parameters denote what they denote in any other member, and its functions and computed members have `P` as a premise ([§8.8.2](#882-verification-and-use)); an argument written in `C`'s path binds that Contract reference alone ([§8.6.1](#861-conformance-declarations-and-identity)). The block may be omitted when existing members or an intrinsic derivation satisfy `C`. There is no external registration, extension declaration or partial specialization.

```kimi
enum Option<T>
    Self is Copy when T is Copy   // Option<i32> is Copy; Option<Resource> stays usable.
    Some(T)
    None

struct Box<T>
    var value: T
    Self is Describe when T is Describe
        public func describe(self: ref/Self) -> string
            return self.value.describe()
```

### 8.8.2. Verification and use

At definition, `C` is verified under `D` and `P` for every admitted binding, even if no Type satisfies `P`; `P`'s identity atoms are premises of the conformance scope, decomposed as [§8.2.3](#823-type-identity-and-identity-premises) states, and their premise errors are errors of the conformance all the same. Implementations are identified by [§8.6.3](#863-implementation-matching); completion uses frozen path-wide premises ([§8.5.5](#855-inference)). Each requirement is checked in a **conformance scope** of `D`, `P`, the Origin conditions that [§8.6.1](#861-conformance-declarations-and-identity) lets the verification assume and the requirement's premises, with both sides normalized there; under `I is Iterator`, `Option<I.(LendingIterator).LentItem{step}>` is `Option<I.Item>`. An implementation outside the block keeps its own signature.

At a use, a proof of `P` for the substituted arguments enables the verified conformance; implementations are never selected again. `P`'s identity and Semantics atoms belong to the path head that selects the conformance's associated-Type bindings, and its other atoms never decide them ([§8.2.3](#823-type-identity-and-identity-premises)); a projection's evidence needs `P` where this conformance is that evidence ([§8.5.2](#852-projections)). A block member, or a conditional member ([§7.5](07-functions-and-callable-values.md#75-function-constraints)) with its clauses joined to `P`, is applicable after lookup and inference only as `P` is judged; the same applies to function references and computed access:

| `P` | Member applicability | Conformance use |
| --- | --- | --- |
| Proven | Satisfied | Path available |
| Refuted | Inapplicable | No conformance from this path |
| Unknown | Unproven ([§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability)) | Neither conformance nor absence |
| Error | Error | Error |

Conditions never change the committed lookup layer, an inapplicable member never reopens lookup, condition strength does not rank candidates, and a later Loan failure never causes reselection. [§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability) owns what a condition reads before selection and how an Unknown one affects it.

```kimi
contract Flag

struct Either<A, B>
    Self is Flag when A is Option<B>, A is Array<B>  // Error: the condition identifies two nominal Types.
    var value: A

struct Slot<T>
    Self is Flag when T is Option<i32>
    var value: T

func plain<T is not Flag>(value: T) -> i32
    return 0

func fill<V>(slot: Slot<Array<V>>) -> i32
    return plain(slot@move)         // Valid: Array<V> is Option<i32> is Refuted.
```

### 8.8.3. Parent Contracts

For `Child: Parent`, Parent evidence comes from either the direct Parent conformance or the Child conformance. A path through a child Contract supplies parent evidence under the child's condition `P` alone; it has its own verification, which does not rest on the child's, while the child's conformance rests on it. The path's Origin conditions are those of the evidence for `P` and those that the conformance to Parent publishes when it is verified under `P`, the evidence for the Constraints and the condition of each parent member that it uses included ([§8.6.1](#861-conformance-declarations-and-identity)). Conditions that only the child's own requirements and associated Types need are none of them. Every parent implementation that the child path uses must therefore be applicable on that path. A function or computed member inside the parent's conditional block carries the parent's condition: it serves the child path exactly where the Type's Constraints, the child's conditions and the premises of the requirement prove that condition ([§8.6.3](#863-implementation-matching)). Otherwise implement it outside the block, either unconditionally or with a condition that they prove. An associated-Type specification in a block serves only the paths that start at that block's conformance; one that the parent's and the child's path both need stands outside the blocks or in both. Paths must agree ([§8.9.2](#892-merging-paths-and-cycles)); where several available paths to the same conformance are considered together, their Origin obligations follow the same section. Evidence already available as a premise supplies its ancestor conformances without additional proof of a Constraint; each use of one still establishes its Origin conditions ([§8.6.1](#861-conformance-declarations-and-identity)). Members of one scope that share a Signature ([§9.1](09-names-signatures-and-access.md#91-signatures)) are duplicates whatever their conditions, inside and outside a block.

```kimi
contract Named
    func name(self: ref/Self) -> string
contract Tagged: Named
    func tag(self: ref/Self) -> i32

struct Tag<T>
    var value: T
    public func name(self: ref/Self) -> string => "tag"   // Outside both blocks.
    Self is Named when T is Copy
    Self is Tagged when T is Equatable
        public func tag(self: ref/Self) -> i32 => 1
// Moving name into a Self is Named when T is Copy block makes the Tagged declaration an error: Equatable does not prove Copy.

struct Box<T>
    Self is Named when T is Copy
        public func name(self: ref/Self) -> string => "box"   // Serves both paths.
    Self is Tagged when T is Copy and Equatable               // Valid: the condition proves T is Copy.
        public func tag(self: ref/Self) -> i32 => 1
```

## 8.9. Collisions and proof paths

A conformance is identified as [§8.6.1](#861-conformance-declarations-and-identity) states; a requirement or associated Type by its defining declaration and the bindings of its defining Contract. Bindings are substituted along refinement, and inherited input conditions become the child's public inputs.

### 8.9.1. Direct conformance collisions

Direct conformances and merging paths use one collision test:

1. Group by Contract declaration; different declarations never collide. Normalize in the head scope of the Type's Constraints ([§8.2.3](#823-type-identity-and-identity-premises)), decomposition included, and by Origin rules; merging paths add their conditions' identity and Semantics atoms as collision conditions ([§8.9.2](#892-merging-paths-and-cycles)).
2. Unify parameters and the heads and components of [§8.2.3](#823-type-identity-and-identity-premises)'s structure with an occurs check; local function binders are renamed apart.
3. A mismatch of heads or of constant lengths proves non-collision; otherwise the substitution is a collision condition.
4. The remaining unresolved terms are residual conditions: unresolved associated projections, applications of a pair binder with an undetermined head, non-constant length expressions, Origin intersections and orderings and other compared attributes, and other non-free terms. Unresolved residuals mean a possible collision; `A.Item` and `B.Item` may be equal.

Every pair of direct conformances must be proven non-colliding in the head scope of the Type's Constraints alone (its identity and Semantics atoms and Origin clauses, [§8.2.3](#823-type-identity-and-identity-premises)), on completed headers ([§8.6.3](#863-implementation-matching)): a judgment never tells two conformances of a Type apart, so neither the Type's other Constraints nor `when` conditions, mutually exclusive ones included, exempt them.

```kimi
struct Family<T>
    public contract Marker

struct Good
    Self is Family<i32>.Marker
    Self is Family<string>.Marker

struct Bad<A, B>
    Self is Family<A>.Marker
    Self is Family<B>.Marker   // Error: A and B can be the same Type.

struct Called
    Self is Family<(ref/i32) -> i32>.Marker
    Self is Family<(ref{static}/i32) -> i32>.Marker   // Error: a quantified Origin alone tells no two references apart.
```

### 8.9.2. Merging paths and cycles

Refinement paths to the same ancestor declaration with one bound reference ([§8.6.1](#861-conformance-declarations-and-identity)) give one requirement and one associated Type. They must agree as the next paragraph states; if agreement cannot be proven, the definition is an error. Paths with other bound references, and independent declarations with the same name, stay distinct requirements.

Paths must agree where they may meet. Their associated-Type bindings, what the conformance makes a Type (a family's for every Origin argument), meet wherever the paths' heads do and must be proven identical in the paths' joint head scope alone ([§8.2.3](#823-type-identity-and-identity-premises)), one associated Type at a time, by a judgment that uses every fact not depending on it ([§8.3.3](#833-recursion-and-finality)) and is made whenever a projection or another judgment reads it; whether two paths may meet, and so must have been proven to agree, is decided on completed headers ([§8.6.3](#863-implementation-matching)): other combinations of direct, refined and inherited conformances add only the identity and Semantics atoms of each path's conditions to the collision conditions, since a judgment never tells two paths of a Type apart, as for direct conformances ([§8.9.1](#891-direct-conformance-collisions)). Their implementation mappings, how the conformance is used, are compared under each path's whole conditions; the Origin conditions that they publish need not agree (Origin obligations of several paths, below). `Family<A>.C` and `Family<B>.C` cannot specify one associated Type as `i32` and `string`, nor can two paths of one Type under `when T is Marker` and `when T is i32`. A refinement path that revisits a Contract declaration, even with different arguments (`Outer<T>.C` to `Outer<List<T>>.C`), is an error. Different instantiations of one Contract on separate paths (for example `contract C: A<i32>, A<i64>`) are not a cycle.

**Origin obligations of several paths.** The available paths to one conformance are those whose bound reference is the one asked for where the evidence is judged, as `C<X>` is `C<i32>` at `X = i32`, and whose condition `P`, if any, is Proven there, for all admitted Semantics cases together; in the verification of a conformance path it is judged with that verification held pending, and for the formation of an associated-Type binding once the conformance holds ([§8.3.3](#833-recursion-and-finality), [§8.6.3](#863-implementation-matching), [§8.8.2](#882-verification-and-use)). In each admitted Semantics case ([§8.15.2](#8152-semantics-cases)) they contribute a single set of Origin obligations. For each path, substitute its Origin conditions in that case and discard those established by the independent premises available before these obligations are imposed ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)). If any path has no remaining conditions in it, the conformance requires no additional Origin conditions in that case. Otherwise, it requires there the union of the remaining conditions of all available paths. For the sets of [§8.3.3](#833-recursion-and-finality), each path that it counts is available too and has remaining conditions; whether the evidence holds is judged as above. For an `or`, each operand that is Proven where the evidence is judged ([§8.3.2](#832-proof-rules)) counts as one path, with the conditions that its proof needs; if one has no remaining condition, the `or` has none. An available premise that is the `or` itself, written or supplied ([§8.3.2](#832-proof-rules)), counts as one path without a remaining condition. A declaration that assumes a Type whose formation uses the conformance ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)) assumes in each case what this rule requires in it. A rule that takes only what each path gives ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness), [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)) takes it case by case, and leaves a path out as Refuted only where every admitted case refutes its `P`. For what the comparison of a signature with that of a Function Type or a Callable ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)) takes, and for what the inputs of a nested signature give its result ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), each path that a later use may take counts: also one whose bound reference only may be the one asked for, their identity not Refuted ([§8.2.3](#823-type-identity-and-identity-premises)), as with `X` abstract a path to `C<X>` for `C<i32>`; and an operand of an `or` that is Unknown, which gives only what each of its own paths gives, nothing where it has none. What a function assumes of its own signature is not read so, since each call proves it; nor is what a requirement gives its implementation ([§8.6.3](#863-implementation-matching)): that is what the requirement's declaration takes by the paths available there, substituted, as each call by the requirement proves it, and what only the arguments of the conformance add counts only where the conformance publishes it ([§8.6.1](#861-conformance-declarations-and-identity)).

This rule is independent of declaration order, path order and repetition. It does not affect conformance identity, implementation selection, associated-Type binding selection or overload selection. All agreement requirements of this section continue to apply.

```kimi
// Maker and Two are those of §8.6.1; Two conforms to Mark too, which publishes nothing.
contract Mark
contract PA
contract CA: PA
contract CB: PA

struct Op<T> {origin o}
    Self is CA when T is Maker
    Self is CB when T is Mark
    public let v: ref{o}/T

func useParent<T is PA>(t: ref/T) -> i32
    return 0

func useChild<T is CA>(t: ref/T) -> i32
    return 0

func paths(p: ref/i32, q: ref/i32, s: ref/Op<Two{a: p, b: q}>) -> i32
    let i = useParent(s)    // Valid: the path through CB has no condition.
    return useChild(s)      // Error: CA's only path rests on Two's conformance to Maker, and p outlives q is not proven.
```

## 8.10. Callable constraints

`F is Callable<r, S>` requires calls with receiver access `r` (`ref`, `uniq` or `owner`) and signature `S`, `(A1, ..., An) -> R` or `(task; A1, ..., An) -> R` ([§24.2](24-suspension-and-asynchronous-tasks.md#242-task-slots)), which may have an Origin header and Names for its inputs as a Function Type ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)); `Callable<S>` means `Callable<ref, S>`. Function Items, concrete Closures and common Function Types with compatible signatures ([§10.7](10-overload-resolution-and-inference.md#107-callable-signature-compatibility)) qualify; no `call` member is searched, and `F` need not be Copy or Owned. A Type parameter or a projection qualifies by any one available premise `F is Callable<r', S'>` on it whose receiver `r'` is `r` or a weaker one (`ref` < `uniq` < `owner`) and whose signature `S'` is compatible with `S`; an available `F is not Callable<r', S'>` refutes each such requirement that would satisfy it. The result may keep input Origins but cannot borrow the hidden callable receiver.

| `r` | Receiver acquired | Callee may be |
| --- | --- | --- |
| `ref` | `ref/F` | Shared |
| `uniq` | `uniq/F` | Shared or Exclusive |
| `owner` | `F` by value | Shared, Exclusive or Consuming |

**Per-call Origins.** Conformance must hold for every choice of the per-call Origins of `S` ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)); all others, those of captures included, stay fixed. Omitted result Origins follow [§15.4.3](15-ownership-and-lifetime-analysis.md#1543-result-defaults). A result that requires exclusive access keeps the corresponding exclusive Loan.

```kimi
func each<F is Callable<uniq, (ref{names}/string) -> ()>>(names: ref/Array<string>, visit: uniq/F)
    for name in names@follow => visit(name)      // Valid: visit may keep each name as long as names.
```

```kimi
struct Prices
    public let milk: i32
    public init(milk: i32) => self.milk = milk

func report<F is Callable<(p: ref/Prices, name: ref/string) -> ref{p}/i32>>(find: ref/F) -> i32
    let today = Prices.init(150)
    var name = "milk"
    let price = find(today, name)
    name = "bread"                                // Valid: the result comes from p alone.
    return price@follow

func latest<F is Callable<{origin a} (ref/Array<ref{a}/Prices>) -> ref{a}/i32>>(pick: ref/F) -> i32
    let today = Prices.init(150)
    var best = today.milk@ref
    if true
        let shops: Array<ref/Prices> = [today@ref]
        best = pick(shops)                        // Valid: the result comes from an element, not from the Array.
    return best@follow
```

**Calls.** `ref` calls through shared access. `uniq` keeps exclusive access (the callee is a Receiver Expression, [§7.3](07-functions-and-callable-values.md#73-receivers)). `owner` acquires by Copy or `@move`, borrows the value for a Shared or Exclusive body or transfers it to a Consuming one (the acquired temporary is exclusively accessible even when copied from a `let` binding), and destroys the rest after the call; instantiation never turns it into a borrow.

**Several Constraints.** The distinct normalized signatures of the Callable Constraints on `F` are the call's candidates, each with the weakest receiver declared with it. The call is an error unless they share one receiver, task-slot shape ([§24.2.3](24-suspension-and-asynchronous-tasks.md#2423-not-a-parameter-one-shape-per-function-group)) and parameter acquisition shape ([§7.4](07-functions-and-callable-values.md#74-parameter-acquisition-shape)); they are then compared under [§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability) and [§10.4](10-overload-resolution-and-inference.md#104-best-candidate). Different signatures are not contradictory evidence ([§8.3.2](#832-proof-rules)); a Type bound to `F` must satisfy each of them. Callable effect bounds are defined in [§8.11.4](#8114-callable-effect-bounds).

```kimi
func applyTwice<F is Callable<uniq, (i32) -> i32>>(value: i32, transform: uniq/F) -> i32
    let first = transform(value)
    return transform(first)

let count: i32 = 0
var bump = func [var count] (value: i32) -> i32
    count += 1
    return value + count
let result = applyTwice(10, bump@uniq)   // 13
```

## 8.11. Effect bounds

An **effect bound** is a guarantee about what a call may access, which every conforming implementation satisfies and generic callers rely on. The vocabulary is closed: `confined`. The classification is the same in safe and unsafe code ([§5](05-raw-pointers-and-unsafe-memory.md#5-raw-pointers-and-unsafe-memory)).

### 8.11.1. Declarations

Bounds are declared in four positions (grammar: `EffectClause`, `EffectSpecification`, [§F.6](appendices/F-syntax-summary.md#f6-declarations); keywords: [§F.3](appendices/F-syntax-summary.md#f3-keywords)):

- an `effect` clause in a function requirement's Constraint region bounds that requirement;
- a Contract item `effect A.r bound` bounds the requirement `r` inherited from the ancestor `A`, which must identify exactly one function requirement (in `effect A.r bound` and `effect (A).r bound` alike, `A` is found by the Contract Reference role, [§9.2](09-names-signatures-and-access.md#92-namespaces-and-lookup-roles));
- an `effect` clause under a Callable Constraint bounds calls through it ([§8.11.4](#8114-callable-effect-bounds));
- an `effect` clause in the leading region ([§7.5](07-functions-and-callable-values.md#75-function-constraints)) of an original virtual function bounds the slot; overrides inherit it.

An effect item in any other body, including an override, a non-virtual function or after the leading region, is an error. Implementations cannot add or remove a requirement's bound. The same bound twice for one requirement in one Contract is an error; restating an ancestor's bound forms one guarantee. `T is C` guarantees exactly the bounds of `C` and its ancestors.

```kimi
contract Take
    associate Item
    func take(self: uniq/Self) -> Option<Self.Item>

contract QuietTake: Take
    effect Take.take confined

open struct Base
    public virtual func score(self: objref/Self) -> i32
        effect confined          // Slot bound, inherited by overrides.
        return 1

struct Derived : Base
    override func score(self: objref/Self) -> i32
        // effect confined       // Error: an override cannot declare a bound.
        return 2
```

### 8.11.2. `confined`

The effect summary ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)) of a `confined` implementation contains no **environment effect** and no unclassifiable effect. An environment effect obtains authority over mutable state from the environment instead of from the inputs; accesses with authority once obtained are no further effects.

| Operation | Classification |
| --- | --- |
| Following an input (receiver, argument or task slot), or the input itself | Not an environment effect; Loan checking still applies. |
| Using Storage created in the call, including `Raw.allocate` ([§5.6](05-raw-pointers-and-unsafe-memory.md#56-raw-storage-operations)) | Not an environment effect. |
| `@raw` of a Place ([§5.4](05-raw-pointers-and-unsafe-memory.md#54-addresses-and-conversions)) | Classified like the Place's other accesses. |
| Converting between raw pointer Types or from a raw pointer to `usize`; a raw access ([§5.4](05-raw-pointers-and-unsafe-memory.md#54-addresses-and-conversions)) | Not an environment effect; a raw access is compared with no Loan; a raw Place borrow's result carries a new Loan on a fresh anchor ([§5.2.2](05-raw-pointers-and-unsafe-memory.md#522-borrowing-raw-places)). |
| Reading or borrowing an immutable static whose Type is proven Transferable ([§15.2.4](15-ownership-and-lifetime-analysis.md#1524-transferable)) | Not an environment effect; its initializer enters the summary. |
| Reading or borrowing any other immutable static (Transferable refuted or unproven) | Environment effect. |
| Any access to a mutable static Field, including first-access initialization | Environment effect. |
| A Kimi operation that accesses state outside the program, such as Console output | Environment effect. |
| Calling a foreign function ([§22.6](22-core-execution-and-foreign-functions.md#226-foreign-function-imports)); converting an integer to a pointer ([§5.5](05-raw-pointers-and-unsafe-memory.md#55-integer-addresses)) | Environment effect. |
| Destroying or replacing a value whose destruction depends on a Type the definition leaves abstract, such as a Type parameter or associated-Type projection not proven Copy | An effect that cannot be classified: a conflict under `confined`. |
| A call or a destruction whose environment effects are unknown, including erased destruction ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)) | An effect that cannot be classified: a conflict under `confined`. |

The test is on the static's Type, so a base-object view, runtime-Contract view or common Function Type in that Type counts as hidden `rc` or raw-pointer content, and an abstract Type needs a Transferable premise. Allocation and Abort are permitted. A pointer obtained from the environment is an effect even if unused. A foreign call also makes the accesses its signature permits through its arguments. Task operations are classified in [§22.3.3](22-core-execution-and-foreign-functions.md#2233-cancellation-and-waits). A static borrow passed in as an argument is authority from the input.

```kimi
contract Sink
    func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>
        effect confined

group Metrics
    var puts: isize = 0
    public func record() => Metrics.puts += 1

struct Item
    public var value: i32 = 7

group Shared
    public let limit: i32 = 10
    public let node: rc/Item = Item.init()@rc

struct Reader
    Self is Sink
    var count: isize = 0
    public func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>
        self.count += 1              // Valid: authority from self.
        let a = Shared.limit         // Valid: i32 is Transferable.
        let b = Shared.node@ref      // Error: rc/Item is not Transferable.
        Metrics.record()             // Error: reaches the mutable static Metrics.puts.
        return .Ok(())

contract Reset
    func reset(self: uniq/Self)
        effect confined

struct Slot<T>
    Self is Reset
    var item: Option<T>
    public func reset(self: uniq/Self)
        self.item = .None   // Error: destroying the old T has unknown effects.

struct CopySlot<T is Copy>
    Self is Reset
    var item: Option<T>
    public func reset(self: uniq/Self)
        self.item = .None   // Valid: a Copy value has no destruction effects.
```

### 8.11.3. Checking and use

A conformance supplies evidence ([§8.3.2](#832-proof-rules)) once its implementations are identified and their signatures, associated Types and premises are compatible ([§8.6.3](#863-implementation-matching)). Its effect bounds are a separate obligation of the conformance, checked against the completed transitive summaries, including the recursive fixed point of [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls). A bound violation makes the conformance declaration an error; it never changes a selection that used the conformance as evidence. Ancestor bounds are checked through the ancestor conformances, conditional ones under their conditions.

A requirement call without a known concrete callee uses the bounds that the Contracts proven by its premises declare for the requirement, never bounds of implementations. Its effects, in implementation checks and at callers, are:

1. *Through inputs:* every Place reachable from the receiver and arguments in each parameter's access mode, only shared past a shared layer ([§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts)), also inside an abstract part, whose binding may hold an exclusive borrow of its own; a raw layer reaches none ([§5](05-raw-pointers-and-unsafe-memory.md#5-raw-pointers-and-unsafe-memory)); destroying an owned handle argument adds [§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release). As for any call, an input reaches a Loan only through these Places ([§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts)), never because one of its Origins may denote it.
2. *Environment:* none with `confined`; otherwise unknown, affecting static Loans as [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls) states. A task call is also compared with static Loans ([§24.3](24-suspension-and-asynchronous-tasks.md#243-task-calls)).

A possible conflict with a live Loan ([§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts)) is an error at the call. An invalid effect item supplies no bound.

```kimi
contract Feed
    func next(self: uniq/Self) -> Option<i32>
        effect confined

group Feeds
    public func pull<F is Feed>(feed: uniq/F) -> Option<i32>
        return feed.next()

struct Countdown
    Self is Feed
    var left: i32
    public func next(self: uniq/Self) -> Option<i32>
        if self.left == 0 => return .None
        self.left -= 1
        return Feeds.pull(self)   // Valid: Countdown is Feed is evidence; the bound is checked on the completed summary.
```

```kimi
contract Report
    func report(self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>
        effect confined

struct Meter<T is Position>
    Self is Report
    var reading: T

    public func report(self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>
        return self.reading.format(writer)   // Valid: Position bounds format with confined.

struct Echo<T is Utf8Format>
    Self is Report
    var item: T

    public func report(self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>
        return self.item.format(writer)      // Error: Utf8Format declares no bound, so the call has unknown effects.
```

```kimi
// Take is the contract of §8.11.1.
func takeTwo<S is Take>(source: uniq/S) -> (Option<S.Item>, Option<S.Item>)
    let first = source.take()
    let second = source.take()   // Valid: first keeps no receiver Loan, and the call reaches only source's Places.
    return (first@move, second@move)
```

A result whose Type depends on its call's receiver Loan, such as a LendingIterator item `ref{step}/E` ([§22.2.1](22-core-execution-and-foreign-functions.md#2221-iterator-contracts)), keeps that Loan, so a later call that conflicts with it, such as an exclusive call on the receiver, is an error while the result is live.

### 8.11.4. Callable effect bounds

A Callable Constraint may carry an indented list of `effect` clauses (grammar: `CallableEffects`, [§F.6](appendices/F-syntax-summary.md#f6-declarations)) when its whole requirement is one `Callable<...>`. That the requirement is one name with its Type arguments, with no parentheses, `not` or connective, is a placement rule ([§19.4](19-compile-time-directives.md#194-excluded-syntax)); that the name resolves to `Callable` is checked only in selected syntax. The list is allowed in function, struct, enum and function-requirement Constraint regions (conditional-member premises included), also for a clause on the declaration's own slot, which stays there for it ([§8.2.1](#821-constraint-clauses)); not on the slot, not in Contract-wide clauses, associated-Type declarations or conformance conditions, and it does not end a leading region ([§7.5](07-functions-and-callable-values.md#75-function-constraints)). `confined` appears at most once in one Constraint.

A Type bound to `F is Callable<r, S>` must satisfy the Constraint's bound for a call acquired under `r`, including acquisition and, for `owner`, destroying the rest. Captures are reached through the receiver, an input. A bound covers only the call; destroying a value elsewhere contributes its destruction effects to the enclosing summary ([§16.3.3](16-scope-exit-and-destruction.md#1633-handles-and-object-release)).

Applicability ([§10.1](10-overload-resolution-and-inference.md#101-candidate-applicability)) and proofs ([§8.3](#83-constraint-proof)) ignore bounds. A bound is an obligation of the selected call, function reference ([§10.5](10-overload-resolution-and-inference.md#105-inference-boundaries)) or Type formation, checked on completed summaries. A selected callable argument that violates an effect bound of its Callable Constraint is an error at that argument or Type argument.

| Bound Type | Evidence |
| --- | --- |
| Function Item, nonvirtual | Its effect summary ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)). |
| Function Item of a virtual slot | Slot bound ([§6.4.6](06-declarations-and-containers.md#646-effects-and-contract-witnesses)). |
| Function Item of a requirement | Available bounds. |
| Concrete Closure | Its body summary with acquisition and environment destruction. |
| Type parameter or projection | A premise on it with the same signature, an equal or stronger receiver (`ref` < `uniq` < `owner`) and the bound. |
| Common Function Type | None. |

A call through `F` uses the bounds of premises with its signature and an equal or stronger receiver, under rules 1 and 2 of [§8.11.3](#8113-checking-and-use). Callers compose a declaration's calls through Callable inputs with the actual argument ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)). An implementation cannot add an unrequired Callable bound.

```kimi
func apply<F>(transform: ref/F, value: i32) -> i32
    F is Callable<(i32) -> i32>
        effect confined
    return transform(value)

contract Mapper
    func map<F>(self: uniq/Self, transform: ref/F) -> i32
        F is Callable<(i32) -> i32>
            effect confined      // Bounds calls of transform.
        effect confined          // Bounds the requirement map.
```

```kimi
func check<F>(f: F) -> ()
    #if false
        F is Copy
            effect confined           // Valid: in excluded syntax placement is judged without Names.
    return

func checkSelected<F>(f: F) -> ()
    F is Copy
        effect confined               // Error: Copy is no Callable.
    return
```

## 8.12. Runtime Contracts

Runtime Contract Views (Object Views over a Contract) need a runtime-use designation that is not yet defined, so they cannot be formed in this revision; these rules apply to that extension. A bare Contract name is never a value Type.

**ObjectViewCompatible(C)** holds when `C` is designated for runtime use, has no Type-function requirements, and, with its associated Types fixed, each instance requirement is a safe method or accessor with a non-consuming object receiver, uses `Self` only in the receiver, has no unbound associated Types or method generics, and has Types and Origins expressible without the hidden Type (through the receiver, inputs and `static`). Each getter result and setter requirement is checked separately. Forming an object form over `C` requires it. Erasing a value into a View requires ObjectPayload ([§8.7.3](#873-objectpayload)) and Owned ([§15.8.1](15-ownership-and-lifetime-analysis.md#1581-object-payload-erasure)). **Implements(D, C)** needs an explicit or inherited conformance ([§8.6.2](#862-inherited-conformance)); the unique conformance for the bound Contract reference ([§8.6.1](#861-conformance-declarations-and-identity)) is used.

```kimi
contract Speaker: ObjectPayload
    func speak(self: objref/Self) -> string

func announce(value: objref/Speaker) -> string   // Error in this revision: runtime Contract Views cannot be formed.
    return value.speak()
```

## 8.13. Explicit full function specialization

An **explicit full specialization** supplies the implementation of a generic function for one closed set of static generic arguments. It keeps the call contract but may behave differently, and a matching specialization must be used.

### 8.13.1. Declaration and target

`specialize func` declares one: a single unqualified Name, explicit arguments for every slot in order (lengths by [§4.4](04-arrays-indexing-and-slices.md#44-function-length-parameters)), a task slot exactly when the original has one, typed parameters, an optional result and a body. It declares no Type parameters and cannot see the original's names, except the Origin names that it inherits ([§8.13.2](#8132-inherited-contract)). An omitted result is Unit. The arguments must be closed: no unbound Type parameter or pair binder, unresolved projection or outer generic parameter. The target is a generic root function, Type function or method with an ordinary body, not a constructor, `drop`, accessor or operator; there is no partial, conditional or Container-argument specialization.

The specialization and its target belong to the same declaration scope: a root function's SourceDocument execution scope ([§6.1.1](06-declarations-and-containers.md#611-source-root-and-nested-containers)), or the same Container for a member; a function declared in a body has no specialization. The target is the unique function there with the same name, kind and slot count whose substituted task slot, receiver and parameters match the header's normalized structure, Origins excluded. Zero or several matches are errors; results, Constraints and order never break ties.

```kimi
func classify<T>(value: ref/T) -> i32 => 0
specialize func classify<i32>(value: ref/i32) -> i32 => 1

func inspect<T>(value: T) -> () => ()
func inspect<T>(value: i32) -> () => ()
specialize func inspect<i32>(value: i32) -> () => ()
// Error: both declarations have the same substituted input structure.
```

### 8.13.2. Inherited contract

A specialization cannot add Origin restrictions, narrow applicability or replace a required proof.

| Part of the original's contract | In the header |
| --- | --- |
| Substituted receiver shape ([§7.3](07-functions-and-callable-values.md#73-receivers)), parameters and result | Restated without adaptation |
| External names | Restated |
| Internal names | May change with `external as internal: Type`, also to the name of an inherited Origin; a reference `{…}` to that name is then an error ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)) |
| Access, defaults, the `!` boundary, Constraints, Origin clauses, Attributes, Safety and effect bounds | Inherited and never written |
| Origin binders | Inherited as well |

Callers keep the original's defaults: `find<i32>(10)` evaluates the original default, then runs the specialization. The body must work for every Origin binding that the original admits and the declarations around the header allow.

**Inherited Origin names.** The names of the inherited Origin binders are in scope in the header and the body, whether or not the header writes them. Like the header's parameters, they are nearer than every name of the scopes around the declaration, a local or a slot with the same name included, and none of these bars them.

**Origins in the parameters and the result:**

- **Omitted.** The header may omit an Origin only where the original's contract, read with the header's Type arguments or through the base path, has one at the same position, in its Types or in the same projection (receiver, Contract reference and associated Type, Origins apart) that it writes there too. The omission stands for that one.
- **Of a Function Type.** An Origin that a Function Type omits there, or that its header declares, is that Type's own ([§15.4.2](15-ownership-and-lifetime-analysis.md#1542-position-rules), [§15.4.3](15-ownership-and-lifetime-analysis.md#1543-result-defaults)), or, where the original has a Type parameter, the Type argument's.
- **Of a projection's receiver.** Every other Origin of a projection's receiver there, also in its Type arguments, is written, unless the path gives it ([§9.7.2](09-names-signatures-and-access.md#972-origins-on-paths)), as `Self` and an inherited slot have their binding: as a name of the original's contract, a value's, `static` or an intersection of them. No Origin of the original is compared with it, and the relations on it have to hold.
- **Elsewhere** a name, `static` or an intersection that the header writes is the one that the original has at the same position, or one that the premises of the original's header make equal to it. In an intersection the order of operands, a repeated operand and `static` beside another operand make no difference. Any other name, `static` or intersection is an error, and so is, anywhere in the header, a declaration with `origin` outside the header of a nested signature. Only braces that select an Origin through a value, such as `{p}` for a parameter `p`, `{w.source}` or `{p and q}`, may spell the original's Origin differently, also where the original omits it: they must state the same contract ([§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison)).

**Origins in the Type arguments.** Once normalized, a Type argument of the header holds no Origin but one that it omits or that a Function Type in it quantifies per call. Any other that is left, written there or given by what the argument names, is an error. An Origin of a projection's receiver that the normalized argument does not show is written, as **Of a projection's receiver** states. In a Type argument, an omitted Origin that [§15.4.2](15-ownership-and-lifetime-analysis.md#1542-position-rules) completes is the one each call supplies, in a Function Type too, where it may be per call or fixed, and a raw layer states none.

**Proof.** The header proves each inherited Constraint at its Type arguments, for all their Origins, with the Origin conditions of the conformances that it uses ([§8.6.1](#861-conformance-declarations-and-identity)), as a call does.

**Premises.** The premises of the header and of the body ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)) are:

- the original's Origin clauses;
- what the original's definition assumes of the Types of its signature and of those that its Constraints name, read with the header's Type arguments before their projections are resolved (so what a projection resolves to relates no Origin there, nor does a Type with a layer whose Semantics the projection gives);
- the well-formedness of the header's Type arguments.

A relation that only a conformance brought by an argument needs is none of them; one that the declaration of a Type in an argument states, or publishes for its own slots ([§15.3.2](15-ownership-and-lifetime-analysis.md#1532-type-schemas-and-storage)), is one. The header's own Types add none: what they need must follow from the premises there, those of the declarations around the header included.

**A premise that each call proves.** What a parameter or the result needs by a layer or an argument that the original has at the same position, as `ref{h}/T.(Source).Item`, each call proves, whatever the projection resolves to. It is a premise for the Types of the parameters and the result and for the body, but for no conformance that an argument needs.

**Overrides.** Override headers follow the same discipline, except that they may also write Origin clauses ([§6.4.1](06-declarations-and-containers.md#641-declarations)). For an override, the original is read through the base path of the derived struct: where it names a slot of its struct or of an enclosing Type, or has a Type parameter of one, the override writes the Origins that the path gives there, `static` and intersections included. The names of these slots in the base are not in scope, and where a slot of the derived struct has the name of an inherited Origin, the override omits that slot.

```kimi
contract Kept
    associate Item
struct View {origin at}
    public let item: ref{at}/i32
struct Free {origin a, origin b}
    Self is Kept
    associate Item is View{a}                 // Shows no b.

func keep<T> {origin a} (x: T, v: View{a}, w: View{a}) -> View{a} => v@move
specialize func keep<i8>(x: i8, v: View, w: View) -> View => v@move      // Valid: keep has a there.
// specialize func keep<i32>(x: i32, v: Free{a: a}.(Kept).Item, w: View) -> View => v@move
                                              // Error: keep has no position for b; write it, or View as keep does.
specialize func keep<i32>(x: i32, v: Free{a: a, b: static}.(Kept).Item, w: View) -> View => v@move
```

```kimi
contract Source
    associate Item
struct Latest {origin old, origin new}
    old outlives new                                 // Source.Item below needs it.
    Self is Source
    associate Source.Item is ref{new}/ref{old}/i32
    public var done: bool

func stop<T is Source>(s: uniq/T) -> () => ()
specialize func stop<Latest>(s: uniq/Latest) -> () => s.done = true
                                                     // Error without that line, whatever the body does.
```

```kimi
open struct Greeter
    public init() => ()
    public virtual func choose(self: objref/Self, name: ref/string) -> ref{name}/string => name

struct Echo : Greeter
    public init() : base() => ()
    override func choose(self: objref/Self, name: ref/string) -> ref/string => name   // Valid: the omission stands for {name}, not for {self}.

// View is that of the first example.
func show<T>(x: T) -> i32 => 0
specialize func show<View>(x: View) -> i32 => x.item@follow             // Valid: each call supplies the Origin.
// specialize func show<View{static}>(x: View) -> i32 => x.item@follow  // Error: an Origin written in a Type argument.
```

### 8.13.3. Selection

The selection key is the original declaration with its normalized static arguments, excluding only Origins, per-call ones too; `obj/D` and `rc/D` differ. Two specializations with one key are an error. A specialization's body runs with the arguments of the call, per-call Origins included; so does the instantiation of a Closure in it. Calls and function references use ordinary lookup, overload resolution and the original contract; specializations are never candidates. Once the arguments determine a key, the matching specialization runs, whether the arguments were known at the call or after generic substitution; Dynamic Types never matter. A specialization has no name and cannot be bypassed; calling the same function with the same arguments inside it recurses. Specializations belong to the original's Kotonoha and declaration scope (§8.13.1), and declaration or loading order never affects selection.

```kimi
func classify<T>(value: ref/T) -> i32 => 0
specialize func classify<i32>(value: ref/i32) -> i32 => 1

func forward<T>(value: ref/T) -> i32 => classify<T>(value)
let number: i32 = 10
let result = forward<i32>(number@ref) // 1: the i32 specialization runs.
```

## 8.14. Generic access effects

An acquisition or adaptation has a statically unique **Access Effect**: an acquisition (Copy or Move), a Loan action (shared Borrow, exclusive Borrow or Reborrow), and its target Place and Origin dependencies. Consume is not a kind of acquisition; it names the static check of [§15](15-ownership-and-lifetime-analysis.md#15-ownership-and-lifetime-analysis) that a use may perform an access operation of [§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition). Exclusive call adaptations use reservation ([§15.6.7](15-ownership-and-lifetime-analysis.md#1567-call-reservations)).

- A bare Place follows [§3.5](03-types-and-values.md#35-copy-and-move) in each admitted case: it Copies where Copy is proven and Reborrows where its Type is proven a `uniq` or `objuniq` reference. A case with neither is an error at definition checking, never an inferred Move.
- `@copy` Copies with the same evidence; `@move` transfers.
- `@s`, `@s/T` and `@Type` follow the adaptation table ([§13.5](13-operators-and-assignment.md#135-explicit-operations)); where `s` admits `owner`, `value@s` is a same-Type acquisition there and needs Copy evidence.

Unknown Copy is never Non-Copy, and compile-time directives never select Access Effects ([§19.3](19-compile-time-directives.md#193-evaluation-and-selection)). When the admitted cases differ, the plan is a Copy or Reborrow per case, verified per Semantics case ([§8.15.2](#8152-semantics-cases)). `@s` and `@follow` are not inverses: `@follow` selects a Place and never restores a Take.

```kimi
func inspectLocal<s/T>(value: s/T)
    s is owner or uniq
    T is Copy
    let local = value         // owner: Copy; uniq: Reborrow.
    // _ = value              // Error at definition: in the uniq case it conflicts with local.
    _ = local

func invalid<T>(value: T)
    let local = value         // Error at definition: neither Copy nor an exclusive reference is proven.
```

```text
Conceptual cases of inspectLocal:
  s = owner: func inspectOwner<T>(value: T)     // local is a Copy of T.
  s = uniq:  func inspectUniq<T>(value: uniq/T) // local is a Reborrow within value's Origin.
```

## 8.15. Generic body checking

### 8.15.1. Universal verification

A generic body must be valid for every well-formed Type, length and Origin binding that satisfies its Constraints, the premises of an enclosing conditional conformance and its Signature. It is checked when the definition is checked, uses or not, with the rules of [§8.3](#83-constraint-proof). Types are never enumerated and no hidden Constraint is inferred: what the contract cannot express or prove makes the definition invalid. A generic call proves its callee's requirements from the caller's premises. Specializations cannot rescue an invalid body.

The public obligations of a declaration are the well-formedness conditions of its Signature, schema, Constraints and conditional-member premises, and of the associated Types a Contract declares, never a body requirement such as Copy; those of a conformance's bound reference and bindings are obligations of its uses ([§8.6.1](#861-conformance-declarations-and-identity)). A read that leaves its source initialized needs `T is Copy`, a borrow or reinitialization; match Subjects and iteration items follow [§15.1.6](15-ownership-and-lifetime-analysis.md#1516-match-and-for-subjects). Stored acquisitions, elements and getter results keep their declared Types ([§4.7](04-arrays-indexing-and-slices.md#47-indexing)).

```kimi
func transfer<T>(value: T) -> T => value@move   // Moves a Copy or Non-Copy T alike.

func twice<T is Copy>(value: T) -> (T, T)
    return (value, value)

func invalidTwice<T>(value: T) -> (T, T)
    return (value, value) // Error at definition: Copy is not guaranteed.
```

### 8.15.2. Semantics cases

Legality on a pair layer ([§13.5.5](13-operators-and-assignment.md#1355-follow)) is judged once for all admitted cases. A judgement that reads an Origin present only in some admitted cases, such as `Owned` of a Closure that captures a pair layer, is made in each admitted case, and the verdicts combine as a conjunction ([§8.3.2](#832-proof-rules)): a case that refutes it refutes it. Ownership analysis then runs under each **Semantics case**: one admitted Semantics ([§8.3.4](#834-semantics-admitted-set)) for each pair binder in scope (the body's, its Container's and, for a Closure or a named nested function, its enclosing declarations'; for a contract comparison ([§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison)), those in scope on either side, a binder of the implementation being the requirement's that it corresponds to, each with the Semantics that the requirement's premises, in a conformance those of its conformance scope ([§8.8.2](#882-verification-and-use)), admit). Where the admitted set is empty ([§8.3.4](#834-semantics-admitted-set)), each of the nine Semantics is a case. In a case each pair layer is that case's complete Type, with its ordinary Access Effect, dependencies, Loans, cleanup and Closure receiver ([§7.7.3](07-functions-and-callable-values.md#773-call-receiver)). Cases are never merged, so a case that Copies receives no Loan that only a Reborrow case creates. An instantiation is the case its arguments select. Semantics cases are used only by this analysis and by contract comparisons; they add no premise to the proofs of [§8.3](#83-constraint-proof), except that a proof made in a case reads the well-formedness premises of that case's Types ([§15.6.5](15-ownership-and-lifetime-analysis.md#1565-judging-origin-relations)).

A generic definition is valid when every Semantics case is valid; how an implementation enumerates, shares or factors the cases is not specified. The number of Semantics cases an implementation analyzes for one definition is implementation-defined, and exceeding that limit is a resource failure ([§23.1.1](23-compiler-services.md#2311-categories)), not a ruling that the program is invalid.

```kimi
func count<s/T>(value: s/T) -> i32
    s is ref or uniq          // s is a pair binder; the body is checked for ref and for uniq.
    let view = value@follow@ref
    return 0
```

```kimi
func run(q: ref/i32, f: (ref{q}/i32) -> i32) -> i32 => 0

func pairCapture<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32
    s is owner or ref
    var a: i32 = 1
    let t = a@s
    let c = func [t] (x: ref{q}/i32) -> i32 => 0
    return run(q, c@move)             // Error: where s is ref, c holds a Borrow of a, so its environment is not Owned: one refuting case refutes.
```

### 8.15.3. Concrete layout and representation

A concrete Type's layout obligations (layout-mode restrictions such as C-layout zero-sized Fields, alignment limits and [§4.1](04-arrays-indexing-and-slices.md#41-fixed-arrays)'s size limit, on the layout [§22](22-core-execution-and-foreign-functions.md#22-kimi-program-execution-and-foreign-functions) measures) are checked when the program stores, creates, passes or returns a value of that Type by value, or needs its size (Fields, locals, array elements, object payloads, raw allocation). Forming the Type only behind a borrow, raw pointer or object handle, or naming it in a Constraint, does not check them; projecting a Field, a Case payload or an element through such an indirection or through the storage of an Array, Slice (UniqSlice included) or Dictionary, or comparing its parts there ([§13.4](13-operators-and-assignment.md#134-comparison-and-logical-operators)), does, since the offset or stride is that layout. A failed obligation is a Language error at the use that needs the layout, reported by checking ([§23.2.2](23-compiler-services.md#2322-results-and-acceptance)); an exceeded implementation limit is a resource failure, not semantic invalidity; a layout the implementation cannot generate is reported as Unsupported ([§23.1.1](23-compiler-services.md#2311-categories)).

These checks cover every instantiation that a checked nongeneric body requires, directly or through other instantiations, whether or not the body is reachable or generated; layout obligations are always checked for this checked set. A generic body that no checked nongeneric body instantiates is checked only symbolically. Whether `check`, rather than a build, reports a target's unsupported operations is implementation-defined, but whichever command reports them covers the whole checked set.

Polymorphic recursion, where a generic function calls itself with a growing Type argument, is valid. An implementation that generates one copy per instantiation may reach an implementation-defined limit; that is a resource failure, not an invalid program.

```kimi
func divide<T is PrimitiveInteger>(a: T, b: T) -> T
    return a / b

func unusedA(a: i128, b: i128) -> i128 => a / b        // Unsupported where i128 division is unsupported.
func unusedB(a: i128, b: i128) -> i128 => divide(a, b)  // Same: divide<i128> is in the checked set.

func depth<T>(value: T, n: i32) -> i32
    require n > 0 else => return 0
    return depth<Option<T>>(.Some(value@move), n - 1) + 1   // Valid; may reach a resource limit.
```
