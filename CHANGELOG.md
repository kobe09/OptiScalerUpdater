# OptiScaler Updater changelog

## Unreleased

The Release build and offline installation tests passed. Live installation and in-game testing are still pending.

### Installation options

- Choose OptiScaler Nightly + MFGUnlocker (default) or DLSS Unlocked with integrated XeMFG up to 6×.
- Switch packages and remember the last package choice across launches.
- Uninstall from **Restore / Uninstall** when a clean pre-install backup is available.

### Automatic configuration

Both packages apply these settings to `OptiScaler.ini` during installation and updates.

```ini
[FrameGen]
FGInput=upscaler
FGOutput=xefg

[FSR]
Fsr4Preset=0
```

The standard package also enables ASI plugins and sets `InterpolationCount=2` under `[XeFG]`.

### Runner detection

- Select renamed or version-numbered runner folders without requiring the name `bin`.
- Prioritise the runner folder containing the updater.
- Confirm the folder on every launch. The updater no longer reuses the previously selected path.

### Storage and recovery

- Remove temporary downloads and delete the DLSS Unlocked ZIP immediately after extraction.
- Keep the previous DLSS Unlocked files only until installation succeeds to avoid accumulating large backups.
- Preserve other INI settings during same-package updates. Switching packages resets the INI to the new package defaults before applying the settings above.
- Automatically roll back failed installations.
- Skip REPatch and optional RTX 20/30 series acceleration files in DLSS Unlocked.

### Fixes

- Corrected download progress labels for DLSS Unlocked.
- Fixed detection of runners such as VictoryBogdy.
- Updated installation confirmation messages.
