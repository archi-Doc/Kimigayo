// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;

namespace Verification;

internal static class AssociatedInferenceWorkloads
{
    // O-639 (e) A1e: the Contracts and the base of HeirChain and HoleChainOverOneHeir (B's `get` names E's hole).
    private const string HeirBase = "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Kind\n    associate Tag\n" +
        "    func tag(self: ref/Self) -> Option<Self.Tag>\nopen struct B\n    Self is C\n    associate C.X is Option<bool>\n" +
        "    public func get(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"get\")\n";

    // A program as written, reversed and shuffled: neither its result nor its records depend on the order (SPEC 8.3.3 Finality).
    internal static string[] InThreeOrders(string program) => [program, Reversed(program), Shuffled(program)];

    internal static string Reversed(string program) => Arranged(program, static count => [.. Enumerable.Range(0, count).Reverse()]);

    // By a fixed seed, so each run reads the same program.
    internal static string Shuffled(string program)
    {
        var random = new Random(172);
        return Arranged(program, count =>
        {
            int[] order = [.. Enumerable.Range(0, count)];
            random.Shuffle(order);
            return order;
        });
    }

    // The program with each group of several definitions, and of several functions of one declaration (a Contract's requirements, a
    // definition's members), in the order that `order` gives for its count; the groups are asked in one sequence whatever it answers.
    internal static string Arranged(string text, Func<int, int[]> order)
    {
        // An item is a line at the text's own indentation with the deeper lines after it.
        var indent = text.Length - text.TrimStart(' ').Length;
        string[] items = [.. Regex.Matches(text, $@"^ {{{indent}}}(?! ).*\n?(?:^ {{{indent + 1},}}.*\n?)*", RegexOptions.Multiline).Select(static x => x.Value)];
        if (string.Concat(items) != text)
        {
            throw new ArgumentException("A line stands outside its declaration's indentation.", nameof(text));
        }

        int[][] groups = [.. new[] { "struct ", "func " }.Select(kind => Enumerable.Range(0, items.Length).Where(i => Regex.IsMatch(items[i], $"^ *(public |open )*{kind}")).ToArray())];
        for (var i = 0; i < items.Length; i++)
        {
            var body = items[i].IndexOf('\n') + 1;
            if (body != 0 && body != items[i].Length)
            {
                items[i] = items[i][..body] + Arranged(items[i][body..], order);
            }
        }

        var written = items.ToArray();
        foreach (var places in groups.Where(static x => x.Length > 1))
        {
            var ordered = order(places.Length);
            for (var i = 0; i < places.Length; i++)
            {
                items[places[i]] = written[places[ordered[i]]];
            }
        }

        return string.Concat(items);
    }

