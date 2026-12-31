// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the indexed storage of one MIR body and its projection chains.
// Input: the forms the builder appends (MirForms.cs) to a body it began (Reset), or a built body stored (Store); a projection's
// reader's TyCtxt, which a part's Type reads (Project, Selects), never kept. Output: reusable arrays
// of locals, blocks, statements and associated records, a stored body's grown only to exactly the rows stored in it; the validator's
// verdict (HasFinding), which only MirValidator writes; no consumer reads a body that has one (DECISIONS R5-M183); and whether a
// construction record lies in it (HasConstructionRecord), which only the builder's record path writes (R5-M183's GR-1a line).
// References use body-local indices; projection chains are interned while a body is built and Selects owns their rule.
// Must not resolve syntax or introduce a parallel representation for the same body; a stored body is read, never appended to.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

/// <summary>The MIR of one body (plan 5.4): struct arrays that the builder appends to (<see cref="AddLocal"/>, <see cref="AddBlock"/>,
/// <see cref="Push"/>, <see cref="Terminate"/>, <see cref="AddOperand"/>, <see cref="Const"/>, <see cref="Project"/>,
/// <see cref="AddMustNotComplete"/> and the other adders)
/// and that a reset keeps; <see cref="MirProgram"/> builds each body in one such body and stores it in a pooled one (<see cref="Store"/>),
/// so a pooled body is grown only to exactly the rows stored in it and one rebuilt to no larger size allocates nothing.</summary>
internal sealed class MirBody
{
    private static readonly MirTerminator Unterminated = new(MirTerminatorKind.Goto, default);
    private Dictionary<MirProjection, int>? projectionIds; // Created at the first projection interned, so a stored body has none.
    private Dictionary<MirConst, int>? constIds; // Created at the first constant interned, so a stored body has none.
    private MirLocal[] locals = [];
    private MirBlock[] blocks = [];
    private MirStatement[] statements = [];
    private MirOperand[] operands = [];
    private MirSwitchCase[] cases = [];
    private MirConst[] consts = [];
    private MirProjection[] projections = [];
    private MirScope[] scopes = [];
    private MirStatic[] statics = [];
    private MirOpaque[] opaques = [];
    private MirPlace[] opaqueUses = [];
    private MirMustNotComplete[] ends = [];
    private SourceRef[] guessedSites = [];
    private int localCount;
    private int blockCount;
    private int statementCount;
    private int operandCount;
    private int caseCount;
    private int constCount;
    private int projectionCount;
    private int scopeCount;
    private int staticCount;
    private int opaqueCount;
    private int opaqueUseCount;
    private int endCount;
    private int guessedSiteCount;

    internal MirDefKey Key { get; private set; }

    /// <summary>Gets or sets the body's ordinal in its program (<see cref="MirProgram.Body"/>), set where the program begins it.</summary>
    internal int Ordinal { get; set; }

    /// <summary>Gets the syntax of the body, where a finding without a statement is located.</summary>
    internal SourceRef Source { get; private set; }

    /// <summary>Gets the pair binders in scope of the body (<see cref="PairBinder.Collect"/>), which PairLayer and PairAcquire name by index.</summary>
    internal List<PairBinder> Binders { get; } = [];

    internal ReadOnlySpan<MirLocal> Locals => this.locals.AsSpan(0, this.localCount);

    internal ReadOnlySpan<MirBlock> Blocks => this.blocks.AsSpan(0, this.blockCount);

    internal ReadOnlySpan<MirStatement> Statements => this.statements.AsSpan(0, this.statementCount);

    internal ReadOnlySpan<MirOperand> Operands => this.operands.AsSpan(0, this.operandCount);

    internal ReadOnlySpan<MirSwitchCase> Cases => this.cases.AsSpan(0, this.caseCount);

    /// <summary>Gets the number of the body's CaseSwitch terminators, which <see cref="Terminate"/>, their one writer, counts: a body
    /// without one has the same blocks in every view.</summary>
    internal int CaseSwitches { get; private set; }

    internal ReadOnlySpan<MirConst> Consts => this.consts.AsSpan(0, this.constCount);

    internal ReadOnlySpan<MirProjection> Projections => this.projections.AsSpan(0, this.projectionCount);

    internal ReadOnlySpan<MirScope> Scopes => this.scopes.AsSpan(0, this.scopeCount);

