# Introduction-Site Requirements and Implementation Plan

Specification change and implementation plan — 2026-10-21, revised 2026-12-28. Baseline: dev after W-707 (`5b22f1eccf`).
Status: open. Nothing is integrated or frozen, and no compiler support is claimed.

## 1. Position

- **Decision.** The owner adopted this rule (recorded on 2026-10-21 in [INTEGRATED](../archive/INTEGRATED.md)): a
  requirement on an ordinary Type slot is written on the slot, `<T is R>`, as an associated Type's requirement already is
  (`associate X is R`). For the changes stated here the plan takes precedence over [SPEC](../SPEC.md); every other rule of
  SPEC stands.
- **Reason.** Today a parameter and its requirement are apart, and a one-word requirement forces an indented body on a
  function that would be one `=>` line. One concept has two forms, one for `associate` and one for a slot.
- **Start gate.** The owner has settled the order (DECISIONS Q57): the simplification of SPEC, the three plans of
  [docs/implementing](../implementing/README.md), then the open proposals in four steps. This plan is step 4, last and alone.
  It starts when it moves to docs/implementing with the answers of §9 and the instruction to change SPEC.
- **Notation.** The text is written for dev after W-708: `a outlives b` states a relation and `origin` only declares
  (DECISIONS Q51).
- **Out of scope.** The leading region itself, the misplaced-Constraint error for the clauses that stay in it, and the
  parenthesized test `(value is Dog)` remain. `length N` slots, pairs `s/T` and Origin parameters take no requirement in
  the header.

**In one sentence:** `<T is R>` replaces the clause `T is R` in the body; what the clause means does not change.

## 2. Rules

### 2.1. Grammar

```ebnf
GenericParameter := Name ("is" IsRequirement)? | Name "/" Name | "length" Name
```

- **A Constraint Clause at another place.** `T is R` on a slot is a Constraint Clause (SPEC 8.2.1) with the subject `T`.
  Every rule that speaks of a declaration's Constraints covers it without a change: proof, applicability, inference, roles,
  implementation matching, the Constraints that specializations and overrides inherit, and accessibility. Constraints stay
  outside the Signature, so `f<T is Copy>(x: T)` and `f<T is Owned>(x: T)` conflict.
- **Where.** Every production that uses GenericParameters: struct, enum, Contract, function and function requirement (F.6.1
  to F.6.3). An explicit specialization writes Type arguments and is unchanged.
- **`length`** is the word of a length slot only where a Name follows it. Otherwise it is the slot's Name, with or without a
  requirement: `<length>`, `<length is Copy>`. SPEC 4.4.1, 8.1.1 and dev read it so; F.3.2 gets the condition.
- **The requirement** is F.6.2's `IsRequirement`, which `associate` uses too. `<T is not A or B>` is therefore the error that
  names both groupings. The requirement ends at the next `,` or closer outside its own delimiters.
- **No effect list** stands in a header (§2.3). `<s/T is R>` and `<length N is R>` are syntax errors.
- **Closers.** F.2.1 splits a token that begins with `>` at the closer of Type arguments and generic parameters. The rule
  also names a CallableRequirement's closer, after which a `>` can now follow: `<F is Callable<(i32) -> i32>>`.
- **Layout.** A generic list may already span lines (F.4.3), and so may a requirement in it; a line there may begin with `and`
  or `or`.

### 2.2. One place for each clause

| Clause | Place |
| --- | --- |
| The subject is one Name, an ordinary Type slot of the same declaration | On the slot, and only there |
| The same subject, but the header cannot hold the clause: it has an effect list, or a directive in the body selects it | Region (§2.3) |
| `Self is …`, `Self is C when …` | Unchanged |
| A pair binder or its target (`s is ref`, `T is Copy` for `<s/T>`) | Region |
| A projection (`T.(C).Item`), an inherited associated Type | Region |
| A parameter of an enclosing declaration: a conditional member's clause on its Type's parameter, a function requirement's clause on its Contract's parameter | Region |
| Closed subjects, Origin relations, effect items | Region |

- **The test is by spelling.** It compares the subject with the parameter list of the declaration that holds the region, and
  looks for an effect list and for a directive between the two. It resolves no name, so it is a placement rule in the sense
  of SPEC 19.4: a whole declaration in excluded syntax is judged too.
- **Shadowing.** In a member that declares its own `<E>`, the subject `E` is the member's slot. Otherwise it is the enclosing
  Type's parameter, and the member is conditional.
- **The record** depends on where the clause stands:

