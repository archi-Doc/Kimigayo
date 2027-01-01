// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Mir;
using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Backend;

// Requirement edges (K package 4.5 rows 2, 3, 5, 6, 12 and 13 and their witness results; F package 4.5 and 4.6; S2-S4 X14, X16, X28;
// DECISIONS R5-M61, R5-M67, R5-M70) and the targets of the shim items.
internal sealed partial class InstanceCollector
{
    /// <summary>Gets a Type of the signature a property-witness item's key fixes (<see cref="StorageSignature(BoundType, BindingSymbol?,
    /// PropertyWitnessKind, int, out int)"/>), over its representative Self: the one its shim's function takes (C3c).</summary>
    /// <param name="item">The PropertyWitness item.</param>
    /// <param name="slot">The parameter slot, or -1 for the result.</param>
    /// <param name="count">The number of parameter slots.</param>
    /// <returns>The erased Type; null where the representative Self stores no such Field.</returns>
    internal BoundType? StorageSignature(int item, int slot, out int count)
    {
        var entry = this.Set.Items[item];
        return this.StorageSignature(entry.RepresentativeType!, entry.Key.Symbol, (PropertyWitnessKind)entry.Key.Variant, slot, out count);
    }

    /// <summary>Gets the node a comparison item compares (SPEC 13.4, 13.4.1; DECISIONS R5-M166), the one its targets and its shim's function
    /// follow: TyCtxt.Comparison of its function's Contract (TyCtxt.Contract) on its key's Type, at the template where the instance makes that
    /// another, under source operators for an operator mode, else the Contract's mapping; its parts' Types in the instance are the
    /// representative Self's components.</summary>
    /// <param name="item">The Builtin item of an Equatable or Comparable shim.</param>
    /// <returns>The node.</returns>
    internal ComparisonNode Comparison(int item)
    {
        var key = this.Set.Items[item].Key;
        return this.types.Comparison(TyCtxt.Contract(key.Symbol!), key.Type!, operators: key.Variant != (byte)ComparisonMode.Mapping);
    }

    // K 4.5 rows 2, 3, 5, 6, 12 and 13: what a requirement's non-Body witness runs in the item's instance (Called's row for a Builtin,
    // Storage, Refused, Joined or None target), TyCtxt.Witness of it with the Contract reference its call recorded and the call's closed
    // substitution (X16): a requirement call's composed one, a compiler function's call on a Self or a requirement Item's call. A Builtin's
    // shim item, keyed by its compiler function and the settled Self; a Storage witness's property-witness item, keyed by its Field, the
    // settled Self and its operation (X14, X28), whose key's signature agrees with the requirement's in the instance; a shim item represented
    // by the call's substitution, a Builtin's and a Storage witness's, whose bound reference instantiates the requirement's signature (one
    // Abi for every call of a key: its Self erases to one Type, references are pointers, SPEC 13.3.3 fixes a built-in numeric Type's
    // counterpart and Output; DECISIONS R5-M126). OCC-X's refusal, a key with several witnesses and an arithmetic shim whose operation the capability table refuses
    // (ArithmeticGap; IMPL 21.3.3) are capability gaps at the call, each requesting site's, and refuse the edge; None, no answer for the
    // closed Self of an accepted program, and a Storage witness whose signature disagrees are broken contracts; a kind without a row is a
    // fault. The target's resolution formed: its caller read its cause where it called Witness (Formed, R7-T1 c4).
    private int Requirement(MirProgram program, int item, SourceRef subject, BindingSymbol requirement, in RequirementTarget target)
    {
        DiagnosticCode? refused = target.Kind switch
        {
            RequirementTargetKind.Builtin when ArithmeticGap(target) is { } gap => Capability.Code(gap),
            RequirementTargetKind.Builtin => null,
            RequirementTargetKind.Storage when this.Agrees(requirement, target) => null,
            RequirementTargetKind.Storage or RequirementTargetKind.None => DiagnosticCode.InternalInvariant_Kd,
            RequirementTargetKind.Refused => Capability.Code(CapabilityGap.ExclusiveInheritedWitness),
            RequirementTargetKind.Joined => Capability.Code(CapabilityGap.JoinedWitness),
            _ => throw new InvalidOperationException($"The witness kind {target.Kind} has no edge row."), // Body is Called's.
        };

        if (refused is { } code)
        {
            this.Report(code, subject);
            return -1;
        }

        var key = target.Kind == RequirementTargetKind.Builtin ? new MonoKey(MonoKind.Builtin, default, null, target.Target, 0, null)
            : new MonoKey(MonoKind.PropertyWitness, default, null, target.Target, (byte)target.Access, null);
        return this.AdmitType(item, subject, key, target.Subst!.Self!, target.Subst);
    }

