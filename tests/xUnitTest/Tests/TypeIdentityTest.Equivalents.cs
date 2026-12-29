// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, Equivalents (DECISIONS Q98): two applications of one associated Type that the grounds make identical for every Origin argument need
// an equivalent that covers both; without one the premises are an unproven requirement, recorded once where they first meet.
public partial class TypeIdentityTest
{
    private const string Picker = "contract Picker\n    associate Out{origin a, origin b}\n    func pick(self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32) -> Self.(Picker).Out{a, b}\n";
    private const string AnyOrder = Picker + "contract AnyOrder: Picker\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n";
    private const string Mirror = Picker + "contract Mirror<U>: Picker\n    U is Picker\n    associate Picker.Out{origin o, origin p} is U.(Picker).Out{p, o}\n";
    private const string PickerUse = "<T>(t: ref/T, x: ref{origin a}/i32, y: ref{origin b}/i32) -> T.(Picker).Out{a, b}\n";
    private const string Pickers = "contract Pickers\n    associate Low{origin a, origin b}\n    associate High{origin a, origin b}\n";
    private const string Triple = "contract Fam\n    associate X{origin a, origin b, origin c}\n    associate Y{origin a, origin b}\ncontract Law: Fam\n";
    private const string Double = "contract Fam\n    associate X{origin a, origin b}\n    associate Y{origin a, origin b}\n    associate Z{origin a, origin b}\n";
    private const string Joiner = "contract Joiner\n    associate Out{origin a, origin b}\n    func join(self: ref/Self, x: ref{origin a}/Array<i32>, y: ref{origin b}/Array<i32>) -> Self.(Joiner).Out{a, b}\n";
    private const string LongerFirst = "    if x.length < y.length\n        let r = j.join(y, x)\n        return r@move\n    return j.join(x, y)\n";

    [Theory]
    [InlineData(
        Joiner + "contract AnyOrder: Joiner\n    associate Joiner.Out{origin o, origin p} is Self.(Joiner).Out{p, o}\n" +
        "func longerFirst<J>(j: ref/J, x: ref{origin a}/Array<i32>, y: ref{a}/Array<i32>) -> J.(Joiner).Out{a, a}\n    J is Joiner\n" + LongerFirst,
        "4")]
    [InlineData(
        Joiner + "contract AnyOrder: Joiner\n    associate Turned{origin a, origin b}\n    associate Joiner.Out{origin o, origin p} is Self.(AnyOrder).Turned{o, p}\n" +
        "    associate Joiner.Out{origin o, origin p} is Self.(AnyOrder).Turned{p, o}\n" +
        "func longerFirst<J>(j: ref/J, x: ref{origin a}/Array<i32>, y: ref{origin b}/Array<i32>) -> J.(Joiner).Out{a, b}\n    J is AnyOrder\n" + LongerFirst,
        "4")] // An associated Type of its own between the two.
    [InlineData(
        Picker + "contract Two: Picker\n    associate Pair{origin a, origin b}\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n" +
        "    associate Picker.Out{origin o, origin p} is Self.(Two).Pair{o, p}\n",
        "4")]
    [InlineData(
        Picker + "contract Held: Picker\n    associate Other{origin a, origin b}\n    associate Picker.Out{origin o, origin p} is Option<Self.(Held).Other{o, p}>\n" +
        "    associate Picker.Out{origin o, origin p} is Option<Self.(Held).Other{p, o}>\n",
        "4")]
    [InlineData(Triple + "    associate Fam.X{origin o, origin p, origin q} is Self.(Fam).X{p, q, o}\n", "4")]
    [InlineData(Triple + "    associate Fam.X{origin o, origin p, origin q} is Self.(Fam).X{p, o, q}\n", "4")]
    [InlineData(Triple + "    associate Fam.X{origin o, origin p, _} is Self.(Fam).Y{o, p}\n    associate Fam.X{origin o, origin p, _} is Self.(Fam).Y{p, o}\n", "4")]
    [InlineData(AnyOrder + "contract Child: AnyOrder\n    func more(self: ref/Self) -> i32\nfunc f<T>(x: ref/T) -> i32\n    T is Child\n    return 0\n", "4")]
    [InlineData(AnyOrder + "contract Again: AnyOrder\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n", "4 6")]
    [InlineData(
        Pickers + "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\n" +
        "contract Alike: Pickers\n    associate Pickers.High{origin o, origin p} is Self.(Pickers).Low{o, p}\nfunc count<T>(x: ref/T) -> i32\n    T is Turned\n    T is Alike\n    return 0\n",
        "8")]
    [InlineData(
        Pickers + "contract Straight: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{o, p}\n" +
        "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\nfunc f<T>(x: ref/T) -> i32\n    T is Straight\n    T is Turned\n    return 0\n",
        "8")]
    [InlineData(
        Pickers + "contract Straight: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{o, p}\n" +
        "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\nstruct Held<T>\n    T is Straight\n    T is Turned\n    let x: T\n",
        "8")]
    [InlineData(Mirror + "func pickIn" + PickerUse + "    T is Mirror<T>\n    return t.pick(x, y)\n", "7")]
    [InlineData(Mirror + "func f<T, U>(x: ref/T, y: ref/U) -> i32\n    T is Mirror<U>\n    T is U\n    return 0\n", "7")]
    [InlineData(
        "contract Fam<K>\n    associate X{origin a, origin b}\ncontract Swap<K, L>: Fam<K>, Fam<L>\n    associate Fam<K>.X{origin o, origin p} is Self.(Fam<L>).X{p, o}\n" +
        "func f<T, K, L>(x: ref/T) -> i32\n    T is Swap<K, L>\n    K is L\n    return 0\n",
        "5")]
    [InlineData(
        Mirror + "contract Straight<U>: Picker\n    U is Picker\n    associate Picker.Out{origin o, origin p} is U.(Picker).Out{o, p}\ncontract Flag\nstruct Box<T, U>\n    U is Picker\n" +
        "    T is Mirror<U>\n    let x: T\n    Self is Flag when T is Straight<U>\n        public func f(self: ref/Self) -> i32 => 0\n",
        "15")]
    [InlineData(
        "contract Picker\n    associate Out{origin a, origin b}\ncontract EitherOrder: Picker\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n" +
        "contract Together: Picker\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Together).Both{o and p}\n" +
        "func walk<C, J>(x: ref{origin a}/C, y: ref{origin b}/C) -> (J, J)\n    C is Iterable\n    C.(Iterable).IteratorType{a} is J\n    C.(Iterable).IteratorType{b} is J\n    return (x.iterate(), y.iterate())\n",
        "3")] // SPEC's block.
    public void AnAssociatedTypeIsNeverItselfAtOriginsThatAreNotEqual(string source, string lines)
        => Assert.Equal(string.Join(' ', lines.Split(' ').Select(static x => "UnprovenConstraint_Kd@" + x)), PremiseRecords(source));

