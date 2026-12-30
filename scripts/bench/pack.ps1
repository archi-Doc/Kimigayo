# Gathers what the bench PC needs into a folder, such as one on a USB stick; setup.ps1 is then run from it there. It runs on the main PC:
#   pwsh -File pack.ps1 <folder> [<public key>]        without a key: .ssh/bench.pub of this user
# PowerShell 7 and the .NET runtime are copies of this PC's, so both PCs measure with the same runtime. Another PC that is to use bench: put its .pub file there too.
param([Parameter(Mandatory)] [string] $To, [string] $Key = "$HOME/.ssh/bench.pub")
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Key)) { throw "no public key $Key; make it with: ssh-keygen -t ed25519 -f `"$HOME\.ssh\bench`"" }
$dotnet = Split-Path (Get-Command dotnet).Source
$runtime = Get-ChildItem "$dotnet/shared/Microsoft.NETCore.App" -Filter '11.0.*' | Sort-Object { [version]$_.Name } | Select-Object -Last 1 # The compiler's and the harness's.
$null = New-Item -ItemType Directory "$To/dotnet" -Force
foreach ($pair in @($PSHOME, 'pwsh'), @("$dotnet/host", 'dotnet/host'), @($runtime.FullName, "dotnet/shared/Microsoft.NETCore.App/$($runtime.Name)")) {
    $null = robocopy $pair[0] "$To/$($pair[1])" /MIR
    if ($LASTEXITCODE -gt 7) { throw "robocopy ended with $LASTEXITCODE on $($pair[0])" }
}
Copy-Item "$dotnet/dotnet.exe" "$To/dotnet"
Copy-Item "$PSScriptRoot/setup.ps1", "$PSScriptRoot/runner.ps1", $Key $To
"ready: $To"
exit 0
