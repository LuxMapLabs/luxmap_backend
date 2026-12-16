using System.Net;
using System.Text.Json;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Communes;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using Npgsql;

namespace LuxMap.Modules.Admin.Communes;

/// <summary>
/// Communes for the system admin (COMMUNE-BBOX, COMMUNE-BOUNDARY): the name, the map frame and the outline. No delete — every
/// scoped table holds its commune with <c>Restrict</c>, and a commune with nothing in it is harmless.
/// </summary>
/// <remarks>
/// <see cref="AdministrativeUnit"/> is the scope anchor and is never filtered (see its remarks), so these reads see every
/// commune; the capability is what keeps them to the system admin, whose scope is <c>*</c> anyway.
/// </remarks>
public sealed class CommuneAdminService(LuxMapDbContext db, ICurrentActorAccessor actor, ILogger<CommuneAdminService> logger)
{
    /// <summary>Long enough for "Phường Long Phước, Thành phố Bà Rịa"; short enough to be a label.</summary>
    public const int NameMaxLength = 200;

    public async Task<PagedResult<CommuneItem>> ListAsync(PageRequest page, CancellationToken ct)
    {
        var query = db.Set<AdministrativeUnit>().AsNoTracking();
        var total = await query.CountAsync(ct);
        // Prefixed ids are at least N digits, not exactly N: order by length before text (CLAUDE.md, Quy ước API).
        var units = await query
            .OrderBy(unit => unit.CreatedAt).ThenBy(unit => unit.CommuneId.Length).ThenBy(unit => unit.CommuneId)
            .Skip(page.Skip).Take(page.PageSize)
            .ToListAsync(ct);
        return PagedResult<CommuneItem>.From(page, total, units.Select(Item).ToList());
    }

    public async Task<CommuneItem> GetAsync(string communeId, CancellationToken ct)
        => Item(await FindAsync(communeId, tracked: false, ct));

    public async Task<CommuneItem> CreateAsync(CreateCommuneRequest request, CancellationToken ct)
    {
        var name = ValidName(request.Name);
        var bbox = ValidBbox(request.Bbox);
        var boundary = ValidBoundary(request.Boundary);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockCommuneWritesAsync(ct);
        await RequireNameFreeAsync(name, exceptCommuneId: null, ct);
        await RequireBoundaryFreeAsync(boundary, exceptCommuneId: null, ct);

        var now = UtcMicrosecondClock.UtcNow();
        var unit = new AdministrativeUnit { Name = name, Boundary = boundary, CreatedAt = now, UpdatedAt = now };
        unit.SetBbox(bbox);
        db.Set<AdministrativeUnit>().Add(unit);
        await SaveAsync(transaction, name, ct);

        logger.LogInformation("Commune {CommuneId} created by {AdminId}, bbox set: {HasBbox}.", unit.CommuneId, actor.UserId, bbox is not null);
        return Item(unit);
    }

    public async Task<CommuneItem> UpdateAsync(string communeId, UpdateCommuneRequest request, CancellationToken ct)
    {
        var name = ValidName(request.Name);
        var bbox = ValidBbox(request.Bbox);
        var boundary = ValidBoundary(request.Boundary);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockCommuneWritesAsync(ct);
        var unit = await FindAsync(communeId, tracked: true, ct);
        await RequireNameFreeAsync(name, exceptCommuneId: unit.CommuneId, ct);
        if (request.Boundary.ValueKind != JsonValueKind.Undefined)
        {
            await SetBoundaryAsync(unit, boundary, ct);
        }

        unit.Name = name;
        unit.SetBbox(bbox);
        // Only a real change moves updated_at: saving the form untouched is not an edit.
        if (db.Entry(unit).State == EntityState.Modified)
        {
            unit.UpdatedAt = UtcMicrosecondClock.UtcNow();
            await SaveAsync(transaction, name, ct);
            logger.LogInformation("Commune {CommuneId} updated by {AdminId}, bbox set: {HasBbox}.", unit.CommuneId, actor.UserId, bbox is not null);
        }

        return Item(unit);
    }

    /// <summary>
    /// Sets or clears the outline. The update holds the commune row until commit, which serializes it with
    /// asset import and relocation (COMMUNE-BOUNDARY-GUARD D-5).
    /// </summary>
    public async Task<CommuneItem> UpdateBoundaryAsync(string communeId, UpdateCommuneBoundaryRequest request, CancellationToken ct)
    {
        var boundary = ValidBoundary(request.Boundary);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockCommuneWritesAsync(ct);
        var unit = await FindAsync(communeId, tracked: true, ct);
        await SetBoundaryAsync(unit, boundary, ct);
        if (db.Entry(unit).State == EntityState.Modified)
        {
            unit.UpdatedAt = UtcMicrosecondClock.UtcNow();
            await SaveAsync(transaction, unit.Name, ct);
            logger.LogInformation("Commune {CommuneId} boundary {Action} by {AdminId}.",
                unit.CommuneId, boundary is null ? "cleared" : $"set ({boundary.NumPoints} vertices)", actor.UserId);
        }

        return Item(unit);
    }

