using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReportMate.App.Services;
using ReportMate.App.ViewModels;
using ReportMate.App.Views.Device.Tabs;
using ReportMate.App.Views.Shared;

namespace ReportMate.App.Views.Device;

public partial class DevicePage : Page
{
    private readonly DeviceViewModel _vm;
    private readonly List<DeviceTab> _tabs =
    [
        new InfoTab(),
        new InstallsTab(),
        new ApplicationsTab(),
        new SystemTab(),
        new ManagementTab(),
        new IdentityTab(),
        new HardwareTab(),
        new PeripheralsTab(),
        new SecurityTab(),
        new NetworkTab(),
        new EventsTab(),
    ];
    private DeviceTab? _active;

    /// <summary>This machine's report, read from the runner's local cache.</summary>
    public DevicePage() : this(null) { }

    /// <param name="remoteSerial">
    /// A fleet device to read from the API; null for this machine. One page is kept
    /// per serial, so going back to a device shows what it had at once.
    /// </param>
    public DevicePage(string? remoteSerial)
    {
        _vm = new DeviceViewModel(remoteSerial);
        // Before InitializeComponent, so the markup's StaticResource references resolve
        // when the dashboard carries its own resources.
        DashboardResources.Adopt(this);
        InitializeComponent();
        if (remoteSerial is not null) OpenCacheItem.Visibility = Visibility.Collapsed;
        BuildTabStrip();
        Loaded += async (_, _) =>
        {
            if (_vm.Snapshot.IsEmpty && !_vm.IsLoading) await ReloadAsync();
            // A fleet device shown again refreshes behind what it had, once that is a minute old.
            else if (IsRemote && !_vm.IsLoading && (_vm.LoadedAt is not { } at || DateTime.UtcNow - at > TimeSpan.FromMinutes(1)))
                await ReloadAsync();
            if (_watcher is null && _poll is null) StartAutoRefresh();
        };
        Unloaded += (_, _) =>
        {
            _watcher?.Dispose();
            _watcher = null;
            _poll?.Stop();
            _poll = null;
            _debounce?.Stop();
        };
    }

    private void BuildTabStrip()
    {
        var first = true;
        foreach (var tab in _tabs)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Ui.Icon(tab.Glyph, 15));
            content.Children.Add(new TextBlock { Text = tab.Label, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton
            {
                Content = content,
                GroupName = "DeviceTabs",
                Style = (Style)FindResource("DeviceTabStyle"),
                ToolTip = tab.Description,
                Tag = Ui.Brush($"Icon{tab.Accent}Foreground"),
                Margin = new Thickness(0, 0, 4, 0),
                IsChecked = first,
            };
            var captured = tab;
            rb.Checked += (_, _) => ShowTab(captured);
            TabStrip.Children.Add(rb);
            first = false;
        }
        _active = _tabs[0];
        ApplyInstallsVisibility();
    }

    /// <summary>Show or hide the Installs tab, moving to Info if it was the one showing.</summary>
    public void ApplyInstallsVisibility()
    {
        for (var i = 0; i < _tabs.Count; i++)
        {
            var shown = InstallsVisibility.Shows(_tabs[i].Id, InstallsVisibility.Show);
            TabStrip.Children[i].Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (!shown && ReferenceEquals(_active, _tabs[i])) ((RadioButton)TabStrip.Children[0]).IsChecked = true;
        }
    }

