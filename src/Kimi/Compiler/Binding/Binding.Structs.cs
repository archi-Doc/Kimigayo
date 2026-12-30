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

    // JoinOwnerBounds' relations, `Longer outlives Shorter` in Cases (OriginInference.WellFormed's), with whether Longer is a Type argument's, a value of
    // the caller's and no slot; collected once per construction, a nested construction's stack above them.
    private readonly List<(BoundOrigin Longer, bool Value, BoundOrigin Shorter, RegionCases Cases)> ownerBounds = new();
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
    // (Writable), no part of it gives up a Non-Copy value (CompleteTransfer) and no capture entry takes it (Binding.Closures).
    // Parts: the authority its path gives every part (PathAuthority). Whole: whether a use of the whole receiver is judged by the
    // general rules under Parts (BindReference; a method call's Receiver Expression, BindCall), a borrow of the whole receiver then
    // being the helper borrow (HelperOrigin), which no Closure captures (JudgeHelperCaptures). LendsFields: whether its writable Fields
    // are lent exclusively (LendsPlace); where SPEC lends them but Binding does not, the exclusive borrow is a located
    // Unsupported_Kd (AccessFailure).
    // - Construction (6.3.4): an owner's path; the whole receiver is never named or acquired by a method call. Its Fields are not
    //   lent exclusively until PLAN G166 models the Loans A5 lacks (6.3.4's "Field borrows end before completion"); LendsFields
    //   then goes.
    // - Destruction (16.3.1): access equivalent to uniq/Self, so no part offers Take, a Copy one included; of the whole receiver only a
    //   shared borrow is valid (no Take, Copy, exclusive acquisition or assignment), the helper borrow.
    private static ReceiverAuthority? Receiver(Koto? node) => Receiver(node is IdentifierNameKoto name ? HirTables.Symbol(name) : null);

    private static ReceiverAuthority? Receiver(BindingSymbol? symbol)
        => symbol is { Name: "self", Declaration: FunctionKoto function } ? function switch
        {
            { IsConstructor: true } => new(SemanticsKind.Owner, Whole: false, LendsFields: false),
            { IsDestructor: true } => new(SemanticsKind.Uniq, Whole: true, LendsFields: true),
            _ => null,
        } : null;

    // The special receiver at the root of an inline part's path (a Field, Tuple element or constant-index element below it).
    private ReceiverAuthority? ReceiverOfPart(Koto place)
        => KotoHelper.UnwrapParentheses(place) is BinaryKoto part ? Receiver(this.OwnedPathRoot(part)) : null;

    // One row of the special-receiver table (Receiver).
    private readonly record struct ReceiverAuthority(SemanticsKind Parts, bool Whole, bool LendsFields);

    // A member selected directly on a special receiver (`self.f`) and the receiver's function, which the construction rules read (SPEC
    // 6.3.4, 11.7: own Fields used as storage and placed first).
    private static bool IsSpecialField(Koto node, out FunctionKoto function)
    {
        function = node is MemberAccessKoto { Left: IdentifierNameKoto left } && HirTables.Symbol(left) is { Declaration: FunctionKoto receiver } &&
            Receiver(left) is not null ? receiver : null!;
        return function is not null;
    }

    // SPEC 10.8.1, 6.5.2: the Origin arguments an expected result supplies to a construction of `declaration`, only by direct structural
    // match with an owner Type of that declaration (never by inverting a borrow, object creation, upcast, conversion or associated
    // projection); null for any other expected Type. Structure and Case constructions both read it.
    private static IReadOnlyList<BoundOrigin>? ExpectedConstructionOrigins(BoundType? expected, BindingSymbol? declaration)
        => expected is { Semantics: SemanticsKind.Owner } && ReferenceEquals(expected.Symbol, declaration) ? expected.OriginArguments : null;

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
        receiver.Type = (scope.Parent is { } parent ? HirTables.Symbol(parent.Owner) : null)?.Type;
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
        var projected = projection is not null ? this.BindAssociatedProjection(projection, scope, this.TypeContext(projection, scope), out projectionRecorded) : null;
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
            !this.scopes[declaration].Values.TryGetValue("init", out var constructor))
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

        // SPEC 6.3.2: never on a receiver; no lookup. The selection publishes the declaring Type (memberSelections; C-i).
        recorded = null;
        return this.PublishMemberAccess(member, constructor, null, LookupRole.Qualifier, new MemberSelection(constructor, declaring, null));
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
            if (this.BaseConstructorGroup(constructor, out var parent) is { } initializer)
            {
                return this.BindReference(node, initializer, scope);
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
                OmittedBaseOutcome.NoBaseConstructor or OmittedBaseOutcome.NoneApplicable or OmittedBaseOutcome.Ambiguous =>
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

        if (HasTypeIdentity(scope) && this.ReadIdentityLimit(node, scope, this.ClassesOf(scope, [type], out _)))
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

        if (absence is ConstructorAbsence.NoBaseConstructor or ConstructorAbsence.NoneApplicable or ConstructorAbsence.Ambiguous or ConstructorAbsence.Unproven)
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

            var reason = absence switch
            {
                ConstructorAbsence.NoBaseConstructor => $"{baseName} has no constructor",
                ConstructorAbsence.NoneApplicable => $"no constructor of {baseName} applies without arguments",
                _ => $"more than one constructor of {baseName} applies without arguments",
            };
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
    // declares none. The first four rows are OmittedBaseOutcome's by value (the omitted base's record converts its outcome), so a new
    // OmittedBaseOutcome row that is an absence adds its row here; no switch maps them, since a switch over an enum needs a discard arm.
    private enum ConstructorAbsence : byte
    {
        NoBaseConstructor = (byte)OmittedBaseOutcome.NoBaseConstructor,
        NoneApplicable = (byte)OmittedBaseOutcome.NoneApplicable,
        Ambiguous = (byte)OmittedBaseOutcome.Ambiguous,
        Unproven = (byte)OmittedBaseOutcome.Unproven,
        MissingInitializer = 16,
        CompilerManaged,
        NoConstructor,
    }

    // SPEC 6.3, 10.1: the constructed Type, its Origins formed from the arguments before the candidate's trial. Each argument is adapted
    // as the trial adapts it, a missing spelling deferred, and the probe keeps no acquisition fact: the trial records its own, which names
    // the spelling only when it is the candidate's one obstacle (SPEC 10.1 step 5; PLAN G453). A slot no argument fixes is no mismatch
    // (SPEC 10.8; PLAN G463): the expected result fills it by direct match with an owner Type of this declaration (SPEC 10.8.1), and any
    // other one (after a Never or waiting argument, or none) is a region of the call (SPEC 15.3.6, DECISIONS BU-104), which its uses bound.
    // `inferred` holds the owner's Type slots that an inferred construction's selected candidate has solved, whose explicit form this is then
    // (SPEC 10.8.1; PLAN G2143): none before its trial, so its Origins' bounds wait for them; those that no waiting part gives, before its
    // waiting parts are completed at this Type; every one, where the construction's own Type is formed. A slot still open names no Origin and
    // bounds none. Each time the arguments that the call did not complete at this Type are matched at the declared Type, so they give the
    // same Origins: a slot of a layer that only the solved Type arguments form stays the call's region, which every argument's row bounds, a
    // literal's temporary too.
    private BoundType ConstructorType(in CallEvaluation evaluation, int candidate, FunctionKoto function, ReadOnlySpan<BoundType?> inferred)
    {
        var call = evaluation.Call;
        var mapping = evaluation.MappingOf(candidate);
        var owner = (StructKoto)HirTables.Symbol(function)!.Scope.Owner;
        var baseInitializer = call.Parent is FunctionKoto { IsConstructor: true } constructor && ReferenceEquals(constructor.BaseInitializer, call);
        var type = baseInitializer
            ? this.SelectionBase((StructKoto)HirTables.Symbol((FunctionKoto)call.Parent!)!.Scope.Owner)!
            : this.memberSelections[(MemberAccessKoto)call.Method!].DeclaringType!; // ConstructorMember's published declaring Type (C-i)
        var count = HirTables.Symbol(owner)!.Schema!.Origins.Count;
        if (count == 0)
        {
            return type;
        }

        var acquisition = this.acquisitionFailure;
        var origins = this.originScratch.Rent(count);
        var declared = this.WithoutOwnOrigins(type, origins.AsSpan(0, count));
        Array.Clear(origins, 0, count);
        try
        {
            // SPEC 10.8.1, 10.2: each argument is adapted as the trial adapts it, at the pattern under the slots its construction Type fixes,
            // an own slot an inferred construction leaves open marked as the framed seeding marks it (OpenConstructionSlot).
            Span<bool> open = stackalloc bool[type.Components.Count];
            for (var i = 0; i < open.Length; i++)
            {
                open[i] = OpenConstructionSlot(owner, type, this.InfersConstruction(call), i);
            }

            var fixedSlots = ConstructionSlots(function, type) with { Open = open };
            for (var i = 0; i < call.ArgumentNodes.Count; i++)
            {
                var slot = mapping[i];
                if (!evaluation.CompletedWaiting[i] && HirTables.TypeOf(function.Parameters[slot].Type) is { } pattern && HirTables.TypeOf(call.ArgumentNodes[i]) is { } actual &&
                    this.AdaptInput(call.ArgumentNodes[i], FixedPattern.Of(this, pattern, fixedSlots, default), actual, evaluation.Scope, null, null, out var adapted, out _, out _, deferAcquisition: true))
                {
                    this.MatchInputOrigins(this.StoredType(pattern, declared)!, adapted, owner, origins, []);
                }
            }

            // SPEC 6.1, 15.3.1: a slot that the qualifier gives is no argument's to propose, also where it gives the declaration's own Origin (`Self`,
            // `Cursor{self.at}`), which the pattern names like an open one.
            for (var i = 0; i < type.OriginArguments.Count; i++)
            {
                origins[i] = type.OriginArguments[i] ?? origins[i];
            }

            type = this.SolvedConstruction(type, inferred);
            var supplied = ExpectedConstructionOrigins(evaluation.Expected, type.Symbol);
            if (!inferred.IsEmpty || !this.InfersConstruction(call))
            {
                this.JoinOwnerBounds(call, function, type, inferred, supplied, origins.AsSpan(0, count), evaluation.Scope);
            }

            for (var i = 0; i < count; i++)
            {
                origins[i] ??= i < supplied?.Count ? supplied[i] : this.DeclaringSlotRegion(call, i);
            }

            return this.WithOrigins(type, null, origins.AsSpan(0, count));
        }
        finally
        {
            this.originScratch.Return(origins, clearArray: true);
            this.acquisitionFailure = acquisition;
        }
    }

    // `type` with each Type slot that `inferred` solves; one still open stays its own parameter, which names no Origin.
    private BoundType SolvedConstruction(BoundType type, ReadOnlySpan<BoundType?> inferred)
    {
        var components = this.RentTypes(type.Components.Count);
        try
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                components[i] = (i < inferred.Length ? inferred[i] : null) ?? type.Components[i];
            }

            return this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), type.Origin, (BoundOrigin[])type.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // SPEC 10.8.1, 15.6.4 step 3, 15.3.6 (PLAN G966, G2143; DECISIONS R7-M321): the upper bounds of the constructed Type `type`'s Origins
    // `origins`, as a function's and an Enum's solve take them (CollectDeclaredRelations, CollectInputPremises): its Type's clauses
    // (NextClause) and the well-formedness premises of each instantiated input of `function`, a default's too, the declared parameter Type
    // beside its Type at the use (PartTypeIn), as a body reads a part: an Origin that the declared Type names is a slot, and one that a Type
    // argument holds is the caller's value, in the owner's own body too, where both are one Origin (PLAN G2143). A longer end that names an
    // Origin the constructor quantifies (its own Origins, a nested Function Type's, also as an operand of a meet) is in callee terms, which
    // the trial solves, and no bound here (SPEC 10.8; QuantifiedBy, as CollectOriginInference reads it). Three readings make the one
    // rule (o757 ruling 7, Q1 with F): (1) a declared end that a Type argument gives is that argument's image, and bounds no slot while the
    // construction leaves the argument open (OwnerAtom, by `inferred`, as ConstructorType's); (2) an input premise bounds in the
    // cases of its Condition (the per-case column below); (3) a formation row of some Semantics cases bounds no slot and fixes none (its
    // use judges it, FormOwnClauses), an every-case row's owned atom read as the argument's image, each pair slot apart in its binder's
    // borrow cases (OwnedImage). A slot
    // that the arguments gave becomes the meet of all its upper bounds: a bound's longer end joins its shorter slot (a meet is none), read
    // in turn through the other slots (`static`, the meet's identity, for one without a bound). A longer end that the premises at `call` prove to
    // outlive the slot's bound is no operand (SPEC 15.2.2), so the bound keeps its spelling for an identity; an anchor, also a `let`
    // region's value, outlives every Origin and always joins, as in Meet: no premise bounds what it holds. A premise of some Semantics
    // cases is proven in them, or joins the one value every case reads, and an invariant slot joins as a covariant one. A slot that the
    // written Type or the expected result (`supplied`) fixes, and one that nothing gives (null), keeps its value, and the bound is judged
    // there (FormCallClauses, RequireInputPremises); a slot that the Type's clauses or the constructor's own relations put above `static` is
    // `static` unless the written Type supplies it (CloseStatics; SPEC 15.3.6, the owner's O-835 (A)), a clause read in the written Type's
    // terms (WrittenEnd), the clause that fixed it published on its call region for the construction's fits (LocalRegion.StaticClause).
    // The bounds are collected once (one walk per input) and joined in passes. Removed with the
    // match before it, once the owner's slots are variables of the constructor's own solve (PLAN G1957, C4), whose CollectInputPremises
    // then bounds them.
    private void JoinOwnerBounds(InvocationKoto call, FunctionKoto function, BoundType type, ReadOnlySpan<BoundType?> inferred, IReadOnlyList<BoundOrigin>? supplied, Span<BoundOrigin> origins, BindingScope scope)
    {
        var owner = type.Symbol!;
        var self = this.SelfType(owner); // Its Origin arguments are the slots themselves, so a clause of it reads as it is stated.
        var (start, clauses) = (this.ownerBounds.Count, this.staticClauses.Count);
        var rented = this.originScratch.Rent(origins.Length);
        try
        {
            // A formation row's owned atom is the constructed Type's argument's image, never the declaration's own atom: as a bound, each pair
            // slot apart in its binder's borrow cases, the only cases that store it (OwnedImage, as NextClause states the row at a use; SPEC
            // 8.1.1); as a static clause and an equality, the meet (OwnedMeet). A row of some Semantics cases is no bound and fixes no slot
            // (bounds are optional; FormOwnClauses judges it).
            // A conformance's condition bounds the slots as a well-formedness does, in the cases that the arguments select, and fixes none; one on a
            // Type parameter's Origins bounds none (BoundingEvidence; SPEC 15.6.4 step 3, O-831 (B); PLAN G2242).
            var occurrence = OccurrenceOf(type, [BoundOrigin.Static]);
            var arguments = new CallSubstitution(owner.Declaration, (BoundType[])type.Components);
            for (var (i, rows) = (0, this.BoundingEvidence(self, owner.Declaration, occurrence, call, default)); i < rows?.Count; i++)
            {
                if (!OwnerAtom(rows[i].Longer, owner.Declaration, inferred))
                {
                    this.ownerBounds.Add((this.Substitute(rows[i].Longer, arguments), rows[i].Longer.GivenByArgument, rows[i].Shorter, rows[i].Cases));
                }
            }

            var cursor = ClausesOf(self);
            while (this.NextClause(self, ref cursor, call, default, out var clause))
            {
                if (!clause.Cases.Fixed.IsNone)
                {
                    continue;
                }

                var stated = this.Substitute(clause.Longer, arguments); // A pair's `o` is its Type argument's, as at every use (RelationAt).
                var (longer, shorter) = (this.OwnedMeet(stated, occurrence, call, default), this.OwnedMeet(this.Substitute(clause.Shorter, arguments), occurrence, call, default));
                AddStaticClause(this.staticClauses, longer, shorter, clause.Equality, clause.Syntax);
                var slots = (List<(BoundOrigin Slot, BorrowPattern Case)>?)null;
                if (!OwnerAtom(clause.Longer, owner.Declaration, inferred) && (clause.Equality ? longer : this.RowImage(clause, stated, occurrence, call, default, ref slots)) is { } image)
                {
                    this.ownerBounds.Add((image, clause.Longer.GivenByArgument, shorter, default));
                }

                for (var i = 0; i < (slots?.Count ?? 0); i++)
                {
                    this.ownerBounds.Add((slots![i].Slot, false, shorter, new(slots[i].Case)));
                }

                if (clause.Equality && !OwnerAtom(clause.Shorter, owner.Declaration, inferred))
                {
                    this.ownerBounds.Add((shorter, false, longer, default));
                }
            }

            // SPEC 15.3.6: the constructor's own relations are its call's, which fix the construction's slots as its Type's clauses do.
            if (this.StatedClauses(function) is { } declared)
            {
                foreach (var relation in declared.Relations)
                {
                    if (relation.Rule != OriginPremiseRule.Evidence)
                    {
                        AddStaticClause(this.staticClauses, relation.Longer, relation.Shorter, relation.Equality, relation.Syntax);
                    }
                }
            }

            for (var i = 0; i < origins.Length; i++)
            {
                rented[i] = Written(i) ? type.OriginArguments[i] : this.DeclaringSlotRegion(call, i); // Apart from a Type argument's Origin of the slot's name.
            }

            var formed = this.WithOrigins(type, null, rented.AsSpan(0, origins.Length));
            for (var p = 0; p < function.Parameters.Count; p++)
            {
                if (HirTables.TypeOf(function.Parameters[p].Type) is { } pattern && this.PartTypeIn(pattern, formed, scope) is { StoresOrigin: true } stored)
                {
                    foreach (var premise in new WellFormedPremises(this, pattern, arguments, stored, null, WellFormedSubject.Bounds, null, call, default))
                    {
                        // SPEC 10.8: an Origin the constructor quantifies is no bound for the construction's (as CollectOriginInference's).
                        // A premise whose shorter end a Type argument gives (no Outer) bounds no slot.
                        // A value that a Type argument holds is the caller's (Stored none), in the same constructor's own body too, where the
                        // caller's and the constructor's own Origin are one object (PLAN G2271); an end that a projection of the input names is
                        // the constructor's own, as in a call (CallBound; SPEC 8.2.3).
                        var longer = premise.Stored;
                        if (premise.Clause is not null && premise.Cases.Fixed.IsNone)
                        {
                            AddStaticClause(this.staticClauses, WrittenEnd(longer, premise.Value), WrittenEnd(premise.Outer, premise.Substituted), premise.Equality, premise.Clause);
                        }

                        // An own end is the use's, as at a call (CallBound); a condition's is put through the arguments, as the owner's own above.
                        if (premise.Outer is { } outer && (longer is null || !QuantifiedBy(longer, function)) && !OwnerAtom(premise.Given.Longer ?? longer ?? premise.Value, owner.Declaration, inferred))
                        {
                            this.ownerBounds.Add((longer is null ? premise.Value : this.Substitute(longer, arguments), longer is null || longer.GivenByArgument, outer, premise.Cases));
                        }

                        if (premise.Equality && premise.Outer is { } equal && premise.Longer is { } slot && !QuantifiedBy(equal, function) && !OwnerAtom(equal, owner.Declaration, inferred))
                        {
                            this.ownerBounds.Add((equal, false, slot, premise.Cases));
                        }
                    }
                }
            }

            var bounds = rented.AsSpan(0, origins.Length);
            for (var i = 0; i < bounds.Length; i++)
            {
                bounds[i] = origins[i] ?? (i < supplied?.Count ? supplied[i] : null) ?? BoundOrigin.Static;
            }

            // A chain of n slots, each also bounded by an input, settles in n passes.
            for (var pass = 0; pass < bounds.Length && this.ownerBounds.Count > start; pass++)
            {
                for (var r = start; r < this.ownerBounds.Count; r++)
                {
                    var (longer, value, shorter, cases) = this.ownerBounds[r];
                    for (var i = 0; i < bounds.Length; i++)
                    {
                        // SPEC 15.3.6: a value without a candidate proves no bound, and the meet leaves it out where it takes no part (CandidateMeet)
                        // beside a bound other than `static`: `bounds` holds `static` for a slot that nothing gives, standing for the slot's own region
                        // (DeclaringSlotRegion), which no bound reaches (ruling 8.2), so nothing remains beside the value. Temporary (PLAN G2267):
                        // it goes once `bounds` holds that region, or none, for such a slot and CandidateMeet and Giving decide.
                        if (ReferenceEquals(owner.Schema!.Origins[i].Origin, shorter) && !Written(i) &&
                            (value ? longer : this.SubstituteStoredOrigin(longer, owner.Declaration, bounds)) is var bound &&
                            ((this.Giving(bounds[i], this.formingBody, null) is null && bound.Kind != OriginKind.Static) || !this.ProvesOriginOutlives(bound, bounds[i], call, this.formingBody, default(CallableInstance), cases)))
                        {
                            bounds[i] = this.CandidateMeet(bounds[i], bound);
                        }
                    }
                }
            }

            // SPEC 15.3.6: a slot that the clauses put above `static` is `static`, as by a written equality, what the arguments gave judged
            // at it (the owner's O-835 (A)).
            CloseStatics(this.statics, this.staticClauses, clauses);
            for (var i = 0; i < bounds.Length; i++)
            {
                var equal = this.statics.TryGetValue(owner.Schema!.Origins[i].Origin, out var clause);
                if ((equal || origins[i] is not null) && !Written(i))
                {
                    origins[i] = equal ? BoundOrigin.Static : bounds[i];
                    if (clause is not null)
                    {
                        this.WrittenRegion(this.DeclaringSlotRegion(call, i)).StaticClause = clause; // Its fits relate it.
                    }
                }
            }
        }
        finally
        {
            this.originScratch.Return(rented, clearArray: true);
            this.ownerBounds.RemoveRange(start, this.ownerBounds.Count - start);
            this.staticClauses.RemoveRange(clauses, this.staticClauses.Count - clauses);
        }

        // Whether an end, itself or a meet's operand, is what a Type argument that the construction left open gives: it has no image yet and is in the
        // owner's terms, which the trial solves (as QuantifiedBy's). A clause's is asked before its image, which in the owner's own body can be the same.
        static bool OwnerAtom(BoundOrigin origin, Koto owner, ReadOnlySpan<BoundType?> inferred)
        {
            if (origin.Occurrence is GenericParameterKoto parameter && ContainerSlot(owner, HirTables.Symbol(parameter)!) is >= 0 and var slot && slot < inferred.Length && inferred[slot] is null)
            {
                return true;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (OwnerAtom(origin.Operands[i], owner, inferred))
                {
                    return true;
                }
            }

            return false;
        }

        bool Written(int slot) => slot < type.OriginArguments.Count && type.OriginArguments[slot] is not null;

        // A premise's end as the written Type states it (StoredType(pattern, type)): a written slot its value, one left open its own name,
        // a Type argument's value (no pattern end) itself, as CloseStatics' clauses read the slots.
        BoundOrigin WrittenEnd(BoundOrigin? end, BoundOrigin value) => end is null ? value : this.SubstituteStoredOrigin(end, owner.Declaration, (BoundOrigin[])type.OriginArguments);
    }

    // SPEC 6.3, 10.8.1 (PLAN G2143): `type` with each Origin of its own declaration that a Type argument holds replaced by `static`, which
    // proposes no value: in the declaration's own body such an Origin is the caller's, and the constructed slot of that name is the one that
    // the declared pattern names. `scratch` has one place per Origin of the declaration and is overwritten.
    private BoundType WithoutOwnOrigins(BoundType type, Span<BoundOrigin> scratch)
    {
        scratch.Fill(BoundOrigin.Static);
        var components = this.RentTypes(type.Components.Count);
        try
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                components[i] = this.SubstituteStoredOrigins(type.Components[i], type.Symbol!.Declaration, scratch);
            }

            return this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), type.Origin, (BoundOrigin[])type.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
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
