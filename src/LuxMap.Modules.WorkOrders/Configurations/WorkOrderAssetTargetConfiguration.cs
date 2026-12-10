using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence.Conventions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.WorkOrders.Configurations;

public sealed class WorkOrderAssetTargetConfiguration : IEntityTypeConfiguration<WorkOrderAssetTarget>
{
    public const string ActiveCabinetIndex = "ux_wo_asset_target_cabinet_active";
    public const string ActiveNodeIndex = "ux_wo_asset_target_node_active";

    public void Configure(EntityTypeBuilder<WorkOrderAssetTarget> b)
    {
        b.ToTable("work_order_asset_target", t =>
        {
            t.HasCheckConstraint("ck_wo_asset_target_position", "position >= 0");
            t.HasCheckConstraint("ck_wo_asset_target_kind", "asset_kind IN ('cabinet','iot_node')");
            t.HasCheckConstraint("ck_wo_asset_target_reference",
                "(asset_kind = 'cabinet' AND cabinet_id IS NOT NULL AND node_id IS NULL) OR " +
                "(asset_kind = 'iot_node' AND node_id IS NOT NULL AND cabinet_id IS NULL)");
        });
        b.HasKey(x => new { x.WorkOrderId, x.Position });
        // Use the shared wire enum but the narrower explicit CHECK above: poles belong only to manual history.
        b.Property(x => x.AssetKind).HasColumnType("text")
            .HasConversion(ContractEnum.Converter<MaintenanceAssetKind>(), ContractEnum.Comparer<MaintenanceAssetKind>());
        b.HasCommuneScope();
        b.HasCommuneReference(x => x.CommuneId);
        b.HasIndex(x => x.CommuneId).HasDatabaseName("ix_wo_asset_target_commune_id");
        b.HasOne<WorkOrder>().WithMany().HasForeignKey(x => new { x.WorkOrderId, x.CommuneId })
            .HasPrincipalKey(x => new { x.WorkOrderId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ElectricalCabinet>().WithMany().HasForeignKey(x => new { x.CabinetId, x.CommuneId })
            .HasPrincipalKey(x => new { x.CabinetId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        // Node/commune -> retained identity is DB-only: WorkOrders must not reference IOT.
        b.HasIndex(x => new { x.WorkOrderId, x.CommuneId }).HasDatabaseName("ix_wo_asset_target_work_order_commune");
        b.HasIndex(x => new { x.CabinetId, x.CommuneId }).HasDatabaseName("ix_wo_asset_target_cabinet_commune");
        b.HasIndex(x => new { x.NodeId, x.CommuneId }).HasDatabaseName("ix_wo_asset_target_node_commune");
        b.HasIndex(x => new { x.WorkOrderId, x.CabinetId }).IsUnique().HasFilter("cabinet_id IS NOT NULL")
            .HasDatabaseName("ux_wo_asset_target_order_cabinet");
        b.HasIndex(x => new { x.WorkOrderId, x.NodeId }).IsUnique().HasFilter("node_id IS NOT NULL")
            .HasDatabaseName("ux_wo_asset_target_order_node");
        b.HasIndex(x => x.CabinetId, ActiveCabinetIndex).HasDatabaseName(ActiveCabinetIndex).IsUnique()
            .HasFilter("cabinet_id IS NOT NULL AND released_at IS NULL");
        b.HasIndex(x => x.NodeId, ActiveNodeIndex).HasDatabaseName(ActiveNodeIndex).IsUnique()
            .HasFilter("node_id IS NOT NULL AND released_at IS NULL");
    }
}
