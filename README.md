# OptiScaler Updater

**Development build** · The changes in the [changelog](CHANGELOG.md) are awaiting live installation and in-game testing. The [latest release](https://github.com/kobe09/OptiScalerUpdater/releases/latest) may have different options.

Windows x64 updater for runner folders of any name. Choose OptiScaler Nightly + MFGUnlocker (default) or ShyVortex/dlss-unlocked standalone (includes XeMFG for AMD and Intel, up to 6x).

## Use

1. Build `OptiScaler-Updater.exe` using the [build instructions](#build) to try the unreleased features.
2. Run it from any location.
3. Confirm your runner folder on every launch. The picker starts beside the updater. Select the version folder directly or a parent with a bin child.
4. Choose a package and click **Install / Update**.
   An executable alone cannot identify a GTA6 runner. Check the selected path before confirming.
5. Select **DLSS** as the in-game upscaler.

Only the package preference is saved. Switching packages replaces the OptiScaler directory and resets the INI to the package defaults. Same-package updates reuse OptiScaler.ini. DLSS Unlocked excludes REPatch and the optional SR/RR kernels. Restore / Uninstall offers uninstall when a clean pre-install snapshot exists.

Close the game before installing or restoring. The updater checks running process image paths under the selected runner directory, including renamed game executables. An existing unrecognized `dxgi.dll` requires confirmation before replacement. The updater removes temporary downloads after each run. It deletes the DLSS Unlocked ZIP immediately after extraction. When replacing DLSS Unlocked, it temporarily moves the old files within the runner folder for error recovery and deletes them on success. It keeps no new backup of that bundle. Existing backups and pre-install snapshots remain available under OptiScalerUpdaterBackups.

## Downloads and configuration

The updater queries the GitHub Releases APIs for the official [OptiScaler Nightly repository](https://github.com/optiscaler/OptiScaler-nightly), linked by [OptiScaler](https://github.com/optiscaler/OptiScaler), [MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker), and [DLSS Unlocked](https://github.com/ShyVortex/dlss-unlocked). It downloads only release assets from those repositories, verifies GitHub's SHA-256 digest when available, and validates archives before extracting. MFG Unlocker's `MFGUnlocker.dll` is installed as `OptiScaler\plugins\MFGUnlocker.asi`.

Both packages apply FGInput=upscaler and FGOutput=xefg in [FrameGen] plus Fsr4Preset=0 in [FSR] on install and update. Preset 0 selects the FSR 4 Native AA tuning without overriding the game render ratio. Only the standard package sets LoadAsiPlugins=true in [Plugins] and InterpolationCount=2 in [XeFG].

The SharpCompress MIT license notice is embedded in the executable. MFG Unlocker itself is downloaded from its official release at install time and is not bundled with the updater.

## Build

From the repository root on Windows with the .NET 10 SDK, run

```powershell
dotnet publish OptiScalerUpdater.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

The standalone executable is written to `publish\OptiScaler-Updater.exe`.

## Licence

OptiScaler Updater is licensed under the [GNU General Public License, version 3 or later](LICENSE) (`GPL-3.0-or-later`). This applies to the updater, including v1.0.0-fixed. Third-party components retain their own licences. See [third-party notices](THIRD_PARTY_NOTICES.txt).
