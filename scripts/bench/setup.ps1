# Sets up the bench PC. The owner reads it, and runs it on that PC, in Windows PowerShell opened as administrator:
#   powershell -ExecutionPolicy Bypass -File setup.ps1 -User <a name for the account of the jobs>
# It lies in the folder that pack.ps1 made on the main PC, beside pwsh\, dotnet\, runner.ps1 and the public keys (*.pub).
# It changes five things: one local account, the folder C:\bench, Windows' OpenSSH server, one firewall rule, one scheduled task.
# It may be run again at any time, for a new runner.ps1, key or password: jobs, results and settings.json stay.
#Requires -RunAsAdministrator
param([Parameter(Mandatory)] [string] $User)
$ErrorActionPreference = 'Stop'
$root, $data, $ssh, $task, $purpose = 'C:\bench', 'C:\bench\data', "$env:ProgramData\ssh", 'bench runner', 'Runs the jobs of bench, nothing else'
$administrators, $system, $users, $signedIn = 'S-1-5-32-544', 'S-1-5-18', 'S-1-5-32-545', 'S-1-5-11' # By number: the names differ with Windows' language.
function Invoke-Checked([scriptblock] $command, [int] $worst = 0) { & $command | Out-Null; if ($LASTEXITCODE -gt $worst) { throw "exit $LASTEXITCODE from:$command" } }

# --- First only looking: nothing is changed when something is missing.
if ($User -cnotmatch '^[a-z][a-z0-9-]{0,19}$') { throw 'The name of the account: lower-case letters, digits and "-", at most 20.' }
foreach ($needed in 'pwsh\pwsh.exe', 'dotnet\dotnet.exe', 'runner.ps1', '*.pub') { if (-not (Test-Path "$PSScriptRoot\$needed")) { throw "$needed is missing beside setup.ps1." } }
$account = Get-LocalUser $User -ErrorAction SilentlyContinue
if ($account -and $account.Description -ne $purpose) { throw "There is an account $User already, and this script did not make it. Choose another name." }
$other = Get-LocalUser | Where-Object { $_.Description -eq $purpose -and $_.Name -ne $User }
if ($other) { throw "This script made the account $($other.Name) before. Use that name, or remove that account first." }

# --- 1. The account of the jobs: an ordinary user without administrator rights. Its password is needed for the scheduled task alone; SSH takes only the key.
$password = Read-Host "A password for the account $User (a new one, or the same as before)" -AsSecureString
if ($account) { Set-LocalUser $User -Password $password }
else {
    New-LocalUser $User -Password $password -Description $purpose -PasswordNeverExpires -AccountNeverExpires | Out-Null
    Add-LocalGroupMember -SID $users -Member $User
}

# --- 2. C:\bench: the programs, runner.ps1 and settings.json, which the account may read; and data\, the only place there where it may write.
Stop-ScheduledTask $task -ErrorAction SilentlyContinue # A job that runs now begins again afterwards.
New-Item -ItemType Directory $data -Force | Out-Null
Invoke-Checked { icacls $root /inheritance:r /grant:r "*${administrators}:(OI)(CI)F" "*${system}:(OI)(CI)F" "${User}:(OI)(CI)RX" }
Invoke-Checked { icacls $data /grant:r "${User}:(OI)(CI)M" }
foreach ($folder in 'pwsh', 'dotnet') { Invoke-Checked { robocopy "$PSScriptRoot\$folder" "$root\$folder" /MIR /R:10 /W:2 } 7 } # Up to 7 is success.
Copy-Item "$PSScriptRoot\runner.ps1" $root -Force
# The measured core is the last one (each core counts as two); "void" is the limit of compile-time.ps1 for a PC that is not quiet.
if (-not (Test-Path "$root\settings.json")) { "{ ""cpu"": $([Environment]::ProcessorCount - 2), ""void"": 1.25 }" | Set-Content "$root\settings.json" -Encoding Ascii }

