// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;

namespace Verification;

// Origin proof workloads (PLAN G74), linked into tests and benchmarks so their inputs cannot drift apart. Each family scales one
// shape by `size`; the expected outcome follows from SPEC 15.3.4-15.3.7 and 15.6.1, never from a compiler's speed.
internal static class OriginProofWorkloads
{
    // Every family, with the diagnostic codes a size-independent check reports (one per record, space-separated), or null when the
    // program is accepted. The composite families' join fails for each operand: a meet outlives x only when each operand does, so `a
    // outlives x` and `b outlives x` are two records (SPEC 15.3, 23.1.2; R7-O1 H, the Middle's (iii)).
    internal static readonly (string Family, string? Code)[] Families =
    [
        ("valid", null),
        ("composite", "UnprovenOriginRelation_Kd UnprovenOriginRelation_Kd"),
        ("composite-nokeep", "UnprovenOriginRelation_Kd UnprovenOriginRelation_Kd"),
        ("atomic", "UnprovenOriginRelation_Kd"),
        ("proven", null),
        ("transitive", null),
        ("result", null),
        ("result-failed", "UnprovenOriginRelation_Kd"),
        ("anonymous", null),
        ("generic", null),
        ("chain", null),
        ("chain-broken", "UnprovenOriginRelation_Kd"),
        ("cycle", "UnprovenOriginRelation_Kd"),
        ("where", null),
        ("closure-pending", null),
        ("defaults", null),
    ];

