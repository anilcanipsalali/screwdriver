# Changelog

## 1.9.0

- *Crash tracking*: blue screens and graphics driver errors recorded by Windows are shown in History next to driver changes. If crashes increase after a driver change, you are warned and can go back to the previous driver.
- *What changed?* shows the release notes of a new NVIDIA driver.
- Backups are compressed with Windows' own file compression and take about half the space. An older backup can be compressed from the *Backup and cleanup* tab.
- Fixed the app not starting when automatic backup was on and the settings file had been deleted.

## 1.8.0

- *Repair from backup*: if a device has lost its manufacturer's driver and one of your backups has it, one button restores it. This includes devices that Windows moved to its generic driver.
- *Automatic backup* (off by default): backs up once a month to a folder you choose. Skipped when the drivers have not changed; only the last two automatic backups are kept, and your own backups are never touched.
- Pin a device you do not want to update, from its details.
- The size of the backups kept for going back is shown, and they can be deleted.
- A pending restart is shown until the computer has been restarted.
- The weekly check also covers .NET and Visual C++, and announces each new version once.

## 1.7.0

- NVIDIA graphics drivers can be downloaded from NVIDIA and installed from the app. The file's NVIDIA signature is verified, only the display driver is installed, and the previous driver is backed up first. Windows 10 and early Windows 11 versions cannot open the package, so they still get a link to the download page.

## 1.6.0

- New *Components* tab: shows the installed .NET, Visual C++ and Java versions, updates .NET and Visual C++ with Microsoft's own installers, and marks versions whose support has ended. Nothing is removed, and nothing that is not installed is offered.
- Interrupted downloads continue where they stopped.

## 1.5.0

- Scanning no longer waits when the catalog limits searches: results appear right away and the rest is completed in the background.
- About half as many searches are needed for the first results, and unchanged empty results are remembered for a week.
- Fixed devices shown as "Could not be checked" only because the search limit was reached.

## 1.4.1

- The *Update and reopen* button also works while a scan is running, and shows the download progress.

## 1.4.0

- New themes: Sand, Gray, Midnight and Black, with previews in Settings.
- Redesigned accent colors; Indigo and Gray added.
- Backing up starts in the folder used last time.

## 1.3.1

- The record file in backup folders is now named `backup.json` instead of `yedek.json`. Older backups still work.
- Text stored in files no longer depends on the interface language.

## 1.3.0

- Choose which drivers to restore from a backup; each one shows whether you already have it.
- Verify a backup: checks for missing or damaged files and for valid signatures. Full content checks need a backup made with 1.3 or later.
- What's new is shown in the app after an update.

## 1.2.0

- Device details with the driver's signer, install time and history.
- Search box that also covers devices that come with Windows.
- Motherboard model and BIOS version.
- Problem report without personal information.
- GPL-3.0 license.

## 1.1.0

- First public release.
