// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Compiler.Target;

namespace Kimi.Compiler;

// The library's image: the objects of a frozen library (KimiLibrary.Of's) as bytes. The published kimi.exe writes one per target, once, when
// it is built (scripts/build-kimi.ps1), and carries them as resources; its starts then read the library instead of freezing it.
// Owner: what an image is, both ways (Write, Read), and where it lies (Find). The freeze stays the one path that makes a library: an image
// is its result, and a file without one (Kimi.dll) freezes.
// Form: numbers, seven bits a byte. The kinds (a kind is a runtime type, as the distance of its method table from KimiLibrary's, which holds
// within one file alone); the objects in the order in which they are reached, each its kind and its length or text; the contents, word by
// word, a reference as the object's number; the maps, each its comparer and its entries.
// Invariants: two processes of one file write the same bytes, which the publish asks. So no hash is written that another process would form
// otherwise: a map is filled from its entries, and the interners' levels, whose keys are such hashes, are filed anew by their contents' keys;
// and an object that a process has once and compares by reference (Shared) is written as its place in that table.
// Dependence: .NET states neither an object's layout nor its method table, which Kind reads; the publish's checks stand for both.
internal static unsafe partial class LibraryImage
{
    private enum Form : byte
    {
        Object,
        Array,
        Text,
        Map, // A Dictionary or a HashSet.
    }

    /// <summary>Gets whether this file carries an image of a target's library.</summary>
    /// <param name="target">The target.</param>
    /// <returns>Whether <see cref="Read(TargetTriple)"/> gives one.</returns>
    internal static bool Carries(TargetTriple target) => !Find(target).IsEmpty;

    /// <summary>Reads a target's library from this file's image.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The library, or null where the file carries no image of it.</returns>
    internal static KimiLibrary? Read(TargetTriple target) => Find(target) is { IsEmpty: false } image ? Read(image) : null;

    /// <summary>Gets what a process has once and the compiler compares by reference; every one that the library reaches is here
    /// (KimiLibraryShapeTest's walk), at a place that every process gives alike.</summary>
    /// <returns>The objects.</returns>
    internal static object[] Shared() => [.. BoundType.Primitives.Values, .. BoundType.WrappingScalars.Values, BoundType.Never, BoundType.Range, BoundOrigin.Static, BoundOrigin.Closed, .. BasicValue.Tags, ReferenceEqualityComparer.Instance];

