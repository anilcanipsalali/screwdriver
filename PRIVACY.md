# Privacy policy

Screwdriver has no account, no telemetry and no advertising. The developer receives no data from the app.

The app contacts these services:

| Service | When | What is sent | How to turn it off |
|---|---|---|---|
| Microsoft Update Catalog, Windows Update | During a scan | Hardware model IDs such as `PCI\VEN_8086&DEV_15F3`. Device instance IDs, which may contain serial numbers, are never sent. | Turn off *Scan on startup* and *Weekly check*; then a scan runs only when you press Scan. |
| NVIDIA | During a scan, if there is an NVIDIA graphics card | The number of the card model and the Windows version (10 or 11). If you choose to install the driver, the file is downloaded from NVIDIA. | Turn off *Check NVIDIA versions* |
| Microsoft (.NET and Visual C++) | During a scan, and when you update a component | Nothing about your computer; public version lists and setup files are downloaded | Turn off *Check components* |
| GitHub | On startup | A request for the latest Screwdriver version, with the installed version in the request header | Turn off *Check for app updates* |

As with any internet request, these services can see your IP address. Their own privacy policies apply: [Microsoft](https://privacy.microsoft.com/privacystatement), [NVIDIA](https://www.nvidia.com/en-us/about-nvidia/privacy-policy/), [GitHub](https://docs.github.com/site-policy/privacy-policies/github-privacy-statement).

Settings, history, the change log and backups stay on your computer, in `%LOCALAPPDATA%\Screwdriver` and `C:\ProgramData\Screwdriver`. The problem report is shown on screen and leaves your computer only if you copy and share it.
