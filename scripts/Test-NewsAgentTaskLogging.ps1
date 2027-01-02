#Requires -Version 5.1
# Runs the real wrappers in child PowerShell processes with a fake worker and
# fake secret loader. No network, database, or production credentials are used.
$ErrorActionPreference = 'Stop'
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('qz-news-logging-' + [guid]::NewGuid().ToString('N'))
$savedPath = $env:PATH
$savedExit = $env:QZ_TEST_WORKER_EXIT
$savedStartup = $env:QZ_TEST_STARTUP_FAIL

try {
    $scriptsDirectory = Join-Path $testRoot 'scripts'
    $logDirectory = Join-Path $testRoot 'logs'
    New-Item -ItemType Directory -Path $scriptsDirectory, $logDirectory | Out-Null
    foreach ($name in @('Invoke-LoggedNewsAgentTask.ps1', 'Run-NewsAgentDiscovery.ps1', 'Process-NewsAgentRunRequests.ps1', 'Run-MaintenanceJobs.ps1')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $scriptsDirectory
    }
    Set-Content (Join-Path $scriptsDirectory 'Import-NewsAgentProductionConnection.ps1') @'
param([switch]$IncludeBlobStorage)
if ($env:QZ_TEST_STARTUP_FAIL -eq '1') { throw 'Fixture secret loader unavailable' }
if ($IncludeBlobStorage) {
    $env:ConnectionStrings__QueenZoneLegacy = 'Fixture-secret-value-never-log'
    $env:ConnectionStrings__BlobStorage = 'Fixture-secret-value-never-log'
}
Write-Host 'Fixture configuration loaded'
'@
    Set-Content (Join-Path $testRoot 'dotnet.cmd') @'
@echo off
echo Fixture worker stdout: %*
echo Fixture worker stderr 1>&2
if defined ConnectionStrings__QueenZoneLegacy echo Fixture SQL environment present
if defined ConnectionStrings__BlobStorage echo Fixture blob environment present
exit /b %QZ_TEST_WORKER_EXIT%
'@
    Set-Content (Join-Path $testRoot 'git.cmd') @'
@echo off
echo 0123456789abcdef0123456789abcdef01234567
'@
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        # Equivalent native fixtures allow local verification on non-Windows hosts.
        $nativeWorker = @'
#!/bin/sh
echo "Fixture worker stdout: $*"
echo 'Fixture worker stderr' >&2
[ -z "$ConnectionStrings__QueenZoneLegacy" ] || echo 'Fixture SQL environment present'
[ -z "$ConnectionStrings__BlobStorage" ] || echo 'Fixture blob environment present'
exit "$QZ_TEST_WORKER_EXIT"
'@
        Set-Content (Join-Path $testRoot 'dotnet') ($nativeWorker -replace "`r", '')
        Set-Content (Join-Path $testRoot 'git') "#!/bin/sh`necho 0123456789abcdef0123456789abcdef01234567"
        & chmod +x (Join-Path $testRoot 'dotnet') (Join-Path $testRoot 'git')
    }
    $env:PATH = "$testRoot$([IO.Path]::PathSeparator)$savedPath"
    $engine = (Get-Process -Id $PID).Path

    function Invoke-FixtureTask([string]$ScriptName, [string]$ExtraArguments) {
        $startInfo = New-Object System.Diagnostics.ProcessStartInfo
        $startInfo.FileName = $engine
        $fixtureScript = Join-Path $scriptsDirectory $ScriptName
        $startInfo.Arguments = "-NoProfile -File `"$fixtureScript`" -LogDirectory `"$logDirectory`" $ExtraArguments"
        $startInfo.UseShellExecute = $false
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        $process = [Diagnostics.Process]::Start($startInfo)
        try {
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $stderr = $process.StandardError.ReadToEndAsync()
            if (-not $process.WaitForExit(30000)) {
                $process.Kill()
                throw 'Fixture task timed out'
            }
            [void]$stdout.GetAwaiter().GetResult()
            [void]$stderr.GetAwaiter().GetResult()
            return $process.ExitCode
        }
        finally { $process.Dispose() }
    }

    $oldDiscovery = Join-Path $logDirectory 'discovery-old.log'
    $oldRequests = Join-Path $logDirectory 'requests-old.log'
    $otherLog = Join-Path $logDirectory 'unrelated.log'
    foreach ($path in @($oldDiscovery, $oldRequests, $otherLog)) {
        Set-Content $path 'old'
        (Get-Item $path).LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-31)
    }

    $env:QZ_TEST_WORKER_EXIT = '0'
    $env:QZ_TEST_STARTUP_FAIL = '0'
    if ((Invoke-FixtureTask 'Run-NewsAgentDiscovery.ps1' '-Scheduled') -ne 0) { throw 'Success exit code lost' }
    $discoveryLog = Get-ChildItem $logDirectory -Filter 'discovery-*.log' | Select-Object -First 1
    $content = Get-Content -Raw $discoveryLog.FullName
    foreach ($expected in @('Fixture configuration loaded', 'Fixture worker stdout', 'Fixture worker stderr', 'discover-news --scheduled', 'exitCode=0', 'durationSeconds=')) {
        if (-not $content.Contains($expected)) { throw "Missing transcript content: $expected" }
    }
    if (Test-Path $oldDiscovery) { throw 'Expired discovery log retained' }
    if (-not (Test-Path $oldRequests) -or -not (Test-Path $otherLog)) { throw 'Unrelated log removed' }

    $env:QZ_TEST_WORKER_EXIT = '7'
    if ((Invoke-FixtureTask 'Process-NewsAgentRunRequests.ps1' '-RunnerId fixture-runner') -ne 7) { throw 'Failure exit code lost' }
    $requestLog = Get-ChildItem $logDirectory -Filter 'requests-*.log' | Select-Object -First 1
    $content = Get-Content -Raw $requestLog.FullName
    if (-not $content.Contains('process-news-requests --runner-id fixture-runner') -or -not $content.Contains('exitCode=7')) { throw 'Failed worker diagnostics missing' }

    $env:QZ_TEST_STARTUP_FAIL = '1'
    if ((Invoke-FixtureTask 'Process-NewsAgentRunRequests.ps1' '') -ne 1) { throw 'Startup failure must exit 1' }
    $logs = @(Get-ChildItem $logDirectory -Filter 'requests-*.log')
    if ($logs.Count -ne 2) { throw 'Runs must have separate transcripts' }
    $startupLog = $logs | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    $content = Get-Content -Raw $startupLog.FullName
    if (-not $content.Contains('Fixture secret loader unavailable') -or -not $content.Contains('exitCode=1')) { throw 'Startup failure diagnostics missing' }
    if ($content.Contains('Fixture worker stdout')) { throw 'Worker ran after startup failure' }
    Write-Output 'News task logging tests passed: stdout/stderr, arguments, exits, startup failure, retention, separate runs.'

    $oldMaintenance = Join-Path $logDirectory 'maintenance-daily-old.log'
    Set-Content $oldMaintenance 'old'
    (Get-Item $oldMaintenance).LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-31)
    $recentMaintenance = Join-Path $logDirectory 'maintenance-recent.log'
    Set-Content $recentMaintenance 'recent'
    # The news wrapper already pruned its old logs; seed one again to check isolation.
    Set-Content $oldRequests 'old'
    (Get-Item $oldRequests).LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-31)
    $env:QZ_TEST_STARTUP_FAIL = '0'
    $env:QZ_TEST_WORKER_EXIT = '0'
    if ((Invoke-FixtureTask 'Run-MaintenanceJobs.ps1' '-Schedule six-hourly') -ne 0) { throw 'Maintenance success exit code lost' }
    $maintenanceLog = Get-ChildItem $logDirectory -Filter 'maintenance-six-hourly-*.log' | Select-Object -First 1
    $content = Get-Content -Raw $maintenanceLog.FullName
    foreach ($expected in @('Fixture configuration loaded', 'Fixture SQL environment present', 'Fixture blob environment present', 'Fixture worker stdout', 'Fixture worker stderr', 'run-jobs six-hourly', 'commit=0123456789abcdef0123456789abcdef01234567', 'schedule=six-hourly exitCode=0', 'PowerShell transcript end')) {
        if (-not $content.Contains($expected)) { throw "Missing maintenance transcript content: $expected" }
    }
    if ($content.Contains('Fixture-secret-value-never-log')) { throw 'Maintenance logged configuration values' }
    if (Test-Path $oldMaintenance) { throw 'Expired maintenance log retained' }
    foreach ($path in @($oldRequests, $otherLog, $recentMaintenance, $discoveryLog.FullName)) {
        if (-not (Test-Path $path)) { throw 'Maintenance removed an unrelated or recent log' }
    }

    $env:QZ_TEST_WORKER_EXIT = '7'
    if ((Invoke-FixtureTask 'Run-MaintenanceJobs.ps1' '-Schedule daily') -ne 7) { throw 'Maintenance failure exit code lost' }
    $failedLog = Get-ChildItem $logDirectory -Filter 'maintenance-daily-*.log' | Select-Object -First 1
    $content = Get-Content -Raw $failedLog.FullName
    if (-not $content.Contains('Fixture worker stderr') -or -not $content.Contains('schedule=daily exitCode=7')) { throw 'Maintenance failure diagnostics missing' }

    # Fixed loader diagnostics must be retained so operators can fix startup failures.
    $env:QZ_TEST_STARTUP_FAIL = '1'
    if ((Invoke-FixtureTask 'Run-MaintenanceJobs.ps1' '-Schedule daily') -ne 1) { throw 'Maintenance startup failure must exit 1' }
    $logs = @(Get-ChildItem $logDirectory -Filter 'maintenance-daily-*.log')
    if ($logs.Count -ne 2) { throw 'Maintenance runs must have separate transcripts' }
    $startupLog = $logs | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    $content = Get-Content -Raw $startupLog.FullName
    foreach ($expected in @('failed during secret loading: Fixture secret loader unavailable', 'commit=0123456789abcdef0123456789abcdef01234567', 'schedule=daily exitCode=1', 'PowerShell transcript end')) {
        if (-not $content.Contains($expected)) { throw "Missing maintenance startup diagnostics: $expected" }
    }
    if ($content.Contains('Fixture-secret-value-never-log') -or $content.Contains('Fixture worker stdout')) { throw 'Maintenance leaked a secret or ran after startup failure' }

    # A user calling the script from an existing shell runs it in a child scope.
    Set-Content (Join-Path $scriptsDirectory 'Invoke-Maintenance.ps1') @'
