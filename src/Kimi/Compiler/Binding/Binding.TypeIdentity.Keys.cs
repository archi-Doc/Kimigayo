// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding.TypeIdentity's class keys and forms (the entry file states the component's contract; R7-C2c2 c2-1, c2-4b): ClassKey, a
// Type's key in a view's identity table, which ContractSolver's premise supply, the premise graph (AddKeyPremises) and a declaration's formation (FormationEndImage) alone read; Order, the total structural order whose
// least parameter or projection is a class's key (IdentityClasses.Representative); MemberOf, an atom judge's subject; and ClassForm,
// a Type's one form in a view (its contract below). The table keeps each key and form until its next Open.
public sealed partial class Binding
{
    // R7-C2c2: a total structural order on Types that never reads premise order (ClassKey's least member): projection depth, kind,
    // the symbol (its declaration's span, then its place among every source, CompareNodes, then name and kind), Semantics,
    // components, Origins (CompareOrigins), length, and last the canonical name, which tells apart symbol-less Types (primitives).
    // Allocation-free: enums compare as integers (Enum.CompareTo(object) boxes).
    private static int Order(BoundType x, BoundType y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        var c = x.ProjectionDepth.CompareTo(y.ProjectionDepth);
        c = c != 0 ? c : ((int)x.Kind).CompareTo((int)y.Kind);
        c = c != 0 ? c : SymbolOrder(x.Symbol, y.Symbol);
        c = c != 0 ? c : ((int)x.Semantics).CompareTo((int)y.Semantics);
        c = c != 0 ? c : x.Components.Count.CompareTo(y.Components.Count);
        for (var i = 0; c == 0 && i < x.Components.Count; i++)
        {
            c = Order(x.Components[i], y.Components[i]);
        }

        c = c != 0 ? c : x.OriginArguments.Count.CompareTo(y.OriginArguments.Count);
        for (var i = 0; c == 0 && i < x.OriginArguments.Count; i++)
        {
            c = CompareOrigins(x.OriginArguments[i], y.OriginArguments[i]);
        }

        c = c != 0 ? c : OriginOrder(x.Origin, y.Origin);
        c = c != 0 ? c : x.Length.CompareTo(y.Length);
        return c != 0 ? c : string.CompareOrdinal(x.Name, y.Name);

        static int OriginOrder(BoundOrigin? a, BoundOrigin? b) => a is null || b is null ? (b is null).CompareTo(a is null) : CompareOrigins(a, b);
    }

    private static int SymbolOrder(BindingSymbol? a, BindingSymbol? b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }

        if (a is null || b is null)
        {
            return a is null ? -1 : 1;
        }