    internal ReadOnlySpan<MirStatic> Statics => this.statics.AsSpan(0, this.staticCount);

    internal ReadOnlySpan<MirOpaque> OpaqueSites => this.opaques.AsSpan(0, this.opaqueCount);

    internal ReadOnlySpan<MirPlace> OpaqueUses => this.opaqueUses.AsSpan(0, this.opaqueUseCount);

    /// <summary>Gets the failure bodies of the requires built in this body, each added where its require is finished, so one inside
    /// another's failure body precedes it; a default copy has none, A3 judges its template (SPEC 7.2.3).</summary>
    internal ReadOnlySpan<MirMustNotComplete> MustNotComplete => this.ends.AsSpan(0, this.endCount);

    /// <summary>Gets the sites the MustNotComplete rows' ranges name: the nodes Binding guessed a failure body's completion rests on.</summary>
    internal ReadOnlySpan<SourceRef> GuessedSites => this.guessedSites.AsSpan(0, this.guessedSiteCount);

    /// <summary>Gets a value indicating whether a value of the body is Opaque: an error or Unsupported form replaced it.</summary>
    internal bool HasOpaque => this.opaqueCount > 0;

    /// <summary>Gets or sets a value indicating whether the validator found a broken contract located in the body (MirValidator, its one
    /// writer; tests inject it), so that no consumer reads it (DECISIONS R5-M183).</summary>
    internal bool HasFinding { get; set; }

    /// <summary>Gets or sets a value indicating whether a construction record lies in the body: the builder's one record path of the body
    /// it builds (MirBuilder.Record) is its one writer, and it is read-only after build (DECISIONS R5-M183, GR-1a). The analyses read the
    /// body, unlike one with <see cref="HasFinding"/>; a record made without a body in hand (a module's broken HIR contract, a collection
    /// record) marks none.</summary>
    internal bool HasConstructionRecord { get; set; }

    /// <summary>Gets whether a move-path step selects a part of a value of a Type, and the part's Type: the arms of <see cref="Selects"/>
    /// that read no fact of a body: a Field, a base, a fixed array's element at a constant position and a Case's payload (the direct parts
    /// a level of <see cref="MirDropTable"/>'s walk names).</summary>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type of the value.</param>
    /// <param name="kind">The step.</param>
    /// <param name="arg">Its argument.</param>
    /// <param name="part">The part's Type: null when the Type does not have the part, or for a stored Field whose own slot failed (Binding's
    /// failed slot, BU-234: <see cref="AdtDef.FieldSlotFailed"/>), a part it has, of no Type. A struct part past IMPL A.4's height or
    /// one that does not substitute (<see cref="AdtDef.FieldType"/> null, its slot typed) is no part.</param>
    /// <returns>Whether the Type has the part.</returns>
    internal static bool SelectsPart(TyCtxt types, BoundType? type, MirProjectionKind kind, int arg, out BoundType? part)
    {
        part = null;
        switch (kind)
        {
            case MirProjectionKind.Field when type?.Kind is BoundTypeKind.Tuple or BoundTypeKind.Closure:
                part = (uint)arg < (uint)type.Components.Count ? type.Components[arg] : null;
                break;
            case MirProjectionKind.Field when AdtDef.IsStruct(type) && (uint)arg < (uint)AdtDef.Count(type!):
                part = AdtDef.FieldType(types, type!, arg);
                return part is not null || AdtDef.FieldSlotFailed(type!, arg);
            case MirProjectionKind.Base:
                for (var depth = arg; depth > 0 && type is not null; depth--)
                {
                    type = AdtDef.Base(types, type);
                }

                part = arg > 0 ? type : null;
                break;
            case MirProjectionKind.ConstIndex:
                part = type is { Kind: BoundTypeKind.FixedArray, LengthExpression: null } && arg >= 0 && arg < type.Length ? type.Components[0] : null;
                break;
            case MirProjectionKind.Downcast:
                part = type is not null && AdtDef.CaseTypes(types, type) is { } payloads && (uint)arg < (uint)payloads.Length ? payloads[arg] : null;
                break;
        }

        return part is not null;
    }

    /// <summary>Gets the subject of a finding or problem at a location: the syntax its source names, else the body's.</summary>
    /// <param name="source">The source of a statement, a terminator or a local.</param>
    /// <returns>The syntax.</returns>
    internal SourceRef Subject(in SourceInfo source) => source.Syntax.Id != 0 ? source.Syntax : this.Source;

