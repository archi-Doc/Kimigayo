# The compile time of two compilers, as a job of `bench`: compile-time.ps1 puts this file into the job's folder as run.ps1.
# Measured by CompareCost.dll: Bind, Analyze and Generate, cold and warm, for each program, by a/, b/ and a copy of a/ (A'), all three in every round
# and in turning order. The core and the limit for VOID are the PC's own (settings.json); the limit of time is the runner's. The same measurement as
# rp8_window_timing.ps1's, and its files: rp8_window_verdict.py reads out/rows.log and out/summary.txt.
$ErrorActionPreference = 'Stop'
$job = Get-Content job.json -Raw | ConvertFrom-Json
$settings = Get-Content settings.json -Raw | ConvertFrom-Json
$rows, $summary = 'out/rows.log', 'out/summary.txt'
$sides = 'a', 'b', 'c'
Copy-Item a c -Recurse

function Assert-Compilers {
    foreach ($side in $sides) {
        $commit = $side -eq 'b' ? $job.b : $job.a
        if ((Get-FileHash "$side/Kimi.dll").Hash -ne $commit.kimi) { throw "$side/Kimi.dll is not the compiler of $($commit.commit)" }
    }
}

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    $middle = [int][Math]::Floor($sorted.Count / 2)
    $sorted.Count % 2 ? $sorted[$middle] : ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

Assert-Compilers
$env:KIMI_CPU, $env:DOTNET_TieredCompilation, $env:DOTNET_gcConcurrent = $settings.cpu, 0, 0
foreach ($round in 1..$job.rounds) {
    foreach ($offset in 0..2) {
        $side = $sides[($round + $offset) % 3]
        $texts = $job.names | ForEach-Object { "texts-$($side -eq 'b' ? 'b' : 'a')/$_.kimi" }
        dotnet CompareCost.dll $side $side 40 8 @texts 2>&1 | Add-Content $rows
        if ($LASTEXITCODE) { throw "CompareCost ended with $LASTEXITCODE on $side, round ${round}: $(Get-Content $rows -Tail 1)" }
    }

    # A and A' are one compiler, so a spread of their warm Bind of Milestone26 is another load on the PC.
    $same = Get-Content $rows | Select-String "^[ac]`tMilestone26`t.*`twarmBind=([0-9.]+)" | ForEach-Object { [double]$_.Matches[0].Groups[1].Value } | Measure-Object -Maximum -Minimum
    if ($same.Count) {
        $spread = $same.Maximum / $same.Minimum
        '{0:HH:mm:ss} round {1}: spread of A and A'' {2:F3}' -f (Get-Date), $round, $spread
        if ($spread -gt $settings.void) { 'VOID: two copies of one compiler differ by {0:F3} (over {1}): the PC is not quiet' -f $spread, $settings.void | Tee-Object $summary; exit 7 }
    }
}
Assert-Compilers

$parsed = foreach ($line in Get-Content $rows) {
    $who, $program, $fields = $line -split "`t"
    if ($fields.Count -lt 11) { continue }
    $row = @{ Who = $who; Program = $program }
    foreach ($field in $fields) { $name, $value = $field -split '=', 2; $row[$name] = $value }
    [pscustomobject]$row
}
$read = ($parsed | Group-Object Who, Program | Measure-Object Count -Minimum).Minimum
$harness = "$(Get-Content HARNESS-VERSION.txt -TotalCount 1), CompareCost.dll SHA-256 $((Get-FileHash CompareCost.dll).Hash.Substring(0, 16))"
& {
    "Compile cost, A $($job.a.commit.Substring(0, 9)), B $($job.b.commit.Substring(0, 9)), A' a copy of A, $read rounds, CPU $($settings.cpu), tiering off, harness $harness. Microseconds; medians over rounds."
    foreach ($program in $job.names) {
        $its = $parsed | Where-Object Program -eq $program
        "$program complete/verified/generated: $(($its | ForEach-Object { "$($_.complete)/$($_.verified)/$($_.generated)" } | Sort-Object -Unique) -join ', ')"
        foreach ($column in 'coldBind', 'coldAnalyze', 'coldGenerate', 'warmBind', 'warmAnalyze', 'warmGenerate') {
            $a, $b, $c = foreach ($side in $sides) { Get-Median ($its | Where-Object Who -eq $side).$column }
            '{0,-12} {1,-13} A {2,10:F1}  B {3,10:F1}  A'' {4,10:F1}  B/A {5:F3}  B/A'' {6:F3}  A''/A {7:F3}' -f $program, $column, $a, $b, $c, ($b / $a), ($b / $c), ($c / $a)
        }
        foreach ($side in $sides) {
            $last = @($its | Where-Object Who -eq $side)[-1]
            '{0,-12} bytes {1}: cold {2}, warm {3}' -f $program, $side, $last.coldBytes, $last.warmBytes
        }
    }
} | Set-Content $summary
exit 0
