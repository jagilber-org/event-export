param(
    [Parameter(Mandatory = $true)]
    [string]$ResultsDirectory,
    [Parameter(Mandatory = $true)]
    [ValidateRange(0, 100)]
    [double]$MinimumLinePercent,
    [Parameter(Mandatory = $true)]
    [ValidateRange(0, 100)]
    [double]$MinimumBranchPercent
)

$ErrorActionPreference = 'Stop'
$reports = @(Get-ChildItem -LiteralPath $ResultsDirectory -Filter coverage.cobertura.xml -Recurse -File)
if ($reports.Count -ne 1) {
    throw "Expected exactly one Cobertura report under $ResultsDirectory; found $($reports.Count)."
}

[xml]$report = Get-Content -LiteralPath $reports[0].FullName -Raw
if ($report.DocumentElement.Name -ne 'coverage') {
    throw "The coverage report has no coverage root."
}

$culture = [Globalization.CultureInfo]::InvariantCulture
$lineRate = [double]::Parse($report.coverage.GetAttribute('line-rate'), $culture)
$branchRate = [double]::Parse($report.coverage.GetAttribute('branch-rate'), $culture)
if ($lineRate -lt 0 -or $lineRate -gt 1 -or $branchRate -lt 0 -or $branchRate -gt 1) {
    throw "Coverage rates must be fractions between 0 and 1."
}

$linePercent = $lineRate * 100
$branchPercent = $branchRate * 100
Write-Host ("Line coverage: {0:F2}% (minimum {1:F2}%)" -f $linePercent, $MinimumLinePercent)
Write-Host ("Branch coverage: {0:F2}% (minimum {1:F2}%)" -f $branchPercent, $MinimumBranchPercent)
if ($linePercent -lt $MinimumLinePercent -or $branchPercent -lt $MinimumBranchPercent) {
    throw "Test coverage fell below the required Windows baseline."
}