| A clause that belongs on the slot stands | Record |
| --- | --- |
| In the region of its declaration, or as a later item of the same body | One `MisplacedSyntax_Kd` at its subject, with the parameter as related location. The clause does not end the leading region and is still bound as a Constraint, so its place causes no further report. |
| In the region of a second fragment (§2.5) | The same one record; the clause is skipped, as a second fragment's clause is today |
| In a block inside the body | As today: the parser reads an expression there, and its Names are `UnresolvedBinding_Kd` |
| In the implementation block of a `when` | As today: F.6.2 admits no clause there, `InvalidConstraint_Kd` |

```kimi
contract Describe
    func describe(self: ref/Self) -> string

contract Lookup<Key is Equatable>
    func has(self: ref/Self, key: ref/Key) -> bool

contract Factory
    func create<T is Copy>(value: T) -> Self

struct Box<E>
    public var item: E
    public init(item: E) => self.item = item@move
    public func same(self, other: ref/Self) -> bool
        E is Equatable                      // Stays: E belongs to Box, so `same` is a conditional member.
        return self.item == other.item

func larger<T is Comparable and Copy>(a: T, b: T) -> T => if a > b => a else => b

func label<T>(value: ref/T) -> string
    T is Describe                           // Error: write `<T is Describe>`.
    return value.describe()
```

### 2.3. What a header cannot hold

An effect list needs lines of its own, and a generic list takes no directive (SPEC 19.1). A clause with one of them stays in the
region; the other requirements on the same slot go to the header (decisions 1 and 3, §9):

```kimi
func twice<F is Copy>(f: F) -> i32
    F is Callable<() -> i32>
        effect confined
    return f() + f()

func keep<T is Copy>(value: T) -> T
    #if debug
        T is Describe
    return value
```

### 2.4. Several requirements on one slot

A slot takes one requirement; several are joined by `and`. Joined and separate clauses mean the same, because a conjunction
supplies each of its parts (SPEC 8.3.1, 8.3.2). That holds too where one part names what another supplies (8.5.2):
`<T is Source and Keeper<T.Item>>`. dev refuses this today (PLAN G3899), so units IRPa and IRPb come before the conversion.

To join clauses without changing their meaning, parenthesize the first operand when it starts with `not`, and any operand that
has an `or` at its top level:

| Clauses | Header |
| --- | --- |
| `T is Owned`, `T is Copy` | `<T is Owned and Copy>` |
| `T is Owned`, `T is not Copy` | `<T is Owned and not Copy>` |
| `T is not Copy`, `T is Owned` | `<T is (not Copy) and Owned>` |
| `T is A or B`, `T is C` | `<T is (A or B) and C>` |
| `T is not (A or B)`, `T is C` | `<T is (not (A or B)) and C>` |

### 2.5. Scope and fragments

- **Names** in a header requirement resolve as in the declaration's Constraint region: every parameter of the list, earlier
  or later (`<T is Option<U>, U>`), and the Origins that a clause of the region sees, value-parameter names included. The
  requirement declares no Origin and leaves no slot open (SPEC 15.3.4; DECISIONS R7-M760, R7-M761). An Origin that a
  conformance clause of the Type declares is a hidden Origin there, as in the region (DECISIONS Q50 (a)).
- **Fragments.** One fragment supplies the shared Constraints (SPEC 6.1.2), by its header, its region or both. The other
  fragments write bare parameters. `DuplicateTypeConstraintDefinition_Kd`, today's record, reports a second fragment's header
  requirement and its clauses that belong in the region.

```kimi
struct Pile<T is Comparable>
    public var count: i32 = 0

struct Pile<T>
    public func size(self: ref/Self) -> i32 => self.count
```

### 2.6. Valid programs that the plan refuses

| Valid today | Write instead |
| --- | --- |
| `T is R` in the region, `T` an ordinary slot of the declaration, without effect list or directive | `<T is R>` |
| Several such clauses | One requirement, joined by §2.4 |
| A body that holds only such clauses | A Unit function: `=> ()`. A struct, a Contract, a function requirement or a declaration without a definition (SPEC 22.1): the header alone |
| If decision 2 is yes: `Element is R`, `Self.Element is R` or `Self.(C).Element is R` in the region of the Contract `C` that declares `Element` | `associate Element is R`; where a directive selects the clause, the whole `associate` line under each directive |

No program that stays accepted changes its meaning: `<T is R>` is a syntax error today.

## 3. Evidence

Programs: `artifacts/units/k-owner/prop3/intro/p` and the reviewer's in `rv/p`, run on dev `95974d834d` and `5b22f1eccf`.

