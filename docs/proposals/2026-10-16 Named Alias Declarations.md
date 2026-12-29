# Named Alias Declarations

Specification change and implementation plan — 2026-10-16; revised 2026-10-17 and 2026-12-26 (§7). Baseline: dev
`9aecf1dfde`.

## 1. Authority and purpose

By the owner's instruction, this plan takes precedence over [SPEC](../../docs/SPEC.md) and its referenced documents
for the changes stated here; existing rules govern everything else. In particular, transparency relaxes no Type
formation, access, Constraint, borrowing, construction or dependency rule. The owner approved ordinary named alias
declarations, including public ones, and the boundary rules below, and on 2026-12-26 the separator `=`. The owner
adopted the three additions of that revision on the same day (§6). This document changes no current specification and claims no
implementation support; formal integration requires a later instruction.

**Start gate and order.** R7, which was to carry this change, ended on 2026-12-25 without it, and R9 is complete. Work
starts when the owner moves this plan to `docs/implementing` with the instruction to change SPEC
(DECISIONS Q42), after the [As Naming plan](../archive/Changes/2026-10-20%20As%20Naming%20Syntax%20and%20Implementation%20Plan.md) has
landed: that plan changes the separators and keeps today's meaning, this one changes the meaning. Landing A also waits
for the closer of PLAN G3309 (§4.2, Resting).

Today a named alias is a document-local qualifier, but a reusable public Type name needs an ordinary declaration. This
plan makes `alias Name = Target` one declaration form for a complete Type or a bound qualifier reference. The name gets
a declaration identity; the target gets no new Type identity.

| Principle | Application |
| --- | --- |
| One Concept, One Canonical Form | `alias Name = Target` always declares a name; `alias Path` always opens members. Scope never depends on the target kind. |
| Local Reasoning | A target resolves and completes once, in its definition environment, and is never reinterpreted at a use. Opening targets never resolve through a named alias. |
| Explicit Semantics | Every Semantics layer and Origin binding is kept. No conversion, ownership operation or implicit lifetime is added. |
| Compiler Server Protocol | The alias declaration and its completed target are published separately, with source identity and the existing diagnostic guarantees. |

## 2. Language rules

### 2.1. Forms and targets

```ebnf
OpeningAlias          := "alias" ContainerReference OriginClauses?
NamedAliasDeclaration := Access? "alias" Name "=" AliasTarget OriginClauses?
AliasTarget           := Type | ContainerReference
```

