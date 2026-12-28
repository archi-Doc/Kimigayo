// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call slots (SPEC 10.8, 10.8.1, 8.1.2, 6.5.2 step 2): a callee's structural slots, the bindings fixed before any evidence, and inference.
// - Responsibility: the declaration owning a callee's slots (CallSlotOwner: a function its own, a constructor its structure's, an enum
//   constructing a Case its own), their count and the binder's Origin count; a member pattern as a call reads it (CallMemberPattern); a
//   solution's slot bindings fixed before any evidence (FixedSlots, a view of the solve's frame, SlotFrame.FixedTypes), seeded by
//   FixCallSlots for a candidate (a function's explicit Type arguments and lengths; a method's or a requirement's container slots,
//   seeded fixed from Declaring after its own slots (SeedDeclaringSlots), an own slot that no explicit argument supplies left open
//   beside them (SlotFrame.OpenMarks); a requirement's Self column after its slots (FrameSlot, FrameWidth; PLAN G2798), seeded fixed with
//   the conforming Type, else Self's own parameter, and carried by FixedSlots.Self; a constructor's declaring Type, ConstructionSlots's span,
//   its enclosing slots always and its own unless an inferred construction leaves them open) and by a Case construction's seeding
//   (its qualifier's and expected Type's bindings, Binding.Enums.cs); ConstructionSlots for a construction Type (also read by
//   ConstructorType, which has no frame); the own slots an inferred
//   construction, a structure's or a Case's (SPEC 9.7), leaves open (OpenConstructionSlot); the adaptation entry's only input, a
//   pattern under those bindings (FixedPattern); a constructor's constructed Type (ConstructionType); the structural matching of a
//   pattern over the owner's slots against an actual Type, binding each slot it reaches (Infer), and an s/U whose s is bound, matched as
//   the Type it forms (FormedApplication) and, a structured one, adapted at as a parameter Type (FittedPattern).
// - Inputs: the callee's declaration and declaring Type; the call's explicit Types and lengths; a pattern, the actual Type at its position,
//   the solve's binder (SolveBinder: its declaration and slot owner) and one solution's slot and length arrays (a candidate's
//   SlotSolution, a Case construction's, a function reference's or a Callable proof's), with the evidence flags.
// - Outputs: the bindings in those arrays (null while unbound) and whether the actual matches the pattern structurally; a FixedSlots
//   (owner, each slot's fixed binding, lengths); a FixedPattern for AdaptInput.
// - Invariants: a slot's frame keeps its first binding's Type, and each evidence binding is recorded with its composed polarity
//   (SlotBinding; G1128), whose Origins the late solve values (SPEC 10.8 as revised); under `evidence` a misfit at a part of S that
//   names no open slot (NamesOpenSlot over the frame's fixed slots) holds and binds nothing, and one at a part naming an open slot fails
//   (Infer's Misfit; SPEC 10.8 call-signature matching, PLAN G2824); under `relateLater` or `evidence` an Origin never
//   fails a structurally equal binding, a function reference's included, whose recorded bindings its own slot rule reads, since no late
//   solve values them (SPEC 10.5.3; PlaceReferenceSlots), so Infer meets no Origins. Two seedings leave an own slot open beside
//   fixed slots: an inferred construction (a structure's `.init` or a Case's qualifier with its own list omitted, SPEC 9.7), and a
//   method's or a requirement's (its container slots seeded fixed from Declaring after its own slots, SeedDeclaringSlots, and an own
//   slot that no explicit argument supplies left open beside them); its seeding marks it in the frame where it decides it
//   (SlotFrame.OpenMarks, R7-M40, which FixedSlots views), and FixedSlots holds it as its
//   own parameter, the value FixedPattern.Of keeps, never read as the open fact; none fixed is no Types. An argument's adaptation is
//   planned only at a FixedPattern made by Of (a pattern under a solution's FixedSlots, an open slot staying a slot) or Open (a
//   completed or slot-free Type, stated at the call), so the build names every reader of the adaptation entry. A candidate's part
//   adapts, and its Function signature is read, at one pattern (SlotSolution.AdaptationPattern): Of over FittedPattern's, each
//   structured application among its outer layers formed under the binder its sources fixed and an exact source unformed (the owner's
//   O-283 (a)), every pair layer formed for a Literal, which is no evidence (O-294 (b)).
//   Completeness under the fixed bindings is read from the solution's frame before any evidence, where an open slot is unbound (a
//   Case's settled payloads): substituting FixedSlots leaves an open slot's own parameter, which looks complete.
//   The Self column is read by inference alone (Infer's Parameter arm meets a Contract Self there as it meets a fixed container slot);
//   every requirement solve seeds it (FixCallSlots), so Self is never inferred (SPEC 8.6.4). Its evidence bindings carry structure only:
//   the late solve values the slots (CallSlotCount) alone, and the conforming Type's Origins are judged after selection (SPEC 15.6.1).
// - Prohibitions: no Origin relation is judged and no applicability decided here (SPEC 15.6.1): the callers judge the solution; no
//   reader adapts at a pattern whose fixed slots are left open, and no FixedPattern is made but by Of or Open.
public sealed partial class Binding
{
    // The declaration owning structural inference is independent of the binder owning the Origins: a function owns its slots and a
    // constructor's structure owns them; an enum constructing a Case owns its own (SPEC 10.8.1).
    private static Koto CallSlotOwner(Koto binder)
        => binder is FunctionKoto { IsConstructor: true } constructor ? HirTables.Symbol(constructor)!.Scope.Owner : binder;

    // SPEC 10.1 step 5, 10.8.1, 10.9: the Constraint clause lists a candidate is proven under, in order: 0 its own, 1 its owner
    // structure's, a constructor's, whose slots are the owner's (`slotOwner`, CallSlotOwner); null where it has none. The one
    // enumeration of StepFiveConjunction, which proves them, and of J2's CollectPositionNames, which reads the variables they name
    // (the owner's O-368 (a)).
    private static IReadOnlyList<Koto>? CandidateClauses(Koto binder, Koto? slotOwner, int list)
        => list == 0 ? (binder as FunctionKoto)?.TypeConstraints
            : list == 1 && slotOwner is StructKoto owner && !ReferenceEquals(owner, binder) ? owner.ConstraintNodes : null;

    private static IReadOnlyList<TypeKoto> CallOwnSlots(Koto binder)
        => binder is FunctionKoto { IsConstructor: false } function ? function.GenericArguments
        : ((DeclarationContainerKoto)CallSlotOwner(binder)).GenericParameterNodes;

    // A solve's frame: a function's own slots, then its declaring container's effective slots (FrameSlot); a constructor's are its
    // structure's.
    private static int CallSlotCount(Koto binder)
        => binder is FunctionKoto { IsConstructor: false } function
            ? function.GenericArguments.Count + ((DeclaringContainer(function) is { } declaring ? HirTables.Symbol(declaring) : null)?.Schema?.GenericSlots.Count ?? 0)
            : HirTables.Symbol(CallSlotOwner(binder))!.Schema!.GenericSlots.Count;

    // The width of a solve's frame, which every frame rent and clear reads: its slots (CallSlotCount), then a requirement's Self column
    // (FrameSlot). A slot set indexes the slots alone.
    private static int FrameWidth(Koto binder) => CallSlotCount(binder) + (binder is FunctionKoto { IsRequirement: true } ? 1 : 0);

    // selfcall F1, SPEC 9.7.1, 8.6.4 (a frame fact only): a slot's index in a solve's frame: the slot owner's own (ContainerSlot), else a
    // method's or a requirement's container slot after its own slots, else a requirement's Self column after them (PLAN G2798: a Contract
    // Self, IsContractSelf as the substitution's arm reads it); -1 for none. Every substitution reads a container slot from its declaring
    // occurrence and Self from its own column instead (CallSubstitution.Slot, CallSubstitution.Self).
    private static int FrameSlot(Koto binder, BindingSymbol parameter)
        => ContainerSlot(binder, parameter) is var own and >= 0 ? own
            : DeclaringContainer(binder) is { } container && ContainerSlot(container, parameter) is >= 0 and var outer
                ? ((FunctionKoto)binder).GenericArguments.Count + outer
            : binder is FunctionKoto { IsRequirement: true } && IsContractSelf(parameter.Type) ? CallSlotCount(binder) : -1;

