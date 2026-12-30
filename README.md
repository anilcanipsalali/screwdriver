# Screwdriver

[![Tests](https://github.com/anilcanipsalali/screwdriver/actions/workflows/tests.yml/badge.svg)](https://github.com/anilcanipsalali/screwdriver/actions/workflows/tests.yml) · [Türkçe](README.tr.md)

A small, ad-free driver updater for Windows. It finds newer drivers in Microsoft's own sources, installs them only after you approve, and checks that the device still works.

No ads, no account, no telemetry, no background service. The interface is available in English and Turkish.

## Download

Get `Screwdriver.exe` from the [latest release](https://github.com/anilcanipsalali/screwdriver/releases/latest) and run it; there is no installer. Requires 64-bit Windows 10 (2004) or Windows 11.

The file is not digitally signed yet, so Windows may show a SmartScreen warning the first time. You can compare its SHA-256 hash with the one shown on the release page.

## What it does

- **Updates drivers** from the [Microsoft Update Catalog](https://www.catalog.update.microsoft.com/) and Windows Update. A package is offered only if it fits the device, the Windows version and the architecture, and is newer than what is installed.
- **Checks the device after installing.** If Windows reports a problem, it offers to go back to the previous driver, which was backed up first.
- **Shows devices with problems** and the first thing to try.
- **Backs up and restores** manufacturer drivers, for example before formatting. You can verify a backup and choose which drivers to restore; no internet is needed.
- **Repairs from a backup**: if a device has lost its manufacturer's driver, or Windows moved it to a generic one, and one of your backups has the driver, one button restores it.
- **Optional monthly backup** to a folder you choose. It is skipped when the drivers have not changed, keeps its last two backups and never touches yours.
- **Pins devices** you do not want to update.
- **Tracks crashes**: blue screens and graphics driver errors recorded by Windows are listed next to driver changes, with a warning if they increase after one.
- **Cleans up** old driver packages that were replaced by newer ones and are not in use.
- **Logs driver changes** made by other programs, with the time and, when Windows recorded it, the program.
- **Installs new NVIDIA graphics drivers** when you ask. The package comes directly from NVIDIA, its signature is verified, and only the display driver is installed. On Windows 10 and early Windows 11 versions, which cannot open the package, it links to the download page instead.
- **Updates shared components**: newer .NET and Visual C++ versions from Microsoft, only for the ones already installed. It also shows Java and marks versions whose support has ended.
- **Shows the BIOS version** with a link to the manufacturer. It never updates the BIOS.
- **Optional weekly check** of drivers, .NET and Visual C++ that runs without a window and notifies you only when there is something new.

## What it changes on your computer

Scanning changes nothing and needs no administrator rights. Installing, rolling back, restoring and cleaning up are done only when you ask, and Windows shows an administrator prompt each time. Drivers are installed with Windows' own `pnputil`; signature checks are never turned off, and a restore point is created first unless you turn that off.

Two settings add something to Windows, and both are off by default: the weekly check adds a scheduled task named `ScrewdriverWeeklyCheck`, and *Show in Start menu* adds a shortcut.

## Uninstall

1. In Settings, turn off *Weekly check* and *Show in Start menu*.
2. Delete `Screwdriver.exe`.
3. To remove its data as well, delete `%LOCALAPPDATA%\Screwdriver` and `C:\ProgramData\Screwdriver`. The second folder holds automatic backups of replaced drivers.

Drivers you installed stay in place.

## Privacy policy

See [PRIVACY.md](PRIVACY.md). In short: only hardware model IDs are sent to Microsoft, only the graphics card model number to NVIDIA, and only a version check to GitHub.

## Code signing policy

See [CODE_SIGNING.md](CODE_SIGNING.md). Releases are built by GitHub Actions from this repository. They are not signed yet.

## Reporting a problem

Open *Settings → Show report*, copy the report and paste it into a [new issue](https://github.com/anilcanipsalali/screwdriver/issues/new?template=bug_report.md). User name, computer name and serial numbers are left out.

## Build

Requires the .NET SDK 6 or later. The result is a single `.exe` that runs on the .NET Framework 4.8 included in Windows.

```powershell
dotnet test -c Release
```

```powershell
dotnet build src/Screwdriver -c Release -o dist
```

More detail on how it works is in the [Turkish README](README.tr.md).

## License

[GPL-3.0](LICENSE). Copyright (C) 2026 anilcanipsalali. This program comes with absolutely no warranty.

Screwdriver is not affiliated with Microsoft, NVIDIA or any hardware manufacturer.
