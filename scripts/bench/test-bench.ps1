# Trials of bench.ps1, runner.ps1 and compile-time.ps1 on one PC, without the bench PC: a new folder below temp/ stands for it (BENCH_TRIAL), and
# small scripts stand for the jobs and for the measuring program. Each line says what is expected; exit 1 where one does not hold. About a minute on a free PC, two
# on a busy one. It runs where compile-time.ps1 does, on the main PC.
$ErrorActionPreference = 'Stop'
$trial = [IO.Path]::GetFullPath("$PSScriptRoot/../../temp/bench-trial-$(Get-Date -Format HHmmss)")
$data, $bench = "$trial/data", "$PSScriptRoot/bench.ps1"
$failures, $clock = 0, [Diagnostics.Stopwatch]::StartNew()
function Assert-Trial([string] $expected, [bool] $holds) {
    '{0} {1,4:F0} s  {2}' -f ($holds ? 'ok    ' : 'FAILED'), $clock.Elapsed.TotalSeconds, $expected
    if (-not $holds) { $script:failures++ }
}
function New-Job([string] $name, [string] $script, [hashtable] $settings) {
    $null = New-Item -ItemType Directory "$trial/$name"
    Set-Content "$trial/$name/run.ps1" $script
    if ($settings) { $settings | ConvertTo-Json | Set-Content "$trial/$name/job.json" }
    "$trial/$name"
}
function Start-Runner { Start-Process ([Environment]::ProcessPath) '-NoProfile', '-File', "$trial/runner.ps1" -PassThru -WindowStyle Hidden }
function Stop-Runner { $runner.Kill(); $runner.WaitForExit() } # That one process alone, as when it dies by itself.
function Wait-Until([scriptblock] $condition) { foreach ($i in 1..150) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 100 }; $false }
function Get-Result([string] $number) { Get-Content "$data/done/*-$number/result.json" -Raw | ConvertFrom-Json }
function Get-Waiting { @(Get-ChildItem "$data/queue", "$data/running").Count }
function Test-Process([int] $id) { [bool](Get-Process -Id $id -ErrorAction Ignore) }

