#Requires -Version 5.1
<#
.SYNOPSIS
  Publish, start, and run the Playwright E2E suite (or attach to an existing app / live site).

.DESCRIPTION
  Single entry point for local and CI Playwright runs. Replaces the inline publish → start →
  poll /health → test → stop sequence previously embedded in .github/workflows/ci.yml.

  Modes:
    Deterministic — ASPNETCORE_ENVIRONMENT=Testing (in-memory), TestCategory=Deterministic
    RealData      — ASPNETCORE_ENVIRONMENT=E2E (SQL Express mirror), TestCategory=RealData.
                  Applies pending EF migrations to Express before start (sync/skip_sync can
                  leave modern tables such as QuizSprintRuns missing).
    LiveSite      — no local app; E2E_READONLY=true; TestCategory=RealData&TestCategory=ReadOnly
    DevJourney    — no local app; exact https://dev.queenzone.org (DeployedAuthTarget.RequireDevUrl);
                  TestCategory=DevJourney; single NUnit worker. Docs/local entry only.

  Windows starts the published exe via WMI Win32_Process.Create so the process is not tied to a
  runner Job Object (Start-Process children die when a CI step ends). macOS launches via
  `dotnet <dll>` because the native app host cannot find tool-managed SDK installs.

.PARAMETER Mode
  Deterministic | RealData | LiveSite | DevJourney

.PARAMETER BaseUrl
  App URL. Defaults to http://127.0.0.1:5099. Required (and must not be localhost) for LiveSite.

.PARAMETER Configuration
  Build configuration (default Release).

.PARAMETER NoBuild
  Skip building the E2E project; pass --no-build to dotnet test.

.PARAMETER NoRestore
  Skip restore; pass --no-restore to build/publish/test.

.PARAMETER SkipAppStart
  Do not publish or start a local app; attach to whatever is already listening at -BaseUrl.
  Ignored for LiveSite and DevJourney (which never start an app).

.PARAMETER MatrixBrowser
  Run only the bounded, local Deterministic engine checks. Accepts chromium, firefox or webkit.

.PARAMETER CategoryFilter
  Optional substring narrowing the run to fully-qualified test names containing it (dotnet test
  `FullyQualifiedName~<value>`), combined with the mode's TestCategory filter. Lets a nightly
  on-demand run re-run a single failing area instead of the whole suite. Ignored when empty.

.EXAMPLE
  powershell -File ./scripts/Run-E2E.ps1 -Mode Deterministic

.EXAMPLE
  $env:ConnectionStrings__QueenZoneLegacy = "Server=localhost\SQLEXPRESS;Database=queenzone_legacy_sync;Integrated Security=True;TrustServerCertificate=True"
  pwsh -File ./scripts/Run-E2E.ps1 -Mode RealData

.EXAMPLE
  pwsh -File ./scripts/Run-E2E.ps1 -Mode LiveSite -BaseUrl https://www.queenzone.org

.EXAMPLE
  $env:DEV_AUTH_E2E_PASSWORD = "<synthetic member password>"
  pwsh -File ./scripts/Run-E2E.ps1 -Mode DevJourney
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("Deterministic", "RealData", "LiveSite", "DevJourney")]
    [string] $Mode,

    [Parameter()]
    [string] $BaseUrl = "http://127.0.0.1:5099",

    [Parameter()]
    [string] $Configuration = "Release",

    [Parameter()]
    [switch] $NoBuild,

    [Parameter()]
    [switch] $NoRestore,

    [Parameter()]
    [switch] $SkipAppStart,

    [Parameter()]
    [string] $CategoryFilter = "",

    [ValidateSet("chromium", "firefox", "webkit")]
    [string] $MatrixBrowser
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot

