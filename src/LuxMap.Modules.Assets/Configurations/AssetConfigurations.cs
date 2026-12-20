using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.Assets.Configurations;

/// <summary>
/// The geometry column types of Contract section 5.3. Written once here so no migration ever carries
/// a hand-typed SRID.
/// </summary>
internal static class GeometryColumns
{
    public const string GistMethod = "gist";

    public static readonly string Point = $"geometry(Point,{SpatialConstants.Srid})";

    public static readonly string LineString = $"geometry(LineString,{SpatialConstants.Srid})";
}

/// <summary>
/// <c>external_ref</c> — the owning authority's inventory code, and the schema's only natural key.
/// </summary>
/// <remarks>
/// One place rather than three copies, because the three declarations must not drift: the import
/// upsert keys on exactly this index, so a differing filter or column order on one table would make
/// that table silently non-idempotent while the other two stayed correct.
/// <para>
/// The index is PARTIAL (<c>WHERE external_ref IS NOT NULL</c>) and that is load-bearing, not a
/// refinement: in PostgreSQL a plain unique index treats NULLs as distinct, so it would technically
/// work — but the partial form states the intent, keeps the index off every code-less row traced
/// from public imagery, and is what BE-12a's upsert lookup rides.
/// </para>
/// </remarks>
internal static class ExternalRefColumn
{
    public const string NotNullFilter = "external_ref IS NOT NULL";

    public static void HasExternalRef<TEntity>(this EntityTypeBuilder<TEntity> builder, string table, string filter = NotNullFilter)
        where TEntity : class, IExternallyReferenced
    {
        builder.Property(entity => entity.ExternalRef).HasColumnType("text");

        builder.HasIndex("CommuneId", nameof(IExternallyReferenced.ExternalRef))
            .HasDatabaseName($"ux_{table}_commune_external_ref")
            .HasFilter(filter)
            .IsUnique();

        // ⚠️ Re-declares ix_<table>_commune_id, which EF Core creates by CONVENTION for the
        // administrative_unit foreign key. Convention SKIPS that index once another one leads with
        // the same column — and the index above does. Without this line the migration DROPS
        // ix_pole_commune_id, ix_road_segment_commune_id and ix_feeder_commune_id, which would be a
        // silent regression on every single query in the system: the index left standing is PARTIAL,
        // so it does not cover the rows where external_ref IS NULL, and those are the majority
        // (everything traced from public imagery). Meanwhile the BE-08 query filter puts commune_id
        // into the WHERE clause of every read. Verified by generating the migration without it.
        builder.HasIndex("CommuneId");
    }
}