    // The container whose slots follow a function's own in its frame (FrameSlot): a method's or a requirement's declaring container; null
    // for a constructor (its slots are its structure's, CallSlotOwner), a nested function and a binder that is none.
    private static DeclarationContainerKoto? DeclaringContainer(Koto binder)
        => binder is FunctionKoto { IsConstructor: false } function && HirTables.Symbol(function) is { Scope.Owner: DeclarationContainerKoto container } ? container : null;

    // The Origins a binder binds, a function's or a declaration's: the width of its solve's Origin span, which every measure and clear of a
    // candidate's span and every index over it reads (MeasureCandidates, RequireOriginWidths, OriginNameIndex).
    private static int CallOriginCount(Koto binder) => binder is FunctionKoto function ? function.Origins.Count : HirTables.Symbol(binder)!.Schema!.Origins.Count;

    // SPEC 10.8.1, 9.7.1: the slots a declaring Type fixes: its components, an open own slot as its own parameter. The one producer of a
    // declaring occurrence's fixed span, with two uses: the framed seeding copies it into the candidate's frame after the callee's own
    // slots (FixCallSlots, SeedFixedSlots: a constructor's at 0, a method's or a requirement's at its own count), and the frameless
    // ConstructorType reads it directly, before any candidate's frame is seeded.
    private static FixedSlots ConstructionSlots(FunctionKoto function, BoundType declaringType)
        => new(CallSlotOwner(function), (BoundType[])declaringType.Components, default) { Declaring = declaringType };

    // SPEC 10.8, 10.8.1: a seeding's fixed bindings and lengths copied into the solve's frame at `offset` (SlotFrame.FixedTypes,
    // SlotFrame.FixedLengths; the slots before it already written by the seeding), and their view there from slot 0 with the frame's open
    // marks, the FixedSlots the solve reads (SlotSolution.Fixed).
    private static FixedSlots SeedFixedSlots(SlotFrame frame, FixedSlots seeded, int offset)
    {
        for (var i = 0; i < seeded.Types.Length; i++)
        {
            frame.SetFixedType(offset + i, seeded.Types[i]);
        }

        for (var i = 0; i < seeded.Lengths.Length; i++)
        {
            frame.SetFixedLength(offset + i, seeded.Lengths[i]);
        }

        return new(seeded.Owner!, frame.FixedTypes[..(offset + seeded.Types.Length)], frame.FixedLengths[..(offset + seeded.Lengths.Length)])
        {
            Declaring = seeded.Declaring,
            Open = frame.OpenMarks[..(offset + seeded.Types.Length)],
            View = frame.View,
        };
    }

    // SPEC 10.8, 10.8.1 (PLAN G2824): a seeded frame's fixed columns and open marks viewed whole, for Fixes alone: the unifier's reading
    // (Infer's Misfit), which has the frame and not its solution. A slot past a seeding's span is cleared (ClearTypes, ClearLengths), so
    // it fixes nothing here either.
    private static FixedSlots FrameFixedSlots(Koto owner, SlotFrame frame)
        => new(owner, frame.FixedTypes, frame.FixedLengths) { Open = frame.OpenMarks };

    // An inferred construction (a structure's or an enum Case's, SPEC 9.7) leaves open each own slot that its constructed Type gives as its
    // own parameter; an outer slot is always a fixed binding, even when it is itself a parameter.
    private static bool OpenConstructionSlot(DeclarationContainerKoto owner, BoundType constructed, bool inferred, int slot)
        => inferred && slot < owner.GenericParameterNodes.Count && constructed.Components[slot] is { Kind: BoundTypeKind.Parameter } open &&
            ReferenceEquals(open.Symbol?.Scope.Owner, owner);

    // SPEC 8.1.2, 10.8: what forms the applications of pair slot `slot`'s binder: the slot's binding, else its selector evidence; none while
    // the stage that is read holds that evidence back (SlotFrame.Since).
    private static BoundType? Selector(SlotFrame frame, int slot)
        => slot < frame.Types.Length && (frame.Selectors[slot] is null || !frame.Holds(slot)) ? PairBinding(frame, slot) ?? frame.Selectors[slot] : null;

    // A pair binder's binding: an outer Type's open slot is none, since it is neither an owner nor a borrow (Binding.OpenSlots), so a layer
    // of the binder is unformed there, which holds and binds nothing.
    private static BoundType? PairBinding(SlotFrame frame, int slot) => frame.Types[slot] is { } binding && !IsOpenAtom(binding) ? binding : null;

    // Whether a Type shows its outer Semantics by its form: no open slot, abstract Type or application of a pair.
    private static bool Tells(BoundType type) => !IsOpenAtom(type) && !type.IsAbstractType && !HasOwnSelector(type);

    // The slots a source has fixed: bound, or a pair binder known by its selector evidence. No reading unbinds one within its solve, so the
    // count is SettleSources' measure of progress.
    private static int SourcedSlots(SlotFrame frame)
    {
        var count = 0;
        for (var i = 0; i < frame.Types.Length; i++)
        {
            count += (frame.Types[i] is null ? 0 : 1) + (frame.Selectors[i] is null ? 0 : 1);
        }

        return count;
    }

    // The sources of one solve (SettleSources): of a call or a construction (SlotSolution), of a function reference (ReferenceSources).
    private interface ISolveSources
    {
        SlotFrame Frame { get; }

        int Stages { get; }

        // The first source of `stage`, whose sources end where the next stage's begin.
        int First(int stage);

        // One reading of a source, in a stage that began with `began` slots fixed; false when it fails. It opens the sources that it finds.
        bool Read(Binding binding, int source, int began, ref SlotSet open);
    }

    // SPEC 10.8 (the owner's readings O-263 (a), O-338 (a), O-340 (a)): whether an application is an exact source of its binder, as an
    // occurrence of the original is: its target has no layer, structure or open slot of its own that could claim the evidence's outer
    // Semantics, so that Semantics is the binder's alone: a bare Type slot being inferred (`s/V`) or a closed leaf Type (`s/i64`, a pair layer of
    // `s` whose typed evidence counts as at any other, SPEC 10.5.1). The pattern is classified under the solve's fixed bindings
    // (FixedSlots, read from the frame), where only an own slot of the slot owner stays open, as its own parameter: an enclosing slot
    // is always a fixed binding (OpenConstructionSlot; SPEC 9.7.1), so `s/V` over one is `s/(its binding)` on every path and is
    // classified as its binding is, whether the pattern holds the slot (a constructor's, a Case's, a
    // method's): never as a slot being inferred; explicit Type arguments or a construction Type that fix the own slots fix the
    // binder too. Any other target (`s/(ref/i32)`, `s/(t/i32)`, `s/Option<U>`, another pair's target, alone as `U` of `t/U` too: an
    // abstract leaf, never a closed one, PLAN G1266; a caller's Type parameter) has its own layer, structure or slot: that application
    // is formed under the binder its exact sources fixed, a parameter Type its argument fits (FittedPattern) and is then compared with
    // (SourcedLayer), never evidence, so an owner binding of the outer layer is no layer, even above a reference.
    private static bool IsExactSource(BoundType application, Koto function, SlotFrame frame)
    {
        var target = application.Components[0];
        if (target is { Kind: BoundTypeKind.Parameter, Symbol: { Kind: not BindingSymbolKind.SemanticsTarget } bare })
        {
            if (ReferenceEquals(bare.Scope.Owner, function))
            {
                return true;
            }

            target = FrameSlot(function, bare) is >= 0 and var slot && slot < frame.Types.Length && frame.Types[slot] is { } binding
                ? binding : target;
        }

        return target is { Components.Count: 0, ContainsParameter: false, HasAbstractPart: false };
    }

    // SPEC 10.8: whether an application is an exact source (IsExactSource) of a binder whose sources gave selector evidence, which
    // IsSource compares its typed part with; a binder fixed before any evidence has none, and its part is judged with the layer open.
    private static bool IsEvidencedSource(BoundType application, Koto owner, SlotFrame frame)
        => FrameSlot(owner, application.Symbol!.Root) is >= 0 and var slot && slot < frame.Types.Length && frame.Selectors[slot] is not null &&
            IsExactSource(application, owner, frame);

    // SPEC 8.1.2: a pattern below its pair layers, in its own terms: what it matches where every binder is an owner.
    private static BoundType BelowLayers(BoundType pattern)
    {
        while (pattern is { Kind: BoundTypeKind.SemanticsApplication, Components: [var target] })
        {
            pattern = target;
        }

        return pattern;
    }

