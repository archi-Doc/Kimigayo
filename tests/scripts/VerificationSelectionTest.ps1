# Selector regression checks; no builds or native programs are needed.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../scripts/verification-selection.ps1')
$cases = 0
function Equal($actual, $expected) {
    if (($actual -join '|') -cne ($expected -join '|')) { throw "Expected '$expected', got '$actual'." }
    $script:cases++
}
function Reject([scriptblock] $action, [string] $message) {
    try { & $action }
    catch {
        if ($_.Exception.Message -notlike "*$message*") { throw }
        $script:cases++
        return
    }
    throw "Expected rejection containing '$message'."
}
Equal (ConvertTo-KimiTestPattern 'OneTest') 'XunitTest.OneTest'
Equal (ConvertTo-KimiTestPattern 'OneTest.Run' -Method) 'XunitTest.OneTest.Run'
Equal (ConvertTo-KimiTestPattern 'XunitTest.OneTest') 'XunitTest.OneTest'
Equal (ConvertTo-KimiTestPattern 'XunitTest.OneTest.Run' -Method) 'XunitTest.OneTest.Run'
Equal (ConvertTo-KimiTestPattern '*OneTest') '*OneTest'
Equal (ConvertTo-KimiTestPattern '*Run' -Method) '*Run'
Equal (Get-KimiTestAlternatives 'XunitTest.OneTest') @('XunitTest.OneTest', 'XunitTest.OneTest+*')
Equal (Get-KimiTestAlternatives 'XunitTest.OneTest*') @('XunitTest.OneTest*')
Equal (Get-KimiTestAlternatives 'XunitTest.OneTest+AllocationTests') @('XunitTest.OneTest+AllocationTests')
Equal (Get-KimiTestAlternatives 'XunitTest.OneTest.Run' -Method) @('XunitTest.OneTest.Run', 'XunitTest.OneTest+*.Run')
Equal (Get-KimiTestAlternatives 'XunitTest.OneTest+AllocationTests.Run' -Method) @('XunitTest.OneTest+AllocationTests.Run')
Equal (Get-KimiTestAlternatives '*Run' -Method) @('*Run')
foreach ($pattern in @('', ' ', 'One Test', 'One*Test', '**', '-class', 'OneTest?')) {
    Reject { ConvertTo-KimiTestPattern $pattern } 'Invalid test selector'
}
Reject { ConvertTo-KimiTestPattern 'Run' -Method } 'needs its declaring class'
$methods = @('XunitTest.OneTest.Run', 'XunitTest.OneTest+AllocationTests.Storage', 'XunitTest.TwoTest.Run')
Assert-KimiTestSelections @('XunitTest.OneTest') @() $methods
Assert-KimiTestSelections @('XunitTest.OneTest*') @('XunitTest.OneTest.Storage') $methods
Assert-KimiTestSelections @('XunitTest.OnlyAllocation') @() @('XunitTest.OnlyAllocation+AllocationTests.Storage')
$cases += 3
# The runner's options: a nested class's methods by their own names, so a theory whose rows stand in several classes is run whole.
$parted = $methods + @('XunitTest.OneTest+Part1.Run', 'XunitTest.OneTest+Part2.Run', 'XunitTest.OneTestX+Part1.Run')
Equal (Get-KimiTestFilters @('XunitTest.OneTest') @() $parted) @('-class', 'XunitTest.OneTest', '-class', 'XunitTest.OneTest+*')
Equal (Get-KimiTestFilters @() @('XunitTest.OneTest.Run') $parted) @('-method', 'XunitTest.OneTest.Run', '-method', 'XunitTest.OneTest+Part1.Run', '-method', 'XunitTest.OneTest+Part2.Run')
Equal (Get-KimiTestFilters @() @('XunitTest.OneTest.*') $methods) @('-method', 'XunitTest.OneTest.*', '-method', 'XunitTest.OneTest+AllocationTests.Storage')
Equal (Get-KimiTestFilters @() @('XunitTest.OneTest+Part1.Run', 'XunitTest.TwoTest.Run') $parted) @('-method', 'XunitTest.OneTest+Part1.Run', '-method', 'XunitTest.TwoTest.Run')
Equal (Get-KimiTestFilters @() @() $parted) @()
# The runner's list is its first line, whatever it writes behind it; a first line that is no list fails.
$listed = [IO.Path]::GetTempFileName()
try {
    Set-Content -LiteralPath $listed -Value '["XunitTest.OneTest.Run","XunitTest.TwoTest.Run"]', 'Waiting 10 seconds for foreground threads to exit...'
    Equal @(Get-KimiListedTests $listed) @('XunitTest.OneTest.Run', 'XunitTest.TwoTest.Run')
    Set-Content -LiteralPath $listed -Value '[]'
    Equal @(Get-KimiListedTests $listed).Count 0
    foreach ($lines in @(), 'Waiting 10 seconds for foreground threads to exit...', '{}', '["XunitTest.OneTest.Run",', @('', '[]')) {
        Set-Content -LiteralPath $listed -Value $lines
        Reject { Get-KimiListedTests $listed } 'no list of tests'
    }
}
finally { Remove-Item -LiteralPath $listed }
# A good selector must not conceal an independent misspelling in the same invocation.
Reject { Assert-KimiTestSelections @('XunitTest.OneTest', 'XunitTest.TypoTest') @() $methods } 'TypoTest'
Reject { Assert-KimiTestSelections @() @('XunitTest.OneTest.Run', 'XunitTest.OneTest.Typo') $methods } 'OneTest.Typo'
# Before a build the sources tell of a misspelled class or method, of a class without tests, and of a fixture that no selected class writes.
$sources = @{
    'OneTest.cs' = 'public partial class OneTest { [Fact] public void Run() { WriteFixture("OneFirst" + name); } class AllocationTests { } }'
    'OneTest.Native.cs' = 'public partial class OneTest { void Native() => EmitFixture($"OneNative{kind}"); }'
    'TwoTest.cs' = 'class TwoTest { [PlatformTheory(1)] void Long<T>() => WriteFixture("TwoWhole"); }'
    'RulesTest.cs' = 'class RulesTest { [Fact] void Names() => Read("TwoWhole", "One"); }'
    'Collection.cs' = 'class Collection { }'
}
Assert-KimiTestSources @('XunitTest.OneTest', 'XunitTest.OneTest+AllocationTests', '*Typo') @() @() $sources
Assert-KimiTestSources @() @('XunitTest.OneTest.Run', 'XunitTest.TwoTest.Long', 'XunitTest.TwoTest.*', '*Typo') @() $sources
Assert-KimiTestSources @('XunitTest.OneTest') @() @('OneFirstItem*.ll', 'OneNative*.ll', 'One*', '*.ll') $sources
Assert-KimiTestSources @() @('XunitTest.TwoTest.Long') @('TwoWhole.ll') $sources
Assert-KimiTestSources @() @() @('TwoWhole.ll') $sources
$cases += 5
foreach ($class in @('OneTestX', 'Collection', 'TwoTest+AllocationTests')) { Reject { Assert-KimiTestSources @("XunitTest.$class") @() @() $sources } "class 'XunitTest.$class'" }
Reject { Assert-KimiTestSources @() @('XunitTest.OneTest.Long') @() $sources } "method 'XunitTest.OneTest.Long'"
Reject { Assert-KimiTestSources @('XunitTest.OneTest', 'XunitTest.RulesTest') @() @('TwoWhole*.ll') $sources } 'its name stands in TwoTest.cs.'
Reject { Assert-KimiTestSources @() @() @('TwoWide*.ll') $sources } 'no test source names it'
Reject { Assert-KimiTestSources @('XunitTest.OneTest') @() @('OneFirst') $sources } "write 'OneFirst*.ll'"
# The dearest tests that a selection holds without naming them.
$dearest = @(Get-KimiDearestTests @() @())
foreach ($line in (Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../scripts/dearest-tests.txt')) -notlike '#*') {
    if ($line -cnotmatch '^XunitTest\.[\w+]+\.\w+ (?:proof|type|origin|mir|native|library|process|corpus)$') { throw "Malformed line of dearest-tests.txt: $line" }
}
$type, $name = $dearest[0] -split '\.(?=\w+$)'
Equal @(Get-KimiDearestTests @('XunitTest.ArchitectureRulesTest') @()) @()
Equal (@(Get-KimiDearestTests @($type) @()) -ccontains $dearest[0]) $true
Equal (@(Get-KimiDearestTests @() @("$type.*")) -ccontains $dearest[0]) $true
Equal @(Get-KimiDearestTests @() @($dearest[0])) @()
Equal @(Get-KimiDearestTests @('XunitTest.ArchitectureRulesTest') @("$type.*")) @()
# The common compiler checks join each nonempty group once, also when the caller already selected them: a method-only
# selection gets them as Class.* among its methods, since a class group would intersect the methods away. A Unit run selecting
# nothing runs them alone; a purpose alone selects that purpose's tests, so they join nothing.
function Joined([string[]] $Class, [string[]] $Method, [string] $TestPurpose = 'All') {
    $selection = Join-KimiCommonTestSelections $Class $Method $TestPurpose
    return "$($selection.Class -join ',') / $($selection.Method -join ',')"
}
Equal (Joined @('XunitTest.OneTest') @()) 'XunitTest.OneTest,XunitTest.ArchitectureRulesTest / '
Equal (Joined @() @('XunitTest.OneTest.Run')) ' / XunitTest.OneTest.Run,XunitTest.ArchitectureRulesTest.*'
Equal (Joined @('XunitTest.OneTest') @('XunitTest.OneTest.Run') 'Allocation') 'XunitTest.OneTest,XunitTest.ArchitectureRulesTest / XunitTest.OneTest.Run,XunitTest.ArchitectureRulesTest.*'
Equal (Joined @((ConvertTo-KimiTestPattern 'ArchitectureRulesTest'), 'XunitTest.OneTest') @()) 'XunitTest.ArchitectureRulesTest,XunitTest.OneTest / '
Equal (Joined @() @('XunitTest.ArchitectureRulesTest.*')) ' / XunitTest.ArchitectureRulesTest.*'
Equal (Joined @() @()) 'XunitTest.ArchitectureRulesTest / '
Equal (Joined @() @() 'Functional') ' / '
$methods += @('XunitTest.ArchitectureRulesTest.Rules')
foreach ($selection in @((Join-KimiCommonTestSelections @() @('XunitTest.TwoTest.Run') 'All'), (Join-KimiCommonTestSelections @() @() 'All'))) {
    Assert-KimiTestSelections $selection.Class $selection.Method $methods
    $cases++
}
# A missing common class fails a run selecting nothing rather than leaving it without tests.
Reject { Assert-KimiTestSelections (Join-KimiCommonTestSelections @() @() 'All').Class @() $methods[0..2] } 'ArchitectureRulesTest'
$selection = Join-KimiCommonTestSelections @('XunitTest.TypoTest') @() 'All'
Reject { Assert-KimiTestSelections $selection.Class $selection.Method $methods } 'TypoTest'
$selection = Join-KimiCommonTestSelections @() @('XunitTest.OneTest.Typo') 'All'
Reject { Assert-KimiTestSelections $selection.Class $selection.Method $methods } 'OneTest.Typo'
# Tests reported as Not Run (Explicit tests not requested) were recorded but not executed; a run without a result file
# recorded none.
$result = [IO.Path]::GetTempFileName()
try {
    Set-Content -LiteralPath $result -Value ('<assemblies><assembly><collection>' +
        '<test type="XunitTest.OneTest" method="Run" result="Pass" />' +
        '<test type="XunitTest.OneTest+AllocationTests" method="Storage" result="Fail" />' +
        '<test type="XunitTest.TwoTest" method="Explicit" result="NotRun" /></collection></assembly></assemblies>')
    $nodes = @(Get-KimiRecordedCases $result)
    $executed = @(Get-KimiExecutedTests $nodes)
    $recorded = @($nodes | ForEach-Object { "$($_.type).$($_.method)" })
}
finally { Remove-Item -LiteralPath $result }
Equal $executed @('XunitTest.OneTest.Run', 'XunitTest.OneTest+AllocationTests.Storage')
Equal $recorded @('XunitTest.OneTest.Run', 'XunitTest.OneTest+AllocationTests.Storage', 'XunitTest.TwoTest.Explicit')
$skip = ([xml]'<test type="XunitTest.SemanticSnapshotTest" method="RequestedSnapshotMatchesTheBaseline" result="Skip"><reason><![CDATA[semantic comparison not configured]]></reason></test>').DocumentElement
$previousMode = $env:KIMI_SEMANTIC_SNAPSHOT
try {
    $env:KIMI_SEMANTIC_SNAPSHOT = $null
    Equal @(Get-KimiExecutedTests ($nodes + $skip)) $executed
    $env:KIMI_SEMANTIC_SNAPSHOT = 'check'
    Reject { Get-KimiExecutedTests $skip } 'Unexpected skip'
    $env:KIMI_SEMANTIC_SNAPSHOT = $null
    $skip.SetAttribute('method', 'AnotherTest')
    Reject { Get-KimiExecutedTests $skip } 'Unexpected skip'
    $skip.SetAttribute('method', 'RequestedSnapshotMatchesTheBaseline')
    $skip.SelectSingleNode('reason').InnerText = 'another reason'
    Reject { Get-KimiExecutedTests $skip } 'Unexpected skip'
}
finally { $env:KIMI_SEMANTIC_SNAPSHOT = $previousMode }
Equal @(Get-KimiExecutedTests @()) @()
Equal @(Get-KimiRecordedCases $result) @()
# Each requested selector executes a test of its own: one that matches only a test left Not Run fails, also beside a
# selector that executes.
Assert-KimiTestSelections @('XunitTest.OneTest') @('XunitTest.OneTest.Storage') $executed 'among the executed tests'
$cases++
Reject { Assert-KimiTestSelections @() @('XunitTest.OneTest.Run', 'XunitTest.TwoTest.Explicit') $executed 'among the executed tests' } "'XunitTest.TwoTest.Explicit' among the executed tests"
Reject { Assert-KimiTestSelections @('XunitTest.TwoTest') @() $executed 'among the executed tests' } "'XunitTest.TwoTest' among the executed tests"
Write-Output "Passed $cases verification selector checks."