$e2eProject = "tests/QueenZone.Web.E2E/QueenZone.Web.E2E.csproj"
$webProject = "tests/QueenZone.TestHost/QueenZone.TestHost.csproj"
$publishDir = Join-Path $repoRoot "e2e-app"
$logPath = Join-Path $repoRoot "e2e-app.log"
$errPath = Join-Path $repoRoot "e2e-app.err.log"
$appPidFile = Join-Path $repoRoot "e2e-app.pid"
$cmdPidFile = Join-Path $repoRoot "e2e-app-cmd.pid"
$playwrightScript = Join-Path $repoRoot "tests/QueenZone.Web.E2E/bin/$Configuration/net11.0/playwright.ps1"
$artifactDirSetting = $env:E2E_ARTIFACT_DIR
if ([string]::IsNullOrWhiteSpace($artifactDirSetting)) {
    $artifactDirSetting = "test-results/e2e"
}
$artifactDir = if ([System.IO.Path]::IsPathRooted($artifactDirSetting)) {
    $artifactDirSetting
}
else {
    Join-Path $repoRoot $artifactDirSetting
}
$adminEmail = "admin@test.local"

$script:StartedApp = $false
$script:AppPid = $null
$script:CmdPid = $null
$script:MacProcess = $null
$script:MacStdoutTask = $null
$script:MacStderrTask = $null

function Test-IsWindowsOS {
    if ($null -ne (Get-Variable -Name IsWindows -ErrorAction SilentlyContinue)) {
        return [bool]$IsWindows
    }
    return $true
}

function Test-IsMacOS {
    if ($null -ne (Get-Variable -Name IsMacOS -ErrorAction SilentlyContinue)) {
        return [bool]$IsMacOS
    }
    return $false
}

function Test-IsLocalHostUrl {
    param([string] $Url)

    if ([string]::IsNullOrWhiteSpace($Url)) {
        return $true
    }

    try {
        $uri = [Uri]$Url
    }
    catch {
        throw "BaseUrl must be an absolute http(s) URL. Received: '$Url'"
    }

    if (-not $uri.IsAbsoluteUri -or ($uri.Scheme -ne "http" -and $uri.Scheme -ne "https")) {
        throw "BaseUrl must be an absolute http(s) URL. Received: '$Url'"
    }

    $hostName = $uri.Host
    return (
        $hostName -eq "localhost" -or
        $hostName -eq "127.0.0.1" -or
        $hostName -eq "::1" -or
        $hostName -eq "[::1]"
    )
}

function Assert-DeployedAuthTargetRequireDevUrl {
    param([string] $Url)

    # Same origin rules as DeployedAuthTarget.RequireDevUrl (exact https://dev.queenzone.org).
    $uri = $null
    if (-not [Uri]::TryCreate($Url, [UriKind]::Absolute, [ref]$uri)) {
        throw "DevJourney E2E runs only against https://dev.queenzone.org. Received: '$Url'"
    }

    $hostMatches = [string]::Equals($uri.Host, "dev.queenzone.org", [StringComparison]::OrdinalIgnoreCase)
    if ($uri.Scheme -ne [Uri]::UriSchemeHttps -or
        -not $hostMatches -or
        $uri.Port -ne 443 -or
        $uri.UserInfo.Length -gt 0 -or
        $uri.AbsolutePath -ne "/" -or
        $uri.Query.Length -gt 0 -or
        $uri.Fragment.Length -gt 0) {
        throw "DevJourney E2E runs only against https://dev.queenzone.org. Received: '$Url'"
    }
}

# Scope Mac cleanup to the published DLL in this checkout. A broad name match
# also matches Web.Tests/E2E command lines and kills unrelated verification.
$macAppPath = [regex]::Escape((Join-Path $repoRoot "e2e-app/QueenZone.TestHost.dll"))
$macAppPattern = '(^|/)dotnet[[:space:]]+"?' + $macAppPath + '"?$'

function Stop-StrayQueenZoneWeb {
    if (Test-IsWindowsOS) {
        Get-Process -Name "QueenZone.TestHost" -ErrorAction SilentlyContinue |
            Stop-Process -Force -ErrorAction SilentlyContinue
        return
    }

    if (Test-IsMacOS) {
        & pkill -f $macAppPattern 2>$null
        # pkill exit 1 = no match; ignore
        return
    }

    Get-Process -ErrorAction SilentlyContinue |
        Where-Object { $_.ProcessName -like "*QueenZone.TestHost*" } |
        Stop-Process -Force -ErrorAction SilentlyContinue
}

