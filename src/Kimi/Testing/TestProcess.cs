// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using System.Text;

namespace Kimi.Testing;

/// <summary>A test case's process (IMPL 20.6.3): a <see cref="JobProcess"/> with the case's environment, no standard input (JobProcess's
/// closed input) and the result channel, a pipe the child finds by its handle in KIMI_TEST_PIPE.</summary>
internal sealed class TestProcess : JobProcess
{
    private TestProcess(string executable, string directory, string environment, nint channel, Stream result)
        : base(executable, [], directory, environment, sharesInput: false, channel)
        => this.Result = result;

    internal Stream Result { get; }

    public override void Dispose()
    {
        base.Dispose();
        this.Result.Dispose();
    }

    /// <summary>Gets this process's environment without the names reserved for the runner (IMPL 20.6.2), from which a case's starts.</summary>
    /// <returns>The variables, in a new map.</returns>
    internal static SortedDictionary<string, string> Inherited()
    {
        var inherited = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
        {
            if (item.Key is string name && item.Value is string value && !name.StartsWith("KIMI_TEST_", StringComparison.OrdinalIgnoreCase))
            {
                inherited[name] = value;
            }
        }

        return inherited;
    }

    internal static TestProcess Start(string executable, string directory, SortedDictionary<string, string> environment)
    {
        using var channel = Pipe(out var result);
        try
        {
            var handle = channel.SafePipeHandle.DangerousGetHandle();
            environment["KIMI_TEST_PIPE"] = ((ulong)handle).ToString(CultureInfo.InvariantCulture);
            var block = new StringBuilder();
            foreach (var (name, value) in environment)
            {
                block.Append(name).Append('=').Append(value).Append('\0');
            }

            return new(executable, directory, block.Append('\0').ToString(), handle, result);
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
