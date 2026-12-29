# Unsettled Code

Problems that are left as they are, because the code that shows them is unrealistic and they do no harm: an answer of the compiler
otherwise than [SPEC](SPEC.md), or another problem, such as slowness at a length nobody writes. What "unrealistic" and "harm" mean, and
when a problem is recorded here, is in [AGENTS](../AGENTS.md#agent-rule) (Agent Rule).

- An entry changes no rule: SPEC still says what is right.
- Read this list before a review and before work on a defect. What stands here is not raised again unless harm, or realistic code that goes
  wrong by the same cause, is newly found; the entry then moves to [PLAN](dev/PLAN.md).
- One entry per cause; a further program of that cause joins its entry. A problem stands here or in PLAN, never in both.
- An entry leaves when a change solves it.
- [SETTLED](SETTLED.md) is something else: changes of the language that were deliberately not made. [STATUS](STATUS.md) holds what the
  compiler supports and copies nothing from here.

## Form

An entry is a heading `## UC<n> <what the code is>`, numbered by the Coordinator, with these five points:

- **Program:** the shortest program that shows it, in a `kimi` block. A long or deep one is given by one step and the number of steps.
- **Right by SPEC:** valid or invalid, with the section, and what the compiler should answer; for a problem that is no answer, what is
  wrong.
- **Today:** what the compiler does, with the commit, and the unit where a change caused it.
- **Cause:** the decision that goes wrong and the component that makes it, as far as known.
- **Why it is not fixed:** why no line can say what such a program does (its length, depth or complexity), and what was run without
  finding harm.

## Entries

## UC3 The former arrow before `self` in a specialization of a free function

- **Program:**

  ```kimi
  func pick<T>(value as self: T) -> i32 => 1
  specialize func pick<i32>(value => self: i32) -> i32 => self
  public func main() => ()
  ```

- **Right by SPEC:** invalid. `=>` is no part of a parameter (SPEC 7.2.1, F.6.3 `ParameterName`), so the compiler should answer with one `MisplacedSyntax_Kd` at the arrow.
- **Today:** that record at 2:33 and a second one, `IncompatibleContractImplementation_Kd` at 2:17 (b4d5ee09c2; caused by Q-1747, S2b 421391c84c).
- **Cause:** `Parser.Functions.TryParseParameter` reads a former arrow before `self` as the plain receiver `self` in every specialization, since the header's form does not say whether its host has a receiver. The external Name `value` is lost, and the specialization no longer matches its original.
- **Why it is not fixed:** nobody can say in a line what a free function names a parameter `self` for, and the spelling is one that the language no longer has. The program is refused with and without the second record; with `as` it is accepted, and a method's specialization (`this => self`) has the arrow's record alone. No harm was found in the 157 labelled programs nor in the reader's 70.

## UC8 A pair binder named `move` or `copy`

- **Program:**

  ```kimi
  func f<move/T>(x: ref/(move/T)) -> () => ()
  public func main() => ()
  ```

- **Right by SPEC:** valid. F.3.2: "A contextual keyword is a keyword only in the context listed below and an ordinary Name elsewhere", and `move` and `copy` are listed "Immediately after `@`".
- **Today:** `MisplacedSyntax_Kd` at the `move` of the parameter's Type (dev 3ea96b570).
- **Cause:** `Parser.ParseTypeHead` refuses `move` and `copy` before a `/` in every Type, not only in a target.
- **Why it is not fixed:** a binder of a Semantics is written `s`; one that is called like an operation has no use that a line could name, and another name is always open. The program is refused with a record at the word; no wrong code, internal error or hang was seen (one program run).

## UC9 A variable before two functions of its Name

- **Program:**

```kimi
group G
    public let f: i32 = 1
    public func f(x: i32) -> i32 => 1
    public func f(x: string) -> i32 => 2
public func main() => ()
```

- **Right by SPEC:** invalid (9.1, 9.2: a Name repeats in one scope only as functions of differing Signatures). Both functions collide with the variable, so by 23.1.2 there should be a record at each.
- **Today:** one record, `DuplicateBinding_Kd` at the first function (3:17, related to 2:16); none at the second. Dev's own (W-718, dev 262b619f1), the same on Q-1745's head (W-722).
- **Cause:** a function's search for an earlier declaration of its Name (`Binding.DeclareKept`, Binding.Scopes.cs) ends at the newest member of the function group and does not look behind the group.
- **Why it is not fixed:** nobody writes one Name for a variable and two functions with a purpose; the program is refused at its first collision, and once the Name that the record shows is changed, the second collision is reported or gone. No run was found that accepts such a program (the unit's 93 programs, 9,083 stored ones).
