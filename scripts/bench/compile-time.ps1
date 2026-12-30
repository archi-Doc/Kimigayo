# compile-time: the compile time of commit B against commit A, measured on the bench PC (bench.ps1) by today's harness and judged by today's rule.
#   make <A> <B>          prints the job's folder, and builds the two compilers where it does not stand yet (rp8_window.sh prepare)
#   read <A> <B>          the verdict from all clean readings of the pair; read --job <number> judges one job alone, as the null jobs need it
#   measure <A> <B>       all of it: what the pair has already, else a job; a second one after a first BEYOND
# After <A> <B>, make and measure take [<texts of A> [<texts of B>]]: folders with Hello, Milestone26 and Interpolation.kimi, for commits that do not
# read today's notation; one folder is for both. A folder that stands (temp/bench-jobs/<A>-<B>) is taken as it is: delete it to have it made anew.
# The verdict is the last line, one of `within` (exit 0), `BEYOND: ...` (1) and `not read: <why>` (3); 2 is wrong use.
# It works on the main PC alone: the harness, the verdict script and the readings lie in the main checkout's artifacts/.
$ErrorActionPreference = 'Stop'
$main = Split-Path (git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir)
$tools, $harness, $texts = "$main/artifacts/board/tools", "$main/artifacts/teamwork/rp8-harness/out", "$main/artifacts/verify/r7-d0/src"
# <A>-<B>/<number>/: every reading; accepted.txt: the machines whose readings count, a line for each. In a trial (bench.ps1) both lie in its folder.
$pairs = $env:BENCH_TRIAL ? "$env:BENCH_TRIAL/pairs" : "$main/artifacts/benchmarks/pairs"
$folders = $env:BENCH_TRIAL ? "$env:BENCH_TRIAL/jobs" : "$main/temp/bench-jobs"
$accepted = "$pairs/accepted.txt"
$bench = "$PSScriptRoot/bench.ps1"

function Stop-Reading([int] $code, [string] $text) { [Console]::WriteLine($text); exit $code }
function Complete-Reading([string] $verdict) { Stop-Reading ($verdict -eq 'within' ? 0 : $verdict -like 'BEYOND*' ? 1 : 3) $verdict }
trap { Stop-Reading 3 "not read: $_" }
function Read-Json([string] $path) { Get-Content -LiteralPath $path -Raw | ConvertFrom-Json }
function Get-Pair([string] $a, [string] $b) { "$($a.Substring(0, 9))-$($b.Substring(0, 9))" }
function Resolve-Commit([string] $name) {
    $commit = git -C $main rev-parse --verify --quiet "$name^{commit}"
    if (-not $commit) { Stop-Reading 2 "no commit '$name'; use: make|read|measure <A> <B>, or read --job <number>" }
    $commit
}

# $a and $b: the commit and the SHA-256 of its Kimi.dll. job.json comes last: a folder that has it is whole.
function Save-Folder([string] $folder, $a, [string] $fromA, [string[]] $textsA, $b, [string] $fromB, [string[]] $textsB) {
    Remove-Item $folder -Recurse -ErrorAction Ignore
    $null = New-Item -ItemType Directory "$folder/a", "$folder/b", "$folder/texts-a", "$folder/texts-b"
    Copy-Item "$fromA/*.dll" "$folder/a"
    Copy-Item "$fromB/*.dll" "$folder/b"
    Copy-Item "$harness/CompareCost.dll", "$harness/CompareCost.deps.json", "$harness/CompareCost.runtimeconfig.json", "$harness/HARNESS-VERSION.txt" $folder
    Copy-Item $textsA "$folder/texts-a"
    Copy-Item $textsB "$folder/texts-b"
    $cases = 'Hello', 'Milestone26', 'Interpolation'
    foreach ($side in 'a', 'b') { foreach ($case in $cases) { if (-not (Test-Path "$folder/texts-$side/$case.kimi")) { throw "no $case.kimi for side $side" } } }
    Copy-Item "$PSScriptRoot/compile-time-job.ps1" "$folder/run.ps1"
    [ordered]@{ title = "compile time $(Get-Pair $a.commit $b.commit)"; cases = $cases; minutes = 30; rounds = 12; a = $a; b = $b } | ConvertTo-Json | Set-Content "$folder/job.json"
}

