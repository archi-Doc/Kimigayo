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

# What the test sources tell of a selection before a build; the exact rule reads the built assembly (Assert-KimiTestSelections).
# $Sources holds the text of each test source by its path. A selector without '*' names a class, all parts of a nested name declared in
# one file, with tests in a file of the class, and a method written in one. A fixture pattern can match an .ll file, and a file of the
# selected classes writes it: it calls a function named ..Fixture, and a string literal in it, of five characters or more, begins the
# fixture's name or is a beginning of it.
function Assert-KimiTestSources([string[]] $Class, [string[]] $Method, [string[]] $Fixtures, [Collections.IDictionary] $Sources) {
    $files = @{} # the files that declare a class, by its simple name
    foreach ($path in $Sources.Keys) {
        foreach ($match in [regex]::Matches($Sources[$path], '\b(?:class|struct|record)\s+(\w+)')) { $files[$match.Groups[1].Value] += @($path) }
    }
    $find = {
        param([string] $Name)
        $parts = $Name.Substring($Name.LastIndexOf('.') + 1).Split('+')
        $found = @($files[$parts[0]] | Where-Object { $_ })
        foreach ($part in $parts) { $found = @($found.Where({ $files[$part] -contains $_ })) }
        if (-not $found.Where({ $Sources[$_] -match '\[\w*(?:Fact|Theory)\b' })) { throw "No test source declares the test class '$Name'." }
        $found
    }
    $writers = @()
    foreach ($selection in $Class) { $writers += if ($selection.Contains('*')) { $Sources.Keys } else { & $find $selection } }
    foreach ($selection in $Method) {
        $separator = $selection.LastIndexOf('.')
        if ($separator -lt 0 -or $selection.Substring(0, $separator).Contains('*')) { $writers += $Sources.Keys; continue }
        $found = & $find $selection.Substring(0, $separator)
        $name = $selection.Substring($separator + 1)
        if (-not $name.Contains('*') -and -not $found.Where({ $Sources[$_] -match "\b$name\s*[(<]" })) { throw "No test source declares the test method '$selection'." }
        $writers += $found
    }
    if ($writers.Count -eq 0) { $writers = $Sources.Keys }
    foreach ($pattern in $Fixtures) {
        if ($pattern -notmatch '(?:\.ll|\*)$') { throw "Fixture pattern '$pattern' matches no .ll file; write '$pattern*.ll'." }
        $start = $pattern -replace '\.ll$' -replace '[*?].*$'
        if (-not $start) { continue }
        $beginnings = @($start) + @(for ($i = $start.Length - 1; $i -ge 5; $i--) { $start.Substring(0, $i) + '(?!\w)' })
        $literal = [regex]('"(?:' + ($beginnings -join '|') + ')')
        if (-not @($writers).Where({ $Sources[$_].Contains('Fixture(') -and $literal.IsMatch($Sources[$_]) }, 'First')) {
            $others = @()
            foreach ($beginning in $beginnings) { if (-not $others) { $others = @($Sources.Keys.Where({ $Sources[$_].Contains('Fixture(') -and $Sources[$_] -cmatch ('"' + $beginning) }) | Sort-Object) } }
            throw "No selected test class writes a fixture '$pattern'; $(if ($others) { "its name stands in $($others[0..2] -join ', ')" } else { 'no test source names it' })."
        }
    }
}

# The test methods that take nearly half of the suite's test time (dearest-tests.txt, whose lines are a method and what it measures) and
# that the selections hold without naming them: a Unit run leaves them out.
function Get-KimiDearestTests([string[]] $Class, [string[]] $Method) {
    foreach ($line in (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dearest-tests.txt')) -notlike '#*') {
        $test = $line.Split(' ')[0]
        $type = $test.Substring(0, $test.LastIndexOf('.'))
        if ($Class.Count -gt 0 -and -not ($Class | Where-Object { (Get-KimiTestAlternatives $_).Where({ $type -like $_ }) })) { continue }
        if ($Method.Count -gt 0) {
            $holding = @($Method | Where-Object { (Get-KimiTestAlternatives $_ -Method).Where({ $test -like $_ }) })
            if ($holding.Count -eq 0 -or $holding.Where({ -not $_.Contains('*') })) { continue }
        }
        $test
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