    // K 4.5 rows 3, 5, 6 and 13 (DECISIONS R5-M146, R8-M19): the target of every edge a requirement runs on, a requirement call or Item
    // where it is formed, called or erased and a compiler function's call of one (Runs), which code generation runs as a body, shim or
    // import item (FunctionCodegen.Calls' Witness). A Body witness without a MIR body is an import's item (Imported, SPEC 22.6),
    // receiverless or not, whose own rule also covers a witness Binding rejected and a broken contract; a compiler function is no
    // requirement's witness (the library's bodyless functions implement no Contract), so its row, which its direct call runs, is never
    // taken here. Any other kind takes Requirement's row.
    private int Called(MirProgram program, int item, SourceRef subject, BindingSymbol requirement, in RequirementTarget target)
    {
        if (target.Kind != RequirementTargetKind.Body)
        {
            return this.Requirement(program, item, subject, requirement, target);
        }

        return this.Selected(program, target.Target!, target.Subst, out var implementation) is { } body
            ? this.Admit(item, subject, body, target.Subst) : this.Imported(item, subject, implementation);
    }

    // K 4.5 row 6, F 4.5: a compiler function's call of a requirement on a Type of the item's instance, through the requirement's own
    // Contract under the Self-bearing factory (TyCtxt.Synthesized), a Type whose formation its caller read (an intrinsic's argument In or
    // Edge's composition); the resolution's cause is read here, keyed by the site (Formed), then Called's row, as a program's call of it.
    private int Runs(MirProgram program, int item, SourceRef subject, BindingSymbol requirement, BoundType self)
    {
        var contract = TyCtxt.Contract(requirement);
        var target = this.types.Witness(requirement, contract, this.types.Synthesized(requirement, self, contract.Type!), null);
        return this.Formed(target.Cause, item, subject, subject) ? this.Called(program, item, subject, requirement, target) : -1;
    }

    // F 4.5, X14: the signature a property-witness key fixes, the one statement of it, which K6's agreement (Agrees) and the shim's function
    // (ModuleCodegen.Shim) read: Binding admits a standard witness only with a ref/Self getter or a uniq/Self setter, a result F or ref/F and
    // a setter's input F (Binding.PropertyMatching.cs:102-117), F the Field's Type in Self (AdtDef.FindField), and SPEC 11.3.1 puts the
    // receiver first: slot 0 the receiver, a Set's slot 1 its input, the result (-1) F (Copy), ref/F (Borrow) or Unit (Set); each erased.
    // Null where Self stores no such Field.
    private BoundType? StorageSignature(BoundType self, BindingSymbol? field, PropertyWitnessKind access, int slot, out int count)
    {
        var set = access == PropertyWitnessKind.StorageSet;
        count = set ? 2 : 1;
        if (!AdtDef.FindField(this.types, self, field, out var stored, out _))
        {
            return null;
        }

        var type = slot switch
        {
            0 => this.types.Reference(set ? SemanticsKind.Uniq : SemanticsKind.Ref, self),
            1 when set => stored!,
            -1 => access switch
            {
                PropertyWitnessKind.StorageCopy => stored!,
                PropertyWitnessKind.StorageBorrow => this.types.Reference(SemanticsKind.Ref, stored!),
                PropertyWitnessKind.StorageSet => BoundType.Unit,
                _ => throw new InvalidOperationException($"A Storage witness has the operation {access}."),
            },
            _ => throw new InvalidOperationException($"A {access} witness has no slot {slot}."),
        };
        return this.types.Settled(type);
    }