| Question | Result |
| --- | --- |
| Do joined and separate clauses differ? | Where no part names what another supplies, no: calls with proven, refuted and unproven Constraints, a Type formation, unresolved names, two Callable signatures (`w-*`, `r-*`, `u-one-*`, `j-*`, `k-two-*`). Only the related location differs: the failing clause, or the whole joined one. |
| And where one does? | Yes. `T is Source`, `T is Keeper<T.Item>` is accepted, `T is Source and Keeper<T.Item>` is `UnresolvedBinding_Kd` (`pf-short-*`), and so in a struct, a `when` list, an `associate` and a Callable signature (`pf-struct-*`, `jn-when-*`, `as-decl-v`, `jn-callable-*`). No input of the census has such a clause. |
| Does the order of separate clauses count? | Yes, against 8.3.2, when two of them hold a projection. `T is Keeper<T.M>` before the clause that supplies `M` is refused (`c-chain-rev-v`). `T is Keeper<T.Item>` before a second Contract with an `Item` is accepted, though ambiguous (`e-late-ambig-i`; the other order is refused). |
| `T is (not Copy) and Owned` | Accepted (`k-not-v`) |
| Does a clause see later parameters and value-parameter names? | Yes (`g-alias-param`, `h-later-origin-v`) |
| A clause under a directive | Accepted, in every kind of body (`d-if-v`, `e-dir-*`, `dir-*`) |
| A Unit body with Constraints only | Accepted (`e-empty-i`) |
| Clauses in two fragments | `DuplicateTypeConstraintDefinition_Kd` (`s-frag-i`) |
| The examples of §2 and §9 in today's form | Accepted (`h-*`, `s-*-v`) |

**Clauses that move**, by a census script; its counts of C# literals are approximate:

| Input | Clauses | Bodies that become empty |
| --- | --- | --- |
| `src/Kimi/Library` | 94 in 12 files, 82 declarations | 11 functions, all without a definition |
| SPEC examples | 122 in 13 files, 53 of them in chapter 8; 101 declarations | 2 Unit functions, 11 listings without a definition, 1 function requirement, 2 Types |
| `docs/examples`, `tests/milestones`, `tests/mir` | 1, 29, 11 | None. MIR goldens may change in positions, and in numbering where clauses are joined |
| `src/Benchmark` | 10 in 6 files, 3 of them C# files | None |
| JSON corpora of the tests | 17 | 1 |
| C# literals of the tests | about 12,000 in 475 files; 894 slots with several clauses | About 520 functions, half of them Unit and about 95 requirements, and 290 Types. For the rest the body often stands in another literal, so only the assembled program decides |
| GUIDE, STYLE, SETTLED, SPECJ | 77 | – |

In October the tests held about 1,250 such clauses. The conversion is now the main cost of the plan, and a tool must do it.

## 4. Design

**One owner for the place.** The parser decides the place of a clause and puts it into the declaration's clause list. Binding reads
that list and does not know the place. **One owner for the parts.** Binding's requirement reader supplies each part by itself (§2.4).

- **Representation.** The header clause is an ordinary `IsKoto` with an `IdentifierNameKoto` subject. It is a child of the
  *declaration*, in the list that holds the region's clauses (`FunctionKoto.TypeConstraints`,
  `DeclarationContainerKoto.TypeConstraints`): header clauses first, in the order of the parameters, then the region's. A
  property beside `IsKoto.IsAssociatedConstraint`, `IsSlotConstraint`, tells the writers where it was written; Binding never
  reads it. `GenericParameterKoto` stays without children.
- **Why.** 34 files of Binding read the two lists, and some twenty sites take `clause.Parent` as the declaration (roles,
  substitution, effects, Origins, inheritance). With this form none of them changes.
- **Parts.** Cause of G3899: a clause supplies its facts only when the whole of it is bound, and whole clauses are bound in two
  passes, those with a projection last and in source order. The unit becomes the part, each operand that `and` splits.
  `BindRequirement` (`Binding.Constraints.Requirements.cs`) reads the requirements of all four positions (a clause, `associate`,
  a `when` list, a Callable signature) and has the one case for `and`; there each part supplies its facts by itself. A short
  Name then asks every part on its base whose Contract declares or inherits the Name. The Contract is known by its own Name, so
  the question does not depend on what is bound already: `AddSuppliedAssociated` (`Binding.AssociatedTypes.cs`) binds a missing
  part on demand, and `FindAssociated` records the miss or the ambiguity as today. A part that is being bound still counts
  by its Contract's Name: beside another supplier the short Name is ambiguous, alone it is unresolved, which ends a circle.
  Nothing below `or` or `not` supplies.
