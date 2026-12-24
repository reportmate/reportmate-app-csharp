using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Text.Json;
using ReportMate.App.Services;
using ReportMate.App.Views.Shared;

namespace ReportMate.App.Views.Fleet;

/// <summary>
/// The fleet reports, in the order the web app's Reports menu lists them. The Mac
/// client uses the same ids and order so the two apps stay tab for tab identical.
/// </summary>
/// <param name="Glyph">
/// Segoe MDL2 Assets codepoint for the tab and card, chosen to read as the web's
/// icon for the same report does.
/// </param>
public sealed record ReportArea(string Id, string Title, string Subtitle, Accent Accent, string Glyph)
{
    public static readonly IReadOnlyList<ReportArea> All =
    [
        new("installs", "Installs", "Managed software across the fleet", Accent.Emerald, ""),
        new("applications", "Applications", "Installed versions and usage", Accent.Blue, ""),
        new("system", "System", "Operating systems and updates", Accent.Purple, ""),
        new("management", "Management", "Enrolment and policy", Accent.Yellow, ""),
        new("identity", "Identity", "Accounts, groups and sign-in", Accent.Indigo, ""),
        new("hardware", "Hardware", "Models, memory and storage", Accent.Orange, ""),
        new("peripherals", "Peripherals", "Printers, displays and devices", Accent.Pink, ""),
        new("security", "Security", "Protection status and findings", Accent.Red, ""),
        new("network", "Network", "Connectivity and addressing", Accent.Teal, ""),
    ];

    /// <summary>The reports to list: all of them, less Installs when the fleet hides it.</summary>
    public static IEnumerable<ReportArea> Offered =>
        All.Where(a => InstallsVisibility.Shows(a.Id, InstallsVisibility.Show));

    public static ReportArea? ById(string id) =>
        All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The Reports landing page: every report as a card, for narrow windows.</summary>
public sealed class ReportsPage : FleetPage
{
    /// <summary>Raised when a report card is chosen, so the shell can navigate.</summary>
    public static event Action<string>? ReportChosen;

    protected override Task<UIElement> BuildAsync()
    {
        var page = new StackPanel();
        page.Children.Add(Ui.TabHeader("Reports", "Fleet-wide views of every module", "", Accent.Blue));

        // As many columns as the window has room for, rather than a fixed three.
        var grid = Ui.CardGrid(260, 14);
        grid.MaxColumns = 6;
        grid.Margin = new Thickness(0, 20, 0, 0);
        // The applications drill-downs are pages of their own on the web, so they get
        // their own cards here rather than being reachable only by a link.
        var areas = ReportArea.Offered
            .Append(new ReportArea("applications/coverage", "Usage Coverage",
                "Which devices report application usage", Accent.Emerald, ""))
            // Failed check-ins are the only view whose subject is absent from
            // every other one: a device the server turned away never became a
            // device, so it is in no list and raises no warning.
            .Append(new ReportArea("failures", "Failed Check-ins",
                "Devices the server turned away", Accent.Red, ""));
        foreach (var area in areas)
        {
            var body = new StackPanel();
            body.Children.Add(Ui.Text(area.Title, "TitleTextStyle"));
            var sub = Ui.Caption(area.Subtitle);
            sub.TextWrapping = TextWrapping.Wrap;
            sub.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(sub);

            var card = Ui.Card(body, new Thickness(18, 16, 18, 18));
            card.Cursor = Cursors.Hand;
            var id = area.Id;
            card.MouseLeftButtonUp += (_, _) => ReportChosen?.Invoke(id);
            grid.Children.Add(card);
        }
        page.Children.Add(grid);
        return Task.FromResult<UIElement>(page);
    }
}

/// <summary>
/// One fleet report: the charted distributions across the top and a row per device
/// underneath, the same shape the web report pages use. The row content is driven by
/// the report's spec rather than hand-written per module.
/// </summary>
public sealed class ReportPage : FleetPage
{
    private readonly ReportArea _area;

    private readonly string? _category;
    private readonly DeepLink? _carried;

    public ReportPage(ReportArea area, string? category = null, DeepLink? carried = null)
    {
        _area = area;
        _category = category;
        _carried = carried;
    }

    public DeepLink CurrentLink() => Link ?? _carried ?? ModuleTabs.Link(_area.Id, _category ?? ModuleTabs.DefaultKey(_area.Id));

    private new string? Filter(string key) => CurrentLink()[key];

