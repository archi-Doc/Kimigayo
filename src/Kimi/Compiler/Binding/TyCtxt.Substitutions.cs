// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns substitution interning (Subst): the substitutions of selected calls, closures, function items and the calls the compiler
// synthesizes, and their application to a Type and composition (SPEC 8.1.3, 8.6.4, 8.13.3; plan 5.6.2; DECISIONS R5-M36, R5-M43, R5-M70).
// Input: CallPlans, Closure and function item Types, a binder, a target with its slot bindings; Binding's length substitution and
// Origin forwarding.
// Output: interned Subst values, identity being equality, kept as long as the TyCtxt; a Type in an instance by the substitution alone,
// with its Formation (Apply); a substitution in an instance by the substitution alone, with its Formation (Compose); a Type in an
// instance with its storage verdict (Instance: Apply, then Binding's one storage query, Binding.PrepareTypeStorage; DECISIONS BU-36,
// BU-38, R4-M139); Binding's completeness, the premise of a Rejected verdict's contract (BindingComplete); and the instance a reader of
// an instance's storage reads (ReadableInstance: Instance, then Binding.Readable's guard; R4-M139); the held row's accessors (R7-P7b-2):
// the instance a Type-held definition is read in (HeldInstance), its context once a rewrite maps that instance (MapHeld), and the identity
// of two Types' contexts and of their own layers but their Origins (SameContext, SameExceptOrigins). By the owner's O-560 (a), a held
// definition's context keeps its held instance's Origins (HeldContext), so every reader reads that instance through the context, and only
// keys erase it (TyCtxt.Erase).
// Formation, this file's representation: whether a substitution formed its instance, the cause travelling with a null one (Apply's
// Type, Compose's Subst): Formed (and only then an instance), Incomplete (a step that does not complete; read as a broken contract in a
// complete compilation, R5-M151), HeightLimit (Binding.TypeHeight's
// refusal answered after Binding's run, under the innermost after-run owner (the instance collector's answer frame, OpenAnswer, or a
// site, OpenBodySite and OpenSite; PLAN G651 U2b), to the formation that owns it, Answered, or Witness, a requirement call's resolution,
// as its target's Cause; the read is answered to that owner: the collector's reader records it at its requesting site, a site is
// marked). Apply and Compose read no storage, so their cause is the substitution's alone; an instance's stored Types are formed by
// Binding.Instance, which publishes its own cause beside them (AdtDef.InstanceStorage.HeightLimit), never Apply's or Compose's
// (Instance's verdict walk may form them). Apply, Instance and Compose own no refusal, so one outside Answered, Witness and an instance
// is the innermost after-run owner's: the frame's, R7-T1's broken contract the collector's run throws after its close (N1), or a site's mark.
// Invariants: one Subst per (target, Self, declaring Type, Types, lengths, Origins, inputs) over the library layer's frozen level and the
// compilation's (PLAN G949 Stage 2 U4: the one find, Binding.PassPart.Levels), with one length entry per slot; the scratch arrays Fit
// grows are reused. Two kinds of substitution, one meaning each (DECISIONS R7-M153): one Binding builds for a call or a frame (SubstOf,
// Identity, Synthesized, InView, SubstOfClosure's unclosed frame, Binding's CallSubstitutions) holds its target's own columns only, a
// missing chain column being the identity; an instance of a definition nested in a body holds its own columns, then each enclosing
// function or accessor level's, innermost first (Chain), its declaring Type the chain's Container occurrence. Compose completes an inner
// substitution's chain from the outer instance's holder instance, SubstOfItem from the Item's context; HolderInstance is the one producer
// of a holder's instance from a nested one, the suffix of its columns. No chain level has an Origin slot (SPEC 15.3): a representative's
// chain columns hold what its holder's hold, and keys erase every column (EraseBindings).
// Must not: clear its interning, resolve source expressions, or construct a Subst outside Intern.

using System.Runtime.CompilerServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

internal sealed partial class TyCtxt
{
    private readonly Dictionary<int, List<Subst>> substs = new();

    // Compose's bindings before interning, reused.
    private BoundType?[] composedTypes = [];
    private BoundLength?[] composedLengths = [];
    private BoundOrigin[] composedOrigins = [];

    // A function item's Type arguments and lengths before interning, its own and its context's chain, reused.
    private BoundType?[] itemTypes = [];
    private BoundType?[] viewTypes = []; // HeldCase's values.
    private BoundLength?[] itemLengths = [];

