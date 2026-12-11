using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence.Conventions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.WorkOrders.Configurations;

public sealed class WorkOrderFixtureChangeConfiguration : IEntityTypeConfiguration<WorkOrderFixtureChange>
{
    public void Configure(EntityTypeBuilder<WorkOrderFixtureChange> builder)
    {
        builder.ToTable("work_order_fixture_change", t =>
        {
            t.HasCheckConstraint("ck_wo_fixture_change_details", """
                (action IN ('replaced', 'installed_new') AND replaced_on IS NOT NULL
                    AND lamp_watt IS NOT NULL AND lamp_watt BETWEEN 1 AND 10000
                    AND lamp_count IS NOT NULL AND lamp_count BETWEEN 1 AND 4)
                OR (action IN ('repaired_in_place', 'not_fixed') AND replaced_on IS NULL
                    AND manufacturer IS NULL AND lamp_model IS NULL AND lamp_code IS NULL
                    AND lamp_watt IS NULL AND lamp_count IS NULL AND warranty_expiry IS NULL
                    AND label_photo_missing_reason IS NULL AND new_fixture_id IS NULL)
                """);
            t.HasCheckConstraint("ck_wo_fixture_change_not_fixed_note", "action <> 'not_fixed' OR (note IS NOT NULL AND btrim(note) <> '')");
            t.HasCheckConstraint("ck_wo_fixture_change_warranty", "warranty_expiry IS NULL OR warranty_expiry >= replaced_on");
            t.HasCheckConstraint("ck_wo_fixture_change_text", """
                char_length(manufacturer) <= 128 AND char_length(lamp_model) <= 128 AND char_length(lamp_code) <= 64
                AND char_length(note) <= 2000 AND (label_photo_missing_reason IS NULL
                    OR char_length(btrim(label_photo_missing_reason)) BETWEEN 1 AND 500)
                """);
        });
        builder.HasKey(x => new { x.WorkOrderId, x.PoleId });
        builder.HasContractEnum(x => x.Action);
        builder.HasCommuneScope();
        builder.HasCommuneReference(x => x.CommuneId);
        builder.HasIndex(x => x.CommuneId);
        builder.HasOne<WorkOrder>().WithMany().HasForeignKey(x => new { x.WorkOrderId, x.CommuneId })
            .HasPrincipalKey(x => new { x.WorkOrderId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        // Composite same-commune FKs are DB-only, preserving the assets' mutable commune mapping.
        builder.HasOne<Pole>().WithMany().HasForeignKey(x => x.PoleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fixture>().WithMany().HasForeignKey(x => new { x.OldFixtureId, x.CommuneId })
            .HasPrincipalKey(x => new { x.FixtureId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fixture>().WithMany().HasForeignKey(x => new { x.NewFixtureId, x.CommuneId })
            .HasPrincipalKey(x => new { x.FixtureId, x.CommuneId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.PoleId, x.CommuneId });
    }
}
