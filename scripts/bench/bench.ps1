# bench: lets the bench PC run a folder, and brings the result back; `bench help` says all that is needed to use it.
# The bench PC is the entry `bench` of the user's own SSH settings; its side of the work is runner.ps1.
# For trials without it (test-bench.ps1): BENCH_TRIAL names a local folder that stands for C:\bench there, with runner.ps1 and settings.json in it.
$ErrorActionPreference = 'Stop'
$help = @'
bench submit <folder> [--priority] [--filter <names>]   sends the job, prints its number, returns
bench run    <folder> [--priority] [--filter <names>]   submit, then wait
bench wait   <number> [--to <folder>] [--minutes <n>]   waits (120 minutes at most without --minutes), fetches the result into
                                                        <folder>/out-<number> (the current folder without --to), prints its summary.txt
bench list                                              what runs, what waits, whether the PC answers
bench cancel <number>                                   takes a waiting job out; a running one ends by itself or at its limit

Exit: 0 measured (or done), 1 the job failed, 2 wrong use, 3 not measured yet: the time is over, or the PC does not answer.
After 3, where a number was printed: bench wait <number>. Where none was, the same command again: a job that arrived is not sent twice.

A job is a folder with run.ps1 in it, PowerShell 7, started in a copy of that folder on the bench PC. It reads only its own folder, writes only
out/, puts what is worth reading into out/summary.txt, and ends with 0. Its text output is kept as out/output.log. One job runs at a time.
Beside it, job.json may say: "title" (for the list), "minutes" (its limit: 15 without it, 30 at most), "cases" (the names of its measurements).
--filter chooses among the cases, with * and commas ("Hello,Mile*"); each part must meet one. run.ps1 finds in its job.json "names", the cases
that were met (all without a filter), and "filter", the text as it was given; in settings.json "cpu", the core to measure on, which it takes itself.
.NET programs run by `dotnet <dll>`; there is no compiler and no SDK. Only landing windows use --priority.
'@

function Stop-Bench([int] $code, [string] $text) { [Console]::Error.WriteLine("bench: $text"); exit $code }
trap { Stop-Bench 2 "$_" } # What no function below expects, such as a folder for --to that is not there.
$form = '^\d{4}-\d{6}-[0-9a-f]{4}$'
function Assert-Number([string] $number) { if ($number -notmatch $form) { Stop-Bench 2 "'$number' is no number of a job" } }

# One process with a time limit; its lines. It throws where the process fails or stands still.
function Invoke-Native([string] $exe, [string[]] $words, [int] $seconds, [string] $text) {
    $start = [Diagnostics.ProcessStartInfo]@{ FileName = $exe; UseShellExecute = $false; RedirectStandardInput = $true; RedirectStandardOutput = $true; RedirectStandardError = $true }
    $words | ForEach-Object { $start.ArgumentList.Add($_) }
    $process = [Diagnostics.Process]::Start($start)
    $output, $errors = $process.StandardOutput.ReadToEndAsync(), $process.StandardError.ReadToEndAsync()
    try { $process.StandardInput.Write($text); $process.StandardInput.Close() } catch [IO.IOException] { } # It ended before it read; its exit says so.
    if (-not $process.WaitForExit($seconds * 1000)) { $process.Kill($true); throw "no answer within $seconds seconds" }
    if ($process.ExitCode) { throw "exit $($process.ExitCode): $($errors.Result.Trim())" }
    $output.Result -split '\r?\n' | Where-Object { $_ }
}