    [Theory]
    [InlineData(Joiner + "func longerFirst<J>(j: ref/J, x: ref{origin a}/Array<i32>, y: ref{a}/Array<i32>) -> J.(Joiner).Out{a, a}\n    J is Joiner\n" + LongerFirst)]
    [InlineData(Joiner + "func longerFirst<J>(j: ref/J, x: ref{origin a}/Array<i32>, y: ref{origin b}/Array<i32>) -> J.(Joiner).Out{a, b}\n    J is Joiner\n" +
        "    J.(Joiner).Out{a, b} is J.(Joiner).Out{b, a}\n" + LongerFirst)]
    [InlineData("contract Chooser\n    associate Out{origin k}\n    func pick(self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32) -> Self.(Chooser).Out{a and b}\n" +
        "struct Smaller\n    Self is Chooser\n    associate Chooser.Out{origin k} is ref{k}/i32\n    public func pick(self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{a and b}/i32\n" +
        "        if x@follow < y@follow\n            return x\n        return y\n" +
        "func pickIn<P>(p: ref/P, x: ref{origin a}/i32, y: ref{origin b}/i32, turned: bool) -> P.(Chooser).Out{a and b}\n    P is Chooser\n    if turned\n        return p.pick(y, x)\n    return p.pick(x, y)\n")]

    // An equivalent covers both applications.
    [InlineData(Picker + "contract Two: Picker\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n    associate Picker.Out{origin o, origin p} is Self.(Two).Both{o and p}\n")]
    [InlineData(Picker + "contract Together: Picker\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Together).Both{o and p}\nfunc f<T>(x: ref/T) -> i32\n    T is Together\n    return 0\n")]
    [InlineData(Picker + "contract Named: Picker\n    associate Turned{origin a, origin b}\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Named).Turned{o, p}\n" +
        "    associate Picker.Out{origin o, origin p} is Self.(Named).Turned{p, o}\n    associate Picker.Out{origin o, origin p} is Self.(Named).Both{o and p}\n")]
    [InlineData(Picker + "contract Fixed: Picker\n    associate Picker.Out{_, _} is Self.(Picker).Out{static, static}\n")]
    [InlineData(Picker + "contract Firsts: Picker\n    associate Picker.Out{origin o, _} is Self.(Picker).Out{o, o}\n")]
    [InlineData(Picker + "contract Lends: Picker\n    associate Picker.Out{origin o, origin p} is ref{o and p}/i32\n")]
    [InlineData(Picker + "contract Together: Picker\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{o and p, o and p}\n" +
        "func swap<T>(x: ref{origin a}/i32, y: ref{origin b}/i32, r: T.(Picker).Out{b, a}) -> T.(Picker).Out{a, b}\n    T is Together\n    return r@move\n")]
    [InlineData("contract Lender\n    associate Item\n    associate LentItem{origin a}\n    associate Pair{origin a, origin b}\n" +
        "contract Plain: Lender\n    associate Lender.LentItem{_} is Self.(Lender).Item\n    associate Lender.Pair{_, _} is Self.(Lender).Item\n")]
    [InlineData(Picker + "contract Sided: Picker\n    associate Side{origin k}\n    associate Picker.Out{origin o, _} is Self.(Sided).Side{o}\n    associate Picker.Out{_, origin p} is Self.(Sided).Side{p}\n")] // Side{static}
    [InlineData(Triple + "    associate Fam.X{origin o, origin p, _} is Self.(Fam).Y{o, p}\n")]

