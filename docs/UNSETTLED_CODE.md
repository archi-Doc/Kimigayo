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
