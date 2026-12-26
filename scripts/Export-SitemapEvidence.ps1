# Export fixed fields from captured NUnit output, never the raw TRX or XML body.
[CmdletBinding()]
param(
    [string] $Results = "test-results/local-trx/e2e",
    [string] $OutputPath = "test-results/sitemap-attempts.json",
    [string] $Pattern = "e2e-LiveSite*.trx"
)

$ErrorActionPreference = "Stop"
$rows = [Collections.Generic.List[object]]::new()
$discovery = 0
$missing = 0
if (Test-Path -LiteralPath $Results) {
    foreach ($file in Get-ChildItem -LiteralPath $Results -Filter $Pattern -File) {
        $document = [xml]::new()
        $document.XmlResolver = $null
        try { $document.Load($file.FullName) }
        catch [System.Xml.XmlException] {
            $missing++
            continue
        }
        foreach ($output in $document.SelectNodes("//*[local-name()='UnitTestResult']/*[local-name()='Output']/*[local-name()='StdOut']")) {
            $discovery++
            $previous = $null
            foreach ($line in $output.InnerText -split '\r?\n') {
                if ($line -notmatch '^\s*Sitemap discovery: (.+)$') { continue }
                $event = $Matches[1]
                if ($event -match '^fetching ') {
                    $previous = $null
                }
                elseif ($event -match '^completed (/sitemap(?:-[a-z0-9_-]{1,80})?\.xml)(?:[?#][^\s]*)?: status=(\d{3}|none), (\d+) bytes in (\d+) ms,') {
                    $path = $Matches[1]
                    $section = $path -replace '^/sitemap-', '' -replace '\.xml$', '' -replace '^forum-\d+$', 'forum'
                    if ($path -eq '/sitemap.xml') { $section = 'index' }
                    $number = 1
                    if ($null -ne $previous -and $previous.path -eq $path) { $number = $previous.attempt + 1 }
                    $previous = [pscustomobject]@{
                        discovery = $discovery
                        path = $path
                        section = $section
                        attempt = $number
                        status = $Matches[2]
                        bytes = [long]$Matches[3]
                        milliseconds = [long]$Matches[4]
                        outcome = 'unconfirmed'
                        count = $null
                    }
                    $rows.Add($previous)
                }
                elseif ($event -match '^completed ') {
                    $missing++
                    $previous = $null
                }
                elseif ($null -ne $previous) {
                    if ($event.StartsWith('incomplete sitemap body from ')) {
                        $previous.outcome = 'incomplete'
                    }
                    elseif ($event.EndsWith(' retry succeeded')) {
                        $previous.outcome = 'recovered'
                    }
                    elseif ($event -match '^(?:index|/sitemap\S+) returned (\d+) (?:URLs|child sitemaps) ') {
                        $previous.count = [long]$Matches[1]
                        if ($previous.outcome -eq 'unconfirmed') { $previous.outcome = 'complete' }
                    }
                }
            }
            # A second truncation throws before the normal count is written.
            $failure = $output.ParentNode.SelectSingleNode("*[local-name()='ErrorInfo']/*[local-name()='Message']")
            if ($null -ne $previous -and $previous.outcome -eq 'unconfirmed' -and
                $failure.InnerText -match 'IncompleteSitemapBodyException.*incomplete sitemap body from (/sitemap[^:?#]+)' -and
                $Matches[1] -eq $previous.path) {
                $previous.outcome = 'incomplete'
            }
        }
    }
}
$summary = [ordered]@{
    attempts = $rows
    incomplete = @($rows | Where-Object outcome -eq 'incomplete').Count
    recovered = @($rows | Where-Object outcome -eq 'recovered').Count
    unconfirmed = @($rows | Where-Object outcome -eq 'unconfirmed').Count
    unparsed = $missing
}
$parent = Split-Path -Parent $OutputPath
if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
$summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $OutputPath -Encoding utf8
Write-Host "Sitemap attempts=$($rows.Count) incomplete=$($summary.incomplete) recovered=$($summary.recovered) unconfirmed=$($summary.unconfirmed) unparsed=$missing"
if ($rows.Count -eq 0 -or $missing -gt 0 -or $summary.unconfirmed -gt 0) {
    Write-Host '::warning::Sitemap evidence is incomplete. Inspect the sweep result before counting a clean observation.'
}
