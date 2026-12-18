using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LuxMap.Modules.Survey.Review;

/// <summary>
/// An engineer's ON/OFF at a newly located pole, published when a manager verifies the order (drift PG-20). Same rules as a confirmed
/// pole photo whose label the engineer set (PP-9, PP-10, PP-14, PP-15) — without the photo, AI provenance or lux reading.
/// </summary>
public sealed class LampStatePublisher(LuxMapDbContext db, IAuditTrail audit, ICurrentActorAccessor actor,
    IOptions<SurveyReviewOptions> options) : ILampStatePublication
{
    public async Task<IReadOnlyList<LampStateOutcome>> PublishAsync(IReadOnlyCollection<LampStateReport> reports, string workOrderId,
        string reportedBy, DateTime now, CancellationToken ct)
    {
        var outcomes = new List<LampStateOutcome>(reports.Count);
        foreach (var report in reports)
        {
            var pole = await db.Set<Pole>().AsNoTracking().SingleAsync(x => x.PoleId == report.PoleId, ct);
            if (pole.RetiredAt is not null)
            {
                outcomes.Add(new(pole.PoleId, report.State, false, "pole_retired", null, null));
                continue;
            }
            var current = await db.Set<PoleCurrentStatus>().SingleOrDefaultAsync(x => x.PoleId == report.PoleId, ct);
            var off = report.State == ObservedLampState.Off;
            var status = SurveyPublicationRules.PhotoStatus(off ? "off" : "on", current?.FixtureStatus);
            // ON cannot rebut dim. A preserved classification keeps its confidence and source (PP-9).
            var preserve = !off && current?.FixtureStatus == status;
            if (!await PoleStatusPublication.StageAsync(db, pole.PoleId, pole.CommuneId, status,
                null, report.ObservedAt, now, null, null, PoleStatusSourceChannel.FieldReport, ct,
                preserveClassification: preserve))
            {
                outcomes.Add(new(pole.PoleId, report.State, false, "not_newer", null, null));
                continue;
            }
            var faultId = off && !await LampFaults.HasOpenAsync(db, pole.PoleId, FaultType.LampOut, ct)
                ? await RaiseAsync(pole, report, workOrderId, reportedBy, now, ct) : null;
            outcomes.Add(new(pole.PoleId, report.State, true, preserve ? "classification_preserved" : "applied", status, faultId));
        }
        return outcomes;
    }

    private async Task<string> RaiseAsync(Pole pole, LampStateReport report, string workOrderId, string reportedBy, DateTime now,
        CancellationToken ct)
    {
        var fault = new Fault
        {
            FaultId = await LampFaults.NextIdAsync(db, ct), PoleId = pole.PoleId, CommuneId = pole.CommuneId, SegmentId = pole.SegmentId,
            FaultType = FaultType.LampOut, FaultStatus = FaultStatus.Confirmed, SourceChannel = SourceChannel.FieldReport,
            DataSource = pole.DataSource, ReportedBy = reportedBy, ConfirmedBy = actor.UserId, ConfirmedAt = now,
            Severity = SurveyPublicationRules.SeverityFor(FaultType.LampOut, pole.NearSensitivePoi, options.Value),
            DetectedAt = report.ObservedAt, CreatedAt = now, UpdatedAt = now,
        };
        db.Add(fault);
        audit.Record(new(now, AuditActorKind.User, actor.UserId, actor.Role, pole.CommuneId, AuditEntityType.Fault, fault.FaultId,
            AuditAction.Created, null, new { fault.FaultId, fault.PoleId, fault.FaultType, fault.FaultStatus, fault.Severity,
                fault.DataSource, fault.SourceChannel, fault.DetectedAt, fault.ReportedBy, fault.ConfirmedBy,
                observed_lamp_state = report.State, work_order_id = workOrderId }));
        await db.SaveChangesAsync(ct);
        return fault.FaultId;
    }
}