    // `size` borrowed Holder inputs (or chain links) around the family's relation.
    internal static string Create(string family, int size)
    {
        const string Holder = "struct Holder {a}\n    public let item: ref/i32 during a\n    public init(item: ref/i32 during a) => self.item = item\n";
        var source = new StringBuilder(Holder);
        if (family == "where")
        {
            // The chain of `chain` by the Types that g's where clause names (SPEC 15.6.1): each Ti is `ref/(ref/bool during oi) during o(i+1)`,
            // so `o0 outlives oN` is a premise of g's body, a relation its call owes and one its contract keeps o0 by (PLAN G2479).
            var origins = string.Join(", ", Enumerable.Range(0, size + 1).Select(static i => $"o{i}: ref/i32"));
            var links = Enumerable.Range(0, size).ToArray();
            static string Link(int i) => $"ref/(ref/bool during o{i}) during o{i + 1}";
            return $"func g<{string.Join(", ", links.Select(static i => $"T{i}"))}>({origins}, {string.Join(", ", links.Select(static i => $"m{i}: Option<T{i}>"))}) -> ref/i32 during o{size}\n" +
                string.Concat(links.Select(static i => $"    T{i} is {Link(i)}\n")) + "    return o0\n" +
                $"func u({origins}) -> ref/i32 during o{size}\n" + string.Concat(links.Select(static i => $"    origin o{i} outlives o{i + 1}\n")) +
                string.Concat(links.Select(static i => $"    let m{i}: Option<{Link(i)}> = .None\n")) +
                $"    return g({string.Join(", ", Enumerable.Range(0, size + 1).Select(static i => $"o{i}"))}, {string.Join(", ", links.Select(static i => $"m{i}"))})\npublic func main() => ()\n";
        }

        if (family is "chain" or "chain-broken" or "cycle")
        {
            // A chain o0 >= o1 >= ... >= oN of clauses; the broken chain omits its middle link, and the cycle closes the chain
            // without reaching the queried Origin q.
            source.Append("func g(");
            for (var i = 0; i <= size; i++)
            {
                source.Append(i == 0 ? string.Empty : ", ").Append('o').Append(i).Append(": ref/i32");
            }

            source.Append(family == "cycle" ? ", q: ref/i32) -> ref/i32 during q\n" : ") -> ref/i32 during o" + size + "\n");
            for (var i = 0; i < size; i++)
            {
                if (family != "chain-broken" || i != size / 2)
                {
                    source.Append("    origin o").Append(i).Append(" outlives o").Append(i + 1).Append('\n');
                }
            }

            if (family == "cycle")
            {
                source.Append("    origin o").Append(size).Append(" outlives o0\n");
            }

            source.Append("    return o0\npublic func main() => ()\n");
            return source.ToString();
        }

        if (family == "defaults")
        {
            // `size` defaulted parameters chaining the callee's Origins o0 >= o1 >= ... >= oN: each default's Type is well formed only
            // under its link, which the caller's clauses prove at the call and which bounds the call's solution (DECISIONS BU-51).
            source.Append("func f(");
            for (var i = 0; i <= size; i++)
            {
                source.Append(i == 0 ? string.Empty : ", ").Append('x').Append(i).Append(": ref/i32 during o").Append(i);
            }

            for (var i = 1; i <= size; i++)
            {
                source.Append(", w").Append(i).Append(": Option<ref/(ref/i32 during o").Append(i - 1).Append(") during o").Append(i).Append("> = .None");
            }

            source.Append(") -> ref/i32 during o").Append(size).Append("\n    return x").Append(size).Append("\nfunc g(");
            for (var i = 0; i <= size; i++)
            {
                source.Append(i == 0 ? string.Empty : ", ").Append('p').Append(i).Append(": ref/i32");
            }

            source.Append(") -> ref/i32 during p").Append(size).Append('\n');
            for (var i = 0; i < size; i++)
            {
                source.Append("    origin p").Append(i).Append(" outlives p").Append(i + 1).Append('\n');
            }

            source.Append("    return f(");
            for (var i = 0; i <= size; i++)
            {
                source.Append(i == 0 ? string.Empty : ", ").Append('p').Append(i);
            }

            source.Append(")\npublic func main() => ()\n");
            return source.ToString();
        }

        if (family == "closure-pending")
        {
            // `size` locals of one Closure body, each a Borrow of an environment binding: a pending relation each, judged once the
            // Closure is classified (DECISIONS R4-M126 §2.5; PLAN V16: one list entry per formation).
            source.Append("func g() -> i32\n    let n: i32 = 1\n    let f = func [n] () -> i32\n");
            for (var i = 0; i < size; i++)
            {
                source.Append("        var r").Append(i).Append(": ref/i32 = n@ref\n");
            }

            source.Append("        return r0@follow");
            for (var i = 1; i < size; i++)
            {
                source.Append(" + r").Append(i).Append("@follow");
            }

            source.Append("\n    return f()\npublic func main() => ()\n");
            return source.ToString();
        }

        var holders = new StringBuilder();
        for (var i = 1; i <= size; i++)
        {
            holders.Append(", h").Append(i).Append(": ref/Holder");
        }

        var keep = family == "composite-nokeep" ? string.Empty : ", s: ref/i32, keep: uniq/(ref/i32 during s)";
        switch (family)
        {
            case "valid":
                source.Append("func g(c: bool, a: ref/i32, b: ref/i32, x: ref/i32").Append(holders).Append(keep).Append(") -> ref/i32 during (a and b)\n    let k = if c => a else => b\n    return k\n");
                break;
            case "composite" or "composite-nokeep":
                source.Append("func g(c: bool, a: ref/i32, b: ref/i32, x: ref/i32").Append(holders).Append(keep).Append(") -> i32\n    let k: ref/i32 during x = if c => a else => b\n    return k@follow\n");
                break;
            case "atomic":
                source.Append("func g(c: bool, a: ref/i32, b: ref/i32, x: ref/i32").Append(holders).Append(keep).Append(") -> i32\n    let k: ref/i32 during x = a\n    return k@follow\n");
                break;
            case "proven":
                source.Append("func g(c: bool, a: ref/i32, b: ref/i32, x: ref/i32").Append(holders).Append(keep).Append(") -> i32\n    origin a outlives x\n    origin b outlives x\n    let k: ref/i32 during x = if c => a else => b\n    return k@follow\n");
                break;
            case "transitive":
                source.Append("func g(c: bool, a: ref/i32, b: ref/i32, d: ref/i32, x: ref/i32").Append(holders).Append(keep).Append(") -> i32\n    origin b outlives x\n    origin d outlives x\n    origin a outlives d\n    let k: ref/i32 during x = if c => a else => b\n    return k@follow\n");
                break;
            case "result":
                source.Append("func g(p: ref/Holder").Append(holders).Append(keep).Append(") -> ref/(ref/i32 during p) during p => p.item@ref\n");
                break;
            case "result-failed":
                source.Append("func g(p: ref/Holder, q: ref/i32").Append(holders).Append(keep).Append(") -> ref/(ref/i32 during q) during p => p.item@ref\n");
                break;
            case "anonymous":
                source.Append("func g(c: bool, a: ref/i32, x: ref/i32").Append(holders).Append(keep).Append(") -> i32\n    origin a outlives x\n    let f = func (n: ref/i32 during x) -> ref/i32 during x => n\n    return f(a)@follow\n");
                break;
            case "generic":
                source.Append("func g<T>(c: bool, a: ref/T, b: ref/T, x: ref/T").Append(holders).Append(keep).Append(") -> ref/T during (a and b)\n    let k = if c => a else => b\n    return k\n");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(family));
        }

        source.Append("public func main() => ()\n");
        return source.ToString();
    }
}