    // F 4.5: C3c writes a property-witness shim from its key alone (StorageSignature), so the requirement's signature in the call's instance
    // (TyCtxt.Signature) must be the key's, Type for Type but for Origins: a requirement and its witness may differ in them (SPEC 8.6.3, 11.9).
    private bool Agrees(BindingSymbol requirement, in RequirementTarget target)
    {
        var subst = target.Subst!;
        var field = target.Target;
        var access = target.Access;
        var agrees = Same(this.types.Signature(requirement, subst, -1, out var count), this.StorageSignature(subst.Self!, field, access, -1, out var slots)) &&
            count == slots;
        for (var slot = 0; agrees && slot < count; slot++)
        {
            agrees = Same(this.types.Signature(requirement, subst, slot, out _), this.StorageSignature(subst.Self!, field, access, slot, out _));
        }

        return agrees;

        bool Same(BoundType? declared, BoundType? key) => declared is not null && key is not null && ReferenceEquals(this.types.Erase(this.types.Settled(declared)), this.types.Erase(key));
    }

    // K 4.3: a shim's targets, at its default site, by its function's Contract (TyCtxt.ShimContract; Binding.PrepareBuiltinTargets): a
    // comparison item's (Equatable, Comparable) are its direct parts' (Parts); an arithmetic shim's scalar Self
    // calls no witness (TyCtxt.HasBuiltinArithmetic); a setter's property witness drops the Field's
    // old value (its glue), the Field Agrees found in the representative Self at admission, so a Self without it is a broken contract.
    private void Shim(MirProgram program, int item, SourceRef site, in MonoKey key, BoundType self)
    {
        if (key.Kind == MonoKind.PropertyWitness)
        {
            if (key.Variant != (byte)PropertyWitnessKind.StorageSet)
            {
                return;
            }

            if (!AdtDef.FindField(this.types, self, key.Symbol, out var field, out _))
            {
                this.Report(DiagnosticCode.InternalInvariant_Kd, site);
                return;
            }

            this.Target(item, this.Glue(item, site, field!));
            return;
        }

        switch (TyCtxt.ShimContract(key.Symbol!))
        {
            case KimiDeclarationId.Equatable or KimiDeclarationId.Comparable:
                this.Parts(program, item, site, key, self);
                return;
            case var contract when KimiLibraryCatalog.IsArithmeticContract(contract):
                return;
            default:
                throw new InvalidOperationException($"The shim {key.Symbol!.Name} has no target row.");
        }
    }

    // SPEC 13.4 (DECISIONS R5-M166): a tuple operator's call runs the comparison item of its Self under its mode (the callee's Arg), the
    // Builtin target its requirement selects for a composite Self, keyed by the settled Self at the template, in the Semantics case of the item's
    // view (SPEC 8.15.2), and, where the instance makes that another, the calling item's instance (SPEC 13.4's generic rule: the template
    // decides which leaves run a Contract mapping), represented by the target's substitution (one Abi per key, R5-M126); the call is a use
    // of each Tuple it compares past its operands' storage (Uses); any other target is a broken contract.
    private int Compared(MirBody body, int item, SourceRef subject, in MirCallee callee, in RequirementTarget target)
    {
        _ = this.cases.Select(body, this.Set.Items[item].View);
        var template = this.types.Settled(this.cases.Compared(callee.Subst!.Self!));
        this.cases.Deselect();
        if (target.Kind == RequirementTargetKind.Builtin)
        {
            this.uses.Clear();
            this.Uses(item, subject, this.types.Comparison(TyCtxt.Contract(callee.Symbol!), template, operators: true), target.Subst!.Self!, past: true);
        }

        return this.Comparing(item, subject, target, template, new(default, this.Set.Items[item].Key.Body.Erased), (byte)callee.Arg);
    }