    /// <summary>Gets the Inlined scope a scope lies in, itself included: the inline default copy whose source is its call (DECISIONS
    /// R4-M69).</summary>
    /// <param name="scope">A scope of the body.</param>
    /// <returns>The innermost Inlined scope enclosing it, or -1 when it lies in none.</returns>
    internal int Inlining(int scope) => this.Enclosing(scope, MirScopeKind.Inlined);

    /// <summary>Gets the scope of a kind a scope lies in, itself included: an Inlined scope's copy (<see cref="Inlining"/>), a Deferred
    /// scope's defer body (SPEC 16.1).</summary>
    /// <param name="scope">A scope of the body.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>The innermost scope of the kind enclosing it, or -1 when it lies in none.</returns>
    internal int Enclosing(int scope, MirScopeKind kind)
    {
        while (scope >= 0 && this.scopes[scope].Kind != kind)
        {
            scope = this.scopes[scope].Outer;
        }

        return scope;
    }

    /// <summary>Gets the innermost scope enclosing two scopes, either included: a scope's Outer precedes it, scope 0 enclosing every
    /// scope (MirValidator), so the later of two scopes is never the other's Outer.</summary>
    /// <param name="left">A scope of the body.</param>
    /// <param name="right">Another scope of the body.</param>
    /// <returns>Their innermost common scope.</returns>
    internal int Common(int left, int right)
    {
        while (left != right)
        {
            (left, right) = left > right ? (this.scopes[left].Outer, right) : (left, this.scopes[right].Outer);
        }

        return left;
    }

    /// <summary>Gets the omitting call of the outermost inline default copy a scope lies in: the source of the outermost Inlined scope
    /// enclosing it, the call in this body's own source (SPEC 15.6, 23.1.1; DECISIONS R4-M97).</summary>
    /// <param name="scope">A scope of the body.</param>
    /// <returns>The call, or null when the scope lies in no copy.</returns>
    internal SourceRef? OmittingCall(int scope)
    {
        SourceRef? call = null;
        for (var copy = this.Inlining(scope); copy >= 0; copy = this.Inlining(this.scopes[copy].Outer))
        {
            call = this.scopes[copy].Source;
        }

        return call;
    }

    /// <summary>Gets the construction a Places Call inserts into (PLAN G442): the Place that its first operand, a whole temp, borrows
    /// exclusively in the Call's block, the one reading of that contract (MirValidator's Placed).</summary>
    /// <param name="block">The block a Places Call ends, its operand range valid.</param>
    /// <returns>The construction, or null when the block does not form that borrow.</returns>
    internal MirPlace? Construction(int block)
    {
        ref readonly var data = ref this.blocks[block];
        for (var i = data.Count - 1; i >= 0 && data.Terminator.Count > 0; i--)
        {
            ref readonly var statement = ref this.statements[data.Start + i];
            if (statement.Kind == MirStatementKind.Assign && statement.Place == this.operands[data.Terminator.Start].Place)
            {
                var exclusive = (MirRefKind)statement.Rvalue.Op is MirRefKind.Uniq or MirRefKind.TwoPhaseUniq;
                return statement.Rvalue.Kind == MirRvalueKind.Ref && exclusive ? statement.Rvalue.Place : null;
            }
        }

        return null;
    }

    /// <summary>Gets the Type of a Place: its last projection's, or its root's.</summary>
    /// <param name="place">A Place of the body.</param>
    /// <returns>The Type, or null when a projection is not admitted or its root is of no Type (Binding's failed slot, <see cref="MirLocal"/>).</returns>
    internal BoundType? TypeOf(MirPlace place)
    {
        if (place.Projection != 0)
        {
            return this.projections[place.Projection].Type;
        }

        return place.Root >= 0 ? this.locals[place.Root].Type : this.statics[~place.Root].Type;
    }

