[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Release'
)
$expected = "Main started.`nCount initialized.`nCount is 11.`nResource 1 initialized.`nPrimary is 1.`nResource 2 initialized.`nStatic resource 2 destroyed.`nReplaced the second resource.`nGeneric keys are distinct.`nMain finished.`n"
& (Join-Path $PSScriptRoot 'milestone-harness.ps1') -Milestone 42 -Configuration $Configuration -Expected $expected
