using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Identity.Seeding;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

/// <summary>
/// A real host and database for the BE-12a import and CRUD tests.
/// </summary>
/// <remarks>
/// It creates TWO communes and a manager scoped to only the first. Since Contract v1.7 the Manager is
/// the one role that may write assets (<c>LuxMapPolicies.ManageAssets</c>), and a commune-scoped one
/// is what exercises the territorial rules on those writes. The seeded <c>admin</c> account is
/// system-wide and may no longer write assets at all (D-R12).
/// </remarks>
public sealed class AssetImportFixture : LuxMapTestHost, IAsyncLifetime
{
    /// <summary>The commune the test manager may write to.</summary>
    public string CommuneId { get; private set; } = null!;

    /// <summary>A commune that EXISTS but is outside the test manager's scope.</summary>
    public string ForeignCommuneId { get; private set; } = null!;

    public string ManagerUsername { get; private set; } = null!;

    /// <summary>A second manager scoped only to the foreign commune (ACCT-1).</summary>
    public string ForeignCommuneUsername { get; private set; } = null!;

    /// <summary>
    /// The password of the scoped accounts this fixture creates — borrowed from <c>.env</c>, exactly as
    /// BE-06 reads it, so it is never a literal in the test source.
    /// </summary>
    public string AccountPassword { get; } = AuthTestExtensions.SeedPassword("SEED_ADMIN_PASSWORD");

    public string ManagerUserId => userId;

    private string userId = null!;

    private string foreignCommuneUserId = null!;

    /// <summary>A field engineer in <see cref="CommuneId"/> only — the role that writes pole notes on site (POLE-NOTE).</summary>
    public string FieldEngineerUsername { get; private set; } = null!;

    private string fieldEngineerUserId = null!;

    /// <summary>
    /// One rectangle per coordinate cluster the asset suite writes point assets to (COMMUNE-BOUNDARY-GUARD D-7). The
    /// shared communes get this outline so the guard sees the same positions the tests already use; a test that needs a
    /// position OUTSIDE, or a commune with no outline, makes its own commune instead of editing this one.
    /// </summary>
    public static readonly (double MinLng, double MinLat, double MaxLng, double MaxLat)[] TestArea =
    [
        (106.45, 10.93, 106.70, 11.02), // FO-26 mock set, the study-site CSV rows, and the "far" probe road
        (107.15, 10.40, 107.85, 11.85), // 107.2/10.5, 107.5/11.5, 107.7/11.7, 107.71/11.71, 107.72/11.72
        (107.95, 15.90, 108.40, 16.40), // work-order / sync homes at 108/16, and the 108.31/16.31 fault probe
        (108.45, 12.40, 108.55, 12.55), // 108.5/12.5
        (108.60, 12.60, 108.92, 12.92), // 108.71/12.71, 108.8/12.8, 108.85/12.85
        (109.10, 13.10, 109.80, 13.80), // 109.2/13.2, 109.4/13.4, 109.5/13.5-13.6, 109.7/13.7
        (110.20, 14.20, 110.60, 14.60), // 110.31/14.31, 110.51/14.51
        (106.65, 10.73, 106.75, 10.83), // 106.7/10.78
    ];

    /// <summary>A MultiPolygon of axis-aligned rectangles, EPSG:4326, for a fixture or a test-owned commune.</summary>
    public static MultiPolygon Rectangles(params (double MinLng, double MinLat, double MaxLng, double MaxLat)[] rectangles)
    {
        var factory = new GeometryFactory(new PrecisionModel(), 4326);
        return factory.CreateMultiPolygon(rectangles.Select(rectangle => factory.CreatePolygon(
        [
            new Coordinate(rectangle.MinLng, rectangle.MinLat), new Coordinate(rectangle.MaxLng, rectangle.MinLat),
            new Coordinate(rectangle.MaxLng, rectangle.MaxLat), new Coordinate(rectangle.MinLng, rectangle.MaxLat),
            new Coordinate(rectangle.MinLng, rectangle.MinLat),
        ])).ToArray());
    }

