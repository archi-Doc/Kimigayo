# The bench PC's side of `bench`: the one runner of the jobs (`run`), and the answers to bench.ps1 (the other verbs). Only this file knows the queue:
#   data/queue/<0 priority, 1 ordinary>-<arrival>-<number>/  a waiting job, its job.json alone; the order is the order of the names
#   data/running/, data/done/                                the same folder, moved on by one rename; done/ holds job.json, result.json and out/
#   data/files/<SHA-256>                                     every file once; data/incoming/<number>/<SHA-256> are files on their way, not yet believed
# It lies beside settings.json ({ "cpu": the measured core, "void": compile-time's limit }) where the user of the jobs may not write; setup.ps1 puts both there.
param([string] $Do = 'run', [string] $Number, [double] $Value)
$ErrorActionPreference = 'Stop'
trap { [Console]::Error.WriteLine("runner.ps1 $Do`: $_"); exit 1 }
if ($Do -notin 'run', 'job', 'list' -and $Number -notmatch '^\d{4}-\d{6}-[0-9a-f]{4}$') { throw "'$Number' is no number of a job" }
$data = Join-Path $PSScriptRoot 'data'
$alive = Join-Path $data 'alive'
$dotnet = Join-Path $PSScriptRoot 'dotnet'
$settings = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'settings.json') -Raw | ConvertFrom-Json
foreach ($name in 'queue', 'running', 'done', 'files', 'incoming') { [void][IO.Directory]::CreateDirectory("$data/$name") }

# Nothing here runs on the measured core or its twin; a program that is to be measured puts itself there.
$me = [Diagnostics.Process]::GetCurrentProcess()
$me.ProcessorAffinity = [IntPtr]($me.ProcessorAffinity.ToInt64() -band -bnot ([long]3 -shl ($settings.cpu -band -bnot 1)))
if ($Do -notin 'run', 'job') { $me.PriorityClass = 'BelowNormal' }

function Set-Alive { Invoke-Patiently { [IO.File]::WriteAllText($alive, [datetime]::UtcNow.ToString('o')) } }
function Test-Alive { [IO.File]::GetLastWriteTimeUtc($alive) -gt [datetime]::UtcNow.AddMinutes(-5) }

# A job moves queue, running, done, and this looks in that order, so a job on its way is never missed.
function Find-Job { foreach ($place in 'queue', 'running', 'done') { if ($job = Get-ChildItem "$data/$place" -Directory -Filter "*-$Number" | Select-Object -First 1) { return $job } } }

# The lock goes with its process, however that ends. None: another process holds it.
function Open-Lock([string] $name, [int] $seconds) {
    $end = [datetime]::UtcNow.AddSeconds($seconds)
    while ($true) {
        try { return [IO.File]::Open("$data/$name", 'OpenOrCreate', 'ReadWrite', 'None') }
        catch [IO.IOException] { if ([datetime]::UtcNow -ge $end) { return $null } }
        Start-Sleep -Milliseconds 200
    }
}

# A virus scanner or a process that is just ending may hold a file for some seconds.
function Invoke-Patiently([scriptblock] $action) {
    foreach ($try in 1..20) {
        try { $null = & $action; return } catch { if ($try -eq 20) { throw } }
        Start-Sleep -Milliseconds 500
    }
}

function Save-Result([string] $folder, [Collections.IDictionary] $result) { $result | ConvertTo-Json | Set-Content -LiteralPath "$folder/result.json" }

