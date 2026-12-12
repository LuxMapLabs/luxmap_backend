using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.Faults.Entities;

/// <summary>One durable email delivery per hardware fault and administrator.</summary>
internal sealed class FaultAdminDelivery : ICommuneScoped
{
    public required string FaultId { get; init; }
    public required string RecipientUserId { get; init; }
    public required string CommuneId { get; set; }
    public required string Body { get; init; }
    public DateTime ReportedAt { get; init; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
}

internal sealed class FaultAdminDeliveryConfiguration : IEntityTypeConfiguration<FaultAdminDelivery>
{
    public void Configure(EntityTypeBuilder<FaultAdminDelivery> builder)
    {
        builder.ToTable("fault_admin_delivery");
        builder.HasKey(x => new { x.FaultId, x.RecipientUserId });
        builder.HasOne<Fault>().WithMany().HasForeignKey(x => x.FaultId).OnDelete(DeleteBehavior.Restrict);
        builder.HasCommuneReference(x => x.CommuneId);
        builder.HasCommuneScope();
        builder.HasIndex(x => x.NextAttemptAt).HasFilter("next_attempt_at IS NOT NULL");
    }
}