    /// <summary>
    /// Open the tab a reportmate:// link names. The web device page carries its tab as
    /// the URL fragment and the app form uses ?tab=, and DeepLink normalises both, so a
    /// link copied from either place lands on the same tab here.
    /// </summary>
    public void ApplyDeepLink(DeepLink link)
    {
        var wanted = link.DeviceTab;
        if (string.IsNullOrWhiteSpace(wanted)) return;

        // A Management Tools Logs link opens the log viewer on its tool and level.
        if (link["tool"] is not null || link["level"] is not null)
            foreach (var management in _tabs.OfType<ManagementTab>())
            {
                management.ShowLogs(link["tool"], link["level"]);
                if (ReferenceEquals(_active, management) && !_vm.Snapshot.IsEmpty) ShowTab(management);
            }

        var index = _tabs.FindIndex(t => string.Equals(t.Label, wanted, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index >= TabStrip.Children.Count) return;
        if (TabStrip.Children[index] is RadioButton rb) rb.IsChecked = true;
    }

    /// <summary>True when this page shows a fleet device read from the API.</summary>
    public bool IsRemote => _vm.RemoteSerial is not null;

    /// <summary>The serial this page shows: the fleet device's, or this machine's once read.</summary>
    public string SerialNumber => _vm.RemoteSerial ?? _vm.SerialNumber;

    /// <summary>A link to this device, carrying the tab currently being shown.</summary>
    public DeepLink CurrentLink() =>
        DeepLink.For("device", _vm.SerialNumber, ("tab", _active?.Label?.ToLowerInvariant()));

    private void ShowTab(DeviceTab tab)
    {
        _active = tab;
        if (_vm.Snapshot.IsEmpty) return;
        tab.Render(_vm.Snapshot);
        TabHost.Content = tab;
        ContentScroller.ScrollToTop();
    }

    private async Task ReloadAsync()
    {
        // The first read draws the page in skeleton, header and tab alike; a refresh
        // over a report already on screen leaves it in place until the new one lands.
        if (_vm.Snapshot.IsEmpty) ShowSkeleton();
        await _vm.LoadAsync();
        foreach (var tab in _tabs) tab.Invalidate();
        RenderHeader();
        if (_vm.Snapshot.IsEmpty)
        {
            TabHost.Content = null;
            EmptyPanel.Visibility = Visibility.Visible;
            EmptyDetail.Text = IsRemote
                ? _vm.Error ?? "The API has no report for this device yet."
                : _vm.Error is null
                    ? $"Nothing has been collected on this device yet. Run a collection to build the report; the runner writes it to {DeviceSnapshotStore.Instance.CacheRoot}."
                    : $"Could not read the local cache: {_vm.Error}";
            return;
        }
        EmptyPanel.Visibility = Visibility.Collapsed;
        ShowTab(_active ?? _tabs[0]);
    }

    private void ShowSkeleton()
    {
        EmptyPanel.Visibility = Visibility.Collapsed;
        DeviceNameText.Text = "";
        PillsPanel.Children.Clear();
        var name = Skeleton.Line(180, 16);
        name.Margin = new Thickness(0, 0, 12, 0);
        PillsPanel.Children.Add(Skeleton.Pulse(name));
        foreach (var width in new[] { 90.0, 110, 100 })
        {
            var pill = Skeleton.Block(width, 22, 11);
            pill.Margin = new Thickness(0, 0, 8, 0);
            PillsPanel.Children.Add(Skeleton.Pulse(pill));
        }
        TabHost.Content = Skeleton.Capped(Skeleton.Pulse(Skeleton.DeviceTab()), () => _ = ReloadAsync());

        // The header's placeholders keep to the same ten seconds.
        var limit = new System.Windows.Threading.DispatcherTimer { Interval = Skeleton.Limit };
        limit.Tick += (_, _) =>
        {
            limit.Stop();
            if (_vm.Snapshot.IsEmpty && DeviceNameText.Text.Length == 0) PillsPanel.Children.Clear();
        };
        limit.Start();
    }

    private void RenderHeader()
    {
        DeviceNameText.Text = _vm.DeviceName;
        // The platform's own logo: this machine is Windows, a fleet device is whatever the API says.
        if (IsRemote && Shared.PlatformIcon.GeometryFor(_vm.Snapshot.Platform) is { } mark)
        {
            PlatformMark.Data = mark;
            PlatformMark.ToolTip = Shared.PlatformIcon.Kind(_vm.Snapshot.Platform) == "mac" ? "macOS" : "Windows";
        }
        VersionText.Text = string.IsNullOrEmpty(_vm.ClientVersion) ? "" : $"ReportMate v{_vm.ClientVersion}";
        VersionText.ToolTip = _vm.Snapshot.NewestRunDirectory;

        PillsPanel.Children.Clear();
        void Add(UIElement e) { if (e is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 8, 0); PillsPanel.Children.Add(e); }

        if (!string.IsNullOrWhiteSpace(_vm.AssetTag)) Add(Ui.CopyPill(_vm.AssetTag, "Click to copy asset tag"));
        if (!string.IsNullOrWhiteSpace(_vm.SerialNumber)) Add(Ui.CopyPill(_vm.SerialNumber, "Click to copy serial number"));
        if (!string.IsNullOrWhiteSpace(_vm.IpAddress)) Add(Ui.CopyPill(_vm.IpAddress!, "Click to copy IP address"));
        // The newest module's time, with every module's time behind it. The modules
        // run on different schedules, so one number here described the page as
        // fresher than most of what it was showing -- and after the event.json
        // fallback a module can legitimately be a day older than its neighbours.
        var seen = Ui.Pill($"Collected {_vm.LastSeenLabel}");
        seen.ToolTip = _vm.CollectionDetail;
        Add(seen);
        if (_vm.StatusPill is { } status)
            Add(Ui.Pill(status, status == "Missing" ? Tone.Error : Tone.Warning));
    }

    // The endpoint collects on its own schedule and there is no operator action to
    // take here, so the page follows the cache instead of offering a Refresh button:
    // a watcher picks up a finished run within a second, and a slow timer covers the
    // cases a watcher misses (a run directory created while the app was suspended).
    private void StartAutoRefresh()
    {
        // A fleet device has no cache here to watch; it refreshes every five minutes,
        // as the fleet pages do.
        if (IsRemote)
        {
            _poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _poll.Tick += async (_, _) => await ReloadAsync();
            _poll.Start();
            return;
        }

        var root = DeviceSnapshotStore.Instance.CacheRoot;
        if (System.IO.Directory.Exists(root))
        {
            _watcher = new System.IO.FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = System.IO.NotifyFilters.FileName | System.IO.NotifyFilters.LastWrite,
                Filter = "*.json",
            };
            System.IO.FileSystemEventHandler onChange = (_, _) => ScheduleReload();
            _watcher.Created += onChange;
            _watcher.Changed += onChange;
            _watcher.Renamed += (_, _) => ScheduleReload();
            _watcher.EnableRaisingEvents = true;
        }

        _poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        _poll.Tick += async (_, _) => await ReloadAsync();
        _poll.Start();
    }