# What a number depends on beside the job's own files; two results are compared only when this is the same.
function Get-Machine {
    $windows = (Get-ItemPropertyValue 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' CurrentBuild, UBR) -join '.'
    $processor = (Get-ItemPropertyValue 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0' ProcessorNameString).Trim()
    $root = if (Test-Path $dotnet) { $dotnet } else { Split-Path (Get-Command dotnet).Source }
    $runtimes = (Get-ChildItem "$root/shared/Microsoft.NETCore.App" -Directory -ErrorAction Ignore).Name -join '+'
    $plan = [regex]::Match((powercfg /getactivescheme), '[0-9a-f-]{36}').Value
    $states = [regex]::Matches(((powercfg /qh $plan SUB_PROCESSOR PROCTHROTTLEMAX) -join ' '), '0x[0-9a-f]{8}') # The last two: on mains, on battery.
    if ($states.Count -lt 2) { throw 'powercfg does not say the maximum processor state' }
    $settingsHash, $runnerHash = (Join-Path $PSScriptRoot 'settings.json'), $PSCommandPath | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash.Substring(0, 16) }
    "$processor | Windows $windows | .NET $runtimes | power $plan max $([int]$states[-2].Value) | cpu $($settings.cpu) | settings $settingsHash | runner $runnerHash"
}

# Runs the folder's run.ps1 with all its processes in one Windows job object, which ends them with the script, with the limit or with this runner.
function Invoke-Limited([string] $folder, [double] $minutes) {
    $start = [Diagnostics.ProcessStartInfo]@{ FileName = [Environment]::ProcessPath; WorkingDirectory = $folder; UseShellExecute = $false; CreateNoWindow = $true; RedirectStandardInput = $true }
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, 'job' | ForEach-Object { $start.ArgumentList.Add($_) }
    if (Test-Path $dotnet) { $start.Environment['PATH'] = "$dotnet;$env:PATH"; $start.Environment['DOTNET_ROOT'] = $dotnet }
    $end = [datetime]::UtcNow.AddMinutes($minutes)
    $process = [Diagnostics.Process]::Start($start)
    $object = [BenchJob]::Open($process.Handle)
    try {
        $process.StandardInput.WriteLine('go'); $process.StandardInput.Close() # `job` waits for this line, so nothing starts outside the object.
        while (-not $process.WaitForExit([int][Math]::Clamp(($end - [datetime]::UtcNow).TotalMilliseconds, 0, 60000))) {
            Set-Alive
            if ([datetime]::UtcNow -ge $end) { throw "stopped at its limit of $minutes minutes" }
        }
        $process.ExitCode
    }
    finally { [void][BenchJob]::Close($object) }
}

function Invoke-Job([string] $folder) {
    $result = [ordered]@{ status = 'failed'; reason = ''; started = [datetime]::UtcNow.ToString('o'); ended = ''; machine = '' }
    try {
        # Counted on the disk before each start: a job that brings the PC down comes back once and no more.
        $count = [IO.File]::Open("$folder/starts", 'Append')
        $count.WriteByte(49); $count.Flush($true); $starts = $count.Length; $count.Dispose()
        if ($starts -gt 2) { throw 'the PC or the runner stopped twice during this job' }
        Invoke-Patiently { Get-ChildItem $folder | Where-Object Name -notin 'job.json', 'starts' | Remove-Item -Recurse -Force }

        $job = Get-Content -LiteralPath "$folder/job.json" -Raw | ConvertFrom-Json -AsHashtable
        foreach ($name in $job.files.Keys) {
            $stored = "$data/files/$($job.files[$name])"
            [void][IO.Directory]::CreateDirectory((Split-Path "$folder/$name"))
            Copy-Item -LiteralPath $stored "$folder/$name"
            if ((Get-FileHash -LiteralPath "$folder/$name").Hash -ne $job.files[$name]) { Remove-Item -LiteralPath $stored; throw "the stored copy of $name was wrong and is deleted; submit the job again" }
            [IO.File]::SetLastWriteTimeUtc($stored, [datetime]::UtcNow)
        }
        Copy-Item (Join-Path $PSScriptRoot 'settings.json') $folder
        [void][IO.Directory]::CreateDirectory("$folder/out")
        $result.machine = Get-Machine
        $exit = Invoke-Limited $folder ([Math]::Min(30.0, $job.minutes))
        if ($exit -eq 0) { $result.status = 'measured' } else { $result.reason = "run.ps1 ended with $exit" }
    }
    catch { $result.reason = "$_" }
    $result.ended = [datetime]::UtcNow.ToString('o')
    Invoke-Patiently { Get-ChildItem $folder | Where-Object Name -notin 'job.json', 'out' | Remove-Item -Recurse -Force }
    Save-Result $folder $result
    Invoke-Patiently { [IO.Directory]::Move($folder, "$data/done/$(Split-Path -Leaf $folder)") }
    Get-ChildItem "$data/done", "$data/files", "$data/incoming" | Where-Object LastWriteTimeUtc -lt ([datetime]::UtcNow.AddDays(-14)) | Remove-Item -Recurse -Force -ErrorAction Continue
}

switch ($Do) {
    'run' {
        $lock = Open-Lock 'runner.lock' 0
        if (-not $lock) { 'another runner is at work'; exit 0 }
        Add-Type -TypeDefinition @'
using System; using System.ComponentModel; using System.Runtime.InteropServices;
public static class BenchJob {
    [DllImport("kernel32", SetLastError = true)] static extern IntPtr CreateJobObjectW(IntPtr security, IntPtr name);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, byte[] limits, int length);
    [DllImport("kernel32", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32", EntryPoint = "CloseHandle")] public static extern bool Close(IntPtr job);
    public static IntPtr Open(IntPtr process) {
        var limits = new byte[144]; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION of 64-bit Windows; LimitFlags lies at 16.
        BitConverter.GetBytes(0x2000).CopyTo(limits, 16); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        var job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
        if (job == IntPtr.Zero || !SetInformationJobObject(job, 9, limits, limits.Length) || !AssignProcessToJobObject(job, process)) throw new Win32Exception();
        return job;
    }
}
'@
        while ($true) {
            Set-Alive
            # What stands in running/ was cut off with the PC or an earlier runner, and goes first.
            $job = @(Get-ChildItem "$data/running" -Directory) + @(Get-ChildItem "$data/queue" -Directory | Sort-Object Name) | Select-Object -First 1
            if (-not $job) { Start-Sleep 1; continue }
            $folder = "$data/running/$($job.Name)"
            if ($job.Parent.Name -eq 'queue') {
                # One rename takes the job, here as in `cancel`: only one of them gets it.
                Invoke-Patiently { if (Test-Path $job.FullName) { [IO.Directory]::Move($job.FullName, $folder) } }
                if (-not (Test-Path $folder)) { continue }
            }
            Invoke-Job $folder
        }
    }
    'job' {
        if ([Console]::In.ReadLine() -ne 'go') { exit 1 } # The runner died before it had this process in its object.
        try { $global:LASTEXITCODE = 0; & ./run.ps1 *> out/output.log; exit $LASTEXITCODE }
        catch { $_ | Out-String | Add-Content out/output.log; exit 1 }
    }
    # job.json on stdin. Answers `queued` (also when the number is known already), `dead`, or the hashes of the files that are missing here.
    'submit' {
        $text = [Console]::In.ReadToEnd()
        if (-not (Test-Alive)) { 'dead'; break }
        $lock = Open-Lock 'submit.lock' 60
        if (-not $lock) { throw 'another submit has held the queue for a minute' }
        if (Find-Job) { 'queued'; break }
        $incoming = "$data/incoming/$Number"
        foreach ($file in Get-ChildItem $incoming -File -ErrorAction Ignore) {
            if ((Get-FileHash -LiteralPath $file).Hash -eq $file.Name) { Move-Item -LiteralPath $file "$data/files/$($file.Name)" -Force } else { Remove-Item -LiteralPath $file }
        }
        $missing = foreach ($hash in ($text | ConvertFrom-Json -AsHashtable).files.Values | Sort-Object -Unique) {
            if (Test-Path "$data/files/$hash") { [IO.File]::SetLastWriteTimeUtc("$data/files/$hash", [datetime]::UtcNow) } else { $hash }
        }
        if ($missing) { $missing; break }
        [void][IO.Directory]::CreateDirectory($incoming)
        Set-Content -LiteralPath "$incoming/job.json" $text
        Invoke-Patiently { [IO.Directory]::Move($incoming, "$data/queue/$([int]$Value)-$([datetime]::UtcNow.ToString('yyyyMMddHHmmssfff'))-$Number") }
        'queued'
    }
    # Answers after at most $Value seconds: `done <folder>`, `unknown`, `dead` or `later`.
    'wait' {
        $end = [datetime]::UtcNow.AddSeconds($Value)
        while ($true) {
            $job = Find-Job
            if (-not $job) { 'unknown'; break }
            if ($job.Parent.Name -eq 'done') { "done $($job.Name)"; break }
            if (-not (Test-Alive)) { 'dead'; break }
            if ([datetime]::UtcNow -ge $end) { 'later'; break }
            Start-Sleep 2
        }
    }
    'list' {
        if (Test-Alive) { 'the runner is at work' } else { 'dead' }
        foreach ($job in Get-ChildItem "$data/running", "$data/queue" -Directory) {
            $order, $arrival, $its = $job.Name -split '-', 3
            "$($job.Parent.Name)  $its  $(if ($order -eq '0') { 'priority  ' })$((Get-Content -LiteralPath "$($job.FullName)/job.json" -Raw -ErrorAction Ignore | ConvertFrom-Json).title)" # None: it moved on just now.
        }
    }
    'cancel' {
        $job = Find-Job
        if (-not $job) { 'unknown'; break }
        if ($job.Parent.Name -ne 'queue') { $job.Parent.Name; break }
        try {
            Save-Result $job.FullName ([ordered]@{ status = 'cancelled'; reason = 'cancelled before it ran' })
            [IO.Directory]::Move($job.FullName, "$data/done/$($job.Name)")
            'cancelled'
        }
        catch { if (Test-Path $job.FullName) { throw }; 'running' } # Not there any more: the runner was first.
    }
    default { throw "no such verb: $Do" }
}