    // SPEC 8.1.2: what a formed layer meets in the actual: the direct target below the actual's layer of the same Semantics or the same
    // pair (an application, an original or an annotated occurrence), or null when the actual has no such layer. The outer slot is Origin
    // evidence, never compared here. Infer and MatchInputOrigins read it.
    private static BoundType? LayerTarget(BoundType layer, BoundType actual)
    {
        if (layer.Kind == BoundTypeKind.Semantics)
        {
            return actual is { Kind: BoundTypeKind.Semantics, Components: [var component] } && actual.Semantics == layer.Semantics ? component : null;
        }

        return TryPairLayer(layer, out var whole, out _) && TryPairLayer(actual, out var supplied, out var target) && ReferenceEquals(whole, supplied)
            ? target : null;
    }

    // SPEC 8.1.1, 8.1.2, 10.8: the part of `actual` that the target of application `pattern` meets, its layer formed as `formed` under the
    // frame: below the same layer (LayerTarget), or null where `actual` has no such layer. An owner layer, formed as the target itself
    // (LayerOver: never the binding's original), is taken from both sides: the actual itself, but below an occurrence of the binding's own
    // original, whose target is the pair's (8.1.1's owner row: `t/Y` is `Y`), so the target's slot binds the pair's target whether that
    // layer is represented or not.
    private static BoundType? MetBelow(BoundType pattern, BoundType formed, BoundType actual, Koto function, SlotFrame frame)
        => !ReferenceEquals(formed, pattern.Components[0]) ? LayerTarget(formed, actual)
            : FrameSlot(function, pattern.Symbol!.Root) is >= 0 and var slot && Selector(frame, slot) is { IsAbstract: true } whole ? LayerTarget(whole, actual) ?? actual : actual;

    // SPEC 10.8 ("Once `s` is bound ... such a layer is formed"; "Traversal order ... never"; the owner's O-263 (a)): the one owner of the
    // second reading. A source that met an application whose binder nothing has fixed (SlotFrame.OpenLayers) stays in `open` and is read
    // again while a round fixes a slot (SourcedSlots), stage by stage: a stage is read when those before it are at rest, and one that
    // fixed a slot sends the settle back to the first. Typed evidence is compared, so its order decides nothing; an own Type (SPEC 10.5.1
    // bullet 2) binds only what nothing else bound, so its stage reads the binders as the stage found them (SlotFrame.Since), and a layer
    // that it opens is read by the typed evidence first. What a source is, how it is read and what its failure means are its solve's
    // (ISolveSources). False at a source that fails, `failed`, which has left `open`, so that the settle can be called again for the others.
    private bool SettleSources<T>(ref T sources, ref SlotSet open, out int failed)
        where T : ISolveSources, allows ref struct
    {
        failed = -1;
        if (open.IsEmpty)
        {
            return true;
        }

        var now = SourcedSlots(sources.Frame);
        for (var stage = 0; stage < sources.Stages;)
        {
            var (began, before) = (now, -1);
            while (now != before)
            {
                before = now;
                var read = false;
                for (var source = sources.First(stage); source < sources.First(stage + 1); source++)
                {
                    if (!open.Contains(source))
                    {
                        continue;
                    }

                    read = true;
                    open.Remove(failed = source);
                    var met = sources.Frame.OpenLayers;
                    if (!sources.Read(this, source, began, ref open))
                    {
                        return false;
                    }

                    if (sources.Frame.OpenLayers != met)
                    {
                        open.Add(source);
                    }
                }

                if (open.IsEmpty)
                {
                    return true;
                }

                now = read ? SourcedSlots(sources.Frame) : now;
            }

            stage = stage != 0 && now != began ? 0 : stage + 1;
        }

        return true;
    }

    // SPEC 9.7.1, 15.3.1 (selfcall F1): a member pattern as a call reads it: the declaration Type with its declaring occurrence's Origin
    // arguments substituted. The occurrence's Type arguments are the call's fixed container slots (FixCallSlots), read through the frame,
    // never substituted here; a Type already bound in an argument is never substituted again.
    private BoundType CallMemberPattern(BoundType type, BoundType? declaringType)
    {
        Span<BoundOrigin> single = [BoundOrigin.Static];
        return declaringType is null ? type : this.SubstituteStoredOrigins(type, declaringType.Symbol!.Declaration, OccurrenceOrigins(declaringType, single));
    }

    private BoundType? ConstructionType(FunctionKoto function, BoundType template, ReadOnlySpan<BoundType?> slots)
    {
        var count = CallSlotCount(function);
        for (var i = 0; i < count; i++)
        {
            if (slots[i] is null)
            {
                return null;
            }
        }

        return this.types.Rebuild(template, slots[..count]!, template.Origin, (BoundOrigin[])template.OriginArguments);
    }

    // SPEC 10.8, 10.8.1, 8.1.3, 9.7.1: seeds a candidate's frame with the slot bindings fixed before any evidence and returns them
    // (FixedSlots): a function's explicit Type arguments and lengths, which supply every own slot, then the slots its declaring Type
    // fixes (SeedDeclaringSlots): a method's or a requirement's container slots after its own, always fixed, with an own slot that no
    // explicit argument supplies held as its own parameter and left open; a constructor's whole span, whose own slots are open only where
    // an inferred construction leaves them its own parameters; then a requirement's Self column, at its one exit. It marks each slot it
    // leaves open in the frame (SlotFrame.OpenMarks).
    // It seeds solution.Frame only (a caller seeding another frame passes `solution with { Frame = ... }`) and reads the solution's
    // function, declaring Type, explicit arguments and FixedConstruction.
    private FixedSlots FixCallSlots(scoped in SlotSolution solution)
    {
        var function = solution.Function;
        var declaringType = solution.DeclaringType;
        var explicitTypes = solution.ExplicitTypes;
        var explicitLengths = solution.ExplicitLengths;
        var slots = solution.Frame;
        var count = CallSlotCount(function);
        slots.ClearTypes(FrameWidth(function));
        slots.ClearLengths(FrameWidth(function));
        if (function.IsConstructor)
        {
            return declaringType is null ? new(CallSlotOwner(function), default, default)
                : this.SeedDeclaringSlots(function, declaringType, 0, !solution.FixedConstruction && this.InfersConstruction(solution.Call), slots);
        }

        var own = function.GenericArguments.Count;
        for (var i = 0; i < Math.Min(own, explicitTypes.Length); i++)
        {
            if (explicitLengths[i] is { } length)
            {
                slots.SetLength(i, length);
            }
            else
            {
                slots.SetType(i, explicitTypes[i] is { } written ? this.SlotArgument(HirTables.Symbol(function.GenericArguments[i])!, written, slots.View) : null);
            }
        }

        for (var i = 0; own != count && i < own; i++)
        {
            var supplied = i < explicitTypes.Length;
            slots.SetFixedLength(i, supplied ? explicitLengths[i] : null);
            slots.SetFixedType(i, supplied ? slots.Types[i] : HirTables.Symbol(function.GenericArguments[i])!.WholeType);
            if (!supplied)
            {
                slots.SetOpen(i);
            }
        }

        var seeded = own == count ? SeedFixedSlots(slots, new(function, slots.Types[..explicitTypes.Length], explicitLengths), 0) : this.SeedDeclaringSlots(function, declaringType, own, false, slots);
        if (!function.IsRequirement)
        {
            return seeded;
        }

        // SPEC 8.6.4, 18.2.1 (PLAN G2798): a requirement's Self column, after its slots (FrameSlot), fixed with them before any evidence: the
        // conforming Type, or Self's own parameter where a Name selects the requirement with no subject Type (an opened Contract's member),
        // so Self is never inferred and its image is never read through a slot.
        var self = solution.Self ?? this.ContractSelfType(HirTables.Symbol(DeclaringContainer(function)!)!);
        slots.SetType(count, self);
        slots.SetFixedType(count, self);
        return seeded with { Self = self };
    }

