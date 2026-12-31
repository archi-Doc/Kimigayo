// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Build;
using Kimi.Diagnostics;

namespace Kimi.Command;

// The command layer's one entry for every command but test and csp (PLAN G984). Each failure is classified where it is decided: the
// command's own Input error (CommandInputException, SPEC 23.2.3: each of its messages, one record per independent failure) and a
// toolchain call's failure (Toolchain, around the call only; SPEC 23.2.2: a toolchain, output or launch failure) print their message
// and fail the command (IMPL 20.3: exit 1); Project's results
// render their own faults. An exception no result owns ends the command's own result as Faulted: one CheckFaulted_Kd (Exception), no
// location (SPEC 23.2.3: an internal selection failure is Faulted with an Internal error; DIAGNOSTICS rule 9), exit 1. check --Format json
// alone publishes its selection's failures itself, both kinds, in its document (CheckJsonOutput.Create; SPEC 23.3). Cancellation,
// an OperationCanceledException once the command's token is cancelled (DiagnosticFaults.IsCancellation; IMPL 20.3), returns 130; any
// other is an exception no result owns. No exception type decides a fault here. The command's arguments are read by KimiOptions.Read: each invalid option, a
// removed one by its removal (Tatara B6b4; IMPL 20.3.2), and each input the command's synopsis does not take (IMPL 20.3) is the
// command's input error, as is a failure of the command's usage check (usage: its word-only rule, IMPL 20.3, 20.3.2), run beside
// them (SPEC 23.1.2); each is printed before the action runs, its text on standard error, so check --Format json writes no document
// (SPEC 23.3), and exit 1; the action receives the options and the inputs. The reader step runs inside the action's try, so a defect
// in it, a usage check's included, is the command's fault. Each record this entry writes (the reader step's, "Command cancelled.",
// the Input error's messages and the fault's) goes through Report: a failed write is the command's fault (PLAN G1744; DIAGNOSTICS §6).
internal static class CommandExecution
{
    // The reader step, every caller's, the language server's included (R9-M25): the reader's errors (invalid options and inputs the
    // synopsis does not take) and, beside them, the usage check's message, each written before a command opens its inputs,
    // including the language server's protocol streams. usage is the command's word-only rule (DECISIONS R9-M12): it reads the
    // reader's values, every occurrence (R9-M13), and the inputs, nothing else, and gives its one message or null.
    internal static bool TryReadOptions(Kimigayo kimigayo, string command, string[] arguments, Func<ILookup<string, string>, IReadOnlyList<string>, string?> usage, out ILookup<string, string> values, out List<string> inputs)
    {
        values = KimiOptions.Read(command, arguments, out inputs, out var errors);
        if (usage(values, inputs) is { } failure)
        {
            errors.Add(failure);
        }

        Report(kimigayo, () =>
        {
            foreach (var error in errors)
            {
                kimigayo.WriteLine(DiagnosticSeverity.Error, error);
            }
        });

        return errors.Count == 0;
    }

    internal static async Task<int> Execute(Kimigayo kimigayo, string command, string[] arguments, CancellationToken cancellationToken, Func<ILookup<string, string>, IReadOnlyList<string>, string?> usage, Func<KimiOptions, string[], Task<int>> action)
    {
        try
        {
            return TryReadOptions(kimigayo, command, arguments, usage, out var values, out var inputs) ? await action(KimiOptions.From(values), inputs.ToArray()).ConfigureAwait(false) : 1;
        }
        catch (Exception ex) when (DiagnosticFaults.IsCancellation(ex, cancellationToken))
        {
            Report(kimigayo, () => kimigayo.WriteLine(DiagnosticSeverity.Error, "Command cancelled."));
            return 130;
        }
        catch (CommandInputException ex)
        {
            Report(kimigayo, () =>
            {
                foreach (var message in ex.Messages)
                {
                    kimigayo.WriteLine(DiagnosticSeverity.Error, message);
                }
            });

            return 1;
        }
        catch (Exception ex)
        {
            Report(kimigayo, () => Record(kimigayo, ex));
            return 1;
        }
    }

    // A command's own toolchain call (build --Manifest, run <exe>, toolchain verify): the toolchain's classification applies around the
    // call only, and its failure fails the command with the toolchain's message.
    internal static async Task<int> Toolchain(Kimigayo kimigayo, Func<Task<int>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (NativeToolchain.IsToolchainFailure(ex))
        {
            kimigayo.WriteLine(DiagnosticSeverity.Error, ex.Message);
            return 1;
        }
    }

    // A record of the command's own result (DIAGNOSTICS §6; DECISIONS R9-M12; PLAN G1744): a failed write is the command's fault,
    // which ends that report at its line and adds one CheckFaulted_Kd, unguarded: its failure reaches the nearest enclosing catch
    // (from the reader step in Execute's try, the fault arm, which records it once more), and a console that keeps failing ends the
    // process (R9-M25). The caller's exit (1, or 130) stands.
    private static void Report(Kimigayo kimigayo, Action form)
    {
        try
        {
            form();
        }
        catch (Exception ex)
        {
            Record(kimigayo, ex);
        }
    }

    // The command's fault: one CheckFaulted_Kd (Exception), no location (SPEC 23.2.3; DIAGNOSTICS rule 9).
    private static void Record(Kimigayo kimigayo, Exception ex) => kimigayo.Render(DiagnosticFaults.Create(DiagnosticFault.Exception, ex, null), string.Empty);
}