    /// <summary>Gets whether a Place of a Type admits a projection, and the Type it selects (plan 5.4): the one projection rule, which the
    /// builder interns projections by (<see cref="Project"/>, through <see cref="ProjectedType"/>) and the validator checks them against;
    /// the part as the body's scope makes it (SPEC 8.2.3, <see cref="MirTypes.Premised"/>), the one point a projection's Type enters a Place.</summary>
    /// <param name="types">The reader's Type context, whose instances' stored Types a part's Type reads.</param>
    /// <param name="type">The Type of the Place projected.</param>
    /// <param name="kind">The projection.</param>
    /// <param name="arg">Its argument.</param>
    /// <param name="part">The selected Type: null when the Type does not admit the projection, or for a stored Field whose own slot failed
    /// (<see cref="SelectsPart"/>), a step it admits, of no Type.</param>
    /// <returns>Whether the Type admits the projection.</returns>
    internal bool Selects(TyCtxt types, BoundType? type, MirProjectionKind kind, int arg, out BoundType? part)
    {
        var slot = false; // SelectsPart's answer, which admits a stored Field whose own slot failed, a part of no Type.
        switch (kind)
        {
            case MirProjectionKind.Deref or MirProjectionKind.PairLayer:
                // TyCtxt.Layer: a pair layer (its binder TyCtxt.PairBinder's) and a reference or object handle have their target below
                // them; a raw pointer is followed only explicitly (SPEC 5.4).
                var layer = TyCtxt.Layer(type, out var below, out _);
                if (kind == MirProjectionKind.PairLayer)
                {
                    part = layer == HirPlaceKind.PairLayer && this.Binds(arg, TyCtxt.PairBinder(type)) ? below : null;
                }
                else
                {
                    part = layer switch
                    {
                        HirPlaceKind.Deref => below,
                        _ when type is { IsPointer: true, Components: [var pointee] } => pointee,
                        _ => null,
                    };
                }

                break;
            case MirProjectionKind.Index:
                part = type?.Kind is BoundTypeKind.Array or BoundTypeKind.Slice or BoundTypeKind.FixedArray && (uint)arg < (uint)this.localCount &&
                    ReferenceEquals(this.locals[arg].Type, BoundType.ISize) ? type.Components[0] : null;
                break;
            default:
                slot = SelectsPart(types, type, kind, arg, out part);
                break;
        }

        part = MirTypes.Premised(types, this, part);
        return slot || part is not null;
    }

    /// <summary>Gets the Type a projection selects from a Place of a Type, <see cref="Selects"/>' answer for a reader that takes none as
    /// no part (no part to drop, a Type that agrees with any).</summary>
    /// <param name="types">The reader's Type context, whose instances' stored Types a part's Type reads.</param>
    /// <param name="type">The Type of the Place projected.</param>
    /// <param name="kind">The projection.</param>
    /// <param name="arg">Its argument.</param>
    /// <returns>The selected Type, or null when the Type does not admit the projection or selects a part of no Type.</returns>
    internal BoundType? ProjectedType(TyCtxt types, BoundType? type, MirProjectionKind kind, int arg)
        => this.Selects(types, type, kind, arg, out var part) ? part : null;

    /// <summary>Gets whether a binder of the body, which a PairLayer or PairAcquire names, is the pair layer's binder (<see cref="TyCtxt.PairBinder"/>).</summary>
    /// <param name="binder">The index in <see cref="Binders"/>.</param>
    /// <param name="target">The pair layer's binder.</param>
    /// <returns>Whether the index names that binder.</returns>
    internal bool Binds(int binder, BindingSymbol? target) => target is not null && (uint)binder < (uint)this.Binders.Count &&
        ReferenceEquals(this.Binders[binder].Target, target);

    /// <summary>Starts the body over for a definition: every table empty but the body's scope and the empty projection chain, no finding
    /// and no record.</summary>
    /// <param name="key">The definition.</param>
    /// <param name="source">The body's syntax.</param>
    internal void Reset(MirDefKey key, SourceRef source)
    {
        (this.Key, this.Source, this.HasFinding, this.HasConstructionRecord, this.CaseSwitches) = (key, source, false, false, 0);
        this.localCount = this.blockCount = this.statementCount = this.operandCount = this.caseCount = this.constCount = 0;
        this.projectionCount = this.scopeCount = this.staticCount = this.opaqueCount = this.opaqueUseCount = this.endCount = this.guessedSiteCount = 0;
        this.projectionIds?.Clear();
        this.constIds?.Clear();
        this.Binders.Clear();
        Add(ref this.projections, ref this.projectionCount, default);
        Add(ref this.scopes, ref this.scopeCount, new MirScope(-1, MirScopeKind.Lexical, source));
    }