    // The lengths of a substitution whose binder has no length slot; never written, so every entry is null.
    private BoundLength?[] noLengths = [];

    // Whether a substitution formed its instance (Apply, Compose), the cause a null instance carries (the header's contract).
    internal enum Formation : byte
    {
        /// <summary>Every step of the substitution completed: the instance is formed.</summary>
        Formed,

        /// <summary>A step does not complete (BU-36's contract substitution that does not complete), or Binding.TypeHeight refused a
        /// Type no formation of this query owns, recording it itself (the site's node during the run; after it, the innermost
        /// after-run owner's: a site's mark, the collector frame's broken contract its run throws after the close (R7-T1), or with no owner
        /// the throw (PLAN G651 U2b R13.1)). A capability work's evaluation is such an owner too: a refusal in it is the work's Unknown,
        /// with no record (C8 ruling 30), so a formation whose normalization rests on it may be Incomplete with no record. Its readers read
        /// it by R5-M151: a broken contract at the requesting site where Binding is complete (BindingComplete; InternalInvariant_Kd), else
        /// a dependent of Binding's records (no record): the collector's Formed and a default's copy (MirBuilder.Defaults; PLAN G651
        /// U2c).</summary>
        Incomplete,

        /// <summary>The substitution forms a Type above IMPL A.4's height limit and Binding.TypeHeight answered it to this formation
        /// after Binding's run instead of recording it (Answered, or a requirement call's resolution, Witness's target's Cause); the read
        /// is answered to the innermost after-run owner (PLAN G651 U2b R3): the collector's reader records it, a site is marked.</summary>
        HeightLimit,
    }

    // DIAGNOSTICS rule 8 (DECISIONS BU-38): whether Binding is complete, so has rejected no part: a Rejected storage verdict (Instance)
    // met in a complete compilation is a broken contract, the premise of Binding.Readable's guard and the C1-F4 view's (BU-102).
    internal bool BindingComplete => binding.Result.IsComplete;

    // DECISIONS BU-60: the Type instance a nested definition's Type (a Closure Type, the Item of a function declared in a body) holds
    // as its context (HeldContext); null for a context a function's instance made, and for none.
    internal static BoundType? HeldType(BoundType nested)
        => nested.InstanceContext is { Declaring: { } held } context && ReferenceEquals(context.Target, nested.Symbol) ? held : null;

    // SPEC 6.1.3 (R7-P7b-2): the instance a Type-held definition is read in, the one accessor of the held row: its held instance
    // (HeldType), or its own frame (OwnFrame); null for any other Type. Every reader that maps or reads that instance reads it here
    // (Binding.PartsOf, SameContext, MapHeld's callers).
    internal BoundType? HeldInstance(BoundType nested) => HeldType(nested) ?? this.OwnFrame(nested.Kind, nested.Symbol, nested.InstanceContext);

    // SPEC 6.1.3, 3.2.1 (R7-P7b-3): the own frame of a Closure or an Item with no context whose container has an instance (HasInstance): its
    // own (SelfType); null otherwise. A function of Intern's key, so Intern gives it to the constructor once (BoundType's
    // CarriesOriginOrSlot summarizes it) and HeldInstance reads it for PartsOf: one rule for both.
    internal BoundType? OwnFrame(BoundTypeKind kind, BindingSymbol? symbol, Subst? context)
        => context is null && kind is BoundTypeKind.Closure or BoundTypeKind.FunctionItem && symbol is not null &&
            this.EnclosingDeclaration(symbol) is { } declaration && HasInstance(declaration) ? binding.SelfType(declaration) : null;

    // SPEC 6.1.3 (R7-P7b-2, O-560 (a)): the context of a Type-held definition whose held instance a rewrite mapped to `image`
    // (HeldInstance): the context itself where the image is the held instance; else HeldContext's, so an own-frame definition mapped into
    // another instance gets that instance's context.
    internal Subst? MapHeld(BoundType type, BoundType image)
        => ReferenceEquals(image, this.HeldInstance(type)) ? type.InstanceContext : this.HeldContext(type.Symbol!, image);

