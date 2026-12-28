# Origin Brace Notation — Specification Draft and Implementation Plan (EN, r4)

**取り込み済み** (closed 2026-12-28; dispositions in `docs/archive/INTEGRATED.md`).

**Status.** Approved by the owner, who ordered the work started on 2026-12-26 (§2 #35). Class: Major (SPEC revision). Written on dev `cd6bcd1430` (2026-12-24, window W-656); its texts were checked again on 2026-12-26 on dev `d940abf9f4` (W-689) with W-690's documents. r1 (2026-11-29, Japanese) and r2 (2026-12-12, base `c69d9e4fe`) are earlier versions. The owner answered Q1 to Q4 and Q6 on 2026-12-25, each as recommended (§2 #30 to #34), and Q5 on 2026-12-26 (#35). Line numbers and counts are those of the base unless a place says otherwise; OB-G1 renews them.

**Revision r4** (2026-12-26). Two independent reviewers read r3 against dev `d940abf9f4` (W-689) and W-690's documents; both accept it with exact changes, which are applied: later answers of the owner (O-1232, O-1260, O-1263, O-1267), new passages of the SPEC, C# files among the generated ones, C# code among the overrides, the cut-over with the branches in progress (OB-T12, OB-D3), and the start (Q5).

**Revision r3.** dev has moved 4,289 commits since r2. r3 brings the plan into line with it and applies two independent reviews (§16):

- the SPEC text follows the owner's later answers on specialization headers (O-988), nested signatures and locals (O-1105 to O-1107) and result defaults (O-1113);
- passages of the SPEC that r2 did not cover are listed and rewritten (§6.16, §6.17);
- the implementation plan is new: a migration tool first, then one converted landing from a trunk, in 50 units of at most one hour per phase (§14). It replaces r2's staged migration (Q2 (A));
- its six questions for the owner are answered (§15).

**Scope and constraints.**

- The work starts now, by the owner's order of 2026-12-26 (§2 #35), after the independent review of this text and before "nothing new begins" (DECISIONS Q44).
- This plan is saved in `docs/implementing` by the same order. SPECJ and GUIDE are not updated until the owner says so (§2 #26).
- Text meant for the repository (SPEC, DECISIONS, STYLE and others) is quoted as it would be written (§6, §7).
- The new syntax does not exist yet, so no example has been compiled. The old form of the examples was checked with the Release CLI of the base.

**Contents.**

| § | Section |
| --- | --- |
| 1 | Purpose |
| 2 | Decisions |
| 3 | Rules |
| 4 | Mapping |
| 5 | Examples |
| 6 | SPEC revision text |
| 7 | Other documents |
| 8 | Principles |
| 9 | Overturned decisions |
| 10 | Implementation impact |
| 11 | Acceptance table |
| 12 | Out of scope |
| 13 | Readings |
| 14 | Implementation plan |
| 15 | Questions for the owner |
| 16 | Revision record |

## 1. Purpose

Make Origin (lifetime) notation lighter than Rust's and harder to misread. The current notation has these problems:

- `during`, which gives a borrow's Origin, sits far from its layer, and several layers need grouping. Its target is decided by a dedicated rule (SPEC §3.3.2).
- An associated-Type family's `LentItem(step)` looks like a function call, and it is unclear where the name `step` is introduced.
- An unbound name in a signature silently becomes a new Origin, so a misspelling surfaces only as a lifetime error (SETTLED).
- A multi-slot Type can be written only with a binding set and relations.

```kimi
// Before
contract LendingIterator
    associate LentItem(step) for uniq/Self during step
    func next(self: uniq/Self during step) -> Option<Self.LentItem(step)>

contract Iterator: LendingIterator
    associate Item
    associate LendingIterator.LentItem(step) is Item

func swap(p: Pair) -> Pair{r}
    origin r.a == p.b
    origin r.b == p.a

// After
contract LendingIterator
    associate LentItem{origin step} for uniq{step}/Self
    func next(self: uniq/Self) -> Option<Self.LentItem{self}>

contract Iterator: LendingIterator
    associate Item
    associate LendingIterator.LentItem{_} is Item

func swap(p: Pair) -> Pair{a: p.b, b: p.a}
```

## 2. Decisions

Owner answers are quoted verbatim.

| # | Decision | Source |
| --- | --- | --- |
| 1 | `during` is abolished; Origins are written in braces. | Owner: 「ref/T{a} にします つまりduringを廃止する。」 |
| 2 | Braces bind to what immediately precedes them: after a Semantics word, to that layer (`ref{a}/T`); after a Type name, to that Type's slots (`Slice<T>{s}`). Name resolution never decides the target. This replaced #1's postfix form (`ref/T{a}`). | Owner: 「3つの推奨を全て採用します。」 (recommendation 3: option X) |
| 3 | A name inside braces is a reference; a declaration is `{origin a}`. | Owner: 「{origin a}がいいかな。」 |
| 4 | Every name that appears from nowhere carries `origin`, headers included: `struct View<T> {origin source}`. | Owner: 「何もないところから名前が出るときは、originを足したい」 |
| 5 | A multi-slot header writes `origin` per name. | Owner: 「案1（名前ごと）」 |
| 6 | A family's declaration (the Contract side) carries `origin` too. | Owner: 「付ける」 |
| 7 | Optional: the written order is the applied order (under option X, `ref{a}/T?`). | Owner: 「ref/T{a}?（書く順＝適用の順）で」 |
| 8 | Implicit introduction in signatures is abolished, overturning SETTLED "Signature Origin names are introduced implicitly". | Owner: 「OKです。」 |
| 9 | Binding sets are abolished. | Owner: 「推奨通りでOKです。」 (12 items) |
| 10 | A multi-slot Type is given by slot name (`Join{left: a, right: b}`); an unwritten slot is treated as omitted. | Owner: 「3つの推奨を全て採用します。」 (recommendation 2) |
| 11 | `{origin k}` is also allowed in local annotations. | Same (recommendation 1) |
| 12 | `{origin}` may be written in headers, family declarations and specifications, named callable signatures (their Function Types included), Constraints, `when`, Contract clauses and locals; not in Fields, payloads, base Types, aliases or expressions. | Owner: 「推奨通りでOKです。」; #11 |
| 13 | One declaration per scope; references may precede or follow it. | Owner: 「推奨通りでOKです。」 |
| 14 | No Origin may be named `origin`. | Same |
| 15 | STYLE: prefer value names for Origins (`{self}`, `{x}`). | Same |
| 16 | Expression qualifiers take references only. | Same |
| 17 | Strengthening elision (the Fable 5.2 review's options 1(a) and 1(b)) becomes a separate proposal. | Same |
| 18 | The proposal and the SPEC revision may proceed before the implementation; the implementation follows R7's exit. (Replaced by #31 and #35.) | Same |
| 19 | `_` is used only for a family's unused binder, `{_}`. | Owner: 「全て推奨の内容でOKです。」 (7 items) |
| 20 | A single-slot Type takes exactly one unnamed entry (`Slice<T>{source: a}` is invalid). | Same |
| 21 | In a Constraint, a slot that named braces leave unwritten is quantified like an unrelated declaration. | Same |
| 22 | Qualifiers need no grouping (`Cursor{y}.Item`, `Outer{x}.Inner{y}`). | Same |
| 23 | In an Adaptation Target, `Name{…}` followed by `/` reads as Semantics (the rule of §F.9.4). | Same |
| 24 | Formatting: a header takes a space; applications and layers are written tight. | Same |
| 25 | No permanent diagnostic for the old syntax; migration is a one-time AST rewrite. | Same |
| 26 | No proposal file is written yet, and SPECJ is not updated yet. | Owner: 「11提案書はまだ書かないでください。12SPECJはまだ更新しなくていいです。」 |
| 27 | §13 readings 8–13 (family application in Adaptation, declarations on an associated Type's right-hand side, removal of §15.4.1's class rule, removal of alias clauses, accessors and Property requirements, sets inside initializer expressions) are approved. | Owner: "Accept all six" |
| 28 | §13 readings 1–7 (unwritten slots in a Constraint, `_` for unused parameters, Adaptation judgement, expression braces, the name `origin`, local declarations, Contract comparison) are approved. | Owner: "Accept 1–7 too" |
| 29 | Under the brace notation the owning mark of a raw layer is `raw{own}/T`, not `raw{self}/T`; `own` is a keyword inside braces, no Origin slot is named `own`, and `ref{own}/T` is an error. Until the brace notation lands, SPEC keeps `raw/T during self`. | Owner, O-626 (2026-12-03, during the C plan; INTEGRATED): 「所有層の記法は、raw{own}/T です。」 |
| 30 | A specialization or override header references the Origin names it inherits and declares none (Q1 (b)). | Owner, 2026-12-25: 「Brace Q1〜Q4とQ6を推奨で確定し、開始時期の2問は未決のまま残します。」 |
| 31 | The notation changes in one converted landing from a trunk, tool first, with the exceptions of §14.1 (Q2 (A)). So the SPEC revision that #18 let go first lands together with the implementation. | Same |
| 32 | An Origin declared in a function's own Constraint is the signature's where an input or the result uses it, wherever `origin` stands (Q3 (b)). | Same |
| 33 | Only the outer Semantics chain of an adaptation target takes no Origin; names in the target take braces as in any Type (Q4 (A)). Readings 3 and 8 stand as restated. | Same |
| 34 | Readings 6, 10 and 13 stand as restated (Q6 (A)). | Same |
| 35 | The work starts now, once the independent review accepts (Q5). The plan is saved in `docs/implementing`, which ends #26 for the plan's file; SPECJ still waits. | Owner, 2026-12-26: 「独立レビューを通してください。Acceptされたら、docs/implementingフォルダーに保存し、実装作業を開始してください。」 |

#26's proposal folder is `docs/proposals`. #29 postdates r1: dev's C plan removed raw-pointer Origins (DECISIONS R7-M235), leaving `during self` only as the owning mark.

**What moved under these decisions since r2.** SPEC revisions that the owner approved after 2026-12-12 changed the ground of some readings. The decisions stand; the owner has since settled these points (#30 to #35; §15):

| Decision | What changed | Question |
| --- | --- | --- |
| #18 (order of landing) | The corpus has grown 2.7 times, and the two notations collide in a second place (§10.4). | Q2, Q5 |
| #23, #28 (readings 3 and 8) | A slot must be written on an object target's Core in some positions today, and r2 forbade it. | Q4 |
| #13 (a declaration may stand anywhere in its scope) | A name declared in a Constraint and one declared in the signature mean different things today. | Q3 |
| #27, #28 (readings 6, 10 and 13) | The SPEC rules they cite changed (O-1106, O-1113). r3 restates them. | Q6 |

## 3. Rules after the change

### 3.1. What braces bind to

`{…}` binds to what is written immediately before it. The target is fixed by syntax alone and never moved by name resolution (name resolution only checks that the target is valid).

| Preceded by | Meaning | Example |
| --- | --- | --- |
| A Semantics word (`ref`, `uniq`, `objref`, `objuniq`) or a pair binder | The Origin of that borrow layer | `ref{a}/T`, `s{a}/T` |
| `raw` | Only the owning mark `{own}`, in the inline storage of a struct or enum; it gives no Origin (SPEC §5.7, O-626) | `raw{own}/T` |
| A Type name (each segment of a path) | The slots that segment's own header declares | `Slice<T>{s}`, `Outer<T>{a}.Inner<U>{b}` |
| An associated Type's name | That associated Type's Origin parameters | `Self.LentItem{self}` |

- `owner`, `obj`, `rc` and `arc` take no braces. A raw layer states no Origin (DECISIONS R7-M235); its only braces are the owning mark `{own}` where SPEC §5.7 allows it, which is no part of the value's Type (`raw{a}/T`, and `raw{own}/T` in a parameter, are errors).
- Braces on a Type with neither slots nor parameters (a Type parameter `T`, `i32`, …) are an error. `ref/T{a}` is an error; write `ref{a}/T`.
- Braces on an associated Type without Origin parameters are an error (`Self.Item{a}`). Specifying an associated Type never rebinds its Type's Origins (SPEC §8.5.1).
- A layer or a Type name takes at most one brace list.
- A Contract declares no slots, so its own name takes no braces. A Container before it on the path takes its own, as in `Self is Outer{q}.K` and `T is Outer{y}.K` for a Contract `K` nested in `struct Outer {origin o}`.
- `uniq{static}/T` and `objuniq{static}/T` are errors; a pair layer `s{static}/T` is not (SPEC §15.2.3).
- `?` wraps the whole: `ref{a}/T?` is `Option<ref{a}/T>`. The written order is the applied order.
- The parser reads `Name{…}` — a lone name without Type arguments — as a pair binder (Semantics) when the one token after `}` is `/`, and as a Type name otherwise. The brace contents have the same syntax in both readings, so nothing is reparsed. `Foo<T>{a}/U` is an error.

### 3.2. References and declarations

| Spelling | Meaning |
| --- | --- |
| `{a}`, `{x}`, `{self}`, `{x.source}`, `{static}`, `{a and b}` | A reference: a visible Origin, a value's outer borrow Origin, a projection of a value's slot, `static`, an intersection |
| `{origin a}` | A declaration: introduces a new Origin `a` at this position and uses it here |

- Referencing an unbound name is an error ("unknown name").
- An Origin declared in a named callable's signature is universally quantified, as an implicitly introduced one is today, and may appear in the result alone (a caller-chosen Origin).
- An Origin declared inside a Function Type or a Callable belongs to the enclosing declaration and is fixed for every call of the value. The per-call Origins of a Function Type have no names (SPEC Appendix D.4 defers them). So `(ref{origin a}/T) -> ref{a}/T` is not a function polymorphic in `a`; that function is `(ref/T) -> ref/T`.
- An Origin declared in a function's own Constraint is an Origin of its signature where its own input or result names it, wherever `origin` stands (§15 Q3). Any other Origin declared in a Constraint that no relation of its declaration equates with another quantifies every choice that its relations allow, as a set does today, also where a member's signature names one that its struct's Constraint or a `when` list declares.
- So `F is Callable<(ref{origin k}/i32) -> i32>`, with `k` used nowhere else, demands the bound for every choice of one fixed `k`; the body cannot call `f(x)` with its own borrow. For a per-call Origin write `Callable<(ref/i32) -> i32>`.
- A specialization or override header only references the Origin names that it inherits (§15 Q1).
- Each name is declared once per scope. Within one scope (a signature with its Constraints, a local's Type and clauses), a reference may precede the declaration.
- Inside a parameter's default, a later parameter still counts as bound: `{origin z}` repeats its name and `{z}` references a value that the default cannot use. Both are errors.
- `origin` inside braces always begins a declaration, and `own` inside braces is always the owning mark (O-626). No Origin may be declared with the name `origin` or `own`, and a value named `origin` or `own` cannot be referenced as an Origin; `ref{own}/T` is an error.

### 3.3. Origins of Types

| Type | Spelling | Example |
| --- | --- | --- |
| Single slot | One unnamed entry | `Slice<T>{a}`, `Slice<T>{origin s}` |
| Several slots | `slot: entry`, in any order, each slot at most once | `Join{left: a, right: b}`, `Join{left: origin x}` |
| Nested Type | Each path segment takes only its own header's slots | `Outer<T>{a}.Inner<U>{b}` |

- The slot count (one or several), name matching and the completion of unwritten slots apply to the slots the segment's own header declares. Slots a nested Type inherits are not counted: inside the enclosing Type they come from the environment, and from outside through the braces of the segment that declares them, as Type arguments do (SPEC §9.7.1).
- Positional entries for a multi-slot Type are an error, and so is a slot name for a single-slot Type. An unknown slot name and a mix of positional and named entries are errors too.
- An unwritten slot is completed by the same rule as omitted braces (SPEC §15.4). In the input of a Function Type, a Callable or an anonymous function it is therefore a per-call Origin: in `cb: (Pair{a: x}) -> i32`, `b` is new for each call. To fix it, declare it: `(Pair{a: x, b: origin b}) -> i32`.
- In a Type in a Constraint, outside a Function Type, an unwritten slot is quantified like an unrelated declaration.
- Writing the same Origin for several slots makes them equal (`Join{left: origin x, right: x}`). An Origin declared in a result position, however, is caller-chosen (SPEC §15.4.1). To give two result slots the same default, write the default explicitly (§4.2).
- Slot names remain API. A header's order is not API.

### 3.4. Associated-Type families

| Use | Spelling |
| --- | --- |
| Declaration | `associate LentItem{origin step} for uniq{step}/Self` |
| Specification | `associate LendingIterator.LentItem{origin step} is ref{step}/i32` |
| Unused parameter | `associate LendingIterator.LentItem{_} is Item` |
| Application | `Self.LentItem{self}`, `I.(LendingIterator).LentItem{it}` |
| Several parameters | `associate Item{origin a, origin b}`, `S.Item{x, y}` |

- Parameters correspond by position (parameter names are not API; renaming them keeps the Contract).
- A declaration's braces hold only `origin` declarations; a specification's braces hold only `origin` declarations or `_`.
- An application needs every argument; `_` and omission are not allowed.
- A specification parameter that its right-hand side and clauses do not use must be `_` (naming it and not using it is an error).

### 3.5. Where declarations may appear, and their scope

| Position | Declaration | Visible in |
| --- | --- | --- |
| A struct or enum header | Yes | The Type's declaration and inherited members |
| A family's declaration or specification (Origin parameters) | Yes | Its right-hand side, formation Type and attached clauses |
| An associated Type's declaration or specification: its right-hand side or formation Type | Yes | That declaration and its attached clauses |
| A named callable's signature (function, constructor, explicit accessor, function requirement, Property requirement; its Function Types and Callables included) | Yes | That declaration's signature, clauses and body |
| A Constraint, a `when` list, a Contract-wide clause | Yes | The declaration the Constraint belongs to (as for sets today). In a function it may be an Origin of the signature (§3.2, Q3) |
| A specialization or override header | No (Q1) | References the inherited names, which are also in scope in the body |
| A local's annotation | Yes | Its Type, attached clauses and the following scope. Without an initializer, the declared Origin is inferred from the assignments that initialize the local (SPEC §15.4.4) |
| A Field, a Property's Type, a payload, a base Type | No | References public Origins (a hidden Origin is rejected by storage completion); a raw layer in a Field or payload may carry the owning mark `{own}` |
| An alias | No | References visible Origins (only `static`, since aliases head the source). Attached clauses are removed (§13 #11) |
| An expression, an anonymous function's header, a parameter's default (outside its locals) | No | References only. SPEC §15.3.4's row "Set named in another expression of a body" goes (§13 reading 13) |

An Origin declared on an associated Type's right-hand side or formation Type that no relation of its declaration equates with another is quantified in a Contract's declaration (the requirement holds for every choice) and is a hidden Origin, an error, in a conforming Type's specification.

### 3.6. `_`

`_` may be written only for an unused Origin parameter in an associated-Type specification (`{_}`). It is not allowed for a layer, a Type's slot or a family application.

### 3.7. Adaptation Targets, expressions and qualifiers

- **Adaptation Targets** (Q4 (A)): braces that give a layer's Origin are not allowed on the outer Semantics chain; those Origins are inferred (a raw layer states none, so `q@raw{r}/U` is an error like `x@ref{a}/T`, DECISIONS R7-M235). As today, the chain is judged after Optional expansion, so the `{a}` of `saved@ref{a}/T?` is an annotation of the Option's payload (grouping gives the same). Everything else in the target is written as in any Type: the Core or View Target may carry slots, as in `d@objref/Base{static}`, an unwritten slot is inferred, and an associated Type's Origin parameters are always written, as in `x@Self.LentItem{a}`. Braces close themselves, so today's grouping, as in `x@(Self.LentItem(a))` and `d@objref/(Base during static)`, is not needed. After `@`, `Name{…}/` reads as Semantics, so `x@s{a}/T` is no division but an error for an Origin on the outer layer.
- **Expressions:** braces may follow only a path segment that denotes a Type, and take references only (`Cursor{r}.init(r)`, `Outer{a}.helper()`). Braces on a segment that denotes no Type (`f{a}(x)`, `value{a}.field`) are located errors.
- **Case references:** the enum's own name takes no braces (`View<T>{a}.Some(…)` is an error, as today). A Container that encloses the enum may, as in `Outer{x}.E.Some(y)`, since `(Outer{k}).E.Some(y)` is accepted today. A Case Pattern's qualifier takes none.
- **Contract references:** each Container segment that declares slots takes braces of references (§3.1).
- **Qualifiers:** no grouping is needed. `(Cursor during y).Item` becomes `Cursor{y}.Item`. `BoundContainerQualifier` leaves the grammar.

### 3.8. What does not change

- The relations `origin a == b` and `origin a outlives b`; `and` and `static`.
- The meaning of Origins (regions, intersection, `outlives`), quantification, the elision and completion rules (except §15.4.1's class rule, §6.7), local inference.
- Type formation, Loans, variance, Phantom, `Owned`, and the absence of any run-time representation of Origins.
- Projection from a value, `x.source` (it follows only borrow layers and never enters Fields, elements or Type arguments).

## 4. Old-to-new mapping

### 4.1. Borrow layers

| Use | Old | New |
| --- | --- | --- |
| A borrow's Origin | `ref/T during a` | `ref{a}/T` |
| Several layers | `ref/(uniq/T during b) during a` | `ref{a}/uniq{b}/T` |
| Optional | `ref/T? during a`, `(ref/T during a)?` | `ref{a}/T?` |
| Intersection | `ref/T during (a and b)` | `ref{a and b}/T` |
| Projection, `static`, a value | `during self.source`, `during static`, `during x` | `{self.source}`, `{static}`, `{x}` |
| The owning mark (SPEC §5.7) | `raw/T during self` | `raw{own}/T` (O-626) |
| A borrow inside a raw layer | `raw/(ref/T during a)` | `raw/ref{a}/T` (a raw layer states no Origin, so `raw{a}/ref/T` is an error, as `raw/ref/T during a` is today) |
| Object borrow | `objref/Holder<ref/i32 during c> during o` | `objref{o}/Holder<ref{c}/i32>` |
| Pair binder | `s/T during a` | `s{a}/T` |
| A Function Type's result | `(A) -> ref/B? during b` | `(A) -> ref{b}/B?` |
| A borrow of a function value | `ref/((A) -> B) during a` | `ref{a}/((A) -> B)` |

### 4.2. Slots of named Types

| Use | Old | New |
| --- | --- | --- |
| Single slot | `Slice<T> during a` | `Slice<T>{a}` |
| A borrowed single-slot Type | `ref/(Slice<T> during s) during a` | `ref{a}/Slice<T>{s}` |
| Several slots | `Pair{s}` + `origin s.a == x` + `origin s.b == y` | `Pair{a: x, b: y}` |
| Some slots only | `Pair{s}` + `origin s.a == x` | `Pair{a: x}` |
| The same inside a Function Type or a Callable | `(Pair{s}) -> i32` + `origin s.a == x` | `(Pair{a: x, b: origin b}) -> i32`: a set there fixes every slot, while an unwritten slot is new for each call |
| Equal slots (input position) | `{p}` + `origin p.left == p.right` | `Pair{left: origin x, right: x}` |
| Two result slots with the same default | `-> Pair{r}` + `origin r.a == r.b` | Write the default of SPEC §15.4.3. With a borrowed receiver: `-> Pair{a: self, b: self}`. Otherwise the meet of the direct borrowed inputs: `-> Pair{a: x and y, b: x and y}` |
| `outlives` between slots | `{s}` + `origin s.a outlives s.b` | `Pair{a: origin x, b: origin y}` + `origin x outlives y` |
| Nested Types | `(Outer<T>{outer}).Inner<U>{inner}` | `Outer<T>{a}.Inner<U>{b}` |
| An inherited slot | `Outer.Inner during y` (`Inner` has no header), `Outer<i32>.Helpers{h}` + `h.source` | The braces move to the segment that declares the slot: `Outer{y}.Inner`, `Outer<i32>{y}.Helpers` |
| A Contract in an Origin-bearing Container | `Self is (Outer during q).K`, `T is (Outer{k}).K` | `Self is Outer{q}.K`, `T is Outer{origin k}.K` |
| Qualifier | `(Cursor during y).Item` | `Cursor{y}.Item` |
| A base reference | `Base during a` | `Base{a}` |

### 4.3. Type declarations

| Old | New |
| --- | --- |
| `struct View<T> {source}` | `struct View<T> {origin source}` |
| `struct Pair {a, b}` | `struct Pair {origin a, origin b}` |

### 4.4. Associated-Type families

| Use | Old | New |
| --- | --- | --- |
| Declaration | `associate LentItem(step) for uniq/Self during step` | `associate LentItem{origin step} for uniq{step}/Self` |
| Specification | `associate C.LentItem(step) is ref/i32 during step` | `associate C.LentItem{origin step} is ref{step}/i32` |
| Unused binder | `associate C.LentItem(step) is Item` | `associate C.LentItem{_} is Item` |
| Application | `Self.LentItem(step)` | `Self.LentItem{self}` |
| Intersection application | `LentItem((a and b))` | `LentItem{a and b}` |
| Several parameters | `associate Item(a, b)`, `S.Item(x, y)` | `associate Item{origin a, origin b}`, `S.Item{x, y}` |
| Adaptation target | `x@(Self.LentItem(a))` | `x@Self.LentItem{a}` |
| A slot on a target's Core | `d@objref/(Base during static)`, `q@raw/(Cursor during y)` | `d@objref/Base{static}`, `q@raw/Cursor{y}` (Q4) |

### 4.5. Introducing names

| Use | Old | New |
| --- | --- | --- |
| A signature Origin | `func head<T>(values: ref/Array<T> during source) -> ref/T during source` | `func head<T>(values: ref/Array<T>) -> ref{values}/T` (preferred), or `(values: ref{origin source}/Array<T>) -> ref{source}/T` |
| A caller-chosen Origin | `func empty<T>() -> Slice<T> during s` | `func empty<T>() -> Slice<T>{origin s}` |
| A misspelling | `-> ref/T during sorce` passes as a new Origin | `-> ref{sorce}/T` is an "unknown name" error |
| A Property's Type that uses its getter's name | `computed p: ref/i32 during a` with `get(self: ref/Self during a) -> ref/i32 during a` | `computed p: ref{self}/i32` with `get(self: ref/Self) -> ref{self}/i32` |
| A specialization or override header | `specialize func pick<i32>(a: ref/i32 during x, …)` | `specialize func pick<i32>(a: ref{x}/i32, …)`: `x` is inherited (Q1) |
| A name in a Constraint | `(Cursor{j}).Item` (set naming) | `Cursor{origin j}.Item` |
| A local | `let t: (Cursor{k}, i32) = …`, then `during k.at` | `let t: (Cursor{origin k}, i32) = …`, then `ref{k}/i32`. `origin` stands at the set's own occurrence, also where another occurrence of the name precedes it: `(Option<ref/i32 during r.at>, Cursor{r})` becomes `(Option<ref{r}/i32>, Cursor{origin r})` |

### 4.6. Binding sets (removed)

| Use | Old | New |
| --- | --- | --- |
| Tie a result to an input | `-> View<T>{r}` + `origin r.source == value.source` | `-> View<T>{value.source}` |
| Return the Type itself | `-> Self{r}` + `origin r.source == self.source` | `-> Self{self.source}` |
| Only name a result (no relation, and no input names its slot) | `-> View<T>{r}` | `-> View<T>` (elision as before) |
| A result slot that an input names (O-1260 (A)) | `func pair(p: ref/i32 during h.a, q: ref/i32 during h.b) -> Pair{h}` | `func pair(p: ref/i32, q: ref/i32) -> Pair{a: p, b: q}`; behind a Type, `func wrap(q: ref/i32, p: Option<ref{origin u}/i32>) -> One{u}` |
| Field | `let v: View<T>{inner}` + `origin inner.source == source` | `let v: View<T>{source}` |
| Constraint | `origin k.at == y` + `T.(Source).Item is (Cursor{k}).Item` | `T.(Source).Item is Cursor{y}.Item` |
| A Function Type's input | `(View<T>{c}) -> ()` + `origin c.source == x.source` | `(View<T>{x.source}) -> ()` |
| Expression qualifier | `(Outer<T>{outer}).Inner.init(x)` | `Outer<T>{a}.Inner.init(x)` |
| A set in an initializer expression | `let c = (Outer<T>{o}).Inner<U>.init(…)` | `let c: Outer<T>{origin o}.Inner<U> = Outer<T>.Inner<U>.init(…)` |
| A set in a Closure's header | `let f = func [n] (c: Cursor{k}, r: ref/i32 during k.at) -> ref/i32 during k.at => r` | A helper local declares the Origin: `let h: Option<Cursor{origin k}> = .None`, then `func [n] (c: Cursor{k}, r: ref{k}/i32) -> ref{k}/i32 => r`. Annotating `f` itself would make it a common Function Type, whose environment must be Owned (SPEC §7.7.4) |
| A set in the header of a Closure that is no local's initializer | `run(func [] (c: Cursor{k}, r: ref/i32 during k.at) -> i32 => 0)` | The same helper local before the statement |
| A set in any other expression, a part of an initializer included | `let t = match Option<D{y}>.Some(D.init(x))` | The value gets a local of its own, whose annotation declares the Origin: `let o: Option<D{origin y}> = .Some(D.init(x))`, then `match o@move`. A helper local with `.None` would not do: its Origin has no candidate, so a program that O-1263 (A) or O-1267 (A) refuses would pass |
| Set projection | `v.source` | Removed (projection from a value, `x.source`, stays) |

## 5. Examples in the new notation

### 5.1. Iteration Contracts

```kimi
public contract LendingIterator
    /// The complete item Type for an exclusive receiver borrow that lives during step.
    associate LentItem{origin step} for uniq{step}/Self

    /// Returns the next item, or None; a retained item may prevent another call.
    func next(self: uniq/Self) -> Option<Self.LentItem{self}>

public contract Iterator: LendingIterator
    /// The complete Type delivered by every successful next call.
    associate Item
    associate LendingIterator.LentItem{_} is Item

public contract Iterable
    associate IteratorType{origin source} is LendingIterator for ref{source}/Self
    func iterate(self: ref/Self) -> Self.IteratorType{self}

public contract UniqIterable
    associate IteratorType{origin source} is LendingIterator for uniq{source}/Self
    func iterateUniq(self: uniq/Self) -> Self.IteratorType{self}
```

### 5.2. An iterator that lends itself

```kimi
struct Counter
    Self is LendingIterator
    associate LendingIterator.LentItem{origin step} is ref{step}/i32
    var count: i32 = 0

    public func next(self: uniq/Self) -> Option<ref{self}/i32>
        if self.count == 3 => return .None
        self.count += 1
        return .Some(self.count@ref)
```

### 5.3. An adapter that forwards a borrow (`Iteration.kimi`)

```kimi
public func borrowing<I>(iterator: uniq/I) -> BorrowingIterator<I>{iterator}
    I is LendingIterator
    return BorrowingIterator<I>.init(iterator)

public struct BorrowingIterator<I> {origin source}
    I is LendingIterator
    Self is LendingIterator
    associate LendingIterator.LentItem{origin step} is I.(LendingIterator).LentItem{step}
    Self is UniqIterable
    associate UniqIterable.IteratorType{origin inner} is BorrowingIterator<Self>{inner}
    var iterator: uniq{source}/I

    internal init(iterator: uniq{source}/I) => self.iterator = iterator@move

    public func next(self: uniq/Self) -> Option<I.(LendingIterator).LentItem{self}>
        return self.iterator.next()
```

### 5.4. A struct that keeps and returns a borrow

```kimi
struct View<T> {origin source}
    let data: ref{source}/T
    public init(data: ref{source}/T) => self.data = data
    public func get(self: ref/Self) -> ref{self.source}/T => self.data

func identity<T>(value: View<T>) -> View<T>{value.source}
    return value@move
```

### 5.5. A parser that borrows its input

```kimi
public struct Token {origin text}
    public let bytes: ref{text}/string
    public init(bytes: ref{text}/string) => self.bytes = bytes

public contract Parser
    associate Output{origin input}
    func parse(self: ref/Self, text: ref/string) -> Self.Output{text}

public struct Lexer
    Self is Parser
    associate Parser.Output{origin input} is Token{input}
    public func parse(self: ref/Self, text: ref/string) -> Token{text}
        return Token.init(text)
```

### 5.6. Several slots

```kimi
public struct Join {origin left, origin right}
    public let first: ref{left}/i32
    public let second: ref{right}/i32
    public init(first: ref{left}/i32, second: ref{right}/i32)
        self.first = first
        self.second = second

func swap(p: Join) -> Join{left: p.right, right: p.left}
    return Join.init(p.second, p.first)

func firstOf(p: Join) -> ref{p.left}/i32 => p.first

func ordered(p: Join{left: origin a, right: origin b}) -> ref{b}/i32
    origin a outlives b
    return p.first

func same(p: Join{left: origin x, right: x}) -> ref{x}/i32 => p.second

func both(x: ref/i32, y: ref/i32) -> Join{left: x and y, right: x and y}   // Two result slots with the same default
    return Join.init(x, y)
```

### 5.7. Introducing names, and misspellings

```kimi
func empty<T>() -> Slice<T>{origin s}                    // The caller chooses s
func head<T>(values: ref/Array<T>) -> ref{values}/T      // Written with the value's name (preferred)
func headNamed<T>(values: ref{origin a}/Array<T>) -> ref{a}/T   // Written with a declaration
// func typo<T>(values: ref/Array<T>) -> ref{valeus}/T   // Error: unknown name valeus
// func twice(x: ref{origin a}/i32, y: ref{origin a}/i32)   // Error: a is declared twice
```

### 5.8. Constraints and `when`

```kimi
// Source, Cursor and Pair are those of §6.2's example. Marker and Shown are Contracts without members.
struct Holder<T, U, V, W> {origin h}
    T is Source
    U is Source
    T.(Source).Item is Cursor{h}.Item              // A reference
    U.(Source).Item is Cursor{origin j}.Item       // A new Origin of this declaration; no relation, so quantified
    Self is Marker when V is Cursor{origin m}.Item     // This m belongs to this conformance
    Self is Shown when W is Cursor{origin m}.Item      // Another conformance, so no duplicate
    public let w: ref{h}/i32
    // public let v: ref{j}/i32                    // Error: j is a hidden Origin
    public func item(self: ref/Self) -> ref{h}/i32 => self.w

func peek<T>(value: ref/T, y: ref/i32) -> i32
    T is Source
    T.(Source).Item is Pair{a: y}.Item             // b unwritten → quantified
    return 0

contract Lens
    associate Item
    Self.Item is Cursor{origin n}.Item             // n belongs to this clause alone

// Q3 (b): both declare one caller-chosen Origin k, wherever `origin` stands.
func g1<T>(t: ref/T, x: ref{origin k}/i32) -> ref{k}/i32
    T is Source
    T.(Source).Item is Cursor{k}.Item
    return x
func g2<T>(t: ref/T, x: ref{k}/i32) -> ref{k}/i32
    T is Source
    T.(Source).Item is Cursor{origin k}.Item
    return x
```

### 5.9. Nested Types

```kimi
public struct Outer<T> {origin outer}
    public struct Inner<U> {origin inner}
        public let a: ref{outer}/T
        public let b: ref{inner}/U
        public init(a: ref{outer}/T, b: ref{inner}/U)
            self.a = a
            self.b = b

    // Inside Outer, Inner's inherited slot outer comes from the environment; {u} is Inner's own inner.
    public func make<U>(self: ref/Self, t: ref{outer}/T, u: ref/U) -> Inner<U>{u}
        return Inner<U>.init(t, u)

func take<T, U>(v: Outer<T>{origin p}.Inner<U>{origin q}) -> ref{q}/U => v.b

func build(x: ref/i32, y: ref/i64) -> i32
    let w = Outer<i32>{x}.Inner<i64>.init(x, y)      // Expression qualifiers take references only
    return 0

struct Host {origin o}
    public let v: ref{o}/i32
    public init(v: ref{o}/i32) => self.v = v
    public contract K                                // A Contract inherits the enclosing slot
        func get(self: ref/Self) -> ref{o}/i32

struct Impl {origin q}
    Self is Host{q}.K                                // Braces on the segment that declares the slot
    public let w: ref{q}/i32
    public init(w: ref{q}/i32) => self.w = w
    public func get(self: ref/Self) -> ref{q}/i32 => self.w

func use<T>(t: ref/T, y: ref/i32) -> ref{y}/i32
    T is Host{y}.K
    return t.get()
```

### 5.10. Locals

```kimi
// View is that of §5.4.
func use(x: ref/i32) -> i32
    let t: (View<i32>{origin k}, i32) = makePair(x)  // Names a slot inside a Tuple
    var r: ref{k}/i32                                // A local without an initializer, fixed by a reference
    r = t.0.get()
    let s: ref{origin j}/i32                         // Declared here, inferred from the assignment (SPEC §15.4.4; the compiler: PLAN G2976)
    s = x
    let c: View<i32>{x} = View<i32>.init(x)          // References a visible Origin
    return 0
```

### 5.11. raw, object borrows, pair binders and Function Types

```kimi
struct Allocation
    let data: raw{own}/u8           // An owning raw layer: its pointee counts as stored content (SPEC §5.7, O-626)
    // let view: raw{data}/u8       // Error: a raw layer states no Origin (DECISIONS R7-M235)

// Holder<T> is a struct with a Field value: T (the example of SPEC §15.6.1).
func get(b: objref/Holder<ref{origin c}/i32>) -> ref{b}/i32 => b.value

func pick<s/T>(b: ref/Box<s{x}/T>, x: ref/i32) -> ref{b}/i32      // Written with value names
func pickNamed<s/T>(b: ref{origin c}/Box<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32

func narrow(q: ref/i32, r: ref/i32, make: () -> Option<ref{r}/ref{q}/i32>) -> ref{r}/i32
    origin q outlives r           // make's result Type requires q outlives r (an error without it)
    return q

func useView<T>(x: View<T>, callback: (View<T>{x.source}) -> ())
    callback(x@move)

func fixed(cb: (ref{origin a}/i32) -> i32, v: ref{a}/i32) -> i32 => cb(v)   // One Origin a of `fixed`: cb takes that a only
func perCall(cb: (ref/i32) -> i32, v: ref/i32) -> i32 => cb(v)              // cb takes any borrow at each call
```

### 5.12. Adaptation Targets

```kimi
// saved: Option<ref{a}/T>, value: ref/T, r: ref/u8, q: raw/u8, d: objref/D{static}, where D derives from Base{b}.
let kept = saved@ref{a}/T?       // After Optional expansion, an annotation of the Option's payload
let item = x@Self.LentItem{a}    // A family application is written on the Core; no grouping
let up = d@objref/Base{static}   // A slot of the View Target may be written (Q4, option (A))
// let w = value@ref{a}/T        // Error: an Origin on the outer borrow (grouping gives the same)
// let s = x@s{a}/T              // Error: an Origin on the outer layer (no division)
// let p = q@raw{r}/u8           // Error: a raw layer states no Origin (SPEC §13.5.1, DECISIONS R7-M235)
```

### 5.13. Library rewrites (excerpt)

Lines are at dev `cd6bcd1430`.

| File | Old | New |
| --- | --- | --- |
| `Storage.kimi:66` | `borrowStorageUniq<E>(value: uniq/(UniqSlice<E> during source) during a) -> UniqRemainder<E> during a` | `borrowStorageUniq<E>(value: uniq/UniqSlice<E>) -> UniqRemainder<E>{value}` |
| `Storage.kimi:379` | `splitAt<E, length N, P>(self: ref/[N of E] during source, index: P) -> (Slice<E> during source, Slice<E> during source)` | `splitAt<E, length N, P>(self: ref/[N of E], index: P) -> (Slice<E>{self}, Slice<E>{self})` |
| `Formatting.kimi:60–61` | `limit(self: owner/Self, maximum: isize) -> Self{r}` + `origin r.source == self.source` | `limit(self: owner/Self, maximum: isize) -> Self{self.source}` |
| `Array.kimi:8` | `associate Iterable.IteratorType(source) is ArrayIterator<T> during source` | `associate Iterable.IteratorType{origin source} is ArrayIterator<T>{source}` |
| `Formatting.kimi:229` | `self.destination@raw/(Text.FixedBuffer during target)` | `self.destination@raw/Text.FixedBuffer{target}` (Q4) |
| `Slice.kimi:4` | `associate Iterable.IteratorType(handle) is SliceIterator<T> during source` | `associate Iterable.IteratorType{_} is SliceIterator<T>{source}` |
| `Core.kimi:268` | `associate Iterable.IteratorType(source) is RangeIterator<S>` | `associate Iterable.IteratorType{_} is RangeIterator<S>` |

The inner slot of `Storage.kimi:66` is an aggregate slot inside an input, so elision makes it an independent universal Origin (SPEC §15.4.2), with the same meaning as the old `source`. In `Slice.kimi:4`, `source` is Slice's own header slot, which the right-hand side references; the specification's parameter is unused, hence `_`.

## 6. SPEC revision text

The text below is ready for a Coordinator document request: each **Old** quotation is followed by its **New** text. Quotations are verbatim at dev `cd6bcd1430`; a hint such as `15:398` is the chapter file and line at that commit. Text marked "(Q1)", "(Q3)" or "(Q4)" follows the owner's answer to that question (§15). In the sections that §6.16 lists, examples and explanations are rewritten mechanically by §4's mapping and §6.16's rules. §6.17 revises the remaining rule sentences that presuppose `during`, implicit introduction or binding sets.

### 6.1. §3.3.2 Nested Semantics and Origin annotations (the **Attaching `during`** paragraph and its table)

Old (03:203):

> **Attaching `during`** (grammar: `AnnotatedType`, [§F.5](appendices/F-syntax-summary.md#f5-types)). The annotation targets the first explicit Semantics of its AnnotatedType. Without one, it binds the only schema slot of a named Type written directly there ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-borrow-annotations-and-binding-sets)); otherwise it has no target, which is an error. It is never sought through grouping, aliases, arguments, elements or signatures, or by removing `owner`. `during` is accepted only on `ref`, `uniq`, `objref`, `objuniq` and a pair binder `s/T` (a conditional slot) ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-borrow-annotations-and-binding-sets)), and on `raw` only as the owning mark `during self` of a raw layer in the inline storage of a struct or enum ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)); a raw layer states no Origin, and the owning mark is no part of a value's Type. It is written after the `?` suffixes but applied before Optional wrapping: attachment is fixed syntactically, then Optional is expanded, then formation checks apply. An AnnotatedType has at most one annotation, and grouping cannot reannotate an inner layer. `during` adds no Type layer or value operation.

New:

> **Origin braces** (grammar: [§F.8](appendices/F-syntax-summary.md#f8-origins)). Braces bind to what immediately precedes them, fixed syntactically. After a Semantics word or a pair binder they give that layer's Origin, as in `ref{a}/T`; after a Type name they give the slots that its own header declares, as in `Slice<T>{s}`; after an associated Type's name they give its Origin parameters, as in `Self.LentItem{self}` ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces)). They are never sought through grouping, aliases, arguments, elements or signatures, or by removing `owner`; name resolution checks the target and never moves them. A layer takes braces only on `ref`, `uniq`, `objref`, `objuniq` and a pair binder `s/T` (a conditional slot, [§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)), and on `raw` only as the owning mark `raw{own}/T` of a raw layer in the inline storage of a struct or enum ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)); a raw layer states no Origin, and the owning mark is no part of a value's Type. A Type name takes braces only when its own header declares slots, and an associated Type's name only when it declares Origin parameters. Each layer and each name takes at most one brace list. `?` wraps the whole AnnotatedType, so the written order is the applied order. Braces add no Type layer or value operation.

Old table (03:205–211):

> | Spelling | Meaning |
> | --- | --- |
> | `ref/T? during a`, `(ref/T during a)?` | `Option<ref/T during a>` |
> | `ref/(uniq/T during b) during a` | Outer `a`, inner `b` |
> | `Slice<T> during a` | Binds Slice's single slot |
> | `raw/ref/T during a` | Error: the annotation targets the outer raw layer, which states no Origin ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)); for the inner layer write `raw/(ref/T during a)` |
> | `(ref/T)? during a`, `T during a` for a Type parameter `T`, `(ref/T during a) during b`, `ref/T during a?` | Error |

New table:

> | Spelling | Meaning |
> | --- | --- |
> | `ref{a}/T?` | `Option<ref{a}/T>` |
> | `ref{a}/uniq{b}/T` | Outer `a`, inner `b` |
> | `Slice<T>{a}` | Binds Slice's single slot |
> | `ref{a}/Slice<T>{s}` | Outer `a`; Slice's slot `s` |
> | `raw/ref{a}/T` | Inner `a`; the raw layer states no Origin ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)) |
> | `ref/T{a}` for a Type parameter `T`, `ref{a, b}/T`, `ref{}/T`, `owner{a}/T`, `raw{a}/T`, `ref{own}/T`, `uniq{static}/T`, `ref{a}{b}/T`, `Foo<T>{a}/U` | Error |

Old (03:213):

> In `ref/View<ref/U during c>{v} during a`, `a` is the outer borrow, `c` belongs to the Type argument and `v` names View's schema bindings. A function's trailing `during` belongs to its result: `(A) -> ref/B? during b` returns `Option<ref/B during b>`, and borrowing the function value needs `ref/((A) -> B) during a`.

New:

> In `ref{a}/View<ref{c}/U>{v}`, `a` is the outer borrow, `c` belongs to the Type argument and `v` is View's slot. A Function Type's result carries its own braces: `(A) -> ref{b}/B?` returns `Option<ref{b}/B>`, and borrowing the function value is `ref{a}/((A) -> B)`.

### 6.2. §15.3.1 (the whole section is replaced)

Old: the heading `15.3.1. Borrow annotations and binding sets` and its body (15:309–354): the paragraph beginning "`ref/T during o` sets the Origin of one borrow layer", the items **Binding sets**, **Single-slot binding** and **Projection**, and the two examples after them.

New:

> ### 15.3.1. Origin braces
>
> Braces after a Semantics word or pair binder set the Origin of that borrow layer ([§3.3.2](03-types-and-values.md#332-nested-semantics-and-origin-annotations)); after a Type name they supply the slots that its own header declares; after an associated Type's name they supply its Origin parameters ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)). An entry is an Origin expression, a declaration `origin Name`, or, for a multi-slot Type, `slot: entry`. In a body, the braces of a local's Type fix a slot for Origin relations ([§15.6](#156-borrow-checking) says which Loans the local has). A bare name in an entry is a **reference** to a visible Origin, and an unbound one is an error. `origin a` **declares** the Origin `a` where [§15.3.4](#1534-names-scope-and-quantification) permits it and uses it in that entry; inside braces `origin` always begins a declaration, and `own` is always the owning mark. Braces create no Loan, extend no lifetime and perform no acquisition or conversion.
>
> - **Layers.** A layer's braces hold exactly one entry, without `slot:`. On `raw` the only entry is `own`, the owning mark, only where [§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers) allows it; it references no Origin and is no part of a value's Type. `own` is no entry of any other layer or Type. On a pair binder the braces are a conditional slot, present only in the borrow cases of its admitted set ([§8.1.2](08-generics-constraints-and-contracts.md#812-pair-reconstruction-and-origin-annotations)); an Origin declared there exists in every case ([§15.4.3](#1543-result-defaults)).
> - **Single-slot Types.** A Type whose own header declares exactly one slot takes one entry without `slot:`: `Slice<T>{source}`.
> - **Multi-slot Types.** A Type whose own header declares several slots takes `slot: entry` entries, each slot at most once, in any order: `Join{left: a, right: b}`. An unwritten slot is completed as if the braces were omitted ([§15.4](#154-origin-completion-and-elision)): in the input of a nested signature it is a per-call Origin; in a Type of a Constraint, outside a Function Type, it is quantified like an Origin declared there that nothing else uses ([§15.3.4](#1534-names-scope-and-quantification)). Writing the same Origin for two slots makes them equal; in a result, a declared one is caller-chosen ([§15.4.1](#1541-explicit-result-relations)).
> - **Path segments.** Each segment of a path takes braces for the slots its own header declares, as in `Outer<T>{a}.Inner<U>{b}`; the count, the names and the completion of unwritten slots use those slots only. Inherited slots come from the enclosing environment or from the braces of the segment that declares them ([§9.7.2](09-names-signatures-and-access.md#972-origins-on-paths)). A Contract declares no slots, so its own name takes none, as in `Outer{a}.K` for a Contract `K` of `Outer`.
> - **Associated Types.** Braces after an associated Type's name supply its Origin parameters positionally ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)); after one without Origin parameters they are an error, since a specification never rebinds its Type's Origins ([§8.5.1](08-generics-constraints-and-contracts.md#851-declaration-and-specification)).
> - **Projection.** `value.source` selects a declared slot of the value's Type, peeling only consecutive safe-borrow layers, never Fields, Type arguments or raw pointers. An unknown slot is an error. A projection reads Type information only.
>
> The Type's schema must be known at definition. Braces on a Type without own slots or on an associated Type without Origin parameters, braces on `raw` other than the owning mark `{own}` where [§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers) allows it, `own` elsewhere, empty braces, several entries or `slot:` for a single-slot Type, a positional entry or an unknown slot name for a multi-slot Type, a repeated slot, and a declaration where [§15.3.4](#1534-names-scope-and-quantification) permits none are errors.
>
> ```kimi
> func identity<T>(value: View<T>) -> View<T>{value.source}
>     return value@move
>
> func tail<T>(values: Slice<T>{origin source}) -> Slice<T>{source}
>     return values[1..]
> ```
>
> ```kimi
> contract Source
>     associate Item
>
> struct Cursor {origin at}
>     Self is Source
>     associate Item is ref{at}/i32
>     public let item: ref{at}/i32
>     public init(item: ref{at}/i32) => self.item = item
>
> struct Pair {origin a, origin b}
>     Self is Source
>     associate Item is ref{a}/i32
>
> struct Window {origin w}
>     Self is Source
>     associate Item is Cursor{w}.Item
>
> func peek<T>(value: ref/T, y: ref/i32) -> i32
>     T is Source
>     T.(Source).Item is Cursor{y}.Item
>     // T.(Source).Item is Pair{y}.Item       // Error: Pair's slots are named, as in Pair{a: y}.
>     return 0
>
> func start(r: ref/i32) -> i32
>     let c: Cursor{r} = Cursor.init(r)
>     let d = Cursor{r}.init(r)                 // An expression path takes references only.
>     return 0
> ```

### 6.3. §15.3.2 Type schemas and storage (first paragraph, **Storage completion.**, example)

Old (15:358):

> A struct or enum declares its own Origin slots in a header after its generic parameters: one or more fresh simple names. Duplicates, empty braces and redeclared inherited names are errors. Without a header the Type has no own slots, which does not make it Owned. Groups and Contracts declare no slots.

New:

> A struct or enum declares its own Origin slots in a header after its generic parameters: one or more declarations `origin Name`, as in `struct Pair {origin left, origin right}`. Duplicates, empty braces, bare names and redeclared inherited names are errors. Without a header the Type has no own slots, which does not make it Owned. Groups and Contracts declare no slots. The header's order is not part of the Type's contract ([§15.3.7](#1537-contract-comparison)).

In **Storage completion.** (15:363), the sentence `A Field-local set is visible only in that Field and its clauses.` becomes `Fields and payloads declare no Origins; they reference the Type's public Origins.`

Old (15:360): `` - **Names in storage** (Fields, payloads, bases) resolve to a declared slot or a visible enclosing Origin ([§15.3.4](#1534-names-scope-and-quantification)); on a raw layer the only name is `self`, the owning mark ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)); an undeclared name is an error. Nested Types inherit enclosing slots lexically. ``

New: `` - **Names in storage** (Fields, payloads, bases) resolve to a declared slot or a visible enclosing Origin ([§15.3.4](#1534-names-scope-and-quantification)); on a raw layer the only entry is `own`, the owning mark ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)); an undeclared name is an error. Nested Types inherit enclosing slots lexically. ``

The sentence before it, "… is completed from the Type's public Origins, `static`, complete Type arguments, annotations and relations;", reads "… complete Type arguments, Origin braces and relations;".

New example (replacing 15:365–373):

> ```kimi
> struct Renamed<T> {origin buffer}
>     let data: ref{buffer}/T
>     let other: ref{souce}/T             // Error: souce is not declared.
>
> func forward<T>(value: Renamed<T>) -> Renamed<T>{value.source}   // Error: Renamed has no slot source.
>     return value@move
> ```

### 6.4. §15.3.4 Names, scope and quantification

Old (15:411, first paragraph):

> In a named callable signature, an unbound simple name in a borrow annotation introduces a universally quantified Origin, also when it appears only in the result. Relations, Constraints and local annotations only reference Origin names. An `origin` clause is a premise in every Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)), also where an Origin that it names belongs to a pair layer that is no borrow in the case, and a use proves it there. Specializations and inherited stored accessors keep the original contract.

New:

> A bare name in Origin braces or in a relation only references an Origin. A declaration `origin a` in Origin braces introduces `a` ([§15.3.1](#1531-origin-braces)); each name is declared once in its scope, and within that scope references may precede the declaration. In a named callable signature, that is a function's, constructor's, explicit accessor's, function requirement's or Property requirement's, a declared Origin is universally quantified, also when it appears only in the result, as in `func empty<T>() -> Slice<T>{origin s}`. Relations only reference names; a Constraint and a local's annotation may declare them too. No Origin is named `origin` or `own`, and a value so named is no Origin. An `origin` clause is a premise in every Semantics case ([§8.15.2](08-generics-constraints-and-contracts.md#8152-semantics-cases)), also where an Origin that it names belongs to a pair layer that is no borrow in the case, and a use proves it there. Specializations and inherited stored accessors keep the original contract; a specialization or override header references the inherited names and declares none ([§8.13.2](08-generics-constraints-and-contracts.md#8132-inherited-contract)).

(The last clause is Q1's option (b).)

Old table (15:413–423):

> | Name owner | Visible in |
> | --- | --- |
> | Callable signature Origin or set, or a set named in a Constraint or in a signature's or Constraint's Function Type or Callable | Its declaration's scope (the bullet below), in any order |
> | Type slot | Type declaration and inherited members |
> | Field, Case or associated-specification set | That declaration and its clauses |
> | Base occurrence set | The Constraint region of the fragment that writes the base clause ([§6.1.2](06-declarations-and-containers.md#612-container-fragments)) |
> | Associated-Type Origin parameter | Its right-hand side, formation Type and clauses ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)) |
> | Local set | Its Type, clauses and the following scope |
> | Set named in another expression of a body | That expression's statement |
> | Container alias set | Its clauses and the document's alias scope |

New table:

> | Declared in | Visible in |
> | --- | --- |
> | A named callable signature, also inside its Function Types and Callables, or a Constraint | Its declaration's scope (the bullet below), in any order |
> | A struct or enum header (a Type slot) | Type declaration and inherited members |
> | An associated-Type declaration or specification (an Origin parameter) | Its right-hand side, formation Type and clauses ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)) |
> | An associated-Type declaration's or specification's right-hand side or formation Type | That declaration and its clauses |
> | A local's annotation, also inside its Function Types and Callables | Its Type, clauses and the following scope |
>
> Fields, a Property's Type, payloads, base clauses, parent lists, Container aliases, expressions and anonymous functions declare no Origins; they reference visible ones. An Origin that an associated Type's right-hand side or formation Type declares and that no relation of that declaration equates with another quantifies, in a Contract's declaration, every choice that its relations allow; in a conforming Type's specification it is a hidden Origin, an error.

The row "Set named in another expression of a body" has no successor: an Origin inferred in an expression is named by a local's annotation (§13 reading 13).

Old (the starts of three items, 15:424–426):

> - Lookup searches scopes inside out and stops at the first scope with an Origin-context candidate; a same-scope conflict among value, Origin and set roles is an error, …
> - A new Origin or set name cannot hide a visible Origin, set, parameter or local; duplicates are errors, but mutually invisible names may repeat (Field-local sets, the sets of two `when` lists). Resolution does not depend on declaration order.
> - A set named in a Constraint belongs to the declaration whose Constraint it is ([§8.2.1](08-generics-constraints-and-contracts.md#821-constraint-clauses)):

New:

> - Lookup searches scopes inside out and stops at the first scope with an Origin-context candidate; a same-scope conflict between value and Origin roles is an error, … (rest unchanged)
> - A declared Origin cannot hide a visible Origin, parameter or local; duplicates are errors, but mutually invisible names may repeat (the declarations of two `when` lists). Resolution does not depend on declaration order.
> - An Origin declared in a Constraint belongs to the declaration whose Constraint it is ([§8.2.1](08-generics-constraints-and-contracts.md#821-constraint-clauses)):

The first sub-item (15:427) becomes, for Q3's option (b):

> - a function's, constructor's or function requirement's, as its signature's Origins: its signature, clauses and body. Where its own input or result names it, it is an Origin of the signature, as if declared there;

In the other three sub-items, "set" reads "declared Origin". The second half of the struct sub-item becomes:

> In storage, such as a Field Type, such an Origin is valid only where a relation makes it a public Origin, as `origin s == h` does for an `s` declared in the Type's Constraint region; an unrelated one is a hidden Origin, which storage completion rejects ([§15.3.2](#1532-type-schemas-and-storage)).

Old (15:450; DECISIONS R7-M710): `An Origin of a set that no relation of that declaration equates with another quantifies every choice that its relations allow.`

New (Q3): ``Any other Origin declared in a Constraint that no relation of that declaration equates with another quantifies every choice that its relations allow, also where a member's signature names one that its Type's Constraint or a `when` list declares.`` "Other" excludes the Origins that the first sub-item makes the signature's: those that a function's own Constraint declares and its own input or result names.

New example (replacing 15:435–461):

> ```kimi
> // Source and Cursor as in §15.3.1; Marker and Shown are Contracts without members.
> func check<T, U>(value: ref/T, other: ref/U, y: ref/i32) -> i32
>     origin k == y
>     T is Source
>     U is Source
>     T.(Source).Item is Cursor{origin k}.Item
>     // U.(Source).Item is Cursor{origin k}.Item   // Error: a second declaration of k.
>     let z: ref{k}/i32 = y                         // The body sees k.
>     return 0
>
> struct Holder<T, U, V, W> {origin h}
>     T is Source
>     U is Source
>     T.(Source).Item is Cursor{h}.Item
>     U.(Source).Item is Cursor{origin j}.Item      // No relation relates j.
>     Self is Marker when V is Cursor{origin m}.Item    // This m belongs to this conformance,
>     Self is Shown when W is Cursor{origin m}.Item     // so this one is no duplicate.
>     public let w: ref{h}/i32
>     // public let v: ref{j}/i32                   // Error: j is a hidden Origin.
>     public func item(self: ref/Self) -> ref{h}/i32 => self.w
>
> contract Lens
>     associate Item
>     Self.Item is Cursor{origin n}.Item            // n belongs to this clause alone.
>     // func read(self: ref/Self) -> ref{n}/i32     // Error: n is not visible here.
> ```

Old (15:464, **Nested signatures**, up to "Results have their own elision"):

> **Nested signatures.** Function Types, Callable and anonymous functions introduce no named Origins, and a set named in one belongs, with its slots, to the enclosing declaration or, in an expression of a body, as [§15.4.4](#1544-locals-and-independent-type-expressions) says. Each other Origin that an input omits ([§15.4.2](#1542-position-rules)) is a per-call Origin of the signature, unless an expected call signature supplies it ([§7.7.1](07-functions-and-callable-values.md#771-syntax-and-inference)); an Origin written in an input, also as a projection's Origin argument, is fixed and names no per-call Origin of that signature.

New (the rest of the paragraph unchanged):

> **Nested signatures.** Function Types, Callable and anonymous functions introduce no names for their per-call Origins; an anonymous function's result may name one through a parameter ([§15.8.2](#1582-closure-dependencies)). An Origin declared with `origin` inside a Function Type or Callable belongs to the enclosing declaration (a named signature, a Constraint or a local's annotation) and is fixed for every call; an anonymous function declares none. Each Origin that an input omits ([§15.4.2](#1542-position-rules)), a slot that written braces leave unwritten included, is a per-call Origin of the signature, unless an expected call signature supplies it ([§7.7.1](07-functions-and-callable-values.md#771-syntax-and-inference)); an Origin written in an input, also as a projection's Origin argument, is fixed and names no per-call Origin of that signature.

The example at 15:466 (`run`, `clearBoth`) changes by §4 only: `names: uniq/Array<ref{origin a}/string>`, `tags: uniq/Array<ref{origin b}/string>`.

New example (replacing 15:479):

> ```kimi
> func useView<T>(x: View<T>, callback: (View<T>{x.source}) -> ())
>     callback(x@move)
>
> func narrow(q: ref/i32, r: ref/i32, make: () -> Option<ref{r}/ref{q}/i32>) -> ref{r}/i32
>     origin q outlives r           // Required: make's result needs q outlives r (Error without it).
>     return q                      // Valid by the clause, never by make's Type.
>
> func use(source: uniq/i32, bound: ref/i32) -> i32
>     origin source outlives bound
>     func pass(value: uniq{bound}/i32) -> uniq{bound}/i32 => value
>     let child = pass(source)      // bound is a fixed Origin of pass, and an Origin of use's signature.
>     child@follow = 42
>     return child@follow           // `return source@follow` is valid too: child has an Origin of its own, which bound only bounds, and is not used again (§15.6).
> ```

New example (replacing 15:496):

> ```kimi
> struct U {origin a}
>     public let x: ref{a}/i32
>     public init(x: ref{a}/i32) => self.x = x
>
> func nested(p: ref/i32) -> i32
>     let c1 = func [] (x: ref/i32, y: U{x}) -> i32 => 0                    // Error: U's braces name x's per-call Origin.
>     let c2 = func [] (x: ref/i32, y: ref{static}/ref{x}/i32) -> i32 => 0  // Error: a nested layer names x's per-call Origin.
>     let c3 = func [] (x: ref/i32, y: ref{x}/i32) -> i32 => 0              // Error: y names x's per-call Origin.
>     let c4 = func [] (x: ref/i32, y: ref{static}/ref/i32) -> i32 => 0     // Valid: the nested layer's Origin is omitted.
>     return 0
> ```

### 6.5. §8.5.4 Origin parameters, and one sentence each of §8.5.3 and §8.5.5

Old (08:469, first paragraph):

> An associated Type may declare **Origin parameters**, simple Names in parentheses. Their scope is the declaration's right-hand side, formation Type and attached clauses, not sibling requirements; a same-spelled Origin in a method signature is a different binder that applies the family, as in `Self.LentItem(step)`. Names follow [§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification).

New:

> An associated Type may declare **Origin parameters** in braces, as in `associate LentItem{origin step}`. Their scope is the declaration's right-hand side, formation Type and attached clauses, not sibling requirements; a method signature applies the family to its own Origins, as in `Self.LentItem{self}`. Names follow [§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification).

Old (08:471, **Application.**):

> **Application.** In Type context, `LentItem(a)` substitutes Origin atoms positionally and denotes an ordinary complete Type; an intersection is parenthesized, as in `LentItem((a and b))`. Counts must match. A specification in a conforming Type repeats the parameter count; its parameter names correspond to the requirement's parameters by position, and renaming them does not change the Contract. An unapplied family, `_` and omitted arguments are errors, and an unapplied family is neither a Type argument nor aliasable. Only a parenthesized list directly after a named Type in Type context is an application, and it is an error unless that Type is an associated Type with Origin parameters; braces name a binding set ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-borrow-annotations-and-binding-sets)). The applied Type gets the ordinary variance, shortening and Reborrow checks.

New:

> **Application.** In Type context, `LentItem{a}` substitutes Origin entries positionally and denotes an ordinary complete Type; an intersection needs no grouping, as in `LentItem{a and b}`. Counts must match. A declaration's braces hold only `origin` declarations. A specification, in a conforming Type or a refining Contract, repeats the parameter count with `origin` declarations, and writes `_` for each parameter that its right-hand side and clauses do not use, as `Iterator` does with `associate LendingIterator.LentItem{_} is Item`; a declared parameter that they do not use is an error. Its parameter names correspond to the requirement's parameters by position, and renaming them does not change the Contract. An unapplied family, `_` in an application and omitted arguments are errors, and an unapplied family is neither a Type argument nor aliasable. Braces after an associated Type without Origin parameters are an error ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces)). The applied Type gets the ordinary variance, shortening and Reborrow checks.

In **Formation conditions.** (08:473), the sentence "Clauses such as `origin source outlives a` are processed in the order of [§15.3.3](…): equalities bind unbound Origins of the right-hand side, and the rest form the domain." becomes the text below, and its examples become `associate View{origin a} is ref{a}/E` and `associate IteratorType{origin source} is LendingIterator for ref{source}/Self`.

> Clauses such as `origin source outlives a` are processed in the order of [§15.3.3](15-ownership-and-lifetime-analysis.md#1533-declaration-attached-relations): equalities bind the Origins that the right-hand side or formation Type declares with `origin`, and the rest form the domain.

New example (replacing 08:477–482):

> ```kimi
> contract Lender<E>
>     associate View{origin a} is ref{a}/E
>     associate LentItem{origin step} for uniq{step}/Self
>     func lend(self: uniq/Self) -> Self.LentItem{self}
>     // func bad(self: ref/Self) -> Self.LentItem   // Error: the family is unapplied.
> ```

Old (§8.5.3, 08:457):

> It may refine an inherited family with `associate Parent.LentItem(a) is E`, which holds for every `a` in the parent's domain, as `Iterator` does with `associate LendingIterator.LentItem(step) is Item` ([§22.2.1](22-core-execution-and-foreign-functions.md#2221-iterator-contracts)).

New:

> It may refine an inherited family with `associate Parent.LentItem{origin a} is E`, which holds for every `a` in the parent's domain; when `E` does not use the parameter it is written `_`, as `Iterator` does with `associate LendingIterator.LentItem{_} is Item` ([§22.2.1](22-core-execution-and-foreign-functions.md#2221-iterator-contracts)).

In §8.5.5 (08:489), "Iterator's `LentItem(step) is Item` exposes `Item`" becomes "Iterator's `LentItem{_} is Item` exposes `Item`". §8.2.3 **Projections** (08:127) uses the same spellings: `X.(C).A(o)` becomes `X.(C).A{o}`, `I.LentItem(a)` and `I.LentItem(b)` become `I.LentItem{a}` and `I.LentItem{b}`, and "Iterator's `LentItem(step) is Item`" becomes "Iterator's `LentItem{_} is Item`". The same spelling holds for `P.(C).A(o…)` and "every Origin argument `o…`" at 15:231: `P.(C).A{o…}`.

### 6.6. §9.7.2 Origins on paths

Old (09:340 and 09:342):

> A nested declaration's Origin schema holds its own and inherited slots, not those of its Type arguments, Fields or bases. A suffix names the complete binding set of that occurrence, completed under [§15.3](15-ownership-and-lifetime-analysis.md#153-origin-schemas-names-and-relations). Contract references, alias targets and Container qualifiers need a complete Origin contract; relations not supplied by inference or inherited bindings are attached to the enclosing declaration. There is no expression-level constraint block and no implicit `static`.
>
> `(Outer<T>{outer}).Inner<U>{inner}` binds the Origins of an intermediate qualifier without creating values; intermediate obligations are kept. Binding-set labels are lexically scoped and are not Type arguments.

New:

> A nested declaration's Origin schema holds its own and inherited slots, not those of its Type arguments, Fields or bases. Each path segment's braces supply the slots that segment's own header declares ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces)); inherited slots come from the enclosing environment, as outer Type arguments do ([§9.7.1](#971-bound-container-paths)), or from the braces of the segment that declares them. Contract references, alias targets and qualifiers need a complete Origin contract; relations not supplied by inference or inherited bindings are attached to the enclosing declaration. There is no expression-level constraint block and no implicit `static`.
>
> `Outer<T>{a}.Inner<U>{b}` fixes the Origins of an intermediate qualifier without creating values; intermediate obligations are kept. In an expression, path braces take references only.

### 6.7. §15.4 opening, §15.4.1 Explicit result relations and §15.4.2 Position rules

Old (§15.4.1, 15:744–748):

> For an ordinary callable's aggregate result slots:
>
> 1. Keep established complete or inherited bindings and positions fixed by an annotation or by equality with an existing Origin expression.
> 2. Universally quantify the unbound result slots that remain in nontrivial `outlives` relations after the explicit `origin` clauses are normalized, subject to those relations.
> 3. Apply result elision ([§15.4.3](#1543-result-defaults)) to the remaining slots. Equalities that connect only unresolved result slots form one class, and every position in a class must receive the same default. If the defaults differ, or a position has no default, the declaration is an error and needs an explicit result relation.

New:

> For an ordinary callable's aggregate result slots:
>
> 1. Keep established complete or inherited bindings and positions fixed by a reference in braces or by equality with an existing Origin expression.
> 2. An Origin declared in the result with `origin` is universally quantified, subject to the explicit `origin` clauses.
> 3. Apply result elision ([§15.4.3](#1543-result-defaults)) to each remaining unwritten slot independently. If a slot has no default, the declaration is an error and needs an explicit Origin. Slots that should share a default write it, as in `Join{left: self, right: self}`.

(The paragraph "Well-formedness alone never makes an omitted slot universal. …" is unchanged.)

Old (§15.4 opening, 15:740): `Naming a binding set does not suppress omission, except in a nested signature ([§15.3.4](#1534-names-scope-and-quantification)), and a named function's contract is never inferred from its body.`

New: `A slot that braces leave unwritten is omitted, like one of a Type written without braces, and a named function's contract is never inferred from its body.` (The old exception for a nested signature goes with the sets: an unwritten slot there is a per-call Origin, §13 reading 16.)

Old (§15.4.2, 15:754):

> After aliases, grouping and redundant owner prefixes are normalized, an omitted Origin of a safe-borrow layer or aggregate slot is completed by its position; a raw layer states no Origin, so none is completed for it ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)).

New:

> After aliases, grouping and redundant owner prefixes are normalized, an omitted Origin of a safe-borrow layer or aggregate slot, including a slot that a multi-slot Type's braces leave unwritten, is completed by its position; a raw layer states no Origin, so none is completed for it ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)).

Add after the table:

> In a Type in a Constraint, outside a Function Type, a slot that written braces leave unwritten is quantified like an Origin declared there that nothing else uses ([§15.3.4](#1534-names-scope-and-quantification)); a Type written there without braces still needs complete explicit information.

### 6.8. §15.3.7 Contract comparison (the **Equality** item)

Old (15:709): `Origin or set spelling alone distinguishes neither overloads nor specializations. Slot names are API.`

New: `Origin spelling alone distinguishes neither overloads nor specializations. Slot names are API; a header's slot order is not. An associated Type's Origin parameter order is API.`

### 6.9. §5 Raw pointers: the owning mark (SPEC §5.1, §5.7)

DECISIONS R7-M235 (2026-12-04) removed raw-pointer Origins: §5.7 is now "Owning raw layers", and the only `during` left on a raw layer is the owning mark `during self`. The owner fixed its brace spelling as `raw{own}/T` (O-626, 2026-12-03, verbatim 「所有層の記法は、raw{own}/T です。」; INTEGRATED, the 2026-12-03 entry), so `own` is a keyword inside braces, no Origin is named `own`, and `ref{own}/T` is an error. r1's §6.9 (`raw{o}/T`, `raw{self}/T`, fits and claims) is withdrawn.

Old (05:46, last sentence):

> A raw layer states no Origin; one in the inline storage of a struct or enum may be declared owning, `raw/T during self` ([§5.7](#57-owning-raw-layers)).

New:

> A raw layer states no Origin; one in the inline storage of a struct or enum may be declared owning, `raw{own}/T` ([§5.7](#57-owning-raw-layers)).

Old (05:322, the first three sentences and the parenthetical example):

> A raw layer states no Origin. A raw layer in the inline storage of a struct or enum (a Field, a Tuple or fixed-array element there, a Case payload) may be declared owning with the **owning mark** `during self`. The pointee of such an **owning raw layer**, `raw/T during self`, of any Type, counts as stored content of the holding value … `during` on a raw layer anywhere else, or naming anything but `self`, is an error. … (for a local `a` with the Field `data: raw/u8 during self`, `a.data@raw` is a `raw/raw/u8`) …

New (the rest of the paragraph unchanged):

> A raw layer states no Origin. A raw layer in the inline storage of a struct or enum (a Field, a Tuple or fixed-array element there, a Case payload) may be declared owning with the **owning mark** `{own}`. The pointee of such an **owning raw layer**, `raw{own}/T`, of any Type, counts as stored content of the holding value … Braces on a raw layer anywhere else, or holding anything but `own`, are an error. … (for a local `a` with the Field `data: raw{own}/u8`, `a.data@raw` is a `raw/raw/u8`) …

In 05:324 and 05:325, `pair: (raw/u8 during self, i32)` becomes `pair: (raw{own}/u8, i32)`. In the code, 05:260 `internal let data: raw/T during self` becomes `internal let data: raw{own}/T`, 05:330 `let data: raw/u8 during self` becomes `let data: raw{own}/u8`, and 05:350 `internal var pair: (raw/u8 during self, i32)` becomes `internal var pair: (raw{own}/u8, i32)`. The chapter's other five `during` (safe borrows) and its header at 05:291 are rewritten by §6.16:

| Line | New |
| --- | --- |
| 05:157 | `func put(slot: uniq/ref{value}/i32, value: ref/i32) => slot@follow = value` |
| 05:243 | `public unsafe func slice<T>(storage: raw/T, length: isize) -> Slice<T>{origin s}` |
| 05:291 | `public struct BufferView<T> {origin source}` |
| 05:292 | `let loan: Loan<ref{source}/Buffer<T>>` |
| 05:296 | `internal init(buffer: ref{source}/Buffer<T>)` |
| 05:301 | `public func get(self: ref/Self, index: isize) -> ref{self.source}/T` |

### 6.10. §8.1.2 Pair reconstruction and Origin annotations (the **Annotation.** item)

Old (08:47, opening): `` `s/T during b` or `s/U during b` binds that occurrence's outer-Origin slot, … so `Collection<s/Option<T> during a>` is written the same whatever `s` admits. For `W = ref/i32 during a`, `s/T during b` forms `ref/i32 during b` … ``

New: `` `s{b}/T` or `s{b}/U` binds that occurrence's outer-Origin slot, … so `Collection<s{a}/Option<T>>` is written the same whatever `s` admits. For `W = ref{a}/i32`, `s{b}/T` forms `ref{b}/i32` … `` (the elided parts unchanged)

In §8.2.3's structure table, 08:112 "Origins (`during`, binding sets)" becomes "Origins (braces)", 08:115 `k/V during o` becomes `k{o}/V`, and 08:116 `s/V during o` becomes `s{o}/V`. 08:26 "in `ref/(View<i32>{v}) during b`, `v.source` belongs to the inner Type" becomes "in `ref{b}/View<i32>{v}`, `v` belongs to the inner Type". An `origin` declaration on a pair layer exists in every Semantics case, as 15:790 says of a written one.

### 6.11. §13.5.1 Forms and adaptation targets (Q4)

Old (13:236):

> An **adaptation target** gives Semantics and a Core, a complete inner Type for a borrow or pointer layer, or an object View Target. Origins written on its outer Semantics chain are an error, even through grouping; they are inferred (a raw layer states none). Container path syntax ([§9.7.1](09-names-signatures-and-access.md#971-bound-container-paths)) relaxes none of this, and a bound Container qualifier never heads the written path of the Core or View Target that the target reaches through grouping and Semantics layers, including the inner Type of a borrow or pointer layer. Every Type nested inside that Core or View Target, such as an Option payload (including one written with `?`), a Type argument, a Tuple or fixed-array element, or a Function Type's parameter or result, stands in an ordinary Type position: it keeps its annotations and may use a bound Container qualifier.

New (Q4, option (A)):

> An **adaptation target** gives Semantics and a Core, a complete inner Type for a borrow or pointer layer, or an object View Target. Braces that give a layer's Origin on its outer Semantics chain are an error, even through grouping; those Origins are inferred (a raw layer states none). The chain is judged after Optional expansion, so braces inside an Option payload, as in `saved@ref{a}/T?`, are kept. Everything else in the target, its Core or View Target and every Type nested in it included, is written as in an ordinary Type position: a name may carry its Origin braces, by reference, as in `d@objref/Base{static}`, an unwritten slot outside a nested signature is inferred ([§15.4.2](15-ownership-and-lifetime-analysis.md#1542-position-rules)), and an associated Type's Origin parameters are always written, as in `x@Self.LentItem{a}`.

The old sentence that a bound Container qualifier never heads the path goes with the grouping that caused it: `i@ref/(Outer.Inner during x)`, accepted today, becomes `i@ref/Outer{x}.Inner`, and `Name{…}/` still reads as Semantics.

Under option (B) the New text is r2's: slots on the written path of the Core or View Target are an error too, and only an associated Type's Origin parameters may be written there.

Old (13:240):

> Semantics shorthand takes neither `?` nor `during`;

New:

> Semantics shorthand takes neither `?` nor Origin braces;

New example (replacing 13:242–249):

> ```kimi
> let n = tasks@uniq.length            // Closed target: postfix continues.
> let x = (point@Point).x              // Open target: group before selection.
> let kept = saved@ref{a}/T?           // saved: Option<ref{a}/T>; the payload annotation is kept.
> let item = y@Self.LentItem{a}        // A family's Origin parameters are written on the Core.
> let up = d@objref/Base{static}       // So may be a slot of the View Target.
> // let e = items@Array<i32>[0]       // Error: group the adaptation first.
> // let w = value@ref{a}/T            // Error: Origin written on the outer borrow, grouped or not.
> // let p = q@raw{r}/u8               // Error: a raw layer states no Origin.
> ```

### 6.12. §22.2 Iterator Contracts and adapters

Old: the code block of §22.2.1 (22:74–93: LendingIterator, Iterator, Iterable, UniqIterable, IntoIterable). New:

> ```kimi
> contract LendingIterator
>     associate LentItem{origin step} for uniq{step}/Self
>     func next(self: uniq/Self) -> Option<Self.LentItem{self}>
>
> contract Iterator: LendingIterator
>     associate Item
>     associate LendingIterator.LentItem{_} is Item
>
> contract Iterable
>     associate IteratorType{origin source} is LendingIterator for ref{source}/Self
>     func iterate(self: ref/Self) -> Self.IteratorType{self}
>
> contract UniqIterable
>     associate IteratorType{origin source} is LendingIterator for uniq{source}/Self
>     func iterateUniq(self: uniq/Self) -> Self.IteratorType{self}
>
> contract IntoIterable
>     associate IteratorType is LendingIterator
>     func intoIterator(self: Self) -> Self.IteratorType
> ```

Old (22:96):

> Every enumeration calls `LendingIterator.next`, which returns the next item as a value; each call binds `step` to that call's receiver borrow.

New:

> Every enumeration calls `LendingIterator.next`, which returns the next item as a value; each call applies `LentItem` to that call's receiver borrow.

Old (22:99):

> … an item such as `ref/E during step` conflicts with the next `next` while retained. An item without `step` follows …

New:

> … an item such as `ref{step}/E` conflicts with the next `next` while retained. An item that uses no Origin parameter follows …

22:101 "its item is the `LentItem(step)` of the selected `IteratorType`" becomes "its item is the `LentItem` of the selected `IteratorType`, applied to the entry's borrow"; 22:122 "forwards its `LentItem(step)` and dependencies" becomes "forwards its `LentItem` and dependencies". The other `LentItem(step)` and `step` explanations of §22.2.2 follow the same rule.

### 6.13. §2.5 Names (one row added to the table of `_` positions, 02:121–127)

> | `{_}` in an associated-Type specification | An unnamed Origin parameter ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)) |

### 6.14. Appendix F

**F.3 (keyword table)**

Old (F:145): ``| `during` `outlives` `static` | `during` after the body and `?` suffixes of an AnnotatedType and after the ContainerPath of a BoundContainerQualifier or InheritanceReference; `outlives` inside an OriginRelation; `static` as an OriginAtom. |``

New: ``| `outlives` `static` | `outlives` inside an OriginRelation; `static` as an OriginAtom. |``

The `origin` row (F:146) ends "There the item is always an OriginRelation, including `origin (...) == ...`."; append the sentence ``It also begins an OriginDeclaration inside an OriginHeader, OriginBraces or SpecificationParameterList ([§F.8](#f8-origins)).`` Add a row:

> | `own` | The only entry of OriginBraces on a raw layer, the owning mark ([§5.7](../05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)). Inside any other OriginBraces it is an error; elsewhere it is a Name. |

**F.5 (Types)**: the productions shown replace their namesakes; productions not shown are unchanged.

```ebnf
Type               := FunctionType | AnnotatedType
AnnotatedType      := SemanticsType "?"*
FunctionType       := FunctionParameters "->" Type
SemanticsType      := Semantics OriginBraces? "/" SemanticsType | TypeAtom
NamedType          := ContainerPath
ContainerPath      := "::"? TypeSegment PathSuffix*
                    | PathQualifier PathSuffix+
PathQualifier      := UnitType | TupleType | FixedArrayType | "(" FunctionType ")"
PathSuffix         := "." TypeSegment | "." "(" ContractReference ")" "." Name OriginBraces?
TypeSegment        := TypeName TypeArguments? OriginBraces?
PlainContainerPath := "::"? PlainSegment ("." PlainSegment)*      // only a Case Pattern's qualifier (F.10)
PlainSegment       := TypeName TypeArguments?
```

Removed: `NamedReference`, `BoundContainerQualifier`.

Notes:

- Add: `A TypeSegment that is a bare Name, without TypeArguments, followed by OriginBraces and then "/" is a Semantics prefix (a pair binder with an Origin); the decision takes one token after "}". After a segment with TypeArguments, "{…}/" is an error.`
- Remove the BoundContainerQualifier note ("A BoundContainerQualifier heads a path on the Type side …").
- The PathQualifier note becomes: `A PathQualifier is a Core without a path as the base of an associated-Type projection (§8.5.2), as in (i32, u8).(C).Item and [4 of u8].Element; a Function Type base is grouped, as in ((i32) -> i32).(C).Item. No other grouped Type is a PathQualifier, so (S).Item, (S?).(C).Item and (ref/S).(C).Item are invalid. It is a Type-side form: the ContainerPath of a PlainNamedType and of a NamedCoreType has no other PathQualifier as its head, and an adaptation target groups such a projection, as in x@((i32, u8).(C).Item) (§F.9.4).` (the old text without "other than a BoundContainerQualifier" and "and of an expression's BoundContainerQualifier")
- Old (F:319): `Where a borrow annotation attaches is defined in [§3.3.2](…).` New: `Where Origin braces attach is defined in [§3.3.2](../03-types-and-values.md#332-nested-semantics-and-origin-annotations).` (rest of the item unchanged)
- Old: `OriginApplication, OriginBindingSet and BorrowOrigin are defined in §F.8.` New: `OriginHeader, OriginBraces and OriginDeclaration are defined in §F.8.`
- The note's example `struct Derived {b}` (F:320) goes with the binding-set note it illustrates.
- The example `func first<T>(values: ref/Array<T>) -> ref/T during values` becomes `func first<T>(values: ref/Array<T>) -> ref{values}/T`.

**F.6 (Declarations and Contracts)**

```ebnf
InheritanceReference := ContainerPath
ContainerReference   := ContainerPath           // ContractReference := ContainerReference is unchanged
AliasDeclaration     := "alias" (Name "=>")? ContainerReference
AssociatedTypeDeclaration := "associate" Name OriginHeader? ("is" IsRequirement)?
                             FormationType? IndentedList<OriginRelation>?
AssociatedTypeSpecification := "associate" AssociatedTypeName SpecificationParameterList?
                               "is" IsRequirement OriginClauses?
SpecificationParameterList := "{" TrailingList<OriginDeclaration | "_"> "}"
AssociatedTypeReference := TypeQualifier "." Name OriginBraces?
                         | TypeQualifier "." "(" ContractReference ")" "." Name OriginBraces?
                         // its comment on a ConstraintSubject (F:414–415) stays
```

- `OriginClauses?` leaves `AliasDeclaration`: an alias appears only at the head of the source, where the only visible Origin is `static`, so its clauses could state only tautologies (§13 #11). An alias target's braces take references only.
- A family declaration's braces use the struct header's `OriginHeader` (only `origin` declarations).
- A ContractReference takes braces on the Container segments that declare slots, never on the Contract's own segment, which declares none ([§15.3.2](../15-ownership-and-lifetime-analysis.md#1532-type-schemas-and-storage)). (r2 took them away, which made a Contract nested in an Origin-bearing Container unnameable.)
- Old note (F:444, last sentence):

  > An outer `and` after a BorrowOrigin belongs to the requirement: `T is ref/U during a and Copy`.

  New:

  > An `and` outside Origin braces belongs to the requirement: `T is ref{a}/U and Copy` requires both; an intersection is written inside the braces, as in `ref{a and b}/U`.

**F.8 (Origins)**, replaced as a whole:

```ebnf
OriginHeader      := "{" TrailingList<OriginDeclaration> "}"
OriginBraces      := "{" TrailingList<OriginEntry> "}"
OriginEntry       := (Name ":")? OriginItem
OriginItem        := OriginDeclaration | OriginExpression | "own"
OriginDeclaration := "origin" Name
OriginExpression  := OriginAtom ("and" OriginAtom)*
OriginAtom        := Name ("." Name)? | "static" | "(" OriginExpression ")"
OriginRelation    := "origin" OriginExpression ("==" | "outlives") OriginExpression
OriginClauses     := IndentedList<OriginRelation>
```

> - An OriginHeader follows the generic parameters of a struct or enum and the Name of an associated-Type declaration. OriginBraces follow a Semantics word or pair binder ([§3.3.2](../03-types-and-values.md#332-nested-semantics-and-origin-annotations)), a TypeSegment ([§15.3.1](../15-ownership-and-lifetime-analysis.md#1531-origin-braces)), an associated-Type name in a reference ([§8.5.4](../08-generics-constraints-and-contracts.md#854-origin-parameters)) or, in an expression, a segment that denotes a Type ([§F.9.1](#f91-productions)); an associated-Type specification uses a SpecificationParameterList ([§F.6.2](#f62-contracts-requirements-and-conformance)).
> - `Name ":"` entries are only for multi-slot Types, OriginDeclarations only where [§15.3.4](../15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification) permits them, and `own` only as the one entry on a raw layer where [§5.7](../05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers) permits it. A Contract's own segment and an enum's own segment in a Case reference take no OriginBraces, and a Case Pattern's qualifier ([§F.10](#f10-statements-bodies-and-patterns)) takes none at all; the Containers before them and Types inside Type arguments keep theirs.
> - An intersection inside braces needs no grouping. Relation operands take full OriginExpressions.
> - OriginRelations are declaration metadata, attached one level below their owner or placed in a leading region ([§15.3.3](../15-ownership-and-lifetime-analysis.md#1533-declaration-attached-relations), [§7.5](../07-functions-and-callable-values.md#75-function-constraints)).

Example:

> ```kimi
> struct View<T> {origin source}
>     let items: ref{source}/Array<T>
>
> func pick<T>(a: ref/T, b: ref/T) -> ref{a}/T
>     origin b outlives a
>     T is Copy                  // Still in the leading region
>     return a
> ```

F.3's example `func pick(a: ref/i32, b: ref/i32) -> ref/i32 during a` (F:159) becomes `-> ref{a}/i32`.

**F.9.1 (Expressions)**: the productions shown replace their namesakes; productions not shown are unchanged.

```ebnf
PostfixSuffix    := "." (Name | TupleIndex)
                  | "." "(" ContractReference ")" "." Name
                  | "(" TaskSlot? TrailingList<Argument>? ")"
                  | AdjacentTypeArguments | OriginBraces | "[" Expression "]"
                  | "@" "follow"
Primary          := "::"? Name | ("Self" | PrimitiveType) "." Name | Literal
                  | "(" Expression ")" | TupleExpression | ArrayExpression
                  | DictionaryExpression | FunctionExpression
                  | LabelPrefix? LabelableConstruct | Transfer
                  | BaseInvocation | ConstructionExpression
                  | InferredCaseExpression | CompositionRootExpression
ConstructionExpression := PlainNamedType "." "init"
                          "(" TaskSlot? TrailingList<Argument>? ")"
PlainNamedType   := ContainerPath
```

Removed: `BoundContainerExpression` and the `BoundContainerQualifier` alternative of `ConstructionExpression`. Expression braces are a postfix element, like Type arguments (`AdjacentTypeArguments`), bound to the preceding segment; `{` starts no other expression suffix, so no ambiguity arises.

> - OriginBraces as a PostfixSuffix belong to the segment they follow. They are valid only after a segment that denotes a Type, which name resolution checks, and take references only, as in `Cursor{r}.init(r)` and `Outer{a}.helper()`; after a segment that denotes no Type, as in `f{a}(x)` or `value{a}.field`, they are a located error. Name resolution never moves them.

Old: `NamedCoreType := ? a ContainerPath with no Origin, "during" or binding set, also inside its …`. New: `NamedCoreType := ? a ContainerPath with no OriginBraces, also inside its …` (rest unchanged).

**F.9.2 (precedence)**

Old (F:654): ``| 1 | `.name`, `(...)`, `<Types>`, `[...]`, `@follow` | Postfix chain, left to right |``

New: ``| 1 | `.name`, `(...)`, `<Types>`, `{...}`, `[...]`, `@follow` | Postfix chain, left to right |``

**F.9.3 (Type arguments or less-than)**: rule 3 (F:690) needs no new case, since `{` cannot begin an expression; its example list gains it, as in `Outer<i32>{a}.Inner.init(x)`.

**F.9.4 (Adaptation targets)**

```ebnf
ClosedTarget     := "move" | "copy" | BuiltinSemantics          // not followed by "/" or OriginBraces
                  | (Semantics OriginBraces? "/")* DelimitedTarget
OpenTarget       := "wrap" TypeArguments | "bits" TypeArguments
                  | (Semantics OriginBraces? "/")* "::"? TypeSegment PathSuffix* "?"*
                  | (Semantics OriginBraces? "/")* DelimitedTarget "?"+
DelimitedTarget  := UnitType | "(" Type ")" | TupleType | "[" ArrayLength "of" Type "]"
```

Old note (F:714): ``After `@`, a Name or BuiltinSemantics word followed by `/` is a Semantics prefix, whatever the whitespace, so `a@T / b` names the target `T/b`. … An ungrouped target takes no outer Function Type arrow, and an ungrouped Type head consumes no OriginApplication and no BorrowOrigin; group the target, as in `x@(Self.Item(a))`. …``

New: ``After `@`, a Name or BuiltinSemantics word followed by `/`, or by OriginBraces and then `/`, is a Semantics prefix, whatever the whitespace, so `a@T / b` names the target `T/b` and `x@s{a}/T` writes an Origin on the outer chain ([§13.5.1](../13-operators-and-assignment.md#1351-forms-and-adaptation-targets)). … An ungrouped target takes no outer Function Type arrow; OriginBraces close themselves, so `x@Self.LentItem{a}` needs no grouping. …`` (elided parts unchanged)

**F.10 (Patterns)**

Old (F:808): ``A CaseReference qualifier writes no binding set or `during` for the enum's own Origins;`` New: `A CaseReference qualifier writes no Origin braces on its path;`

### 6.15. Appendix E (terminology)

| Old row | New row |
| --- | --- |
| E:16 Binding set / Origin projection — A Type occurrence's mapping from Origin slots to Origins / selecting one slot. (§15.3.1, `#1531-borrow-annotations-and-binding-sets`) | Origin braces / Origin projection — The Origins written after a layer, a Type name or an associated Type's name, as references or `origin` declarations / selecting a slot of a value's Type. ([§15.3.1](../15-ownership-and-lifetime-analysis.md#1531-origin-braces)); moved to its alphabetical place among the O rows |
| Origin parameter — An Origin binder of an associated Type, as in `LentItem(step)`. | Origin parameter — An Origin binder of an associated Type, as in `LentItem{origin step}`. |
| E:86 Owning raw layer / owning mark — A raw layer `raw/T during self` in the inline storage of a struct or enum, whose pointee counts as stored content of the holding value / `during self` on such a layer, which belongs to the layer's position, not to values. | Owning raw layer / owning mark — A raw layer `raw{own}/T` in the inline storage of a struct or enum, whose pointee counts as stored content of the holding value / `{own}` on such a layer, which belongs to the layer's position, not to values. |

E:62 "Item / LentItem(step)" becomes "Item / LentItem{step}".

Appendix D (D:47) names the deferred "names and `origin` relations for the per-call Origins of a Function Type or `Callable`"; append: "(a name declared with `origin` inside one belongs to the enclosing declaration, [§15.3.4](../15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification))".

### 6.16. Sections rewritten mechanically

In these files, the `during` of examples and explanations, the parenthesized Origin parameters and the binding sets are rewritten by §4's mapping. A name that was introduced implicitly becomes an undeclared reference, so it is fixed by these rules:

- If it equals the outer Origin of a direct borrow input, write that value's name (`during a` with `x: ref/T during a` becomes `{x}`). Three limits:
  - a value named `own` or `origin` cannot be referenced: 15:662's `func newest(own: ref/i32 during q, …)` declares `{origin q}`;
  - an input whose Type is a borrow only in some Semantics cases (`a: s2/U`) gives no name; its Origin is declared (`s{origin a0}`). So is `q` in 15:681, which only the result and clauses use, and in 10:33, whose comment is about it;
  - not where the example is about the name (the list of hand conversions below).
- Otherwise declare it once in its scope with `{origin a}` (for example §15.6.1's `get` with `c`, and §15.4.3's `a`).
- The owning mark `during self` becomes `{own}` (§6.9). Besides chapter 5, it stands at 15:874 and 15:909.
- A struct or enum header gets `origin` per name: 43 headers in code (32 in ch15, 3 each in ch07 and ch08, 2 in ch05, 1 each in ch06, ch14 and F), the table rows 22:34, 22:35, 22:601 (three) and 22:602, and the prose of 09:23.
- A Type written in prose with its header's slot name as if it were a set, such as `Slice<T>{source}` and `UniqSlice<T>{source}` at 04:5 (twice), 04:401, 04:468, 04:469 and 04:473, would now read as a reference; write the header form, `Slice<T> {origin source}`, as 22:34 does. 03:386's `Slice<T>{s}` in the Copy table becomes `Slice<T>`.
- Family parentheses become braces: 08:127, 08:375 (`associate LentItem{origin step} …`), 08:442 (`T.(C).LentItem(a)` → `T.(C).LentItem{a}`), 08:890 (`I.(LendingIterator).LentItem{step}`), 08:1330 (`inspectUniq<T, origin o>(value: uniq/T during o)` becomes `inspectUniq<T>(value: uniq{origin o}/T)`), 14:231–241 (the item-Type table: `ref/E during a` → `ref{a}/E`, `(ref/K during a, ref/V during a)` → `(ref{a}/K, ref{a}/V)`, `ref/(ref/Node during b) during a` → `ref{a}/ref{b}/Node`, and `LendingIterator.LentItem(step)` → `LendingIterator.LentItem{step}`), 15:1081 (`associate View(a, b) is i32` → `associate View{_, _} is i32`), 22:101, 22:122.
- A set related by `==` folds into a reference, except in two examples that are about the relation: 05:212 (two spellings of one Type) and 15:1695 (`origin z.s == q`, where "the order of hz.s and y need not be known"). They keep `{origin k}` and `origin k == b`.
- Prose idioms follow the notation: 15:210 "A borrow during `static`" becomes "A borrow whose Origin is `static`", and there "A `uniq` or `objuniq` layer, but not a pair layer, written `during static`" becomes "written `{static}`"; 18:47 "`during static` stays valid" becomes "`{static}` stays valid"; comments such as "// during x", "// during (x and y)", "// during self: …" and "best is during value" (15:479–505, 15:661–676, 15:717, 15:792–806, 15:812) name the Origin, "// {x}", "// {x and y}".

Counts are syntactic `during` at dev `cd6bcd1430`, counted as in r2 (inside backticks, code blocks or EBNF; prose such as "during compilation" excluded).

| File | `during` | r2's base |
| --- | --- | --- |
| 15-ownership-and-lifetime-analysis.md | 351 | 93 |
| 08-generics-constraints-and-contracts.md | 53 | 33 |
| 03-types-and-values.md | 40 | 40 |
| 10-overload-resolution-and-inference.md | 37 | 2 |
| 05-raw-pointers-and-unsafe-memory.md | 25 (10 owning marks) | 16 |
| 04-arrays-indexing-and-slices.md | 23 | 23 |
| 22-core-execution-and-foreign-functions.md | 19 | 18 |
| 07-functions-and-callable-values.md | 18 | 7 |
| 14-control-flow.md | 16 | 16 |
| appendices/F-syntax-summary.md | 14 | 14 |
| 13-operators-and-assignment.md | 13 | 13 |
| 06-declarations-and-containers.md | 6 | 5 |
| 11-properties.md | 3 | 3 |
| appendices/E-terminology.md | 2 | 2 |
| 01, 12, 18 | 1 each | 1 each |
| **Total** | **623** | **288** |

`docs/spec` holds 488 `kimi` blocks in 23 files; 104 to 112 of them, by two counts, use an old form, 60 of these in chapter 15.

**Prose lines that §4's mapping handles** (no wording change; the span and its new spelling):

| Line | Old span | New |
| --- | --- | --- |
| 03:14 | `ref/Dog during source`; `owner/(i32, ref/Dog during source)` | `ref{source}/Dog`; `owner/(i32, ref{source}/Dog)` |
| 03:187 | `Box<ref/i32 during a>`, `… during b>` | `Box<ref{a}/i32>`, `Box<ref{b}/i32>` |
| 04:343, 04:426, 04:450 | `ref/E during s.source`; `Option<ref/T during source>`; `ref/T during source` | `ref{s.source}/E`; `Option<ref{source}/T>`; `ref{source}/T` |
| 04:427–429, 04:467–469 | `Slice<T> during source`; `Slice<T> during self`, `UniqSlice<T> during self` | `Slice<T>{source}`; `Slice<T>{self}`, `UniqSlice<T>{self}` |
| 04:486 | `Option<(uniq/E during self, uniq/E during self)>` | `Option<(uniq{self}/E, uniq{self}/E)>` |
| 04:550, 04:551, 04:574 | `ref/T during self`, `uniq/T during self`, `ref/V during self` | `ref{self}/T`, `uniq{self}/T`, `ref{self}/V` |
| 07:238 | `inspect(value: uniq/(uniq/Node during a))` | `inspect(value: uniq/uniq{origin a}/Node)` |
| 08:16, 08:57 | `ref/(uniq/i32 during b) during a`, `uniq/i32 during b`, `owner/(ref/i32 during a)`; `<ref/i32 during a, string>` | `ref{a}/uniq{b}/i32`, `uniq{b}/i32`, `owner/ref{a}/i32`; `<ref{a}/i32, string>` |
| 08:125, 08:140 | `ref/U during a`, `ref/i32 during b`; `ref/i32 during a` | `ref{a}/U`, `ref{b}/i32`; `ref{a}/i32` |
| 08:497, 08:1206 | `ref/T during longer`, `ref/T during shorter`; `ref/E during step` | `ref{longer}/T`, `ref{shorter}/T`; `ref{step}/E` |
| 10:255 | `f(x: Array<ref/i32 during a>)` | `f(x: Array<ref{a}/i32>)` |
| 14:341 | `ref/T during g` | `ref{g}/T` |
| 15:219, 15:521, 15:523 | `raw/(ref/i32 during local)`; `s/T during b`; `during self`, `during self.a` | `raw/ref{local}/i32`; `s{b}/T`; `{self}`, `{self.a}` |
| 15:790 | `a: s2/i32 during q`; `func f<T>(x: ref/T? during a) -> ref/T` | `a: s2{origin q}/i32`; `func f<T>(x: ref/T?) -> ref/T` |
| 15:837, 15:867 | `(self: uniq/Self) -> uniq/T during self.source`; `uniq/i32 during p`, `ref/i32 during p` | `(self: uniq/Self) -> uniq{self.source}/T`; `uniq{p}/i32`, `ref{p}/i32` |
| 15:944, 15:1043, 15:1189 | `Slice<ref/i32 during w>`; `B/V during o`; `Loan<uniq/… during source>`, `during state.source` | `Slice<ref{w}/i32>`; `B{o}/V`; `Loan<uniq{source}/…>`, `{state.source}` |
| 22:34, 22:39, 22:601 | `ref/T during source`; `ref/Element during self`, `uniq/Element during self`; `Loan<uniq/u8 during source>` | `ref{source}/T`; `ref{self}/Element`, `uniq{self}/Element`; `Loan<uniq{source}/u8>` |
| 22:651, 22:656 | `Utf8Slice during self.source`, `Slice<u8> during self.source` | `Utf8Slice{self.source}`, `Slice<u8>{self.source}` |

**Prose lines new since the base** (line numbers of W-690's documents; where another line of the same number stands above, this row counts for today):

| Line | Old span | New |
| --- | --- | --- |
| 03:187 (third pair, new) | `Box<(ref/i32 during static) -> ()>` | `Box<(ref{static}/i32) -> ()>` |
| 07:437 | `ref/i32 during a`; `(ref/i32 during a) -> ()` | `ref{a}/i32`; `(ref{a}/i32) -> ()` |
| 15:231 (new last sentences) | `P.(C).A(o…)` | `P.(C).A{o…}` (as §6.5 says for the older ones) |
| 15:541 | `Loan<ref/T during source>`, `Loan<uniq/T during source>` | `Loan<ref{source}/T>`, `Loan<uniq{source}/T>` |
| 15:1282 | `M.G(a) is Sl<ref/i32 during b> during a`; `lock(self: ref/Self, x: ref/i32 during s) -> Self.G(s)`; `F.Place(e)` | `M.G{a} is Sl<ref{b}/i32>{a}`; `lock(self: ref/Self, x: ref/i32) -> Self.G{x}`; `F.Place{e}` |
| 15:1284 | `M.G(a)` | `M.G{a}` |

**Code blocks new since the base** (line numbers of W-690's documents): 07:461–466, 08:287–313, 08:1005–1008, 15:262–279, 15:701–709, 15:1351–1368. The last one goes to the list of hand conversions, since its comment and 15:1282 name `e`, `q` and `v`. The lines that change:

```kimi
// 07 (the comment: "the capture r is a borrow with the Origin q, which is not proven static.")
struct H {origin q}
    public let r: ref{q}/i32
    public init(r: ref{q}/i32) => self.r = r
// 08:299–311
struct Name {origin p}
    associate Keyed.Key is ref{static}/ref{p}/i32
struct Late {origin p}
    associate Keyed.Key is Option<Page<Table<Late{p}, Name{p}>>>
func good(late: Option<Late{static}>)
func bad(late: Option<Late{origin q}>)
// 08:1008
    Self is Family<(ref{static}/i32) -> i32>.Marker   // Error: a quantified Origin alone tells no two references apart.
// 15:266–273
    associate View{origin a}
    func items(self: ref/Self) -> Self.(Items).View{self}
    let f = func (x: ref/T) => x.items()            // The result Type is T.(Items).View{x}, and the signature quantifies x.
    let g = func [] (y: ref{b}/i32) -> ref{b}/i32 => y
// 15:704–708
func pick<A, B>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>) -> i32 => 1
func several(s: ref{static}/i32, q: ref/i32) -> i32
    let i = pick(Inv<ref{s}/i32>.init(), Inv<ref/i32>.init())
    return pick(Inv<ref{s}/i32>.init(), Inv<ref{q}/i32>.init())
// 15:1351–1367
    associate Place{origin a}
    func view(self: ref/Self, index: ref{origin e}/i32, place: ref{origin d}/F.Place{e}, other: U) -> ref{d}/i32
func viewed<C, F, U>(c: ref/C, family: ref/F, index: ref{origin e}/i32, place: ref{origin q}/F.Place{e}, other: U) -> ref{q}/i32
func kept<C, F>(c: ref/C, family: ref/F, index: ref{origin e}/i32, place: ref{origin q}/F.Place{e}, values: uniq{origin v}/Array<i32>)
    C is Viewer<F, ref{v}/i32>
    let first: ref{v}/i32 = values@follow[0]@ref
    values@follow = []                // Error: F.Place{e} may be a `ref{v}/i32`; then v outlives q and C's view may return other, so r carries first's Loan.
```

15:1427's `origin e.s == (x.s and c)` (O-1277 (A)) **stays**: read as projections of values it holds in both notations. With declared names it is `var b: (Row{origin x}, Option<Cell{origin e}>)` and `origin e == (x and c)`.

**Code blocks converted by hand**, because a rule loses the example's point or a comment names a set or slot (opening line): 05:212, 07:93, 08:571, 08:604, 08:985, 10:33, 10:417, 10:437, 15:317, 15:365, 15:435, 15:479, 15:496, 15:612, 15:647, 15:661, 15:681, 15:1081, 15:1676; and, new since the base, 15:1351 (today's number). For example, comments that name a set's slot follow it: `y.s` of a set `y` becomes `y`, while `x.s` of a value `x` stays.

### 6.17. Other rule sentences

| Place | Old | New |
| --- | --- | --- |
| §1.2 table (01:49) | `` `{...}` `` — A struct or enum Origin schema header, or a fresh binding-set name after a named Type (§15.3); never a body or collection. Borrow annotations use `during` (§3.3.2)… | `` `{...}` `` — Origins: after a borrow layer, a Type name or an associated Type's name, references or `origin` declarations ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces)); after a struct's or enum's generic parameters, its Origin header ([§15.3.2](15-ownership-and-lifetime-analysis.md#1532-type-schemas-and-storage)); never a body or collection. |
| §3 opening (03:5) | One layer is written `Semantics/Core during Origin`. | One layer is written `Semantics{Origin}/Core`. |
| §3.2.3 (03:139) | Origin attachment is resolved before expansion (§3.3.2): `ref/T? during a` is `Option<ref/T during a>`. A binding-set suffix attaches to a named Type before `?`: write `View<T>{v}?` (that is, `Option<View<T>{v}>`); `View<T>?{v}`, `(View<T>){v}` and `View<T>{v}{w}` are invalid. … Passing `ref/i32? during a` to `<s/T>` gives `s = owner` and `T = Option<ref/i32 during a>`. | Origin braces are resolved before expansion ([§3.3.2](#332-nested-semantics-and-origin-annotations)): `ref{a}/T?` is `Option<ref{a}/T>`, and `View<T>{a}?` is `Option<View<T>{a}>`; `View<T>?{a}`, `(View<T>){a}` and `View<T>{a}{b}` are invalid. … Passing `ref{a}/i32?` to `<s/T>` gives `s = owner` and `T = Option<ref{a}/i32>`. |
| §4.6.4 (04:297) | … and the borrowing entries' `IteratorType(source)` does not depend on `source`. | … and the borrowing entries specify `IteratorType{_}`, which uses no Origin parameter. |
| §4.8.2 (04:421) | Slice members take the handle by value; a result that states `during source` is during `s.source`. | Slice members take the handle by value; a result that states `{source}` has the Origin `s.source`. |
| §4.8.2 (04:434) | … with results `during self`. | … with results `{self}`. |
| §6.1.2 (06:58) | A binding-set name on a base clause (`: Base<T>{b}`) is visible only in the fragment that writes it; an `origin` relation that uses it must be in that fragment's Constraint region, so that fragment also supplies the shared Constraint region. | A base clause's braces only reference visible Origins ([§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces)). |
| §6.4 (06:158) | Like a named Type, a base or Contract parent (§8.4.3) may carry a binding set, as in `: Base{b}`, or the single-slot binding `: Base during b`, under the rules of §15.3.1. | Like a named Type, a base or Contract parent ([§8.4.3](08-generics-constraints-and-contracts.md#843-refinement)) may carry Origin braces of references on each segment that declares slots, as in `: Base{b}` and `: Outer{static}.K`, under the rules of [§15.3.1](15-ownership-and-lifetime-analysis.md#1531-origin-braces). It declares no Origin. |
| §6.5.2 (06:412) | The qualifier writes no Semantics or Origin arguments of the enum and no binding-set suffix (`View<T>{v}.Some(...)` is not a Case reference); | The qualifier writes no Semantics or Origin braces of the enum (`View<T>{a}.Some(...)` is not a Case reference), while a Container that encloses the enum may carry its own, as in `Outer{x}.E.Some(y)`; |
| §7.1 (07:7) | Functions have no Origin parameter list; a written borrow annotation may introduce an implicit scalar Origin (§15.3.4). | Functions have no Origin parameter list; a signature declares an Origin in its braces with `origin` ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)). |
| §7.1 (07:24) | … A result `during self` depends on the receiver's borrow; `during self.source` or another Origin makes it independent of that borrow only where the declaration and the body's checks prove it. … | … A result `{self}` depends on the receiver's borrow; `{self.source}` or another Origin makes it independent of that borrow only where the declaration and the body's checks prove it. … |
| §8.2.1 (08:72) | … an associated Type's requirement is not one, and its sets follow the associated-specification row of §15.3.4. | … an associated Type's requirement is not one, and its declared Origins follow the associated-Type rows of [§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification). In the same sentence, "a `{k}` repeated across them is a duplicate" becomes "an `origin k` repeated across them is a duplicate". |
| §8.4.2 (08:346) | A function requirement has a Name, optional generic parameters, implicit signature Origins ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), … | A function requirement has a Name, optional generic parameters, signature Origins declared with `origin` ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), … |
| §8.13.2 (08:1290) (Q1) | Origin binders are inherited as well: the header may omit any of them, and a binder it writes restates the original's exactly, with the same name at the same position; a renamed, added or narrowed binder is an error. The inherited names are in scope in the body, whether or not the header writes them. An annotation that selects an Origin through a value or a set, such as `during w.source`, writes no binder: it must state the same contract (§15.3.7). | Origin binders are inherited as well. The inherited names are in scope in the header and the body, whether or not the header writes them: the header may omit any occurrence, and a name it writes references the inherited Origin, which must stand at the same position in the original; a declaration with `origin`, and a renamed, added or narrowed binder, are errors. Braces that select an Origin through a value, such as `{p}` for a parameter `p` or `{w.source}`, write no binder: they must state the same contract ([§15.3.7](15-ownership-and-lifetime-analysis.md#1537-contract-comparison)). In an override, an inherited name wins over a slot of the derived struct with the same name. (Override headers, 06:279, follow it; that row's text stays.) |
| §9.1 (09:23) | Origin schemas do not overload: `View<T> {source}` and `View<T> {left, right}` cannot coexist. | Origin schemas do not overload: `View<T> {origin source}` and `View<T> {origin left, origin right}` cannot coexist. |
| §9.7.3 (09:346) | Origin lookup combines scalar names, binding-set names and value carriers by nearest scope (§15.3.4), … | Origin lookup combines declared Origins and value carriers by nearest scope ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), … (rest unchanged) |
| §11.3 (11:202) | Accessors introduce per-call Origins through borrow annotations (§15.3.4), not an Origin list. | Accessors declare per-call Origins with `origin` in their signatures' braces ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), not an Origin list. |
| §13.5.3 (13:271) | `move`, `copy` and `follow` take no Type, `?`, `during` or binding set. | `move`, `copy` and `follow` take no Type, `?` or Origin braces. |
| §13.6.4 (13:510) | … no Origin, `during` or binding set is written anywhere in it, … | … no Origin braces are written anywhere in it, … |
| §14.8.1 (14:308) | … a qualified Case Pattern's qualifier is a plain Container path without binding-set suffixes: … | … a qualified Case Pattern's qualifier is a plain Container path without Origin braces: … |
| §15.2.1 (15:191) | A concrete Origin (`x`, `self`) is the outer borrow Origin of a parameter, receiver or local (on an owning raw layer, `self` names the value holding it, [§5.7](…)); an abstract one (`source`) is a Type slot or an implicitly introduced signature Origin; a projection (`x.source`, `set.source`) selects a slot. | A concrete Origin (`x`, `self`) is the outer borrow Origin of a parameter, receiver or local; an abstract one (`source`) is a Type slot or an Origin declared with `origin`; a projection (`x.source`) selects a slot. The owning mark `{own}` of a raw layer is no Origin ([§5.7](05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)). |
| §15.3 opening (15:307) | A **binding set** maps a Type occurrence's schema slots to Origins. There are no function Origin parameter lists and no Type Origin mappings; associated Types may declare Origin parameters (§8.5.4). | Origins are written in braces after the layer or Type name they bind to ([§15.3.1](#1531-origin-braces)). There are no function Origin parameter lists; a multi-slot Type names its slots in its braces, and associated Types may declare Origin parameters ([§8.5.4](08-generics-constraints-and-contracts.md#854-origin-parameters)). |
| §15.3.3 (15:398) | … Fields, locals, enum Cases, associated-Type specifications and Container aliases attach clauses indented under the declaration, before any accessors or bodies; every name must be visible there. | … Fields, locals, enum Cases and associated-Type specifications attach clauses indented under the declaration, before any accessors or bodies; every name must be visible there. |
| §15.3.3 table (15:405) | The row whose Owner column is "Local or Container alias" | Owner column "Local"; the Obligation column unchanged (aliases have no clauses) |
| §15.3.5 (15:531) | Where that Constraint names no Origin that each call of the original chooses, itself or through a set of the original that a relation of the original ties to one, directly or through other such sets, only the quantification of its Type parameters' arguments is invariant | Where that Constraint names no Origin that each call of the original chooses, itself or through an Origin that a Constraint of the original declares and a relation of the original ties to one, directly or through other such Origins, only the quantification of its Type parameters' arguments is invariant |
| §15.4.4 (15:840; 15:810 at the base) | A Container alias's clauses cannot reference runtime values or another file's bindings. | Removed (aliases have no clauses). |
| §15.4.4 (15:840; 15:810 at the base) | A Type expression in a body is bound by attaching relations to its declaration; an intermediate Container qualifier is named `(Outer<T>{o}).Inner<U>`. A set named in a local's initializer, but not in a Body there ([§14.2.1](14-control-flow.md#1421-body-forms)), belongs to the local declaration and is visible after it. Any other set named in an expression of a body, an assignment that initializes a local included, belongs to that expression's statement. A slot that the local's own Type has is a region of that local, `let` or `var`; every other slot is inferred and read as a `let` local's ([§15.6.5](#1565-judging-origin-relations)). | A Type expression in a body is bound by attaching relations to its declaration. A Type written in an expression, an initializer included, takes references only. An Origin that it omits outside a nested signature ([§15.3.4](#1534-names-scope-and-quantification)) and an adaptation target ([§13.5.1](13-operators-and-assignment.md#1351-forms-and-adaptation-targets)), a slot that its braces leave unwritten included, is a region of the local, `let` or `var`, where it is an Origin of that local's own Type; every other one is inferred and read as a `let` local's ([§15.6.5](#1565-judging-origin-relations)), also in the initializer of a `var`. To name an Origin of an expression's Type, give the value a local and declare the Origin in its annotation, as in `let c: Outer<T>{origin o}.Inner<U> = …`. (The sentences before it stay, "the assignments that initialize it count as its initializer" included; an Origin declared in the annotation of a local without an initializer is inferred like an omitted one. "Leading function clauses cannot name body Type occurrences." stays too.) |
| §3.2.1 (03:105) | A written input Origin names an existing Origin and is fixed (§15.3.4); | A written input Origin names an existing Origin, or declares one of the enclosing declaration with `origin`, and is fixed ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)); |
| §3.3.2 (03:217) | an outer annotation never replaces an inner one | outer Origin braces never replace inner ones |
| §6.3.1 (06:180) | Borrow annotations may introduce per-call Origins (§15.3.4), input omission follows … | The parameters may declare per-call Origins with `origin` ([§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)), input omission follows … |
| §7.2.3 (07:77) | A later parameter still counts as bound in the default for the name rules of §15.3.4, so no Origin or set name there repeats it. | A later parameter still counts as bound in the default for the name rules of [§15.3.4](15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification), so no Origin declared there repeats its name, and a reference to it is an error. |
| §7.2.3, the example (07:93) | `let c: Cursor{z} = Cursor.init(a)   // Error: the later parameter z is bound inside the default, so the set name z repeats it.` | `let c: Cursor{origin z} = Cursor.init(a)   // Error: the later parameter z is bound inside the default, so the Origin z repeats it.` and, as a comment line, `// let d: Cursor{z} = Cursor.init(a)       // Error: a default does not use a later parameter.` |
| §7.3.1 (07:110) | Origin annotations follow the ordinary parameter rules. | Origin braces follow the ordinary parameter rules. |
| §8.3.4 (08:313) | … and borrow annotations on a pair binder (§15.3). | … and Origin braces on a pair binder ([§15.3](15-ownership-and-lifetime-analysis.md#153-origin-schemas-names-and-relations)). |
| §8.6.1 (08:557) (Q3) | The Origins of a requirement are those that its signature introduces, those of a set that its Constraints name, and the OwnedOrigins … | The Origins of a requirement are those that its signature introduces, declared or omitted, those that its Constraints declare, and the OwnedOrigins … |
| §8.10, the example (08:1025) | `F is Callable<uniq, (ref/string during names) -> ()>` | `F is Callable<uniq, (ref{names}/string) -> ()>` |
| §11.3.1 (11:126) | Origin annotations are allowed, as in `get(self: ref/Self during static) -> T`. | Origin braces are allowed, as in `get(self: ref{static}/Self) -> T`. |
| §15.4.2 table (15:762) | Type in a Constraint, outside a Function Type \| Must be complete from explicit information | Type in a Constraint, outside a Function Type \| Must be complete from explicit information, except a slot that written braces leave unwritten (below) |
| §15.6 (15:942) | One that a local's declaration states, by a name or by an `origin` clause, only bounds the local's own Origins. | One that a local's declaration states, by a reference in braces or by an `origin` clause, only bounds the local's own Origins. A name that the annotation declares denotes the own Origin at the position that carries `origin`; its other occurrences in the annotation only bound theirs, except that all its occurrences in one callable's Type are one Origin (below). |
| §22.6 (22:486) | … Origins introduced by borrow annotations in its own signature are allowed. | … Origins that its own signature declares with `origin` are allowed. |

These sentences were checked and stay as they are, since they hold in both notations: 08:1274 ("… except the Origin names that it inherits"), 15:433 (a nested function's signature names visible Origins; a declaration of that name there hides a visible one and is an error), 15:945 ("A name that a callable's Type writes more than once … is one Origin there", the "below" of 15:942's New), and 15:231's "every Origin argument of the bound reference `C`, including … those inherited from enclosing declarations", which braces on the Container segments write.

## 7. Related documents

Line hints are at dev `cd6bcd1430`.

### 7.1. DECISIONS (drafted in OB-G2, landed by the Coordinator with the notation)

The entry id is the Coordinator's: the scheme of the stage or phase in which the work lands, not `O-…`, which numbers owner questions. The text below follows the owner's answers to Q1 to Q6 (§15).

> - **(id) Origin braces replace `during`, Origin parentheses and binding sets** (owner, 2026-11-29; verbatim 「3つの推奨を全て採用します。」 and 「全て推奨の内容でOKです。」; the owning mark's spelling by O-626, 2026-12-03, verbatim 「所有層の記法は、raw{own}/T です。」; the plan's Q1 to Q4 and Q6 as recommended, 2026-12-25, verbatim 「Brace Q1〜Q4とQ6を推奨で確定し、開始時期の2問は未決のまま残します。」; design `2026-11-29 Origin Brace Notation`). Braces bind syntactically to what precedes them: after a Semantics word or pair binder they give the layer's Origin (`ref{a}/T`), after a Type name the slots its own header declares (`Slice<T>{s}`), after an associated Type's name its Origin parameters (`Self.LentItem{self}`); on a raw layer they hold only the owning mark (`raw{own}/T`). Inside braces a bare name references an Origin, `origin a` declares one and `own` is the owning mark; an unbound reference is an error, so signatures no longer introduce Origins implicitly. Single-slot Types take one entry, multi-slot Types `slot: entry` entries with unwritten slots completed as if omitted (in a nested signature's input, a per-call Origin), associated Types positional entries with `_` required for an unused specification parameter. Headers write `{origin a, origin b}`. Declarations are permitted in headers, associated-Type declarations and specifications (their right-hand sides included), named callable signatures (their Function Types included, where they belong to the enclosing declaration), Constraints and local annotations; a Constraint's declaration that the signature uses is an Origin of the signature (Q3). A specialization or override header references the names it inherits (Q1). An adaptation target's Core and View Target may carry slots; only its outer Semantics chain may not (Q4). §15.4.1's class rule for equal unresolved result slots is removed; such slots write their default. Container aliases lose their Origin clauses, which could state only tautologies, and expressions lose binding sets, which a local's annotation replaces. Supersedes: the proposal 2026-09-23 Borrow Origin Suffix (`docs/archive/Changes`, INTEGRATED's 2026-09-23 entry; `during`: its reasons (1) and (3) no longer hold once braces have one role and identical contents, and (2) is outweighed by braces binding to their neighbour); the 2026-09-21 Origin System Redesign (`docs/archive/Design`) §2.1 (no `_` for Origins) and §2.4 (set naming, no positional or named application); SETTLED "Signature Origin names are introduced implicitly" (an explicit `{origin s}` keeps caller-chosen result Origins); the spelling `during self` of R4-M95, which R7-M195 and R7-M235 kept as the owning mark (R7-M241), now `raw{own}/T`; in part BU-100 (`ConstraintSet` is now the Origin of a slot or declaration of a Constraint that no relation of its declaration equates with another and that Q3 does not give to the signature; its second producer, a Closure's inferred result, R7-M529, stands), BU-298 (inside a default, a declared Origin name repeats a later parameter's; there are no set names) and R7-M458's O-988 clause ("through a value or a set" is now "through a value"). Rejected: postfix braces with `during`'s attachment rule (`ref/Slice<T>{s}` would bind to `ref`); attachment decided by name resolution (adding a slot would silently move it); positional multi-slot application (slot order would become API, and an entry would not show locally which slot it fills); `{{v}}` set naming (per-slot declarations replace sets); `{let a}` (reads as a variable declaration); `raw{self}/T` for the owning mark (O-626); a transition in which dev accepts both notations (Q2: two spellings change meaning, `Type{name}` and `X.F{name}`, and every test is converted twice).

The trunk's rules (§14.3) go into the same entry or a companion one, as DECISIONS Q29 did for O-639 (e).

### 7.2. SETTLED

- Delete the item "Signature Origin names are introduced implicitly" (SETTLED:28). The change was adopted in another form (the DECISIONS entry of §7.1). Of its reasons for rejection, "a caller-chosen Origin that appears only in the result could no longer be written" no longer holds: `{origin s}` writes it.
- SETTLED has 16 `during`: 4 in that item (35 twice, 38, 39) and 12 in other items' examples and reasons (223 four times, 237 three times, 243 three times, 289, 298). Rewrite the 12 in the same commit: SETTLED asks that examples it invalidates be fixed in the same commit.

### 7.3. IMPL

- `docs/impl/21-layout-runtime-and-code-generation.md:75`: `data: raw/T during self` becomes `data: raw{own}/T` (O-626).
- `docs/impl/21-layout-runtime-and-code-generation.md:115`: `public func inspect(value: Option<ref/i64 during a>, mode: i16) -> i32` becomes `public func inspect(value: Option<ref{origin a}/i64>, mode: i16) -> i32`, which the new §22.6 sentence (§6.17) permits.
- IMPL's 4 other `during` (ch20, ch21) are prose.

### 7.4. STYLE (the owner approved the rules in this discussion)

Old (STYLE:254–256):

> `[Kimi]` State result Origins where permitted, including borrows inside aggregates: `during self` for an owning collection, `during self.source` for a Slice. Use the actual source; a newly returned value or a copied snapshot may still retain dependencies.

New:

> `[Kimi]` State result Origins where permitted, including borrows inside aggregates: `{self}` for an owning collection, `{self.source}` for a Slice. Use the actual source; a newly returned value or a copied snapshot may still retain dependencies.

In the table at STYLE:244, `ref/T during self` or `uniq/T during self` becomes `ref{self}/T` or `uniq{self}/T`. Add:

> `[Kimi]` Name an Origin by the value it comes from (`{self}`, `{x}`, `{x.source}`); declare one with `origin` only when no value supplies it.
>
> Write a struct or enum header with a space, `struct View<T> {origin source}`, and write braces directly after the layer or Type name they bind to, `ref{a}/T`, `Slice<T>{s}`.

STYLE has 4 syntactic `during` (261's "during the call" is prose).

### 7.5. DIAGNOSTICS (automatic: recorded contracts change)

- **Expression qualifier slots** (174): "A called member's qualifier whose Origin slot is omitted or named by a binding set that no clause relates …" becomes "A called member's qualifier whose Origin slot is omitted …". The rest of 174 describes binding-set duplicates (`DuplicateBinding_Kd` "at the set", `RepeatedSet`, `RestOnRepeatedSet`, "a later declaration's `during x.a`, `during a` beside it", "A local's set conflicts only with declarations after it"), with their role and `relatedSpans` text; it becomes the record of a repeated `origin` declaration (§11 #4), as OB-N4 and OB-N14 implement it.
- 164: "`during self` in storage …" becomes `{own}`; "The slot of a set named in a Constraint that no relation equates … `OriginKind.ConstraintSet` … displayed as the set's slot (`m.at`)" becomes the declared or unwritten Constraint slot that nothing else uses (§13 readings 1 and 15), with the display that OB-N15 gives it.
- 170 (owning raw layers): "A raw layer's `during` names only the owning mark `self` …, a claim `E@(raw/U during o)` included, is `MisplacedSyntax_Kd`" becomes "A raw layer's braces hold only the owning mark `own` …, an adaptation target's `raw{o}/U` included, …"; "`InvalidOriginBinding_Kd` at a `uniq` or `objuniq` layer written `during static`" becomes "written `{static}`".
- 214: "a `during` line in a body … recorded as recoveries" leaves with `during`'s continuation rule (OB-N16).
- The code rows that OB-N1 to OB-N17 add, rename or delete, each under DIAGNOSTICS rule 2.

### 7.6. LIBRARY

Public declarations change spelling, so the automatic condition holds. LIBRARY has 92 syntactic `during` (2 more are prose), 10 family parentheses (`LentItem(step)` at 98, 99, 103 and 676 twice; `IteratorType(source)` at 116, 117, 120, 121 and 678) and 13 headers (`Name {source}`, `{target}`), all rewritten by §4's mapping. The policy sentence at LIBRARY:12, "`during` annotations identify result dependencies; they never extend storage lifetimes.", becomes "Origin braces identify result dependencies; they never extend storage lifetimes." The `Raw.slice` row's signature becomes `-> Slice<T>{origin s}`.

### 7.7. STATUS, COMPILER_ARCHITECTURE and CODEMAP

- STATUS's Origins row (STATUS:24) explains Constraint sets, Function Type sets and set names at length, so it is rewritten, not respelled: no transition boundary, since the notation changes in one landing (Q2). STATUS has 60 `during` on 10 lines in all, its row "Nested signatures over a `let` local" (68) included; the others follow §4.
- COMPILER_ARCHITECTURE:157, the canonical row "Raw Origins (SPEC 5.7)": "a raw layer's `during` is the owning mark `self`" becomes "a raw layer's braces hold the owning mark `own`", and "a `during self` layer" (twice) "a `{own}` layer". :152's `R/Env during ρ` becomes `R{ρ}/Env`. The rows that name binding sets follow OB-N14.
- No row of the stage ledger, which is closed (R9 ended on 2026-12-26, DECISIONS R9-M42). The trunk is recorded in DECISIONS and in `docs/implementing/README.md`.
- CODEMAP names the Origin files (47, 49); the units that delete or add one (OB-N1, OB-N14) request the change.

### 7.8. Documents not changed

SPECJ (184 syntactic `during`) and GUIDE (7) wait for the owner's instruction; no proposal file is written in `docs/proposals`. The commit that saves this plan to `docs/implementing` adds its row to that folder's README and its intake and mapping to `docs/archive/INTEGRATED.md` (AGENTS, Documentation; DECISIONS Q42). The existing INTEGRATED line for O-626 says that the SPEC keeps `raw/T during self` until the brace notation lands; it needs no edit.

### 7.9. PLAN (requests for new open issues, found while checking this plan)

Both are defects of dev in the old notation, on `cd6bcd1430`; neither blocks the notation.

- Front, class 3: a Contract parent written through an Origin-bearing Container is refused. `struct Outer {o}` with a nested `public contract K`; `contract P: (Outer during static).K` gives `InvalidConstraint_Kd` at the Contract and at the parent, though SPEC §6.4 allows it (PLAN G3628).
- Front, class 2: a Closure whose header names a set and that another Closure returns faults the compiler (`CheckFaulted_Kd`) where it is called (PLAN G3629).

Both still stand on dev W-689. Rows that end with the sets: G3579, G3627, G3037 and the set half of G2811; the rule for an omitted slot in them (§15.4.4) stays.

## 8. Conformance to the Principles (the rationale for the SPEC commit)

- **Principle 1 (one concept, one canonical form):** five ways of writing Origins (headers, set naming, `during`, single-slot binding, a family's parentheses) become one rule for braces. A declaration always carries `origin`, and the owning mark is always `{own}`.
- **Principle 2 (local reasoning):** the target is what precedes the braces and is never moved by name resolution. Declarations and references differ visibly, and an unbound name is an error.
- **Principle 3 (explicit semantics):** every dependency can be written. No new implicit default is added (an unwritten slot follows today's elision rule).
- **Short:** the attachment rule (SPEC §3.3.2), set binding, `BoundContainerQualifier`, `BoundContainerExpression`, `OriginApplication`, `OriginParameters`, `during`'s continuation rules and §15.4.1's class rule disappear.

## 9. Why earlier decisions are overturned

| Decision | Reason at the time | Why it no longer holds |
| --- | --- | --- |
| Postfix `during` (the proposal 2026-09-23 Borrow Origin Suffix) | (1) One `{}` served both as a borrow's Origin and as set naming | Set naming is removed, so `{}` has one role |
| Same | (2) `ref{a}/View<T>` separates the Semantics from its Type | A remaining cost, outweighed by braces binding visibly to what precedes them (owner's judgement). With several layers each Origin sits next to its own layer |
| Same | (3) Lookahead to find `{…}/` | Brace contents have one syntax, and the token after `}` decides; after a keyword such as `ref` no decision is needed at all |
| No positional or named Origin application (the 2026-09-21 redesign §2.4) | Relations are written per slot in `origin` clauses | Named entries make the written name and the read name (`p.left`) agree; relations remain only for `outlives` and similar |
| No `_` for Origins (the redesign §2.1) | None recorded | An unused family binder needs no name (9 of the library's 17 specifications) |
| The spelling `during self` (R4-M95; since R7-M235 only the owning mark of a raw layer) | — | With `during` abolished, the owner fixed it as `raw{own}/T` (O-626) |
| Implicit introduction (SETTLED) | Caller-chosen result Origins are needed | `{origin s}` writes them; a misspelling becomes "unknown name" |

## 10. Implementation impact

Counts are at `cd6bcd1430`, by the script of r3's review (string literals, code blocks and code only; prose and comments excluded). On r2's base the script gives r2's figures within 3 %, so the two can be compared. The line map is the one that OB-G1 renews on the commit the work starts from.

### 10.1. Library (Back's consent and review)

- 195 `during` in 14 files, 193 of them outside comments. No line with an Origin has changed since r2.

  | File | `during` |
  | --- | --- |
  | Storage | 63 |
  | Array | 33 |
  | Dictionary | 22 |
  | Slice | 20 |
  | Formatting | 17 |
  | Iteration | 12 |
  | UniqSlice | 10 |
  | Core | 6 |
  | LendingIterator | 3 |
  | UniqIterable, Iterable, Indexable, DictionaryStorage | 2 each |
  | Raw | 1 |

- 16 struct headers, all single-slot. One binding set, at `Formatting.kimi:60–61`. One slot on an adaptation target, at `Formatting.kimi:229` (Q4).
- Families: 3 declarations, 17 specifications and 7 applications. Nine specification parameters are unused and become `{_}`: Core 268, 278, 348, 358, 523 and 525; Slice 4 and 6; Iterator 6.
- 101 signatures contain `during`: 43 use names they introduce implicitly (75 uses), 36 already use value names, 22 use header Origins. Each implicit name becomes a value name (STYLE, §2 #15), or is declared once with `{origin a}` where no value names it.
- The four owning marks (`raw/T during self`) become `raw{own}/T`: Storage 143 and 422, DictionaryStorage 10, Formatting 334.
- The rewrite keeps every contract and every MIR. `KimiLibraryShapeTest`, `MirCensusTest` and `SemanticSnapshotTest` show this. LIBRARY (§7.6) changes with it.

### 10.2. Compiler

Parser files are under `src/Kimi/Compiler/Parsing/`, Binding files under `src/Kimi/Compiler/Binding/`. Every parser file is unchanged since r2's base except `Parser.Constraints.cs`; Binding moved throughout.

| Component | At `cd6bcd1430` | Change |
| --- | --- | --- |
| `Parser.Origins.cs` | `ParseAttachedOriginBlock` 98–136, `ParseBorrowOriginSuffix` 138–206, `ParseOriginParameters` 219–267, `CheckAdaptationTarget` 275–308, `ParseTypeOrigin` 310–346, `ParseOriginBraces` 348–401, `ParseOriginExpression` 403–414, `ParseOriginAtom` 416–462 | `ParseOriginBraces` becomes the one brace-entry parser (reference, `origin` declaration, `slot: entry`, `_`, `own`), and `ParseTypeOrigin` the layer-brace parser. The `during` suffix and Origin parentheses go. |
| `Parser.Types.cs` | `ParseAnnotatedType` 118–174, `ParseTypeHead` 178–273 (the `/` decision at 232), `ParseOptionalSuffix` 275–301 | Layer braces, and the one-token lookahead after `}` that tells a pair binder from a Type name. |
| `Parser.ContainerReferences.cs` | `QualifierDot` 32–95, `ParseTypeSuffixes` 134–211, `ParseInheritanceReference` 219–228, `IsNamedReference` 275, `ParseContractSelectorGroup` 303–321 | Braces on each path segment. The grouped qualifier goes. |
| `Parser.AssociatedTypes.cs` | `ParseAssociatedTypeItem` 19–93, `ParseOriginApplication` 95–126, `ValidateAssociatedParameters` 128–147 | Family declarations, specifications and applications in braces. |
| `Parser.Constraints.cs` | `ParseAssociatedConstraint` 91–124, the requirement atom 293–309, `AsConstraintSubject` 416–461 | A Constraint subject's family application. |
| `Parser.Expressions.cs`, `Parser.PrimaryExpressions.cs` | `ParseAdaptation` 201–264, `IsBareOperationTarget` 270–293, `TryParsePostfixExpression` 499–605; `BoundContainerExpression` 133–136 | Braces as a postfix element; adaptation targets. |
| `Parser.Blocks.cs`, `.Syntax.cs`, `.RuntimeTypeTests.cs`, `.Effects.cs` | detached `during` 350; 17–19; 19 and 76; 174 | The old forms go. |
| Koto | `TypeSemanticsKoto` (its private `Origin` record, `BindingSetName`, `WriteOriginTo`), `OptionalTypeKoto`, `OriginApplicationKoto`, `OriginNameList`, `OriginRelationKoto`, `DeclarationContainerKoto`, `FunctionKoto.Origins`, `PropertyAccessorKoto.Origins` | One Origin-entry representation. |
| `Binding.OriginDeclarations.cs` (1,593 lines) with `.Stated` and `.Failures` | `ConstraintSet` 546–569, `PrepareOriginDeclarations` 611–742, `DiscoverOriginNames` 744–783, `BeginOriginDeclaration` 785–821, `RecordReusedName` 827–838, `RestOnRepeatedSet` 843–849, `ResolveOrigin` 896–915, `CompleteOriginDeclaration` 925–967, `SubstituteOriginEqualities` 1046–1206, `CompletePendingOrigins` 1245–1311 | Declarations and scopes. Implicit introduction and the set tables go. **`SubstituteOriginEqualities` and `CompletePendingOrigins` stay:** they also close a local's equalities (`CloseEqualities`, `FixedRegion`) and complete omitted slots. Only their set arms and the class of result slots go (OB-N14). |
| `Binding.Origins.Annotations.cs` | `BindOriginName` 314–365, `BindOrigin` 373–482, `OriginCandidate` 512–521, `FindOriginCandidate` 523–597, `OriginTargetOf` 636–721, `OmittedOrigin` 723–946 | References resolve or fail. `OriginTargetKind.Set` goes. |
| `Binding.TypeOrigins.cs`, `Binding.Origins.Schemas.cs` | `CompleteOrigins` 160–367, `WrittenOrigin` 454; `BindSchemas` 32–178 | Named entries and completion of unwritten slots, by the segment's own header slots. |
| `Binding.AssociatedOrigins.cs`, `.ConformanceConditions.cs` (1700), `.ConformanceConditions.Families.cs` (28, 33, 82), `.OriginClauses.cs` (159), `.AsWritten.cs` (87), `.AssociatedTypes.cs` (154, 169, 695), `.Contracts.cs` (322, 330), `.OriginPremises.cs` (194, 1400), `.OriginProof.cs` (1157) and others | They read `OriginApplicationKoto` or `AssociatedHead(node) is OriginApplicationKoto`. | They read the entry representation. |
| `Binding.LocalOrigins.cs` | `DeclaredRegion` 184–189 sets `LocalRegion.Named`, read at `LocalRegions.Types.cs:383`; `InferLocalOrigins` 227–337 | A declared `{origin k}` sets `Named`, as a set's binder does. |
| `Binding.Constraints.cs` | `NamesEnterBody` 589–605, `OriginNameEnters` 616–629, `OriginNameWalk` about 1187–1212 | Readers of Origin names that r2 did not know. |
| `Binding.ContainerReferences.cs`, `.Types.cs`, `.ValueCalls.cs`, `.Aliases.cs` | `RejectedOriginQualifier` 149–173, `ReportDuplicateBindingSet` 178–192; 188; 111; 28–33, 142, 160–186 | Qualifier braces; alias clauses go. |
| `Binding.OriginInheritance.cs` | `InheritOriginContract` 40–77, `InheritOrigins` 85–178, `CompleteImplementationOrigins` 180–391 | Specialization and override headers (Q1). |
| `Binding.RawOrigins.Written.cs` | `WrittenRawOrigin` 15–43, `FailOrigin` 45–49 | The owning mark `{own}`. |
| `OriginKind.ConstraintSet` (`Origins.Model.cs:45`) | Two producers: `OmittedOrigin` 884, and since R7-M529 a Closure's inferred result (`FixedResultOrigin`, `ClosureResults.cs:182`) | The kind stays. Its first producer becomes an unwritten slot or an otherwise unused declaration of a Constraint. |
| The quantified list `FunctionKoto.Origins` | Writers: `DiscoverOriginNames` 775 and 779 (accessors), `ClosureResults` 59, `Closures` 774. Readers: CallSelection 132, CallSelection.Candidates 881, CallSlots 98, ContractMatching 833–917, FunctionTypes 483–634, Origins.Schemas 43 and 48, RequirementItems 31, Startup 217, TestDefinition 60, ValueCalls 558, ClosureResults 41, DocumentationMarkdown 149 | `{origin a}` declarations feed the same list, so its readers do not change. |
| Display | DiagnosticTypes 186, 334, 342, 371; Diagnostics 105; OriginDiagnostics 108–113, 147–149; `TypeSemanticsKoto.WriteOriginTo`; HoverBuilder 208–231, 336; HoverBuilder.Headers 31, 171 | `{slot: origin}`, `ref{a}/T`, `raw{own}/T`. The HOVER contract is checked. |
| Diagnostics | `DiagnosticCode.tinyhand` 18–88 (14 Origin syntax codes); `SyntaxForm.cs` 229, 265; `DiagnosticRequirement.tinyhand` 154, 158, 293, 345 | The old forms' codes go. Each new error first maps onto an existing code with the same meaning; a new code follows DIAGNOSTICS rule 2. |
| VS Code extension | `kimi.tmLanguage.json` (179, 186), `grammar.test.ts` | Braces with `origin`, `own` and `_`; `during` goes. The test reads `docs/spec` and every `.kimi` file, so it lands with them. |

`BindingFailure` is gone (R7-E5). Its successor `BindingRequirement` has 94 members of an allowed 94 (COMPILER_ARCHITECTURE, Closed vocabularies), so a new requirement needs the owner's approval; the units use the existing ones (`Binding.InvalidOrigin`, `Binding.MissingOrigin`, `Binding.Duplicate`) and the `Syntax.` forms.

### 10.3. Tests and other corpora

| `tests/xUnitTest` | r2's base | `cd6bcd1430` | Factor |
| --- | --- | --- | --- |
| Syntactic `during` | 24,825 | 67,783 in 439 files, 312 classes | 2.7 |
| Binding sets | 983 | 5,594 | 5.7 |
| Relations | 2,407 | 9,772 | 4.1 |
| Headers (multi-slot) | 1,659 (225) | 4,502 (719) | 2.7 (3.2) |
| Family declarations and applications | 414 + 326 | 625 + 906 | 2.1 |

- **Growth.** The tests gained about 3,400 `during` a day from 12-12 to 12-24.
- **Fragments.** 21,762 literals hold old notation. 8,638 of them are fragments, concatenated with `+` or with an interpolation hole; 6,391 fragments need a name, a set or a relation to be resolved.
- **Expectations about the source.** 1,526 expectations carry `line:column`, and 1,270 quote old syntax as their anchor.
- **Classes, not files.** A test class spreads over up to 37 partial files that share `private const string` fragments. Seven classes hold more than 2,500 `during` each: CallOriginRelationTest 9,330, MirBorrowsTest 8,546, LocalRegionInferenceTest 5,935, MirOriginsTest 5,632, ClosureResultOriginTest 5,320, ResultPremiseTest 5,127, RetentionTest 3,103.

| Other corpus | Files | `during` | Handling |
| --- | --- | --- | --- |
| `docs/spec` blocks | 13 | 438 in 104 blocks | OB-S1 to OB-S8 |
| `tests/Soundness` (the leak generator, R7-M394) | 7 | 501; 40 sets, 36 headers | By hand (OB-C2): it composes programs from table rows |
| `src/Kimi/Library` | 14 | 193 | OB-C1 |
| `tests/diagnostics` | 3 | 101; `spec-cases.json` has 76 cases with 109 variants, and 30 of its keys quote `during` | The tool's JSON driver, then OB-C5 |
| `tests/milestones`, `tests/mir`, `docs/examples` (`.kimi`) | 20 | 36, 29, 1 | The tool's file driver |
| `tests/Workloads` (C#, linked into `xUnitTest` and `Benchmark`) | 3 | 42 | As the tests: recorded, converted and projected onto the literals |
| `src/Benchmark` (`BindingBenchmark.cs`, `ParseBenchmark.cs`) | 2 | 5, one set | By hand (OB-C5): no test runs them, and the text is built with `StringBuilder` |
| The A5 oracle's programs (`artifacts/verify/g216a-oracle/progs`, untracked) | 1,719 of 1,767 | — | The tool's file driver (OB-C6), or the oracle compiles nothing afterwards |
| Twin corpora and `known` lists under `artifacts/units/` | — | — | The lists that a standing gate reads: at the landing (OB-D3). The others (more than 700,000 `.kimi` files): on demand by the tool, which stays available until the last unit that needs it closes |

SPEC examples are test inputs: `HirColumnsTest` binds every `kimi` block of `docs/spec`, and `VerifiedSpecExampleTest`, `MirCensusTest`, `MirBorrowsTest`, `OriginRowsTest`, `HirFormsTest`, `DiagnosticSnapshotTest` and `AbstractCallReachTest` read SPEC cases. A SPEC revision therefore needs a Session.

### 10.4. Why dev should not accept both notations at once

r2 staged the change so that dev accepted both notations for a while. Two spellings change their meaning, so one program text cannot have both:

1. **A Type name's last braces.** `View<i32>{k}` names a fresh binding set today and is an error when `k` is visible. In the new notation it references `k` and is an error when `k` is not visible.
2. **An associated Type's braces** (new in r3). `O.X{k}` with a nested Type `X` is accepted today as a set, and `Self.X{k}` with a family `X` has the same syntax. dev registers the set from the syntax, before any name is bound: `func next(self: uniq/Self during step) -> Option<Self.X{step}>` gives `InvalidOriginBinding_Kd` at `during step`, since `{step}` became a set.

Every other new form is rejected today with a syntax record in every position, whether its name is visible or not. In particular, ungrouped qualifier braces (`Cursor{y}.Item`, `Cursor{r}.init(r)`) have no old meaning. That settles r2's open question OB-G0a. Two texts are accepted today and become errors: a set named `own`, and a slot named `origin` (`struct S {origin}`).

Choosing a meaning by whether a name resolves would be a try-then-fallback (AGENTS, symptom fixes), and §2 #2 and #3 fix the meaning by syntax. So coexistence needs a fixed switch point per spelling, sets removed from the corpus before it, and a second conversion after it. §14.1 compares that with one converted landing.

### 10.5. Timing

- §2 #18: the implementation follows R7's exit, which was on 2026-12-25 (DECISIONS R7-M669); R9 ended on 2026-12-26 (R9-M42). The owner's order of 2026-12-26 starts the work now (Q5, §2 #35). It is a plan of `docs/implementing`, so its units go before PLAN's items (DECISIONS Q42), and Q44 ("nothing new begins") does not hold for it.
- The stage ledger is closed, and a `[Transitional]` mark names a PLAN row; the trunk's old forms carry none, since they never reach dev.

## 11. Acceptance table

| # | Program | Result |
| --- | --- | --- |
| 1 | `func f(x: ref/i32) -> ref{x}/i32` | Accepted |
| 2 | `func f(x: ref/i32) -> ref{y}/i32` | Rejected: unknown name `y` |
| 3 | `func empty<T>() -> Slice<T>{origin s}` | Accepted (the caller chooses `s`) |
| 4 | `func f(x: ref{origin a}/i32, y: ref{origin a}/i32)` | Rejected: `a` declared twice |
| 5 | `func f(x: ref{a}/i32, y: ref{origin a}/i32)` | Accepted (within one signature a reference may precede the declaration) |
| 6 | `ref/T{a}` (`T` a Type parameter) | Rejected: `T` has no slot |
| 7 | `ref{a}/Slice<T>{s}` | Accepted |
| 8 | `ref{a, b}/T`, `ref{}/T`, `owner{a}/T`, `Foo<T>{a}/U` | Rejected |
| 9 | `Pair{x, y}` | Rejected: several slots are given by name |
| 10 | `Pair{a: x}` (a parameter position) | Accepted (`b` is completed by elision) |
| 11 | `Pair{a: x, a: y}` | Rejected: repeated slot |
| 12 | `Pair{c: x}`, `Pair{x, b: y}` | Rejected: unknown slot name; positional and named entries mixed |
| 13 | `Slice<T>{source: a}`, `Slice<T>{a, b}` | Rejected: a single slot takes one unnamed entry |
| 14 | `func both(x: ref/i32, y: ref/i32) -> Join{left: x and y, right: x and y}` | Accepted (the same default written for both result slots) |
| 15 | `associate C.LentItem{_} is Item` | Accepted |
| 16 | `associate C.LentItem{origin s} is Item` | Rejected: an unused parameter is `_` |
| 17 | `associate LentItem{step}` (a reference in a declaration's braces) | Rejected: a declaration's braces hold only `origin` declarations |
| 18 | `Self.LentItem{_}`, `Self.LentItem` | Rejected: an application needs every argument |
| 19 | `Self.Item{a}` (`Item` without Origin parameters) | Rejected |
| 20 | `associate Item is Cursor{origin k}` + `origin k == at` | Accepted (declared on the right-hand side, related by a clause) |
| 21 | `let t: (Cursor{origin k}, i32) = make()` | Accepted |
| 22 | A Field `let v: View<T>{origin k}` | Rejected: a Field declares no Origin |
| 23 | An accessor `get(self: ref{origin a}/Self) -> ref{a}/T` | Accepted (an explicit accessor is a named callable) |
| 24 | `T.(Source).Item is Pair{a: y}.Item` | Accepted (`b` is quantified) |
| 25 | `T.(Source).Item is Pair.Item` | Rejected: a Constraint's Type needs complete information (as today) |
| 26 | `x@ref{a}/T`, `x@(ref{a}/T)` | Rejected: an Origin on the outer layer |
| 27 | `saved@ref{a}/T?`, `saved@(ref{a}/T?)` | Accepted (after Optional expansion, an annotation of the Option's payload) |
| 28 | `q@raw{r}/U` | Rejected: a raw layer states no Origin (SPEC §13.5.1, DECISIONS R7-M235; r1 accepted it) |
| 29 | `x@Self.LentItem{a}`, for example `1@S.(Lending).LentItem{a}` where `S`'s `LentItem` is `i32` | Accepted (a family's Origin parameters are written on the Core; no grouping). Where `LentItem` is `ref{step}/i32`, dev gives `Unsupported_Kd` in the old form, and the limit stays |
| 30 | `d@objref/Base{static}`, `q@raw/Cursor{a}` | Accepted (Q4 (A)); the slot must fit the operand. r2 rejected them, although dev needs the first where it is returned or passed (PLAN G203 (1)) |
| 31 | `x@s{a}/T` | Rejected: an Origin on the outer layer (no division) |
| 32 | `let d = Cursor{r}.init(r)`, `Outer{a}.helper()` | Accepted (expressions take references only). dev answers the second's old form, a static member of a bound qualifier, with `Unsupported_Kd` (DIAGNOSTICS:174); that limit stays and is a STATUS note |
| 33 | `let d = Cursor{origin k}.init(r)` | Rejected: an expression declares nothing |
| 34 | `f{a}(x)`, `value{a}.field` | Rejected: braces on a segment that denotes no Type |
| 35 | `{origin origin}`, a value `origin` referenced as `{origin}` | Rejected |
| 36 | `struct S {a}` | Rejected: a header writes `origin a` |
| 37 | `ref/T during a`, `Self.LentItem(step)` | Rejected: syntax error (old syntax) |
| 38 | `associate Item is Cursor{origin k}` (a specification; `k` related by nothing) | Rejected: a hidden Origin |
| 38a | `associate Item is Cursor{origin k}` in a Contract's declaration, `k` related by nothing or by `outlives` alone | Accepted: `k` stands for every choice. dev refuses the old form with `MissingOriginBinding_Kd`, so the row carries a PLAN number until a unit builds it |
| 39 | An alias with an `origin` clause | Rejected: syntax error (aliases take no clauses) |
| 40 | A Field `let data: raw{own}/u8`, a Field `pair: (raw{own}/u8, i32)` | Accepted (the owning mark, SPEC §5.7, O-626) |
| 41 | `func f(p: raw{own}/u8)`, `let p: raw{own}/u8 = q` (a local) | Rejected: the owning mark only in the inline storage of a struct or enum |
| 42 | `ref{own}/T`, `Slice<T>{own}`, `{origin own}` | Rejected: `own` is the owning mark, no Origin |
| 43 | `raw{a}/T`, `raw{self}/T` | Rejected: a raw layer states no Origin, and its only entry is `own` |
| 44 | `raw/ref{a}/T` | Accepted (the inner borrow's Origin) |
| 45 | `func f(cb: (ref{origin a}/i32) -> i32, v: ref{a}/i32)` | Accepted: `a` is one Origin of `f`, fixed for every call of `cb` |
| 46 | `cb: (Pair{a: x}) -> i32`, called with two values of different `b` | Accepted: `b` is new for each call |
| 47 | `func [] (c: Cursor{origin k}) -> i32 => 0` | Rejected: an anonymous function declares none |
| 48 | `func [n] (c: Cursor{k}, …)` after `let h: Option<Cursor{origin k}> = .None` | Accepted |
| 49 | `Self is Outer{q}.K`, `T is Outer{y}.K`, `T.(Outer{y}.K).Item` | Accepted (a Contract nested in an Origin-bearing Container) |
| 50 | `Self is Outer.K` (`o` unwritten), `T is K{a}` | Rejected: a Contract reference needs a complete Origin contract; a Contract declares no slots |
| 51 | `Outer{x}.E.Some(x)`; `View<i32>{a}.Some(x)` | Accepted; rejected |
| 52 | `g1` and `g2` of §5.8, called with `r: ref/i32` and `T.Item` = `ref{r}/i32` | Both accepted (Q3 (b)). Today only `g1`'s form can be called |
| 53 | `T.(Source).Item is Cursor{origin j}.Item`, `j` used nowhere else | Quantified over every choice, as today |
| 53a | In `struct S<T>` with `T.(Source).Item is Cursor{origin j}.Item`: a member `func m(self: ref/Self, x: ref{j}/i32) -> ref{j}/i32 => x` | Accepted as a declaration; `j` keeps quantifying every choice (Q3 concerns only a function's own Constraint) |
| 53b | `F is Callable<(ref{origin k}/i32) -> i32>`, `k` used nowhere else; the body calls `f(x)` | The Constraint is accepted; the call is rejected (`x outlives k` is not proven) |
| 54 | `specialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref{x}/i32`, with any occurrence of `x` omitted, or a body that names `x` | Accepted (Q1 (b)) |
| 55 | `specialize func pick<i32>(a: ref{origin x}/i32, …)` | Rejected: it would hide the inherited `x` (Q1 (b)) |
| 56 | In a default, with a later parameter `z`: `Cursor{origin z}`; `Cursor{z}` | Both rejected: a repeated name; a reference to a later parameter |
| 57 | `: Base{origin b}`; `: Base{b}` with `b` a header slot | Rejected; accepted |
| 58 | `let s: ref{origin j}/i32`, then `s = x` | Accepted: inferred from the assignment (SPEC §15.4.4). Needs PLAN G2976 in the compiler |
| 59 | `uniq{static}/T`; `s{static}/T` for a pair binder `s` | Rejected; accepted |
| 60 | `Outer.Inner{y}` where only `Outer` declares a slot; `Outer{y}.Inner` | Rejected; accepted |
| 61 | `associate View{_, _} is i32` | Accepted |
| 62 | A Property `computed first: Option<ref{self}/T>` | Accepted (references only) |
| 63 | `contract P: Outer{static}.K` | Accepted by SPEC (§6.17, 06:158). dev refuses its old form with `InvalidConstraint_Kd` (§7.9), so the row carries that PLAN number until it closes |
| 64 | `let f: (Cursor{origin k}, ref{k}/i32) -> ref{k}/i32 = …`; `let z = f(c, y@ref)`; a write to `y` while `z` is used | Rejected: `ComparisonLoanConflict_Kd`, as today (all occurrences of `k` in the callable's Type are one Origin) |

Rows 46 and the omitted nested Origins of §5.11's `perCall` follow SPEC's words of 2026-12-22 (O-1105, O-1106). The compiler still refuses some of these forms in either notation: an omitted Origin nested in an input (PLAN G2963), in a Function Type or `Callable` (G2974), and a local without an initializer (G2976). Their rows carry the PLAN number until those rows close; the notation does not wait for them.

## 12. Out of scope

- Strengthening elision (the Fable 5.2 review's option 1(a), "complete a single-slot Type's Field elision", and option 1(b), "result elision from aggregate inputs"). A separate proposal.
- Extending projection from a value into Fields or Tuple elements (`t.0.at`). A local `{origin k}` writes it instead.
- SPECJ and GUIDE updates and the proposal file. They wait for the owner's instruction.

## 13. Readings relied on

Applying the decisions needed the readings below. Readings 1–7 come from the first version, 8–13 from the responses to its reviews, 14–18 from the checks against dev in r2 and r3. The owner approved 1–13 (§2 #27, #28) as they stood in r1. r3 restates 3, 6, 8, 10 and 13, marked "restated", because the SPEC rule or the fact each cites has changed; the owner approved them as restated on 2026-12-25 (Q4, Q6), and with them 14 (Q1) and 15 (Q3). 16 to 18 apply decisions and SPEC rules that already stand; the owner was not asked about them.

1. **Unwritten slots in a Constraint (#21):** only a slot that written named braces leave unwritten is quantified. A Type written without braces still needs complete information, as today (§11 #25).
2. **Unused parameters (#19):** a specification parameter that its right-hand side and clauses do not use must be `_` (naming it and not using it is an error, §11 #16), so that there is one form.
3. **Adaptation (#23), restated (Q4):** as today, the outer chain is judged after Optional expansion. `saved@ref{a}/T?` can be written without grouping as an annotation of the Option's payload. `during` needed grouping only for a syntactic reason, the ambiguous end of `during`, which braces do not have. "The outer chain" is the Semantics chain. r1 and r2 counted the slots of the Core or View Target as part of it, "as today"; today they may be written there, and for an object target they must be in a returned value or an argument (PLAN G203 (1)).
4. **Expressions (#16):** expression braces are a postfix element (PostfixSuffix), like Type arguments, and bind to the preceding segment (`Outer{a}.helper()`). They take over today's `BoundContainerExpression`. Name resolution checks that the segment denotes a Type (otherwise a located error). Name resolution never moves the target, so this agrees with #2.
5. **The name `origin` (#14):** besides declaring an Origin named `origin`, referencing a value named `origin` as an Origin is forbidden, so that `origin` inside braces always begins a declaration.
6. **Local declarations (#11), restated (Q6):** a declared Origin of a local is inferred like an omitted one: from its initializer, or, without one, from the assignments that initialize it (SPEC §15.4.4 since O-1106 (5)). r1 required an equality or an established proof there, by the rule that SPEC had then.
7. **Contract comparison (#10):** a struct header's order stops being API. An associated Type's Origin parameter order stays API, since parameters correspond by position.
8. **Family application in Adaptation (review 1, critical 1), restated (Q4):** #23's "not on the outer chain" covers only braces that give a layer's Origin. A family is never inferred, so its Origin parameters may be written on the Core's last segment (as today's `x@(Self.Item(a))` is valid; `x@Self.LentItem{a}` in the new notation).
9. **Declarations on an associated Type's right-hand side (review 1, major 5):** an associated Type's declaration or specification may write `{origin x}` on its right-hand side or formation Type, visible in that declaration and its clauses (taking over today's associated-specification set row). #12's list did not name this position. A declaration related by nothing is quantified in a Contract's declaration and is a hidden Origin, an error, in a conforming Type's specification (§11 #38).
10. **Equality between result slots (review 1, major 2), restated (Q6):** §15.4.1's rule that "a class of unresolved result slots receives one default" is removed, since without sets nothing can write such a class. To give slots the same default, write the default of §15.4.3: with a borrowed receiver its outer Origin alone, `Join{left: self, right: self}` (the owner's O-1113, question 2 (A)), otherwise the meet of the direct borrowed inputs, `Join{left: x and y, right: x and y}`.
11. **Alias clauses (review 2, minor):** aliases appear only at the head of the source, and the only visible Origin is `static` (set naming is gone). Their attached OriginClauses could state only tautologies, so they are removed (F.6's AliasDeclaration, the row in §15.3.3's table, §15.4.4's last sentence; §6.14, §6.17).
12. **Accessors and Property requirements (review 1, critical 2):** explicit accessors, function requirements and Property requirements are "named callables" under #12, and may declare `{origin a}` in their signatures.
13. **Sets inside expressions (review 1, critical 2), restated (Q6):** today a set named in an initializer belongs to the local's declaration, and one named in any other expression of a body to that expression's statement (SPEC §15.3.4's table, §15.4.4). Expressions declare nothing in the new notation (#16), so a local's annotation declares the Origin (`let c: Outer<T>{origin o}.Inner<U> = …`). For a Closure's header the Closure's own local must stay unannotated, since a common Function Type needs an Owned environment; a helper local declares the Origin (§4.6). A Type in any other expression gets no helper: its value is bound first by a `let` whose annotation declares the Origin, which gives the verdict of the owner's O-1263 (A) and O-1267 (A). Such a statement needs one more local. In the four Closure shapes that the review ran (a conflict, two calls, a returned value, a value passed on), both forms gave the same verdict. A Closure returned from a Closure is open: there the set form faults today's compiler and the helper form is refused, so the tool lists that shape (§14.2 rule 8).
14. **Specialization and override headers (r2, restated in r3; Q1 (b)):** SPEC §8.13.2 as revised by the owner's O-988 puts the inherited Origin names in scope, so a header references them (`ref{x}/i32`), may omit any occurrence, and declares none.
15. **An Origin declared in a function's Constraint (r3; Q3 (b)):** where that function's own input or result names it, it is an Origin of the signature, caller-chosen, wherever `origin` stands. Every other Origin declared in a Constraint that no relation of its declaration equates with another quantifies every choice that its relations allow (today's rule for a set, DECISIONS BU-100, R7-M710), one that a struct's Constraint or a `when` list declares included, even where a member's signature names it.
16. **Nested signatures (r3; #10 and #12 applied to SPEC §15.3.4 as revised by O-1105, O-1106 and O-1107):** a slot that braces leave unwritten in the input of a Function Type, a Callable or an anonymous function is omitted, so it is a per-call Origin. An Origin declared inside a Function Type belongs to the enclosing declaration and is fixed. The second is new: today such a name must be a set or an outer Origin.
17. **Contract references (r3; #2 and #22 applied):** a Container before a Contract's name takes braces, as a qualifier does. r2 forbade them, which made a Contract nested in an Origin-bearing Container unnameable.
18. **Names in a default (r3; SPEC §7.2.3, DECISIONS BU-298):** the name rule covers declarations. `{origin z}` repeats a later parameter `z`; `{z}` references it, which a default cannot.

## 14. Implementation plan

### 14.1. Approach: tool first, one converted landing

The compiler, the SPEC, the library, the tests and every other corpus change notation in **one landing**, built on a trunk branch. A migration tool generates the corpus conversion, so it can be made again whenever dev moves. This replaces r2's staged migration (Q2 (A)).

| | One converted landing (chosen, Q2 (A)) | r2's staged migration (Q2 (B)) |
| --- | --- | --- |
| Meaning of a spelling on dev | One at every commit | Two spellings switch meaning on dev (§10.4) |
| Conversions of a test file | One, generated again at each refresh | Two: sets first, then the rest |
| Units | 50, plus the hand-site units | About 118: r2's 69, with its B1 and C2 batches re-counted at today's size (38 and 28 instead of 7 and 10) |
| Windows | One, for the whole trunk | 19 to 26 by r2's count, more at today's size |
| AGENTS: a revision updates "chapters, examples, tests and milestone programs together" | Met | Needs an exception |
| SPEC examples | Checked throughout | 40 of the 109 variants in `spec-cases.json` unchecked during the transition |
| Old notation written meanwhile | Converted by the next refresh | Adds to the last stage (about 3,400 `during` a day) |
| Main risk | One large landing is hard to bisect | Long coexistence, a mode field (`Spelling`) for what 27 sites read today (10 of `BindingSetName`, 17 of the set tables) |

The risk of the one landing is met in three ways: every compiler unit is reviewed on its own on the trunk; the conversion is generated and checked by text equality, not by reading; and the old compiler judges every old program beside the new compiler's judgment of the converted one (§14.4). There are precedents: DECISIONS Q29 (O-639 (e) through `claude/f-o639-trunk`), and W-642, rule R in one landing.

Constraints that hold for every unit:

- Its design phase and its implementation phase each fit in one hour of working time (DECISIONS Q12). A unit that does not fit is split before it starts.
- It has one owning component. Edits in other files are listed in its work.
- It is done once from zero; every repair after that is its difference only (DECISIONS Q33). Its prototype's head runs the whole suite before its design is accepted (Q31 rule 5); on the trunk that is the converted suite (§14.3).
- A unit that moves acceptance has its coverage rows from §11 before its prototype.
- Every build, test and probe runs through `quiet_guard.py`; class sets and whole suites are heavy runs, four on the machine for all sessions. Worktrees are `temp/worktrees/f-ob-<unit>`. Nobody waits for a long check (WORKFLOW, Long checks; DECISIONS Q43): the agent commits, writes the rest as one script and hands back; its session runs it.
- Progress stands in `docs/implementing/README.md` alone, and this text does not change once it is saved there (DECISIONS Q42). What a unit renews (OB-G1's map and counts, the sizes, the list of hand sites) goes to `artifacts/units/ob/`. A defect found on the way is a PLAN row.
- The labels of §11's rows, and of every program a claim rests on, come from the Front's standing blind reader, who reads the trunk's SPEC text; so OB-S1, OB-S2 and OB-S4 join the trunk before OB-N4's prototype starts.
- MIR does not change anywhere in this plan.

**Exceptions that Q2 (A) includes** (the owner's word of 2026-12-25; the DECISIONS entry records them): the trunk lands as one unit with several acceptance movers of one area; the A5 oracle and the Middle's consent (DECISIONS Q23) run once, for the trunk as one unit, at OB-D1; and the trunk's rules, which are those of DECISIONS Q29, whose own term ended with O-639 (e), are adopted anew.

### 14.2. The migration tool

**What it is.** Tooling on a pushed branch, `tool/origin-brace-migration`, owned by the Front. It is never merged (§2 #25). It is built on the **reference compiler**: the compiler of the dev commit that the trunk last merged, in its own worktree. It reads old notation with that compiler's parser and Binding, so it never guesses a target or a set.

**How it converts the tests.**

1. *Record.* On the tool branch, a marked copy of the test sources wraps each program literal in private-use characters that carry the literal's id. A hook at the private `Kotonoha.Add`, which `AddSource` and `AddSources` both call, and at `CodeContext.Parse` strips the marks and records each assembled source with its test and the map from its text to the literals. The whole suite runs once in this mode, for the record only. Where a test changed the text between two marks, the map follows a uniform change of indentation (29 lines use `Replace("\n", "\n    ")`) and lists any other. A test whose behavior depends on the marks (a computed length, an `IndexOf`) shows as a difference and is listed. So are the seven files with old notation that start a process, whose sources the hook does not see (CheckJsonOutputTest, MirBuildTest, NativeToolchainTest, TataraCommandNativeTest, TataraCommandTest, TataraExecutorTest, TypeHeightLimitTest).
2. *Convert.* Each recorded source is converted as a whole program, by the rules below, into span edits on its text.
3. *Project.* The edits go back to the literals that contributed the text (Roslyn, `Microsoft.CodeAnalysis.CSharp` 4.14.0, which `xUnitTest.csproj` references). A literal that several programs share gets the edit on which they agree; where they disagree it is listed.
4. *Expectations.* The same maps rewrite `line:column` and quoted anchors.
5. *Override.* Every change of a generated file that the rules do not make is an entry in the tool's override file, never an edit of the file: a literal (class, member, old text, new text), an expectation (the same key), a retired test or row, or C# code outside a literal (file, member, old text, new text). So a refresh keeps the hand work. A unit that changes a Koto or Binding member which a generated test file reads writes the last kind in its own commit; an entry whose old text dev no longer holds stops the generator and is listed.

**Rules.**

1. A layer's `during` moves into braces after its Semantics word; a Type's `during` into braces after the segment that declares the slot (`Outer.Inner during y` → `Outer{y}.Inner`).
2. An implicitly introduced name is declared at its first occurrence outside an intersection (`{origin a}`) and referenced elsewhere. Names that stand only in one intersection (`func pk(x: ref/u8 during (a and b))`, at most 25 signatures) become one declared name; any other such case is listed. Tests keep their names this way, so Origin kinds, displayed names and records stay. The library, SPEC, milestones and examples prefer value names (§6.16).
3. In a specialization or override header every name becomes a reference (Q1).
4. A set slot related by `==` to a visible Origin becomes a reference to it. Slots of one set related to each other in an input become one declared name. A slot related by `outlives` becomes a declaration plus the relation.
5. A set in a result: without relations and not named by an input, its braces go (elision as today); one that an input names (O-1260 (A)) is written as that value, or declared at the input (§4.6); with only `==` between its own slots, it is written as §15.4.3's default (a borrowed receiver's Origin alone, else the meet of the direct borrowed inputs); where there is no default, the site is listed.
6. A set inside a Function Type or a Callable fixes every slot, so each slot without a relation is declared (`b: origin b`), never left unwritten.
7. Set projections (`k.at`) become the name that the slot received.
8. A set in a local's annotation, or a slot of the local's own Type named in its initializer, becomes a declaration in the annotation, at the set's own occurrence. One in a Closure's header or in another expression, a part of an initializer included, is listed (§4.6 gives the helper local or the local for the value; a Closure returned from a Closure needs its own look, §13 reading 13).
9. A slot on an adaptation target's Core moves into braces on its name (Q4).
10. Family parentheses become braces, with `{_}` where a specification does not use a parameter. Header names gain `origin`. Alias clauses go.
11. A name `own` or `origin` is renamed (LocalRegionInferenceTest.WellFormed uses `own` as a set name).
12. In `$"…"` strings, braces are escaped; interpolation holes stay opaque.

**Files.** `.kimi` files, JSON strings and the oracle's programs go through steps 2 and 3 as whole texts. For Markdown `kimi` blocks the tool only proposes a conversion to the S units.

| Generated (the generator owns them; changed only by overrides) | Converted once on the trunk, then merged normally |
| --- | --- |
| `tests/xUnitTest/**/*.cs` and `tests/Workloads/*.cs` (linked into `xUnitTest`) with old notation; `tests/diagnostics/*.json`; the `.kimi` files of `tests/milestones`, `tests/mir` and `docs/examples` | `docs/**` but `examples`; `src/Kimi/Library`; `tests/Soundness`; the C# files of `src/Benchmark`; `src/kimi-ext`; the compiler |

What dev adds to a file of the second column in the old notation is converted by that file's unit owner in the merge.

### 14.3. The trunk

- Branch `claude/f-ob-trunk`, moved forward by merge only, never rewritten or force-pushed (as DECISIONS Q29).
- Its first commit after a merge of dev is the **generated conversion** of dev's corpora: the tool commit and the override file are named in it. When dev moves, the trunk merges dev, takes dev's version of every generated file (§14.2), and generates again.
- **The library binds at every step.** A program is bound only over a library that binds, and the library is written in the old notation until OB-C1. So the trunk's parser keeps the old forms that do not collide (`during`, family parentheses, bare headers, grouped `during` qualifiers) until OB-N16 and OB-N17 remove them. Binding sets collide (§10.4) and end at OB-N2; the library's one set, `Formatting.kimi:60–61`, becomes `-> WriteWindow during self.source` there, which binds the same on `cd6bcd1430`. This coexistence is on the trunk only, never on dev, and no spelling has two meanings.
- A compiler or document unit joins after its own review and checks. A fix to a joined unit is a new commit of that unit.
- New rows of the units go into new partial files of the classes that own the feature (`<Class>.OriginBraces.cs`), so a refresh never overwrites them (VERIFICATION, Writing tests).
- **Progress** is the pass count of the converted suite on the trunk's head, from the tool's dry run on. It must not fall when a unit joins; each unit's commit gives it. Two groups of tests stay out of the count, by name: those that read SPEC blocks, until OB-C5, and the old-syntax tests, until OB-C3 and OB-C4. A unit that joins before the dry run (OB-N1 to about OB-N3) runs dev's suite instead, from OB-N2 on without the programs that hold a set, and the converted suite as soon as it exists. The "whole suite" of DECISIONS Q31 rule 5 is this suite.

### 14.4. The check of the conversion

For each recorded program `P` of a test, with `C(P)` its conversion:

1. **Text** (OB-T10). The converted tests are recorded again. The source each test now assembles equals `C(P)`, byte for byte. This needs no normalization and proves the projection.
2. **Contracts** (OB-T11). The reference compiler on `P` and the trunk's compiler on `C(P)` print every declaration's Types with their Origins, and its Origin relations; the prints are equal up to renaming: quantified Origins are numbered by their first occurrence, and `static`, projections, meets and relations are compared as written. An Origin's kind, binder and slot are left out, since a set's slot in an input is an `Input` Origin of its occurrence today and the declared name that replaces it a `Parameter` Origin of the function (`Binding.Origins.Schemas.cs:104`). `SemanticSnapshotTest`'s printer is the starting point. Without this step a dropped relation would pass: programs with and without `origin s.a outlives s.b` gave the same acceptance and records, and IR carries no Origins by design (§3.8).
3. **Judgment** (OB-T11). Both compilers agree on acceptance and on each record's code, position and related positions, after the position map. Displayed Type text is left out here; the display rows of OB-N15 check it.
4. **Generated code** (OB-T11). Fixture IR is equal after the position map (IR embeds source positions in its `__kimi_location` constants).

**Intended moves.** Only one conversion changes a contract on purpose: a function whose own input or result names a slot of a set that its own Constraint names (`x: ref/i32 during k.at` with `Cursor{k}` in the Constraint). Under Q3 (b) that Origin becomes the signature's, so calls that dev rejects are accepted. T's dry run lists these programs by name, each labelled from the revised SPEC. Any other difference is a defect of the tool or of a unit; nobody edits an expectation to remove it.

The kit catches a seeded fault of each rule in each step that can see it, before it is trusted, and has one independent review, because it is the oracle for every generated file.

### 14.5. Units

Columns: **Class** Major or Minor, with AM (moves acceptance), Rec (records only), Doc, Test or Tool. **Est.** is minutes for design / implementation. "Rows" are §11's.

**G — Start**

| ID | Owner | Class | Work | Done when | Est. | After |
| --- | --- | --- | --- | --- | --- | --- |
| OB-G1 | Front | Minor, Doc | Renew §10.2's map and §10.3's counts on the start commit with the published scripts. Run §11's old counterparts on it. Check that PLAN G203 (1), G2963, G2974 and G2976 stand as §11 says. | The notes list every component with its file, lines and unit. A unit expected over 60 minutes is split. (Done in the review of 2026-12-26, `artifacts/units/plan-ob/review-w690-plan.md` section 1; renewed at the start commit.) | 50 / – | – |
| OB-G2 | Coordinator | Minor, Doc | Draft the DECISIONS entry (§7.1) with the trunk's rules and the exceptions of Q2 (A). Create the trunk at the dev commit of a closed window, whose Session stands for it, and the reference worktree. Record the trunk in `docs/implementing/README.md`. | The entry is ready; the trunk stands at that commit. | 35 / – | G1 |

**T — Tool (tool branch)**

| ID | Owner | Class | Work | Done when | Est. | After |
| --- | --- | --- | --- | --- | --- | --- |
| OB-T1 | Tool | Major, Tool | Recorder: marks, the hook at the two entry points, the map from text to literals. | The recorded texts without marks equal those of an unmarked run. Tests that react to marks are listed. | 45 / 60 | G2 |
| OB-T2 | Tool | Minor, Tool | Span edits on the original text: no overlap, comments and layout kept, old→new position map. | Golden tests; the map round-trips. | 30 / 50 | G2 |
| OB-T3 | Tool | Minor, Tool | Syntactic rules 1, 9, 10 and 12, nested layers and inherited slots included. | A golden test per form and per nesting. | 35 / 55 | T2 |
| OB-T4 | Tool | Minor, Tool | Name rules 2, 3 and 11, with the reference compiler's Binding; the value-name mode for the library and SPEC. | Golden tests per rule and for clashes with visible names. | 40 / 55 | T3 |
| OB-T5 | Tool | Minor, Tool | Sets in inputs, storage, Constraints, `when` lists, Function Types, bases and aliases (rules 4 and 6). | A golden test per position. | 45 / 60 | T4 |
| OB-T6 | Tool | Minor, Tool | Sets in results, locals and initializers, projections, and the list of expression sites (rules 5, 7 and 8). | Golden tests, both defaults of rule 5 included. | 45 / 60 | T4 |
| OB-T7 | Tool | Major, Tool | Projection onto C# literals (step 3), with every literal kind: regular, verbatim, raw, `$` and `$$`. | Unchanged literals are byte-identical. A dry run lists the disagreeing literals per class. | 45 / 60 | T1, T3 |
| OB-T8 | Tool | Minor, Tool | Expectations: `line:column` and quoted anchors (step 4). | The 1,526 and 1,270 known cases are rewritten or listed. | 35 / 55 | T7 |
| OB-T9 | Tool | Minor, Tool | File drivers: `.kimi`, JSON (with `spec-cases`' `Anchor`, `Line`, `Prelude` and `Uncomment` keys), Markdown, oracle programs. | Driver golden tests. | 30 / 50 | T3 |
| OB-T10 | Tool | Minor, Tool | §14.4 step 1, and the override file with its four kinds of entry. | Passes on an empty conversion; catches every seeded projection fault; a refresh keeps every entry. | 35 / 50 | T7 |
| OB-T11 | Tool | Major, Tool | §14.4 steps 2 to 4: the contract print of both compilers, the compared fields, the maps, the list of intended moves. Independent review of the kit. | Catches a seeded fault of each rule, a dropped, added or exchanged relation included. | 45 / 60 | T10, N9 to N13 |
| OB-T12 | Tool | Minor, Tool | Carry: a script for a branch that has merged `ob-last-old`. It records the test classes that the branch changed, converts them and the branch's other generated files, and merges the landed trunk: the converted text for generated files, a normal three-way merge for the rest. It lists hand sites and conflicts. | One branch in progress of each session comes over; its Unit classes give the results they gave before. | 35 / 55 | T9, T10 |

T1 is done only when each helper family's sources appear in the record (`MinimalEmissionTest`, `CompilationTestHelper`, `ScalarEmissionTest`, `DiagnosticCorpus`, `ParseTestHelper`, direct uses).

Exit of T1 to T10: a dry run over all corpora. Its list of hand sites per class replaces the estimate for the H units.

**N — Compiler (trunk)**

A row is accepted by the unit that names it here; the parser units only make its text parse.

| ID | Owner | Class | Work | Done when | Est. | After |
| --- | --- | --- | --- | --- | --- | --- |
| OB-N1 | Syntax | Major, behavior-preserving | One Origin-entry representation in Koto (reference, declaration, `slot: entry`, `_`, `own`, and the old forms' name and set entries), filled by today's parser. The members that Binding and Hover read (`OriginExpression`, `OriginArguments`, `BindingSetName`, `HasOrigin`, …: 35 lines in 18 files; `OriginApplicationKoto`: 32 lines in 16) stay as readers over it. Design review (shared representation). | Diagnostic and semantic snapshots and fixture IR unchanged (VERIFICATION, Behavior-preserving commits). Compile time and allocations measured. | 50 / 60 | G2 |
| OB-N2 | Syntax | Major, AM | The one brace parser: layers, pair binders with their lookahead, a Type name's last braces. Binding sets end; the library's one set is rewritten (§14.3). | Every form of rows 1 to 14 and 40 to 44 parses to its entry; malformed lists are syntax errors. The library binds. | 45 / 60 | N1, T1 |
| OB-N3 | Syntax | Major, AM | Braces in headers, family declarations, specifications and applications, on each path segment, as an expression postfix and in adaptation targets (F.9.4). Files: `Parser.Origins`, `.ContainerReferences`, `.AssociatedTypes`, `.Constraints` (the requirement atom, `AsConstraintSubject`), `.Expressions`, `.PrimaryExpressions`, `.RuntimeTypeTests`, `.Effects`, `.Syntax`. | Every form of rows 15 to 39 and 45 to 64 parses to its entry. | 50 / 60 | N2 |
| OB-N4 | Binding (Origin declarations) | Major, AM | `{origin a}` in signatures, accessors and requirements feeds the quantified list with its three writers. One declaration per scope, references before or after it. Declarations inside Function Types belong to the enclosing declaration. | Rows 3, 4, 5, 23, 35, 45, 56. Call selection's rows unchanged. | 50 / 60 | N3 |
| OB-N5 | Binding (Origin names) | Major, AM | `FindOriginCandidate` and `OriginTargetOf` resolve a brace reference or fail; only an old `during` name still introduces. The walks in `Binding.Constraints` (`NamesEnterBody`, `OriginNameEnters`, `OriginNameWalk`) read entries. The owning mark `{own}`. | Rows 1, 2, 8, 40 to 44, 59. | 45 / 60 | N4 |
| OB-N6 | Binding (schemas) | Minor, AM | `{origin a, origin b}` in struct and enum headers; the header's order is no API. | Row 36's counterpart and header rows; comparison ignores the order. | 25 / 40 | N4 |
| OB-N7 | Binding (Type slots) | Major, AM | `CompleteOrigins` and `BindSchemas`: the single entry, named entries, the segment's own slots; unwritten slots by elision. | Rows 6, 7, 9 to 14, 22, 60, 62. | 45 / 60 | N5, N6 |
| OB-N8 | Binding (completion) | Major, AM | `OmittedOrigin` for an unwritten slot in a Constraint and in a nested signature; declarations in Constraints and `when` lists, and Q3's rule. `ConstraintSet` keeps its second producer. | Rows 24, 25, 46, 52 to 53b. | 50 / 60 | N7 |
| OB-N9 | Binding (associated Types) | Major, AM | Family parameters, `_`, applications, Constraint subjects, declarations on the right-hand side, and the readers in `AssociatedOrigins`, `AssociatedTypes`, `AssociatedFormation`, `ConstraintValidation`, `Types` (427), `ConformanceConditions` (with `.Families`), `OriginClauses`, `AsWritten`, `Contracts`, `OriginPremises`, `OriginProof` and `Indexing`. | Rows 15 to 20, 38, 61. | 50 / 60 | N7 |
| OB-N10 | Binding (Container references) | Major, AM | Braces on qualifiers, Contract references, alias targets, bases and Case references; expression braces take references only and need a segment that denotes a Type. | Rows 32, 33, 34, 49 to 51, 57, 63 (or its PLAN number). | 45 / 55 | N7 |
| OB-N11 | Binding (local Origins) | Major, AM | `{origin k}` in a local's annotation sets `LocalRegion.Named` and is inferred from the initializer or the first assignments; its attached equalities use `SubstituteOriginEqualities` as sets did. | Rows 21, 47, 48, 58 (or its PLAN number), 64. | 50 / 60 | N8 |
| OB-N12 | Binding (inherited contracts) | Major, AM | Specialization and override headers reference inherited names (Q1). | Rows 54, 55 and Q1's programs, for both kinds of header. | 35 / 50 | N5 |
| OB-N13 | Binding (adaptation) | Minor, AM | Outer-chain errors, slots and family applications on the Core (Q4). | Rows 26 to 31. | 30 / 45 | N9 |
| OB-N14 | Binding (Origin declarations) | Major | Delete the set tables (`OriginDeclaration.Sets`, `BindingScope.OriginSets`), `OriginTargetKind.Set`, `RepeatedSet`, `RecordReusedName`'s set arm, `ReportDuplicateBindingSet`, the set arms of `SubstituteOriginEqualities`, and §15.4.1's class of result slots in `CompletePendingOrigins`. The rest of both functions stays. | No reference to the deleted members. The converted suite's pass count does not fall. | 45 / 60 | N8 to N13 |
| OB-N15 | Display (Hover, diagnostics adapter) | Minor, Rec | Types and Origins display in the new spelling. Changed expectations of existing tests are override entries. | Display and Hover tests pass; HOVER agrees. | 30 / 55 | N7 |
| OB-N16 | Syntax | Major, AM | Remove the old forms: the `during` suffix, detached `during`, the `from` repair, family parentheses, bare headers, the grouped qualifier, `BoundContainerExpression`, alias clauses; their 14 syntax codes and two SyntaxForms (DIAGNOSTICS rule 2). | Rows 36, 37 and 39. No `during` token in the parser; no unused code row. | 45 / 60 | C1, N14 |
| OB-N17 | Binding | Minor, behavior-preserving | Remove implicit introduction from `DiscoverOriginNames`, the old entry kinds and the reader members of OB-N1 that no reader uses. | Snapshots unchanged against OB-N16; no reference to the removed members. | 35 / 55 | N16 |

**S — Documents (trunk; the Coordinator edits, each with its independent SPEC review)**

| ID | Chapters | Work | Est. | After |
| --- | --- | --- | --- | --- |
| OB-S1 | 15.1 to 15.3.3, 15.3.5 | §6.2, §6.3 and their §6.17 rows | – / 60 | G2 |
| OB-S2 | 15.3.4, 15.3.6 to 15.4 | §6.4, §6.7, §6.8; the hand conversions of 15:435 to 15:696 | – / 60 | G2 |
| OB-S3 | 15.5 to 15.8 | Examples (about 30 blocks) and the 15:942 row | – / 60 | T9 |
| OB-S4 | 08 | §6.5, §6.10 and the 08 rows | – / 55 | G2 |
| OB-S5 | 02, 03, 04 | §6.1, §6.13 and the 03 and 04 rows | – / 50 | G2 |
| OB-S6 | 05, 13, 14 | §6.9, §6.11 (Q4) | – / 45 | G2 |
| OB-S7 | 01, 06, 07, 09, 10, 11, 12, 18 | §6.6 and the remaining §6.17 rows | – / 60 | G2 |
| OB-S8 | 22, appendices D, E, F | §6.12, §6.14, §6.15 | – / 60 | G2 |
| OB-S9 | SETTLED, STYLE, IMPL 21, LIBRARY, DIAGNOSTICS, STATUS, COMPILER_ARCHITECTURE | §7.2 to §7.7 | – / 55 | N15, N16 |

An S unit is done when §6's texts stand verbatim, no `during`, family parenthesis or bare header is left in its files, and its review is ACCEPT. Whether the blocks bind as their comments say is OB-C5's check, on the finished compiler; a wrong block is a repair of its S unit. OB-S9's IMPL hunk has its own independent review.

**C — Corpora (trunk)**

| ID | Owner | Class | Work | Done when | Est. | After |
| --- | --- | --- | --- | --- | --- | --- |
| OB-C1 | Library (Front implements, Back consents and reviews) | Minor | The library by the tool's value-name mode, read line by line; `Formatting.kimi:229`; the nine `{_}`. | `KimiLibraryShapeTest`, `MirCensusTest` and the semantic snapshot agree after the position map. | – / 60 | T6, N8, N9, N13 |
| OB-C2 | `tests/Soundness` (Back) | Minor, Test | The generator's tables in the new notation. | `recall` and `basic` give the results of dev. | 15 / 60 | N14 |
| OB-C3 | Tests (Front) | Minor, Test | Retire old-syntax tests, part 1: OriginSyntaxDiagnosticTest, BorrowOriginSuffixTest, OriginRecoveryTest (195 rows), as override entries. Each SPEC row they covered maps to a new row. | The coverage map is in the commit. OB-G1 splits the unit if the map shows more than an hour. | 15 / 55 | N16 |
| OB-C4 | Tests (Front) | Minor, Test | Part 2: SingleSlotBindingTest, OriginSyntaxRevisionTest, the set rules of OriginRedesignTest and DuplicateDiagnosticTest, four cases of `syntax.json`, as override entries. | Same. | 15 / 55 | N16 |
| OB-C5 | SPEC examples and the diagnostics corpus (Front) | Minor, Test | The check of every SPEC block and case on the finished compiler. The keys of `spec-cases.json`, `pair-cases.json` and `syntax.json` follow the S units, as override entries. The two files of `src/Benchmark` by hand; the whole solution builds, and both series run once. | `VerifiedSpecExampleTest`, `HirColumnsTest`, `MirCensusTest`, `MirBorrowsTest`, `OriginRowsTest`, `HirFormsTest`, `DiagnosticSnapshotTest` and `AbstractCallReachTest` pass. | 15 / 60 | S1 to S8, N17 |
| OB-C6 | A5 oracle's corpus (Middle) | Minor, Test | The oracle's programs and `known` lists by the file driver; the old copy stays beside the reference compiler. | The oracle, reference on old against trunk on new, reports only the intended moves. | 15 / 45 | T11, N14 |
| OB-C7 | VS Code extension (Front) | Minor | Grammar and tests in the new notation; CHANGELOG and version. | Extension checks pass on the trunk, whose library, SPEC and `.kimi` files are converted. | 15 / 50 | S8, C1, T9 |

**H — Hand sites.** After T's dry run the entries can be written; the run needs OB-N14. One unit per batch of whole test classes with at most about 40 listed sites (40 minutes for the sites, 20 for the run and the report); a class with more is split by its list. Each unit writes override entries only, and its reviewer reads every entry. The number of units is known when T's dry run has listed the sites: H = the number of listed sites divided by 40, rounded up per class group. The bound of 40 is an estimate; the first H unit measures it. Owner of a unit: the session whose tests they are (Front, Middle, Back).

**D — Landing**

| ID | Owner | Class | Work | Done when | Est. | After |
| --- | --- | --- | --- | --- | --- | --- |
| OB-D1 | Front, Middle | Minor | Rehearsal, with the trunk as one unit: merge the newest dev, generate again, run the whole suite, the check of §14.4, the oracle, the Middle's consent (RP17) and the measurements (compile time, allocations, retained memory against dev), written as one script (WORKFLOW, Long checks). Every comparison of two compilers gives each side its own text and compares after the position map: RP8's programs (`Milestone26.kimi` holds `during`), the oracle, the diagnostic and the semantic snapshot. All native fixtures run here, since the IR holds source positions, and their `native-results.json` is the base of the window. OB-T12 is tried on one branch of each session. | Every check passes on one head, or each difference is a named repair. | 20 / 60 | all |
| OB-D2 | Coordinator | Minor, Doc | Land the trunk in one window (§14.6, The cut-over); DECISIONS, PLAN, CODEMAP; area sizes, change hotspots and duplication candidates in `artifacts/benchmarks/`. The shared base, RP8's programs and the oracle's corpus become the converted ones. The tool branch stays until the last unit that needs it closes. | dev holds no old notation; the evidence is associated. | – / 60 | D1 |
| OB-D3 | Front, Middle, Back; Coordinator | Minor | Each session carries its living branches over (OB-T12) and converts the program lists that its gates still read (frame V, frame P with its generator, the wide and heavy lists, the open sets of the blind readers). Then a reader who built none of it checks every item of this plan (DECISIONS Q42), and the Coordinator reports to the owner, moves the plan to `docs/archive/Changes` with its INTEGRATED entry and takes its row off the README. | Every living branch builds on dev and passes its own classes; the gates run on converted lists; the owner has the report. | – / 45 | D2 |

### 14.6. Size, lanes and order

| Block | Units | Design (min) | Implementation (min) |
| --- | --- | --- | --- |
| G | 2 | 85 | – |
| T | 12 | 465 | 670 |
| N | 17 | 725 | 960 |
| S | 9 | – | 505 |
| C | 7 | 90 | 385 |
| D | 3 | 20 | 165 |
| **Sum** | **50** | **1,385** | **2,685** |
| H | from the dry run | – | at most 60 each |

That is about 68 hours of agent working time by the sizing, H not included. The six records on dev since 2026-12-07 that give both an estimate and the time used took 0.42 of the design estimate and 0.53 of the implementation estimate at the median, which would make it about 33 hours. Three other Binding units there took 1:23, 2:00 and 4:00 hours, so the N units are the ones to watch. Heavy runs, reviews and waiting are not counted (WORKFLOW).

Lanes that can run side by side:

1. **Tool lane:** T1 and T2 first; then T3 to T6 beside T7, T8 and T10; T9 after T3; T11 when the compiler reads every new form (N9 to N13).
2. **Compiler lane:** N1 to N5, N7, N8, N11 and N14 in order, since each builds on the one before; N6, N9, N10, N12, N13 and N15 beside them; N16 and N17 after the library's conversion.
3. **Document lane:** S1, S2 and S4 to S8 at any time after G2; S3 after T9; S9 last.
4. **Corpora:** C1 when the compiler accepts every form that the library needs; the others and H after N14 or N16.

Beside other plans: the Contract Parents plan goes first, on dev, in the old notation; OB-N9, OB-N10, OB-S4, OB-S5 and OB-S8 start after its last window, OB-N9 and OB-N10 also after the open units of G170 and G172, which change the same Binding files. Everything else may run beside them. The plan of the Named Conditions, once the owner orders it, starts after this landing. A T unit may take a free seat of any session (DECISIONS Q42, Q44); the Front reviews it.

The longest chain by the table is G1, G2, N1 to N5, N7, N8, N11, N14, N16, N17, C5, D1, D2 and D3: 1,510 of the 4,070 minutes. H can lengthen it, since its run follows N14.

**The cut-over.** The trunk enters as one unit, as O-639 (e)'s did. Q2 (A) includes the owner's word for that: WORKFLOW admits one acceptance mover per area and window. Until then every session goes on in the old notation, and nobody converts anything by hand.

1. *Rehearsal (OB-D1)* on the newest dev, beside the windows; dev is not quiet for it. What it finds is repaired on the trunk.
2. *The last old window, L.* Once OB-D1 is green, the Coordinator names a coming window as L. What is Ready enters it; every other branch stays as it is. L's dev commit gets the tag `ob-last-old`, and the trunk's window is the next one.
3. *Refresh.* The trunk merges `ob-last-old`, records only the test classes whose files L and the windows since the rehearsal changed, generates, and runs the checks of OB-D1 again as one script. Nobody else stops: agents work, build and commit on their branches; only landing waits, and the quiet is that of every RP8 slot.
4. *Bound.* If the trunk has not landed six hours after L closed, the Coordinator opens the normal windows again, and steps 2 and 3 are repeated later.
5. *Carry over (OB-D3).* A session merges `ob-last-old` into each living branch, runs OB-T12's script, settles the sites it lists and runs the unit's own test classes. It writes the new notation from then on.

### 14.7. Risks and their handling

- **dev moves during the work.** The trunk merges dev at least once a day, converts again and keeps the overrides. A compiler conflict is a normal merge. From 12-24 to 12-26 a window changed a median of 8 test classes with old notation and added about 45 literals (at most 73 classes, 322 literals), so a refresh that records only the changed classes is small.
- **Branches in progress at the landing.** About 65 branches on `origin` were not in dev on 12-26. OB-T12's script brings the living ones over; its trial in OB-D1 takes one branch of each session.
- **The marks change a test's behavior.** Only the recording run uses them; a test that reacts is listed.
- **The trunk's old forms hide a missing conversion.** Until OB-N16 a program left in the old notation still compiles. OB-T10 lists every recorded source that still holds an old form, and OB-N16 ends the overlap before the last checks.
- **Many hand sites.** 6,391 fragments need a resolved name, set or relation; the tool resolves them through their programs. If the dry run lists more than about 1,000 sites, the Front stops, looks for the missing rule and re-sizes before any H unit starts.
- **A rule changes a program's meaning.** §14.4 compares judgments for every program, and the oracle and the leak generator run on the converted corpora.
- **One landing is hard to bisect.** The trunk keeps each unit as its own commits, and the pass count per unit shows where a class started to fail.
- **SPEC ahead of the compiler.** Rows 46 and 58 need PLAN G2963, G2974 and G2976. If these are still open, the rows carry their numbers, as today's programs do.
- **Size of N units.** Each touches one function group of §10.2. OB-G1 re-sizes them on the start commit.

### 14.8. Not chosen: the staged migration (Q2 (B))

Kept as a record of the option. r2's §14 would be the starting point, but it is not usable as it stands. It needs at least:

- the family's lone name moved to the switch (r2's OB-A5 accepts it while sets exist, §10.4);
- B2b without the deletion of `SubstituteOriginEqualities`, `CompletePendingOrigins` and `OriginKind.ConstraintSet`;
- the SPEC units of this plan in place of r2's S1 to S7, and an owner's word on a window of more than eight units;
- conversion batches by class (about 38 and 28 units), with this plan's tool, since r2's rule 13 leaves 6,391 fragments to hand;
- another carrier than `[Transitional]` and the stage ledger, which R9's exit closes.

It would be planned again before its first unit.

## 15. Questions for the owner

**All six are answered: Q5 with "now"** (owner, 2026-12-26, §2 #35), **Q1 to Q4 and Q6 each as recommended** (owner, 2026-12-25, verbatim 「Brace Q1〜Q4とQ6を推奨で確定し、開始時期の2問は未決のまま残します。」; §2 #30 to #34). "The two questions of when to start" are Q5 and OQ1 of the plan `2026-11-29 Intrinsic Contract Parents`. The questions stay below as they were asked, as the record of the options. Generated code is the same under every option of every question.

### Q1. How does a specialization or override header name an inherited Origin?

**Answered: (b).**

r2 asked this on a rule that the owner has changed since (O-988, SPEC §8.13.2): the inherited Origin names are now in scope, whether or not the header writes them. A header may already omit any occurrence and write another, and its body may use the name.

```kimi
func pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a

// Each is one alternative; only one specialization per key may exist.
specialize func pick<i32>(a: ref{origin x}/i32, b: ref{x}/i32) -> ref{x}/i32 => b   // Program 1
specialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref{x}/i32 => b          // Program 2
specialize func pick<i32>(a: ref/i32, b: ref{x}/i32) -> ref/i32 => b                // Program 3: partial
specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32 => b                   // Program 4: omitted
```

| Option | Program 1 | Program 2 | Program 3 | Program 4 |
| --- | --- | --- | --- | --- |
| (a) A declaration restates a declaration | Accepted | Rejected | Rejected: `x` is declared nowhere in the header | Accepted |
| (b) The header references inherited names and declares none (recommended) | Rejected: it would hide the inherited `x` | Accepted | Accepted | Accepted |
| (c) Omission only | Rejected | Rejected | Rejected | Accepted |

(b) follows O-988: a name in scope is referenced, and `origin` still marks a name from nowhere (#4). It keeps every program that dev accepts today. (a), r2's recommendation, would reject Program 3, whose old form dev accepts. A value name follows the header's own parameters under every option: with `a => p: ref/i32`, the header writes `{p}`, and the contract is compared, not the spelling.

### Q2. One converted landing, or a staged migration?

**Answered: (A), with its exceptions.**

r2 asked only whether the SPEC lands first. The larger choice was missing: whether dev should accept both notations for a while at all (§10.4, §14.1).

```kimi
func same(value: ref/i32) -> ref{value}/i32 => value             // new notation
func keep(value: ref/i32) -> ref/i32 during value => value       // old notation
func set(v: View<i32>{k}, r: ref/i32 during k.source) => ()      // old: a set k; new: a reference to an unknown k
```

| Option | `same` on dev | `keep` on dev | `set` on dev | Cost |
| --- | --- | --- | --- | --- |
| (A) Tool first, one landing from a trunk (recommended) | Rejected until the landing, then accepted | Accepted until the landing, then a syntax error | Accepted until the landing, then an error | 50 units and the hand sites. Exceptions (§14.1): one window takes several acceptance movers of one area as one unit, the oracle and the Middle's consent run once for the trunk, and Q29's trunk rules are adopted anew. |
| (B) Staged, the SPEC first (r2) | `Unsupported_Kd`, then accepted | Accepted until the last stage | Changes meaning at a switch in the middle | About 118 units. Exceptions to AGENTS' "together" and to WORKFLOW's window size. 40 of 109 SPEC case variants unchecked meanwhile. |
| (C) Staged, the SPEC last | Rejected by the SPEC that stands, accepted by the compiler | Accepted | As (B) | As (B), and every unit makes programs valid that the SPEC calls invalid |

(A) converts each test once, needs no program with two meanings, and keeps AGENTS' rule that a revision updates SPEC, examples, tests and milestone programs together.

### Q3. An Origin declared in a function's Constraint and used by its signature

**Answered: (b).**

`origin` may stand at any occurrence (#13). But today the two places mean different things: a name that the signature introduces is chosen by the caller, while an unrelated set of a Constraint stands for every choice, so nobody can choose it.

```kimi
func g1<T>(t: ref/T, x: ref{origin k}/i32) -> ref{k}/i32
    T is Source
    T.(Source).Item is Cursor{k}.Item
    return x

func g2<T>(t: ref/T, x: ref{k}/i32) -> ref{k}/i32
    T is Source
    T.(Source).Item is Cursor{origin k}.Item
    return x

func call(r: ref/i32) -> i32
    let c = Cursor.init(r)
    let a = g1(c@ref, r)          // Accepted under every option
    let b = g2(c@ref, r)
    return 0
```

| Option | `g2` | `g2(c@ref, r)` |
| --- | --- | --- |
| (a) The place of `origin` decides (today's meaning) | Accepted | Rejected: `UnprovenConstraint_Kd` and `UnprovenOriginRelation_Kd`, as for its old form today |
| (b) A name that an input or the result uses is the signature's, wherever `origin` stands (recommended) | Accepted, the same as `g1` | Accepted |
| (c) An input or the result may not name an Origin that a Constraint declares | Rejected | – |

(b) keeps #13's promise that the place does not matter and accepts more. A name that only Constraints use keeps today's meaning under every option.

### Q4. Slots on an adaptation target's Core or View Target

**Answered: (A).**

r2 made them an error ("inferred"). Today they may be written, and for an object target outside a local's initializer they must be, because the compiler does not infer them yet (PLAN G203 (1)).

```kimi
// open struct Base {origin b}; struct D {origin b} : Base{b}
func give(d: objref/D{static}) -> objref{d}/Base{static}
    return d@objref/Base{static}      // Program 1: the slot written
func give2(d: objref/D{static}) -> objref{d}/Base{static}
    return d@objref/Base              // Program 2: the slot omitted
```

| Option | Program 1 | Program 2 |
| --- | --- | --- |
| (A) Only the outer Semantics chain takes no Origin; names in the target take braces as in any Type (recommended) | Accepted | `Unsupported_Kd` until G203 (1) closes, then accepted |
| (B) r2's rule, and G203 (1) closes before the landing | Rejected | Accepted |
| (C) r2's rule now | Rejected | `Unsupported_Kd`: no spelling works until G203 (1) closes |

(A) is one rule for every target, with no exception for associated Types, and it loses no program. The library needs it at `Formatting.kimi:229`, and 25 test programs use it. It restates readings 3 and 8, which the owner approved in r1's wording.

### Q5. When does the work start?

**Answered: now** (owner, 2026-12-26, §2 #35), once the independent review accepts. That is (B) of the table: beside the repairs and the other plans, landing when ready (§14.6, The cut-over).

When the question was asked, DECISIONS Q34 worked on R7 and R9 alone and then on the phase of repairs, whose three steps do not name this plan.

```kimi
func first<T>(x: ref/T) -> ref/T during x => x      // each test row written meanwhile adds to the conversion
```

| Option | The program above on dev | Effect |
| --- | --- | --- |
| (A) Between R7's and R9's exits and the repairs (recommended) | Converted before the repairs write new rows | dev is quiet, so few refreshes. The repairs start later by the time of the trunk. |
| (B) Beside the repairs, landing when ready | Converted at the landing | Two lines of work; the trunk refreshes against a moving dev (about 3,400 `during` a day in December). |
| (C) After the repairs | Written until then | The corpus is larger; the repairs are not delayed. |

(Until the answer the tool was frozen too.)

If the repairs matter more, (C) is sound too: the tool makes the size of the corpus matter little, except for the hand sites. The change "a Contract requires a compiler-intrinsic Contract only as a parent" (its own plan) touches the same test classes. It goes first, on dev; its edits of tests are converted with the rest (§14.6).

### Q6. Do readings 6, 10 and 13 stand as restated?

**Answered: (A).**

The owner approved them in r1. The SPEC rules they cite have changed since, by the owner's own later answers, so r3 restates them (§13).

```kimi
func late(x: ref/i32) -> i32
    let s: ref{origin j}/i32          // Reading 6: inferred from the assignment below. r1: an error without an equality.
    s = x
    return 0

struct H
    public var n: i32
    public init() => self.n = 1
    public func eq(self: ref/Self, x: ref/i32) -> Join{left: self, right: self}   // Reading 10: the default is self alone.
        return Join.init(self.n@ref, self.n@ref)

func closure(n: ref/i32) -> i32
    let h: Option<Cursor{origin k}> = .None                                       // Reading 13: a helper local declares k,
    let f = func [n] (c: Cursor{k}, r: ref{k}/i32) -> ref{k}/i32 => r             // since a Closure's header declares none.
    return 0
```

| Option | `s` | `eq` | `f` |
| --- | --- | --- | --- |
| (A) As restated (recommended) | Accepted | The result borrows `self` only | Accepted with the helper local |
| (B) r1's wording | Rejected | `{left: self and x, …}`: the result also borrows `x`, against §15.4.3 | No spelling is given |

## 16. Revision record

**r1 (2026-11-29, Japanese).** Base `d3d7f1c08`. Two independent reviews, both "accept with changes"; all findings applied. The owner approved readings 1–13 (§2 #27, #28).

**r2 (2026-12-12, English).** Base `c69d9e4fe`. Raw-pointer Origins removed and `raw{own}/T` added (O-626); the first implementation plan (§14, 69 units, staged); two owner questions. Two independent reviews, both "accept with changes".

**r3 (2026-12-25, English).** Base `cd6bcd1430` (window W-656), 4,289 commits after r2's. Two independent reviewers who wrote none of the plan read r2 against that commit with probes on its Release CLI: one §1–§9, §11–§13 and §15, the other §10, §14 and Q2. Both verdicts: **REVISE**. The author confirmed the program behind each blocking finding on the CLI or in the source before applying it.

**Specification text.**

| # | Finding | Change |
| --- | --- | --- |
| B1 | r2's `ContractReference` made a Contract nested in an Origin-bearing Container unnameable. | §3.1, §3.7, §5.9, §6.2, §6.14, §6.17 (06:158); reading 17; rows 49 to 51 |
| B2 | A set in a body expression (new row 15:421) had no replacement, and r2's rewrite is wrong for a Closure. | §4.6, §6.4, §6.17 (15:810); reading 13; rows 47, 48; Q6 |
| B3 | One name had two meanings, by where `origin` stands. | §3.2, §5.8, §6.4; reading 15; rows 52, 53; Q3 |
| B4 | Q1 rested on a rule changed by O-988. | §6.17 (08:1290); reading 14; rows 54, 55; Q1 |
| B5 | The Nested signatures text restored a rule withdrawn by O-1105, O-1106 and O-1107. | §3.2, §3.3, §6.4, §6.7, §6.15 (D:47); reading 16; rows 45, 46 |
| B6 | Readings 6 and 10 cited rules that are gone. | §13; §4.2; row 58; Q6 |
| B7 | The rule on names in a default needed a decision. | §3.2, §6.17 (07:77, 07:93); reading 18; row 56 |
| B8 | r2's replacements dropped or contradicted sentences of §15.3.1, §15.3.4, §8.10, F.6 and F.8. | §6.2, §6.4, §6.14, §6.17 |
| Notes | Inherited slots, limits of the renaming rule, two examples, `{static}` on exclusive layers, uncovered lines. | §3.1, §4.2, §6.16, §6.17, §7.5, §7.7; rows 59 to 62 |

Every Old quotation was checked again by script: all are verbatim at the lines given, seven with new text. §6.16 and §6.17 now list the 69 passages that the first reviewer found uncovered or stale.

**Implementation.**

| # | Finding | Change |
| --- | --- | --- |
| B1 | The start condition changed (DECISIONS Q34), and `[Transitional]` and the ledger close with R9. | §10.5, §14.3; Q5 |
| B2, B3 | The corpus is 2.7 times larger, a batch must hold whole classes, and 6,391 fragments were left to hand. | §10.3, §14.2, H units |
| B4 | There is no single compile helper; two corpora were missing. | §10.3, §14.2; OB-T1, OB-C2, OB-C6 |
| B5 | A second collision, at an associated Type's braces. | §10.4 |
| B6 | r2 deleted functions that the new notation needs. | §10.2; OB-N14 |
| B7 | The Binding map was stale, and "three places" was false. | §10.2 |
| B8 | Stage S had wrong records and too small units. | Gone with the staged order; OB-S1 to OB-S9 |
| B9 | The option of one converted landing was never compared. | §14.1; Q2. It replaces the staged plan. |
| B10 | Slots on an adaptation target's Core became unwritable. | §3.7, §4.4, §5.12, §6.11; readings 3 and 8; row 30; Q4 |

**Repeated review of r3's difference.** The same two reviewers read r3's first draft against r2. Both verdicts: **REVISE**, without a change of the design or of the approach. Each finding was confirmed on the CLI or in the source and is applied.

| # | Finding | Change |
| --- | --- | --- |
| Text R1 | An anonymous function's result may name a parameter's per-call Origin. | §6.4 (15:464) |
| Text R2 | In a callable's Type all occurrences of a name are one Origin. | §6.17 (15:942); row 64 |
| Text R3 | The rule that an omitted slot in an expression's Type is inferred was lost. | §6.17 (15:810) |
| Text R4 | Only the function that owns the Constraint counts for Q3 (b). | §3.2, §6.4, reading 15; rows 53a, 53b |
| Plan R1 | No program would bind on the trunk before the library's conversion. | §14.3: the forms that do not collide stay on the trunk until OB-N16 |
| Plan R2 | The check could not see a lost Origin relation. | §14.4 step 2; OB-T11 |
| Plan R3 | A refresh would undo units' edits of generated files. | §14.2: the list of generated files, and overrides for every change |
| Plan R4 | The recording hook missed `AddSources`. | §14.2; OB-T1 |
| Plan R5 | The parser units would not compile without unlisted Binding edits. | OB-N1 keeps the members as readers; it is a behavior-preserving restructuring again |
| Plan R6 | Several completion conditions could not be met where the units stood. | §14.5: S, C5, C7, H, T10 and T11 |

The reviewers' notes are applied too, among them two defects of dev that were found on the way (§7.9). On the second draft the text reviewer's verdict was **ACCEPT** with one phrase added (§6.17, 15:810), and the plan reviewer asked for two corrections and no further round: the contract print compares up to renaming (§14.4), and OB-T11 and OB-N14 wait for every Binding unit whose forms they need (§14.5). All are applied.

**The owner's answers (2026-12-25).** Q1 to Q4 and Q6 as recommended (§15; §2 #30 to #34). Q5 stays open. No rule, SPEC text, acceptance row or unit changed, since r3 was written for the recommended options; only their status did, and OB-G1 now waits for Q5 alone.

**The start (2026-12-26).** The owner answered Q5: now (§2 #35). Two independent reviewers read r3 against dev `d940abf9f4` (W-689) and W-690's documents; their exact changes are applied (`artifacts/units/plan-ob/review-w690*.md`). §10's figures and line numbers stay those of `cd6bcd1430`; OB-G1's notes hold today's.

**Not verified.** The new notation cannot be compiled yet; its examples were translated back to the old notation and those forms checked. The tool does not exist, so its hand-site count is unknown until T's dry run, and the bound of 40 sites per unit is an estimate. The counts are lexical and may be off by a few percent.