    protected override (string, string, Accent)? Heading =>
        (_area.Title, _area.Subtitle, _area.Accent);

    protected override async Task<UIElement> BuildAsync()
    {
        var page = new StackPanel();
        var spec = _category is null ? ReportSpec.For(_area.Id) : ReportSpec.SecurityCategory(_category);
        if (spec is null)
        {
            page.Children.Add(Ui.TabHeader(_area.Title, _area.Subtitle, "", _area.Accent));
            page.Children.Add(Ui.Card(Ui.EmptyState($"No report is defined for {_area.Title.ToLowerInvariant()} yet.")));
            return page;
        }

        var result = spec.PageSize is { } pageSize
            ? await FleetApiClient.Instance.GetAllPagesAsync(spec.Module, pageSize)
            : await FleetApiClient.Instance.GetModuleAsync(spec.Module, spec.Limit);
        if (!result.Ok)
        {
            page.Children.Add(Ui.TabHeader(_area.Title, _area.Subtitle, "", _area.Accent));
            page.Children.Add(FleetUnavailable(result.Status, result.Detail));
            return page;
        }

        var loaded = result.Data!;

        // The toolbar's platform scope, applied before anything is counted so the
        // charts, the table and the caption all describe the same population.
        if (PlatformFilter.Current != PlatformScope.All)
            loaded = loaded.Where(r => PlatformFilter.Includes(PlatformField.Read(r))).ToList();

        var rows = ApplyLinkFilters(spec, loaded);

        // Agents that have stopped running are listed by the installs filters
        // endpoint, not marked on the rows, so that link needs one more read.
        if (spec.Module == "installs" && Filter("stale") == "1")
        {
            var filters = await FleetApiClient.Instance.GetRawAsync("/api/v1/installs/filters");
            if (filters.Ok)
            {
                var stale = Insights.StaleAgents(filters.Data!.RootElement).Serials;
                rows = rows.Where(r => stale.Contains(Insights.Str(r, "serialNumber"))).ToList();
            }
        }
        var capped = spec.Limit is { } cap && loaded.Count >= cap;
        var narrowed = rows.Count != loaded.Count;

        // How many devices a capped page actually covers. An item-level report caps
        // at a row count, and rows arrive grouped by device, so the first five
        // thousand managed items came from fifty machines rather than a spread of the
        // fleet -- charts drawn over them look fleet-wide and are not. Saying the
        // device count out loud is what stops the distributions being read as a
        // statement about everything.
        var deviceCount = capped ? DistinctDevices(rows) : 0;

        var count = Ui.Caption(narrowed
            ? $"{rows.Count:N0} of {loaded.Count:N0} {spec.RowNoun}"
            : capped
                ? $"first {rows.Count:N0} {spec.RowNoun}, from {deviceCount:N0} devices"
                : $"{rows.Count:N0} {spec.RowNoun}");
        // Management's title is a switch between its two views: the device management
        // service, and the management tools' own logs.
        var right = WithActiveFilters(count);
        // The module reports with more than one view title themselves with the switch
        // between them, as the web does: System's Services and Updates, Management's
        // profiles and tools logs, Security's vulnerabilities, Identity's posture.
        page.Children.Add(ModuleTabs.All.ContainsKey(_area.Id)
            ? ModuleSwitch.Header(this, _area.Id, _category ?? ModuleTabs.DefaultKey(_area.Id), right)
            : Ui.TabHeader(_area.Title, _area.Subtitle, "", _area.Accent, right));

        // Enrollment health problem filters, on the Device Management Service report.
        if (spec.Module == "management") page.Children.Add(EnrollmentHealthBar());

        if (_category == "certificates") page.Children.Add(CertificateLookup());

        if (rows.Count == 0)
        {
            page.Children.Add(Ui.Card(Ui.EmptyState(narrowed
                ? $"Nothing in the {_area.Title.ToLowerInvariant()} report matches this link's filters."
                : $"No {_area.Title.ToLowerInvariant()} data has been reported.")));
            return page;
        }

        // A certificate link opens the security report on the certificates it names,
        // which the per-device rows cannot show, so they get a table of their own.
        if (spec.Module == "security" && (Filter("certSearch") is not null || Filter("certStatus") is not null))
            page.Children.Add(await CertificatesAsync(Filter("certSearch"), Filter("certStatus"), Filter("certClass")));

        var distributions = BuildDistributions(spec, rows,
            capped ? $"{deviceCount:N0} devices" : null, includeUniform: _category is not null);
        if (distributions is not null) page.Children.Add(distributions);
        page.Children.Add(BuildTable(spec, rows, Filter("q") ?? Filter("search")));
        if (capped)
            page.Children.Add(Ui.Caption(
                $"Showing the first {rows.Count:N0} {spec.RowNoun}, which came from {deviceCount:N0} devices. "
                + "Rows arrive grouped by device, so this is the first few devices rather than a "
                + "sample of the fleet, and the figures above describe them alone."));
        return page;
    }

