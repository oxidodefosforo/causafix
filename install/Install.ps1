<#
.SYNOPSIS
  Installs CausaFixIt for the current user (default) or for every user of this PC.

.DESCRIPTION
  -Scope User     (default, no administrator rights)
      binaries  -> %AppData%\CausaFix\bin\<year>\
      manifest  -> %AppData%\Autodesk\Revit\Addins\<year>\CausaFix.addin
  -Scope Machine  (administrator rights; the script asks for elevation)
      binaries  -> %ProgramFiles%\CausaFix\<year>\
      manifest  -> %ProgramData%\Autodesk\Revit\Addins\<year>\CausaFix.addin

  Only CausaFixIt files are written. Other add-ins and their manifests are never touched.
  Re-running updates the installation in place. Installing in one scope removes the current user's
  CausaFixIt manifest of the other scope, so Revit never loads CausaFixIt twice.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Install.ps1
  powershell -ExecutionPolicy Bypass -File .\Install.ps1 -Scope Machine
  powershell -ExecutionPolicy Bypass -File .\Install.ps1 -Years 2026
#>
[CmdletBinding()]
param(
    [ValidateSet('User', 'Machine')]
    [string] $Scope = 'User',
    [string[]] $Years = @('2024', '2025', '2026'),
    [string] $PackageRoot = ''
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 can leave $PSScriptRoot empty in param() defaults: resolve the package folder here.
if (-not $PackageRoot) { $PackageRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
$PackageRoot = (Resolve-Path $PackageRoot).Path

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if ($Scope -eq 'Machine' -and -not (Test-Admin)) {
    Write-Host 'Installing for all users needs administrator rights. Requesting elevation...' -ForegroundColor Yellow
    $argList = @('-NoExit', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Scope', 'Machine',
                 '-Years', ($Years -join ','), '-PackageRoot', "`"$PackageRoot`"")
    $p = Start-Process -FilePath 'powershell.exe' -ArgumentList $argList -Verb RunAs -Wait -PassThru
    exit $p.ExitCode
}

# Accept "-Years 2025,2026" passed as one string after elevation.
$Years = @($Years | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

$userAppData = [Environment]::GetFolderPath('ApplicationData')
$programData = [Environment]::GetFolderPath('CommonApplicationData')
$programFiles = [Environment]::GetFolderPath('ProgramFiles')
if (-not $programFiles) { $programFiles = $env:ProgramFiles }

function Get-Paths([string] $scope, [string] $year) {
    if ($scope -eq 'Machine') {
        return @{ Bin = (Join-Path $programFiles "CausaFix\$year"); Addins = (Join-Path $programData "Autodesk\Revit\Addins\$year") }
    }
    return @{ Bin = (Join-Path $userAppData "CausaFix\bin\$year"); Addins = (Join-Path $userAppData "Autodesk\Revit\Addins\$year") }
}

if (Get-Process -Name 'Revit' -ErrorAction SilentlyContinue) {
    Write-Warning 'Revit is running. Close Revit before installing or updating CausaFixIt (its files are locked while Revit runs).'
    exit 1
}

# Installation log next to the add-in logs (%LocalAppData%\CausaFix\Logs), to compare installations between PCs.
$logDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CausaFix\Logs'
try {
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
    Start-Transcript -Path (Join-Path $logDir ("install-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + ".log")) | Out-Null
} catch { }
$buildInfo = Join-Path $PackageRoot 'BUILD.txt'
if (Test-Path $buildInfo) { Get-Content $buildInfo | ForEach-Object { Write-Host $_ } }
Write-Host "Package: $PackageRoot"
Write-Host "Scope: $Scope   User: $env:USERNAME   PowerShell: $($PSVersionTable.PSVersion)"

function Get-CausaFixManifests([string] $year) {
    # Every manifest (any file name, both scopes) that loads CausaFixIt for this Revit year.
    $found = @()
    foreach ($root in @((Join-Path $userAppData "Autodesk\Revit\Addins\$year"), (Join-Path $programData "Autodesk\Revit\Addins\$year"))) {
        if (-not (Test-Path $root)) { continue }
        Get-ChildItem -Path $root -Filter '*.addin' -ErrorAction SilentlyContinue | ForEach-Object {
            try { if ((Get-Content -Raw $_.FullName) -match 'CausaFix\.Addin\.dll') { $found += $_.FullName } } catch { }
        }
    }
    return $found
}

$template = Get-Content -Raw -Path (Join-Path $PackageRoot 'CausaFix.addin.template')
$other = if ($Scope -eq 'Machine') { 'User' } else { 'Machine' }
$installed = @()

foreach ($year in $Years) {
    $source = Join-Path $PackageRoot $year
    if (-not (Test-Path (Join-Path $source 'CausaFix.Addin.dll'))) {
        Write-Host "Revit $year : no binaries in this package - skipped." -ForegroundColor DarkGray
        continue
    }
    $paths = Get-Paths $Scope $year
    # Revit build installed on this PC (to compare with the PC where CausaFixIt works).
    $revitExe = if ($programFiles) { Join-Path $programFiles "Autodesk\Revit $year\Revit.exe" } else { '' }
    if ($revitExe -and (Test-Path $revitExe)) {
        $vi = (Get-Item $revitExe).VersionInfo
        Write-Host "Revit $year : Revit.exe $($vi.ProductVersion) (file $($vi.FileVersion))"
    } else {
        Write-Host "Revit $year : Revit.exe not found in the default folder (Revit may be installed elsewhere)." -ForegroundColor DarkGray
    }
    # An earlier CausaFix / CausaFixIt installation is updated in place: same manifest file, same AddInId, same folders,
    # so Revit shows a single CausaFixIt tab. Profiles, settings, reports and logs live outside the bin folder and are kept.
    if (Test-Path (Join-Path $paths.Addins 'CausaFix.addin')) {
        Write-Host "Revit $year : updating the existing installation (profiles and settings are kept)." -ForegroundColor DarkCyan
    }
    New-Item -ItemType Directory -Force -Path $paths.Bin | Out-Null
    New-Item -ItemType Directory -Force -Path $paths.Addins | Out-Null

    # Replace the previous CausaFix binaries of this year only.
    Get-ChildItem -Path $paths.Bin -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force
    Copy-Item -Path (Join-Path $source '*') -Destination $paths.Bin -Recurse -Force
    if (Test-Path $buildInfo) { Copy-Item $buildInfo (Join-Path $paths.Bin 'BUILD.txt') -Force }
    # Files downloaded from the internet are marked as blocked; Revit may refuse to load them.
    Get-ChildItem -Path $paths.Bin -Recurse -File | Unblock-File

    # Verify the copy: every packaged file must be present with identical content (no stale or partial files).
    $bad = @()
    Get-ChildItem -Path $source -Recurse -File | ForEach-Object {
        $rel = $_.FullName.Substring($source.Length).TrimStart('\')
        $dst = Join-Path $paths.Bin $rel
        if (-not (Test-Path $dst) -or (Get-FileHash $_.FullName).Hash -ne (Get-FileHash $dst).Hash) { $bad += $rel }
    }
    $extra = @(Get-ChildItem -Path $paths.Bin -Filter '*.dll' -File | Where-Object { -not (Test-Path (Join-Path $source $_.Name)) } | ForEach-Object { $_.Name })
    if ($bad.Count -gt 0) { Write-Warning "Revit $year : these files were not copied correctly: $($bad -join ', '). Close Revit and run the installer again." }
    if ($extra.Count -gt 0) { Write-Warning "Revit $year : files that are not part of this package remain in $($paths.Bin): $($extra -join ', ')." }

    $assembly = Join-Path $paths.Bin 'CausaFix.Addin.dll'
    $manifest = $template.Replace('{ASSEMBLY_PATH}', [System.Security.SecurityElement]::Escape($assembly))
    [System.IO.File]::WriteAllText((Join-Path $paths.Addins 'CausaFix.addin'), $manifest, (New-Object System.Text.UTF8Encoding($false)))

    # Never register CausaFix twice: remove this user's manifest of the other scope.
    $otherPaths = Get-Paths $other $year
    $otherManifest = Join-Path $otherPaths.Addins 'CausaFix.addin'
    if (Test-Path $otherManifest) {
        try {
            Remove-Item -Force $otherManifest
            Write-Host "Revit $year : removed the $other installation manifest to avoid loading CausaFixIt twice." -ForegroundColor Yellow
        } catch {
            Write-Warning "Revit $year : a $other installation also exists ($otherManifest). Uninstall it to avoid loading CausaFixIt twice."
        }
    }

    # Any other manifest (either scope, any file name) that loads CausaFixIt would register it twice and may load
    # another copy of its DLLs. It is reported, never deleted here (it may belong to an administrator installation).
    $mine = Join-Path $paths.Addins 'CausaFix.addin'
    $others = @(Get-CausaFixManifests $year | Where-Object { $_ -ne $mine })
    foreach ($o in $others) {
        Write-Warning "Revit $year : another manifest also loads CausaFixIt: $o. Revit could load two installations; remove it (Uninstall-AllUsers.cmd for an all-users installation)."
    }

    Write-Host "Revit $year : installed for $(if ($Scope -eq 'Machine') { 'all users' } else { 'the current user' }) -> $($paths.Bin)" -ForegroundColor Green
    $installed += $year
}

if ($installed.Count -eq 0) {
    Write-Warning 'Nothing was installed: this package contains no binaries for the requested years.'
    try { Stop-Transcript | Out-Null } catch { }
    exit 2
}
Write-Host ''
Write-Host "CausaFixIt installed for Revit $($installed -join ', '). Start Revit and open the 'CausaFixIt' tab." -ForegroundColor Cyan
Write-Host "Logs: $logDir"
try { Stop-Transcript | Out-Null } catch { }
if ($Scope -eq 'Machine') {
    Write-Host 'Note: users who also installed CausaFixIt for themselves should run Uninstall.cmd once, so Revit does not load it twice.' -ForegroundColor DarkYellow
}
