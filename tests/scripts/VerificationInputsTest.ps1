# Isolated repository checks for exact-source verification and post-commit matching, then the documents the repository's test
# sources name. No compiler build is needed.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../scripts/verification-inputs.ps1')
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$work = Join-Path $repo ('temp/verification-inputs/' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work -Force
$cases = 0
function Put([string] $path, [string] $text) {
    $full = Join-Path $work $path
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($full))
    [IO.File]::WriteAllText($full, $text, [Text.UTF8Encoding]::new($false))
}
function Expect([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
    $script:cases++
}
function Reject([scriptblock] $action, [string] $message) {
    try { $null = & $action }
    catch {
        if ($_.Exception.Message -notlike "*$message*") { throw }
        $script:cases++
        return
    }
    throw "Expected rejection containing '$message'."
}
$null = Invoke-KimiVerificationGit $work @('init', '--quiet')
$null = Invoke-KimiVerificationGit $work @('config', 'user.name', 'Verification regression')
$null = Invoke-KimiVerificationGit $work @('config', 'user.email', 'verification@example.invalid')
$null = Invoke-KimiVerificationGit $work @('config', 'commit.gpgsign', 'false')
Put '.gitattributes' "* text=auto eol=lf`n"
Put '.gitignore' "bin/`nobj/`nartifacts/`ntoolchain/`n"
Put 'src/App.cs' "class App {}`r`n"
Put 'src/space 日.cs' "class Space {}`n"
Put 'src/App.csproj' "<Project />`n"
Put 'Directory.Build.props' "<Project />`n"
Put 'AGENTS.md' "Rules`n"
Put 'docs/SPEC.md' "Chapters`n"
Put 'docs/spec/01-rules.md' "Required behavior`n"
Put 'docs/GUIDE.md' "Advice`n"
Put 'docs/examples/Hello/Hello.kimi' "Example`n"
Put 'docs/dev/DIAGNOSTICS.md' "Facts`n"
Put 'docs/dev/PLAN.md' "Current position`n"
Put 'docs/proposals/ongoing.md' "Draft`n"
Put 'docs/archive/PLAN_HISTORY.md' "History`n"
Put 'src/obj/project.assets.json' '{}'
foreach ($script in @('verify-commit.ps1', 'verification-inputs.ps1')) {
    Put "scripts/$script" ([IO.File]::ReadAllText((Join-Path $repo "scripts/$script")))
}
$null = Invoke-KimiVerificationGit $work @('add', '--all')
$null = Invoke-KimiVerificationGit $work @('commit', '--quiet', '-m', 'Baseline')
$baseline = Get-KimiVerificationInputs $work
Expect ($baseline.files.path -contains 'src/space 日.cs') 'Unicode/spaced paths must be represented.'
foreach ($read in @('docs/spec/01-rules.md', 'docs/GUIDE.md', 'docs/examples/Hello/Hello.kimi', 'docs/dev/DIAGNOSTICS.md')) {
    Expect ($baseline.files.path -ccontains $read) "A document that the build or a test reads must be an input: $read."
}
Expect ($baseline.files.path -notcontains 'docs/SPEC.md' -and $baseline.files.path -notcontains 'AGENTS.md') 'Other documents must be excluded.'
Expect ($baseline.files.path -notcontains 'docs/dev/PLAN.md') 'Post-verification bookkeeping must be excluded.'
Expect ($baseline.files.path -notcontains 'docs/proposals/ongoing.md') 'Independent proposals must be excluded.'
Expect ($baseline.files.path -notcontains 'docs/archive/PLAN_HISTORY.md') 'The archive must be excluded.'
$first = Assert-KimiVerificationCommit $work $baseline
Expect ($first.Length -ge 40) 'Commit must resolve to a full object identity.'
Assert-KimiVerificationInputsStable $baseline (Get-KimiVerificationInputs $work)
$cases++

Put 'src/bin/generated.dll' 'output'
Put 'artifacts/report.json' 'output'
Put 'docs/proposals/ongoing.md' 'unrelated edit'
Put 'docs/archive/PLAN_HISTORY.md' 'new history'
Put 'docs/dev/PLAN.md' 'new position'
Assert-KimiVerificationInputsStable $baseline (Get-KimiVerificationInputs $work)
$cases++
Put 'src/App.cs' "class Changed {}`n"
$changed = Get-KimiVerificationInputs $work
Reject { Assert-KimiVerificationInputsStable $baseline $changed } 'src/App.cs'
Reject { Assert-KimiVerificationCommit $work $changed } 'does not match'
Put 'src/App.cs' "class App {}`n"
$normalized = Get-KimiVerificationInputs $work
Reject { Assert-KimiVerificationInputsStable $baseline $normalized } 'src/App.cs'
Expect ((Assert-KimiVerificationCommit $work $normalized) -ceq $first) 'CRLF/LF changes must have distinct byte hashes but the same Git-normalized commit.'
Put 'src/App.cs' "class App {}`r`n"

Put 'src/New.cs' "class New {}`n"
$added = Get-KimiVerificationInputs $work
Expect ($added.files.path -contains 'src/New.cs') 'New untracked source must be captured.'
Reject { Assert-KimiVerificationInputsStable $baseline $added } 'input set differs'
Reject { Assert-KimiVerificationCommit $work $added } 'omits verified input'
$null = Invoke-KimiVerificationGit $work @('add', '--', 'src/New.cs')
$null = Invoke-KimiVerificationGit $work @('commit', '--quiet', '-m', 'New source')
$second = Assert-KimiVerificationCommit $work $added
Expect ($second -cne $first) 'New source must require its containing commit.'
Reject { Assert-KimiVerificationCommit $work $baseline } 'does not match'

Put 'Directory.Build.props' '<Project changed="true" />'
Reject { Assert-KimiVerificationInputsStable $added (Get-KimiVerificationInputs $work) } 'Directory.Build.props'
Put 'Directory.Build.props' "<Project />`n"
Put 'src/obj/project.assets.json' '{"changed":true}'
Reject { Assert-KimiVerificationInputsStable $added (Get-KimiVerificationInputs $work) } 'dependencies changed'
Put 'src/obj/project.assets.json' '{}'
$null = Invoke-KimiVerificationGit $work @('rm', '--', 'src/space 日.cs')
$deleted = Get-KimiVerificationInputs $work
Reject { Assert-KimiVerificationInputsStable $added $deleted } 'input set differs'
Reject { Assert-KimiVerificationCommit $work $deleted } 'does not match'
$null = Invoke-KimiVerificationGit $work @('commit', '--quiet', '-m', 'Deleted source')
$third = Assert-KimiVerificationCommit $work $deleted
$cases++
# Documents tests do not read stay outside the inputs, edited during a run or committed after it; a document tests read does not.
# A manifest is checked under the policy it records: one recorded under the previous policy, where documents were inputs, still
# matches its commit and still rejects the document commit, so evidence recorded before stays valid.
$current = $KimiVerificationPolicy
$KimiVerificationPolicy = 'nonignored-and-tracked-except-draft-and-plan-bookkeeping'
$previous = Get-KimiVerificationInputs $work
$KimiVerificationPolicy = $current
Expect ($previous.files.path -ccontains 'AGENTS.md' -and (Assert-KimiVerificationCommit $work $previous) -ceq $third) 'A manifest of the previous policy must match its commit.'
Put 'AGENTS.md' "Edited rules`n"
Put 'docs/SPEC.md' "Edited chapters`n"
Assert-KimiVerificationInputsStable $deleted (Get-KimiVerificationInputs $work)
$null = Invoke-KimiVerificationGit $work @('commit', '--quiet', '--all', '-m', 'Documents')
Expect ((Assert-KimiVerificationCommit $work $deleted) -cne $third) 'A document commit after verification must share the manifest.'
Reject { Assert-KimiVerificationCommit $work $previous } 'does not match verified input: AGENTS.md'
Put 'docs/spec/01-rules.md' "Changed behavior`n"
Reject { Assert-KimiVerificationInputsStable $deleted (Get-KimiVerificationInputs $work) } 'docs/spec/01-rules.md'
Put 'docs/spec/01-rules.md' "Required behavior`n"
Reject { Assert-KimiVerificationCommit $work @{ schema = 1; policy = $current.ToUpperInvariant() } } 'Unknown verification input policy'
# A build is used again by a Unit run while its inputs, its outputs, the configuration and the target are the same and its run ended
# with stable inputs; the newest such record decides, and the reason against it is told.
$project = 'tests/xUnitTest/xUnitTest.csproj'
$same = Get-KimiVerificationInputs $work
function Build([string] $Run, [string] $Stability = 'passed', [string] $Configuration = 'Release') {
    Put "artifacts/verify/$Run/inputs-before.json" ($same | ConvertTo-Json -Depth 5)
    Put "artifacts/verify/$Run/build.json" ([ordered]@{ of = "$project, $Configuration"; builtBy = $Run; outputs = @(Get-KimiBuildOutputs $work $Configuration) } | ConvertTo-Json -Depth 4)
    Put "artifacts/verify/$Run/summary.json" "{`"inputStability`":`"$Stability`",`"steps`":[{`"result`":`"PASS`"}]}"
}
function Found([string] $Configuration = 'Release', $Inputs = $same) { Find-KimiBuild $work "$project, $Configuration" $Configuration $Inputs }
Put 'src/Kimi/bin/Release/net11.0/Kimi.dll' 'compiler'
Put 'tests/xUnitTest/bin/Release/net11.0/xUnitTest.dll' 'tests'
Put 'tests/xUnitTest/bin/Release/net11.0/ja/Words.dll' 'words'
Expect ((Found) -ceq "no earlier build of $project, Release") 'Without a record there is no build to use.'
Build '20270101-000000-000-unit'
Expect ((Found).builtBy -ceq '20270101-000000-000-unit' -and (Found).outputs.Count -eq 3) 'An unchanged build must be used again.'
Expect ((Found 'Debug') -ceq "no earlier build of $project, Debug") 'Another configuration, target or SDK must not use it.'
Put 'src/App.cs' "class Changed {}`n"
Expect ((Found -Inputs (Get-KimiVerificationInputs $work)) -clike '*files changed: src/App.cs.') 'A changed source must be named.'
Put 'src/App.cs' "class App {}`r`n"
Put 'src/obj/project.assets.json' '{"changed":true}'
Expect ((Found -Inputs (Get-KimiVerificationInputs $work)) -clike '*dependencies changed: src/obj/project.assets.json.') 'A changed NuGet input must be named.'
Put 'src/obj/project.assets.json' '{}'
Put 'toolchain/tatara.dll' 'another toolchain'
Expect ((Found -Inputs (Get-KimiVerificationInputs $work)) -clike '*dependencies changed: toolchain/tatara.dll.') 'A changed toolchain must be named.'
Remove-Item -LiteralPath (Join-Path $work 'toolchain/tatara.dll')
foreach ($output in @('src/Kimi/bin/Release/net11.0/Kimi.dll', 'tests/xUnitTest/bin/Release/net11.0/xUnitTest.dll', 'tests/xUnitTest/bin/Release/net11.0/ja/Words.dll')) {
    $text = [IO.File]::ReadAllText((Join-Path $work $output))
    Put $output 'another build'
    Expect ((Found) -clike "*a file of the build changed: $output.") "A changed output must be named: $output."
    Put $output $text
}
Put 'tests/xUnitTest/bin/Release/net11.0/New.dll' 'new'
Expect ((Found) -clike '*differ in number.') 'An added output must be seen.'
Remove-Item -LiteralPath (Join-Path $work 'tests/xUnitTest/bin/Release/net11.0/New.dll')
Expect ((Found).builtBy -ceq '20270101-000000-000-unit') 'The restored tree must use the build again.'
Build '20270101-000001-000-unit' 'failed'
Build '20270101-000002-000-unit'
Remove-Item -LiteralPath (Join-Path $work 'artifacts/verify/20270101-000002-000-unit/summary.json')
Build '20270101-000003-000-unit' 'passed' 'Debug'
Expect ((Found).builtBy -ceq '20270101-000000-000-unit') 'A later run that was stopped, had changing inputs or another configuration must not hide it.'
Put 'artifacts/verify/20270101-000004-000-unit/build.json' '{"of":"tests'
Expect ((Found) -clike '20270101-000004-000-unit: *') 'A record that was cut off must be told, not end the run.'
Remove-Item -Recurse -LiteralPath (Join-Path $work 'artifacts/verify/20270101-000004-000-unit')
Remove-Item -Recurse -LiteralPath (Join-Path $work 'artifacts/verify/20270101-000000-000-unit')
Expect ((Found) -ceq "no earlier build of $project, Release") 'A run that was stopped or had changing inputs must not serve.'
# The public association entry needs only successful evidence and exact inputs, without retired analyzer files.
$evidence = Join-Path $work 'artifacts/verify'
Put 'artifacts/verify/inputs-before.json' ($deleted | ConvertTo-Json -Depth 5)
Put 'artifacts/verify/summary.json' '{"inputStability":"passed","steps":[{"result":"PASS"}]}'
$null = & (Join-Path $work 'scripts/verify-commit.ps1') -Evidence $evidence
$association = Get-Content -LiteralPath (Join-Path $evidence 'commit-match.json') -Raw | ConvertFrom-Json
Expect ($association.commit -ceq (Assert-KimiVerificationCommit $work $deleted)) 'Association must name the verified commit.'
Put 'artifacts/verify/summary.json' '{"inputStability":"passed","steps":[{"result":"FAIL"}]}'
Reject { & (Join-Path $work 'scripts/verify-commit.ps1') -Evidence $evidence } 'successful Verify run'
Put 'artifacts/verify/summary.json' '{"inputStability":"failed","steps":[{"result":"PASS"}]}'
Reject { & (Join-Path $work 'scripts/verify-commit.ps1') -Evidence $evidence } 'successful Verify run'