    // Premises about given Origins hold for these alone.
    [InlineData("contract Src\n    associate Item{origin o}\n    func item(self: ref{origin o}/Self) -> Self.(Src).Item{o}\nfunc same<I, T>(first: ref{origin a}/I, second: ref{origin b}/I) -> bool\n    I is Src\n" +
        "    I.(Src).Item{a} is T\n    I.(Src).Item{b} is T\n    T is Equatable\n    let x: T = first.item()\n    let y: T = second.item()\n    return x == y\n")]
    [InlineData("func both<C, J>(x: ref{origin a}/C, y: ref{origin b}/C) -> J\n    C is Iterable\n    C.(Iterable).IteratorType{a} is J\n    C.(Iterable).IteratorType{b} is J\n    var it: J = x.iterate()\n    it = y.iterate()\n    return it@move\n")]
    [InlineData(Picker + "func f<T, J>(x: ref{origin a}/i32, y: ref{origin b}/i32, r: T.(Picker).Out{b, a}) -> J\n    T is Picker\n    T.(Picker).Out{a, b} is J\n    T.(Picker).Out{b, a} is J\n    return r@move\n")]
    [InlineData(Picker + "func f<T>(x: ref{origin a}/i32, y: ref{origin b}/i32, r: T.(Picker).Out{b, a}) -> T.(Picker).Out{a, b}\n    T is Picker\n    T.(Picker).Out{b, a} is T.(Picker).Out{a, b}\n    return r@move\n")]
    [InlineData(Picker + "func f<T>(r: T.(Picker).Out{static, static}) -> i32\n    T is Picker\n    T.(Picker).Out{static, static} is i32\n    return r\n")]
    [InlineData(Picker + "struct Pair<T, J> {origin a, origin b}\n    T is Picker\n    T.(Picker).Out{a, b} is J\n    T.(Picker).Out{b, a} is J\n    let one: J\n    let two: T.(Picker).Out{a, b}\n")]

    // Two associated Types, not one.
    [InlineData("contract Fam<K>\n    associate X{origin a, origin b}\ncontract Swap<K, L>: Fam<K>, Fam<L>\n    associate Fam<K>.X{origin o, origin p} is Self.(Fam<L>).X{p, o}\nfunc f<T, K, L>(x: ref/T) -> i32\n    T is Swap<K, L>\n    return 0\n")]
    [InlineData(Picker + "contract Named: Picker\n    associate Shown{origin a, origin b}\n    associate Picker.Out{origin o, origin p} is Self.(Named).Shown{o, p}\nfunc f" + PickerUse + "    T is Named\n    return t.pick(x, y)\n")]
    [InlineData(Mirror)]
    public void AnEquivalentCoversBothApplicationsOrTheOriginsAreGiven(string source) => Assert.Equal(string.Empty, PremiseRecords(source));

