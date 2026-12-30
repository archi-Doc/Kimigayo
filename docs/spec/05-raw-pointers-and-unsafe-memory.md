# 5. Raw pointers and unsafe memory

[Specification index](../SPEC.md)

The compiler enforces the safety model that Types and contracts express; unsafe code makes that model true for the actual storage and operations. Unsafe Blocks ([§14.3](14-control-flow.md#143-do-and-unsafe)), unsafe functions ([§7.6](07-functions-and-callable-values.md#76-unsafe-functions)), foreign functions ([§22.6](22-core-execution-and-foreign-functions.md#226-foreign-function-imports)) and a platform's conformance ([§22.4.5](22-core-execution-and-foreign-functions.md#2245-platform)) mark promises the compiler cannot verify; breaking one is undefined behavior ([§1.3](01-overview.md#13-normative-status-and-wording)). Safe code alone never causes undefined behavior, except safe code in an access domain `D` that breaks a fact that the code of `D` answers for (Unsafe bodies keep their contracts, [§5.2.1](#521-access-conditions)). An unsafe context delegates verification and exempts no rule, including the data-race rule ([§22.3.7](22-core-execution-and-foreign-functions.md#2237-data-races)).

**Tracked values and Places.** Ownership and lifetime analysis ([§15](15-ownership-and-lifetime-analysis.md#15-ownership-and-lifetime-analysis)) tracks values, Places and Loans. Within a body, a raw pointer is outside it: it carries no Loan itself ([§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking)). A read, write, Take or borrow through one is **untracked**: the analysis does not follow it, so it keeps no Loan live and passes none on, while the Place's own safe path stays tracked. A value read through one is tracked again where it is stored, but brings no Loan (Values read through a raw pointer, below). A value that keeps the pointer carries the Loans at the slots and Type arguments that its Fields name behind it ([§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins)), so what is stored there stays tracked as far as these name it. A borrow of a raw Place starts a new tracked Loan and recovers no other Loan and no owner ([§5.2.2](#522-borrowing-raw-places)).

**Who guarantees what.** The two tables name each guarantee once and link to the rules that state it; they add no rule.

| | The compiler guarantees | Rules |
| --- | --- | --- |
| C1 | Types: Semantics, conversions, well-formedness | [§3.8](03-types-and-values.md#38-type-relations-and-operations), [§8.2](08-generics-constraints-and-contracts.md#82-constraints-and-requirement-expressions), [§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness) |
| C2 | Ownership of tracked values: transfer, Partial Move, no use after a Move | [§15.1](15-ownership-and-lifetime-analysis.md#151-initialization-and-move-analysis) |
| C3 | Initialization of tracked Places: no read and no destruction of a Place that holds no value | [§15.1.1](15-ownership-and-lifetime-analysis.md#1511-initialization-state), [§16.3](16-scope-exit-and-destruction.md#163-destruction-declarations) |
| C4 | The lifetimes of tracked borrows: Origins, their relations and inference, Reborrows | [§15.2](15-ownership-and-lifetime-analysis.md#152-origins) to [§15.4](15-ownership-and-lifetime-analysis.md#154-origin-completion-and-elision), [§15.6.3](15-ownership-and-lifetime-analysis.md#1563-reborrowing-and-region-splitting), [§15.6.5](15-ownership-and-lifetime-analysis.md#1565-judging-origin-relations) |
| C5 | Access rights, shared or exclusive, as a Type gives them | [§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition), [§13.5.5](13-operators-and-assignment.md#1355-follow), [§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts) |
| C6 | No conflict between a tracked access and a live Loan | [§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts) |
| C7 | Where Loans go: into the Origins that the operations' relations name | [§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking), [§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls) |
| C8 | Each tracked operation of a body keeps within the body's public contract | [§8.11.3](08-generics-constraints-and-contracts.md#8113-checking-and-use), [§14.9](14-control-flow.md#149-result-validation), [§15.5](15-ownership-and-lifetime-analysis.md#155-exclusive-origins), [§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness) |
| C9 | Composition and substitution through generics, specializations, Contracts, overrides, Closures and function values | [§8.6.3](08-generics-constraints-and-contracts.md#863-implementation-matching), [§8.13](08-generics-constraints-and-contracts.md#813-explicit-full-function-specialization), [§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison), [§15.8](15-ownership-and-lifetime-analysis.md#158-captured-and-erased-dependencies) |
| C10 | Which operations and calls need an unsafe context; C1 to C9 hold inside one too | this chapter, [§7.6](07-functions-and-callable-values.md#76-unsafe-functions), [§14.3](14-control-flow.md#143-do-and-unsafe) |
| C11 | The static limits of concurrent execution | [§15.2.4](15-ownership-and-lifetime-analysis.md#1524-transferable), [§22.3.7](22-core-execution-and-foreign-functions.md#2237-data-races), [§24](24-suspension-and-asynchronous-tasks.md#24-suspension-and-asynchronous-tasks) |
| C12 | Runtime checks (bounds, conversions, Abort) and the operations that the implementation makes itself, such as growth, destruction and interpolation | [§4.7.1](04-arrays-indexing-and-slices.md#471-index-expression-resolution), [§13.5.4](13-operators-and-assignment.md#1354-numeric-wrapping-and-bit-conversions), [§17](17-failure-handling.md#17-failure-handling), [§5.2.1](#521-access-conditions) |

| | The author of unsafe code guarantees | Rules |
| --- | --- | --- |
| U1 | Provenance: the storage a pointer derives from and the range it may access, bounds included | [§5.2](#52-raw-places), [§5.3](#53-pointer-arithmetic-and-indexing), [§5.5](#55-integer-addresses) |
| U2 | Live storage: allocation, release, reallocation, and its life during a borrow | [§5.2.1](#521-access-conditions) (condition 2), [§5.6](#56-raw-storage-operations) |
| U3 | Physical access: size and alignment | [§5.2.1](#521-access-conditions) (condition 2), [§5.4](#54-addresses-and-conversions) |
| U4 | Valid values: initialization, representation and the conditions that a Type sets for its values | [§5.2](#52-raw-places), [§5.2.1](#521-access-conditions) (condition 2) |
| U5 | Actual access rights: read and write authority, aliasing, exclusivity | [§5.2.1](#521-access-conditions) (conditions 3 and 4), [§5.2.2](#522-borrowing-raw-places), [§15.5](15-ownership-and-lifetime-analysis.md#155-exclusive-origins) |
| U6 | Untracked ownership: Take, placement, destruction, release and transfer | [§5.2.3](#523-taking-from-raw-places), [§5.6](#56-raw-storage-operations), [§5.7](#57-raw-pointers-that-a-value-keeps) |
| U7 | Untracked dependencies: what is stored in untracked storage, read back from it or reused there | [§5.2.1](#521-access-conditions) (condition 5), [§5.2.2](#522-borrowing-raw-places) |
| U8 | Safe values formed or given out again: borrows, Slices and owned values | [§5.2.2](#522-borrowing-raw-places), [§5.2.3](#523-taking-from-raw-places), [§5.6](#56-raw-storage-operations) |
| U9 | The public contract: the actual dependencies, those of untracked operations included, keep within it | [§5.2.1](#521-access-conditions) |
| U10 | The facts that an access domain `D` answers for; safe code in `D` answers for them too | [§5.2.1](#521-access-conditions) |
| U11 | Untracked data races and synchronization | [§22.3.7](22-core-execution-and-foreign-functions.md#2237-data-races) |
| U12 | Safe abstraction, over all the others: a body stays safe for everything that safe code may do with it. So it relies on no `drop` running ([§13.6.3](13-operators-and-assignment.md#1363-weak-references)), on no user's implementation of a Contract being right and on no Loan that no contract states | [§5.2.1](#521-access-conditions) |
| U13 | The preconditions of unsafe and foreign functions: the declaration states them, the caller meets them | [§7.6](07-functions-and-callable-values.md#76-unsafe-functions), [§22.6](22-core-execution-and-foreign-functions.md#226-foreign-function-imports) |

A contract states dependencies by one rule ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)): the compiler reads it at each call (C7), and the author keeps within it (U9). Operations, not functions, divide C8 from U9: in one body, the compiler checks the tracked operations and the author answers for the others. **Contracts compose:** when every body keeps its contract and the code of every access domain its facts, every composition of them in safe code has defined behavior; that is a property of the rules of this specification, not a duty of an author.

Undefined behavior therefore has one of these causes: an unsafe operation whose conditions do not hold, an unsafe body or a foreign implementation that breaks its contract, a platform's conformance whose promise does not hold ([§22.4.5](22-core-execution-and-foreign-functions.md#2245-platform)), a caller that breaks a stated precondition, or code in `D` that breaks a fact that `D` answers for. Where none of them holds, the fault is the compiler's or this specification's.

`raw/T` is a non-owning **raw pointer** to storage for the complete Type `T`, which may itself be a pointer or reference (`raw/raw/i32`). It is Copy for every `T`; copying or destroying it does not touch the pointee. A raw layer states no Origin and no ownership.

Only forming a raw Place (`*p`, `p[n]`, [§5.2](#52-raw-places)), pointer arithmetic ([§5.3](#53-pointer-arithmetic-and-indexing)), calling an unsafe function, `noinit` ([§4.3.4](04-arrays-indexing-and-slices.md#434-noinit)), putting a raw pointer other than a `null` literal into a Field or a Case's payload and an exclusive borrow of such a Place ([§5.7](#57-raw-pointers-that-a-value-keeps)) need an unsafe context; outside one, they are compile-time errors. Everything else, including `null`, `==`, `@raw`, `@raw/U` from a raw pointer, `usize` or `null`, and `@usize` from a raw pointer, needs none and needs no valid provenance. Converting an integer to a pointer is still an environment effect ([§8.11.2](08-generics-constraints-and-contracts.md#8112-confined)).

```kimi
let bytes = pointer@raw/u8       // No unsafe context.
unsafe
    let value = bytes[13]        // Forming a raw Place needs one.
let first = bytes[0]             // Error: raw Place outside an unsafe context.
```

An access through `p` below is untracked, while `y`'s own path and `r` stay tracked:

```kimi
func g()
    var y: i32 = 1
    let r = y@uniq
    let p = r@follow@raw          // Points to y through r.
    y = 5                         // Valid: p keeps no Loan live.
    unsafe => *p = 7              // Undefined behavior: r's Loan has ended, so p has no authority (§5.2.1).
```

**Values read through a raw pointer.** A value read through a raw pointer brings no Loan; what it refers to is the obligation of the code that read it. Its Type does not show that a lender is protected: a safe API that returns such a value, or a value derived from it, states the dependency by a `Loan<T>` Field, a Field that names it behind a raw layer ([§5.7](#57-raw-pointers-that-a-value-keeps)) or a safe reference.

## 5.1. Null and equality

A `null` literal needs an expected raw pointer Type, or must be the operand of `@raw/U` (Typed Null Formation, [§5.4](#54-addresses-and-conversions)). Safe references (`ref`, `uniq`, `objref`, `objuniq`) are never null. A non-null raw pointer need not be valid.

`==` and `!=` compare the addresses of two pointers of the same Type, Origins aside, or of a pointer and `null`; they read no pointee and work on null and dangling pointers. Null equals null and never equals a non-null pointer. Equal addresses imply neither equal provenance, equal Origins nor permission. Pointers have no ordering.

```kimi
let pointer: raw/i32 = null
let empty = pointer == null
let typed = null@raw/i32              // Typed Null Formation, not a cast.
let unknown = null                    // Error: no pointer Type.
let before = pointer < pointer        // Error: pointers have no ordering.
```

## 5.2. Raw Places

**Provenance** is the storage a pointer derives from and the range of it that the pointer's accesses may cover (condition 1 of [§5.2.1](#521-access-conditions)). A Place lies within a range when its bytes do or, if it is zero-sized, when its address is in the range or at its end. A Place lies within the pointer's provenance when it lies within the provenance's range and belongs to the provenance's storage; a punned Place belongs to the storage whose bytes it covers.

`*p` is a **raw Place** of Type `T`, as are `p[n]` and the Fields and elements of a raw Place; a null pointer cannot be dereferenced. A raw Place that an operation acts on designates one Place at the raw Place's address within the pointer's provenance, whose Type is the raw Place's Type under normalized Type identity with Origins treated as equal ([§3.8](03-types-and-values.md#38-type-relations-and-operations)); the base of a Field or element projection designates none. Distinct zero-sized Places of one Type may share an address ([§4.1](04-arrays-indexing-and-slices.md#41-fixed-arrays)); a raw Place may designate any of them, and no address, index or Field name selects one. A value written or placed through a raw Place into a Place outside raw storage must fit that Place's Type, Origins included, as a write through its access path would ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)), judged through the writer's contract: a Place the writing body reaches from its inputs has the Type its signature gives it. Raw storage has no declared Place: what a body may store there is bounded by its contract (Unsafe bodies keep their contracts, [§5.2.1](#521-access-conditions)).

Reads and writes follow the ordinary Copy and assignment rules. A whole-value read, replacement, Take or borrow of a raw Place needs a complete value ([§15.1.2](15-ownership-and-lifetime-analysis.md#1512-construction-and-completeness)).

**Placement.** Places are initialized through a raw pointer only by construction or relocation (below) that an **operation contract** states, as the contract of `Raw.initialize` ([§5.6](#56-raw-storage-operations)) states construction. An operation contract is the `- safety:` conditions of a foreign import ([§22.6](22-core-execution-and-foreign-functions.md#226-foreign-function-imports)) or the contract of a Kimi function that the implementation supplies without a body ([§22.1](22-core-execution-and-foreign-functions.md#221-required-kimi-declarations)); a function with a body initializes Places only through the operations it performs. A Place **holds no value** when it is Uninitialized or Moved ([§15.1.1](15-ownership-and-lifetime-analysis.md#1511-initialization-state)). Initializing a Place is a write of it that meets the conditions of [§5.2.1](#521-access-conditions) for the pointer through which it is initialized. That Place must be an existing Place or, in raw storage, a new one; it must hold no value, and no Initialized Place other than its ancestors may hold any of its bytes. A `noinit` array ([§4.3.4](04-arrays-indexing-and-slices.md#434-noinit)) is already Initialized.

**Designation.** A set of operations is **closed** when it contains every operation that happens before one of its members ([§22.3.7](22-core-execution-and-foreign-functions.md#2237-data-races)). A closed set is **consistent** when some single choice of the Place each raw Place designates, the Place each placement fills and the values each relocation moves lets its members, safe or unsafe, meet their rules with no data race among them on the chosen Places. Behavior is undefined from an operation X when a closed set that contains X, but no operation that X happens before, is inconsistent while the set without X is consistent. The choice is not part of execution: an operation acts at its address as its Type directs, whatever the choice assigns to it; the choice only decides whether behavior is defined.

**Type-punned access.** A raw Place whose Type is **punnable** and positive-sized may, when a read, write or borrow acts on it or `Raw.slice` takes it as an element, instead designate a **punned Place**: a Place of that Type at the raw Place's address within the pointer's provenance, over bytes that Initialized Places hold, none of those bytes in a part that holds no value. The punnable Types are the `owner` Scalars ([§3.1](03-types-and-values.md#31-primitive-cores)), raw pointer Types, and Tuples and fixed arrays of punnable Types; the Fields and elements of a raw Place are raw Places of their own Types, so `(*p).f` may pun a punnable Field of a struct that is not punnable. A punned Place exists only for the access that acts on it or the Loan that borrows it. Placement, relocation and release disregard its bytes and value, but its Loans count under condition 4 of [§5.2.1](#521-access-conditions). It holds a complete value. A read of it, also through its borrow or as a `Raw.slice` element, needs its bytes to represent a valid value of its Type; padding ([§21.1.1](../impl/21-layout-runtime-and-code-generation.md#2111-common-rules)) and bytes that an enum's active Case does not use represent none. A punned raw pointer has the provenance of the raw pointer value whose bytes it reads when a write, placement or relocation of a raw pointer last wrote them, and otherwise none, as a pointer restored from an integer ([§5.5](#55-integer-addresses)). A write through a punned Place, also through its borrow, may change a byte only when the byte is padding or the innermost Initialized Place that holds it has a punnable Type, and that Place must hold a valid value of its Type by the time it is next accessed other than through a punned Place: punning constructs no payload and changes no Case.

```kimi
#Layout("C")
struct Header
    public var kind: u8
    public var length: u32

func readLength(bytes: raw/u8) -> u32            // bytes: Initialized and aligned for Header.
    let header = bytes@raw/Header
    unsafe => return (*header).length   // A u32 Place punned over the bytes, though Header is not punnable.
```

**Relocation.** When an operation contract states that its operation copies the bytes of a source range into raw storage, the operation may relocate, when it completes, values whose Places lie within the source range and the source pointer's provenance. A component moves only with its value: a relocated value moves with its components, and a component of a value that does not relocate, for example because the value's Place extends beyond the source range, stays. Each relocated value, with its components and their state, then occupies the Place at the same offset in the destination, and its source Place holds no value. Each destination Place meets the placement rule, counting the relocated source Places as holding no value, and conditions 3 and 4 of [§5.2.1](#521-access-conditions) apply to each relocated source Place as to a Take.

### 5.2.1. Access conditions

The conditions below and the punning rules of [§5.2](#52-raw-places) are obligations of the code that dereferences the pointer; the compiler checks none of them. A read, write, Take or borrow of a raw Place is undefined behavior unless all of these hold:

1. **Provenance.** What the access acts on lies within the pointer's provenance ([§5.2](#52-raw-places)): for `P@raw`, the storage of `P` (`x[0]@raw` cannot reach `x[1]`, even at the same address); for `Raw.allocate`, the whole allocation; otherwise [§5.5](#55-integer-addresses) or the operation contract ([§5.2](#52-raw-places)) of the operation that produced the pointer.
2. **Liveness and value.** The storage is live and aligned for `T`, also when `T` is zero-sized; a read needs a valid, initialized value. Replacing, moving or taking the contents ends only the contents; the storage stays live, but storage that the old contents owned (for example their heap buffer) ends with them.
3. **Authority.** The access does not exceed the capability that the path from which the address was taken has for that Place ([§13.5.5](13-operators-and-assignment.md#1355-follow) object-payload table, [§11.8](11-properties.md#118-static-storage)) or, for a punned Place ([§5.2](#52-raw-places)), instead for each Place that holds one of its bytes. Reading needs read capability; writing, Take and in-place destruction (`_ = (*p)@move`) need write capability; a borrow needs the capabilities that the operation table of [§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition) requires of its mode. For example, a `let` binding, a `ref` referent, an immutable static, and a payload reached through `let h: obj/T`, `rc`, `arc` or `objref` are read-only; a writable owning path (including the payload of a writable owning `obj/T`) and a mutable static are readable and writable; a `uniq` or `objuniq` referent is readable and writable only while that Loan is live. `Raw.allocate` storage is readable and writable; a pointer from an integer conversion has the authority that the guarantee of [§5.5](#55-integer-addresses) gives, and a pointer that an operation with an operation contract produces, such as a foreign import, the authority that contract states.
4. **Loans.** The access conflicts with no live Loan of a Place overlapping what it acts on, or of the dynamic collection whose element storage it acts on ([§4.9](04-arrays-indexing-and-slices.md#49-dynamic-collections)), except the Loan of the path the pointer was taken from. Here a Loan is live only while the borrow that formed it, or a reference derived from it, may be used: that an Origin still has the Loan ([§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking)) is no conflict of an untracked access.
5. **Untracked values.** While a value that the access writes or reads, or a value copied, read or borrowed from it, may still be used, the Places that the safe references in it refer to stay live, and no access conflicts with the Loans of the borrows that formed those references ([§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts)). Into an argument whose Type names an Origin only past a shared layer a call passes no Loan ([§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking)): a body stores a value past a shared layer, by an operation contract or through a raw layer, only where the value's Type is proven `Owned`; and it keeps there no raw pointer, for use after the call, to what any other value refers to. A Type that keeps a borrowed value takes `self: uniq/Self` for it, stores it past no shared layer, and lets safe code reach it after the call only through values and Places that get its Loans ([§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking)). An earlier copy of the receiver need not get them, and what gave the receiver out past a shared layer, as `dup(self: ref/Self) -> Self` does, gets none. The body of a Function value keeps no value whose Type is not proven `Owned` for use after the call, for its call is Shared ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure)).

```kimi
func h() -> ()
    var x: i32 = 0
    let r = x@ref
    let p = r@follow@raw          // raw/i32, taken through r's shared borrow.
    unsafe => *p = 1              // Undefined behavior: r@follow, a ref referent, is read-only (condition 3).
```

**Local variables.** A local variable's storage lives at one fixed address from its declaration until its scope ends. Moving its value or part of it (`@move`, a Partial Move) or taking from it through a raw Place ends only the lifetime of those contents: the storage stays live, the Places of those contents hold no value, and a later initialization (assignment to a `var`, or `Raw.initialize` through a raw pointer) fills the same Places. A raw pointer to the variable or to one of its parts therefore stays usable, under conditions 2-5, until the scope ends.

```kimi
var a = make()
let p = a@raw
consume(a@move)
a = make()
unsafe => inspect((*p)@ref)   // Valid: the same Place, initialized again.
```

**Object payloads.** A payload's address is fixed from publication until its destruction begins, whatever happens to the handle.

**Calls.** The slots and Type arguments that a Field names behind a raw layer belong to the Type of the value that has the Field, and a call passes Loans to them by its signature, as to those behind a `uniq` layer ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)), as `push` does in [§5.6](#56-raw-storage-operations).

**Unsafe bodies keep their contracts.** A function, constructor, accessor, `drop` or Closure whose body has an unsafe context keeps its contract for every input that safe code can give it (an unsafe function: for every input that meets its safety contract): through storage it reaches it stores a value only where its contract proves that the value's Origins outlive those of the storage ([§15.6.4](15-ownership-and-lifetime-analysis.md#1564-calls)), and past a shared layer only as condition 5 states, it forms no result its contract does not admit, and it relies on no fact that safe code can break, with two exceptions:

- facts about a Closure's captures, which the body that forms the Closure guarantees for every call of it, also one after an Origin of that body has ended ([§7.7.4](07-functions-and-callable-values.md#774-function-references-and-erasure));
- facts that safe code can break only from within one access domain `D` ([§9.4.1](09-names-signatures-and-access.md#941-access-levels-and-domains)) within a single Kotonoha: preconditions that a function or constructor whose effective domain is `D` documents with the `safety` item ([§2.3](02-source-and-lexical-structure.md#23-documentation-comments)), and the values of Fields writable only in `D`. The code of `D` answers for them at every write of such a Field, every direct call in `D` and every call through a function value formed in `D`. A call or Field write that the implementation makes for a language construct, such as an Array's growth, a destruction or an interpolation, counts as made in `D`, and the implementation answers for those facts there.

Any other function that cannot keep its contract for some inputs is an unsafe function ([§7.6](07-functions-and-callable-values.md#76-unsafe-functions)). Since a constructor cannot be unsafe, a constructor that adopts a caller's pointer is private or internal and documents the precondition, and a public unsafe function states it as its safety contract and calls the constructor; that call needs no unsafe context, since the constructor is not an unsafe function. The compiler checks none of this.

### 5.2.2. Borrowing raw Places

`@ref`, `@uniq`, `@objref` and `@objuniq` may borrow a raw Place. The result's referent is a fresh anchor ([§3.4.2](03-types-and-values.md#342-lending-points)) for a new Loan, the only one in the result's own outer Origin. Only a `ref` or `objref` borrow may have the Origin `static` ([§15.2.3](15-ownership-and-lifetime-analysis.md#1523-static-and-owned)). The code that forms a `uniq` or `objuniq` one guarantees that no chain ([§15.6.5](15-ownership-and-lifetime-analysis.md#1565-judging-origin-relations)) carries it there, whatever value an Origin of its contract, one that an omission gives ([§15.4.3](15-ownership-and-lifetime-analysis.md#1543-result-defaults)) included, a Closure's result Origin or an enclosing body's region takes. A safe line of the body or a caller can complete such a chain, and the compiler does not check it. The Origin of an exclusive reference, or of a `Loan` over one, that the inputs contain in every state, such as a `uniq/Self` receiver, is never `static`, nor is any Origin that it outlives. The anchor is not compared with Places not derived from it ([§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts)). That the borrow's accesses meet the conditions of [§5.2.1](#521-access-conditions) while the result or any value keeping its Origin is used is the obligation of the code that forms it. Code that gives a borrow of storage reached through a raw pointer an Origin of its signature guarantees that storage for that Origin: storage reached at the Origin `a` may be lent at `b` only where the contract proves `a outlives b`. A constructor that takes the pointer from its caller, and gives the storage an Origin that no input names, cannot guarantee it: it is one that adopts a caller's pointer (Unsafe bodies keep their contracts, [§5.2.1](#521-access-conditions)). An Origin that stands only in a callable's signature keeps no Loan in the callable's value ([§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking)), so a call of a Function value or Closure that lends storage reached through a captured raw pointer relies on a fact about its captures: the body that forms the value guarantees that storage for every later call. For `uniq` and `objuniq`, exclusivity rests on this obligation alone: no other path, including another raw pointer, accesses a Place overlapping the borrowed one. An exclusive borrow of a raw Place that a body lends through shared access must also satisfy [§15.5](15-ownership-and-lifetime-analysis.md#155-exclusive-origins). The authority to write the raw Place does not discharge this requirement.

```kimi
// Gives a function that shows the entry whenever it is asked.
func shower(entry: ref{static}/i32) -> (() -> i32) => func [entry] () -> i32 => entry@follow

func firstOf(p: raw/Array<i32>) -> (() -> i32)
    unsafe
        let list = (*p)@uniq
        return shower(list@follow[0]@ref)   // Accepted, but the obligation is broken: this carries list's Origin to `static`.

func report()
    let p = Raw.allocate<Array<i32>>(1)
    unsafe
        Raw.initialize(p, [7])
        let show = firstOf(p)
        (*p).clear()                        // No Loan conflict: the Type of show has no Origin that keeps the Loan.
        _ = show()                          // Undefined behavior: the element is gone.
```

Where nobody writes the list any more, `shower((*p)[0]@ref)` is right.

**Values stored through a supplied borrow.** When a body lends an exclusive borrow of a raw Place to a call or in its result, only the Origins of the borrow's Type keep the Loans of a value stored through it ([§15.6](15-ownership-and-lifetime-analysis.md#156-borrow-checking)). Unsafe code that later reads or takes from that storage, or gives safe code a borrow of it, meets condition 5 of [§5.2.1](#521-access-conditions) for every such value, as after a store through a raw pointer. Where a safe path to a borrowed raw Place remains that no contract shows, as `x` does in the example below, the code that forms the borrow meets that condition for every use through that path.

```kimi
func put(slot: uniq/ref{value}/i32, value: ref/i32) => slot@follow = value

func anchored()
    var z: i32 = 0
    var y: i32 = 1
    var x: [2 of ref/i32] = [z@ref, z@ref]
    let p = x@raw@raw/(ref/i32)          // Points to x[0].
    unsafe
        let e = (*p)@uniq                // A fresh anchor at x[0]: e carries its new Loan alone.
        put(e, y@ref)                    // Undefined behavior: x[0] now holds y@ref, which inspect(x) may still use after y = 5 (condition 5).
    y = 5                                // Valid: e, whose Origin has y's Loan, is no longer used, and no Loan passes through p.
    inspect(x)
```

### 5.2.3. Taking from raw Places

Raw Places offer Take ([§15.1.5](15-ownership-and-lifetime-analysis.md#1515-access-operations-and-acquisition)) without state tracking. `(*p)@move` takes the value and leaves the designated Place holding no value; the storage stays live, and `Raw.initialize` may place a value there again. Preventing a later read or a second destruction, also by the original owner, is the author's obligation. So is this: a value that the body takes, having reached it from static storage, or from its inputs only past a shared layer ([§15.6.2](15-ownership-and-lifetime-analysis.md#1562-place-overlap-and-conflicts)), and does not itself destroy, has a Type proven `Owned` ([§15.2.3](15-ownership-and-lifetime-analysis.md#1523-static-and-owned)) or Copy, whatever write authority an operation contract gives, since safe code may write through an exclusive borrow in any other value and no contract shows what that write reaches. `_ = (*p)@move` destroys the value in place, at statement temporary cleanup ([§14.2.4](14-control-flow.md#1424-explicit-discard)): its destruction, its `drop` included, acts on that Place, which then holds no value. Bare acquisition follows [§3.5](03-types-and-values.md#35-copy-and-move).

## 5.3. Pointer arithmetic and indexing

For `p: raw/T` and `n: isize`, `p + n` and `p - n` displace `p` by `n * stride(T)` bytes, and `p[n]` is `*(p + n)`. `p += n` and `p -= n` are compound assignments ([§13.7.2](13-operators-and-assignment.md#1372-compound-assignment)). No other pointer arithmetic exists.

`stride(T)` is the element spacing including padding ([§4.1](04-arrays-indexing-and-slices.md#41-fixed-arrays), [§21.1](../impl/21-layout-runtime-and-code-generation.md#211-storage-layout)). When it is zero, as for `raw/()`, every displacement is zero, so a generic `raw/T` needs no size Constraint; pointer equality then cannot find the end of a sequence of such elements, which is traversed by count.

A zero displacement preserves the pointer, including null. A nonzero displacement requires live storage, and both the source and the result must lie within the range of the pointer's provenance ([§5.2](#52-raw-places)) or one past its end; the result keeps the provenance and the pointer's Type. Overflowing `isize` or wrapping the address is undefined behavior. Indexing has no bounds check.

```kimi
unsafe
    pointer[-1] = 123
    let next = 1 + pointer       // Error: only p + n and p - n exist.
```

## 5.4. Addresses and conversions

| Form | Meaning |
| --- | --- |
| `P@raw` | The address of the Place `P`, of Type `raw/V` for the stored Type `V` of `P` |
| `E@raw/U` | Conversion of a raw pointer, a `usize` or `null` to `raw/U` |
| `E@usize` | For a raw pointer `E`, its numeric address ([§5.5](#55-integer-addresses)) |

Bare `@raw` takes no Type and applies to the written slot: for `p: raw/T`, `p@raw` is `raw/raw/T`, and a referent is `r@follow@raw`. It checks like an immediately ending `@ref`, reads nothing and leaves no Loan; for a Temporary Value, the pointer is valid only while the temporary lives. In an effect summary it accesses `P` ([§8.11.2](08-generics-constraints-and-contracts.md#8112-confined)). Through a conformance, `x[k]@raw` selects `index` ([§4.7.1](04-arrays-indexing-and-slices.md#471-index-expression-resolution)) and the pointer has the authority of the reference that `index` returns ([§5.2.1](#521-access-conditions)), so a pointer that writes the element is taken through an exclusive borrow: `let u = x[k]@uniq`, then `u@follow@raw`.

An Origin that `U` omits outside a nested signature is the operand's where `U` and the operand's pointee Type are the same after normalization, Origins aside, not merely of equal layout; otherwise it is inferred. An integer literal operand is fitted to `usize`. A conversion between raw pointer Types preserves address and provenance. No conversion reads a pointee, creates provenance or grants access; access as `U` still needs [§5.2](#52-raw-places) and [§5.2.1](#521-access-conditions).

```kimi
var number: i32 = 1
let p = number@raw            // raw/i32; no Loan is created.
let r = number@uniq
let q = r@follow@raw
unsafe
    *q = 2                    // Valid: inside r's Loan.
    *p = 3                    // Undefined behavior: conflicts with r's Loan.
r@follow += 1                 // r's Loan is live above.
```

```kimi
func takeR2(b: ref/i32, c: ref/i32, q: raw/ref{c}/Option<ref{b}/i32>) => ()

func samePointee(b: ref/i32, k: ref/i32, c: ref/i32, p: raw/ref{b}/Option<ref{k}/i32>)
    takeR2(b, c, p@raw/(ref/Option<ref{b}/i32>))   // Error: the omitted Origin is b, as in p, not c.
```

## 5.5. Integer addresses

Pointer/integer conversion requires a target with one address space, whose pointers carry no state beyond the address, whose addresses fit `usize` and whose pointer, `usize` and `isize` widths agree; elsewhere it is Unsupported. Null and zero convert to each other.

A `usize` carries no provenance. Converting an address back yields an equal address but no provenance, lifetime or permission; access through it needs a guarantee documented by the implementation that gives the pointer's provenance ([§5.2](#52-raw-places)), its authority and the values placed within that provenance; conditions 2, 4 and 5 of [§5.2.1](#521-access-conditions) still apply. A punned read of a raw pointer from bytes that no raw pointer wrote gives such a pointer ([§5.2](#52-raw-places)).

```kimi
let restored = pointer@usize@raw/i32   // Equal address only; no provenance.
```

## 5.6. Raw storage operations

```kimi
public group Raw   // Kimi.Raw
    public func allocate<T>(count: isize) -> raw/T
    public unsafe func release<T>(storage: raw/T)
    public unsafe func initialize<T>(storage: raw/T, value: T)
    public unsafe func slice<T>(storage: raw/T, length: isize) -> Slice<T>{origin s}
    public unsafe func lend<T>(storage: raw/T) -> Ref<T>{origin s}
    public unsafe func readVolatile<T>(storage: raw/T) -> T
        T is PrimitiveInteger
    public unsafe func writeVolatile<T>(storage: raw/T, value: T)
        T is PrimitiveInteger

    public struct Ref<T> {origin source}     // A pointer that stands for a ref{source}/T.
        Self is Copy
        let loan: Loan<ref{source}/T>
        let address: raw/()
        public computed pointer: raw/T
            get() => self.address@raw/T
```

- **`allocate`** (safe) allocates raw storage for `count` elements; it holds no value. A negative `count`, an overflow of `count * stride(T)` or a failure Aborts ([§17.4.3](17-failure-handling.md#1743-termination-and-cleanup)). The largest alignment `allocate` supports is implementation-defined; a larger alignment of `T` is Unsupported at compile time. A zero-byte request returns a non-null aligned address with zero-length provenance of its own; zero-byte results may equal each other.
- **`release`** takes null, a zero-byte result or the start of an unreleased `allocate` result, possibly converted to another raw pointer Type; it ignores null and frees nothing for a zero-byte result, which may be released again. Every Non-Copy value placed in the storage must already be destroyed, taken or relocated, whole or, if destroying it whole would only destroy its components ([§16.3.2](16-scope-exit-and-destruction.md#1632-component-destruction)), by its remaining Non-Copy components under the same rule. Afterwards every pointer into the storage is invalid.
- **`initialize`** moves `value` into a Place of `T` at `storage` under the placement rule of [§5.2](#52-raw-places).
- **`slice`** forms a shared `Slice` of the `length` elements starting at `storage`; `length >= 0` is the caller's obligation. When `length == 0`, `storage` may be any value, including null, and is not accessed. When `length > 0`, `storage` is non-null and aligned for `T`, `length * stride(T)` fits in `isize`, and for each `i` below `length`, `storage[i]` designates a distinct Place within `storage`'s provenance holding a complete value of `T` (for example placed by `Raw.initialize`) or belonging to a `noinit` array ([§4.3.4](04-arrays-indexing-and-slices.md#434-noinit)); element `i` of the result is that Place. Formation reads no element; an unwritten `noinit` element must still be written before it is read. The result Origin `s` appears only in the result ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)) and has a fresh anchor ([§5.2.2](#522-borrowing-raw-places)); the elements must not be written for the whole Origin.
- **`Ref<T>`** keeps a pointer into storage that is borrowed from `source` and only read, where neither a `ref` nor a Slice can state the borrow: the nodes of another value's tree, or elements whose number is kept elsewhere. It counts as its Fields say, so as a `ref{source}/T` ([§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins), `Loan<T>`): it is Copy and covariant, and a call passes no Loan into it that it would not pass into that borrow. `pointer` is the pointer that `lend` was given, with read authority only, whatever authority the given pointer has: nothing may be written through it or through a pointer derived from it. Only `lend` makes one from a pointer.
- **`lend`** gives `storage` as a `Ref`. It reads nothing, and `storage` may be any value, including null. The result Origin `s` appears only in the result and has a fresh anchor, as `slice`'s. The caller guarantees for the whole Origin `s` that each Place read through `pointer`, or through a pointer derived from it, is live and holds a complete value when it is read, and that nothing writes it. Every such read is one of a raw Place, with the conditions of [§5.2.1](#521-access-conditions).
- **`readVolatile`** reads, and **`writeVolatile`** writes, the `T` at `storage` with a volatile access: one machine access of `T`'s size, or, for a `T` wider than the target's machine word (`i128` and `u128` on a 64-bit target), one machine access per word of `T` in an unspecified order. The implementation never merges, removes or duplicates these accesses, splits none further, and performs them in program order with every other volatile access; other accesses may move across them. The conditions of §5.2.1 apply as to a read or write of `*storage`. `writeVolatile` writes `value` whether or not the Place holds a value: a `T is PrimitiveInteger` value has no destruction. A volatile access is not atomic ([§22.3.7](22-core-execution-and-foreign-functions.md#2237-data-races)).

In an effect summary, `allocate` is an allocation and the other functions are raw accesses ([§8.11.2](08-generics-constraints-and-contracts.md#8112-confined)).

```kimi
public struct Buffer<T>
    internal let data: raw/T               // Buffer owns the storage; internal: BufferView reads it.
    internal var length: isize
    let capacity: isize                    // private: only Buffer uses it.

    public init(capacity: isize)
        unsafe => self.data = Raw.allocate<T>(capacity)   // Gives the Buffer the allocation (§5.7).
        self.length = 0
        self.capacity = capacity

    public func push(self: uniq/Self, value: T)
        require self.length < self.capacity else => $abort("Buffer is full")
        unsafe => Raw.initialize(self.data + self.length, value@move)
        self.length += 1

    public func get(self: ref/Self, index: isize) -> ref/T
        require 0 <= index and index < self.length else => $abort("Index out of range")
        unsafe => return self.data[index]@ref

    public func items(self: ref/Self) -> Slice<T>
        unsafe => return Raw.slice(self.data, self.length)

    public func view(self: ref/Self) -> BufferView<T>
        return BufferView<T>.init(self)

    drop
        let data = self.data
        while self.length > 0
            self.length -= 1
            unsafe => _ = data[self.length]@move   // Destroy in place, in reverse order.
        unsafe => Raw.release(data)

public struct BufferView<T> {origin source}
    let data: Raw.Ref<T>{source}
    let length: isize

    internal init(buffer: ref{source}/Buffer<T>)   // internal: Buffer.view calls it.
        unsafe => self.data = Raw.lend(buffer.data)
        self.length = buffer.length

    public func get(self: ref/Self, index: isize) -> ref{self.source}/T
        require 0 <= index and index < self.length else => $abort("Index out of range")
        unsafe => return self.data.pointer[index]@ref
```

Private access covers only the declaring Container and bodies nested in it ([§9.4](09-names-signatures-and-access.md#94-access)), so members the two structs share are `internal`; `Buffer`'s bodies may still rely on `length` and `capacity`, which only code in its Kotonoha can write ([§5.2.1](#521-access-conditions)). A live `BufferView` keeps the shared Loan of `source`, by its `Raw.Ref`, so `push` meanwhile is a borrow error. The raw layer in `data` makes `Buffer<T>` invariant in `T`; `BufferView<T>` is covariant, as a `ref/T` is ([§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins)). `data` names `T` behind a raw layer, so by the signatures of `push` and `get` an inserted value keeps its Loans while the `Buffer` and every value taken or borrowed from it live (Calls, [§5.2.1](#521-access-conditions)). `get` is sound: the Origin of `self.data[index]@ref` is fitted to its result Type, whose Origin is the receiver's ([§15.6.1](15-ownership-and-lifetime-analysis.md#1561-origin-relations-and-well-formedness)), so a caller keeps its Borrow of the Buffer, and through it the Loans of the stored values, while it uses the result. `BufferView.init` reads `buffer.data` past `buffer`'s shared layer, and `BufferView` only reads through that pointer, as a `Raw.Ref` requires.

A caller is checked against these signatures alone, never against `push`'s body:

```kimi
func example()
    var x: i32 = 1
    var b = Buffer<ref/i32>.init(capacity: 1)
    b.push(x@ref)
    x = 2                         // Error: push's value enters at T, a Type argument of b's Type.
    let item = b.get(index: 0)
    inspect(item)
```

## 5.7. Raw pointers that a value keeps

A raw layer states no Origin and no ownership, so it takes no braces.

**Storing a raw pointer.** A Field, or a payload element of an enum Case, **keeps a raw pointer** where its declared Type, after aliases and projections with a selected binding ([§8.2.3](08-generics-constraints-and-contracts.md#823-type-identity-and-identity-premises)), is a raw layer, or a Tuple, a fixed array or an `Option` that contains one at any depth of these three; what stands on the way, a component, an element or an `Option`'s payload, is called a component here. Two operations on it need an unsafe context:

- a write that fills such a raw layer from any source but a `null` literal: an assignment to the Field or to the component, the initialization of an instance Field and the construction of the Case. Each layer that a Tuple, array or Case expression fills is judged by its own element, so `(null, 0)` and `.None` need none;
- an exclusive borrow of the Field or element, or of a component that has such a raw layer, also an implicit one, by `@exchange` or `@swap`, or by a match that binds the element exclusively. Safe code can write any pointer through such a borrow, so the code that forms it answers for those writes as for its own.

A local, a parameter, a result, an argument and a capture need no unsafe context, nor does the initializer of a static Field ([§11.8](11-properties.md#118-static-storage)). The construction of a Case that puts a raw pointer in such a payload element needs one wherever its value goes, also in the initializer of a static Field: a function, or a `do` with an Unsafe Block, makes that value. An assignment that calls a custom, computed or required `set` passes an argument; it is the `set` that needs the context where it writes `storage` or another Field. An initializer at an instance Field's declaration has no unsafe context, so it can fill a raw layer only with `null`; a constructor puts any other pointer. A Field whose declared Type is a Type parameter, an unresolved projection, a pair layer or another declared Type, such as `Array<raw/u8>`, keeps none: the bodies of that declaration know no pointer there, and code that relies on such a pointer answers for it as for any value of a Field ([§5.2.1](#521-access-conditions)).

**Ownership.** A value **owns** storage that it reaches by a raw pointer when the code that puts the pointer there gives it that ownership, until the pointer is replaced or taken, or the value ends. No Type shows it: an owner and a cursor may have the same Field. The code that gives ownership has it to give (for example, the pointer came from `Raw.allocate` and no other value owns the storage), so at most one value owns a storage. Meanwhile only code acting for the owner (its constructor or `drop`, or code given the value, a borrow of it or of a value holding it, or a pointer to either, also through references such code lends) releases the storage or ends or takes values placed in it, and code other than `drop` that releases it replaces the pointer, or what the owner's code reads to know that it owns, before the value is next used. An owner is not Copy: a `drop` keeps it from being so ([§3.5.2](03-types-and-values.md#352-copy-capability)), and an owner without one does not declare `Self is Copy`. The promise concerns ownership, not access paths: each access to the storage meets the conditions of [§5.2.1](#521-access-conditions) whatever pointer it uses, the kept pointer and others formed before it was put there included, and a release meets those of `Raw.release` ([§5.6](#56-raw-storage-operations)). Breaking the promise is undefined behavior.

**What a Field says.** The checks read a Field's Type, never what its pointer is used for ([§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins)), so the author of a Type states what the value keeps:

| The value keeps | Field |
| --- | --- |
| storage that it owns | `raw/T` |
| one borrowed value | `ref{a}/T`, `uniq{a}/T` |
| borrowed contiguous elements | `Slice<T>{a}`, `UniqSlice<T>{a}` |
| other borrowed storage that is only read | `Raw.Ref<T>{a}` ([§5.6](#56-raw-storage-operations)) |
| other borrowed storage that is written | `raw/T` and a `Loan<uniq{a}/T>` |

A `raw/T` that a Field's declaration writes always counts as one through which the value writes a `T`, whatever other Fields stand beside it and whether or not the value owns the storage. For a view that only reads, this is safe but strict: a call that takes the view by value and relates its `T` with the Type of another argument passes that argument's Loans into the view. A `Raw.Ref<T>`, or the view given by `ref`, avoids it. A pointer whose Type hides what it points to, such as a `raw/u8`, shows none of its contents, nor does one that stands only in a Type argument of the value's own Type, such as the `raw/T` of a `Kept<raw/T>` ([§15.3.5](15-ownership-and-lifetime-analysis.md#1535-variance-loan-requirements-and-phantom-origins)): the author states them by another Field.

```kimi
struct Allocation
    let data: raw/u8

    /// Creates an Allocation that owns the storage at pointer.
    ///
    /// - safety: pointer is a Raw.allocate result that no other value owns.
    init(pointer: raw/u8)                          // Private: each call in Allocation meets the precondition.
        unsafe => self.data = pointer              // Gives the Allocation the storage.

    drop
        unsafe => Raw.release(self.data)

    /// Returns an Allocation that owns the storage at pointer.
    ///
    /// - safety: pointer is a Raw.allocate result that no other value owns.
    public unsafe func adopt(pointer: raw/u8) -> Allocation
        return Allocation.init(pointer: pointer)   // No unsafe context: init is not an unsafe function.
```

```kimi
struct Slot
    internal var data: raw/u8
    public init() => self.data = null

    /// Stores pointer and returns the pointer stored before.
    ///
    /// - safety: pointer is a Raw.allocate result that no other value owns.
    public unsafe func replace(self: uniq/Self, pointer: raw/u8) -> raw/u8
        unsafe => return self.data@exchange(pointer)

    func demo(self: uniq/Self, q: raw/u8)
        let old = self.data           // A Copy of Type raw/u8.
        self.data = null              // Valid: a null literal.
        self.data = q                 // Error: needs an unsafe context.
        _ = self.data@exchange(old)   // Error: so does an exclusive borrow of the Place.
```
