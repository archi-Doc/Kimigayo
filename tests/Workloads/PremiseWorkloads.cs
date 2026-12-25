// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;

namespace Verification;

// Premise supply workloads (PLAN G170), linked into tests and benchmarks so that their inputs cannot drift apart. In each, the premises of
// `probe` are asked whether its parameter's Type is Mark; an axis scales one way in which they supply the answer by `size`. The expected outcome
// follows from SPEC 8.3.2, never from a compiler's speed. No input declares a recursive Contract, so every premise supplies finitely many facts.
internal static class PremiseWorkloads
{
    // Every axis, with the code of the one record of a program that is refused, or null where it is accepted.
    internal static readonly (string Axis, DiagnosticCode? Code)[] Axes =
    [
        ("depth", null), // one premise, the asked Type `size` associated Types below it
        ("width", null), // one premise that supplies `size` associated Types, and each of them `size` more; the last one answers
        ("shared", null), // one premise above `size` refinement diamonds: 2^size paths to the Contract that answers
        ("identity", null), // the facts of a chain of `size` links under T, asked at another subject, U's X, through `U.(S).X is T`
        ("uses", null), // the same question `size` times in one body
        ("edit", null), // `size` premises on as many subjects, the last of them asked, and edited by Edit
        ("exhausted", DiagnosticCode.UnprovenConstraint_Kd), // width's facts, none of which answers
    ];

    private const int Links = 8; // The chain's length on an axis that does not scale it.

    internal static string Create(string axis, int size) => axis switch
    {
        "depth" => Chain(size) + Probe("T", Path("T", size), ["T is L0"]),
        "width" => Fans(size, ": Mark"),
        "shared" => string.Concat(Enumerable.Range(0, size).Select(static i => $"contract B{i}: P{i}, Q{i}\ncontract P{i}: B{i + 1}\ncontract Q{i}: B{i + 1}\n")) +
            $"contract B{size}: Mark\n" + Probe("T", "T", ["T is B0"]),
        "identity" => Chain(size) + "contract S\n    associate X\n" + Probe("T, U", Path("U.(S).X", size), ["T is L0", "U is S", "U.(S).X is T"]),
        "uses" => Chain(Links) + Probe("T", Path("T", Links), ["T is L0"], size),
        "edit" => Premises(size, "L0"),
        "exhausted" => Fans(size, string.Empty),
        _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, null),
    };

    // Binds the program and tells whether the outcome is the axis's.
    internal static bool Holds(Compilation c, DiagnosticCode? code)
        => c.Bind().IsComplete == (code is null) && c.Binding.Issues.Count == (code is null ? 0 : 1) && (code is null || c.Binding.Issues[0].Code == code);

    // The edit of one premise of an edit program: each call exchanges the asked subject's `is L0` and `is Narrow`, a Contract that refines L0, so
    // the program is valid before and after it. The second clause comes from `donor`, an empty compilation that is never bound.
    internal static Action Edit(Compilation c, Compilation donor, int size)
    {
        donor.Kotonoha.AddSource(new("donor.kimi", Premises(size, "Narrow")));
        var (probe, other) = (ProbeOf(c), ProbeOf(donor));
        var (current, next) = (probe.TypeConstraints[size - 1], other.TypeConstraints[size - 1]);
        Replace(other, next, new CodeBlockKoto(next.CodeContext));
        return () =>
        {
            Replace(probe, current, next);
            (current, next) = (next, current);
        };

        static void Replace(FunctionKoto function, Koto old, Koto with)
        {
            if (!KotoHelper.Replace(function, old, with))
            {
                throw new InvalidOperationException("The edited premise is not the function's.");
            }
        }
    }

    // L0 to Ln, each one's N the next one, the last one Mark.
    private static string Chain(int n)
        => string.Concat(Enumerable.Range(0, n).Select(static i => $"contract L{i}\n    associate N is L{i + 1}\n")) + $"contract L{n}: Mark\n";

    // The Type n links below `subject`, which is L0.
    private static string Path(string subject, int n)
        => subject + string.Concat(Enumerable.Range(0, n).Select(static i => $".(L{i}).N"));

    // Top with n associated Types that are Mid, and Mid with n that are Leaf.
    private static string Fans(int n, string leaf)
        => $"contract Leaf{leaf}\n" + Fan("Mid", "Leaf", n) + Fan("Top", "Mid", n) + Probe("T", $"T.(Top).A{n - 1}.(Mid).A{n - 1}", ["T is Top"]);

    private static string Fan(string name, string item, int n)
        => $"contract {name}\n" + string.Concat(Enumerable.Range(0, n).Select(i => $"    associate A{i} is {item}\n"));

    // n subjects that are L0, the last one by `last`: L0, or Narrow, which refines it.
    private static string Premises(int n, string last)
        => Chain(Links) + "contract Narrow: L0\n" + Probe(
            string.Join(", ", Enumerable.Range(0, n).Select(static i => $"T{i}")),
            Path($"T{n - 1}", Links),
            Enumerable.Range(0, n).Select(i => $"T{i} is {(i == n - 1 ? last : "L0")}"));

    private static string Probe(string parameters, string type, IEnumerable<string> premises, int uses = 1)
        => $"contract Mark\nfunc need<V>(v: ref/V)\n    V is Mark\n    ()\nfunc probe<{parameters}>(v: ref/{type})\n" +
            string.Concat(premises.Select(static x => $"    {x}\n")) + string.Concat(Enumerable.Repeat("    need(v)\n", uses));

    private static FunctionKoto ProbeOf(Compilation c)
        => c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<FunctionKoto>().Single(static x => x.Name == "probe");
}