    // DECISIONS R5-M166: the comparison item of a composite node's Type under a mode, requested at a site with the Builtin target its
    // requirement selects on the instance Self: keyed by the target's compiler function, the mode and the node's settled Type, which is at
    // the template, with the requesting instance, where that makes it another Type: by a Type, a length or a Closure's context (PLAN G4305);
    // represented by the target's substitution and its Self. Any other target is a broken contract. The target's resolution formed (its
    // caller read the cause, Formed). -1 when refused.
    private int Comparing(int item, SourceRef subject, in RequirementTarget target, BoundType node, Instantiation instance, byte mode)
    {
        if (target.Kind != RequirementTargetKind.Builtin)
        {
            this.Report(DiagnosticCode.InternalInvariant_Kd, subject);
            return -1;
        }

        var (template, self) = (this.types.Settled(node), this.types.Settled(target.Subst!.Self!));
        var key = new MonoKey(MonoKind.Builtin, ReferenceEquals(template, self) ? default : instance, template, target.Target, mode, null);
        return this.AdmitType(item, subject, key, self, target.Subst);
    }

    // SPEC 8.15.3, 23.1.2 (DECISIONS R5-M149, R5-M166): a comparison call is a use, at its site, of each compared Tuple's offsets past its
    // operands' storage: its Self, and below a node laid out without its component (Layout.Indirect: a reference layer) the next node with
    // a layout need (LayoutNeeds: a Tuple's parts), after which its Type is the storage again; its node and the instance Type in parallel
    // (a part's Type is the instance's component), each distinct node once per position (uses); the calling item's use (LaysOut).
    private void Uses(int item, SourceRef subject, ComparisonNode node, BoundType type, bool past)
    {
        var position = past ? (byte)2 : (byte)1;
        if (node.Kind != ComparisonKind.Composite)
        {
            return;
        }

        ref var seen = ref CollectionsMarshal.GetValueRefOrAddDefault(this.uses, node, out _);
        if ((seen & position) != 0)
        {
            return;
        }

        seen |= position;
        var needed = past && LayoutNeeds.Of(node) != LayoutNeed.None;
        if (needed)
        {
            _ = this.LaysOut(item, subject, type);
        }

        for (var i = 0; i < node.Parts.Length; i++)
        {
            this.Uses(item, subject, node.Parts[i], type.Components[i], Layout.Indirect(node.Type) || (past && !needed));
        }
    }

    // SPEC 13.4, 13.4.1 (DECISIONS R5-M166): a comparison item's targets, one per direct part of its node (Comparison) that is not a
    // Builtin leaf, in order, each at the part's instance Type (the representative's component): a Composite part's own item (the same
    // function and mode, Comparing), a Witness or Requirement leaf's witness on the instance part (Runs: a body or a Mapping item), as the
    // node's own may be open in a length or a Closure's context; a None leaf is a broken contract. A
    // Composite part's witness resolution that formed a Type past the height is the item's site's TypeHeightLimit_Kd (Formed).
    private void Parts(MirProgram program, int item, SourceRef site, in MonoKey key, BoundType self)
    {
        var node = this.Comparison(item);
        var contract = TyCtxt.Contract(key.Symbol!);
        var requirement = contract.Contract!.OwnRequirement()!;
        for (var i = 0; i < node.Parts.Length; i++)
        {
            var (part, type) = (node.Parts[i], self.Components[i]);
            if (part.Kind == ComparisonKind.Composite)
            {
                var target = this.types.Witness(requirement, contract, this.types.Synthesized(requirement, type, contract.Type!), null);
                this.Target(item, this.Formed(target.Cause, item, site, site) ? this.Comparing(item, site, target, part.Type, key.Body, key.Variant) : -1);
            }
            else if (part.Kind is ComparisonKind.Witness or ComparisonKind.Requirement)
            {
                this.Target(item, this.Runs(program, item, site, requirement, type));
            }
            else if (part.Kind != ComparisonKind.Builtin)
            {
                this.Report(DiagnosticCode.InternalInvariant_Kd, site);
            }
        }
    }
}