# --- 3. The OpenSSH server. It stays shut, also after a restart of the PC, until its settings are written: it never runs with Windows' own, which take passwords.
$capability = Get-WindowsCapability -Online -Name 'OpenSSH.Server*'
if ($capability.State -ne 'Installed') { Add-WindowsCapability -Online -Name $capability.Name | Out-Null } # Windows fetches it from Microsoft.
Set-Service sshd -StartupType Manual
Stop-Service sshd
$rule = 'OpenSSH-Server-In-TCP'
if (-not (Get-NetFirewallRule -Name $rule -ErrorAction SilentlyContinue)) { New-NetFirewallRule -Name $rule -DisplayName 'OpenSSH Server (sshd)' -Direction Inbound -Protocol TCP -LocalPort 22 -Action Allow | Out-Null }
Set-NetFirewallRule -Name $rule -Enabled True -Profile Any -RemoteAddress LocalSubnet # The home network alone.

# --- 4. Its settings: keys only, and this one account alone. The folder has the rights that the server would give it; the server keeps an sshd_config that is there.
New-Item -ItemType Directory $ssh -Force | Out-Null
Invoke-Checked { icacls $ssh /inheritance:r /grant:r "*${administrators}:(OI)(CI)F" "*${system}:(OI)(CI)F" "*${signedIn}:(OI)(CI)RX" }
$mark = '# Written by setup.ps1 of bench.'
if ((Test-Path "$ssh\sshd_config") -and (Get-Content "$ssh\sshd_config" -TotalCount 1) -ne $mark) { Copy-Item "$ssh\sshd_config" "$ssh\sshd_config.original" }
@"
$mark
PubkeyAuthentication yes
PasswordAuthentication no
KbdInteractiveAuthentication no
AllowUsers $User
# Not in the account's home folder: an account that has never signed in has none.
AuthorizedKeysFile __PROGRAMDATA__/ssh/bench_authorized_keys
Subsystem sftp sftp-server.exe
"@ | Set-Content "$ssh\sshd_config" -Encoding Ascii
$keys = "$ssh\bench_authorized_keys"
Get-Content "$PSScriptRoot\*.pub" | Set-Content $keys -Encoding Ascii
Invoke-Checked { icacls $keys /inheritance:r /grant:r "*${administrators}:F" "*${system}:F" "${User}:R" }
Invoke-Checked { icacls $keys /setowner "*$administrators" } # The server refuses a file that others own or may write.
Set-Service sshd -StartupType Automatic
Start-Service sshd # The first start makes the PC's own key.

# --- 5. The runner: starts with Windows, and again every five minutes where it is not at work; no time limit, normal priority.
$action = New-ScheduledTaskAction -Execute "$root\pwsh\pwsh.exe" -Argument "-NoProfile -ExecutionPolicy Bypass -File $root\runner.ps1"
$triggers = (New-ScheduledTaskTrigger -AtStartup), (New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5))
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 4 -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
$plain = [Net.NetworkCredential]::new('', $password).Password
Register-ScheduledTask $task -Action $action -Trigger $triggers -Settings $settings -User "$env:COMPUTERNAME\$User" -Password $plain -RunLevel Limited -Force | Out-Null
$before = Get-Date
Start-ScheduledTask $task

# --- Does it work?
foreach ($i in 1..30) {
    Start-Sleep 1
    $alive = Get-Item "$data\alive" -ErrorAction SilentlyContinue
    if ($alive.LastWriteTime -gt $before) { break }
}
if ($alive.LastWriteTime -gt $before) { 'The runner is at work.' } else { "THE RUNNER DOES NOT ANSWER. Look at '$task' in the Task Scheduler (Last Run Result), and report what it says." }
"The SSH server is $((Get-Service sshd).Status)."

"`nFor the SSH settings of the main PC:`n  HostName $env:COMPUTERNAME   (or its address: $((Get-NetIPAddress -AddressFamily IPv4 -PrefixOrigin Dhcp, Manual).IPAddress -join ', '))`n  User $User"
"`nThis PC's key. At the first 'ssh bench' the main PC must show the same text after SHA256:"
"  $(& "$env:SystemRoot\System32\OpenSSH\ssh-keygen.exe" -lf "$ssh\ssh_host_ed25519_key.pub")"
"`nStill to do by hand, on this PC:"
'  - No sleep on mains power: powercfg /change standby-timeout-ac 0   and   powercfg /change hibernate-timeout-ac 0'
'  - Windows Update: choose the active hours, so that it restarts at an hour that suits you'
'  - Nothing else runs here: no cloud sync, no other programs that start with Windows'