    // R7-C4 (PLAN G172): a one-value chain of n definitions (valid by SPEC 8.5.5: every X is i32), n requests in sequence.
    internal static string OneValueChain(int n)
        => "contract CC\n    associate X\n    func a(self: ref/Self) -> Self.X\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"struct C{i}\n    Self is CC\n    public func a(self: ref/Self) -> C{i + 1}.(CC).X => $abort(\"a\")\n")) +
            $"struct C{n}\n    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n()";

    // The same chain with a premise at each link (valid by SPEC 8.5.5, 8.3.2: every X is i32, which is Copy): C_i's result is G's binding
    // at C_(i+1)'s X, so a value waits for a premise over the next value.
    internal static string ValueAndPremiseChain(int n)
        => PremiseLinks(n, static i => $"G<C{i}.(CC).X>") + $"struct C{n}\n    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n()";

    // The same chain (PLAN G3546; every X is i32), each second link reading the next value through G2, whose own value is its argument's: that
    // read shows only after a substitution.
    internal static string ValueAndPremiseChainInTurns(int n)
        => PremiseLinks(n, static i => i % 2 == 0 ? $"G<C{i}.(CC).X>" : $"G2<C{i}>") +
            "struct G2<T>\n    T is CC\n    Self is CC\n    public func a(self: ref/Self) -> T.(CC).X => $abort(\"a\")\n" +
            $"struct C{n}\n    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n()";

    // The same chain (PLAN G3546; every X is i32) above three values that read one another, each with a second source `b` of its own: the
    // evidence reads their ring, so no image above it is kept.
    internal static string ValueAndPremiseChainAboveRing(int n)
        => PremiseLinks(n, static i => $"G<C{i}.(CC).X>") + "contract CB: CC\n    func b(self: ref/Self) -> Self.X\n" +
            string.Concat(Enumerable.Range(0, 3).Select(i => $"struct C{n + i}\n    Self is CB\n    public func a(self: ref/Self) -> G<C{n + ((i + 1) % 3)}.(CC).X>.(CC).X => $abort(\"a\")\n" +
                "    public func b(self: ref/Self) -> i32 => 0\n")) + "()";

    // The same chain (PLAN G3780; every X is i32) where the requirement asks `Option<X>` and each link writes N's specified Y: the hole
    // stands below that binding, never below the projection as written. Y reads the next value itself, or its argument is that value.
    internal static string SpecifiedValueChain(int n)
        => SpecifiedLinks(n, "    T is CC\n    Self is Q\n    associate Q.Y is Option<T.(CC).X>\n", static i => $"N<C{i}>");

    internal static string SpecifiedValueChainInArguments(int n)
        => SpecifiedLinks(n, "    T is Copy\n    Self is Q\n    associate Q.Y is Option<T>\n", static i => $"N<C{i}.(CC).X>");

    // O-639 (e) AD-D (PLAN G1795): a chain of n definitions, each naming the next one's binding in an identity premise of its Constraints,
    // so each definition's runs read the next one's binding. Valid in prc-min-v's form (SPEC 8.5.5, 8.2.3: every X is i32, a's result):
    // each definition also states `A.(Source).Element is i32`, the premise that forms the next one in its context; without it the chain is
    // prc3's, invalid by the SPEC revision (U-SPEC r2.1, DECISIONS R7-M271: no chapter selects C(i+1)'s path before it is formed; OE-373).
    internal static string PremiseReadChain(int n)
        => "contract Source\n    associate Element\n    func read(self: ref/Self) -> Self.Element\ncontract CC\n    associate X\n    func a(self: ref/Self) -> Self.X\n" +
            string.Concat(Enumerable.Range(0, n + 1).Select(i => $"struct C{i}<A>\n    A is Source\n    A.(Source).Element is i32\n" + (i < n ? $"    A.(Source).Element is C{i + 1}<A>.(CC).X\n" : string.Empty) +
                "    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n")) + "()";

    // O-639 (e) AD (design §7, OE-27 item 5): a chain of n + 1 definitions under inf-id's identity premise `A.(Source).Element is i32`
    // (valid by SPEC 8.5.5 (10c), 8.2.3: every X is i32): C_i's a gives `A.(Source).Element` and its b C_(i+1)'s X (C_n's b i32), two
    // Types one only in C_i's head, so each definition's held state compares them in its head's table.
    internal static string IdentityPremiseChain(int n)
        => "contract Source\n    associate Element\n    func read(self: ref/Self) -> Self.Element\n" +
            "contract CC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" +
            string.Concat(Enumerable.Range(0, n + 1).Select(i => $"struct C{i}<A>\n    A is Source\n    A.(Source).Element is i32\n    Self is CC\n" +
                "    public func a(self: ref/Self) -> A.(Source).Element => $abort(\"a\")\n" +
                $"    public func b(self: ref/Self) -> {(i < n ? $"C{i + 1}<A>.(CC).X => $abort(\"b\")" : "i32 => 0")}\n")) + "()";

    // O-639 (e) A1e (design §5, C4): inherited paths whose heirs' closures hold E's hole (valid by SPEC 8.6.2, 8.5.5: every X is
    // Option<bool>, E's Tag bool). A chain of n heirs D0 : D1 : ... : B, B's `get` naming the hole; with `cyclic` E's `tag` reads D0.(C).X
    // (elig-held's shape, n heirs long: one SCC of rows), else Option<bool> (n entries, each an SCC of its own).
    internal static string HeirChain(int n, bool cyclic)
        => HeirBase + string.Concat(Enumerable.Range(0, n).Select(i => $"open struct D{i} : {(i + 1 < n ? $"D{i + 1}" : "B")}\n")) +
            $"struct E\n    Self is Kind\n    public func tag(self: ref/Self) -> {(cyclic ? "D0.(C).X" : "Option<bool>")} => $abort(\"tag\")\n()";

    // The cyclic HeirChain whose `get` is generic and states C's own Constraint through E's hole (valid by SPEC 8.6.3 too: E's Tag is bool), so the
    // comparison of `get` needs the hole's value (PLAN G3554).
    internal static string HeirChainWithClause(int n)
        => "contract One<U>\n" + HeirChain(n, true)
            .Replace("func get(self: ref/Self) -> Self.X\n", "func get<T>(self: ref/Self) -> Self.X\n        T is One<bool>\n", StringComparison.Ordinal)
            .Replace("func get(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"get\")\n", "func get<T>(self: ref/Self) -> Option<E.(Kind).Tag>\n        T is One<E.(Kind).Tag>\n        return $abort(\"get\")\n", StringComparison.Ordinal);

    // O-639 (e) A1e (design §5, C4 (b)): AD-D's chain of n holes H0 -> ... -> H(n-1) in a pass with one entry: H(n-1) reads D.(C).X, D an
    // heir whose base names E's hole (valid by SPEC 8.6.2, 8.5.5: every X is Option<bool>), so every hole's Cover is D's one hub.
    internal static string HoleChainOverOneHeir(int n)
        => HeirBase + "struct D : B\nstruct E\n    Self is Kind\n    public func tag(self: ref/Self) -> Option<bool> => $abort(\"tag\")\n" +
            "contract HC\n    associate X\n    func a(self: ref/Self) -> Self.X\n" +
            string.Concat(Enumerable.Range(0, n).Select(i => $"struct H{i}\n    Self is HC\n    public func a(self: ref/Self) -> {(i + 1 < n ? $"H{i + 1}.(HC).X" : "D.(C).X")} => $abort(\"a\")\n")) + "()";

    // O-639 (e) A1e d2 (twin d2-src; valid by SPEC 8.4.3, 8.6.2, 8.5.5: X is Option<bool>, E's Tag bool): Da's eligibility judge verifies its
    // source, its base's inherited path, whose heir names E's hole only through C's parent G<E>, so the n heirs below Da have entries only when
    // discovery walks a bound parent reference's Type arguments.
    internal static string HeirThroughParentArgument(int n)
        => "contract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\ncontract G<T>\n    T is Kind\n" +
            "    func get(self: ref/Self) -> Option<T.(Kind).Tag>\ncontract C: G<E>\n    associate X\nopen struct B\n    Self is C\n" +
            "    associate C.X is Option<bool>\n    public func get(self: ref/Self) -> Option<bool> => $abort(\"get\")\n" +
            string.Concat(Enumerable.Range(0, n).Select(i => $"open struct D{i} : {(i == 0 ? "B" : $"D{i - 1}")}\n")) +
            $"struct Da : D{n - 1}\n" + "    public func h(self: ref/Self) -> Option<E.(Kind).Tag> => $abort(\"h\")\n" +
            "struct E\n    Self is Kind\n    public func tag(self: ref/Self) -> Da.(C).X => $abort(\"tag\")\n()";

    // PLAN G3554 (review 2, point 3; valid by SPEC 8.5.5: D's X is i32 by its unconditional source, whatever the other's condition is): the other
    // source's condition asks one conformance at every occurrence of a Type that recurs twice at each of n levels: a premise binds each parameter to
    // `P<next, next>`, whose own condition asks both (Terms), or each Contract states two associated Types of the next one, `Copy` at the last, which
    // no run decides (Contracts).
    internal static string SharedConditionTerms(int n)
        => SharedCondition(
            $"struct D<{string.Join(", ", Enumerable.Range(0, n + 1).Select(static i => $"T{i}"))}>\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    T{i} is P<T{i + 1}, T{i + 1}>\n")) + $"    T{n} is M\n",
            "T0 is Flag") +
            "contract Flag\nstruct P<A, B>\n    Self is Flag when A is Flag, B is Flag\nstruct M\n    Self is Flag\n()";

    internal static string SharedConditionContracts(int n)
        => SharedContracts(n, "M") + "struct M\n    Self is Copy\n()";

    // PLAN Q-1724: the last one is E's Tag, which waits for D's X, whose condition asks it (valid: both are i32 by their other source).
    internal static string SharedConditionInCycle(int n)
        => SharedContracts(n, "E.(Kind).Tag") + "contract Kind\n    associate Tag\n    func t(self: ref/Self) -> Self.Tag\n    func t2(self: ref/Self) -> Self.Tag\n" +
            "struct E\n    Self is Kind\n    public func t(self: ref/Self) -> D<B0>.(C).X => $abort(\"t\")\n    public func t2(self: ref/Self) -> i32 => 0\n()";

    // PLAN G3460, G1023, G2313 (valid by SPEC 8.3.2, 8.8.1), with no inference: a Type n layers deep that states a clause and conditions its own
    // conformance on the same one (`clause`), or that is A_k where the layer below is A_(k-1) and B_(k-1), and B_k alike (`pair`), or whose two
    // arguments are one Type, the associated Type of the layer below (`argument`). Each layer asks the one below twice.
    internal static string TwiceAsked(string shape, int n)
    {
        var (head, bottom, layer) = shape switch
        {
            "clause" => ("contract F0\nstruct Leaf\n    Self is F0\nstruct W<S>\n    S is F0\n    Self is F0 when S is F0\n", "Leaf", "W<#>"),
            "pair" => (string.Concat(Enumerable.Range(0, n + 1).Select(static k => $"contract F{k}\ncontract G{k}\n")) + "struct Leaf\n    Self is F0\n    Self is G0\nstruct W<S>\n" +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"    Self is F{k} when S is F{k - 1}, S is G{k - 1}\n    Self is G{k} when S is F{k - 1}, S is G{k - 1}\n")), "Leaf", "W<#>"),
            _ => ("contract F0\ncontract D\n    associate Y\nstruct Leaf\n    Self is F0\nstruct Op<A, B>\n    Self is F0 when A is F0, B is F0\nstruct W<S>\n    Self is D\n    associate D.Y is Op<S, S>\n",
                "Leaf", "W<#>.(D).Y"),
        };
        var type = Enumerable.Range(0, n).Aggregate(bottom, (x, _) => layer.Replace("#", x, StringComparison.Ordinal));
        return head + $"func need<T>(t: ref/T)\n    T is F{(shape == "pair" ? n : 0)}\n    ()\nfunc use(t: ref/{type}) => need(t)\n()";
    }

    // O-639 (e) A1e C2 (twin c2-form; valid by SPEC 8.5.4, 8.6.2, 8.9.2, 8.5.5: X is Option<bool>, E's Tag bool): D's two paths to C
    // (its explicit one and B's inherited one), whose closure names E's hole only in C's `associate V{origin a} is K for ref{a}/E`, so D's
    // paths are entries only when discovery walks an is-form associated declaration's formation Type.
    internal static string HeirThroughFormationType()
        => "contract Kind\n    associate Tag\n    func tag(self: ref/Self) -> Option<Self.Tag>\ncontract K\ncontract C\n    associate X\n" +
            "    associate V{origin a} is K for ref{a}/E\n    func get(self: ref/Self) -> Self.X\n    func view(self: ref{origin a}/Self) -> Self.V{a}\n" +
            "struct W\n    Self is K\nopen struct B\n    Self is C\n    associate C.X is Option<bool>\n    associate C.V{_} is W\n" +
            "    public func get(self: ref/Self) -> Option<bool> => $abort(\"get\")\n    public func view(self: ref{origin a}/Self) -> W => $abort(\"view\")\n" +
            "struct D : B\n    Self is C\n    associate C.X is Option<bool>\n    associate C.V{_} is W\n" +
            "struct E\n    Self is Kind\n    public func tag(self: ref/Self) -> D.(C).X => $abort(\"tag\")\n()";

    // O-639 (e) A1e C3 (twin c3-group-pub; valid by SPEC 6.1.5, 9.4.1, 8.4.1, 8.6.2, 8.5.5: X is Option<bool>, E's Tag bool): the heir D
    // in `group Helpers` inside `struct Parser`, whose clause `Self is G<E>` names E's hole, so D's paths are entries only when discovery
    // reads the nearest enclosing declaration with a row past the group.
    internal static string HeirInGroupInStruct()
        => "contract C\n    associate X\n    func get(self: ref/Self) -> Self.X\ncontract Kind\n    associate Tag\n" +
            "    func tag(self: ref/Self) -> Option<Self.Tag>\ncontract G<U>\n    U is Kind\n    func peek(self: ref/Self) -> Option<U.(Kind).Tag>\n" +
            "struct Parser\n    Self is G<E>\n    public func peek(self: ref/Self) -> Option<bool> => $abort(\"peek\")\n    public group Helpers\n" +
            "        public open struct B\n            Self is C\n            associate C.X is Option<bool>\n" +
            "            public func get(self: ref/Self) -> Option<bool> => $abort(\"get\")\n" +
            "        public struct D : B\n            Self is C\n            associate C.X is Option<bool>\n" +
            "struct E\n    Self is Kind\n    public func tag(self: ref/Self) -> Parser.Helpers.D.(C).X => $abort(\"tag\")\n()";

    // R7-C4 (PLAN G172): a two-value ring of n definitions (valid by SPEC 8.3.3 Finality: every X and Y is i32), one component.
    internal static string TwoValueRing(int n)
        => "contract RC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" +
            "    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\n" +
            string.Concat(Enumerable.Range(0, n).Select(i => $"struct R{i}\n    Self is RC\n" +
                $"    public func a(self: ref/Self) -> R{(i + 1) % n}.(RC).X => $abort(\"a\")\n" +
                $"    public func b(self: ref/Self) -> R{(i + 1) % n}.(RC).Y => $abort(\"b\")\n" +
                "    public func c(self: ref/Self) -> i32 => 0\n" +
                $"    public func d(self: ref/Self) -> R{(i + 1) % n}.(RC).X => $abort(\"d\")\n")) + "()";

    // PLAN Q-1724: rings of n definitions C0 to Cn-1, each reading the next one's value, by what stands on the way: nothing (`open`, so that no
    // value has a Type), a source of its own beside it (`source`, and so in the next three: every value is i32), a premise that the value must
    // hold (`premise`), a generic definition (`generic`), a second value under a condition (`condition`); every value written (`written`: a
    // cycle); a parameter alone, whose value has its own source (`parameter`).
    internal static string Ring(string shape, int n)
    {
        const string One = "contract CC\n    associate X\n    func a(self: ref/Self) -> Self.X\n";
        const string Two = One + "    func b(self: ref/Self) -> Self.X\n";
        const string Source = "    public func b(self: ref/Self) -> i32 => 0\n";
        var (head, body) = shape switch
        {
            "open" => (One, "    Self is CC\n    public func a(self: ref/Self) -> #.(CC).X => $abort(\"a\")\n"),
            "source" => (Two, "    Self is CC\n    public func a(self: ref/Self) -> #.(CC).X => $abort(\"a\")\n" + Source),
            "premise" => (Two + "struct G<T>\n    T is Copy\n    Self is CC\n    public func a(self: ref/Self) -> T => $abort(\"a\")\n    public func b(self: ref/Self) -> T => $abort(\"b\")\n",
                "    Self is CC\n    public func a(self: ref/Self) -> G<#.(CC).X>.(CC).X => $abort(\"a\")\n" + Source),
            "generic" => (Two + "struct G<T>\n    T is CC\n    Self is CC\n    public func a(self: ref/Self) -> T.(CC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> T.(CC).X => $abort(\"b\")\n",
                "    Self is CC\n    public func a(self: ref/Self) -> G<#>.(CC).X => $abort(\"a\")\n" + Source),
            "condition" => (One + "contract CD: CC\n    func b(self: ref/Self) -> Self.X\ncontract K\n    associate V\n    func k(self: ref/Self) -> Self.V\nstruct B\n    Self is K\n    public func k(self: ref/Self) -> i32 => 0\n",
                "    T is B\n    Self is CC\n    Self is CD when T is K\n        public func b(self: ref/Self) -> i32 => 0\n    public func a(self: ref/Self) -> #<B>.(CC).X => $abort(\"a\")\n"),
            "written" => (One, "    Self is CC\n    associate X is #.(CC).X\n    public func a(self: ref/Self) -> #.(CC).X => $abort(\"a\")\n"),
            "parameter" => (One + "    func p(self: ref/Self, v: Self.X) -> ()\n", "    Self is CC\n    public func a(self: ref/Self) -> i32 => 0\n    public func p(self: ref/Self, v: #.(CC).X) -> () => ()\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "No ring of this shape."),
        };
        return head + string.Concat(Enumerable.Range(0, n).Select(i => $"struct C{i}{(shape == "condition" ? "<T>" : string.Empty)}\n{body.Replace("#", $"C{(i + 1) % n}", StringComparison.Ordinal)}")) + "()";
    }

    // R7-C4 (C4 ruling 11): a two-value chain of n definitions (valid by SPEC 8.5.5: every X and Y is i32), the model's `two_chain`.
    internal static string TwoValueChain(int n)
        => "contract TC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" +
            "    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"struct C{i}\n    Self is TC\n" +
                $"    public func a(self: ref/Self) -> C{i + 1}.(TC).X => $abort(\"a\")\n" +
                $"    public func b(self: ref/Self) -> C{i + 1}.(TC).Y => $abort(\"b\")\n" +
                $"    public func c(self: ref/Self) -> C{i + 1}.(TC).Y => $abort(\"c\")\n" +
                "    public func d(self: ref/Self) -> i32 => 0\n")) +
            $"struct C{n}\n    Self is TC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> i32 => 0\n" +
            "    public func c(self: ref/Self) -> i32 => 0\n    public func d(self: ref/Self) -> i32 => 0\n()";

    // R7-C4 (C4 ruling 17 C2; design §6's scaling rows, the model's shapes): each valid by SPEC 8.5.5 / 8.3.3 Finality, every value i32.
    // `over`: the re-read's family (ov12 at 12), C_i.Y reading K.(KC).W.(CC).X with K.W = Z; acyclic in its real reads.
    internal static string Over(int n)
        => "contract CC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" +
            "    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\ncontract KC\n    associate W is CC\n    func w(self: ref/Self) -> Self.W\n" +
            "struct Z\n    Self is CC\n" + Constants("abcd") + "struct K\n    Self is KC\n    public func w(self: ref/Self) -> Z => $abort(\"w\")\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"struct C{i}\n    Self is CC\n" +
                $"    public func a(self: ref/Self) -> C{i + 1}.(CC).X => $abort(\"a\")\n" +
                $"    public func b(self: ref/Self) -> C{i + 1}.(CC).Y => $abort(\"b\")\n" +
                $"    public func c(self: ref/Self) -> C{i + 1}.(CC).Y => $abort(\"c\")\n" +
                "    public func d(self: ref/Self) -> K.(KC).W.(CC).X => $abort(\"d\")\n")) +
            $"struct C{n}\n    Self is CC\n" + Constants("abcd") + "()";

    // A diamond ladder of n rungs (Q20 B1 (1)'s shared shape): L_i.X from A_i.X and B_i.X, each from L_{i+1}.X; L_n's b returns `last`:
    // i32 (acyclic: 3n + 1 one-binding components) or L0.(LC).X (the back edge: one component).
    internal static string Ladder(int n, string last)
        => "contract LC\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" + Rungs(n) +
            $"struct L{n}\n    Self is LC\n    public func a(self: ref/Self) -> i32 => 0\n    public func b(self: ref/Self) -> {last} => $abort(\"b\")\n()";

    // The same ladder read by a requirement (R7-C2e2 e2-5b 3b3a-2, gen.py's L1 and L2): LC's `associate X is M`, R is M, and L_n's a and
    // b both return `last`, so each L_i is LC's requirement evidence reading its X through A_i's and B_i's, 2^n paths as a tree.
    internal static string RequirementLadder(int n, string last)
        => "contract M\nstruct R\n    Self is M\ncontract LC\n    associate X is M\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" +
            Rungs(n) + $"struct L{n}\n    Self is LC\n    public func a(self: ref/Self) -> {last} => $abort(\"a\")\n    public func b(self: ref/Self) -> {last} => $abort(\"b\")\n()";

    // A two-value chain of n whose last Y also reads C0.X (the model's `two_chain(n, back=True)`): one component.
    internal static string TwoValueChainBackEdge(int n)
        => TwoValueChain(n)[..^"    public func d(self: ref/Self) -> i32 => 0\n()".Length] + "    public func d(self: ref/Self) -> C0.(TC).X => $abort(\"d\")\n()";

    // The review's ring-9 probes (labels in `C4\review-rev3.md` §1): a third value Z of every Ri from two constant sources e and f (R0's
    // f returns `r0`: i64 a conflict), Z declared first or last in the contract.
    internal static string RingWithZ(bool zFirst, string r0)
        => "contract RC\n" + (zFirst ? "    associate Z\n" : string.Empty) + "    associate X\n    associate Y\n" + (zFirst ? string.Empty : "    associate Z\n") +
            "    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\n" +
            "    func e(self: ref/Self) -> Self.Z\n    func f(self: ref/Self) -> Self.Z\n" +
            string.Concat(Enumerable.Range(0, 9).Select(i => RingMember($"R{i}", $"R{(i + 1) % 9}", string.Empty) +
                $"    public func e(self: ref/Self) -> i32 => 0\n    public func f(self: ref/Self) -> {(i == 0 ? r0 : "i32")} => 0\n")) + "()";

    // A ring of 9 whose R5.X has two more constant sources, e: i32 and f: i64 (a conflict reading nothing in the component).
    internal static string RingWithConflict()
        => "contract RC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" +
            "    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\n    func e(self: ref/Self) -> Self.X\n    func f(self: ref/Self) -> Self.X\n" +
            string.Concat(Enumerable.Range(0, 9).Select(i => RingMember($"R{i}", $"R{(i + 1) % 9}", string.Empty) +
                $"    public func e(self: ref/Self) -> i32 => 0\n    public func f(self: ref/Self) -> {(i == 5 ? "i64" : "i32")} => 0\n")) + "()";

    // A ring of 9 whose two least simple names tie: GA.R0 -> GB.R0 -> R2 -> ... -> R8 -> GA.R0.
    internal static string NestedRing()
    {
        var ga = "struct GA\n" + RingMember("R0", "GB.R0", "    ").Replace("    struct R0", "    public struct R0", StringComparison.Ordinal);
        var gb = "struct GB\n" + RingMember("R0", "R2", "    ").Replace("    struct R0", "    public struct R0", StringComparison.Ordinal);
        return "contract RC\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.X\n" +
            "    func c(self: ref/Self) -> Self.Y\n    func d(self: ref/Self) -> Self.Y\n" + ga + gb +
            string.Concat(Enumerable.Range(2, 7).Select(static i => RingMember($"R{i}", i == 8 ? "GA.R0" : $"R{i + 1}", string.Empty))) + "()";
    }

    // Binds a Create program and tells whether its outcome is the axis's: `refused` without its bindings has one record for each of its `size`
    // definitions (SPEC 8.5.5: each value reads itself around the ring, so none has evidence), and every other program is accepted.
    internal static bool Holds(Compilation c, string axis, int size, bool explicitBinding)
    {
        var records = axis == "refused" && !explicitBinding ? size : 0;
        var holds = c.Bind().IsComplete == (records == 0) && c.Binding.Issues.Count == records;
        for (var i = 0; holds && i < records; i++)
        {
            holds = c.Binding.Issues[i].Code == DiagnosticCode.AssociatedTypeInferenceFailed_Kd;
        }

        return holds;
    }

    internal static string Create(string axis, int size, bool explicitBinding)
    {
        var text = new StringBuilder();
        if (axis == "views")
        {
            // One Contract at `size` bound references, each with a value of its own (valid by SPEC 8.6.1, 8.5.5: C<Tag_i>'s Item is Tag_i).
            var tags = Enumerable.Range(0, size);
            return "contract C<T>\n    associate Item\n    func read(value: T) -> Self.Item\n" + string.Concat(tags.Select(static i => $"struct Tag{i}\n")) + "struct S\n" +
                string.Concat(tags.Select(static i => $"    Self is C<Tag{i}>\n")) +
                (explicitBinding ? string.Concat(tags.Select(static i => $"    associate C<Tag{i}>.Item is Tag{i}\n")) : string.Empty) +
                string.Concat(tags.Select(static i => $"    public func read(value: Tag{i}) -> Tag{i} => $abort(\"unused\")\n"));
        }

        if (axis == "refinement")
        {
            text.Append("contract P\n    associate Item\n");
            for (var i = 0; i < size; i++)
            {
                text.Append($"contract C{i}: P\n    func read{i}() -> Self.Item\n");
            }

            text.Append("struct S\n    Self is P\n");
            for (var i = 0; i < size; i++)
            {
                text.Append($"    Self is C{i}\n");
            }

            if (explicitBinding)
            {
                text.Append("    associate P.Item is i32\n");
            }

            for (var i = 0; i < size; i++)
            {
                text.Append($"    public func read{i}() -> i32 => 42\n");
            }

            return text.ToString();
        }

        if (axis is "depth" or "shared")
        {
            var required = "Self.Item";
            var actual = "i32";
            for (var i = 0; i < size; i++)
            {
                required = axis == "depth" ? $"Box<{required}>" : $"({required}, {required})";
                actual = axis == "depth" ? $"Box<{actual}>" : $"({actual}, {actual})";
            }

            return "struct Box<T>\ncontract C\n    associate Item\n    func read() -> " + required + "\nstruct S\n    Self is C\n" +
                (explicitBinding ? "    associate C.Item is i32\n" : string.Empty) + "    public func read() -> " + actual + " => $abort(\"unused\")\n";
        }

        if (axis == "candidates")
        {
            for (var i = 0; i < size; i++)
            {
                text.Append($"struct Tag{i}\n");
            }

            text.Append("contract C\n    associate Item\n    func read(value: Tag0) -> Self.Item\nstruct S\n    Self is C\n");
            if (explicitBinding)
            {
                text.Append("    associate C.Item is i32\n");
            }

            for (var i = 0; i < size; i++)
            {
                text.Append($"    public func read(value: Tag{i}) -> i32 => 42\n");
            }

            return text.ToString();
        }

        text.Append("contract C\n    associate Item\n");
        var requirements = axis == "requirements" ? size : 1;
        for (var i = 0; i < requirements; i++)
        {
            text.Append($"    func read{i}() -> Self.Item\n");
        }

        var count = axis is "declarations" or "external" or "refused" or "unrelated" ? size : 1;
        for (var n = count - 1; n >= 0; n--)
        {
            text.Append($"struct S{n}\n    Self is C\n");
            if (explicitBinding)
            {
                text.Append("    associate C.Item is i32\n");
            }

            var (result, body) = axis switch
            {
                "external" when n != 0 => ($"S{n - 1}.(C).Item", "42"),
                "refused" => ($"S{(n + size - 1) % size}.(C).Item", "$abort(\"unused\")"), // external's chain, closed
                _ => ("i32", "42"),
            };
            for (var i = 0; i < requirements; i++)
            {
                text.Append($"    public func read{i}() -> {result} => {body}\n");
            }
        }

        return text.ToString();
    }

    private static string Constants(string names)
        => string.Concat(names.Select(static x => $"    public func {x}(self: ref/Self) -> i32 => 0\n"));

    // A ladder's rungs L_0 .. L_{n-1}: L_i.X from A_i.X and B_i.X, each from L_{i+1}.X.
    private static string Rungs(int n)
        => string.Concat(Enumerable.Range(0, n).Select(static i => $"struct L{i}\n    Self is LC\n" +
            $"    public func a(self: ref/Self) -> A{i}.(LC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> B{i}.(LC).X => $abort(\"b\")\n" +
            $"struct A{i}\n    Self is LC\n" + Reads($"L{i + 1}") + $"struct B{i}\n    Self is LC\n" + Reads($"L{i + 1}")));

    private static string Reads(string next)
        => $"    public func a(self: ref/Self) -> {next}.(LC).X => $abort(\"a\")\n    public func b(self: ref/Self) -> {next}.(LC).X => $abort(\"b\")\n";

    private static string RingMember(string name, string next, string indent)
        => $"{indent}struct {name}\n{indent}    Self is RC\n" +
            $"{indent}    public func a(self: ref/Self) -> {next}.(RC).X => $abort(\"a\")\n" +
            $"{indent}    public func b(self: ref/Self) -> {next}.(RC).Y => $abort(\"b\")\n" +
            $"{indent}    public func c(self: ref/Self) -> i32 => 0\n" +
            $"{indent}    public func d(self: ref/Self) -> {next}.(RC).X => $abort(\"d\")\n";

    // n links of a chain of values, each its next one's `link` (ValueAndPremiseChain), below the Contract CC and G, whose value is its
    // argument and whose premise holds at a Copy one alone.
    private static string PremiseLinks(int n, Func<int, string> link)
        => "contract CC\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct G<T>\n    T is Copy\n    Self is CC\n    public func a(self: ref/Self) -> T => $abort(\"a\")\n" +
            string.Concat(Enumerable.Range(0, n).Select(i => $"struct C{i}\n    Self is CC\n    public func a(self: ref/Self) -> {link(i + 1)}.(CC).X => $abort(\"a\")\n"));

    // n links of a chain of values, each its next one's `link` (SpecifiedValueChain), below the Contracts CC and Q and N with `members`.
    private static string SpecifiedLinks(int n, string members, Func<int, string> link)
        => "contract CC\n    associate X\n    func a(self: ref/Self) -> Option<Self.X>\ncontract Q\n    associate Y\nstruct N<T>\n" + members +
            string.Concat(Enumerable.Range(0, n).Select(i => $"struct C{i}\n    Self is CC\n    public func a(self: ref/Self) -> {link(i + 1)}.(Q).Y => $abort(\"a\")\n")) +
            $"struct C{n}\n    Self is CC\n    public func a(self: ref/Self) -> Option<i32> => $abort(\"a\")\n()";

    // The Contracts and Types of SharedConditionContracts and SharedConditionInCycle, `last` the last one's Type.
    private static string SharedContracts(int n, string last)
        => SharedCondition("struct D<T>\n    T is B0\n", "T is K0") +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"contract K{i}\n    associate V is K{i + 1}\n    associate W is K{i + 1}\n" +
                $"struct B{i}\n    Self is K{i}\n    associate K{i}.V is B{i + 1}\n    associate K{i}.W is B{i + 1}\n")) +
            $"contract K{n}\n    associate V is Copy\nstruct B{n}\n    Self is K{n}\n    associate K{n}.V is {last}\n";

    private static string SharedCondition(string head, string condition)
        => "contract C\n    associate X\ncontract C2: C\n    func b(self: ref/Self) -> Self.X\ncontract C3: C\n    func c(self: ref/Self) -> Self.X\n" + head +
            $"    Self is C\n    Self is C2 when {condition}\n        public func b(self: ref/Self) -> i32 => $abort(\"b\")\n" +
            "    Self is C3\n    public func c(self: ref/Self) -> i32 => $abort(\"c\")\n";
}
