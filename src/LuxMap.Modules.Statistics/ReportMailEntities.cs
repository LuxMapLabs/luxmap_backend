using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.Statistics;

public enum ReportDispatchKind { Manual, Weekly, Monthly }

/// <summary>One report mail as written when it was queued; every recipient gets the same content.</summary>
internal sealed class ReportDispatch : ICommuneScoped
{
    public required Guid DispatchId { get; init; }
    public required string CommuneId { get; set; }
    public ReportDispatchKind Kind { get; init; }
    public DateOnly PeriodFrom { get; init; }
    public DateOnly PeriodTo { get; init; }
    public DateTime CreatedAt { get; init; }
    public required string Subject { get; init; }
    public required string BodyText { get; init; }
    public required string BodyHtml { get; init; }
    public string? ReplyToAddress { get; init; }
    public string? FileName { get; init; }

    /// <summary>The attachment, held only until no delivery is waiting for it.</summary>
    public byte[]? Pdf { get; set; }
}

/// <summary>One recipient of a dispatch. Sent when <see cref="SentAt"/> is set, waiting while <see cref="NextAttemptAt"/> is, otherwise failed.</summary>
internal sealed class ReportDelivery : ICommuneScoped
{
    public required Guid DispatchId { get; init; }
    public required string RecipientUserId { get; init; }
    public required string CommuneId { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
}

/// <summary>Which automatic reports a commune sends. A column holds when that one was switched on; null is off.</summary>
internal sealed class ReportSchedule : ICommuneScoped
{
    public required string CommuneId { get; set; }
    public DateTime? WeeklyEnabledAt { get; set; }
    public DateTime? MonthlyEnabledAt { get; set; }
    public required string UpdatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
}

internal sealed class ReportDispatchConfiguration : IEntityTypeConfiguration<ReportDispatch>
{
    public const string ScheduledPeriodIndex = "ux_report_dispatch_scheduled_period";

    public void Configure(EntityTypeBuilder<ReportDispatch> builder)
    {
        builder.ToTable("report_dispatch");
        builder.HasKey(x => x.DispatchId);
        builder.Property(x => x.DispatchId).ValueGeneratedNever();
        builder.HasContractEnum(x => x.Kind);
        builder.HasCommuneReference(x => x.CommuneId);
        builder.HasCommuneScope();
        // One automatic report per commune, frequency and period, whatever runs the job twice.
        builder.HasIndex(x => new { x.CommuneId, x.Kind, x.PeriodFrom }).IsUnique()
            .HasFilter("kind <> 'manual'").HasDatabaseName(ScheduledPeriodIndex);
        builder.HasIndex("CommuneId");
    }
}

internal sealed class ReportDeliveryConfiguration : IEntityTypeConfiguration<ReportDelivery>
{
    public void Configure(EntityTypeBuilder<ReportDelivery> builder)
    {
        builder.ToTable("report_delivery");
        builder.HasKey(x => new { x.DispatchId, x.RecipientUserId });
        builder.HasOne<ReportDispatch>().WithMany().HasForeignKey(x => x.DispatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasCommuneReference(x => x.CommuneId);
        builder.HasCommuneScope();
        builder.HasIndex(x => x.NextAttemptAt).HasFilter("next_attempt_at IS NOT NULL");
    }
}

internal sealed class ReportScheduleConfiguration : IEntityTypeConfiguration<ReportSchedule>
{
    public void Configure(EntityTypeBuilder<ReportSchedule> builder)
    {
        builder.ToTable("report_schedule");
        builder.HasKey(x => x.CommuneId);
        builder.HasCommuneReference(x => x.CommuneId);
        builder.HasCommuneScope();
    }
}
