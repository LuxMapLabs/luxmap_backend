using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.IOT.Configurations;

public sealed class AssetMaintenanceNodeConfiguration : IEntityTypeConfiguration<AssetMaintenance>
{
    public void Configure(EntityTypeBuilder<AssetMaintenance> b)
        => b.HasOne<IotNodeIdentity>().WithMany().HasForeignKey(x => new { x.NodeId, x.CommuneId })
            .HasPrincipalKey(x => new { x.NodeId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
}
