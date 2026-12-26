// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>Preserves Origin declaration locations without allocating storage on Origin-free nodes.</summary>
internal sealed class OriginNameList : List<string>
{
    /// <summary>Gets each name's place: its span, and the written Name that declares it (<c>origin a</c>), whose parent is the Type it stands in; no Name for a header's slot and for a name that <c>during</c> introduces.</summary>
    internal List<(SourceSpan Span, Koto? Name)> Places { get; } = new();

    /// <summary>Gets or sets the written header, braces included, of a struct or enum Origin header.</summary>
    internal SourceSpan HeaderSpan { get; set; }

    /// <summary>Gets or sets the syntax Error of a header with a refused entry, whose slots are not all known: a check that counts them rests on it.</summary>
    internal DiagnosticKey? Cause { get; set; }

    /// <summary>Gets or sets a value indicating whether the header writes its names without <c>origin</c> (temporary: OB-N16).</summary>
    internal bool Bare { get; set; }

    /// <summary>Compares names and order, which fragments must repeat (SPEC 6.1.2, 15.3); a header with a refused entry agrees with one that has every name it writes, and with another such header.</summary>
    /// <param name="a">The first parameter list.</param>
    /// <param name="b">The second parameter list.</param>
    /// <returns>Whether both lists declare the same binders.</returns>
    internal static bool SameParameters(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a is OriginNameList { Cause: not null })
        {
            return b is OriginNameList { Cause: not null } || a.All(b.Contains);
        }

        if (b is OriginNameList { Cause: not null })
        {
            return b.All(a.Contains);
        }

        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Writes <c> {origin a, origin b}</c>, or <c> {a, b}</c> where the header does; nothing when no slot is declared, since a Type without own slots omits the header (SPEC 15.3.2).</summary>
    /// <param name="origins">Declared Origin parameters.</param>
    /// <param name="builder">The destination builder.</param>
    internal static void WriteTo(IReadOnlyList<string> origins, ref IndentedStringBuilder builder)
    {
        if (origins.Count == 0)
        {
            return;
        }

        builder.Append(" {");
        for (var i = 0; i < origins.Count; i++)
        {
            if (i > 0)
            {
                builder.AppendCommaAndSpace();
            }

            if (origins is not OriginNameList { Bare: true })
            {
                builder.Append("origin ");
            }

            builder.Append(origins[i]);
        }

        builder.Append('}');
    }

    /// <summary>Tells whether a written Name is the one that declares its Origin here, neither a repeated nor a refused one.</summary>
    /// <param name="name">The Name of an entry <c>origin a</c>.</param>
    /// <returns>Whether the list holds that Name.</returns>
    internal bool DeclaredBy(IdentifierNameKoto name)
        => this.IndexOf(name.IdentifierName) is var at and >= 0 && ReferenceEquals(this.Places[at].Name, name);

    internal void Add(string name, SourceSpan span, Koto? declared = null)
    {
        this.Add(name);
        this.Places.Add((span, declared));
    }

    /// <summary>Appends parsed parameters into this exposed list, keeping spans.</summary>
    /// <param name="source">The parsed parameters.</param>
    internal void AppendFrom(IReadOnlyList<string> source)
    {
        if (source is OriginNameList header)
        {
            (this.HeaderSpan, this.Cause, this.Bare) = (header.HeaderSpan, header.Cause, header.Bare);
        }

        for (var i = 0; i < source.Count; i++)
        {
            this.Add(source[i], source is OriginNameList located && i < located.Places.Count ? located.Places[i].Span : default);
        }
    }
}