    // SPEC 8.2.3 (R7-P7b-2, O-560 (a)): whether two Types' contexts are one for their identity: the same context, or two held instances
    // equal modulo Origins (Erase), whose Origins the held rows relate (Binding.PartsOf).
    internal bool SameContext(BoundType a, BoundType b)
        => ReferenceEquals(a.InstanceContext, b.InstanceContext) ||
            (this.HeldInstance(a) is { } x && this.HeldInstance(b) is { } y && ReferenceEquals(this.Erase(x), this.Erase(y)));

    // Whether two Types agree in every part of their own layer but their Origin and Origin arguments, which each identity compares in
    // its own way (exactly, modulo open Origins, except omitted ones). The Name is a primitive's whole layer (SPEC 3.1, 3.8: `i32` and
    // `i64`, `Wrapping<T>` and `T` differ), and a part of any other layer its Symbol or Kind already decides; their contexts are one
    // (SameContext). A raw layer's Origin is compared here: no identity treats it as open, omitted or inferred (DECISIONS BU-24).
    internal bool SameExceptOrigins(BoundType a, BoundType b)
        => a.Kind == b.Kind && ReferenceEquals(a.Symbol, b.Symbol) && a.Name == b.Name && a.Semantics == b.Semantics && a.Length == b.Length &&
            ReferenceEquals(a.LengthExpression, b.LengthExpression) && this.SameContext(a, b) &&
            a.LengthArguments.AsSpan().SequenceEqual(b.LengthArguments) && a.Components.Count == b.Components.Count &&
            a.OriginArguments.Count == b.OriginArguments.Count && ReferenceEquals(a.RawOrigin, b.RawOrigin);

    // SPEC 6.1.3, 8.13.1, 8.13.3 (DECISIONS R7-M153, BU-60): the one producer of a holder's instance from an instance of a definition
    // nested in it at any depth (Chain), or of the function whose closed key selects the holder (Implementation: a specialization
    // declares no slot and runs under its original's instance): the instance itself where it is the holder's; else the suffix of its
    // columns from the holder's base, past its last column for a selected specialization, with its declaring Type, the chain's Container
    // occurrence, and no Self, Origins or inputs: a holder's instance is read only through its Origin-erased key (KD1, SPEC 8.13.3), so
    // the two agree modulo Origins, a specialization's inherited binders (8.13.2) included; null where the holder is neither a function
    // or accessor level of the instance's chain nor its selected specialization, or the instance does not hold the whole chain.
    internal Subst? HolderInstance(Subst instance, BindingSymbol holder)
    {
        if (ReferenceEquals(instance.Target, holder))
        {
            return instance;
        }

        var chain = this.Chain(instance.Target);
        var at = chain.Base(holder) is >= 0 and var level && instance.Types.Length == chain.Width ? level
            : ReferenceEquals(this.Implementation(instance.Target, instance, 0), holder) ? instance.Types.Length : -1;
        return at < 0 ? null : this.Intern(holder, null, instance.Declaring, instance.Types[at..], instance.Lengths[at..], [], []);
    }

    // DECISIONS R4-M139: a declared Type in the instance a substitution makes, as every reader of an instance's storage reads one
    // (retention, Binding.ClosureInstances, A4, A5's call rows, MirCases): Instance, then Binding.Readable
    // (Prepared or Rejected, not a Limit; Rejected in a complete compilation throws, a broken contract); null where it refuses (a Limit)
    // or the substitution does not complete, throwing where it throws.
    internal BoundType? ReadableInstance(BoundType type, Subst subst)
        => this.Instance(type, subst) is ({ } instance, var storage) && binding.Readable(instance, storage) ? instance : null;

    // SPEC 8.1.3, 10.5: a selected call's substitution, as its selection committed it; a value call has none. A direct base call's is its
    // implementation's in the Type implementing it, which it calls (virtual-dispatch 4).
    internal Subst? SubstOf(CallPlan call) => call.Kind == CalleeKind.Value ? null
        : call is { Kind: CalleeKind.Virtual, VirtualIsDirect: true, VirtualImplementation: { } virtualImplementation } && HirTables.Symbol(virtualImplementation) is { } implementation
            ? this.Intern(implementation, null, call.VirtualImplementingType, call.TypeArguments, call.LengthArguments, call.Origins, call.InputOrigins)
            : this.Intern(call.Target, call.ConformingType, call.DeclaringType, call.TypeArguments, call.LengthArguments, call.Origins, call.InputOrigins);

