# Shared by the native builders; loading this file never executes LLVM. It reads no other script's function (kernel32.ps1 reads it).
function Resolve-KimiToolchainRoot([string] $ToolchainRoot = '') {
    # A removed input (Tatara B6b4): a shell that still sets it must not have setup write the checkout's toolchain (a worktree's
    # junction to the shared root), so it fails while it is set.
    if ($null -ne [Environment]::GetEnvironmentVariable('KIMI_TOOLCHAIN_ROOT')) { throw 'KIMI_TOOLCHAIN_ROOT was removed: unset it (the scripts take -ToolchainRoot <directory>).' }
    if (-not $ToolchainRoot) { $ToolchainRoot = Join-Path $PSScriptRoot '../../../toolchain' }
    if ([string]::IsNullOrWhiteSpace($ToolchainRoot) -or $ToolchainRoot -match '[\x00\r\n"]' -or $ToolchainRoot.StartsWith('-')) { throw 'Invalid toolchain root' }
    return [IO.Path]::GetFullPath($ToolchainRoot, (Get-Location).ProviderPath)
}

# The LLVM root for a script's -LlvmRoot. A path is taken without the quotation marks and blanks around it (Explorer's "Copy as path").
# Without one it is the pinned release archive's folder directly in the checkout's artifacts/llvm, taken by its name
# (src/Tatara/build.ps1 checks the version); else the archive's .tar.xz there is checked (profile.json's llvmArchiveSha256) and
# extracted, by Windows' tar.exe, under another name that is moved last, so an interrupted extraction is never taken for the folder and
# the next run removes it; a run beside a live one stops instead. With neither, a person at a console is asked for the path.
function Get-KimiLlvmRoot([string] $LlvmRoot, [string] $Directory = (Join-Path $PSScriptRoot '../../../artifacts/llvm')) {
    if ($LlvmRoot) { return $LlvmRoot.Trim([char[]] ' "') }
    $profile = Read-KimiWindowsProfile
    $version = $profile.llvmVersion
    $Directory = [IO.Path]::GetFullPath($Directory)
    $name = "clang+llvm-$version-x86_64-pc-windows-msvc"
    $root = Join-Path $Directory $name
    if (-not (Test-Path -LiteralPath $root -PathType Container)) {
        $archive = "$root.tar.xz"
        if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) {
            $missing = "LLVM $version not found: $Directory has neither the folder $name nor $name.tar.xz. Pass -LlvmRoot <the LLVM $version release archive, extracted>."
            # Read-Host would wait on a redirected input and fails under -NonInteractive: neither has a person to ask.
            try { $answer = [Console]::IsInputRedirected ? '' : (Read-Host "$missing`nLlvmRoot") }
            catch [Management.Automation.PSInvalidOperationException] { $answer = '' }
            if (-not $answer) { throw $missing }
            return Get-KimiLlvmRoot $answer
        }
        $hash = Get-KimiSha256 $archive
        if ($hash -cne $profile.llvmArchiveSha256) {
            throw "LLVM $version archive SHA-256 mismatch, nothing extracted: $archive; expected=$($profile.llvmArchiveSha256); actual=$hash"
        }
        # An extraction is live while this file is open. tar.exe inherits it, so Windows closes and deletes it when both are gone, also
        # when they are killed.
        try { $live = [IO.FileStream]::new("$root.lock", 'Create', 'Write', 'Inheritable', 1, [IO.FileOptions]::DeleteOnClose) }
        catch [IO.IOException] { throw "Another run is extracting LLVM $version, nothing changed: $root. Run this again when that one has ended." }
        try {
            if (Test-Path -LiteralPath $root -PathType Container) { return Get-KimiLlvmRoot -Directory $Directory } # The other run has just ended.
            Write-Host "Extracting LLVM $version (about 4 GB) from $archive"
            $partial = "$root.partial"
            if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Recurse -Force }
            New-Item -ItemType Directory -Path $partial | Out-Null
            & (Join-Path $env:SystemRoot 'System32/tar.exe') -xf $archive -C $partial --strip-components=1
            if ($LASTEXITCODE -ne 0) { throw "LLVM extraction failed with exit code ${LASTEXITCODE}: $archive" }
            Move-KimiFile $partial $root
        }
        finally { $live.Dispose() }
    }
    Write-Host "Using LLVM $version in $root"
    return $root
}

# Whether a destination already holds the source's bytes (SHA-256). Setup never writes such a destination, so an unchanged rerun
# writes nothing a running process holds.
function Test-KimiSameFile([string] $Source, [string] $Destination) {
    return (Test-Path -LiteralPath $Destination -PathType Leaf) -and (Get-KimiSha256 $Destination) -ceq (Get-KimiSha256 $Source)
}

# Replaces a destination by a file with one move (MoveFileEx: the destination is never absent), or moves a directory to an absent
# destination. Windows briefly holds a just-written file (on-access scanning, indexing), so a denial (error 5 for a directory) or
# sharing violation is retried with a doubling wait below one second in total, as ArtifactFiles.Replace does; any other failure, or one
# that outlasts the retries, is thrown.
function Move-KimiFile([string] $Source, [string] $Destination) {
    for ($delay = 1; ; $delay *= 2) {
        try {
            if (Test-Path -LiteralPath $Source -PathType Container) { [IO.Directory]::Move($Source, $Destination) }
            else { [IO.File]::Move($Source, $Destination, $true) }
            return
        }
        catch {
            $failure = $_.Exception.GetBaseException()
            $transient = $failure -is [UnauthorizedAccessException] -or ($failure -is [IO.IOException] -and ($failure.HResult -band 0xFFFF) -in 5, 32, 33)
            if ($delay -gt 512 -or -not $transient -or (Test-Path -LiteralPath $Destination -PathType Container)) { throw }
            Start-Sleep -Milliseconds $delay
        }
    }
}

