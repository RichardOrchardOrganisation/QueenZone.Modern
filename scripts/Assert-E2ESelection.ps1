# Read only local discovery + TRX. Never emit arguments, trace data, environment or row contents.
param(
    [Parameter(Mandatory)][string] $Assembly,
    [Parameter(Mandatory)][string] $Filter,
    [Parameter(Mandatory)][string] $Trx,
    [switch] $Subset
)
$ErrorActionPreference = "Stop"
$expectedFile = [IO.Path]::GetTempFileName()
try {
    & dotnet vstest $Assembly --ListFullyQualifiedTests "--ListTestsTargetPath:$expectedFile" "--TestCaseFilter:$Filter"
    if ($LASTEXITCODE -ne 0) { throw "NUnit discovery failed." }
    $expected = @(Get-Content -LiteralPath $expectedFile -Encoding UTF8 | Where-Object { $_ })
} finally {
    Remove-Item -LiteralPath $expectedFile -Force
}
if (!$expected.Count) { throw "E2E filter selected zero cases." }
if (!(Test-Path -LiteralPath $Trx)) { throw "No TRX for this E2E invocation." }
[xml]$doc = Get-Content -LiteralPath $Trx -Raw -Encoding UTF8
$classes = @{}
foreach ($test in $doc.SelectNodes("//*[local-name()='UnitTest']")) {
    $method = $test.SelectSingleNode("*[local-name()='TestMethod']")
    $classes[$test.GetAttribute("id")] = $method.GetAttribute("className")
}
$actual = @(foreach ($result in $doc.SelectNodes("//*[local-name()='UnitTestResult']")) {
    if ($result.GetAttribute("outcome") -ne "Passed") { throw "E2E result failed, skipped or ignored." }
    $class = $classes[$result.GetAttribute("testId")]
    if (!$class) { throw "Unidentified E2E test result." }
    "$class.$($result.GetAttribute('testName'))"
})
if (!$actual.Count -or $actual.Count -ne $expected.Count -or (Compare-Object $expected $actual -CaseSensitive)) {
    throw "E2E selection mismatch. Discovered $($expected.Count), passed $($actual.Count)."
}
$scope = if ($Subset) { "targeted subset" } else { "full filter" }
$platform = if ($env:RUNNER_OS) { $env:RUNNER_OS } else { "local runner" }
$summary = "E2E $scope on $platform - passed cases $($actual.Count), fixtures $(@($classes.Values | Sort-Object -Unique).Count)."
Write-Host $summary
if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $summary -Encoding UTF8 }
