// Explicit usings: this file is also compiled into the test project, which does not
// enable implicit usings.
using System;
using System.Text.Json;

namespace ReportMate.App.Services;

/// <summary>
/// Whether the fleet shows Installs. The API works it out and sends it as
/// <c>installs.show</c> beside the settings document; the app follows it as the web does.
/// </summary>
public static class InstallsVisibility
{
    private const string Name = "installs";

    /// <summary>The last answer from the API; true until it says otherwise.</summary>
    public static bool Show { get; private set; } = true;

    public static event Action? Changed;

    public static void Apply(bool show)
    {
        if (show == Show) return;
        Show = show;
        Changed?.Invoke();
    }

    /// <summary>Only an explicit false hides Installs, so an older server changes nothing.</summary>
    public static bool Read(JsonElement? installs) =>
        !(installs is { ValueKind: JsonValueKind.Object } section
          && section.TryGetProperty(ApiNames.Json(nameof(ReportMate.Api.InstallsVisibility.Show)), out var show)
          && show.ValueKind == JsonValueKind.False);

    /// <summary>Whether the report or device tab with this name is offered.</summary>
    public static bool Shows(string? page, bool show) =>
        show || !string.Equals(page, Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the dashboard draws this insight card.</summary>
    public static bool ShowsCard(string key, bool show) => show || key != "installHealth";

    /// <summary>
    /// Where a link goes: the dashboard for the hidden report, the device page for
    /// the hidden device tab. Other links are unchanged.
    /// </summary>
    public static DeepLink Redirect(DeepLink link, bool show)
    {
        if (show) return link;
        if (!Shows(link.Section, show)) return DeepLink.For("dashboard");
        if (link.Section is "device" or "this-device" && !Shows(link.DeviceTab, show))
            return DeepLink.For(link.Section, link.Argument);
        return link;
    }
}