# The way there, the one place that knows it: a verb of runner.ps1 (`ask`), or a folder copied (`copy`), where `there:` is the data folder of the bench PC.
$ssh = "$env:SystemRoot\System32\OpenSSH" # Windows' own; Git's scp takes C: for the name of a PC.
$options = 'BatchMode=yes', 'ConnectTimeout=10', 'ServerAliveInterval=30' | ForEach-Object { '-o', $_ }
function Invoke-There([string] $what, [string[]] $words, [int] $seconds, [string] $text) {
    if ($env:BENCH_TRIAL) {
        if ($what -eq 'copy') { Copy-Item ($words[0] -replace '^there:', "$env:BENCH_TRIAL/data/") ($words[1] -replace '^there:', "$env:BENCH_TRIAL/data/") -Recurse -Force }
        else { Invoke-Native ([Environment]::ProcessPath) (@('-NoProfile', '-File', "$env:BENCH_TRIAL/runner.ps1") + $words) $seconds $text }
    }
    elseif ($what -eq 'copy') { Invoke-Native "$ssh\scp.exe" (@('-r') + $options + ($words -replace '\\', '/' -replace '^there:', 'bench:/C:/bench/data/')) $seconds }
    else { Invoke-Native "$ssh\ssh.exe" ($options + 'bench' + "C:\bench\pwsh\pwsh.exe -NoProfile -ExecutionPolicy Bypass -File C:\bench\runner.ps1 $words") $seconds $text }
}