- **Parser.** `ParseGenericParameter` (`Parser.Types.cs`), after a plain Name and at `is`, makes the subject and reads the
  requirement as an associated Type's is read: `FinishConstraint` with `finishLine: false`, then
  `RecoverUngroupedNegation` (`Parser.Constraints.cs`). `ParseGenericParameters` returns the clauses to its two callers, the
  function header (`Parser.Functions.cs`) and `ParseDeclarationContainerHeader` (`Parser.Declarations.cs`), which hands them
  to `AddHeader`. A missing requirement (`<T is >`, `<T is , U>`) must not consume the closer or the comma.
- **Fragments.** `DeclarationContainerKoto.ParseMembers` takes "no clause yet" as the sign that this fragment may supply the
  region. With header clauses that sign is wrong for the same fragment. It becomes the ordinal of the supplying fragment;
  `fragmentOrdinal` exists.
- **Placement.** One helper answers whether a subject is an ordinary slot of this declaration: a `GenericParameterKoto`
  without a Semantics name in its parameter list. `FunctionKoto.IsGenericParameter` also matches pairs and cannot serve. The
  helper is asked where the parser reads a clause of the declaration's own body: `Parser.Blocks.cs`, `Parser.Syntax.cs`
  (function requirements) and `DeclarationContainerKoto.ParseMemberItem`, there only for the declaration's own list and before
  the test for a second fragment. It is not asked inside a directive of that body: a flag of the reader that `ParseItemList`
  saves and clears, as it does for `ExcludingMarker`. The report is a new `SyntaxForm` row with its phrase.
  `TokenReader.Unexpected` hands the related parameter on to `ReportSyntax`, which already takes related locations. For such a
  clause it replaces the `ConstraintPrefix` report and registers no recovery, so the clause stays usable.
- **Writers and hover.** The function writer, the container writer, `UnparseAll` and hover's header write a slot's clause
  inside `<…>` and the region's clauses in the region. One method writes the generic list instead of two copies.
- **No repair candidate.** The repair kinds are a closed list in the check-output schema, and offering one is optional (SPEC
  23.1.3, 23.3). The message names the new form.

**Deleted:** the second copy of the generic-list writer and the count test in `ParseMembers`. **No longer needed**, though the text
of October had them: its report order, a clause collector, a placement component, a classifier in Binding and a new repair kind.

## 5. Implementation plan

The Front leads. Sizes are changed lines, source / tests. A unit takes one hour of design and one of implementation; where that is
not so, the hours stand in the row.

