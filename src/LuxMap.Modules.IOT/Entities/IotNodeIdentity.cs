using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.IOT.Entities;

/// <summary>Historical identity, without credentials or active bindings. Survives physical deletion of a device.</summary>
public sealed class IotNodeIdentity : ICommuneScoped
{
    public string NodeId { get; set; } = null!;
    public required string CommuneId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}

public sealed class IotNodeIdentityConfiguration : IEntityTypeConfiguration<IotNodeIdentity>
{
    public void Configure(EntityTypeBuilder<IotNodeIdentity> b)
    {
        b.ToTable("iot_node_identity");
        b.HasKey(x => x.NodeId);
        b.HasAlternateKey(x => new { x.NodeId, x.CommuneId });
        b.HasCommuneScope();
        b.HasCommuneReference(x => x.CommuneId);
        // Only an empty commune can be removed: historical faults/commands have their own RESTRICT commune FK.
        // Cascading the identity cannot delete histories; all identity -> history relationships are RESTRICT.
        b.HasOne<LuxMap.Persistence.AdministrativeUnit>().WithMany().HasForeignKey(x => x.CommuneId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
