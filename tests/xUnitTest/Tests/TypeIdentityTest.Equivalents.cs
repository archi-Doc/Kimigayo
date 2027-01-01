// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, Equivalents (DECISIONS Q98): two applications of one associated Type that the grounds make identical for every Origin argument need
// an equivalent that covers both; without one the premises are an unproven requirement, recorded once where they first meet.
public partial class TypeIdentityTest
{
    private const string Picker = "contract Picker\n    associate Out{origin a, origin b}\n    func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> Self.(Picker).Out{x, y}\n";
    private const string AnyOrder = Picker + "contract AnyOrder: Picker\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n";
    private const string Mirror = Picker + "contract Mirror<U is Picker>: Picker\n    associate Picker.Out{origin o, origin p} is U.(Picker).Out{p, o}\n";
    private const string PickerUse = "(t: ref/T, x: ref/i32, y: ref/i32) -> T.(Picker).Out{x, y}\n";
    private const string Pickers = "contract Pickers\n    associate Low{origin a, origin b}\n    associate High{origin a, origin b}\n";
    private const string Triple = "contract Fam\n    associate X{origin a, origin b, origin c}\n    associate Y{origin a, origin b}\ncontract Law: Fam\n";
    private const string Double = "contract Fam\n    associate X{origin a, origin b}\n    associate Y{origin a, origin b}\n    associate Z{origin a, origin b}\n";
    private const string Joiner = "contract Joiner\n    associate Out{origin a, origin b}\n    func join(self: ref/Self, x: ref/Array<i32>, y: ref/Array<i32>) -> Self.(Joiner).Out{x, y}\n";
    private const string LongerFirst = "    if x.length < y.length\n        let r = j.join(y, x)\n        return r@move\n    return j.join(x, y)\n";

    // Pickers that hand on: turned once more in a struct (Swap), for one number twice (Once), a slot's own (Slot). What Either gives is one of the two, whatever their order.
    private const string Handed = Mirror + "contract Asks<U is Picker>: Picker\n    associate Picker.Out{origin o, origin p} is U.(Picker).Out{o, p}\n" +
        "contract Either: Picker\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{o and p, o and p}\ncontract Once<U is Picker>: Picker\n    associate Picker.Out{origin o, _} is U.(Picker).Out{o, o}\n" +
        "struct Swap<T>\n    public var value: T\n    public init(value: T) => self.value = value@move\n    Self is Picker when T is Picker\n        associate Picker.Out{origin o, origin p} is T.(Picker).Out{p, o}\n" +
        "        public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> T.(Picker).Out{y, x} => self.value.pick(y, x)\n" +
        "struct Slot<T>\n    Self is Picker\n    associate Picker.Out{_, _} is T\n    let make: () -> T\n    public init(make: () -> T) => self.make = make@move\n" +
        "    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> T => self.make()\n" +
        "contract Nest<U is Picker>: Picker\n    associate Picker.Out{origin o, origin p} is Slot<U.(Picker).Out{o, p}>.(Picker).Out{o, p}\n";

    // Pickers that another Type gives for each number: a law whose subject names the law's own Origin.
    private const string Parts = Handed + "contract Holder\n    associate Part{origin q} is Picker\n    func part(self: ref/Self, x: ref/i32) -> Self.(Holder).Part{x}\n" +
        "contract Straight<U is Holder>: Picker\n    associate Picker.Out{origin o, origin p} is U.(Holder).Part{o}.(Picker).Out{o, p}\n" +
        "contract Turned<U is Holder>: Picker\n    associate Picker.Out{origin o, origin p} is U.(Holder).Part{o}.(Picker).Out{p, o}\n" +
        "contract Mirrored<X is Picker>: Holder\n    associate Holder.Part{_} is Mirror<X>\n" +
        "contract Boxed<X is Picker>: Holder\n    associate Holder.Part{_} is X\ncontract Rack\n    associate Row{origin r}\ncontract Const<L>: Picker\n    associate Picker.Out{_, _} is L\ncontract Lines<X is Rack>: Holder\n    associate Holder.Part{origin q} is Const<X.(Rack).Row{q}>\n";