    /// <summary>Writes a frozen library.</summary>
    /// <param name="library">The library.</param>
    /// <returns>Its image, which this file alone reads.</returns>
    internal static byte[] Write(KimiLibrary library)
    {
        var layer = library.Layer;
        if (!library.Frozen || layer.Refusal is not null)
        {
            throw new InvalidOperationException("Only a frozen library has an image (InternalInvariant).");
        }

        // The levels' objects, which the read files anew. The Types, thousands, go by their Ids, since two that share a key stand as the key says.
        object[] root = [library, layer.Types.Values.SelectMany(static x => x).OrderBy(static x => x.Id).ToArray(), layer.Substs.Values.SelectMany(static x => x).ToArray(), layer.Intersections.Values.SelectMany(static x => x).ToArray()];
        object[] levels = [layer.Types, layer.Substs, layer.Intersections];
        var shared = Shared();
        var kinds = new List<Kind>();
        var order = new List<object>();
        var numbers = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        Writer head = new(), objects = new(), contents = new(), maps = new();
        Number(root);
        for (var at = 0; at < order.Count; at++)
        {
            var item = order[at];
            var place = Array.FindIndex(shared, x => ReferenceEquals(x, item));
            if (place >= 0)
            {
                objects.Add(0, place);
                continue;
            }

            var index = kinds.FindIndex(x => x.Type == item.GetType());
            if (index < 0)
            {
                index = kinds.Count;
                kinds.Add(new(item.GetType()));
            }

            var kind = kinds[index];
            objects.Add(index + 1);
            switch (kind.Form)
            {
                case Form.Text:
                    objects.Add(((string)item).Length);
                    foreach (var unit in (string)item)
                    {
                        objects.Add(unit);
                    }

                    break;

                case Form.Map:
                    WriteMap(item, kind);
                    break;

                default:
                    if (item is Array array)
                    {
                        objects.Add(array.Length);
                    }

                    WriteContent(item, kind);
                    break;
            }
        }

        head.Add(kinds.Count);
        foreach (var kind in kinds)
        {
            head.Add(kind.Type.TypeHandle.Value - Anchor);
        }

        head.Add(order.Count);
        return [.. head.Bytes, .. objects.Bytes, .. contents.Bytes, .. maps.Bytes];

        int Number(object? item)
        {
            if (item is null)
            {
                return 0;
            }

            if (!numbers.TryGetValue(item, out var number))
            {
                order.Add(item);
                numbers.Add(item, number = order.Count);
            }

            return number;
        }

        void WriteContent(object item, Kind kind)
        {
            ref var start = ref Content(item, kind, out var size);
            var word = 0;
            var at = (nint)0;
            for (; at + sizeof(long) <= size; at += sizeof(long))
            {
                ref var value = ref Unsafe.Add(ref start, at);
                contents.Add(kind.IsReference(ref word) ? Number(Unsafe.As<byte, object?>(ref value)) : Unsafe.ReadUnaligned<long>(ref value));
            }

            for (; at < size; at++)
            {
                contents.Add(Unsafe.Add(ref start, at));
            }
        }

        void WriteMap(object map, Kind kind)
        {
            // A map's comparer is its one reference to no collection: the others are its store and its views.
            ref var start = ref Content(map, kind, out var size);
            var word = 0;
            for (var at = (nint)0; at < size; at += sizeof(long))
            {
                if (kind.IsReference(ref word) && Unsafe.As<byte, object?>(ref Unsafe.Add(ref start, at)) is { } comparer and not ICollection)
                {
                    maps.Add(at, Number(comparer));
                }
            }

            maps.Add(0);
            var entries = levels.Contains(map) ? [] : Entries(map).Select(Number).ToArray();
            maps.Add(entries.Length);
            foreach (var entry in entries)
            {
                maps.Add(entry);
            }
        }

        static IEnumerable<object?> Entries(object map)
        {
            if (map is IDictionary dictionary)
            {
                foreach (DictionaryEntry entry in dictionary)
                {
                    yield return entry.Key;
                    yield return entry.Value;
                }
            }
            else
            {
                foreach (var member in (IEnumerable)map)
                {
                    yield return member;
                }
            }
        }
    }