function Wait-ForAppReady {
    param(
        [string] $HealthUrl,
        [Nullable[int]] $ProcessId,
        [int] $MaxAttempts = 60,
        [int] $SleepSeconds = 2
    )

    Write-Information -InformationAction Continue "Waiting for web app at $HealthUrl ..."
    for ($i = 1; $i -le $MaxAttempts; $i++) {
        if ($null -ne $ProcessId) {
            $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
            if (-not $proc) {
                Write-Information -InformationAction Continue "App process (PID $ProcessId) exited unexpectedly after $($i * $SleepSeconds)s"
                break
            }
        }

        try {
            $response = Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 2
            if ($response.StatusCode -eq 200) {
                Write-Information -InformationAction Continue "App is up after $($i * $SleepSeconds)s"
                return
            }
        }
        catch {
            Write-Information -InformationAction Continue "Attempt ${i}: $($_.Exception.Message)"
        }

        Start-Sleep -Seconds $SleepSeconds
    }

    Write-Information -InformationAction Continue "App failed to start in time."
    if (Test-Path $logPath) { Get-Content $logPath -ErrorAction SilentlyContinue }
    if (Test-Path $errPath) { Get-Content $errPath -ErrorAction SilentlyContinue }
    throw "App failed to become ready at $HealthUrl"
}

function Invoke-AppWarmup {
    param(
        [string] $BaseUrl,
        [int] $TimeoutSeconds = 120
    )

    # /health answers before the first homepage render has built its caches and compiled views.
    # On the Windows e2e runner that cold render took >30s and the three parallel tests that hit
    # "/" first timed out on navigation (#2095). Pay that cost once here, outside any test timeout.
    $started = Get-Date
    try {
        $null = Invoke-WebRequest -Uri "$BaseUrl/" -UseBasicParsing -TimeoutSec $TimeoutSeconds
        Write-Information -InformationAction Continue "Homepage warm-up took $([int]((Get-Date) - $started).TotalSeconds)s"
    }
    catch {
        Write-Information -InformationAction Continue "Homepage warm-up failed after $([int]((Get-Date) - $started).TotalSeconds)s: $($_.Exception.Message)"
    }
}

