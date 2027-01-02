// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // R7-C4 commit 0 (PLAN G172; design Revision 2 §3.3 and §7, the delta check's D2-C2): associated-Type inference evaluates one
    // component of definitions per request, in an order where each component follows those it reads, so no request nests in another.
    // A one-value chain of 10,000 definitions (valid by SPEC 8.5.5: every X is i32) is 10,000 requests in sequence; a two-value ring of
    // 10,000 definitions (valid by SPEC 8.3.3 Finality: every X and Y is i32) is one component whose held states pass OQ2's items
    // (65,536), one Resource record at its least definition by name (SPEC 8.3.3 Limits, 23.1.1), as is a ring of 9 (the model's 65,536
    // states: past the bound). The record is AnalysisLimit_Kd naming its bound (the owner's O-484 (3 ii)); dev's nested batches recurse once
    // per definition of the chain.
    // R7-C4 (C4 ruling 11; design §3.3 and §6): a request evaluates the model's held states (`value_model_r2.py shapes`): each held state
    // keyed by (binding, hold n Reach(binding)), its own run collecting only its binding's sources, the requirements' Types read with the
    // definition's bindings held. Rings of 4, 6 and 8 definitions (valid by SPEC 8.3.3 Finality) are one component each; a two-value chain
    // of 30 (valid by SPEC 8.5.5) is 31 components of one definition. Each is accepted, every read in its reader's Reach (the validator).
    // C4 ruling 17 C2 (design §6's scaling rows, the counts the model's `value_model_r2.py shapes`, labelled before any run; each valid,
    // every value i32): `over` at 30 and 40 (acyclic in its real reads; the model's 64 and 84 plus Z.Y, a binding the program's Z declares,
    // since CC has two values, and the model's `over` leaves out), the diamond ladder (3n + 1 one-binding components), the ladder and the
    // two-value chain with a back edge (one component each). O-639 (e) Reach r2.0 F1 (r2.2): every binding reads its row SCC's closure node,
    // which reads every binding of the SCC, so the chain's C0.Y and Cn.X, outside the model's value SCC, join every Reach: its states are
    // the model's times about 1.86 to 1.87 (352 and 21,594 become 654 and 40,374), the same growth.
    // O-639 (e) AD-D (PLAN G1795): a premise-read chain (each definition naming the next one's binding in an identity premise of its
    // Constraints; valid by SPEC 8.5.5, every X i32, in prc-min-v's form since O-639 (e) A4-2: each definition also states
    // `A.(Source).Element is i32`, without which it is invalid by the SPEC revision, U-SPEC r2.1, R7-M271) of 30 and 60 is 31 and 61
    // one-binding components in order, one held state each:
    // discovery reads the premises, so each definition follows the one its runs read (dev: a read outside Reach, InternalInvariant_Kd).
    // O-639 (e) A1e (design §5, C4; valid by SPEC 8.6.2, 8.5.5): eligibility entries by the heirs' name closures. A chain of N heirs
    // whose last base names a hole (N entries, each an SCC of its own: N + 1 states) and AD-D's chain of N holes in a pass with one entry
    // (each Cover its one hub: N + 2) are linear. A cyclic chain of N heirs (elig-held's shape: one SCC, its Reads through its hub, 2N
    // edges) is one Reach, so a held state is keyed by its whole hold (R7-C4): E's value reads each entry once under it, N Unknown states and
    // its own; then the first entry's request reads each entry at its longest hold, N Proven states, each the answer at every smaller hold
    // (Lemma M, ProvenAtLarger): 2N + 1, also past the 361 heirs of the bound below. A Proven comparison stands though the header of B's `get`
    // is open (PLAN G3554), but where `get` writes a clause (`clause`: `T is One<E.(Kind).Tag>`, whose proof reads the value): its entries stay
    // Unknown until the header closes, so each hold evaluates them again, N(N + 1)/2 states, E's one, and one more for each heir (A4-2 below).
    // InferenceStateLimit bounds these (SPEC 8.3.3 Limits; 362 heirs reach it (the Fact below); DECISIONS R7-M271, PLAN G1908).
    // An heir naming a hole only through its Contract's parent's Type argument (d2) gets its entries: 7 states, 3 when the parent's
    // arguments are not walked. One naming it only in its Contract's formation Type (C2), or in the clauses of the struct enclosing its
    // group (C3), gets its entry: 2 states each, 1 when that part is not walked.
    // O-639 (e) A4-2 (U-SPEC r2.1's heir model; DECISIONS R7-M275; OE-376 item 3): a design consequence: the route reads the gate's
    // eligibility (SPEC 8.2.3 (4)) under the binding's hold (R7-M271 HeldFact), one more held state per heir whose eligibility it reads:
    // the cyclic chain with the clause is N(N + 1)/2 + 1 + N (the limit still first reached at 362 heirs), d2's row 9, C2's and C3's rows 3 each.
    // PLAN G3554: d2 with N heirs below Da is (N * N + 11N + 12) / 2 states, 12 at N = 1 for 9 before: the judge of an heir's `is G<E>` now proves
    // G's premise `E is Kind` by E's check, which reads Da.(C).X and so asks Da's and Db's `is C`, whose parent is G again. Five states are new, `Da is C`
    // under {Da G, Db G}, `Db is C` under {Da G, Da C, Db G}, `Da is G` under {Da C}, `Db is G` under {Da G, Da C} and {Da C, Db C}, and two are not
    // evaluated, `Db is G` and `Db is C` under nothing: a state Proven at a hold answers every smaller hold of the same values (Lemma M), so from 5
    // heirs on there are fewer than the (N + 2)^2 of before (111 for 144 at 10, 621 for 1,024 at 30). The states of the cyclic chain with the clause are Unknown: PLAN G1908.
    // O-639 (e) AD (design §7, OE-27 item 5): an identity-premise chain (inf-id's head on every definition; valid by SPEC 8.5.5 (10c),
    // 8.2.3, every X i32) of 30 and 60 is 31 and 61 one-binding components in order, one held state each, whose two evidence Types are
    // one only in the definition's head: the row asserts the states, linear in N, and no record (no head image is pending, OE-254 item 2).
    // A chain of values with a premise at each link (`G<C(i+1).(CC).X>.(CC).X` with `T is Copy`; valid by SPEC 8.5.5, every X i32) of 30 and
    // 60 is 32 and 62 one-binding components in order, G's own among them, one held state each.
    // PLAN Q-1724: a state is evaluated again where it read one with no answer; every source of a state names what it waits for, so there are at most
    // three evaluations a state here, whatever the size. The states and the verdict are one in every order; the sizes that show the growth alone
    // (8, 60, 361, 362) stay in the written one for their time.
    [Theory]
    [InlineData("ring", 4, 364)]
    [InlineData("ring", 6, 4122)]
    [InlineData("ring", 8, 41080)]
    [InlineData("two-value chain", 30, 62)]
    [InlineData("over", 12, 29)]
    [InlineData("over", 30, 65)]
    [InlineData("over", 40, 85)]
    [InlineData("diamond ladder", 30, 91)]
    [InlineData("ladder, back edge", 4, 590)]
    [InlineData("ladder, back edge", 8, 18114)]
    [InlineData("two-value chain, back edge", 4, 654)]
    [InlineData("two-value chain, back edge", 8, 40374)]
    [InlineData("premise-read chain", 30, 31)]
    [InlineData("premise-read chain", 60, 61)]
    [InlineData("heir chain", 30, 31)]
    [InlineData("heir chain", 60, 61)]
    [InlineData("cyclic heir chain", 30, 61)]
    [InlineData("cyclic heir chain", 60, 121)]
    [InlineData("cyclic heir chain", 361, 723)]
    [InlineData("cyclic heir chain", 362, 725)]
    [InlineData("cyclic heir chain, clause", 30, 496)]
    [InlineData("cyclic heir chain, clause", 60, 1891)]
    [InlineData("cyclic heir chain, clause", 361, 65703)]
    [InlineData("hole chain over one heir", 30, 32)]
    [InlineData("hole chain over one heir", 60, 62)]
    [InlineData("heir through a parent's argument", 1, 12)]
    [InlineData("heir through a parent's argument", 10, 111)]
    [InlineData("heir through a parent's argument", 30, 621)]
    [InlineData("heir through a formation Type", 1, 3)]
    [InlineData("heir in a group in a struct", 1, 3)]
    [InlineData("identity-premise chain", 30, 31)]
    [InlineData("identity-premise chain", 60, 61)]
    [InlineData("value and premise chain", 30, 32)]
    [InlineData("value and premise chain", 60, 62)]
    public void AComponentEvaluatesTheModelsHeldStates(string shape, int size, int states)
    {
        var written = Shape(shape, size);
        foreach (var program in size is 8 or > 40 ? [written] : Verification.AssociatedInferenceWorkloads.InThreeOrders(written))
        {
            var c = MinimalEmissionTest.Analyze(program);
            Assert.Equal((shape, size, states, 0), (shape, size, c.Binding.InferenceStates, CompilationTestHelper.PublishedErrors(c).Length));
            Assert.True(c.Binding.InferenceEvaluations <= 3 * states, $"{shape} {size}: {c.Binding.InferenceEvaluations} evaluations of {states} states");
            Assert.True(c.Generate(TextWriter.Null), $"{shape} {size}: {MinimalEmissionTest.Describe(c)}");
        }
    }

    // PLAN G3554 (review 2, point 3): a request proves each `T is C` once for a hold and a state of the premises, so a condition that asks one
    // conformance at 2^n occurrences takes 3n + 3 proofs over Terms and n + 3 over Contracts (42,987 at 10 each without the store, and no end at 20).
    // In a cycle (PLAN Q-1724) the condition meets a value with no answer yet, and what it asks from there on is not proven, by a later source of the same
    // evaluation neither (PLAN G4151): 6n + 17 proofs (a multiple of 2^n when it was). 14 levels stay under the premise limit, which 16 pass (SPEC 8.3.3, DECISIONS Q104).
    // PLAN G3663, G3460, G1023, G2313: the proofs below an open obligation are kept too, so the checks outside a request ask each
    // conformance once and count here: 10n + 4, 2n + 4 and 2n + 7 more. What a Type asks twice at each of its n layers takes 4n proofs (`pair`) and 2n (`argument`), and
    // n(3n + 1) / 2 where each of the n Types written is judged by itself (`clause`).
    [Theory]
    [InlineData("shared condition, Terms", 10, 137)]
    [InlineData("shared condition, Terms", 20, 267)]
    [InlineData("shared condition, Contracts", 10, 37)]
    [InlineData("shared condition, Contracts", 14, 49)]
    [InlineData("shared condition in a cycle", 10, 104)]
    [InlineData("shared condition in a cycle", 14, 136)]
    [InlineData("asked twice, clause", 10, 155)]
    [InlineData("asked twice, clause", 24, 876)]
    [InlineData("asked twice, pair", 10, 40)]
    [InlineData("asked twice, pair", 24, 96)]
    [InlineData("asked twice, argument", 10, 20)]
    [InlineData("asked twice, argument", 24, 48)]
    public async Task ARequestProvesEachConformanceOnce(string shape, int size, int proofs)
    {
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MinimalEmissionTest.Analyze(Shape(shape, size)), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var c = await run;
        Assert.Equal((shape, size, proofs, 0), (shape, size, c.Binding.RequestProofWork, CompilationTestHelper.PublishedErrors(c).Length));
    }

    // SPEC 8.3.3 Limits (PLAN G3461): each step asks for a taller Type, one (`one`) or two (`two`, 2^n of them below the height of a Type), without an end, also
    // where the use forms the associated Type that grows (`form`). The proof ends at the located limit once it has asked ProofLimit conformances (no answer in 60 s before).
    [Theory(Timeout = 60000)]
    [InlineData(
        "one",
        "contract C\n    associate X\ncontract D\n    associate Y\nstruct P<T is C>\n    T.(C).X is D\n    Self is D\n    associate Y is T.(C).X.(D).Y\nstruct K<U>\n    Self is C\n    associate X is P<K<Option<U>>>\nstruct Z\n    public let z: Option<P<K<i32>>.(D).Y>\n()",
        "AnalysisLimit_Kd: associate X is P<K<Option<U>>> | AnalysisLimit_Kd: public let z: Option<P<K<i32>>.(D).Y> | TypeHeightLimit_Kd: public let z: Option<P<K<i32>>.(D).Y>")]
    [InlineData(
        "two",
        "contract E\ncontract Has0\n    associate Item0\ncontract Has1\n    associate Item1\nstruct P<T>\n    Self is Has0\n    associate Has0.Item0 is W<P<Option<T>>>\n    Self is Has1\n    associate Has1.Item1 is W<P<(T, T)>>\nstruct W<T is Has0 and Has1>\n    T.(Has0).Item0 is E\n    T.(Has1).Item1 is E\n    Self is E\nstruct Z\n    public let z: Option<W<P<i32>>>\n()",
        "AnalysisLimit_Kd: associate Has0.Item0 is W<P<Option<T>>> | AnalysisLimit_Kd: public let z: Option<W<P<i32>>>")]
    [InlineData(
        "form",
        "contract Holder\n    associate Element\ncontract Mk\n    associate Next\nstruct G<T is Mk>\n    T.(Mk).Next is Holder\n    Self is Holder\n    associate Element is Option<T.(Mk).Next.(Holder).Element>\nstruct S<T>\n    Self is Mk\n    associate Next is G<S<Option<T>>>\nfunc use<X is Holder>(x: ref/X)\n    let o: Option<X.Element> = .None\n    ()\nfunc f(x: ref/G<S<i32>>) => use(x)\n()",
        "AnalysisLimit_Kd: associate Next is G<S<Option<T>>> | AnalysisLimit_Kd: func f(x: ref/G<S<i32>>) => use(x)")]
    public async Task AProofThatGrowsWithoutAnEndIsALimit(string form, string program, string records)
    {
        var found = await Task.Run(() => CompilationTestHelper.RecordsAtLines(program), TestContext.Current.CancellationToken);
        Assert.Equal((form, records), (form, string.Join(" | ", found)));
    }

    // SPEC 15.3.5, Fixed points (PLAN G4267): a binding that is a larger instance of the Type that stores it has no last Type, so Owned and Transferable of an instance read it by its summary
    // (no answer in 20 s before): by one part of it or two, by a second step, below a binder's layer, after a form that a premise gives, and behind an adapter whose own binding does not
    // grow (`behind`). What is asked and the normal forms made for it grow with the height n of the argument.
    [Theory(Timeout = 60000)]
    [InlineData("one", "struct Node<T, F is Grp<T>> {origin o}\n    public let next: Array<F.(Grp<T>).Place{o}>\n", "Node<Array<T>, Fam<Array<T>>>{o}", "func f(n: ref/Node<#, Fam<#>>{static}) => both(n)\n")]
    [InlineData("two", "struct Node<T, U, F is Grp<T>, G is Grp<U>> {origin o}\n    public let next: Array<F.(Grp<T>).Place{o}>\n    public let also: Array<G.(Grp<U>).Place{o}>\n", "Node<Array<T>, Option<T>, Fam<Array<T>>, Fam<Option<T>>>{o}", "func f(n: ref/Node<#, #, Fam<#>, Fam<#>>{static}) => both(n)\n")]
    [InlineData("step", "contract Hop\n    associate To\nstruct Node<T, F is Grp<T>> {origin o}\n    F.(Grp<T>).Place{o} is Hop\n    public let next: Array<F.(Grp<T>).Place{o}.(Hop).To>\nstruct Step<T> {origin o}\n    Self is Hop\n    associate Hop.To is Node<T, Fam<T>>{o}\n", "Step<Array<T>>{o}", "func f(n: ref/Node<#, Fam<#>>{static}) => both(n)\n")]
    [InlineData("layer", "struct Node<s/T, F is Grp<T>> {origin o}\n    s is arc or obj\n    T is ObjectPayload\n    F.(Grp<T>).Place{o} is ObjectPayload\n    public let next: Array<s/F.(Grp<T>).Place{o}>\n", "Node<arc/Array<T>, Fam<Array<T>>>{o}", "func f(n: ref/Node<arc/Array<#>, Fam<Array<#>>>{static}) => both(n)\n")]
    [InlineData("premise", "struct Node<T, F is Grp<T>> {origin o}\n    public let next: Array<F.(Grp<T>).Place{o}>\n", "Node<Array<T>, Fam<Array<T>>>{o}", "func f<F is Grp<#> and Owned and Transferable>(n: ref/Node<#, F>{static}) -> ()\n    F.(Grp<#>).Place{static} is Node<Array<#>, Fam<Array<#>>>{static}\n    both(n)\n")]
    [InlineData("behind", "struct Node<T, F is Grp<T>> {origin o}\n    public let next: Array<F.(Grp<T>).Place{o}>\nstruct Wrap<T, X is Grp<T>>\n    Self is Grp<T>\n    associate Grp<T>.Place{origin o} is Option<X.(Grp<T>).Place{o}>\n    let one: i32\n", "Node<Array<T>, Wrap<Array<T>, Fam<Array<T>>>>{o}", "func f(n: ref/Node<#, Wrap<#, Fam<#>>>{static}) => both(n)\n")]
    public async Task AnInstanceReadsABindingByItsSummary(string form, string node, string place, string use)
    {
        var cancel = TestContext.Current.CancellationToken;
        var work = new long[3];
        for (var i = 0; i < work.Length; i++)
        {
            work[i] = await Task.Run(() => Work(8 << i), cancel);
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{form}: {string.Join(", ", work)}");
        Assert.True(MirBorrowsTest.Grows(work, 2), $"{form}: {string.Join(", ", work)}");

        long Work(int n)
        {
            var c = CompilationTestHelper.ParseSuccess(
                "func both<T is Owned and Transferable>(x: ref/T) => ()\ncontract Grp<T>\n    associate Place{origin o}\n" + node + $"struct Fam<T>\n    Self is Grp<T>\n    associate Grp<T>.Place{{origin o}} is {place}\n    let one: i32\n" +
                use.Replace("#", string.Concat(Enumerable.Repeat("Array<", n)) + "i32" + new string('>', n), StringComparison.Ordinal));
            Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
            return c.Binding.CapabilityEvaluationWork + c.Binding.ContractPartWork;
        }
    }

    // SPEC 8.3.3, 15.3.5 (PLAN G4267): a Contract that names itself is an error at its declaration, and a binding that steps to the Type it names grows through that projection, without an
    // end either. The check ends, with the one record (no answer in 20 s before).
    [Fact(Timeout = 60000)]
    public async Task ABindingThatGrowsThroughAProjectionEnds()
    {
        const string Program = "func need<T is Owned>(x: ref/T) => ()\ncontract Has\n    associate Child is Has\ncontract Iter\n    associate Deeper\nstruct Stage<W is Iter>\n    let w: Array<W.(Iter).Deeper>\nstruct Walk<N is Has>\n    Self is Iter\n" +
            "    associate Iter.Deeper is Stage<Walk<N.(Has).Child>>\n    let at: N\nstruct Nd\n    Self is Has\n    associate Has.Child is Nd\n    let v: i32\nfunc f(s: ref/Stage<Walk<Nd>>) => need(s)\n()";
        var found = await Task.Run(() => CompilationTestHelper.RecordsAtLines(Program), TestContext.Current.CancellationToken);
        Assert.Equal("CyclicBinding_Kd: contract Has", string.Join(" | ", found));
    }

    // A condition that asks n conformances of one Type is a proof of n + 1, and ProofLimit is the most (valid by SPEC 8.8.1, the longer one past the limit).
    [Theory]
    [InlineData(Kimi.Compiler.Binding.ProofLimit - 1, "")]
    [InlineData(Kimi.Compiler.Binding.ProofLimit, "AnalysisLimit_Kd: func use(w: ref/W<L>) => need(w)")]
    public void AProofAsksNoMoreConformancesThanItsLimit(int asked, string records)
    {
        var all = Enumerable.Range(0, asked).ToArray();
        var program = string.Concat(all.Select(static i => $"contract C{i}\n")) + "contract K\nstruct L\n" + string.Concat(all.Select(static i => $"    Self is C{i}\n")) +
            $"struct W<T>\n    Self is K when {string.Join(", ", all.Select(static i => $"T is C{i}"))}\nfunc need<T is K>(t: ref/T)\n    ()\nfunc use(w: ref/W<L>) => need(w)\n()";
        CompilationTestHelper.AssertRecordsAtLines($"{asked}", program, records);
    }

    // SPEC 8.3.3: whether a limit is reached never depends on the order of checks. Each definition of a chain asks the next one's conformance (Box<N> is K where N is T), which
    // is verified on the way where it is not yet: a verification counts its own proofs, so a chain longer than ProofLimit is accepted in both orders. It
    // keeps the table from one proof to the next, though, so beside the limit the order can still decide (UNSETTLED_CODE, Q-1842's review row 1).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVerificationOnTheWayCountsItsOwnProofs(bool reversed)
    {
        const int Length = Kimi.Compiler.Binding.ProofLimit + 50;
        var definitions = Enumerable.Range(0, Length).Select(static i => $"struct N{i}\n    Self is T\n    associate Child is Box<N{i + 1}>\n");
        var program = "contract K\ncontract T\n    associate Child is K\nstruct Leaf\n    Self is K\nstruct Box<X>\n    Self is K when X is T\n" +
            $"struct N{Length}\n    Self is T\n    associate Child is Leaf\n" + string.Concat(reversed ? definitions.Reverse() : definitions) + "()";
        CompilationTestHelper.AssertRecordsAtLines($"{reversed}", program, string.Empty);
    }

    [Fact]
    public void AChainOfTenThousandDefinitionsStaysWithinTheStack()
        => CompilationTestHelper.AssertBindingRecordsAtLines("chain 10000", Verification.AssociatedInferenceWorkloads.OneValueChain(10000), string.Empty);

    // One held state a definition over 2,000 links of a value and a premise, G's own beside them, and no record.
    [Fact]
    public void AChainOfTwoThousandValuesAndPremisesIsOneStateADefinition()
    {
        var c = MinimalEmissionTest.Analyze(Shape("value and premise chain", 2000));
        Assert.Equal((2002, 0), (c.Binding.InferenceStates, CompilationTestHelper.BindingErrors(c).Length));
    }

    // A class, so a collection, of its own, which runs beside the others (LongestCollectionsFirst).
    public sealed class RingTests
    {
        // C4 ruling 17 C4: 65,536 states over 20,000 bindings, the decision at the limit reading every binding once. PLAN Q-1724: each state reads the
        // next one's, so a run inside the run that read it nested 17,000 deep, past the stack; they are evaluated from one list.
        [Fact]
        public void ARingOfTenThousandDefinitionsStaysWithinTheStack() => AssertOneLimitRecord(10000);

        // C4 ruling 17 B2, C1 (the review's probes, labelled before any run, `C4\review-rev3.md` §1): past the bound the component's one
        // AnalysisLimit_Kd is at its least definition by full name, in every declaration order (nest9: GA.R0 before GB.R0), and a binding's
        // Error that stands is its conformance's own record beside it (std9: R0.Z's constant sources i32 and i64; conf9: R5.X's), whichever
        // of the contract's values or the sources is declared first; no other definition reports a Language record for a Resource failure.
        // Each entry names a record's code and the definition whose `Self is RC` holds it; the headers' records over a failed conformance stay
        // open (dependent). C4 ruling 19 D1 (the delta read's lim-dup, lim-layout and lim-dup-r1, labelled before any run by SPEC 8.3.3 Limits,
        // 23.1.1-23.1.2): std9-ok whose least definition's declaration fails (R0's header `{origin h, origin h}`: DuplicateBinding_Kd; R0
        // holding `var next: Option<R0>`: InvalidInlineLayout_Kd) still holds the component's one AnalysisLimit_Kd, written on every path of
        // R0's conformance check, its early exit included, and no other definition reports a Language record for its Resource failure; the twin
        // fails R1's header instead. C4 ruling 20: the header's own record is independent of the limit (its check reads the header or the
        // layout, not the inference), so the rows read the header codes too: DuplicateBinding_Kd and InvalidInlineLayout_Kd at the declaration
        // (an entry's third part names its site, else the definition's `Self is RC`). C-545 B2 (F's twins rv1-f and
        // rv1-s, labelled before any run by SPEC 8.3.3 Limits, 23.1.1-23.1.2): std9-ok whose contract and definitions gain
        // `g(self: ref/Self, x: ref/Box)`, Box resting on a syntax recovery (lim-box) or well formed (lim-box-s), still holds the one
        // AnalysisLimit_Kd at R0, which depends on nothing the check found, and no AssociatedTypeInferenceFailed_Kd; records of a check
        // reading Box (g's comparison) may rest.
        [Theory]
        [InlineData("std9-z1", "AnalysisLimit_Kd@struct R0 | AssociatedTypeInferenceFailed_Kd@struct R0")]
        [InlineData("std9-z2", "AnalysisLimit_Kd@struct R0 | AssociatedTypeInferenceFailed_Kd@struct R0")]
        [InlineData("std9-ok", "AnalysisLimit_Kd@struct R0")]
        [InlineData("conf9", "AnalysisLimit_Kd@struct R0 | AssociatedTypeInferenceFailed_Kd@struct R5")]
        [InlineData("conf9-reversed", "AnalysisLimit_Kd@struct R0 | AssociatedTypeInferenceFailed_Kd@struct R5")]
        [InlineData("nest9", "AnalysisLimit_Kd@struct GA")]
        [InlineData("nest9-reversed", "AnalysisLimit_Kd@struct GA")]
        [InlineData("lim-dup", "AnalysisLimit_Kd@struct R0 {origin h, origin h} | DuplicateBinding_Kd@struct R0 {origin h, origin h}@struct")]
        [InlineData("lim-layout", "AnalysisLimit_Kd@struct R0 | InvalidInlineLayout_Kd@struct R0@struct")]
        [InlineData("lim-dup-r1", "AnalysisLimit_Kd@struct R0 | DuplicateBinding_Kd@struct R1 {origin h, origin h}@struct")]
        [InlineData("lim-box", "AnalysisLimit_Kd@struct R0")]
        [InlineData("lim-box-s", "AnalysisLimit_Kd@struct R0")]
        public void TheLimitRecordIsTheComponentsOneAndAStandingErrorStays(string form, string records)
        {
            var ok = Verification.AssociatedInferenceWorkloads.RingWithZ(true, "i32");
            var program = form switch
            {
                "std9-z1" => Verification.AssociatedInferenceWorkloads.RingWithZ(true, "i64"),
                "std9-z2" => Verification.AssociatedInferenceWorkloads.RingWithZ(false, "i64"),
                "std9-ok" => ok,
                "lim-dup" => ok.Replace("struct R0\n", "struct R0 {origin h, origin h}\n", StringComparison.Ordinal),
                "lim-layout" => ok.Replace("struct R0\n", "struct R0\n    var next: Option<R0>\n", StringComparison.Ordinal),
                "lim-dup-r1" => ok.Replace("struct R1\n", "struct R1 {origin h, origin h}\n", StringComparison.Ordinal),
                "lim-box" or "lim-box-s" => $"open struct L0<X>\n    public var n: i32 = 0\nopen struct Box : L0<i32{(form == "lim-box" ? string.Empty : ">")}\n" +
                    ok.Replace("    func f(self: ref/Self) -> Self.Z\n", "    func f(self: ref/Self) -> Self.Z\n    func g(self: ref/Self, x: ref/Box) -> i32\n", StringComparison.Ordinal)
                        .Replace("    public func f(self: ref/Self) -> i32 => 0\n", "    public func f(self: ref/Self) -> i32 => 0\n    public func g(self: ref/Self, x: ref/Box) -> i32 => 0\n", StringComparison.Ordinal),
                "conf9" => Verification.AssociatedInferenceWorkloads.RingWithConflict(),
                "conf9-reversed" => Verification.AssociatedInferenceWorkloads.Reversed(Verification.AssociatedInferenceWorkloads.RingWithConflict()),
                "nest9" => Verification.AssociatedInferenceWorkloads.NestedRing(),
                _ => Verification.AssociatedInferenceWorkloads.Reversed(Verification.AssociatedInferenceWorkloads.NestedRing()),
            };
            var expected = records.Split(" | ").Select(x => x.Split('@')).Select(x => $"{x[0]}@{program.IndexOf(x.Length > 2 ? x[2] : "Self is RC", program.IndexOf(x[1] + "\n", StringComparison.Ordinal), StringComparison.Ordinal)}");
            var actual = CompilationTestHelper.BindingErrors(MinimalEmissionTest.Analyze(program))
                .Where(static x => x.Code is nameof(Kimi.DiagnosticCode.AnalysisLimit_Kd) or nameof(Kimi.DiagnosticCode.AssociatedTypeInferenceFailed_Kd) or
                    nameof(Kimi.DiagnosticCode.DuplicateBinding_Kd) or nameof(Kimi.DiagnosticCode.InvalidInlineLayout_Kd)).Select(static x => $"{x.Code}@{x.Span.Start}");
            Assert.Equal((form, string.Join(" | ", expected.Order(StringComparer.Ordinal))), (form, string.Join(" | ", actual.Order(StringComparer.Ordinal))));
        }

        [Fact]
        public void ARingPastTheBoundIsOneResourceRecordAtItsLeastDefinition() => AssertOneLimitRecord(9);

        // PLAN Q-1724 (SPEC 8.3.3 Limits, 23.1.2; IMPL A.4): a ring is one component whatever its size: accepted, or one record a definition that
        // has no Type, or past the bound the one limit at the least definition, never a stack overflow. In the rings of 8,000 every header names a
        // value that has none, so each binds inside its conformance's check: one that asked there for the conformance that it names, for a proof
        // that no header needs, checked the 8,000 conformances one inside the other. A ring of written values (SPEC 8.5.1) is one record, at the
        // conformance that is checked first, the first declared.
        [Theory]
        [InlineData("open", 3, 3, "AssociatedTypeInferenceFailed_Kd")]
        [InlineData("open", 100, 100, "AssociatedTypeInferenceFailed_Kd")]
        [InlineData("open", 8000, 1, "AnalysisLimit_Kd")]
        [InlineData("source", 3, 0, "")]
        [InlineData("source", 100, 0, "")]
        [InlineData("premise", 3, 0, "")]
        [InlineData("premise", 100, 0, "")]
        [InlineData("premise", 8000, 1, "AnalysisLimit_Kd")]
        [InlineData("generic", 3, 0, "")]
        [InlineData("generic", 100, 0, "")]
        [InlineData("condition", 3, 0, "")]
        [InlineData("condition", 100, 1, "AnalysisLimit_Kd")]
        [InlineData("written", 3, 1, "InvalidAssociatedType_Kd")]
        [InlineData("written", 100, 1, "InvalidAssociatedType_Kd")]
        [InlineData("parameter", 3, 0, "")]
        [InlineData("parameter", 100, 0, "")]
        public void ARingIsAcceptedOrRecordedAtEverySize(string shape, int size, int records, string code)
        {
            var program = Verification.AssociatedInferenceWorkloads.Ring(shape, size);
            var c = MinimalEmissionTest.Analyze(program);
            var errors = CompilationTestHelper.BindingErrors(c);
            Assert.Equal((shape, size, records, code), (shape, size, errors.Length, string.Join(" | ", errors.Select(static x => x.Code).Distinct())));
            if (records == 0)
            {
                Assert.True(c.Generate(TextWriter.Null), $"{shape} {size}: {MinimalEmissionTest.Describe(c)}");
            }
            else
            {
                Assert.Equal(program.IndexOf("Self is ", program.IndexOf("struct C0", StringComparison.Ordinal), StringComparison.Ordinal), errors.Min(static x => x.Span.Start));
            }
        }
    }

    // O-639 (e) A1b (design-a1b-align §4, §6, B2, recheck C-b; SPEC 8.3.3 Limits; OE-197 item 7): the ring past the bound with held clauses
    // on two of its Types (R0, the least, unqualified; R4 qualified, its `Qv<u8>` apart from the qualifier) keeps one Resource record, at
    // R0's `Self is RC`, and no Unsupported_Kd. Each clause's pair reads R1's or R5's X, a Limit binding (DecideAtLimit) the Type head leaves
    // ungrounded (no Limited reading: RecordClauseLimit reads only the clause's own held entries), so R0's Ambiguous and R4's
    // InvalidAssociatedType read the limit's failure (within the bound neither is written): records SPEC does not give, asserted under rule
    // W (2) until PLAN G1909 (Front, class 4) rests them on the limit's record.
    [Fact]
    public void ARingPastTheBoundWithHeldClausesOnTwoTypesHasOneResourceRecord()
    {
        var program = Verification.AssociatedInferenceWorkloads.TwoValueRing(9)
            .Replace("contract RC\n", "contract Qv<T>\n    associate Z\n    func z(self: ref/Self) -> Self.Z\ncontract P1v<T>: Qv<T>\ncontract P2v<T>: Qv<T>\ncontract RC\n", StringComparison.Ordinal)
            .Replace("struct R0\n    Self is RC\n", "struct R0\n    Self is RC\n    Self is P1v<R1.(RC).X>\n    Self is P2v<i32>\n    associate Z is bool\n    public func z(self: ref/Self) -> bool => false\n", StringComparison.Ordinal)
            .Replace("struct R4\n    Self is RC\n", "struct R4\n    Self is RC\n    Self is P1v<R5.(RC).X>\n    Self is P2v<u8>\n    associate Qv<i32>.Z is bool\n    public func z(self: ref/Self) -> bool => false\n", StringComparison.Ordinal);
        var (r0, r4) = (program.IndexOf("struct R0\n", StringComparison.Ordinal), program.IndexOf("struct R4\n", StringComparison.Ordinal));
        (string, int)[] expected =
        [
            (nameof(Kimi.DiagnosticCode.AmbiguousBinding_Kd), program.IndexOf("associate Z is bool", r0, StringComparison.Ordinal) + "associate ".Length),
            (nameof(Kimi.DiagnosticCode.AnalysisLimit_Kd), r0 + "struct R0\n    ".Length),
            (nameof(Kimi.DiagnosticCode.InvalidAssociatedType_Kd), program.IndexOf("associate Qv<i32>.Z", r4, StringComparison.Ordinal) + "associate ".Length),
        ];
        Assert.Equal(expected, CompilationTestHelper.BindingErrors(MinimalEmissionTest.Analyze(program)).Select(static x => (x.Code, x.Span.Start)).Order());
    }

    // O-639 (e) A1e (S5; SPEC 8.3.3 Limits): a cyclic chain of 362 heirs whose `get` writes a clause passes OQ2's items in its entries' request (361
    // stay within, the row above): one Resource record, at D0's inherited path (its base clause), the least limited entry by full name.
    [Fact]
    public void ACyclicHeirChainPastTheBoundIsOneResourceRecordAtItsLeastHeir()
    {
        var program = Verification.AssociatedInferenceWorkloads.HeirChainWithClause(362);
        var limit = Assert.Single(CompilationTestHelper.BindingErrors(MinimalEmissionTest.Analyze(program)));
        var at = program.IndexOf("open struct D0 : D1\n", StringComparison.Ordinal) + "open struct D0 : ".Length;
        Assert.Equal((nameof(Kimi.DiagnosticCode.AnalysisLimit_Kd), at), (limit.Code, limit.Span.Start));
    }

    // SPEC 15.3.5, 8.2.3 (PLAN G2270): a declaration's slot walks read a stored Type as its scope reads it (StoredForm), each distinct part
    // once: 28 nested `(T, T)` over a family's projection, which stays one (open) or which the Contract fixes (fixed). Formed as a tree it is
    // 2^28 parts (72 s at 26), so the check has a deadline and fails, never hangs.
    [Theory]
    [InlineData("P.(K).X{a}")]
    [InlineData("P.(KV).View{a}")]
    public async Task AStoredProjectionInASharedTypeIsFormedOncePerPart(string leaf)
    {
        var type = string.Concat(Enumerable.Repeat("W<", 28)) + leaf + string.Concat(Enumerable.Repeat(">.(KD).D", 28));
        var source = "contract K\n    associate X{origin step}\ncontract KV\n    associate View{origin a} is ref{a}/i32\ncontract KD\n    associate D\n" +
            "struct W<T>\n    Self is KD\n    associate D is (T, T)\n    public let t: Option<T>\n" +
            $"struct H<P is K and KV> {{origin a}}\n    public let v: ref{{a}}/i32\n    public let x: Option<{type}>\npublic func main() => ()\n";
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => DiagnosticCorpus.Check(source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        Assert.Empty((await run).Diagnostics);
    }

    // A two-value ring past OQ2's items: its request holds 65,536 states, and its one Resource record is at R0's conformance, naming the bound.
    private static void AssertOneLimitRecord(int size)
    {
        var program = Verification.AssociatedInferenceWorkloads.TwoValueRing(size);
        var c = MinimalEmissionTest.Analyze(program);
        var limit = Assert.Single(CompilationTestHelper.BindingErrors(c), static x => x.Code == nameof(Kimi.DiagnosticCode.AnalysisLimit_Kd));
        var at = program.IndexOf("struct R0\n", StringComparison.Ordinal) + "struct R0\n    ".Length;
        const string Text = "A judgment here is not decided within the implementation limit of 65536 held states of one component of associated-Type inference";
        Assert.Equal((size, Kimi.Compiler.Binding.InferenceStateLimit, at, Text), (size, c.Binding.InferenceStates, limit.Span.Start, limit.Message));
    }

    private static string Shape(string shape, int size) => shape switch
    {
        "ring" => Verification.AssociatedInferenceWorkloads.TwoValueRing(size),
        "two-value chain" => Verification.AssociatedInferenceWorkloads.TwoValueChain(size),
        "value and premise chain" => Verification.AssociatedInferenceWorkloads.ValueAndPremiseChain(size),
        "over" => Verification.AssociatedInferenceWorkloads.Over(size),
        "diamond ladder" => Verification.AssociatedInferenceWorkloads.Ladder(size, "i32"),
        "ladder, back edge" => Verification.AssociatedInferenceWorkloads.Ladder(size, "L0.(LC).X"),
        "premise-read chain" => Verification.AssociatedInferenceWorkloads.PremiseReadChain(size),
        "heir chain" => Verification.AssociatedInferenceWorkloads.HeirChain(size, false),
        "cyclic heir chain" => Verification.AssociatedInferenceWorkloads.HeirChain(size, true),
        "cyclic heir chain, clause" => Verification.AssociatedInferenceWorkloads.HeirChainWithClause(size),
        "hole chain over one heir" => Verification.AssociatedInferenceWorkloads.HoleChainOverOneHeir(size),
        "heir through a parent's argument" => Verification.AssociatedInferenceWorkloads.HeirThroughParentArgument(size),
        "heir through a formation Type" => Verification.AssociatedInferenceWorkloads.HeirThroughFormationType(),
        "heir in a group in a struct" => Verification.AssociatedInferenceWorkloads.HeirInGroupInStruct(),
        "shared condition, Terms" => Verification.AssociatedInferenceWorkloads.SharedConditionTerms(size),
        "shared condition, Contracts" => Verification.AssociatedInferenceWorkloads.SharedConditionContracts(size),
        "shared condition in a cycle" => Verification.AssociatedInferenceWorkloads.SharedConditionInCycle(size),
        "asked twice, clause" or "asked twice, pair" or "asked twice, argument" => Verification.AssociatedInferenceWorkloads.TwiceAsked(shape["asked twice, ".Length..], size),
        "identity-premise chain" => Verification.AssociatedInferenceWorkloads.IdentityPremiseChain(size),
        _ => Verification.AssociatedInferenceWorkloads.TwoValueChainBackEdge(size),
    };
}
