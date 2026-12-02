using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using LeagueOverlay.Core.Builds;

namespace LeagueOverlay;

/// <summary>
/// Edit hotkeys, lane level weight, refresh rate and the Riot API key / region for popular builds.
/// Hotkeys are captured by pressing them in a box.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly Settings _settings;
    private readonly Dictionary<TextBox, Hotkey> _keys = new();
    private readonly Action<double, double>? _preview;
    private readonly Func<string, string>? _exportBuilds;
    private readonly Func<string, Task<string>>? _importBuilds;

    /// <summary>True after Save if the API key or region changed (popular-build collection must restart).</summary>
    public bool BuildSettingsChanged { get; private set; }

    /// <summary>True after Save if the "Surprise me" champion pick options changed (the current pick should be rerolled).</summary>
    public bool SurprisePicksChanged { get; private set; }
    /// <summary>True after Save if the rival changed.</summary>
    public bool RivalChanged { get; private set; }

    /// <param name="preview">Called with (background, whole overlay) opacity while the sliders move.</param>
    public SettingsWindow(Settings settings, Action<double, double>? preview = null,
        Func<string, string>? exportBuilds = null, Func<string, Task<string>>? importBuilds = null)
    {
        _settings = settings;
        _exportBuilds = exportBuilds;
        _importBuilds = importBuilds;
        InitializeComponent();
        SetOpacitySliders(settings.BackgroundOpacity, settings.OverlayOpacity);
        _preview = preview; // set after the sliders so loading them doesn't count as a change
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(this);
        // Never taller than the screen it opens on (minus a margin); each page scrolls inside instead.
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        if (Height > MaxHeight) Height = MaxHeight;

        Load(settings.ToggleOverlay, settings.LevelWeight, settings.PollSeconds);
        UpdatesBox.IsChecked = settings.CheckForUpdates;
        SharedDownloadBox.IsChecked = settings.SharedBuildsDownload;
        SharedUploadBox.IsChecked = settings.SharedBuildsUpload;
        Loaded += (_, _) =>
        {
            SharedUploadBox.Visibility = CanUploadSharedBuilds ? Visibility.Visible : Visibility.Collapsed;
            SharedStatusText.Text = SharedBuildsStatus ?? "Nothing downloaded yet.";
            CheckUpdatesButton.IsEnabled = CheckUpdatesNow is not null;
        };
        ShowBlocked();

        MyAccountText.Text = settings.MyRiotId is { } me ? $"{me}  (from the League client)" : "Not known yet: open the League client and the app picks up your account.";
        ReplaceRunesBox.IsChecked = settings.RunesReplaceCurrent;
        AdaptRunesBox.IsChecked = settings.AdaptRunesToPlayStyle;
        if (LeagueOverlay.Core.History.RiotIds.Split(settings.Rival) is { } rivalId)
        {
            RivalNameBox.Text = rivalId.Name;
            RivalTagBox.Text = rivalId.Tag;
        }
        SurpriseMasteryBox.SelectedIndex = settings.SurprisePickAnyMastery ? 1 : 0;
        SurpriseOddsBox.SelectedIndex = settings.SurprisePickEven ? 1 : 0;
        SurpriseRoleBox.SelectedIndex = settings.SurprisePickOnlyMyRole ? 1 : 0;
        SurpriseAvoidLosingBox.IsChecked = settings.SurprisePickAvoidLosingLanes;
        RegionBox.ItemsSource = RiotRegion.All;
        RegionBox.SelectedItem = RiotRegion.Find(settings.Region);
        KeyBox.Password = settings.ApiKey ?? "";
        if (Settings.KeyFromEnvironment is not null)
        {
            KeyBox.IsEnabled = false;
            KeyResult.Text = "Using the key from the RIOT_API_KEY environment variable.";
        }
        foreach (var box in new[] { ToggleBox })
        {
            box.PreviewKeyDown += CaptureKey;
            box.GotKeyboardFocus += (_, _) => box.Text = "Press new keys…";
            box.LostKeyboardFocus += (_, _) => box.Text = _keys[box].ToString();
        }
    }

    private void SetOpacitySliders(double background, double overlay)
    {
        BackgroundSlider.Value = Math.Round(background * 100);
        OverlaySlider.Value = Math.Round(overlay * 100);
        UpdateOpacityLabels();
    }

    private void UpdateOpacityLabels()
    {
        BackgroundValue.Text = $"{BackgroundSlider.Value:0}%";
        OverlayValue.Text = $"{OverlaySlider.Value:0}%";
    }

    private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BackgroundValue is null || OverlayValue is null) return; // still loading
        UpdateOpacityLabels();
        _preview?.Invoke(BackgroundSlider.Value / 100, OverlaySlider.Value / 100);
    }

    private void Load(Hotkey toggle, int levelWeight, double pollSeconds)
    {
        _keys[ToggleBox] = toggle;
        foreach (var (box, key) in _keys) box.Text = box.IsKeyboardFocused ? "Press new keys…" : key.ToString();
        LevelWeightBox.Text = levelWeight.ToString(CultureInfo.CurrentCulture);
        PollBox.Text = pollSeconds.ToString(CultureInfo.CurrentCulture);
        ShowError(null);
    }

    private void CaptureKey(object sender, KeyEventArgs e)
    {
        var box = (TextBox)sender;
        var key = e.Key == Key.System ? e.SystemKey : e.Key; // Alt combinations arrive as Key.System
        if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None) return; // let Tab move between fields
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin or Key.ImeProcessed or Key.DeadCharProcessed or Key.None)
            return; // wait for the actual key

        var hotkey = new Hotkey(Keyboard.Modifiers, key);
        _keys[box] = hotkey;
        box.Text = hotkey.ToString();
        ShowError(ValidateKeys(checkAvailability: false));
    }

    private string? ValidateKeys(bool checkAvailability)
    {
        var names = new Dictionary<TextBox, string> { [ToggleBox] = "Show / hide" };
        foreach (var (box, key) in _keys)
            if (!key.IsSafe) return $"{names[box]}: {key} would fire while typing. Add Ctrl or Alt, or use F1–F24.";
        var duplicate = _keys.GroupBy(k => k.Value).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) return $"{duplicate.Key} is used for more than one action.";
        if (checkAvailability)
        {
            // Our own hotkeys are released while this window is open, so a failure means another program owns it.
            foreach (var (box, key) in _keys)
                if (!key.IsAvailable()) return $"{names[box]}: {key} is already used by another program.";
        }
        return null;
    }

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var error = ValidateKeys(checkAvailability: true);
        if (error is null && (!TryParseNumber(LevelWeightBox.Text, out var weight) || weight is < 0 or > 2000))
            error = "Gold value of one level must be a number from 0 to 2000.";
        if (error is null && (!TryParseNumber(PollBox.Text, out var poll) || poll is < 0.5 or > 30))
            error = "Refresh interval must be between 0.5 and 30 seconds.";
        string rivalName = RivalNameBox.Text.Trim(), rivalTag = RivalTagBox.Text.Trim().TrimStart('#').Trim();
        if (error is null && (rivalName.Length == 0) != (rivalTag.Length == 0))
            error = rivalName.Length == 0 ? "Rival: fill in their name as well as the tag." : "Rival: fill in their tag too (the part after # in their Riot ID, e.g. EUW).";
        string rival = rivalName.Length == 0 ? "" : $"{rivalName}#{rivalTag}";
        if (error is not null)
        {
            // Show the page with the problem.
            (error.StartsWith("Rival") ? NavAccount : NavGeneral).IsChecked = true;
            ShowError(error);
            return;
        }

        TryParseNumber(LevelWeightBox.Text, out weight);
        TryParseNumber(PollBox.Text, out poll);
        _settings.ToggleOverlayHotkey = _keys[ToggleBox].ToString();
        if (UnblockedSurprises) _settings.SurpriseBlocked.Clear();
        _settings.CheckForUpdates = UpdatesBox.IsChecked == true;
        _settings.SharedBuildsDownload = SharedDownloadBox.IsChecked == true;
        if (CanUploadSharedBuilds) _settings.SharedBuildsUpload = SharedUploadBox.IsChecked == true;
        _settings.LevelWeight = (int)Math.Round(weight);
        _settings.PollSeconds = poll;
        RivalChanged = !LeagueOverlay.Core.History.RiotIds.Same(rival, _settings.Rival ?? "") && !(rival.Length == 0 && _settings.Rival is null);
        _settings.Rival = rival.Length == 0 ? null : rival;
        _settings.RunesReplaceCurrent = ReplaceRunesBox.IsChecked == true;
        _settings.AdaptRunesToPlayStyle = AdaptRunesBox.IsChecked == true;
        var picksBefore = _settings.SurprisePicks;
        _settings.SurprisePickAnyMastery = SurpriseMasteryBox.SelectedIndex == 1;
        _settings.SurprisePickEven = SurpriseOddsBox.SelectedIndex == 1;
        _settings.SurprisePickOnlyMyRole = SurpriseRoleBox.SelectedIndex == 1;
        _settings.SurprisePickAvoidLosingLanes = SurpriseAvoidLosingBox.IsChecked == true;
        SurprisePicksChanged = _settings.SurprisePicks != picksBefore;
        _settings.BackgroundOpacity = BackgroundSlider.Value / 100;
        _settings.OverlayOpacity = OverlaySlider.Value / 100;

        var region = (RegionBox.SelectedItem as RiotRegion ?? RiotRegion.Default).Platform;
        string? key = string.IsNullOrWhiteSpace(KeyBox.Password) ? null : KeyBox.Password.Trim();
        BuildSettingsChanged = region != _settings.Region || (Settings.KeyFromEnvironment is null && key != _settings.ApiKey);
        _settings.Region = region;
        if (Settings.KeyFromEnvironment is null) _settings.ApiKey = key;
        _settings.Save();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>Checks GitHub for a new version (from the app); null disables "Check now".</summary>
    public Func<Task<string>>? CheckUpdatesNow { get; init; }
    /// <summary>Last download / upload of the builds shared on GitHub.</summary>
    public string? SharedBuildsStatus { get; init; }
    /// <summary>This PC can upload to GitHub (gh logged in with push access): shows the upload option.</summary>
    public bool CanUploadSharedBuilds { get; init; }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (CheckUpdatesNow is null) return;
        CheckUpdatesButton.IsEnabled = false;
        UpdatesResult.Text = "Checking…";
        try { UpdatesResult.Text = await CheckUpdatesNow(); }
        finally { CheckUpdatesButton.IsEnabled = true; }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e) => App.OpenLogFolder();

    /// <summary>Saved and closed so the overlay can be dragged (a dialog blocks the other windows while it's open).</summary>
    public bool MoveRequested { get; private set; }
    /// <summary>The surprise builds you turned off ("don't suggest again") were allowed again.</summary>
    public bool UnblockedSurprises { get; private set; }

    private void MoveOverlay_Click(object sender, RoutedEventArgs e)
    {
        MoveRequested = true;
        Save_Click(sender, e);
        if (DialogResult != true) MoveRequested = false; // something to fix first: the page with the problem is open
    }

    private void Unblock_Click(object sender, RoutedEventArgs e)
    {
        UnblockedSurprises = true; // applied on Save
        ShowBlocked();
    }

    /// <summary>Which champion + style combinations won't be suggested again.</summary>
    private void ShowBlocked()
    {
        IReadOnlyList<string> keys = UnblockedSurprises ? [] : _settings.SurpriseBlocked;
        UnblockButton.Visibility = keys.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BlockedText.Text = UnblockedSurprises ? "All allowed again once you save."
            : keys.Count == 0 ? "None. Use \"Don't suggest this again\" on a surprise build to turn one off."
            : string.Join(", ", keys.Take(6).Select(Describe)) + (keys.Count > 6 ? $" and {keys.Count - 6} more" : "") + ".";

        static string Describe(string key)
        {
            var parts = key.Split(':');
            string style = parts.Length > 1 ? LeagueOverlay.Core.Analysis.SurpriseBuilder.Themes.FirstOrDefault(t => t.Key == parts[1])?.Label ?? parts[1] : "";
            string champ = parts[0].Length > 0 ? char.ToUpperInvariant(parts[0][0]) + parts[0][1..] : parts[0]; // saved lower-case
            return $"{style} {champ}";
        }
    }

    private void ExportBuilds_Click(object sender, RoutedEventArgs e)
    {
        if (_exportBuilds is null) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"SecretOP-builds-{DateTime.Now:yyyy-MM-dd}{LeagueOverlay.Core.Builds.BuildShare.Extension}",
            Filter = $"Secret OP builds|*{LeagueOverlay.Core.Builds.BuildShare.Extension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;
        BuildsShareResult.Text = _exportBuilds(dialog.FileName);
    }

    private async void ImportBuilds_Click(object sender, RoutedEventArgs e)
    {
        if (_importBuilds is null) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = $"Secret OP builds|*{LeagueOverlay.Core.Builds.BuildShare.Extension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads",
        };
        if (dialog.ShowDialog(this) != true) return;
        ImportBuildsButton.IsEnabled = ExportBuildsButton.IsEnabled = false;
        BuildsShareResult.Text = "Importing…";
        try { BuildsShareResult.Text = await _importBuilds(dialog.FileName); }
        finally { ImportBuildsButton.IsEnabled = ExportBuildsButton.IsEnabled = true; }
    }

    /// <summary>Shows the page picked in the sidebar.</summary>
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageGeneral is null) return; // still loading
        PageGeneral.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageLook.Visibility = NavLook.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageAccount.Visibility = NavAccount.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageChampSelect.Visibility = NavChampSelect.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageData.Visibility = NavData.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A full "Name#Tag" pasted into the name box is split into the two boxes.</summary>
    private void RivalName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (LeagueOverlay.Core.History.RiotIds.Split(RivalNameBox.Text) is not { } id) return;
        RivalNameBox.Text = id.Name;
        RivalTagBox.Text = id.Tag;
        RivalNameBox.CaretIndex = RivalNameBox.Text.Length;
    }

    private async void TestKey_Click(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Password.Trim();
        if (key.Length == 0) { KeyResult.Text = "Paste a key first."; return; }
        var region = RegionBox.SelectedItem as RiotRegion ?? RiotRegion.Default;
        TestKeyButton.IsEnabled = false;
        KeyResult.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
        KeyResult.Text = "Checking…";
        bool ok = false;
        try
        {
            using var client = new RiotClient(key, region);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var _ = await client.PlatformStatusAsync(cts.Token);
            ok = true;
            KeyResult.Text = $"Key works for {region.Label}.";
        }
        catch (RiotKeyException) { KeyResult.Text = "Riot rejected this key. Development keys expire after 24 hours: generate a new one."; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { KeyResult.Text = "Couldn't reach Riot. Check your connection and try again."; }
        finally
        {
            TestKeyButton.IsEnabled = true;
            KeyResult.Foreground = (System.Windows.Media.Brush)FindResource(ok ? "OkBrush" : "ErrBrush");
        }
    }

    private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Load(Hotkey.Parse(Settings.DefaultToggleHotkey, default), 350, 2);
        SetOpacitySliders(Settings.DefaultBackgroundOpacity, 1); // the slider events update the preview
        SurpriseMasteryBox.SelectedIndex = SurpriseOddsBox.SelectedIndex = SurpriseRoleBox.SelectedIndex = 0;
        SurpriseAvoidLosingBox.IsChecked = true;
        ReplaceRunesBox.IsChecked = false;
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message ?? "";
        ErrorText.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
