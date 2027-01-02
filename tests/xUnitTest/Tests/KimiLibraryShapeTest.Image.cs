// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Reflection;
using System.Text.RegularExpressions;
using Kimi.Compiler;
using Kimi.Compiler.Target;
using Xunit;

namespace XunitTest;

// The library's image (LibraryImage), written and read in one process: what two processes differ in, the publish asks (scripts/build-kimi.ps1).
public partial class KimiLibraryShapeTest
{
    private static readonly Lazy<KimiLibrary> ReadLibrary = new(() => LibraryImage.Read(LibraryImage.Write(KimiLibrary.Of(TargetTriple.Parse(TargetProfile.Windows.Target)))));

    // A file without an image has none to read; a read library is frozen and, written again, gives the bytes that it was read from.
    [Theory]
    [MemberData(nameof(Targets))]
    public void AReadLibraryIsWrittenAsTheFrozenOne(string target)
    {
        Assert.Null(LibraryImage.Read(TargetTriple.Parse(target)));
        var image = LibraryImage.Write(KimiLibrary.Of(TargetTriple.Parse(target)));
        var library = LibraryImage.Read(image);
        Assert.True(library.Frozen);
        Assert.Empty(library.Layer.Part.EnumerateIndex); // Its keys hold a hash, and the freeze empties it (PLAN G1824).
        Assert.Empty(library.Layer.Part.EnumerateIndexPool);
        Assert.True(image.AsSpan().SequenceEqual(LibraryImage.Write(library)));
    }

    // A program finds and leaves a read library as the frozen one: the layer's dump, the records and the module.
    [Theory]
    [MemberData(nameof(LayerPrograms))]
    public void AProgramReadsAReadLibraryAsTheFrozenOne(string program)
    {
        var frozen = Bound(program);
        var read = Prepared(program);
        read.UseLibrary(ReadLibrary.Value);
        read.Bind();
        SameLayer(program, Dump(frozen), Dump(read), frozen.Library.Layer.TypeCount);
        Assert.Equal(Answer(frozen), Answer(read));

        // A subject's key has the hash of a library symbol, one object in each library (TyCtxt.SubjectKeys).
        static string[] Dump(Compilation c)
            => [.. LibraryLayer.Dump(c).Select(static x => x.StartsWith("Binding.types.SubjectKeys ", StringComparison.Ordinal) ? Regex.Replace(x, "Item1=-?[0-9]+", "Item1=") : x)];

        static string Answer(Compilation c)
        {
            var module = new StringWriter();
            var written = c.Check() && c.Generate(module);
            return $"{written}\n{string.Join('\n', c.Diagnostics.Finalize(rejected: !written).Diagnostics.Select(static x => $"{x.Code} {x.Source} {x.Span}"))}\n{module}";
        }
    }

    // What the library shares with a static of the compiler is one object in a process, compared by reference: the image names it
    // (LibraryImage.Shared), or nothing asks which object it is (a text, an empty array, the framework's own).
    [Theory]
    [MemberData(nameof(Targets))]
    public void TheImageNamesEveryObjectThatTheLibraryShares(string target)
    {
        var shared = new HashSet<object>(LibraryImage.Shared(), ReferenceEqualityComparer.Instance);
        var statics = new List<object?>();
        foreach (var type in typeof(KimiLibrary).Assembly.GetTypes().Where(static x => !x.ContainsGenericParameters))
        {
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                // The library's own store, and what one thread or one call keeps, is none.
                if (field is { IsInitOnly: true, FieldType: { IsPointer: false, IsByRefLike: false } } && field.FieldType != typeof(ConcurrentDictionary<TargetTriple, Lazy<KimiLibrary>>))
                {
                    statics.Add(field.GetValue(null));
                }
            }
        }

        var library = Reached([KimiLibrary.Of(TargetTriple.Parse(target))], static _ => false);
        var unnamed = Reached(statics, static x => x is not Array && x.GetType() is var type && type.Assembly != typeof(KimiLibrary).Assembly && type.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) != true && !type.IsValueType).Where(x => library.Contains(x) && !shared.Contains(x) && x is not Array { Length: 0 } && x.GetType().Namespace?.StartsWith("System", StringComparison.Ordinal) != true);
        Assert.Empty(unnamed.Select(static x => $"{x.GetType()} {x}"));
    }

    // Nothing in the library stands for something outside the process's own objects: no address, no handle, and no lock that is held.
    [Theory]
    [MemberData(nameof(Targets))]
    public void TheLibraryHoldsNothingOfItsProcess(string target)
    {
        var library = Reached([KimiLibrary.Of(TargetTriple.Parse(target))], static x => x is Delegate);
        Assert.Empty(library.Where(static x => x is WaitHandle or System.Runtime.ConstrainedExecution.CriticalFinalizerObject or Delegate).Select(static x => $"{x.GetType()} {(x as Delegate)?.Method.DeclaringType} {(x as Delegate)?.Method}"));
        Assert.DoesNotContain(
            library.Select(static x => x.GetType()).Distinct().SelectMany(static x => x.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)),
            static x => x.FieldType.IsPointer || x.FieldType.IsFunctionPointer || x.FieldType == typeof(nint) || x.FieldType == typeof(nuint));
        Assert.All(library.Where(static x => x.GetType() == typeof(Lock)), static x => Assert.Equal(0u, typeof(Lock).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(x)));
    }
}
