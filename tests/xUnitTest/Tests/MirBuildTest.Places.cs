// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>The Places of the MIR build: selections lending their receivers, positions, stored references, user indexes, Property targets,
/// compound updates and guard candidates.</summary>
public sealed partial class MirBuildTest
{
    // SPEC 8.15.3 (PLAN G597; DECISIONS R8-M13): a key selection's view is built by where its key starts in the body
    // (MirTypes.StartsAtStorage; MirBuilder.First): open (a key of Type R; a start boundary of Type K), the Storage keyed by the start and
    // the key's Type, which each instance decides, and no Add; at a position, a concrete key's (an isize start, a resolved range) or a
    // written start's, the Storage and the proven Add; at the storage, the Storage alone (fail-before: an open key built the displaced
    // form, the stride of every instance).
    [Theory]
    [InlineData("<R>", "r: R", "    R is PositionRange\n", "r", "_ = storage((*_), copy _, const type R)")]
    [InlineData("<K>", "r: Range<K, End>", "    K is Position\n", "r", "_ = storage((*_), copy _, const type Kimi.Range<K, Kimi.End>)")]
    [InlineData("", "r: Range<isize, End>", "", "r", "_ = storage((*_))|_ = Add(copy _, copy _) proven")]
    [InlineData("", "r: ResolvedRange", "", "r", "_ = storage((*_))|_ = Add(copy _, copy _) proven")]
    [InlineData("", "r: Range<Start, End>", "", "r", "_ = storage((*_))")]
    [InlineData("", "r: isize", "", "r..", "_ = storage((*_))|_ = Add(copy _, copy _) proven")]
    public void AViewIsBuiltByWhereItsKeyStarts(string generics, string parameter, string constraint, string key, string expected)
    {
        var program = Compile($"func h{generics}(v: ref/Array<i32>, {parameter}) -> isize\n{constraint}    return v[{key}].length\n").BuildMir();
        Assert.Empty(program.Findings);
        Assert.Equal(expected, Views(program, "h"));
    }

    // PLAN G647 (SPEC 3.4.3, 8.15.3): a key below reference layers is followed to its value Place, whatever their number: the view is
    // the one its Type builds, past the 16 layers the builder once counted. The two other walks to a value Place (a Property's storage
    // and a Closure's environment binding) start at a body's own receiver, which no program nests.
    [Theory]
    [InlineData(2)]
    [InlineData(33)]
    public void AKeyBelowReferenceLayersIsFollowedToItsValue(int layers)
    {
        var c = Compile($"func h(v: ref/Array<i32>, r: {TypeDagScalingTest.RefLayers(layers, "Range<isize, End>")}) -> isize\n    return v[r].length\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        Assert.Equal("_ = storage((*_))|_ = Add(copy _, copy _) proven", Views(program, "h"));
    }

    // SPEC 4.6.3, 4.8.1, 5.6 (DECISIONS R4-M40, R4-M55): a range selection's RawSlice takes what the Slice retains as its backing, the
    // third operand: a shared borrow of an array's whole Place, or a Slice receiver's handle, its value and never borrowed, read where it
    // is located (SPEC 4.7.4: copied first where a boundary builds code); nothing backs a written Raw.slice, so its backing is Unit.
    [Fact]
    public void RangeSelectionsPassTheirBacking()
    {
        const string Source = "func middle(values: ref/[5 of i32]) -> Slice<i32> during values => values[1..^1]\n" +
            "func reslice(view: Slice<i32>) -> Slice<i32> during view.source => view[1..]\nfunc size(view: Slice<i32>) -> isize => 1\n" +
            "func skip(view: Slice<i32>) -> Slice<i32> during view.source => view[size(view)..]\n" +
            "func empty() -> Slice<i32>\n    unsafe => return Raw.slice(null@raw/i32, 0)\n";
        var middle = Body(Source, "middle");
        var backing = middle.Operands[Slice(middle)];
        var borrow = Assert.Single(
            middle.Statements.ToArray(),
            x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref } && x.Place == backing.Place);
        Assert.Equal((MirRefKind.Shared, 1), ((MirRefKind)borrow.Rvalue.Op, borrow.Rvalue.Place.Root));
        var reslice = Body(Source, "reslice");
        Assert.Equal((MirOperandKind.Copy, "_1"), (reslice.Operands[Slice(reslice)].Kind, Steps(reslice, reslice.Operands[Slice(reslice)].Place)));
        var skip = Body(Source, "skip");
        var handle = skip.Operands[Slice(skip)];
        var copy = Assert.Single(skip.Statements.ToArray(), x => x.Kind == MirStatementKind.Assign && x.Place == handle.Place);
        Assert.Equal((MirOperandKind.Copy, MirRvalueKind.Use), (handle.Kind, copy.Rvalue.Kind));
        Assert.Equal((MirOperandKind.Copy, 1), (skip.Operands[copy.Rvalue.Start].Kind, skip.Operands[copy.Rvalue.Start].Place.Root));
        Assert.All(
            new[] { reslice, skip },
            static body => Assert.DoesNotContain(
                body.Statements.ToArray(),
                static x => x is { Kind: MirStatementKind.Assign, Rvalue: { Kind: MirRvalueKind.Ref, Place.Root: 1 } } && x.Rvalue.Op != (byte)MirRefKind.Raw));
        var empty = Body(Source, "empty");
        Assert.Equal(MirConstKind.Unit, empty.Consts[empty.Operands[Slice(empty)].Arg].Kind);

        // The third operand of the body's one RawSlice.
        static int Slice(MirBody body)
        {
            var call = body.Blocks.ToArray().Single(static x => x.Terminator is
            {
                Kind: MirTerminatorKind.Call, Callee: { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.RawSlice },
            });
            Assert.Equal(3, call.Terminator.Count);
            return call.Terminator.Start + 2;
        }
    }

