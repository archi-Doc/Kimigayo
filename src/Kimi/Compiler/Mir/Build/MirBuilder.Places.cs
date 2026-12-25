// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Places (SPEC 3.4, 3.5): the Place a node designates, formed from its PlaceShape's Kind, its Res and its direct children, then followed
// through the Layers its consumer follows.
internal sealed partial class MirBuilder
{
    // The one operand of a group, a borrow, a conversion or a Deref.
    private static Koto Child(Koto node) => node switch { LabeledKoto label => label.Target, BinaryKoto binary => binary.Left, _ => ((UnaryKoto)node).Operand };

    // The node a node stands for through its groups (SPEC 3.4: a parenthesized Place is its operand's).
    private static Koto Designated(Koto node) => HirTables.Op(node) == HirOp.Group ? Designated(Child(node)) : node;

    // The written exclusive borrow a node's value is, also in parentheses; null for another node.
    private static Koto? Lending(Koto node)
        => Designated(node) is var lent && HirTables.Op(lent) == HirOp.Borrow && MirTypes.IsExclusive(TypeOf(lent)) ? lent : null;

    // The Place a node designates: one an expansion located already (Located), a parenthesized Place its operand's; a value its consumer needs
    // as a Place is held in a temp. A reserved input's path (input) is its preparation path down to a value or a call result (SPEC
    // 15.6.7): a written exclusive borrow it continues through is not formed, the path going on from the Place it lends, so the input has
    // one reservation, at its lending point, as the path without it has (DECISIONS R4-M54).
    private MirPlace PlaceAt(Koto node, bool input)
    {
        if (this.Located(node) is { } located)
        {
            return located;
        }

        var shape = HirTables.PlaceOf(node);
        if (input && shape is { Kind: HirPlaceKind.Value, Layers: > 0 } && Lending(node) is { } borrow)
        {
            return this.FollowLayers(this.Lent(this.Place(Child(borrow), input), TypeOf(borrow), out _), shape.Layers - 1);
        }

        var place = shape.Kind switch
        {
            _ when HirTables.Op(node) == HirOp.Group && shape.Kind != HirPlaceKind.Value => this.Place(Child(node), input),
            HirPlaceKind.Field when node is MemberAccessKoto member => this.Member(member, input),
            HirPlaceKind.Local or HirPlaceKind.Static or HirPlaceKind.Field => this.Named(node),
            HirPlaceKind.Deref or HirPlaceKind.PairLayer => this.Layer(this.Place(Child(node), input), shape.Kind),
            HirPlaceKind.Index => this.Element((IndexKoto)node, input),
            HirPlaceKind.ConstIndex => this.ConstElement((IndexKoto)node, input),
            HirPlaceKind.CallResult => this.Referent(node),
            HirPlaceKind.Value => this.Value(node, input: input),
            _ => this.Invariant(node), // Unset is no evaluated node's (HirPlace's contract); Downcast only a Pattern position's.
        };

        return this.FollowLayers(place, shape.Layers);
    }

    // The Place an expansion located a node at, which its later calls read instead of locating it again (SPEC 13.7.2).
    private MirPlace? Located(Koto node)
    {
        for (var i = this.located.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(this.located[i].Node, node))
            {
                return this.located[i].Place;
            }
        }

