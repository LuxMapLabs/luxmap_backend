using System.Net;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>Shared inventory rules for manual entry and verified repair reports.</summary>
public static class FixtureInput
{
    public static string? Text(string? value, int max, string field)
    {
        value = value?.Trim();
        if (value?.Length > max) throw OptionalJson.Invalid(field);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static async Task RequireLampCodeAsync(LuxMapDbContext db, string communeId, string? code,
        string poleId, string? exceptFixtureId, CancellationToken ct)
    {
        code = Text(code, 64, "lamp_code");
        if (code is not null && await db.Set<Fixture>().AnyAsync(f => f.CommuneId == communeId
            && !f.CodeReleased && f.LampCode == code && f.FixtureId != exceptFixtureId, ct))
            throw LampCodeTaken([poleId]);
    }

    public static LuxMapException LampCodeTaken(string[] poleIds) => new(ErrorCodes.LampCodeTaken,
        HttpStatusCode.Conflict, "The lamp code is already used in this commune, including retired fittings.",
        new Dictionary<string, object?> { ["pole_ids"] = poleIds });

    public static bool IsLampCodeCollision(DbUpdateException error) => error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_fixture_commune_id_lamp_code" };

    public static async Task LockAsync(LuxMapDbContext db, Fixture fixture, CancellationToken ct)
    {
        if (!await db.Set<Pole>().AnyAsync(p => p.PoleId == fixture.PoleId, ct))
            throw new LuxMapException(ErrorCodes.AssetNotFound, HttpStatusCode.NotFound, "Pole not found.");
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {fixture.PoleId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM fixture WHERE fixture_id = {fixture.FixtureId} FOR UPDATE", ct);
        await db.Entry(fixture).ReloadAsync(ct);
        if (!await db.Set<Fixture>().AnyAsync(f => f.FixtureId == fixture.FixtureId, ct))
            throw new LuxMapException(ErrorCodes.AssetNotFound, HttpStatusCode.NotFound, "Fixture not found.");
    }

    public static void Stamp(LuxMapDbContext db, Fixture fixture, ICurrentActorAccessor actor)
        => AssetStamp.Touch(db, fixture, actor);
}