    // SPEC 6.1.3, 8.1.3: a closure's substitution, the context of the instance that closed it (a held context keeps its instance's
    // Origins, O-560 (a)); a closure no instance closed is in the identity of the declaration whose instance it holds
    // (EnclosingDeclaration), a function's or a container's (HasInstance), else in its own. The closure is the Type's definition
    // (ClosureDef.Of; DECISIONS R5-M63, R4-M152).
    internal Subst? SubstOfClosure(BoundType closure)
    {
        if (closure is not { Symbol: { Declaration: FunctionKoto literal } symbol } || ClosureDef.Of(literal) is null)
        {
            return null;
        }

        if (closure.InstanceContext is { } instance)
        {
            return instance;
        }

        var frame = closure.InstanceContext is null &&
            this.EnclosingDeclaration(symbol) is { } enclosing && (enclosing.Kind == BindingSymbolKind.Function || HasInstance(enclosing)) ? enclosing : symbol;
        return this.Identity(frame.Declaration);
    }

    // DECISIONS BU-60 under the owner's O-560 (a) (R7-P7b-2): the one producer of the context of a closure a Type's instance holds (a
    // Field initializer's): the instance with its Origins, as the declaring Type of a substitution whose target is the closure itself;
    // none where it is the identity of the closure's declaring Type (EnclosingDeclaration), the exact test, so every read in that Type's
    // own frame keeps its identity. A function of the instance alone, so every order of steps that reaches one closed, normalized instance
    // gives one context; keys erase it (TyCtxt.Erase: a held context whose instance erases to the own frame's erases to null). Open while
    // the instance is, a part of the Closure Type that each walk rewriting a binder's slots, projections, identities or Semantics cases
    // rewrites (HeldInstance, MapHeld) and gives back here.
    internal Subst? HeldContext(BindingSymbol closure, BoundType instance) => ReferenceEquals(instance, binding.SelfType(this.EnclosingDeclaration(closure)!)) ? null : this.Intern(closure, null, instance, [], [], [], []);

    // SPEC 7.3: a function item's substitution, the context its Item Type binds: its function's own Type arguments, the declaring Type its
    // last Component holds and its length arguments, without Origins (an Item keeps its per-call Origins in place); a function of the Type
    // alone, which caches and prepares nothing (DECISIONS R5-M43). The Item of a function declared in a function's body whose context
    // that function's instance made (ClosePartCore: the holder's instance, HolderInstance) is an instance of its chain (R7-M153): the own
    // columns, then the context's, with the context's declaring Type (Binding.ItemDeclaringType); an open Item, or one holding a Type's
    // instance, keeps its own columns. A requirement Item's is its context's call (Binding's), the requirement's on the Item's Self; what it
    // runs is Witness(item), which A4 reads through Require (R5-M70).
    internal Subst? SubstOfItem(BoundType item)
    {
        if (item is not { Kind: BoundTypeKind.FunctionItem, Symbol: { Declaration: FunctionKoto function } target })
        {
            return null;
        }

        if (function.IsRequirement)
        {
            return binding.FunctionItemContext(item) is { } context ? this.SubstOf(context) : null;
        }

        var count = function.GenericArguments.Count;
        var made = item.InstanceContext is { } nested && HeldType(item) is null ? nested : null; // A function-made context: the holder's instance.
        var chainTypes = made is null ? [] : made.Types;
        var types = Fit(ref this.itemTypes, count + chainTypes.Length);
        var lengths = Fit(ref this.itemLengths, types.Length);
        Binding.CopyItemArguments(item, function, this.itemTypes);
        chainTypes.CopyTo(types[count..]);
        lengths.Clear();
        item.LengthArguments.CopyTo(lengths);
        (made is null ? [] : made.Lengths).CopyTo(lengths[count..]);
        return this.Intern(target, null, Binding.ItemDeclaringType(item, function), types, lengths, [], []);
    }

    // The substitution that binds none of a binder's slots: its own body's.
    internal Subst Identity(Koto binder) => this.Intern(HirTables.Symbol(binder)!, null, null, [], [], [], []);

    // A call the MIR builder synthesizes, of the function serving a built-in form (R3 decision 5), or the instance an analysis enters a
    // target at: its declaring Type's instance, its Type arguments and its length arguments by slot (a direct line's Text.fixed, R8-W2;
    // empty: no length argument at any slot, Intern's rule); its Origins are the analyses' to relate.
    internal Subst Synthesized(BindingSymbol target, BoundType? declaring, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths)
        => this.Intern(target, null, declaring, types, lengths, [], []);