function Start-AppWindows {
    param(
        [string] $AppDir,
        [string] $EnvironmentName,
        [string] $Urls,
        [string] $ConnectionString
    )

    # Start-Process makes the app a child of this process / CI step Job Object and it can be
    # killed when the step ends. Launch via WMI so it survives across CI steps and matches the
    # hard-won behaviour previously inline in ci.yml.
    $exePath = Join-Path $AppDir "QueenZone.TestHost.exe"
    if (-not (Test-Path $exePath)) {
        throw "Published app not found: $exePath"
    }

    $envAssignments = @(
        "set ASPNETCORE_ENVIRONMENT=$EnvironmentName",
        "set ASPNETCORE_URLS=$Urls",
        "set Site__PublicBaseUrl=$Urls",
        "set ASPNETCORE_CONTENTROOT=$AppDir"
    )
    if ($EnvironmentName -eq "Testing") {
        $envAssignments += "set CrosswordBrowserFixture__Enabled=true"
        $envAssignments += "set MemberBrowserFixture__Enabled=true"
    }
    if (-not [string]::IsNullOrWhiteSpace($ConnectionString)) {
        $envAssignments += "set ConnectionStrings__QueenZoneLegacy=$ConnectionString"
    }

    $setBlock = ($envAssignments -join "&&")
    $cmdLine = "cmd.exe /c `"$setBlock&&`"$exePath`" > `"$logPath`" 2> `"$errPath`"`""
    $result = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
        CommandLine      = $cmdLine
        CurrentDirectory = $AppDir
    }
    if ($result.ReturnValue -ne 0) {
        throw "Failed to start app via WMI, return code $($result.ReturnValue)"
    }

    $script:CmdPid = [int]$result.ProcessId
    $script:CmdPid | Out-File -Encoding ascii $cmdPidFile

    # $CmdPid is cmd.exe's PID, not QueenZone.TestHost.exe's. Find the real child so Stop can
    # target the actual listener.
    $appPid = $script:CmdPid
    for ($i = 1; $i -le 10; $i++) {
        $child = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($script:CmdPid)" -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($child) {
            $appPid = [int]$child.ProcessId
            break
        }
        Start-Sleep -Milliseconds 500
    }

    $script:AppPid = $appPid
    $script:AppPid | Out-File -Encoding ascii $appPidFile
    $script:StartedApp = $true
    Write-Information -InformationAction Continue "Started app: cmd.exe PID $($script:CmdPid), QueenZone.TestHost.exe PID $($script:AppPid)"
}

function Start-AppMacOS {
    param(
        [string] $AppDir,
        [string] $EnvironmentName,
        [string] $Urls,
        [string] $ConnectionString
    )

    # Launch the framework-dependent DLL through dotnet on PATH. The native app host only
    # searches DOTNET_ROOT and standard install locations, so it cannot find SDKs installed in
    # a user-local or tool-managed directory even when `dotnet` works.
    $dllPath = Join-Path $AppDir "QueenZone.TestHost.dll"
    if (-not (Test-Path $dllPath)) {
        throw "Published app not found: $dllPath"
    }

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw "Required command 'dotnet' was not found on PATH."
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = "dotnet"
    $psi.Arguments = "`"$dllPath`""
    $psi.WorkingDirectory = $AppDir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.EnvironmentVariables["ASPNETCORE_ENVIRONMENT"] = $EnvironmentName
    $psi.EnvironmentVariables["ASPNETCORE_URLS"] = $Urls
    $psi.EnvironmentVariables["Site__PublicBaseUrl"] = $Urls
    $psi.EnvironmentVariables["ASPNETCORE_CONTENTROOT"] = $AppDir
    if ($EnvironmentName -eq "Testing") {
        $psi.EnvironmentVariables["CrosswordBrowserFixture__Enabled"] = "true"
        $psi.EnvironmentVariables["MemberBrowserFixture__Enabled"] = "true"
    }
    if (-not [string]::IsNullOrWhiteSpace($ConnectionString)) {
        $psi.EnvironmentVariables["ConnectionStrings__QueenZoneLegacy"] = $ConnectionString
    }

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()

    # Drain logs asynchronously so the process does not block on full pipe buffers.
    $script:MacStdoutTask = $proc.StandardOutput.ReadToEndAsync()
    $script:MacStderrTask = $proc.StandardError.ReadToEndAsync()
    $script:MacProcess = $proc
    $script:AppPid = [int]$proc.Id
    $script:AppPid | Out-File -Encoding ascii $appPidFile
    $script:StartedApp = $true
    Write-Information -InformationAction Continue "Started app via dotnet: QueenZone.TestHost.dll PID $($script:AppPid)"
}

function Save-MacAppLogs {
    if ($null -eq $script:MacStdoutTask -and $null -eq $script:MacStderrTask) {
        return
    }

    try {
        $outText = ""
        $errText = ""
        if ($null -ne $script:MacStdoutTask) {
            if (-not $script:MacStdoutTask.Wait(5000)) {
                Write-Warning "Timed out waiting for local app stdout capture."
            }
            if ($script:MacStdoutTask.IsCompleted) {
                $outText = $script:MacStdoutTask.Result
            }
        }
        if ($null -ne $script:MacStderrTask) {
            if (-not $script:MacStderrTask.Wait(2000)) {
                Write-Warning "Timed out waiting for local app stderr capture."
            }
            if ($script:MacStderrTask.IsCompleted) {
                $errText = $script:MacStderrTask.Result
            }
        }
        Set-Content -Path $logPath -Value $outText -Encoding utf8 -ErrorAction SilentlyContinue
        Set-Content -Path $errPath -Value $errText -Encoding utf8 -ErrorAction SilentlyContinue
    }
    catch {
        # ignore log capture failures
    }
}

