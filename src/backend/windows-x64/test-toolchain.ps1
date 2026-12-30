# Policy tests: mock only the process boundary; exercise parsing, diagnostics and identities.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'toolchain.ps1')
$profile = Read-KimiWindowsProfile
if (-not $profile.llvmVersion) { throw 'Missing catalog version' }
$expected = '99.7.3'
$script:report = @{}
function Invoke-KimiLlvmVersion([string] $ToolPath) { return $script:report }
function Assert-Failure([scriptblock] $Action, [string] $Message) {
    try { & $Action } catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        return
    }
    throw "Expected failure: $Message"
}

foreach ($banner in @("LLVM version $expected", "clang version $expected (release)", "LLD $expected", "Vendor LLVM version $expected`n  Optimized build.")) {
    $script:report = @{ output = $banner; exitCode = 0 }
    $warnings = @()
    $identity = Get-KimiLlvmToolIdentity $PSCommandPath $expected -WarningVariable warnings
    if (-not $identity.versionMatched -or $identity.actualVersion -cne $expected -or $warnings.Count -ne 0 -or $identity.sha256.Length -ne 64) { throw "Matching banner failed: $banner" }
}
foreach ($actual in @('99.7.4', '99.6.3', '100.7.3', '99.7.3git', '99.7.3-rc1', '99.7.30', '99.7.3.1')) {
    $script:report = @{ output = "LLVM version $actual`nInstallation path mentions $expected"; exitCode = 0 }
    Assert-Failure { Get-KimiLlvmToolIdentity $PSCommandPath $expected } "actual=$actual"
    $warnings = @()
    $identity = Get-KimiLlvmToolIdentity $PSCommandPath $expected -AllowUnpinnedToolchain -WarningVariable warnings -WarningAction SilentlyContinue
    if ($identity.versionMatched -or $identity.actualVersion -cne $actual -or $warnings.Count -ne 1 -or
        $warnings[0].Message -notlike "*expected=$expected; actual=$actual*" -or $warnings[0].Message -notlike '*unverified*') { throw "Exploratory policy failed: $actual" }
}
foreach ($banner in @('', "Build path C:/llvm-$expected/bin", "LLVM version $expected`nclang version 98.0.0", 'LLVM version unknown')) {
    $script:report = @{ output = $banner; exitCode = 0 }
    Assert-Failure { Get-KimiLlvmToolIdentity $PSCommandPath $expected -AllowUnpinnedToolchain } 'Cannot obtain unambiguous LLVM version'
}
$script:report = @{ output = "LLVM version $expected"; exitCode = 1 }
Assert-Failure { Get-KimiLlvmToolIdentity $PSCommandPath $expected -AllowUnpinnedToolchain } 'exit=1'
Assert-Failure { Get-KimiLlvmToolIdentity (Join-Path $PSScriptRoot 'missing-tool.exe') $expected -AllowUnpinnedToolchain } 'Cannot obtain LLVM version'