    // A requirement call's substitution in a Semantics view (SPEC 8.15; A4's Requires item, for Witness): on the case Type of its Self
    // through that of its Contract reference, which the view's owner gives (MirCases.Type), at the call's own Types and lengths; without its
    // Origins, which A4 never reads, so the calls of one requirement on one Self share one item and one witness answer (R4-M197).
    internal Subst InView(Subst call, BoundType self, BoundType? reference)
        => this.Intern(call.Target, self, reference, call.Types, call.Lengths, [], []);

    // A call's substitution in a Semantics view (SPEC 8.15.2), as formed (DECISIONS R4-M246) but for a value with an adaptation family, which
    // has a position and a witness in its case alone (Binding.HeldCase). The same substitution where no value has one; no allocation warm.
    internal Subst HeldCase(Subst call, ReadOnlySpan<PairCase> cases)
    {
        var (count, changed) = (call.Types.Length, false);
        var types = Fit(ref this.viewTypes, count + 2);
        for (var i = 0; i < types.Length; i++)
        {
            var type = (i - count) switch { < 0 => call.Types[i], 0 => call.Self, _ => call.Declaring };
            changed |= type is { ContainsFamily: true };
            types[i] = type is null ? null : binding.HeldCase(type, cases);
        }

        var held = changed ? this.Intern(call.Target, types[count], types[count + 1], types[..count], call.Lengths, call.Origins, call.Inputs) : call;
        types.Clear(); // No scratch holds a Type of another layer (KimiLibraryShapeTest).
        return held;
    }

    // SPEC 8.6.4, 9.7.1 (selfcall F1, SF-14, SF-15): a call of a requirement on a Self that no call plan holds, its declaring Type the
    // Contract reference its caller has, as a call plan's is, else null; its Origins are the analyses' to relate.
    // The callers decide by what they have: an Item's call passes the Item's reference (Dispatch's Witness(item)); a comparison's
    // Requirement leaf (TyCtxt.Comparison) and the instance collector's witnesses (InstanceCollector.Witnesses, two) pass their
    // Contract's Type, a non-generic Contract's, where only the key moves; a premise's signatures (Retention.Calls' RequirementSignatures)
    // pass the reference of the requirement's Contract, a bound one or the declaration's own, which the key's instance binds;
    // a call-less requirement (MirEffects.Solve) and a tuple operator (MirBuilder.Calls.Comparisons), each run by declaration, pass null.
    internal Subst Synthesized(BindingSymbol requirement, BoundType self, BoundType? reference)
        => this.Intern(requirement, self, reference, [], [], [], []);

    // SPEC 8.4, 15.5: a requirement as a premise hands it, at any arguments of its own slots: Synthesized's substitution, each own slot its own
    // image, so its signature keeps those slots as abstract parts. For 15.5 alone (Binding.HandedOf): a call reads none before PLAN
    // G664 gives the relations that its clauses state to what runs.
    internal Subst HandedRequirement(BindingSymbol requirement, BoundType self, BoundType? reference)
    {
        if (requirement.Declaration is not FunctionKoto { GenericArguments: { Count: > 0 } slots })
        {
            return this.Synthesized(requirement, self, reference);
        }

        var types = new BoundType?[slots.Count];
        var lengths = new BoundLength?[slots.Count];
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = HirTables.Symbol(slots[i])!;
            (types[i], lengths[i]) = slots[i] is LengthParameterKoto ? ((BoundType?)null, this.SlotLength(slot)) : (slot.WholeType, null);
        }

