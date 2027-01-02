// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Testing;

/// <summary>What a whole run may use, over all its cases; each value's default is Kimi's own (IMPL 20.6.2).</summary>
internal sealed record TestLimits
{
    /// <summary>Gets how many cases run at a time.</summary>
    internal int Jobs { get; init; } = Math.Max(1, Math.Min(Environment.ProcessorCount, 4));

    /// <summary>Gets how many failures are kept.</summary>
    internal int DiagnosticCount { get; init; } = 100000;

    /// <summary>Gets how many bytes of failures are kept.</summary>
    internal int DiagnosticBytes { get; init; } = 67108864;

    /// <summary>Gets how many bytes of the cases' logs are kept.</summary>
    internal int LogBytes { get; init; } = 268435456;
}

internal sealed class TestBudget(TestLimits limits)
{
    private int diagnostics = limits.DiagnosticCount;
    private int bytes = limits.DiagnosticBytes;
    private int logs = limits.LogBytes;

    internal bool Detail(int length)
    {
        lock (this)
        {
            if (this.diagnostics == 0 || length > this.bytes)
            {
                return false;
            }

            this.diagnostics--;
            this.bytes -= length;
            return true;
        }
    }

    internal int Bytes(int wanted, bool log)
    {
        lock (this)
        {
            ref var budget = ref log ? ref this.logs : ref this.bytes;
            var take = Math.Min(wanted, budget);
            budget -= take;
            return take;
        }
    }
}
