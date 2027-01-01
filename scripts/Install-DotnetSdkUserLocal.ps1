# Installs the current .NET GA SDK for a channel into a user-writable
# directory so framework-dependent tools can run without elevation.
#
# The self-hosted Windows runner (GLORY11, NT AUTHORITY\NETWORK SERVICE)
# cannot use actions/setup-dotnet: that action tries to install into
# C:\Program Files\dotnet, which the service account cannot write
# (see ci.yml web-browser-tests). After #2555, microsoft.sqlpackage
# 170.6.60's net10.0 build requires Microsoft.NETCore.App 10.0.15, but
# Glory11 only has 10.0.9 / 10.0.10 / 10.0.12, so
# "Verify SQLPackage process wrapper" exits -2147450730
# (https://aka.ms/dotnet/app-launch-failed). See #2560.
#
# Installing Channel 10.0 Quality GA (instead of pinning 10.0.15 or
# rolling sqlpackage back) means a later sqlpackage bump that needs
# 10.0.16+ keeps working once that runtime has shipped. The official
# installer is invoked with -NoPath so Program Files and the
# machine-wide / user profile PATH are left alone; only this process
# and, in GitHub Actions, GITHUB_PATH / GITHUB_ENV are updated.
#
# Usage in a workflow job, after checkout and before `dotnet tool restore`:
#   ./scripts/Install-DotnetSdkUserLocal.ps1

[CmdletBinding()]
param(
    [string]$Channel = '11.0',
    [ValidateSet('GA', 'preview', 'daily')]
    [string]$Quality = 'GA',
    [string]$InstallDir,
    [switch]$SelfTest
)

$ErrorActionPreference = 'Stop'
# Progress uses Write-Information (not Write-Host) so these functions keep a
# clean output pipeline (powershelldre:S8677). Continue makes the messages
# visible in the self-hosted Windows runner job log without requiring a
# caller to set InformationPreference.
$InformationPreference = 'Continue'

# Pinned official installer from dotnet/install-scripts. Update the URL and
# SHA256 together if the installer itself needs a refresh.
$script:DotnetInstallScriptCommit = 'ee83f9c42135205be4e0503bd472b6f99c9b7d51'
$script:DotnetInstallScriptUrl = "https://raw.githubusercontent.com/dotnet/install-scripts/$($script:DotnetInstallScriptCommit)/src/dotnet-install.ps1"
$script:DotnetInstallScriptSha256 = '3BB07BC8025211836C1E4F9D3F6A044E55B1FB6EEC518A6C78851D04E210442B'
$script:DotnetInstallShellUrl = "https://raw.githubusercontent.com/dotnet/install-scripts/$($script:DotnetInstallScriptCommit)/src/dotnet-install.sh"
$script:DotnetInstallShellSha256 = '082F7685E156738A1B2E2ED8381A621870D4CE8E8C59278034556F05C186EB2E'

function Set-Tls12 {
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    } catch {
        # Older Windows PowerShell hosts may already be on TLS 1.2, or the
        # protocol enum may reject the assignment. The download will fail
        # clearly if TLS is actually too old.
    }
}

function Test-IsWindowsHost {
    return $env:OS -eq 'Windows_NT'
}

function Get-UserLocalDotnetInstallDir {
    param(
        [string]$ChannelName,
        [string]$Override
    )
    if (-not [string]::IsNullOrWhiteSpace($Override)) {
        return [System.IO.Path]::GetFullPath($Override)
    }
    $leaf = "dotnet-sdk-$ChannelName"
    if (-not [string]::IsNullOrWhiteSpace($env:RUNNER_TOOL_CACHE)) {
        return [System.IO.Path]::GetFullPath((Join-Path $env:RUNNER_TOOL_CACHE $leaf))
    }
    if (-not [string]::IsNullOrWhiteSpace($env:RUNNER_TEMP)) {
        return [System.IO.Path]::GetFullPath((Join-Path $env:RUNNER_TEMP $leaf))
    }
    $homeDir = $env:LOCALAPPDATA
    if ([string]::IsNullOrWhiteSpace($homeDir)) {
        $homeDir = $env:HOME
    }
    if ([string]::IsNullOrWhiteSpace($homeDir)) {
        $homeDir = [Environment]::GetFolderPath('UserProfile')
    }
    if ([string]::IsNullOrWhiteSpace($homeDir)) {
        throw "Unable to resolve a user-writable install directory. Pass -InstallDir."
    }
    return [System.IO.Path]::GetFullPath((Join-Path $homeDir $leaf))
}