        var c = a.Declaration.Span.Start.CompareTo(b.Declaration.Span.Start);
        c = c != 0 ? c : a.Declaration.Span.Length.CompareTo(b.Declaration.Span.Length);
        c = c != 0 || ReferenceEquals(a.Declaration, b.Declaration) ? c : CompareNodes(a.Declaration, b.Declaration); // another source
        c = c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        return c != 0 ? c : ((int)a.Kind).CompareTo((int)b.Kind);
    }

    // R7-C2c2: the key of `type` in a view's classes: its class's Representative (c2-4: a constructed member's too, so every member's
    // premise rows are the class's, SPEC 8.2.3 "a Contract fact about a Type is evidence for an identical one, also where that Type is
    // constructed"), else the Type over its components' keys (congruence), whose class is asked again. A lent row meeting the member's
    // closed world is contradictory evidence (ProveConformance's polarity join, SPEC 8.3.2), never a Proven over a Refuted. A
    // key names the class to the premise supply, the premise graph and the rows of a declaration's formation alone; no reader sees it as a Type. Each
    // Type is keyed once per table (the table keeps it), so a request's keys cost the distinct Types it compares; a warm pass finds
    // the rebuilt Types interned and the table's capacity kept, and allocates nothing.
    private BoundType ClassKey(BoundType type, IdentityClasses classes)
    {
        if (classes.KeyOf(type) is not { } key)
        {
            this.IdentityKeyWork++;
            key = classes.Representative(type) ?? this.CongruentKey(classes.Applied(type), classes); // R7-C3: a family application keys as its instance
            classes.SetKey(type, key);
        }

        return key;
    }

    // SPEC 8.2.3, 15.2.3 (Q-1767): the atom of an unresolved projection, or of a target made of a Type, by the key of its class, one for all that the view identifies; any other Origin is itself.
    private BoundOrigin KeyAtom(BoundOrigin atom, IdentityClasses classes)
        => atom.Named is { } named ? this.OwnedOrigin(this.ClassKey(named, classes)) ?? atom : atom;

    // R7-C2c2 c2-4 (design R1.1): the subject an atom judge takes: the Type's identity class's Member in a view with an identity
    // premise, else the Type, with the table's Completion (Complete without an identity premise; a re-entered build, which answers no
    // table, Provisional). A Member whose operand contexts are unresolved (a concrete prerequisite still pending) stands for nothing
    // yet: the Type itself is judged, Unknown as before (UnresolvedCapabilityProofBindingTest's pending `Target`). ContractTypeCore's
    // (E) arm meets the Completion (W4); the judges (ProveConformance, RequestCapability, JudgeConstraintAtom's other arms) read it
    // unthreaded (ContractSolver's header), until PLAN G3284 carries Completion through the judgments' answers.
    // `table`: the table the Member was read in (O-639 (e) A1c), so non-null wherever the Member differs from `type`: ContractTypeCore's
    // (E) arm hands it to SelectedBindings' gate, so exclusion reads the view's identity. The Type is asked as the view's body reads it, a
    // `let` region as its value (RegionValuesAt; SPEC 15.3.6, 15.6.5; PLAN G2298), as IdentityProven asks it: a premise names the value's Origin.
    private BoundType MemberOf(BoundType type, BindingScope scope, out Completion completion, out IdentityClasses? table)
    {
        completion = Completion.Complete;
        table = null;
        if (!HasTypeIdentity(scope))
        {
            return type;
        }

        var read = this.RegionValuesAt(type, JudgedAt(scope));
        if (this.ClassesOf(scope, out completion) is not { } classes)
        {
            return type;
        }

        if (classes.Member(read) is { } member && !this.OperandContexts(member).Unresolved)
        {
            table = classes;
            return member;
        }

        this.ReadIdentityPremiseError(scope, read); // R7-C3 (F's C2 ruling 276 (4)): a Type of an erroneous class is a failed input
        return type;
    }

    // ClassForm (R7-C2c2 c2-4b; design R4.12, R4.12b, R4.12c with F's ruling 211; SPEC 8.2.3: "all Type checking in the scope treats
    // identical Types as one Type"; an abstract Type "takes the form its binding ... fixes").
    // - Responsibility: the one form every Type of an identity class takes in the view `scope` (design R3.3; R4.1's termination; R4.10's
    //   Representative): a Type of a valid class forms as its class, its Member rebuilt over its components' forms, else its
    //   Representative as written; a Type of an erroneous or incomplete class stays as written (its premise error is the declaration's);
    //   a Type of no class (a constructed subject's projection that the table joined with no binding among them, FormClass) is rebuilt
    //   over its parts' forms (FormParts).
    // - Inputs: a Type and the scope of the judgment that reads the form, never a producer's.
    // - Outputs: the form and its Completion (ContractSolver's header; W7 replaced W2 with SubstituteIdentity): Complete without an
    //   identity premise in the view, else the table's (W7); a re-entered build (no table) answers the Type itself, Provisional, and
    //   keeps nothing.
    // - Readers (closed; ArchitectureRulesTest "Readers of a class's form"): the one intake of each judgment SPEC states over identical
    //   Types. J1, a proposition's identity (8.3.1): NormalizedForm (NormalizeProofConstraint's subject, required Type, Contract
    //   reference) and the Contract judge's entry ProveConformance (subject after MemberOf, Contract reference). J3, the Type relation at a use: the relation
    //   walk's root with a use (RelationWalk.Fits), CallableContractType (a call's signature, a whole comparison's required one, an input at its adaptation, AdaptInput, and a stored part as a
    //   body in the use's scope reads it: PartTypeIn, a Case payload's pattern included; PLAN G2644), SlotSolution.InView (a call's part under its
    //   candidate's solution, and the pattern that an argument adapts at, once no slot of it is open: PLAN G3450; the call's bindings themselves stay as written, FixCallSlots below:
    //   the retention judge reads by them what is the call's own choice, OwnParameters), and a failed fit's record (RecordMismatch: its
    //   structure gate and Origin search read the pair the walk compared, F's C2 ruling 307 (2)). J4, a slot's bindings agree (10.8 Solving): Infer's
    //   bound-slot branch, in SlotFrame.View. (ii), a use's binding input: BindAndAdaptNode (the expected and the bound Type, BU-72),
    //   BindVariableCore, a transfer's failed operand (the pair its erasure was judged at, HandErasure), a conversion's written target (BindConversionTarget: a Type target, a typed borrow's, @wrap's and @bits' U;
    //   PLAN G1240), a join's common-Type sources (SelectCommonType's intake; PLAN G1226) and a captured binding
    //   (AcquiredType, through CallableContractType: SPEC 7.7.2, an entry `x` is the initializer of `let x = x`). The
    //   inline walk (VisitInlineProjection, SPEC 6.2) reads a by-value projection's form in the walking node's scope, a judgment of that
    //   scope's storage (F's C2 ruling 304). (iii), a member step's receiver (SPEC 9.6; R7-N1 c-b): QualifierSelection's
    //   receiver Type, in the use's view, and EvaluateProjection's normal form, in the left evaluation's view (its kept layer); each form
    //   is read by its step alone. (vi), SPEC 15.6.4's handed callables (Binding.Retention: HandedSignatures; O-639 (e) S1-R):
    //   which reached Type the walk walks, one per form in the callee's view; the form is the walk's set key only, so the walk skips
    //   same-form duplicates. (vii), SPEC 8.5.5's evidence in a path's head
    //   (Binding.AssociatedInference's HeadForm, in the head the evidence is formed in; O-639 (e) AD): the extraction walk, InferredEvidence's
    //   pairing and an inferred binding's stored representative (SameEvidence). (viii), SPEC 15.3.5's storage of a declaration
    //   (Binding.SlotProperties: StoredForm; PLAN G2270), in the declaration's scope: the slot walks read each stored projection's form, a
    //   Type parameter as written. (ix), SPEC 8.6.3's identification (Binding.Signatures: SignatureRelation; PLAN G2607): a
    //   requirement's part and an implementation's, in the conformance scope, and the pair that the comparison's solve aligns there
    //   (CompareCallableContracts). J2, the
    //   identity proposition, reads the classes (IdentityProven, among
    //   others ResolveAssociated's candidate agreement), no form. Every comparison of identical Types whose inputs are formed is one of
    //   J1-J4; one input is not formed: an anonymous function's written header Types, which the unifier's decomposition and Infer's
    //   TargetProjection and array-length-hole branches compare as written (open issue D-779, PLAN G999: rv.hd-dec). Any other reader
    //   compares Types as written.
    // - Readings: each judgment reads its pair formed in its one view (J1's request and facts, J3's two sides, J4's binding and
    //   evidence); a supplied Contract reference is not formed (ContractSupply reads with normalize off: the producer rule
    //   below) and meet J1's formed request through J2 (RowStates: IdentityClasses.Same in the request's classes, R7-C2c3 P4),
    //   never by a second comparison; a first binding reads Types as given; a pattern's decomposition reads them as given, which is
    //   sound only where its evidence is formed (an unformed header is the open issue); a reader of a published Type forms what it
    //   reads in its own view.
    // - Exposure: a form is visible only inside its judging view: J1's normalized request and kept readings (per view serial), J3's
    //   compared pair (transient), J4's pair within the branch and what the branch stores (the solve's solution, read only in the use's
    //   own view: the selected call's instantiation), (ii)'s Types in the use's body (its HIR, and MIR through TyCtxt.Premised with the
    //   body's scope), among them a call's published result and a value call's signature (CallableContractType in the call's view, dev's
    //   one published form: F's C2 ruling 268). Once J4 has formed both bindings, a twice-bound slot stores the form and a once-bound
    //   slot keeps the written Type; 8.2.3 allows it (every reader forms, J3), but a record naming the instantiated signature can show
    //   either. Published columns (associated-Type bindings, declared signatures, requirement instances, conformance tables) hold Types
    //   as ContractType gives them, but an inferred binding, its head-scope representative, which may be its class form there (O-639 (e)
    //   AD; OE-29 item 2: the head scope is the binding's own view, revised 8.2.3 (4) making its bindings Types of it, so the form is the
    //   binding as SPEC states it); records name the Types as written (8.2.3: "which Type is shown has no meaning").
    // - Invariants: (1) a form is taken in the view of the judgment that reads it and kept only where that view alone reads it; the table
    //   keeps its forms and clears them at its Open, so none outlives it; (2) in one view the form is idempotent and equal for identical
    //   Types, so two sides meet exactly when the view identifies them; (3) a form identifies nothing the view's classes do not: forming
    //   a Contract reference's arguments relates no Types (8.2.3: Contract arguments never decompose), and an erroneous or incomplete
    //   class leaves its Types as written; (4) termination (R4.1, below) and W7. NormalizeProofConstraint meets the Completion (W1);
    //   ProveConformance, the walk's root, J4, CallableContractType and (ii) discard it, as MemberOf's readers do, until PLAN G3284
    //   carries Completion through the judgments' answers.
    // - Prohibitions: no form in a producer whose result another view reads (ContractTypeCore and ContractType*, StoredType and
    //   SelectedBindings, ResolveAssociated's stored binding but Exposure's inferred one, BindFunctionParts' declared signature,
    //   requirement instances); no form
    //   at FixCallSlots, at a first binding or in the unifier's pattern (J4's written side; a match's pattern reads PartTypeIn);
    //   no reader outside the list (a missing comparison is found by its judgment, never added as a site); no second comparison after a failed one, no mode or bool parameter, no per-form clause, no first-premise
    //   or premise-order choice. ClassForm does not read MemberOf's unresolved-operand gate: a fit compares Types, not closed worlds (N1).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private BoundType ClassForm(BoundType type, BindingScope scope, out Completion completion)
    {
        completion = Completion.Complete;
        type = this.ReadHeads(type, scope);
        return type.HasAbstractPart && HasTypeIdentity(scope) ? this.AbstractClassForm(type, scope, out completion) : type;
    }

    // ClassForm past its inlined domain test (F's C2 ruling 317 (3)): a Type with an abstract part in a view with an identity premise,
    // in the view's classes, asked as the view's body reads it (MemberOf).
    private BoundType AbstractClassForm(BoundType type, BindingScope scope, out Completion completion)
    {
        type = this.RegionValuesAt(type, JudgedAt(scope));
        if (this.ClassesOf(scope, out completion) is not { } classes)
        {
            return type;
        }

        this.ReadIdentityPremiseError(scope, type); // R7-C3 (F's C2 ruling 276 (4)): a Type of an erroneous class is a failed input
        return this.ClassForm(type, classes);
    }

    // Terminates on every table (design R4.1): from a Type of a class ClassForm descends only into its Member's components (an original
    // `s/T`'s is its target, as IdentityClasses.Component reads it), each a class graph edge: from a class with a finite expansion they lead to classes that ended before it
    // (EndClasses), and one without, on a cycle, has no Member here (ListedRoot); a class met again within one formation is the table's broken contract (InternalInvariant_Kd).
    private BoundType ClassForm(BoundType type, IdentityClasses classes)
    {
        if (!type.HasAbstractPart)
        {
            return type;
        }

        if (classes.FormOf(type) is { } known)
        {
            return known;
        }

        BoundType formed;
        var root = classes.FormClass(type, out var least, out var member);
        if (member is not null)
        {
            classes.EnterForm(root);
            try
            {
                formed = this.FormParts(member, classes);
                if (classes.Worst != IdentityClasses.One && classes.Target(type) is { IsAbstractType: false } written &&
                    this.FormParts(written, classes) is var own && !own.Components.SequenceEqual(formed.Components))
                {
                    // SPEC 8.2.3, Compared attributes: a part whose Origins are not proven equal to the Member's part's is of an erroneous class, which leaves
                    // each as written. A constructed Type over such a part keeps its own, so no value is given a Type that its parts do not have.
                    formed = own;
                }
            }
            finally
            {
                classes.LeaveForm(root);
            }
        }
        else
        {
            formed = root >= 0 ? least ?? type : this.FormParts(classes.Applied(type), classes); // R7-C3: a family application of no class forms as its instance
        }

        classes.SetForm(type, formed);
        return formed;
    }

    // A Type rebuilt over its parts' forms: a projection's subject by its class key (SPEC 8.3.3: the expansion never enters a
    // projection's subject), every other component and BU-60's held context by ClassForm. It prepares no storage (PLAN G4006): a storage
    // walk normalizes a Field's Type through here, and a reader of the formed Type's storage asks for it. An original `s/T`, interned
    // without a component, is `s` applied to its target (8.1.2, 8.2.3): under `T is X` its form is `s{o}/X`, of its own outer Origin. A layer or a target
    // of a made selector is formed from the form of the Type that it stands for (FormedOver): under `T.Item is ref{a}/X` its target is `X`.
    private BoundType FormParts(BoundType type, IdentityClasses classes)
    {
        var count = IdentityClasses.Arity(type);
        var components = this.RentTypes(count);
        try
        {
            var changed = false;
            for (var i = 0; i < count; i++)
            {
                var part = IdentityClasses.Component(type, i);
                components[i] = i == 0 && type.Kind == BoundTypeKind.AssociatedProjection ? this.ClassKey(part, classes) : this.ClassForm(part, classes);
                changed |= !ReferenceEquals(components[i], part);
            }

            var context = this.types.HeldInstance(type) is { } held ? this.types.MapHeld(type, this.ClassForm(held, classes)) : type.InstanceContext;

            var formed = !changed && ReferenceEquals(context, type.InstanceContext) ? type
                : type.Components.Count < count ? this.PairApplication(type.Symbol!, components[0], this.OuterOrigin(type))
                : this.WithContext(this.types.Rebuild(type, components.AsSpan(0, count), type.Origin, (BoundOrigin[])type.OriginArguments), context);
            return type.Stands is { } selected ? this.FormedOver(formed, selected, this.ClassForm(selected, classes)) : formed;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // The Type over its components' keys, whose class is asked again; the Type itself when no component's key differs. A Function Type of no
    // class, a closed one too, is keyed by its form (Spelled).
    private BoundType CongruentKey(BoundType type, IdentityClasses classes)
    {
        var count = type.Components.Count;
        if (count == 0 || !(type.ContainsParameter || type.HoldsPerCall))
        {
            return type;
        }

        var components = this.RentTypes(count);
        try
        {
            var changed = false;
            for (var i = 0; i < count; i++)
            {
                components[i] = this.ClassKey(type.Components[i], classes);
                changed |= !ReferenceEquals(components[i], type.Components[i]);
            }

            var rebuilt = changed ? this.types.Rebuild(type, components.AsSpan(0, count), type.Origin, (BoundOrigin[])type.OriginArguments) : type;
            return (changed ? classes.Representative(rebuilt) : null) ?? this.Spelled(rebuilt);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // SPEC 8.2.3 (Common Function Type: renaming changes nothing), 15.3.4: the per-call Origins of a signature are its own syntax's, so one Function Type
    // has a BoundType for each writing, which no congruence joins. The identity tables read each over a binder of its shape (TyCtxt.SignatureBinder), the
    // first that is not free in it, so equal Types have one form in every table, whichever was met first. A binder is free in a Type where a substitution
    // put its per-call Origin there (15.4.3: `(ref/i32) -> Window` gives its own to Window's clause over `(ref/i32) -> ref{o}/i32`): restated over it, the
    // Type would take that Origin for its own, and restated back it is another Type.
    private BoundType Spelled(BoundType type)
    {
        type = type.Binder is { } written ? Over(this, type, written) : type; // Its Origins by their numbers (InputNumber).
        for (var choice = 0; type.Binder is { } own && this.types.SignatureBinder(type, choice) is var binder && !ReferenceEquals(binder, own); choice++)
        {
            var restated = Over(this, type, binder);
            if (ReferenceEquals(Over(this, restated, own), type))
            {
                return restated;
            }
        }

        return type;

        static BoundType Over(Binding binding, BoundType signature, Koto binder)
        {
            var parts = binding.RestatedSignature(signature, binder, 0).Components;
            return binding.types.Intern(signature.Kind, null, signature.Semantics, [parts[0], parts[1]], binder: binder);
        }
    }

    // The table's part of the key: its least member per class (Representative) and the keys it keeps (cleared at Open with the rest).
    internal sealed partial class IdentityClasses
    {
        private readonly Dictionary<BoundType, BoundType> keys = new(ReferenceEqualityComparer.Instance); // ClassKey's answers (R7-C2c2)
        private readonly Dictionary<int, (BoundType? Least, BoundType? Member)> scanned = new(); // per class root: Representative's and Member's answers
        private readonly Dictionary<BoundType, BoundType> forms = new(ReferenceEqualityComparer.Instance); // ClassForm's answers (R7-C2c2 c2-4b)
        private readonly HashSet<int> forming = new(); // the class roots one formation is inside (ClassForm's termination guard)
        private readonly Dictionary<int, (int Start, int Count)> projections = new(); // ProjectionMembers' range per class root (G881)
        private readonly List<BoundType> projectionMembers = new();

        // Per projection, its key as a subject by the classes (Binding.SubjectKey).
        internal Dictionary<BoundType, (int Chain, BoundType Type)> SubjectKeys { get; } = new(ReferenceEqualityComparer.Instance);

        // PLAN G881: the projection members of a Type's class in Order, appended to `into`, where Members lists the class (ContractSolver's
        // row (5) walks them). Each class is scanned and sorted once per table, so a link of a parameter-only class costs a lookup.
        internal void ProjectionMembers(BoundType type, List<BoundType> into)
        {
            var root = this.ListedRoot(type);
            if (root < 0)
            {
                return;
            }

            if (!this.projections.TryGetValue(root, out var range))
            {
                var start = this.projectionMembers.Count;
                for (var m = this.head[root]; m >= 0; m = this.next[m])
                {
                    if (this.types[m].Kind == BoundTypeKind.AssociatedProjection)
                    {
                        this.projectionMembers.Add(this.types[m]);
                    }
                }

                range = (start, this.projectionMembers.Count - start);
                CollectionsMarshal.AsSpan(this.projectionMembers).Slice(range.Start, range.Count).Sort(static (x, y) => Order(x, y));
                this.projections[root] = range;
            }

            for (var i = range.Start; i < range.Start + range.Count; i++)
            {
                into.Add(this.projectionMembers[i]);
            }
        }

        // SPEC 8.2.3 Equivalents (PLAN G4100): what a Contract says that `open` is at every Origin, at the Origins of `open`, whatever they are: a call's own names in a recursion are the
        // caller's too, so the family answers and never the class of `open`. Null where no Contract says it.
        internal BoundType? Equivalent(BoundType open)
            => this.FamilyNode(open) is >= 0 and var family && this.AtFamily(family, open) is var form && !ReferenceEquals(form, open) ? form : null;

        // SPEC 8.2.3 (PLAN G4100): the one application of `open`'s family that the table lists, at Origins that a declaration gives, that `own` fits at a position of `variance`, by what a
        // premise makes the application one Type with; null for none and for several, of which none is preferred. A family's applications differ in their own Origins alone (SameFamily).
        internal BoundType? StatedApplication(BoundType open, BoundType own, OriginVariance variance, Koto use)
        {
            BoundType? found = null;
            for (var i = 0; open.OriginArguments.Count != 0 && i < this.types.Count; i++)
            {
                var stated = this.types[i];
                if (stated.Kind == BoundTypeKind.AssociatedProjection && this.SameFamily(stated, open) && !stated.OriginArguments.Any(binding.NamesFamilyParameter) &&
                    new RelationWalk(binding, binding, use, OriginPart.Judged).Fits(own, stated, variance))
                {
                    if (found is not null)
                    {
                        return null;
                    }

                    found = stated;
                }
            }

            return found;
        }

        // R7-C2c2: the table's key of a Type ClassKey formed from it, or null. Keys are a function of the closed table (no class joins
        // after Close), so each Type is keyed once per table; they go with the table at its next Open.
        internal BoundType? KeyOf(BoundType type) => this.keys.GetValueOrDefault(type);

        internal void SetKey(BoundType type, BoundType key) => this.keys[type] = key;

        // R7-C2c2: the key of a class in state One whose meets are complete, its least parameter or unresolved projection by Order (an
        // original `s/T` is one only where its Semantics admit a borrow, Scanned; a projection of an abstract subject: a projection of a constructed Type is its binding, SPEC 8.2.3 Structure; c2-4b) (shallowest
        // first), for any Type of it (ClassOf: a node, or a Type congruent with one, c2-4b), constructed ones included (c2-4); null for a
        // Type of no class, a class with no such member, or
        // an erroneous one (an erroneous class keys nothing). The table's finality is not read: it decides only reuse (ContractSolver's
        // kept rows).
        internal BoundType? Representative(BoundType type) => this.Formed(type).Least;

        // R7-C2c2 c2-4 (SPEC 8.2.3, 8.3.2; design R1.1, R1.2): the class's constructed member whose closed world decides an atom about
        // any member, a closed one (no parameter) first, else the least by Order (the more determined spelling; never premise order);
        // null as Representative. The members of a class in state One are identical, so any one decides. Its readers: MemberOf (the
        // atom judges' subjects); Refuted reads Scanned's.
        internal BoundType? Member(BoundType type) => this.Formed(type).Member;

        // R7-C2c2 c2-4b: the class ClassForm reads: its root (-1 for a Type of no class) with Scanned's Representative and Member (both
        // null for an erroneous or incomplete class, whose Types stay as written). A constructed subject's projection is its binding (SPEC
        // 8.2.3 Projections), so it is of its class once BindingGrounds joined it with one: a Member keeps the projections that its premise
        // or its binding's instance writes, which ContractType never read. Until then an identity premise about it may be an obligation
        // (8.2.3 Identity premises), which its class would answer by itself.
        internal int FormClass(BoundType type, out BoundType? least, out BoundType? member)
        {
            var root = this.Unjoined(type) ? -1 : this.ClassOf(type);
            (least, member) = root < 0 ? default : this.Formed(type);
            return root;
        }

        // A constructed subject's projection that BindingGrounds joined with no binding: of no class for a form (FormClass), which enters its parts.
        internal bool Unjoined(BoundType type) => this.OfConstructed(type) && !(this.node.TryGetValue(type, out var n) && this.selected.ContainsKey(n));

        internal BoundType? FormOf(BoundType type) => this.forms.GetValueOrDefault(type);

        // R7-C2c2 c2-4b (design R4.10): a projection of a constructed subject (its target a constructor) is that Type's declared
        // conformance's binding (SPEC 8.2.3 Projections), an obligation while the conformance is being declared (8.2.3 Identity
        // premises): no abstract Type, so it never represents a class (ContractTypeCore's (E) and ProjectionSpecification complete it, and
        // in a class's Member its class, FormClass).
        internal bool OfConstructed(BoundType type) => type.Kind == BoundTypeKind.AssociatedProjection && !this.Target(type.Components[0]).IsAbstractType;

        internal void SetForm(BoundType type, BoundType formed) => this.forms[type] = formed;

        internal void EnterForm(int root)
        {
            if (!this.forming.Add(root))
            {
                throw new InvalidOperationException("A class was formed again inside its own formation (InternalInvariant; R7-C2c2 c2-4b design R4.1).");
            }
        }

        internal void LeaveForm(int root) => this.forming.Remove(root);

        // Scanned's answers for a Type's class (ClassOf: any node, constructed ones included, or a Type congruent with one) that may be entered (ListedRoot).
        private (BoundType? Least, BoundType? Member) Formed(BoundType type) => this.Scanned(this.ListedRoot(type));

        // The one member scan behind both answers: of a class in state One whose meets are complete, once per table (its members are fixed after
        // Close), whatever the number asked. The Member is a constructor as the cycle marking counts it (Constructs), so every step from
        // a class into its Member's components is a class graph edge MarkCycleEdges marks (design R4.1). Its Kind list names the
        // members that may key a class (R7-M25: a Type parameter, the original `s/T` where a borrow is admitted among them, or an
        // associated projection), not SPEC 8.2.3's abstract Type, which the meets test by IsAbstractType. An owner-only application is
        // its target, a member too, so it is neither (DECISIONS R7-M461). No accepted class holds a pair application beside another
        // constructed member: if its premise is ever accepted, the pair application, whose Semantics are open, must not be the Member.
        private (BoundType? Least, BoundType? Member) Scanned(int root)
        {
            if (root < 0 || this.state[root] != One || this.incompleteClass[root])
            {
                return default;
            }

            if (!this.scanned.TryGetValue(root, out var answer))
            {
                BoundType? best = null;
                BoundType? complete = null;
                BoundType? open = null;
                for (var m = this.head[root]; m >= 0; m = this.next[m])
                {
                    var member = this.types[m];
                    binding.IdentityKeyWork++;
                    if (this.transparent[m])
                    {
                        continue; // named by it, the class would give its target a pair layer over itself, which no layer walk leaves
                    }

                    if (member.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection ||
                        (member.Kind == BoundTypeKind.AssociatedProjection && !this.OfConstructed(member)))
                    {
                        best = best is null || Order(member, best) < 0 ? member : best;
                    }

                    if (!this.Constructs(m))
                    {
                        continue; // an abstract Type is never the Member (design R4.1: Form's descents are cycle edges)
                    }
                    else if (!member.ContainsParameter)
                    {
                        complete = complete is null || Order(member, complete) < 0 ? member : complete;
                    }
                    else
                    {
                        open = open is null || Order(member, open) < 0 ? member : open;
                    }
                }

                this.scanned[root] = answer = (best, complete ?? open);
            }

            return answer;
        }
    }
}