param([string]$LogDirectory)
& (Join-Path $PSScriptRoot 'Run-MaintenanceJobs.ps1') -Schedule expired-token-purge -SampleData -LogDirectory $LogDirectory
exit $LASTEXITCODE
'@
    foreach ($expectedExit in 0, 7) {
        $env:QZ_TEST_WORKER_EXIT = [string]$expectedExit
        if ((Invoke-FixtureTask 'Invoke-Maintenance.ps1' '') -ne $expectedExit) {
            throw "Nested maintenance invocation lost exit code $expectedExit"
        }
    }

    $savedSql = $env:ConnectionStrings__QueenZoneLegacy
    $savedBlob = $env:ConnectionStrings__BlobStorage
    try {
        $env:ConnectionStrings__QueenZoneLegacy = 'Fixture-secret-value-never-log'
        $env:ConnectionStrings__BlobStorage = 'Fixture-secret-value-never-log'
        $env:QZ_TEST_WORKER_EXIT = '0'
        if ((Invoke-FixtureTask 'Run-MaintenanceJobs.ps1' '-Schedule all -SampleData') -ne 0) { throw 'SampleData loaded secrets or failed' }
        $sampleLog = Get-ChildItem $logDirectory -Filter 'maintenance-all-*.log' | Select-Object -First 1
        $content = Get-Content -Raw $sampleLog.FullName
        if (-not $content.Contains('run-jobs all') -or -not $content.Contains('exitCode=0')) { throw 'SampleData worker did not run' }
        foreach ($unexpected in @('Fixture-secret-value-never-log', 'Fixture SQL environment present', 'Fixture blob environment present')) {
            if ($content.Contains($unexpected)) { throw "SampleData retained production configuration: $unexpected" }
        }
    }
    finally {
        $env:ConnectionStrings__QueenZoneLegacy = $savedSql
        $env:ConnectionStrings__BlobStorage = $savedBlob
    }
    Write-Output 'Maintenance logging tests passed: stdout/stderr, arguments, exits, startup failure, safe diagnostics, commit, retention, separate runs, SampleData.'

}
finally {
    $env:PATH = $savedPath
    $env:QZ_TEST_WORKER_EXIT = $savedExit
    $env:QZ_TEST_STARTUP_FAIL = $savedStartup
    # This directory is the unique fixture root created above, never a repo path.
    $expectedPrefix = Join-Path ([IO.Path]::GetTempPath()) 'qz-news-logging-'
    if (-not [IO.Path]::GetFullPath($testRoot).StartsWith($expectedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Refusing cleanup outside the fixture directory'
    }
    if (Test-Path -LiteralPath $testRoot) { Remove-Item -LiteralPath $testRoot -Recurse -Force }
}