function Test-IsSystemDotnetDirectory {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $false
    }

    # Compare the Windows system locations on the raw path first. On Linux,
    # GetFullPath("C:\Program Files\dotnet") is not a meaningful Windows
    # path, but the nightly runner is Windows and must still refuse those
    # directories, and the offline self-test has to cover them everywhere.
    $windowsNormalized = $Path.Replace('/', '\').TrimEnd('\')
    $windowsSystem = @(
        'C:\Program Files\dotnet',
        'C:\Program Files (x86)\dotnet'
    )
    foreach ($candidate in $windowsSystem) {
        if ($windowsNormalized.Equals($candidate, [StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
        if ($windowsNormalized.StartsWith($candidate + '\', [StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    $full = [System.IO.Path]::GetFullPath($Path)
    $unixSystem = @(
        '/usr/share/dotnet',
        '/usr/lib/dotnet',
        '/usr/local/dotnet',
        '/usr/local/share/dotnet'
    )
    $sep = [IO.Path]::DirectorySeparatorChar
    foreach ($candidate in $unixSystem) {
        $candidateFull = $candidate
        try {
            $candidateFull = [System.IO.Path]::GetFullPath($candidate)
        } catch {
            continue
        }
        if ($full.Equals($candidateFull, [StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
        $prefix = $candidateFull.TrimEnd('\', '/') + $sep
        if ($full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }
    return $false
}

function Get-UserLocalDotnetExecutable {
    param([string]$SdkDir)
    $windowsExe = Join-Path $SdkDir 'dotnet.exe'
    if (Test-Path -LiteralPath $windowsExe) {
        return $windowsExe
    }
    $unixExe = Join-Path $SdkDir 'dotnet'
    if (Test-Path -LiteralPath $unixExe) {
        return $unixExe
    }
    throw "dotnet executable was not found under $SdkDir."
}

function Add-GitHubFileLine {
    param(
        [string]$File,
        [string]$Line
    )
    $utf8NoBom = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::AppendAllText($File, $Line + [Environment]::NewLine, $utf8NoBom)
}

function Export-UserLocalDotnet {
    param([string]$SdkDir)
    $env:PATH = $SdkDir + [IO.Path]::PathSeparator + $env:PATH
    $env:DOTNET_ROOT = $SdkDir
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_PATH)) {
        Add-GitHubFileLine -File $env:GITHUB_PATH -Line $SdkDir
    }
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_ENV)) {
        Add-GitHubFileLine -File $env:GITHUB_ENV -Line "DOTNET_ROOT=$SdkDir"
    }
}

function Get-InstallArchitecture {
    $raw = $null
    if (-not [string]::IsNullOrWhiteSpace($env:PROCESSOR_ARCHITEW6432)) {
        $raw = $env:PROCESSOR_ARCHITEW6432
    } elseif (-not [string]::IsNullOrWhiteSpace($env:PROCESSOR_ARCHITECTURE)) {
        $raw = $env:PROCESSOR_ARCHITECTURE
    } else {
        try {
            $raw = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
        } catch {
            $raw = $null
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        switch -Regex ($raw.ToLowerInvariant()) {
            '^(amd64|x64)$' { return 'x64' }
            '^x86$' { return 'x86' }
            '^arm64$' { return 'arm64' }
            '^arm$' { return 'arm' }
        }
    }

    $uname = $null
    try {
        $uname = (& uname -m 2>$null)
    } catch {
        $uname = $null
    }
    if (-not [string]::IsNullOrWhiteSpace($uname)) {
        switch -Regex ([string]$uname.ToLowerInvariant()) {
            '^(x86_64|amd64)$' { return 'x64' }
            '^aarch64$' { return 'arm64' }
            '^armv7' { return 'arm' }
        }
    }

    throw "Unable to detect CPU architecture for dotnet-install.ps1."
}

function Save-PinnedInstallScript {
    param(
        [string]$Url,
        [string]$ExpectedSha256,
        [string]$Destination
    )
    Set-Tls12
    Invoke-WebRequest -Uri $Url -OutFile $Destination -UseBasicParsing
    $actual = (Get-FileHash -Path $Destination -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -ne $ExpectedSha256) {
        throw "Install script SHA256 mismatch for $Url (expected $ExpectedSha256, got $actual). Refusing to run an unexpected installer."
    }
}

function Get-NetCoreAppRuntimes {
    param([string]$DotnetExe)
    $output = & $DotnetExe --list-runtimes
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
        throw "$DotnetExe --list-runtimes exited $LASTEXITCODE."
    }
    return @($output)
}

function Assert-NetCoreAppRuntimePresent {
    param(
        [string]$DotnetExe,
        [string]$ChannelName
    )
    $runtimes = Get-NetCoreAppRuntimes -DotnetExe $DotnetExe
    Write-Information -InformationAction Continue "dotnet --list-runtimes:"
    foreach ($line in $runtimes) {
        Write-Information -InformationAction Continue "  $line"
    }
    $found = @($runtimes | Where-Object { $_ -like "Microsoft.NETCore.App $ChannelName.*" })
    if ($found.Count -eq 0) {
        throw "Installed SDK did not provide Microsoft.NETCore.App $ChannelName.x, which sqlpackage needs to launch."
    }
    Write-Information -InformationAction Continue "Microsoft.NETCore.App $ChannelName runtime is available."
}

function Install-UserLocalDotnetSdk {
    param(
        [string]$ChannelName,
        [string]$QualityName,
        [string]$OverrideDir
    )
    $sdkDir = Get-UserLocalDotnetInstallDir -ChannelName $ChannelName -Override $OverrideDir
    if (Test-IsSystemDotnetDirectory $sdkDir) {
        throw "Refusing to install into the system .NET directory: $sdkDir"
    }

    New-Item -ItemType Directory -Force -Path $sdkDir | Out-Null
    $architecture = Get-InstallArchitecture
    $scriptPath = $null
    try {
        Write-Information -InformationAction Continue "Installing .NET SDK Channel=$ChannelName Quality=$QualityName Architecture=$architecture into $sdkDir"
        if (Test-IsWindowsHost) {
            $scriptPath = Join-Path ([IO.Path]::GetTempPath()) ("dotnet-install-{0}.ps1" -f [guid]::NewGuid().ToString('N'))
            Save-PinnedInstallScript -Url $script:DotnetInstallScriptUrl -ExpectedSha256 $script:DotnetInstallScriptSha256 -Destination $scriptPath
            & $scriptPath -Channel $ChannelName -Quality $QualityName -Architecture $architecture -InstallDir $sdkDir -NoPath
            if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
                throw "dotnet-install.ps1 exited $LASTEXITCODE."
            }
        } else {
            $scriptPath = Join-Path ([IO.Path]::GetTempPath()) ("dotnet-install-{0}.sh" -f [guid]::NewGuid().ToString('N'))
            Save-PinnedInstallScript -Url $script:DotnetInstallShellUrl -ExpectedSha256 $script:DotnetInstallShellSha256 -Destination $scriptPath
            & bash $scriptPath --channel $ChannelName --quality $QualityName --architecture $architecture --install-dir $sdkDir --no-path
            if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
                throw "dotnet-install.sh exited $LASTEXITCODE."
            }
        }
    } finally {
        if ($scriptPath -and (Test-Path -LiteralPath $scriptPath)) {
            Remove-Item -LiteralPath $scriptPath -Force
        }
    }

    Export-UserLocalDotnet -SdkDir $sdkDir
    $dotnet = Get-UserLocalDotnetExecutable -SdkDir $sdkDir
    Write-Information -InformationAction Continue "Using $dotnet"
    & $dotnet --version
    Assert-NetCoreAppRuntimePresent -DotnetExe $dotnet -ChannelName $ChannelName
}

function Invoke-InstallDotnetSdkUserLocalSelfTest {
    $originalToolCache = $env:RUNNER_TOOL_CACHE
    $originalTemp = $env:RUNNER_TEMP
    $originalGithubPath = $env:GITHUB_PATH
    $originalGithubEnv = $env:GITHUB_ENV
    $originalPath = $env:PATH
    $originalRoot = $env:DOTNET_ROOT
    $scratch = Join-Path ([IO.Path]::GetTempPath()) ("qz2560-selftest-{0}" -f [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $scratch | Out-Null
    try {
        $env:RUNNER_TOOL_CACHE = Join-Path $scratch 'tool-cache'
        $env:RUNNER_TEMP = Join-Path $scratch 'runner-temp'
        $env:GITHUB_PATH = $null
        $env:GITHUB_ENV = $null

        $fromCache = Get-UserLocalDotnetInstallDir -ChannelName '10.0' -Override ''
        $expectedCache = [System.IO.Path]::GetFullPath((Join-Path $env:RUNNER_TOOL_CACHE 'dotnet-sdk-10.0'))
        if ($fromCache -ne $expectedCache) {
            throw "RUNNER_TOOL_CACHE install dir was $fromCache, expected $expectedCache."
        }

        $env:RUNNER_TOOL_CACHE = $null
        $fromTemp = Get-UserLocalDotnetInstallDir -ChannelName '10.0' -Override ''
        $expectedTemp = [System.IO.Path]::GetFullPath((Join-Path $env:RUNNER_TEMP 'dotnet-sdk-10.0'))
        if ($fromTemp -ne $expectedTemp) {
            throw "RUNNER_TEMP install dir was $fromTemp, expected $expectedTemp."
        }

        $override = Get-UserLocalDotnetInstallDir -ChannelName '10.0' -Override (Join-Path $scratch 'custom')
        $expectedOverride = [System.IO.Path]::GetFullPath((Join-Path $scratch 'custom'))
        if ($override -ne $expectedOverride) {
            throw "Override install dir was $override, expected $expectedOverride."
        }

        if (-not (Test-IsSystemDotnetDirectory 'C:\Program Files\dotnet')) {
            throw "System directory check missed C:\Program Files\dotnet."
        }
        if (-not (Test-IsSystemDotnetDirectory 'C:\Program Files\dotnet\shared')) {
            throw "System directory check missed a path under C:\Program Files\dotnet."
        }
        if (-not (Test-IsSystemDotnetDirectory '/usr/share/dotnet')) {
            throw "System directory check missed /usr/share/dotnet."
        }
        if (Test-IsSystemDotnetDirectory $expectedOverride) {
            throw "User-writable override was treated as a system .NET directory."
        }

        $githubPath = Join-Path $scratch 'github.path'
        $githubEnv = Join-Path $scratch 'github.env'
        $env:GITHUB_PATH = $githubPath
        $env:GITHUB_ENV = $githubEnv
        Export-UserLocalDotnet -SdkDir $expectedOverride
        if ($env:DOTNET_ROOT -ne $expectedOverride) {
            throw "DOTNET_ROOT was $($env:DOTNET_ROOT), expected $expectedOverride."
        }
        if (-not $env:PATH.StartsWith($expectedOverride + [IO.Path]::PathSeparator)) {
            throw "PATH was not prepended with the user-local SDK directory."
        }
        $pathText = [System.IO.File]::ReadAllText($githubPath)
        $envText = [System.IO.File]::ReadAllText($githubEnv)
        $pathBytes = [BitConverter]::ToString([IO.File]::ReadAllBytes($githubPath))
        $envBytes = [BitConverter]::ToString([IO.File]::ReadAllBytes($githubEnv))
        if ($pathBytes.StartsWith('EF-BB-BF') -or $envBytes.StartsWith('EF-BB-BF')) {
            throw "GITHUB_PATH or GITHUB_ENV was written with a UTF-8 BOM."
        }
        $pathLine = ($pathText -split "`r?`n")[0]
        $envLine = ($envText -split "`r?`n")[0]
        if ($pathLine -ne $expectedOverride) {
            throw "GITHUB_PATH contained '$pathLine', expected '$expectedOverride'."
        }
        if ($envLine -ne "DOTNET_ROOT=$expectedOverride") {
            throw "GITHUB_ENV contained '$envLine', expected 'DOTNET_ROOT=$expectedOverride'."
        }

        if ($script:DotnetInstallScriptSha256.Length -ne 64 -or $script:DotnetInstallShellSha256.Length -ne 64) {
            throw "Pinned installer SHA256 values must be 64 hex characters."
        }
        if ($script:DotnetInstallScriptUrl -notlike "*$($script:DotnetInstallScriptCommit)*" -or $script:DotnetInstallShellUrl -notlike "*$($script:DotnetInstallScriptCommit)*") {
            throw "Installer URLs do not include the pinned commit."
        }

        $architecture = Get-InstallArchitecture
        if (@('x64', 'x86', 'arm64', 'arm') -notcontains $architecture) {
            throw "Detected architecture '$architecture' is not a value dotnet-install.ps1 accepts."
        }

        $selfSource = Get-Content -LiteralPath $PSCommandPath -Raw
        if ($selfSource -match '(?m)^\s*Write-Host\b') {
            throw 'Write-Host remains in Install-DotnetSdkUserLocal.ps1 (powershelldre:S8677). Use Write-Information so progress stays off the output pipeline.'
        }

        $fakeDotnet = Join-Path $scratch $(if (Test-IsWindowsHost) { 'list-runtimes.cmd' } else { 'list-runtimes.sh' })
        if (Test-IsWindowsHost) {
            @(
                '@echo off',
                'if /I "%~1"=="--list-runtimes" (',
                '  echo Microsoft.NETCore.App 10.0.12 [fake]',
                '  echo Microsoft.AspNetCore.App 10.0.12 [fake]',
                '  exit /b 0',
                ')',
                'exit /b 1'
            ) | Set-Content -LiteralPath $fakeDotnet -Encoding ascii
        } else {
            $fakeBody = @'
#!/usr/bin/env bash
if [ "$1" = "--list-runtimes" ]; then
  printf '%s\n' 'Microsoft.NETCore.App 10.0.12 [fake]' 'Microsoft.AspNetCore.App 10.0.12 [fake]'
  exit 0
fi
exit 1
'@
            $utf8NoBom = New-Object System.Text.UTF8Encoding $false
            [System.IO.File]::WriteAllText($fakeDotnet, $fakeBody.Replace("`r`n", "`n"), $utf8NoBom)
            & chmod +x $fakeDotnet
            if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
                throw "chmod +x $fakeDotnet failed."
            }
        }

        $pipeline = @(Assert-NetCoreAppRuntimePresent -DotnetExe $fakeDotnet -ChannelName '10.0')
        if ($pipeline.Count -ne 0) {
            throw "Assert-NetCoreAppRuntimePresent wrote pipeline output: $($pipeline -join ' | ')"
        }

        $information = & {
            Assert-NetCoreAppRuntimePresent -DotnetExe $fakeDotnet -ChannelName '10.0'
        } 6>&1
        $infoText = @($information | ForEach-Object { "$_" }) -join "`n"
        if ($infoText -notlike '*dotnet --list-runtimes:*') {
            throw 'Runtime assertion did not write visible information output.'
        }
        if ($infoText -notlike '*Microsoft.NETCore.App 10.0.12*') {
            throw 'Runtime listing was not written to the information stream.'
        }
        if ($infoText -notlike '*Microsoft.NETCore.App 10.0 runtime is available.*') {
            throw 'Runtime availability message was not written to the information stream.'
        }

        try {
            Assert-NetCoreAppRuntimePresent -DotnetExe $fakeDotnet -ChannelName '9.0'
            throw 'Expected missing-runtime assertion to throw.'
        } catch {
            if ($_.Exception.Message -notlike '*Microsoft.NETCore.App 9.0.x*') {
                throw
            }
        }

        Write-Output "Install-DotnetSdkUserLocal offline directory, PATH, and pin checks passed."
    } finally {
        $env:RUNNER_TOOL_CACHE = $originalToolCache
        $env:RUNNER_TEMP = $originalTemp
        $env:GITHUB_PATH = $originalGithubPath
        $env:GITHUB_ENV = $originalGithubEnv
        $env:PATH = $originalPath
        $env:DOTNET_ROOT = $originalRoot
        if (Test-Path -LiteralPath $scratch) {
            Remove-Item -LiteralPath $scratch -Recurse -Force
        }
    }
}

if ($SelfTest) {
    Invoke-InstallDotnetSdkUserLocalSelfTest
    return
}

Install-UserLocalDotnetSdk -ChannelName $Channel -QualityName $Quality -OverrideDir $InstallDir