    /// <summary>
    /// Hashes of the refresh tokens this fixture obtained for the SEEDED accounts, so teardown can
    /// delete exactly those rows (BE-REVIEW-02, N-5 / F-06).
    /// </summary>
    /// <remarks>
    /// The two accounts this fixture creates take their tokens with them (<c>refresh_token.user_id</c>
    /// cascades), but the seeded <c>engineer</c>, <c>agency</c> and <c>crew</c> outlive every run, and
    /// each <see cref="SeededClientAsync"/> sign-in left a row behind: 6,168 of them on the shared
    /// development database when this was measured. Deleting by hash touches only what this
    /// fixture issued, so a class running beside it keeps its own sessions. BE-36 makes all of this
    /// unnecessary by giving each run a fresh database.
    /// </remarks>
    private readonly System.Collections.Concurrent.ConcurrentBag<string> issuedTokenHashes = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
        => builder.UseEnvironment("Production").UseTestCorsOrigin();

    public async Task InitializeAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LuxMapDbContext>();

        // Building fixture data is acting as the system, not as a user, and the backdoor is spelled
        // the way it is so that shows up in the diff.
        using (db.EnterUnscopedSystemWriteBackdoor())
        {
            var mine = new AdministrativeUnit { Name = $"BE-12a home {Guid.NewGuid():N}"[..40] };
            var theirs = new AdministrativeUnit { Name = $"BE-12a foreign {Guid.NewGuid():N}"[..40] };
            mine.Boundary = Rectangles(TestArea);
            theirs.Boundary = Rectangles(TestArea);
            db.Set<AdministrativeUnit>().AddRange(mine, theirs);
            await db.SaveChangesAsync();

            CommuneId = mine.CommuneId;
            ForeignCommuneId = theirs.CommuneId;

            ManagerUsername = $"be12a-{Guid.NewGuid():N}"[..20];
            var user = new AppUser
            {
                Username = ManagerUsername,
                Email = $"{ManagerUsername}@luxmap.local",
                FullName = "BE-12a commune-scoped manager",
                Role = UserRole.Manager,

                // The whole reason this account exists: the right to write assets inside ONE
                // commune, so the territorial rules bite.
                HasSystemWideScope = false,
                PasswordHash = string.Empty,
                PasswordAlgorithm = IdentitySeeder.PasswordAlgorithm, PasswordSetAt = DateTime.UtcNow,
            };

            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, AccountPassword);
            db.Set<AppUser>().Add(user);
            await db.SaveChangesAsync();

            userId = user.UserId;
            db.Set<AppUserCommune>().Add(new AppUserCommune { UserId = userId, CommuneId = CommuneId });
            await db.SaveChangesAsync();

            ForeignCommuneUsername = $"be12b-{Guid.NewGuid():N}"[..20];
            var wide = new AppUser
            {
                Username = ForeignCommuneUsername,
                Email = $"{ForeignCommuneUsername}@luxmap.local",
                FullName = "BE-12a manager of the foreign commune",
                Role = UserRole.Manager,
                HasSystemWideScope = false,
                PasswordHash = string.Empty,
                PasswordAlgorithm = IdentitySeeder.PasswordAlgorithm, PasswordSetAt = DateTime.UtcNow,
            };

            wide.PasswordHash = new PasswordHasher<AppUser>().HashPassword(wide, AccountPassword);
            db.Set<AppUser>().Add(wide);
            await db.SaveChangesAsync();

            foreignCommuneUserId = wide.UserId;
            db.Set<AppUserCommune>().Add(
                new AppUserCommune { UserId = foreignCommuneUserId, CommuneId = ForeignCommuneId });
            await db.SaveChangesAsync();

            FieldEngineerUsername = $"be12e-{Guid.NewGuid():N}"[..20];
            var engineer = new AppUser
            {
                Username = FieldEngineerUsername,
                Email = $"{FieldEngineerUsername}@luxmap.local",
                FullName = "Kỹ sư hiện trường thử",
                Role = UserRole.FieldEngineer,
                PasswordAlgorithm = IdentitySeeder.PasswordAlgorithm, PasswordSetAt = DateTime.UtcNow,
            };

            engineer.PasswordHash = new PasswordHasher<AppUser>().HashPassword(engineer, AccountPassword);
            db.Set<AppUser>().Add(engineer);
            await db.SaveChangesAsync();