`=` introduces a target; it is no initialization or assignment, and the target is not an expression. A target that is a
named path, with or without Type arguments, is looked up once with the Core and Qualifier roles together
([§9.5](../../docs/spec/09-names-signatures-and-access.md#95-unqualified-lookup) stops at the first stage with either);
it is never retried as the other kind. Any other target is ordinary Type syntax.

A named alias targets exactly one of:

- **A complete value Type:** a primitive, struct, enum, Tuple, fixed array, common Function Type, or a Type with
  explicit Semantics. An associated-Type projection or inherited Type parameter is allowed under its existing contract,
  and so is an already legal object Type over a runtime Contract View; the alias forms no new view.
- **A group reference** whose enclosing Type and Origin arguments are complete.
- **A Kotonoha reference.**

A value, function, Semantics name, category, bare Contract or unapplied generic declaration is not a target. The owning
mark is no part of a target either: `during self` belongs to a raw layer written in a struct's or enum's inline storage
([§5.7](../../docs/spec/05-raw-pointers-and-unsafe-memory.md#57-owning-raw-layers)), and an alias is not storage.

```kimi
public alias Count = i32
public alias Bytes = Kimi.Array<u8>
public alias Point = (f64, f64)
public alias Predicate = (i32) -> bool
public alias StaticText = ref/string during static
public alias Output = Kimi.Console              // A group reference.
alias K = Kimi                                  // A Kotonoha reference.

alias Opt = Kimi.Option                         // Error: an unapplied generic declaration.
alias Print = Kimi.Console.writeLine            // Error: a function.
alias Items<T> = Kimi.Array<T>                   // Error: an alias has no own parameters.
alias Owned = raw/u8 during self                 // Error: the owning mark belongs to a Field's layer.
```

### 2.2. Placement, access and identity

- **Placement.** A named alias may appear wherever a nested Container may
  ([§6.1.1](../../docs/spec/06-declarations-and-containers.md#611-source-root-and-nested-containers)): at the source
  root and in a group or struct, also inside a selected compile-time directive there; never in an enum, Contract,
  executable Block or conditional-conformance Block. It is an ordinary Type-namespace declaration, visible before its
  declaration. A root alias belongs to the project root, not to the document execution scope.
- **Access.** It takes one access specification under
  [§9.4.1](../../docs/spec/09-names-signatures-and-access.md#941-access-levels-and-domains): `private` by default, which
  at the root means `Kotonoha(K)`; protected forms only as a struct member. No other modifier or Attribute applies.
- **Documentation.** A named alias can carry a documentation block, as every other named declaration can
  ([§2.3](../../docs/spec/02-source-and-lexical-structure.md#23-documentation-comments)); an opening alias cannot.
- **Shape.** It has no Body, storage, receiver, own `Self`, members or conformances, and no own Type, Semantics, length
  or Origin parameters or specializations. It is not a Declaration Container: it receives no fragments, and a
  `rootgroup` path through it is a kind conflict.
- **Identity and conflicts.** Its identity is its originating Kotonoha, parent, Name, kind and zero arity. Under
  [§9.1](../../docs/spec/09-names-signatures-and-access.md#91-signatures), `alias` is a Type-namespace kind that never
  forms fragments: a second same-name alias in one scope is a duplicate even with an equal target, and any other
  same-name Type-namespace declaration there is a kind conflict, whatever its arity. The Value namespace stays
  independent.
- **Inheritance.** [§9.7.1](../../docs/spec/09-names-signatures-and-access.md#971-bound-container-paths)'s ancestor rule
  covers aliases: a nested Container or alias conflicts with an accessible ancestor Container or alias of the same
  Type-namespace Name, whatever its arity or target. An inherited alias is reached only by qualification and keeps its
  defining declaration and bound environment.
- **Enclosing environment.** A nested alias inherits the enclosing generic and Origin environment and its proven
  premises, but no runtime values; `Self` in its target is the enclosing `Self`. A use supplies the enclosing arguments
  as for any nested declaration. The resulting Type depends only on the bindings that occur in the expanded target.

```kimi
public struct Buffer<T>
    public alias Element = T
    public alias Items = Kimi.Array<T>
    public alias Count = i32
// Buffer<i32>.Element is i32.
// Buffer<i32>.Count and Buffer<string>.Count are the same Type.
```

### 2.3. Resolution and lookup

- **Environment.** A target resolves in the alias's declaration environment: its lexical scopes and the source
  environment of its own SourceDocument, also for a fragment of a merged Container, including that document's opening
  and default aliases. It resolves once per declaration; a use substitutes the enclosing bindings and never resolves the
  spelling in the caller's environment.
- **Chains and cycles.** Forward references and acyclic chains are valid. A target-completion cycle is an error, even in
  an unused alias; this includes expanding recursion such as `alias A = Kimi.Array<A>`. Naming a struct is not
  expansion: its Fields are not completed, so nominal recursion stays valid under the inline-storage and
  dependency-cycle rules. A group reference does not complete the group's members.
- **Where an alias is found.** An alias is found where its declaring scope is searched: stages 2–3 of §9.5 for an
  unqualified Name, `::A` for a root alias, `Dependency.A` for a public alias of a direct dependency, `Outer<T>.A` for a
  nested one, and stages 5–6 as a member of a Container or Kotonoha opened by an explicit or default alias. Stage 5 has
  no separate named-alias entries. An unqualified Name never finds an inherited alias: §9.5's examination of the base
  layers stops at it with the same error as at any inherited declaration.
- **Roles.** Role filtering of an alias uses its completed target, so the alias is completed first; a failure or cycle
  while completing it is an error, never its absence. A group or Kotonoha alias has only the Qualifier role and, like a
  group, does not stop Core lookup. A Type alias is eligible in the Core, Object View Target, Requirement and Qualifier
  roles of [§9.2](../../docs/spec/09-names-signatures-and-access.md#92-namespaces-and-lookup-roles), whatever its
  target; neither kind has the Contract Reference or Type Semantics role. The rules of the position then judge the
  target after the selection, so `rc/M`, `M is Copy` and `Shared.init()` never pass over an alias. Constraints, expected
  Types, arguments and later members never select an alias or reopen lookup.
- **Candidates.** Paths to one alias with equal bindings count once. Different aliases stay different candidates even
  when their expanded Types are equal; Type equality applies only after selection, also in Signature normalization.

```kimi
alias Size = Count                     // Valid: a forward reference.
alias Count = i32
alias A = B
alias B = A                            // Error: a target-completion cycle.
alias List = Kimi.Array<List>          // Error: expanding recursion.

struct Node
    alias Children = Kimi.Array<Node>  // Valid: naming Node does not expand its Fields.
    var children: Children
```

### 2.4. Complete targets and Origins

A target is complete relative to its enclosing bindings, not necessarily ground. Every Type argument, Semantics layer,
associated projection and required Origin binding is fixed at the declaration, by the target, the enclosing bindings or
the existing contract-completion rules, never by a use. There are no inference holes, partial arguments or alias-owned
assumptions.

Attached `origin` clauses resolve in the target and its enclosing environment. They fix bindings through equalities and
introduce no quantified parameters or premises; every formation and input condition must hold for every binding the
enclosing contract admits
([§15.3.3](../../docs/spec/15-ownership-and-lifetime-analysis.md#1533-declaration-attached-relations): assume nothing).
A symbolic associated projection stays symbolic; declaring an alias infers no conformance.

`A{v}` names the existing bindings of A's expanded target only when that target is directly a named Type with a nonempty
Origin schema. It creates no slots and completes nothing, and it never looks through reference layers, arguments, Tuple
elements or signatures. On a use's `A{v}`, a clause such as `origin v.source == x` checks the fixed binding and never
rebinds it. Set names declared in a named alias belong to its target and clauses only; opening-alias set names keep
their existing scope
([§15.3.4](../../docs/spec/15-ownership-and-lifetime-analysis.md#1534-names-scope-and-quantification)).

```kimi
alias R = ref/i32 during static
alias F = (ref/i32) -> ref/i32   // Valid: each call binds its input Origin; the result elides to it.
alias BadBorrow = ref/i32        // Error: nothing completes the Origin.
alias BadArray = [_ of u8]       // Error: an inference hole.

struct Holder<T> {data}
    alias Cursor = Kimi.ArrayIterator<T>{v}
        origin v.source == data   // Declaration-attached: fixes the binding; v is local to this alias.
```

Every use keeps the completed target, inner and outer Origins included:

| Form, with `R` above | Meaning |
| --- | --- |
| `R` or `owner/R` | The same `ref/i32 during static`; a redundant `owner` removes no reference. |
| `ref/R during a` | An additional outer borrow of storage holding an `R`, under the ordinary formation and Loan rules. |
| `R during a` | Error: `during` never searches through an alias or replaces its binding. |
| `R<i32>` | Error: an alias has zero own arity. |

### 2.5. Transparency and uses

Aliases expand in the canonical Type normalization and substitution. Alias spelling and identity never affect Type
identity, Signatures, overload ranking, Copy, Owned, conformance, layout, destruction, runtime Type identity or ABI, and
no conversion exists between a Type and its alias. Members, constructors and statics keep their original declarations;
an alias creates no second initialization or storage.

For `A.member`, `A.init(...)`, Case construction and Case Patterns, the completed target is used under the normal rules
of that position, without discarding Semantics to reach a Core. An alias of an owner struct Type constructs exactly that
bound Type; an alias of an owner enum Type selects its Cases. Expected Types, payloads and constructor arguments check
the fixed bindings, Origins included, and never infer replacements. An alias of a Type parameter does not make it
constructible, and `A.init()` with `A = rc/Node` constructs no object.

Adaptation targets, bases, runtime tests, casts, Constraints and associated-Type syntax keep their admissibility rules
after expansion; an alias does not evade the ban on written Origins in runtime-test targets
([§13.6.4](../../docs/spec/13-operators-and-assignment.md#1364-runtime-is-tests)).

```kimi
alias Number = i32
func consume(value: Number) -> () => ()
func consume(value: i32) -> () => ()    // Error: a duplicate Signature.

alias IntOption = Kimi.Option<i32>
let some = IntOption.Some(1)            // Valid: already Option<i32>.

alias Shared = rc/Node                 // Node is an ObjectPayload struct.
let bad = Shared.init()                 // Error: A.init never strips the rc layer to construct.
let node = Node.init()@Shared           // Valid: the adaptation creates the object (§13.6.2).
```

### 2.6. Access and dependencies

A named alias is a declaration under
[§9.4.4](../../docs/spec/09-names-signatures-and-access.md#944-api-signature-accessibility), whatever its access: its
API signature is its expanded target with the concrete arguments it contains, group-reference qualifiers included, after
recursive alias expansion. An intermediate alias is not exposed. The declaration checks access and formation along its
target path; a use needs access to the alias, and a member selected through it needs its own access. An alias never
widens access.

```kimi
internal struct Hidden
public alias Exposed = Hidden          // Error: wider than Hidden.

group Api
    private struct Token
    internal alias Key = Token         // Error: Kotonoha(K) is not within Body(Api).

private alias Raw = Kimi.Array<u8>
public alias Bytes = Raw               // Valid: Raw is not exposed.
```

A public alias may target a public Type, group or Kotonoha reference reached through its Kotonoha's direct dependencies.
A consumer reaching the alias through a direct dependency reaches the target by that path (Name Reachability,
[§18.3](../../docs/spec/18-modules-and-dependencies.md#183-name-reachability-across-kotonoha)) but gains no reference
name for the target's Kotonoha. The target keeps its defining environment, version and specialization set. The alias is
its own Kotonoha's declaration, not a re-export, which stays deferred (Appendix D). Changing the normalized target
changes the public API.

```kimi
// Math depends on Units.
public alias Length = Units.Meter

// Geometry depends on Math only.
func keep(value: Math.Length) -> () => ()   // Valid: the parameter Type is Units.Meter.
func lose(value: Units.Meter) -> () => ()   // Error: Units is not a direct dependency.
```

### 2.7. Opening aliases

An opening alias keeps its document-local effect and the rules of
[§18.2](../../docs/spec/18-modules-and-dependencies.md#182-aliases), which this plan changes as follows:

- **Placement.** It precedes every ordinary declaration and executable item of its SourceDocument, judged over selected
  and excluded syntax ([§19.4](../../docs/spec/19-compile-time-directives.md#194-excluded-syntax)). A named alias is an
  ordinary declaration for this rule.
- **Target.** The whole target, Type arguments included, still resolves from the Compilation root without source or
  default aliases, and a path segment that resolves to a named alias is an error.
- **Dependencies.** A target that reaches an inherited member also needs the base clause that supplies it, and that
  clause keeps its own lookup: it may name a named alias, whose target may need stage 5 or 6.
  [§9.5.1](../../docs/spec/09-names-signatures-and-access.md#951-aliases)'s rule decides these cases, extended by one
  sentence: when a lookup on which an opening alias rests examines a named alias, the opening alias also rests on the
  lookups that complete it. The rest of the rule is unchanged, its error for several fitting choices included.
- **A base clause's own struct.** A base clause is an unresolvable dependency cycle when completing an alias that it
  reaches examines the base layers of the clause's struct (§9.5), as in `struct D : D.N.Q` with `public alias N = Names`
  in D. The exemption of the clause from that examination covers its own Names only. A target found in D itself or
  through `::` examines no layer and forms no cycle.

Opening stays nonrecursive, creates no root member and never exposes enum Cases or receiver members for unqualified
use. Default aliases keep their configuration, precedence and mandatory Kimi target.

```kimi
// A.kimi
alias Kimi.Console
public alias Output = Kimi.Console
writeLine("Hello")                  // Valid: A.kimi opens Kimi.Console.

// B.kimi, in the same Kotonoha
alias Output                        // Error: an opening target never resolves through a named alias.
alias Count = i32
alias Kimi.Console                  // Error: an opening alias follows an ordinary declaration.
Output.writeLine("Hello")           // Valid: Output is a root alias.
```

```kimi
alias D.G                           // Valid: G is inherited through D's base clause, which names N.
alias N = Names
group Names
    public open struct Q
        public group G
            public func one() -> i32 => 1
struct D : N.Q
let x = one()
```

## 3. Compatibility and integration

This is an intentional pre-alpha change, with no compatibility mode or version bump. Existing named aliases become
ordinary declarations: their scope widens from the document to the declaring Container or Kotonoha, their lookup moves
from stage 5 to the stage of that scope, same-name aliases in one scope become duplicates, the reserved root names of
[§18.4.1](../../docs/spec/18-modules-and-dependencies.md#1841-identities-and-reference-names) apply, and an opening
alias may no longer follow them. Hidden-named-alias warnings give way to ordinary conflicts and lexical lookup. Migrate
sources and expectations by these rules, never by weakening checks: qualify names or move aliases into their owning
Containers where per-file names collide. No file-private modifier and no old lookup route remain.

These are the later integration targets, not edits authorized now:

| Plan rules | Owning definitions to update together |
| --- | --- |
| §2.1–2.2 | SPEC §§1.2 (the `=` row), 2.3 (documentation targets), 6.1 (its table, §§6.1.1 and 6.1.3), 6.7, 9.1–9.3, 9.7.1, 18.2; Appendix F.3.2, F.3.3 and F.6.1 |
| §2.3 | SPEC §§9.2, 9.5–9.6, 18.1–18.2, 18.4.1: named aliases leave stage 5 and the `::` exclusion |
| §2.4 | SPEC §§3.3.2, 5.7, 8.1, 9.7.2, 15.3.3, 15.3.4 (the "Container alias set" rows), 15.4; Appendix F.5 |
| §2.5 | SPEC §§6.3.2, 6.5.2, 9.1, 9.7, 10.8, 22.1 (its alias example becomes a root declaration); audit the consumers in §§8 and 13–16 without changing unrelated rules |
| §2.6 | SPEC §§9.4, 18.2–18.3: qualify that transitive dependencies are not nameable and that Name Reachability needs a direct reference; Appendix D: remove transparent source Type aliases, keep re-exports |
| §2.7 | SPEC §§9.5 (the cycle through a base clause's own struct), 9.5.1 (the named-alias sentences go; the resting rule covers a named alias's completion), 18.2.1, 19.1, 19.4 |
| §3 | Directly affected examples; support claims in STATUS only after verification |
| §4 | DECISIONS, COMPILER_ARCHITECTURE, CODEMAP and the affected DIAGNOSTICS and HOVER contracts, under their maintenance conditions |

Translations, guides and historical proposals are out of scope; the frozen [earlier named-alias
proposal](../archive/Changes/2026-09-17%20Kimi%20Library%20and%20Named%20Aliases.md) is not edited. The SETTLED
decisions on inherited lookup and signature Origin names are preserved.

## 4. Implementation design

### 4.1. Baseline and sites

Read from the source at the baseline; programs marked "observed" were run there with `kimi check`. NA0 repeats both.

| Site (under `src/Kimi/Compiler` unless given) | Present responsibility and the work |
| --- | --- |
| `Parsing/Koto/Declarations/AliasKoto.cs`, `DeclarationContainers/GroupKoto.cs` (`ParseRootItem`) | Root only; no access word, Attribute or documentation; every target is already read by the Type production, so no name-segment representation is left to remove. The node has no span for its Name. |
| `DeclarationContainers/DeclarationContainerKoto.cs`, `Parsing/Parser.cs` (`HeaderWords`), `Parsing/Parser.Blocks.cs` (`IntroducesDeclaration`) | Nested aliases are "Expected declaration". `HeaderWords` lacks `alias` and `IntroducesDeclaration` holds it apart (PLAN G803). |
| `Binding/Binding.Indexing.cs`, `Binding.Scopes.cs` (`Declare`), `Binding.TypeArities.cs`, `Binding.DuplicateDiagnostics.cs` | An alias is only listed, never declared in a scope; duplicate checks have the same-target exception. |
| `Binding/Binding.Aliases.cs` | `namedAliases`, keyed by document and name; `aliasWarnings`, `CompleteAliasWarnings`; `EvaluateAlias`, `AliasTarget`, `SelectAliasTarget`; `aliasResolutionDepth`, which turns stages 5–6 off. |
| `Binding/Binding.Imports.cs`, `Binding.ResolvePath.cs` | `ResolveImportedType` adds the named alias to stage 5 by its target's symbol; `ResolveName` reads `aliasResolutionDepth`; `HasLookupRole` judges a symbol's kind, and `Binding.Qualification`, `Binding.MemberLookup` and `Binding.TypeArities` call it too. |
| `Binding/Binding.Types.cs` (`BindNamedType`), `Binding.ContainerReferences.cs`, `Binding.Enums.cs` | A use of a name takes a Container's reference or the symbol's Type; no arm for an alias of another Type. |
| `Binding/Binding.BaseLayers.cs` | `DirectBase` reads the struct that a clause names by itself; `LearnBases` keeps alias targets in `knownBases` and compares them. |
| `Binding/Binding.DeclQuery.cs` | One query state per declaration and kind, with re-entry rules; nine kinds, room for sixteen. |
| `Binding/HirTables.cs` | `AliasTargets`: started or not, and the target's scope; the bound target and the target's symbol are written on the alias node itself. `ImportedContainers`: the binding environment that an import gives a path's head, written only where the target binds arguments. |
| `Binding/Binding.NonFailingRecords.cs`, `Diagnostics/DiagnosticCode.*` | The `HiddenNamedAlias_Kd` producer and contract. |
| `Binding/SemanticQuery.cs`, `Checking/Hover`, `Documentation` | Published facts and their display. |
| `NamedAliasTest`, `ModuleBindingTest`, `RuntimeTypeTest`, `UseLookupTest`, `BaseInputFormationBindingTest`, `DuplicateDiagnosticTest` | Expectations to migrate. |

Observed on the baseline, in today's spelling:

| Program | Baseline | This plan |
| --- | --- | --- |
| `alias G => G` beside `group G` | Accepted | Kind conflict |
| Two equal `alias O => Kimi.Console` in one document | Accepted | Duplicate |
| `alias N => i32` | `InvalidTypeFormation_Kd` at the alias (PLAN G1029's record is out of date) | Accepted |
| `alias K => Kimi` / `alias Output => K.Console` | The alias and each use of `Output` fail (PLAN G1316) | Accepted: a chain |
| §2.7's last example | Accepted, in either order of the two aliases | Accepted |

### 4.2. Design

Required meaning → one ordinary name for a completed Type or reference → the document-name map and the scope-only result
cannot represent it → indexing owns name, access and identity; one declaration query owns the completed target; `TyCtxt`
owns normalization and substitution → the document-local route, the duplicate-target exception and the hidden-name
warning become unnecessary.

- **Parser.** `AliasKoto` gains its access and Name span. The root and the group and struct bodies read a named alias by
  one function; an opening alias stays the root's.
- **Declaration.** A named alias is a symbol of a new `BindingSymbolKind.Alias` in its scope's Type table. The alias
  node's symbol entry, which holds the target's symbol today, becomes the alias's own; the target stays its published
  Type.
- **Completion.** A new `DeclQueryKind.AliasTarget` holds the state; its output is a normalized complete Type or a bound
  group or Kotonoha reference. The rows that DeclQuery's contract asks of a kind:
  - *Re-entry* is the completion cycle, `CyclicBinding_Kd` at the declaration.
  - *Error:* the failure is recorded at the target, the alias rests on it and every use rests on the alias, which closes
    PLAN G1316.
  - *Not ready:* the target needs a fact not yet published, such as a conformance, or its lookup reaches stage 5 or 6
    before every opening alias of the document is evaluated. The query is abandoned, neither Done nor Error, and a base
    clause that asked reads too early (`DirectBase`'s Error), so `LearnBases` runs the declarations again. Without this,
    the partial list of openings would fix a wrong answer for the pass.
  - *Frozen:* the library declares no named alias, and the freeze refuses one that is not Done.

  `PrepareAliases` keeps evaluating the opening aliases first; then it demands every named alias, so an unused one is
  judged, and an abandoned one is demanded again after the conformances are published.
- **Uses.** Lookup finds the alias symbol, completes it and filters by the completed target. The use publishes the
  canonical Type or reference as today, and the selected alias in a fact of its own, at whichever component of a path it
  was selected; `ImportedContainers` stays the environment of opened containers. Enclosing arguments are substituted by
  the existing owner. No alias Type kind, HIR or MIR form, runtime descriptor, conversion or code-generation path
  exists.
- **Opening targets.** `aliasResolutionDepth` stays the root walk's "no stages 5–6" fact unless NA0 finds that the walk
  can take it as an argument of its own; the walk rejects a named-alias segment.
- **Resting.** §2.7's rule belongs to the owner of §9.5.1's rule. Today that owner refuses a cycle only where a base
  moves after an answer counted, and accepts other invalid programs (PLAN G3309, class 1). A named alias would spread
  this: with `struct D : N.Q`, `alias N = Inner` and `Names.Inner.Q.G` holding another `Inner`, the direct clause
  `Inner.Q` is refused today and the clause through `N` would not be. So G3309's closer, the walk over the published
  names of each alias's target, lands first, and a named alias's completion joins that walk. The walk also starts from
  each base clause that reaches a named alias: `struct D : D.N.Q` has no opening alias, and without that start
  `LearnBases` would learn the base and accept it. An examination of base layers that finds nothing publishes no name, so
  the completion also publishes which structs' layers it examined. No second walk is built.

| Alternative | Decision |
| --- | --- |
| Widen `AliasTarget` inside the document-local owner | Rejected: keeps the wrong scope and identity; public aliases would need a second lookup route. |
| Start before G3309's closer, with `Unsupported_Kd` for what it would decide | Rejected: nothing recognizes those programs without it. |
| Two named forms, `=` for Types and another for Containers | Rejected: two naming syntaxes with two scope contracts. |
| Choose the scope by the target kind | Rejected: identical syntax with different visibility and declaration behavior. |
| Let opening targets name aliases directly | Rejected: every opening would wait for the completion of its segments' aliases, which can need every opening of the document. |
| Complete all aliases in one step before the declarations, as `PrepareAliases` does | Rejected: a target may name a projection or an enclosing binding that exists only later; the query is demanded where it is needed. |
| Ordinary declarations with one completed target contract | Selected. |

Deletions: `namedAliases` and its stage-5 arm, the same-target duplicate exception, `aliasWarnings`,
`CompleteAliasWarnings` and `HiddenNamedAlias_Kd` with its producer and contract. No mode flag or side table replaces
them. Compile time, allocations and retained memory are unmeasured, so no speedup is promised.

`BindingSymbolKind` and `DeclQueryKind` are no closed vocabularies of
[COMPILER_ARCHITECTURE](../../docs/dev/COMPILER_ARCHITECTURE.md); DECISIONS records both entries when they land. A
`BindingRequirement` entry would need the owner's approval: its limit is reached, so failures use existing rows.

### 4.3. Implementation units

The Front (Binding, Parsing) plans every unit except the documents (the Coordinator). Each phase of a unit is sized to
at most one hour of working time ([limit](../../docs/dev/WORKFLOW.md#working-time-limit)); long checks do not count.
Minutes are planning estimates, corrected at NA0 and NB0. "D" is design, "I" implementation.

**Landing A — named aliases are declarations.** Groups and Kotonoha are supported as targets; every Type target is a
located `Unsupported_Kd`, whole, until landing B. So is a group target that depends on an enclosing Type, length, pair
or Origin parameter, such as `alias H = G` in `struct Outer<T>`, until NB3.

| Unit | Work and owner | Done when | D / I | After |
| --- | --- | --- | ---: | --- |
| NA0 — Design gate A | Re-run §4.1; write the coverage table from §2 and label every program before reading output; sweep the alias readers; settle the row and symbol forms of §4.2. | One design review accepts. | 60 / – | Start gate; PLAN G3309's closer |
| NA1 — Syntax | Access, Name span, one reader for root, group and struct, an opening alias after a named one, and the placement errors in enum, Contract, Block and conditional-conformance Block; the `alias` half of PLAN G803 (`Parsing`). Binding refuses nested and accessed forms until NA2–NA5b. | Round trips and placement rows pass. | 20 / 55 | NA0 |
| NA2 — Declaration | The alias symbol in its scope; duplicates, kind conflicts, `rootgroup` paths, reserved root names; the alias's own symbol entry (`Binding.Indexing`, `Binding.TypeArities`). | §2.2's identity rows pass; Container duplicates keep their records. | 30 / 50 | NA1 |
| NA3 — Ancestor conflicts | §9.7.1's rule for Containers and aliases, both ways (`Binding.MemberLookup`). | Rows for each pair of kinds and arities pass. | 20 / 30 | NA2 |
| NA4 — Completion | The query for groups and Kotonoha with its four rows, for a target that names no alias; the declaration's source environment; dependence on an enclosing parameter is `Unsupported_Kd` (`Binding.Aliases`, `Binding.DeclQuery`). | Single and unused targets, a failed target with any number of uses (one record), and the not-ready and Frozen rows pass. | 45 / 60 | NA2 |
| NA5a — Unqualified lookup | Stages 2–4 and 5–6 find the alias; chains and cycles through unqualified Names; roles read the completed target in the one judge, `HasLookupRole`; the stage-5 arm goes (`Binding.ResolvePath`, `Binding.Imports`, `Binding.TypeArities`). | §2.3's rows for unqualified Names pass, one per stage and role; direct, indirect and unused cycles give one record each; no reader of `namedAliases` is left. | 45 / 60 | NA4 |
| NA5b — Paths | `::A`, `Dependency.A`, a nested `A` through its Container; chains and cycles through paths, such as `alias Output = K.Console`; opening segments reject an alias; the published selected alias; qualification repairs (`Binding.ResolvePath`, `Binding.MemberLookup`, `Binding.Qualification`). | §2.3's rows for paths pass at the first and at later components. | 35 / 50 | NA5a |
| NA6 — Base clauses | A base clause that names an alias as a qualifier; a completion that is not ready; the alias part of G3309's walk; a struct's own alias (`Binding.BaseLayers`). | §2.7's example and its order twins are accepted; the program below is accepted in both orders; `struct D : D.N.Q` is accepted with `public alias N = I` for a public group `I` of D and with `public alias N = ::Names`, and refused with `public alias N = Names`; §4.2's `Inner` program is refused; late bases keep their results. | 45 / 60 | NA5b |
| NA7 — Access | §2.6 for groups and Kotonoha, at every access level and across modules (`Binding.Access`). | §2.6's rows pass; a private intermediate alias is accepted. | 25 / 40 | NA5b |
| NA8 — Deletion | `namedAliases`, the warning with its code and contract, the duplicate exception. | A search finds none of the names. | – / 30 | NA5b |
| NA9 — Inputs | Migrate tests and examples by §3; every changed expectation cites its rule. | The alias classes and the examples test pass. | – / 50 | NA5b |
| NA10 — SPEC, names | §3's rows for §§2.1–2.3 and 2.6–2.7. | An independent review accepts. | 20 / 55 | §6 |
| NA11 — SPEC, Types | §3's rows for §§2.4–2.5 and the examples; STATUS says that Type targets are unsupported. | The same review accepts; the SPEC examples that are not yet supported are listed. | 20 / 50 | NA10 |
| NA12 — Cost | Long chains, wide imports and cycles; warm Bind without allocation; matched Bind times. | Work grows linearly; a rise is reported with its number. | 15 / 40 | NA6, NA8 |

NA6's program for a completion that is not ready, valid in both orders of the two openings:

```kimi
alias D.G
alias Mine
alias N = Console                   // Mine.Console, not the default alias's Kimi.Console.
group Mine
    public group Console
        public open struct Q
            public group G
                public func one() -> i32 => 1
struct D : N.Q
let x = one()
```

**Landing B — Type targets.**

| Unit | Work and owner | Done when | D / I | After |
| --- | --- | --- | ---: | --- |
| NB0 — Design gate B | Coverage table for §§2.4–2.5 over every Type form; consumer inventory; the published form of a use whose target is no named Type. | One design review accepts. | 60 / – | Landing A |
| NB1 — Complete Types | Primitive, struct, enum, Tuple, array, Function and Semantics targets without enclosing parameters; normalization in Signatures (`Binding.Aliases`, `Binding.Types`). | Alias and direct spelling are one Type; inference holes and unapplied generics fail at the declaration. | 40 / 60 | NB0 |
| NB2 — Origins | Missing Origins, attached clauses, `A{v}`, rejected `A during x`, the owning mark (`Binding.OriginDeclarations`). | §2.4's examples and table rows pass; clauses give no premise. | 45 / 60 | NB1 |
| NB3 — Enclosing environment | Type, pair, length and Origin parameters of enclosing structs, `Self`, projections, inherited aliases (`Binding.ContainerReferences`). | `Buffer<i32>.Element`, `Buffer<string>.Count` and `Outer<i32>.H.size(1)` rows pass; nothing is completed at a use. | 45 / 60 | NB1 |
| NB4 — Construction and Cases | `A.init`, Case construction, Case Patterns, statics (`Binding.Enums`, `Binding.TypeArities`: `CaseIn`). | §2.5's rows pass; a Semantics layer is never stripped. | 30 / 50 | NB1 |
| NB5 — Types in clauses | Bases (`DirectBase` reads through an alias), Constraint subjects and requirements, associated-Type specifications (`Binding.BaseLayers`, `Binding.Constraints`). | Rows for each position pass, projections as bases included. | 40 / 55 | NB3 |
| NB6 — Types in operations | Adaptation targets, object Types over an alias (`rc/M`), casts, runtime tests, `noinit` element Types, a `Result` through an alias in Discard Context (`Binding.ExplicitAdaptations`, `Binding.ResolvePath`). | Each position's direct spelling and its alias give the same result and records. | 30 / 50 | NB2 |
| NB7 — Exposed Types | §2.6 for the expanded target and its concrete arguments (`Binding.Access`). | Access rows for each target form pass. | 20 / 35 | NB3 |
| NB8 — Hover | Alias, completed target, Semantics and Origins; the published locations of both; rebinding after edits (`SemanticQuery`, `Checking/Hover`). | Hover rows and the reload rows pass. | 30 / 55 | NB1 |
| NB9 — Documentation and editor | Documentation blocks on a named alias; the extension grammar for access and nested aliases. | Documentation and extension checks pass. | 15 / 45 | NB1 |
| NB10 — Cost | NA12's checks with Type targets: diamonds, deep Types, reloads. | Work grows linearly; a regression is reported with its number. | 20 / 50 | NB5–NB7 |
| NB11 — Completion | The final reading of every item by a session that built none of them; STATUS, CODEMAP, LIBRARY; net sizes. | §5 is complete; the Coordinator reports to the owner. | – / 50 | Landing |

- **Order.** NA1–NA12 are commits of one branch and land together: between them an alias would have two routes, or SPEC
  would disagree with the compiler. NB1–NB10 land together with their `Unsupported_Kd` rows removed. NA3, NA7 and NA8
  can run in parallel after their predecessors, and so can NB4, NB8 and NB9; two units never edit one file at once.
- **Restructuring.** Where a unit first needs a move of code without a change of behavior, that move is its own first
  commit ([VERIFICATION](../../docs/dev/VERIFICATION.md#behavior-preserving-commits)).
- **Unsupported forms.** A consumer that NB0 finds beyond a unit keeps its whole form at the located `Unsupported_Kd`,
  with a PLAN row and a STATUS line. No unit accepts a narrow part of a form.
- **Review.** One design review per gate and one implementation review per landing over the joint difference, then
  differences only (DECISIONS Q33). An attack covers §2.3's lookup and §2.4's Origins.
- **Open rows on the way.** PLAN G921 (a fallback in the walk) and G803's `rootgroup` half are not part of this plan.
  G3309's closer is a prerequisite and stays with its owner, the Middle, as do G3282 and G3312.

### 4.4. Diagnostics and services

Invalid declarations are Language errors whose typed causes are recorded at the failing check, reusing existing cause
categories where the meaning matches. Hover and inspection show the written alias and its completed target, Semantics
and Origins included. Navigation and rename identify the alias declaration; target navigation identifies the original
declaration. The language server answers Hover, code actions and diagnostics today; this plan publishes the locations
and adds no definition or rename request. Rebinding after an edit, deletion, generated-document replacement or
dependency or configuration change invalidates aliases, roles and targets. Tooling reads the published facts; there is
no second resolver.

## 5. Verification and completion

This revision is documentation only: diff, reference and independent review. Implementation follows
[VERIFICATION](../../docs/dev/VERIFICATION.md) at the lowest observing layer:

| Rule or risk | Required distinguishing evidence | Units |
| --- | --- | --- |
| Syntax and placement | Public and nested declarations; source-writing round trips; rejected Block, enum and Contract positions, parameters and modifiers; an opening after a named alias rejected, excluded directive items included. | NA1 |
| Ordinary names | Cross-file visibility, `::`, `Dependency.A`, lexical shadowing, access domains, duplicates with equal targets, kind and arity conflicts, inherited qualification, Container/alias ancestor conflicts both ways, independent Value names. | NA2, NA3, NA5a, NA5b |
| Roles and cycles | Type and qualifier targets; no fallback after a target, role or member failure; a group alias not stopping Core lookup; direct, indirect and expanding cycles rejected; nominal recursion and group references accepted. | NA5a, NA5b, NB1, NB5, NB6 |
| Opening targets | Opening through a named alias rejected, also in a Type argument; member aliases of opened Containers and Kotonoha found at stages 5–6; an inherited member through a base clause that names an alias, valid and cyclic. | NA5b, NA6 |
| Transparency | Alias and target Type and Signature equality; different alias candidates stay ambiguous; nested environments and unused outer parameters; shared conformance and static identities. | NB1, NB3 |
| Complete contracts | The full target family, inherited generic and pair bindings, associated projections; a standalone missing Origin rejected; per-call Function Origins accepted; clauses add no assumptions. | NB1–NB3 |
| Origin preservation | Nested Semantics, `owner/A`, `ref/A`, fixed sets, rejected `A during x` and owning marks; legal and conflicting nested lifetimes; constructor, Case and Pattern bindings never replaced by context. | NB2, NB4 |
| Access and modules | §9.4.4 at every access level, including an internal alias over a private member; a private intermediate alias accepted; a public dependency path without transitive root names. | NA7, NB7 |
| Uses and services | Member, construction, adaptation, base, test and cast boundaries; `A.init()` through `rc/` rejected and creation by adaptation accepted; structured diagnostics, published alias and target locations, Hover, documentation and source edits on exact snapshots. | NB4–NB9 |
| Reuse and scaling | Long chains, dependency diamonds, wide imports, cycles and repeated reloads; bounded completion work and retained memory; no stale symbols or roles after failure or regeneration. | NA12, NB10 |
| Generated behavior | Alias and direct spellings give equivalent validated MIR, ABI, results, cleanup and static initialization; representative native O0/O2 execution with unchanged O2 allocation guarantees. | NB1, NB4, NB11 |

`NamedAliasTest` and `ModuleBindingTest` own declaration and lookup behavior; the existing Origin, constructor, enum,
Type-relation, service and allocation classes own their rules. The matrix is not repeated at every layer.

The implementation is complete when the whole declaration contract is supported, the obsolete named-alias paths are
removed, independent review has no blocking finding, the required checks pass, and measurements and remaining
uncertainty are recorded. `docs/proposals` and `docs/implementing` are outside the Verify manifest, so the evidence also
records this plan's Git blob.

## 6. Owner questions

Answered by the owner on 2026-12-26: (A) to all three, verbatim 「すべて(A)で確定」.

**Q1 — Does §9.5.1's resting rule cover a named alias's completion (§2.7)?** The 2026-10-17 text said that an opening
target never waits for a named alias. That does not hold: a base clause may name one.

```kimi
alias D.G
alias N = Names
group Names
    public open struct Q
        public group G
struct D : N.Q
```

- (A) Valid, as on today's compiler. An error remains where the answer changes with the opened members or where several
  choices of targets fit, as §9.5.1 has it today; today's compiler still accepts some of those (PLAN G3309).
- (B) An error: a base clause that an opening target passes through names no alias. Simpler to check, but a valid
  program of today is refused and the legality of `struct D : N.Q` depends on another line.

**Q2 — Can a named alias carry a documentation comment (§2.2)?**

```kimi
/// The identifier of a user.
public alias UserId = i64
```

- (A) Yes: the block is the alias's, and Hover shows it.
- (B) No: the block is unattached, and a public name cannot be described.

**Q3 — Do Type targets land after the declarations (§4.3)?**

```kimi
alias Output = Kimi.Console     // Landing A: supported.
alias UserId = i64              // Landing A: "unsupported" at the alias; landing B: supported.
```

- (A) Two landings. Each is reviewed and verified by itself; for a time a valid form is unsupported.
- (B) One landing of all units. No such time, but one branch of 26 units.

## 7. Revision notes

- **2026-10-17.** Opening targets never resolve through a named alias; ordinary access rules at every level; duplicated
  policy removed.

### Revision (2026-12-26)

| Finding | Principle / rule | Correction |
| --- | --- | --- |
| `=>` marked a Body and an alias target, and the planned `as` read against its use in parameters. | One Concept, One Canonical Form | `alias Name = Target` (the owner). |
| The schedule put the work into R7, which ended without it. | Stage ledger; DECISIONS Q42 | The gate is the owner's move to `docs/implementing`, after the As Naming plan. |
| "Opening targets never wait for a named alias's completion" is false where a base clause names an alias; §9.5.1 has since gained a rule for such dependencies. | SPEC §9.5.1; observed program | §2.7 uses that rule; Q1. |
| SPEC §5.7's owning mark was not covered. | Explicit Semantics | §2.1 excludes it. |
| §2.3 of SPEC lists the documentation targets; a public alias was in none. | Compiler Server Protocol | §2.2; Q2. |
| Sites were out of date: targets are Type syntax already, `SelectAliasTarget`, `knownBases`, the query states and the node families are new, old Analysis and Emission are gone. | Current source | §4.1 and §4.2 restated. |
| Units A0–A4 were stages without sizes. | Working-time limit | NA0–NA12 and NB0–NB11, each phase at most one hour, in two landings. |
| Independent review: round 1 REVISE (five blocking findings), round 2 REVISE (two), round 3 ACCEPT. | – | A completion before all openings are evaluated is not ready; PLAN G3309's closer comes first; targets that depend on enclosing parameters wait for NB3; the selected alias has a fact of its own; the roles of a Type alias are complete; costs are checked in both landings; the cycle through a base clause's own struct is exact, with its detector; chains are built with the lookup that finds them. |
