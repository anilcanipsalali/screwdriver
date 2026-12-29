<#
.SYNOPSIS
  Yayımlanmış bir Screwdriver sürümü için winget manifestlerini üretir ve doğrular.
.EXAMPLE
  .\packaging\New-WingetManifest.ps1 -Version 1.2.0
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$Output = (Join-Path $PSScriptRoot 'out')
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$id = 'anilcanipsalali.Screwdriver'
$repo = 'https://github.com/anilcanipsalali/screwdriver'
$schema = '1.12.0'

$release = Invoke-RestMethod "https://api.github.com/repos/anilcanipsalali/screwdriver/releases/tags/v$Version" -Headers @{ 'User-Agent' = 'screwdriver-packaging' }
$asset = $release.assets | Where-Object name -eq 'Screwdriver.exe'
if (-not $asset) { throw "v$Version has no Screwdriver.exe" }
$hash = ($asset.digest -replace '^sha256:', '').ToUpperInvariant()
if ($hash -notmatch '^[0-9A-F]{64}$') { throw 'GitHub gave no SHA-256 digest' }
$date = ([datetime]$release.published_at).ToString('yyyy-MM-dd')

function Write-Manifest([string]$Name, [string]$Type, [string]$Body) {
    $text = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$Type.$schema.schema.json`n`nPackageIdentifier: $id`nPackageVersion: $Version`n$($Body.Trim() -replace "`r", '')`nManifestType: $Type`nManifestVersion: $schema`n"
    [IO.File]::WriteAllText((Join-Path $folder "$id$Name.yaml"), $text, (New-Object Text.UTF8Encoding $false))
}

$folder = Join-Path $Output "manifests/a/anilcanipsalali/Screwdriver/$Version"
New-Item -ItemType Directory -Force $folder | Out-Null

Write-Manifest '' 'version' 'DefaultLocale: en-US'
Write-Manifest '.installer' 'installer' @"
MinimumOSVersion: 10.0.19041.0
InstallerType: portable
Commands:
- screwdriver
ReleaseDate: $date
Installers:
- Architecture: x64
  InstallerUrl: $($asset.browser_download_url)
  InstallerSha256: $hash
"@
Write-Manifest '.locale.en-US' 'defaultLocale' @"
PackageLocale: en-US
Publisher: anilcanipsalali
PublisherUrl: https://github.com/anilcanipsalali
PublisherSupportUrl: $repo/issues
PrivacyUrl: $repo/blob/main/PRIVACY.md
PackageName: Screwdriver
PackageUrl: $repo
License: GPL-3.0
LicenseUrl: $repo/blob/main/LICENSE
ShortDescription: Ad-free driver updater that uses the Microsoft Update Catalog and Windows Update.
Description: |-
  Finds driver updates in the Microsoft Update Catalog and Windows Update and installs them only after you approve.
  Checks that the device still works afterwards and can roll back, back up, restore and clean up drivers.
  No ads, no account, no telemetry. The interface is available in English and Turkish.
Tags:
- driver
- driver-backup
- driver-updater
- drivers
ReleaseNotesUrl: $repo/releases/tag/v$Version
"@
Write-Manifest '.locale.tr-TR' 'locale' @"
PackageLocale: tr-TR
ShortDescription: Microsoft Update Catalog ve Windows Update kullanan, reklamsız sürücü güncelleyici.
"@

winget validate --manifest $folder
if ($LASTEXITCODE -ne 0) { throw 'winget validate failed' }
$folder