    /// <summary>
    /// A run writes many files in a burst, so coalesce the watcher's events into a
    /// single reload once writing has been quiet briefly.
    /// </summary>
    private void ScheduleReload()
    {
        Dispatcher.InvokeAsync(() =>
        {
            _debounce ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _debounce.Stop();
            _debounce.Tick -= OnDebounceTick;
            _debounce.Tick += OnDebounceTick;
            _debounce.Start();
        });
    }

    private async void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounce?.Stop();
        await ReloadAsync();
    }

    private System.IO.FileSystemWatcher? _watcher;
    private System.Windows.Threading.DispatcherTimer? _poll;
    private System.Windows.Threading.DispatcherTimer? _debounce;

    private void OnCopySerial(object sender, RoutedEventArgs e) => ClipboardHelper.Copy(_vm.SerialNumber);
    private void OnCopyAssetTag(object sender, RoutedEventArgs e) => ClipboardHelper.Copy(_vm.AssetTag);
    private void OnCopyIp(object sender, RoutedEventArgs e) => ClipboardHelper.Copy(_vm.IpAddress);

    // Three link forms, as on the Mac: the handoff link is the one to share, because a
    // bare reportmate:// link simply fails on a machine with no handler.
    private void OnCopyHandoffLink(object sender, RoutedEventArgs e) =>
        ClipboardHelper.Copy(CurrentLink().ToHandoffUrl(ConfigManager.Instance.WebDashboardUrl));

    private void OnCopyWebLink(object sender, RoutedEventArgs e) =>
        ClipboardHelper.Copy(CurrentLink().ToWebUrl(ConfigManager.Instance.WebDashboardUrl));

    private void OnCopyAppLink(object sender, RoutedEventArgs e) =>
        ClipboardHelper.Copy(CurrentLink().ToAppUrl());

    private void OnOpenCache(object sender, RoutedEventArgs e)
    {
        // A fleet device's cache is on that device, not this one.
        if (IsRemote) return;
        var dir = _vm.Snapshot.NewestRunDirectory ?? DeviceSnapshotStore.Instance.CacheRoot;
        if (!System.IO.Directory.Exists(dir)) return;
        Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = dir, UseShellExecute = true });
    }

    private void OnOpenWeb(object sender, RoutedEventArgs e)
    {
        var web = ConfigManager.Instance.WebDashboardUrl;
        if (string.IsNullOrWhiteSpace(web) || string.IsNullOrWhiteSpace(_vm.SerialNumber)) return;
        var url = CurrentLink().ToWebUrl(web);
        SafeLinks.TryOpen(url);
    }

    /// <summary>Lets the Run page hand control back after a collection finishes.</summary>
    public async Task RefreshAfterRunAsync() => await ReloadAsync();
}