    public async Task<CommuneItem> UpdateStatusAsync(string communeId, bool isActive, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockCommuneWritesAsync(ct);
        var unit = await FindAsync(communeId, tracked: true, ct);
        if (unit.IsActive != isActive)
        {
            unit.IsActive = isActive;
            unit.UpdatedAt = UtcMicrosecondClock.UtcNow();
            await SaveAsync(transaction, unit.Name, ct);
            logger.LogInformation("Commune {CommuneId} active status changed to {IsActive} by {AdminId}.",
                unit.CommuneId, isActive, actor.UserId);
        }

        return Item(unit);
    }

    private static CommuneItem Item(AdministrativeUnit unit)
    {
        var bbox = unit.GetBbox();
        return new CommuneItem(unit.CommuneId, unit.Name, bbox, bbox?.Center(), unit.Boundary is not null, unit.IsActive, unit.CreatedAt, unit.UpdatedAt);
    }

    private static string ValidName(string? requested)
    {
        var name = requested?.Trim();
        return string.IsNullOrEmpty(name) || name.Length > NameMaxLength
            ? throw Invalid("name", $"name is required, at most {NameMaxLength} characters.")
            : name;
    }

    private static CommuneBbox? ValidBbox(CommuneBbox? bbox)
        => bbox is null || bbox.IsValid()
            ? bbox
            : throw Invalid("bbox",
                "bbox needs min_lng < max_lng within ±180 and min_lat < max_lat within ±90, all finite (EPSG:4326, longitude first).");

    private static MultiPolygon? ValidBoundary(JsonElement input)
    {
        if (input.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return null;
        }

        return CommuneBoundaryReader.TryRead(input, out var boundary, out var error)
            ? boundary
            : throw Invalid("boundary", error!);
    }

    // A transaction lock covers the search and write across communes, including two concurrent requests
    // putting the same outline on different rows. It is independent of the locks on individual commune rows.
    private Task LockCommuneWritesAsync(CancellationToken ct)
        => db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"admin-commune-write"}, 0))", ct);

    private async Task RequireNameFreeAsync(string name, string? exceptCommuneId, CancellationToken ct)
    {
        var existingId = await FindNameOwnerAsync(name, exceptCommuneId, ct);
        if (existingId is not null)
        {
            throw NameTaken(name, existingId);
        }
    }

    private Task<string?> FindNameOwnerAsync(string name, string? exceptCommuneId, CancellationToken ct)
        => db.Set<AdministrativeUnit>().Where(unit => unit.CommuneId != exceptCommuneId && unit.Name == name)
            .Select(unit => unit.CommuneId).SingleOrDefaultAsync(ct);

    private async Task SetBoundaryAsync(AdministrativeUnit unit, MultiPolygon? boundary, CancellationToken ct)
    {
        if (boundary is not null && unit.Boundary is not null && boundary.EqualsTopologically(unit.Boundary))
        {
            return;
        }

        await RequireBoundaryFreeAsync(boundary, unit.CommuneId, ct);
        unit.Boundary = boundary;
    }

    private async Task RequireBoundaryFreeAsync(MultiPolygon? boundary, string? exceptCommuneId, CancellationToken ct)
    {
        if (boundary is null)
        {
            return;
        }

        var existing = await db.Set<AdministrativeUnit>()
            .Where(unit => unit.CommuneId != exceptCommuneId && unit.Boundary != null
                && unit.Boundary.EqualsTopologically(boundary))
            .OrderBy(unit => unit.CreatedAt).ThenBy(unit => unit.CommuneId.Length).ThenBy(unit => unit.CommuneId)
            .Select(unit => new { unit.CommuneId, unit.Name }).FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            throw new LuxMapException(ErrorCodes.CommuneBoundaryTaken, HttpStatusCode.Conflict,
                $"Ranh giới này đã được lưu cho địa bàn «{existing.Name}» ({existing.CommuneId}).",
                new Dictionary<string, object?>
                {
                    ["field"] = "boundary", ["commune_id"] = existing.CommuneId, ["commune_name"] = existing.Name,
                });
        }
    }

    private async Task<AdministrativeUnit> FindAsync(string communeId, bool tracked, CancellationToken ct)
    {
        var query = tracked ? db.Set<AdministrativeUnit>() : db.Set<AdministrativeUnit>().AsNoTracking();
        return await query.SingleOrDefaultAsync(unit => unit.CommuneId == communeId, ct)
            ?? throw new LuxMapException(ErrorCodes.CommuneNotFound, HttpStatusCode.NotFound, "No commune has that id.");
    }

    private async Task SaveAsync(IDbContextTransaction transaction, string name, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_administrative_unit_name" })
        {
            await transaction.RollbackAsync(ct);
            throw NameTaken(name, await FindNameOwnerAsync(name, exceptCommuneId: null, ct));
        }
    }

    private static LuxMapException NameTaken(string name, string? existingId)
    {
        var message = existingId is null
            ? $"Tên địa bàn «{name}» đã được sử dụng."
            : $"Tên địa bàn «{name}» đã được sử dụng bởi địa bàn {existingId}.";
        return new(KnownErrors.IdentifierTaken.Code, KnownErrors.IdentifierTaken.StatusCode, message,
            new Dictionary<string, object?>
            {
                ["field"] = "name", ["name"] = new[] { message }, ["commune_id"] = existingId, ["commune_name"] = name,
            });
    }

    private static LuxMapException Invalid(string field, string message)
        => new(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest, message, new Dictionary<string, object?> { ["field"] = field });
}
