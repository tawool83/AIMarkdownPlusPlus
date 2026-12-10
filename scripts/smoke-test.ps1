<#
.SYNOPSIS
  Loads the built plugin into a portable Notepad++ and checks that it starts.

.DESCRIPTION
  Design Ref: section 2.5 (M0 pass condition) of docs/02-design/features/ai-markdown-plusplus.design.md

  Copies dist\AIMarkdownPlusPlus into <NppDir>\plugins, starts Notepad++ with AIMDPP_SMOKE=1
  and waits for the plugin to log "SMOKE PASS". In that mode the plugin opens its panel on
  startup, waits for the bundled web page to report app.ready, then closes Notepad++.

  One run verifies: native exports, dependency loading from the plugin folder,
  the WebView2 control inside the docking panel, and the host <-> web message channel.

  Use a portable Notepad++ (one that has doLocalConf.xml) so that the installed
  Notepad++ and its settings are left alone.

  Keep this file ASCII-only: Windows PowerShell 5.1 reads a BOM-less script as ANSI.

.EXAMPLE
  dotnet build AIMarkdownPlusPlus.sln -c Release
  .\scripts\smoke-test.ps1 -NppDir C:\tools\npp.8.5.7.portable.x64
#>
param(
    [Parameter(Mandatory)] [string] $NppDir,
    [int] $TimeoutSeconds = 60,
    # Markdown document to open. Defaults to tests\samples\sub\smoke.md.
    [string] $Sample
)

$ErrorActionPreference = 'Stop'

$pluginName = 'AIMarkdownPlusPlus'
$repoRoot = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $repoRoot "dist\$pluginName"
$exe = Join-Path $NppDir 'notepad++.exe'
$sample = if ($Sample) { $Sample } else { Join-Path $repoRoot 'tests\samples\sub\smoke.md' }

if (-not (Test-Path $dist)) { throw "Build output not found: $dist. Run 'dotnet build -c Release' first." }
if (-not (Test-Path $exe)) { throw "notepad++.exe not found in $NppDir" }
if (-not (Test-Path $sample)) { throw "Sample document not found: $sample" }
if (-not (Test-Path (Join-Path $NppDir 'doLocalConf.xml'))) {
    throw "$NppDir is not a portable Notepad++ (doLocalConf.xml is missing). Refusing to touch an installed copy."
}

$target = Join-Path $NppDir "plugins\$pluginName"
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
Copy-Item $dist $target -Recurse

$log = Join-Path $NppDir "plugins\Config\$pluginName\plugin.log"
if (Test-Path $log) { Remove-Item $log -Force }

$env:AIMDPP_SMOKE = '1'
try {
    $process = Start-Process -FilePath $exe -ArgumentList '-multiInst', '-nosession', '-notabbar', ('"' + $sample + '"') -PassThru
}
finally {
    Remove-Item Env:\AIMDPP_SMOKE
}

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$passed = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 500
    if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'SMOKE (PASS|FAIL)' -Quiet)) {
        $passed = [bool](Select-String -Path $log -Pattern 'SMOKE PASS' -Quiet)
        break
    }
    if ($process.HasExited) { break }
}

# Give Notepad++ a moment to close by itself, then make sure it is gone.
if (-not $process.HasExited) { $null = $process.WaitForExit(5000) }
if (-not $process.HasExited) { $process.Kill() }

Write-Host '--- plugin.log ---'
if (Test-Path $log) { Get-Content $log -Encoding UTF8 | Write-Host } else { Write-Host '(no log written: the plugin was not loaded)' }
Write-Host '------------------'

# A pass also needs a clean log: no errors, no warnings (blocked navigation, failed images, ...).
if ($passed -and (Select-String -Path $log -Pattern ' (ERROR|WARN) ' -Quiet)) {
    Write-Host 'The log contains errors or warnings.'
    $passed = $false
}

if ($passed) {
    Write-Host 'SMOKE TEST PASSED'
    exit 0
}

Write-Host 'SMOKE TEST FAILED'
exit 1