    // SPEC 4.7.4, 4.8.1 (DECISIONS R4-M56): a built-in selection lends its receiver's storage shared where it locates it, before the index:
    // an element's guard, ended once the index is evaluated and before the element's own access (a read, or an index update's write), and
    // a range's RawSlice backing, formed before its boundaries.
    [Theory]
    [InlineData("element", "    let x = values[reset(values@uniq)]\n")]
    [InlineData("update", "    values[reset(values@uniq)] = 9\n")]
    [InlineData("range", "    let s = values[reset(values@uniq)..]\n")]
    public void SelectionsLendTheirReceiverWhereLocated(string name, string statement)
    {
        var body = Body($"func reset(v: uniq/[3 of i32]) -> isize => 0\nfunc {name}()\n    var values: [3 of i32] = [1, 2, 3]\n{statement}", name);
        var values = Enumerable.Range(0, body.Locals.Length).Single(x => body.Locals[x].Name == "values");
        var path = RuntimePath(body).ToArray();
        var lent = Array.FindIndex(path, at => Statement(at) is { Kind: MirStatementKind.Assign, Rvalue: { Kind: MirRvalueKind.Ref, Place.Projection: 0 } } x &&
            x.Rvalue.Place.Root == values && x.Rvalue.Op == (byte)MirRefKind.Shared);
        var reset = Array.FindIndex(path, at => at.Index == body.Blocks[at.Block].Count && body.Blocks[at.Block].Terminator.Callee.Symbol?.Name == "reset");
        Assert.InRange(lent, 0, reset - 1);
        if (name != "range")
        {
            var guard = Statement(path[lent])!.Value.Place;
            var end = Array.FindIndex(path, at => Statement(at) is { Kind: MirStatementKind.EndBorrow } x && x.Place == guard);
            var access = Array.FindIndex(path, at => Statement(at) is { Kind: MirStatementKind.Assign } x && (Indexes(x.Place) ||
                (x.Rvalue.Kind == MirRvalueKind.Use && Indexes(body.Operands[x.Rvalue.Start].Place))));
            Assert.InRange(end, reset + 1, access - 1);
        }

        MirStatement? Statement(MirLocation at) => at.Index < body.Blocks[at.Block].Count ? body.Statements[body.Blocks[at.Block].Start + at.Index] : null;

        bool Indexes(MirPlace place) => place.Root == values && body.Projections[place.Projection].Kind == MirProjectionKind.Index;
    }

