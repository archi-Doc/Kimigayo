[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Release'
)
$expected = "Base view refined to Leaf.`nType-test operand evaluated.`nComplete payload replaced.`nLeaf drop.`nOriginal resource destroyed.`nBase drop.`nUpdated object remains a Leaf.`nOwning base view retains the complete Leaf.`nLeaf drop.`nReplacement resource destroyed.`nBase drop.`nExclusive object run finished.`n"
& (Join-Path $PSScriptRoot 'milestone-harness.ps1') -Milestone 39 -Configuration $Configuration -Expected $expected
