using LuxMap.Modules.Faults.Entities;
using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.WorkOrders.Entities;

public sealed class IotInspectionReport : ICommuneScoped
{
    public Guid ReportId { get; set; }
    public required string CommuneId { get; set; }
    public required string WorkOrderId { get; set; }
    public required string FaultId { get; set; }
    public int Revision { get; set; }
    public required string Diagnosis { get; set; }
    public required string DiagnosisNote { get; set; }
    public required string ReportedBy { get; set; }
    public string? ServerId { get; set; }
    public string? NodeId { get; set; }
    public string? FeederId { get; set; }
    public string? CabinetId { get; set; }
    public required string AnomalyCode { get; set; }
    public DateTime ReportedAt { get; set; }
    public DateTime? SupersededAt { get; set; }
    public DateTime? AdminReportedAt { get; set; }
    public string? AdminReportedBy { get; set; }
    public string? AdminReportNote { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? CompletedBy { get; set; }
    public string? CompletionNote { get; set; }
}

public sealed class IotInspectionMail : ICommuneScoped
{
    public Guid ReportId { get; set; }
    public required string RecipientId { get; set; }
    public required string CommuneId { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
}

public sealed class IotInspectionReportConfiguration : IEntityTypeConfiguration<IotInspectionReport>
{
    public void Configure(EntityTypeBuilder<IotInspectionReport> b)
    {
        b.ToTable("iot_inspection_report", t => {
            t.HasCheckConstraint("ck_iot_inspection_diagnosis", "diagnosis IN ('circuit_fault','iot_measurement_fault')");
            t.HasCheckConstraint("ck_iot_inspection_revision", "revision > 0");
            t.HasCheckConstraint("ck_iot_inspection_note", "char_length(btrim(diagnosis_note)) BETWEEN 1 AND 2000");
        });
        b.HasKey(x => x.ReportId); b.HasCommuneScope(); b.HasCommuneReference(x => x.CommuneId);
        b.HasIndex(x => x.CommuneId);
        b.HasIndex(x => new { x.WorkOrderId, x.FaultId, x.Revision }).IsUnique();
        b.HasOne<WorkOrderFault>().WithMany().HasForeignKey(x => new { x.WorkOrderId, x.FaultId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkOrder>().WithMany().HasForeignKey(x => new { x.WorkOrderId, x.CommuneId })
            .HasPrincipalKey(x => new { x.WorkOrderId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Fault>().WithMany().HasForeignKey(x => new { x.FaultId, x.CommuneId })
            .HasPrincipalKey(x => new { x.FaultId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Diagnosis).HasMaxLength(32); b.Property(x => x.DiagnosisNote).HasMaxLength(2000);
        b.Property(x => x.CompletionNote).HasMaxLength(2000);
        b.Property(x => x.AdminReportNote).HasMaxLength(500);
    }
}
public sealed class IotInspectionMailConfiguration : IEntityTypeConfiguration<IotInspectionMail>
{
    public void Configure(EntityTypeBuilder<IotInspectionMail> b)
    {
        b.ToTable("iot_inspection_mail"); b.HasKey(x => new { x.ReportId, x.RecipientId });
        b.HasCommuneScope(); b.HasCommuneReference(x => x.CommuneId);
        b.HasOne<IotInspectionReport>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.NextAttemptAt).HasFilter("next_attempt_at IS NOT NULL");
    }
}
