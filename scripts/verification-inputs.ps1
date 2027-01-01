# Source identities for Verify. Git supplies normalized blob identities; SHA-256 identifies the actual read bytes.
function Invoke-KimiVerificationGit([string] $Root, [string[]] $Arguments, [string] $InputText = '') {
    $start = [Diagnostics.ProcessStartInfo]::new('git')
    $start.WorkingDirectory = $Root
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    try {
        $null = $process.Start()
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Write($InputText)
        $process.StandardInput.Close()
        $process.WaitForExit()
        $result = $stdout.GetAwaiter().GetResult()
        $errorText = $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) { throw "Git verification input query failed: $errorText" }
        return $result
    }
    finally { $process.Dispose() }
}

# Input policies by the name a manifest records; each pattern matches the paths it excludes. A manifest is checked under the
# policy it records, so evidence recorded under an earlier policy stays valid.
$KimiVerificationPolicies = @{
    # Documents are not inputs, except those that the compiler holds (SPEC's chapters and GUIDE) or tests read (the owner's plan
    # 2026-12-07, D7; DECISIONS Q14).
    'nonignored-and-tracked-except-docs-builds-and-tests-do-not-read' = '^(?:AGENTS\.md\z|docs/(?!spec/|GUIDE\.md\z|examples/|dev/DIAGNOSTICS\.md\z))'
    # The two before it, for manifests recorded under them: without GUIDE; proposals, the archive and PLAN alone, before that plan's
    # stage 1. Remove each once every unit branch not merged into dev contains the commit that added the next one (git merge-base
    # --is-ancestor) or has been abandoned.
    'nonignored-and-tracked-except-docs-tests-do-not-read' = '^(?:AGENTS\.md\z|docs/(?!spec/|examples/|dev/DIAGNOSTICS\.md\z))'
    'nonignored-and-tracked-except-draft-and-plan-bookkeeping' = '^(?:docs/proposals/|docs/archive/|docs/dev/PLAN\.md\z)'
}
$KimiVerificationPolicy = 'nonignored-and-tracked-except-docs-builds-and-tests-do-not-read'

function Test-KimiVerificationInput([string] $Policy, [string] $Path) {
    return $Path -cnotmatch $KimiVerificationPolicies[$Policy]
}

