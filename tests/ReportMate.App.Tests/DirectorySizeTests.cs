using ReportMate.App.Services;
using Xunit;

namespace ReportMate.App.Tests;

public class DirectorySizeTests
{
    [Theory]
    [InlineData(0L, "unknown", "Unknown")]
    [InlineData(2048L, "partial", "At least 2 KB")]
    [InlineData(2048L, "complete", "2 KB")]
    [InlineData(2048L, null, "2 KB")]
    public void SizeFollowsTheMeasurementStatus(long bytes, string? status, string expected) =>
        Assert.Equal(expected, Format.DirectorySize(bytes, status));

    [Fact]
    public void OnlyIncompleteMeasurementsCarryANote()
    {
        Assert.Equal("Could not be read", Format.MeasurementNote("unknown"));
        Assert.Equal("Not read in full", Format.MeasurementNote("partial"));
        Assert.Null(Format.MeasurementNote("complete"));
        Assert.Null(Format.MeasurementNote(null));
    }
}
