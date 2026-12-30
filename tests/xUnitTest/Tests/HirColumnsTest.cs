// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>The published HIR columns (docs/dev/COMPILER_ARCHITECTURE.md, R2b) over the Kimi library and every milestone program:
/// every node of the tree has an Op, every call Op its call, every jump its target, every evaluated node its completion and its Place,
/// every consumed child its Adjust, every match its Pattern plan, every closure its definition, every expansion its plan, every omitted default its declaration, every body
/// its pair binders and every call target its disposition; a Final pass publishes them itself and allocates nothing again.</summary>
public sealed class HirColumnsTest
{
    // Virtual bodies over a generic base whose applicability has premises, and over a closed base.
    internal const string VirtualSource =
        "contract Marker\nstruct NonCopy\n    public init() => ()\n    drop => ()\nopen struct Base<T>\n    T is Owned\n    public init() => ()\n" +
        "    public virtual func first(self: objref/Self) -> i32 => 1\n    public virtual func copy(self: objref/Self, value: ref/T) -> T\n        T is Copy\n        return value@follow\n" +
        "    public virtual func last(self: objref/Self) -> i32 => 3\nstruct Leaf<T> : Base<T>\n    T is Owned\n    public init() => ()\n" +
        "    override func copy(self: objref/Self, value: ref/T) -> T => value@follow\n    override func last(self: objref/Self) -> i32 => 30\n" +
        "open struct Plain\n    public init() => ()\n    public virtual func size(self: objref/Self) -> i32 => 1\nstruct Sub : Plain\n    public init() => ()\n" +
        "    override func size(self: objref/Self) -> i32 => 2\nlet a = Leaf<i32>.init()@obj\nlet b = Leaf<NonCopy>.init()@obj\nlet p = Sub.init()@obj\n" +
        "require a.copy(7) == 7 and a.last() == 30 and b.last() == 30 and b.first() == 1 and p.size() == 2 else => $abort(\"virtual\")\n";

