using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ReportMate.App.Services;
using Xunit;

namespace ReportMate.App.Tests;

/// <summary>
/// The classes the app reads API responses into are written by hand. Every field
/// they read has to exist in the type generated from the API's spec.
/// </summary>
public class ApiContractTests
{
    [Theory]
    [InlineData(typeof(FleetEvent), typeof(Api.FleetEvent))]
    [InlineData(typeof(EventsPayload), typeof(Api.EventsResponse))]
    [InlineData(typeof(FleetSettingsDocument), typeof(Api.SettingsResponse))]
    public void Every_field_the_app_reads_is_one_the_api_sends(Type app, Type api)
    {
        var missing = Names(app, settable: true).Except(Names(api, settable: false), StringComparer.Ordinal);
        Assert.Empty(missing);
    }

    private static string[] Names(Type type, bool settable) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => !settable || p.CanWrite)
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .ToArray();
}
