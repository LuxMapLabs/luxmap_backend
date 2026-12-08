using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.IOT.Entities;

// Historical ownership: no FK to live nodes or servers, so deletion cannot erase runtime evidence.
public sealed class FixtureRuntimeBinding : ICommuneScoped
{
    public long Id { get; set; }
    public required string CommuneId { get; set; }
    public required string FixtureId { get; set; }
    public required string FeederId { get; set; }
    public DateTime From { get; set; }
    public DateTime? Until { get; set; }
    public DateTime LastObservedAt { get; set; }
}

public sealed class FixtureRuntimeSample : ICommuneScoped
{
    public required string CommuneId { get; set; }
    public required string FeederId { get; set; }
    public required string SampleKey { get; set; }
    public required string NodeId { get; set; }
    public required string ServerId { get; set; }
    public required string DeviceId { get; set; }
    public required string SessionId { get; set; }
    public long Sequence { get; set; }
    public DateTime WindowFrom { get; set; }
    public DateTime MeasuredAt { get; set; }
    public bool IsOn { get; set; }
}

public sealed class FixtureRuntimeCursor : ICommuneScoped
{
    public required string CommuneId { get; set; }
    public required string FeederId { get; set; }
    public DateTime? ReceivedThrough { get; set; }
}

public sealed class FixtureRuntimeBindingConfiguration : IEntityTypeConfiguration<FixtureRuntimeBinding>
{
    public void Configure(EntityTypeBuilder<FixtureRuntimeBinding> b)
    {
        b.ToTable("fixture_runtime_binding", t => t.HasCheckConstraint("ck_fixture_runtime_binding_time",
            "last_observed_at >= \"from\" AND (until IS NULL OR until >= \"from\")"));
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.FixtureId).IsUnique().HasFilter("until IS NULL");
        b.HasIndex(x => x.FeederId);
        b.HasIndex(x => x.CommuneId);
        b.HasCommuneScope(); b.HasCommuneReference(x => x.CommuneId);
        b.HasOne<Fixture>().WithMany().HasForeignKey(x => new { x.FixtureId, x.CommuneId })
            .HasPrincipalKey(x => new { x.FixtureId, x.CommuneId }).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Feeder>().WithMany().HasForeignKey(x => new { x.FeederId, x.CommuneId })
            .HasPrincipalKey(x => new { x.FeederId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixtureRuntimeSampleConfiguration : IEntityTypeConfiguration<FixtureRuntimeSample>
{
    public void Configure(EntityTypeBuilder<FixtureRuntimeSample> b)
    {
        b.ToTable("fixture_runtime_sample", t => t.HasCheckConstraint("ck_fixture_runtime_sample_sequence", "sequence >= 0"));
        b.HasKey(x => new { x.FeederId, x.SampleKey });
        b.HasIndex(x => new { x.FeederId, x.MeasuredAt }); b.HasIndex(x => x.CommuneId);
        b.HasCommuneScope(); b.HasCommuneReference(x => x.CommuneId);
        b.HasOne<Feeder>().WithMany().HasForeignKey(x => new { x.FeederId, x.CommuneId })
            .HasPrincipalKey(x => new { x.FeederId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixtureRuntimeCursorConfiguration : IEntityTypeConfiguration<FixtureRuntimeCursor>
{
    public void Configure(EntityTypeBuilder<FixtureRuntimeCursor> b)
    {
        b.ToTable("fixture_runtime_cursor"); b.HasKey(x => x.FeederId);
        b.HasCommuneScope(); b.HasCommuneReference(x => x.CommuneId);
        b.HasOne<Feeder>().WithMany().HasForeignKey(x => new { x.FeederId, x.CommuneId })
            .HasPrincipalKey(x => new { x.FeederId, x.CommuneId }).OnDelete(DeleteBehavior.Cascade);
    }
}
