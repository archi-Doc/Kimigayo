// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly RequirementGroupRows requirementGroups;
    private readonly List<RequirementGroup> requirementPool = new();
    private int requirementCursor; // The pool's next free group in this pass (ResetContracts rewinds it).

    // SPEC 8.4.1, 8.6.4: the bound Contract reference whose requirement is the candidate under evaluation or the selected
    // callee; its Type arguments substitute the requirement's signature (Key of Indexable<isize>) in ContractType.
    private BindingSymbol? activeRequirementContract;

    // SPEC 8.6.4 (F's ruling N1-7 (1)): a requirement is reached through its subject Type: the requirement group a Constraint gave the
    // use's member lookup, or a pinned call's (CallTarget.Requirements), as the use's group carries it. A Name that selected one without
    // (an opened Contract's direct member at stage 5) names no Type to call it through, as `Empty.empty()` does not: read on the selected
    // candidate (the call binder's winner, BindReference's group of one; never a gathered group's first: N1-13 B3; a function reference to
    // a group holding one is the reference reader's limit), and the Name records the miss that use records (UnresolvedBinding_Kd).
    private static bool LacksRequirementSubject(RequirementGroup? requirements, BindingSymbol selected)
        => selected.Declaration is FunctionKoto { IsRequirement: true } && requirements is null;

    private BindingSymbol? RequirementMember(MemberAccessKoto member, BindingScope scope, BoundType type)
    {
        // SPEC 9.6, 13.3.3, 13.4.1, 22.10.2: requirements are gathered from Constraints, so only a Type parameter, a projection or a
        // Contract's Self has requirement members; a built-in conformance adds no member (a built-in Type, a Tuple, a reference layer).
        if (!type.IsProofDecided && type.Symbol?.Declaration is not ContractKoto)
        {
            return null;
        }

        var group = this.requirementGroups.Ref(member) ??= this.RentRequirementGroup(); // One group per member access per pass.
        group.Begin(type);
        var classes = this.GatherRequirements(group, member, scope, type, TypeSpelling(member.Right), null);

        // SPEC 9.6: requirements gathered from constraints must share one receiver shape; a mismatch is an error at the use.
        SemanticsKind? expected = null;
        for (var i = 0; i < group.Members.Count; i++)
        {
            if (ReceiverShape(group.Members[i]) is not { } current)
            {
                continue;
            }

            if (expected is null)
            {
                expected = current;
            }
            else if (expected != current)
            {
                this.Record(member, BindingFailure.ReceiverShapeMismatch, []);
                group.Active = false;
                return null;
            }
        }

        // SPEC 7.4, 9.6: nor may they acquire corresponding parameters of overlapping Types in different modes.
        if (this.CheckGatheredParameterShapes(member, this.GroupOf(member, null)))
        {
            group.Active = false;
            return null;
        }

        // A Property-only group gives its Property for either path, which judges it: SPEC 11.9's instance-only use is the Type path's
        // verdict (TypePathFailure), several identities the value step's limit (ReceiverMember). The gather records no use.
        if (group.Properties.Count != 0 && group.Members.Count == 0)
        {
            group.Active = false;
            return group.Properties[0];
        }

        group.Active = group.Members.Count != 0;
        group.Read = group.Active ? null : classes; // the miss's reading, which the member-miss record reads (RequirementRead)
        return group.Active ? group.Members[0] : null;
    }

    // SPEC 9.6, 8.4.3: the requirements of `name` that the premises at `use` supply for `type`, each with the bound reference that supplied
    // it, into `group`, and the premise rows' classes; with `contract`, those that it declares alone, or that one bound reference of it
    // supplies (SPEC 4.7.1: an abstract Self calls index of its Indexable premises, whatever other Contracts name, then indexUniq of the
    // same conformance).
    private IdentityClasses? GatherRequirements(RequirementGroup group, Koto use, BindingScope scope, BoundType type, string? name, BindingSymbol? contract)
    {
        if ((type.Symbol?.SelfOf ?? type.Symbol)?.Contract is { } own)
        {
            Add(Named(own));
        }

        // SPEC 8.3.2, 8.4.3, 8.9.2, 9.6: the Contracts the premises supply for the Type, each non-Alias row of Enumerate's rows (the use is
        // judged), each giving the members its own Contract declares: ContractSupply supplies every ancestor as a row at the subject, Self
        // the conforming Type, so an inherited member is read on its ancestor's row, never through a descendant's table, which keys it in
        // the declaring Contract's terms (`Addable<Self>` of `contract PA: Addable<Self>`; R7-M30). The reader (Identified) identifies the rest.
        var start = this.premiseRows.Count;
        var classes = this.PremiseRows(type, scope, this.premiseRows);
        for (var i = start; i < this.premiseRows.Count; i++)
        {
            if (this.premiseRows[i] is { Alias: false, Symbol.Contract: { } shape } && Named(shape) is { } members)
            {
                for (var j = 0; j < members.Count; j++)
                {
                    if (shape.Declares(members[j]))
                    {
                        Consider(members[j]);
                    }
                }
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);

        // SPEC 8.7.4: PrimitiveInteger implies Position, whose requirement is called through an integer Type parameter; concrete integers
        // gain no members; the arithmetic Contracts are its refinement parents, each read on its own premise row above (SPEC 8.4.3, 8.6.4).
        // SPEC 8.3.3 (G1406-56 (i)): the PrimitiveInteger judgment is asked only where its answer adds a member of the name, so a lookup
        // whose result cannot depend on it rests on no answer of it. Temporary: this clause names Position apart from
        // PrimitiveIntegerSupplies until PLAN G776 decides the member calls an entailed built-in conformance gives; it then reads that
        // list or goes.
        if (this.Library.Position.Contract is { } position && Named(position) is { } positional && this.IsGenericInteger(type, scope, use))
        {
            Add(positional);
        }

        // Expand the proved contracts of this referenced receiver only, as for an explicit associated
        // projection. Inherited signatures can depend on their refining contract's associated identities.
        for (var i = 0; i < group.Contracts.Count + group.PropertyContracts.Count; i++)
        {
            var supplied = i < group.Contracts.Count ? group.Contracts[i] : group.PropertyContracts[i - group.Contracts.Count];
            if (this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, type, contract: supplied)), scope, use) == ConstraintProof.Proven)
            {
                this.AddContractPremises(supplied.Contract!, type, scope);
            }
        }

        return classes;

        // The members of the name a Contract holds: the one reading of its member table, before any judgment adds them.
        List<BoundRequirement>? Named(BoundContract shape) => name is not null && shape.MembersByName.TryGetValue(name, out var members) ? members : null;

        void Add(List<BoundRequirement>? members)
        {
            for (var i = 0; members is not null && i < members.Count; i++)
            {
                Consider(members[i]);
            }
        }

        // SPEC 8.6.1: one requirement reached through distinct bound references (Indexable<isize>, Indexable<Name>) is one candidate per
        // reference; a refinement's ancestor is its own row.
        void Consider(BoundRequirement identity)
        {
            var requirement = identity.Symbol;
            if (contract is not null && (IsBoundContractReference(contract) ? !this.SameConformanceType(identity.Contract.Type, contract.Type, scope, use)
                : !ReferenceEquals(identity.Contract.Declaration, contract.Declaration)))
            {
                return;
            }

            if (requirement.Declaration is FunctionKoto && group.Seen.Add(identity) && !Identified(group.Members, group.Contracts, identity))
            {
                group.Members.Add(requirement);
                group.Contracts.Add(identity.Contract);
            }
            else if (requirement.Kind == BindingSymbolKind.Property)
            {
                group.PropertyRequirement = true;
                if (group.Seen.Add(identity) && !Identified(group.Properties, group.PropertyContracts, identity))
                {
                    group.Properties.Add(requirement);
                    group.PropertyContracts.Add(identity.Contract);
                }
            }
        }

        // R7-C3 (C-f3a; SPEC 8.2.3, 8.6.1): a requirement reached through two references that are one Type in the use's view is one
        // candidate, by a premise (`P<U.(HasItem).Item>` and `P<i32>` under `U.(HasItem).Item is i32`) or by a completed binding, a
        // ground with no premise (`P<SrcI.(HasItem).Item>` and `P<i32>`); SameNormalizedRequirement judges it.
        bool Identified(List<BindingSymbol> requirements, List<BindingSymbol> contracts, BoundRequirement identity)
        {
            for (var j = 0; j < requirements.Count; j++)
            {
                if (this.SameNormalizedRequirement(new(requirements[j], contracts[j]), identity, scope, use))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private BoundType? CallType(
        BoundType type,
        Koto binder,
        ReadOnlySpan<BoundType?> arguments,
        BindingScope scope,
        BoundType? self,
        Span<BoundOrigin> origins,
        Span<BoundOrigin> inputs,
        BoundType? declaringType = null,
        ReadOnlySpan<BoundLength?> lengths = default)
    {
        for (var i = 0; i < InputCount(binder) && i < inputs.Length; i++)
        {
            if (InputType(binder, i) is { } inputType && HirTables.TypeOf(inputType)?.Origin is { BorrowCondition: { } selector } &&
                ContainerSlot(CallSlotOwner(binder), selector) is var slot && slot >= 0 && slot < arguments.Length &&
                arguments[slot] is { } binding && !this.HasOuterSlot(binding))
            {
                inputs[i] = BoundOrigin.Static;
            }
        }

        // PLAN G457, G707, G2798: the call's substitution in one pass over the callee's and its declaring Type's slots and a requirement's
        // conforming Self, so a Type argument naming either's own slot or Origin (a call in its own body, a call from another member) keeps
        // the caller's, and so does Self's image (the caller's Type, never read through a slot of the callee); then normalized in the
        // caller's terms, never before (selfcall SF-18: a candidate's Types reach the caller's terms only as images of the one pass).
        var result = this.Substitute(type, SubstitutionOf(binder, declaringType, arguments, lengths, origins, inputs) with { Self = self });
        return result is null ? null : this.ContractType(result, scope);
    }

    // Rents a group from the pass-local pool: the first lookup of a member access in a pass takes the next one, each later lookup of it
    // in the pass its row's; a warm pass allocates none.
    private RequirementGroup RentRequirementGroup()
    {
        if (this.requirementCursor == this.requirementPool.Count)
        {
            this.requirementPool.Add(new());
        }

        return this.requirementPool[this.requirementCursor++];
    }

    /// <summary>The `requirementGroups` family's one accessor (DECISIONS BU-220): a working-state family, the group a member access's
    /// lookup through requirements fills in its pass (RequirementMember) and the pass's later readers take (FunctionGroups, MissingFailure,
    /// BindPropertyCall), kept in the node's module's NodeColumns at its SyntaxId (null for none): a row of an earlier pass reads none, so
    /// an edit that leaves a member access unlooked-up leaves it no group (PLAN D-942), and the library's rows are released at its freeze
    /// (NodeColumns.Freeze). A pinned requirement call's group is its pin's (CallTarget.Requirements, DECISIONS R7-M210), never a row,
    /// so every requirement reference here is a member access's. The groups are the Binding's pool's (requirementPool), which each pass
    /// rewinds. Its members keep the names its readers use.</summary>
    private readonly struct RequirementGroupRows(Binding binding)
    {
        internal ref RequirementGroup? Ref(Koto node) => ref HirTables.Of(node).Families.RequirementGroups.Ref(node.SyntaxId, binding);

        internal bool TryGetValue(Koto node, [NotNullWhen(true)] out RequirementGroup? group)
            => (group = node.SyntaxOwner is { } table ? HirTables.In(table).Families.RequirementGroups.Get(node.SyntaxId, binding) : null) is not null;
    }

    internal sealed class RequirementGroup
    {
        internal List<BindingSymbol> Members { get; } = new();

        /// <summary>Gets the Contract, a bound reference where it takes Type arguments, that supplied each member.</summary>
        internal List<BindingSymbol> Contracts { get; } = new();

        internal List<BindingSymbol> Properties { get; } = new();

        internal List<BindingSymbol> PropertyContracts { get; } = new();

        internal HashSet<BoundRequirement> Seen { get; } = new();

        internal BoundType Self { get; set; } = null!;

        internal bool Active { get; set; }

        /// <summary>Gets or sets the premise rows' reading of a miss (none of the name), which its record's writer reads (G1406-64).</summary>
        internal IdentityClasses? Read { get; set; }

        /// <summary>Gets or sets a value indicating whether a Property requirement matched the name.</summary>
        internal bool PropertyRequirement { get; set; }

        // Starts the group's pass at a use: empty and active at `self` (RequirementMember, BindSelectedRequirement).
        internal void Begin(BoundType self)
        {
            this.Members.Clear();
            this.Contracts.Clear();
            this.Seen.Clear();
            this.Self = self;
            this.Active = true;
            this.Read = null;
            this.PropertyRequirement = false;
            this.Properties.Clear();
            this.PropertyContracts.Clear();
        }
    }
}