function Wait-StartedAppStopped {
    if (Test-IsWindowsOS) {
        for ($i = 1; $i -le 15; $i++) {
            if (-not (Get-Process -Name "QueenZone.TestHost" -ErrorAction SilentlyContinue)) {
                Write-Information -InformationAction Continue "QueenZone.TestHost.exe confirmed stopped"
                break
            }
            Start-Sleep -Milliseconds 500
        }
    }
    elseif (Test-IsMacOS) {
        for ($i = 1; $i -le 15; $i++) {
            $still = & pgrep -f $macAppPattern 2>$null
            if (-not $still) {
                Write-Information -InformationAction Continue "QueenZone.Web confirmed stopped"
                break
            }
            Start-Sleep -Milliseconds 500
        }
        Save-MacAppLogs
    }
}

function Stop-StartedApp {
    if (-not $script:StartedApp) {
        return
    }

    Write-Information -InformationAction Continue "Stopping local E2E app..."

    if ($null -ne $script:AppPid) {
        Stop-Process -Id $script:AppPid -Force -ErrorAction SilentlyContinue
    }
    if ($null -ne $script:CmdPid) {
        Stop-Process -Id $script:CmdPid -Force -ErrorAction SilentlyContinue
    }
    if ($null -ne $script:MacProcess -and -not $script:MacProcess.HasExited) {
        try { $script:MacProcess.Kill() } catch { }
    }

    # Belt-and-suspenders: Start can fall back to cmd.exe's PID if child lookup misses the
    # real QueenZone.TestHost.exe, which orphans it. An orphaned QueenZone.TestHost.exe keeps its own
    # exe locked and breaks the *next* CI checkout with EPERM unlink. Kill by image name too.
    Stop-StrayQueenZoneWeb

    Wait-StartedAppStopped

    $script:StartedApp = $false
}

function Invoke-DotNet {
    param([string[]] $Arguments)

    Write-Information -InformationAction Continue ">> dotnet $($Arguments -join ' ')"
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments[0]) failed with exit code $LASTEXITCODE"
    }
}

function Update-SqlExpressMirrorMigrations {
    Write-Information -InformationAction Continue "Applying EF migrations to the SQL Express mirror (not production Azure SQL)."
    Write-Information -InformationAction Continue "Sync/skip_sync can leave Express without modern tables such as QuizSprintRuns."
    Invoke-DotNet -Arguments @("tool", "restore")
    # Tool restore does not write project.assets.json. Restore Data+Web via the
    # solution before ef update so a clean checkout cannot hit NETSDK1004 (#1630).
    Invoke-DotNet -Arguments @("restore", "QueenZone.sln")
    # EF's implicit build can hide the compiler failure behind "Build failed".
    # Build explicitly in the same configuration as the host, then reuse it.
    Invoke-DotNet -Arguments @(
        "build", "src/QueenZone.Web/QueenZone.Web.csproj",
        "--configuration", $Configuration, "--no-restore"
    )
    Invoke-DotNet -Arguments @(
        "ef", "database", "update",
        "--project", "src/QueenZone.Data/QueenZone.Data.csproj",
        "--startup-project", "src/QueenZone.Web/QueenZone.Web.csproj",
        "--configuration", $Configuration, "--no-build"
    )
}

# --- Mode resolution -----------------------------------------------------------

if ($MatrixBrowser -and ($Mode -ne "Deterministic" -or $CategoryFilter -or $SkipAppStart -or $BaseUrl -notmatch '^http://127\.0\.0\.1:\d+/?$')) {
    throw "MatrixBrowser requires local Deterministic mode without a category filter."
}
$BaseUrl = $BaseUrl.TrimEnd("/")
if ([string]::IsNullOrWhiteSpace($BaseUrl)) {
    throw "BaseUrl must be a non-empty http(s) URL."
}

$startsApp = $false
$aspNetEnvironment = $null
$testFilter = $null
$connectionString = $null

