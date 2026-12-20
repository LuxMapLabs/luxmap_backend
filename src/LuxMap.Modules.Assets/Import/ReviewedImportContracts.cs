using LuxMap.Persistence;
using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxMap.Modules.Assets.Import;

public sealed class ReviewedImportSession : ICommuneScoped
{
    public Guid Id { get; set; }
    public required string CommuneId { get; set; }
    public required string OwnerId { get; set; }
    public required string FileName { get; set; }
    public required string DataSource { get; set; }
    public required string Plan { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CommittedAt { get; set; }
    public string? Decisions { get; set; }
    public string? Result { get; set; }
}

public sealed class ReviewedImportSessionConfiguration : IEntityTypeConfiguration<ReviewedImportSession>
{
    public void Configure(EntityTypeBuilder<ReviewedImportSession> builder)
    {
        builder.ToTable("reviewed_asset_import");
        builder.HasKey(session => session.Id);
        builder.HasCommuneScope();
        builder.HasCommuneReference(session => session.CommuneId);
        builder.Property(session => session.Plan).HasColumnType("jsonb");
        builder.Property(session => session.Result).HasColumnType("jsonb");
        builder.Property(session => session.Decisions).HasColumnType("jsonb");
        builder.HasIndex(session => session.CreatedAt);
    }
}

public sealed record ImportDecision(string ConflictId, string Action);
public sealed record CommitReviewedImport(Guid ImportSessionId, IReadOnlyList<ImportDecision>? Decisions);
public sealed record ReviewedImportField(string Field, string? Existing, string? Incoming);
public sealed record ReviewedImportItem(string Sheet, int Row, string AssetType, string AssetCode, string Status, string? ConflictId);
/// <param name="Cell">Excel address of the offending cell (e.g. <c>M2</c>); null when the issue names no single column.</param>
/// <param name="Value">What that cell holds, date serials shown as <c>yyyy-MM-dd</c>; null when it is empty.</param>
public sealed record ReviewedImportIssue(string? Sheet, int Row, string? AssetCode, string? Field, string Message, string? Code = null,
    string? Cell = null, string? Value = null);
public sealed record ReviewedImportRelated(string AssetType, string AssetCode);
public sealed record ReviewedImportConflict(string ConflictId, string ConflictType, string AssetType, string AssetCode,
    IReadOnlyDictionary<string, string?>? ExistingData, IReadOnlyDictionary<string, string?> IncomingData,
    IReadOnlyList<ReviewedImportField> ChangedFields, IReadOnlyList<ReviewedImportRelated> RelatedAssets,
    IReadOnlyList<string> AvailableActions, string RecommendedAction, IReadOnlyList<string> Dependencies);
public sealed record ReviewedImportSummary(int Total, int New, int Unchanged, int Modified, int Conflicts, int Errors);
public sealed record ReviewedImportPreview(Guid? ImportSessionId, string Status, ReviewedImportSummary Summary,
    IReadOnlyList<ReviewedImportItem> Items, IReadOnlyList<ReviewedImportConflict> Conflicts, IReadOnlyList<ReviewedImportIssue> Errors);
public sealed record ReviewedImportCommitSummary(int Inserted, int Updated, int Unchanged, int Skipped, int RetiredFixtures);
public sealed record ReviewedImportCommitItem(string Sheet, int Row, string AssetCode, string Status,
    string? FixtureId = null, string? RetiredFixtureId = null,
    string? LampCode = null, string? RetiredLampCode = null);
public sealed record ReviewedImportResult(Guid ImportSessionId, string Status, ReviewedImportCommitSummary Summary,
    IReadOnlyList<ReviewedImportCommitItem> Items);
