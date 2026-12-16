using System.Drawing;

namespace OptiScalerUpdater;

internal sealed class MainForm : Form
{
    private static readonly Color BackgroundColor = Color.FromArgb(22, 25, 32);
    private static readonly Color PanelColor = Color.FromArgb(31, 36, 45);
    private static readonly Color AccentColor = Color.FromArgb(73, 151, 255);
    private static readonly Color MutedColor = Color.FromArgb(166, 175, 188);

    private string? _installationDirectory;
    private IReadOnlyList<string> _directoryIdentifiers = [];
    private readonly Label _directoryValue = new();
    private readonly Label _installedValue = new();
    private readonly Label _latestValue = new();
    private readonly Label _installedMfgValue = new();
    private readonly Label _latestMfgValue = new();
    private readonly Label _statusValue = new();
    private readonly Label _progressValue = new();
    private readonly ProgressBar _progressBar = new();
    private readonly Button _installButton = new();
    private readonly Button _restoreButton = new();
    private readonly Button _browseButton = new();
    private readonly Button _logButton = new();
    private readonly TextBox _activityLog = new();
    private readonly Panel _logPanel = new();

    private readonly ReleaseClient _releaseClient = new();
    private readonly InstallationManager _installationManager;
    private ReleaseAsset? _latestRelease;
    private ReleaseAsset? _latestMfgRelease;
    private string? _settingsLoadError;
    private bool _busy;
    private bool _logExpanded;

    internal MainForm()
    {
        _installationManager = new InstallationManager(_releaseClient);
        string? savedDirectory = null;
        try
        {
            savedDirectory = UpdaterSettings.Load().InstallationDirectory;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _settingsLoadError = "The saved installation directory could not be read: " + exception.Message;
        }

        try
        {
            _installationDirectory = RunnerDirectoryValidator.FindInitialDirectory(
                AppContext.BaseDirectory, savedDirectory);
            if (_installationDirectory is not null)
            {
                _directoryIdentifiers = RunnerDirectoryValidator.GetIdentifiers(_installationDirectory);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _settingsLoadError = "The saved installation directory is invalid: " + exception.Message;
            _installationDirectory = null;
            _directoryIdentifiers = [];
        }

        Text = "OptiScaler Updater";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(640, 700);
        ClientSize = new Size(720, 750);
        BackColor = BackgroundColor;
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;

        BuildInterface();
        RefreshInstallationInfo();
        SetStatus(_installationDirectory is null
            ? "Select a valid runner installation directory."
            : "Checking the latest releases...");
        UpdateButtons();
        Shown += OnShown;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _releaseClient.Dispose();
            foreach (var image in _icons) image.Dispose();
        }

        base.Dispose(disposing);
    }

    private readonly List<Image> _icons = new();

    private void ApplyIcons()
    {
        foreach (var image in _icons) image.Dispose();
        _icons.Clear();
        void SetGlyph(Button button, string symbol)
        {
            int size = LogicalToDeviceUnits(18);
            var image = new Bitmap(size, size);
            using var graphics = Graphics.FromImage(image);
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Segoe MDL2 Assets", size * .84f, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(button.ForeColor);
            using var format = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            graphics.DrawString(symbol, font, brush, new RectangleF(0, 0, size, size), format);
            _icons.Add(image);
            button.Image = image;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
            button.ImageAlign = button == _logButton ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleCenter;
        }
        SetGlyph(_browseButton, "\uE8B7"); // Folder
        SetGlyph(_installButton, "\uE896"); // Download
        SetGlyph(_restoreButton, "\uE7A7"); // History
        SetGlyph(_logButton, "\uEA37"); // List
    }