        return this.Intern(requirement, self, reference, types, lengths, [], []);
    }

    // SPEC 4.4.1, 8.1.3: a length in the instance a substitution makes, Binding.InstanceLength, the one statement of an instance's length
    // (Compose's lengths), which a default's copy and code generation's Length constant read (MirBuilder.Instantiates and Inline,
    // InstanceCollector.LengthOf); the identity keeps it; null where the substitution does not complete it. A bare read, no formation:
    // an interpolation term's instance passes no height its values' did not (the terms' dominance, InterpolationHint), so a refusal
    // inside it is a broken contract, loud through its readers' Incomplete and no-owner routes, never answered here (PLAN G651 U2c).
    internal BoundLength? InstanceLength(BoundLength length, Subst subst) => subst.IsIdentity ? length : binding.InstanceLength(length, subst);

    // SPEC 8.1.3: a declared Type in the instance a substitution makes, by the substitution alone (Binding.StorageInstance: its closing
    // step reads the closure's result's formation, never its storage), with its Formation: the identity keeps the Type; null exactly where
    // the substitution does not form it, with the cause. No storage is walked or prepared (Instance gives the verdict).
    internal (BoundType? Type, Formation Cause) Apply(BoundType type, Subst subst)
        => subst.IsIdentity ? (type, Formation.Formed)
            : binding.StorageInstance(type, subst) is { } instance ? (instance, Formation.Formed) : (null, Formation.Incomplete);

    // R7-T1 (PLAN G651's after-run site kind "the caller records"): the instance collector's answer frame, opened by its run alone
    // (InstanceCollector.Run, in a finally), so every substitution the run causes is inside it and none outside (Binding.TypeHeight).
    internal OwnerState OpenAnswer() => binding.OpenAnswer();

    // Closes the collector's answer frame: whether it took a refusal no formation owned (R7-T1's broken contract, which the run throws).
    internal bool CloseAnswer(OwnerState frame) => binding.CloseAnswer(frame);

    // PLAN G651 U2b R2, R5 (DECISIONS: COMPILER_ARCHITECTURE's MIR builder and analyses rows): the after-run sites MIR's drivers open, a
    // body site per element every path of it passes through and a node site at each node it visits, the only non-pure TyCtxt members MIR
    // calls with Answered; a read of a published height refusal inside one marks it, and the body site's close hands its marks to the
    // driver, which adds them to MirReport's limit table (MirReport.Uses).
    internal OwnerState OpenBodySite(SourceRef subject) => binding.OpenBodySite(subject);

    internal ReadOnlySpan<SiteMark> CloseBodySite(OwnerState site) => binding.CloseBodySite(site);

    internal (Binding.AfterRunOwner Kind, SourceRef Subject) OpenSite(SourceRef subject) => binding.OpenSite(subject);

    internal void CloseSite((Binding.AfterRunOwner Kind, SourceRef Subject) site) => binding.CloseSite(site);

    // R7-T1: Apply as a formation owning its refusals, the builder's query for a copied body (MirBuilder.Defaults.Copies; the collector's is
    // Settled, whose one reader of a cause, InstanceCollector.Formed, records it at its requesting site): a refusal of a Type above the
    // height limit is answered as HeightLimit, and Binding records nothing; any other result is Apply's.
    internal (BoundType? Type, Formation Cause) Answered(BoundType type, Subst subst)
    {
        var formation = binding.OpenFormation();
        var (instance, cause) = this.Apply(type, subst);
        return this.Answer(formation, instance, cause);
    }

    // R7-T1: Compose as such a formation (as Answered for a Type): a refused height is HeightLimit with no Subst; any other result is
    // Compose's.
    internal (Subst? Subst, Formation Cause) Answered(Subst inner, Subst outer)
    {
        var formation = binding.OpenFormation();
        var (composed, cause) = this.Compose(inner, outer);
        return this.Answer(formation, composed, cause);
    }

    // A declared Type in the instance a substitution makes with its storage's verdict (DECISIONS BU-36): Apply, then the instance's
    // verdict: no instance is a Limit, whatever the cause (BU-36's contract substitution that does not complete); the identity's Type is
    // Prepared without a walk (PLAN G242), since a binder's own Types are open and their storage is no instance's; any other instance's is
    // Binding's walk (DECISIONS BU-12: Binding.PrepareTypeStorage, the one storage query, a function of the Type alone, a limit taking
    // precedence, memoized per pass by the Type, so a warm query allocates nothing; never queried during a walk, whose guard throws).
    // Rejected keeps its instance, a part Binding rejected holding, placing and destroying nothing (BU-38), so Binding's own readers,
    // during its passes, read every verdict but a Limit (Binding.ClosureInstances).
    internal (BoundType? Type, Binding.StorageOutcome Storage) Instance(BoundType type, Subst subst)
    {
        var instance = this.Apply(type, subst).Type;
        return (instance, instance is null ? Binding.StorageOutcome.Limit
            : subst.IsIdentity ? Binding.StorageOutcome.Prepared : binding.PrepareTypeStorage(instance));
    }

    // Plan 5.6.2: the substitution of a call in a body that another substitution instantiates, as a call in a default template folds under
    // the substitution of the call omitting the default: each binding of the inner one in the outer instance (a length's interpolation-bound
    // term over its value Types' instance, Binding.InstanceLength), so applying
    // Compose(inner, outer).Subst to a declared Type of the callee applies inner, then outer (TyCtxtTest's two-step oracle); with its
    // Formation, by the substitution alone as Apply's (no storage is walked or prepared: a part whose storage is Rejected or past
    // Binding's bound keeps the composed substitution, as Apply keeps its Type; DECISIONS R7-M54). Subst is null exactly where the outer
    // instance does not form an inner Type, length, conforming Self or declaring Type, Cause the first such part's (Apply's; a length's
    // Incomplete).
    internal (Subst? Subst, Formation Cause) Compose(Subst inner, Subst outer)
    {
        if (outer.IsIdentity)
        {
            return (inner, Formation.Formed);
        }

        // R7-M153: an inner substitution holding only its target's own columns (Binding's) is completed by the outer instance's holder
        // instance (HolderInstance), whose columns are already in the outer instance's terms; none completes it where that is null, the
        // missing columns being the identity until a later composition under the caller.
        var cause = Formation.Formed;
        var chain = this.Chain(inner.Target);
        var own = inner.Types.Length;
        var held = chain.Holder is { } holder && own < chain.Width && this.HolderInstance(outer, holder) is { } suffix &&
            own + suffix.Types.Length == chain.Width ? suffix : null;
        var types = Fit(ref this.composedTypes, held is null ? own : chain.Width);
        var lengths = Fit(ref this.composedLengths, types.Length);
        var origins = Fit(ref this.composedOrigins, inner.Origins.Length + inner.Inputs.Length);
        var self = inner.Self is { } conforming ? Part(conforming) : null;
        var declaring = inner.Declaring is { } owner ? Part(owner) : null;
        for (var i = 0; i < own; i++)
        {
            types[i] = inner.Types[i] is { } type ? Part(type) : null;
        }

        for (var i = 0; i < own; i++)
        {
            lengths[i] = inner.Lengths[i] is { } length ? binding.InstanceLength(length, outer) : null;
            if (lengths[i] is null && inner.Lengths[i] is not null)
            {
                cause = cause == Formation.Formed ? Formation.Incomplete : cause;
            }
        }

        if (cause != Formation.Formed)
        {
            return (null, cause);
        }

        if (held is not null)
        {
            held.Types.CopyTo(types[own..]);
            held.Lengths.CopyTo(lengths[own..]);
        }

        for (var i = 0; i < origins.Length; i++)
        {
            origins[i] = (i < inner.Origins.Length ? inner.Origins[i] : inner.Inputs[i - inner.Origins.Length]) is { } origin
                ? binding.ForwardOrigin(origin, outer) : null!;
        }

        return (this.Intern(inner.Target, self, declaring, types, lengths, origins[..inner.Origins.Length], origins[inner.Origins.Length..]), cause);

        // A part in the outer instance (Apply), the first that does not form giving the cause.
        BoundType? Part(BoundType type)
        {
            var (instance, formation) = this.Apply(type, outer);
            cause = cause == Formation.Formed ? formation : cause;
            return instance;
        }
    }

    private static Span<T> Fit<T>(ref T[] scratch, int length)
    {
        if (scratch.Length < length)
        {
            scratch = new T[length * 2];
        }

        return scratch.AsSpan(0, length);
    }

    // Closes the formation of a query that owns it (Answered, Settled): its instance and cause, or HeightLimit for a height refused inside it.
    private (T? Instance, Formation Cause) Answer<T>((bool Open, bool Answered) formation, T? instance, Formation cause)
        where T : class
    {
        if (!binding.CloseAnswer(formation))
        {
            return (instance, cause);
        }

        binding.AnswerSite(null); // PLAN G651 U2b R3.2: the reader's site, else the collector's frame (its reader records).
        return (null, Formation.HeightLimit);
    }

    // SPEC 8.13.3: a substitution holds one length entry per slot, the selection key's form, as a CallPlan does. The lengths are empty (the
    // binder has no length slot) or one per slot of the Types.
    private Subst Intern(BindingSymbol target, BoundType? self, BoundType? declaring, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths, ReadOnlySpan<BoundOrigin> origins, ReadOnlySpan<BoundOrigin> inputs)
    {
        System.Diagnostics.Debug.Assert(lengths.IsEmpty || lengths.Length == types.Length);
        lengths = lengths.IsEmpty ? Fit(ref this.noLengths, types.Length) : lengths;
        var hash = default(HashCode);
        hash.Add(RuntimeHelpers.GetHashCode(target));
        hash.Add(self is null ? 0 : RuntimeHelpers.GetHashCode(self));
        hash.Add(declaring is null ? 0 : RuntimeHelpers.GetHashCode(declaring));
        foreach (var type in types)
        {
            hash.Add(type is null ? 0 : RuntimeHelpers.GetHashCode(type));
        }

        foreach (var length in lengths)
        {
            hash.Add(length is null ? 0 : RuntimeHelpers.GetHashCode(length));
        }

        foreach (var origin in origins)
        {
            hash.Add(RuntimeHelpers.GetHashCode(origin));
        }

        foreach (var input in inputs)
        {
            hash.Add(RuntimeHelpers.GetHashCode(input));
        }

        // The one find over the two levels (Binding.PassPart.Levels; PLAN G949 Stage 2 U4).
        var key = hash.ToHashCode();
        var levels = Binding.PassPart.Interned(library, library.Layer.Substs, this.substs);
        foreach (var level in levels)
        {
            if (!level.TryGetValue(key, out var bucket))
            {
                continue;
            }

            for (var i = 0; i < bucket.Count; i++)
            {
                var subst = bucket[i];
                if (ReferenceEquals(subst.Target, target) && ReferenceEquals(subst.Self, self) && ReferenceEquals(subst.Declaring, declaring) && subst.Types.SequenceEqual(types) &&
                    subst.Lengths.SequenceEqual(lengths) && subst.Origins.SequenceEqual(origins) && subst.Inputs.SequenceEqual(inputs))
                {
                    return subst;
                }
            }
        }

        var open = levels.Open;
        if (!open.TryGetValue(key, out var into))
        {
            open.Add(key, into = new(1));
        }

        var created = new Subst(target, self, declaring, types.ToArray(), lengths.ToArray(), origins.ToArray(), inputs.ToArray());
        into.Add(created);
        return created;
    }
}

