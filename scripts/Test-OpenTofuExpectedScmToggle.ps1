<#
.SYNOPSIS
  Detects a plan whose only change is the temp-veronica SCM action toggle.

.DESCRIPTION
  Nightly drift should not open an issue when live temp-veronica is Allow
  and the plan only sets it back to Deny. Comparisons are case-sensitive.
  Any other SCM restriction change, extra resource, or attribute still
  counts as real drift.

  Writes expected_toggle=true|false to GITHUB_OUTPUT when that file is set.
  Never prints IP addresses.

.EXAMPLE
  ./scripts/Test-OpenTofuExpectedScmToggle.ps1 -PlanJsonPath plan.json

.EXAMPLE
  ./scripts/Test-OpenTofuExpectedScmToggle.ps1 -SelfTest
#>
[CmdletBinding(DefaultParameterSetName = "Check")]
param(
    [Parameter(Mandatory = $true, ParameterSetName = "Check")]
    [string]$PlanJsonPath,

    [Parameter(Mandatory = $true, ParameterSetName = "SelfTest")]
    [switch]$SelfTest
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$script:TempVeronicaRuleName = "temp-veronica"
$script:ProductionWebAppAddress = "module.azure_web_target.azurerm_linux_web_app.production"

function Test-IsMaterialPlanChange {
    param($ResourceChange)

    if ($null -eq $ResourceChange -or $null -eq $ResourceChange.change) {
        return $false
    }

    $actions = @()
    if ($null -ne $ResourceChange.change.actions) {
        $actions = @($ResourceChange.change.actions)
    }

    $material = @($actions | Where-Object { $_ -cnotin @("no-op", "read") })
    return $material.Count -gt 0
}

function Get-ObjectPropertyNames {
    param($Value)

    if ($Value -is [System.Collections.IDictionary]) {
        return $Value.Keys
    }

    foreach ($property in $Value.PSObject.Properties) {
        $property.Name
    }
}

function Get-ObjectPropertyValue {
    param($Value, [string]$Name)

    # Return the value as one pipeline item, even for an empty or singleton array.
    if ($Value -is [System.Collections.IDictionary]) {
        return ,$Value[$Name]
    }

    return ,$Value.PSObject.Properties[$Name].Value
}

function Test-PlanObjectsEqual {
    param($Before, $After)

    # Collect each side separately. Adding two single-property results concatenates their names.
    $beforeNames = @(Get-ObjectPropertyNames -Value $Before)
    $afterNames = @(Get-ObjectPropertyNames -Value $After)
    if ($beforeNames.Count -ne $afterNames.Count) {
        return $false
    }

    foreach ($name in $beforeNames) {
        if ($afterNames -cnotcontains $name) {
            return $false
        }

        $beforeValue = Get-ObjectPropertyValue -Value $Before -Name $name
        $afterValue = Get-ObjectPropertyValue -Value $After -Name $name
        if (-not (Test-PlanValuesEqual -Before $beforeValue -After $afterValue)) {
            return $false
        }
    }

    return $true
}

function Test-PlanArraysEqual {
    param($Before, $After)

    if ($Before.Count -ne $After.Count) {
        return $false
    }

    for ($index = 0; $index -lt $Before.Count; $index++) {
        if (-not (Test-PlanValuesEqual -Before $Before[$index] -After $After[$index])) {
            return $false
        }
    }

    return $true
}

function Test-PlanValuesEqual {
    param($Before, $After)

    if ($Before -is [array] -and $After -is [array]) {
        return Test-PlanArraysEqual -Before $Before -After $After
    }

    $beforeIsObject = $Before -is [System.Collections.IDictionary] -or $Before -is [System.Management.Automation.PSCustomObject]
    $afterIsObject = $After -is [System.Collections.IDictionary] -or $After -is [System.Management.Automation.PSCustomObject]
    if ($beforeIsObject -and $afterIsObject) {
        return Test-PlanObjectsEqual -Before $Before -After $After
    }

    return [object]::Equals($Before, $After)
}

function Get-NamedScmRestriction {
    param($WebApp, [string]$Name)

    if ($null -eq $WebApp) {
        return $null
    }

    $matchingRules = [System.Collections.Generic.List[object]]::new()
    foreach ($siteConfig in @($WebApp.site_config)) {
        if ($null -eq $siteConfig) {
            continue
        }

        foreach ($rule in @($siteConfig.scm_ip_restriction)) {
            if ($null -ne $rule -and [string]$rule.name -ceq $Name) {
                $matchingRules.Add($rule)
            }
        }
    }

    if ($matchingRules.Count -ne 1) {
        return $null
    }

    return $matchingRules[0]
}

function Test-IsExpectedTempVeronicaActionToggle {
    param($ResourceChanges)

    $material = @($ResourceChanges | Where-Object { Test-IsMaterialPlanChange -ResourceChange $_ })
    if ($material.Count -ne 1) {
        return $false
    }

    $resourceChange = $material[0]
    if ([string]$resourceChange.address -cne $script:ProductionWebAppAddress) {
        return $false
    }

    $actions = @($resourceChange.change.actions)
    if ($actions.Count -ne 1 -or $actions[0] -cne "update") {
        return $false
    }

    $beforeRule = Get-NamedScmRestriction -WebApp $resourceChange.change.before -Name $script:TempVeronicaRuleName
    $afterRule = Get-NamedScmRestriction -WebApp $resourceChange.change.after -Name $script:TempVeronicaRuleName
    if ($null -eq $beforeRule -or $null -eq $afterRule) {
        return $false
    }

    # Config always declares Deny. Only a live Allow flipped back is expected.
    if ([string]$beforeRule.action -cne "Allow" -or [string]$afterRule.action -cne "Deny") {
        return $false
    }

    $savedBefore = [string]$beforeRule.action
    $savedAfter = [string]$afterRule.action
    try {
        $beforeRule.action = "Deny"
        $afterRule.action = "Deny"
        return Test-PlanValuesEqual -Before $resourceChange.change.before -After $resourceChange.change.after
    }
    finally {
        $beforeRule.action = $savedBefore
        $afterRule.action = $savedAfter
    }
}

function Write-ExpectedToggleOutput {
    param([bool]$Expected)

    $label = if ($Expected) { "true" } else { "false" }
    if ($env:GITHUB_OUTPUT) {
        Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "expected_toggle=$label"
    }

    if ($Expected) {
        Write-Output "Plan only toggles the temp-veronica SCM action; treat as an expected operator window."
    }
    else {
        Write-Output "Plan is not an expected temp-veronica SCM action toggle."
    }
}

function New-WebAppChange {
    param(
        [string]$Address = $script:ProductionWebAppAddress,
        [string[]]$Actions = @("update"),
        [string]$BeforeAction = "Allow",
        [string]$AfterAction = "Deny",
        [string]$BeforeName = "temp-veronica",
        [string]$AfterName = "temp-veronica",
        [string]$BeforeIp = "192.0.2.10/32",
        [string]$AfterIp = "192.0.2.10/32",
        [hashtable]$BeforeExtra = @{},
        [hashtable]$AfterExtra = @{}
    )

    function New-App {
        param([string]$Action, [string]$Name, [string]$IpAddress, [hashtable]$Extra)

        $rule = [pscustomobject]@{
            name       = $Name
            action     = $Action
            priority   = 100
            ip_address = $IpAddress
            headers    = @()
        }
        $siteConfig = [pscustomobject]@{
            scm_use_main_ip_restriction       = $false
            scm_ip_restriction_default_action = "Deny"
            scm_ip_restriction                = @($rule)
        }
        $app = [ordered]@{
            name        = "queenzone-prod"
            site_config = @($siteConfig)
        }
        foreach ($key in $Extra.Keys) {
            $app[$key] = $Extra[$key]
        }

        return [pscustomobject]$app
    }

    return [pscustomobject]@{
        address = $Address
        change  = [pscustomobject]@{
            actions = $Actions
            before  = (New-App -Action $BeforeAction -Name $BeforeName -IpAddress $BeforeIp -Extra $BeforeExtra)
            after   = (New-App -Action $AfterAction -Name $AfterName -IpAddress $AfterIp -Extra $AfterExtra)
        }
    }
}

if ($PSCmdlet.ParameterSetName -eq "SelfTest") {
    $failures = [System.Collections.Generic.List[string]]::new()

    if (-not (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange)))) {
        $failures.Add("Expected an Allow-to-Deny temp-veronica action toggle to be recognised.")
    }

    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange -BeforeAction "Deny" -AfterAction "Allow"))) {
        $failures.Add("Expected a Deny-to-Allow temp-veronica action toggle not to be treated as expected.")
    }

    $noOp = New-WebAppChange
    $noOp.change.actions = @("no-op")
    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @($noOp)) {
        $failures.Add("Expected a no-op not to be treated as a toggle.")
    }

    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange -Address "module.azure_web.azurerm_linux_web_app.production"))) {
        $failures.Add("Expected a non-production web app address not to be treated as a toggle.")
    }

    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange -AfterName "github-deploy-1-1"))) {
        $failures.Add("Expected a renamed SCM rule not to be treated as a toggle.")
    }

    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange -AfterName "TEMP-VERONICA"))) {
        $failures.Add("Expected a case-only SCM rule name change not to be treated as a toggle.")
    }

    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange -AfterIp "192.0.2.99/32"))) {
        $failures.Add("Expected an IP change not to be treated as a toggle.")
    }

    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange -AfterExtra @{ https_only = $false }))) {
        $failures.Add("Expected an extra web-app attribute change not to be treated as a toggle.")
    }

    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange -BeforeExtra @{ some_setting = "ABC" } -AfterExtra @{ some_setting = "abc" }))) {
        $failures.Add("Expected a case-only extra attribute change not to be treated as a toggle.")
    }

    # A single managed tag is a common shape on the production web app.
    $nestedChanges = @(
        @{ Case = "single tag"; Before = @{ tag = "old" }; After = @{ tag = "new" } }
        @{ Case = "key added"; Before = @{ tag = "old" }; After = @{ tag = "old"; extra = "new" } }
        @{ Case = "key removed"; Before = @{ tag = "old" }; After = @{} }
        @{ Case = "key renamed"; Before = @{ tag = "old" }; After = @{ renamed = "old" } }
        @{ Case = "key case"; Before = @{ tag = "old" }; After = @{ Tag = "old" } }
        @{ Case = "missing versus null"; Before = @{}; After = @{ tag = $null } }
        @{ Case = "empty list"; Before = @(); After = $null }
        @{ Case = "singleton list"; Before = @("one"); After = "one" }
        @{ Case = "list order"; Before = @("one", "two"); After = @("two", "one") }
    )
    foreach ($case in $nestedChanges) {
        $change = New-WebAppChange -BeforeExtra @{ nested = $case.Before } -AfterExtra @{ nested = $case.After }
        # Match the ConvertFrom-Json object and array types used for real plans.
        $fromJson = $change | ConvertTo-Json -Depth 20 | ConvertFrom-Json
        if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @($fromJson)) {
            $failures.Add("Expected nested drift to be reported for $($case.Case).")
        }
    }

    $reordered = New-WebAppChange -BeforeExtra @{ tags = [ordered]@{ a = 1; b = 2 } } -AfterExtra @{ tags = [ordered]@{ b = 2; a = 1 } }
    if (-not (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @($reordered))) {
        $failures.Add("Property order alone should not count as drift.")
    }

    $second = New-WebAppChange -Address "azurerm_resource_group.production" -BeforeExtra @{ location = "canadaeast" } -AfterExtra @{ location = "australiaeast" }
    if (Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @((New-WebAppChange), $second)) {
        $failures.Add("Expected a second material change not to be treated as a toggle.")
    }

    if ($failures.Count -gt 0) {
        $failures | ForEach-Object { Write-Error $_ }
        exit 1
    }

    Write-Output "Test-OpenTofuExpectedScmToggle self-test passed."
    exit 0
}

if (-not (Test-Path -LiteralPath $PlanJsonPath)) {
    throw "Plan JSON not found at $PlanJsonPath."
}

$plan = Get-Content -LiteralPath $PlanJsonPath -Raw | ConvertFrom-Json
$expected = Test-IsExpectedTempVeronicaActionToggle -ResourceChanges @($plan.resource_changes)
Write-ExpectedToggleOutput -Expected $expected
exit 0