    // SPEC 8.2.3 ("never again at uses"), 23.1.2: what only the refused premises would cause has no record; a failure of its own keeps one.
    [Theory]
    [InlineData(AnyOrder + "func turn<T>(x: ref{origin a}/i32, y: ref{origin b}/i32, r: T.(Picker).Out{b, a}) -> T.(Picker).Out{a, b}\n    T is AnyOrder\n    return r@move\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func turned" + PickerUse + "    T is AnyOrder\n    return t.pick(y, x)\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func turned" + PickerUse + "    T is AnyOrder\n    let r = t.pick(y, x)\n    return r@move\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func plain" + PickerUse + "    T is AnyOrder\n    return t.pick(x, y)\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func own<T>(t: ref/T, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i64\n    T is AnyOrder\n    let r = t.pick(y, x)\n    return \"text\"\n", "TypeMismatch_Kd@9 UnprovenConstraint_Kd@4")]
    [InlineData(Mirror + "func own<T>(t: ref/T, x: ref{origin a}/i32, y: ref{origin b}/i32) -> T.(Picker).Out{b, a}\n    T is Mirror<T>\n    return t.pick(x, y)\n", "UnprovenConstraint_Kd@7")]
    [InlineData(
        Pickers + "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\ncontract Alike: Pickers\n    associate Pickers.High{origin o, origin p} is Self.(Pickers).Low{o, p}\n" +
        "struct Meets\n    Self is Turned\n    Self is Alike\n    associate Pickers.Low{origin a, origin b} is ref{a and b}/i32\n    associate Pickers.High{origin a, origin b} is ref{a and b}/i32\n" +
        "func turnBack<T>(x: ref{origin a}/i32, y: ref{origin b}/i32, r: T.(Pickers).Low{b, a}) -> T.(Pickers).Low{a, b}\n    T is Turned\n    T is Alike\n    return r@move\n" +
        "func use(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{a and b}/i32 => turnBack<Meets>(x, y, x)\n",
        "UnprovenConstraint_Kd@13")]
    [InlineData(
        Picker + "contract Two: Picker\n    associate Picker.Out{_, _} is i32\n    associate Picker.Out{_, _} is i64\n" +
        "func use<T>(t: ref/T, x: ref{origin a}/i32, y: ref{origin b}/i32) -> T.(Picker).Out{b, a}\n    T is Two\n    return t.pick(x, y)\n",
        "InvalidConstraint_Kd@4")]
    [InlineData(
        Double + "contract Law: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).X{p, o}\nfunc h<T>(x: ref/T.(Fam).X{z, y}, q: ref{origin z}/i32, r: ref{origin y}/i32) -> ()\n    T is Law\n    ()\n" +
        "func g<T>(p: ref{origin e}/i32, u: ref{origin f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    T is Law\n    h<T>(x, u, p)\n    ()\n",
        "UnprovenConstraint_Kd@5")]
    [InlineData(
        Double + "contract Law: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).X{p, o}\nfunc h<T>(x: ref/T.(Fam).X{origin z, origin y}) -> ()\n    z outlives y\n    T is Law\n    ()\n" +
        "func g<T>(p: ref{origin e}/i32, u: ref{origin f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    f outlives e\n    T is Law\n    h<T>(x)\n    ()\n",
        "UnprovenConstraint_Kd@5")]
    [InlineData(
        Double + "contract Law: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).X{p, o}\nfunc k<T>(x: ref/T.(Fam).X{z, y}, q: ref{origin z}/i32, r: ref{origin y}/i32) -> i32\n    T is Law\n    return 1\n" +
        "func k<T>(x: ref/T.(Fam).Z{z, y}, q: ref{origin z}/i32, r: ref{origin y}/i32) -> i32\n    T is Law\n    return 2\n" +
        "func g<T>(p: ref{origin e}/i32, u: ref{origin f}/i32, x: ref/T.(Fam).X{f, e}) -> i32\n    T is Law\n    return k<T>(x, u, p)\n",
        "UnprovenConstraint_Kd@5")]
    [InlineData(
        Double + "contract One: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).Z{p, o}\ncontract Two: Fam\n    associate Fam.Z{origin o, origin p} is Self.(Fam).X{o, p}\n" +
        "func h<T>(x: ref/T.(Fam).X{z, y}, q: ref{origin z}/i32, r: ref{origin y}/i32) -> ()\n    T is One\n    T is Two\n    ()\n" +
        "func g<T>(p: ref{origin e}/i32, u: ref{origin f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    T is One\n    T is Two\n    h<T>(x, u, p)\n    ()\n",
        "UnprovenConstraint_Kd@13 UnprovenConstraint_Kd@9")]
    [InlineData(
        Double + "contract One: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).Z{p, o}\ncontract Two: Fam\n    associate Fam.Z{origin o, origin p} is Self.(Fam).Y{o, p}\n" +
        "contract Three: Fam\n    associate Fam.Y{origin o, origin p} is Self.(Fam).X{o, p}\nfunc h<T>(x: ref/T.(Fam).X{z, y}, q: ref{origin z}/i32, r: ref{origin y}/i32) -> ()\n    T is One\n    T is Two\n    T is Three\n    ()\n" +
        "func g<T>(p: ref{origin e}/i32, u: ref{origin f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    T is One\n    T is Two\n    T is Three\n    h<T>(x, u, p)\n    ()\n",
        "UnprovenConstraint_Kd@11 UnprovenConstraint_Kd@16")]
    public void AUseOfRefusedPremisesHasNoRecordOfTheirCause(string source, string records) => Assert.Equal(records, PremiseRecords(source));
}