function Read-KimiWindowsProfile {
    $profile = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'profile.json') -Raw | ConvertFrom-Json
    [xml] $props = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../../Directory.Build.props') -Raw
    $version = $props.SelectSingleNode('/*[local-name()="Project"]/*[local-name()="PropertyGroup"]/*[local-name()="Version"]').InnerText
    if ([string]::IsNullOrWhiteSpace($version)) { throw 'Missing Version in Directory.Build.props' }
    $profile | Add-Member -NotePropertyName packageVersion -NotePropertyValue $version -Force
    if ($profile.profile -cne 'windows-x64-v1' -or $profile.llvmVersion -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
        throw 'Invalid Windows LLVM profile: expected a major.minor.patch LLVM version'
    }
    return $profile
}

# The adopted backend archive, committed beside the catalog (profile.json's artifactSha256) and carried by the compiler: the one place
# naming its file, which every script linking the backend reads (build.ps1 names its candidate after it).
function Get-KimiBackendArchive { return Join-Path $PSScriptRoot 'kimi_backend_windows_x64_v1.lib' }

function Invoke-KimiLlvmVersion([string] $ToolPath) {
    $output = & $ToolPath --version 2>&1 | Out-String
    return @{ output = $output.Trim(); exitCode = $LASTEXITCODE }
}

function Get-KimiLlvmToolIdentity {
    [CmdletBinding()]
    param([string] $ToolPath, [string] $ExpectedVersion, [switch] $AllowUnpinnedToolchain)
    try {
        $resolved = (Resolve-Path -LiteralPath $ToolPath -ErrorAction Stop).Path
        $report = Invoke-KimiLlvmVersion $resolved
    }
    catch {
        throw "Cannot obtain LLVM version: tool=$ToolPath; expected=$ExpectedVersion; $($_.Exception.Message)"
    }
    if ($report.exitCode -ne 0) {
        throw "Cannot obtain LLVM version: tool=$resolved; expected=$ExpectedVersion; exit=$($report.exitCode); output=$($report.output)"
    }
    # Accept tool version banners, not a matching number elsewhere in the output.
    # Keep suffixes (e.g. 22.1.8git) so prereleases cannot certify a release profile.
    $versions = @([regex]::Matches($report.output, '(?im)^\s*(?:.*\b(?:LLVM|clang) version|LLD)\s+([0-9]+\.[0-9]+\.[0-9]+[^\s()]*)') |
        ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    if ($versions.Count -ne 1) {
        throw "Cannot obtain unambiguous LLVM version: tool=$resolved; expected=$ExpectedVersion; output=$($report.output)"
    }
    $actual = $versions[0]
    $matched = $actual -ceq $ExpectedVersion
    if (-not $matched) {
        $message = "LLVM version mismatch: tool=$resolved; expected=$ExpectedVersion; actual=$actual."
        if (-not $AllowUnpinnedToolchain) { throw "$message Use -AllowUnpinnedToolchain only for exploratory builds." }
        Write-Warning "$message Continuing with an unverified toolchain; this result does not validate the pinned profile."
    }
    return @{ path = $resolved; version = $report.output; actualVersion = $actual; expectedVersion = $ExpectedVersion; versionMatched = $matched; sha256 = Get-KimiSha256 $resolved }
}

# llvm-dlltool prints no version banner: its identity is profile.json's pinned SHA-256 (kernel32.dlltoolSha256).
function Get-KimiDlltoolIdentity {
    [CmdletBinding()]
    param([string] $ToolPath, [switch] $AllowUnpinnedToolchain)
    if (-not (Test-Path -LiteralPath $ToolPath -PathType Leaf)) { throw 'llvm-dlltool not found' }
    $resolved = (Resolve-Path -LiteralPath $ToolPath).Path
    $hash = Get-KimiSha256 $resolved
    $expected = (Read-KimiWindowsProfile).kernel32.dlltoolSha256
    $matched = $hash -ceq $expected
    if (-not $matched) {
        if (-not $AllowUnpinnedToolchain) { throw 'llvm-dlltool SHA-256 mismatch. Use -AllowUnpinnedToolchain only for exploratory builds.' }
        Write-Warning 'llvm-dlltool SHA-256 mismatch; continuing with an unverified toolchain.'
    }
    return @{ path = $resolved; sha256 = $hash; expectedSha256 = $expected; hashMatched = $matched }
}

function Get-KimiSha256([string] $Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

# The development toolchain's tools, which setup.ps1 installs and check-toolchain.ps1 checks, in that order.
function Get-KimiToolchainToolNames { return @('clang', 'opt', 'llc', 'lld-link', 'llvm-nm', 'llvm-readobj', 'llvm-objdump', 'llvm-lib', 'llvm-dlltool') }

# A development toolchain tool's identity check, setup's and check-toolchain.ps1's: the version banner of the seven that print one,
# llvm-dlltool's pinned SHA-256 (Get-KimiDlltoolIdentity), llvm-lib's SHA-256 alone. A failed check throws its cause; the result is
# the tool's SHA-256.
function Get-KimiToolchainToolSha256([string] $Name, [string] $Path) {
    if ($Name -ceq 'llvm-dlltool') { return (Get-KimiDlltoolIdentity $Path).sha256 }
    if ($Name -ceq 'llvm-lib') { return Get-KimiSha256 $Path }
    return (Get-KimiLlvmToolIdentity $Path (Read-KimiWindowsProfile).llvmVersion).sha256
}
