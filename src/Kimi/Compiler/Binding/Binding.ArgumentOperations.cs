// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Shared operation vocabulary.

public enum ArgumentAdaptation : byte
{
    Exact,

    // SPEC 10.4 step 1, 10.2 (PLAN G924; the class Expected-Type fitting): a part checked against its expected Type by value, an
    // untyped literal, a literal-only expression, a literal form or a value join; at `ref/U` its one temporary is CrossSemanticsBorrow.
    ExpectedTypeFitting,
    SameSemanticsReborrow,
    CrossSemanticsBorrow,

    // SPEC 10.2: two erasures are equal; erasure and any other row are incomparable, not numerically ranked.
    Erasure,
}

public enum ArgumentOperationKind : byte
{
    Value,
    Borrow,
    Reborrow,
    BaseBorrow,
    StorageProjection,
    PayloadProjection,
    CopyRead,
    ReferenceRead,
}

/// <summary>An implicit operation of the common adaptation (SPEC 10.2) selected at a fixed expected Type.</summary>
public enum ExpectedAdaptationKind : byte
{
    /// <summary>The Scalar or Unit referent at the end of the reference layers is read (SPEC 3.5.3).</summary>
    ReferentRead,

    /// <summary>A readable owned Place is shared-borrowed.</summary>
    SharedBorrow,

    /// <summary>A single uniq layer is Reborrowed in the expected mode.</summary>
    Reborrow,

    /// <summary>Several reference layers yield one reference to their final referent: shared under SPEC 10.2, or exclusive when a
    /// receiver is selected through exclusive layers only (SPEC 3.4.3).</summary>
    ReferenceRead,
}

/// <summary>The one recorded adaptation of an expression and the Type it supplies; the node keeps its own Type.</summary>
public readonly record struct BoundAdaptation(ExpectedAdaptationKind Kind, BoundType Type);

/// <summary>A selected operation. Source retains the original storage/Loan anchor; substitution never rewrites it. AdaptedType is
/// the Type the adaptation supplies, whose Origin relations to ParameterType are judged after selection (SPEC 15.6.1). MissingOrigin
/// marks a known call signature whose fit only one of its own per-call Origins would satisfy, reported after selection (SPEC 15.3.6).
/// Positions: a Tuple or array literal argument's element positions' operations in the fit's order, recursively (SPEC 10.5.1; ranked
/// by their classes, 10.4 step 1), a range of the candidate evaluation's positionOperations; Adaptation is then the literal's own fit.
/// ValueAtParameter marks a SourceType and AdaptedType its fit derived from ParameterType (a composite checked against its expected
/// Type, ExpectedValueType: its value Type and, at `ref/U`, its owner temporary's borrow), which the call's completion derives again
/// from the completed ParameterType (SPEC 10.2 row 2, 15.6.4 step 1), until the call completes its arguments: from there the AdaptedType of
/// one bound before its call is what it presents by its own Type (CompleteArguments); every other SourceType is the source's own Type and
/// is never rewritten.</summary>
public readonly record struct BoundArgumentOperation(Koto? Source, BoundType? SourceType, BoundType? ParameterType, ArgumentOperationKind Kind, ArgumentAdaptation Adaptation, BoundMemberPath? BasePath = null, int ParameterIndex = -1, ConstraintProof ObjectCompatibility = ConstraintProof.Proven, BoundType? AdaptedType = null, bool MissingOrigin = false, Range Positions = default, bool ValueAtParameter = false)
{
    // Whether a fit made the operation at its parameter: every made operation names its Source or its parameter Type (a prepared
    // input's has no Source, DECISIONS R7-M213, R9-M37); a failed fit's is the default, with neither.
    internal bool Made => this.ParameterIndex >= 0 && (this.Source is not null || this.ParameterType is not null);
}

public sealed partial class Binding
{
    private readonly ScratchBuffers<BoundArgumentOperation> argumentOperationScratch = new();
    private readonly ReceiverOperationRows receiverOperations;
    private readonly AdaptationRows adaptations;

    /// <summary>Gets whether an expression of Type <c>ref/T</c> or <c>uniq/T</c> is read as its Copy referent where a <c>T</c> is expected (SPEC 3.5.3).</summary>
    /// <param name="node">The bound expression; its Type remains the reference Type.</param>
    /// <returns>Whether the expression's value is the copied referent.</returns>
    public bool ReadsReferent(Koto node) => this.adaptations.TryGetValue(node, out var adaptation) && adaptation.Kind == ExpectedAdaptationKind.ReferentRead;

    /// <summary>Gets the implicit adaptation selected for an expression at its fixed expected Type (SPEC 10.2).</summary>
    /// <param name="node">The expression.</param>
    /// <param name="adaptation">The operation and the Type it supplies.</param>
    /// <returns>Whether the expression is adapted rather than acquired as it is.</returns>
    public bool TryGetAdaptation(Koto node, out BoundAdaptation adaptation) => this.adaptations.TryGetValue(node, out adaptation);

    /// <summary>Gets a selected receiver/storage operation, including an unresolved projected-use proof obligation. Its reader,
    /// InheritedReceiverBindingTest, observes the operation selected for an inherited member (its base path, object compatibility,
    /// kind, adaptation, source and Origins): the HIR has only its adaptation (HirAdjust), and for a member access or a call that
    /// selects no candidate no other table holds it (a resolved call's is CallPlan.ReceiverOperation).</summary>
    /// <param name="use">The call or member access in the current binding pass.</param>
    /// <param name="operation">The selected operation; an Unknown proof is not permission to execute.</param>
    /// <returns>Whether this pass selected an operation for the use; a node of the frozen library is refused (EnsurePassNode: the
    /// freeze released the library pass's rows, so the refusal is the answer).</returns>
    public bool TryGetReceiverOperation(Koto use, out BoundArgumentOperation operation)
    {
        EnsurePassNode(use, nameof(this.TryGetReceiverOperation));
        return this.receiverOperations.TryGetValue(use, out operation);
    }