function Submit-Job([string] $folder, [bool] $first, [string] $filter) {
    if (-not $folder -or -not (Test-Path -LiteralPath "$folder/run.ps1")) { Stop-Bench 2 "no run.ps1 in '$folder'" }
    $folder = (Resolve-Path -LiteralPath $folder).ProviderPath
    $job = if (Test-Path -LiteralPath "$folder/job.json") { Get-Content -LiteralPath "$folder/job.json" -Raw | ConvertFrom-Json -AsHashtable } else { [ordered]@{} }
    $job.minutes ??= 15
    if ($job.minutes -gt 30) { Stop-Bench 2 "a job may take 30 minutes at most, not $($job.minutes)" }
    $job.filter = $filter
    if ($job.cases) {
        $parts = @($filter ? ($filter -split ',').Trim() : '*')
        foreach ($part in $parts) { if (-not ($job.cases -like $part)) { Stop-Bench 2 "'$part' meets none of this job's names: $($job.cases -join ', ')" } }
        $job.names = @($job.cases | Where-Object { $name = $_; $parts.Where({ $name -like $_ }) })
    }

    $job.files, $paths = [ordered]@{}, @{}
    foreach ($file in Get-ChildItem -LiteralPath $folder -File -Recurse -Force | Sort-Object FullName) {
        $name = [IO.Path]::GetRelativePath($folder, $file.FullName).Replace('\', '/')
        if ($name -in 'job.json', '.bench-number' -or $name -like 'out/*') { continue }
        $job.files[$name] = (Get-FileHash -LiteralPath $file.FullName).Hash
        $paths[$job.files[$name]] = $file.FullName
    }

    # The number is made before anything is sent and stays in the folder until the queue has the job, so the same submit repeated finds it there.
    $text = $job | ConvertTo-Json -Depth 9 -EscapeHandling EscapeNonAscii
    $order = $first ? 0 : 1
    $mark = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$order$text")))
    $pending = "$folder/.bench-number"
    $number, $its = (Get-Content -LiteralPath $pending -ErrorAction Ignore) -split ' '
    if ($its -ne $mark -or $number -notmatch $form) {
        $number = '{0:MMdd-HHmmss}-{1:x4}' -f (Get-Date), (Get-Random -Maximum 65536)
        "$number $mark" | Set-Content -LiteralPath $pending
    }

    $temporary = [IO.Directory]::CreateTempSubdirectory('bench-').FullName # What is sent, each file under its hash.
    try {
        foreach ($try in 1..3) {
            $missing = @(Invoke-There ask 'submit', $number, $order 180 $text)
            if ($missing[-1] -eq 'queued') { Remove-Item -LiteralPath $pending; return $number }
            if ($missing[-1] -eq 'dead') { Stop-Bench 3 'the runner on the bench PC gives no sign of life; nothing is queued' }
            $stage = [IO.Directory]::CreateDirectory("$temporary/$try/$number").FullName
            foreach ($hash in $missing) { Copy-Item -LiteralPath $paths[$hash] "$stage/$hash" }
            $null = Invoke-There copy $stage, 'there:incoming' 600
        }
        Stop-Bench 3 'the files do not arrive whole; nothing is queued'
    }
    catch { Stop-Bench 3 "the bench PC does not answer; repeat the same command later: $_" }
    finally { [IO.Directory]::Delete($temporary, $true) }
}

function Wait-Job([string] $number, [string] $to, [double] $minutes) {
    Assert-Number $number
    $place = Join-Path (Resolve-Path -LiteralPath $to).ProviderPath "out-$number"
    $end, $answered = [datetime]::UtcNow.AddMinutes($minutes), [datetime]::UtcNow
    while (-not (Test-Path -LiteralPath $place)) {
        $left = [int][Math]::Max(0, ($end - [datetime]::UtcNow).TotalSeconds)
        try {
            $answer = Invoke-There ask 'wait', $number, $left ($left + 60)
            $answered = [datetime]::UtcNow
            if ($answer -like 'done *') {
                # Fetched under another name and renamed, so nobody finds half of it. The runner's two files go beside what the job wrote.
                $part = "$place.part$PID"
                Remove-Item $part -Recurse -ErrorAction Ignore
                $null = Invoke-There copy "there:$($answer -replace ' ', '/')", $part 600
                [void][IO.Directory]::CreateDirectory("$part/out") # A cancelled job has none.
                Move-Item "$part/job.json", "$part/result.json" "$part/out" -Force
                [IO.Directory]::Move("$part/out", $place)
                Remove-Item $part -Recurse
            }
        }
        catch {
            # A line that broke is taken up again; two minutes without an answer end it.
            if ([datetime]::UtcNow -gt $answered.AddMinutes(2) -or [datetime]::UtcNow -gt $end) { Stop-Bench 3 "the bench PC does not answer; repeat 'bench wait $number' later: $_" }
            Start-Sleep 5
            continue
        }
        switch ($answer) {
            'unknown' { Stop-Bench 2 "the bench PC knows no job $number" }
            'dead' { Stop-Bench 3 "the runner on the bench PC gives no sign of life; repeat 'bench wait $number' later" }
            'later' { Stop-Bench 3 "not measured yet; repeat 'bench wait $number' later" }
        }
    }
    Get-Content -LiteralPath "$place/summary.txt" -ErrorAction Ignore
    $result = Get-Content -LiteralPath "$place/result.json" -Raw | ConvertFrom-Json
    if ($result.status -eq 'measured') { exit 0 }
    Get-Content -LiteralPath "$place/output.log" -Tail 15 -ErrorAction Ignore | ForEach-Object { [Console]::Error.WriteLine($_) }
    Stop-Bench 1 "job $number $($result.status): $($result.reason)"
}

# By hand, not by param(): PowerShell's own parameters begin with one dash.
$words, $flags = @(), @{ to = '.'; minutes = 120; filter = ''; priority = $false }
$given = @($args | ForEach-Object { $_ -join ',' })
for ($i = 0; $i -lt $given.Count; $i++) {
    if ($given[$i] -eq '--priority') { $flags.priority = $true }
    elseif ($given[$i] -in '--to', '--minutes', '--filter' -and $i + 1 -lt $given.Count) { $flags[$given[$i].Substring(2)] = $given[$i + 1]; $i++ }
    elseif ($given[$i] -like '--*') { Stop-Bench 2 "wrong use at $($given[$i]); see 'bench help'" }
    else { $words += $given[$i] }
}
switch ($words[0]) {
    { $_ -in 'submit', 'run' } {
        $number = Submit-Job $words[1] $flags.priority $flags.filter
        $number
        if ($words[0] -eq 'run') { Wait-Job $number $flags.to $flags.minutes }
    }
    'wait' { Wait-Job $words[1] $flags.to $flags.minutes }
    { $_ -in 'list', 'cancel' } {
        if ($words[0] -eq 'cancel') { Assert-Number $words[1] }
        try { $answer = @(Invoke-There ask $words 60) } catch { Stop-Bench 3 "the bench PC does not answer: $_" }
        $answer -replace '^dead$', 'the runner gives no sign of life'
        if ($answer[0] -eq 'dead') { exit 3 }
        if ($words[0] -eq 'cancel' -and $answer[0] -ne 'cancelled') { Stop-Bench 2 "job $($words[1]) is not waiting: $answer" }
    }
    'help' { $help }
    default { [Console]::Error.WriteLine($help); exit 2 }
}
exit 0
