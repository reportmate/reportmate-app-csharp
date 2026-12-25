namespace ReportMate.App.Services;

public static class FleetSettings
{
    /// <summary>Read the document, and take its answer on Installs when it arrives.</summary>
    public static async Task<FleetApiClient.FleetResult<FleetSettingsDocument>> GetAsync(CancellationToken ct = default)
    {
        var result = await FleetApiClient.Instance.GetTypedAsync<FleetSettingsDocument>("/api/v1/settings", ct);
        if (result.Ok) InstallsVisibility.Apply(InstallsVisibility.Read(result.Data!.Installs));
        return result;
    }
}
