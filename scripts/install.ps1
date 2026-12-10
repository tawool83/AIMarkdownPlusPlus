<#
.SYNOPSIS
  Installs (or removes) the built plugin in a Notepad++ installation.

.DESCRIPTION
  Copies dist\AIMarkdownPlusPlus to <NppDir>\plugins\AIMarkdownPlusPlus, replacing an older copy.
  Build first:  dotnet build AIMarkdownPlusPlus.sln -c Release

  Notepad++ must be closed: it keeps the plugin DLLs locked while it runs.
  Installing under "C:\Program Files" needs an elevated (administrator) PowerShell.

  Settings, the log and the WebView2 profile live in the Notepad++ plugin config folder
  (%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus for an installed Notepad++).
  This script leaves them alone, also with -Uninstall.

  Keep this file ASCII-only: Windows PowerShell 5.1 reads a BOM-less script as ANSI.

.EXAMPLE
  .\scripts\install.ps1

.EXAMPLE
  .\scripts\install.ps1 -NppDir C:\tools\npp.8.5.7.portable.x64

.EXAMPLE
  .\scripts\install.ps1 -Uninstall
#>
param(
    # Folder that contains notepad++.exe.
    [string] $NppDir = (Join-Path $env:ProgramFiles 'Notepad++'),
    # Remove the plugin instead of installing it.
    [switch] $Uninstall
)

$ErrorActionPreference = 'Stop'

$pluginName = 'AIMarkdownPlusPlus'
$repoRoot = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $repoRoot "dist\$pluginName"
$exe = Join-Path $NppDir 'notepad++.exe'
$target = Join-Path $NppDir "plugins\$pluginName"

if (-not (Test-Path $exe)) { throw "notepad++.exe not found in $NppDir. Pass the folder with -NppDir." }
if (-not $Uninstall) {
    if (-not (Test-Path (Join-Path $dist "$pluginName.dll"))) {
        throw "Build output not found: $dist. Run 'dotnet build AIMarkdownPlusPlus.sln -c Release' first."
    }
}

# A running Notepad++ from this folder has the DLLs locked.
$exePath = (Resolve-Path $exe).Path
$running = Get-Process -Name 'notepad++' -ErrorAction SilentlyContinue |
    Where-Object { try { $_.Path -eq $exePath } catch { $false } }
if ($running) { throw "Notepad++ ($exePath) is running. Close it and run this script again." }

try {
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }

    if ($Uninstall) {
        Write-Host "Removed $target"
        Write-Host 'Settings and logs were kept. Delete the plugin config folder by hand if you do not need them.'
        exit 0
    }

    Copy-Item $dist $target -Recurse
}
catch [System.UnauthorizedAccessException] {
    throw "No permission to write to $target. Run this script from an elevated (administrator) PowerShell."
}

# ProductVersion looks like "0.1.0+<commit>"; show the version part only.
$version = ((Get-Item (Join-Path $target "$pluginName.dll")).VersionInfo.ProductVersion -split '\+')[0]
Write-Host "Installed $pluginName $version to $target"
Write-Host 'Start Notepad++ and open Plugins > AIMarkdownPlusPlus.'
