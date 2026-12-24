// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// A Closure Type's call signature and Origin arguments, and the instance of a nested definition's Type, a Closure Type or the Item of
// a function declared in a body (SPEC 3.2.1, 6.1.3, 7.7.3, 15.3.4, 15.3.5, 15.6.4, 15.8.2; DECISIONS R5-M63, R4-M152, R4-M159, BU-60;
// PLAN G846).
// - Responsibility: ClosureType, a definition's Type with its Origin arguments: the atoms of enclosing Closures its signature names (a receiver,
//   an environment binding, a call result or an input, in any Origin position, raw layers included), which its own Type carries, so
//   every walk that images a Type's Origins (a maker's call, P8's publication, an instantiation, erasure) images them with its
//   environment; FixedAtoms, the one walk of the enclosing anonymous functions' atoms a Type names (R7-D3); ClosureSignature, a
//   Closure Type's call signature as its value reads it:
//   its definition's under its closure context, each definition argument replaced by the Type's; ClosureDefinitionSignature, the
//   definition's under the context, which a call declares (CallPlan.DeclaredSignature) and retention reads; SlotOf,
//   the position of a definition's slot in its signature, published once (BoundClosure.Slots); ClosureArgumentOccurrence, that position
//   for an argument of a Closure Type
//   (RegionPosition; a meet in the Type's arguments, ArgumentImage, which a call's Debug check reads too); StatedImage, what an Origin that the definition states is in the
//   environment of a Closure Type whose arguments a local opens (LocalOpening.Stated);
//   CloseNestedTypes, the nested definitions' Types an instance makes closed, each holding that instance as its context
//   (BoundType.InstanceContext: a function's instance, or TyCtxt.HeldContext of the enclosing Container's instance).
// - Inputs: the definition (BoundClosure.Of), its published signature and its Type (EnvironmentType); for the closing step, the
//   declaration whose instance a nested definition holds (TyCtxt.EnclosingDeclaration).
// - Outputs: interned Types and Origin arguments; the definition's Slots.
// - Invariants: a definition naming no enclosing Closure's atom has no argument, so a flat Closure's Type is unchanged; a Type's
//   arguments are positionally its definition's images; no atom of a Closure that does not enclose a use reaches the use's Types through
//   a Type that passed its maker's call (SPEC 15.3.4); a nested definition's Type without a context is read in its enclosing
//   declaration's frame (TyCtxt.HeldInstance), and one a Type's instance holds through that instance with its Origins (TyCtxt.HeldContext;
//   the owner's O-560 (a), R7-P7b-2).
// - Prohibitions: no second substitution (SubstituteStoredOrigins' PerCallImages); no judgment of a relation; no second producer of a
//   nested definition's context.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 15.8.2, 6.1.3: a Closure Type's call signature as its value reads it: its definition's under the Type's closure context, each of
    // the definition's Origin arguments replaced by the Type's (DECISIONS R4-M159), so a Closure returned from its maker's call reads the
    // Origins that call bound; the definition is the one the Type names (BoundClosure.Of), whatever its literal's creation outcome
    // (DECISIONS R5-M63, R4-M152).
    internal BoundType? ClosureSignature(BoundType type)
    {
        var signature = this.ClosureDefinitionSignature(type);
        if (signature is null || type.OriginArguments.Count == 0)
        {
            return signature;
        }

        // A Type's arguments are positionally its definition's images (R4-M159); a Type with arguments its definition lacks is a broken contract.
        if (BoundClosure.Of(type)!.EnvironmentType is not { } definition || definition.OriginArguments.Count != type.OriginArguments.Count)
        {
            throw new InvalidOperationException($"Closure Type `{type}` has Origin arguments its definition does not declare (InternalInvariant; R4-M159).");
        }

        var from = (BoundOrigin[])definition.OriginArguments;
        var to = (BoundOrigin[])type.OriginArguments;
        for (var i = 0; i < from.Length; i++)
        {
            if (!ReferenceEquals(from[i], to[i]))
            {
                return this.SubstituteSignature(signature, definition.Symbol!.Declaration!, new PerCallImages([], null, null, from, to));
            }
        }

        return signature;
    }

    // The call signature a Closure Type's definition declares, under the Type's closure context as every reader of an instance reads one
    // (TyCtxt.ReadableInstance, DECISIONS R4-M139; CallPlan.DeclaredSignature; retention reads a call in the definition's world), a held
    // context with its instance's Origins (O-560 (a)); null where it is not readable.
    internal BoundType? ClosureDefinitionSignature(BoundType type)
        => BoundClosure.Of(type) is not { } closure ? null
            : closure.Signature is not { } signature ? throw new InvalidOperationException(
                "A Closure value's definition has no Signature (InternalInvariant): one without (a failed slot) is only its own body's receiver (BoundClosure.Of).")
            : type.InstanceContext is { } context ? this.types.ReadableInstance(signature, context) : signature;

    // A Closure Type with another context (DECISIONS BU-60: the Type instance a held context holds, which substitution rewrites), every
    // other part kept.
    internal BoundType WithContext(BoundType type, Subst? context)
        => ReferenceEquals(context, type.InstanceContext) ? type : this.WithContext(type, (BoundType[])type.Components, context);

    // An Origin of a Closure definition's signature, or a meet, in its Type's Origin arguments (ClosureArgumentOccurrence, TyCtxt.SignatureOrigin):
    // ClosureSignature's one substitution (SubstituteStoredOrigin, each definition argument imaged to the Type's, PerCallImages; R4-M159) applied to it.
    // Cost: O(k*A + k^2) per (argument, walk) for k operands and A arguments, paid by every reader of OriginArgumentOccurrence, the variance
    // readers that read only Every.At too, which also allocate a MeetPosition wherever a meet names the target (RP8 measures time and
    // allocations).
    internal BoundOrigin ArgumentImage(BoundOrigin origin, BoundType definition, BoundType type)
        => this.SubstituteStoredOrigin(
            origin, definition.Symbol!.Declaration!, [], new PerCallImages([], null, null, (BoundOrigin[])definition.OriginArguments, (BoundOrigin[])type.OriginArguments));

    // SPEC 15.3.5: the variance of a Closure Type's Origin argument `index`: its definition's (SlotOf); an argument the signature does not
    // name is invariant. With it, the pair layers whose outer slot those occurrences are, grouped by the Origin that names the atom
    // (RegionPosition, DECISIONS R7-M249, R7-M251, R7-M254): the one position gives both. A signature's meet is read
    // in the Type's arguments (ArgumentImage), so the published root's walk meets its own Origins.
    private RegionPosition ClosureArgumentOccurrence(BoundType type, int index)
    {
        if (BoundClosure.Of(type) is not { Signature: not null, EnvironmentType: { } definition } closure || index >= definition.OriginArguments.Count)
        {
            return new(OriginVariance.Invariant, new(true, null), Types: VarianceSet.Of(OriginVariance.Invariant)); // a failed slot (BoundClosure.Of): judged in every case
        }

        var position = this.SlotOf(closure, index);
        if (position.Every.At == OriginVariance.Unused)
        {
            return new(OriginVariance.Invariant, default, Types: VarianceSet.Of(OriginVariance.Invariant));
        }

        var meets = position.Meets;
        for (var i = 0; meets is not null && i < definition.OriginArguments.Count; i++)
        {
            if (!ReferenceEquals(definition.OriginArguments[i], type.OriginArguments[i]))
            {
                // The Type's arguments are not its definition's (a maker's call or an instance imaged them): each meet in the Type's.
                meets = null;
                for (var meet = position.Meets; meet is not null; meet = meet.Next)
                {
                    meets = MeetPosition.Join(meets, this.ArgumentImage(meet.Meet, definition, type), meet.Position.At, meet.Position.Pairs);
                }

                break;
            }
        }

        return position with { Meets = meets };
    }

    // SPEC 15.3.5 (R7-D3 A): the position of `slot` (BoundClosure.Slots' numbering) in the call signature of the published definition `closure`:
    // its occurrences there (OccurrenceOf; those through a Closure Type that the signature names by that definition's own slots) and the
    // premises that the signature's inputs supply (PremisePosition). The one reader and writer of Slots, so a chain of Closures is walked once
    // per link, not once per read and link; a position over a conformance's given conditions is not kept. Precondition: the definition has a
    // Signature.
    private RegionPosition SlotOf(BoundClosure closure, int slot)
    {
        if (slot < closure.Slots.Length && closure.Slots[slot].Version == this.positionsVersion)
        {
            return closure.Slots[slot].Position;
        }

        var (type, signature) = (closure.EnvironmentType!, closure.Signature!);
        var declaring = type.Symbol!;
        BoundOrigin? atom;
        BoundType? parameter = null;
        if (slot < type.OriginArguments.Count)
        {
            atom = type.OriginArguments[slot];
        }
        else
        {
            declaring = this.types.EnclosingDeclaration(declaring)!;
            var self = this.SelfType(declaring);
            var held = slot - type.OriginArguments.Count;
            (atom, parameter) = held < self.OriginArguments.Count ? (self.OriginArguments[held], (BoundType?)null) : (null, self.Components[held - self.OriginArguments.Count]);
        }

        var given = this.givenReads;
        var position = this.OccurrenceOf(signature, atom, parameter).Join(this.PremisePosition(signature, atom, parameter?.Symbol, declaring.Declaration!));
        if (this.givenReads != given)
        {
            return position; // An input's formation uses a conformance as evidence: asked at each read (GivenEvidence).
        }

        if (slot >= closure.Slots.Length)
        {
            var slots = closure.Slots;
            Array.Resize(ref slots, Math.Max(slot + 1, type.OriginArguments.Count));
            closure.Slots = slots;
        }

        closure.Slots[slot] = (position, this.positionsVersion);
        return position;
    }

    // SPEC 3.2.1, 15.3.4, 15.6.4 (DECISIONS R4-M159): the Type of the Closure `function` with its environment and call signature: its Origin
    // arguments are each atom or local region of an enclosing Closure the signature names (FixedAtoms: directly or as a nested Closure's
    // Origin argument, never through a nested Closure's signature), in first-occurrence order. The bound pass and the fill pass are each
    // one query of `visitedParts`.
    private BoundType ClosureType(BindingSymbol symbol, FunctionKoto function, BoundType signature, ReadOnlySpan<BoundType> environment)
    {
        var bound = 0;
        this.FixedAtoms(signature, function, null, ref bound);
        var scratch = this.originScratch.Rent(bound);
        try
        {
            var count = 0;
            this.FixedAtoms(signature, function, scratch, ref count);
            return this.types.Intern(BoundTypeKind.Closure, symbol, SemanticsKind.Owner, environment, originArguments: scratch.AsSpan(0, count));
        }
        finally
        {
            this.originScratch.Return(scratch, clearArray: true);
        }
    }

    // R4-M159's atom walk: the atoms of the anonymous functions enclosing `subject` that a Type names, added to `scratch` in
    // first-occurrence order, raw layers and nested arguments included, at any depth; with no scratch, `count` grows by an upper bound,
    // the candidate occurrences. One query meets each distinct part once: a part met again adds no atom its first visit did not, so the
    // order of first occurrence is kept (DECISIONS BU-63). FixedAtoms crosses a held part's instance (TyCtxt.HeldInstance; R4-M159 under
    // the owner's O-560 (a), R7-P7b-2), an Origin position the maker's call images, and never a Closure part's signature, which adds
    // nothing: a nested Closure's enclosing atoms are already its Origin arguments, its own atoms do not enclose the subject, and a
    // function's instance becomes a context only where it closes a Type naming that function's nested definition, which only the
    // function's own frame names (no written Type names a Closure, SPEC 3.2.1; a named function's result is written, 7.1). The walk
    // follows only the parts BoundType.Height counts (R7-D3, PLAN G348).
    private void FixedAtoms(BoundType type, Koto subject, BoundOrigin[]? scratch, ref int count)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.FixedAtoms(type, subject, scratch, ref count, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private void FixedAtoms(BoundType type, Koto subject, BoundOrigin[]? scratch, ref int count, uint query)
    {
        if (!type.MayNameOrigin)
        {
            return;
        }

        this.termWalks++;
        count = Add(type.Origin, subject, scratch, count);
        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            count = Add(type.OriginArguments[i], subject, scratch, count);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            var part = type.Components[i];
            if (part.MayNameOrigin && this.FirstVisit(part, query))
            {
                this.FixedAtoms(part, subject, scratch, ref count, query);
            }
        }

        if (this.types.HeldInstance(type) is { } held && this.FirstVisit(held, query))
        {
            this.FixedAtoms(held, subject, scratch, ref count, query);
        }

        static int Add(BoundOrigin? origin, Koto subject, BoundOrigin[]? scratch, int count)
        {
            if (origin is null)
            {
                return count;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                count = Add(origin.Operands[i], subject, scratch, count);
            }

            if (!Binds(origin, subject))
            {
                return count;
            }

            for (var i = 0; scratch is not null && i < count; i++)
            {
                if (ReferenceEquals(scratch[i], origin))
                {
                    return count;
                }
            }

            if (scratch is not null)
            {
                scratch[count] = origin;
            }

            return count + 1;
        }

        // The binder: an anonymous function enclosing the subject, other than the subject.
        static bool Binds(BoundOrigin origin, Koto subject)
            => AnonymousBinder(origin) is { IsAnonymous: true } binder && !ReferenceEquals(binder, subject) && IsWithin(subject, binder);

        // The function an Origin belongs to: a signature atom's Declaration, or the body of a local region, which a Closure leaving that body
        // reads through its Origin arguments like any other atom of it (DECISIONS: G570).
        static FunctionKoto? AnonymousBinder(BoundOrigin origin)
            => (origin.Kind is OriginKind.Projection or OriginKind.Input or OriginKind.Parameter ? origin.Declaration
                : IsLocalRegion(origin) ? origin.Body.Definition?.Declaration : null) as FunctionKoto;
    }

    // SPEC 6.1.3, 8.1.3: the closures of the instance a substitution makes closed in it (Close). One call is one query of the closing table,
    // its inputs fixed, so a part shared within the Type is closed once (DECISIONS BU-19); a closure signature's own instantiation begins
    // its own query.
    private BoundType? CloseNestedTypes(BoundType type, Subst instance) => this.Close(type, instance, instance.Declaring);

    // DECISIONS BU-60: the closures a kept part of an owner's instance holds, closed by substitution alone (KeptType runs inside storage
    // walks, so this never queries storage).
    private BoundType? CloseHeldNested(BoundType type, BoundType owner) => this.Close(type, null, owner);

    // SPEC 6.1.3, 6.3.3, 3.2.1: each nested definition's Type without a context, a Closure Type or the Item of a function declared in a
    // body (one declaration or expression and instantiation; PLAN G846, G856), gets the instance of the declaration whose instance it
    // holds (TyCtxt.EnclosingDeclaration), when the inputs carry it: a function's is the holder's instance the instance holds (TyCtxt.
    // HolderInstance: the instance itself when that is its binder, its conforming Self included, DECISIONS R5-M36; else the suffix of the
    // instance's chain columns, R7-M153), its result's formation there the failure check (TyCtxt.Apply: substitution alone, never a storage
    // verdict, so closing reads no storage; R7-T1); a Type's is what the one producer (TyCtxt.HeldContext; BU-60) makes
    // of its identity's image in the environment Type, an instance of it or of a declaration it encloses (EnvironmentInstance), the instance
    // closed first in the same query; a group has none (its statics are R5-M82's gap). A held context is closed again: its instance closed
    // in this query and given back through the producer (DECISIONS BU-60), so a held instance inside a held context is closed per instance.
    // A Type without a nested definition's (ContainsNested), and one whose context a function's instance made (closed with its parts by
    // that instance), are kept. A member's or a top-level function's Item holds no instance (its bound arguments are its instantiation).
    private BoundType? Close(BoundType type, Subst? instance, BoundType? environment)
    {
        var query = this.closedParts.Begin(this.storageVersion);
        try
        {
            return this.ClosePart(type, instance, environment, query);
        }
        finally
        {
            this.closedParts.End(query);
        }
    }

    private BoundType? ClosePart(BoundType type, Subst? instance, BoundType? environment, uint query)
    {
        if (!type.ContainsNested || (type.InstanceContext is not null && TyCtxt.HeldType(type) is null))
        {
            return type;
        }

        if (!this.closedParts.TryGet(type, query, out var closed))
        {
            closed = this.ClosePartCore(type, instance, environment, query);
            this.closedParts.Set(type, query, closed);
        }

        return closed;
    }

    private BoundType? ClosePartCore(BoundType type, Subst? instance, BoundType? environment, uint query)
    {
        var scratch = this.RentTypes(type.Components.Count);
        try
        {
            var changed = false;
            for (var i = 0; i < type.Components.Count; i++)
            {
                if (this.ClosePart(type.Components[i], instance, environment, query) is not { } part)
                {
                    return null;
                }

                scratch[i] = part;
                changed |= !ReferenceEquals(part, type.Components[i]);
            }

            var context = type.InstanceContext;
            var closure = BoundClosure.Of(type);
            if ((closure is not null || type.Kind == BoundTypeKind.FunctionItem) && type.Symbol is { } symbol)
            {
                switch (this.types.EnclosingDeclaration(symbol))
                {
                    case { Declaration: FunctionKoto } function when instance is not null && this.types.Instantiates(symbol) && this.types.HolderInstance(instance, function) is { } held:
                        if (closure is not null && this.types.Apply((closure.Signature ?? throw new InvalidOperationException("A Closure value's definition has no Signature (InternalInvariant; BoundClosure.Of).")).Components[1], held).Type is null)
                        {
                            return null;
                        }

                        context = held;
                        break;
                    case { Kind: BindingSymbolKind.Type } declaration
                        when (TyCtxt.HeldType(type) ?? this.EnvironmentInstance(declaration, environment)) is { } held:
                        if (this.ClosePart(held, instance, environment, query) is not { } closed)
                        {
                            return null;
                        }

                        context = this.types.HeldContext(symbol, closed);
                        break;
                }
            }

            return changed || !ReferenceEquals(context, type.InstanceContext) ? this.WithContext(type, scratch.AsSpan(0, type.Components.Count), context) : type;
        }
        finally
        {
            this.typeScratch.Return(scratch, clearArray: true);
        }
    }

    // DECISIONS BU-60: the instance of a Type `declaration` an environment Type is or encloses, by substitution alone: the declaration's
    // identity substituted by the environment's arguments (StoredType), which the producer (TyCtxt.HeldContext) makes a context or none.
    private BoundType? EnvironmentInstance(BindingSymbol declaration, BoundType? environment)
        => environment is { Symbol: not null } ? this.StoredType(this.SelfType(declaration), environment) : null;

    // The Type with these components and this closure context, every other part kept.
    private BoundType WithContext(BoundType type, ReadOnlySpan<BoundType> components, Subst? context)
        => this.types.Intern(type.Kind, type.Symbol, type.Semantics, components, type.Length, type.Origin ?? type.RawOrigin, (BoundOrigin[])type.OriginArguments, type.LengthExpression, context, type.LengthArguments, type.Binder);

    // What an Origin of a Closure's definition is in the environment of the Closure at `closure`, at a place of row `row` (LocalOpening.Stated):
    // an argument's atom is what the argument was opened to, where that is of the place's row or invariant; another one its signature names is itself.
    private readonly struct StatedImage(Binding binding, PartSite closure, OriginVariance row) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom)
        {
            var definition = BoundClosure.Of(closure.Whole)!;
            var atoms = binding.PartsOf(definition.EnvironmentType!).Origins;
            for (var i = 0; i < atoms.Count; i++)
            {
                if (ReferenceEquals(atoms[i], atom))
                {
                    var argument = ComposeVariance(closure.Row, binding.OriginArgumentVariance(closure.Whole!, i));
                    return argument == row || argument == OriginVariance.Invariant ? closure.Arguments[i] : null;
                }
            }

            return binding.MentionsOrigin(definition.Signature!, atom) ? atom : null;
        }
    }
}
