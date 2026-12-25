using System;
using System.Collections.Generic;

namespace ReportMate.App.Services;

public sealed class FleetEvent
{
    public string? Id { get; set; }
    public string? Device { get; set; }
    public string? DeviceName { get; set; }
    public string? SerialNumber { get; set; }
    public string? AssetTag { get; set; }
    public string? Kind { get; set; }
    public string? EventType { get; set; }
    public string? Message { get; set; }
    public string? Platform { get; set; }

    /// <summary>The API sends both; ts is the one always populated.</summary>
    public DateTime? Ts { get; set; }
    public DateTime? Timestamp { get; set; }

    public DateTime? When => Ts ?? Timestamp;
}

public sealed class EventsPayload
{
    public List<FleetEvent> Events { get; set; } = new();
    public long TotalEvents { get; set; }
}