function Get-Folder([string] $a, [string] $b) {
    $folder = "$folders/$(Get-Pair $a $b)"
    if (Test-Path "$folder/job.json") { return $folder }
    if ($a -eq $b) {
        # A null job is one side of a folder that stands, taken twice: nothing is built for it.
        foreach ($other in Get-ChildItem "$folders/*/job.json" -ErrorAction Ignore) {
            $its = Read-Json $other
            $side = 'a', 'b' | Where-Object { $its.$_.commit -eq $a } | Select-Object -First 1
            if ($side) {
                $from = $its.$side, "$($other.Directory)/$side", "$($other.Directory)/texts-$side/*"
                Save-Folder $folder @from @from
                return $folder
            }
        }
    }

    # Worktrees of its own, another name each time, so no window's builds move under it.
    $env:RP8W_PREFIX = "bt$(Get-Date -Format MMddHHmmss)"
    $trees = 'a', 'b1' | ForEach-Object { "$main/temp/worktrees/$env:RP8W_PREFIX-$_" }
    try {
        & (Join-Path (git --exec-path) '../../../bin/bash.exe') "$tools/rp8_window.sh" prepare "bench-$env:RP8W_PREFIX" $a $b | ForEach-Object { [Console]::Error.WriteLine($_) }
        if ($LASTEXITCODE) { throw "rp8_window.sh prepare ended with $LASTEXITCODE" }
        $built = foreach ($i in 0, 1) {
            $commit, $dll = ($a, $b)[$i], "$($trees[$i])/src/Kimi/bin/Release/net*/Kimi.dll" # Its own framework: the two commits may differ in it.
            if ((Get-Item $dll).VersionInfo.ProductVersion -notlike "*+$commit") { throw "$dll is not of $commit" }
            [ordered]@{ commit = $commit; kimi = (Get-FileHash $dll).Hash }
        }
        $bin, $usual = 'src/Benchmark/bin/Release/net*', @("$texts/Hello.kimi", "$texts/Milestone26.kimi", "$($trees[1])/src/Benchmark/Kimi/Corpus/Interpolation.kimi")
        $forA, $forB = ($ownA ? "$ownA/*.kimi" : $usual), ($ownB ? "$ownB/*.kimi" : $ownA ? "$ownA/*.kimi" : $usual)
        Save-Folder $folder $built[0] "$($trees[0])/$bin" $forA $built[1] "$($trees[1])/$bin" $forB
    }
    finally {
        foreach ($tree in $trees | Where-Object { Test-Path $_ }) {
            # The link first and alone: a recursive delete through it empties the shared toolchain.
            if (Test-Path "$tree/toolchain") { cmd /c rmdir ("$tree/toolchain" -replace '/', '\') }
            if (Test-Path "$tree/toolchain") { [Console]::Error.WriteLine("$tree stays: its link to the toolchain cannot be removed") }
            else { git -C $main worktree remove --force $tree }
        }
    }
    $folder
}

# The folder of a job's result in the home of its pair, fetched where it is not there yet. None: the bench PC knows no such job.
function Get-Reading([string] $number) {
    if ($place = Get-Item "$pairs/*/$number" -ErrorAction Ignore) { return $place.FullName }
    $null = New-Item -ItemType Directory "$pairs/incoming" -Force
    $null = & $bench wait $number --to "$pairs/incoming"
    if ($LASTEXITCODE -eq 3) { Stop-Reading 3 "not read: no result of job $number yet" }
    if ($LASTEXITCODE -eq 2) { return }
    $job = Read-Json "$pairs/incoming/out-$number/job.json"
    $pairFolder = "$pairs/$(Get-Pair $job.a.commit $job.b.commit)"
    $null = New-Item -ItemType Directory $pairFolder -Force
    [IO.Directory]::Move("$pairs/incoming/out-$number", "$pairFolder/$number")
    "$pairFolder/$number"
}

# One result by itself: `why` it cannot be used, empty where it can, and the machine it came from, with the measuring files.
function Read-One([string] $place) {
    $job, $result = (Read-Json "$place/job.json"), (Read-Json "$place/result.json")
    $summary = "$(Get-Content -LiteralPath "$place/summary.txt" -Raw -ErrorAction Ignore)"
    $rounds = [int][regex]::Match($summary, "A' a copy of A, (\d+) rounds").Groups[1].Value
    $flags = @($summary -split '\r?\n') -match 'complete/verified/generated: ' -notmatch ': True/True/True$'
    $why = if ($summary -like 'VOID*') { $summary.Trim() }
    elseif ($result.status -ne 'measured') { "$($result.status): $($result.reason)" }
    elseif ($job.names.Count -lt $job.cases.Count) { "partial: $($job.names -join ', ')" }
    elseif ($rounds -lt $job.rounds) { "$rounds rounds of $($job.rounds)" }
    elseif ($flags) { $flags -join '; ' }
    $machine = "$($result.machine) | harness $($job.files.'CompareCost.dll'.Substring(0, 16)) | run.ps1 $($job.files.'run.ps1'.Substring(0, 16))"
    [pscustomobject]@{ place = $place; job = $job; why = "$why"; machine = $machine; accepted = $machine -in (Get-Content $accepted -ErrorAction Ignore) }
}

# The verdict of rp8_window_verdict.py, for several readings its pooled one; a `within` that could not have seen 3 % is none.
function Get-Verdict([object[]] $readings) {
    if ($readings.Count -eq 1) {
        # The file on the O2 part that the script asks for, as rp8_window.sh writes it where nothing of O2 was run.
        $place, $job = $readings[0].place, $readings[0].job
        $null = New-Item -ItemType Directory "$place/o2" -Force
        "# RP8 window bench O2 rows: A a $($job.a.commit), B b $($job.b.commit)`n`ncode: not run, the compile time alone" | Set-Content "$place/o2/summary.md"
        $lines = @(python -I -X utf8 "$tools/rp8_window_verdict.py" bench "$place/o2" - $place)
        $bounds = '(?:Milestone26|Interpolation) (?:warm|cold) ([\d.]+)(?=[,)])', ("$($lines -match '^Bind B/A')" -split 'null bound ')[-1]
    }
    else {
        $lines = @(python -I -X utf8 "$tools/rp8_window_verdict.py" pooled $readings.place)
        $bounds = '(?:Milestone26|Interpolation) (?:warm|cold) [\d.]+ \(null ([\d.]+)\)', "$lines"
    }
    $lines -match '^(Bind|Analyze|Bytes)' | ForEach-Object { [Console]::WriteLine("  $_") }
    $verdict = [regex]::Match("$($lines -match '^Bind (pooled )?verdict')", '\((?:\d+) (?:rounds|runs)\): (within|BEYOND: .*?(?= -> | \(named|$))').Groups[1].Value
    if ($verdict -like 'BEYOND*') { return $verdict }
    $worst = [regex]::Matches($bounds[1], $bounds[0]) | ForEach-Object { [double]$_.Groups[1].Value } | Measure-Object -Maximum
    if ($verdict -ne 'within' -or $worst.Count -ne 4) { 'not read: rp8_window_verdict.py gives no verdict' }
    elseif ($worst.Maximum -gt 1.03) { "not read: too noisy, the null bound of Milestone26 or Interpolation is $($worst.Maximum)" }
    else { 'within' }
}

function Read-Pair([string] $a, [string] $b) {
    $readings = @(Get-ChildItem "$pairs/$(Get-Pair $a $b)" -Directory -ErrorAction Ignore | Where-Object Name -match '^\d{4}-\d{6}-[0-9a-f]{4}$' | Sort-Object CreationTime | ForEach-Object { Read-One $_.FullName })
    foreach ($one in $readings) {
        if ($one.job.a.commit -ne $a -or $one.job.b.commit -ne $b) { $one.why = 'of other commits' }
        elseif (-not $one.why -and -not $one.accepted) { $one.why = 'from a machine that is not accepted' }
        [Console]::WriteLine("$(Split-Path -Leaf $one.place): $($one.why ? $one.why : 'clean')")
    }
    $clean = @($readings | Where-Object why -eq '')
    # What one machine read is judged together. Of two machines a BEYOND on either stands: a later `within` alone never clears it.
    # The newest reading speaks first, and its BEYOND stands: the pooled verdict judges Hello and Milestone26 alone, not Interpolation.
    $verdicts = @($clean | Group-Object machine | ForEach-Object {
        $newest = Get-Verdict $_.Group[-1]
        $newest -like 'BEYOND*' -or $_.Count -eq 1 ? $newest : (Get-Verdict $_.Group)
    })
    $verdict = @($verdicts -like 'BEYOND*') + @($verdicts -eq 'within') + $verdicts + "not read: $($readings ? $readings[-1].why : 'no job yet')" | Select-Object -First 1
    [pscustomobject]@{ verdict = $verdict; clean = $clean.Count }
}

# One job, sent and fetched. Its number stands beside the readings meanwhile, so that a later call finds it.
function Invoke-Job([string] $a, [string] $b) {
    $folder, $pairFolder = (Get-Folder $a $b), "$pairs/$(Get-Pair $a $b)"
    $number = & $bench submit $folder
    if ($LASTEXITCODE) { Stop-Reading 3 'not read: the bench PC took no job' }
    $null = New-Item "$pairFolder/$number.sent" -Force
    [Console]::WriteLine("job $number sent: $(Get-Pair $a $b)")
    $place = Get-Reading $number
    Remove-Item "$pairFolder/$number.sent"
    Read-One $place
}

# A job of the pair. From a changed machine it gives no verdict: three null jobs come first, each within by itself, and then the job again.
function Invoke-Measurement([string] $a, [string] $b) {
    $one = Invoke-Job $a $b
    if ($one.why -or $one.accepted) { return }
    if (-not (Test-Path $accepted)) { Stop-Reading 3 "not read: no machine is accepted yet ($accepted)" }
    foreach ($i in 1..3) {
        $zero = Invoke-Job $a $a
        $verdict = $zero.why ? $zero.why : $zero.machine -ne $one.machine ? 'another machine again' : (Get-Verdict $zero)
        if ($verdict -ne 'within') { Stop-Reading 3 "not read: a changed machine, and its null job $i says: $verdict" }
    }
    Add-Content $accepted $one.machine
    Rename-Item $one.place "$(Split-Path -Leaf $one.place)-changed"
    $null = Invoke-Job $a $b
}

$verb, $a, $b, $ownA, $ownB = $args
if ($verb -eq 'read' -and $a -eq '--job' -and $b) {
    $place = Get-Reading $b
    if (-not $place) { Stop-Reading 2 "no job '$b'" }
    $one = Read-One $place
    [Console]::WriteLine("$($one.job.title), machine $($one.accepted ? 'accepted' : 'not accepted'):`n$($one.machine)")
    Complete-Reading ($one.why ? "not read: $($one.why)" : (Get-Verdict $one))
}
if ($verb -notin 'make', 'read', 'measure' -or -not $b) { Stop-Reading 2 'use: make|read|measure <A> <B>, or read --job <number>' }
$a, $b = (Resolve-Commit $a), (Resolve-Commit $b)
foreach ($own in @($ownA, $ownB) -ne $null) { if (-not (Test-Path "$own/Milestone26.kimi")) { Stop-Reading 2 "no texts in '$own'" } } # Before the builds, not after them.
if ($verb -eq 'make') { Get-Folder $a $b; exit 0 }
if ($verb -eq 'measure') {
    foreach ($sent in Get-Item "$pairs/$(Get-Pair $a $b)/*.sent" -ErrorAction Ignore) { $null = Get-Reading $sent.BaseName; Remove-Item $sent }
    $now = Read-Pair $a $b
    if ($now.verdict -like 'not read*') { Invoke-Measurement $a $b; $now = Read-Pair $a $b }
    if ($now.verdict -like 'BEYOND*' -and $now.clean -eq 1) {
        Invoke-Measurement $a $b
        $now = Read-Pair $a $b
        if ($now.clean -eq 1) { $now.verdict = 'not read: BEYOND once, and the second job gave no clean reading' }
    }
}
else { $now = Read-Pair $a $b }
Complete-Reading $now.verdict