function Get-KimiVerificationFileHash([string] $Path) {
    $stream = [IO.File]::OpenRead($Path)
    try { return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
    finally { $stream.Dispose() }
}

function Get-KimiVerificationInputs([string] $Root) {
    $listed = Invoke-KimiVerificationGit $Root @('ls-files', '-z', '--cached', '--others', '--exclude-standard')
    $paths = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in $listed.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
        if ((Test-KimiVerificationInput $KimiVerificationPolicy $path) -and [IO.File]::Exists((Join-Path $Root $path))) { $null = $paths.Add($path) }
    }
    $entries = [Collections.Generic.List[object]]::new()
    $stdin = [Text.StringBuilder]::new()
    foreach ($path in $paths) {
        if ($path.Contains("`n") -or $path.Contains("`r") -or $path.StartsWith('"')) { throw "Unsupported verification input path: $path" }
        $full = Join-Path $Root $path
        if (([IO.File]::GetAttributes($full) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Verification inputs must be regular files: $path" }
        $entries.Add([ordered]@{ path = $path; sha256 = Get-KimiVerificationFileHash $full; gitBlob = '' })
        $null = $stdin.Append($path).Append("`n")
    }
    if ($entries.Count -gt 0) {
        $blobs = (Invoke-KimiVerificationGit $Root @('hash-object', '--stdin-paths') $stdin.ToString()).Split("`n", [StringSplitOptions]::RemoveEmptyEntries)
        if ($blobs.Count -ne $entries.Count) { throw 'Git did not hash every verification input.' }
        for ($i = 0; $i -lt $entries.Count; $i++) { $entries[$i].gitBlob = $blobs[$i].Trim() }
    }
    # A build reads these ignored files: restored NuGet inputs, and the toolchain's tatara.dll, which it copies beside Kimi.dll. Record them
    # separately from commit-owned sources.
    $dependencies = [Collections.Generic.List[object]]::new()
    $ignored = @(foreach ($path in $paths) {
        if (-not $path.EndsWith('.csproj', [StringComparison]::Ordinal)) { continue }
        foreach ($name in @('project.assets.json', ([IO.Path]::GetFileName($path) + '.nuget.g.props'), ([IO.Path]::GetFileName($path) + '.nuget.g.targets'))) {
            ([IO.Path]::GetDirectoryName($path) + '/obj/' + $name).Replace('\', '/')
        }
    }) + 'toolchain/tatara.dll'
    foreach ($path in $ignored) {
        $full = Join-Path $Root $path
        $dependencies.Add([ordered]@{ path = $path; sha256 = if ([IO.File]::Exists($full)) { Get-KimiVerificationFileHash $full } else { $null } })
    }
    return [ordered]@{ schema = 1; policy = $KimiVerificationPolicy; files = $entries.ToArray(); dependencies = $dependencies.ToArray() }
}

function Assert-KimiVerificationInputsStable($Before, $After) {
    foreach ($group in @('files', 'dependencies')) {
        $left = $Before.$group
        $right = $After.$group
        if ($left.Count -ne $right.Count) { throw "Verification $group changed: input set differs." }
        for ($i = 0; $i -lt $left.Count; $i++) {
            if ($left[$i].path -cne $right[$i].path -or $left[$i].sha256 -cne $right[$i].sha256 -or
                ($group -eq 'files' -and $left[$i].gitBlob -cne $right[$i].gitBlob)) {
                throw "Verification $group changed: $($left[$i].path)."
            }
        }
    }
}

# What a build of the configuration wrote and the tests load: the test assembly's folder and the compiler's.
function Get-KimiBuildOutputs([string] $Root, [string] $Configuration) {
    foreach ($directory in @('src/Kimi/bin', 'tests/xUnitTest/bin')) {
        foreach ($file in @(Get-ChildItem -LiteralPath (Join-Path $Root "$directory/$Configuration/net11.0") -Recurse -File -Force -ErrorAction Ignore | Sort-Object FullName)) {
            [ordered]@{ path = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/'); sha256 = Get-KimiVerificationFileHash $file.FullName }
        }
    }
}

# The record (build.json) of the newest strict build that a Unit run of this tree made or used, where nothing that the build read or wrote
# has changed since; else the reason why none is used. A run records a build only when it passed; one that was stopped, or whose inputs
# changed before its end, does not say what its build read and is passed over. $Of names the target, the configuration
# and the SDK, which must be equal too.
function Find-KimiBuild([string] $Root, [string] $Of, [string] $Configuration, $Inputs) {
    foreach ($file in @(Get-ChildItem -Path (Join-Path $Root 'artifacts/verify/*/build.json') -ErrorAction Ignore | Sort-Object { $_.Directory.Name } -Descending)) {
        try {
            $build = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
            $summary = Join-Path $file.DirectoryName 'summary.json'
            if ($build.of -cne $Of -or -not (Test-Path -LiteralPath $summary) -or (Get-Content -LiteralPath $summary -Raw | ConvertFrom-Json).inputStability -cne 'passed') { continue }
            Assert-KimiVerificationInputsStable (Get-Content -LiteralPath (Join-Path $file.DirectoryName 'inputs-before.json') -Raw | ConvertFrom-Json) $Inputs
            $outputs = @(Get-KimiBuildOutputs $Root $Configuration)
            if ($outputs.Count -ne $build.outputs.Count) { throw 'the files of the build differ in number.' }
            for ($i = 0; $i -lt $outputs.Count; $i++) {
                if ($outputs[$i].path -cne $build.outputs[$i].path -or $outputs[$i].sha256 -cne $build.outputs[$i].sha256) { throw "a file of the build changed: $($outputs[$i].path)." }
            }
            return $build
        }
        catch { return "$($file.Directory.Name): $($_.Exception.Message)" }
    }
    return "no earlier build of $Of"
}

function Assert-KimiVerificationCommit([string] $Root, $Manifest, [string] $Commit = 'HEAD') {
    if ($Manifest.schema -ne 1 -or @($KimiVerificationPolicies.Keys) -cnotcontains $Manifest.policy) { throw 'Unknown verification input policy.' }
    $resolved = (Invoke-KimiVerificationGit $Root @('rev-parse', '--verify', '--end-of-options', "$Commit^{commit}")).Trim()
    $tree = Invoke-KimiVerificationGit $Root @('ls-tree', '-r', '-z', $resolved)
    $expected = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($file in $Manifest.files) { $expected.Add($file.path, $file.gitBlob) }
    foreach ($entry in $tree.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
        if ($entry -notmatch '^([0-9]+) ([^ ]+) ([0-9a-f]+)\t([\s\S]+)$') { throw 'Malformed Git tree record.' }
        $kind = $Matches[2]
        $blob = $Matches[3]
        $path = $Matches[4]
        if (-not (Test-KimiVerificationInput $Manifest.policy $path)) { continue }
        if ($kind -ne 'blob' -or -not $expected.ContainsKey($path) -or $expected[$path] -cne $blob) { throw "Commit does not match verified input: $path" }
        $null = $expected.Remove($path)
    }
    if ($expected.Count -ne 0) { throw "Commit omits verified input: $($expected.Keys -join ', ')" }
    return $resolved
}