| Unit | Content | Main files | Session; class | Size |
| --- | --- | --- | --- | --- |
| IR0 Baseline | Label the programs of §2 and their invalid twins from the text, before any output is read. Repeat the census. | – | Front; Minor | – |
| IRPa Parts | §4: each part supplies its facts by itself, in the four positions. With IRPb it closes G3899. | `Binding.Constraints.cs`, `Binding.Constraints.Requirements.cs`, `Binding.AssociatedTypes.cs`, `Binding.ConditionalConformances.cs` | Front; Major | 90 / 130 |
| IRPb Short Names | §4: a short Name asks the parts by the Name of their Contract, so the order of clauses no longer counts. | `Binding.AssociatedTypes.cs`, `Binding.Constraints.cs` | Front; Major | 80 / 110 |
| IR1 Header form | §2.1, the clause list, the fragment ordinal, the recovery of a missing requirement. Region clauses are still accepted. | `Parser.Types.cs`, `Parser.Functions.cs`, `Parser.Declarations.cs`, `Parser.Constraints.cs`, `BinaryKoto.cs`, `FunctionKoto.cs`, `DeclarationContainerKoto.cs` | Front; Major | 110 / 180 |
| IR2 Writers | Parse, write and parse again gives the same tree; hover shows the requirement on the slot. | `FunctionKoto.cs`, `DeclarationContainerKoto.cs`, `HoverBuilder.Headers.cs`, `HoverBuilder.Details.cs` | Front; Major | 90 / 70 |
| IR3a Tool rules | §5.1 steps 1 to 5, on a tool branch that is never merged. | `tools/OriginBrace` of `tool/ob-day6` as the frame | Front; Minor | 250, tool |
| IR3b Tool proof | §5.1 step 6: the print by declaration and part, the map of removed lines. | `Print/ContractPrint.cs`, `Check/ContractCompare.cs`, `Check/PlaceMap.cs` | Front; Minor | 150, tool |
| IR4a Dry run, files | Library, SPEC, examples, milestones, `tests/mir`, benchmarks, corpora: convert, read the list, repair the rules. | Tool branch | Front; Minor | 50, tool |
| IR4b Dry run, tests | The same for the C# literals; the listed sites sorted by reason. | Tool branch | Front; Minor | 50, tool |
| IR4c Overrides | The sites that no rule settles, by hand, in parts of an hour by test folder: **3 to 5 hours**. | Tool branch | Front; Minor | about 1,000 to 1,500 lines of entries |
| IR5 Inputs | The files of IR4a on the trunk, with the goldens. | As in §3 | Front; the Back reviews the library, the Middle the goldens; Minor | generated, about 350 |
| IR6a Tests | The generated literals on the trunk; every red test explained: **2 to 4 hours**, in parts. | 475 files | Front; Minor | generated, about 20,000 |
| IR6b Tests of the region | Tests whose subject is the region itself, read and rewritten by a person with clauses that stay there. **Up to 2 hours.** | `*Constraint*`, `ExcludedSyntaxTest`, `SpecConformanceParseTest` | Front; Minor | – / 150 |
| IR7 Placement | §2.2: the helper, the report, its phrase and corpus cases, the invalid twins. | `Parser.Blocks.cs`, `Parser.Syntax.cs`, `DeclarationContainerKoto.cs`, `SyntaxForm.cs`, `TokenReader.cs`, `TokenReader.Diagnostics.cs`, `DiagnosticRequirement.tinyhand`, `tests/diagnostics/syntax.json` | Front; Major | 90 / 170 |
| IR8 Own associated Types | Only if decision 2 is yes: a Contract-wide clause whose subject is an associated Type that this Contract declares is an error. Binding judges it, where the name is resolved, so excluded syntax is not judged. A subject with Origin braces is an application, not the declared name, and stays. | `Binding.Constraints.cs` | Front; Major | 30 / 60 |
| IR9 SPEC rules | §5.2. | `docs/spec` | Front drafts, the Coordinator lands; independent review | about 60 |
| IR10a, IR10b SPEC examples | Chapter 8; the other chapters. The tool proposes, a person edits, comments included. | `docs/spec` | As IR9 | about 250 together |
| IR11a Documents | DIAGNOSTICS, HOVER, LIBRARY, STATUS, CODEMAP; the DECISIONS entries for the parts, the property and the `SyntaxForm` row; STYLE, SETTLED, GUIDE and SPECJ on the owner's word (§9). | `docs` | Coordinator; Minor | about 120 |
| IR11b Editor | A grammar test for `is` in a generic list, and the grammar if it fails. | `src/kimi-ext` | Front; Minor | 20 |
| IR12 Landing | Rehearsal on the newest dev, landing, conversion of the living branches. Then a reader who built none of it checks every item. | – | Coordinator, all sessions; Minor | – |

The size of IR4c is a guess from the Origin Braces, whose overrides came to about 6,600 lines for harder rules; IR4b replaces it by a
count, which can be made early, before IR3a: by a rough search about 1,700 clauses of the tests stand in another literal than the
header of their slot. All rows together are about 40 hours of seats, without the reviews.

- **Order.** IR0. IRPa and IRPb, which land on dev by themselves. Then the trunk: IR1 and IR2, with IR3 and IR4 beside them; IR5,
  IR6, IR9 and IR10; then IR7 and IR8, so that the suite is green before and after the old form is refused; IR11; IR12.
- **Landing.** The trunk is one landing. dev never holds both spellings, and its tests compile the SPEC examples, so compiler,
  inputs and SPEC go together.

### 5.1. Conversion

The branch `tool/ob-day6` holds the tool of the Origin Brace landing. It records every source that the tests assemble, maps it
to the C# literals it came from, applies edits by span, and rewrites `line:column` and quoted expectations. This plan keeps
that frame and replaces the rules. The tool reads old text with the compiler of the dev commit that the trunk joined last.

1. Move each clause of §2.2's first row to its slot, joined by §2.4 in the order of the region, and remove its line. If
   decision 2 is yes, move a Contract's own associated Types to their declarations in the same way.
2. A comment on a removed line goes to the end of the header line if that line has none and stays within 120 columns; otherwise
   it is listed.
