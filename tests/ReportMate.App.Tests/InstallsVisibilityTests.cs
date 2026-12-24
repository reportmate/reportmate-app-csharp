using System.Text.Json;
using ReportMate.App.Services;
using Xunit;

namespace ReportMate.App.Tests;

public class InstallsVisibilityTests
{
    private static bool Read(string response)
    {
        using var json = JsonDocument.Parse(response);
        return InstallsVisibility.Read(
            json.RootElement.TryGetProperty("installs", out var installs) ? installs.Clone() : null);
    }

    [Theory]
    [InlineData("""{"installs":{"show":true}}""", true)]
    [InlineData("""{"installs":{"show":false}}""", false)]
    [InlineData("""{}""", true)]
    [InlineData("""{"installs":null}""", true)]
    [InlineData("""{"installs":{}}""", true)]
    [InlineData("""{"installs":{"show":null}}""", true)]
    public void OnlyAnExplicitFalseHides(string response, bool shown) => Assert.Equal(shown, Read(response));

    [Fact]
    public void HidesOnlyInstallsAndItsCard()
    {
        Assert.Equal(["installs"], DeepLink.Sections.Where(s => !InstallsVisibility.Shows(s, false)));
        Assert.All(DeepLink.Sections, s => Assert.True(InstallsVisibility.Shows(s, true)));
        Assert.False(InstallsVisibility.ShowsCard("installHealth", false));
        Assert.True(InstallsVisibility.ShowsCard("installHealth", true));
        Assert.True(InstallsVisibility.ShowsCard("managementToolLogs", false));
    }

    [Theory]
    [InlineData("reportmate://installs?filter=errors", "reportmate://dashboard")]
    [InlineData("reportmate://device/SAMPLE1?tab=installs&filter=errors", "reportmate://device/SAMPLE1")]
    [InlineData("reportmate://this-device?tab=installs", "reportmate://this-device")]
    [InlineData("reportmate://device/SAMPLE1?tab=management&tool=installs", "reportmate://device/SAMPLE1?tab=management&tool=installs")]
    public void LinksToHiddenPagesGoSomewhereSensible(string link, string expected)
    {
        var parsed = DeepLink.Parse(link)!;
        Assert.Equal(expected, InstallsVisibility.Redirect(parsed, false).ToAppUrl());
        Assert.Same(parsed, InstallsVisibility.Redirect(parsed, true));
    }
}