        return null;
    }

    // One layer of a Place: a Deref (of a reference, an object handle or, explicitly, a raw pointer), or the PairLayer of the binder its
    // pair layer names (TyCtxt.Layer).
    private MirPlace Layer(MirPlace place, HirPlaceKind kind)
        => kind == HirPlaceKind.PairLayer ? this.body.Project(compilation.Types, place, MirProjectionKind.PairLayer, MirCases.Binder(this.body, this.body.TypeOf(place)))
            : this.body.Project(compilation.Types, place, MirProjectionKind.Deref, 0);

    // SPEC 3.4.3, 13.5.5: the Place below the layers Binding counted for a consumer (a PlaceShape's Layers, a Pattern position's
    // ImplicitFollows, an adaptation's one).
    private MirPlace FollowLayers(MirPlace place, int count)
    {
        for (; count > 0 && TyCtxt.Layer(this.body.TypeOf(place), out _, out _) is var kind and not HirPlaceKind.Value; count--)
        {
            this.program.LayerWalkWork++;
            place = this.Layer(place, kind);
        }

        return place;
    }

    // SPEC 3.4.3, 13.5.5, 8.2: the Place of the target Type Binding names for a consumer, below the layers selection follows implicitly, or,
    // no target named (null), the value Place below every layer (TyCtxt.Layer's Value). Each step descends into a part of the Place's Type,
    // so the walk ends within the Type's height (IMPL A.4) and needs no count. A step's Type agrees with the target as it is: both are
    // formed by the body's scope (SPEC 8.2.3), the target here, only where there is a layer to compare (formed again, it stays), since Binding
    // publishes a Type as written (a capture's `ref/Z`), and the Place's where it enters a Place (MirTypes.Premised).
    private MirPlace FollowTo(MirPlace place, BoundType? target)
    {
        var type = this.body.TypeOf(place);
        while (TyCtxt.Layer(type, out _, out _) is var kind and not HirPlaceKind.Value)
        {
            this.program.LayerWalkWork++;
            target = MirTypes.Premised(compilation.Types, this.body, target);
            if (target is not null && MirTypes.Agree(compilation.Types, target, type))
            {
                break;
            }

            place = this.Layer(place, kind);
            type = this.body.TypeOf(place);
        }

        return place;
    }

    // A name by its Res: a local, parameter, prepared parameter or environment binding, a static after its first-access check, or the
    // storage of the receiver's Property (an accessor's `storage`, SPEC 11.3).
    private MirPlace Named(Koto node)
    {
        var symbol = HirTables.Symbol(node);
        switch (HirTables.ResOf(node))
        {
            case HirRes.Local or HirRes.Param or HirRes.PreparedParam or HirRes.Capture when symbol is not null && this.Bound(symbol) is { } place:
                return place;
            case HirRes.Static when symbol is not null:
                return this.Static(symbol, node);
            case HirRes.Field: // A Property, or an accessor's storage of its Property.
                var property = symbol!.Kind == BindingSymbolKind.Storage ? HirTables.Symbol(symbol.Declaration!)! : symbol;
                return this.Storage(property, this.receiver < 0 ? null : new MirPlace(this.receiver), node);
            default: // HasFacts' Name row gives a name its symbol; a local's binding is bound before its uses, a capture's in its body.
                return this.Invariant(node);
        }
    }

    // SPEC 11.2, 11.3, 11.8: a stored Property's storage, which its standard accessors and its accessors' `storage` read and write: a static
    // Property's slot, or the Property's Field of its receiver's Place.
    private MirPlace Storage(BindingSymbol property, MirPlace? receiver, Koto node)
    {
        if (HirTables.ResOf(property.Declaration!) == HirRes.Static)
        {
            return this.Static(property, node);
        }

        // An instance Property's storage is read only through a receiver: `x.p`, or `storage` in its accessor, whose body has its self.
        return receiver is { } place ? this.Field(this.FollowTo(place, null), property, node) : this.Invariant(node);
    }

    // The Place of a local or a parameter, in a default template a prepared parameter's slot its p_i references (SPEC 7.2.3), or in a
    // Closure's body of an environment binding: its capture's Field of the environment the receiver reaches (SPEC 7.7.2); null for another
    // symbol. A failed parameter's prepared slot holds no reference (it has no Type), so its Place is the slot, not a Deref of it
    // (MirValidator's Names admits a Deref only on a typed slot).
    private MirPlace? Bound(BindingSymbol symbol)
    {
        if (this.locals.TryGetValue(symbol, out var local))
        {
            var prepared = this.body.Locals[local] is { Role: MirLocalRole.PreparedInput, Type: not null };
            this.prepared |= prepared ? 1UL << Math.Min(local - 1, 63) : 0;
            return prepared ? this.body.Project(compilation.Types, new(local), MirProjectionKind.Deref, 0) : new(local);
        }

        var captures = this.receiver > 0 && this.body.Key.Kind == MirBodyKind.Closure ? ClosureDef.Of((FunctionKoto)this.declaration)?.Captures : null;
        var index = (captures?.Count ?? 0) - 1;
        while (index >= 0 && !ReferenceEquals(captures![index].Environment, symbol))
        {
            index--;
        }

        return index < 0 ? null : this.body.Project(compilation.Types, this.FollowTo(new MirPlace(this.receiver), null), MirProjectionKind.Field, index);
    }

    // SPEC 22.4.3, plan 5.6.6: a static's Place, after the check of its state that initializes it at its first access, staticEnsure of its
    // slot in the body's statics, which names its initializer's body; a static whose declaration Binding rejected has none, and its use is
    // derived from that error (DECISIONS Z16: the failure fact at the declaration, not published Body).
    private MirPlace Static(BindingSymbol symbol, Koto node)
    {
        if (HirTables.Op(symbol.Declaration!) != HirOp.Body)
        {
            return this.Opaque(node);
        }

        var place = this.StaticRoot(symbol, node);
        var start = this.arguments.Count;
        this.arguments.Add(MirOperand.Const(this.body.Const(new(MirConstKind.Integer, BoundType.ISize, ~place.Root))));
        this.Invoke(this.Temp(BoundType.Unit, node), MirCallee.Intrinsic(IntrinsicId.StaticEnsure), start, node);
        return place;
    }

    // The root of the slot a name selects (SPEC 22.4.4), in the occurrence of its container that the HIR publishes at the name, and of the
    // static's Type there, none where Binding failed it (PLAN G1073).
    private MirPlace StaticRoot(BindingSymbol symbol, Koto name)
    {
        var types = compilation.Types;
        var container = HirTables.StaticOwner(name);
        return this.body.Static(types, new(types.StaticSlot(symbol, container), types.StaticType(symbol, container), Binding.Reassignable(symbol)));
    }

    // SPEC 6.2.2, 3.2: a stored Field or a Tuple element of the receiver's Place, which the receiver's Layers follow; a Tuple element at
    // the position its own plan row keeps (Folded).
    private MirPlace Member(MemberAccessKoto member, bool input)
    {
        var receiver = this.Place(member.Left, input);
        return HirTables.PlanOf(member).Folded is { } element
            ? this.body.Project(compilation.Types, receiver, MirProjectionKind.Field, (int)element) : this.Field(receiver, HirTables.Symbol(member), member);
    }

    // The stored Field of a symbol in a struct Place, in the layer that stores it (AdtDef.FieldOwner); else an Opaque in an Opaque temp
    // whose site names only the receiver's root, a part built already, never the node's syntax (R5-M63, R5-M84): the broken contract of a
    // Place whose Type stores no such Field or has none, since the Place's Type is the Type Binding resolved the member on (SPEC 8.2.3,
    // MirBody.AddLocal and Selects; DECISIONS R7-M53), or the value derived from the error of a part its instance does not store (Stored,
    // or a base part, AdtDef.BaseNotStored: FieldOwner's Index none; SPEC 23.1.2) or of a receiver of no Type (a failed slot or a value
    // derived from one, rule W, PLAN G1073: an accessor's `storage` through its failed self, Body). The temp holds the node's known Type
    // (KnownType, rule W: the builder's one reading of a node that may have no Type): none for a Field Place over a failed slot (PLAN
    // G1184) whose receiver Place this step cannot index.
    private MirPlace Field(MirPlace receiver, BindingSymbol? field, Koto node)
    {
        var known = this.body.TypeOf(receiver);
        var owner = known is { } type ? AdtDef.FieldOwner(compilation.Types, type, field) : null;
        if (owner is { Index: { } index } found && this.Stored(receiver, found.Layer, found.Depth, index) is { } place)
        {
            return place;
        }

        var temp = this.Temp(KnownType(node), node);
        this.opaqueTemps.Add(temp.Root);
        this.SiteUses(receiver);
        if (owner is null && known is not null)
        {
            this.Invariant(node, temp, Completes(node));
        }
        else
        {
            this.Derived(node, temp, Completes(node));
        }

        return temp;
    }

    // The Place of the stored Field at an own index of the layer `depth` Base steps up from a struct Place (the receiver's
    // StorageProjection), by the one projection rule (MirBody.SelectsPart): of no Type for a Field whose own slot failed (BU-234, PLAN
    // G1184); none for a part the layer's instance does not store (past IMPL A.4's height, R7-T1, or not substituted), a value derived
    // from that error (SPEC 23.1.2).
    private MirPlace? Stored(MirPlace receiver, BoundType layer, int depth, int index)
    {
        if (!MirBody.SelectsPart(compilation.Types, layer, MirProjectionKind.Field, index, out _))
        {
            return null;
        }

        return this.body.Project(compilation.Types, this.Base(receiver, depth), MirProjectionKind.Field, index);
    }

    // SPEC 4.7.1: the referent of the reference that a subscript's selected call returns, which the selection's published expansion names;
    // a selection by case selects its call per side (Selected, MirBuilder.Cases.cs).
    private MirPlace Referent(Koto node)
    {
        var plan = ExpansionPlan.Of(compilation.Binding, node)!.Value;
        return HirTables.CaseDecider(compilation.Binding, node) is { } decider ? this.Selected(node, plan, decider) : this.Referent(node, plan.Second!);
    }

    // SPEC 4.7.1: the referent of the reference a subscript's call returns, the call into its own result temp.
    private MirPlace Referent(Koto node, CallPlan call)
    {
        var result = this.Hold(call.ReturnType, node);
        this.Call(result, call, node, first: null, prepared: null);
        return this.body.Project(compilation.Types, this.Made(result), MirProjectionKind.Deref, 0);
    }

    // A value held in a temp of its Type where its consumer needs a Place, or in the place given where that has its Type, unless an expansion
    // holds it already; a call's input as the call's (input). A node Binding gave no Type that is no Error (a join no source supplied a
    // candidate to, PLAN G103) is held at no Type, its value its failed sources' Opaques (DECISIONS R7-M140). An Error node's value is held
    // at the Type its consumer expects, also where Binding gave the node a Type, and it is never taken from where an expansion located the
    // node: each consumer receives its own derived value, whose site takes the located part (SiteUses; DECISIONS R4-M109, Z17).
    private MirPlace ValueAt(Koto node, MirPlace? into, bool input, BoundType? expected)
    {
        if (HirTables.Op(node) != HirOp.Error && this.Located(node) is { } located)
        {
            return located;
        }

        var held = this.Held(node, expected, into);
        this.Into(held, node, input);
        return held == into ? held : this.Made(held);
    }

    // The place a node's value is held in (Value; a transfer's operand whose value-less paths it delivers apart, Transfer): the place
    // given where that has the value's Type, else a new temp of it, which its holder makes; the Type Binding gave, an Error node's the
    // expected one where its consumer gives one, in an Opaque temp, which nothing lends (Unlent; DECISIONS R4-M149); none where Binding
    // gave none (PLAN G1073; DECISIONS R7-M140).
    private MirPlace Held(Koto node, BoundType? expected, MirPlace? into)
    {
        var derived = HirTables.Op(node) == HirOp.Error;
        var type = (derived ? expected : null) ?? KnownType(node);
        if (this.Given(into, type) is { } place)
        {
            return place;
        }

        var temp = this.Hold(type, node);
        if (derived)
        {
            this.opaqueTemps.Add(temp.Root);
        }

        return temp;
    }
}