# Setup's writes: Test-KimiSameFile (a missing or different destination is written, an equal one is not) and
# Move-KimiFile (one move over an existing destination, retried while another handle briefly holds it, bounded when the hold lasts);
# then Get-KimiLlvmRoot's choice and extraction, on a stand-in archive under a stand-in catalog.
Add-Type -TypeDefinition 'public static class KimiHold { public static void ReleaseAfter(System.IDisposable handle, int milliseconds) { System.Threading.Tasks.Task.Delay(milliseconds).ContinueWith(_ => handle.Dispose()); } }'
$directory = Join-Path ([IO.Path]::GetTempPath()) ('kimi-toolchain-policy-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory | Out-Null
try {
    $source = Join-Path $directory 'source'
    $destination = Join-Path $directory 'destination'
    [IO.File]::WriteAllText($source, 'new')
    if (Test-KimiSameFile $source $destination) { throw 'A missing destination is the same file' }
    [IO.File]::WriteAllText($destination, 'old')
    if (Test-KimiSameFile $source $destination) { throw 'A different destination is the same file' }
    [IO.File]::WriteAllText($destination, 'new')
    if (-not (Test-KimiSameFile $source $destination)) { throw 'An equal destination is not the same file' }
    [IO.File]::WriteAllText($destination, 'old')
    $held = [IO.File]::Open($destination, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    [KimiHold]::ReleaseAfter($held, 100)
    Move-KimiFile $source $destination
    if ((Test-Path -LiteralPath $source) -or [IO.File]::ReadAllText($destination) -cne 'new') { throw 'A briefly held destination was not replaced' }
    [IO.File]::WriteAllText($source, 'newer')
    $held = [IO.File]::Open($destination, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try { Assert-Failure { Move-KimiFile $source $destination } 'denied' }
    finally { $held.Dispose() }
    if ([IO.File]::ReadAllText($destination) -cne 'new' -or [IO.File]::ReadAllText($source) -cne 'newer') { throw 'A failed move changed a file' }

    # A path is taken without the quotation marks and blanks around it.
    foreach ($given in 'C:\LLVM 22\root', '"C:\LLVM 22\root"', ' "C:\LLVM 22\root" ') {
        if ((Get-KimiLlvmRoot $given) -cne 'C:\LLVM 22\root') { throw "The path was not taken from: $given" }
    }
    # Neither an archive nor its folder: no directory, an empty one, a copy deeper down (probe) and another version, which may stay. An
    # empty answer at the console stops; without a console nothing is read, not even a path waiting in the input.
    function Read-Host { return '' }
    $llvm = [IO.Path]::GetFullPath((Join-Path $directory 'llvm'))
    $name = "clang+llvm-$expected-x86_64-pc-windows-msvc"
    $root = Join-Path $llvm $name
    $catalog = [pscustomobject]@{ llvmVersion = $expected; llvmArchiveSha256 = '' }
    function Read-KimiWindowsProfile { return $catalog }
    Assert-Failure { Get-KimiLlvmRoot -Directory $llvm } "LLVM $expected not found: $llvm has neither"
    foreach ($other in '', "probe/$name/bin", 'clang+llvm-99.7.4-x86_64-pc-windows-msvc') {
        New-Item -ItemType Directory -Path (Join-Path $llvm $other) | Out-Null
        Assert-Failure { Get-KimiLlvmRoot -Directory $llvm } "LLVM $expected not found: $llvm has neither"
    }
    $stopped = 'C:\llvm' | & (Get-Process -Id $PID).Path -NoProfile -Command ". '$PSScriptRoot/toolchain.ps1'; Get-KimiLlvmRoot -Directory '$llvm'" 2>&1 | Out-String
    if ($LASTEXITCODE -ne 1 -or $stopped -notlike "*LLVM $($profile.llvmVersion) not found*") { throw "Without a console it did not stop: $stopped" }
    # The archive of another hash extracts nothing; the pinned one replaces an interrupted extraction's leftover, but not a live
    # extraction's folder. The folder is then used without the archive.
    [IO.File]::WriteAllText((Join-Path $llvm "probe/$name/bin/tool"), 'whole')
    & (Join-Path $env:SystemRoot 'System32/tar.exe') -cJf "$root.tar.xz" -C (Join-Path $llvm 'probe') $name
    if ($LASTEXITCODE -ne 0) { throw 'The stand-in archive was not made' }
    Assert-Failure { Get-KimiLlvmRoot -Directory $llvm } 'archive SHA-256 mismatch, nothing extracted'
    if ((Test-Path -LiteralPath $root) -or (Test-Path -LiteralPath "$root.partial")) { throw 'An archive of another hash was extracted' }
    $catalog.llvmArchiveSha256 = Get-KimiSha256 "$root.tar.xz"
    New-Item -ItemType Directory -Path "$root.partial/left" | Out-Null
    $held = [IO.File]::Open("$root.lock", [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { Assert-Failure { Get-KimiLlvmRoot -Directory $llvm } "Another run is extracting LLVM $expected, nothing changed" }
    finally { $held.Dispose() }
    if (-not (Test-Path -LiteralPath "$root.partial/left") -or (Test-Path -LiteralPath $root)) { throw 'A second run changed a live extraction' }
    if ((Get-KimiLlvmRoot -Directory $llvm) -cne $root -or [IO.File]::ReadAllText((Join-Path $root 'bin/tool')) -cne 'whole' -or
        (Test-Path -LiteralPath (Join-Path $root 'left')) -or (Test-Path -LiteralPath "$root.partial")) { throw 'The archive was not extracted whole' }
    Remove-Item -LiteralPath "$root.tar.xz"
    if ((Get-KimiLlvmRoot -Directory $llvm) -cne $root -or (Test-Path -LiteralPath "$root.lock")) { throw 'The extracted folder was not used, or its lock stayed' }
}
finally { Remove-Item -LiteralPath $directory -Recurse -Force }
Write-Output 'Toolchain policy tests passed (matching, mismatching, prerelease, warning, unreadable and failed probes; same-file and replacing moves; the LLVM root found, extracted or refused).'
