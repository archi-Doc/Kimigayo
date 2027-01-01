# Change Workflow

This document owns who plans, designs, reviews, implements and lands a change. Principles and roles are in [AGENTS](../../AGENTS.md)
(Implementation Design, Agent Rule); checks are in [VERIFICATION](VERIFICATION.md).

## Sessions

| Session | Area | Main work |
| --- | --- | --- |
| **Front** | P1–P5s: Syntax and Binding | Language rules, Types and Contracts, Binding diagnostics, SemanticQuery (Hover, LSP) |
| **Middle** | P6–P10: MIR build, analyses and acceptance | Ownership and borrowing, effects, drop, MIR diagnostics, `MirValidator` |
| **Back** | P11–P13: Backend, runtime and Build (`src/Kimi/Build` and its native part Tatara, `src/Tatara`) | Layout and ABI, code generation, O2 performance, the object runtime, the Kimi library's generated code; the build chain (in-process LLVM / LLD), `kimi tatara` and link material; the Middle reviews the P13 units |
| **Coordinator** | Cross-cutting | Landing on dev (windows), PLAN and DECISIONS numbering, project documents, verification scripts and the benchmark infrastructure |

- Other areas: the Kimi library source (`src/Kimi/Library`) and `src/Kimi/Testing` are the Back's; the diagnostics adapter
  (`src/Kimi/Diagnostics`) and the VS Code extension (`src/kimi-ext`) the Front's; `src/Kimi/Documentation` and the `tests/mir`
  goldens the Middle's. `Core`, `SolutionAndProject` and `Unit` are edited by any session under a board hold and reviewed by the
  Middle. A `src/Benchmark` series follows the component it measures, its infrastructure the Coordinator's.
- **Planning session.** The Front, Middle and Back each plan their area's units: classification, design, delegation, splitting and owner
  reports. A unit across areas is planned by the session owning the component where the cause lies; the others consent to and review their
  hunks. Units in flight that change one decision or component are named by their planning sessions when the later one is planned, before
  its first prototype: they choose one representation for both then, and the union of their Unit check classes and family sets passes on
  their merge before either adds its queue row, not at the window. The Coordinator does no design and no review itself (AGENTS, Agent
  Rule): its own script and benchmark-infrastructure units go to a subagent, their review to another.

## Documents