    /// <summary>
    /// The row count, and when a link narrowed the report, what it narrowed by and a
    /// way back to the whole report -- a dashboard click lands here filtered, and
    /// nothing else on the page would say so.
    /// </summary>
    private UIElement WithActiveFilters(UIElement count)
    {
        var query = CurrentLink().Query;
        var active = query.AllKeys
            .Where(k => k is not null && k != "tab" && !string.IsNullOrEmpty(query[k]))
            .Select(k => $"{k}: {query[k]}")
            .ToList();
        if (active.Count == 0) return count;

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var pill = Ui.Pill(string.Join(" · ", active), Tone.Info);
        pill.Margin = new Thickness(0, 0, 10, 0);
        pill.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(pill);
        if (count is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(count);
        var all = Ui.IconButton("\uE894", "Show all", (_, _) => DashboardView.Follow(this, ModuleTabs.Link(_area.Id, _category ?? ModuleTabs.DefaultKey(_area.Id))));
        all.Margin = new Thickness(10, 0, 0, 0);
        panel.Children.Add(all);
        return panel;
    }

    /// <summary>
    /// Narrow the rows by whatever the arriving link asked for. The web report pages
    /// carry their filters in the query, so a link copied from one reopens the same
    /// subset here rather than the whole report.
    /// </summary>
    private List<JsonElement> ApplyLinkFilters(ReportSpec spec, List<JsonElement> rows)
    {
        // The dashboard's rules first: a card's count and the rows its link opens
        // have to be counted the same way.
        var population = rows;
        var ruled = ReportFilters.Keys(spec.Module);
        foreach (var key in ruled)
            if (Filter(key) is { } value)
                rows = ReportFilters.Apply(spec.Module, key, value, population, rows) ?? rows;

        // Enrollment health: a device that did not report a value never matches a problem filter.
        if (spec.Module == "management" && EnrollmentHealth.Filters.From(Filter) is { Active: > 0 } health)
        {
            var now = DateTime.UtcNow;
            rows = rows.Where(r => EnrollmentHealth.Matches(r, health, now)).ToList();
        }

        foreach (var filter in spec.Filters)
        {
            if (ruled.Contains(filter.Key, StringComparer.OrdinalIgnoreCase)) continue;
            var raw = Filter(filter.Key);
            if (raw is null) continue;

            var wanted = filter.MultiValue
                ? raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [raw];
            if (wanted.Length == 0) continue;

            var field = new Field(filter.Key, filter.Path, Derive: filter.Derive);
            rows = rows
                .Where(r => field.ReadAll(r)
                    .Any(v => wanted.Contains(v, StringComparer.OrdinalIgnoreCase)))
                .ToList();
        }
        return rows;
    }

    /// <summary>
    /// The web's enrollment health filters: not compliant, MDM sync older than a number
    /// of days, MDM certificate expiring within 30 days. Each one is a link, so the
    /// filtered report can be shared and reopened like any other.
    /// </summary>
    private UIElement EnrollmentHealthBar()
    {
        var current = EnrollmentHealth.Filters.From(Filter);
        void Go(EnrollmentHealth.Filters next)
        {
            var kept = Link?.Query.AllKeys
                .Where(k => k is not null && !EnrollmentHealth.Params.Contains(k))
                .Select(k => (k!, Link.Query[k])) ?? [];
            DashboardView.Follow(this, DeepLink.For(_area.Id, null, kept.Concat(next.Pairs()).ToArray()));
        }
        Border Chip(string text, bool active, Action click)
        {
            var chip = Ui.FilterChip(text, 0, Tone.Info, active);
            if (chip.Child is StackPanel { Children.Count: > 1 } content) content.Children.RemoveAt(1);
            chip.MouseLeftButtonUp += (_, _) => click();
            return chip;
        }
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var label = Ui.Eyebrow("ENROLLMENT HEALTH");
        label.Margin = new Thickness(0, 0, 14, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(label);
        bar.Children.Add(Chip("Not compliant", current.NonCompliant, () => Go(current with { NonCompliant = !current.NonCompliant })));
        var sync = Ui.Caption("MDM sync older than");
        sync.Margin = new Thickness(10, 0, 8, 0);
        sync.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(sync);
        foreach (var days in EnrollmentHealth.SyncAgeChoices.Append(current.SyncOlderThanDays ?? 1).Distinct().Order())
            bar.Children.Add(Chip(days == 1 ? "1 day" : $"{days} days", current.SyncOlderThanDays == days,
                () => Go(current with { SyncOlderThanDays = current.SyncOlderThanDays == days ? null : days })));
        bar.Children.Add(Chip($"MDM certificate expiring within {current.CertExpiringDays ?? EnrollmentHealth.CertExpiryDays} days",
            current.CertExpiringDays is not null,
            () => Go(current with { CertExpiringDays = current.CertExpiringDays is null ? EnrollmentHealth.CertExpiryDays : null })));
        var note = Ui.Caption("Devices that did not report a value are excluded from these filters and shown as Unknown.");
        note.Margin = new Thickness(10, 0, 0, 0);
        note.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(note);
        return bar;
    }

    /// <summary>
    /// Where a row says which platform it came from. The modules disagree: most
    /// carry "platform", the network rows call it "operatingSystem" and the hardware
    /// rows "osName". Reading only the first leaves those two reports unable to
    /// answer the question at all, so a platform filter would empty them.
    /// </summary>
    private static readonly Field PlatformField =
        new("platform", "platform|operatingSystem|osName");

    /// <summary>
    /// The widget row: how the fleet splits across each dimension the report charts.
    /// Counts are described with the report's own row noun: the installs rows are
    /// managed items, and calling them devices put the fleet at 122,411 machines on
    /// a page whose header said 903.
    /// A dimension every device answers identically says nothing, so it is dropped.
    /// </summary>
    private static UIElement? BuildDistributions(ReportSpec spec, List<JsonElement> rows, string? coverage = null, bool includeUniform = false)
    {
        var cards = new List<UIElement>();
        var platformField = PlatformField;
        foreach (var field in spec.Distributions)
        {
            // A field that only exists on one platform is counted over that
            // platform's devices alone. The others report it as false rather than
            // omitting it, so including them turns "not applicable" into "off".
            var source = field.Platform is null
                ? rows
                : rows.Where(r => string.Equals(platformField.Read(r), field.Platform, StringComparison.OrdinalIgnoreCase)).ToList();
            if (source.Count == 0) continue;

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            // Two spellings of one value merge, so the label has to be chosen rather
            // than inherited from whichever row happened to arrive first: 1,046
            // printers report RICOH and 8 report Ricoh, and the bar should not be
            // named after the eight.
            var spellings = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            var answered = 0;
            foreach (var row in source)
            {
                var values = field.ReadAll(row).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (values.Count > 0) answered++;
                foreach (var value in values)
                {
                    counts[value] = counts.GetValueOrDefault(value) + 1;
                    if (!spellings.TryGetValue(value, out var seen))
                        spellings[value] = seen = new Dictionary<string, int>(StringComparer.Ordinal);
                    seen[value] = seen.GetValueOrDefault(value) + 1;
                }
            }

            string Label(string value) =>
                spellings.TryGetValue(value, out var seen)
                    ? seen.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).First().Key
                    : value;

            // Rows that answered nothing get a bucket of their own, so the bars sum to
            // the population and a field the other platform does not report shows up
            // as a large visible Unknown rather than a quietly smaller chart. Only
            // for scalar fields: on a path that crosses an array, answering nothing
            // means the device has none of that thing, which is not the same as not
            // having said.
            var scalar = !field.Path.Contains("[]", StringComparison.Ordinal);
            if (scalar && answered < source.Count)
                counts["Unknown"] = counts.GetValueOrDefault("Unknown") + (source.Count - answered);

            if (counts.Count < 2 && !includeUniform) continue;

            var total = counts.Values.Sum();
            var body = new StackPanel();
            foreach (var (name, count) in counts.OrderByDescending(kv => kv.Value).Take(6))
                body.Children.Add(Charts.Bar(Label(name), count, total, Tone.Info,
                    platform: field.Label is "Platform" or "Operating system" ? Label(name) : null));

            if (counts.Count > 6)
                body.Children.Add(Ui.Caption($"and {counts.Count - 6:N0} more"));

            // The subtitle names the population, so a reader is never left inferring
            // that a partial figure describes the whole fleet. A field that only some
            // rows answer says so on its own, without anyone having to have noticed
            // why -- physical memory is named differently by the two clients, and
            // reading one name quietly turned a fleet chart into a Windows one.
            var partial = answered < source.Count;
            var scope = field.Platform is not null
                ? $"{counts.Count:N0} distinct across {source.Count:N0} {field.Platform} {spec.RowNoun}"
                : partial
                    ? $"{counts.Count:N0} distinct across {answered:N0} of {source.Count:N0} {spec.RowNoun}"
                    : coverage is null
                        ? $"{counts.Count:N0} distinct"
                        : $"{counts.Count:N0} distinct across {coverage}";
            cards.Add(Ui.StatBlock(field.Label, scope, "", Accent.Blue, Pad(body)));
        }

        if (cards.Count == 0) return null;

        // The charts flow into as many columns as fit, so a wide window shows every
        // distribution in a row or two above the table instead of three per line.
        var grid = Ui.CardGrid(300, 14);
        grid.MaxColumns = 6;
        grid.Margin = new Thickness(0, 20, 0, 14);
        foreach (var card in cards) grid.Children.Add(card);
        return grid;
    }

    private UIElement BuildTable(ReportSpec spec, List<JsonElement> rows, string? query)
    {
        var headers = spec.Columns.Select(c => c.Header).ToList();
        var data = rows.Select(row => new ReportRow(
            headers.Zip(spec.Columns.Select(c => _category is not null && c.Field.Platform is { } platform
                && !string.Equals(PlatformField.Read(row), platform, StringComparison.OrdinalIgnoreCase)
                    ? "Not applicable" : c.Field.Read(row))).ToDictionary(p => p.First, p => p.Second)) { Source = row })
            .ToList();

        var columns = spec.Columns
            .Select(c => Col.Text(c.Header, $"[{c.Header}]", c.Width, star: c.Star, mono: c.Mono))
            .ToArray();

        var title = spec.Module switch
        {
            "hardware" => "Hardware Specifications",
            "applications" => "Applications",
            "installs" => "Managed Items",
            _ => "Devices",
        };
        var table = new FilteredTable<ReportRow>(title, "{0} of {1} " + spec.RowNoun,
            data, (r, q) => r.Matches(q), columns,
            $"Search {spec.RowNoun}...", $"No {spec.RowNoun} match the current filters")
            .WithQuery(query)
            // Every report row belongs to a device; clicking it opens that device.
            .WithRowLink(r => r["Serial"] is { Length: > 0 } serial ? DeepLink.For("device", serial, ("tab", _category is null ? null : "security")) : null)
            // The columns on screen; the management report adds every enrollment health field, as the web export does.
            .WithCsv($"{spec.Module}-{_category ?? "report"}-{DateTime.Now:yyyy-MM-dd}.csv",
                spec.Module == "management" ? [.. headers, .. EnrollmentHealth.CsvHeaders] : [.. headers],
                r => spec.Module == "management" && r.Source is { } source
                    ? headers.Select(h => (string?)r[h]).Concat(EnrollmentHealth.CsvValues(source))
                    : headers.Select(h => (string?)r[h]))
            .Build();
        table.Margin = new Thickness(0, 6, 0, 0);
        return table;
    }

    private UIElement CertificateLookup()
    {
        var search = new TextBox { Text = Filter("certSearch") ?? "", Width = 230, Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(search, "Certificate name");
        var status = new ComboBox { ItemsSource = new[] { "all", "valid", "expiring", "expired" }, SelectedItem = Filter("certStatus") ?? "all", Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(status, "Certificate status");
        var systemManaged = new CheckBox { Content = CertificateView.ShowSystemManagedLabel, IsChecked = Filter("certClass") == "all", Margin = new Thickness(0, 0, 8, 0) };
        void Search()
        {
            var query = CurrentLink().Query;
            var kept = query.AllKeys.Where(k => k is not null and not ("tab" or "certSearch" or "certStatus" or "certClass"))
                .Select(k => (k!, query[k]));
            var lookup = new (string, string?)[]
            {
                ("tab", "certificates"), ("certSearch", search.Text.Trim()), ("certStatus", status.SelectedItem as string ?? "all"),
                ("certClass", systemManaged.IsChecked == true ? "all" : null),
            };
            DashboardView.Follow(this, DeepLink.For("security", null, [.. kept, .. lookup]));
        }
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Search();
        };
        return Ui.HStack(search, status, systemManaged, Ui.IconButton("\uE721", "Search certificates", (_, _) => Search()));
    }

    /// <summary>
    /// The fleet certificate search, <c>/api/v1/security/certificates</c>, for the
    /// <c>certSearch</c> and <c>certStatus</c> link parameters.
    /// </summary>
    private static async Task<UIElement> CertificatesAsync(string? search, string? status, string? certClass)
    {
        var query = "/api/v1/security/certificates?limit=2000"
            + (string.IsNullOrWhiteSpace(search) ? "" : "&search=" + Uri.EscapeDataString(search))
            + (status is "expired" or "expiring" or "valid" ? "&status=" + status : "")
            + (certClass == "all" ? "&class=all" : "");
        var result = await FleetApiClient.Instance.GetRawAsync(query);
        var title = string.IsNullOrWhiteSpace(search) ? "Certificates" : $"Certificates matching \u201c{search}\u201d";
        if (!result.Ok)
        {
            var failed = Ui.StatBlock(title, result.Detail ?? "The certificate search could not be loaded.", "", Accent.Red,
                new Border());
            failed.Margin = new Thickness(0, 20, 0, 0);
            return failed;
        }

        var root = result.Data!.RootElement;
        var certs = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : [];
        certs = certs.Where(c => PlatformFilter.Includes(Insights.Str(c, "platform"))).ToList();
        var data = certs
            .OrderBy(c => Insights.Number(c, "daysUntilExpiry") ?? double.MaxValue)
            .Select(c => new ReportRow(new Dictionary<string, string>
            {
                ["Common name"] = Insights.Str(c, "commonName"),
                ["Device"] = Insights.Str(c, "deviceName"),
                ["Serial"] = Insights.Str(c, "serialNumber"),
                ["Expires in"] = Insights.Number(c, "daysUntilExpiry") is { } d ? $"{d:0} days" : "",
                ["Status"] = Insights.Str(c, "status"),
                ["Issuer"] = Insights.Str(c, "issuer"),
                ["Store"] = Insights.Str(c, "storeName"),
            }))
            .ToList();

        var table = new FilteredTable<ReportRow>(title, "{0} of {1} certificates", data, (r, q) => r.Matches(q),
            [
                Col.Text("Common name", "[Common name]", star: true),
                Col.Text("Device", "[Device]", 190),
                Col.Text("Serial", "[Serial]", 150, mono: true),
                Col.Text("Expires in", "[Expires in]", 110),
                Col.Text("Status", "[Status]", 110),
                Col.Text("Issuer", "[Issuer]", 220),
                Col.Text("Store", "[Store]", 120),
            ], "Search certificates...", "No certificates match").Build();
        table.Margin = new Thickness(0, 20, 0, 0);
        return table;
    }

    /// <summary>Distinct devices represented in a page of item-level rows.</summary>
    private static int DistinctDevices(List<JsonElement> rows)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var field = new Field("serial", "serialNumber");
        foreach (var row in rows)
        {
            var serial = field.Read(row);
            if (!string.IsNullOrWhiteSpace(serial)) seen.Add(serial);
        }
        return seen.Count;
    }

    private static UIElement Pad(UIElement body) =>
        new Border { Padding = new Thickness(20, 4, 20, 14), Child = body };
}

/// <summary>
/// A report row as the table sees it. The columns are decided by the report spec, so
/// the row is a bag of already-formatted strings addressed by header name.
/// </summary>
public sealed class ReportRow
{
    private readonly Dictionary<string, string> _values;
    private readonly string _haystack;

    public ReportRow(Dictionary<string, string> values)
    {
        _values = values;
        _haystack = string.Join(" ", values.Values);
    }

    /// <summary>The row the values were read from, for an export that carries more than the columns.</summary>
    public JsonElement? Source { get; init; }

    /// <summary>Indexer so a column can bind with the path "[Header]".</summary>
    public string this[string header] => _values.GetValueOrDefault(header) ?? "";

    public bool Matches(string query) =>
        string.IsNullOrWhiteSpace(query) || _haystack.Contains(query, StringComparison.OrdinalIgnoreCase);
}