3. An emptied body goes by its kind. A struct, a Contract, a function requirement and a function or constructor without a
   definition (`#Intrinsic`, `#Lang`, `#Unsupported`, and SPEC's listings of 5 and 22) keep the header alone, since a Body would
   give them a definition. A function with a Unit result gets `=> ()`. Every other is listed.
4. A header longer than 120 columns breaks after the commas of its generic list (3 in the library, 11 in SPEC, about 330 in
   tests).
5. Listed, not converted: a declaration with a syntax error, and a literal that two programs need in different forms.
6. **Proof.** Each program is checked in both forms, the old one by the old compiler and the new one by the trunk's. Three
   things must hold:
   - the records are equal after the position map, except that a joined requirement is one related location;
   - the published contracts of every declaration are equal (`ContractPrint`, `ContractCompare`). The print is changed to give each
     declaration's Constraints as its parts, each with subject, proposition and role. It thus shows a lost clause, a wrong slot
     and a changed grouping, which leave no record in an accepted program;
   - the texts that the converted tests assemble: each is the converted program, or is named with its cause (`TextCheck`). A search
     for an old clause finds nothing after the move and would leave its test green over another program.

### 5.2. SPEC text

| Section | Change |
| --- | --- |
| F.5, F.2.1 | The production of §2.1; the closer of a CallableRequirement |
| F.3.2 | `length` at the start of a GenericParameter, where a Name follows it |
| F.4.3 | The delimiters name a declaration's generic list; a leading `and` or `or` continues a requirement too |
| 8.2.1 | The rule of §2.2; a slot takes one requirement; "Constraint region" holds the clauses that stay; the sentence "before its members" speaks of them. Example `Labeled` |
| 7.5 | A clause that belongs on a slot is misplaced in the leading region and after it, and does not end the region; "may rely on the leading Constraints" becomes "on its Constraints". Example `pick` |
| 6.1.2, 15.3.2 | A fragment supplies the shared Constraints by its header, its region or both. Example `Box` |
| 8.4.1, 8.4.2 | The same rule for a Contract's and a requirement's own parameters. Example `create` |
| 8.5.2 | "A function's leading Constraints apply to the projections of its signature" becomes "A function's Constraints" |
| 8.11.4 | An effect-bearing clause on the declaration's own slot stays in the region |
| 9.4.4 | "Constraints written in a body" becomes "Constraints, wherever they are written" |
| 15.3.4 | "In any other Constraint of a Type's Constraint region" becomes "in any other Constraint of a Type", so that a hidden Origin is refused in the header too (DECISIONS Q50 (a)) |
| 19.1 | A generic list takes no directive, so a slot's clause that a directive selects stays in the region |
| 19.4 | The placement rule joins the list. The example `process` keeps its point with a clause that belongs in the region: `func process<s/T>(value: s/T)` with `s is ref` after the executable item |
| 22.1, 22.3.6 and the other listings | A declaration without a definition may be a header alone |
| Appendix E | The rows "Constraint / Constraint Clause" and "Constraint region" |
| 8.5.1 | Only if decision 2 is yes |

The list is closed by two searches over `docs/spec` and `docs/impl`: the terms "Constraint region", "leading region" and "leading
Constraint", and every sentence that has "Constraint" together with a word of place (body, header, region, leading, before, written,
list, directive, …; 121 sentences). Read and left as they are: 6.1.5, 6.5.1, 8.7.3, 8.11.1, 15.3.3, F.4.2, F.6.3, F.8 and IMPL 21.3.4,
which speak of clauses that stay; 8.3, 8.10, 10.1, 10.5, 10.8 and 12.7, which read the Constraints and not their place; 8.2.2 and
13.6.4, which speak of Constraint Clauses, and `T is R` on a slot is one.

### 5.3. Checks

- **IRPa, IRPb:** the pairs of §3 in all four positions and both orders. Invalid twins, all refused: the supplying part below `or`
  or `not`; the part alone; a part whose own Contract has the Name, alone and beside another supplier, joined and
  separate (`r2-self-mid-*`; a blind label first); two Contracts with the same associated Name, the second one
  first, last and waiting for another Name (`e-late-ambig-i`); the circle `T is A<T.X> and B<T.Y>`, where each needs the other.
  Classes: `ConstraintBindingTest`, `AssociatedSubjectConstraintBindingTest`, `ConformanceConditionTest`,
  `CallableConstraintRecordTest`, and a scaling check with many parts on one slot.
- **IR1, IR7:** each production of §2.1 with and without a requirement; every row of §2.2 with an invalid twin; `>>` and `>>>`
  after a Callable; `<T is>`, `<T is , U>`, `<T is not A or B>`, `<length is Copy>`; a clause under a directive, in its block and at the
  same indentation; each row of
  §2.2's second table. Classes: `FuncDeclarationParseTest`, `ConstraintRecoveryTest`, `ExcludedSyntaxTest`,
  `ContainerFragmentBindingTest`, `SyntaxDiagnosticTest`, `ConstraintBindingTest`, `ContractConstraintSubjectBindingTest`.
- **IR5, IR6:** `KimiLibraryShapeTest`, the milestones, the proof of §5.1 step 6.
- **IR10:** `VerifiedSpecExampleTest`.
- **IR12:** on the trunk, the whole suite, the oracle and a measurement of parse time against dev.