/// <summary>The substitution of a binder's generic slots that a selected call, an instantiated closure or a function item makes: its Type
/// and length arguments (a pair slot holds the whole Type), the conforming Type of a requirement, the Type declaring a member of a generic
/// container and the principal Origin substitution the selection committed. <see cref="TyCtxt"/> interns it, so identity is equality.</summary>
internal sealed class Subst(BindingSymbol target, BoundType? self, BoundType? declaring, BoundType?[] types, BoundLength?[] lengths, BoundOrigin[] origins, BoundOrigin[] inputs)
{
    // The symbol whose slots it binds: a call's callee as its selection names it (an instantiated witness of a declaration too), or the
    // function enclosing a closure.
    internal BindingSymbol Target => target;

    internal Koto Binder => target.Declaration;

    internal BoundType? Self => self;

    internal BoundType? Declaring => declaring;

    // In declaration-slot order; length slots are null.
    internal ReadOnlySpan<BoundType?> Types => types;

    // In declaration-slot order, one per slot of Types; Type slots are null.
    internal ReadOnlySpan<BoundLength?> Lengths => lengths;

    // The substitution of the binder's declared Origins.
    internal ReadOnlySpan<BoundOrigin> Origins => origins;

    // The input Origins in parameter-slot order.
    internal ReadOnlySpan<BoundOrigin> Inputs => inputs;

    // DECISIONS BU-71: the greatest height of the Types it binds (BoundType.Height of its Types, Self and Declaring), 0 for none; a Closure
    // Type's height counts it as one child. One read per bound Type, no walk.
    internal int Height
    {
        get
        {
            var height = Math.Max(self?.Height ?? 0, declaring?.Height ?? 0);
            foreach (var type in types)
            {
                height = Math.Max(height, type?.Height ?? 0);
            }

            return height;
        }
    }

    // Binds nothing: the binder's own body.
    internal bool IsIdentity => self is null && declaring is null && types.Length + origins.Length + inputs.Length == 0;

    // Whether a Type it binds has the property.
    internal bool Any(Predicate<BoundType> property)
        => (self is not null && property(self)) || (declaring is not null && property(declaring)) || Array.Exists(types, x => x is not null && property(x));
}