- Who edits and reviews documents is AGENTS's (Documentation, Editor); what each document owns and when it changes is the
  [docs map](../README.md#upkeep)'s. A session that needs a document change adds a row with the proposed text to the board's document
  requests, patch-ready: per document the anchor (the exact opening words of the line it follows or replaces) and the complete new text,
  quoting the old text where a sentence changes and holding no instruction meant for the Coordinator (DECISIONS Q24). The Coordinator
  handles the requests when a window opens or closes and every 30 minutes. A message only points at a row that needs an answer.
- **SPEC without a question.** Two kinds of sentence go into SPEC without asking the owner first, where no valid program accepted today is
  refused: one that only removes an ambiguity (AGENTS, Agent Rule), and one that a decided feature needs, where no defect is being fixed.
  Any other gap or improvement is reported without rewriting the rules; what suspends the unit is in [Owner decisions](#owner-decisions).
  Each of the two is a request like any other: the new text, why it is needed and the programs it settles, each with its result today. An
  independent reader, who wrote neither the sentence nor the unit, checks it against the rest of SPEC, the Principles, DECISIONS and
  SETTLED. It lands only when that reader accepts it, before the unit or with it, and the Coordinator names it in the next report to the
  owner (DECISIONS Q47). The owner is asked first where it would refuse a program that is accepted today and that is valid by either of the
  disputed readings ([Owner decisions](#owner-decisions)).
- **A revision of SPEC** states its rationale and how the Principles hold, and updates the affected authoritative chapters, GUIDE, examples,
  tests and milestone programs together; translations and history still need their own explicit scope. The request names GUIDE's lines, old
  and new, each form run, or says that GUIDE says nothing of the rule (DECISIONS Q188); where SPEC lands before
  its unit, GUIDE follows with the unit. Pre-alpha changes need no version bump.
- A DECISIONS entry is drafted by the implementer, in a request row or in its state file (its notes on progress and the next step), and
  landed by the Coordinator in the window that lands the unit. Code and test comments cite only numbered entries: until its entry is
  numbered, a unit's comments cite the SPEC section or the owning contract, and the entry names the code sites. No commit only inserts a
  number.
- The Coordinator pushes documents outside the verification inputs
  ([VERIFICATION](VERIFICATION.md#source-identity-and-commit-association)) directly to dev.

## Change classes

| Class | Definition | Flow |
| --- | --- | --- |
| **Minor** | A local change: it stays in one owning component, keeps its contract and invariants, adds no branch, parameter, state or code table, and a search finds no other site with the same cause. Its commit states the rule and the search. | Implementation → review |
| **Major** | Every other change. | Design → design review where [Design](#design) step 5 requires one → implementation → review |

- Work prototype first (DECISIONS R7-M3 RP13, Q23, Q31): iterate an implementation against the tests, then write the design from
  its diff. **The prototype is the implementation** (Q31): it is built as commits on the unit's pushed branch, cut from the newest
  base the unit lands on, and once its design is accepted those commits are the unit's commits; a fix is a new commit on top,
  never a re-implementation, a rewrite or a force-push. The design cites the prototype's commits and states its measured facts
  (its size, the sites it touched, the test rows' results); reviews read the diff with the design as its explanation. Before its
  design is accepted, the prototype's head runs the related test classes, the unit's twin corpus where one exists and, where it
  can move a verdict, the old/new compile check ([VERIFICATION](VERIFICATION.md#oldnew-compile-check)), and the design labels every row
  they move from SPEC (Q31, Q64). Being first decides no structure: the design still compares the options ([Design](#design) step 3), a
  required design review (step 5) judges the design before the prototype is completed, and a prototype settles no owner question. A unit
  whose plan row puts a measurement first, or whose design depends on a measurement, measures before any prototype; its prototype starts once an option is adopted.
- Two candidates or any other special flow run only on the owner's instruction for that unit.
- **Small diff** (DECISIONS Q30). A change whose diff the planning session expects to add and delete at most 20 lines of code
  under `src/` together (comments, blank lines and tests not counted) is designed, reviewed and implemented as that diff only,
  whatever its class. This includes a fix after a review, a cure after a stop and a delta to an already reviewed unit.
  - **Design:** the diff, the SPEC sentence that requires it, and the programs it moves as its coverage rows ([Design](#design)
    step 4): usually one to three, each valid program with an invalid counterpart where the condition can fail, labelled from SPEC
    before any output is read. It restates no earlier design, ruling, label set or program set of the unit. A defect fix still sweeps its family before its first prototype ([Design](#design) step 1).
  - **Review:** one reviewer who wrote neither the diff nor its design reads the diff, the functions it changes and their direct
    callers, and runs its programs. A design review is held only where [Design](#design) step 5 requires one, and reads the same.
    [Review](#review)'s blocking findings and its diagnostics scope apply unchanged.
  - **Implementation:** the diff and its test rows. The run is the net: the diff's programs, the unit's existing programs and
    tests, and its test classes. A window's checks are unchanged.
  - A diff that grows past 20 lines continues in its class's full flow from that point.

## Design

1. Establish the failing condition and its cause from the code and a reproducer. Label an unverified hypothesis as one. A defect is then
   judged by the three questions of AGENTS (Agent Rule, Fixing defects), in their order; the work goes on only where a fix is due. Every
   defect fix, of any class and a [Small diff](#change-classes) included, then sweeps the defect's **family** within realistic code before
   its first prototype (the owner's O-746 (A)): it names the decision the defect passes through and the component that owns it, every path
   into that decision (its callers and sibling forms) and the axes on which those paths differ, covering every input the decision reads
   (the value's Origin kinds such as `static`, its arguments, call candidates and captures); it crosses the axes pairwise into realistic
   twins labelled from SPEC before any output is read, adds the program sets generated from owner decisions on that decision, and runs
   them on the base. The members the base gets wrong are fixed together, by one rule in the owning component. The family set joins the
   unit's checks and the checks of every later change to that decision. The sweep is bounded by the decision and by realistic code, not by
   the compiler.
   - An open family is closed with a representation every path passes through (a Type, an IR form, a published column) or a whitelist,
     every other operation a located `Unsupported_Kd`.
   - If the common fix exceeds the unit, the `Unsupported_Kd` or open issue is kept and the proposed change recorded in PLAN.
   - A second fix for a related symptom means the cause was missed: the analysis is made one level higher and both fixes are replaced.
   - When a local patch is allowed is AGENTS's (Implementation Design).
2. The planning session classifies the change; a reviewer who finds the class wrong reports it as a blocking finding.
3. A Major change gets a short design as one chain: the required meaning (the SPEC rule and the forms it governs) → what the
   representation lacks or wrongly allows → the owning component that decides it → what becomes unnecessary. It lists the sites
   sharing the cause ([CODEMAP](CODEMAP.md)), the options (at least a fix inside the owning component and a change of shared
   structure) with the reasons for rejecting the others, the deletions and the expected size and speed.
   It also states three things:
   - **Owner.** For each decision the change makes, the component that owns it, and whether the design reads that owner, moves the
     decision into it or creates it; a new owner names what it replaces.
   - **Exposure.** The programs the base rejects only through another limit or defect on the paths the change touches (a false
     error, an unrelated `Unsupported_Kd` or limit record), found by probing those paths on the base before the first prototype;
     each is a row of the coverage table (step 4), and the design decides what the change gives it.
   - **Readings.** Each SPEC reading the design relies on that the text does not state word for word, with the sentence it reads, or
     the DECISIONS entry or owner answer that settled it.
   The design has no word count (DECISIONS Q25) and holds only its current text: a revision replaces text in
   place, the history stays in git and in the reviews' identified versions ([Repeated reviews](#repeated-reviews)), and a ruling
   that changes the design goes into its text or a DECISIONS draft, never into a revision, rulings or response log. The planning
   session's other rulings (on other sessions' rows, placements, applying an owner's answer) go in its notes, linked from the row.
4. A change, Minor or Major, that moves acceptance ([Windows](#windows), Moves) or changes the code that decides a SPEC clause's
   condition, the forms it governs or its record gets a **coverage table**, on the base, before its first prototype:
   - a row per SPEC clause or table row the change decides, per form or position the rule governs, and per boundary where the rule
     stops applying, each naming its section;
   - each row a valid program and, where the condition can fail, an invalid one, differing only in the row's condition, labelled
     from SPEC before any build's output is read, with the invalid one's expected independent record and both programs' results on
     the base and expected on the change;
   - a Minor change's table includes its exposure programs (step 3);
   - the rows become test rows in their owning test classes, at the lowest public layer that observes them; rows that earlier units
     wrote for the same SPEC text are reused by name, not written again.
   - **Before the first run of the test classes,** and again before the first run on a changed rule, the implementer writes down which
     existing tests will change their expectation, each with its ground (SPEC, an answer of the owner, DECISIONS Q13), or "none". A red
     test outside that list is explained before its expectation is touched (DECISIONS Q185).
   The change passes every row before its first implementation review, except on unrealistic code without harm: that test row states
   today's answer and names its entry of UNSETTLED_CODE (AGENTS, Agent Rule). The table lives in its test rows, each with its section and
   label; a Major design and a Minor commit name the rows by section and copy no table into prose (DECISIONS Q23).
5. A design review is required for a change to a shared representation or across phases. Another Major change gets one only when a
   design issue must be settled before the implementation is completed, for example: the cause is still a hypothesis; the options
   differ in owning component or representation; the design departs from a DECISIONS or SETTLED entry; the sites sharing the cause
   span several components. The planning session states the reason in the design. Otherwise the one review before completion covers
   the design (DECISIONS Q5).
   The first design review, and where none is held the one review, checks the coverage table against the SPEC text it cites, searches for
   another component that decides each listed decision, probes the touched paths for exposure programs, and reads each reading against its
   sentence. Blocking besides [Review](#review)'s list, on realistic code or with harm: an exposure program without a decision, and a
   disputed reading. Such a disputed reading goes to an independent reader before the implementation continues. Where the text of SPEC
   decides it, the design follows the text; where it does not, it is an ambiguity, which the planning session settles by a sentence that
   the reader accepts ([Documents](#documents)). One about record selection the planning session decides itself (DECISIONS Q13).
6. A delegated prompt carries the request, the design, the coverage table, the completion conditions and the checks.

## Implementation

- Implement the design, or for a Minor change the fix its cause requires, with focused tests.
- An implementer who finds the design wrong stops and reports to the planning session.
- **Repairs: first from zero, then by difference** (the owner, 2026-12-13 and 2026-12-23; DECISIONS Q33). It holds for every session.
  1. **First round.** The unit's design and implementation are done once, from zero, with its coverage table, its family sweep, its one
     review and its unit checks.
  2. **Every repair after that**, whatever asks for it (a finding, a failed check, a stop, an owner answer, a merge), is a revision round
     on the difference only:
     - **design:** the lines of the design that the repair changes, never the design again. Where an analysis is to be redone (a
       symptom fix, a second fix of a related symptom, a second rejection), it is the analysis of that one decision, not of the unit;
     - **implementation:** the difference, by the same implementer, resumed, from the findings and its own state file;
     - **review:** the same reviewer reads the difference since the head it saw, the functions it changes, their direct callers and the
       contracts it changes ([Repeated reviews](#repeated-reviews)); no fresh reviewer or table of places;
     - **tests, where possible:** what the difference can move, that is the test classes of the changed files, the unit's must-close and
       must-keep programs and the finding's twins. No whole suite, oracle, gate or long program list runs for a repair, but the old/new compile
       check where [VERIFICATION](VERIFICATION.md#oldnew-compile-check) asks for it; the results of the first round stand for the rest. A trial or a repair first runs, within minutes, the programs that failed, the check by
       rewriting and the names that the unit has moved so far; once they hold, it is committed and its review begins, and the rest of
       these tests runs beside the review (DECISIONS Q64), as far as it belongs to the light set; what belongs to the full set waits for
       the ACCEPT (Q187).
  3. **The whole is checked once,** in the joint test before landing ([Windows](#windows), Run), after the review's ACCEPT: no session
     runs the whole suite or every native before it (DECISIONS Q64). A failure found there is again a repair.

  A fresh agent, briefed from the state file, takes over only when the agent no longer exists (a session or app restart) or its context
  nears auto-compaction. The reviewer stays a separate agent.

## Long checks

Nobody waits for a long check: no agent, no managing session, not the Coordinator (the owner, 2026-12-26; DECISIONS Q43). A check is
long when what is left takes more than five minutes in all; each longer wait makes the one who waits read the whole conversation again.

- **An agent** (design, implementation, review, measurement) commits locally, writes the checks that are left as one script and hands
  back: the script's path, the expected result, and what would need the agent again. The push waits for the checks: before a
  review for the light set, before the queue row for the full one.
- **The script** runs independent parts at the same time within the machine's limits, gives each part a time limit, keeps what already
  passed, yields to a window's quiet and ends with a short summary.
- **A managing session** (Front, Middle, Back) runs the script in the background, goes on with other work, is woken once by its end and
  reads the summary. It resumes the agent only for a failed row, with that row alone.
- **The Coordinator** runs a window's checks the same way and asks nobody to wait for them.
- **Reminder.** Every brief names this section, and the [run guard](VERIFICATION.md#shared-heavy-runs-and-bases), through which every build and test goes, prints it when a run took
  more than five minutes.
- No check is dropped or shortened for this.

## Split units

<a id="working-time-limit"></a>The planning session sizes a unit before it starts and splits a large one into small, verifiable units. A
study may have a time cap; design, implementation and review have none (AGENTS, Agent Rule; DECISIONS Q86).

- Each unit is classified anew and has one owning component and stated completion conditions. A behavior change has tests that fail before
  it and pass after it. A behavior-preserving restructuring shows unchanged results
  ([VERIFICATION](VERIFICATION.md#behavior-preserving-commits)) and comes first.
- If a unit would make an invalid program valid until a later unit lands, the two merge into dev together, except for a defect with
  which a large change may land (AGENTS, Review).
- The plan names the earlier blocking findings and coverage rows each unit inherits; a later blocking finding that repeats an inherited
  finding's cause shares a cause with it.

## Review

The reviewer starts from the problem, names the general rule and tries a shorter or more general design. It checks that the design was
followed and that no symptom fix (AGENTS) remains. Blocking: a defect that the change causes and for which AGENTS (Agent Rule, Review)
asks for a fix (on realistic code a SPEC or contract violation, unsound acceptance, wrong result, internal fault or regression; on
unrealistic code only harm, which an internal fault is), a departure from the design, a symptom fix or a wrong class. In a large change a
defect first found from the second review on, other than a realistic valid program refused, does not block where AGENTS's three conditions hold (DECISIONS Q125); an ACCEPT then names it
and gives the reviewer's two counts of programs with harm, on dev and with the change. Other findings block
nothing: a defect that dev had before the change, a member of the defect's family ([Design](#design) step 1) included, becomes an open
issue, and unrealistic code without harm an entry of [UNSETTLED_CODE](../UNSETTLED_CODE.md). The reviewer states what is wrong, which rule
it breaks and, for a blocking finding, the cause it traces it to (the decision and the input on which it goes wrong), so no other agent
traces it again; it writes no fix, so it never becomes an author of the design or the implementation.

- **The first review has a fixed content** (AGENTS, Agent Rule; DECISIONS Q86): the difference with its coverage table, the results of
  the old/new compile check ([VERIFICATION](VERIFICATION.md#oldnew-compile-check)) and at most 100 programs of the reviewer's own; then
  it ends, without a time limit. No other agent looks for holes in the author's change: there is no attacker, and the Middle's consent labels and runs the moved
  programs and builds none of its own. The reviewer reads UNSETTLED_CODE first and raises nothing that stands there unless harm or
  realistic code is newly found. Each program of a finding comes with one line that says what it does, or is called unrealistic, and with
  its harm as a run showed it, or "no harm found".
- **The check by rewriting** (DECISIONS Q63), before every review of a change that can move a verdict. The author runs the unit's own
  programs, each rewritten without a change of meaning (a name for a Type, a way through a projection, two arguments or the declarations
  in the other order), on the base and on the change: `artifacts/units/m-tools/rewrite_check.py`. A rewritten program that answers
  otherwise than its original on the change, and not so on the base, is mended or stands with its reason on the page for the reviewer.
  A spelling with which a review refuses a unit becomes a rule of the tool, and its program a seed that every later unit runs.
- **Rule R and RegionSolution (DECISIONS Q34, until RegionSolution has landed):** only a failing build or test blocks their landing; every other finding of this section is a PLAN row by name.
- A finding that is not blocking (a note or a condition) gets no repeated review when the implementer applies it only to comments, names
  or document wording, in the unit's last commit, and lists it there. Such a fix re-runs only the test classes whose files it touches; the
  unit's other results on its head (its unit checks, the A5 oracle, the Middle's consent run, the O2 kernel A/B) stand (DECISIONS Q31).
  Any other note becomes an open issue or an entry of UNSETTLED_CODE; one that the implementer applies although it changes behavior is a
  repair and is reviewed as one.

**Diagnostics scope** (DECISIONS Q13). Of the differences in the records a program reports, only these are regressions; the other
blocking findings above stand:

1. an acceptance move the design does not name: a valid program newly rejected, or an invalid one newly accepted;
2. a new `InternalInvariant_Kd` on any program, or a new Language error on a valid program (one the base does not give);
3. a lost independent record: one the base reports and the change no longer reports, other than a removal by rule W.

On unrealistic code without harm each of the three is recorded in UNSETTLED_CODE and blocks nothing (AGENTS, Agent Rule); an
`InternalInvariant_Kd` is harm on any program. A large change is blocked only as stated above (DECISIONS Q125).

- **Rule W** suppresses a record only where its check reads a failed or resting input directly and that input's record, or the
  record it rests on, is still reported (SPEC 23.1.2, "caused only by another reported failure"). Such a removal, and any other
  record added on a program the base already rejects (other than `InternalInvariant_Kd`), is dependent: counted by diagnostic code in
  the commit, never argued and never blocking. An added record is classified in the commit and the queue row either as SPEC's own
  independent record or as a record SPEC does not give (the owner's O-665 (2)); both are counted and neither blocks, and a record SPEC
  does not give has one PLAN open-issue row per cause (class 4, [Open issues](#open-issues)) unless the unit removes it. The Middle's
  consent to a unit that moves A5's verdicts or acceptance (DECISIONS Q23) reports the split.
- The commit names DECISIONS Q13 for each expectation it changes under rule W. Q13 never moves an expectation of acceptance or of an
  independent record.
- A form found outside the unit's rows that is none of 1-3 becomes an open issue, and a pre-existing defect stays one (one row per
  cause, "Open issues" below).
- A heuristic that a second form breaks is not refined.
  - Where the program is rejected anyway, its record is reported.
  - Where the program may be valid, a located `Unsupported_Kd` marks the analysis limit. On a program the base accepts, that is
    regression 1. Replacing an independent Language record with `Unsupported_Kd` is regression 3.
- A unit has one reviewer, a new agent that wrote none of it (AGENTS, Agent Rule). It holds the unit's first review, the design review
  where one is held, and every later one, the implementation review included; a fix after REVISE or after ACCEPT is its repeated review,
  counted as [Repeated reviews](#repeated-reviews) states. A unit across areas adds each other area session's reviewer, who reads the
  hunks of that area and writes no programs (DECISIONS R7-M2). Another session reads a unit's delta (a fix after a review) only where it
  touches files that session's area owns, as that reviewer on its own hunks, or where it adds a return, a rest point or a skipped binding
  on a path MIR reads: then the Middle runs the delta's rows on a CLI of the head (DECISIONS Q23).
- A unit's code is reviewed once (DECISIONS Q31). Because the prototype is the implementation, a design review that [Design](#design)
  step 5 requires reads the design with the prototype's diff so far, and the same reviewer's later rounds read only the diff since
  ([Repeated reviews](#repeated-reviews)); no review or consent of a prototype stage is repeated for an implementation. The Middle's
  consent (DECISIONS Q23) runs once, after the ACCEPT, with the full set ([Completion and landing](#completion-and-landing)).

| Verdict | Design review | Implementation review | Next |
| --- | --- | --- | --- |
| **ACCEPT** | No blocking finding. | No blocking finding. | Implementation, or completion. |
| **REVISE** | The design can be corrected without changing its cause analysis or chosen option. | The implementation and tests can be fixed without changing the approved design. | The planning session fixes the design, or the implementer the change. |
| **REJECT** | The cause analysis or the chosen option must be revised. | The cause analysis or the approved design must be revised. | The planning session revises the analysis or the design; after an implementation review, the implementer changes the implementation to match. |

- A fix starts from the reviewed design or change but never keeps a wrong structure for that reason: reuse the reproducer, valid
  tests and unaffected code, and replace the structure the finding concerns where needed.
- The reviewer first runs the coverage table ([Design](#design) step 4). It reports each missing row with its programs and label, and the
  implementer adds the row to the table and the tests in the same unit (for a defect that a large change lands with, in its repair); a missing row blocks only when its program is a blocking finding.
  Then the reviewer probes beyond the table with its own programs.
- The first review presents together every blocking finding it can check; a repeated one does so within its difference. On a defect fix
  the first review probes the family set ([Design](#design) step 1) on every input the decision reads; a member outside the set is
  reported in that round with the axis it adds and the realistic twins of that axis; those that the change itself gets wrong join the set,
  and those that dev already got wrong become an open issue. A blocking defect found later is still reported, marked as missed earlier,
  introduced by a fix, a departure from the design, or a newly established fact (such as a constraint the implementation revealed).

### Repeated reviews

- The implementer and the reviewer continue as the same agents across reviews; the reviewer of a design review also reviews the
  implementation. Where that reviewer cannot go on, the new one starts from its last page and the diff, never from zero.
- **The difference alone** (DECISIONS Q63): from the second review on nothing outside the list below is read or probed again. The first
  review, the check by rewriting and the joint test answer for the rest. A fault met outside the difference is reported by name; it blocks
  only where the change causes it and [Review](#review) lets it block, else it is recorded as stated there.
- Each repeated review identifies the reviewed version (a commit or a diff snapshot) and its diff from the previous one, and checks:
  1. the previous findings are resolved;
  2. the diff;
  3. the functions it changes, their direct callers and the contracts it changes;
  4. no fix is a symptom fix;
  5. after a design revision, the earlier judgments it invalidated.
- Reviews count per unit, separately for design reviews and implementation reviews, and accumulate: revising the design, returning
  to a design review or an owner answer resets neither count. The diff review after a failed completion check is an implementation
  review.
- A **rejection** (AGENTS, Agent Rule) is a verdict of REVISE or REJECT. After the second one of a unit's design reviews or of its
  implementation reviews, or after two reviews of either kind whose blocking findings share a cause, the symptom is not repaired again:
  the planning session looks for the cause one level higher and states it before the next repair (DECISIONS Q47).
- A unit does not converge at the third rejection of its design or of its implementation. The planning session then suspends the unit,
  goes on with other work and asks the owner ([Owner decisions](#owner-decisions)), unless the cause is record selection only, which it
  decides itself (DECISIONS Q13). The unit's agent starts no new build, removes its heavy-run registration and writes its findings into
  its state file. The change stays on a `held/…` branch with its evidence and merges into neither dev nor main; the unit resumes only on
  the owner's answer or, for record selection, the planning session's decision.
- Beyond the rule for a large change (AGENTS, Review), a review count is never a reason to ACCEPT a change with a blocking defect.

## Owner decisions

At any point, suspend the unit and ask the owner on finding:

- a defect that the unit fixes or causes and whose cause is the language design, or a gap or an ambiguity of SPEC (AGENTS, Agent Rule,
  Fixing defects), except an ambiguity that a SPEC sentence settles without asking ([Documents](#documents)); one that dev had before and
  that the unit only meets is an open issue that says so, and suspends nothing;
- a contradiction in the specification that no DECISIONS entry or owner answer settles, or a SPEC change that would refuse a valid program
  accepted today;
- a realistic valid program that dev accepts and the change refuses, where that cannot be fixed (AGENTS, Agent Rule);
- a significant measured slowdown of generated code (a rise of compile time starts a repair unit instead: AGENTS, Performance and
  Compiler Structure);
- a way to make the specification simpler and cleaner by unifying concepts;
- a unit that does not converge, except on record selection: about diagnostics the owner is asked only acceptance, soundness and SPEC
  questions, and the planning session decides which records a rejected program reports (DECISIONS Q13);
- a disagreement between sessions on a unit across areas, except on a reading ([Design](#design) step 5).

The report goes through the Coordinator and makes one proposal, not a list of options (AGENTS, Agent Rule; DECISIONS Q47): the best way
found; a short Kimigayo program that shows what changes or, where no program shows it, the code concerned; its cost; and the question
whether to proceed. It names the SPEC sections and the evidence (for a unit that does not converge, each review's findings and the cause
analysis one level higher, which often puts a behavior-preserving restructuring before one rule). Each cause, cost or price it gives is
measured in the round that raises the question, never estimated. The Coordinator keeps the questions in the board's owner outbox and
records them in PLAN. Independent units continue.

## Open issues

PLAN's open issues hold one row per cause (DECISIONS Q17).

- **Unrealistic code without harm** is no open issue: it is an entry of [UNSETTLED_CODE](../UNSETTLED_CODE.md), in the form given there,
  by the planning session's document request, and never in PLAN too (AGENTS, Agent Rule). An older row of PLAN is judged so when its turn
  comes, not before, and then moves.
- **Intake.** A finding outside a unit's rows joins the row of its cause; only a new cause opens a row, numbered by the Coordinator at
  the document request. A row names its owning area and, where one is planned, the unit that removes it. Optional items and candidates
  are not open issues: they stay in the unit's commit or design notes.
- **Closing.** Each area session keeps one implementer lane on its area's open issues, in this order: a defect with which its own large change landed (DECISIONS Q125), wrong code or unsound
  acceptance, `InternalInvariant_Kd`, a valid program rejected, then the rest (classes 1 to 4). Per milestone an area closes at
  least as many rows as it opens; the Coordinator reports the counts with the milestone's area sizes.
- **Rows.** The Coordinator merges PLAN rows of one cause and removes a row when its landing closes it.

## Completion and landing

1. A unit's checks have a light and a full set (DECISIONS Q187).
   - **Light,** at each step, each mend and each join with a new dev: one strict build a head, the near classes (the test classes of the
     changed files and of the coverage table), `ArchitectureRulesTest` and the unit's own programs; at a join also the classes of both
     sides where files or rows meet.
   - **Before the first review:** the light set, the old/new compile check
     ([VERIFICATION](VERIFICATION.md#oldnew-compile-check)), the check by rewriting and the scaling row of a new recursion.
   - **Full, once,** after the review's ACCEPT, on the head joined with the newest dev: the completion checks that
     [VERIFICATION](VERIFICATION.md#verification-scope) requires, with each class that has a program which the compile check moved, the
     allocation and scaling classes, the related natives and milestones, the near classes in a Debug build, the two snapshot classes,
     whose differences the queue row names, and where required the Middle's consent run and the O2 kernel A/B. None of it runs beside
     a review. The 32 dearest test methods run in the window alone, unless the change touches what they measure (from the day on which
     `verify.ps1` has their list). After a mend the failed checks and those that the mend can move run again, not the whole set.

   A fix after a review or a failed check is a repair and is reviewed and checked as its difference
   ([Implementation](#implementation), Repairs). What the full set finds is such a fix and no rejection, and counts as found in the
   first review; a REVISE of that fix is a rejection. A fix to comments, names or wording only follows [Review](#review). The whole
   suite is none of these checks: it runs once, in the window (DECISIONS Q64). A unit that changes a path of every program may ask the
   Coordinator for a whole run before it is ready.
2. Commit, associate the evidence with `scripts/verify-commit.ps1`, push the unit's branch (AGENTS Verification and Delivery) and add
   a queue row on the board.
3. The commit states the root cause, the concept changed, the sites sharing the cause, the deletions, the rejected options and what
   remains unverified.
4. The Coordinator lands queued units on dev in [windows](#windows).
5. After a window lands, the Coordinator deletes its units' branches on `origin` and locally, and each session removes its own
   worktrees of landed units. Unmerged and `held/` branches stay.

### Windows

A window merges queued units onto dev, verifies them once and lands them together (DECISIONS Q15).

- **Entry.** A unit enters when its review is ACCEPT, its unit checks ([VERIFICATION](VERIFICATION.md#verification-scope), no
  Session of its own: DECISIONS Q20) passed on a base at most three windows old (DECISIONS Q26), and its queue row names its branch
  head (the Coordinator's docs commit included), its Unit check classes, its expected record and acceptance moves, and the PLAN rows of a
  defect that it lands with (DECISIONS Q125). When the base
  is older, the Coordinator's kit merges the newest dev into the head; a clean merge whose hunks are none within 3 lines of dev's,
  built strictly and passing the light set and the ratchet, enters as that merge, and a conflict, a failed check or
  a near hunk returns the unit to its session. A unit that changes runtime code or code generation also names its O2 kernel A/B, and
  a unit that moves A5's verdicts or acceptance its A5 oracle, each against the newest dev
  ([VERIFICATION](VERIFICATION.md#verification-scope); DECISIONS Q23, Q24). A repaired unit enters on its first round's results with
  the checks of its difference (DECISIONS Q33).
- **Moves.** A unit moves acceptance when a program it changes goes from rejected to accepted or back; it moves records when only
  the records of programs that stay rejected change.
- **Size.** At most five units that move records or acceptance, and at most one unit that moves acceptance per area (Front, Middle, Back),
  or two when each names its expected moves from its own A5 oracle on the newest dev (a repaired unit: its first round's oracle and its
  difference's programs), their files meet "Files" below, and the union of their Unit check classes passed on their merge before the
  window; a record difference the window's G-O attributes to neither unit (INTERACTION) takes the later-Ready unit out, and the window
  runs again (DECISIONS Q18, Q32), but for a difference that Run exempts. Documentation-only, test-only and behavior-preserving units fill
  the window up to eight units.
- **Files.** Units of one window share no file except PLAN's table end, separate DECISIONS entries and separate named constants or rows of a ratchet or pin
  test (`ArchitectureRulesTest`, `KimiLibraryShapeTest`) that `git merge-tree` merges cleanly (DECISIONS Q20), and any other file
  whose units merge cleanly with no two units' hunks overlapping or within 3 lines (DECISIONS Q21). An overlap waits for the
  next window, in order of readiness.
- **Run.** The Coordinator merges the units onto dev, builds the solution with warnings as errors and runs the heavy set once: the default
  Session with the diagnostic snapshot against the shared base and every native fixture (a fixture whose inputs match the base's passed
  result within 72 hours is reused, VERIFICATION), the milestones, the CLI harnesses (`test-cli` only when the window changes the command
  line's paths, DECISIONS Q24) and a semantic write, and beside them each unit's gates and long program lists on the merge (DECISIONS
  Q33) and the slow part of the old/new compile check ([VERIFICATION](VERIFICATION.md#oldnew-compile-check)). The window's opening line
  names each unit's expected moves. Another difference is attributed first: a move that a unit's design states, or that its session
  labels as right in the slow part, is added to its line; any other is a repair of that unit or takes it out (Failure), except on
  unrealistic code without harm, where it is recorded in UNSETTLED_CODE and the unit stays, and except for a defect with
  which a large change may land (AGENTS, Agent Rule).
- **Failure.** The unit's session mends a failing row while the window waits, before its quiet (a row on unrealistic code without harm as
  [Design](#design) step 4 states); the window then runs on the mended merge the failed classes, those that the mend can move, both
  snapshots and every native whose inputs changed, not the whole suite again (DECISIONS Q64). A unit whose mend needs more than an hour or
  a second review round leaves the window, and the window runs again. When a failure names no unit, the units are split in halves until it
  does.
- **Close.** The Coordinator associates the evidence with `scripts/verify-commit.ps1`, pushes dev, seeds the shared base and closes
  the board rows. No push that changes verification inputs reaches dev outside a window.