    /// <summary>Stores a built body in this one, its definition, ordinal, verdicts, binders and tables: each table in this body's array
    /// where that holds the rows, else in a new array of exactly their count; the built body's interning stays with it.</summary>
    /// <param name="built">The body built.</param>
    internal void Store(MirBody built)
    {
        (this.Key, this.Source, this.Ordinal, this.HasFinding, this.HasConstructionRecord, this.CaseSwitches) =
            (built.Key, built.Source, built.Ordinal, built.HasFinding, built.HasConstructionRecord, built.CaseSwitches);
        this.Binders.Clear();
        this.Binders.AddRange(built.Binders);
        this.localCount = Store(ref this.locals, built.Locals);
        this.blockCount = Store(ref this.blocks, built.Blocks);
        this.statementCount = Store(ref this.statements, built.Statements);
        this.operandCount = Store(ref this.operands, built.Operands);
        this.caseCount = Store(ref this.cases, built.Cases);
        this.constCount = Store(ref this.consts, built.Consts);
        this.projectionCount = Store(ref this.projections, built.Projections);
        this.scopeCount = Store(ref this.scopes, built.Scopes);
        this.staticCount = Store(ref this.statics, built.Statics);
        this.opaqueCount = Store(ref this.opaques, built.OpaqueSites);
        this.opaqueUseCount = Store(ref this.opaqueUses, built.OpaqueUses);
        this.endCount = Store(ref this.ends, built.MustNotComplete);
        this.guessedSiteCount = Store(ref this.guessedSites, built.GuessedSites);
    }

    // SPEC 8.2.3: a local's Type is the Type the body's scope makes it (MirTypes.Premised), the one point a local's Type enters a Place.
    internal int AddLocal(TyCtxt types, in MirLocal local)
        => Add(ref this.locals, ref this.localCount, local with { Type = MirTypes.Premised(types, this, local.Type) });

    // Notes the callable that a call gives in a temp of the Type asked for (MirLocal.Given).
    internal void Give(int temp, BoundType? callable) => this.locals[temp] = this.locals[temp] with { Given = callable };

    internal int AddBlock() => Add(ref this.blocks, ref this.blockCount, new MirBlock(this.statementCount, 0, Unterminated));

    /// <summary>Appends a statement to a block, which must be empty or the block a statement was appended to last.</summary>
    /// <param name="block">The block.</param>
    /// <param name="statement">The statement.</param>
    internal void Push(int block, in MirStatement statement)
    {
        ref var target = ref this.blocks[block];
        if (target.Count == 0)
        {
            target.Start = this.statementCount;
        }
        else if (target.Start + target.Count != this.statementCount)
        {
            throw new InvalidOperationException("A MIR block's statements are appended together.");
        }

        Add(ref this.statements, ref this.statementCount, statement);
        target.Count++;
    }

    internal void Terminate(int block, in MirTerminator terminator)
    {
        this.CaseSwitches += (terminator.Kind == MirTerminatorKind.CaseSwitch ? 1 : 0) -
            (this.blocks[block].Terminator.Kind == MirTerminatorKind.CaseSwitch ? 1 : 0);
        this.blocks[block].Terminator = terminator;
    }

    internal int AddOperand(in MirOperand operand) => Add(ref this.operands, ref this.operandCount, operand);

    internal int AddCase(long value, int target) => Add(ref this.cases, ref this.caseCount, new MirSwitchCase(value, target));

    internal int AddScope(int outer, MirScopeKind kind, SourceRef source) => Add(ref this.scopes, ref this.scopeCount, new MirScope(outer, kind, source));

    /// <summary>Gets the id of a constant, interning it.</summary>
    /// <param name="constant">The constant.</param>
    /// <returns>The id the body's equal constants share.</returns>
    internal int Const(in MirConst constant)
    {
        ref var id = ref CollectionsMarshal.GetValueRefOrAddDefault(this.constIds ??= new(), constant, out var exists);
        if (!exists)
        {
            id = Add(ref this.consts, ref this.constCount, constant);
        }

        return id;
    }