    /// <summary>Reads a library from an image that this file wrote.</summary>
    /// <param name="image">The image.</param>
    /// <returns>The library, frozen.</returns>
    internal static KimiLibrary Read(ReadOnlySpan<byte> image)
    {
        var numbers = new Reader(image);
        var kinds = new Kind?[numbers.Count() + 1]; // None at 0, a shared object's.
        for (var i = 1; i < kinds.Length; i++)
        {
            kinds[i] = new(Type.GetTypeFromHandle(RuntimeTypeHandle.FromIntPtr(Anchor + (nint)numbers.Next()))!);
        }

        // Every object, then every content, then the maps, since an entry's hash may read its key's content.
        var shared = Shared();
        var items = new object?[numbers.Count() + 1]; // Null at 0.
        var kindOf = new Kind?[items.Length];
        for (var i = 1; i < items.Length; i++)
        {
            kindOf[i] = kinds[numbers.Count()];
            items[i] = kindOf[i]?.Make(ref numbers) ?? shared[numbers.Count()];
        }

        for (var i = 1; i < items.Length; i++)
        {
            if (kindOf[i] is { Form: Form.Object or Form.Array } kind)
            {
                ReadContent(items[i]!, kind, ref numbers);
            }
        }

        for (var i = 1; i < items.Length; i++)
        {
            if (kindOf[i] is { Form: Form.Map } kind)
            {
                ReadMap(items[i]!, kind, ref numbers);
            }
        }

        var root = (object[])items[1]!;
        var library = (KimiLibrary)root[0];
        foreach (var type in (BoundType[])root[1])
        {
            LibraryLayer.File(library.Layer.Types, new TyCtxt.TypeContent(type).Key(), type);
        }

        foreach (var subst in (Subst[])root[2])
        {
            LibraryLayer.File(library.Layer.Substs, new TyCtxt.SubstContent(subst).Key(), subst);
        }

        foreach (var meet in (BoundOrigin[])root[3])
        {
            LibraryLayer.File(library.Layer.Intersections, TyCtxt.MeetKey((BoundOrigin[])meet.Operands), meet);
        }

        return library;

        void ReadContent(object item, Kind kind, ref Reader numbers)
        {
            ref var start = ref Content(item, kind, out var size);
            var word = 0;
            var at = (nint)0;
            for (; at + sizeof(long) <= size; at += sizeof(long))
            {
                ref var value = ref Unsafe.Add(ref start, at);
                if (kind.IsReference(ref word))
                {
                    Unsafe.As<byte, object?>(ref value) = items[numbers.Count()];
                }
                else
                {
                    Unsafe.WriteUnaligned(ref value, numbers.Next());
                }
            }

            for (; at < size; at++)
            {
                Unsafe.Add(ref start, at) = (byte)numbers.Next();
            }
        }

        void ReadMap(object map, Kind kind, ref Reader numbers)
        {
            ref var start = ref Content(map, kind, out _);
            for (var at = numbers.Count(); at != 0; at = numbers.Count())
            {
                Unsafe.As<byte, object?>(ref Unsafe.Add(ref start, at)) = items[numbers.Count()];
            }

            var count = numbers.Count();
            switch (map)
            {
                case IDictionary dictionary:
                    for (; count > 0; count -= 2)
                    {
                        dictionary.Add(items[numbers.Count()]!, items[numbers.Count()]);
                    }

                    break;

                case HashSet<BoundConstraint> set: Fill(set, ref numbers); break;
                case HashSet<BoundRequirement> set: Fill(set, ref numbers); break;
                case HashSet<BindingSymbol> set: Fill(set, ref numbers); break;
                case HashSet<Binding.ObligationKey> set: Fill(set, ref numbers); break;
                default: throw new NotSupportedException($"The library holds a {map.GetType()}, which its image cannot fill: give it a case here (InternalInvariant).");
            }

            void Fill<T>(HashSet<T> set, ref Reader numbers)
            {
                for (; count > 0; count--)
                {
                    set.Add((T)items[numbers.Count()]!);
                }
            }
        }
    }

    private static nint Anchor => typeof(KimiLibrary).TypeHandle.Value;

    // An object's fields or an array's elements, and their bytes.
    private static ref byte Content(object item, Kind kind, out nint size)
    {
        if (item is Array array)
        {
            size = (nint)array.Length * kind.Size;
            return ref MemoryMarshal.GetArrayDataReference(array);
        }

        size = kind.Size;
        return ref Fields.First(item);
    }

    // The resource of this file, mapped with it, named by the target. A row of the target table has an image, and the table compares a name
    // exactly, as the library's store does; Windows finds a resource's name in any letters.
    private static ReadOnlySpan<byte> Find(TargetTriple target)
    {
        const nint RawData = 10;
        var found = OperatingSystem.IsWindows() && TargetProfile.Find(target.Value) is not null ? FindResource(0, target.Value.ToUpperInvariant(), RawData) : 0;
        return found == 0 ? default : new((void*)LockResource(LoadResource(0, found)), (int)SizeofResource(0, found));
    }

