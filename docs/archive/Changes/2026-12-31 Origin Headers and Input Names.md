# Origin Headers and Input Names: Implementation Plan

Specification change and implementation plan for DECISIONS Q152 — 2026-12-31. Baseline: dev `94ce3bcf4`; the trials behind
its figures stood on `951fa3e47` and on Q-1472 joined with `955c8a8cf`.
Status: 取り込み済み (closed 2027-01-02; dispositions in `docs/archive/INTEGRATED.md`).
Independent review: GO WITH ROWS, 2026-12-31; its eleven rows are applied.

## 1. Authority, scope and start gate

- **Decision.** On 2026-12-31 the owner settled the whole specification (DECISIONS Q152) and ordered its design and
  implementation. For the changes stated here this plan takes precedence over SPEC; all other rules stand. This text
  changes no specification, source or test and claims no support.
- **Scope.** Origin headers on every callable signature, names for the inputs of a Function Type, the end of `origin`
  inside a signature, and DECISIONS Q136 for Function Types and `Callable` (a result over several borrowed inputs writes its
  Origin; unit Q-1848 builds it for functions).
- **Start gate.** HO-A waits for nothing. HO-B waits for HO-A; unit Q-1472, on which it stands, lands with W-763 (DECISIONS BU-312: every omitted Origin of an
  input, also a nested one, is one of the call in every signature).

**In one sentence:** a callable's signature, a Function Type's included, names what its result borrows from by the names
of its inputs, and what no input can name it declares in a header before its inputs.

## 2. Language design

### 2.1. Forms

