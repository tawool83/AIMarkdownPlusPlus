<#
.SYNOPSIS
  Turns static methods of a managed assembly into native DLL exports.

.DESCRIPTION
  Design Ref: section 2.5 of docs/02-design/features/ai-markdown-plusplus.design.md

  Notepad++ looks for native exports (isUnicode, setInfo, ...) in a plugin DLL.
  The C# compiler cannot emit them, so the IL is round-tripped:
    1. ildasm disassembles the assembly to IL text.
    2. ".export [n] as name" is inserted as the first line of each listed method
       of the given class.
    3. The ILONLY flag is cleared and ilasm reassembles an x64 DLL.
  No PDB is produced for the exported DLL.

  Keep this file ASCII-only: Windows PowerShell 5.1 reads a BOM-less script as ANSI.
#>
param(
    [Parameter(Mandatory)] [string] $Assembly,
    [Parameter(Mandatory)] [string] $Output,
    [Parameter(Mandatory)] [string] $ILDasm,
    [Parameter(Mandatory)] [string] $ILAsm,
    [Parameter(Mandatory)] [string] $ClassName,
    [Parameter(Mandatory)] [string] $Functions,
    [Parameter(Mandatory)] [string] $WorkDir
)

$ErrorActionPreference = 'Stop'

$names = @($Functions.Split(';', [System.StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
if ($names.Count -eq 0) { throw "No function names to export." }

if (Test-Path $WorkDir) { Remove-Item $WorkDir -Recurse -Force }
New-Item -ItemType Directory -Path $WorkDir | Out-Null

$ilPath = Join-Path $WorkDir 'plugin.il'
$resPath = Join-Path $WorkDir 'plugin.res'

# 1. Disassemble
& $ILDasm $Assembly "-out=$ilPath" -utf8 | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $ilPath)) { throw "ildasm failed (exit $LASTEXITCODE)" }

# 2. Insert the export directives
$lines = [System.IO.File]::ReadAllLines($ilPath, [System.Text.Encoding]::UTF8)
$result = New-Object System.Collections.Generic.List[string]

# ildasm declares a class either by its full name or, inside a .namespace block, by its short name.
$shortClass = $ClassName.Split('.')[-1]
$classPattern = '^\s*\.class\s.*\b(' + [regex]::Escape($ClassName) + '|' + [regex]::Escape($shortClass) + ')\s*$'

$inClass = $false
$classDepth = 0
$depth = 0
$header = $null
$exported = New-Object System.Collections.Generic.List[string]
$corflagsPatched = $false

foreach ($line in $lines) {
    $trim = $line.Trim()

    if ($trim -match '^\.corflags\s') {
        # An image with exports (vtfixups) cannot be ILONLY.
        $result.Add('.corflags 0x00000000')
        $corflagsPatched = $true
        continue
    }

    if (-not $inClass -and $line -match $classPattern) {
        $inClass = $true
        $classDepth = $depth
    }

    if ($inClass -and $null -eq $header -and $trim.StartsWith('.method ')) {
        $header = $trim
    }
    elseif ($null -ne $header -and $trim -ne '{') {
        $header += ' ' + $trim
    }

    if ($trim -eq '{') {
        $depth++
        $result.Add($line)
        if ($null -ne $header) {
            foreach ($name in $names) {
                if ($header -match ('\s' + [regex]::Escape($name) + '\(') -and $header -match '\bstatic\b') {
                    if ($exported.Contains($name)) { throw "Duplicate export name: $name" }
                    $exported.Add($name)
                    $result.Add("    .export [$($exported.Count)] as $name")
                }
            }
            $header = $null
        }
        continue
    }

    if ($trim.StartsWith('}')) {
        $depth--
        if ($inClass -and $depth -eq $classDepth) { $inClass = $false }
    }

    $result.Add($line)
}

$missing = @($names | Where-Object { -not $exported.Contains($_) })
if ($missing.Count -gt 0) { throw "Methods not found in ${ClassName}: $($missing -join ', ')" }
if (-not $corflagsPatched) { throw "No .corflags directive found." }

$utf8Bom = New-Object System.Text.UTF8Encoding($true)
[System.IO.File]::WriteAllLines($ilPath, $result, $utf8Bom)

# 3. Reassemble
$outDir = Split-Path $Output -Parent
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

$asmArgs = @($ilPath, '/dll', '/x64', '/quiet', "/output=$Output")
if (Test-Path $resPath) { $asmArgs += "/resource=$resPath" }

Push-Location $WorkDir   # ilasm resolves the .resources files ildasm wrote from the current directory
try {
    $log = & $ILAsm @asmArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw "ilasm failed (exit $LASTEXITCODE)`n$($log -join "`n")" }
}
finally { Pop-Location }

Write-Host "Native exports ($($exported.Count)): $($exported -join ', ') -> $Output"
