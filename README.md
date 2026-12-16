# OptiScaler Updater

A Windows updater for GTA6 runners with a `bin` folder. It installs the official OptiScaler Nightly and MFG Unlocker releases. The published Windows x64 executable is self-contained and does not require an installed .NET runtime or administrator privileges for a normal runner installation.

## Use

1. Download `OptiScaler-Updater.exe` from this project's GitHub release.
2. Run it from any location.
3. If it cannot detect your runner automatically, choose the runner `bin` folder or its parent game folder in the folder picker. Use **Browse...** to change it later.
4. Choose **Install / Update OptiScaler** and confirm if only one runner identifier was found.
   An executable alone cannot identify a GTA6 runner. Check the selected path before confirming.
5. Select **DLSS** as the in-game upscaler.

The updater checks its own `bin` directory, a `bin` subdirectory, and the last successfully selected directory saved under `%LOCALAPPDATA%\OptiScaler Updater`. A valid `bin` directory contains at least one of a runner `.exe`, `launch.ps1`, `configure.ps1`, `fsr`, or `D3D12`; selecting a parent game folder resolves to its valid `bin` child. It prompts for a directory if none of these locations is valid. Cancelling leaves the application open with installation disabled.

Close the game before installing or restoring. The updater checks running process image paths under the selected runner directory, including renamed game executables. An existing unrecognized `dxgi.dll` requires confirmation before replacement. Backups include the managed OptiScaler files, configuration, plugin folder, and any existing `MFGUnlocker.asi`; they are stored under `OptiScalerUpdaterBackups` in the selected runner `bin` folder. **Restore Backup** restores the latest complete backup.

## Downloads and configuration

The updater queries the GitHub Releases APIs for the official [OptiScaler Nightly repository](https://github.com/optiscaler/OptiScaler-nightly), linked by [OptiScaler](https://github.com/optiscaler/OptiScaler), and [MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker). It downloads only release assets from those repositories, verifies GitHub's SHA-256 digest when available, and validates archives before extracting. MFG Unlocker's `MFGUnlocker.dll` is installed as `OptiScaler\plugins\MFGUnlocker.asi`.

The current OptiScaler INI accepts `upscaler` as the `FGInput` value; The updater sets `[FrameGen] FGInput=upscaler` and `FGOutput=xefg`, and sets `[Plugins] LoadAsiPlugins=true`. Existing INI settings and comments are retained where possible; only these required keys are changed.

The SharpCompress MIT license notice is embedded in the executable. MFG Unlocker itself is downloaded from its official release at install time and is not bundled with the updater.

## Build

From the repository root on Windows with the .NET 10 SDK, run

```powershell
dotnet publish OptiScalerUpdater.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

The standalone executable is written to `publish\OptiScaler-Updater.exe`.

## Release

To test the build without publishing, select **Actions → Build and release updater → Run workflow**.

Push a version tag such as `v1.0.0` to build and publish the executable as a GitHub Release. If the release already exists, the workflow attaches the executable without replacing existing assets.

## Licence

OptiScaler Updater is licensed under the [GNU General Public License, version 3 or later](LICENSE) (`GPL-3.0-or-later`). This applies to the updater, including v1.0.0-fixed. Third-party components retain their own licences. See [third-party notices](THIRD_PARTY_NOTICES.txt).