    // SPEC 14.2.4, 5.2.3, 5.2, 4.7.4 (PLAN G670): a discarded Take of a raw Place, or of a Field or element of one, transfers nothing: the
    // Place's raw address-of designates it (an element's position checked where it is formed) and its Drop, built where its Type may need
    // drop, destroys the value in that Place (fail-before: a Move into a temp and the temp's Drop, so `drop`'s self was the temp). A
    // local's Take still moves into a temp. A default's copy keeps the designation where it removes the Drop of a Type without drop, here
    // in the instance T = i32 (the review's X16: its bounds check). Each row: the body's Drop Places | its raw address-of Places.
    [Fact]
    public void ADiscardedRawTakeDestroysThePlaceItself()
    {
        const string Source = "struct Res\n    drop => ()\nfunc whole(p: raw/Res)\n    unsafe => _ = (*p)@move\n" +
            "func part(p: raw/(i64, Res))\n    unsafe => _ = ((*p).1)@move\nfunc element(p: raw/[2 of i32], i: isize)\n    unsafe => _ = (*p)[i]@move\n" +
            "func local(r: Res)\n    _ = r@move\nfunc touch<T>(p: raw/[2 of T], i: isize, u: () = do => unsafe => _ = (*p)[i]@move) => ()\n" +
            "func call(p: raw/[2 of i32]) => touch(p, 5)\n";
        Assert.Equal("_1* | _1*", Rows(Body(Source, "whole")));
        Assert.Equal("_1*.1 | _1*.1", Rows(Body(Source, "part")));
        Assert.Matches(@"^ \| _1\*\?Index\d+$", Rows(Body(Source, "element")));
        Assert.Matches(@"^_\d+(, _\d+)* \| $", Rows(Body(Source, "local")));
        Assert.Matches(@"^ \| _\d+\*\*\?Index\d+$", Rows(Body(Source, "call"))); // p through its prepared slot (plan 5.6.2).

        static string Rows(MirBody body)
        {
            var drops = body.Blocks.ToArray().Where(static x => x.Terminator.Kind == MirTerminatorKind.Drop).Select(x => Steps(body, x.Terminator.Place));
            var addresses = body.Statements.ToArray()
                .Where(static x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref } && x.Rvalue.Op == (byte)MirRefKind.Raw)
                .Select(x => Steps(body, x.Rvalue.Place));
            return $"{string.Join(", ", drops)} | {string.Join(", ", addresses)}";
        }
    }

    // SPEC 15.1.3: a fixed-array element at a literal position is projected at the position its index keeps on its own plan row, so the
    // literal's own row, here an Error, is never read.
    [Fact]
    public void AConstIndexReadsItsOwnPosition()
    {
        Assert.Equal(Built(rejected: false), Built(rejected: true));

        static string Built(bool rejected)
        {
            var c = Compile("func second(values: [3 of i32]) -> i32 => values[(1)]\n");
            var literal = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<NumberLiteralKoto>().Single(static x => x.ToString() == "1");
            if (rejected)
            {
                HirTables.Of(literal).Failures[literal.SyntaxId] = BindingFailure.TypeMismatch;
            }

            var program = c.BuildMir();
            Assert.Empty(program.Findings);
            Assert.Empty(program.Records(MirRecordClass.Construction));
            Assert.Equal(HirPlaceKind.ConstIndex, HirTables.PlaceOf(literal.Parent!.Parent!).Kind);
            var dump = new StringBuilder();
            MirDump.Write(program, 0, dump);
            return dump.ToString();
        }
    }

    // SPEC 4.6.1, 4.7.1, 22.5.2 (DECISIONS R5-M84): a position is the isize its selection reads, its value where isize holds it, else -1,
    // which only the selection's one bounds check rejects. A Type whose range lies within isize's converts proven; another is compared
    // with isize's extremes in its own Type first, and the Index's local is -1 on the other arm. No position fails by itself (fail-before:
    // a u64 or usize position wrapped, an i128 one converted checked).
    [Theory]
    [InlineData("i8", "")]
    [InlineData("u32", "")]
    [InlineData("u64", "Le(copy _2, const 9223372036854775807_u64)")]
    [InlineData("usize", "Le(copy _2, const 9223372036854775807_usize)")]
    [InlineData("i128", "Le(const -9223372036854775808_i128, copy _2) Le(copy _2, const 9223372036854775807_i128)")]
    public void APositionIsItsValueWhereIsizeHoldsItElseMinusOne(string type, string tests)
    {
        var program = Compile($"func f(values: [3 of i32], p: {type}) -> i32 => values[p]\n").BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Records(MirRecordClass.Construction));
        Assert.Empty(program.Problems.All.ToArray());
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        Assert.Equal(tests, string.Join(' ', Regex.Matches(text.ToString(), @"Le\([^)]*\)").Select(static x => x.Value)));
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        var index = body.Projections[1..].ToArray().Single(static x => x.Kind == MirProjectionKind.Index).Arg;
        var writes = body.Statements.ToArray().Where(x => x.Kind == MirStatementKind.Assign && x.Place == new MirPlace(index)).Select(x => x.Rvalue switch
        {
            { Kind: MirRvalueKind.Cast, Op: (byte)MirCastKind.Integer, Proven: true } cast => $"cast _{body.Operands[cast.Start].Place.Root}",
            { Kind: MirRvalueKind.Use } use when body.Operands[use.Start] is { Kind: MirOperandKind.Const } value => $"{body.Consts[value.Arg].Bits}",
            var other => other.Kind.ToString(),
        });
        Assert.Equal(tests.Length == 0 ? "cast _2" : "cast _2 -1", string.Join(' ', writes));
        Assert.DoesNotContain(body.Blocks.ToArray(), static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Intrinsic });
    }

    // SPEC 4.6.1, 4.6.3, 4.7.1 (DECISIONS R5-M154): a position of a Type parameter, whose range its instance decides, is tested in its own
    // Type (0 <= p) and, widened by a Proven Cast to u128, which holds every nonnegative value of every PrimitiveInteger Type, against
    // isize's maximum; a failing test gives -1, which the selection's one check rejects as it rejects any negative position (an element;
    // a written ^x, 0 <= x; a range, 0 <= start <= end). The tests read the key's value, which only the conversion moves (fail-before: a
    // located Unsupported_Kd at p).
    [Theory]
    [InlineData("return values[p]", "")]
    [InlineData("return values[conv<I>(b@move)]", "")]
    [InlineData("return values[^conv<I>(b@move)]", " Le(const 0_isize, copy _)")]
    [InlineData("var copy = values\n    copy[p] = 4\n    return copy[0]", "")]
    [InlineData("let rest = values[p..]\n    return rest[0]", " Le(const 0_isize, copy _) Le(copy _, copy _) Le(copy _, copy _)")]
    public void APositionOfATypeParameterIsTestedInItsOwnTypeAndU128(string statements, string selection)
    {
        var c = Compile("struct Box\n    public var n: i32 = 1\n    public init() => ()\nfunc conv<I>(b: Box) -> I\n    I is PrimitiveInteger\n" +
            $"    return 1\nfunc f<I>(values: [3 of i32], p: I) -> i32\n    I is PrimitiveInteger\n    let b = Box.init()\n    {statements}\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        Assert.DoesNotContain(program.Problems.All.ToArray(), static x => x.Subject.Module == 0);
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        var body = Regex.Replace(text.ToString()[text.ToString().IndexOf("fn f @", StringComparison.Ordinal)..], @"_\d+\b", "_");
        var tests = string.Join(' ', Regex.Matches(body, @"Le\([^)]*\)").Select(static x => x.Value));
        Assert.Equal("Le(const 0_I, copy _) Le(copy _, const 9223372036854775807_u128)" + selection, tests);
        Assert.Contains(" = copy _ as u128 (Integer) proven", body, StringComparison.Ordinal);
    }

    // SPEC 8.2.3, 23.1.2 (PLAN G355; R7-C3e): a Field of a Place whose Type an identity premise makes a struct (`T is Pair`) is that
    // struct's stored Field, since the Place has the struct's Type (MirBody.AddLocal, Selects), with no record or Opaque site, and A1's
    // independent problems stay: a later use of a root the receiver's index moved, a use of a moved receiver (fail-before: G168's
    // located Unsupported_Kd at the member, its Opaque site naming only the receiver). Each row: the parameters, the statements and the
    // module-0 problems.
    [Theory]
    [InlineData("xs: ref/Array<T>, t: string", "return xs[pos(t@move)].a", "")]
    [InlineData("xs: ref/Array<T>, t: string", "let v = xs[pos(t@move)].a\n    use(t@move)\n    return v", "MovedPlace_Kd t")]
    [InlineData("s: T", "let m = s@move\n    return s.a", "MovedPlace_Kd s.a")]
    [InlineData("s: ref/T", "return s.a", "")]
    [InlineData("s: T", "return s.a", "")]
    public void AFieldOfAPremiseMadeStructIsItsStoredField(string parameters, string statements, string problems)
    {
        var c = Compile("struct Pair\n    public var a: i32 = 1\n    public var b: i32 = 2\n    public init() => ()\n" +
            $"func pos(y: string) -> isize => 0\nfunc use(y: string) => ()\nfunc f<T>({parameters}) -> i32\n    T is Pair\n    {statements}\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        Assert.Equal(
            problems.Split('|', StringSplitOptions.RemoveEmptyEntries),
            program.Problems.All.ToArray().Where(static x => !x.IsRecord && x.Subject.Module == 0).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}"));
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        var dump = text.ToString();
        Assert.DoesNotMatch(@"opaque \d+ @\d+:", dump[dump.IndexOf("fn f @", StringComparison.Ordinal)..]);
    }

    // DECISIONS R7-M53 (R7-C3e, R3-N4): Binding resolves a member on the Type its receiver's Place has, so a Field whose member that Type
    // lacks is a broken contract, recorded once as InternalInvariant_Kd at the node with an Opaque value in its place, never a fault
    // (fail-before: G168's located Unsupported_Kd, the arm this one replaces).
    [Fact]
    public void AFieldItsReceiversTypeLacksIsABrokenContract()
    {
        var c = Compile("struct Q\n    public var x: i32 = 1\n    public init() => ()\nstruct R\n    public var y: i32 = 2\n    public init() => ()\n" +
            "func field(q: ref/Q) -> i32 => q.x\nfunc other(r: ref/R) -> i32 => r.y\n");
        var members = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().ToArray();
        var member = members.Single(static x => x.ToString() == "q.x");
        HirTables.Of(member).Symbols[member.SyntaxId] = HirTables.Symbol(members.Single(static x => x.ToString() == "r.y"));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var record = Assert.Single(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        Assert.Equal((DiagnosticCode.InternalInvariant_Kd, SourceRef.Of(member)), (record.Code, record.Subject));
    }

    // SPEC 8.2.3 (PLAN G355; R7-C3e): a selection Binding resolved through an identity premise whose subject is the Type parameter of its
    // receiver's Place (an Array, a fixed array or a Tuple, also through a chain, at a position, ^x, a key or a range), a struct Field of
    // such a Place, such a parameter nested in the receiver's Type (`xs: ref/Array<T>`) and a premised stored part (`v: H.Item`) are
    // built: a local's Type and a projection's part are the Types the body's premises make them (MirBody.AddLocal, MirBody.Selects), so
    // the selection projects that Type, with no record, finding or Opaque site (fail-before: one located Unsupported_Kd at the selection,
    // DECISIONS BU-72's G168b, or InternalInvariant_Kd for the nested parameter and the stored part). A ^x Binding applied directly (Op
    // Range), a position or a range's boundary, is built as its offset (R5-M10: by its Op). Each row: the Type parameters, the premises,
    // the parameters and the statement.
    [Theory]
    [InlineData("T", "T is Array<Pair>", "s: ref/T, t: string", "return s[pos(t@move)].a")]
    [InlineData("T", "T is (Pair, i32)", "s: ref/T", "return s.0.a")]
    [InlineData("T", "T is [2 of Pair]", "s: ref/T", "return s[0].a")]
    [InlineData("T", "T is Array<Pair>", "s: ref/T", "return s[^1].a")]
    [InlineData("T", "T is [2 of Pair]", "s: ref/T", "return s[^1].a")]
    [InlineData("T", "T is Array<Pair>", "s: ref/T, k: FromEnd<isize>", "return s[k].a")]
    [InlineData("T", "T is Array<Pair>", "s: ref/T, t: string", "let r = s[0..pos(t@move)]\n    return 0")]
    [InlineData("T", "T is [4 of Pair]", "s: ref/T, t: string", "let r = s[0..^pos(t@move)]\n    return 0")]
    [InlineData("T, U", "T is U\n    U is Array<Pair>", "s: ref/T, t: string", "return s[pos(t@move)].a")]
    [InlineData("T, U", "T is U\n    U is Pair", "s: ref/T", "return s.a")]
    [InlineData("T", "T is Array<Pair>", "xs: ref/Array<T>", "return xs[0][0].a")]
    [InlineData("T", "T is (Pair, i32)", "xs: ref/Array<T>", "return xs[0].0.a")]
    [InlineData("H", "H is Holder\n    H.Item is [2 of i32]", "p: ref/P<H>", "return p.v[0]")]
    [InlineData("H", "H is Holder\n    H.Item is Pair", "p: ref/P<H>", "return p.v.a")]
    public void AnIdentityPremisesSelectionIsBuilt(string types, string premises, string parameters, string statement)
    {
        var source = "struct Pair\n    public var a: i32 = 1\n    public var b: i32 = 2\n    public init() => ()\nfunc pos(y: string) -> isize => 0\n" +
            "contract Holder\n    associate Item\nstruct P<H>\n    H is Holder\n    public let v: H.Item\n" +
            $"func f<{types}>({parameters}) -> i32\n    {premises}\n    {statement}\npublic func main() => ()\n";
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", source));
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => (x.Code, x.Text));
        Assert.Empty(errors);

        var program = Compile(source).BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Problems.All.ToArray(), static x => x.Subject.Module == 0);
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        var dump = text.ToString();
        Assert.DoesNotMatch(@"opaque \d+ @\d+:", dump[dump.IndexOf("fn f @", StringComparison.Ordinal)..]);
    }

    // SPEC 8.2.3, 3.5.1, 13.5.6, 9.6.1 (DECISIONS R8-M9; PLAN G593): a Place whose own Type agrees with the Type Binding names for it only
    // under the body's identity premises (`uniq/One<T>` against `uniq/One<uniq/Meter during a>`) is Reborrowed and borrowed as it is: the
    // Reborrow's contract and the Place walks read MirTypes.Agrees, so indexUniq's receiver is a Reborrow at `*_1` (for an argument, a
    // receiver, or an explicit Type argument's parameter), `one@ref` borrows `_1` itself, under a premise of any Type, and a base's method
    // borrows the base subobject whose Type agrees (`HBase<T>` against `HBase<i32>`), with no record or finding (fail-before:
    // InternalInvariant_Kd at the receiver, and a borrow the validator rejects at `one@ref`); a conflict through such a Place is the
    // analysis' record, as its concrete twin's. Each row: f's parameters, the premise, the statements, a statement of f's MIR and the
    // module-0 problems.
    [Theory]
    [InlineData("one: uniq/One<T>, w: ref/i32 during a", "T is uniq/Meter during a", "g(one[0])\n    return 0", "= &uniq two-phase (*_1): uniq/One<uniq/Meter>", "")]
    [InlineData("one: uniq/One<T>, w: ref/i32 during a", "T is uniq/Meter during a", "one[0].bump()\n    return 0", "= &uniq two-phase (*_1): uniq/One<uniq/Meter>", "")]
    [InlineData("one: uniq/One<T>, w: ref/i32 during a", "T is uniq/Meter during a", "gg<Meter>(one[0])\n    return 0", "= &uniq two-phase (*_1): uniq/One<uniq/Meter>", "")]
    [InlineData("one: uniq/One<T>, w: ref/i32 during a", "T is i32", "let view = one@ref\n    return take(view)", "= &_1: ref/uniq/One<i32>", "")]
    [InlineData(
        "one: uniq/One<T>, w: ref/i32 during a",
        "T is uniq/Meter during a",
        "let view = one@ref\n    g(one[0])\n    return take(view)",
        "= &_1: ref/uniq/One<uniq/Meter>",
        "CallActivationConflict_Kd one[0]|CallActivationConflict_Kd g(one[0])")]
    [InlineData("x: ref/HLeaf<T>", "T is i32", "return x.read()", "= &(*_1).base1: ref/HBase<i32>", "")]
    [InlineData("x: uniq/HLeaf<T>", "T is i32", "let p = x.peek()\n    let k = take(p)\n    x.poke()\n    return k", "= &(*_1).base1: ref/HBase<i32>", "")]
    [InlineData(
        "x: uniq/HLeaf<T>",
        "T is i32",
        "let p = x.peek()\n    x.poke()\n    return take(p)",
        "= &(*_1).base1: ref/HBase<i32>",
        "CallActivationConflict_Kd x.poke()")]
    public void APlaceAgreeingUnderPremisesIsBorrowedAsItIs(string parameters, string premise, string statements, string statement, string problems)
    {
        var c = Compile("struct Meter\n    public var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\n" +
            "struct One<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    var first: T\n" +
            "    public init(first: T) => self.first = first@move\n" +
            "    public func index(self, key: ref/isize) -> ref/T during self => self.first@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self => self.first@uniq\n" +
            "open struct HBase<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n    public func read(self) -> i32 => 0\n" +
            "    public func peek(self) -> ref/T during self => self.v@ref\nstruct HLeaf<T>: HBase<T>\n    public init(v: T): base(v@move) => ()\n" +
            "    public func poke(self: uniq/Self) => ()\n" +
            "func g(m: uniq/Meter) => m.bump()\nfunc gg<V>(m: uniq/V) -> () => ()\nfunc take<V>(v: ref/V) -> i32 => 0\n" +
            $"func f<T>({parameters}) -> i32\n    {premise}\n    {statements}\npublic func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Subject.Module == 0);
        Assert.Equal(
            problems.Split('|', StringSplitOptions.RemoveEmptyEntries),
            program.Problems.All.ToArray().Where(static x => !x.IsRecord && x.Subject.Module == 0).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}"));
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        var dump = text.ToString();
        Assert.Contains(statement, dump[dump.IndexOf("fn f @", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    // SPEC 4.6.3, 4.7.4, 22.5.1 (DECISIONS R5-M84): a written ^x that does not resolve is -1, so it fails only in its selection's one
    // check, after every boundary is evaluated, at the selection: the range's one Fail follows the later boundary's call (fail-before: ^x
    // failed where it was evaluated, at ^x, before next() was called).
    [Fact]
    public void AnUnresolvedFromEndOffsetFailsAtItsSelection()
    {
        var c = Compile("func next() -> isize => 2\nfunc f(values: ref/Array<i32>, x: i32) -> Slice<i32> during values => values[^x..next()]\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Records(MirRecordClass.Construction));
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        var fail = Assert.Single(body.Blocks.ToArray(), static x => x.Terminator.Callee is { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.Fail });
        Assert.Equal("values[^x..next()]", c.SyntaxOf(fail.Terminator.Source.Syntax).ToString());
        var statements = body.Statements.ToArray();
        var start = statements.Single(x => x.Rvalue is { Kind: MirRvalueKind.BinaryOp, Op: (byte)MirBinaryOp.Sub } &&
            c.SyntaxOf(x.Source.Syntax).ToString() == "^x").Place;
        Assert.Contains(statements, x => x.Place == start && x.Rvalue.Kind == MirRvalueKind.Use);
    }

    // SPEC 3.4.3, 4.7.1, 7.3, 13.4 (PLAN G147 (2b)): a receiver or a compared operand below an element storing an exclusive reference
    // is borrowed in place, through the selected call's reference and the stored one, never through a copy, so a call's write reaches
    // the element's referent and a compared string is neither copied out nor dropped.
    [Theory]
    [InlineData("Point", "entries[1].inner.mutate()", @"= &uniq two-phase \(\*\(\*_\d+\)\)\.0: uniq/Inner")]
    [InlineData("Point", "_ = entries[1].name == \"a\"", @"= &\(\*\(\*_\d+\)\)\.1: ref/string")]
    [InlineData("Point", "_ = entries[1].inner.name == \"a\"", @"= &\(\*\(\*_\d+\)\)\.0\.1: ref/string")]
    [InlineData("(string, i32)", "_ = entries[1].0 == \"a\"", @"= &\(\*\(\*_\d+\)\)\.0: ref/string")]
    public void APartBelowAStoredReferenceIsBorrowedInPlace(string element, string statement, string borrow)
    {
        var program = Compile("struct Inner\n    public var x: i32 = 0\n    public var name: string = \"\"\n    public init() => ()\n" +
            "    public func mutate(self: uniq/Self) => self.x = 7\nstruct Point\n    public var inner: Inner = Inner.init()\n" +
            "    public var name: string = \"\"\n    public init() => ()\n" + $"func f(value: uniq/{element} during a)\n" +
            $"    var entries: Dictionary<i32, uniq/{element} during a> = [1: value@move]\n    " + statement + "\n").BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Records(MirRecordClass.Construction));
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        var body = text.ToString()[text.ToString().IndexOf("fn f @", StringComparison.Ordinal)..];
        Assert.Matches(borrow, body);
        Assert.DoesNotContain("copy (*(*", body, StringComparison.Ordinal);
        Assert.DoesNotContain("move (*(*", body, StringComparison.Ordinal);
    }

    // SPEC 4.7.1, 15.1.5 (DECISIONS BU-13): a user index below an inline part of a var root (a Tuple element, an Array element) selects
    // indexUniq, and the write goes through the exclusive reference it returns: no write or exclusive borrow follows a shared Deref.
    [Theory]
    [InlineData("var t = ([1: value@move], 0)\n    t.0[1].n = 5")]
    [InlineData("var vals: Array<Dictionary<i32, uniq/Point during a>> = [[1: value@move]]\n    vals[0][1].n = 5")]
    public void AUserIndexBelowAnInlinePartOfAVarRootSelectsIndexUniq(string statements)
    {
        var program = Compile("struct Point\n    public var n: i32 = 0\n    public init() => ()\nfunc f(value: uniq/Point during a)\n    " + statements + "\n").BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Records(MirRecordClass.Construction));
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        var dump = text.ToString()[text.ToString().IndexOf("fn f @", StringComparison.Ordinal)..];
        Assert.Contains("= indexUniq(", dump, StringComparison.Ordinal);
        Assert.DoesNotContain("= index(", dump, StringComparison.Ordinal);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        foreach (var statement in body.Statements)
        {
            Assert.False(statement.Kind == MirStatementKind.Assign && BelowSharedDeref(body, statement.Place), dump);
            var exclusive = statement.Rvalue is { Kind: MirRvalueKind.Ref, Op: (byte)MirRefKind.Uniq or (byte)MirRefKind.TwoPhaseUniq };
            Assert.False(exclusive && BelowSharedDeref(body, statement.Rvalue.Place), dump);
        }
    }

    // SPEC 3.4, 13.7: Binding designates a Property target through its parentheses, so an update or assignment of a parenthesized
    // Property builds as the unparenthesized one does (its syntax ids aside), whichever of its accessors is custom.
    [Theory]
    [InlineData("        set(self: uniq/Self, value: i32) -> () => storage = value", "s.item += 1")]
    [InlineData("        get(self: ref/Self) -> i32 => storage\n        set(self: uniq/Self, value: i32) -> () => storage = value", "s.item += 1")]
    [InlineData("        set(self: uniq/Self, value: i32) -> () => storage = value", "s.item = 2")]
    [InlineData("        get(self: ref/Self) -> i32 => storage + 1", "s.item++")]
    public void AParenthesizedPropertyTargetIsItsProperty(string accessors, string statement)
    {
        Assert.Equal(Built(statement), Built(statement.Replace("s.item", "(s.item)")));

        string Built(string written)
        {
            var program = Compile($"struct S\n    public var item: i32 = 0\n{accessors}\n\nfunc f(s: uniq/S)\n    {written}\n").BuildMir();
            Assert.Empty(program.Findings);
            Assert.Empty(program.Records(MirRecordClass.Construction));
            var text = new StringBuilder();
            MirDump.Write(program, 0, text);
            return string.Join('\n', text.ToString().Split('\n').Select(static x => x.Split(" @")[0]));
        }
    }

    // SPEC 13.7.2: an in-place compound update reserves its located destination (TwoPhaseUniq) and reads and writes it through that
    // reservation, so the write activates it, also where its right side does not complete, in the code only the checks reach (SPEC
    // 14.10.3; DECISIONS R4-M62).
    [Fact]
    public void CompoundUpdatesWriteThroughTheirReservation()
    {
        var body = Body("func f() -> i32\n    var x: i32 = 1\n    x += 2\n    var t: (i32, i32) = (1, 2)\n    t.0 *= 3\n    x += (return 1)\n", "f");
        var statements = body.Statements.ToArray();
        var reservations = statements.Where(static x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref })
            .Select(static x => ((MirRefKind)x.Rvalue.Op, x.Place.Root)).ToArray();
        Assert.Equal(3, reservations.Length);
        foreach (var (kind, root) in reservations)
        {
            Assert.Equal(MirRefKind.TwoPhaseUniq, kind);
            Assert.Contains(statements, x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.BinaryOp } && x.Place.Root == root &&
                body.Projections[x.Place.Projection].Kind == MirProjectionKind.Deref);
        }
    }

    // SPEC 13.7.2, 11.3.1 (Z11, 2d-2; amends DECISIONS R4-M37's Open): an update through a setter reserves the setter's receiver once where
    // it locates it, before the old value is read: the setter takes that reservation, a TwoPhaseUniq in a temp, as its receiver, so its
    // call activates it, and the getter's shared Borrow or the standard get's read of the receiver coexist with it until then; for a
    // local, a parameter's referent, a Field path and an element, in a compound assignment, an increment and a decrement. Fail-before: the
    // setter's receiver was a TwoPhaseUniq formed at its own call, after the old value was read.
    [Theory]
    [InlineData("var g = WGauge.init()", "g.level += 2")]
    [InlineData("var g = WGauge.init()", "g.level++")]
    [InlineData("var g = WGauge.init()", "g.level--")]
    [InlineData("var g = WGauge.init()", "g.mark *= 3")]
    [InlineData("let k: i32 = 1", "r.level -= k")]
    [InlineData("var h = WRack.init()", "h.gauge.level += 1")]
    [InlineData("var gs: [2 of WGauge] = [WGauge.init(), WGauge.init()]", "gs[1].level++")]
    [InlineData("var all: Array<WGauge> = [WGauge.init()]", "all[i].level += 1")]
    public void ASettersReceiverIsReservedWhereItIsLocated(string declaration, string update)
    {
        const string Types = """
            struct WGauge
                var hits: i32 = 0
                public var mark: i32 = 0
                    set(value: i32) -> () => storage = value
                public computed level: i32
                    get() -> i32 => self.hits
                    set(value: i32) -> () => self.hits = value
                public init() => ()
            struct WRack
                public var gauge: WGauge = WGauge.init()
                public init() => ()

            """;
        var body = Body($"{Types}func f(r: uniq/WGauge, i: isize)\n    {declaration}\n    {update}\n", "f");
        var (blocks, statements) = (body.Blocks.ToArray(), body.Statements.ToArray());
        var setter = Array.FindIndex(blocks, static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "level.Set" or "mark.Set" });
        var reservation = body.Operands[blocks[setter].Terminator.Start];
        Assert.Equal((MirOperandKind.Move, 0), (reservation.Kind, reservation.Place.Projection));
        var formed = Array.FindIndex(statements, x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref } && x.Place == reservation.Place);
        Assert.Equal(MirRefKind.TwoPhaseUniq, (MirRefKind)statements[formed].Rvalue.Op);
        // The old value's read: the getter's call, or the standard get's operation on the stored Field.
        var getter = Array.FindIndex(blocks, static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "level.Get" });
        var read = getter >= 0 ? blocks[getter].Start + blocks[getter].Count - 1 : Array.FindIndex(
            statements, static x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.BinaryOp });
        Assert.True(formed <= read, "The reservation is formed before the old value is read.");
    }

    // SPEC 14.8.3: a guard candidate's guard-local Origin ends at the guard's cleanup on every path, a transfer out of the guard
    // included: each StorageDead of a candidate follows its EndBorrow.
    [Fact]
    public void GuardCandidatesEndAtEveryCleanup()
    {
        var body = Body(
            "func f(o: Option<i32>) -> i32\n    match o\n        .Some(let v) if v@follow > 3 or (return 9) => return v\n        _ => return 0\n",
            "f");
        var candidates = Enumerable.Range(0, body.Locals.Length).Where(x => body.Locals[x].Role == MirLocalRole.GuardCandidate).ToArray();
        Assert.NotEmpty(candidates);
        var (ends, deaths) = (0, 0);
        foreach (var block in body.Blocks.ToArray())
        {
            var statements = body.Statements.Slice(block.Start, block.Count).ToArray();
            for (var i = 0; i < statements.Length; i++)
            {
                if (statements[i] is { Kind: MirStatementKind.StorageDead } death && candidates.Contains(death.Place.Root))
                {
                    deaths++;
                    Assert.True(i > 0 && statements[i - 1] is { Kind: MirStatementKind.EndBorrow } end && end.Place == death.Place);
                }

                ends += statements[i].Kind == MirStatementKind.EndBorrow && candidates.Contains(statements[i].Place.Root) ? 1 : 0;
            }
        }

        Assert.True(deaths >= 2 && ends == deaths, $"{ends} EndBorrows, {deaths} StorageDeads");
    }

    // SPEC 15.1.5, 15.6.3, 14.9.2 (DECISIONS BU-27): a stored exclusive reference Reborrowed in its own mode, as an argument, a receiver, a
    // Subject or the source of an `if`, `do` or `match` result, is a Ref of the Type its consumer expects, Binding's name for the Reborrow:
    // the meet of the stored layer and the parameter layer that reaches it, never the stored Type alone (a result's common Type is the
    // named Type its sources supply).
    [Theory]
    [InlineData("func f(holder: uniq/(Holder during a) during h)\n    change(holder.link)\n    holder.counter.bump()\n    match holder.o\n        .Some(let v) => ()\n        .None => ()\n", 3)]
    [InlineData("func f(holder: uniq/(Holder during a) during h, c: bool) -> i32\n    let r = if c => holder.link else => holder.link\n    return r@follow\n", 2)]
    [InlineData("func f(holder: uniq/(Holder during a) during h) -> i32\n    let r = label l: do\n        exit to l holder.link\n    return r@follow\n", 1)]
    [InlineData("func f(holder: uniq/(Holder during a) during h, o: Option<i32>) -> i32\n    let r = match o\n        .Some(_) => holder.link\n        .None => holder.link\n    return r@follow\n", 2)]
    public void ABareReborrowIsARefOfItsNamedType(string body, int reborrows)
    {
        const string Declarations = "func change(value: uniq/i32) => value@follow = 1\nstruct Counter\n    var count: i32\n    public init() => self.count = 0\n" +
            "    public func bump(self: uniq/Self) => self.count = self.count + 1\nstruct Holder {a}\n    public var link: uniq/i32 during a\n" +
            "    public var counter: uniq/Counter during a\n    public var o: uniq/Option<i32> during a\n";
        var c = Compile(Declarations + body + "public func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Records(MirRecordClass.Construction));
        Assert.DoesNotContain(program.Problems.All.ToArray(), static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
        var f = program.Bodies.ToArray().Single(x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        var refs = f.Statements.ToArray().Where(static x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref }).Select(static x => x.Rvalue.Type!)
            .Where(static x => x.Semantics == SemanticsKind.Uniq).ToArray();
        Assert.True(refs.Length >= reborrows);
        Assert.All(refs, x => Assert.Equal(OriginKind.Intersection, (x.Origin is { Kind: OriginKind.Inference, Binder: { } local } region ? c.Binding.RegionValueAtUse(region, local) : x.Origin)?.Kind));
    }

    // SPEC 15.1.6 (DECISIONS BU-270): a bare stored `ref` Subject of a match or a `for` forms no borrow, so its Subject Place holds the
    // Type its binding read (BoundMatch.SubjectType), the parameter's own with its named Origin, never the Type at the construct's region
    // (tests/mir/iterations.mir's `sum`).
    [Theory]
    [InlineData("func f(r: ref/Option<i32>) -> i32\n    return match r\n        .Some(let n) => n\n        .None => 0\n", "r")]
    [InlineData("func f(values: ref/Array<i32>) -> i32\n    var total = 0\n    for value in values\n        if value < 0 => continue\n        total += value\n    return total\n", "values")]
    public void ABareStoredReferenceSubjectIsHeldAtItsBoundType(string source, string parameter)
    {
        var locals = Body(source, "f").Locals.ToArray();
        Assert.Same(Array.Find(locals, x => x.Name == parameter).Type, Array.Find(locals, static x => x.Role == MirLocalRole.Subject).Type);
    }

    // SPEC 13.6.1, 15.1.5 (DECISIONS BU-27): an object upcast of a stored exclusive reference to a view of its own Semantics Reborrows it,
    // a Ref of its payload in that Semantics of the Origin Binding names for the upcast's borrow (a path's meet through an exclusive
    // parameter), which the Upcast then changes to the view; a view of another Semantics borrows it in the view's mode (fail-before: an
    // InternalInvariant_Kd at the Reborrowed operand).
    [Theory]
    [InlineData("func f()\n    var owner = make()\n    let child = owner@objuniq/Leaf\n    exclusive(child@objuniq/Base)\n", SemanticsKind.ObjUniq, false)]
    [InlineData("func f(holder: uniq/(Holder during a) during h)\n    exclusive(holder.leaf@objuniq/Base)\n", SemanticsKind.ObjUniq, true)]
    [InlineData("func f()\n    var owner = make()\n    let child = owner@objuniq/Leaf\n    shared(child@objref/Base)\n", SemanticsKind.ObjRef, false)]
    public void AnUpcastsOperandIsARefOfItsPayloadInTheView(string body, SemanticsKind view, bool met)
    {
        const string Declarations = "open struct Base\n    public let value: i32\n    protected init(value: i32) => self.value = value\nstruct Leaf: Base\n" +
            "    public init(): base(10) => ()\nstruct Holder {a}\n    public var leaf: objuniq/Leaf during a\nfunc shared(view: objref/Base) => ()\n" +
            "func exclusive(view: objuniq/Base) => ()\nfunc make() -> obj/Leaf => Kimi.Intrinsics.makeObj(Leaf.init())\n";
        var program = Compile(Declarations + body + "public func main() => ()\n").BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(program.Records(MirRecordClass.Construction));
        var f = program.Bodies.ToArray().Single(x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        var statements = f.Statements.ToArray();
        var cast = Assert.Single(statements, static x => x is { Kind: MirStatementKind.Assign, Rvalue: { Kind: MirRvalueKind.Cast, Op: (byte)MirCastKind.Upcast } }).Rvalue;
        var operand = f.Operands[cast.Start];
        var reference = Assert.Single(statements, x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Ref } && x.Place == operand.Place).Rvalue.Type!;
        Assert.Equal((view, "Leaf"), (reference.Semantics, reference.Components[0].Symbol?.Name));
        Assert.Equal((view, "Base"), (cast.Type!.Semantics, cast.Type.Components[0].Symbol?.Name));
        Assert.True(!met || reference.Origin?.Kind == OriginKind.Intersection, $"{reference.Origin?.Kind}");
    }

    // SPEC 23.1.2 (DECISIONS BU-27): a jump Binding rejects (no target, an unknown label, a yield outside a construct, an exit across a
    // Closure) is derived; no consumer takes its operand, so a stored exclusive reference there is designated, never Reborrowed, and the
    // build adds no record of its own to Binding's.
    [Theory]
    [InlineData("func f(r: uniq/i32)\n    exit r\n")]
    [InlineData("func f(r: uniq/i32) -> i32\n    while true\n        exit to nowhere r\n    return 0\n")]
    [InlineData("func f(r: uniq/i32)\n    yield r\n")]
    [InlineData("struct H {a}\n    public var link: uniq/i32 during a\nfunc f(h: uniq/(H during a) during b)\n    exit h.link\n")]
    [InlineData("func f(r: uniq/i32) -> i32\n    let g = func () -> i32\n        exit to outer r\n    label outer: while true\n        return g()\n    return 0\n")]
    [InlineData("func f(r: uniq/i32) -> uniq/i32 during r\n    exit r\n")]
    public void ARejectedJumpsOperandIsNotAcquired(string source)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", source + "public func main() => ()\n"));
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
        var codes = TestDiagnostics.Of(c).Select(static x => x.Code).ToArray();
        Assert.Contains(nameof(DiagnosticCode.InvalidJumpTarget_Kd), codes);
        Assert.DoesNotContain(nameof(DiagnosticCode.InternalInvariant_Kd), codes);
    }

    // SPEC 23.1.2 (DECISIONS R5-M63, R5-M84, Z17): a jump Binding rejects reads the Place its operand designates, located, a parameter's or
    // a static's, at the operand's node where the operand's Adjust acquires it, and its Opaque site names none; a constant gives no read
    // (fail-before: the site named the operand's root, and a static's root, ~index, was taken for none and dropped).
    [Theory]
    [InlineData("x.b", "FakeRead(_1.0)")]
    [InlineData("G.s.b", "FakeRead(static0.0)")]
    [InlineData("1", "")]
    public void ARejectedJumpReadsItsOperand(string operand, string reads)
    {
        var program = Compile("struct S\n    public var b: i32 = 2\n    public init() => ()\ngroup G\n    public var s: S = S.init()\n" +
            $"func f(x: S)\n    if true\n        yield {operand}\n").BuildMir();
        Assert.Empty(program.Findings);
        var text = new StringBuilder();
        MirDump.Write(program, 0, text);
        var dump = text.ToString()[text.ToString().IndexOf("fn f @", StringComparison.Ordinal)..];
        var site = Assert.Single(Regex.Matches(dump.Split("\nfn ")[0], @"opaque \d+ @\d+:([^\r\n]*)"));
        Assert.Equal(string.Empty, site.Groups[1].Value.Trim());
        Assert.Equal(reads, string.Join(" ", Regex.Matches(dump.Split("\nfn ")[0], @"FakeRead\([^)]*\)").Select(static x => x.Value)));
    }

    // SPEC 15.6.2: whether a Place is reached through a Deref of a shared reference or view, which grants Read only.
    private static bool BelowSharedDeref(MirBody body, MirPlace place)
    {
        for (var id = place.Projection; id != 0; id = body.Projections[id].Prefix)
        {
            if (body.Projections[id].Kind == MirProjectionKind.Deref &&
                body.TypeOf(place with { Projection = body.Projections[id].Prefix }) is { Semantics: SemanticsKind.Ref or SemanticsKind.ObjRef or SemanticsKind.Rc or SemanticsKind.Arc })
            {
                return true;
            }
        }

        return false;
    }
}