    /// <summary>Gets a Place extended by one projection, interning the chain with the Type <see cref="ProjectedType"/> gives it.</summary>
    /// <param name="types">The reader's Type context, whose instances' stored Types a part's Type reads.</param>
    /// <param name="place">The Place.</param>
    /// <param name="kind">The projection.</param>
    /// <param name="arg">Its argument.</param>
    /// <param name="position">An Index's constant index (<see cref="MirProjection.Position"/>), else -1.</param>
    /// <returns>The projected Place; its Type is null when the projection is not admitted, which the validator reports (MirValidator.Tables):
    /// a later step in the projection table, a first step at each Place a location names, a diverging Call's destination included.</returns>
    internal MirPlace Project(TyCtxt types, MirPlace place, MirProjectionKind kind, int arg, int position = -1)
    {
        var row = new MirProjection(place.Projection, kind, arg, this.ProjectedType(types, this.TypeOf(place), kind, arg), position);
        ref var id = ref CollectionsMarshal.GetValueRefOrAddDefault(this.projectionIds ??= new(), row, out var exists);
        if (!exists)
        {
            id = Add(ref this.projections, ref this.projectionCount, row);
        }

        return place with { Projection = id };
    }

    /// <summary>Gets the root Place of a static's slot at a Type, which the body's scope makes as a local's (<see cref="AddLocal"/>), adding it
    /// at its first use.</summary>
    /// <param name="types">The Type context.</param>
    /// <param name="written">The static's slot, its Type and whether it is mutable.</param>
    /// <returns>The slot's Place.</returns>
    internal MirPlace Static(TyCtxt types, in MirStatic written)
    {
        var entry = written with { Type = MirTypes.Premised(types, this, written.Type) };
        var field = this.staticCount;
        for (var i = this.staticCount - 1; i >= 0; i--)
        {
            var known = this.statics[i];
            if (known == entry with { Field = known.Field })
            {
                return new(~i);
            }

            field = ReferenceEquals(known.Symbol, entry.Symbol) ? i : field;
        }

        return new(~Add(ref this.statics, ref this.staticCount, entry with { Field = field }));
    }

    /// <summary>Gets the root whose Loans and effects a root's are: a static's first entry (<see cref="MirStatic.Field"/>), else the local.</summary>
    /// <param name="root">A root of the body.</param>
    /// <returns>The root.</returns>
    internal int FieldRoot(int root) => root >= 0 ? root : ~this.statics[~root].Field;

    /// <summary>Adds the site of an Opaque value.</summary>
    /// <param name="source">The syntax it replaces.</param>
    /// <param name="uses">The uses of that syntax: Places of locals or statics, each undecided.</param>
    /// <param name="kept">The count of the leading uses that are its kept parts' (<see cref="MirOpaque.Kept"/>).</param>
    /// <param name="enclosing">The count of the uses after those that are its enclosing parts' (<see cref="MirOpaque.Enclosing"/>).</param>
    /// <returns>The site.</returns>
    internal int AddOpaque(SourceRef source, ReadOnlySpan<MirPlace> uses, int kept, int enclosing)
    {
        var start = this.opaqueUseCount;
        foreach (var use in uses)
        {
            Add(ref this.opaqueUses, ref this.opaqueUseCount, use);
        }

        return Add(ref this.opaques, ref this.opaqueCount, new MirOpaque(source, start, uses.Length, kept, enclosing));
    }

    /// <summary>Gets the Opaque site a statement assigns, the one lookup its readers share (A1's enclosing uses, A5's activations).</summary>
    /// <param name="statement">The statement.</param>
    /// <returns>The site of an Assign of an Opaque rvalue; else a site of no uses.</returns>
    internal MirOpaque SiteOf(in MirStatement statement)
        => statement is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Opaque } ? this.opaques[statement.Rvalue.Arg] : default;

    internal void AddMustNotComplete(in MirMustNotComplete row) => Add(ref this.ends, ref this.endCount, row);

    /// <summary>Adds a site to <see cref="GuessedSites"/>, which a MustNotComplete row added after it names in its range.</summary>
    /// <param name="site">A node Binding guessed.</param>
    internal void AddGuessedSite(SourceRef site) => Add(ref this.guessedSites, ref this.guessedSiteCount, site);

    private static int Add<T>(ref T[] items, ref int count, in T item)
    {
        if (count == items.Length)
        {
            Array.Resize(ref items, Math.Max(8, count * 2));
        }

        items[count] = item;
        return count++;
    }

    private static int Store<T>(ref T[] items, ReadOnlySpan<T> rows)
    {
        if (items.Length < rows.Length)
        {
            items = new T[rows.Length];
        }

        rows.CopyTo(items);
        return rows.Length;
    }
}
