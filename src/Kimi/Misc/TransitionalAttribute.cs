// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;

namespace Kimi;

// Source-only removal obligation: it names the PLAN row that removes the declaration, and review checks that the row is open and the
// reason holds. ArchitectureRulesTest fixes the marks.
[Conditional("KIMI_CODE_RULES_ATTRIBUTES")]
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum | AttributeTargets.Delegate |
    AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Event)]
internal sealed class TransitionalAttribute(string row) : Attribute
{
    public string Row { get; } = row;

    public string Reason { get; set; } = string.Empty;
}