    [LibraryImport("kernel32.dll", EntryPoint = "FindResourceW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindResource(nint module, string name, nint type);

    [LibraryImport("kernel32.dll")]
    private static partial nint LoadResource(nint module, nint resource);

    [LibraryImport("kernel32.dll")]
    private static partial nint LockResource(nint data);

    [LibraryImport("kernel32.dll")]
    private static partial uint SizeofResource(nint module, nint resource);

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private readonly ReadOnlySpan<byte> bytes = bytes;
        private int at;

        internal int Count() => (int)this.Next();

        internal long Next()
        {
            long value = this.bytes[this.at++];
            if (value >= 0x80)
            {
                value &= 0x7F;
                for (var shift = 7; ; shift += 7)
                {
                    long part = this.bytes[this.at++];
                    value |= (part & 0x7F) << shift;
                    if (part < 0x80)
                    {
                        break;
                    }
                }
            }

            return value;
        }
    }

    private sealed class Writer
    {
        internal List<byte> Bytes { get; } = [];

        internal void Add(params ReadOnlySpan<long> numbers)
        {
            foreach (var number in numbers)
            {
                var rest = (ulong)number;
                for (; rest >= 0x80; rest >>= 7)
                {
                    this.Bytes.Add((byte)(rest | 0x80));
                }

                this.Bytes.Add((byte)rest);
            }
        }
    }

    // Any object as its fields' first byte. A static member reads it: none of this class is ever made, so NativeAOT leaves an instance's out.
    private sealed class Fields
    {
        private byte first;

        internal static ref byte First(object item) => ref Unsafe.As<Fields>(item).first;
    }

    // A runtime type with its layout, read from its method table: the size of its fields or of one element, and which words of them are references.
    private sealed class Kind
    {
        private readonly bool[] references;
        private object? made;

        internal Kind(Type type)
        {
            if ((type.IsArray && !type.IsSZArray) || type.IsAssignableTo(typeof(Delegate)) || type.IsAssignableTo(typeof(MemberInfo)))
            {
                throw new NotSupportedException($"The library holds a {type}, which no image can hold (InternalInvariant).");
            }

            this.Type = type;
            this.Form = type switch
            {
                _ when type == typeof(string) => Form.Text,
                { IsArray: true } => Form.Array,
                { IsGenericType: true } when type.GetGenericTypeDefinition() is var open && (open == typeof(Dictionary<,>) || open == typeof(HashSet<>)) => Form.Map,
                _ => Form.Object,
            };

            // A method table begins with an element's size (16 bits), flags and the size of an object, its header and table of 16 bytes in it.
            // Before it stands its table of references, if the flag says so: a count and, downwards, its series. A count of 0 or more: each
            // series a start from the object's own and a length less the object's size. Below 0: one element's, the first start and, for
            // each run of references, their number and the bytes to the next.
            var table = (byte*)type.TypeHandle.Value;
            this.Size = type.IsArray ? *(ushort*)table : *(int*)(table + 4) - 16;
            this.references = new bool[this.Size / sizeof(long)];
            if ((*(uint*)table & 0x01000000) == 0)
            {
                return;
            }

            var count = *(long*)(table - 8);
            if (type.IsArray && count >= 0)
            {
                Array.Fill(this.references, true); // An element of references alone.
            }
            else if (count >= 0)
            {
                for (var i = 0; i < count; i++)
                {
                    var start = *(long*)(table - 16 - (16 * i)) - 8;
                    var length = *(long*)(table - 24 - (16 * i)) + this.Size + 16;
                    this.references.AsSpan((int)(start / sizeof(long)), (int)(length / sizeof(long))).Fill(true);
                }
            }
            else
            {
                var at = (int)*(long*)(table - 16) - 16;
                for (var i = 0; i < -count; i++)
                {
                    var run = (int*)(table - 24 - (8 * i));
                    this.references.AsSpan(at / sizeof(long), run[0]).Fill(true);
                    at += (run[0] * sizeof(long)) + run[1];
                }
            }
        }

        internal Type Type { get; }

        internal Form Form { get; }

        internal int Size { get; }

        // Whether a word is a reference, by its place in the fields or the element; steps the place.
        internal bool IsReference(ref int word)
        {
            if (this.references.Length == 0)
            {
                return false;
            }

            var reference = this.references[word];
            word = word + 1 == this.references.Length ? 0 : word + 1;
            return reference;
        }

        // An object of the kind without its content, a text whole. An object is the copy of the first, which is made faster than one from its type.
        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "The type is one of the library's objects, which the freeze constructs in the same file; no constructor is asked for here.")]
        internal object Make(ref Reader numbers)
        {
            switch (this.Form)
            {
                case Form.Array:
                    return Array.CreateInstanceFromArrayType(this.Type, numbers.Count());

                case Form.Text:
                    var text = new char[numbers.Count()];
                    for (var i = 0; i < text.Length; i++)
                    {
                        text[i] = (char)numbers.Next();
                    }

                    return new string(text);

                default:
                    return Copy(this.made ??= RuntimeHelpers.GetUninitializedObject(this.Type));
            }

            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "MemberwiseClone")]
            static extern object Copy(object item);
        }
    }
}