    // SPEC 9.7.1, 10.8.1 (selfcall F1): the slots a function's declaring occurrence fixes, after its `own` slots (0 for a constructor):
    // slot own + i takes the occurrence's component i, or is left open where an inferred construction leaves it its own parameter
    // (OpenConstructionSlot; a method's container slots are always fixed), and ConstructionSlots' span is copied there. Precondition
    // (InternalInvariant, no recovery): the occurrence is one of the function's declaring container, one component per container slot.
    private FixedSlots SeedDeclaringSlots(FunctionKoto function, BoundType? declaringType, int own, bool inferred, SlotFrame slots)
    {
        var container = (DeclarationContainerKoto)HirTables.Symbol(function)!.Scope.Owner;
        var count = CallSlotCount(function) - own;
        if (declaringType is null || declaringType.Components.Count != count || !ReferenceEquals(declaringType.Symbol?.Declaration, container))
        {
            throw new InvalidOperationException("A call's declaring Type is an occurrence of its callee's container, one component per slot (InternalInvariant; selfcall F1).");
        }

        for (var i = 0; i < count; i++)
        {
            if (!OpenConstructionSlot(container, declaringType, inferred, i))
            {
                slots.SetType(own + i, declaringType.Components[i]);
            }
            else
            {
                slots.SetOpen(own + i);
            }
        }

        return SeedFixedSlots(slots, ConstructionSlots(function, declaringType), own);
    }

    // Whether a constructor call infers its construction's Type (SPEC 10.8.1): its qualifier names the Type without its arguments.
    private bool InfersConstruction(InvocationKoto call)
        => call.Method is MemberAccessKoto member && this.inferredConstructionTargets.Contains(member.Left);