    [Theory]
    [InlineData(
        Joiner + "contract AnyOrder: Joiner\n    associate Joiner.Out{origin o, origin p} is Self.(Joiner).Out{p, o}\n" +
        "func longerFirst<J is Joiner> {origin a} (j: ref/J, x: ref{a}/Array<i32>, y: ref{a}/Array<i32>) -> J.(Joiner).Out{a, a}\n" + LongerFirst,
        "4")]
    [InlineData(
        Joiner + "contract AnyOrder: Joiner\n    associate Turned{origin a, origin b}\n    associate Joiner.Out{origin o, origin p} is Self.(AnyOrder).Turned{o, p}\n" +
        "    associate Joiner.Out{origin o, origin p} is Self.(AnyOrder).Turned{p, o}\n" +
        "func longerFirst<J is AnyOrder>(j: ref/J, x: ref/Array<i32>, y: ref/Array<i32>) -> J.(Joiner).Out{x, y}\n" + LongerFirst,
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
    [InlineData(AnyOrder + "contract Child: AnyOrder\n    func more(self: ref/Self) -> i32\nfunc f<T is Child>(x: ref/T) -> i32\n    return 0\n", "4")]
    [InlineData(AnyOrder + "contract Again: AnyOrder\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n", "4 6")]
    [InlineData(
        Pickers + "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\n" +
        "contract Alike: Pickers\n    associate Pickers.High{origin o, origin p} is Self.(Pickers).Low{o, p}\nfunc count<T is Turned and Alike>(x: ref/T) -> i32\n    return 0\n",
        "8")]
    [InlineData(
        Pickers + "contract Straight: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{o, p}\n" +
        "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\nfunc f<T is Straight and Turned>(x: ref/T) -> i32\n    return 0\n",
        "8")]
    [InlineData(
        Pickers + "contract Straight: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{o, p}\n" +
        "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\nstruct Held<T is Straight and Turned>\n    let x: T\n",
        "8")]
    [InlineData(Mirror + "func pickIn<T is Mirror<T>>" + PickerUse + "    return t.pick(x, y)\n", "6")]
    [InlineData(Mirror + "func f<T is Mirror<U> and U, U>(x: ref/T, y: ref/U) -> i32\n    return 0\n", "6")]
    [InlineData(
        "contract Fam<K>\n    associate X{origin a, origin b}\ncontract Swap<K, L>: Fam<K>, Fam<L>\n    associate Fam<K>.X{origin o, origin p} is Self.(Fam<L>).X{p, o}\n" +
        "func f<T is Swap<K, L>, K is L, L>(x: ref/T) -> i32\n    return 0\n",
        "5")]
    [InlineData(
        Mirror + "contract Straight<U is Picker>: Picker\n    associate Picker.Out{origin o, origin p} is U.(Picker).Out{o, p}\ncontract Flag\nstruct Box<T is Mirror<U>, U is Picker>\n" +
        "    let x: T\n    Self is Flag when T is Straight<U>\n        public func f(self: ref/Self) -> i32 => 0\n",
        "11")]
    [InlineData(
        "contract Picker\n    associate Out{origin a, origin b}\ncontract EitherOrder: Picker\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n" +
        "contract Together: Picker\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Together).Both{o and p}\n" +
        "func walk<C is Iterable, J>(x: ref/C, y: ref/C) -> (J, J)\n    C.(Iterable).IteratorType{x} is J\n    C.(Iterable).IteratorType{y} is J\n    return (x.iterate(), y.iterate())\n",
        "3")] // SPEC's block.
    public void AnAssociatedTypeIsNeverItselfAtOriginsThatAreNotEqual(string source, string lines)
        => Assert.Equal(string.Join(' ', lines.Split(' ').Select(static x => "UnprovenConstraint_Kd@" + x)), PremiseRecords(source));

    [Theory]
    [InlineData(Joiner + "func longerFirst<J is Joiner> {origin a} (j: ref/J, x: ref{a}/Array<i32>, y: ref{a}/Array<i32>) -> J.(Joiner).Out{a, a}\n" + LongerFirst)]
    [InlineData(Joiner + "func longerFirst<J is Joiner>(j: ref/J, x: ref/Array<i32>, y: ref/Array<i32>) -> J.(Joiner).Out{x, y}\n" +
        "    J.(Joiner).Out{x, y} is J.(Joiner).Out{y, x}\n" + LongerFirst)]
    [InlineData("contract Chooser\n    associate Out{origin k}\n    func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> Self.(Chooser).Out{x and y}\n" +
        "struct Smaller\n    Self is Chooser\n    associate Chooser.Out{origin k} is ref{k}/i32\n    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> ref{x and y}/i32\n" +
        "        if x@follow < y@follow\n            return x\n        return y\n" +
        "func pickIn<P is Chooser>(p: ref/P, x: ref/i32, y: ref/i32, turned: bool) -> P.(Chooser).Out{x and y}\n    if turned\n        return p.pick(y, x)\n    return p.pick(x, y)\n")]

    // An equivalent covers both applications.
    [InlineData(Picker + "contract Two: Picker\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{p, o}\n    associate Picker.Out{origin o, origin p} is Self.(Two).Both{o and p}\n")]
    [InlineData(Picker + "contract Together: Picker\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Together).Both{o and p}\nfunc f<T is Together>(x: ref/T) -> i32\n    return 0\n")]
    [InlineData(Picker + "contract Named: Picker\n    associate Turned{origin a, origin b}\n    associate Both{origin k}\n    associate Picker.Out{origin o, origin p} is Self.(Named).Turned{o, p}\n" +
        "    associate Picker.Out{origin o, origin p} is Self.(Named).Turned{p, o}\n    associate Picker.Out{origin o, origin p} is Self.(Named).Both{o and p}\n")]
    [InlineData(Picker + "contract Fixed: Picker\n    associate Picker.Out{_, _} is Self.(Picker).Out{static, static}\n")]
    [InlineData(Picker + "contract Firsts: Picker\n    associate Picker.Out{origin o, _} is Self.(Picker).Out{o, o}\n")]
    [InlineData(Picker + "contract Lends: Picker\n    associate Picker.Out{origin o, origin p} is ref{o and p}/i32\n")]
    [InlineData(Picker + "contract Together: Picker\n    associate Picker.Out{origin o, origin p} is Self.(Picker).Out{o and p, o and p}\n" +
        "func swap<T is Together> {origin a, origin b} (x: ref{a}/i32, y: ref{b}/i32, r: T.(Picker).Out{b, a}) -> T.(Picker).Out{a, b}\n    return r@move\n")]
    [InlineData("contract Lender\n    associate Item\n    associate LentItem{origin a}\n    associate Pair{origin a, origin b}\n" +
        "contract Plain: Lender\n    associate Lender.LentItem{_} is Self.(Lender).Item\n    associate Lender.Pair{_, _} is Self.(Lender).Item\n")]
    [InlineData(Picker + "contract Sided: Picker\n    associate Side{origin k}\n    associate Picker.Out{origin o, _} is Self.(Sided).Side{o}\n    associate Picker.Out{_, origin p} is Self.(Sided).Side{p}\n")] // Side{static}
    [InlineData(Triple + "    associate Fam.X{origin o, origin p, _} is Self.(Fam).Y{o, p}\n")]

    // Premises about given Origins hold for these alone.
    [InlineData("contract Src\n    associate Item{origin o}\n    func item(self: ref/Self) -> Self.(Src).Item{self}\nfunc same<I is Src, T is Equatable>(first: ref/I, second: ref/I) -> bool\n" +
        "    I.(Src).Item{first} is T\n    I.(Src).Item{second} is T\n    let x: T = first.item()\n    let y: T = second.item()\n    return x == y\n")]
    [InlineData("func both<C is Iterable, J>(x: ref/C, y: ref/C) -> J\n    C.(Iterable).IteratorType{x} is J\n    C.(Iterable).IteratorType{y} is J\n    var it: J = x.iterate()\n    it = y.iterate()\n    return it@move\n")]
    [InlineData(Picker + "func f<T is Picker, J> {origin a, origin b} (x: ref{a}/i32, y: ref{b}/i32, r: T.(Picker).Out{b, a}) -> J\n    T.(Picker).Out{a, b} is J\n    T.(Picker).Out{b, a} is J\n    return r@move\n")]
    [InlineData(Picker + "func f<T is Picker> {origin a, origin b} (x: ref{a}/i32, y: ref{b}/i32, r: T.(Picker).Out{b, a}) -> T.(Picker).Out{a, b}\n    T.(Picker).Out{b, a} is T.(Picker).Out{a, b}\n    return r@move\n")]
    [InlineData(Picker + "func f<T is Picker>(r: T.(Picker).Out{static, static}) -> i32\n    T.(Picker).Out{static, static} is i32\n    return r\n")]
    [InlineData(Picker + "struct Pair<T is Picker, J> {origin a, origin b}\n    T.(Picker).Out{a, b} is J\n    T.(Picker).Out{b, a} is J\n    let one: J\n    let two: T.(Picker).Out{a, b}\n")]

    // Two associated Types, not one.
    [InlineData("contract Fam<K>\n    associate X{origin a, origin b}\ncontract Swap<K, L>: Fam<K>, Fam<L>\n    associate Fam<K>.X{origin o, origin p} is Self.(Fam<L>).X{p, o}\nfunc f<T is Swap<K, L>, K, L>(x: ref/T) -> i32\n    return 0\n")]
    [InlineData(Picker + "contract Named: Picker\n    associate Shown{origin a, origin b}\n    associate Picker.Out{origin o, origin p} is Self.(Named).Shown{o, p}\nfunc f<T is Named>" + PickerUse + "    return t.pick(x, y)\n")]
    [InlineData(Mirror)]
    public void AnEquivalentCoversBothApplicationsOrTheOriginsAreGiven(string source) => Assert.Equal(string.Empty, PremiseRecords(source));

    // SPEC 8.2.3 ("never again at uses"), 23.1.2: what only the refused premises would cause has no record; a failure of its own keeps one.
    [Theory]
    [InlineData(AnyOrder + "func turn<T is AnyOrder> {origin a, origin b} (x: ref{a}/i32, y: ref{b}/i32, r: T.(Picker).Out{b, a}) -> T.(Picker).Out{a, b}\n    return r@move\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func turned<T is AnyOrder>" + PickerUse + "    return t.pick(y, x)\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func turned<T is AnyOrder>" + PickerUse + "    let r = t.pick(y, x)\n    return r@move\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func plain<T is AnyOrder>" + PickerUse + "    return t.pick(x, y)\n", "UnprovenConstraint_Kd@4")]
    [InlineData(AnyOrder + "func own<T is AnyOrder>(t: ref/T, x: ref/i32, y: ref/i32) -> i64\n    let r = t.pick(y, x)\n    return \"text\"\n", "TypeMismatch_Kd@8 UnprovenConstraint_Kd@4")]
    [InlineData(Mirror + "func own<T is Mirror<T>>(t: ref/T, x: ref/i32, y: ref/i32) -> T.(Picker).Out{y, x}\n    return t.pick(x, y)\n", "UnprovenConstraint_Kd@6")]
    [InlineData(
        Pickers + "contract Turned: Pickers\n    associate Pickers.Low{origin o, origin p} is Self.(Pickers).High{p, o}\ncontract Alike: Pickers\n    associate Pickers.High{origin o, origin p} is Self.(Pickers).Low{o, p}\n" +
        "struct Meets\n    Self is Turned\n    Self is Alike\n    associate Pickers.Low{origin a, origin b} is ref{a and b}/i32\n    associate Pickers.High{origin a, origin b} is ref{a and b}/i32\n" +
        "func turnBack<T is Turned and Alike> {origin a, origin b} (x: ref{a}/i32, y: ref{b}/i32, r: T.(Pickers).Low{b, a}) -> T.(Pickers).Low{a, b}\n    return r@move\n" +
        "func use(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => turnBack<Meets>(x, y, x)\n",
        "UnprovenConstraint_Kd@13")]
    [InlineData(
        Picker + "contract Two: Picker\n    associate Picker.Out{_, _} is i32\n    associate Picker.Out{_, _} is i64\n" +
        "func use<T is Two>(t: ref/T, x: ref/i32, y: ref/i32) -> T.(Picker).Out{y, x}\n    return t.pick(x, y)\n",
        "InvalidConstraint_Kd@4")]
    [InlineData(
        Double + "contract Law: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).X{p, o}\nfunc h<T is Law> {origin z, origin y} (x: ref/T.(Fam).X{z, y}, q: ref{z}/i32, r: ref{y}/i32) -> ()\n    ()\n" +
        "func g<T is Law> {origin e, origin f} (p: ref{e}/i32, u: ref{f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    h<T>(x, u, p)\n    ()\n",
        "UnprovenConstraint_Kd@5")]
    [InlineData(
        Double + "contract Law: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).X{p, o}\nfunc h<T is Law> {origin z, origin y} (x: ref/T.(Fam).X{z, y}) -> ()\n    z outlives y\n    ()\n" +
        "func g<T is Law> {origin e, origin f} (p: ref{e}/i32, u: ref{f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    f outlives e\n    h<T>(x)\n    ()\n",
        "UnprovenConstraint_Kd@5")]
    [InlineData(
        Double + "contract Law: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).X{p, o}\nfunc k<T is Law> {origin z, origin y} (x: ref/T.(Fam).X{z, y}, q: ref{z}/i32, r: ref{y}/i32) -> i32\n    return 1\n" +
        "func k<T is Law> {origin z, origin y} (x: ref/T.(Fam).Z{z, y}, q: ref{z}/i32, r: ref{y}/i32) -> i32\n    return 2\n" +
        "func g<T is Law> {origin e, origin f} (p: ref{e}/i32, u: ref{f}/i32, x: ref/T.(Fam).X{f, e}) -> i32\n    return k<T>(x, u, p)\n",
        "UnprovenConstraint_Kd@5")]
    [InlineData(
        Double + "contract One: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).Z{p, o}\ncontract Two: Fam\n    associate Fam.Z{origin o, origin p} is Self.(Fam).X{o, p}\n" +
        "func h<T is One and Two> {origin z, origin y} (x: ref/T.(Fam).X{z, y}, q: ref{z}/i32, r: ref{y}/i32) -> ()\n    ()\n" +
        "func g<T is One and Two> {origin e, origin f} (p: ref{e}/i32, u: ref{f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    h<T>(x, u, p)\n    ()\n",
        "UnprovenConstraint_Kd@11 UnprovenConstraint_Kd@9")]
    [InlineData(
        Double + "contract One: Fam\n    associate Fam.X{origin o, origin p} is Self.(Fam).Z{p, o}\ncontract Two: Fam\n    associate Fam.Z{origin o, origin p} is Self.(Fam).Y{o, p}\n" +
        "contract Three: Fam\n    associate Fam.Y{origin o, origin p} is Self.(Fam).X{o, p}\nfunc h<T is One and Two and Three> {origin z, origin y} (x: ref/T.(Fam).X{z, y}, q: ref{z}/i32, r: ref{y}/i32) -> ()\n    ()\n" +
        "func g<T is One and Two and Three> {origin e, origin f} (p: ref{e}/i32, u: ref{f}/i32, x: ref/T.(Fam).X{f, e}) -> ()\n    h<T>(x, u, p)\n    ()\n",
        "UnprovenConstraint_Kd@11 UnprovenConstraint_Kd@13")]
    public void AUseOfRefusedPremisesHasNoRecordOfTheirCause(string source, string records) => Assert.Equal(records, PremiseRecords(source));

    // SPEC 8.2.3, 15.3.5 (PLAN G4021): what laws make of `T.Out{a, b}` is their equivalent read to its end, one Type through every chain, ring and order of
    // declaration, which every reader takes; what they make of the turned pair is another.
    [Theory]
    [InlineData("T is Mirror<U>, U is Mirror<V>, V is Picker", "V.(Picker).Out{a, b}", "V.(Picker).Out{b, a}")]
    [InlineData("V is Picker, T is Mirror<U>, U is Mirror<V>", "V.(Picker).Out{a, b}", "V.(Picker).Out{b, a}")]
    [InlineData("C is Mirror<D>, T is Mirror<B>, E is Picker, B is Mirror<C>, D is Mirror<E>", "E.(Picker).Out{a, b}", "E.(Picker).Out{b, a}")]
    [InlineData("T is Mirror<U>, U is Mirror<T>", "U.(Picker).Out{b, a}", "U.(Picker).Out{a, b}")]
    [InlineData("T is Once<U>, U is Mirror<V>, V is Picker", "V.(Picker).Out{a, a}", "V.(Picker).Out{b, b}")]
    [InlineData("T is Asks<Swap<X>>, X is Picker", "X.(Picker).Out{b, a}", "X.(Picker).Out{a, b}")] // Through a struct's binding, which gives no form of its own.
    [InlineData("T is Mirror<Swap<Swap<X>>>, X is Picker", "X.(Picker).Out{b, a}", "X.(Picker).Out{a, b}")]
    [InlineData("T is Nest<U>, U", "U.(Picker).Out{a, b}", "U.(Picker).Out{b, a}")] // A binding whose Type names the law's own Origins.
    [InlineData("T is V and Picker, U is Either, V is Mirror<W>, W is U", "T.(Picker).Out{b, a}", "T.(Picker).Out{a, a}")] // The equivalent that covers both orders, in each table of the view.
    [InlineData("U, Z is Mirror<Y> and U, T is Picker, Y is T and Either", "U.(Picker).Out{a, b}", "U.(Picker).Out{b, b}")]
    [InlineData("T is Z and Mirror<U>, Y is Picker, Z is Either, U is Y and Mirror<Z>", "Y.(Picker).Out{b, a}", "Y.(Picker).Out{a, a}")]
    [InlineData("U is Mirror<V>, V is Picker, T is Either and U", "U.(Picker).Out{b, a}", "U.(Picker).Out{a, a}")] // The law stated of a Type by its second name chooses as by its first.
    [InlineData("U, T is Mirror<Y> and Either, Y is U and Picker", "Y.(Picker).Out{b, a}", "Y.(Picker).Out{a, a}")]
    public void LawsGiveTheirEquivalentReadToItsEnd(string slots, string right, string wrong)
        => AssertPicked(Handed, slots, string.Empty, right, wrong);

    // The same natively: a picker of a mirror gives the two numbers in their order, through a premise's Types and through a struct's binding.
    [Fact]
    public void APickerOfAMirrorGivesTheNumbersInTheirOrder()
    {
        const string Program = Handed + "struct First\n    Self is Picker\n    associate Picker.Out{origin o, _} is ref{o}/i32\n    public init() => ()\n    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> ref{x}/i32 => x\n" +
            "struct Last\n    Self is Mirror<First>\n    associate Picker.Out{_, origin p} is ref{p}/i32\n    public init() => ()\n    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> ref{y}/i32 => y\n" +
            "struct Again\n    Self is Mirror<Last>\n    associate Picker.Out{origin o, _} is ref{o}/i32\n    public init() => ()\n    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> ref{x}/i32 => x\n" +
            "func pick<T is Mirror<U>, U is Mirror<V>, V is Picker>(t: ref/T, x: ref/i32, y: ref/i32) -> V.(Picker).Out{x, y}\n    let r = t.pick(x, y)\n    return r@move\n" +
            "public func main()\n    let x: i32 = 3\n    let y: i32 = 7\n    let r = pick<Again, Last, First>(Again.init()@ref, x@ref, y@ref)\n    let s = Swap.init(First.init())\n    let q = s.pick(x@ref, y@ref)\n" +
            "    Console.writeLine(\"\\(r@follow) \\(q@follow)\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityPickerOfAMirror", Program, "3 7\n");
    }

    // SPEC 8.5.3, 8.5.4 (PLAN G4048): a law holds at every Origin of its own parameters alone. Where its subject names one (`U.Part{o}.Out{o, p}`), it speaks of the
    // part of that Origin, so what the part of x gives is no gift of the part of y; and what one part is by a premise is said of it alone.
    [Theory]
    [InlineData("T is Turned<U>, V is Straight<U>, U", "", "U.(Holder).Part{a}.(Picker).Out{b, a}", "V.(Picker).Out{b, a}")] // Took a part of x for one of y: a freed number was read.
    [InlineData("T is Straight<U>, U", "", "U.(Holder).Part{a}.(Picker).Out{a, b}", "U.(Holder).Part{b}.(Picker).Out{a, b}")]
    [InlineData("T is Straight<U>, U is Mirrored<X>, X", "", "X.(Picker).Out{b, a}", "X.(Picker).Out{a, b}")]
    [InlineData("T is Turned<U>, U is Mirrored<X>, X", "", "X.(Picker).Out{a, b}", "X.(Picker).Out{b, a}")]
    [InlineData("T is Straight<U>, U is Lines<X>, X is Rack", "", "X.(Rack).Row{a}", "X.(Rack).Row{b}")]
    [InlineData("T is Lines<X>, X is Rack", "", "X.(Rack).Row{a}", "X.(Rack).Row{b}", "t.part(a).pick(a, b)")]
    [InlineData("T is Holder, X is Picker", "T.(Holder).Part{a} is Mirror<X>", "X.(Picker).Out{b, a}", "X.(Picker).Out{a, b}", "t.part(a).pick(a, b)")]
    [InlineData("T is Straight<U>, U, R", "U.(Holder).Part{a} is R;U.(Holder).Part{b} is R", "R.(Picker).Out{a, b}", "R.(Picker).Out{b, a}")] // Two parts that a premise makes one Type.
    [InlineData("T is Straight<U>, U is Mirrored<W> and Boxed<X>, X is Mirror<V>, V is Picker, W is Picker", "", "V.(Picker).Out{b, a}", "V.(Picker).Out{a, b}")] // X's result under the part's name is no law of X.
    public void ALawWhoseSubjectNamesItsOriginSpeaksOfThatOne(string slots, string parts, string right, string wrong, string call = "t.pick(a, b)")
        => AssertPicked(Parts, slots, parts, right, wrong, call);

    // SPEC 8.5.3 (PLAN G4071, point 4): what a function over a holder whose parts ask a holder's part names has one form, so no internal error comes of it. The
    // premises of the second are invalid (UC112, stated in the function) and are accepted today: its row says no more than that.
    [Theory]
    [InlineData("contract Tower: Holder\n    associate Holder.Part{_} is Turned<Self>\n    associate Holder.Part{_} is Either\n", "U is Tower", true)]
    [InlineData("contract Winds<U is Holder>: Holder\n    associate Holder.Part{_} is Turned<U>\n", "U is Winds<U>", false)]
    public void APartThatAsksAPartHasOneForm(string holder, string premise, bool valid)
    {
        var records = PremiseRecords($"{Parts}{holder}func f<{premise}>(u: ref/U, z: ref/i32, x: ref/i32, y: ref/i32) -> U.(Holder).Part{{x}}.(Picker).Out{{y, x}}\n" +
            "    let p = u.part(z)\n    let r = p.pick(x, y)\n    return r@move\n");
        Assert.DoesNotContain("InternalInvariant", records, StringComparison.Ordinal);
        Assert.True(!valid || records.Length == 0, records);
    }

    // `t.pick(a, b)` is of the Type `right` for the premises, and not of the Type `wrong`.
    private static void AssertPicked(string laws, string slots, string parts, string right, string wrong, string call = "t.pick(a, b)")
    {
        var clauses = string.Concat(parts.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static x => $"    {x}\n"));
        string Records(string type) => PremiseRecords($"{laws}func f<{slots}>(t: ref/T, a: ref/i32, b: ref/i32) -> {type}\n{clauses}    let r = {call}\n    return r@move\n");
        Assert.Matches(@"^UnprovenOriginRelation_Kd@(\d+)(?: UnprovenOriginRelation_Kd@\1)*$", Records(wrong));
        Assert.Equal(string.Empty, Records(right));
    }
}
