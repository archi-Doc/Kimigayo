// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;

#pragma warning disable SA1402 // The arguments and the request that an answer hands out are one vocabulary.

namespace Kimi.Mcp;

/// <summary>The arguments of <c>apply</c>, all of them needed, which are also how an answer hands a request out.</summary>
/// <param name="Project">The project.</param>
/// <param name="From">The number of the state that the documents have now.</param>
/// <param name="Candidate">The number of the state that they are to have.</param>
/// <param name="Documents">The documents that differ between the two, for the person who is asked to allow it (DECISIONS Q180).</param>
/// <param name="Answer">The number of the answer that hands the request out. What a later answer told of a document the request was formed without.</param>
internal sealed record ApplyArguments(string Project, string From, string Candidate, ApplyDocuments Documents, int Answer);

/// <summary>Documents, named as an answer names them.</summary>
/// <param name="Write">Those that are made or replaced.</param>
/// <param name="Delete">Those that are deleted.</param>
internal sealed record ApplyDocuments(string[] Write, string[] Delete)
{
    /// <summary>Names the documents of a plan, whatever was decided on them.</summary>
    /// <param name="documents">The documents.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns>The names.</returns>
    public static ApplyDocuments Of(IEnumerable<AppliedDocument> documents, string folder)
    {
        var deleted = documents.ToLookup(static x => x.After?.Absent == true, x => TryAnswer.Name(x.File.Value, folder));
        return new([.. deleted[false]], [.. deleted[true]]);
    }

    /// <summary>Tells whether two lists name the same documents, and the same of them as deleted, in any order and spelling.</summary>
    /// <param name="other">The other list.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns><see langword="true"/> when they do.</returns>
    public bool Same(ApplyDocuments other, string folder)
    {
        return Files(this.Write).SetEquals(Files(other.Write)) && Files(this.Delete).SetEquals(Files(other.Delete));

        HashSet<SourceIdentity?> Files(string[] names) => [.. names.Select(x => SourceIdentity.TryFromPath(Path.Combine(folder, x), out var file) ? file : default(SourceIdentity?))];
    }
}

/// <summary>Why no request is handed out for a candidate. Otherwise: a document that it changes, or one of a candidate that stood already, stands otherwise than in the
/// state from which it would be written. Nothing: every document has the candidate's state. NotKept: that state was let go.</summary>
internal enum NoRequest : byte
{
    Otherwise,
    Nothing,
    NotKept,
}

/// <summary>The request by which a candidate is written, as far as the client knows the disk, or why there is none.</summary>
/// <param name="Request">The request; null for none.</param>
/// <param name="Why">Why there is none.</param>
/// <param name="From">The number of the state from which the candidate would be written; null where none of its states stood on the disk.</param>
/// <param name="Documents">The documents that stand otherwise, named as an answer names them.</param>
internal sealed record ReadyRequest(ApplyArguments? Request, NoRequest? Why, string? From, string[] Documents);