    // SPEC 8.1.2: the pattern with each s/U whose s is already inferred formed as the Type it forms under the binding, by the one rule
    // substitution reads (ApplySemantics), at every depth. s is known from the slot's binding or, while that is unbound, from its selector
    // evidence (SlotFrame.Selectors). A formed layer is in the caller's terms at its top (a layer, an abstract binding's application, a
    // family; an owner binding gives the target) over the callee's target, which is formed first: a caller's pair is never formed again
    // under the callee's bindings (a recursive call), and Origin matching never meets an unformed application (MatchInputOrigins). An
    // application whose s is still unknown is kept as it is.
    // Null where a binding forms no Type (Unformed, BU-240): the part fails and the call is Unsupported.
    private BoundType? FormedApplication(BoundType pattern, Koto function, SlotFrame frame)
    {
        var count = pattern.Components.Count;
        if (!pattern.HasAbstractPart || count == 0)
        {
            return pattern;
        }

        this.termWalks++;
        if (pattern is { Kind: BoundTypeKind.SemanticsApplication, Symbol: { } selector, Components: [var target] } &&
            FrameSlot(function, selector.Root) is >= 0 and var slot && Selector(frame, slot) is not null)
        {
            return this.FormedApplication(target, function, frame) is { } formedTarget &&
                this.FormedUnder(frame, slot, formedTarget, pattern.Origin, out var formed) ? formed : null;
        }

        var components = this.RentTypes(count);
        try
        {
            var changed = false;
            for (var i = 0; i < count; i++)
            {
                if (this.FormedApplication(pattern.Components[i], function, frame) is not { } component)
                {
                    return null;
                }

                components[i] = component;
                changed |= !ReferenceEquals(component, pattern.Components[i]);
            }

            return changed ? this.types.Rebuild(pattern, components.AsSpan(0, count), pattern.Origin, (BoundOrigin[])pattern.OriginArguments) : pattern;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // SPEC 10.1 step 5, 10.2, 10.8 (the owner's O-283 (a)): the pattern an argument part adapts at (SlotSolution.AdaptationPattern): each
    // structured application among its outer layers formed under the binder a source has fixed (ApplySemantics, as FormedApplication), a
    // parameter Type the argument fits by the common adaptation as any argument fits its parameter. The adaptation reaches only the outer
    // layers, so nothing below them is formed. `part` is the argument part (null for a position of several typed parts, their common
    // Type), whose kind its owner decides (KindOf). An exact source (IsExactSource) of a part that is evidence is kept, since its evidence
    // is its own outer Semantics, never converted (IsSource), so owner and ref evidence still conflict in any order. A Literal is no
    // evidence (SPEC 10.5.1, 10.2.1; the owner's O-294 (b)): its default fits every pair layer whose binder evidence fixed, an exact
    // source and an occurrence of the original whose Type is still open alike (a borrowed temporary under ref), and binds only what no
    // evidence binds. Each layer it forms adds its slot to `formed`, which FixedPattern.Of leaves out of the open slots: a formed layer
    // is in the caller's terms, whatever symbol its binder has.
    // Null where a binding forms no Type (Unformed, BU-240).
    private BoundType? FittedPattern(BoundType pattern, Koto function, SlotFrame frame, ArgumentPart? part, ref SlotSet formed)
    {
        var literal = part is { } argument && this.KindOf(argument) == PartKind.Literal;
        if (literal && pattern is { Kind: BoundTypeKind.Parameter, Symbol: { Kind: BindingSymbolKind.SemanticsTarget, Type: { } original } pair } &&
            FrameSlot(function, pair) is >= 0 and var own && own < frame.Types.Length && frame.Types[own] is null &&
            this.FormedUnder(frame, own, original, pattern.Origin, out var fixedForm))
        {
            formed.Add(own);
            return fixedForm;
        }

        if (pattern is not { Kind: BoundTypeKind.SemanticsApplication or BoundTypeKind.Semantics, HasAbstractPart: true, Components: [var target] })
        {
            return pattern;
        }

        if (this.FittedPattern(target, function, frame, part, ref formed) is not { } fitted)
        {
            return null;
        }

        if (pattern.Kind == BoundTypeKind.SemanticsApplication && FrameSlot(function, pattern.Symbol!.Root) is >= 0 and var slot &&
            (literal || !IsExactSource(pattern, function, frame)) && this.FormedUnder(frame, slot, fitted, pattern.Origin, out var formedType))
        {
            formed.Add(slot);
            return formedType;
        }

        return ReferenceEquals(fitted, target) ? pattern : this.types.Rebuild(pattern, [fitted], pattern.Origin, (BoundOrigin[])pattern.OriginArguments);
    }

    // SPEC 10.8: whether a pattern still holds an application whose pair binder no source has fixed, read as FormedApplication forms
    // (a bound application's target is still in the callee's terms). Such an input waits until every source of its binder is in.
    private bool HasOpenApplication(BoundType pattern, Koto function, SlotFrame frame)
    {
        if (!pattern.HasAbstractPart)
        {
            return false;
        }

        this.termWalks++;
        if (pattern is { Kind: BoundTypeKind.SemanticsApplication, Symbol: { } selector, Components: [var target] } &&
            FrameSlot(function, selector.Root) is >= 0 and var slot && slot < frame.Types.Length)
        {
            return Selector(frame, slot) is null || this.HasOpenApplication(target, function, frame);
        }

        for (var i = 0; i < pattern.Components.Count; i++)
        {
            if (this.HasOpenApplication(pattern.Components[i], function, frame))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 10.8 ("An unbound s is inferred from the outer Semantics of the evidence matched against each pair layer of s"; "owner and
    // ref evidence for one s conflict in any argument order"; the owner's readings O-243 (a), O-255 (a) and O-263 (a)): whether
    // `actual` stands as an exact source of pair slot `slot`'s binder: the evidence at an occurrence of the pair's original or at an
    // application of a bare slot or a closed leaf Type (IsExactSource), the expected result included. Each gives its outer Semantics: the first exact source
    // of a slot nothing has fixed becomes the slot's selector evidence, and every other one must agree with it, whichever comes first:
    // both form the same layer over one `target` under the premises at the solve's node (ApplySemantics, EnterEvidence: a conditional
    // member's premise included; an owner source forms the target itself, so owner evidence is
    // compared as any other is; a binding that forms none, a pair target alone, agrees only with itself outside a split's run: a
    // Language verdict, no Unformed fact (F's O1 (a)), which only refuses the candidate (refusedOnSplit: never dropped so that another
    // wins, SPEC 10.1, G812 ruling 141, ClassifySelection); a run of a split check compares its case's layer). A slot bound with no
    // selector evidence was fixed before any evidence (explicit Type arguments, a construction's
    // fixed slots): its binder is not inferred, so nothing is compared. Never supplies no evidence, nor does an outer Type's
    // open slot, which is unknown, neither an owner nor a borrow (Binding.OpenSlots).
    private bool IsSource(SlotFrame frame, int slot, BoundType actual, BoundType target)
    {
        if (ReferenceEquals(actual, BoundType.Never) || IsOpenAtom(actual))
        {
            return true;
        }

        if (frame.Selectors[slot] is not { } evidence)
        {
            if (PairBinding(frame, slot) is null)
            {
                frame.SetSelector(slot, actual);
            }

            return true;
        }

        if (ReferenceEquals(evidence, actual))
        {
            return true;
        }

        var saved = this.EnterEvidence(frame);
        var formsUnder = this.FormsUnder(evidence) && this.FormsUnder(actual);
        var agrees = (formsUnder || this.splitOpen) &&
            this.ApplySemantics(evidence, target, null, frame.View) is { } formed && ReferenceEquals(formed, this.ApplySemantics(actual, target, null, frame.View));
        if (!formsUnder && !this.splitOpen)
        {
            this.refusedOnSplit = true;
            this.splitRefusals++;
        }

        this.premiseUse = saved;
        return agrees;
    }

    // SPEC 8.1.2, 10.8, 8.3.4: `s/target` formed under pair slot `slot`'s binder (ApplySemantics); false while no source has fixed it. One
    // meaning each (PremiseScope): the slot's stored binding is the Type every phase substitutes, so it forms as that Type is; while the
    // slot is unbound, its selector evidence is a source's outer Semantics at this call, so it forms under the premises at the solve's
    // node (EnterEvidence), as IsSource compares it. `formed` is null where the binder forms no Type (Unformed, BU-240).
    private bool FormedUnder(SlotFrame frame, int slot, BoundType target, BoundOrigin? origin, out BoundType? formed)
    {
        formed = null;
        if (Selector(frame, slot) is not { } evidence)
        {
            return false;
        }

        if (PairBinding(frame, slot) is { } binding)
        {
            formed = this.ApplySemantics(binding, target, origin, frame.View);
            return true;
        }

        var saved = this.EnterEvidence(frame);
        formed = this.ApplySemantics(evidence, target, origin, frame.View);
        this.premiseUse = saved;
        return true;
    }

    // SPEC 8.1.2, 10.8: the Type an application pattern forms against `actual`, in two phases whatever the order of the sources: an
    // exact source (IsExactSource) first stands as one (IsSource; false when it disagrees with the binder's other exact sources); then
    // any application is formed under the binder's binding or, while that is unbound, its selector evidence, which only exact sources
    // give. None: an application whose binder no exact source has fixed yet supplies nothing (a structured one is formed when its
    // source is read again, SettleSources; Never with no evidence). The pattern itself for a pair the
    // callee does not bind (an enclosing declaration's, a fixed layer).
    private bool SourcedLayer(BoundType pattern, BoundType actual, Koto function, SlotFrame frame, out BoundType? formed)
    {
        formed = pattern;
        if (pattern.Symbol is not { } selector || FrameSlot(function, selector.Root) is not (>= 0 and var slot) || slot >= frame.Types.Length)
        {
            return true;
        }

        var target = pattern.Components[0];
        formed = null;
        var exact = IsExactSource(pattern, function, frame);
        if (exact && !this.IsSource(frame, slot, actual, target))
        {
            return false;
        }

        frame = exact ? frame with { Since = 0 } : frame; // An exact source forms its own layer at once.
        return !this.FormedUnder(frame, slot, target, pattern.Origin, out formed) || formed is not null; // Unformed (BU-240): the part fails and the call is Unsupported.
    }

    // SPEC 10.8, 8.1.2: the actual an occurrence of a pair's original binds its slot with: null when it disagrees with the binder's
    // other sources (IsSource), the candidate then inapplicable and an expected result filling nothing; an annotated occurrence's
    // (`s{b}/T`) with its outer Origin replaced by the solve's open region for the slot (keyed by the frame's node), since the
    // annotation binds only the occurrence's slot and other evidence fills the region, in either order. Any other slot pattern's
    // actual is itself.
    private BoundType? OccurrenceActual(BoundType pattern, BoundType actual, SlotFrame frame, int slot)
    {
        if (pattern.Symbol is not { Kind: BindingSymbolKind.SemanticsTarget, Type: { } target })
        {
            return actual;
        }

        if (!this.IsSource(frame, slot, actual, target))
        {
            return null;
        }

        return pattern.Origin is not null && actual.Origin is not null
            ? this.WithOrigins(actual, this.AnnotatedOuterRegion(frame.Node, slot), (BoundOrigin[])actual.OriginArguments) : actual;
    }

    // SPEC 10.8 Solving: whether evidence agrees with what stands at a pair's bare target in structure and Semantics (Origins are judged
    // after selection), as the two meet in `view` (InOneForm); none agrees with a pair whose binding forms no target (DirectTarget, BU-240).
    private bool AgreeAtTarget(BoundType? target, BoundType actual, BindingScope view)
        => target is not null && this.InOneForm(target, actual, view) is var (bound, met) &&
            (ReferenceEquals(bound, met) || (this.FitsStructuralPart(met, bound) && this.FitsStructuralPart(bound, met)));

    // With `evidence`, the actual is a known call signature (SPEC 10.5, 10.8): an argument's, or the parts an anonymous header writes.
    // Its structure and Semantics are evidence, and its Origins are not compared: applicability judges no Origin part (SPEC 15.6.1),
    // and the argument fits the substituted parameter after selection. An Origin the signature itself quantifies, such as a per-call
    // input, is never itself the solution of an Origin inside a slot (SPEC 10.8, O-854 (I)): it is instantiated as the call's evidence
    // variable (OpenKnownOrigins), whose bounds from this comparison contribute to the solve under 15.3.6.
    // With `relateLater`, the actual is a value's Type whose Origin relations to the solution are judged after selection (SPEC 15.6.1),
    // so Origin evidence never fails a structurally equal slot binding; `polarity` is the position's (ComponentPolarity), 0 below an
    // exclusive layer or an invariant schema slot. `binder` is the solve's binder (SolveBinder): its Declaration's Constraints decide a
    // read Type, and its SlotOwner's slots are the ones bound.
    private bool Infer(BoundType pattern, BoundType actual, SolveBinder binder, SlotFrame frame, bool inferOrigins = false, bool lengths = false, bool structural = false, SignatureEvidence? evidence = null, bool relateLater = false, int polarity = 1)
    {
        // R7-C3 (design §3, J4 at the head; D-779): the evidence in its class's form in the solve's view (SlotFrame.View), once per
        // step (the table keeps each form), so every branch below, a decomposition and a first binding included, reads formed evidence.
        actual = this.ClassForm(actual, frame.View, out _);
        var arguments = frame.Types;

        // SPEC 8.2.3 Structure, 8.1.1: a plain slot takes an owner layer of the evidence (13.5.5: a follow of its values sees it) and a written
        // layer meets it, binder by binder; any other part of the pattern and a pair slot's split meet its target.
        if (pattern.Kind != BoundTypeKind.SemanticsApplication &&
            !(pattern is { Kind: BoundTypeKind.Parameter, Symbol.Kind: not BindingSymbolKind.SemanticsTarget } && FrameSlot(binder.SlotOwner, pattern.Symbol!) >= 0))
        {
            actual = this.BelowOwnerLayers(actual, frame.View);
        }

        // G1128 R1.3 (h): S's position at a function reference (structural, neither a value's Type nor a known signature) is a
        // binding too: its first and every later one that differs in its Origins (the reference branch below), so the reference
        // reads its distinct bindings (PlaceReferenceSlots). A later one of the same normalized Type is that binding (SPEC 10.8).
        var reference = structural && !relateLater && evidence is null;
        if (pattern.Kind == BoundTypeKind.AssociatedProjection)
        {
            // An associated Type is not an injective constructor: infer its receiver from
            // other inputs, then check the substituted complete parameter in candidate fitting.
            return true;
        }

        if (pattern.Kind == BoundTypeKind.TargetProjection && pattern.Symbol is { } projected &&
            FrameSlot(binder.SlotOwner, projected.Root) is >= 0 and var projectionSlot)
        {
            // The target's binding is the direct target of the pair's, once another input, an explicit argument or the result fixes it, and
            // until then the first evidence here, which the frame keeps (SlotFrame.Targets): the target alone does not determine a pair's
            // Semantics. All evidence (SlotEvidence, as a slot's) agrees with it (AgreeAtTarget). A binding is the caller's Type and never a
            // pattern: in a recursive call or a construction of the enclosing structure its symbols are the callee's own slots. A Type that
            // is not whole yet (a hole, an open slot) is compared and not kept.
            if (projectionSlot >= arguments.Length)
            {
                return false;
            }

            var part = SlotEvidence(actual);
            var whole = arguments[projectionSlot];
            if (part is not null && (whole is not null || frame.Targets[projectionSlot] is not null))
            {
                return this.AgreeAtTarget(whole is null ? frame.Targets[projectionSlot] : this.DirectTarget(whole), part, frame.View) || Misfit(pattern);
            }

            if (part is { ContainsOpenSlot: false } && !HasArrayLengthHole(part))
            {
                frame.SetTarget(projectionSlot, part);
            }

            return true;
        }

        if (pattern.Kind == BoundTypeKind.SemanticsApplication)
        {
            // SPEC 8.1.2: matched as the Type it forms (SourcedLayer): a layer by its target, in the callee's terms, against what stands
            // below it in the actual (MetBelow: an owner layer too); a family as the Type it is, case by case.
            // DECISIONS BU-240 (G812 rulings 104 C-E5, 106 C-I1): in a structural walk each compared split layer is its own part of a split
            // search. What lies below it is compared with the part its case formed, so the layers below are handed its reads
            // (CarrySplitPart) until they fit; a sibling layer is handed nothing.
            var target = pattern.Components[0];
            var handed = this.splitCarried;
            if (structural)
            {
                this.EnterSplitPart();
            }

            if (!this.SourcedLayer(pattern, actual, binder.SlotOwner, frame, out var formed))
            {
                return false;
            }

            // SPEC 10.5.3 (PLAN G1747): S's part tells a reference the Semantics of a binder that no exact source has told, the part's
            // own layer or owner, an owner layer of the part read as its target (SPEC 8.1.1); a layer over a layer (`s/(ref/i32)` at
            // `ref/(ref/i32)`) and an abstract Type tell none.
            if (formed is null && reference && this.BelowOwnerLayers(actual, frame.View) is var told && Tells(told) && Tells(target) && (told.Kind != BoundTypeKind.Semantics || target.Kind != BoundTypeKind.Semantics))
            {
                actual = told;
                frame.SetSelector(FrameSlot(binder.SlotOwner, pattern.Symbol!.Root), actual);
                _ = this.FormedUnder(frame, FrameSlot(binder.SlotOwner, pattern.Symbol!.Root), target, pattern.Origin, out formed);
            }

            if (formed is null)
            {
                frame.MeetOpenLayer();
                return true;
            }

            if (structural)
            {
                this.CarrySplitPart(this.splitPartStamp);
            }

            var fits = formed.Kind != BoundTypeKind.SemanticsAdaptation
                ? MetBelow(pattern, formed, actual, binder.SlotOwner, frame) is { } below ? this.Infer(
                    target,
                    below,
                    binder,
                    frame,
                    inferOrigins,
                    lengths,
                    structural,
                    evidence,
                    relateLater,
                    !ReferenceEquals(formed, target) && IsInvariantLayer(formed, this, null, default) ? 0 : polarity) : IsOpenAtom(actual) || Misfit(pattern)
                : this.Infer(formed, actual, binder, frame, inferOrigins, lengths, structural, evidence, relateLater, polarity);
            if (fits)
            {
                this.splitCarried = handed;
            }

            return fits;
        }

        // SPEC 3.1.1: the wrapping Scalar Wrapping<u8> is the instance of the pattern Wrapping<T>, so T is inferred from
        // the Scalar's integer argument; the substituted parameter then normalizes to the same Scalar.
        if (actual.IsWrappingInteger && pattern is { Kind: BoundTypeKind.Constructed, Components.Count: 1 } && pattern.Symbol?.LibraryDeclaration == KimiDeclarationId.Wrapping)
        {
            return this.Infer(pattern.Components[0], actual.Underlying, binder, frame, inferOrigins, lengths, structural, evidence, relateLater, polarity);
        }

        if (pattern.Kind == BoundTypeKind.Parameter && FrameSlot(binder.SlotOwner, pattern.Symbol!) is var slot && slot >= 0)
        {
            if ((uint)slot >= (uint)arguments.Length || this.OccurrenceActual(pattern, actual, frame, slot) is not { } occurrence)
            {
                return false;
            }

            actual = occurrence;

            if (HasArrayLengthHole(actual))
            {
                // An incomplete annotation cannot become a generic argument. Established argument evidence is checked
                // against it at the ordinary result fit; without such evidence the slot remains unsolved.
                return arguments[slot] is not { } establishedArray || (this.InOneForm(establishedArray, actual, frame.View) is var (array, hole) && this.FitsStructuralPart(array, hole));
            }

            if (SlotEvidence(actual) is not { } given)
            {
                if (frame.EnvironmentJudgment(slot) is null)
                {
                    frame.SetEnvironmentJudgment(slot, new(PendingJudgmentKind.EnvironmentResult, evidence!.Value.Source, pattern.Symbol));
                }

                return true;
            }

            actual = given;
            if (arguments[slot] is { } previous)
            {
                // R7-C2c2 c2-4b (design R4.12c, J4): a slot's bindings agree (SPEC 10.8 Solving: an explicit Type argument is kept; the
                // bindings agree in structure and Semantics) over identical Types (8.2.3): the kept binding and the evidence in their
                // class's form in the solve's view (SlotFrame.View), once, before every comparison below; the Completion unthreaded
                // (ClassForm's contract). The evidence is formed at Infer's head (R7-C3), so a first binding and a decomposition read it formed.
                previous = this.ClassForm(previous, frame.View, out _); // the evidence is formed at Infer's head

                // SPEC 8.2.3 Structure, 10.8: the two meet in one form (InOneForm). A fixed slot keeps its Type as written; another takes the form
                // they met in, and so do its recorded bindings, which OpenSlotVariables compares position by position.
                var kept = previous;
                (previous, actual) = this.InOneForm(previous, actual, frame.View);
                if (!frame.Fixes(slot) && !ReferenceEquals(kept, previous))
                {
                    kept = previous;
                    frame.ReadBindings(this, slot);
                }

                var held = false;
                if ((relateLater || evidence is not null) && (ReferenceEquals(previous, actual) ||
                    (this.FitsStructuralPart(actual, previous, out held) && this.FitsStructuralPart(previous, actual))))
                {
                    // SPEC 10.8 (as revised; O-450 (a), O-451 (a)), 15.3.6: Origin evidence for a slot never makes the candidate
                    // inapplicable, and the bindings agree in structure and Semantics. The frame keeps the first binding's Type until the
                    // late solve; every evidence binding is recorded with its composed polarity, this later one as the first below, by
                    // whichever caller matched it (an argument, a header, a Callable signature; G147 ruling 59: no caller's flag decides
                    // it), and its Origins bound the slot's variables, so Infer merges no Origins. Whether the slot is fixed is the slot
                    // step's one test (SlotSolution.FixedSlot, read before the bindings): a fixed slot keeps its Type. Evidence held
                    // against a fill's atom waits and records nothing (Binding.OpenSlots: fill first, K's D-1132).
                    if (!held)
                    {
                        frame.AddBinding(slot, actual, polarity);
                    }

                    frame.SetType(slot, kept);
                    return true;
                }

                // Binding.OpenSlots (SPEC 10.8 Solving; K's D-1132, ArgFlow ruling 154): the expected result's match fills a slot with
                // the structure its fills agree in (FillOpenSlots), so no traversal order keeps the first atom met; fills that still meet
                // an atom against a part agree in none, and the match fails. A function reference's match at an open S fills alike, but
                // there two distinct atoms hold: no reader keeps its fills, S is only compared, and the reference binds its slots again
                // from the closed S after selection (SPEC 10.5.3; PLAN G1747).
                if (inferOrigins && !relateLater && evidence is null && (previous.ContainsOpenSlot || actual.ContainsOpenSlot))
                {
                    var filled = this.FillOpenSlots(previous, actual);
                    var met = this.FillOpenSlots(actual, previous);
                    if (!ReferenceEquals(filled, met) && (!this.FitsStructuralPart(met, filled, out var apart) || (apart && !reference)))
                    {
                        return false;
                    }

                    if (reference && frame.FixedTypes[slot] is null)
                    {
                        frame.AddBinding(slot, actual, polarity); // As below: its Origins count at an open S as at a closed one (HoldReferenceSlots).
                    }

                    frame.SetType(slot, filled);
                    return true;
                }

                // SPEC 10.8, 15.6.1 (PLAN G379 (b)): the parts of S that one slot of a function reference takes agree in structure alone. Each is
                // recorded, one of the same Type too, whose polarity may be another, and the reference reads them after the match
                // (PlaceReferenceSlots). A slot fixed before S is matched, by a written argument or its container (InferReferenceSlots), keeps
                // its Type, which the selected one's erasure or Callable proof judges, and records none.
                if (reference && this.SameStructuralPart(previous, actual))
                {
                    if (frame.FixedTypes[slot] is null)
                    {
                        frame.AddBinding(slot, actual, polarity);
                    }

                    frame.SetType(slot, kept);
                    return true;
                }

                // SPEC 10.8: structural matching compares normalized Types, so two spellings of one Function Type, whose per-call
                // inputs have distinct binders, are one binding. The expected result's match agrees with the slot's binding in structure
                // alone, here and with an atom above: an Origin relation never ends it, so the slots after this one are filled, and the
                // relation is judged at the destination (SPEC 10.1 step 4, 10.3, 15.6.1; PLAN G2349).
                if (ReferenceEquals(previous, actual) || (!structural && inferOrigins && this.FitsStructuralPart(actual, previous)) ||
                    (structural && previous.Kind == BoundTypeKind.Function && actual.Kind == BoundTypeKind.Function &&
                    this.IsSubtype(actual, previous) && this.IsSubtype(previous, actual)))
                {
                    frame.SetType(slot, kept);
                    return true;
                }

                return Misfit(pattern);
            }

            // SPEC 10.8: the pair's binding agrees with the evidence its bare target already has, as that evidence would with it.
            if (frame.Targets[slot] is { } fixedTarget && !this.AgreeAtTarget(this.DirectTarget(actual), fixedTarget, frame.View))
            {
                return Misfit(pattern);
            }

            frame.SetType(slot, actual);
            if (relateLater || evidence is not null || reference)
            {
                frame.AddBinding(slot, actual, polarity);
            }

            return true;
        }

        // R7-C3 (F's C2 ruling 276 (1); SPEC 8.2.3): a Type parameter that is no slot of the solve (an enclosing declaration's, as a
        // nested callee's signature names it) is a Type of the solve's view, so it meets the formed evidence in its class's form there,
        // by the judge that formed the evidence at the head.
        if (pattern.Kind == BoundTypeKind.Parameter)
        {
            pattern = this.ClassForm(pattern, frame.View, out _);
        }

        // BU-294 (b): a pattern meeting the identical Type of the call's scope holds without binding only where it names no slot of the
        // call (MentionsSlots over AllSlots); otherwise it is compared part by part, so each slot it names meets the caller's Type of the
        // same symbol (a self-call's or an own construction's, whose Types intern to the callee's patterns). Every slot-naming kind was
        // taken above (TargetProjection, SemanticsApplication, the Parameter slot; an adaptation has its family's children), so the leaf
        // clauses below still meet only non-identical pairs. AllSlots covers CallSlotCount: a method's container slots are never named
        // (OwnSlot reads its own slots only), and a constructor's enclosing slots are named and walked, each a fixed binding met above.
        if (ReferenceEquals(pattern, actual) && !this.MentionsSlots(pattern, binder.SlotOwner, this.AllSlots(CallSlotCount(binder.Declaration))))
        {
            return true;
        }

        // PLAN G924 AF-3b v3-A (Binding.OpenSlots; S1): an atom on the actual side holds against a pattern part that is no slot of the
        // solve and binds nothing; a slot of the solve takes it above, as any first binding (a fill).
        if (IsOpenAtom(actual))
        {
            return true;
        }

        // An interned leaf that passes these tests differs from the pattern in its Origin alone, which is evidence or a later relation
        // where Origins are not compared here: a pair layer's outer slot is such an Origin (SPEC 8.1.2, 15.3.6; PLAN G758). A held row's
        // parts are parts (PartsOf), so a Type with one is no leaf.
        // SPEC 10.8: under another Kind, Symbol, Semantics or part count no part of the actual stands on a pattern part's path, so nothing
        // after the misfit binds a slot and the match ends here (Misfit).
        var (patternParts, actualParts) = (this.PartsOf(pattern), this.PartsOf(actual));
        if (pattern.Kind != actual.Kind || pattern.Symbol != actual.Symbol || pattern.Semantics != actual.Semantics ||
            (!inferOrigins && evidence is null && !ReferenceEquals(pattern.Origin, actual.Origin)) || pattern.OriginArguments.Count != actual.OriginArguments.Count || pattern.Components.Count != actual.Components.Count || pattern.LengthArguments.Length != actual.LengthArguments.Length || (patternParts.Types.Count == 0 && pattern.LengthArguments.Length == 0 && patternParts.Origins.Count == 0 && (ReferenceEquals(pattern.Origin, actual.Origin) || !this.types.SameContext(pattern, actual))))
        {
            return Misfit(pattern);
        }

        // SPEC 7.4.4: a length or a part that misfits fails the match (Misfit), and the parts after it still bind their slots (TryCandidate).
        // Each is a place (AtPlace).
        var (start, place) = (this.refusedPlaces, this.EvidenceMark);
        var matches = lengths && pattern.Kind == BoundTypeKind.FixedArray
            ? actual.Length < 0 || InferLengthSlot(this.LengthOf(pattern), this.LengthOf(actual)) || MisfitLength(this.LengthOf(pattern))
            : pattern.Length == actual.Length && ReferenceEquals(pattern.LengthExpression, actual.LengthExpression);
        _ = this.AtPlace(place, matches);
        for (var i = 0; i < pattern.LengthArguments.Length; i++)
        {
            var required = pattern.LengthArguments[i];
            var supplied = actual.LengthArguments[i];
            place = this.EvidenceMark;
            var same = ReferenceEquals(required, supplied) || (required is not null && supplied is not null && lengths && InferLengthSlot(required, supplied));
            matches &= this.AtPlace(place, same);
        }

        for (var i = 0; i < patternParts.Origins.Count; i++)
        {
            if (!inferOrigins && evidence is null && !ReferenceEquals(patternParts.Origins[i], actualParts.Origins[i]))
            {
                return false;
            }
        }

        // PLAN G2342: a Function Type pair's parts are read across its per-call quantifier (inferPairs, read by OpenKnownOrigins).
        var enclosing = this.EnterInferPair(pattern, actual, polarity);
        try
        {
            for (var i = 0; i < patternParts.Types.Count; i++)
            {
                matches &= this.AtPlace(this.EvidenceMark, this.Infer(
                    patternParts.Types[i],
                    actualParts.Types[i],
                    binder,
                    frame,
                    inferOrigins,
                    lengths,
                    structural,
                    evidence,
                    relateLater,
                    this.ComponentPolarity(pattern, i, polarity, default)));
                if (this.splitOpen && this.refusedPlaces != start)
                {
                    break; // A run of a split search: refused, and blamed on what this part read (RestsOnSplitCases); no later part is read.
                }
            }
        }
        finally
        {
            this.LeaveInferPair(enclosing);
        }

        return matches;

        // What a part's Type gives as evidence, at a slot and at a pair's bare target alike. SPEC 10.2.2: a parameter of a read Type
        // (Position, PositionRange, PrimitiveInteger) binds the terminal referent; the argument is then value-read. SPEC 8.10, 7.7.4: a
        // result over the closure's hidden environment receiver satisfies no Callable signature and no erasure, so it is none (null); the
        // Callable proof or the conversion judges it against the rest. SPEC 10.8, 15.3.4 (PLAN G2342): the per-call Origins that it would
        // lend a slot are opened (OpenKnownOrigins); S's at a function reference, at any level, are the reference's own rule's
        // (PerCallReferenceSlot, DECISIONS R7-M387; DIAGNOSTICS).
        BoundType? SlotEvidence(BoundType part)
        {
            if (!structural && part.SafeReferent is not null &&
                ComparisonReferent(part) is var referent && !ReferenceEquals(referent, part) && this.InfersReadReferent(pattern, binder.Declaration, frame.Node))
            {
                part = referent;
            }

            return evidence is { Binder: FunctionKoto closure } && ClosureDef.Of(closure) is not null && this.HasEnvironmentOrigin(part, closure)
                ? null : reference ? part : this.OpenKnownOrigins(part, evidence?.Binder, evidence?.Source, frame.Node);
        }

        // A local annotation's length hole (a negative Length, above) supplies no evidence for a callee's length slot. SPEC 10.8 Solving,
        // Binding.OpenSlots (ArgFlow rulings 166, 167): a length slot's bindings agree by the Type slot's rule above: the first is kept and an
        // equal one agrees; evidence held against a fill's atom waits; in the expected result's match and a function reference's a length atom
        // takes the closed length its fill meets, and two distinct atoms agree in none in the first, but hold in the second. InferLength
        // keeps the length-specific forms.
        bool InferLengthSlot(BoundLength required, BoundLength supplied)
        {
            var holds = this.InferLength(required, supplied, binder.SlotOwner, frame, out var slot);
            if (slot < 0)
            {
                return holds;
            }

            if (frame.Lengths[slot] is not { } previous)
            {
                frame.SetLength(slot, supplied);
                return true;
            }

            if (ReferenceEquals(previous, supplied) || ((relateLater || evidence is not null) && previous.ContainsOpenSlot != supplied.ContainsOpenSlot))
            {
                return true;
            }

            if (!inferOrigins || (previous.ContainsOpenSlot == supplied.ContainsOpenSlot && !(reference && previous.ContainsOpenSlot)))
            {
                return false;
            }

            if (!supplied.ContainsOpenSlot)
            {
                frame.SetLength(slot, supplied);
            }

            return true;
        }

        // SPEC 10.8 call-signature matching (PLAN G2824): under a known call signature (`evidence`) only the parts of S that hold an
        // unbound slot are matched, so a misfitting part that names no slot the solve's seeding left open (NamesOpenSlot over the frame's
        // fixed slots, FrameFixedSlots; never a binding's presence) is no evidence: it holds and binds nothing, and its fit is 10.7's,
        // judged after the match by its own owner: the Callable Constraint at F by step 5's proof (an Unknown candidate is never dropped so
        // that another wins, SPEC 10.1), an erasure or a subtyping by its adaptation. A misfit at a part naming an open slot fails, as every
        // misfit does without `evidence` (10.8 Solving: conflicting evidence). Every misfit exit such a part reaches asks it: the pair
        // target, the layer target, the slot, the leaf (Misfit) and the length place (MisfitLength); the sourced layer and the occurrence
        // fail only at an open pair binder (IsSource compares nothing for one fixed before any evidence), so they ask nothing.
        bool Misfit(BoundType part) => evidence is not null && !this.NamesOpenSlot(part, FrameFixedSlots(binder.SlotOwner, frame), default);

        bool MisfitLength(BoundLength part) => evidence is not null && !this.NamesOpenSlot(part, FrameFixedSlots(binder.SlotOwner, frame));
    }

    // SPEC 10.8, 10.8.1, 6.5.2 step 2 (DECISIONS: the fixed bindings): a solution's slot bindings fixed before any evidence, over the slot
    // owner's slots (FixCallSlots for a candidate, ConstructionSlots for a construction Type, a Case construction's seeding): each slot's
    // binding, an open slot as its own parameter (an inferred construction, a structure's or a Case's, leaves one beside fixed ones, and
    // so does a method or a requirement: its container slots seeded fixed from Declaring after its own slots, SeedDeclaringSlots, and an
    // own slot that no explicit argument supplies left open beside them; whether a slot is open is the seeding's mark, Open, never this
    // value), and the lengths, null where none is fixed; no Types when no slot is fixed. The adaptation reads it through FixedPattern;
    // whether a pattern is complete under it is read from the frame before any evidence instead (the contract above). A seeding's
    // FixedSlots views its frame's fixed columns and open marks (SlotFrame.FixedTypes, FixedLengths, OpenMarks), so its spans live until
    // the frame is seeded again or returned; ConstructorType's, which has no frame, views the declaring Type's components.
    private readonly ref struct FixedSlots(Koto? owner, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths)
    {
        internal Koto? Owner { get; } = owner;

        internal ReadOnlySpan<BoundType?> Types { get; } = types;

        internal ReadOnlySpan<BoundLength?> Lengths { get; } = lengths;

        // The declaring occurrence the slots are seeded from (ConstructionSlots), which a substitution reads a method's container slots
        // from (selfcall F1); null for explicit Type arguments alone.
        internal BoundType? Declaring { get; init; }

        // The scope the bindings are Types of (SlotFrame.View), which reads a pattern they complete (FixedPattern.Of); null where no slot is.
        internal BindingScope? View { get; init; }

        // Per slot, whether the seeding left it open (SlotFrame.OpenMarks); empty for a view that leaves none open.
        internal ReadOnlySpan<bool> Open { get; init; }

        // A requirement's Self column (FixCallSlots), which a substitution under these slots carries (CallSubstitution.Self); null for
        // every other binder.
        internal BoundType? Self { get; init; }

        // The one fixed predicate: the seeding fixed the slot, a binding or a length it did not leave open, whatever Type the binding is.
        internal bool Fixes(int slot)
            => slot < this.Types.Length && !(slot < this.Open.Length && this.Open[slot]) &&
                (this.Types[slot] is not null || (slot < this.Lengths.Length && this.Lengths[slot] is not null));
    }

    // SPEC 10.2.2 step 1, 10.8, 6.5.2 step 2: the adaptation entry's (AdaptInput's) only input.
    // - Responsibility: the pattern under the slot bindings fixed before any evidence, and whether it names a slot those bindings leave open.
    // - Inputs: a pattern of the callee's declaration with its FixedSlots and the slots FittedPattern formed in it (Of; a declared pattern
    //   forms none, `default`), or a Type stated at the call (Open): a completed parameter Type, or a conversion's, a property's, a
    //   receiver's or a value call's pattern, which holds no slot.
    // - Outputs: Type, FixedSlots substituted (an open slot stays its own parameter, a requirement's Self is FixedSlots.Self), and
    //   NamesOpenSlot.
    // - Invariants: NamesOpenSlot is read from Of's input pattern, FixedSlots.Fixes and the layers FittedPattern formed (NamesOpenSlot),
    //   never from Type: after substitution a fixed binding may carry an open slot's symbol, or be the slot's own parameter. Open's is false.
    // - Prohibitions: while NamesOpenSlot holds, no part of Type is compared with a Type of the call's scope (DECISIONS BU-294 (b)); it
    //   steers nothing else.
    private readonly struct FixedPattern
    {
        private FixedPattern(BoundType type, bool namesOpenSlot)
        {
            this.Type = type;
            this.NamesOpenSlot = namesOpenSlot;
        }

        internal BoundType Type { get; }

        internal bool NamesOpenSlot { get; }

        // A pattern without an open slot is complete, so its image is a Type of the call's scope, read there (SPEC 8.2.3 Structure; the
        // candidate's fit reads it likewise, FrameType); one with an open slot is still in the callee's terms, which no premise of the
        // caller reads (BU-294 (b)).
        internal static FixedPattern Of(Binding binding, BoundType pattern, in FixedSlots fixedSlots, in SlotSet formed)
        {
            var open = binding.NamesOpenSlot(pattern, fixedSlots, formed);
            var type = fixedSlots.Types.IsEmpty && fixedSlots.Self is null ? pattern
                : binding.Substitute(pattern, SubstitutionOf(fixedSlots.Owner!, fixedSlots.Declaring, fixedSlots.Types, fixedSlots.Lengths) with { Self = fixedSlots.Self }) ?? pattern;
            return new(!open && fixedSlots.View is { } view ? binding.ContractType(type, view) : type, open);
        }

        internal static FixedPattern Open(BoundType pattern) => new(pattern, false);
    }

    // SPEC 10.2.2, 10.8, 10.8.1: the binder of one solve, which the unifier (Infer) is given: a candidate's function (a constructor
    // included), an enum constructing a Case, a referenced function. Its Declaration's Constraints decide a read Type
    // (InfersReadReferent); its slots are SlotOwner's (CallSlotOwner: the structure for a constructor). It is formed per read
    // (SlotSolution.Solve), so it holds no slot set. Made only from a function or an enum, so a slot owner (a structure) is never
    // passed where the binder is meant.
    private readonly struct SolveBinder
    {
        internal SolveBinder(FunctionKoto function)
            : this((Koto)function)
        {
        }

        internal SolveBinder(EnumKoto declaration)
            : this((Koto)declaration)
        {
        }

        private SolveBinder(Koto binder) => (this.Declaration, this.SlotOwner) = (binder, CallSlotOwner(binder));

        internal Koto Declaration { get; }

        internal Koto SlotOwner { get; }
    }
}
