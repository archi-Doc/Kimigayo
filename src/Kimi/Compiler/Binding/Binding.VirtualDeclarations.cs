// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private List<FunctionKoto> virtualDeclarations; // The running pass's part (PassPart, EnterPass).

    private void ResetVirtualDeclarations()
    {
        this.virtualDeclarations.Clear();
        foreach (var entries in this.overrideEntries.Values.In(this.pass))
        {
            entries!.Clear();
        }
    }

    // SPEC 6.4: declaration eligibility precedes slot matching and body proofs; the parser judges it (Parser.JudgeVirtualAdmission).
    private void ValidateVirtualDeclarations()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is not FunctionKoto function || HirTables.Symbol(function) is null || (!function.IsVirtual && !function.IsOverride))
            {
                continue;
            }

            this.virtualDeclarations.Add(function);
            if (RestsOnSyntaxRecord(function, BindingRequirement.VirtualDeclaration, out _))
            {
                // A rejected header (Syntax.SecondModifier, Syntax.OverrideHeader) or admission (SPEC 6.4.1), the parser's record
                // (RestsOnSyntaxRecord), rests the declaration's slot eligibility and the slot matching that reads it.
                this.Record(function, BindingRequirement.VirtualDeclaration, []);
            }
        }
    }

    // Shared receivers preserve completeness by their authority (SPEC 12.7.1) and proceed through ordinary ownership checking. Exclusive
    // OCC still needs its fixed point: an objuniq receiver is the located limit at the modifier, its own record beside the declaration's
    // other failures (SPEC 23.1.1, 23.1.2).
    private void GuardPendingVirtualDeclarations()
    {
        foreach (var function in this.virtualDeclarations)
        {
            if (this.RecordedFailure(function) == BindingRequirement.Unsupported)
            {
                // Binding a body can complete its result Type without discharging the earlier subset gate. An override pending on a
                // failed original (VirtualOverrides) holds a plain Unsupported, so its own limit stays unrecorded until it rests on that
                // original without a failure of its own (PLAN's open issue; R7-E2-5 or E5).
                this.MarkUnresolved(function);
            }
            else if (ReceiverShape(HirTables.Symbol(function)!) == SemanticsKind.ObjUniq)
            {
                this.RecordPending(function, BindingRequirement.Unsupported, [LocatedFact(function, function.DispatchModifierSpan)]);
            }
        }
    }
}
