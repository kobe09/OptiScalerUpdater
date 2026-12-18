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
    private readonly ComboBox _package = new() { DropDownStyle = ComboBoxStyle.DropDownList,
        Location = new Point(310, 6), Width = 300 };
    private bool Unlocked => _package.SelectedIndex == 1;
    private bool _busy;
    private bool _logExpanded;

    internal MainForm()
    {
        _installationManager = new InstallationManager(_releaseClient);
        bool unlocked = false;
        try
        {
            unlocked = UpdaterSettings.Load().Unlocked;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _settingsLoadError = "The package preference could not be read: " + exception.Message;
        }

        try
        {
            _installationDirectory = RunnerDirectoryValidator.FindInitialDirectory(
                AppContext.BaseDirectory);
            if (_installationDirectory is not null)
            {
                _directoryIdentifiers = RunnerDirectoryValidator.GetIdentifiers(_installationDirectory);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _settingsLoadError = "The package preference is invalid: " + exception.Message;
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
        _package.Items.AddRange(["OptiScaler + MFGUnlocker", "DLSS Unlocked"]);
        _package.SelectedIndex = unlocked ? 1 : 0;
        _package.SelectedIndexChanged += async (_, _) =>
        {
            try { new UpdaterSettings { Unlocked = Unlocked }.Save(); }
            catch (Exception ex) { AddLog(ex.Message); }
            await LoadLatestReleasesAsync();
        };
        RefreshInstallationInfo();
        SetStatus(_installationDirectory is null
            ? "Click Browse to choose your bin or runner folder."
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
        locationPanel.Controls.Add(CreateFieldLabel("Runner folder", 14, 11));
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

        var versionPanel = CreateCard(); versionPanel.Controls.Add(_package);
        versionPanel.Controls.Add(CreateFieldLabel("Installed package", 14, 5));
        _installedValue.Location = new Point(14, 24);
        _installedValue.Size = new Size(620, 20);
        _installedValue.ForeColor = Color.WhiteSmoke;
        versionPanel.Controls.Add(_installedValue);
        versionPanel.Controls.Add(CreateFieldLabel("Latest package", 14, 48));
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
        _installButton.Text = "Install / Update";
        _installButton.Size = new Size(285, 42);
        _installButton.BackColor = AccentColor;
        _installButton.ForeColor = Color.White;
        _installButton.FlatStyle = FlatStyle.Flat;
        _installButton.FlatAppearance.BorderSize = 0;
        _installButton.Font = new Font("Segoe UI Semibold", 10, FontStyle.Bold);
        _installButton.Click += InstallClickedAsync;
        buttons.Controls.Add(_installButton);

        _restoreButton.Text = "Restore / Uninstall";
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
            MessageBox.Show(this, _settingsLoadError, "Package preference unavailable",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        {
            AddLog("Confirm the runner folder for this session.");
            var selectedDirectory = ShowDirectoryPicker();
            if (selectedDirectory is null)
            { _installationDirectory = null; RefreshInstallationInfo();
                SetStatus("Click Browse to choose your bin or runner folder.");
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
        _latestRelease = _latestMfgRelease = null;
        _latestValue.Text = _latestMfgValue.Text = "Checking...";
        SetStatus("Checking " + _package.Text);
        try
        {
            if (Unlocked)
            {
                _latestRelease = await _releaseClient.GetUnlockedAsync(CancellationToken.None);
                _latestMfgValue.Text = "Included in DLSS Unlocked";
            }
            else
            {
                _latestRelease = await _releaseClient.GetLatestAsync(CancellationToken.None);
                _latestMfgRelease = await _releaseClient.GetLatestMfgUnlockerAsync(CancellationToken.None);
                _latestMfgValue.Text = _latestMfgRelease.Version;
            }
            _latestValue.Text = _latestRelease.Version;
            SetStatus("Ready to install " + _package.Text);
            AddLog(_latestRelease.AssetName);
        }
        catch (Exception ex)
        {
            _latestRelease = null;
            _latestValue.Text = _latestMfgValue.Text = "Unavailable";
            SetStatus("Release check failed. Click Install to retry.");
            AddLog(ex.Message);

        }
        finally
        {
            SetBusy(false); _installButton.Text = "Install / Update";
            UpdateButtons();
        }
    }

    private async void InstallClickedAsync(object? sender, EventArgs e)
    {
        if (!RevalidateSelectedDirectory())
        {
            return;
        }

        if (_latestRelease is null || (!Unlocked && _latestMfgRelease is null))
        {
            await LoadLatestReleasesAsync();
            if (_latestRelease is null || (!Unlocked && _latestMfgRelease is null))
            {
                return;
            }
        }

        var installationDirectory = _installationDirectory!;
        if (_directoryIdentifiers.Count == 1 &&
            MessageBox.Show(
                this,
                $"We couldn't confirm this is your GTA6 runner folder.\r\n\r\n{installationDirectory}\r\n\r\n" +
                $"Install {_package.Text} here anyway?",
                "Is this the right folder?",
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
                $"Close the game and runner before installing or updating {_package.Text}.",
                "Runner is running",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        if ((Unlocked || InstallationManager.IsUnlocked(installationDirectory)) &&
            MessageBox.Show(this, $"Install {_package.Text} in {installationDirectory}?\r\n\r\nThis replaces the OptiScaler folder, including custom plugins, and both DLSS-NR files. Switching packages resets OptiScaler.ini. The updater does not keep backups of DLSS Unlocked.",
            "Confirm package", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        var installed = InstallationManager.GetInstalledInfo(installationDirectory);
        if (installed.Exists && !installed.IsRecognizedOptiScaler)
        {
            var answer = MessageBox.Show(
                this,
                "A dxgi.dll already exists in this folder and could not be identified as OptiScaler.\r\n\r\n" +
                "Replacing it may affect another mod or the game. Continue?",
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
            SetStatus("Selected package installed successfully.");
            AddLog($"Installed {_package.Text} {_latestRelease.Version}");
            MessageBox.Show(
                this,
                "Selected package has been installed or updated.\r\n\r\n" +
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
                "Selected package could not be installed.\r\n\r\n" + exception.Message +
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

        var uninstall = false;
        if (InstallationManager.GetLatestBackupDirectory(installationDirectory, true) != null)
        {
            var choice = MessageBox.Show(this, "Uninstall and return to the most recent clean backup?\r\n\r\nYes = Uninstall\r\nNo = Restore latest backup\r\nCancel = Keep current files",
                "Restore or uninstall", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            if (choice == DialogResult.Cancel) return;
            uninstall = choice == DialogResult.Yes;
        }
        else if (MessageBox.Show(this, "No clean uninstall backup available. Restore the latest backup and replace current files?",
            "Restore backup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        SetBusy(true);
        SetStatus("Restoring backup...");
        try
        {
            await _installationManager.RestoreLatestBackupAsync(
                installationDirectory,
                new Progress<UpdaterProgress>(UpdateProgress),
                CancellationToken.None, uninstall);
            RefreshInstallationInfo();
            AddLog(uninstall ? "Uninstalled from clean backup." : "Latest backup restored.");
            SetStatus(uninstall ? "Uninstalled." : "Backup restored.");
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
        _directoryValue.Text = _installationDirectory ?? "No folder selected";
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
        _installedMfgValue.Text = InstallationManager.IsUnlocked(_installationDirectory) ? "DLSS Unlocked (bundled)" : InstallationManager.GetMfgPluginInfo(_installationDirectory);
    }

    private async void BrowseClicked(object? sender, EventArgs e)
    {
        var selectedDirectory = ShowDirectoryPicker();
        if (selectedDirectory is null)
        {
            return;
        }

        SetInstallationDirectory(selectedDirectory);
        if (_latestRelease is null || (!Unlocked && _latestMfgRelease is null))
        {
            await LoadLatestReleasesAsync();
        }
    }

    private string? ShowDirectoryPicker()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose the bin or runner folder containing your game executable.",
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
                    "Choose the bin or runner folder",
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
            ? "Check the folder above before installing."
            : "Game folder selected.");
        AddLog("Selected runner directory: " + _installationDirectory);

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
                MessageBox.Show(this, error, "Choose the bin or runner folder again",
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
        var hasDirectory = _installationDirectory is not null; _package.Enabled = !_busy;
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
