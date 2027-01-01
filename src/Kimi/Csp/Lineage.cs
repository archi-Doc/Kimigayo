// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Csp;

/// <summary>How the states of a project came about for one client (settled design 6.7, rules 1 and 2): which it made from which by edits, which an answer showed as the
/// disk's, and which an apply brought to the disk whole. It has their identities alone, so it holds no content, and a state that was let go and is made again is known.</summary>
internal sealed class Lineage
{
    private readonly Dictionary<string, List<string>> bases = []; // Of each candidate; the one from which it was made last comes first.
    private readonly HashSet<string> shown = [];
    private readonly List<string> applied = []; // In the order of each one's last time.

    /// <summary>Tells whether the client made a state by edits; the disk may have been that state, too.</summary>
    /// <param name="id">The state's identity.</param>
    /// <returns><see langword="true"/> when it did.</returns>
    public bool IsCandidate(string id) => this.bases.ContainsKey(id);

    /// <summary>Tells whether an answer showed a state as the disk's.</summary>
    /// <param name="id">The state's identity.</param>
    /// <returns><see langword="true"/> when one did.</returns>
    public bool WasShown(string id) => this.shown.Contains(id);

    /// <summary>Tells whether a state stood on the disk as the client knows it: an answer showed it there, or an apply brought all its documents there.</summary>
    /// <param name="id">The state's identity.</param>
    /// <returns><see langword="true"/> when it did.</returns>
    public bool Stood(string id) => this.shown.Contains(id) || this.applied.Contains(id);

    /// <summary>Tells whether a state was made from another one by the client's edits alone, in one step or in several.</summary>
    /// <param name="from">The identity of the earlier state.</param>
    /// <param name="candidate">The identity of the later one.</param>
    /// <returns><see langword="true"/> when it was.</returns>
    public bool Leads(string from, string candidate) => from != candidate && this.Chain(candidate, null).Contains(from);

    /// <summary>Finds the state from which a candidate is to be written: of itself and those that it was made from the one applied last, else the nearest that was the disk's.
    /// The candidate itself counts, since what stood once and does not any more was taken back, and an older state would write it again.</summary>
    /// <param name="candidate">The identity of the candidate.</param>
    /// <param name="base">The identity of the state from which it is being made; null where an earlier answer showed it.</param>
    /// <returns>The identity of the state, or null where none of them stood on the disk.</returns>
    public string? From(string candidate, string? @base)
    {
        var chain = this.Chain(candidate, @base);
        var all = chain.ToHashSet();
        return this.applied.FindLast(all.Contains) ?? chain.Find(this.shown.Contains);
    }

    /// <summary>Records that edits made a state.</summary>
    /// <param name="base">The identity of the state that was edited.</param>
    /// <param name="candidate">The identity of the state made.</param>
    public void Make(string @base, string candidate)
    {
        var all = this.bases.GetValueOrDefault(candidate, []);
        all.Remove(@base);
        all.Insert(0, @base);
        this.bases[candidate] = all;
    }

    /// <summary>Records that an answer shows a state as the disk's.</summary>
    /// <param name="id">The state's identity.</param>
    public void Show(string id) => this.shown.Add(id);

    /// <summary>Records that every document of a candidate was brought to the disk, whatever stands there besides.</summary>
    /// <param name="candidate">The identity of the candidate.</param>
    public void Apply(string candidate)
    {
        this.applied.Remove(candidate);
        this.applied.Add(candidate);
    }

    // A state and all from which it was made, each once, the nearest first.
    private List<string> Chain(string candidate, string? @base)
    {
        List<string> chain = [candidate];
        var met = new HashSet<string>(chain);
        for (var i = 0; i < chain.Count; i++)
        {
            IEnumerable<string> bases = this.bases.GetValueOrDefault(chain[i], []);
            chain.AddRange((i == 0 && @base is not null ? bases.Prepend(@base) : bases).Where(met.Add));
        }

        return chain;
    }
}