            fieldEngineerUserId = engineer.UserId;
            db.Set<AppUserCommune>().Add(new AppUserCommune { UserId = fieldEngineerUserId, CommuneId = CommuneId });
            await db.SaveChangesAsync();
        }
    }

    public new async Task DisposeAsync()
    {
        await using (var scope = Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LuxMapDbContext>();

            // Cover both fixture communes and actors, including events written in another commune.
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE FROM audit_event
                    WHERE commune_id = {CommuneId} OR commune_id = {ForeignCommuneId}
                       OR actor_user_id = {userId} OR actor_user_id = {foreignCommuneUserId} OR actor_user_id = {fieldEngineerUserId}
                    """);
                // BE-34: a device's firmware history is immutable like the audit, and holds the device with RESTRICT.
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM iot_node_firmware WHERE commune_id = {CommuneId} OR commune_id = {ForeignCommuneId}");
                await transaction.CommitAsync();
            }

            // Raw SQL, in dependency order. Every table here has a Restrict or Cascade edge, so the
            // order is the schema's, not a preference.
            foreach (var sql in new[]
            {
                "DELETE FROM fixture_runtime_sample WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM fixture_runtime_cursor WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM fixture_runtime_binding WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM fixture WHERE commune_id = @c OR commune_id = @f;",

                // CITIZEN-QR: photo → submission → report, all RESTRICT; submissions and reports hold the code and the pole, and an
                // accepted or merged report holds its FAULT (P2c) — so they go before the faults. Photos go by their submission.
                "DELETE FROM citizen_photo WHERE submission_id IN (SELECT submission_id FROM citizen_submission WHERE commune_id = @c OR commune_id = @f);",
                "DELETE FROM citizen_submission WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM citizen_report WHERE commune_id = @c OR commune_id = @f;",

                // 🔴 BEFORE the poles, and it was MISSING until BE-14 traced a broken suite to it.
                // fault.pole_id holds a pole with RESTRICT, so one fault left behind makes the pole
                // DELETE below fail — and with it the whole teardown, so the commune's poles survive
                // the run. They then sit in the table holding ids that pole_id_seq will hand out
                // again on a later run, and the next suite dies on pk_pole looking like flake.
                // Every test that writes a fault was quietly leaking poles this way.
                "DELETE FROM iot_diagnostic_episode WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM feeder_repair_period WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM iot_inspection_mail WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM iot_inspection_report WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM work_order_fault WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM work_order WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM fault_admin_delivery WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM fault WHERE commune_id = @c OR commune_id = @f;",
                // Same RESTRICT edge, same trap. Currently no test here leaves one behind, but a net
                // with a known hole in it is not much of a net — and the hole is invisible until a
                // later suite dies on pk_pole for reasons that point nowhere near the cause.
                // Before the photos: a reading may hold one (LUX-PHOTO).
                "DELETE FROM lux_reading WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM work_order_pole_photo WHERE commune_id = @c OR commune_id = @f;",

                // CITIZEN-QR: a code holds its pole and its issuer with RESTRICT.
                "DELETE FROM qr_code WHERE commune_id = @c OR commune_id = @f;",

                "DELETE FROM pole WHERE commune_id = @c OR commune_id = @f;",

                // LIGHT-CTRL 2b: a command holds its request, device and feeder; a request holds its
                // Manager's account — all RESTRICT, so both go before any of them.
                "DELETE FROM lighting_command WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM lighting_request WHERE commune_id = @c OR commune_id = @f;",

                // BE-14b: feeder_control holds both feeder and iot_node with RESTRICT, so it goes
                // first, then the devices, then the feeders.
                "DELETE FROM feeder_control WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM iot_node WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM feeder WHERE commune_id = @c OR commune_id = @f;",
                // CABINET: feeder and iot_node hold the cabinet with RESTRICT, so it goes after both.
                "DELETE FROM electrical_cabinet WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM road_segment WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM notification WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM refresh_token WHERE user_id = @u OR user_id = @w OR user_id = @e OR token_hash = ANY(@h);",
                "DELETE FROM app_user_commune WHERE user_id = @u OR user_id = @w OR user_id = @e;",
                "DELETE FROM app_user WHERE user_id = @u OR user_id = @w OR user_id = @e;",
                "DELETE FROM report_delivery WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM report_dispatch WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM report_schedule WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM iot_server_registration WHERE commune_id = @c OR commune_id = @f;",
                "DELETE FROM administrative_unit WHERE commune_id = @c OR commune_id = @f;",
            })
            {
                await ExecuteAsync(db, sql);
            }
        }

        await base.DisposeAsync();
    }

    /// <summary>An <see cref="HttpClient"/> already carrying the commune-scoped manager's token.</summary>
    public async Task<HttpClient> ManagerClientAsync()
    {
        var client = CreateClient();
        var tokens = await (await client.PostLoginAsync(ManagerUsername, AccountPassword)).ReadTokensAsync();
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        return client;
    }

    /// <summary>An <see cref="HttpClient"/> for a second manager, scoped only to the foreign commune.</summary>
    public async Task<HttpClient> ForeignCommuneClientAsync()
    {
        var client = CreateClient();
        var tokens = await (await client.PostLoginAsync(ForeignCommuneUsername, AccountPassword)).ReadTokensAsync();
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        return client;
    }

    /// <summary>
    /// A manager client whose signed token names exactly <paramref name="communes"/> — for a test that creates its own
    /// commune and must write there without touching the shared account's assignments.
    /// </summary>
    public HttpClient ManagerClientFor(params string[] communes)
    {
        var manager = new AppUser
        {
            UserId = userId, Role = UserRole.Manager, Username = ManagerUsername, Email = $"{ManagerUsername}@luxmap.local",
            FullName = "Manager token over test communes", PasswordAlgorithm = IdentitySeeder.PasswordAlgorithm,
        };
        var token = Services.GetRequiredService<Modules.Identity.Auth.AccessTokenIssuer>().Issue(manager, communes).Token;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    /// <summary>Gives a commune an outline directly; a test fixture writes as the system, not through the admin endpoint.</summary>
    public Task SetBoundaryAsync(string communeId, MultiPolygon? boundary) => QueryAsync(async db =>
    {
        var unit = await db.Set<AdministrativeUnit>().SingleAsync(candidate => candidate.CommuneId == communeId);
        unit.Boundary = boundary;
        await db.SaveChangesAsync();
        return 0;
    });

    /// <summary>
    /// A manager whose SIGNED TOKEN still names both communes — what an account assigned to several communes
    /// before ACCT-1 holds until it is reissued (at most 60 minutes). Accounts can no longer be given two
    /// communes (the database refuses it), so the token is signed directly; the user row itself keeps its one.
    /// </summary>
    /// <remarks>
    /// Exists for the cross-commune guards (409 <c>CROSS_COMMUNE_REFERENCE</c>): they only fire when the caller
    /// can see both rows, and they stay as the second line of defence if a scope is ever widened again.
    /// </remarks>
    public Task<HttpClient> LegacyTwoCommuneClientAsync()
    {
        var manager = new AppUser
        {
            UserId = userId, Role = UserRole.Manager, Username = ManagerUsername, Email = $"{ManagerUsername}@luxmap.local",
            FullName = "Legacy two-commune token", PasswordAlgorithm = IdentitySeeder.PasswordAlgorithm,
        };
        var token = Services.GetRequiredService<Modules.Identity.Auth.AccessTokenIssuer>()
            .Issue(manager, [CommuneId, ForeignCommuneId]).Token;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Task.FromResult(client);
    }

    /// <summary>An <see cref="HttpClient"/> for the field engineer of <see cref="CommuneId"/>.</summary>
    public async Task<HttpClient> FieldEngineerClientAsync()
    {
        var client = CreateClient();
        var tokens = await (await client.PostLoginAsync(FieldEngineerUsername, AccountPassword)).ReadTokensAsync();
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        return client;
    }

    /// <summary>A client for one of the four accounts BE-06 seeds, by role.</summary>
    public async Task<HttpClient> SeededClientAsync(string username, string passwordVariable)
    {
        var client = CreateClient();
        var tokens = await client.LoginAsync(username, passwordVariable);
        issuedTokenHashes.Add(Modules.Identity.Auth.RefreshTokenGenerator.Hash(tokens.RefreshToken));
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        return client;
    }

    public async Task<T> QueryAsync<T>(Func<LuxMapDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<LuxMapDbContext>());
    }

    private async Task ExecuteAsync(LuxMapDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        foreach (var (name, value) in new (string, object)[]
                 {
                     ("c", CommuneId), ("f", ForeignCommuneId), ("u", userId), ("w", foreignCommuneUserId), ("e", fieldEngineerUserId),
                     ("h", issuedTokenHashes.ToArray()),
                 })
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        await command.ExecuteNonQueryAsync();
    }
}
