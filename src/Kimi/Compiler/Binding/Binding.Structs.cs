// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // PLAN G128's implementation limits on storage preparation (DECISIONS BU-12): the height of a Type's storage, and the Types on the
    // storage walk's path, the query's root included, which ends a Type that grows. Refused and Capped are the walk's two limits; a part
    // that does not substitute ends no walk (BU-36). A finished Type's mark is StorageRejected in place of its open position when its
    // storage reaches such a part.
    private const int StorageHeightLimit = 64;
    private const int StoragePathLimit = 256;
    private const int StorageRefused = int.MaxValue;
    private const int StorageCapped = int.MaxValue - 1;
    private const int StorageRejected = -1;

    // The storage walk's marks for the pass, by Type: a finished Type's height (StorageRefused when refused) with Open 0, or
    // StorageRejected when its storage is Rejected; or an open Type's position on the walk's stack (Open), which every query leaves empty;
    // ResetPass clears both, after a walk a fault aborted too.
    private readonly Dictionary<BoundType, (int Height, int Open, BoundType? Refused)> storageMarks = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundType> storageStack = new();

    private BoundType? storageRefused; // The first instance whose HeightLimit refused the walk, which its refused marks keep (PLAN G651 U2b R3.5).
    private HelperCaptures? helperCaptures;
    private ulong storageVersion;

    /// <summary>Storage preparation's verdict on a Type (DECISIONS BU-12, BU-36); a limit takes precedence, and the verdict depends on the
    /// Type alone. The order is the precedence, so the verdict of several parts in PrepareTypeStorage's own walk is the greatest (BU-38).
    /// Layout's Rejected (R5-M37) names the same fact over the parts it places.</summary>
    internal enum StorageOutcome : byte
    {
        /// <summary>Every part the storage reaches substitutes, within PLAN G128's limits.</summary>
        Prepared,

        /// <summary>Within the limits, the storage reaches a part that does not substitute: a Field or Case payload whose Type Binding did not
        /// bind, a dependent of that failure, never reported; in a complete compilation a broken contract.</summary>
        Rejected,

        /// <summary>The storage's height passes 64 or a walk from it passes 256 Types (PLAN G128's implementation limits).</summary>
        Limit,
    }

    internal BindingSymbol? SpecialReceiver(FunctionKoto function) => SpecialReceiverRows.GetValueOrDefault(function);

    // A Type's storage verdict (StorageOutcome): Limit when its height passes 64 or a walk from it passes 256 Types, else Rejected when it
    // reaches a part that does not substitute, else Prepared. A limit marks every Type left open Refused, each of which reaches the
    // refusing part; a capped walk unmarks them, since the cap depends on the path. Instance substitution never queries storage, so the
    // walk's stack is empty at entry.
    internal StorageOutcome PrepareTypeStorage(BoundType type)
    {
        if (this.storageStack.Count != 0)
        {
            throw new InvalidOperationException($"Storage preparation of {TyCtxt.Name(type)} was queried during another storage walk.");
        }

        var rejected = false;
        this.storageRefused = null;
        var height = this.StorageHeight(type, 1, out _, ref rejected);
        var refused = this.storageRefused;
        foreach (var open in this.storageStack)
        {
            if (height == StorageRefused)
            {
                this.storageMarks[open] = (StorageRefused, 0, refused);
            }
            else
            {
                this.storageMarks.Remove(open);
            }
        }

        this.storageStack.Clear();
        if (refused is not null)
        {
            this.AnswerSite(refused); // PLAN G651 U2b R3.5: a read of the refused instance, fresh or through the storage memo.
        }

        return height > StorageHeightLimit ? StorageOutcome.Limit : rejected ? StorageOutcome.Rejected : StorageOutcome.Prepared;
    }

    // A declared Type in the instance a substitution makes: its image (DeclaredImage: its binder's slots and stored Origins in one pass, a
    // Contract's Self the conforming Type), normalized in the binder's Constraint scope, its closures closed in the substitution (a
    // Type that names none takes them from an argument, which is of the body that gives it); null where one of these steps does not
    // complete. Its storage is not prepared.
    internal BoundType? StorageInstance(BoundType type, Subst subst)
    {
        var image = this.DeclaredImage(type, this.SubstitutionOf(subst), this.ModuleScope(subst.Binder), subst.Self);
        return image is not null && type.ContainsNested ? this.CloseNestedTypes(image, subst) : image;
    }

    // SPEC 6.3.4, 15.1.5, 16.3.1: what the receiver `self` of a constructor or destructor grants, the one decision the Place checks read
    // (DECISIONS BU-15); null for a node or symbol naming no such receiver. Every special receiver writes its own initialized Fields
    // (Writable) and lends them in either mode (Lends), no part of it gives up a Non-Copy value (CompleteTransfer) and no capture entry
    // takes it (Binding.Closures).
    // Parts: the authority its path gives every part (PathAuthority). Whole: whether a use of the whole receiver is judged by the
    // general rules under Parts (BindReference; a method call's Receiver Expression, BindCall), a borrow of the whole receiver then
    // being the helper borrow (HelperOrigin), which no Closure captures (JudgeHelperCaptures).
    // - Construction (6.3.4): an owner's path; the whole receiver is never named or acquired by a method call. A Field's Loan that lives
    //   at its completion meets the delivery of the object in A5 (DECISIONS R4-M156).
    // - Destruction (16.3.1): access equivalent to uniq/Self, so no part offers Take, a Copy one included; of the whole receiver only a
    //   shared borrow is valid (no Take, Copy, exclusive acquisition or assignment), the helper borrow.
    private static ReceiverAuthority? Receiver(Koto? node) => Receiver(node is IdentifierNameKoto name ? HirTables.Symbol(name) : null);

    private static ReceiverAuthority? Receiver(BindingSymbol? symbol)
        => symbol is { Name: "self", Declaration: FunctionKoto function } ? function switch
        {
            { IsConstructor: true } => new(SemanticsKind.Owner, Whole: false),
            { IsDestructor: true } => new(SemanticsKind.Uniq, Whole: true),
            _ => null,
        } : null;

    // The special receiver at the root of an inline part's path (a Field, Tuple element or constant-index element below it).
    private ReceiverAuthority? ReceiverOfPart(Koto place)
        => KotoHelper.UnwrapParentheses(place) is BinaryKoto part ? Receiver(this.OwnedPathRoot(part)) : null;

    // One row of the special-receiver table (Receiver).
    private readonly record struct ReceiverAuthority(SemanticsKind Parts, bool Whole);

    // A member selected directly on a special receiver (`self.f`) and the receiver's function, which the construction rules read (SPEC
    // 6.3.4, 11.7: own Fields used as storage and placed first).
    private static bool IsSpecialField(Koto node, out FunctionKoto function)
    {
        function = node is MemberAccessKoto { Left: IdentifierNameKoto left } && HirTables.Symbol(left) is { Declaration: FunctionKoto receiver } &&
            Receiver(left) is not null ? receiver : null!;
        return function is not null;
    }

    // A special receiver whose row refuses its whole use and which carries that record, BindCall's for a method call's Receiver
    // Expression (SPEC 6.3.4): the failed input that the call's adaptations and verdict read without judging it again (rule W).
    private bool RefusedReceiver(Koto? node) => Receiver(node) is { Whole: false } && this.RecordedFailure(node!) != BindingRequirement.None;

    // SPEC 16.3.1: the Origin of the helper borrow, a borrow of the whole receiver of a row with Whole (the destruction row): the
    // destructor's HelperSlot Projection (H), so every value that carries the helper borrow carries H (SPEC 15.6), while the receiver's
    // parts keep its own Projection, its ReceiverSlot; null for any other place. PlaceOrigin and SlotOrigin ask it first.
    private BoundOrigin? HelperOrigin(Koto place)
        => KotoHelper.UnwrapParentheses(place) is IdentifierNameKoto name && HirTables.Symbol(name) is { Declaration: FunctionKoto function } symbol &&
            Receiver(symbol) is { Whole: true } ? this.OriginAtom(function, OriginKind.Projection, HelperSlot) : null;

    // The helper borrow's Origin H of a function whose special receiver's row has Whole, once a borrow of the whole receiver interned it;
    // it is only looked up, never interned to check.
    private BoundOrigin? InternedHelper(FunctionKoto function)
        => Receiver(this.SpecialReceiver(function)) is { Whole: true } &&
            this.originAtoms.TryGetValue((function, OriginKind.Projection, HelperSlot, function, false), out var helper) ? helper : null;

    // SPEC 16.3.1, 7.7.2: no Closure created in the body of a destructor captures a value that carries its helper borrow (SPEC 15.6),
    // judged on Origins without flow (15.6.5) where the capture is made (an explicit entry, an omitted list's use), over the facts
    // recorded so far: the Origin through which the captured binding carries H, and H; null when it does not.
    private (BoundOrigin Carrier, BoundOrigin Helper)? HelperCarrier(FunctionKoto closure, BindingSymbol source)
        => source.Type is { } type && this.EnclosingHelper(closure) is { } helper && this.CarrierOf(type, helper, closure) is { } carrier
            ? (carrier, helper) : null;

    // The helper borrow's Origin H of the destructor whose body creates a Closure (InternedHelper).
    private BoundOrigin? EnclosingHelper(FunctionKoto closure)
    {
        for (var node = closure.Parent; node is not null; node = node.Parent)
        {
            if (node is FunctionKoto { IsAnonymous: false } named)
            {
                return this.InternedHelper(named);
            }
        }

        return null;
    }

    // SPEC 15.6.5: once a destructor's body is bound, every region source of its locals is recorded; a var a Closure captured before a
    // later value brought the helper borrow into its region is judged then, the one capture the capture site could not judge (OQ2).
    // Only a body that formed the helper borrow is walked.
    private void JudgeHelperCaptures(FunctionKoto function)
    {
        if (this.InternedHelper(function) is { } helper)
        {
            (this.helperCaptures ??= new(this)).Judge(function, helper);
        }
    }

    // A captured binding that now carries the helper borrow, which only a region's later source can bring: that source fails.
    private void JudgeHelperCapture(FunctionKoto closure, ClosureDef plan, BoundOrigin helper)
    {
        for (var i = 0; i < plan.Storage.Count; i++)
        {
            if (plan.Storage[i].Environment.Type is { } type && this.CarrierOf(type, helper, closure) is { } carrier)
            {
                this.FailLateHelperSource(closure, plan.Storage[i], carrier, helper);
            }
        }
    }

    // The storage height of a Type the walk meets as the path-th Type from the query's root, one strongly connected component at a time
    // (Tarjan; DECISIONS BU-12): an edge between two members of a component counts 0, an edge to a non-member 1 + its height, so every
    // member gets its component's height, the largest exit, when the member that opened the component closes it. The answer depends on
    // the Type alone. An open Type gives 0 and its stack position as low; StorageRefused when a height passes 64; StorageCapped past 256
    // Types on the path. Rejected is set when the Type reaches a part that does not substitute: each Type's walk keeps its own, as it keeps
    // its height, and ORs it into its caller's, so the member closing a component marks every member with the component's (all of them
    // reach each other) and a finished Type's mark gives its own. It reads storage metadata only; it never rebinds or selects a body.
    private int StorageHeight(BoundType type, int path, out int low, ref bool rejected)
    {
        low = int.MaxValue;
        if (this.storageMarks.TryGetValue(type, out var mark))
        {
            rejected |= mark.Open == StorageRejected;
            this.storageRefused ??= mark.Open <= 0 ? mark.Refused : null;
            low = mark.Open > 0 ? mark.Open : low;
            return mark.Open > 0 ? 0 : mark.Height;
        }

        if (path > StoragePathLimit)
        {
            return StorageCapped;
        }

        var position = this.storageStack.Count + 1;
        this.storageStack.Add(type);
        this.storageMarks[type] = (0, position, null);
        var height = 0;
        var lowest = position;
        var own = false;
        var failure = this.StorageParts(type, path + 1, ref height, ref lowest, ref own);
        rejected |= own;
        if (failure != 0 || lowest < position)
        {
            low = lowest;
            return failure != 0 ? failure : height;
        }

        for (var i = position - 1; i < this.storageStack.Count; i++)
        {
            this.storageMarks[this.storageStack[i]] = (height, own ? StorageRejected : 0, null);
        }

        this.storageStack.RemoveRange(position - 1, this.storageStack.Count - position + 1);
        return height;
    }

    // Walks a Type's parts in order (a struct's or enum's base, Fields and Case payload Tuples, then its components): 0, or the limit that
    // ends the walk. A Field or Case that did not substitute (null) is rejected and walked past, its siblings walked (DECISIONS BU-37); an
    // instance whose stored Type passes IMPL A.4's height (its HeightLimit, R7-T1) is refused, a limit.
    private int StorageParts(BoundType type, int path, ref int height, ref int lowest, ref bool rejected)
    {
        if (AdtDef.IsStruct(type) || AdtDef.IsEnum(type))
        {
            var instance = this.Instance(type);
            if (instance.HeightLimit)
            {
                this.storageRefused ??= type;
                return StorageRefused;
            }

            var failure = instance.Base is { } parent ? this.StorageEach([parent], path, ref height, ref lowest, ref rejected) : 0;
            failure = failure != 0 ? failure : this.StorageEach(instance.Fields, path, ref height, ref lowest, ref rejected);
            failure = failure != 0 ? failure : this.StorageEach(instance.Cases, path, ref height, ref lowest, ref rejected);
            if (failure != 0)
            {
                return failure;
            }
        }

        return this.StorageEach((BoundType[])type.Components, path, ref height, ref lowest, ref rejected);
    }

    // Raises height over parts: a part that reaches an open Type is a member of the component (no level), any other an exit (1 + its
    // height); lowest takes the lowest open position a part reaches; a part that does not substitute (null) is rejected and walked past.
    // 0, or the limit that ends the walk.
    private int StorageEach(ReadOnlySpan<BoundType?> parts, int path, ref int height, ref int lowest, ref bool rejected)
    {
        foreach (var part in parts)
        {
            if (part is null)
            {
                rejected = true;
                continue;
            }

            var value = this.StorageHeight(part, path, out var low, ref rejected);
            if (value > StorageHeightLimit)
            {
                return value;
            }

            height = Math.Max(height, low == int.MaxValue ? value + 1 : value);
            lowest = Math.Min(lowest, low);
            if (height > StorageHeightLimit)
            {
                return StorageRefused;
            }
        }

        return 0;
    }

    private void IndexSpecialReceiver(FunctionKoto function, BindingScope scope)
    {
        if (!function.IsConstructor && !function.IsDestructor)
        {
            return;
        }

        // The kept slot is read and written first: a later column write may carve a page and move the arena it points into.
        var receiver = SpecialReceiverRows.Slot(function) ??= new("self", BindingSymbolKind.Parameter, function, scope) { Slot = ReceiverSlot };
        receiver.Scope = scope;
        receiver.Type = null; // BindSchemas sets it.
        if (!scope.Values.TryAdd("self", receiver))
        {
            // SPEC 9.3: the written `self` repeats the implicit receiver, which declares at the function itself (no first node). Numbered:
            // the function may also be a Signature group's first or later, whose record is numbered beside this one (FailDuplicate).
            this.RecordNumbered(function, BindingRequirement.Duplicate, []);
        }
    }

    // `recorded` as Member's: the construction (not callable, absent), what its absence rests on (FailConstructorAbsence), the qualifier's
    // lookup or projection, or none (its miss).
    private BindingSymbol? ConstructorMember(MemberAccessKoto member, BindingScope scope, out Koto? recorded)
    {
        recorded = member;
        if (member.Parent is not InvocationKoto invocation || !ReferenceEquals(invocation.Method, member))
        {
            this.Record(member, BindingRequirement.NotCallable, []);
            return null;
        }

        var path = this.NamePath(member.Left, scope, arity: Omitted);
        var projection = path.End == PathEnd.Projection ? UseNode(member.Left) as MemberAccessKoto : null;
        Koto? projectionRecorded = null;
        var projected = projection is not null ? this.BindAssociatedProjection(projection, scope, this.TypeContext(projection), out projectionRecorded) : null;
        if (path.Symbol is null && projected is null)
        {
            // A qualifier that names no Type is reported by the call as missing or inaccessible (BindCall), or rests on what its lookup read.
            recorded = path.Recorded ?? projectionRecorded ?? (this.ReadFailed(member.Left) ? member.Left : null);
            return null;
        }

        // SPEC 6.3.2, 8.5.2: a projection qualifier constructs its normal form.
        var type = projected is not null ? this.PublishLevels(member.Left, projected) : this.ConstructorQualifierType(member.Left, path.Symbol!, scope);

        // R7-C3 (F's C2 ruling 226, C-i; SPEC 6.3.2, 8.5.2, 8.2.3): the construction's declaring Type is the qualifier's class form in the
        // use's view, published once by this selection (memberSelections), and what an absence is judged on; the qualifier keeps its Type as written.
        var declaring = type is null ? null : this.ClassForm(type, scope, out _);
        if (declaring is not { Semantics: SemanticsKind.Owner, Symbol.Declaration: StructKoto declaration } ||
            !this.scopes[declaration].Values.TryGetValue("init", out var group))
        {
            if (type is null)
            {
                recorded = member.Left; // SPEC 23.1.2: a qualifier without a Type is the miss's input.
                return null;
            }

            // DECISIONS BU-61, BU-184 (SPEC 23.1.2): a projection that stays one names no structure; its absence names the projection's use,
            // the qualifier formed above.
            this.FailConstructorAbsence(member, declaring!, out recorded, projected is null ? null : projection);
            return null;
        }

        if (this.AccessibleConstructor(group, scope) is not { } constructor)
        {
            this.PublishHiddenMember(member, group);
            return null;
        }

        // SPEC 6.3.2: never on a receiver; no lookup. The selection publishes the declaring Type (memberSelections; C-i).
        recorded = null;
        return this.PublishMemberAccess(member, constructor, null, LookupRole.Qualifier, new MemberSelection(constructor, declaring, null));
    }

    // SPEC 6.3.2, 9.4: the first of a structure's constructors that the use may access, where a written construction's or base call's group begins,
    // as a member's does (FindMember). Where none is, the use is an access failure before any candidate is judged, whatever its arguments are.
    private BindingSymbol? AccessibleConstructor(BindingSymbol group, BindingScope use)
    {
        var constructor = group;
        while (constructor is not null && !this.Accessible(constructor, use))
        {
            constructor = constructor.Next;
        }

        return constructor;
    }

    private BoundType? ConstructorQualifierType(Koto syntax, BindingSymbol symbol, BindingScope scope)
    {
        var unwrapped = UnwrapTypeSyntax(syntax);
        if (unwrapped is SyntaxFormKoto { Akind: KotoKind.RootName, Operands.Length: 1 } root)
        {
            unwrapped = UnwrapTypeSyntax(root.Operands[0]);
        }

        if (unwrapped is GenericsKoto || symbol.SelfOf is not null || this.NamedAliasOf(syntax) is not null ||
            symbol.Declaration is not StructKoto { GenericParameterNodes.Count: > 0 })
        {
            return this.EnumQualifierType(syntax, symbol, scope, null);
        }

        if (FailedQualifierPart(syntax) is { } failed)
        {
            return this.CompleteDependent(syntax, failed); // SPEC 23.1.2: no Type is inferred over a refused segment.
        }

        var type = this.ConstructionTargetType(syntax, symbol, scope, null);
        HirTables.WriteSymbol(syntax, symbol);
        return this.PublishLevels(syntax, type);
    }

    private BoundType? BindBaseConstructor(SyntaxFormKoto node, BindingScope scope)
    {
        if (node.Parent is InvocationKoto { Parent: FunctionKoto { IsConstructor: true } constructor } call &&
            ReferenceEquals(call.Method, node) && ReferenceEquals(constructor.BaseInitializer, call))
        {
            if (this.BaseConstructorGroup(constructor, out var parent) is { } group)
            {
                if (this.AccessibleConstructor(group, scope) is { } initializer)
                {
                    return this.BindReference(node, initializer, scope);
                }

                this.RecordAccess(node, group, null);
                return null;
            }

            if (parent is not null)
            {
                return this.FailConstructorAbsence(node, parent, out _);
            }

            // SPEC 23.1.2 (PLAN G651 a2, B5): a clause that gives the selection no base (no Type, an inline cycle) has its record; the base
            // call rests on the struct's. With no clause, `: base(..)` without a base is the call's own error (SPEC 6.3.3).
            if (HirTables.Symbol(constructor)!.Scope.Owner is StructKoto { BaseClause: not null } declared)
            {
                return this.CompleteDependent(node, declared);
            }
        }

        return this.Record(node, BindingRequirement.InvalidTypeFormation, []);
    }

    // SPEC 6.3.3: the direct base's constructor group seen from a derived constructor, and the base Type it constructs.
    private BindingSymbol? BaseConstructorGroup(FunctionKoto constructor, out BoundType? parent)
    {
        parent = HirTables.Symbol(constructor)!.Scope.Owner is StructKoto owner ? this.SelectionBase(owner) : null;
        return parent?.Symbol?.Declaration is StructKoto declaration && this.scopes[declaration].Values.TryGetValue("init", out var group) ? group : null;
    }

    // SPEC 6.3.6, 22.1: a Type without constructors is a located absence at its construction or base call. A derived structure whose
    // omitted base clause selects no base constructor has none either; an Unknown premise that can change that selection leaves it
    // unproven, and a selection resting on another failure is derived from it. `type` is the constructed Type as the caller's class reading forms
    // it (SPEC 8.2.3), so a structure that the premises give has the absence of its own name. One they leave without a structure has none (SPEC
    // 6.3.2), but in contradictory ones it rests on their record, and in a Limited reading on the limit's refusal (SPEC 8.3.3). An explicit
    // constructor and an eligible structure's undecided one are its `init` group's, so neither reaches here.
    // `recorded` is where the failure is recorded: the node, or the input that a derived one rests on, which a later check may fail (the
    // base clause).
    private BoundType? FailConstructorAbsence(Koto node, BoundType type, out Koto? recorded, Koto? projection = null)
    {
        recorded = node;
        var structure = type is { Semantics: SemanticsKind.Owner, Symbol.Declaration: StructKoto declaration } ? declaration : null;
        if (structure is { ConstructorAvailability: ConstructorAvailability.Explicit or ConstructorAvailability.Eligible })
        {
            this.implicitConstructorDecisions.TryGetValue(structure, out var decision); // None: Selected, the zero.
            return decision.Outcome switch
            {
                OmittedBaseOutcome.NoBaseConstructor or OmittedBaseOutcome.NoneApplicable =>
                    this.RecordConstructorAbsence(node, BindingRequirement.MissingName, type, (ConstructorAbsence)decision.Outcome, null, structure.BaseClause),
                OmittedBaseOutcome.Unproven => this.RecordConstructorAbsence(node, BindingRequirement.UnprovenConstraint, type, ConstructorAbsence.Unproven, decision.Cause, structure.BaseClause),
                OmittedBaseOutcome.Dependent when decision.Cause is { } cause => this.CompleteDependent(node, recorded = cause),
                _ => this.Record(node, BindingRequirement.Internal, []),
            };
        }

        var scope = this.ConstraintScope(node);
        if (this.IdentityPremiseErrorRead(scope, type, null)?.Use is { } premise)
        {
            return this.CompleteDependent(node, recorded = premise);
        }

        if (HasTypeIdentity(scope) && this.ReadIdentityLimit(node, scope, this.ClassesOf(scope, out _)))
        {
            return null;
        }

        var absence = structure is { ConstructorAvailability: ConstructorAvailability.MissingInitializer, UninitializedField: not null } ? ConstructorAbsence.MissingInitializer
            : type.IsWrappingInteger || structure is { ConstructorAvailability: ConstructorAvailability.CompilerManaged } ? ConstructorAbsence.CompilerManaged : ConstructorAbsence.NoConstructor;
        return this.RecordConstructorAbsence(node, BindingRequirement.MissingName, type, absence, null, absence == ConstructorAbsence.MissingInitializer ? structure!.UninitializedField!.NameKoto : null, projection);
    }

    // SPEC 6.3.6, 22.1: an absence's problem: its row (Reason), the construction or base call (Related, role 0) with the Type it constructs
    // (Instance), and the unproven premise (role 1) and the omitted base clause or the Field without an initializer (role 2) its row names.
    private BoundType? RecordConstructorAbsence(Koto node, BindingRequirement failure, BoundType type, ConstructorAbsence absence, Koto? premise, Koto? part, Koto? projection = null)
    {
        var site = SourceRef.Of(node);
        Span<ProblemFact> facts = [new(ProblemFactKind.Reason, site, (long)absence), new(ProblemFactKind.Related, site, 0), new(ProblemFactKind.Instance, site, this.report.Keep(type)), default, default, default];
        var count = 3;
        if (premise is not null)
        {
            facts[count++] = new(ProblemFactKind.Related, this.FactSite(premise), 1);
        }

        if (part is not null)
        {
            facts[count++] = new(ProblemFactKind.Related, this.FactSite(part), 2);
        }

        if (projection is not null)
        {
            facts[count++] = this.Cause(projection); // Its conformance is judged after the bodies.
        }

        return this.Record(node, failure, facts[..count]);
    }

    // An absence's record from its facts: the related premise, base clause or Field and the Note its row states, read from the kept
    // Type and the related locations. The Note stays, since CLI and LSP rows pin it (DECISIONS R7-M62, E2-5b, Notes).
    private void ReportConstructorAbsence(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var absence = (ConstructorAbsence)facts[0].Value;
        var type = this.report.Value(facts[2]);
        var name = DiagnosticTypeName(type);
        Koto? premise = null, part = null;
        foreach (ref readonly var fact in facts[3..])
        {
            if (fact.Value == 1)
            {
                premise = this.compilation.SyntaxOf(fact.Site);
            }
            else
            {
                part = this.compilation.SyntaxOf(fact.Site);
            }
        }

        if (absence is ConstructorAbsence.NoBaseConstructor or ConstructorAbsence.NoneApplicable or ConstructorAbsence.Unproven)
        {
            // The decision is made once, from the derived declaration, so its Types are the declaration's own.
            var clause = part!;
            var declared = DiagnosticTypeName(this.SelfType(type.Symbol!));
            var baseName = HirTables.TypeOf(clause) is { } baseType ? DiagnosticTypeName(baseType) : clause.ToString();
            var omitted = declared == name ? "its omitted base clause" : $"the omitted base clause of {declared}";
            if (absence == ConstructorAbsence.Unproven)
            {
                // SPEC 6.3.6, 8.3.3: the synthesized constructor is decided once, generically, from the derived declaration.
                var note = $"{name} has a synthesized constructor only when {omitted} selects a constructor of {baseName}; an Unknown premise of a candidate can change that selection, and the constructor is decided once for every {declared} (SPEC 6.3.6, 8.3.3)";
                if (premise is not null)
                {
                    node.ReportIn(store, problem.Requirement, problem.Code, evidence: [name, "init", premise.ToString()], note: note, related: [("constraint", premise, "unproven premise"), ("declaration", clause, "omitted base clause")]);
                }
                else
                {
                    node.ReportIn(store, problem.Requirement, problem.Code, evidence: [name, "init"], note: note, related: [("declaration", clause, "omitted base clause")]);
                }

                return;
            }

            var reason = absence == ConstructorAbsence.NoBaseConstructor ? $"{baseName} has no constructor" : $"no constructor of {baseName} applies without arguments";
            node.ReportIn(store, problem.Requirement, problem.Code, note: $"{name} has no constructor: {omitted} selects none, since {reason} (SPEC 6.3.6)", related: [("declaration", clause, "omitted base clause")]);
        }
        else if (absence == ConstructorAbsence.MissingInitializer)
        {
            node.ReportIn(store, problem.Requirement, problem.Code, note: $"{name} has no constructor: its Field {((IdentifierNameKoto)part!).IdentifierName} has no initializer, so none is synthesized (SPEC 6.3.6)", related: [("declaration", part!, "no initializer")]);
        }
        else if (absence == ConstructorAbsence.CompilerManaged)
        {
            node.ReportIn(store, problem.Requirement, problem.Code, note: $"{name} is a Kimi Type whose representation the compiler manages; it has only the constructors its declaration declares (SPEC 22.1)");
        }
        else
        {
            var subject = type.Kind == BoundTypeKind.Parameter ? "The Type parameter " + name : name;
            node.ReportIn(store, problem.Requirement, problem.Code, note: $"{subject} declares no constructor; only a structure declares constructors (SPEC 6.3)");
        }
    }

    // SPEC 6.3.6, 22.1: why a construction or base call has no constructor (the absence's Reason row): an omitted base clause's outcome
    // (OmittedBaseOutcome's rows), a Field without an initializer, a Type whose representation the compiler manages, or a Type that
    // declares none. The first three rows are OmittedBaseOutcome's by value (the omitted base's record converts its outcome), so a new
    // OmittedBaseOutcome row that is an absence adds its row here; no switch maps them, since a switch over an enum needs a discard arm.
    private enum ConstructorAbsence : byte
    {
        NoBaseConstructor = (byte)OmittedBaseOutcome.NoBaseConstructor,
        NoneApplicable = (byte)OmittedBaseOutcome.NoneApplicable,
        Unproven = (byte)OmittedBaseOutcome.Unproven,
        MissingInitializer = 16,
        CompilerManaged,
        NoConstructor,
    }

    // SPEC 6.3, 10.8.1: the Type that `call` constructs as it is written: the base Type of a base constructor call's structure, or its qualifier's (ConstructorMember's published
    // declaring Type, C-i); an Origin that the qualifier leaves out is null or absent.
    private BoundType WrittenConstruction(InvocationKoto call)
        => call.Parent is FunctionKoto { IsConstructor: true } constructor && ReferenceEquals(constructor.BaseInitializer, call)
            ? this.SelectionBase((StructKoto)HirTables.Symbol(constructor)!.Scope.Owner)!
            : this.memberSelections[(MemberAccessKoto)call.Method!].DeclaringType!;

    // SPEC 15.6.4 step 1, 10.8.1: `type`, the Type that `call` constructs, as a trial of its constructor reads it: each Origin that is not written is the call's region for that slot
    // (DeclaringSlotRegion), a variable of the one solve (OriginInference.SolvesDeclaringSlot), which gives it its value there (SlotSolution.RestoreSlotValues).
    private BoundType OpenConstruction(InvocationKoto call, BoundType type)
    {
        var count = HirTables.Symbol(type.Symbol!.Declaration)!.Schema!.Origins.Count;
        if (count == 0)
        {
            return type;
        }

        var written = this.WrittenConstruction(call).OriginArguments;
        var origins = this.originScratch.Rent(count);
        for (var i = 0; i < count; i++)
        {
            origins[i] = (i < written.Count ? written[i] : null) ?? this.DeclaringSlotRegion(call, i);
        }

        var opened = this.WithOrigins(type, null, origins.AsSpan(0, count));
        this.originScratch.Return(origins, clearArray: true);
        return opened;
    }

    /// <summary>The `specialReceivers` family's one accessor (DECISIONS BU-220): a kept family, a constructor's or destructor's receiver
    /// <c>self</c> (SPEC 6.3) kept in its function's module's NodeColumns at the function's SyntaxId, made once and reset in place by each
    /// pass's indexing (IndexSpecialReceiver).</summary>
    private readonly struct SpecialReceiverRows
    {
        internal static ref BindingSymbol? Slot(FunctionKoto function) => ref HirTables.Of(function).Families.Receivers.Ref(function.SyntaxId);

        internal static BindingSymbol? GetValueOrDefault(FunctionKoto function) => function.SyntaxOwner is { } table ? HirTables.In(table).Families.Receivers.Get(function.SyntaxId) : null;
    }

    // One reusable visitor walks a destructor's body to each Closure it creates, judging the bound ones; it stops at a Closure, whose
    // storage holds every binding its nested Closures forward, and at a nested declaration (a container or named function).
    private sealed class HelperCaptures(Binding binding) : KotoVisitor
    {
        private BoundOrigin helper = null!;

        public void Judge(FunctionKoto function, BoundOrigin helper)
        {
            this.helper = helper;
            function.VisitChildren(this);
        }

        public override void Visit(Koto node)
        {
            if (node is FunctionKoto closure && ClosureDef.Of(closure) is { } plan)
            {
                binding.JudgeHelperCapture(closure, plan, this.helper);
            }

            if (node is not (FunctionKoto or DeclarationContainerKoto))
            {
                node.VisitChildren(this);
            }
        }
    }
}
