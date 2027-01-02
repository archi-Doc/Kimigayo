# Put the library's image of each target (src/Kimi/Compiler/Binding/LibraryImage.cs) into a published Kimi.exe as its resources, and check it:
# two runs of the file freeze the library and write the same bytes, since a hash, an address or a time among them would differ; the
# finished file reads its library from them, and that library is written as the same bytes; and the finished file answers every milestone and a
# target in other letters as the file without images does. -Work is an empty or missing folder, which keeps the images and the file without them.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Work
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Add-Type -Namespace Kimi -Name Resources -MemberDefinition @'
[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern IntPtr BeginUpdateResourceW(string file, bool deletesExisting);

[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool UpdateResourceW(IntPtr update, IntPtr type, string name, ushort language, byte[] data, int size);

[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool EndUpdateResourceW(IntPtr update, bool discards);
'@

# One run of a file's own word: each image's hash by its target; `from` is what the file says that each library came from.
function Write-Images([string] $file, [string] $name, [string] $from) {
    $folder = (New-Item -ItemType Directory -Path (Join-Path $Work $name)).FullName
    $said = @(& $file library-image $folder)
    if ($LASTEXITCODE -ne 0) { throw "Kimi.exe library-image failed with exit code $LASTEXITCODE ($name): $said" }
    $said | Write-Host
    if ($said.Count -eq 0 -or @($said -notmatch ", $from$").Count -ne 0) { throw "Kimi.exe's library is not the one $from ($name): $said" }
    (Get-ChildItem -LiteralPath $folder | ForEach-Object { "$($_.Name) $((Get-FileHash -LiteralPath $_.FullName).Hash)" }) -join ', '
}

$without = Join-Path (New-Item -ItemType Directory -Force -Path $Work).FullName 'Kimi.exe'
Copy-Item -LiteralPath $Exe -Destination $without
$images = Write-Images $without 'first' 'frozen'
$again = Write-Images $without 'second' 'frozen'
if ($again -cne $images) { throw "Two runs of Kimi.exe write different images of the library: $images; $again" }

$rawData = 10
$update = [Kimi.Resources]::BeginUpdateResourceW($Exe, $false)
foreach ($image in Get-ChildItem -LiteralPath (Join-Path $Work 'first')) {
    $bytes = [IO.File]::ReadAllBytes($image.FullName)
    if ($update -eq 0 -or -not [Kimi.Resources]::UpdateResourceW($update, $rawData, $image.Name.ToUpperInvariant(), 0, $bytes, $bytes.Length)) {
        throw "The image $($image.Name) did not become a resource of ${Exe}: error $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
    }
}
if (-not [Kimi.Resources]::EndUpdateResourceW($update, $false)) {
    throw "The images did not become resources of ${Exe}: error $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
}

$read = Write-Images $Exe 'read' 'read'
if ($read -cne $images) { throw "Kimi.exe reads another library than it was given: $images; $read" }

# The program is Hello's project, with a milestone's text in the place of its own.
$program = (New-Item -ItemType Directory -Path (Join-Path $Work 'program')).FullName
Copy-Item -Path (Join-Path $repo 'docs/examples/Hello/Hello.kimi*') -Destination $program
$project = Join-Path $program 'Hello.kimiproj'
$module = Join-Path $program 'bin/x86_64-pc-windows-msvc/Hello.ll'

# Stops unless both files answer a command on the program alike: the exit code, every word and the module; whether a module was written.
function Test-SameAnswer([string] $command, [string] $name) {
    $answers = foreach ($file in $without, $Exe) {
        if (Test-Path -LiteralPath $module) { Remove-Item -LiteralPath $module }
        $said = & $file $command $project 2>&1 | Out-String
        "$LASTEXITCODE`n$said`n$(if (Test-Path -LiteralPath $module) { Get-Content -LiteralPath $module -Raw })"
    }
    if ($answers[0] -cne $answers[1]) { throw "Kimi.exe with the library's image does not answer $command of $name as without it: $program" }
    Test-Path -LiteralPath $module
}

# A target in other letters is another target, which has no image, though Windows finds a resource's name in any letters.
$written = Get-Content -LiteralPath $project -Raw
Set-Content -LiteralPath $project -NoNewline -Value $written.Replace('windows-msvc', 'windows-MSVC')
[void](Test-SameAnswer 'check' 'a target in other letters')
Set-Content -LiteralPath $project -NoNewline -Value $written

$milestones = @(Get-ChildItem -LiteralPath (Join-Path $repo 'tests/milestones') -Filter 'Milestone*.kimi')
$emitted = @($milestones | Where-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $program 'Hello.kimi')
        Test-SameAnswer 'emit' $_.Name
    }).Count
if ($emitted -eq 0) { throw "No milestone was emitted: $program" }
Write-Host "Library images: $images; $($milestones.Count) milestones are answered alike with and without them, $emitted of them emitted"
