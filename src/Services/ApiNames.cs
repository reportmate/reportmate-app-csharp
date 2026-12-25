// Explicit usings: this file is also compiled into the test project, which does not
// enable implicit usings.
using System.Text.Json;

namespace ReportMate.App.Services;

/// <summary>
/// The JSON name of a field, taken from the generated API types in src/Api:
/// <c>ApiNames.Json(nameof(IngestFailure.DeviceName))</c>. A field the API renames
/// no longer compiles where it is read.
/// </summary>
public static class ApiNames
{
    public static string Json(string member) => JsonNamingPolicy.CamelCase.ConvertName(member);
}
