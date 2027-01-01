#Requires -Version 5.1
<#
.SYNOPSIS
    Runs the QueenZone maintenance worker (retention purges and gallery orphan sweep).

.DESCRIPTION
    Wraps `dotnet run --project src/QueenZone.Maintenance.Worker -- run-jobs <selector>` for
    Task Scheduler on the operator machine. The production web app no longer runs these jobs
    (#1677).

    Loads the production SQL and blob connections from Bitwarden Secrets Manager on every run
    (see docs/agent-bitwarden-secrets.md). Use -SampleData to run against in-memory sample data
    without Bitwarden.

    See docs/architecture/maintenance-jobs-scheduling.md for Task Scheduler setup.

.EXAMPLE
    .\scripts\Run-MaintenanceJobs.ps1 -Schedule six-hourly

.EXAMPLE
    .\scripts\Run-MaintenanceJobs.ps1 -Schedule gallery-orphan-sweep -SampleData
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet(
        'six-hourly',
        'daily',
        'all',
        'member-account-deletion',
        'gallery-orphan-sweep',
        'private-message-report-purge',
        'fan-performance-submission-purge',
        'expired-token-purge')]
    [string]$Schedule,

    [switch]$SampleData,

    [string]$LogDirectory = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'QueenZone\Logs\Maintenance')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exitCode = 1
$transcribing = $false
$started = [DateTime]::UtcNow
$stage = 'transcript setup'

try {
    New-Item -ItemType Directory -Path $LogDirectory -Force | Out-Null
    $logPath = Join-Path $LogDirectory ("maintenance-{0}-{1}-{2}.log" -f $Schedule, $started.ToString('yyyyMMddTHHmmssfffZ'), $PID)
    Start-Transcript -LiteralPath $logPath -NoClobber | Out-Null
    $transcribing = $true
    Write-Host "Maintenance schedule=$Schedule startedUtc=$($started.ToString('o')) log=$logPath"

    Get-ChildItem -LiteralPath $LogDirectory -Filter 'maintenance-*.log' -File |
        Where-Object { $_.LastWriteTimeUtc -lt $started.AddDays(-30) } |
        Remove-Item -Force

    $stage = 'repository setup'
    $repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
    Set-Location $repoRoot

    $stage = 'secret loading'
    if ($SampleData) {
        # Both unset means the worker uses in-memory sample data and storage.
        $env:ConnectionStrings__QueenZoneLegacy = ''
        $env:ConnectionStrings__BlobStorage = ''
    }
    else {
        . (Join-Path $PSScriptRoot 'Import-NewsAgentProductionConnection.ps1') -IncludeBlobStorage
    }

    $stage = 'worker startup'
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw 'dotnet SDK not found. Install from https://dotnet.microsoft.com/download'
    }

    $workerArgs = @('run', '--project', 'src/QueenZone.Maintenance.Worker', '-c', 'Release', '--', 'run-jobs', $Schedule)
    Write-Host "QueenZone maintenance jobs: dotnet $($workerArgs -join ' ')"
    # Windows PowerShell 5.1 treats native stderr as error records. Render both
    # streams into the transcript without turning stderr into a terminating error.
    $ErrorActionPreference = 'Continue'
    try {
        $LASTEXITCODE = 1
        & dotnet @workerArgs 2>&1 | ForEach-Object { Write-Host $_ }
        $exitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = 'Stop' }
}
catch {
    # Retain startup diagnostics, including fixed messages from the secret loader.
    Write-Warning "Maintenance failed during ${stage}: $($_.Exception.Message)"
}
finally {
    $commit = 'unknown'
    # Best-effort metadata must not replace the worker's exit code or prevent cleanup.
    $ErrorActionPreference = 'Continue'
    try {
        $revision = & git -C (Join-Path $PSScriptRoot '..') rev-parse HEAD 2>$null
        if ($LASTEXITCODE -eq 0 -and $revision -match '^[0-9a-f]{40}$') { $commit = $revision }
    }
    catch { }
    finally {
        $ErrorActionPreference = 'Stop'
        Write-Host "Maintenance commit=$commit schedule=$Schedule exitCode=$exitCode"
        if ($transcribing) { Stop-Transcript | Out-Null }
    }
}

exit $exitCode