/// <summary>
/// <c>updated_by</c> — who last changed an asset row (drift POLE-NOTE N-4). Declared once for the four tables.
/// </summary>
internal static class UpdatedByColumn
{
    public static void HasUpdatedBy<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : class, IUpdateStamped
    {
        builder.Property(entity => entity.UpdatedBy).HasColumnType("text");

        // Restrict, like every other "who did it" column: deleting the account must not erase who changed it.
        builder.HasOne<AppUser>().WithMany()
            .HasForeignKey(entity => entity.UpdatedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RoadSegmentConfiguration : IEntityTypeConfiguration<RoadSegment>
{
    public void Configure(EntityTypeBuilder<RoadSegment> builder)
    {
        builder.ToTable("road_segment");
        builder.HasKey(segment => segment.SegmentId);

        builder.Property(segment => segment.SegmentId).HasPrefixedId(PrefixedIds.RoadSegment);
        builder.Property(segment => segment.SegmentName).HasColumnType("text").IsRequired();
        builder.HasExternalRef("road_segment");
        builder.Property(segment => segment.Geom).HasColumnType(GeometryColumns.LineString);
        builder.Property(segment => segment.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(segment => segment.UpdatedAt).HasDefaultValueSql("now()");
        builder.HasUpdatedBy();

        builder.HasContractEnum(segment => segment.RoadClass);
        builder.HasContractEnum(segment => segment.DataSource);

        builder.HasCommuneScope();

        // Contract section 5.3: every geometry column carries a GIST index, and the bbox queries must
        // ride it rather than scanning.
        builder.HasIndex(segment => segment.Geom).HasMethod(GeometryColumns.GistMethod);

        builder.HasCommuneReference(segment => segment.CommuneId);
    }
}

public sealed class FeederConfiguration : IEntityTypeConfiguration<Feeder>
{
    public void Configure(EntityTypeBuilder<Feeder> builder)
    {
        builder.ToTable("feeder");
        builder.HasKey(feeder => feeder.FeederId);

        builder.Property(feeder => feeder.FeederId).HasPrefixedId(PrefixedIds.Feeder);
        builder.Property(feeder => feeder.FeederName).HasColumnType("text").IsRequired();
        builder.HasExternalRef("feeder");
        // The only nullable geometry in the module — Branch C never surveyed the cable routes.
        builder.Property(feeder => feeder.Geom).HasColumnType(GeometryColumns.LineString);
        builder.Property(feeder => feeder.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(feeder => feeder.UpdatedAt).HasDefaultValueSql("now()");
        builder.HasUpdatedBy();

        builder.HasCommuneScope();

        // Still indexed although the column is nullable: PostgreSQL simply leaves NULL rows out.
        builder.HasIndex(feeder => feeder.Geom).HasMethod(GeometryColumns.GistMethod);

        // 🔴 REDUNDANT-LOOKING AND LOAD-BEARING. feeder_id is already the primary key, so uniqueness
        // over (feeder_id, commune_id) adds nothing on its own — and that is exactly why someone will
        // eventually delete it as dead weight. It is the TARGET of pole's composite foreign key
        // (O-7): PostgreSQL will only point a foreign key at columns carrying a unique constraint.
        // Dropping this drops the only thing making "a pole's circuit lives in the pole's commune" a
        // database rule instead of a habit. See PoleConfiguration.
        builder.HasAlternateKey(feeder => new { feeder.FeederId, feeder.CommuneId });

        builder.HasCommuneReference(feeder => feeder.CommuneId);

        // CAB-2 — the cabinet a circuit leaves from, in the feeder's own commune (the O-7 shape). Nullable,
        // and MATCH SIMPLE skips the check while it is null: an unrecorded cabinet is the normal case.
        builder.Property(feeder => feeder.CabinetId).HasColumnType("text");
        // D-10: where that relation came from — null exactly when there is no cabinet.
        builder.HasContractEnum(feeder => feeder.CabinetSource);
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_feeder_cabinet_source_matches_cabinet", "(cabinet_id IS NULL) = (cabinet_source IS NULL)"));
        builder.HasOne<ElectricalCabinet>().WithMany()
            .HasForeignKey(feeder => new { feeder.CabinetId, feeder.CommuneId })
            .HasPrincipalKey(cabinet => new { cabinet.CabinetId, cabinet.CommuneId })
            .OnDelete(DeleteBehavior.Restrict);

        // ⚠️ ux_feeder_feeder_id_cabinet_id — the target of feeder_control's (feeder_id, cabinet_id) key
        // (CAB-4) — exists in the DATABASE ONLY, created by raw SQL in migration AddElectricalCabinet. An EF
        // alternate key would make CabinetId a key property, which EF refuses to change on a tracked entity,
        // and EF allows no alternate key over a nullable column. See CabinetConstraints.
    }
}

public sealed class ElectricalCabinetConfiguration : IEntityTypeConfiguration<ElectricalCabinet>
{
    public void Configure(EntityTypeBuilder<ElectricalCabinet> builder)
    {
        builder.ToTable("electrical_cabinet");
        builder.HasKey(cabinet => cabinet.CabinetId);
        builder.Property(cabinet => cabinet.WarrantyExpiry).HasColumnType("date");

        builder.Property(cabinet => cabinet.CabinetId).HasPrefixedId(PrefixedIds.ElectricalCabinet);
        builder.Property(cabinet => cabinet.CabinetName).HasColumnType("text").IsRequired();
        builder.Property(cabinet => cabinet.SegmentId).HasColumnType("text");
        // No same-commune key, like pole.segment_id: an inter-commune road is owned by one commune and serves others.
        builder.HasOne<RoadSegment>().WithMany()
            .HasForeignKey(cabinet => cabinet.SegmentId)
            .OnDelete(DeleteBehavior.Restrict);
        // A retired cabinet gives its code back (CABINET-RETIRE CR-6): only cabinets in service compete for it.
        builder.HasExternalRef("electrical_cabinet", $"{ExternalRefColumn.NotNullFilter} AND retired_at IS NULL");
        builder.Property(cabinet => cabinet.Geom).HasColumnType(GeometryColumns.Point).IsRequired();
        builder.Property(cabinet => cabinet.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(cabinet => cabinet.UpdatedAt).HasDefaultValueSql("now()");
        builder.HasUpdatedBy();

        builder.HasContractEnum(cabinet => cabinet.DataSource);

        builder.Property(x => x.InstallDate).HasColumnType("date");
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("ck_cabinet_managing_unit", "managing_unit IS NULL OR char_length(btrim(managing_unit)) BETWEEN 1 AND 256");
            t.HasCheckConstraint("ck_cabinet_rated_capacity", "rated_capacity_kva IS NULL OR (rated_capacity_kva > 0 AND rated_capacity_kva <> 'NaN'::float8 AND rated_capacity_kva <> 'Infinity'::float8 AND rated_capacity_kva <> '-Infinity'::float8)");
            t.HasCheckConstraint("ck_cabinet_maintenance_interval", "maintenance_interval_months IS NULL OR maintenance_interval_months BETWEEN 1 AND 120");
        });

        builder.HasCommuneScope();

        // GET /map/cabinets and GET /map/iot-nodes both answer a bbox from this column (CAB-3).
        builder.HasIndex(cabinet => cabinet.Geom).HasMethod(GeometryColumns.GistMethod);

        // 🔴 REDUNDANT-LOOKING AND LOAD-BEARING, like ak_feeder_feeder_id_commune_id (O-7 trap 2): the
        // target of the composite keys from feeder and iot_node that keep both in the cabinet's commune.
        builder.HasAlternateKey(cabinet => new { cabinet.CabinetId, cabinet.CommuneId });

        builder.HasCommuneReference(cabinet => cabinet.CommuneId);
    }
}

public sealed class PoleConfiguration : IEntityTypeConfiguration<Pole>
{
    public void Configure(EntityTypeBuilder<Pole> builder)
    {
        builder.ToTable("pole");
        builder.HasKey(pole => pole.PoleId);

        builder.Property(pole => pole.PoleId).HasPrefixedId(PrefixedIds.Pole);
        builder.Property(pole => pole.SegmentId).HasColumnType("text");
        builder.HasExternalRef("pole", $"{ExternalRefColumn.NotNullFilter} AND retired_at IS NULL");
        builder.Property(pole => pole.FeederId).HasColumnType("text");
        // NULL = a pole known from the commune's books that nobody has stood next to yet (POLE-GEOM-NULL G-1).
        builder.Property(pole => pole.Geom).HasColumnType(GeometryColumns.Point);
        builder.Property(pole => pole.NearSensitivePoi).HasDefaultValue(false);
        builder.Property(pole => pole.IsOwned).HasDefaultValue(false);
        builder.Property(pole => pole.Material).HasMaxLength(128);
        builder.Property(pole => pole.CrossSectionShape).HasMaxLength(128);
        builder.ToTable(t => {
            t.HasCheckConstraint("ck_pole_material", "material IS NULL OR char_length(btrim(material)) BETWEEN 1 AND 128");
            t.HasCheckConstraint("ck_pole_cross_section_shape", "cross_section_shape IS NULL OR char_length(btrim(cross_section_shape)) BETWEEN 1 AND 128");
            t.HasCheckConstraint("ck_pole_height_m", "height_m IS NULL OR (height_m > 0 AND height_m < 'Infinity'::double precision)");
            t.HasCheckConstraint("ck_pole_cross_section_size_mm", "cross_section_size_mm IS NULL OR (cross_section_size_mm > 0 AND cross_section_size_mm < 'Infinity'::double precision)");
        });
        builder.Property(pole => pole.Note).HasColumnType("text");
        builder.Property(x => x.InstallDate).HasColumnType("date");
        builder.ToTable(t => t.HasCheckConstraint("ck_pole_managing_unit",
            "managing_unit IS NULL OR char_length(btrim(managing_unit)) BETWEEN 1 AND 256"));
        builder.Property(pole => pole.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(pole => pole.UpdatedAt).HasDefaultValueSql("now()");
        builder.HasUpdatedBy();

        builder.HasContractEnum(pole => pole.DataSource);

        // TOPO-INFER TI-1: where the pole → feeder relation came from — null exactly when there is no feeder.
        builder.HasContractEnum(pole => pole.FeederSource);
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_pole_feeder_source_matches_feeder", "(feeder_id IS NULL) = (feeder_source IS NULL)"));

        // The API trims and checks the same limit and answers 400; this stops every other writer.
        builder.ToTable(table => table.HasCheckConstraint("ck_pole_note_length", "char_length(note) <= 1000"));

        builder.HasCommuneScope();

        // The index the whole task turns on: GET /poles must answer a bbox in under 500 ms at 2000
        // poles, and that only happens through ST_Intersects on this index.
        builder.HasIndex(pole => pole.Geom).HasMethod(GeometryColumns.GistMethod);

        builder.HasOne(pole => pole.Segment)
            .WithMany(segment => segment.Poles)
            .HasForeignKey(pole => pole.SegmentId)
            // Deleting a segment that still carries poles would orphan the assets.
            .OnDelete(DeleteBehavior.Restrict);

        // O-7 — the same-commune rule, as a CONSTRAINT rather than a call someone has to remember.
        //
        // The foreign key carries commune_id as well as feeder_id, so a pole can only hang off a
        // feeder whose commune matches its own. RequireFeederInCommuneAsync still runs first and
        // still owns the friendly 409 CROSS_COMMUNE_REFERENCE naming both communes; this is the
        // backstop underneath it, the same two-layer shape as CommuneFilter.Narrow over
        // CommuneWriteGuard. It covers the write paths that do not exist yet — BE-39's seeder,
        // BE-43's sync — and psql by hand, none of which will call the service method.
        //
        // ⚠️ MATCH SIMPLE is what makes a pole with no circuit legal, and it is the DEFAULT — do not
        // "tighten" it to MATCH FULL. Under MATCH SIMPLE a row with feeder_id NULL skips the check
        // entirely even though commune_id is non-null, which is the behaviour a solar_all_in_one pole
        // depends on. MATCH FULL would demand both columns be null together and reject every
        // feeder-less pole in the table. Pinned by
        // A_pole_with_no_feeder_is_still_legal_even_though_its_commune_is_not_null.
        //
        // Note segment_id deliberately gets NO such key: road_class = inter_commune means the road
        // runs BETWEEN communes, so a pole in a different commune from its segment's owner is
        // correct data, not a leak (BE-REVIEW-02, constraint 1).
        builder.HasOne(pole => pole.Feeder)
            .WithMany(feeder => feeder.Poles)
            .HasForeignKey(pole => new { pole.FeederId, pole.CommuneId })
            .HasPrincipalKey(feeder => new { feeder.FeederId, feeder.CommuneId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasCommuneReference(pole => pole.CommuneId);
    }
}

public sealed class FixtureConfiguration : IEntityTypeConfiguration<Fixture>
{
    public void Configure(EntityTypeBuilder<Fixture> builder)
    {
        builder.ToTable("fixture");
        builder.HasKey(fixture => fixture.FixtureId);

        builder.Property(fixture => fixture.FixtureId).HasPrefixedId(PrefixedIds.Fixture);
        builder.Property(fixture => fixture.PoleId).HasColumnType("text").IsRequired();
        builder.Property(fixture => fixture.LampWatt).IsRequired();
        builder.Property(fixture => fixture.LampCode).HasMaxLength(64);
        builder.Property(fixture => fixture.LampModel).HasMaxLength(128);
        builder.Property(fixture => fixture.Manufacturer).HasColumnType("text");
        builder.ToTable(t => t.HasCheckConstraint("ck_fixture_manufacturer_length", "char_length(manufacturer) <= 128"));
        builder.HasIndex(fixture => fixture.CommuneId);
        builder.HasIndex(fixture => new { fixture.CommuneId, fixture.LampCode })
            .IsUnique().HasFilter("lamp_code IS NOT NULL AND NOT code_released");
        // No database default: EF would omit a 0 and let the default turn it into 1 instead of the CHECK refusing it
        // (ModelDefaultValueTests). The migration backfills 1, then drops the default. The CHECK's upper bound catches a
        // wattage typed into the count (LAMP-COUNT).
        builder.Property(fixture => fixture.LampCount).IsRequired();
        builder.ToTable(table => table.HasCheckConstraint("ck_fixture_lamp_count", "lamp_count BETWEEN 1 AND 4"));

        // Contract section 0 separates dates from timestamps: these three are DATE, never TIMESTAMPTZ.
        builder.Property(fixture => fixture.InstallDate).HasColumnType("date").IsRequired();
        builder.Property(fixture => fixture.RemovedDate).HasColumnType("date");
        builder.Property(fixture => fixture.WarrantyExpiry).HasColumnType("date");
        builder.ToTable(table => {
            table.HasCheckConstraint("ck_fixture_rated_lifetime_hours", "rated_lifetime_hours IS NULL OR (rated_lifetime_hours > 0 AND rated_lifetime_hours <= 10000000)");
            table.HasCheckConstraint("ck_fixture_total_on_seconds", "total_on_seconds IS NULL OR (total_on_seconds >= 0 AND total_on_seconds < 'Infinity'::float8)");
        });

        builder.Property(fixture => fixture.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(fixture => fixture.UpdatedAt).HasDefaultValueSql("now()");
        builder.HasUpdatedBy();

        builder.HasContractEnum(fixture => fixture.FixtureType);
        builder.HasContractEnum(fixture => fixture.PowerSource);
        builder.HasContractEnum(fixture => fixture.DataSource);

        builder.HasCommuneScope();

        builder.HasOne(fixture => fixture.Pole)
            .WithMany(pole => pole.Fixtures)
            .HasForeignKey(fixture => fixture.PoleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasCommuneReference(fixture => fixture.CommuneId);

        // "The lamps currently in service on this pole" is the lookup BE-14 makes for every pole in a
        // bbox, so it gets its own partial index rather than filtering the full history each time.
        //
        // UNIQUE on (pole_id, slot) since MULTI-FIXTURE (drift MF-1, 11/11/2026), which allowed two lamps in
        // service per pole. ONE-FIXTURE (drift OF-1, 15/11/2026, Mỹ) restored BE-REVIEW-02's D-11: a pole carries
        // ONE fitting in service, its lamps identical (lamp_count), replaced as a whole. ck_fixture_active_slot pins
        // a fitting in service to slot 1, so together with the unique index the database refuses a second one even
        // when two requests race past the service's own check. ck_fixture_slot still admits slot 2 for RETIRED rows
        // only — history from the MULTI-FIXTURE window. Status, baseline and fixture_status stay per POLE.
        builder.Property(fixture => fixture.Slot).HasColumnType("smallint").IsRequired();
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_fixture_slot", $"slot BETWEEN {FixtureSlots.First} AND {FixtureSlots.MaxRecorded}"));
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_fixture_active_slot",
            $"removed_date IS NOT NULL OR slot BETWEEN {FixtureSlots.First} AND {FixtureSlots.MaxInService}"));

        builder.HasIndex(fixture => new { fixture.PoleId, fixture.Slot })
            .IsUnique()
            .HasDatabaseName("ux_fixture_pole_slot_active")
            .HasFilter("removed_date IS NULL");

        // The API trims and checks the same limit and answers 400; this stops every other writer (FIXTURE-NOTE).
        builder.ToTable(table => table.HasCheckConstraint("ck_fixture_note_length", "char_length(note) <= 1000"));

        // A lamp cannot be taken down before it was put up (BE-REVIEW-02, Q-4). The API checks it
        // first to answer 400 with the field named; this is the backstop for every other write path.
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_fixture_removed_after_install",
            "removed_date IS NULL OR removed_date >= install_date"));
    }
}

public sealed class PoleCurrentStatusConfiguration : IEntityTypeConfiguration<PoleCurrentStatus>
{
    public void Configure(EntityTypeBuilder<PoleCurrentStatus> builder)
    {
        builder.ToTable("pole_current_status");
        builder.HasKey(status => status.PoleId);

        // No HasPrefixedId: this table has no display ID of its own, it is keyed by the pole.
        builder.Property(status => status.PoleId).HasColumnType("text");
        builder.Property(status => status.StatusConfidence).HasColumnType("double precision");
        builder.Property(status => status.LastSeenAt);

        // Deliberately plain text and no foreign key — survey_sweep arrives with BE-15, which adds the
        // constraint in its own migration. The one deferred FK in BE-09.
        builder.Property(status => status.LastSweepId).HasColumnType("text");

        builder.Property(status => status.UpdatedAt).HasDefaultValueSql("now()");

        builder.HasContractEnum(status => status.FixtureStatus);
        builder.HasContractEnum(status => status.StatusSourceChannel);
        builder.Property(status => status.StatusWorkOrderId).HasColumnType("text");

        builder.HasCommuneScope();

        builder.HasOne(status => status.Pole)
            .WithOne(pole => pole.CurrentStatus)
            .HasForeignKey<PoleCurrentStatus>(status => status.PoleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasCommuneReference(status => status.CommuneId);

        // PHOTO-REVIEW: a human classification has no AI score; unknown still cannot carry one.
        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "ck_pole_current_status_repair_source",
                "(status_source_channel IS NOT DISTINCT FROM 'repair') = (status_work_order_id IS NOT NULL)");

            table.HasCheckConstraint(
                "ck_pole_current_status_confidence_matches_status",
                "fixture_status <> 'unknown' OR status_confidence IS NULL");

            // 0..1 and FINITE (BE-REVIEW-02, M-6 — drift 24). The XML doc promised 0..1 for months
            // while the column accepted 42.5, NaN and Infinity; a real INSERT proved it. NaN is the
            // silent one: PostgreSQL sorts it ABOVE every float, so `>= 0` and `<= 1` alone would
            // still let it in, and it is compared with `<> 'NaN'` because `x = x` is a tautology
            // here (NaN equals itself in PostgreSQL). Same three-term shape as lux_value and
            // fault.status_confidence. Sweep processing (BE-15/BE-17) owns the writes to this table;
            // the constraint is in place before the first row lands.
            table.HasCheckConstraint(
                "ck_pole_current_status_confidence_range",
                "status_confidence IS NULL OR (status_confidence >= 0 AND status_confidence <= 1 "
                + "AND status_confidence <> 'NaN'::float8 AND status_confidence <> 'Infinity'::float8 "
                + "AND status_confidence <> '-Infinity'::float8)");
        });
    }
}
