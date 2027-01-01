# Shared selector and executed-test rules for verify.ps1. Discovery must use the freshly built assembly.
function ConvertTo-KimiTestPattern([string] $Pattern, [switch] $Method) {
    if (-not $Pattern -or $Pattern -notmatch '^\*?[\p{L}\p{N}_.+]*\*?$' -or $Pattern -eq '**') {
        throw "Invalid test selector '$Pattern'. Use a class or Class.Method name, with '*' only at the beginning or end."
    }
    if ($Pattern.StartsWith('*')) { return $Pattern }
    $dots = ($Pattern.ToCharArray() | Where-Object { $_ -eq '.' }).Count
    if ($Method -and $dots -eq 0) { throw "Method selector '$Pattern' needs its declaring class (Class.Method)." }
    if ((-not $Method -and $dots -eq 0) -or ($Method -and $dots -eq 1)) { return "XunitTest.$Pattern" }
    return $Pattern
}

# A selection holds every nested class: Class is also Class+*, and Class.Method is also Class+*.Method.
function Get-KimiTestAlternatives([string] $Pattern, [switch] $Method) {
    $Pattern
    if ($Pattern.Contains('+')) { return }
    if ($Method) {
        $separator = $Pattern.LastIndexOf('.')
        if ($separator -ge 0) { $Pattern.Insert($separator, '+*') }
    }
    elseif (-not $Pattern.EndsWith('*')) { "$Pattern+*" }
}

# The tests, Class.Method, that the runner listed to the file (-list methods/json): its first line. Under load the runner
# writes a notice behind the list.
function Get-KimiListedTests([string] $Path) {
    [string] $list = Get-Content -LiteralPath $Path -TotalCount 1
    if ($list -notmatch '^\[.*\]$') { throw "The first line is no list of tests; see $Path" }
    $list | ConvertFrom-Json
}

# The runner's options for the selections. It takes '*' only at the ends of a name, so a nested class's method is named as it
# is among the discovered $Tests, Class.Method.
function Get-KimiTestFilters([string[]] $Class, [string[]] $Method, [string[]] $Tests) {
    foreach ($selection in $Class) {
        foreach ($pattern in (Get-KimiTestAlternatives $selection)) { '-class'; $pattern }
    }
    foreach ($selection in $Method) {
        '-method'; $selection
        foreach ($pattern in (Get-KimiTestAlternatives $selection -Method | Select-Object -Skip 1)) {
            foreach ($name in ($Tests -like $pattern)) { '-method'; $name }
        }
    }
}

# The common compiler checks every Unit test selection includes (docs/dev/VERIFICATION.md, verification scope).
$KimiCommonTestClasses = @('XunitTest.ArchitectureRulesTest')

function Join-KimiCommonTestSelections([string[]] $Class, [string[]] $Method, [string] $TestPurpose) {
    # A Unit run's class and method groups. Class selections are ORed, method selections are ORed and the two groups intersect,
    # so the common classes join each nonempty group (methods as Class.*) to remain a union with the caller's selection. A run
    # selecting nothing, neither tests nor a purpose, runs the common classes alone: every Unit run executes tests.
    if ($Class.Count + $Method.Count -eq 0 -and $TestPurpose -eq 'All') { $Class = $KimiCommonTestClasses }
    $join = {
        param([string[]] $Selection, [string] $Suffix)
        if ($Selection.Count -eq 0) { return }
        $Selection
        foreach ($common in $KimiCommonTestClasses) { if ($Selection -notcontains "$common$Suffix") { "$common$Suffix" } }
    }
    return [pscustomobject]@{ Class = @(& $join $Class ''); Method = @(& $join $Method '.*') }
}

# The cases a run recorded, the test nodes of its per-test results (-result-xml); a run without a result file recorded none.
function Get-KimiRecordedCases([string] $ResultXml) {
    if (-not (Test-Path -LiteralPath $ResultXml)) { return }
    Select-Xml -LiteralPath $ResultXml -XPath '//test' | ForEach-Object { $_.Node }
}

# Only an unconfigured semantic comparison may skip. Neither it nor an unrequested Explicit test executed.
function Get-KimiExecutedTests([Xml.XmlElement[]] $Cases) {
    foreach ($case in $Cases) {
        $name = "$($case.type).$($case.method)"
        if ($case.result -ceq 'NotRun') { continue }
        if ($case.result -ceq 'Skip') {
            $reason = $case.SelectSingleNode('reason').InnerText
            if ($name -cne 'XunitTest.SemanticSnapshotTest.RequestedSnapshotMatchesTheBaseline' -or
                $env:KIMI_SEMANTIC_SNAPSHOT -or $reason -cne 'semantic comparison not configured') {
                throw "Unexpected skip of ${name}: $reason"
            }
            continue
        }
        $name
    }
}

# Every class and method selection matches one of the tests, Class.Method: the methods discovered in the freshly built
# assembly before the run, or the tests it executed after it.
function Assert-KimiTestSelections([string[]] $Class, [string[]] $Method, [string[]] $Tests, [string] $Where) {
    $classes = @($Tests | ForEach-Object { $_.Substring(0, $_.LastIndexOf('.')) } | Sort-Object -Unique)
    foreach ($selection in $Class) {
        $matched = $false
        foreach ($pattern in (Get-KimiTestAlternatives $selection)) {
            if ($classes -like $pattern) { $matched = $true; break }
        }
        if (-not $matched) { throw "No test class matches '$selection' $Where." }
    }
    foreach ($selection in $Method) {
        $matched = $false
        foreach ($pattern in (Get-KimiTestAlternatives $selection -Method)) {
            if ($Tests -like $pattern) { $matched = $true; break }
        }
        if (-not $matched) { throw "No test method matches '$selection' $Where." }
    }
}