```kimi
func find(p: ref/Prices, name: ref/string) -> ref{p}/i32                    // p's Origin is made by the input.
func cheapest {origin a} (shops: ref/Array<ref{a}/Prices>) -> ref{a}/i32    // No Name reaches an element.
func report(find: (p: ref/Prices, name: ref/string) -> ref{p}/i32)          // The same in a Function Type.
func each(pick: {origin a} (ref/Array<ref{a}/Prices>) -> ref{a}/i32)        // a is new for each call of pick.
let same = func [] {origin a} (list: uniq/Array<ref{a}/i32>, p: ref{a}/Prices) => list.append(p.milk@ref)
public init {origin o} (list: ref/Array<ref{o}/i32>)                        // The header stands right before `(`.
```

### 2.2. Rules

1. **Two makers.** An Origin of a signature is made by its header, or by an input that omits it, under the input's Name:
   `{p}`, and `{page.s}` for a slot. Every other name in braces refers.
2. **One place.** The header stands before the `(` of a function, constructor, accessor, requirement, anonymous function,
   Function Type and `Callable`'s signature. `origin` inside a signature is an error. A local's annotation and a
   conformance clause declare as today, outside the Function Types in them. A specialization, an override, a Contract
   and a condition have no header.
3. **Superfluous declarations are errors.** One that stands in no input and not in the result; one that stands in the
   inputs once, where the input's Name reaches it (write the Name); one that stands once at another place that may omit
   it, and nowhere else (omit it). An input without a Name gets one for that. No such places are: an operand of a meet, and
   where an omission means another Origin, that is inside a Function Type, on `Self`, at the layer of a pair `s/T` and at the
   `value` of a stored Property's setter.
4. **Names of a Function Type's inputs** are no part of the Type and no labels. One name twice is an error; a name may be
   one that is visible outside, and means the input inside.
5. **No circle:** an input's Type names neither its own Origin nor that of an input that leads back to it.
6. **No relation** stands in a Function Type or an anonymous function; one name at two places, or a meet, ties them.
7. **Q136 holds for Function Types too:** over several borrowed inputs with different Origins the result writes its own.

### 2.3. Principles

| Principle | How it holds |
| --- | --- |
| One Concept, One Canonical Form | One header for every signature, as on a struct; no declaration elsewhere in it; a header only where no Name does it. |
| Local Reasoning | The place of a declaration says what the Origin belongs to: a function's to its call, a Function Type's to each call of the value. A signature copied into a Function Type keeps its meaning. |
| Explicit Semantics | What a result borrows from is written wherever more than one input could lend. |
| Compiler Server Protocol | Each superfluous or misplaced declaration has a record at its Name and, where the edit is one, a repair. |

### 2.4. Rejected forms

| Form | Reason |
| --- | --- |
| `for<'a>`, or a header behind `->` | A second place and a second word for what a struct's header does. |
| A header on a Contract or in a condition | The requirement's own header says it. |
| `outlives` in a Function Type | Not needed now; a requirement or a meet says it. Appendix D keeps it. |
| `ref{origin a}` kept beside the header | Two forms for one thing; its meaning changed when the signature was copied. |

## 3. Specification revision

The sentences are settled and read (`artifacts/units/k-owner/hrtb/spec-text.md`, draft 3). They land in four steps, so
that SPEC's examples, which are test inputs, always compile:

| Landing | Sections |
| --- | --- |
| HO-A | §6.3, §7.1, §7.2.3, §8.4.2, §11.6; §15.3.4: a named callable's header, the table's first row, **Superfluous declarations**; F.6.2, F.6.3, F.7, F.8 |
| HO-B | §1, §3.2, §3.2.1, §7.2, §7.7.1, §8.2.3, §8.10, §9.3, §10.2.2, §10.7; the rest of §15.3.4; §15.4.1, §15.8.2, §22; F.5; Appendix D |
| HO-D | the sentences that refuse `origin` in the braces of an input or a result, and in a Function Type of a local or a conformance clause; §8.5.4; §15.4.4 |
| HO-E | §15.4.3 rule 2 for Function Types |

The 59 examples of SPEC that declare inside a signature are respelled in HO-C.

**Two sentences beside the settled ones,** both in **Superfluous declarations** (§15.3.4). With HO-A case 2 reads as SPEC has
it, and the meet's sentence stands in the paragraph behind the three cases. The words on an input without a Name come with HO-B:

> 2. It stands in the inputs exactly once, at a place that the input's Name reaches, or would reach if the input had one. The
>    input omits it there, and `{x}` or `{x.source}` stands for it wherever else the input is visible; an input of a Function
>    Type without a Name gets one for that.
>
> No place of case 2 or 3 is an operand of a meet.

- *An input without a Name* is one of a Function Type alone: `_` as a parameter is a syntax error everywhere (§2.5).
- *The meet:* in `func f {origin a, origin b} (x: ref{a and b}/i32) -> ref{a}/i32`, `{x}` is `a and b`, so x's Name does not say
  a. The sentence removes a doubt.
- Neither refuses a program that is accepted today.

## 4. Milestone revision

No Milestone is about this. Those whose programs declare an Origin inside a signature are respelled by the tool in HO-C,
with their goldens; no output changes.

## 5. Implementation design

### 5.1. Owners

| Phase | Owner | Work |
| --- | --- | --- |
| Syntax | `Parser.Origins.cs` `ParseSignatureHeader` | One reader for the header of every signature, in place of the member that refuses it today. It gives the entries in braces that a Type has (`OriginEntries`), a child of the signature. |
| Syntax | `Parser.Types.cs`; `FunctionTypeKoto.InputNames` | A header or input Names must be followed by `->`: a Tuple Type has none. A chain `A -> B -> C` keeps each link's header and Names. |
| Declaration | `Binding.OriginDeclarations.cs` `PrepareOriginDeclarations`, over `HeaderOf(signature)` | The one place that declares the Origins of a signature. `Introduce` and `HiddenBy` judge a name twice and a hidden name, as today; a Name that failed there stays failed. |
| Origins, named callable | `Binding.Origins.Schemas.cs` `BindSchemas` | Unchanged: a header's name is a slot of the schema. |
| Origins, nested signature | `Binding.Origins.Annotations.cs` `HeaderOrigin`, `OriginTargetOf` | A header's name, read through `HeaderOf`, is one more per-call Origin of the signature, of the kind of an omitted input; its place is the declaring Name and no input omits it. An input's Name is looked up in the Function Types around the use, from the inside, before the declaration around them. |
| Identity | `TyCtxt.Intern`, `Binding.Storage.cs` `InnerOrigins` | A signature is quantified, and its Origins are numbered, by inputs and then result: a header's name may stand in the result alone. |
| Grammar behind `is` | `Parser.Constraints.cs` | `F is {origin a} (..) -> ..` and `associate C.Fn is {origin b} (..) -> ..`: a Type is read there, so a header begins one too. |
| Comparison, conversion, call of a value | `Binding.TypeRelations.Walk.cs`, `Binding.ContractRelations.cs`, `Binding.ValueCalls.cs` | They take a header's Origin as an omitted input's: the same proposal, solve and owed conditions. Each door has its row in §7. As built by HO-B, with one change (DECISIONS R7-M888): a comparison without a Binding does not relate two signatures where an Origin of one that stands at two places does not meet one Origin at both. |
| **Inference of the callee** | `Binding.OpenOrigins.cs` `ReplaceOpenOrigin` | **Changes: no per-call Origin of a required signature may enter a Type that the caller infers.** Today it knows one alone, an input's own; one that a header, a Name or a meet ties counts as fixed there and leaves through `T` (§5.5). It asks `IsPerCall` of the Origin instead. |
| An Origin at no input | `BoundOrigin` | One member says it (`InputIndex` −1); the masks of `Binding.FunctionTypes.cs` and `Binding.Retention.cs`, which shift by the index, both read it. |
| Hiding | `Binding.Origins.Annotations.cs` `OriginTargetOf` | A named function inside a Closure names no Origin of the Closure's header, as none of its inputs. |
| Records | `Binding.OriginDiagnostics.cs` | §5.2. |
| Services | writers, Hover, displays | `x` and `a` where a display says "the omitted Origin of ref/i32"; the header and the Names print. |

### 5.2. Diagnostics

`InvalidOriginBinding_Kd` at the Name for each: superfluous (three Reasons), in a signature but not in its header, on a
specialization or an override. `DuplicateBinding_Kd` for an input's Name twice. `CallableOriginList_Kd` goes. The repairs
have several edits and are offered only where one text is right (DIAGNOSTICS rule 11), so none at an input without a Name:
there the record says "give the input a Name".

**The superfluous rule** counts the written Name that means the declared Origin, not every node that means it: in
`{origin a} (p: ref{a}/Prices, q: ref{p}/i32)` the braces `{p}` mean a too and are no second use of its name. `OriginUseWalk`,
which finds an unused Origin of a specification (§8.5.4) today, gives the places of a name in the parts it is handed. That
the input's Name reaches one is read from the bound input: its borrow's Origin, or its slot behind the borrows, is a. A
body's Names have their meaning only once it is bound, so the third case is asked behind the bodies.

### 5.3. What leaves the compiler (HO-D)

`DeclaringSignature`; the kept family `discoveredOrigins`; the local input of §15.4.4 (`IsLocalInput`, `LocalInputSlot`,
`NamedInInput`, `OpensAsLocalInput`, `DeclaredInput`, `DeclaredContext`); with HO-B the ban in `OriginVisible`.

### 5.4. Size and speed

About +405 −230 lines of source. No table, no pass, no new kind of Origin; no limit of COMPILER_ARCHITECTURE changes. A
signature without a header pays one null test. The core of HO-A and HO-B allocates 0.03 % more over 120 programs.

### 5.5. The one door that has to be closed

A Function Type can now state that two of its inputs share an Origin that is new for each call. Where its result is a Type
parameter of the callee, the trial of HO-B let that Origin into the parameter's Type:

```kimi
func two(x: ref/i32, y: ref/i32) -> ref{x}/i32 => x
func apply<T>(f: {origin a} (ref{a}/i32, ref{a}/i32) -> T) -> T
    var n: i32 = 5
    return f(n, n)
let r = apply(two)                      // Must be refused: r would be a borrow of apply's dead n.
```

The trial accepted it, and a native run printed 161 where n was 5. With independent inputs, `f: (ref/i32, ref/i32) -> T`, the
same call is `MissingOriginBinding_Kd` today, and with the change of `ReplaceOpenOrigin` in §5.1 the tied one is too: of 240
programs run with that change no valid one was lost. No program of today is touched. It lands with HO-B, never after it.

## 6. Units

| Unit | Work | Done when | After |
| --- | --- | --- | --- |
| HO-A (Q-1873) — Header on named callables | §5.1 for functions, requirements, constructors and accessors; the superfluous rule and its repairs; the header refused on a specialization or an override | §7's rows for named callables; the compile check moves nothing but a header with bare names | None |
| HO-B (Q-1879) — Function Types and anonymous functions | the rest of §5.1, `ReplaceOpenOrigin` first; Names in displays | §7's rows; the two rows of the hole refuse at every door, each beside its valid twin; the three programs of the implied-bounds hole (DECISIONS Q152: `artifacts/units/k-owner/hrtb/p/{s1-hole,s2-holetwo,s6-holecontract}`) are run in the new forms and refused; valid programs run; an independent reader has asked of each thing that a caller infers whether a per-call Origin leaves through it | HO-A, Q-1472 |
| HO-C (Q-1880) — Respelling | the tool's rule (never on dev); library (2 signatures), SPEC examples (59), `docs/examples`, Milestones, goldens; the tests in groups (about 12,600 places); done: the tool's rule, the texts that are no C# test; open: the tests | one compiler says the same of both texts; the listed places are done by hand | HO-A; for locals and one conformance clause HO-B |
| HO-D (Q-1881) — The old form refused | `origin` in a signature, and in a Function Type of a local or a conformance clause; §5.3 | no text of the repository has the old form; the suite; the compile check over the respelled list | HO-B, HO-C, Q-1848, every living branch respelled |
| HO-E (Q-1882) — Q136 for Function Types | Q-1848's exception falls | its rows; 135 places of tests respelled; done (W-775, DECISIONS R7-M899) | HO-B, Q-1848 |
| HO-F (Q-1883) — The check of every item | somebody who built none of it reads §2 to §8 against dev, item by item ([rules](../../implementing/README.md), 4) | every item is done or settled otherwise, and the owner has the result; the plan moves to the archive | HO-D, HO-E |

- **HO-B takes over** the reader's words W1 to W6 of `artifacts/units/f-repairs/q1873/a/spec-reading.md`; §3's table names no
  landing yet for §15.3.1 (Layers, Multi-slot Types, `tail`), the example in chapter 15 (§15.4.3), F.9.1, and the exceptions
  "outside the header of a nested signature" in §6.2, §15.3.2 and §18.
- **Landing.** HO-A and HO-B may share a window; then SPEC changes once. HO-C takes several. Between HO-A and HO-D both forms
  are read, and new texts are written in the new one.
- **Not at the same time** as the respelling of tests by the plan Introduction-Site Requirements (DECISIONS Q133): both rewrite
  the same literals.
- **What falls beside the spelling.** With HO-E 62 stored programs that omit such a result. With HO-D 148 that declare inside
  the Function Type of a local. Each has a new text: its author names the Origin that the value at hand has. Where
  `sink: (View<T>{s}) -> ()` is moved into `let g: (View<T>{origin k}) -> ()`, the local's Type becomes `(View<T>{s}) -> ()`.
- **The stored programs of the compile check** are respelled once, before HO-D: old text against new over the whole list, on
  one compiler that reads both, verdict, records and contracts.
- **Class.** HO-A, HO-B and HO-D are Major; HO-C, HO-E and HO-F Minor.

## 7. Verification

| Rule | Valid | Invalid |
| --- | --- | --- |
| Header, named callables | function, generic function, `init`, accessor, requirement and its implementation; named by a clause, a default, the body and a nested function | a bare name; empty; a name twice in one header; hiding; on a specialization, an override, a Contract |
| Specialization, override | the original's `{a}`; the own input's Name for the original's input; an omission for the original's | another input's Name |
| Superfluous | twice in one input; in two; in the result alone; the layer of an original pair `s/T` at any depth; on `Self`; inside a Function Type; a setter's `value`; an operand of a meet; named by the body alone | once at a borrow, at a slot, behind borrows; once elsewhere and unnamed; once, beside another input that says `{p}`; once at a Function Type's input without a Name; in no input and not in the result |
| Function Type | Names on some inputs; a header and Names; in an alias, a Field, an Array, a chain, in `Callable`, behind `is` (`F is {origin a} (..) -> ..`), in an associated Type, in a Function Type; shadowing | a Name twice; Names in a Tuple Type; a header without `->`; a label in a call; a named function inside a Closure that names an Origin of the Closure's header |
| `{p}`, function and Function Type alike | a borrow, a borrow of a borrow, a slot, a slot behind a borrow, `Slice` | a value, an abstract Type, an `Option`, a Tuple, a pair, a Type of one slot, an unknown slot |
| Identity | Names, order of the header, a header against an omission make no difference | another tie of inputs or result; `static` for a per-call Origin |
| Circle | – | an input that names itself; two that name each other |
| **The hole, 1:** a premise between two inputs | a caller that has it | conversion, argument, chain, anonymous function, expected Type, `Callable`, one `Callable` for another, requirement and implementation, override, call by value, Field and slot, invariant place, associated Type, a Function Type in a Function Type |
| **The hole, 2:** a per-call Origin that leaves through what the caller infers (§5.5) | a result that is owned or names the caller's own Origin; the callee uses the result itself | a named function, a stored Closure, inputs tied by Names alone (`(x: ref/i32, y: ref{x}/i32) -> T`), a meet at an input, an element of a container, `Callable`; the result shown, kept, put into a list or an `Option`, returned |
| Loans | two calls after another; the lender free once the result is dead | a lender written while the result lives; one input stored through another |
| Q136 | one borrowed input; one Origin at all; a meet | an omitted result over two |

- **Tests.** `OriginRedesignTest`, `OriginSyntaxDiagnosticTest`, `FunctionTypeConstraintBindingTest`, `CallableSignatureInferenceTest`,
  `CallableOriginForwardingTest`, `CallOriginRelationTest`, `ClosureResultOriginTest`, `ClosureEnvironmentOriginTest`,
  `SpecializationBindingTest`, `VirtualOverrideContractTest`, `OriginRelationDiagnosticTest`, `HoverSyntaxTest`,
  `VerifiedSpecExampleTest`, `ArchitectureRulesTest`; two classes of its own for the two holes.
- **Soundness.** What is new is what a programmer can *state* in a Function Type: that two inputs share an Origin, or that one
  outlives another, as `x: ref/ref{y}/i32` says that y outlives x. The first row "The hole" is such a premise at a caller that has it not: the comparison, the solve of a
  call or the contract of an implementation has to refuse it. The second is a shared Origin that leaves its call: it is
  refused only with the change of §5.5. Both have a test class with a valid twin to each program, and their labels are read
  blind before HO-B is claimed.

## 8. Other documents

| Document | Change at landing |
| --- | --- |
| PLAN | the rows of this plan |
| STATUS | with HO-A: "an Origin declaration inside a signature is still read"; with HO-D it goes |
| DECISIONS | one entry a unit |
| DIAGNOSTICS | the Reasons of §5.2; `CallableOriginList_Kd` goes |
| CODEMAP | `ParseSignatureHeader`, `HeaderOf` |
| STYLE | where a header stands when a signature is broken into lines |
| Editor extension | none for the colours (its braces rule finds `{origin a}` anywhere); one grammar row for a header before `(` |
| GUIDE, SPECJ | on their own instruction |

## 9. Decisions and derived rules

**Decided by the owner (Q152):** the two makers and the header's place; `origin` for each name; `origin` nowhere else in a
signature; the names of a Function Type's inputs, no part of the Type; the errors for a superfluous declaration; no
relation in a Function Type or an anonymous function; Q136 for Function Types; no declaration in a Function Type of a
local or a conformance clause.

**Derived, not separately decided:**

| Rule | From |
| --- | --- |
| A nested signature's header makes Origins of the kind an omitted input makes | the rule of the two makers, and identity by quantification alone |
| New form first, the tool, the refusal last | nothing accepted today falls before its text can be written |
| A specialization and an override follow their original's new text | SPEC 8.13.2: they name what the original declares |
| No repair is offered where the author has to choose a Name | DIAGNOSTICS rule 11 |
| An operand of a meet is no place that a Name reaches | `{x}` is the whole meet |