    internal BoundType PreparedBorrowType(Koto source, BoundType parameter)
        => this.types.Rebuild(parameter, [parameter.Components[0]], this.PreparedOrigin(source), []);

    /// <summary>
    /// SPEC 10.2: safe value-reference layers ending in <paramref name="referent"/> yield one shared reference to it, the layers
    /// walked as <see cref="LayersTerminal"/> walks them (ref, uniq and qualifying pair layers, SPEC 3.4.3). A <c>ref</c> layer is
    /// Copied with its own Origin, so it restarts the dependency; each <c>uniq</c> layer below it is shared-Reborrowed and meets its
    /// Origin into the result; a pair layer does either by its admitted cases (MeetLayers, SPEC 13.5.5). Its layer count also serves the
    /// exclusive mode of the same row (AdaptInput's through-layers arm, ReceiverThroughLayers; SPEC 7.3.3), which forms its own
    /// <c>uniq</c> reference from it, and the object-kind terminal's read (AdaptInput's object-terminal arm).
    /// </summary>
    /// <param name="actual">The complete Type of the value.</param>
    /// <param name="referent">The referent the expected <c>ref</c> Type names, one Type with the terminal apart from Origins; the reference is
    /// to the terminal that the layers reach.</param>
    /// <param name="scope">The scope whose premises give a pair layer's admitted set.</param>
    /// <param name="layers">The number of reference layers followed, or zero when the layers do not end in the referent.</param>
    /// <returns>The shared reference Type, or null.</returns>
    internal BoundType? SharedReferenceThroughLayers(BoundType actual, BoundType referent, BindingScope scope, out int layers)
    {
        layers = 0;
        for (var type = actual; this.LayerBelow(type, scope) is { } below; type = below)
        {
            layers++;
            this.termWalks++;
            if (this.ReachesReferent(below, referent))
            {
                var walk = default(ContainmentWalk);
                this.MeetLayers(actual, layers, ref walk); // SPEC 15.6.3: the layers' Origins, up to the innermost shared one.
                return this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Ref, [below], origin: this.WalkOrigin(walk));
            }
        }