    public static TheoryData<string> Corpus
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var name in SemanticSnapshotTest.CaseNames())
            {
                if (name == "library" || name.StartsWith("milestone/", StringComparison.Ordinal))
                {
                    data.Add(name);
                }
            }

            return data;
        }
    }

    // DECISIONS Z16 (Z15 2g-D B4): over the corpus, the diagnostic snapshot's cases and every SPEC kimi block (1,078 programs on dev
    // aa7d43ec1, 203 of them valid), the HIR publisher's one list of broken contracts (HirTables.Broken: a failure fact without its causes, Binding.RestingCauses)
    // is empty, so no failure fact the builder derives from lacks its causes and no InternalInvariant_Kd comes from it.
    public static TheoryData<string> ContractCorpus
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var name in DiagnosticSnapshotTest.CaseNames())
            {
                data.Add(name);
            }

            foreach (var block in DiagnosticCorpus.SpecBlocks)
            {
                data.Add("specblock/" + block.Name);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public void EveryNodeIsPublished(string name)
    {
        var (c, module) = SemanticSnapshotTest.Bind(name);
        HirTables.Publish(c);
        var problems = Problems(c, module);
        Assert.True(problems.Count == 0, $"{problems.Count} unpublished facts:\n{string.Join('\n', problems.Take(40))}");
    }

    // The corpus contract (ContractCorpus): every failure fact rests on its causes.
    [Theory]
    [MemberData(nameof(ContractCorpus))]
    public void TheCorpusHasNoBrokenContract(string name)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        var block = name.StartsWith("specblock/", StringComparison.Ordinal) ? name["specblock/".Length..] : null;
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", block is null ? DiagnosticSnapshotTest.Source(name) : DiagnosticCorpus.SpecBlocks.First(x => x.Name == block).Source));
        c.Bind();
        HirTables.Publish(c);
        Assert.Empty((HirTables.In(c.Kotonoha.Syntax).Broken ?? []).Select(static x => $"{x.Span} {x.Akind}"));
    }

    // HirPlaceKind's contract (DECISIONS BU-310; the publisher's PlaceAdmitted): a Place other than a value sits only on a Name, Field, Index,
    // Deref or Call, on a group of one, or on a Pattern binding its plan borrows, which is published Syntax. `p.x` designates its Field (the
    // MIR builder's discarded Place, MirBuilder.IntoAt) and `let inner` its payload's Downcast. A plan whose binding names a declaration
    // (published Body) puts a Downcast where no Place sits, and the publisher lists that node as broken (InternalInvariant_Kd at MIR build).
    [Fact]
    public void APlaceSitsOnlyOnAnOpThatAdmitsIt()
    {
        const string Source = "struct Point\n    public var x: i32\n    public init(x: i32) => self.x = x\n" +
            "func pick(value: Option<Point>) -> i32\n    match value\n        .Some(let inner) => return inner.x\n        .None => return 0\n" +
            "func f(p: ref/Point) -> ()\n    p.x\npublic func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var nodes = Reachable(c.Kotonoha);
        var read = nodes.OfType<MemberAccessKoto>().Single(x => Source.Substring(x.Span.Start, x.Span.Length) == "p.x");
        var plan = PatternPlan.Of(c.Binding, nodes.OfType<MatchKoto>().Single())!;
        var index = plan.PositionStorage.FindIndex(static x => x is { Kind: BoundPatternKind.Binding, Parent: >= 0 });
        var bound = plan.Positions[index].Source;
        Assert.Equal((HirOp.Field, HirPlaceKind.Field), (HirTables.Op(read), HirTables.PlaceOf(read).Kind));
        Assert.Equal((HirOp.Syntax, HirPlaceKind.Downcast), (HirTables.Op(bound), HirTables.PlaceOf(bound).Kind));
        Assert.Empty(HirTables.In(c.Kotonoha.Syntax).Broken!);
        var f = nodes.OfType<FunctionKoto>().Single(static x => x.Name == "f"); // Visited after the match, so the plan's write stands.
        plan.PositionStorage[index] = plan.Positions[index] with { Source = f };
        typeof(Binding).GetMethod("PublishPass", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(c.Binding, null);
        Assert.Equal((HirOp.Body, HirPlaceKind.Downcast), (HirTables.Op(f), HirTables.PlaceOf(f).Kind));
        Assert.Same(f, Assert.Single(HirTables.In(c.Kotonoha.Syntax).Broken!));
    }

    // SPEC 22.4.4 (PLAN Q-1616 S-1): each name of a generic container's static publishes the container's occurrence with its Origins, whatever
    // names the container: an open or closed qualifier, the group's own body, an accessor's storage, a nested group, an outer container's
    // arguments, an alias, an opened group or a derived struct (and its declaration, the group's own). A static with one slot publishes none.
    [Fact]
    public void AStaticsNamePublishesItsContainersOccurrence()
    {
        const string Source = """
            alias CS = Cache<i32>.S
            alias Cache<bool>.S
            group G
                public var plain: i32 = 0
            open struct Cache<T>
                public group S
                    public var hits: i32 = 0
                    public var held: i32 = 0
                        get() => storage
                    public group R
                        public var deep: i32 = 0
                    public func inside(n: i32 = hits) => R.deep = S.hits + n
                public init() => ()
                public func method(x: i32) => S.hits = held(x)
                func held(x: i32) -> i32 => S.held + x
            struct Outer<A>
                public struct Inner<B>
                    public group S
                        public var both: i32 = 0
            struct Derived: Cache<string>
                public init(): base() => ()
            func body<U>(x: ref/U, y: ref{origin a}/i32) -> ()
                Cache<U>.S.hits = 1
                Cache<ref{a}/i32>.S.R.deep = 1
            public func main()
                CS.hits = 1
                hits = 1
                Derived.S.hits = 1
                Outer<i32>.Inner<bool>.S.both = 1
                G.plain = 1
            """;
        var c = MirBuildTest.Compile(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var names = Reachable(c.Kotonoha).Where(static x => HirTables.StaticOwner(x) is not null).ToArray();
        var owners = names.Select(static x => $"{Source.AsSpan(0, x.Span.Start).Count('\n') + 1}: {TyCtxt.Name(HirTables.StaticOwner(x)!)}").Distinct();
        Assert.Equal(
            "7: S<T> | 8: S<T> | 9: S<T> | 11: R<T> | 12: S<T> | 12: R<T> | 14: S<T> | 15: S<T> | 19: S<B, A> | 23: S<U> | 24: R<ref/i32> | 26: S<i32> | 27: S<bool> | " +
            "28: S<string> | 29: S<bool, i32>",
            string.Join(" | ", owners.OrderBy(static x => int.Parse(x.Split(':')[0]))));
        Assert.Contains(names, static x => HirTables.StaticOwner(x)!.Components[0].Origin is { } origin && !ReferenceEquals(origin, BoundOrigin.Static));
    }

    // DECISIONS BU-81 (R6-check H1a): a Final pass publishes between its failure producers and its counting. Publishing before the
    // ownership analysis is then no longer a choice, and the comparison this test made, the semantic snapshot with and without it
    // (PublishIsInvisible), compared two equal runs. It now checks what replaced the choice: the pass's own columns are there before
    // any request, every parsed node with its Op, and a request returns their version.
    [Theory]
    [MemberData(nameof(Corpus))]
    public void TheFinalPassPublishes(string name)
    {
        var (c, module) = SemanticSnapshotTest.Bind(name);
        Assert.DoesNotContain(Reachable(module), x => ReferenceEquals(x.SyntaxOwner, module.Syntax) && x.SyntaxId <= module.Syntax.ParsedCount && HirTables.Op(x) == HirOp.Unset);
        Assert.NotEqual(0UL, HirTables.Publish(c));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmPublishAllocatesNothing(bool virtualBodies)
    {
        var c = virtualBodies ? MinimalEmissionTest.Analyze(VirtualSource) : SemanticSnapshotTest.Bind("milestone/Milestone34").Compilation;
        HirTables.Publish(c);
        var nodes = Reachable(c.Kotonoha).Concat(Reachable(c.Library.Kotonoha)).ToArray();
        var (cold, warm) = (ReadViews(c.Binding, nodes), 0);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            HirTables.Publish(c);
            warm = ReadViews(c.Binding, nodes);
        }));
        Assert.True(cold > 0 && cold == warm, $"{cold} facts cold, {warm} warm");
    }

    // DECISIONS BU-106: a warm publish of a rejected labeled do that no jump goes to, whose parts the walk over its jumps (Keeps) visits
    // to its end before keeping them, allocates nothing: the walk is one visitor reused across passes.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPublishOfARejectedDoAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("func f(c: bool) -> i32\n    let y: i32 = label done: do\n        if c => return 1\n" +
            "        require c else => ()\n    return 1\n");
        HirTables.Publish(c);
        var work = c.Binding.KeptTargetWork;
        Assert.True(work > 0, "the walk did not run");
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            HirTables.Publish(c);
        }));
        Assert.True(c.Binding.KeptTargetWork > work, "the warm publish did not walk");
    }

    // SPEC 3.5.2, 23.1.2: whether an Error's form reads a kept operand by a Copy is asked at each publish (PlanRow.KeptCopy), by one door reused across operands and passes.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("T")]
    [InlineData("(T, i32)")]
    [InlineData("[2 of (T, i32)]")]
    [InlineData("Option<T>")]
    [InlineData("Option<(T, Option<i32>)>")]
    public void WarmPublishOfAKeptOperandAllocatesNothing(string type)
    {
        var c = MinimalEmissionTest.Analyze($"func f<T>(x: {type})\n    T is Copy\n    missing(x)\n");
        HirTables.Publish(c);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            HirTables.Publish(c);
        }));
    }

    // The publish found no node without the facts of its Op (HirTables.Broken: a call Op its call, a match, a try and a loop their
    // Pattern plan, an expansion the calls it names), and every parsed node in the tree has an Op, a selected symbol its Res (the prepared
    // slot exactly where the parameter is read in a later default of its function), a jump the target it transfers to, and an evaluated
    // node its completion; every child an Op consumes has its Adjust: a call's argument and receiver the adaptation of the operation of a
    // call that takes them, unless Binding recorded one at the node itself, and a Pattern binding its acquisition; a row states the mode of
    // the target of an operation taking the child, which only such a row states and no shared member's contradicts; the erasure an
    // operation's quality states is the one the column applies (DECISIONS BU-83): an erasing value operation's Source holds exactly one
    // ErasedType node, itself or below its groups, which takes the Erasure, and no other operation's Source holds one; a closure has
    // its environment, signature and substitution, an expansion Op its plan, a requirement call its Contract unless its target is a
    // built-in witness (a Shim), and an Abort or Fail call diverges.
    // SPEC 7.2.3: Res is a read of the symbol (HirTables.ResOf): a parameter's read walks its parents up to its function and no further, so
    // the work of a publish's reads grows with the reads, each bounded by its depth below the function, not with what surrounds the function.
    // PLAN G647 (SPEC 3.4.3): the PlaceShape column's Layers is the exact number of layers a Field's receiver is followed through, past
    // the 16 the count once stopped at and past a byte. The Type is composed in the body, so no Origin is named.
    [Theory]
    [InlineData(17)]
    [InlineData(33)]
    [InlineData(300)]
    public void AReceiversLayersAreCountedExactly(int layers)
    {
        var chain = string.Concat(Enumerable.Range(1, layers - 1).Select(static i => $"    let r{i + 1} = r{i}@ref\n"));
        var c = MinimalEmissionTest.Analyze("struct Node\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\n" +
            "func f() -> i32\n    let n = Node.init(weight: 1)\n    let r1 = n@ref\n" + chain + $"    return r{layers}.weight\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        HirTables.Publish(c);
        var read = Reachable(c.Kotonoha).OfType<MemberAccessKoto>().Last();
        Assert.Equal(layers, HirTables.PlaceOf(read.Left).Layers);
        Assert.Empty(c.BuildMir().Findings);
    }

    [Fact]
    public void AParameterReadWalksOnlyToItsFunction()
    {
        var few = Walked(reads: 40, nesting: 0);
        Assert.Equal(2 * few, Walked(reads: 80, nesting: 0));
        Assert.Equal(few, Walked(reads: 40, nesting: 12));

        static long Walked(int reads, int nesting)
        {
            var text = new System.Text.StringBuilder();
            for (var i = 0; i < nesting; i++)
            {
                text.Append(' ', 4 * i).Append("func outer() -> ()\n");
            }

            var indent = new string(' ', 4 * nesting);
            text.Append(indent).Append("func f(a: i32) -> isize\n").Append(indent).Append("    let t: Array<i32> = ").Append('(', 100).Append('[')
                .AppendJoin(", ", Enumerable.Repeat("a", reads)).Append(']').Append(')', 100).Append('\n').Append(indent).Append("    return t.length\n");
            var c = Compilation.CreateForTest();
            Assert.True(c.Prepare(TargetProfile.Windows.Target));
            c.Kotonoha.AddSource(new SourceDocument("Program.kimi", text.ToString()));
            c.Bind();
            HirTables.Publish(c);
            var work = 0L;
            var found = 0;
            foreach (var node in Reachable(c.Kotonoha))
            {
                if (node is IdentifierNameKoto && HirTables.ResOf(node) == HirRes.Param)
                {
                    Assert.False(Binding.InLaterDefault(node, HirTables.Symbol(node)!, out var walked));
                    (work, found) = (work + walked, found + 1);
                }
            }

            Assert.Equal(reads, found);
            return work;
        }
    }

    // The module's unpublished facts, read through the compilation reading it (PLAN G949 Stage 2 U3, B's U3 ruling 34 (a): a frozen library
    // module has no compilation of its own).
    internal static List<string> Problems(Compilation reader, Kotonoha module)
    {
        var table = module.Syntax;
        var binding = reader.Binding;
        var problems = new List<string>();
        var operations = new Dictionary<Koto, HashSet<HirAdaptation>>(ReferenceEqualityComparer.Instance);
        var modes = new Dictionary<Koto, HashSet<bool>>(ReferenceEqualityComparer.Instance);
        void Expect(Koto source, HirAdaptation adaptation)
        {
            if (!binding.TryGetAdaptation(source, out _))
            {
                (operations.TryGetValue(source, out var set) ? set : operations[source] = []).Add(adaptation);
            }
        }

        void ExpectOperation(Koto source, in BoundArgumentOperation operation)
        {
            var erasing = operation is { Kind: ArgumentOperationKind.Value, Adaptation: ArgumentAdaptation.Erasure };
            var erased = 0;
            for (Koto? group = source; group is not null; group = group is LabeledKoto label ? label.Target : (group as ParenthesizedKoto)?.Operand)
            {
                erased += HirTables.ErasedType(group) is null ? 0 : 1;
            }

            if (Parsed(source) && erased != (erasing ? 1 : 0))
            {
                problems.Add($"{source.CodeContext.SourceDocument?.Path}:{source.Span.Start} {source.Akind} holds {erased} erasures for {operation.Kind}/{operation.Adaptation}");
            }

            Expect(source, erasing && HirTables.ErasedType(source) is not null ? HirAdaptation.Erasure : HirAdjust.Of(operation));
            ExpectMode(source, operation);
        }

        void ExpectMode(Koto source, in BoundArgumentOperation operation)
            => (modes.TryGetValue(source, out var targets) ? targets : modes[source] = []).Add(binding.Exclusive(operation.AdaptedType ?? operation.ParameterType));

        bool Parsed(Koto? node) => node is not null && ReferenceEquals(node.SyntaxOwner, table) && node.SyntaxId <= table.ParsedCount;
        foreach (var node in HirTables.In(table).Broken ?? [])
        {
            problems.Add($"{node.CodeContext.SourceDocument?.Path}:{node.Span.Start} {node.Akind} without the facts of its Op (a broken contract)");
        }

        foreach (var node in Reachable(module))
        {
            // A synthesized node in the tree belongs to the expansion that made it.
            if (!Parsed(node))
            {
                continue;
            }

            var op = HirTables.Op(node);
            var where = $"{node.CodeContext.SourceDocument?.Path}:{node.Span.Start} {node.Akind} {node.StateOf(reader)} {op}";
            if (op == HirOp.Unset)
            {
                problems.Add(where);
            }

            if (op is HirOp.Jump or HirOp.Continue && !HoldsItsTarget((JumpKoto)node))
            {
                problems.Add($"{where} without its target");
            }

            // An evaluated node has its completion, a Never-typed one diverging; a node the builder does not evaluate has none.
            var evaluated = op is not (HirOp.Unset or HirOp.Syntax or HirOp.Body);
            var completion = HirTables.CompletionOf(node);
            if (evaluated == (completion == HirCompletion.Unset) || (evaluated && ReferenceEquals(node.TypeOf(reader), BoundType.Never) && completion != HirCompletion.Diverges))
            {
                problems.Add($"{where} completion {completion}");
            }

            // An evaluated number, a directly signed one included, is one Literal with the value Binding fitted (SPEC 13.5.4), unless it is a
            // fraction that a folded conversion takes.
            if (evaluated && op is not (HirOp.Error or HirOp.Call) && KotoHelper.SignedNumber(node, out _) is { } number &&
                (op != HirOp.Literal || (HirTables.PlanOf(node).Folded is null && (number.IsInteger || node.TypeOf(reader) is { IsFloatingPoint: true }))))
            {
                problems.Add($"{where} without its literal value");
            }

            // An evaluated node and a node used in place have their Place, a stored Field, an explicit follow and a read name a Place, and
            // the layers a consumer follows are layers of the Type, every one of them under a stored Field, an element or a sequence's metadata.
            var place = HirTables.PlaceOf(node);
            var projection = op is HirOp.Field or HirOp.Index || (op == HirOp.PrimitiveOp && node is MemberAccessKoto);
            if ((evaluated || HirTables.AdjustOf(node).Acquire == HirAcquire.None) == (place.Kind == HirPlaceKind.Unset) || !Peel(node.TypeOf(reader), place.Layers, out _) ||
                ((op is HirOp.Field or HirOp.Deref || (op == HirOp.Name && HirTables.ResOf(node) != HirRes.Decl)) && place.Kind == HirPlaceKind.Value) ||
                (projection && node is BinaryKoto { Left: var left } && (!Peel(left.TypeOf(reader), HirTables.PlaceOf(left).Layers, out var projected) || IsLayer(projected))))
            {
                problems.Add($"{where} place {place} of {node.TypeOf(reader)}");
            }

            // The binder of every pair layer a consumer or an explicit follow follows is a binder in scope of the body.
            var layer = node.TypeOf(reader);
            for (var i = 0; i < place.Layers; i++)
            {
                if (TyCtxt.Layer(layer, out layer, out var binder) == HirPlaceKind.PairLayer && !InScope(binding, node, binder))
                {
                    problems.Add($"{where} follows a pair layer of {binder?.Name} out of scope");
                }
            }

            if (op == HirOp.Deref && place.Kind == HirPlaceKind.PairLayer && (TyCtxt.Layer(((BinaryKoto)node).Left.TypeOf(reader), out _, out var followed) != HirPlaceKind.PairLayer || !InScope(binding, node, followed)))
            {
                problems.Add($"{where} follows a pair layer of {followed?.Name} out of scope");
            }

            if (op is HirOp.Unset or HirOp.Error || (op == HirOp.Syntax && node is not FunctionKoto))
            {
                continue;
            }

            if (op is HirOp.Body or HirOp.Closure && !Binders(binding, node).SequenceEqual(Binders(binding, node, own: true)))
            {
                problems.Add($"{where} pair binders");
            }

            if (!ViewsAgree(binding, node, op))
            {
                problems.Add($"{where} views {Binding.FormOf(node)} {BoundEnumConstruction.Of(binding, node)?.Type}");
            }

            if (op == HirOp.Closure && (ClosureDef.Of((FunctionKoto)node) is not { EnvironmentType: { } environment, Signature: not null } || reader.Types.SubstOfClosure(environment) is null))
            {
                problems.Add($"{where} without its closure definition");
            }

            // An index names its key resolution, which reads the evaluated receiver, and a user or view selection its selected call; an update
            // of a Property with an accessor its setter, which takes the computed value.
            var expansion = ExpansionPlan.Of(binding, node);
            var written = (node as BinaryKoto)?.Left ?? (node as UnaryKoto)?.Operand;
            var updated = written is null ? null : Designated(binding, written); // The Property Binding designates.
            if ((expansion is null) == (op is HirOp.For or HirOp.Try or HirOp.Interpolation or HirOp.DictionaryLiteral or HirOp.CompoundAssign or HirOp.Index || (op == HirOp.Call && node is IndexKoto)) ||
                (op == HirOp.Range && CallPlan.Of(binding, node) is not null) ||
                (node is IndexKoto && ((op == HirOp.Call) == (expansion?.Second is null) || (expansion?.First is not null) != (op == HirOp.Index && CallPlan.Of(binding, node) is not null))) ||
                (op == HirOp.CompoundAssign && HirTables.Op(updated!) == HirOp.Call && updated is not IndexKoto && expansion?.Second is null))
            {
                problems.Add($"{where} expansion {expansion}");
            }

            foreach (var child in Consumed(binding, node, op))
            {
                if (Parsed(child) && HirTables.AdjustOf(child!).Acquire == HirAcquire.Unset)
                {
                    problems.Add($"{where} consumes {child!.Akind}@{child.Span.Start} without its Adjust");
                }
            }

            for (var i = 0; CallPlan.Of(binding, node, i) is { } call; i++)
            {
                var disposition = call.Kind == CalleeKind.Value ? default : call.Target.Definition;
                if ((call.Kind == CalleeKind.Requirement && call.RequirementContract is null && disposition.Kind != DispositionKind.Shim) ||
                    (disposition.Id is IntrinsicId.Abort or IntrinsicId.Fail && !ReferenceEquals(call.ReturnType, BoundType.Never)) ||
                    (call.Kind != CalleeKind.Value && call.Target.Declaration is FunctionKoto view && HirTables.Accessor(view)?.Declaration is { Body: not null } accessor && !ReferenceEquals(call.Target, CallPlan.Accessor(binding, accessor))))
                {
                    problems.Add($"{where} calls {call.Target.Name} without its Contract, as {disposition} or not as its accessor");
                }

                foreach (ref readonly var omitted in call.DefaultArguments)
                {
                    var declaration = DefaultDecl.Of(omitted);
                    if (!ReferenceEquals(declaration.Function, call.Target.Declaration) || !ReferenceEquals(declaration.Expression, omitted.Expression) || HirTables.Op(omitted.Expression) is HirOp.Unset or HirOp.Error or HirOp.Syntax ||
                        !ReferenceEquals(reader.Types.Apply(declaration.Parameter(declaration.Index), reader.Types.SubstOf(call)!).Type, omitted.ParameterType))
                    {
                        problems.Add($"{where} omits {omitted.Parameter.Name} without its default declaration");
                    }
                }

                // A value call's receiver operation takes its Source: a reference callee's acquisition or a payload's (PLAN D-888).
                if ((call.Kind == CalleeKind.Value ? call.ReceiverOperation.Source : call.Receiver) is { } receiver)
                {
                    ExpectOperation(receiver, call.ReceiverOperation);
                }

                foreach (var argument in call.ArgumentOperations)
                {
                    if (argument.Source is { } source)
                    {
                        ExpectOperation(source, argument);
                    }
                }
            }

            if (BoundEnumConstruction.Of(binding, node) is { } construction)
            {
                foreach (ref readonly var payload in construction.PayloadOperations)
                {
                    ExpectMode(payload.Source!, payload);
                }
            }

            if (node is MatchKoto match && binding.TryGetMatch(match, out var plan))
            {
                foreach (var position in plan!.Positions)
                {
                    if (position.Kind == BoundPatternKind.Binding && Parsed(position.Source) && HirTables.AdjustOf(position.Source) != HirAdjust.Of(position.Acquisition, position.AccessMode))
                    {
                        problems.Add($"{where} binds {position.Source.Span.Start} {position.Acquisition} as {HirTables.AdjustOf(position.Source)}");
                    }
                }
            }
        }

        foreach (var node in Reachable(module))
        {
            // A $tryWrite's writer is the one operation a test cannot name here: its macro's formatting plan keeps it.
            if (Parsed(node) && HirTables.AdjustOf(node) is { ExclusiveMode: true } stated && ((!modes.ContainsKey(node) && node.Parent is not { Parent: MacroKoto }) || stated.Adaptation is HirAdaptation.SharedBorrow or HirAdaptation.ReferentRead))
            {
                problems.Add($"{node.CodeContext.SourceDocument?.Path}:{node.Span.Start} {node.Akind} states a mode no operation gave it: {stated}");
            }
        }

        foreach (var (source, targets) in modes)
        {
            if (Parsed(source) && HirTables.Op(source) != HirOp.Error && HirTables.AdjustOf(source) is var adjust && !targets.Contains(adjust.ExclusiveMode))
            {
                problems.Add($"{source.CodeContext.SourceDocument?.Path}:{source.Span.Start} {source.Akind} takes {adjust} for a target's mode {string.Join(',', targets)}");
            }
        }

        foreach (var (source, adaptations) in operations)
        {
            if (Parsed(source) && !adaptations.Contains(HirTables.AdjustOf(source).Adaptation))
            {
                problems.Add($"{source.CodeContext.SourceDocument?.Path}:{source.Span.Start} {source.Akind} takes {HirTables.AdjustOf(source)} for {string.Join(',', adaptations)}");
            }
        }

        return problems;
    }

    // The HIR contract of a published Jump or Continue (ARCH "Binding facts for MIR"): its row holds the target it may go to, and a null
    // row is a transfer at which Binding publishes InvalidJumpTarget_Kd or DiscardedTransferTarget_Kd.
    internal static bool HoldsItsTarget(JumpKoto jump)
    {
        if (HirTables.JumpTarget(jump) is { } row)
        {
            return ReferenceEquals(row, Binding.TransferTarget(jump));
        }

        return CompilationTestHelper.BindingErrors(jump.CodeContext.Compilation)
            .Any(x => x.Span == jump.Span && x.Code is nameof(Kimi.DiagnosticCode.InvalidJumpTarget_Kd) or nameof(Kimi.DiagnosticCode.DiscardedTransferTarget_Kd));
    }

    internal static bool IsWithin(Koto node, Koto ancestor)
    {
        for (Koto? current = node; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    internal static List<Koto> Reachable(Kotonoha module)
    {
        var nodes = new List<Koto>();
        var collector = new Collector(nodes);
        collector.Visit(module.RootKoto);
        return nodes;
    }

    // Reads R3 U1's lookup views at every node, as the MIR builder does: each layer's binder, an enum construction, a built-in form, an
    // accessor's executing function and every parameter of a body; the count of the facts found.
    private static int ReadViews(Binding binding, Koto[] nodes)
    {
        var found = 0;
        foreach (var node in nodes)
        {
            var type = HirTables.TypeOf(node);
            for (var i = 0; i < HirTables.PlaceOf(node).Layers; i++)
            {
                found += TyCtxt.Layer(type, out type, out var binder) == HirPlaceKind.PairLayer && binder is not null ? 1 : 0;
            }

            found += (BoundEnumConstruction.Of(binding, node) is null ? 0 : 1) + (int)Binding.FormOf(node);
            var function = node is PropertyAccessorKoto accessor && HirTables.Op(node) == HirOp.Body ? CallPlan.Accessor(binding, accessor)
                : node is FunctionKoto && HirTables.Op(node) is HirOp.Body or HirOp.Closure ? HirTables.Symbol(node) : null;
            for (var i = -1; function is not null && i < ((FunctionKoto)function.Declaration).Parameters.Count; i++)
            {
                found += CallPlan.Parameter(binding, function, i) is null ? 0 : 1;
            }
        }

        return found;
    }

    // The children an Op consumes (SPEC 3.5, 10.2, 15.1.6): its own operands, conditions, Subject, initializer, result or jump operand,
    // then each call's receiver, value callee and arguments, and an enum Case's payloads.
    private static IEnumerable<Koto?> Consumed(Binding binding, Koto node, HirOp op)
    {
        IEnumerable<Koto?> own = (node, op) switch
        {
            (FunctionKoto function, _) => function.Parameters.Select(static x => x.DefaultValue).Append(op is HirOp.Body or HirOp.Closure ? Result(function.ExpressionBody) : null),
            (PropertyAccessorKoto accessor, HirOp.Body) => [Result(accessor.Body)],
            (PropertyKoto property, HirOp.Body) => [property.InitializerKoto],
            (VariableKoto variable, HirOp.Let) => [variable.InitializerKoto],
            (CodeBlockKoto block, HirOp.Block) => [Result(block.TrailingExpression)],
            (BlockExpressionKoto scoped, HirOp.Do) => [Result(scoped.Body)],
            (LabeledKoto label, HirOp.Group) => [label.Target],
            (MemberAccessKoto member, HirOp.Field or HirOp.PrimitiveOp) => [member.Left],
            (BinaryKoto binary, HirOp.Group or HirOp.Borrow or HirOp.Deref or HirOp.Convert or HirOp.RuntimeTypeTest) => [binary.Left],
            (BinaryKoto binary, HirOp.Index or HirOp.Assign or HirOp.CompoundAssign or HirOp.PrimitiveOp or HirOp.Logical) => [binary.Left, binary.Right],
            (UnaryKoto unary, HirOp.Group or HirOp.Deref or HirOp.PrimitiveOp or HirOp.Range or HirOp.CompoundAssign) => [unary.Operand],
            (RangeKoto range, HirOp.Range) => [range.Start, range.End],
            (TupleLiteralKoto tuple, _) => tuple.Elements,
            (ArrayLiteralKoto array, _) => array.Elements,
            (DictionaryLiteralKoto dictionary, _) => dictionary.Entries.SelectMany(static x => new[] { x.Key, x.Value }),
            (JumpKoto jump, HirOp.Jump) => [jump.Expression],
            (IfKoto conditional, _) => conditional.Branches.SelectMany(static x => new[] { x.Condition, Result(x.Body) }).Append(Result(conditional.ElseBody)),
            (WhileKoto loop, _) => [loop.Condition],
            (RequireKoto require, _) => [require.Condition],
            (TestVerificationKoto verification, _) => [verification.Condition, verification.Message],
            (DiscardKoto discard, _) => [discard.Operand],
            (MatchKoto match, _) => match.Arms.SelectMany(static x => new[] { x.Guard, Result(x.Body) }).Prepend(match.Expression),
            (ForKoto loop, HirOp.For) => loop.Bindings.Prepend(loop.Iterable),
            (MacroKoto macro, HirOp.Interpolation) => [((InvocationKoto)macro.Operand).ArgumentNodes[0]],
            _ => [],
        };

        var calls = Enumerable.Range(0, int.MaxValue).Select(x => CallPlan.Of(binding, node, x)).TakeWhile(static x => x is not null)
            .SelectMany(static x => x!.ArgumentOperations.ToArray().Select(static y => y.Source).Prepend(x.Kind == CalleeKind.Value ? x.CalleeValue : x.Receiver));
        var payloads = op == HirOp.Aggregate && binding.TryGetEnumConstruction(node, out var construction)
            ? construction!.PayloadOperations.ToArray().Select(static x => x.Source) : [];
        return own.Concat(calls).Concat(payloads);

        // A body or operand that supplies its construct's value.
        static Koto? Result(Koto? source) => source is not null && Binding.IsValueContext(source) ? source : null;
    }

    // The node a node stands for through its published groups, each consuming its one operand (SPEC 3.4: a parenthesized Place is its
    // operand's), as MIR reads it.
    private static Koto Designated(Binding binding, Koto node)
        => HirTables.Op(node) == HirOp.Group ? Designated(binding, Consumed(binding, node, HirOp.Group).First()!) : node;

    // R3 U1's views at an evaluated node or a body: an enum Case value has its construction; a sequence's metadata its member, of the Type
    // that member has, and no other node a built-in form; an accessor's executing
    // function its result and its receiver and input; a parameter read the function's own parameter; an implicit constructor its receiver,
    // which every Field's initializer initializes, and its base call exactly where the structure has a base (SPEC 6.3.6).
    private static bool ViewsAgree(Binding binding, Koto node, HirOp op)
    {
        var construction = BoundEnumConstruction.Of(binding, node);
        var type = binding.Semantics.TypeOf(node); // The reader's facts (a frozen library node has no compilation of its own; U3).
        var form = Binding.FormOf(node);
        var agree = (construction is not null) == (op == HirOp.Aggregate && node is not (TupleLiteralKoto or ArrayLiteralKoto)) &&
            (construction is null || ReferenceEquals(construction.Type, type)) &&
            (op == HirOp.PrimitiveOp && node is MemberAccessKoto) == form is BuiltinForm.Length or BuiltinForm.IsEmpty or BuiltinForm.Indices or BuiltinForm.Capacity &&
            form switch
            {
                BuiltinForm.Indices => type?.Symbol?.LibraryDeclaration == KimiDeclarationId.ResolvedRange,
                BuiltinForm.IsEmpty => ReferenceEquals(type, BoundType.Boolean),
                BuiltinForm.Length or BuiltinForm.Capacity => ReferenceEquals(type, BoundType.ISize),
                _ => true,
            };

        if (op == HirOp.Name && HirTables.ResOf(node) is HirRes.Param or HirRes.PreparedParam)
        {
            Koto? callable = node.Parent;
            while (callable is not (null or FunctionKoto or PropertyAccessorKoto))
            {
                callable = callable.Parent;
            }

            var function = callable is PropertyAccessorKoto accessor ? CallPlan.Accessor(binding, accessor) : callable is null ? null : binding.Semantics.SymbolOf(callable);
            agree &= function is not null && Enumerable.Range(-1, ((FunctionKoto)function.Declaration).Parameters.Count + 1).Any(x => ReferenceEquals(CallPlan.Parameter(binding, function, x), binding.Semantics.SymbolOf(node)));
        }

        if (node is PropertyAccessorKoto { } syntax && op == HirOp.Body)
        {
            var executing = CallPlan.Accessor(binding, syntax);
            var bound = Binding.Accessor(syntax);
            var parameters = new[] { bound.Receiver, bound.Input }.Where(static x => x is not null).ToArray();
            agree &= ReferenceEquals(executing.Type, bound.Result) && ((FunctionKoto)executing.Declaration).Parameters.Count == parameters.Length &&
                parameters.Select((x, i) => ReferenceEquals(CallPlan.Parameter(binding, executing, i)?.Type, x)).All(static x => x);
        }

        if (node is FunctionKoto { IsConstructor: true } constructor && op == HirOp.Body)
        {
            var self = AdtDef.ReceiverType(binding, constructor);
            agree &= self is not null && ReferenceEquals(CallPlan.Parameter(binding, binding.Semantics.SymbolOf(constructor)!, -1)?.Type, self);
            agree &= !constructor.IsImplicitConstructor || (constructor.Parameters.Count == 0 && (AdtDef.Base(binding.Types, self!) is null) == (constructor.BaseInitializer is null) &&
                (constructor.BaseInitializer is null || CallPlan.Of(binding, constructor.BaseInitializer) is not null) &&
                Enumerable.Range(0, AdtDef.Count(self!)).All(x => AdtDef.Field(self!, x).InitializerKoto is { } initializer && HirTables.Op(initializer) is not (HirOp.Unset or HirOp.Syntax or HirOp.Error)));
        }

        return agree;
    }

    // Whether a pair binder is in scope of the body whose evaluation a node is part of.
    private static bool InScope(Binding binding, Koto node, BindingSymbol? binder)
    {
        Koto? body = node;
        while (body is not null && HirTables.Op(body) is not (HirOp.Body or HirOp.Closure))
        {
            body = body.Parent;
        }

        return body is not null && Binders(binding, body).Any(x => ReferenceEquals(x.Target, binder));
    }

    // The pair binders in scope of a body, as published or as Binding collects them for its own analyses.
    private static List<PairBinder> Binders(Binding binding, Koto body, bool own = false)
    {
        var binders = new List<PairBinder>();
        if (own)
        {
            binding.PairBinders(body, binders);
        }
        else
        {
            PairBinder.Collect(binding, body, binders);
        }

        return binders;
    }

    // SPEC 3.4.3, 13.5.5: a reference, object handle or pair layer, which selection follows implicitly.
    private static bool IsLayer(BoundType? type) => TyCtxt.Layer(type, out _, out _) != HirPlaceKind.Value;

    private static bool Peel(BoundType? type, int layers, out BoundType? result)
    {
        for (; layers > 0 && TyCtxt.Layer(type, out var below, out _) != HirPlaceKind.Value; layers--)
        {
            type = below;
        }

        result = type;
        return layers == 0;
    }

    private sealed class Collector(List<Koto> nodes) : KotoVisitor
    {
        public override void Visit(Koto node)
        {
            nodes.Add(node);
            base.Visit(node);
        }
    }
}