$null = New-Item -ItemType Directory $trial
Copy-Item "$PSScriptRoot/runner.ps1" $trial
'{ "cpu": 0, "void": 1.25 }' | Set-Content "$trial/settings.json"
$runner = $null
try {
    '--- the queue'
    $quick = New-Job 'quick' 'Set-Content out/summary.txt "measured"' @{ title = 'quick'; cases = 'Hello', 'Milestone26', 'Interpolation' }
    $env:BENCH_TRIAL = "$trial/nowhere"
    & $bench submit $quick; Assert-Trial 'no PC: submit ends with 3' ($LASTEXITCODE -eq 3)
    $env:BENCH_TRIAL = $trial
    & $bench submit $quick; Assert-Trial 'no runner at work: submit ends with 3 and nothing is queued' ($LASTEXITCODE -eq 3 -and (Get-Waiting) -eq 0)
    & $bench list; Assert-Trial 'no runner at work: list says so and ends with 3' ($LASTEXITCODE -eq 3)

    Set-Content "$data/alive" 'a runner is said to be at work, so that jobs gather'
    $first, $second, $gone = 1..3 | ForEach-Object { & $bench submit $quick }
    $priority = & "$PSScriptRoot/bench.cmd" submit $quick --priority --filter 'Hello,mile*'
    & $bench cancel $gone; Assert-Trial 'cancel of a waiting job ends with 0' ($LASTEXITCODE -eq 0)
    & $bench submit $quick --filter 'Hello,Mode*'; Assert-Trial 'a filter with a part that meets nothing: 2, and nothing more is queued' ($LASTEXITCODE -eq 2 -and (Get-Waiting) -eq 3)
    & $bench wait $first --minutes 0; Assert-Trial 'wait ends with 3 when its time is over' ($LASTEXITCODE -eq 3)
    $runner = Start-Runner
    & $bench wait $second --to $trial; Assert-Trial 'wait on the last ends with 0 and brings summary.txt' ($LASTEXITCODE -eq 0 -and (Test-Path "$trial/out-$second/summary.txt"))
    $order = $priority, $first, $second | Sort-Object { (Get-Result $_).started }
    Assert-Trial 'the priority job ran first, then the oldest' ("$order" -eq "$priority $first $second")
    Assert-Trial 'the filter reached the job as the names it met' ("$((Get-Content "$data/done/*-$priority/job.json" -Raw | ConvertFrom-Json).names)" -eq 'Hello Milestone26')
    & $bench wait $gone --to $trial; Assert-Trial 'wait on the cancelled job ends with 1' ($LASTEXITCODE -eq 1)
    $before = $clock.Elapsed.TotalSeconds
    & $bench wait $first --to $trial; Assert-Trial 'wait after the end returns at once with 0' ($LASTEXITCODE -eq 0 -and $clock.Elapsed.TotalSeconds - $before -lt 5)
    & $bench wait 0101-000000-0000 --to $trial; Assert-Trial 'wait on an unknown number ends with 2' ($LASTEXITCODE -eq 2)
    $other = Start-Runner
    Assert-Trial 'a second runner ends at once, the first goes on' ($other.WaitForExit(10000) -and -not $runner.HasExited)

    $ends = foreach ($i in 1..5) {
        $number = & $bench submit $quick
        $null = & $bench cancel $number
        [pscustomobject]@{ number = $number; cancelled = $LASTEXITCODE -eq 0 }
    }
    $null = Wait-Until { (Get-Waiting) -eq 0 }
    $wrong = $ends | Where-Object { @(Get-Item "$data/done/*-$($_.number)").Count -ne 1 -or (Get-Result $_.number).status -ne ($_.cancelled ? 'cancelled' : 'measured') }
    Assert-Trial "cancel against the runner: each of 5 lies in done/ once, as cancel said ($(@($ends | Where-Object cancelled).Count) cancelled)" (-not $wrong)

    '--- the way there'
    $files = New-Job 'files' 'Set-Content out/summary.txt (Get-Content big.txt).Length'
    Set-Content "$files/big.txt" ('x' * 100000)
    $big, $script = (Get-FileHash "$files/big.txt").Hash, (Get-FileHash "$files/run.ps1").Hash
    Rename-Item "$data/incoming" 'incoming-away'; Set-Content "$data/incoming" 'a file here breaks the copy'
    & $bench submit $files; Assert-Trial 'a line that breaks: 3, and nothing is queued' ($LASTEXITCODE -eq 3 -and (Get-Waiting) -eq 0)
    $line = Get-Content "$files/.bench-number"
    $number = $line.Split(' ')[0]
    Remove-Item "$data/incoming"; Rename-Item "$data/incoming-away" 'incoming'
    $null = New-Item -ItemType Directory "$data/incoming/$number"
    Copy-Item "$files/run.ps1" "$data/incoming/$number/$script"
    Set-Content "$data/incoming/$number/$big" 'half of it'
    $again = & $bench submit $files
    & $bench wait $again --to $trial; Assert-Trial 'the same submit repeated keeps its number, and the half file is sent again' ($LASTEXITCODE -eq 0 -and $again -eq $number -and (Get-FileHash "$data/files/$big").Hash -eq $big)
    Set-Content "$files/.bench-number" $line
    $again = & $bench submit $files
    Assert-Trial 'the answer was lost: submit repeated finds its job and queues none' ($again -eq $number -and (Get-Waiting) -eq 0 -and @(Get-Item "$data/done/*-$number").Count -eq 1)
    Set-Content "$data/files/$big" 'damaged'
    & $bench run $files --to $trial; Assert-Trial 'a damaged stored file: the job fails, and the file is deleted' ($LASTEXITCODE -eq 1 -and -not (Test-Path "$data/files/$big"))
    & $bench run $files --to $trial; Assert-Trial 'the next submit sends it again' ($LASTEXITCODE -eq 0)

    '--- a job that ends badly'
    $child = 'Start-Process pwsh "-NoProfile", "-Command", "Start-Sleep 300" -PassThru -WindowStyle Hidden | ForEach-Object Id | Set-Content out/child.txt; '
    $old = New-Item "$data/files/unused"; $old.LastWriteTime = (Get-Date).AddDays(-15)
    $number = @(& $bench run (New-Job 'child' ($child + 'Set-Content out/summary.txt "done"')) --to $trial)[0]
    Assert-Trial 'a child that a job leaves behind ends with the job' ($LASTEXITCODE -eq 0 -and -not (Test-Process (Get-Content "$trial/out-$number/child.txt")))
    Assert-Trial 'a file unused for 15 days is gone, one in use is not' (-not (Test-Path $old) -and (Test-Path "$data/files/$big"))
    $number = @(& $bench run (New-Job 'hang' ($child + 'Start-Sleep 300') @{ minutes = 0.05 }) --to $trial)[0]
    Assert-Trial 'a job that hangs fails at its limit, its child ends too' ($LASTEXITCODE -eq 1 -and (Get-Result $number).reason -like '*limit*' -and -not (Test-Process (Get-Content "$trial/out-$number/child.txt")))

    $slow = New-Job 'slow' 'if (Test-Path out/pid.txt) { throw "an old out/" }; Set-Content out/pid.txt $PID; Start-Sleep 3; Set-Content out/summary.txt "whole"'
    $waits = foreach ($kills in 1, 2) {
        $number = & $bench submit $slow
        $id = 0
        foreach ($i in 1..$kills) {
            $null = Wait-Until { $now = Get-Content "$data/running/*-$number/out/pid.txt" -ErrorAction Ignore; $now -and $now -ne $id }
            $id = Get-Content "$data/running/*-$number/out/pid.txt"
            Stop-Runner
            Assert-Trial "the runner dies, time $i of ${kills}: the job's process ends with it" (Wait-Until { -not (Test-Process $id) })
            $runner = Start-Runner
        }
        & $bench wait $number --to $trial
        $LASTEXITCODE
    }
    $waits | Where-Object { $_ -is [string] }
    Assert-Trial 'after one such stop the job runs once more and is measured, after two it fails' ("$($waits | Where-Object { $_ -is [int] })" -eq '0 1')

    '--- compile-time.ps1, with a program that prints rows at once in the place of CompareCost.dll'
    $commits = git -C $PSScriptRoot rev-list --max-count 9 HEAD
    $harness = "$(Split-Path (git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir))/artifacts/teamwork/rp8-harness/out"
    $null = New-Item -ItemType Directory "$trial/dotnet", "$trial/jobs"
    '@type "%~dp0%3.txt"' | Set-Content "$trial/dotnet/dotnet.cmd" # Its third word is the side: a, b, or c for A'.
    function Set-Rows([string] $sides, [double] $slow = 100, [string] $flag = 'True', [string] $only = '*') {
        foreach ($side in $sides.ToCharArray()) {
            'Hello', 'Milestone26', 'Interpolation' | ForEach-Object {
                $time = $_ -like $only ? $slow : 100
                "$side`t$_`tcomplete=$flag`tverified=True`tgenerated=True`t$(('cold', 'warm' | ForEach-Object { "${_}Bind=$time`t${_}Analyze=$time`t${_}Generate=$time" }) -join "`t")`tcoldBytes=1000`twarmBytes=0"
            } | Set-Content "$trial/dotnet/$side.txt"
        }
    }
    function New-Pair([int] $back) {
        $a, $b = $commits[$back], $commits[0]
        $folder = "$trial/jobs/$($a.Substring(0, 9))-$($b.Substring(0, 9))"
        $null = New-Item -ItemType Directory "$folder/a", "$folder/b", "$folder/texts-a", "$folder/texts-b"
        $a, $b = foreach ($side in @('a', $a), @('b', $b)) { Set-Content "$folder/$($side[0])/Kimi.dll" $side[1]; @{ commit = $side[1]; kimi = (Get-FileHash "$folder/$($side[0])/Kimi.dll").Hash } }
        Copy-Item "$harness/CompareCost.dll", "$harness/HARNESS-VERSION.txt" $folder
        'Hello', 'Milestone26', 'Interpolation' | ForEach-Object { Set-Content "$folder/texts-a/$_.kimi", "$folder/texts-b/$_.kimi" $_ }
        Copy-Item "$PSScriptRoot/compile-time-job.ps1" "$folder/run.ps1"
        @{ title = "trial $back"; cases = 'Hello', 'Milestone26', 'Interpolation'; minutes = 30; rounds = 4; a = $a; b = $b } | ConvertTo-Json | Set-Content "$folder/job.json"
        $folder
    }
    function Invoke-CompileTime { $script:said = @(& ([Environment]::ProcessPath) -NoProfile -File "$PSScriptRoot/compile-time.ps1" @args); $said | ForEach-Object { "        $_" } }
    function Measure-Pair([int] $back) { Invoke-CompileTime measure $commits[$back] $commits[0] }
    function Get-Readings([int] $back) { Get-ChildItem "$trial/pairs/$($commits[$back].Substring(0, 9))-$($commits[0].Substring(0, 9))" -Directory }

    Set-Rows 'abc'
    $folder = New-Pair 1
    Measure-Pair 1; Assert-Trial 'no machine is accepted yet: not read' ($LASTEXITCODE -eq 3 -and $said[-1] -like 'not read: no machine is accepted*')
    $number = (Get-Readings 1).Name
    Invoke-CompileTime read --job $number; Assert-Trial 'read --job judges it alone: within, and names the machine' ($LASTEXITCODE -eq 0 -and $said[-1] -eq 'within')
    Set-Content "$trial/pairs/accepted.txt" $said[1]
    Measure-Pair 1; Assert-Trial 'its machine accepted, the reading counts: within, and no other job' ($LASTEXITCODE -eq 0 -and @(Get-Readings 1).Count -eq 1)
    $number = @(& $bench run $folder --filter 'Mile*' --to $trial)[0]
    Invoke-CompileTime read --job $number; Assert-Trial 'a filtered reading: not read, partial' ($LASTEXITCODE -eq 3 -and $said[-1] -eq 'not read: partial: Milestone26')

    $null = New-Pair 2; Set-Rows 'b' 110
    Measure-Pair 2; Assert-Trial 'a rise of 10 %: BEYOND, from two readings' ($LASTEXITCODE -eq 1 -and $said[-1] -like 'BEYOND: *' -and @(Get-Readings 2).Count -eq 2)
    $null = New-Pair 7; Set-Rows 'b' 110 -only 'Interpolation'
    Measure-Pair 7; Assert-Trial 'a rise of Interpolation alone, in both jobs: BEYOND' ($LASTEXITCODE -eq 1 -and $said[-1] -like 'BEYOND: Interpolation*' -and @(Get-Readings 7).Count -eq 2)
    $number = @(& $bench run (New-Pair 8) --to $trial)[0]; Invoke-CompileTime read --job $number; Set-Rows 'c' 150
    Measure-Pair 8; Assert-Trial 'BEYOND once, then VOID: not read' ($LASTEXITCODE -eq 3 -and $said[-1] -like 'not read: BEYOND once*')
    $null = New-Pair 3; Set-Rows 'b'; Set-Rows 'c' 110
    Measure-Pair 3; Assert-Trial 'a noisy PC: not read, never within' ($LASTEXITCODE -eq 3 -and $said[-1] -like 'not read: too noisy*')
    $null = New-Pair 4; Set-Rows 'c' 150
    Measure-Pair 4; Assert-Trial 'A and its copy differ by half: not read, VOID' ($LASTEXITCODE -eq 3 -and $said[-1] -like 'not read: VOID*')
    $null = New-Pair 5; Set-Rows 'c'; Set-Rows 'b' -flag 'False'
    Measure-Pair 5; Assert-Trial 'a program that did not compile: not read' ($LASTEXITCODE -eq 3 -and $said[-1] -like 'not read: Hello complete*')

    Stop-Runner
    '{ "cpu": 0, "void": 1.26 }' | Set-Content "$trial/settings.json"
    $runner = Start-Runner
    $null = New-Pair 6; Set-Rows 'b'
    Measure-Pair 6
    Assert-Trial 'a changed machine: three null jobs within, it is accepted, and the job again gives the verdict' ($LASTEXITCODE -eq 0 -and @(Get-Content "$trial/pairs/accepted.txt").Count -eq 2 -and
        @(Get-ChildItem "$trial/pairs/$($commits[6].Substring(0, 9))-$($commits[6].Substring(0, 9))" -Directory).Count -eq 3 -and @(Get-Readings 6).Count -eq 2)
}
finally {
    if ($runner -and -not $runner.HasExited) { Stop-Runner }
    $env:BENCH_TRIAL = $null
}
"$failures failed"
exit [int]($failures -gt 0)
