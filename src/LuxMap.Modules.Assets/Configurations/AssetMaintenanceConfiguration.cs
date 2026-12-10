using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.Assets.Configurations;

public sealed class AssetMaintenanceConfiguration : IEntityTypeConfiguration<AssetMaintenance>
{
    public const string ClientOperationIndex = "ux_asset_maintenance_client_op";

    public void Configure(EntityTypeBuilder<AssetMaintenance> b)
    {
        b.ToTable("asset_maintenance", t =>
        {
            t.HasCheckConstraint("ck_asset_maintenance_target",
                "(asset_kind = 'cabinet' AND cabinet_id IS NOT NULL AND node_id IS NULL AND pole_id IS NULL) OR " +
                "(asset_kind = 'iot_node' AND node_id IS NOT NULL AND cabinet_id IS NULL AND pole_id IS NULL) OR " +
                "(asset_kind = 'pole' AND pole_id IS NOT NULL AND cabinet_id IS NULL AND node_id IS NULL)");
            t.HasCheckConstraint("ck_asset_maintenance_note", "char_length(btrim(note)) BETWEEN 1 AND 2000");
            t.HasCheckConstraint("ck_asset_maintenance_node_source", "asset_kind <> 'iot_node' OR data_source IN ('calibration_rig','simulated')");
            t.HasCheckConstraint("ck_asset_maintenance_time",
                "isfinite(performed_at) AND isfinite(created_at) AND performed_at <= created_at + interval '5 minutes'");
        });
        b.HasIndex(x => new { x.WorkOrderId, x.CabinetId }).IsUnique()
            .HasFilter("work_order_id IS NOT NULL AND cabinet_id IS NOT NULL").HasDatabaseName("ux_asset_maintenance_wo_cabinet");
        b.HasIndex(x => new { x.WorkOrderId, x.NodeId }).IsUnique()
            .HasFilter("work_order_id IS NOT NULL AND node_id IS NOT NULL").HasDatabaseName("ux_asset_maintenance_wo_node");
        b.HasKey(x => x.MaintenanceId);
        b.Property(x => x.MaintenanceId).HasPrefixedId(PrefixedIds.AssetMaintenance);
        b.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        b.HasContractEnum(x => x.AssetKind);
        b.HasContractEnum(x => x.DataSource);
        b.HasCommuneScope();
        b.HasCommuneReference(x => x.CommuneId);
        b.HasOne<ElectricalCabinet>().WithMany().HasForeignKey(x => new { x.CabinetId, x.CommuneId })
            .HasPrincipalKey(x => new { x.CabinetId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.PerformedBy).OnDelete(DeleteBehavior.Restrict);
        // Composite pole FK is DB-only, reusing ak_pole_photo_target (like pole_asset_photo).
        // An EF principal key would make Pole.CommuneId immutable before CommuneWriteGuard runs.
        b.HasIndex(x => new { x.PoleId, x.CommuneId }).HasDatabaseName("ix_asset_maintenance_pole_id_commune_id");
        b.HasIndex(x => x.CommuneId).HasDatabaseName("ix_asset_maintenance_commune_id");
        b.HasIndex(x => new { x.CommuneId, x.PoleId, x.PerformedAt, x.MaintenanceId })
            .IsDescending(false, false, true, false).HasDatabaseName("ix_asset_maintenance_pole_time");
        b.HasIndex(x => new { x.CabinetId, x.CommuneId, x.PerformedAt, x.MaintenanceId })
            .IsDescending(false, false, true, false).HasDatabaseName("ix_asset_maintenance_cabinet_time");
        b.HasIndex(x => new { x.NodeId, x.CommuneId, x.PerformedAt, x.MaintenanceId })
            .IsDescending(false, false, true, false).HasDatabaseName("ix_asset_maintenance_node_time");
        b.HasIndex(x => new { x.CommuneId, x.PerformedAt, x.MaintenanceId })
            .IsDescending(false, true, false).HasDatabaseName("ix_asset_maintenance_commune_time");
        b.HasIndex(x => x.PerformedBy).HasDatabaseName("ix_asset_maintenance_performed_by");
        b.HasIndex(x => new { x.WorkOrderId, x.CommuneId }).HasDatabaseName("ix_asset_maintenance_work_order");
        // Optional WO composite FK is database-only in AddAssetRegisterAndMaintenanceHistory:
        // Run C must not modify WorkOrders. Guard its continued presence with the migration catalog test.
        b.HasIndex(x => x.ClientOpId).IsUnique().HasFilter("client_op_id IS NOT NULL").HasDatabaseName(ClientOperationIndex);
    }
}
