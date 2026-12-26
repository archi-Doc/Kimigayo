// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.5.4, F.6.2: a family's Origin parameters in braces, `origin a` in its declaration and `origin s` or `_` in its specification.
public partial class AssociatedOriginBindingTest
{
    private const string Families = "contract L\n    associate View(a)\ncontract Source\n    associate Item\nstruct Cursor{at}\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\n";

    private const string BraceFamily = "contract L\n    associate X{origin a}\n    func get(self: ref/Self during q) -> Self.X(q)\n";

    // The parameters are those of the old spelling, and `_` is a parameter that nothing names.
    [Theory]
    [InlineData("associate X{origin a}", "associate L.X{_} is i32", "")]
    [InlineData("associate X{origin a} is Copy", "associate X{_} is i32", "")]
    [InlineData("associate X{origin a, origin b}", "associate (L).X{_, _} is i32", "")]
    [InlineData("associate X{origin a} for ref{a}/Self", "associate L.X{_} is i32", "")]
    [InlineData("associate X{origin a}", "associate L.X(s) is ref{s}/i32", "")]
    [InlineData("associate X(a)", "associate L.X{_} is i32", "")]
    [InlineData("associate X{origin a, origin a}", "associate L.X{_, _} is i32", "DuplicateBinding_Kd")]
    [InlineData("associate X{origin a}", "associate L.X{_, _} is i32", "InvalidAssociatedType_Kd InvalidAssociatedType_Kd")] // As `(s, t)`: the item and its conformance.
    [InlineData("associate X", "associate L.X{_} is i32", "AssociatedTypeInferenceFailed_Kd InvalidAssociatedType_Kd")] // As `(s)`.
    [InlineData("associate X{origin a}", "associate L.X{_} is ref/i32 during a", "MissingOriginBinding_Kd")]
    public void AFamilyDeclaresItsParametersInBraces(string declaration, string specification, string codes)
        => Assert.Equal(codes, Codes($"contract L\n    {declaration}\nstruct S\n    Self is L\n    {specification}\n"));

    // SPEC 8.5.4 refuses a named parameter that its Type does not use, which nothing judges yet: used or not, it is the one record at the item,
    // on which the conformance, its implementations and every use rest.
    [Theory]
    [InlineData("struct S\n    Self is L\n    associate L.X{origin s} is ref{s}/i32\n    public func get(self: ref/Self during q) -> ref{q}/i32 => $abort(\"\")\nfunc g(x: ref/i32) -> Option<S.(L).X(x)> => .None\n", "Unsupported_Kd")]
    [InlineData("struct S\n    Self is L\n    associate X{origin s} is i32\n    public func get(self: ref/Self during q) -> i32 => 1\n", "Unsupported_Kd")]
    [InlineData("struct S<T>\n    Self is L when T is Copy\n        associate L.X{origin s} is ref{s}/i32\n    public func get(self: ref/Self during q) -> ref{q}/i32 => $abort(\"\")\n", "Unsupported_Kd")]
    [InlineData("contract Q: L\n    associate L.X{origin s} is ref{s}/i32\n", "Unsupported_Kd")]
    [InlineData("struct S\n    Self is L\n    associate L.X{origin s} is ref{s}/Nosuch\n    public func get(self: ref/Self during q) -> i32 => 1\n", "UnresolvedBinding_Kd Unsupported_Kd")]
    public void ANamedSpecificationParameterIsUnsupportedOnce(string source, string codes)
        => Assert.Equal(codes, Codes(BraceFamily + source));

    // SPEC 23.1.2: a refused entry keeps the family's count and, where it writes a Name, its meaning; the item rests on the one record and
    // still names its associated Type, so nothing that reads it adds one. What no entry writes stays missing.
    [Theory]
    [InlineData("contract K\n    associate Y{step} is ref{step}/i32\n", "")]
    [InlineData("contract K\n    associate Y{a, b} is ref{b}/i32\n    func get(self: ref/Self during q) -> Self.Y(q, q)\n", "")]
    [InlineData("contract K\n    associate Y{origin a b} is ref{a}/i32\n    func get(self: ref/Self during q) -> Self.Y(q)\n", "")]
    [InlineData("contract K\n    associate Y{static} is ref/i32 during s\n", " MissingOriginBinding_Kd")]
    [InlineData("contract K\n    associate Y{step} is ref{step}/Nosuch\n", " UnresolvedBinding_Kd")]
    [InlineData("struct S\n    Self is L\n    associate L.X{step} is ref{step}/i32\n    public func get(self: ref/Self during q) -> ref{q}/i32 => $abort(\"\")\n", "")]
    [InlineData("struct S\n    Self is L\n    associate L.X{own} is i32\n    public func get(self: ref/Self during q) -> i32 => 1\n", "")]
    [InlineData("struct S\n    Self is L\n    associate L.X{} is i32\n    public func get(self: ref/Self during q) -> i32 => 1\n", "")]
    [InlineData("struct S\n    Self is L\n    associate L.X{origin s t} is i32\n    public func get(self: ref/Self during q) -> i32 => 1\n", "")]
    public void ARefusedParameterIsOneRecord(string source, string beside)
        => Assert.Equal("ExpectedSyntax_Kd" + beside, Codes(BraceFamily + source));

    // SPEC F.6.2, 8.5.4: Origin arguments of a Constraint's subject are read by their own unit (OB-N9): one record at the subject, for a family
    // that takes them and for an associated Type that takes none.
    [Theory]
    [InlineData("func f<T>(t: ref/T, r: ref/i32)\n    T is L\n    T.(L).X{r} is Copy\n    return\n")]
    [InlineData("func f<T>(t: ref/T, r: ref/i32)\n    T is L\n    T.X{r} is Copy\n    return\n")]
    [InlineData("func f<T>(t: ref/T, r: ref/i32)\n    T is L\n    T.X{nosuch} is Copy\n    return\n")]
    [InlineData("contract Source\n    associate Item\nfunc f<T>(t: ref/T, r: ref/i32)\n    T is Source\n    T.(Source).Item{r} is Copy\n    return\n")]
    [InlineData("struct S<T> {s}\n    T is L\n    T.(L).X{s} is Copy\n    public let v: ref{s}/i32\n")]
    [InlineData("struct S<T> {s}\n    T is L\n    Self is Copy when T.(L).X{s} is Copy\n    public let v: ref{s}/i32\n")]
    public void ASubjectWithOriginArgumentsIsUnsupportedOnce(string source)
        => Assert.Equal("Unsupported_Kd", Codes(BraceFamily + source));

    // SPEC F.5, 23.1.2: a group's braces belong to no name: the parser's one record, on which a family's name in the group rests.
    [Theory]
    [InlineData("(T.(Source).Item){a}")]
    [InlineData("(T.(L).View){a}")]
    [InlineData("(T.(L).View){a, b}")]
    public void AGroupsBracesAreOneRecord(string type)
        => Assert.Equal("OriginBracesTarget_Kd", Codes(Families + $"func f<T>(x: ref{{origin a}}/i32, y: ref{{origin b}}/i32, v: {type}) -> i32\n    T is L\n    T is Source\n    return 0\n"));

    private static string Codes(string source)
        => string.Join(' ', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n").Select(static x => x.Split(' ')[0]).Order(StringComparer.Ordinal));

    // The records in source order, by their code and source text.
    private static string Unplaced(string source)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n").Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2]}"));
}
