// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What the interners keep one instance of: a content, its key in the interner's levels and its one comparison with an instance. Every
// object in it counts by its identity, so a key holds for its process alone: a library read from its image is filed anew by it (LibraryImage).
internal sealed partial class TyCtxt
{
    /// <summary>Gets the key of an interned meet (Binding.MeetOf).</summary>
    /// <param name="operands">Its operands, in their order.</param>
    /// <returns>The key.</returns>
    internal static int MeetKey(ReadOnlySpan<BoundOrigin> operands)
    {
        var hash = default(HashCode);
        Add(ref hash, operands);
        return hash.ToHashCode();
    }

    private static void Add<T>(ref HashCode hash, ReadOnlySpan<T> parts)
    {
        foreach (var part in parts)
        {
            hash.Add(RuntimeHelpers.GetHashCode(part));
        }
    }

    /// <summary>A Type's content (Intern's parts).</summary>
    internal readonly ref struct TypeContent(BoundTypeKind kind, BindingSymbol? symbol, SemanticsKind semantics, ReadOnlySpan<BoundType> components, long length, BoundOrigin? origin, ReadOnlySpan<BoundOrigin> originArguments, BoundLength? lengthExpression, ReadOnlySpan<BoundLength?> lengthArguments, Subst? instanceContext, Koto? binder, Koto? rest)
    {
        private readonly ReadOnlySpan<BoundType> components = components;
        private readonly ReadOnlySpan<BoundOrigin> originArguments = originArguments;
        private readonly ReadOnlySpan<BoundLength?> lengthArguments = lengthArguments;

        internal TypeContent(BoundType type)
            : this(type.Kind, type.Symbol, type.Semantics, (BoundType[])type.Components, type.Length, type.Origin, (BoundOrigin[])type.OriginArguments, type.LengthExpression, type.LengthArguments, type.InstanceContext, type.Binder, type.Rest)
        {
        }

        internal int Key()
        {
            var hash = default(HashCode);
            hash.Add(kind);
            hash.Add(semantics);
            hash.Add(length);
            Add<object?>(ref hash, [symbol, lengthExpression, origin, instanceContext, binder, rest]);
            Add(ref hash, this.lengthArguments);
            Add(ref hash, this.originArguments);
            Add(ref hash, this.components);
            return hash.ToHashCode();
        }

        internal bool IsOf(BoundType type) => this.HasShapeOf(type) && this.HasLengthsOf(type) && this.HasOriginsOf(type) && this.HasContextOf(type);

        private bool HasShapeOf(BoundType type) => type.Kind == kind && ReferenceEquals(type.Symbol, symbol) && type.Semantics == semantics && this.components.SequenceEqual((BoundType[])type.Components);

        private bool HasLengthsOf(BoundType type) => type.Length == length && ReferenceEquals(type.LengthExpression, lengthExpression) && this.lengthArguments.SequenceEqual(type.LengthArguments);

        private bool HasOriginsOf(BoundType type) => ReferenceEquals(type.Origin, origin) && this.originArguments.SequenceEqual((BoundOrigin[])type.OriginArguments);

        private bool HasContextOf(BoundType type) => ReferenceEquals(type.InstanceContext, instanceContext) && ReferenceEquals(type.Binder, binder) && ReferenceEquals(type.Rest, rest);
    }

    /// <summary>A substitution's content.</summary>
    internal readonly ref struct SubstContent(BindingSymbol target, BoundType? self, BoundType? declaring, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths, ReadOnlySpan<BoundOrigin> origins, ReadOnlySpan<BoundOrigin> inputs)
    {
        private readonly ReadOnlySpan<BoundType?> types = types;
        private readonly ReadOnlySpan<BoundLength?> lengths = lengths;
        private readonly ReadOnlySpan<BoundOrigin> origins = origins;
        private readonly ReadOnlySpan<BoundOrigin> inputs = inputs;

        internal SubstContent(Subst subst)
            : this(subst.Target, subst.Self, subst.Declaring, subst.Types, subst.Lengths, subst.Origins, subst.Inputs)
        {
        }

        internal int Key()
        {
            var hash = default(HashCode);
            Add<object?>(ref hash, [target, self, declaring]);
            Add(ref hash, this.types);
            Add(ref hash, this.lengths);
            Add(ref hash, this.origins);
            Add(ref hash, this.inputs);
            return hash.ToHashCode();
        }

        internal bool IsOf(Subst subst) => ReferenceEquals(subst.Target, target) && ReferenceEquals(subst.Self, self) && ReferenceEquals(subst.Declaring, declaring) && this.HasArgumentsOf(subst);

        private bool HasArgumentsOf(Subst subst) => this.types.SequenceEqual(subst.Types) && this.lengths.SequenceEqual(subst.Lengths) && this.origins.SequenceEqual(subst.Origins) && this.inputs.SequenceEqual(subst.Inputs);
    }
}
