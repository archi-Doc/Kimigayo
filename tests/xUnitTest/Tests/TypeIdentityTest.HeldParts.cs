// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.3.6, 15.4.4, 15.6.5 (PLAN G2298): a premise says what a part of a holder is at the holder's Origin; the holder stands in a `let`, whose Type names the local's own region.
public partial class TypeIdentityTest
{
    // Known states what its part is; Case leaves it to the bodies that use it.
    private const string PartKinds = """
        contract Kind
            associate Part{origin s}
            func size {origin s} (part: Self.Part{s}, y: ref{s}/i32) -> i32
        struct Word
            Self is Kind
            associate Part{origin s} is ref{s}/i32
            public func size {origin s} (part: ref{s}/i32, y: ref{s}/i32) -> i32 => part@follow
        struct Case<P is Kind> {origin a}
            public let part: P.(Kind).Part{a}
            public init(part: P.(Kind).Part{a}) => self.part = part@move
        struct Known<P is Kind> {origin a}
            P.(Kind).Part{a} is ref{a}/i32
            public let part: P.(Kind).Part{a}
            public init(part: P.(Kind).Part{a}) => self.part = part@move
        func read(r: ref/i32) -> i32 => r@follow
        func ever(r: ref{static}/i32) -> i32 => r@follow

        """;

    // Takes the part out of the holder and reads it, gives it back or hands it to the part's own function; what is then asked of it at `static` is refused, for the holder's Origin is a.
    [Theory]
    [InlineData("Case", "read(d.part@move)", "i32", "")]
    [InlineData("Case", "d.part@move", "ref{a}/i32", "")]
    [InlineData("Case", "P.size(d.part@move, y)", "i32", "")]
    [InlineData("Known", "P.size(d.part@move, y)", "i32", "")]
    [InlineData("Case", "ever(d.part@move)", "i32", "UnprovenOriginRelation_Kd: return ever(d.part@move)")]
    [InlineData("Known", "ever(d.part@move)", "i32", "UnprovenOriginRelation_Kd: return ever(d.part@move)")]
    [InlineData("Case", "d.part@move", "ref{static}/i32", "UnprovenOriginRelation_Kd: return d.part@move")]
    public void APartTakenOutOfALetIsWhatThePremiseSays(string holder, string result, string type, string records)
    {
        var program = PartKinds +
            $"func open<P is Kind> {{origin a}} (c: {holder}<P>{{a}}, y: ref{{a}}/i32) -> {type}\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    let d = c@move\n    return {result}\n" +
            $"public func main()\n    let n = 7\n    let r = open<Word>({holder}<Word>.init(n@ref), n@ref)\n";
        CompilationTestHelper.AssertRecordsAtLines($"{holder}: {result}", program, records);
    }

    // SPEC 8.2.3 Equivalents, 15.6.1: Z{z} and Z{e} are both V{static, static}, whatever z is, so x0 gives the call's Origin z nothing and x1 gives `z == e`, which q has to meet. At `static` V{z, static} has
    // another form, X{static}; the fit of x1 is still judged between the two Types that applicability compared, by their Origins.
    [Theory]
    [InlineData("{e}", "V{e, static}", "{e}", "")]
    [InlineData("{e}", "V{e, static}", "", "UnprovenOriginRelation_Kd: h<T>(x0, x1, q)")]
    [InlineData("{static}", "V{static, static}", "{static}", "")]
    [InlineData("{static}", "X{static}", "{static}", "")]
    public void ACallJudgesTheTypesThatApplicabilityCompared(string first, string second, string third, string records)
    {
        const string Kinds = "contract Fam\n    associate X{origin a}\n    associate V{origin a, origin b}\n    associate Z{origin a}\n" +
            "contract Full: Fam\n    associate Fam.X{origin o} is Self.(Fam).V{o, o}\n    associate Fam.Z{_} is Self.(Fam).X{static}\n" +
            "func h<T is Full> {origin z} (x0: ref/T.(Fam).Z{z}, x1: ref/T.(Fam).V{z, static}, q: ref{z}/i32) -> ()\n    ()\n";
        var program = Kinds + $"func g<T is Full>{(first == "{e}" ? " {origin e} " : string.Empty)}(x0: ref/T.(Fam).Z{first}, x1: ref/T.(Fam).{second}, q: ref{third}/i32) -> ()\n    h<T>(x0, x1, q)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"{second} at {third}", program, records);
    }

    // SPEC 15.6.1: the slot is written through, so it makes the call's Origin z `static`; x1 is then judged as V{static, static}, which a V of another life is not.
    [Theory]
    [InlineData("e", "UnprovenOriginRelation_Kd: h<T>(x1, slot)")]
    [InlineData("static", "")]
    public void ASlotAtStaticJudgesTheOtherArgumentThere(string life, string records)
    {
        var program = "contract Fam\n    associate X{origin a}\n    associate V{origin a, origin b}\ncontract Full: Fam\n    associate Fam.X{origin o} is Self.(Fam).V{o, o}\n" +
            "func h<T is Full> {origin z} (x1: ref/T.(Fam).V{z, static}, slot: uniq/ref{z}/i32) -> ()\n    ()\n" +
            $"func g<T is Full>{(life == "e" ? " {origin e} " : string.Empty)}(x1: ref/T.(Fam).V{{{life}, static}}, slot: uniq/ref{{static}}/i32) -> ()\n    h<T>(x1, slot)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(life, program, records);
    }
}