    private void BuildInterface()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(26, 22, 26, 18),
            ColumnCount = 1,
            RowCount = 9,
            BackColor = BackgroundColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 93));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        Controls.Add(root);

        var title = new Label
        {
            Text = "OptiScaler Updater",
            Font = new Font("Segoe UI Semibold", 18, FontStyle.Bold),
            ForeColor = Color.White,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        if (Icon != null)
        {
            using var scaled = new Icon(Icon, 32, 32);
            var logo = scaled.ToBitmap();
            var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            title.Padding = Padding.Empty;
            var badge = new PictureBox { Image = logo, SizeMode = PictureBoxSizeMode.CenterImage,
                Dock = DockStyle.Left, Width = 44 };
            badge.Disposed += (_, _) => logo.Dispose();
            header.Controls.Add(title);
            header.Controls.Add(badge);
            root.Controls.Add(header, 0, 0);
        }
        else root.Controls.Add(title, 0, 0);

        var locationPanel = CreateCard();
        locationPanel.Controls.Add(CreateFieldLabel("Runner installation directory", 14, 11));
        _directoryValue.Text = _installationDirectory;
        _directoryValue.Font = new Font("Segoe UI", 9);
        _directoryValue.ForeColor = MutedColor;
        _directoryValue.Location = new Point(14, 35);
        _directoryValue.Size = new Size(500, 36);
        _directoryValue.AutoEllipsis = true;
        locationPanel.Controls.Add(_directoryValue);
        _browseButton.Text = "Browse...";
        _browseButton.Location = new Point(526, 36);
        _browseButton.Size = new Size(100, 30);
        _browseButton.BackColor = PanelColor;
        _browseButton.ForeColor = Color.WhiteSmoke;
        _browseButton.FlatStyle = FlatStyle.Flat;
        _browseButton.FlatAppearance.BorderColor = Color.FromArgb(68, 77, 91);
        _browseButton.Click += BrowseClicked;
        locationPanel.Controls.Add(_browseButton);
        root.Controls.Add(locationPanel, 0, 1);

        var versionPanel = CreateCard();
        versionPanel.Controls.Add(CreateFieldLabel("Installed OptiScaler", 14, 5));
        _installedValue.Location = new Point(14, 24);
        _installedValue.Size = new Size(620, 20);
        _installedValue.ForeColor = Color.WhiteSmoke;
        versionPanel.Controls.Add(_installedValue);
        versionPanel.Controls.Add(CreateFieldLabel("Latest Nightly", 14, 48));
        _latestValue.Location = new Point(14, 67);
        _latestValue.Size = new Size(620, 20);
        _latestValue.ForeColor = AccentColor;
        versionPanel.Controls.Add(_latestValue);
        versionPanel.Controls.Add(CreateFieldLabel("Installed MFG Unlocker", 14, 91));
        _installedMfgValue.Location = new Point(14, 110);
        _installedMfgValue.Size = new Size(620, 20);
        _installedMfgValue.ForeColor = Color.WhiteSmoke;
        versionPanel.Controls.Add(_installedMfgValue);
        versionPanel.Controls.Add(CreateFieldLabel("Latest MFG Unlocker", 14, 134));
        _latestMfgValue.Location = new Point(14, 153);
        _latestMfgValue.Size = new Size(620, 20);
        _latestMfgValue.ForeColor = AccentColor;
        versionPanel.Controls.Add(_latestMfgValue);
        root.Controls.Add(versionPanel, 0, 2);

        var statusPanel = CreateCard();
        statusPanel.Controls.Add(CreateFieldLabel("Installation status", 14, 8));
        _statusValue.Location = new Point(14, 32);
        _statusValue.Size = new Size(620, 31);
        _statusValue.ForeColor = Color.WhiteSmoke;
        statusPanel.Controls.Add(_statusValue);
        root.Controls.Add(statusPanel, 0, 3);

        var progressPanel = CreateCard();
        _progressValue.Location = new Point(14, 6);
        _progressValue.Size = new Size(620, 22);
        _progressValue.ForeColor = MutedColor;
        progressPanel.Controls.Add(_progressValue);
        _progressBar.Location = new Point(14, 31);
        _progressBar.Size = new Size(620, 17);
        _progressBar.Minimum = 0;
        _progressBar.Maximum = 100;
        _progressBar.Style = ProgressBarStyle.Continuous;
        progressPanel.Controls.Add(_progressBar);
        root.Controls.Add(progressPanel, 0, 4);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 12, 0, 0),
            BackColor = BackgroundColor
        };
        _installButton.Text = "Install / Update OptiScaler";
        _installButton.Size = new Size(285, 42);
        _installButton.BackColor = AccentColor;
        _installButton.ForeColor = Color.White;
        _installButton.FlatStyle = FlatStyle.Flat;
        _installButton.FlatAppearance.BorderSize = 0;
        _installButton.Font = new Font("Segoe UI Semibold", 10, FontStyle.Bold);
        _installButton.Click += InstallClickedAsync;
        buttons.Controls.Add(_installButton);

        _restoreButton.Text = "Restore Backup";
        _restoreButton.Size = new Size(150, 42);
        _restoreButton.Margin = new Padding(12, 0, 0, 0);
        _restoreButton.BackColor = PanelColor;
        _restoreButton.ForeColor = Color.WhiteSmoke;
        _restoreButton.FlatStyle = FlatStyle.Flat;
        _restoreButton.FlatAppearance.BorderColor = Color.FromArgb(68, 77, 91);
        _restoreButton.Click += RestoreClickedAsync;
        buttons.Controls.Add(_restoreButton);
        root.Controls.Add(buttons, 0, 5);

        var reminder = new Label
        {
            Text = "Important: Select DLSS as your in-game upscaler for OptiScaler to function correctly with this configuration.",
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(255, 205, 106),
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 8.5f)
        };
        root.Controls.Add(reminder, 0, 6);

        _logButton.Text = "Activity log  +";
        _logButton.FlatStyle = FlatStyle.Flat;
        _logButton.FlatAppearance.BorderSize = 0;
        _logButton.ForeColor = MutedColor;
        _logButton.BackColor = BackgroundColor;
        _logButton.TextAlign = ContentAlignment.MiddleLeft;
        _logButton.Dock = DockStyle.Fill;
        _logButton.Click += (_, _) => ToggleLog();
        root.Controls.Add(_logButton, 0, 7);
        ApplyIcons();
        DpiChanged += (_, _) => ApplyIcons();

        _logPanel.Dock = DockStyle.Fill;
        _logPanel.Height = 0;
        _logPanel.BackColor = PanelColor;
        _logPanel.Visible = false;
        _activityLog.Multiline = true;
        _activityLog.ReadOnly = true;
        _activityLog.ScrollBars = ScrollBars.Vertical;
        _activityLog.Dock = DockStyle.Fill;
        _activityLog.BorderStyle = BorderStyle.None;
        _activityLog.BackColor = PanelColor;
        _activityLog.ForeColor = Color.FromArgb(198, 208, 220);
        _activityLog.Font = new Font("Consolas", 8.5f);
        _logPanel.Controls.Add(_activityLog);
        root.Controls.Add(_logPanel, 0, 8);
    }

    private static Panel CreateCard() => new()
    {
        Dock = DockStyle.Fill,
        BackColor = PanelColor,
        Margin = new Padding(0, 4, 0, 4)
    };

    private static Label CreateFieldLabel(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        AutoSize = true,
        ForeColor = MutedColor,
        Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold)
    };

    private async void OnShown(object? sender, EventArgs e)
    {
        if (_settingsLoadError is not null)
        {
            AddLog(_settingsLoadError);
            MessageBox.Show(this, _settingsLoadError, "Saved directory unavailable",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (_installationDirectory is null)
        {
            AddLog("No valid runner directory was detected; asking the user to select one.");
            var selectedDirectory = ShowDirectoryPicker();
            if (selectedDirectory is null)
            {
                SetStatus("No directory selected. Use Browse... to choose a valid runner installation.");
                UpdateButtons();
                return;
            }

            SetInstallationDirectory(selectedDirectory);
        }

        await LoadLatestReleasesAsync();
    }

    private async Task LoadLatestReleasesAsync()
    {
        if (_installationDirectory is null)
        {
            return;
        }

        SetBusy(true);
        _installButton.Text = "Checking releases...";
        SetStatus("Checking official OptiScaler and MFG Unlocker releases...");
        var optiTask = _releaseClient.GetLatestAsync(CancellationToken.None);
        var mfgTask = _releaseClient.GetLatestMfgUnlockerAsync(CancellationToken.None);
        try
        {
            AddLog("Contacting the official OptiScaler Nightly and MFG Unlocker release APIs...");
            await Task.WhenAll(optiTask, mfgTask);
            _latestRelease = await optiTask;
            _latestMfgRelease = await mfgTask;
            _latestValue.Text = _latestRelease.Version;
            _latestMfgValue.Text = _latestMfgRelease.Version;
            _installButton.Text = "Install / Update OptiScaler";
            SetStatus("Ready to install or update.");
            AddLog($"Latest OptiScaler Nightly: {_latestRelease.Version} ({_latestRelease.AssetName})");
            AddLog($"Latest MFG Unlocker: {_latestMfgRelease.Version} ({_latestMfgRelease.AssetName})");
        }
        catch (Exception exception)
        {
            if (optiTask.IsCompletedSuccessfully)
            {
                _latestRelease = optiTask.Result;
                _latestValue.Text = _latestRelease.Version;
                AddLog($"Latest OptiScaler Nightly: {_latestRelease.Version}");
            }
            else
            {
                _latestRelease = null;
                _latestValue.Text = "Unavailable";
            }

            if (mfgTask.IsCompletedSuccessfully)
            {
                _latestMfgRelease = mfgTask.Result;
                _latestMfgValue.Text = _latestMfgRelease.Version;
                AddLog($"Latest MFG Unlocker: {_latestMfgRelease.Version}");
            }
            else
            {
                _latestMfgRelease = null;
                _latestMfgValue.Text = "Unavailable";
            }

            _installButton.Text = "Retry Release Check";
            SetStatus("Could not check all releases. Check your connection and retry.");
            AddLog("Release check failed: " + exception.Message);
            MessageBox.Show(
                this,
                "Could not retrieve the latest OptiScaler Nightly and MFG Unlocker releases.\r\n\r\n" +
                exception.Message,
                "Release check failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
            UpdateButtons();
        }
    }

    private async void InstallClickedAsync(object? sender, EventArgs e)
    {
        if (!RevalidateSelectedDirectory())
        {
            return;
        }

        if (_latestRelease is null || _latestMfgRelease is null)
        {
            await LoadLatestReleasesAsync();
            if (_latestRelease is null || _latestMfgRelease is null)
            {
                return;
            }
        }

        var installationDirectory = _installationDirectory!;
        if (_directoryIdentifiers.Count == 1 &&
            MessageBox.Show(
                this,
                $"Only one possible runner identifier was found ({_directoryIdentifiers[0]}).\r\n\r\n" +
                "This may be an unrelated game folder. Continue installing here?",
                "Confirm installation directory",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            AddLog("Installation cancelled because the folder has only one runner identifier.");
            return;
        }

        if (InstallationManager.IsRunnerRunning(installationDirectory))
        {
            MessageBox.Show(
                this,
                "Close the game and runner before installing or updating OptiScaler.",
                "Runner is running",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var installed = InstallationManager.GetInstalledInfo(installationDirectory);
        if (installed.Exists && !installed.IsRecognizedOptiScaler)
        {
            var answer = MessageBox.Show(
                this,
                "A dxgi.dll already exists in this folder and could not be identified as OptiScaler.\r\n\r\n" +
                "Replacing it may affect another mod or the game. A backup will be made first. Continue?",
                "Confirm dxgi.dll replacement",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                AddLog("Installation cancelled because the existing dxgi.dll was not confirmed.");
                return;
            }
        }

        SetBusy(true);
        SetStatus("Preparing installation...");
        try
        {
            var progress = new Progress<UpdaterProgress>(UpdateProgress);
            await _installationManager.InstallAsync(
                installationDirectory,
                _latestRelease,
                _latestMfgRelease,
                progress,
                CancellationToken.None);
            RefreshInstallationInfo();
            SetStatus("OptiScaler and MFG Unlocker installed successfully.");
            AddLog($"Installation complete: OptiScaler {_latestRelease.Version}, MFG Unlocker {_latestMfgRelease.Version}");
            MessageBox.Show(
                this,
                "OptiScaler and MFG Unlocker have been installed or updated.\r\n\r\n" +
                "Select DLSS as your in-game upscaler.",
                "Installation complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception exception)
        {
            SetStatus("Installation failed. The previous installation was restored when possible.");
            AddLog("Installation failed: " + exception.Message);
            MessageBox.Show(
                this,
                "OptiScaler and MFG Unlocker could not be installed.\r\n\r\n" + exception.Message +
                "\r\n\r\nThe updater attempted to restore the previous files.",
                "Installation failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
            UpdateButtons();
        }
    }

    private async void RestoreClickedAsync(object? sender, EventArgs e)
    {
        if (!RevalidateSelectedDirectory())
        {
            return;
        }

        var installationDirectory = _installationDirectory!;
        var backup = InstallationManager.GetLatestBackupDirectory(installationDirectory);
        if (backup is null)
        {
            return;
        }

        if (InstallationManager.IsRunnerRunning(installationDirectory))
        {
            MessageBox.Show(
                this,
                "Close the game and runner before restoring an OptiScaler backup.",
                "Runner is running",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        if (MessageBox.Show(
                this,
                "Restore the most recent OptiScaler backup? Current OptiScaler files will be replaced.",
                "Restore backup",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        SetBusy(true);
        SetStatus("Restoring backup...");
        try
        {
            await _installationManager.RestoreLatestBackupAsync(
                installationDirectory,
                new Progress<UpdaterProgress>(UpdateProgress),
                CancellationToken.None);
            RefreshInstallationInfo();
            SetStatus("Backup restored successfully.");
            AddLog("The latest backup was restored.");
        }
        catch (Exception exception)
        {
            SetStatus("Backup restore failed. Existing files were retained when possible.");
            AddLog("Backup restore failed: " + exception.Message);
            MessageBox.Show(
                this,
                "The backup could not be restored.\r\n\r\n" + exception.Message,
                "Restore failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
            UpdateButtons();
        }
    }

    private void RefreshInstallationInfo()
    {
        _directoryValue.Text = _installationDirectory ?? "No valid installation directory selected";
        if (_installationDirectory is null)
        {
            _installedValue.Text = "Unavailable";
            _installedMfgValue.Text = "Unavailable";
            return;
        }

        var installed = InstallationManager.GetInstalledInfo(_installationDirectory);
        _installedValue.Text = installed.Description;
        _installedValue.ForeColor = installed.Exists && !installed.IsRecognizedOptiScaler
            ? Color.FromArgb(255, 205, 106)
            : Color.WhiteSmoke;
        _installedMfgValue.Text = InstallationManager.GetMfgPluginInfo(_installationDirectory);
    }

    private async void BrowseClicked(object? sender, EventArgs e)
    {
        var selectedDirectory = ShowDirectoryPicker();
        if (selectedDirectory is null)
        {
            return;
        }

        SetInstallationDirectory(selectedDirectory);
        if (_latestRelease is null || _latestMfgRelease is null)
        {
            await LoadLatestReleasesAsync();
        }
    }

    private string? ShowDirectoryPicker()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select the runner bin folder or its parent game folder.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            SelectedPath = _installationDirectory ?? AppContext.BaseDirectory
        };

        while (dialog.ShowDialog(this) == DialogResult.OK)
        {
            try
            {
                var resolvedDirectory = RunnerDirectoryValidator.ResolveSelection(dialog.SelectedPath);
                if (resolvedDirectory is not null)
                {
                    return resolvedDirectory;
                }

                MessageBox.Show(
                    this,
                    RunnerDirectoryValidator.GetValidationError(dialog.SelectedPath),
                    "Invalid runner directory",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch (Exception exception) when (
                exception is ArgumentException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(
                    this,
                    "The selected directory could not be checked.\r\n\r\n" + exception.Message,
                    "Directory validation failed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        return null;
    }

    private void SetInstallationDirectory(string directory)
    {
        _installationDirectory = Path.GetFullPath(directory);
        _directoryIdentifiers = RunnerDirectoryValidator.GetIdentifiers(_installationDirectory);
        RefreshInstallationInfo();
        SetStatus(_directoryIdentifiers.Count == 1
            ? "Directory selected. Confirmation will be required before installing."
            : "Runner installation directory selected.");
        AddLog("Selected runner directory: " + _installationDirectory);

        try
        {
            new UpdaterSettings { InstallationDirectory = _installationDirectory }.Save();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AddLog("The selected directory could not be saved: " + exception.Message);
            MessageBox.Show(
                this,
                "The directory is selected for this run, but it could not be saved for future launches.\r\n\r\n" +
                exception.Message,
                "Settings could not be saved",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        UpdateButtons();
    }

    private bool RevalidateSelectedDirectory()
    {
        if (_installationDirectory is null)
        {
            return false;
        }

        try
        {
            var resolvedDirectory = RunnerDirectoryValidator.ResolveSelection(_installationDirectory);
            if (resolvedDirectory is null)
            {
                var error = RunnerDirectoryValidator.GetValidationError(_installationDirectory);
                _installationDirectory = null;
                _directoryIdentifiers = [];
                RefreshInstallationInfo();
                SetStatus(error);
                AddLog(error);
                UpdateButtons();
                MessageBox.Show(this, error, "Runner directory is no longer valid",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            if (!string.Equals(resolvedDirectory, _installationDirectory, StringComparison.OrdinalIgnoreCase))
            {
                SetInstallationDirectory(resolvedDirectory);
            }
            else
            {
                _directoryIdentifiers = RunnerDirectoryValidator.GetIdentifiers(resolvedDirectory);
            }

            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            SetStatus("The selected runner directory could not be validated.");
            AddLog("Directory revalidation failed: " + exception.Message);
            MessageBox.Show(
                this,
                "The selected runner directory could not be validated.\r\n\r\n" + exception.Message,
                "Directory validation failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return false;
        }
    }

    private void UpdateProgress(UpdaterProgress progress)
    {
        if (IsDisposed)
        {
            return;
        }

        _progressValue.Text = progress.Message;
        _progressBar.Value = Math.Clamp(progress.Percentage, _progressBar.Minimum, _progressBar.Maximum);
        SetStatus(progress.Message);
        AddLog(progress.Message);
    }

    private void SetStatus(string message) => _statusValue.Text = message;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _progressBar.Value = 0;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var hasDirectory = _installationDirectory is not null;
        _installButton.Enabled = !_busy && hasDirectory;
        _browseButton.Enabled = !_busy;
        _restoreButton.Enabled = !_busy && hasDirectory &&
                                 InstallationManager.GetLatestBackupDirectory(_installationDirectory!) is not null;
    }

    private void AddLog(string message)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => AddLog(message));
            return;
        }

        _activityLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
    }

    private void ToggleLog()
    {
        _logExpanded = !_logExpanded;
        _logButton.Text = _logExpanded ? "Activity log  -" : "Activity log  +";
        _logPanel.Visible = _logExpanded;
        var root = (TableLayoutPanel)_logPanel.Parent!;
        root.RowStyles[8].SizeType = _logExpanded ? SizeType.Percent : SizeType.Absolute;
        root.RowStyles[8].Height = _logExpanded ? 100 : 0;
    }
}
