// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Presentation.Mvvm;
using RECompose.Presentation.Services;

namespace RECompose.Presentation.ViewModels;

/// <summary>
/// Updates (PLAT-70, AT-63): a newer release downloads in the background and installs when the app quits. Nothing is
/// shown or installed in Perform or while playing; the note sits in Prepare's top bar. Settings › Updates turns the
/// background download off and checks by hand.
/// </summary>
public sealed partial class MainViewModel
{
    private string? _updateVersion;
    private string _updateCheckText = string.Empty;
    private RelayCommand? _checkForUpdates;

    /// <summary>Set by the app; tests and development builds leave it null.</summary>
    public IAppUpdates? Updates { get; set; }

    public bool HasUpdate => _updateVersion is not null;

    public string UpdateStatus => _updateVersion is null ? string.Empty : $"Update {_updateVersion} ready. It installs when you quit.";

    /// <summary>Settings › Updates: download in the background and install on quit. A check by hand works either way.</summary>
    public bool AutoUpdate
    {
        get => _settings.AutoUpdate;
        set
        {
            if (_settings.AutoUpdate != value)
            {
                UpdateSettings(s => s with { AutoUpdate = value });
                OnPropertyChanged(nameof(AutoUpdate));
            }
        }
    }

    /// <summary>The result of the last check by hand.</summary>
    public string UpdateCheckText { get => _updateCheckText; private set => Set(ref _updateCheckText, value); }

    /// <summary>Off while a check or a download runs, by hand or in the background.</summary>
    public RelayCommand CheckForUpdatesCommand => _checkForUpdates ??= new RelayCommand(() => CheckUpdatesAsync(manual: true), () => !_updateBusy);

    private bool _updateBusy;

    /// <summary>The status line while a download runs: "Downloading 1.4.0… 42%".</summary>
    internal static string DownloadingText(string version, int? percent) =>
        percent is { } p ? $"Downloading {version}… {Math.Clamp(p, 0, 100)}%" : $"Downloading {version}…";

    internal async Task CheckUpdatesAsync(bool manual = false)
    {
        if ((!manual && !AutoUpdate) || _updateBusy)
            return;
        if (Updates is not { IsInstalled: true } updates)
        {
            if (manual)
                UpdateCheckText = "This copy was not installed, so it does not update itself.";
            return;
        }

        SetUpdateBusy(true);
        if (manual)
            UpdateCheckText = "Checking for updates…";

        // A download in the background shows here too, so Settings › Updates says what is going on whenever it is opened.
        string? found = null;
        var shown = -1;
        void Found(string v) => _ui.Post(() =>
        {
            found = v;
            UpdateCheckText = DownloadingText(v, null);
        });
        void Progress(int percent)
        {
            if (Interlocked.Exchange(ref shown, percent) != percent) // Velopack repeats a value; post each one once
                _ui.Post(() =>
                {
                    if (found is { } v && _updateBusy)
                        UpdateCheckText = DownloadingText(v, percent);
                });
        }

        var version = await Task.Run(() => updates.DownloadAsync(Found, Progress));
        _ui.Post(() =>
        {
            _updateVersion = version;
            OnPropertyChanged(nameof(HasUpdate));
            OnPropertyChanged(nameof(UpdateStatus));
            if (manual || found is not null)
                UpdateCheckText = version is not null ? UpdateStatus
                    : found is not null ? $"Version {found} could not be downloaded. The log has the details."
                    : "No newer version was found, or the check failed. The log has the details.";
            SetUpdateBusy(false);
        });
    }

    private void SetUpdateBusy(bool busy)
    {
        _updateBusy = busy;
        CheckForUpdatesCommand.Refresh();
    }

    /// <summary>On quit: hands a downloaded update to the updater unless the app is playing or in Perform (then the next quit does). With updates off, only one fetched by hand this session installs.</summary>
    public bool InstallUpdateOnQuit() => (AutoUpdate || _updateVersion is not null) && !IsPlaying && !IsPerform && Updates?.InstallOnQuit() == true;
}
