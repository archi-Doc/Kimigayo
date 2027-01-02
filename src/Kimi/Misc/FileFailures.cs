// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The contract of FileFailures (PLAN G1623): what a file operation's exception is, for every layer that writes or holds a file. It is
// in Misc, which Build, the commands and Testing read (Build and Testing do not read each other; DECISIONS T-M12).
// Owns: three rows of that classification. An output failure: an operation on an output file or directory failed, which its writer
// reports as the output's (DECISIONS R5-M169). A sharing failure: another handle holds the file (32 or 33); an access denial is not one.
// A passing failure of a replacement: an access denial or a sharing failure, which a scanner or an indexer causes for a moment.
// Readers: Build (ArtifactFiles, EmissionArtifacts, NativeToolchain), restore's lock output, kimi test's runner steps and a passing
// case's log cleanup (TestCommand), and Testing: the case's temporary directory's recovery (TestWorker) and the retention lock and
// pruning (TestResultStore); the writer of a user's source (Checking/DiskWriter); the folder of a server that builds (Execution); and a log of its runs (Csp/RanCase).
// Input: an exception. Output: whether it is the row's failure.
// Invariants: each row is a pure test of the exception's type and HResult, with no side effects.
// Must not: classify an input read (CheckInputSource.IsReadFailure, SPEC 23.2.1), or decide what a failure does (retry, report,
// ignore); its readers do.

namespace Kimi;

internal static class FileFailures
{
    // A failure of an output file or directory, which its writer reports as the output's (DECISIONS R5-M169).
    internal static bool IsOutputFailure(Exception ex) => ex is IOException or UnauthorizedAccessException;

    // Another handle holds the file: ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33). An access denial is not one.
    internal static bool IsSharingFailure(Exception ex) => ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33;

    // An access denial or a sharing failure; a missing source or directory is not transient.
    internal static bool IsTransientReplaceFailure(Exception ex) => ex is UnauthorizedAccessException || IsSharingFailure(ex);
}