**Moves.** Accepted to refused: §2.6, and in IRPb a short Name that is ambiguous by a later clause or by its own (invalid today). Refused to
accepted: programs with `<T is R>`, and in IRPa and IRPb the valid ones of G3899 and of another order. Any other difference is a
defect.

**Stop conditions.** Return to the design when Binding needs to know where a clause was written; when a joined and a separate form
still differ in a verdict after IRPb; when IR4b lists more sites than five hours of IR4c can settle (about 220); when a valid
program outside §2.6 is refused.

## 6. Other plans and shared files

The owner's order (DECISIONS Q57) puts this plan last and alone, after every other open proposal. So nothing must be held back for
it, and the hold that [As Naming Syntax](../archive/Changes/2026-10-20%20As%20Naming%20Syntax%20and%20Implementation%20Plan.md) speaks of in its §4 is
not needed. The reason: the conversion rewrites 475 test files, after which every open branch must be converted, and at the end
the fewest are open. Waiting has a price, since the tests grow; the tool runs on any newer dev.

| Work | What this plan must know |
| --- | --- |
| [As Naming Syntax](../archive/Changes/2026-10-20%20As%20Naming%20Syntax%20and%20Implementation%20Plan.md), [Named Alias Declarations](../archive/Changes/2026-10-16%20Named%20Alias%20Declarations.md), [Accessor Result Contracts](../archive/Changes/2026-10-20%20Accessor%20Result%20Contracts%20and%20Implementation%20Plan.md) | No shared rule. They change `FunctionKoto.cs`, `DeclarationContainerKoto.cs`, `Parser.Functions.cs`, `SyntaxForm.cs` and F.6 before it |
| [Named Conditions](../archive/Changes/2026-12-26%20Named%20Conditions%20and%20Implementation%20Plan.md) | It rewrites 13.6.4, which this plan leaves alone. Neither makes a rule of the other unnecessary: a body can still begin with a Constraint Clause, so the leading region stays |
| [Unlabeled Exit from Do](../archive/Changes/2026-10-17%20Unlabeled%20Exit%20from%20Do%20B.md), [At Operations](../archive/Changes/2026-12-28%20At%20Operations%20and%20Implementation%20Plan.md), [Published Copy Verdicts](../archive/Changes/2026-11-03%20Published%20Copy%20Verdicts%20Plan.md) | No shared rule; the tool converts the clauses in their inputs |
| PLAN G3412 and G1498, `Tokenizer.IsGenericOpen` | Their repair takes a `<` for a list only when the tokens between form Type arguments. A requirement in a declaration's list forms none, so whichever comes second must admit the other |

## 7. Risks

| Risk | Answer |
| --- | --- |
| A generated test loses its point, for example a test of the region itself | IR6 finds such tests by class (`*Constraint*`, `ExcludedSyntaxTest`), and a person reads them |
| Long headers | One parameter on a line; a rule for STYLE in IR11a |
| IRPb costs time in Binding | The demand reads only parts on the same base whose Contract has the Name; the scaling check of §5.3 |
| Living branches | The tool converts them after the landing, as after W-700 |
| Some old form stays | IR7 refuses it in the same landing, and the census must then count zero outside negative tests and clauses under a directive |

## 8. Considered and not taken

- **The clause as a child of the parameter.** October chose it and rejected the declaration's list for three reasons: overlapping
  spans, a stale reference from the parameter, a site column for the writers. The parameter now keeps no reference; the other two
  stand and cost one property. In exchange every reader of `clause.Parent` and of the two lists stays as it is.
- **Both forms allowed.** Two spellings for one thing, against Principle 1.
- **A comma list, or several `is` on one slot.** `and` already says it.
- **Separate clauses left separate in the header** instead of IRPa. G3899 stands without this plan, and users write joined
  requirements.
- **`<length>` as an error,** as October proposed. It would refuse a program that is valid by 4.4.1.
- **A fixed side for an identity** (`T is U` or `U is T`). The writer chooses the subject, and with it the slot, as today.

## 9. Decisions for the owner

**Decision 1. A clause with an effect list stays in the region; the slot's other requirements go to the header.**

```kimi
public func offload<F is Transferable, R>(task; child: F) -> R
    F is Callable<owner, () -> R>
        effect confined
```

- **Cost.** `F` has its requirements at two places. In SPEC's listings this concerns `offload` and `offloadEach`; in the library
  sources nothing. The owner's preliminary preference was the other choice: all clauses of such a parameter stay in the region.
- **Why this one.** Each clause is placed by its own shape. With the other choice, adding or removing `effect confined` moves the
  unrelated `F is Transferable`, and a second error is needed for a header requirement that must go back.
