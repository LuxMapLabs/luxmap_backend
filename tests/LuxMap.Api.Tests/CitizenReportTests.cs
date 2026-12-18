using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LuxMap.Api.Http;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Citizen.Entities;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using Point = NetTopologySuite.Geometries.Point;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace LuxMap.Api.Tests;

/// <summary>
/// CITIZEN-QR P2b — the public form: no token, a code instead (D-R1, D-1…D-16, review P1 #1–#5).
/// </summary>
[Collection(nameof(AssetDatabaseCollection))]
public sealed class CitizenReportTests(AssetImportFixture factory) : IAsyncLifetime
{
    private const string Lookup = "/api/v1/public/qr/lookup";
    private const string Reports = "/api/v1/public/reports";

    private readonly PhotoStore photos = new();
    private WebApplicationFactory<Program> host = null!;

    public Task InitializeAsync()
    {
        host = Host();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await host.DisposeAsync();

    [Fact]
    public async Task A_retired_poles_QR_stops_resolving_and_cannot_be_reissued()
    {
        var (pole, code) = await PoleWithCodeAsync();
        using var manager = await factory.ManagerClientAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsync($"/api/v1/assets/poles/{pole}/retirement", null)).StatusCode);
        using var anonymous = host.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.PostAsJsonAsync(Lookup, new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Submit(anonymous, code, "lamp_out", description: "Late send")).StatusCode);
        var issued = await manager.PostAsJsonAsync("/api/v1/qr-codes", new { pole_id = pole });
        Assert.Equal(HttpStatusCode.Conflict, issued.StatusCode);
        Assert.Contains("POLE_RETIRED", await issued.Content.ReadAsStringAsync());
        Assert.DoesNotContain(pole, await manager.GetStringAsync($"/api/v1/qr-codes?pole_id={pole}"));
    }

    [Fact]
    public async Task A_citizen_without_an_account_files_a_report_into_the_queue_never_a_fault()
    {
        var (pole, code) = await PoleWithCodeAsync();
        var anonymous = host.CreateClient();

        var response = await Submit(anonymous, code, "lamp_out", description: "Đèn tắt từ tối qua", photos: [Exif()]);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var receipt = await Read(response);
        Assert.Equal(1, receipt.GetProperty("photos_kept").GetInt32());
        Assert.Equal(["client_op_id", "photos_kept", "received_at"], receipt.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

        var report = await factory.QueryAsync(db => db.Set<CitizenReport>().IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.PoleId == pole));
        Assert.Equal(CitizenReportStatus.Pending, report.Status);
        Assert.Equal(factory.CommuneId, report.CommuneId);
        Assert.Null(report.FaultId);
        Assert.Equal(0, await factory.QueryAsync(db => db.Set<LuxMap.Modules.Faults.Entities.Fault>().IgnoreQueryFilters().CountAsync(f => f.PoleId == pole)));

        var audit = await factory.QueryAsync(db => db.Set<AuditEvent>().IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(e => e.EntityType == AuditEntityType.CitizenReport && e.EntityId == report.ReportId));
        Assert.Equal(AuditActorKind.Public, audit.ActorKind);
        Assert.Null(audit.ActorUserId);
        Assert.Null(audit.ActorRole);
        Assert.DoesNotContain(code, $"{audit.BeforeState}|{audit.AfterState}|{audit.Note}", StringComparison.Ordinal);
        Assert.DoesNotContain("Đèn tắt từ tối qua", audit.AfterState ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_send_for_the_same_pole_and_night_joins_the_item_keeps_its_own_content_and_notifies_once()
    {
        var (pole, code) = await PoleWithCodeAsync();
        var anonymous = host.CreateClient();

        Assert.Equal(HttpStatusCode.Accepted, (await Submit(anonymous, code, "lamp_out", description: "first")).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await Submit(anonymous, code, "pole_damaged", description: "second")).StatusCode);

        var reports = await factory.QueryAsync(db => db.Set<CitizenReport>().IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.PoleId == pole).Select(r => r.ReportId).ToListAsync());
        var reportId = Assert.Single(reports);
        var sends = await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.ReportId == reportId).OrderBy(s => s.ReceivedAt).Select(s => new { s.Kind, s.Description }).ToListAsync());
        Assert.Equal([(CitizenReportKind.LampOut, "first"), (CitizenReportKind.PoleDamaged, "second")], sends.Select(s => (s.Kind, s.Description!)));

        var notices = await factory.QueryAsync(db => db.Set<Notification>().IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.EntityId == reportId && n.Type == NotificationType.CitizenReportReceived).Select(n => n.RecipientUserId).ToListAsync());
        Assert.NotEmpty(notices);
        Assert.Equal(notices.Count, notices.Distinct().Count());
    }

    [Fact]
    public async Task Malformed_unknown_and_revoked_codes_get_the_same_404()
    {
        var (_, code) = await PoleWithCodeAsync();
        var manager = await factory.ManagerClientAsync();
        var qrId = (await Read(await manager.GetAsync($"/api/v1/qr-codes?active=true&page_size=200")))
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("code").GetString() == code).GetProperty("qr_id").GetString();
        await manager.PostAsync($"/api/v1/qr-codes/{qrId}/revoke", null);
        var anonymous = host.CreateClient();

        var bodies = new List<string>();
        foreach (var candidate in new[] { "short", "0000000000000000", code })
        {
            var lookup = await anonymous.PostAsJsonAsync(Lookup, new { code = candidate });
            Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
            var error = (await Read(lookup)).GetProperty("error");
            Assert.Equal(ErrorCodes.PublicQrNotFound, error.GetProperty("code").GetString());
            bodies.Add(error.GetProperty("message").GetString()!);

            var send = await Submit(anonymous, candidate, "lamp_out");
            Assert.Equal(HttpStatusCode.NotFound, send.StatusCode);
        }

        Assert.Single(bodies.Distinct());
    }

    [Fact]
    public async Task The_lookup_names_the_road_the_commune_the_pole_code_and_note_and_no_internal_id()
    {
        var externalRef = $"CIT-{Guid.NewGuid():N}";
        var (pole, code) = await PoleWithCodeAsync(externalRef, note: "Gần cổng trường");

        var body = await Read(await host.CreateClient().PostAsJsonAsync(Lookup, new { code }));

        // can_report / reason: POLE-GEOM-NULL GN-7. external_ref / note: PB-9. Still no pole_id, coordinates or status.
        Assert.Equal(
            ["can_report", "commune_name", "external_ref", "note", "reason", "segment_name"],
            body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.True(body.GetProperty("can_report").GetBoolean());
        Assert.Equal("Citizen road", body.GetProperty("segment_name").GetString());
        Assert.Equal(externalRef, body.GetProperty("external_ref").GetString());
        Assert.Equal("Gần cổng trường", body.GetProperty("note").GetString());
        Assert.DoesNotContain(pole, body.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pole_without_code_or_note_looks_up_with_both_null()
    {
        var (_, code) = await PoleWithCodeAsync();

        var body = await Read(await host.CreateClient().PostAsJsonAsync(Lookup, new { code }));

        Assert.Equal(JsonValueKind.Null, body.GetProperty("external_ref").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("note").ValueKind);
    }

    [Fact]
    public async Task The_same_send_replays_and_the_key_under_other_content_or_another_code_is_409()
    {
        var (_, code) = await PoleWithCodeAsync();
        var (_, otherCode) = await PoleWithCodeAsync();
        var anonymous = host.CreateClient();
        var key = Guid.NewGuid();

        var first = await Read(await Submit(anonymous, code, "lamp_dim", key: key, description: "same"));
        var again = await Submit(anonymous, code, "lamp_dim", key: key, description: "same");
        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
        Assert.Equal(first.GetProperty("received_at").GetString(), (await Read(again)).GetProperty("received_at").GetString());

        foreach (var different in new[] { await Submit(anonymous, code, "lamp_dim", key: key, description: "changed"),
                     await Submit(anonymous, otherCode, "lamp_dim", key: key, description: "same") })
        {
            Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
            Assert.Equal(ErrorCodes.IdempotencyConflict, (await Read(different)).GetProperty("error").GetProperty("code").GetString());
        }

        Assert.Equal(1, await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters().CountAsync(s => s.ClientOpId == key)));
    }

    /// <summary>The sender's phone and position must not survive in what is stored (D-10) — original or thumbnail.</summary>
    [Fact]
    public async Task Stored_photos_carry_no_exif_and_no_gps()
    {
        var (pole, code) = await PoleWithCodeAsync();

        Assert.Equal(HttpStatusCode.Accepted, (await Submit(host.CreateClient(), code, "lamp_out", photos: [Exif()],
            metadata: [("photo_lat", "11.405"), ("photo_lng", "107.5055")])).StatusCode);

        var photoId = await factory.QueryAsync(db => db.Set<CitizenPhoto>().AsNoTracking()
            .Join(db.Set<CitizenSubmission>().IgnoreQueryFilters(), p => p.SubmissionId, s => s.SubmissionId, (p, s) => new { p.PhotoId, s.PoleId })
            .Where(x => x.PoleId == pole).Select(x => x.PhotoId).SingleAsync());
        foreach (var variant in new[] { ObjectVariant.Original, ObjectVariant.Thumbnail })
        {
            var bytes = photos.Objects[(StorageBucket.Citizen, StorageKeys.KeyFor(variant, photoId))];
            using var image = Image.Load(bytes);
            Assert.Null(image.Metadata.ExifProfile);
        }
    }

    [Fact]
    public async Task Capture_metadata_stays_with_its_photo_and_is_visible_only_to_the_reviewing_commune()
    {
        await using var configured = Host(("Citizen:PhotoFarThresholdMeters", "65"));
        var (pole, code) = await PoleWithCodeAsync();
        var sent = await Submit(configured.CreateClient(), code, "lamp_out", lat: 11.405, lng: 107.505,
            photos: [PhotoStore.Jpeg(10), PhotoStore.Jpeg(20), PhotoStore.Jpeg(30)],
            metadata:
            [
                ("photo_lat", "11.405"), ("photo_lat", ""), ("photo_lat", "11.405"),
                ("photo_lng", "107.505"), ("photo_lng", ""), ("photo_lng", "107.5055"),
                ("photo_taken_at", ""), ("photo_taken_at", "2026-12-02T19:32:00+07:00"), ("photo_taken_at", ""),
            ]);
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        Assert.Equal(3, (await Read(sent)).GetProperty("photos_kept").GetInt32());

        var reportId = await factory.QueryAsync(db => db.Set<CitizenReport>().IgnoreQueryFilters()
            .Where(r => r.PoleId == pole).Select(r => r.ReportId).SingleAsync());
        var route = $"/api/v1/citizen-reports/{reportId}";
        using var manager = configured.CreateClient();
        using var signedIn = await factory.ManagerClientAsync();
        manager.DefaultRequestHeaders.Authorization = signedIn.DefaultRequestHeaders.Authorization;

        var response = await manager.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Read(response);
        Assert.Equal(65, detail.GetProperty("photo_far_threshold_m").GetDouble());
        Assert.False(detail.GetProperty("far_from_pole").GetBoolean());
        var items = detail.GetProperty("submissions")[0].GetProperty("photos").EnumerateArray().ToArray();
        Assert.Equal([1, 2, 3], items.Select(p => p.GetProperty("position").GetInt32()));
        Assert.Equal(0, items[0].GetProperty("distance_m").GetDouble());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("taken_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("distance_m").ValueKind);
        Assert.Equal("2026-12-02T12:32:00Z", items[1].GetProperty("taken_at").GetString());
        Assert.InRange(items[2].GetProperty("distance_m").GetDouble(), 54, 55);
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("taken_at").ValueKind);
        Assert.DoesNotContain("107.5055", detail.GetRawText(), StringComparison.Ordinal);

        using var admin = await factory.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        var readOnly = await Read(await admin.GetAsync(route));
        Assert.Empty(readOnly.GetProperty("submissions")[0].GetProperty("photos").EnumerateArray());
        using var foreign = await factory.ForeignCommuneClientAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await foreign.GetAsync(route)).StatusCode);

        var afterState = await factory.QueryAsync(db => db.Set<AuditEvent>().IgnoreQueryFilters()
            .Where(e => e.EntityType == AuditEntityType.CitizenReport && e.EntityId == reportId && e.Action == AuditAction.Submitted)
            .Select(e => e.AfterState).SingleAsync());
        Assert.DoesNotContain("107.5055", afterState!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Empty_metadata_replays_the_legacy_hash_and_cannot_be_added_under_the_same_key()
    {
        var (_, code) = await PoleWithCodeAsync();
        using var client = host.CreateClient();
        var key = Guid.NewGuid();
        var photo = PhotoStore.Jpeg();
        var first = await Submit(client, code, "lamp_out", key: key, photos: [photo]);
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        var receipt = await Read(first);
        var preUpgradeHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{code}\nLampOut\n\n\n{Convert.ToHexStringLower(SHA256.HashData(photo))}\n")));
        var stored = await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters()
            .Where(s => s.ClientOpId == key).Select(s => new { s.SubmissionId, s.RequestHash }).SingleAsync());
        Assert.Equal(preUpgradeHash, stored.RequestHash);
        var withoutMetadata = await factory.QueryAsync(db => db.Set<CitizenPhoto>().SingleAsync(p => p.SubmissionId == stored.SubmissionId));
        Assert.Null(withoutMetadata.DistanceM);
        Assert.Null(withoutMetadata.TakenAt);

        var replay = await Submit(client, code, "lamp_out", key: key, photos: [photo],
            metadata: [("photo_lat", ""), ("photo_lng", ""), ("photo_taken_at", "")]);
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        Assert.Equal(receipt.GetRawText(), (await Read(replay)).GetRawText());

        var changed = await Submit(client, code, "lamp_out", key: key, photos: [photo],
            metadata: [("photo_taken_at", "2026-12-02T12:32:00Z")]);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(ErrorCodes.IdempotencyConflict, (await Read(changed)).GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_retry_compares_the_normalized_metadata_for_each_photo_even_when_photos_were_dropped()
    {
        await using var overQuota = Host(("Citizen:PhotosPerCodePerNight", "0"));
        var (_, code) = await PoleWithCodeAsync();
        using var client = overQuota.CreateClient();
        var key = Guid.NewGuid();
        var photo = PhotoStore.Jpeg();

        var first = await Submit(client, code, "lamp_out", key: key, photos: [photo, photo],
            metadata: [("photo_taken_at", "2026-12-02T19:32:00+07:00"), ("photo_taken_at", "")]);
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        var receipt = await Read(first);
        Assert.Equal(0, receipt.GetProperty("photos_kept").GetInt32());
        Assert.Empty(photos.Objects);

        var replay = await Submit(client, code, "lamp_out", key: key, photos: [photo, photo],
            metadata: [("photo_taken_at", "2026-12-02T12:32:00Z"), ("photo_taken_at", "")]);
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        Assert.Equal(receipt.GetRawText(), (await Read(replay)).GetRawText());

        var moved = await Submit(client, code, "lamp_out", key: key, photos: [photo, photo],
            metadata: [("photo_taken_at", ""), ("photo_taken_at", "2026-12-02T12:32:00Z")]);
        Assert.Equal(HttpStatusCode.Conflict, moved.StatusCode);
    }

    [Theory]
    [InlineData("photo_lat", "91.123456789")]
    [InlineData("photo_lat", "NaN")]
    [InlineData("photo_lat", "11,405")]
    [InlineData("photo_lng", "181.123456789")]
    [InlineData("photo_taken_at", "2026-12-02T19:32:00")]
    public async Task Invalid_capture_inputs_are_rejected_without_echoing_the_input(string field, string invalidValue)
    {
        var logger = new RejectionLogger();
        await using var logged = Host(services => services.AddSingleton<ILogger<ExceptionHandlingMiddleware>>(logger));
        var (_, code) = await PoleWithCodeAsync();
        var result = await Submit(logged.CreateClient(), code, "lamp_out", photos: [PhotoStore.Jpeg()], metadata: [(field, invalidValue)]);

        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        var error = (await Read(result)).GetProperty("error");
        Assert.Equal(ErrorCodes.ValidationFailed, error.GetProperty("code").GetString());
        Assert.Equal(field, error.GetProperty("details").GetProperty("field").GetString());
        Assert.DoesNotContain(invalidValue, error.GetRawText(), StringComparison.Ordinal);
        var warning = Assert.Single(logger.Messages);
        Assert.Contains(ErrorCodes.ValidationFailed, warning, StringComparison.Ordinal);
        Assert.DoesNotContain(invalidValue, warning, StringComparison.Ordinal);
        Assert.Empty(photos.Objects);
    }

    [Fact]
    public async Task Capture_keys_require_a_matching_part_count_and_a_pair_of_coordinates()
    {
        var (_, code) = await PoleWithCodeAsync();
        using var client = host.CreateClient();
        var photo = PhotoStore.Jpeg();

        var wrongCount = await Submit(client, code, "lamp_out", photos: [photo, photo], metadata: [("photo_lat", "11.405")]);
        Assert.Equal(HttpStatusCode.BadRequest, wrongCount.StatusCode);
        Assert.Equal("photo_lat", (await Read(wrongCount)).GetProperty("error").GetProperty("details").GetProperty("field").GetString());

        var missingLongitude = await Submit(client, code, "lamp_out", photos: [photo], metadata: [("photo_lat", "11.405")]);
        Assert.Equal(HttpStatusCode.BadRequest, missingLongitude.StatusCode);
        Assert.Equal("photo_lng", (await Read(missingLongitude)).GetProperty("error").GetProperty("details").GetProperty("field").GetString());
        Assert.Empty(photos.Objects);
    }

    [Fact]
    public async Task A_capture_outside_the_projection_domain_returns_400_without_storing_any_photo()
    {
        var (pole, code) = await PoleWithCodeAsync();
        using var client = host.CreateClient();
        var result = await Submit(client, code, "lamp_out", photos: [PhotoStore.Jpeg(10), PhotoStore.Jpeg(20)],
            metadata: [("photo_lat", "11.405"), ("photo_lat", "0"), ("photo_lng", "107.505"), ("photo_lng", "16")]);

        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Read(result)).GetProperty("error").GetProperty("code").GetString());
        Assert.Empty(photos.Objects);
        Assert.False(await factory.QueryAsync(db => db.Set<CitizenReport>().IgnoreQueryFilters().AnyAsync(r => r.PoleId == pole)));
    }

    private sealed class RejectionLogger : ILogger<ExceptionHandlingMiddleware>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    [Fact]
    public async Task A_photo_over_the_pixel_cap_is_refused_from_its_header_and_nothing_is_written()
    {
        await using var strict = Host(("Citizen:PhotoMaxPixels", "10000"));
        var (pole, code) = await PoleWithCodeAsync();

        var response = await Submit(strict.CreateClient(), code, "lamp_out", photos: [PhotoStore.Jpeg()]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = (await Read(response)).GetProperty("error");
        Assert.Equal(ErrorCodes.ValidationFailed, error.GetProperty("code").GetString());
        Assert.Equal(10000, error.GetProperty("details").GetProperty("max_pixels").GetInt64());
        Assert.Equal(0, await factory.QueryAsync(db => db.Set<CitizenReport>().IgnoreQueryFilters().CountAsync(r => r.PoleId == pole)));
    }

    [Fact]
    public async Task A_valid_png_is_still_415_for_citizen_photos()
    {
        var (_, code) = await PoleWithCodeAsync();

        using var image = new Image<Rgba32>(16, 16);
        using var png = new MemoryStream();
        image.SaveAsPng(png);
        var response = await Submit(host.CreateClient(), code, "lamp_out", photos: [png.ToArray()]);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(ErrorCodes.UnsupportedImageFormat, (await Read(response)).GetProperty("error").GetProperty("code").GetString());
        Assert.Empty(photos.Objects);
    }

    /// <summary>Whoever holds a code cannot use up its allowance to silence everyone else: past it, the text still goes in (review P1 #5).</summary>
    [Fact]
    public async Task Past_the_codes_photo_allowance_the_text_is_kept_and_the_photos_dropped()
    {
        await using var tight = Host(("Citizen:PhotosPerCodePerNight", "1"));
        var (pole, code) = await PoleWithCodeAsync();
        var anonymous = tight.CreateClient();

        Assert.Equal(1, (await Read(await Submit(anonymous, code, "lamp_out", photos: [PhotoStore.Jpeg(10)]))).GetProperty("photos_kept").GetInt32());
        var second = await Submit(anonymous, code, "lamp_out", description: "still dark", photos: [PhotoStore.Jpeg(20)]);

        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(0, (await Read(second)).GetProperty("photos_kept").GetInt32());
        var dropped = await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(s => s.PoleId == pole && s.Description == "still dark"));
        Assert.Equal(PhotosDroppedReason.OverQuota, dropped.PhotosDropped);
    }

    [Fact]
    public async Task A_position_far_from_the_pole_is_flagged_not_refused()
    {
        var (pole, code) = await PoleWithCodeAsync();

        var response = await Submit(host.CreateClient(), code, "other", lat: 10.0, lng: 106.0);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters().Where(s => s.PoleId == pole).Select(s => s.FarFromPole).SingleAsync()));
    }

    [Fact]
    public async Task Bad_fields_are_400_naming_the_field()
    {
        var (_, code) = await PoleWithCodeAsync();
        var anonymous = host.CreateClient();

        foreach (var (response, field) in new[]
        {
            (await Submit(anonymous, code, "on_fire"), "kind"),
            (await Submit(anonymous, code, "lamp_out", lat: 11.3), "lat"),
            (await Submit(anonymous, code, "lamp_out", description: new string('x', 1001)), "description"),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            // Enum values follow the repo-wide WireEnum shape ({<name>: value, allowed: […]}); the others name a "field".
            var details = (await Read(response)).GetProperty("error").GetProperty("details");
            Assert.True(details.TryGetProperty(field, out _)
                || (details.TryGetProperty("field", out var named) && named.GetString() == field), details.GetRawText());
        }
    }

    /// <summary>
    /// The limiter partitions by client address. From an UNTRUSTED peer, <c>X-Forwarded-For</c> is ignored, so changing it does not
    /// buy a fresh bucket; from a configured proxy it is honoured, so two citizens behind it do not share one (D-8).
    /// </summary>
    [Fact]
    public async Task Forwarded_addresses_count_only_from_a_trusted_proxy()
    {
        await using var limited = Host(("RateLimits:PublicLookup:PermitLimit", "2"), ("ForwardedHeaders:KnownProxies:0", "10.0.0.1"));

        var untrusted = await LookupsFrom(limited, peer: "10.0.0.9", forwarded: ["1.1.1.1", "2.2.2.2", "3.3.3.3"]);
        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], untrusted);

        var trusted = await LookupsFrom(limited, peer: "10.0.0.1", forwarded: ["4.4.4.4", "5.5.5.5", "6.6.6.6"]);
        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound], trusted);
    }

    /// <summary>
    /// With NO proxy configured, ASP.NET Core would trust every peer if the middleware ran (empty lists = no check) — so it must not
    /// run at all: a changing <c>X-Forwarded-For</c> buys no fresh bucket, from loopback or anywhere (Codex review P2b, P1).
    /// </summary>
    [Fact]
    public async Task With_no_proxy_configured_a_forwarded_address_is_ignored_from_every_peer()
    {
        await using var limited = Host(("RateLimits:PublicLookup:PermitLimit", "2"));

        foreach (var peer in new[] { "127.0.0.1", "10.0.0.9" })
        {
            var codes = await LookupsFrom(limited, peer, forwarded: ["7.7.7.1", "7.7.7.2", "7.7.7.3"]);
            Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], codes);
        }
    }

    /// <summary>A code revoked while a send is cleaning its photos files nothing — revoke and file share the pole lock (review P2b #4).</summary>
    [Fact]
    public async Task A_code_revoked_while_the_photos_are_being_cleaned_files_nothing()
    {
        var gate = new GatedSanitizer();
        await using var gated = Host(services => services.Replace(ServiceDescriptor.Singleton<IImageSanitizer>(gate)));
        var (pole, code) = await PoleWithCodeAsync();

        var send = Submit(gated.CreateClient(), code, "lamp_out", photos: [PhotoStore.Jpeg()]);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var manager = await factory.ManagerClientAsync();
        var qrId = (await Read(await manager.GetAsync($"/api/v1/qr-codes?pole_id={pole}&active=true"))).GetProperty("items")[0].GetProperty("qr_id").GetString();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync($"/api/v1/qr-codes/{qrId}/revoke", null)).StatusCode);
        gate.Release.SetResult();

        var response = await send;
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters().CountAsync(s => s.PoleId == pole)));
        Assert.DoesNotContain(photos.Objects.Keys, key => key.Item1 == StorageBucket.Citizen);
    }

    /// <summary>A slow send (photos) can land after a fast one (text) opened the item: it joins it, never a 500 (review P2b #5).</summary>
    [Fact]
    public async Task A_slow_send_that_lands_after_a_fast_one_joins_the_item()
    {
        var gate = new GatedSanitizer();
        await using var gated = Host(services => services.Replace(ServiceDescriptor.Singleton<IImageSanitizer>(gate)));
        var (pole, code) = await PoleWithCodeAsync();
        var client = gated.CreateClient();

        var slow = Submit(client, code, "lamp_out", photos: [PhotoStore.Jpeg()]);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.Accepted, (await Submit(client, code, "lamp_dim", description: "fast")).StatusCode);
        gate.Release.SetResult();

        Assert.Equal(HttpStatusCode.Accepted, (await slow).StatusCode);
        var report = await factory.QueryAsync(db => db.Set<CitizenReport>().IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.PoleId == pole));
        Assert.True(report.LastSubmittedAt >= report.CreatedAt);
        Assert.Equal(2, await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters().CountAsync(s => s.ReportId == report.ReportId)));
    }

    [Fact]
    public async Task Past_the_nights_byte_budget_the_text_is_kept_and_no_object_is_written()
    {
        await using var broke = Host(("Citizen:PhotoBudgetBytesPerNight", "1"));
        var (pole, code) = await PoleWithCodeAsync();

        var response = await Submit(broke.CreateClient(), code, "lamp_out", description: "no room", photos: [PhotoStore.Jpeg()]);

        Assert.Equal(0, (await Read(response)).GetProperty("photos_kept").GetInt32());
        Assert.Equal(PhotosDroppedReason.OverBudget, await factory.QueryAsync(db => db.Set<CitizenSubmission>().IgnoreQueryFilters()
            .Where(s => s.PoleId == pole).Select(s => s.PhotosDropped).SingleAsync()));
        Assert.DoesNotContain(photos.Objects.Keys, key => key.Item1 == StorageBucket.Citizen);
    }

    /// <summary>Two sends racing for the last photo slot: one keeps it, the other keeps its text — and leaves no stored object (review P2b #7).</summary>
    [Fact]
    public async Task Racing_sends_for_the_last_photo_slot_leave_no_orphaned_object()
    {
        await using var tight = Host(("Citizen:PhotosPerCodePerNight", "1"));
        var (pole, code) = await PoleWithCodeAsync();
        var client = tight.CreateClient();

        var responses = await Task.WhenAll(
            Submit(client, code, "lamp_out", photos: [PhotoStore.Jpeg(30)]),
            Submit(client, code, "lamp_out", photos: [PhotoStore.Jpeg(40)]));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        var rows = await factory.QueryAsync(db => db.Set<CitizenPhoto>().AsNoTracking()
            .Join(db.Set<CitizenSubmission>().IgnoreQueryFilters(), p => p.SubmissionId, s => s.SubmissionId, (p, s) => s.PoleId)
            .CountAsync(id => id == pole));
        Assert.Equal(1, rows);
        Assert.Equal(2, photos.Objects.Keys.Count(key => key.Item1 == StorageBucket.Citizen));
    }

    [Fact]
    public async Task A_resend_with_a_different_photo_is_409()
    {
        var (_, code) = await PoleWithCodeAsync();
        var client = host.CreateClient();
        var key = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Accepted, (await Submit(client, code, "lamp_out", key: key, photos: [PhotoStore.Jpeg(50)])).StatusCode);
        var changed = await Submit(client, code, "lamp_out", key: key, photos: [PhotoStore.Jpeg(60)]);

        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
    }

    [Fact]
    public void More_than_three_photos_is_refused_at_startup_because_the_schema_holds_three()
    {
        new LuxMap.Modules.Citizen.CitizenOptions { MaxPhotos = 3 }.Validate();
        Assert.Throws<InvalidOperationException>(() => new LuxMap.Modules.Citizen.CitizenOptions { MaxPhotos = 4 }.Validate());
    }

    /// <summary>A send's report and code are on its own pole and commune — enforced by the database, not only by the service (review P2b #8).</summary>
    [Fact]
    public async Task A_sends_report_and_code_are_held_to_its_pole_and_commune_by_composite_keys()
    {
        var keys = await factory.QueryAsync(db => db.Database.SqlQueryRaw<string>("""
            SELECT conname || ':' || array_length(conkey, 1)::text || ':' || confdeltype::text AS "Value"
            FROM pg_constraint WHERE conrelid = 'citizen_submission'::regclass AND contype = 'f'
            """).ToListAsync());

        // Postgres cuts identifiers at 63 characters, so the report key's full EF name does not survive: match its start.
        Assert.Contains(keys, key => key.StartsWith("fk_citizen_submission_citizen_report_report_id_pole_id", StringComparison.Ordinal) && key.EndsWith(":3:r", StringComparison.Ordinal));
        Assert.Contains("fk_citizen_submission_qr_code_qr_id_pole_id_commune_id:3:r", keys);
    }

    // ---- helpers ----------------------------------------------------------------------------------------

    /// <summary>The real sanitizer, held at its door until the test says go — where a send is slow.</summary>
    private sealed class GatedSanitizer : IImageSanitizer
    {
        private readonly LuxMap.Infrastructure.Storage.JpegSanitizer inner = new(2, 8);

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<byte[]> SanitizeJpegAsync(Stream content, ImageLimits limits, CancellationToken cancellationToken = default,
            AllowedImageFormats allowedFormats = AllowedImageFormats.JpegOnly)
        {
            Entered.TrySetResult();
            await Release.Task;
            return await inner.SanitizeJpegAsync(content, limits, cancellationToken, allowedFormats);
        }
    }

    private WebApplicationFactory<Program> Host(params (string Key, string Value)[] settings) => Host(null, settings);

    private WebApplicationFactory<Program> Host(Action<IServiceCollection>? configure, params (string Key, string Value)[] settings)
        => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimits:PublicLookup:PermitLimit", "10000");
            builder.UseSetting("RateLimits:PublicReport:PermitLimit", "10000");
            foreach (var (key, value) in settings) builder.UseSetting(key, value);
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IObjectStore>(photos));
                services.AddSingleton<IStartupFilter, TestPeerAddress>();
                configure?.Invoke(services);
            });
        });

    private static async Task<HttpStatusCode[]> LookupsFrom(WebApplicationFactory<Program> limited, string peer, string[] forwarded)
    {
        var client = limited.CreateClient();
        var codes = new List<HttpStatusCode>();
        foreach (var address in forwarded)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Lookup) { Content = JsonContent.Create(new { code = "x" }) };
            request.Headers.Add(TestPeerAddress.Header, peer);
            request.Headers.Add("X-Forwarded-For", address);
            codes.Add((await client.SendAsync(request)).StatusCode);
        }

        return [.. codes];
    }

    /// <summary>
    /// POLE-DELETE-QR: deleting a pole takes its codes, but what a citizen SENT through a code is held by
    /// <c>citizen_submission</c> with RESTRICT — so the delete is refused, and the code removed earlier in the same
    /// transaction comes back with the rollback.
    /// </summary>
    [Fact]
    public async Task A_pole_a_citizen_reported_through_is_not_deleted_and_keeps_its_code()
    {
        var (pole, code) = await PoleWithCodeAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await Submit(host.CreateClient(), code, "lamp_out")).StatusCode);

        var response = await (await factory.ManagerClientAsync()).DeleteAsync($"/api/v1/assets/poles/{pole}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = (await Read(response)).GetProperty("error");
        Assert.Equal(ErrorCodes.AssetInUse, error.GetProperty("code").GetString());
        Assert.StartsWith("fk_citizen_submission_", error.GetProperty("details").GetProperty("constraint").GetString(), StringComparison.Ordinal);
        Assert.True(await factory.QueryAsync(db => db.Set<Pole>().IgnoreQueryFilters().AnyAsync(p => p.PoleId == pole)));
        Assert.True(await factory.QueryAsync(db => db.Set<QrCode>().IgnoreQueryFilters().AnyAsync(qr => qr.PoleId == pole && qr.RevokedAt == null)));
    }

    private async Task<(string Pole, string Code)> PoleWithCodeAsync(string? externalRef = null, string? note = null)
    {
        var pole = await factory.QueryAsync(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var road = new RoadSegment
            {
                CommuneId = factory.CommuneId, SegmentName = "Citizen road", RoadClass = RoadClass.InterVillage, DataSource = DataSource.Field,
                Geom = new LineString([new Coordinate(107.5, 11.4), new Coordinate(107.51, 11.41)]) { SRID = 4326 }, LengthM = 100,
            };
            db.Add(road);
            await db.SaveChangesAsync();
            var planted = new Pole
            {
                CommuneId = factory.CommuneId, SegmentId = road.SegmentId, DataSource = DataSource.Field, ExternalRef = externalRef, Note = note,
                Geom = new Point(107.505, 11.405) { SRID = 4326 },
            };
            db.Add(planted);
            await db.SaveChangesAsync();
            return planted.PoleId;
        });
        var issued = await Read(await (await factory.ManagerClientAsync()).PostAsJsonAsync("/api/v1/qr-codes", new { pole_id = pole }));
        return (pole, issued.GetProperty("code").GetString()!);
    }

    private static async Task<HttpResponseMessage> Submit(
        HttpClient client, string code, string kind, Guid? key = null, string? description = null,
        double? lat = null, double? lng = null, byte[][]? photos = null, (string Field, string Value)[]? metadata = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(code), "code" },
            { new StringContent(kind), "kind" },
            { new StringContent((key ?? Guid.NewGuid()).ToString()), "client_op_id" },
        };
        if (description is not null) form.Add(new StringContent(description), "description");
        if (lat is { } la) form.Add(new StringContent(la.ToString(System.Globalization.CultureInfo.InvariantCulture)), "lat");
        if (lng is { } ln) form.Add(new StringContent(ln.ToString(System.Globalization.CultureInfo.InvariantCulture)), "lng");
        foreach (var (field, value) in metadata ?? []) form.Add(new StringContent(value), field);
        foreach (var (photo, index) in (photos ?? []).Select((p, i) => (p, i)))
        {
            form.Add(new ByteArrayContent(photo), "photos", $"photo{index}.jpg");
        }

        return await client.PostAsync(Reports, form);
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    /// <summary>A JPEG carrying EXIF with a GPS position — what a phone camera writes.</summary>
    private static byte[] Exif()
    {
        using var image = new Image<Rgb24>(320, 240);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestPhone");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(11, 1), new Rational(24, 1), new Rational(0, 1)]);
        image.Metadata.ExifProfile = exif;
        using var output = new MemoryStream();
        image.SaveAsJpeg(output);
        var bytes = output.ToArray();
        using var check = Image.Load(bytes);
        Assert.NotNull(check.Metadata.ExifProfile);
        return bytes;
    }
}
