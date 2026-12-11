using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;

namespace LuxMap.Modules.WorkOrders.Entities;

public enum FixtureChangeAction { RepairedInPlace, Replaced, InstalledNew, NotFixed }

/// <summary>The last completion report; assets change only when the manager verifies it (RFC-1..9).</summary>
public class WorkOrderFixtureChange : ICommuneScoped, IAudited
{
    public required string WorkOrderId { get; set; }
    public required string PoleId { get; set; }
    public required string CommuneId { get; set; }
    public FixtureChangeAction Action { get; set; }
    public DateOnly? ReplacedOn { get; set; }
    public string? Manufacturer { get; set; }
    public string? LampModel { get; set; }
    public string? LampCode { get; set; }
    public int? LampWatt { get; set; }
    public int? LampCount { get; set; }
    // Persist the calculated date, never a second warranty-months definition on fixture.
    public DateOnly? WarrantyExpiry { get; set; }
    public string? LabelPhotoMissingReason { get; set; }
    public string? Note { get; set; }
    public string? OldFixtureId { get; set; }
    public string? NewFixtureId { get; set; }
}