- **After yes:** the plan as written. After no: §2.2 and SPEC 8.11.4 change, and IR7 grows by about 40 lines.

**Decision 2. A Contract writes a requirement on its own associated Type at the declaration, and only there.**

```kimi
contract Source
    associate Element is Equatable       // The one form.

contract OldSource
    associate Element
    Element is Equatable                 // Valid today; an error after yes.
```

- **Cost.** A valid form is refused. The library, SPEC and `docs/examples` never use it. The tests do about 380 times by a rough
  count, and the tool converts them. A clause under a directive falls too, unlike a slot's (decision 3): the `associate` line is then
  written under each directive, one line for each. No input has such a clause.
- **Why.** One name, one place for its requirement, as for a slot. The declaration can stand under a directive itself, so it needs no
  exception. Inherited associated Types stay as they
  are.
- **After yes:** IR8 and SPEC 8.5.1. After no: IR8 goes, and nothing else changes.

**Decision 3. A slot's clause that a directive selects stays in the region.**

```kimi
func keep<T is Copy>(value: T) -> T
    #if debug
        T is Describe                    // Valid today, and stays: a header takes no directive.
    return value
```

- **Cost.** A second exception to "on the slot", beside decision 1 and for the same reason: the header cannot hold it. No valid
  program falls, and nobody rewrites anything.
- **Why not the other way,** two whole declarations under `#if debug` and `#if not debug`: it refuses a form that SPEC 19.1 admits
  and copies a whole function, enum or Contract, four times for two independent directives.
- **After yes:** the plan as written. After no: §2.6 gains a row with that rewriting (for a struct the shorter way is a fragment under
  the directive that holds the requirement alone), and 19.1 changes.

**Also needed: the owner's word** whether STYLE, SETTLED, GUIDE and SPECJ are converted with the SPEC. The plan does not take it as
given.

## 10. Open issues

The October text listed ten issues. On today's dev five are gone: undetected identity cycles, `not` inside parentheses,
`associate C.X` inside `C`, an identity that carries an Origin, and library headers without a definition. The others stand, one
of them only in part. Of the rows below only G3899 belongs to this plan.

| Issue | PLAN |
| --- | --- |
| A part of a requirement does not supply its Contract to a short projection in another part; two clauses with projections depend on their order (new). With `contract Deep<K>: Source`, `T is Deep<T.Item>` is refused and `T is Deep<T.(Source).Item>` accepted (`r2-parent-*`; no label yet) | G3899 |
| `Key is Element` in a Contract does not determine `Element`, while `Element is Key` does (`i5-key-elem-v`) | G3900 |
| A misplaced clause is reported a second time at each call (`mis-ok-i`). IR7 ends this for own slots only | G3901 |
| Type arguments of an expression may span lines, and a `->` one level too deep inside a delimiter is accepted (`l-args-lines`, `l-arrow-one`) | G3902 |
| A generic list after a space, `func f <T,`, does not continue on the next line (`l-space-func`) | G3412 |
| A function requirement's region accepts a clause on its Contract's own associated Type | G3613 |
| `FunctionKoto.ForEachChildSlot` visits clauses before the generic parameters, against the source order that `ChildSlots.cs` states; no program shows it | None |

## 11. Revision 2026-12-28

What changed against the text of October:

| Changed | Why |
| --- | --- |
| Start gate, order, references, notation | R9 is complete; DECISIONS Q57 settles the order; the brace notation of Origins is new |
| Joining rule (§2.4) | F.6.2 now lets `is not` take one operand; two rows of the old table were wrong |
| The Constraint unit GR1 became IRPa and IRPb | Proofs, selection and records are by part today; only the lookup of short Names is not |
| A clause under a directive stays in the region (decision 3) | October refused it; now no slot's clause under a directive falls |
| `<length>` stays a slot, and `<length is R>` is one with a requirement | October made it an error; dev, 4.4.1 and 8.1.1 read it as a slot |
| Rules for Origins, roles and identities reduced to references | SPEC states them (6.1.4, 8.2.3, 8.3, 15.3.4; DECISIONS R7-M760, R7-M761) |
| The header clause is a child of the declaration, not of the parameter | §8 |
| The record of a misplaced clause stands at its subject, and §2.2 lists its places | The parser reads a clause only in those places |
| No repair kind and no schema change | The kinds are a closed list, and offering one is optional |
| Own associated Types judged in Binding instead of by spelling | The exceptions for other spellings go |
| Units IR0 to IR12 replace GR0 to GR6; an existing tool converts | The clauses in tests grew from about 1,250 to about 12,000 |
| Three decisions instead of five; open issues tested again (§10) | The rest is settled by SPEC, by dev or by a plain default |