# Every document a test source names, in the "docs/..." or the "docs", "..." form, is an input with every file below it, so a test
# that starts reading a document cannot leave it outside the evidence.
function Get-DocumentPaths([string] $Text) {
    foreach ($match in [regex]::Matches($Text, '"(?:\.\./)*(docs/[^"{]*)|"(?:\.\./)*docs"((?:\s*,\s*"[^"{]*")*)')) {
        $parts = if ($match.Groups[1].Success) { @($match.Groups[1].Value) } else { @('docs') + @([regex]::Matches($match.Groups[2].Value, '"([^"]*)"') | ForEach-Object { $_.Groups[1].Value }) }
        ($parts -join '/').TrimEnd('/')
    }
}
$sample = 'Read("docs/a/b.md".Split(''/'')); Path.Combine(root, "docs", "c",' + "`n" + ' "d.md"); Of("../../docs/e/", $"docs/f/{x}"); All("docs", kind)'
Expect ((@(Get-DocumentPaths $sample) -join '|') -ceq 'docs/a/b.md|docs/c/d.md|docs/e|docs/f|docs') 'Both forms of a document path must be found.'
$listed = (Invoke-KimiVerificationGit $repo @('ls-files', '-z', '--cached', '--others', '--exclude-standard')).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
$named = [Collections.Generic.Dictionary[string,int]]::new([StringComparer]::Ordinal)
foreach ($source in $listed) {
    if ($source.StartsWith('tests/', [StringComparison]::Ordinal) -and -not $source.EndsWith('.md', [StringComparison]::Ordinal) -and
        $source -cne 'tests/scripts/VerificationInputsTest.ps1' -and [IO.File]::Exists((Join-Path $repo $source))) {
        foreach ($path in @(Get-DocumentPaths ([IO.File]::ReadAllText((Join-Path $repo $source))))) { $named[$path] = 0 }
    }
}
$outside = [Collections.Generic.List[string]]::new()
foreach ($file in $listed) {
    for ($path = $file; $path.StartsWith('docs', [StringComparison]::Ordinal); $path = $path.Substring(0, [Math]::Max(0, $path.LastIndexOf('/')))) {
        if (-not $named.ContainsKey($path)) { continue }
        $named[$path]++
        if (-not (Test-KimiVerificationInput $KimiVerificationPolicy $file)) { $outside.Add($file) }
    }
}
$missing = @($named.Keys | Where-Object { $named[$_] -eq 0 })
Expect ($named.Count -gt 0 -and $missing.Count -eq 0) "Every document a test names must be a repository file or directory: $($missing -join ', ')."
Expect ($outside.Count -eq 0) "Every document a test reads must be a verification input: $($outside -join ', ')."
Write-Output "Passed $cases verification input checks. Isolated repository retained: $work"
