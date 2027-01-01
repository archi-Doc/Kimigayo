// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace Kimi.Csp;

/// <summary>How the states of a project came about for one client (settled design 6.7, rules 1 and 2): which it made from which by edits, which an answer showed as the
/// disk's, which an apply brought to the disk whole or found there, and which documents a candidate has otherwise. It has identities alone, so it holds no content, and a state
/// that was let go and is made again is known.</summary>
internal sealed class Lineage
{
    private readonly Dictionary<string, List<string>> bases = []; // Of each candidate; the one from which it was made last comes first.
    private readonly Dictionary<string, HashSet<SourceIdentity>> documents = []; // Of each candidate.
    private readonly HashSet<string> edited = []; // The candidates that edits have made since they last stood.
    private readonly List<(string Id, Standing By)> stood = []; // In the order of each one's last time.

    private enum Standing : byte
    {
        Shown,
        Found,
        Applied,
    }

    /// <summary>Tells whether the client made a state by edits; the disk may have been that state, too.</summary>
    /// <param name="id">The state's identity.</param>
    /// <returns><see langword="true"/> when it did.</returns>
    public bool IsCandidate(string id) => this.bases.ContainsKey(id);

    /// <summary>Tells whether an answer showed a state as the disk's.</summary>
    /// <param name="id">The state's identity.</param>
    /// <returns><see langword="true"/> when one did.</returns>
    public bool WasShown(string id) => this.stood.Contains((id, Standing.Shown));

    /// <summary>Tells whether a state stood on the disk as the client knows it: an answer showed it there, or an apply brought all its documents there or found them there.</summary>
    /// <param name="id">The state's identity.</param>
    /// <returns><see langword="true"/> when it did.</returns>
    public bool Stood(string id) => this.stood.Exists(x => x.Id == id);

    /// <summary>Tells whether a state was made from another one by the client's edits alone, in one step or in several.</summary>
    /// <param name="from">The identity of the earlier state.</param>
    /// <param name="candidate">The identity of the later one.</param>
    /// <returns><see langword="true"/> when it was.</returns>
    public bool Leads(string from, string candidate) => from != candidate && this.Chain(candidate, null).Contains(from);

    /// <summary>Finds the state from which a candidate is to be written: of itself and those that it was made from, the nearest that stood since the one applied last, that one
    /// included. An older state would write again what stood and was taken back: so the candidate itself counts, and so does what came to the disk without an apply. What stood
    /// before the last apply does not, since the client has gone from there itself. An apply that wrote nothing, as of a request that is sent twice, goes nowhere.</summary>
    /// <param name="candidate">The identity of the candidate.</param>
    /// <param name="base">The identity of the state from which it is being made; null where an earlier answer showed it.</param>
    /// <returns>The identity of the state, or null where none of them stood on the disk.</returns>
    public string? From(string candidate, string? @base)
    {
        var chain = this.Chain(candidate, @base);
        var all = chain.ToHashSet();
        var since = this.stood.Skip(this.stood.FindLastIndex(x => x.By == Standing.Applied && all.Contains(x.Id))).Select(static x => x.Id).ToHashSet(); // All where none was applied.
        return chain.Find(since.Contains);
    }

    /// <summary>Gives the documents that a candidate has otherwise than the files had when the client's edits of them began: those of each time that it was made.</summary>
    /// <param name="candidate">The candidate's identity.</param>
    /// <returns>The documents; none of a state that no edits made.</returns>
    public IReadOnlyCollection<SourceIdentity> DocumentsOf(string candidate) => this.documents.GetValueOrDefault(candidate, []);

    /// <summary>Gives those of them that who goes on from the candidate has otherwise, too: none where the files were the candidate after edits last made it.</summary>
    /// <param name="candidate">The candidate's identity.</param>
    /// <returns>The documents; none of a state that no edits made.</returns>
    public IReadOnlyCollection<SourceIdentity> DocumentsSince(string candidate) => this.edited.Contains(candidate) ? this.DocumentsOf(candidate) : [];

    /// <summary>Records that edits made a state.</summary>
    /// <param name="base">The identity of the state that was edited.</param>
    /// <param name="candidate">The identity of the state made.</param>
    /// <param name="documents">The documents that it has otherwise, those that were recorded before among them: who allows a run of the candidate is to see each.</param>
    public void Make(string @base, string candidate, IEnumerable<SourceIdentity> documents)
    {
        this.documents[candidate] = [.. documents];
        this.edited.Add(candidate);
        var all = this.bases.GetValueOrDefault(candidate, []);
        all.Remove(@base);
        all.Insert(0, @base);
        this.bases[candidate] = all;
    }

    /// <summary>Records that an answer shows a state as the disk's.</summary>
    /// <param name="id">The state's identity.</param>
    public void Show(string id) => this.Stand(id, Standing.Shown);

    /// <summary>Records that every document of a candidate was brought to the disk or was there already, whatever stands there besides.</summary>
    /// <param name="candidate">The identity of the candidate.</param>
    /// <param name="wrote">Whether one of them was written.</param>
    public void Apply(string candidate, bool wrote) => this.Stand(candidate, wrote ? Standing.Applied : Standing.Found);

    private void Stand(string id, Standing by)
    {
        this.edited.Remove(id);
        this.stood.Remove((id, by));
        this.stood.Add((id, by));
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