        layers = 0;
        return null;
    }

    private static bool IsTransfer(Koto source) => KotoHelper.UnwrapParentheses(source) is ConversionKoto transfer && HirTables.Conversion(transfer) == ConversionBinding.Transfer;

    // SPEC 10.2, 3.4.3, 15.6.1: whether what an input reaches, `below`, is the expected reference's `referent`: one Type apart from Origins. The
    // one end relation of the input's walks: SharedReferenceThroughLayers, so each of its readers (the through-layers row; ReceiverThroughLayers,
    // StringThroughLayers and ElementRead), AdaptInput's object rows, TryPayloadProjection and ReceiverTarget. Each presents `below`, the Type
    // that the input has, never `referent`: the fit relates their Origins after selection.
    private bool ReachesReferent(BoundType below, BoundType referent)
        => ReferenceEquals(below, referent) || (this.types.SameExceptOrigins(below, referent) && this.SameCompleteType(this.types.Erase(below), this.types.Erase(referent)));

    // SPEC 3.4.3, 13.5.5: an input read through a followed pair top layer publishes that layer's admitted set (ImplicitPairAdmitted, the
    // set FollowablePair gives), which HIR's Layers and PreparedOrigin read: the one write of the walk's readers (TryPairReceiver through
    // one pair layer; below further layers the through-layers row and the object-terminal arm), each under its own recordPair. Another
    // top layer (null) publishes nothing.
    private void RecordLayersFollow(in ArgumentPart source, SemanticsMask? admitted)
    {
        if (admitted is { } followed)
        {
            this.implicitPairFollows[source.Node!] = followed;
        }
    }

    private ConstraintProof ProjectedReceiverProof(BindingSymbol implementation, BoundAccessor? accessor = null)
        // SPEC 12.7.1: a shared receiver grants only read/shared-borrow effects.
        // Exclusive receivers still require the receiver-preservation fixed point.
        => this.DeclarationFailed(implementation.Declaration) || (accessor?.Declaration is { } declaration && this.DeclarationFailed(declaration)) ? ConstraintProof.Error
            : (accessor?.Receiver?.Semantics ?? ReceiverShape(implementation)) is SemanticsKind.Ref or SemanticsKind.ObjRef ? ConstraintProof.Proven : ConstraintProof.Unknown;

    // Set while an input is adapted (AdaptInput's out-channel): the reason an otherwise fitting bare Place was not applicable, which a
    // candidate trial takes into its row (EvaluatedCandidate.Acquisition), so a call without applicable candidates names the required
    // spelling (SPEC 15.1.5), the Place that needs it and, for an exclusive borrow, whether the Place is an object handle (@objuniq)
    // (SPEC 23.1.3), or the access the lending rule denies an implicit exclusive acquisition of it (OwnedLending,
    // ExclusiveAcquisitionDenial; SPEC 7.3.3, 15.6.2), or a limit located at it. Only a deferring caller writes it (RequireAcquisition):
    // a trial's receiver and arguments, ValueCalls, Enums and a fixed destination's selected adaptation (ExpectedAdaptation), which read
    // it, and ResultPremises, whose writes the enclosing trial takes as its candidate's acquisition. Structs, ShapeEvidence, BindCall and
    // ExpectedAdaptation save and restore it, a selection query restores it at its end (EndSelectionQuery), and each trial (TryCandidate)
    // and SelectAt start from none. A caller that does not defer (a probe of a fixed destination) refuses the input and records its own
    // failure, so it never leaves the channel set for an enclosing trial (a closure body bound per candidate). An accessor's receiver
    // defers under a save and restore: BindPropertyCall records the denial; BindName's accessor adaptation and a property update's
    // storage receiver (BindPropertyUpdate) defer only to drop it, which the accessor call or CheckDestination records.
    private AcquisitionFailure? acquisitionFailure;

    private bool RequireAcquisition(Koto source, BindingRequirement failure, bool @object, bool deferAcquisition)
    {
        if (!deferAcquisition)
        {
            return false;
        }

        this.acquisitionFailure = new(source, failure, @object);
        return true;
    }

    private readonly record struct AcquisitionFailure(Koto Place, BindingRequirement Kind, bool Object);

    // SPEC 23.1.1, 23.1.2, 10.1 (PLAN P42, G254c): the located limits of a selected input, judged where its operation is final and nowhere
    // else, so selection never depends on them; each limit is its owner's decision. An implicit Borrow of a static root (BorrowsStaticRoot)
    // fails the input, before its Origin fit, whose relations then record nothing at the node, as a written Borrow's are never judged
    // (BorrowFailure). Otherwise a Reborrow whose supplied Type `supplied` no one Type carries (BareReborrowLimit on `read`, the Type the
    // operation adapted) is the bare Reborrow rule's limit, recorded beside its Resolved source (RecordBeside), so every other case's
    // verdict stands (SPEC 8.15.2), and an implicit exclusive Borrow (a receiver's, SPEC 7.3) of an owning raw layer's Place is J4's
    // record beside it (SPEC 5.7; RecordOwningLayerBorrow), its fit judged. A refused acquisition's operation is not final, so its limits
    // are never judged: each reader of the channel takes the refusal first (ExpectedAdaptation, Enums, ValueCalls; R7-M95 E4a-4). True
    // when the input fails.
    private bool JudgeSelectedInput(Koto source, ArgumentOperationKind kind, SemanticsKind mode, BoundType? read, BoundType? supplied)
    {
        if (this.BorrowsStaticRoot(source, kind, mode))
        {
            this.Record(source, BindingRequirement.Unsupported, []);
            return true;
        }

        if (kind == ArgumentOperationKind.Reborrow && this.BareReborrowLimit(source, read, supplied))
        {
            this.RecordBeside(source, BindingRequirement.Unsupported, [LocatedFact(source, source.Span)]);
        }
        else if (kind == ArgumentOperationKind.Borrow && IsExclusive(mode))
        {
            this.RecordOwningLayerBorrow(source, source);
        }

        return false;
    }

    // SPEC 10.2: fixed destinations and candidate result filtering use the argument adaptation rules. Returns the Type the node delivers
    // at the destination: its operation's, or `actual` itself where the common adaptation forms none (it does not apply, or adapts by
    // Value). The selected destination is the one writer of its record consumed by later phases (its acquisition, its limits and its
    // adaptation row); a probe defers nothing and records no row and no pair-follow plan.
    // SPEC 7.3.3, 15.1.5, 15.6.1, 23.1.2 (R7-M95 E4a-4): the selected destination defers its acquisition, on a channel of its own, so an
    // enclosing trial's (a closure body bound per candidate) is left as it was found. A refused one whose structure fits fails the Place,
    // which delivers no Type (null), as its written twin does: its lent Type is read for structure only, and its operation, never formed,
    // has no row and no limit. So does an input its located limits fail (JudgeSelectedInput: a Borrow of a static root), its relations
    // never formed. The node's readers rest on it by the prerequisite rule.
    private BoundType? ExpectedAdaptation(Koto node, BoundType actual, BoundType expected, bool recordPair = true)
    {
        var enclosing = this.acquisitionFailure;
        this.acquisitionFailure = null;
        try
        {
            if (!this.AdaptInput(node, FixedPattern.Open(expected), actual, this.ConstraintScope(node), null, null, out var adapted, out _, out var operation, fixedExpectation: true, recordPair: recordPair, deferAcquisition: recordPair) ||
                !this.FitsStructuralPartAt(adapted, expected, node))
            {
                return actual;
            }

            if (this.acquisitionFailure is { } refused)
            {
                return this.FailAcquisition(node, refused.Kind, refused.Place, refused.Object); // Null: the Place fails.
            }

            if (recordPair && this.JudgeSelectedInput(node, operation, adapted.Semantics, actual, adapted))
            {
                return null; // The selected destination's limits failed the input; a probe adapts a call result.
            }

            ExpectedAdaptationKind? formed = operation switch
            {
                ArgumentOperationKind.CopyRead => ExpectedAdaptationKind.ReferentRead,
                ArgumentOperationKind.Borrow => ExpectedAdaptationKind.SharedBorrow,
                ArgumentOperationKind.Reborrow => ExpectedAdaptationKind.Reborrow,
                ArgumentOperationKind.ReferenceRead => ExpectedAdaptationKind.ReferenceRead,
                _ => null,
            };
            if (formed is not { } adaptation)
            {
                return actual;
            }

            if (recordPair)
            {
                this.adaptations[node] = new(adaptation, adapted);
            }

            return adapted;
        }
        finally
        {
            this.acquisitionFailure = enclosing;
        }
    }

    // SPEC 10.3 (a fixed expected Type), 10.1 step 6 (DECISIONS R7-M194): whether 10.2's structural part admits a candidate's known
    // result `actual` at the fixed Type `expected` before selection, with no operation built and nothing recorded: it fits with no
    // operation, or a row adapts it (AdaptedAt: its root's erasure, or its one implicit operation). The expected-result filter's one
    // reading: TryCandidateCore, ItemPartFails and ProbeValueCall.
    private bool AdmitsAt(BoundType actual, BoundType expected, Koto use)
    {
        (actual, expected) = this.InOneForm(actual, expected, this.ConstraintScope(use));
        return this.FitsStructuralPartAt(actual, expected, use) || this.AdaptedAt(actual, expected, use) is not null;
    }

    // SPEC 10.2, 7.7.4 (DECISIONS R7-M194): the Type a row of 10.2 other than "its complete Type" delivers for a known Type `actual` at
    // the fixed Type `expected`, probed (no operation built, nothing recorded), in the rows' order: `expected` where the root erases to
    // it (the erasure row: a Function Item or a concrete Closure at a common Function Type, ErasureSignatureFits; a part of an aggregate
    // never erases here), else the one implicit operation's (ExpectedAdaptation's probe); null where neither delivers another Type.
    // AdmitsAt and LateAdaptation read it.
    private BoundType? AdaptedAt(BoundType actual, BoundType expected, Koto use)
        => this.ErasureSignatureFits(actual, expected, use) ? expected
            : this.ExpectedAdaptation(use, actual, expected, recordPair: false) is var adapted && !ReferenceEquals(adapted, actual) ? adapted : null;

    // SPEC 10.3, 7.7.4's second bullet, 10.1 step 5 (DECISIONS R7-M194): a candidate's known result admitted at the fixed Type `expected`
    // as one more erased position, whose environment ErasedArgumentsEnvironment judges as an argument's: a Function Item or Closure root
    // at a Function Type was admitted by the erasure row and is erased at `call`; any other is none. The Kind test restates the row's
    // shape (ErasureSignatureFits, ErasedArgumentEnvironment), which is sound because 10.2's rows are disjoint by shape.
    private BoundArgumentOperation ResultErasure(Koto call, BoundType? result, BoundType? expected, BindingScope scope)
        => result is { Kind: BoundTypeKind.FunctionItem or BoundTypeKind.Closure } && expected is not null &&
            this.ComparedType(expected, scope) is { Kind: BoundTypeKind.Function } contract
            ? new(call, result, contract, ArgumentOperationKind.Value, ArgumentAdaptation.Erasure) : default;

    // SPEC 3.5.3 value read: the safe value-reference layers of an operand are followed to their terminal Type, which is
    // read only when it is a read Type; any other referent, Copy or not, is never read implicitly. The node keeps its
    // reference Type.
    private BoundType? ReadReferent(Koto node, BoundType? type)
    {
        if (this.ReadTypeReferent(type, node) is not { } read)
        {
            return type;
        }

        // A qualifying pair layer is one of the followed layers (SPEC 3.4.3), also below another one (s/(t/U)): the read is
        // recorded as the implicit follow of the outer layer, and each instance loads through the layers it has.
        if (TryPairLayer(type, out _, out _))
        {
            this.implicitPairFollows[node] = this.FollowablePair(type!, this.ConstraintScope(node), out _) ?? SemanticsMask.None; // LayersTerminal followed it.
        }

        this.adaptations[node] = new(ExpectedAdaptationKind.ReferentRead, read);
        return read;
    }

    // The type an argument presents to adaptation: a node already read where its parameter Type was
    // expected adapts from its own reference Type, so the plan records the Copy read once; an erased source presents its own Type,
    // which its acquisition is judged on (rule E, DECISIONS BU-83).
    private BoundType ArgumentType(in ArgumentPart source, BoundType actual)
        => this.ReadsReferent(source) || ErasedFunctionType(source) is not null ? BoundTypeOf(source) ?? actual : actual;

    // SPEC 3.5, 10.1: whether a bare input is acquired by value. A bare Place never Moves, so a Place whose bare acquisition of `judged`,
    // the Type it stores, needs a Move is not, unless a deferring caller takes its required spelling (RequireAcquisition).
    private bool AcquiresBare(in ArgumentPart source, BoundType judged, bool deferAcquisition)
        => judged.Semantics is not (SemanticsKind.Owner or SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc) || !this.IsBarePlace(source) ||
            this.BareAcquire(judged, source.Node!, out _) != HirAcquire.Move ||
            this.RequireAcquisition(source.Node!, BindingRequirement.TransferRequired, @object: false, deferAcquisition);

    /// <summary>
    /// Adapts an input to a parameter Type. <paramref name="receiver"/> marks a Receiver Expression, which SPEC 7.3
    /// acquires implicitly: a new exclusive borrow of an owned Place or temporary needs no spelling there, whereas
    /// every other position requires <c>@uniq</c>/<c>@objuniq</c> whatever the access path (SPEC 15.1.5).
    /// </summary>
    private bool AdaptInput(in ArgumentPart source, FixedPattern fixedPattern, BoundType actual, BindingScope scope, BoundMemberPath? path, BoundType? declaringType, out BoundType adapted, out ArgumentAdaptation quality, out ArgumentOperationKind kind, bool explicitBorrow = false, bool receiver = false, bool fixedExpectation = false, bool recordPair = true, bool deferAcquisition = false)
    {
        // SPEC 8.2.3 Structure: the part meets its pattern, and a receiver its declaring Type, so each is read in the call's scope, an owner layer
        // as its target; what an adapted part gives out has its layers back where it is published (AdaptedLayers).
        var pattern = this.ReadLayers(fixedPattern.Type, scope);
        declaringType = declaringType is null ? null : this.ReadLayers(declaringType, scope);

        // Rule W (DECISIONS BU-79): a Receiver Expression whose whole use its special receiver's row refuses carries BindCall's record,
        // so its lending and bare acquisition are not judged again; its Types are formed as for a lent Place (SPEC 7.3.2).
        var judged = !(receiver && this.RefusedReceiver(source.Node!));
        actual = this.ComparedType(actual, scope);
        adapted = actual;
        quality = ArgumentAdaptation.Exact;
        kind = ArgumentOperationKind.Value;
        if (ReferenceEquals(actual, BoundType.Never) && !explicitBorrow)
        {
            return true; // A noncompleting argument forms no borrow or reference value; an explicit borrow names a Place (IsNeverValue).
        }

        if (ErasedFunctionType(source) is { } erased)
        {
            // SPEC 7.7.4, 3.5, 10.2 (rule E, DECISIONS BU-83): an erasure is its node's one implicit adaptation. Binding erased the source at
            // its position, so the input is the erased Function Type. Erasure acquires the source ordinarily: its bare acquisition is judged
            // once, here, on its own Type (published as its Adjust, ChildAdjust and BareOf); the erased value is a fresh one.
            adapted = erased;
            quality = ArgumentAdaptation.Erasure;
            return fixedExpectation || this.AcquiresBare(source, BoundTypeOf(source) ?? erased, deferAcquisition);
        }

        if (receiver && judged && !explicitBorrow && pattern is { Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq, Components: [var lentReferent] } && BelowLayer(actual) is not null &&
            this.ExclusiveAcquisitionDenial(source.Node!) is { } denied)
        {
            // SPEC 7.3.2, 7.3.3, 13.5.5, 15.6.2, 15.1.5: an exclusive Receiver Expression (`uniq/Self` or `objuniq/Self`; an accessor call's
            // or a method trial's) below a layer or handle whose path or layers deny its exclusive acquisition is denied as its written twin
            // `p@follow@uniq` or `p@follow@objuniq` (a handle's `h@objuniq`) is (SharedPathAccess, or InvalidAssignment for a binding), its
            // Type formed as lent at the receiver's referent with that Borrow's Origin (FollowOrigin, an owning handle's own Place
            // included) so its call is judged; the deferring caller records it (PLAN G453 (c), (d)).
            adapted = this.BorrowType(pattern.Semantics, lentReferent, this.FollowOrigin(source.Node!, actual));
            return this.RequireAcquisition(source.Node!, denied, pattern.IsObjectBorrow, deferAcquisition);
        }

        if (pattern.IsObjectBorrow && this.LayersTerminal(actual, scope) is var paired && TryPairLayer(paired, out _, out _) &&
            this.ObjectCases(paired, scope, out _) is var layerCases && layerCases != SemanticsMask.None)
        {
            // SPEC 10.2, 8.14, 8.15.2, 3.4.3: an object pair layer, the input's own or the terminal below its safe value-reference layers
            // (LayersTerminal), is adapted to a fixed object borrow by this rule in each of its cases, on the case's complete Type (below
            // layers, a concrete object terminal: the object-terminal arm's): a case that does not adapt fails the layer, and a case that
            // needs a spelling records it (RequireAcquisition), as its concrete twin does. Where every case adapts, the adaptation differs
            // by case (objref Copies, objuniq Reborrows, a handle lends), which no plan forms yet (PLAN G762): the located limit, the call's
            // one obstacle as an acquisition's; a case's spelling, then an earlier input's record, take precedence. Its Type is a case's,
            // for the fit.
            var before = this.acquisitionFailure;
            this.acquisitionFailure = null;
            foreach (var mode in SemanticsOrder)
            {
                if (layerCases.Contains(mode))
                {
                    ReadOnlySpan<PairCase> selected = [new(paired.Symbol!, mode)];
                    if (!this.AdaptInput(source, fixedPattern, this.CaseType(actual, selected), scope, path, declaringType, out adapted, out _, out _, explicitBorrow, receiver, fixedExpectation, false, deferAcquisition) ||
                        fixedPattern.NamesOpenSlot || !this.FitsStructuralPartAt(adapted, pattern, source.Location))
                    {
                        this.acquisitionFailure ??= before;
                        return false;
                    }
                }
            }

            this.acquisitionFailure ??= before;
            return this.acquisitionFailure is null ? this.RequireAcquisition(source.Node!, BindingRequirement.Unsupported, true, deferAcquisition) : deferAcquisition;
        }

        // SPEC 7.3.3, 3.4.3, 13.5.5, 15.6.3: selection through a Receiver Expression's safe value-reference layers stops at an object
        // handle, view or pair layer, whose object-kind row takes the receiver there. The terminal the row ends at is the row's
        // (ReachesReferent), as a compound update's storage receiver, `uniq/` of the referent below one layer (BindPropertyUpdate), is the
        // Reborrow's. Here the object borrow the layers reach is formed: exclusive where the path and layers grant it (ExclusivelyAcquirable,
        // a pair layer's weakest case; a denied exclusive receiver is the arm's above), contained in the layers and in the view they reach
        // (FollowOrigin). The object column below adapts it as it adapts a stored view (a pair terminal at an object-borrow receiver is the
        // per-case arm's above), and the result is the receiver read through the layers. A followed pair top layer publishes its admitted set
        // as the row does (RecordLayersFollow). The view reached names its Place's Origin; the result's own mode gives its (BorrowType). PLAN
        // G1137, G179 (5).
        if (receiver && !explicitBorrow && pattern is { Semantics: SemanticsKind.Ref or SemanticsKind.Uniq or SemanticsKind.ObjRef or SemanticsKind.ObjUniq, Components: [var selfType] } &&
            this.LayerBelow(actual, scope) is { } stored && this.LayersTerminal(stored, scope) is var terminal && !this.ReachesReferent(terminal, selfType) &&
            this.ObjectCases(terminal, scope, out var terminalView) != SemanticsMask.None && this.SharedReferenceThroughLayers(actual, terminal, scope, out var follows) is not null)
        {
            var origin = this.FollowOrigin(source, actual, follows + 1);
            var reached = this.types.Reference(this.ExclusivelyAcquirable(source.Node!) ? SemanticsKind.ObjUniq : SemanticsKind.ObjRef, terminalView, origin);
            if (!this.AdaptInput(source, fixedPattern, reached, scope, path, declaringType, out adapted, out quality, out kind, receiver: true, fixedExpectation: fixedExpectation, recordPair: recordPair, deferAcquisition: deferAcquisition))
            {
                return false;
            }

            adapted = this.BorrowType(adapted.Semantics, adapted.Components[0], origin);
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            kind = path is null ? ArgumentOperationKind.ReferenceRead : ArgumentOperationKind.BaseBorrow;
            if (recordPair)
            {
                this.RecordLayersFollow(source, this.FollowablePair(actual, scope, out _));
            }

            return true;
        }

        if (!receiver && !fixedPattern.NamesOpenSlot && IsTransfer(source) && TyCtxt.StorageMatches(actual, pattern))
        {
            // SPEC 10.2, 10.2.2 item 3: an explicit @move runs first, and a transferred value that directly fits is passed unchanged, a
            // reference without Reborrow (Exact). Any other takes the one row below that its complete Type selects, as every value of that
            // Type does. A pattern naming an open slot is completed from that row by inference (10.2.2 item 1), and the candidate's fit
            // judges the completed Type here (FixedPattern.Open).
            return true;
        }

        // SPEC 9.6.1: a receiver whose member a base declares reaches that base, in the scope's one form as the input's own Type is taken.
        var reachedBase = path is null ? null : this.ComparedType(path.Type, scope);
        var projected = reachedBase is not null;
        if (pattern.IsObjectBorrow)
        {
            if (!this.AdaptObjectBorrow(source.Node!, pattern, actual, scope, explicitBorrow, out adapted, out quality, out kind, receiver, fixedExpectation, deferAcquisition))
            {
                return false;
            }

            if (projected)
            {
                // Selection fixes the View Target; Owned erasure is an obligation after selection, never a ranking rule.
                adapted = this.types.Reference(pattern.Semantics, reachedBase!, adapted.Origin);
                quality = ArgumentAdaptation.CrossSemanticsBorrow;
                kind = ArgumentOperationKind.BaseBorrow;
            }

            return true;
        }

        if (pattern.SafeReferent is null)
        {
            if (projected)
            {
                return false; // An owning receiver cannot acquire a sliced base.
            }

            // SPEC 10.2: where the reference does not fit but its Copy referent does, the referent is read. The conjuncts are asked in
            // that order: the reference's fit, its terminal (ReadTerminal), the terminal's fit, then whether it is a read Type (SPEC
            // 3.5.3), so no read-Type question is asked of a terminal that does not fit (G1406-75).
            if (!fixedPattern.NamesOpenSlot && !this.FitsTypeAt(actual, pattern, source.Location, out _) && this.ReadTerminal(actual, scope) is { } read &&
                this.FitsTypeAt(read, pattern, source.Location, out _) && this.IsReadType(read, scope, source.Location))
            {
                adapted = read;
                quality = ArgumentAdaptation.CrossSemanticsBorrow;
                kind = ArgumentOperationKind.CopyRead;
            }
            else if (!receiver && this.StoresExclusiveReference(source, actual) && this.ReborrowedType(actual, source.Node!, null, [], out _) is { } reborrowed)
            {
                // SPEC 3.5.1, 8.14, 10.1 step 1, 10.2.2 (DECISIONS BU-27; PLAN G757): a bare Place whose plan Reborrows, a stored `uniq/T`
                // or `objuniq/T`, a pair layer in an exclusive case or its owner case's nested layer, is Reborrowed in its own Semantics
                // before inference (a plan Reborrowing in the owner case alone too: Same-Semantics, not Exact), so a parameter that is no
                // reference binds the Reborrow's Type; the path is walked only then (ReachOf). A receiver is taken by its call's receiver
                // operation (TryPairReceiver, SPEC 7.3), never by bare acquisition.
                adapted = reborrowed;
                quality = ArgumentAdaptation.SameSemanticsReborrow;
                kind = ArgumentOperationKind.Reborrow;
            }
            else if (judged && !fixedExpectation && !this.AcquiresBare(source, actual, deferAcquisition))
            {
                return false; // The candidate that needs the Copy is inapplicable.
            }

            return true;
        }

        // A comparison's Copy read is a temporary value, even though its syntax retains ref/T.
        // Borrow that snapshot; borrowing the original storage would change left-to-right semantics.
        if (!projected && pattern.Semantics == SemanticsKind.Ref && this.ReadsReferent(source) &&
            ScalarReferent(actual) is { } snapshot && !fixedPattern.NamesOpenSlot && this.FitsTypeAt(snapshot, pattern.Components[0], source.Location, out _))
        {
            adapted = this.PreparedBorrowType(source.Node!, pattern);
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            kind = ArgumentOperationKind.Borrow;
            return true;
        }

        // SPEC 7.3, 9.6.1, 10.2: a receiver or a fixed ref/U argument through one pair layer (several are the through-layers row's
        // below), a receiver projected to the base declaring its member as every receiver is; an exclusive borrow of an owned argument
        // keeps its explicit spelling (SPEC 15.1.5).
        if ((receiver || pattern.Semantics == SemanticsKind.Ref) && this.TryPairReceiver(source, fixedPattern, actual, scope, reachedBase, out adapted, out kind, recordPair))
        {
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            return true;
        }

        // SPEC 7.3.3, 9.6.1, 12.6: an object input's receiver at ref/B or uniq/B, for the base B declaring its member, is projected to that
        // subobject in the receiver's mode with the original permission (7.3.3's base row: the object-kind column is the value-kind one),
        // its object lent as a payload is (LendsObjectReceiver); a shared receiver also inspects an open payload without granting
        // replacement authority. The selected implementation still supplies the per-operation proof after selection
        // (ProjectedReceiverProof: an exclusive one is PLAN G1117's located limit); an exclusive open payload's own member has no such
        // judgment yet, so it is not this row's.
        if (receiver && pattern.Semantics is SemanticsKind.Ref or SemanticsKind.Uniq && declaringType is not null &&
            this.ObjectCases(actual, scope, out var view) is var objects && objects != SemanticsMask.None && !fixedPattern.NamesOpenSlot && ReferenceEquals(pattern.Components[0], declaringType) &&
            (projected || (pattern.Semantics == SemanticsKind.Ref && this.ReachesReferent(view, declaringType))) &&
            this.LendsObjectReceiver(source.Node!, scope, objects, pattern.Semantics == SemanticsKind.Uniq))
        {
            adapted = this.BorrowType(pattern.Semantics, reachedBase ?? view, this.PlaceOrigin(source));
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            kind = projected ? ArgumentOperationKind.BaseBorrow : ArgumentOperationKind.PayloadProjection;
            return true;
        }

        if (!projected && declaringType is not null && !fixedPattern.NamesOpenSlot && this.TryPayloadProjection(source, pattern, actual, scope, out adapted))
        {
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            kind = ArgumentOperationKind.PayloadProjection;
            return true;
        }

        var target = pattern.Semantics;
        BoundType referent;
        if (explicitBorrow && actual.Kind == BoundTypeKind.Semantics && actual.Semantics != SemanticsKind.Owner && !fixedPattern.NamesOpenSlot && ReferenceEquals(pattern.Components[0], actual))
        {
            // SPEC 13.5.6: an explicit @ref/@uniq on a slot storing a reference or handle borrows that slot and
            // adds one layer; a temporary reference value is materialized first (SPEC 3.6).
            // A getter result is lent only shared (SPEC 11.5), as every Temporary Value is admitted (BorrowableTemporary). The borrow is
            // written, at a receiver too: the lending rule's written form (OwnedLending).
            if (this.OwnedLending(source, scope, target == SemanticsKind.Uniq, explicitBorrow: true, receiver: false, fixedExpectation) is null)
            {
                return false;
            }

            referent = actual;
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            kind = ArgumentOperationKind.Borrow;
            adapted = this.BorrowType(target, referent, this.SlotOrigin(source.Node!));
            return true;
        }

        // SPEC 10.2, 7.3.3, 15.6.3: safe value-reference layers in any order (3.4.3: ref, uniq and qualifying pair layers, LayerBelow)
        // ending in the parameter's referent yield one reference to it, contained in the layers and, unless one is shared, in those that
        // reach the source (FollowOrigin, as ReceiverThroughLayers' read): shared at a fixed ref/U (10.2's row); exclusive for a Receiver
        // Expression below several layers whose path and layers grant it (7.3.3's p@follow@uniq on the path of 3.4.3;
        // ExclusivelyAcquirable), a denied one is the receiver arm's above. One stored uniq layer at uniq/U is the Reborrow below (PLAN
        // G147 (2) (c)); one pair layer is TryPairReceiver's. A followed pair top layer publishes its admitted set (ImplicitPairAdmitted,
        // RecordLayersFollow).
        if (!explicitBorrow && !projected && !fixedPattern.NamesOpenSlot && this.LayerBelow(actual, scope) is { } below &&
            (target == SemanticsKind.Ref || (receiver && target == SemanticsKind.Uniq && BelowLayer(below) is not null)) &&
            this.SharedReferenceThroughLayers(actual, pattern.Components[0], scope, out var layers) is { } reference &&
            (layers > 1 || (target == SemanticsKind.Ref && actual.Semantics == SemanticsKind.Uniq)))
        {
            adapted = this.BorrowType(target, reference.Components[0], this.FollowOrigin(source, actual, layers));
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            kind = layers > 1 ? ArgumentOperationKind.ReferenceRead : ArgumentOperationKind.Reborrow;
            if (recordPair)
            {
                this.RecordLayersFollow(source, this.FollowablePair(actual, scope, out _));
            }

            return true;
        }

        if (actual.SafeReferent is { } actualReferent)
        {
            if (!explicitBorrow && !fixedPattern.NamesOpenSlot && ReferenceEquals(pattern.Components[0], actual))
            {
                return false; // SPEC 10.2: no implicit borrow of a reference slot.
            }

            if (target == SemanticsKind.Uniq && (actual.Semantics != SemanticsKind.Uniq || this.ReachedThroughShared(source)))
            {
                // SPEC 3.5.1: a stored uniq reached through a shared path has no Reborrow, so its bare acquisition needs the Move a bare
                // Place never makes (TransferRequired, DECISIONS BU-45), deferred as every bare acquisition's; a written one is its own.
                return actual.Semantics == SemanticsKind.Uniq && !explicitBorrow &&
                    this.RequireAcquisition(source.Node!, BindingRequirement.TransferRequired, @object: false, deferAcquisition);
            }

            referent = actualReferent;
            if (actual.Semantics == SemanticsKind.Ref && !projected)
            {
                // An explicit shared string borrow (text@ref) is prepared at the call like the implicit one (SPEC 22.1).
                if (ReferenceEquals(referent, BoundType.String) && KotoHelper.UnwrapParentheses(source.Node!) is ConversionKoto borrow && HirTables.Conversion(borrow) == ConversionBinding.Borrow)
                {
                    kind = ArgumentOperationKind.Borrow;
                }

                return true;
            }

            quality = actual.Semantics == target ? ArgumentAdaptation.SameSemanticsReborrow : ArgumentAdaptation.CrossSemanticsBorrow;
            kind = ArgumentOperationKind.Reborrow;
        }
        else if (actual.Semantics is SemanticsKind.Owner or SemanticsKind.Raw || (explicitBorrow && TryAdaptationSelector(actual, out _)))
        {
            // SPEC 13.5.6: an explicit borrow of a slot storing a pair layer, an application or an adaptation family (SPEC 13.5.5,
            // TryAdaptationSelector), borrows that slot like a stored value, whatever each admitted case stores. A written
            // Borrow is lent as Binding lends it, an implicit one (a receiver's too) as SPEC does (BorrowablePlace).
            // SPEC 15.1.5 lending rule (OwnedLending): an owned Place is lent exclusively by @uniq at every position other than a
            // Receiver Expression, whatever its access path; a receiver is acquired implicitly (SPEC 7.3), and a denied implicit
            // acquisition fails as written (SPEC 7.3.3).
            var lending = judged ? this.OwnedLending(source, scope, target == SemanticsKind.Uniq, explicitBorrow, receiver, fixedExpectation) : BindingRequirement.None;
            if (lending is not { } verdict ? !(target == SemanticsKind.Ref && this.KindOf(source) == PartKind.Literal)
                : verdict != BindingRequirement.None && !this.RequireAcquisition(source.Node!, verdict, false, deferAcquisition))
            {
                return false;
            }

            // SPEC 10.2: an owner temporary, including a defaulted literal and a raw/U value (raw is no reference or handle slot; PLAN
            // G585, K's K4: `null` at ref/(raw/U)), may be shared-borrowed; its
            // exclusive borrow is explicit or implicit for a receiver (SPEC 3.6, 7.3). A getter result
            // is a MemberAccessKoto with a Symbol and is never exclusively acquired (SPEC 11.5).
            referent = actual;
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
            kind = ArgumentOperationKind.Borrow;
        }
        else
        {
            return false;
        }

        if (reachedBase is not null)
        {
            referent = reachedBase;
            kind = ArgumentOperationKind.BaseBorrow;
        }

        var dependency = !projected && kind == ArgumentOperationKind.Reborrow ? this.PathReborrowOrigin(source, actual.Origin) : this.PlaceOrigin(source);
        adapted = this.BorrowType(target, referent, dependency);
        return true;
    }

    private bool AdaptObjectBorrow(Koto source, BoundType pattern, BoundType actual, BindingScope scope, bool explicitOwner, out BoundType adapted, out ArgumentAdaptation quality, out ArgumentOperationKind kind, bool receiver = false, bool fixedExpectation = false, bool deferAcquisition = false)
    {
        adapted = actual;
        quality = ArgumentAdaptation.Exact;
        kind = ArgumentOperationKind.Value;
        var exclusive = pattern.Semantics == SemanticsKind.ObjUniq;
        if (actual.IsObjectBorrow)
        {
            if (!this.LendsView(source, actual, exclusive))
            {
                // SPEC 3.5.1: as a stored uniq's (AdaptInput), an objuniq view's bare acquisition through a shared path needs a Move; a
                // receiver's denial is the arm's (AdaptInput).
                return actual.Semantics == SemanticsKind.ObjUniq && !explicitOwner &&
                    this.RequireAcquisition(source, BindingRequirement.TransferRequired, @object: true, deferAcquisition);
            }

            if (actual.Semantics == SemanticsKind.ObjRef)
            {
                return true;
            }

            kind = ArgumentOperationKind.Reborrow;
            quality = exclusive ? ArgumentAdaptation.SameSemanticsReborrow : ArgumentAdaptation.CrossSemanticsBorrow;
        }
        else if (actual.HandleMode is { } mode && (!exclusive || mode.ExclusivePayload) &&
            this.OwnedLending(source, scope, exclusive, explicitOwner, receiver, fixedExpectation) is { } lending)
        {
            // SPEC 13.5.5, 13.5.6: a handle lends its object from a Place or a Temporary Value (OwnedLending); an owned handle is lent
            // exclusively by @objuniq except as a receiver, and a denied implicit acquisition fails as written (SPEC 15.1.5, 7.3).
            if (lending != BindingRequirement.None &&
                !this.RequireAcquisition(source, lending, true, deferAcquisition))
            {
                return false;
            }

            kind = ArgumentOperationKind.Borrow;
            quality = ArgumentAdaptation.CrossSemanticsBorrow;
        }
        else
        {
            return false;
        }

        adapted = this.BorrowType(pattern.Semantics, actual.Components[0], this.BorrowOrigin(source, actual, pattern.Semantics));
        return true;
    }

    /// <summary>The `adaptations` family's one accessor (DECISIONS BU-220): a pass family, the implicit adaptation selected for an
    /// expression (SPEC 10.2), kept in its node's module's NodeColumns at the SyntaxId of the node its consumer takes (Grouped: a group
    /// delivers its operand's Place, context and expected Type, SPEC 3.4.1, 14.2.2, 14.4; PLAN G814-L), so a group and the operands it
    /// delivers have one row, whichever of them a writer or reader names (an adaptation always has its Type, so the column's default is
    /// none); absent after a pass until the column's first write. Its members keep the names its readers use.</summary>
    private readonly struct AdaptationRows(Binding binding)
    {
        internal BoundAdaptation this[Koto node]
        {
            set
            {
                var taken = Grouped(node);
                HirTables.Of(taken).Families.Adaptations.Ref(taken.SyntaxId, binding) = value;
            }
        }

        internal bool ContainsKey(Koto node) => this.TryGetValue(node, out _);

        internal void Remove(Koto node)
        {
            if (this.TryGetValue(node, out _))
            {
                this[node] = default;
            }
        }

        internal bool TryGetValue(Koto node, out BoundAdaptation adaptation)
            => (adaptation = Grouped(node) is { SyntaxOwner: { } table } taken ? HirTables.In(table).Families.Adaptations.Get(taken.SyntaxId, binding) : default) != default;
    }

    /// <summary>The `receiverOperations` family's one accessor (DECISIONS BU-220): a working-state family, the receiver or storage
    /// operation selected for a call or member access, kept in its node's module's NodeColumns at its SyntaxId: the column's slot is the
    /// row's index in the pass's rows plus 1 (0 absent), as MemberSelectionRows' is and for its reason (about one use per page, and a row
    /// is 64 bytes). The HIR publisher reads it at its pass's publication and TryGetReceiverOperation refuses a frozen node, so no reader
    /// reads a library row after the library pass, and the freeze releases them (NodeColumns.Freeze). A refused library's columns are not
    /// released, so its slots name rows that are gone and TryGetReceiverOperation at one of its nodes throws; no caller asks there. Its
    /// members keep the names its readers use.</summary>
    private readonly struct ReceiverOperationRows(Binding binding)
    {
        private readonly List<BoundArgumentOperation> rows = []; // The pass's, in first-selection order; emptied and kept as MemberSelectionRows' are.

        internal BoundArgumentOperation this[Koto use]
        {
            set
            {
                ref var slot = ref HirTables.Of(use).Families.ReceiverOperations.Ref(use.SyntaxId, binding);
                if (slot == 0)
                {
                    this.rows.Add(default);
                    slot = this.rows.Count;
                }

                this.rows[slot - 1] = value;
            }
        }

        internal bool TryGetValue(Koto use, out BoundArgumentOperation operation)
        {
            var slot = use.SyntaxOwner is { } table ? HirTables.In(table).Families.ReceiverOperations.Get(use.SyntaxId, binding) : 0;
            operation = slot > 0 ? this.rows[slot - 1] : default;
            return slot > 0;
        }

        internal void Clear() => this.rows.Clear();
    }
}