switch ($Mode) {
    "Deterministic" {
        $startsApp = -not $SkipAppStart
        $aspNetEnvironment = "Testing"
        $testFilter = "TestCategory=Deterministic"
        if ($MatrixBrowser) {
            $MatrixBrowser = $MatrixBrowser.ToLowerInvariant()
            $matrixMethods = @(
                "SmokeTests.NewsArchive_Pagination_NavigatesToNextPage",
                "SmokeTests.Search_SubmitsKnownQuery_PersistsFilterAndOpensResult",
                "SmokeTests.MobileViewport_OpensNavigationMenu",
                "ForumPostingWorkflowTests.MemberCanCreateTopicAndReply",
                "ForumPostingWorkflowTests.MemberCanCreateTopicWithPoll",
                "AccountSettingsAvatarTests.ProfileEditsPersistAfterReload",
                "PhotographyLightboxTests.PhotoDetail_ArrowRight_GoesToNextImage"
            )
            $selection = ($matrixMethods | ForEach-Object { "FullyQualifiedName~$_" }) -join "|"
            $testFilter = "$testFilter&($selection)"
        }
    }
    "RealData" {
        $startsApp = -not $SkipAppStart
        $aspNetEnvironment = "E2E"
        $testFilter = "TestCategory=RealData"
        $connectionString = $env:ConnectionStrings__QueenZoneLegacy
        if ([string]::IsNullOrWhiteSpace($connectionString)) {
            throw "RealData mode requires ConnectionStrings__QueenZoneLegacy (SQL Express mirror)."
        }
        & (Join-Path $PSScriptRoot "Assert-SqlExpressMirrorConnection.ps1") `
            -ConnectionString $connectionString
        Update-SqlExpressMirrorMigrations
    }
    "LiveSite" {
        $startsApp = $false
        $testFilter = "TestCategory=RealData&TestCategory=ReadOnly"
        $env:E2E_READONLY = "true"
        if (Test-IsLocalHostUrl -Url $BaseUrl) {
            throw "LiveSite mode refuses a localhost BaseUrl ('$BaseUrl'). Point -BaseUrl at the deployed site."
        }
        if ($SkipAppStart) {
            Write-Information -InformationAction Continue "SkipAppStart is implied for LiveSite; ignoring the switch."
        }
    }
    "DevJourney" {
        $startsApp = $false
        $testFilter = "TestCategory=DevJourney"
        if (Test-IsLocalHostUrl -Url $BaseUrl) {
            $BaseUrl = "https://dev.queenzone.org"
        }
        Assert-DeployedAuthTargetRequireDevUrl -Url $BaseUrl
        if ($SkipAppStart) {
            Write-Information -InformationAction Continue "SkipAppStart is implied for DevJourney; ignoring the switch."
        }
    }
}

if (-not [string]::IsNullOrWhiteSpace($CategoryFilter)) {
    if ($CategoryFilter -notmatch "^[a-zA-Z0-9_.]+$") { throw "Expected a test name substring." }
    $testFilter = "$testFilter&FullyQualifiedName~$CategoryFilter"
}

Write-Information -InformationAction Continue "Run-E2E mode=$Mode baseUrl=$BaseUrl filter=$testFilter startsApp=$startsApp"

# --- Build / browsers / publish ------------------------------------------------

# Clear leftovers from a previous failed run so publish/checkout are not blocked.
Stop-StrayQueenZoneWeb

if (-not $NoRestore) {
    Invoke-DotNet -Arguments @("restore", $e2eProject)
    if ($startsApp) {
        Invoke-DotNet -Arguments @("restore", $webProject)
    }
}

if (-not $NoBuild) {
    $buildArgs = @("build", $e2eProject, "--configuration", $Configuration)
    if ($NoRestore) { $buildArgs += "--no-restore" }
    Invoke-DotNet -Arguments $buildArgs
}

if (-not (Test-Path $playwrightScript)) {
    throw "Playwright installer not found at $playwrightScript. Build the E2E project first (omit -NoBuild)."
}

$engine = if ($MatrixBrowser) { $MatrixBrowser } else { "chromium" }
Write-Information -InformationAction Continue "Installing Playwright $engine via generated playwright.ps1 ..."
& $playwrightScript install $engine
if ($LASTEXITCODE -ne 0) {
    throw "playwright.ps1 install $engine failed with exit code $LASTEXITCODE"
}

if ($startsApp) {
    $publishArgs = @(
        "publish", $webProject,
        "--configuration", $Configuration,
        "--output", $publishDir
    )
    if ($NoRestore) { $publishArgs += "--no-restore" }
    Invoke-DotNet -Arguments $publishArgs
}

if ($env:E2E_CAPTURE_PROOF -eq "true") {
    $proofRoot = Join-Path $repoRoot "test-results/e2e/passed-proof"
    if (Test-Path $proofRoot) {
        # Fixed repository-local target; never use an ambient artifact directory for deletion.
        $resolvedProofRoot = (Resolve-Path $proofRoot).Path
        if (-not $resolvedProofRoot.StartsWith($repoRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Proof cleanup escaped the checkout."
        }
        Remove-Item -LiteralPath $resolvedProofRoot -Recurse -Force
    }
    Get-ChildItem (Join-Path $repoRoot "test-results/local-trx/e2e") -Filter *.trx -ErrorAction SilentlyContinue | Remove-Item -Force
}

# --- Start / wait / test / stop ------------------------------------------------

$testExitCode = 0
try {
    if ($startsApp) {
        if (Test-IsWindowsOS) {
            Start-AppWindows `
                -AppDir $publishDir `
                -EnvironmentName $aspNetEnvironment `
                -Urls $BaseUrl `
                -ConnectionString $connectionString
        }
        elseif (Test-IsMacOS) {
            Start-AppMacOS `
                -AppDir $publishDir `
                -EnvironmentName $aspNetEnvironment `
                -Urls $BaseUrl `
                -ConnectionString $connectionString
        }
        else {
            throw "Unsupported OS for starting the local app. Use Windows or macOS, or pass -SkipAppStart."
        }

        Wait-ForAppReady -HealthUrl "$BaseUrl/health" -ProcessId $script:AppPid
        Invoke-AppWarmup -BaseUrl $BaseUrl
    }
    elseif ($Mode -ne "LiveSite" -and $Mode -ne "DevJourney") {
        Write-Information -InformationAction Continue "SkipAppStart: expecting an already-running app at $BaseUrl"
        Wait-ForAppReady -HealthUrl "$BaseUrl/health" -ProcessId $null -MaxAttempts 15 -SleepSeconds 1
    }

    $env:E2E_BASE_URL = $BaseUrl
    $env:E2E_ADMIN_EMAIL = $adminEmail
    $env:E2E_ARTIFACT_DIR = $artifactDir
    Write-Information -InformationAction Continue "E2E artifact directory: $artifactDir"

    $verifySelection = $Mode -in @("RealData", "LiveSite")
    $trxName = "e2e-$Mode-$([Guid]::NewGuid().ToString('N')).trx"
    $logger = if ($verifySelection) { "trx;LogFileName=$trxName" } else { "trx;LogFilePrefix=e2e-$Mode" }
    $testArgs = @(
        "test", $e2eProject,
        "--configuration", $Configuration,
        "--logger", $logger,
        "--results-directory", (Join-Path $repoRoot "test-results/local-trx/e2e"),
        "--filter", $testFilter
    )
    if ($NoBuild) { $testArgs += "--no-build" }
    elseif ($NoRestore) { $testArgs += "--no-restore" }
    else { $testArgs += "--no-build" }

    if ($Mode -eq "RealData") {
        # One app + one SQL Express mirror: parallel RealData fixtures contend for connections and
        # amplify navigation/reindex timeouts (#568). Deterministic stays parallel.
        $testArgs += @("--", "NUnit.NumberOfTestWorkers=1")
    }
    elseif ($Mode -eq "LiveSite") {
        # Production is a single-instance B1 App Service. Cap to one test worker so the public
        # sweep uses at most ~2 browser contexts (main + mobile in the sitemap fixture) and
        # does not trip in-app rate limiting (AddQueenZoneRateLimiting).
        $testArgs += @("--", "NUnit.NumberOfTestWorkers=1")
        Write-Information -InformationAction Continue "LiveSite: single NUnit worker (polite load against production)."
    }
    elseif ($Mode -eq "DevJourney") {
        $testArgs += @("--", "NUnit.NumberOfTestWorkers=1")
        Write-Information -InformationAction Continue "DevJourney: single NUnit worker against https://dev.queenzone.org."
    }

    if ($MatrixBrowser) {
        $env:E2E_EXPECTED_ENGINE = $engine
        $matrixRoot = Join-Path $repoRoot "test-results/browser-matrix/$engine"
        $results = Join-Path $matrixRoot ([Guid]::NewGuid().ToString("N"))
        $testArgs[[Array]::IndexOf($testArgs, "--results-directory") + 1] = $results
        $testArgs[[Array]::IndexOf($testArgs, "--logger") + 1] = "trx;LogFileName=matrix.trx"
        $testArgs += @("--", "NUnit.NumberOfTestWorkers=1", "Playwright.BrowserName=$engine")
        $timer = [Diagnostics.Stopwatch]::StartNew()
    }
    Write-Information -InformationAction Continue ">> dotnet $($testArgs -join ' ')"
    & dotnet @testArgs
    $testExitCode = $LASTEXITCODE
    if ($MatrixBrowser) {
        $timer.Stop()
        $output = Join-Path $matrixRoot "safe/results.json"
        & (Join-Path $PSScriptRoot "Export-SafeTestReports.ps1") -ResultsDirectory $results -OutputPath $output
        if (!(Test-Path (Join-Path $results "matrix.trx"))) { throw "Matrix produced no TRX." }
        $rows = @(Get-Content $output -Raw | ConvertFrom-Json)
        $os = if (Test-IsMacOS) { "macOS" } else { "Windows" }
        $summary = "Playwright $engine on $os - $($rows.Count) cases in $([math]::Round($timer.Elapsed.TotalSeconds, 1)) seconds."
        Write-Host $summary
        if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $summary -Encoding UTF8 }
        # NUnit includes arguments in parameterized TRX names. Keep them out of the exported report.
        [xml]$report = Get-Content -LiteralPath (Join-Path $results "matrix.trx") -Raw -Encoding UTF8
        $executed = @(foreach ($definition in $report.SelectNodes("//*[local-name()='TestMethod']")) {
            $definition.GetAttribute("className") + "." + $definition.GetAttribute("name").Split('(')[0]
        })
        foreach ($method in $matrixMethods) {
            if ("QueenZone.Web.E2E.$method" -cnotin $executed) { throw "Missing matrix method $method." }
        }
        $assembly = Join-Path (Split-Path $playwrightScript) "QueenZone.Web.E2E.dll"
        & (Join-Path $PSScriptRoot "Assert-E2ESelection.ps1") -Assembly $assembly -Filter $testFilter -Trx (Join-Path $results "matrix.trx") -Subset
    }
    if ($testExitCode -ne 0) {
        throw "dotnet test failed with exit code $testExitCode"
    }
    if ($verifySelection) {
        $assembly = Join-Path (Split-Path $playwrightScript) "QueenZone.Web.E2E.dll"
        $trx = Join-Path $repoRoot "test-results/local-trx/e2e/$trxName"
        & (Join-Path $PSScriptRoot "Assert-E2ESelection.ps1") -Assembly $assembly -Filter $testFilter -Trx $trx -Subset:([bool]$CategoryFilter)
    }

    Write-Information -InformationAction Continue "Run-E2E completed successfully (mode=$Mode)."
}
finally {
    if ($MatrixBrowser) { Remove-Item Env:E2E_EXPECTED_ENGINE -ErrorAction SilentlyContinue }
    Stop-StartedApp
}

exit $testExitCode
