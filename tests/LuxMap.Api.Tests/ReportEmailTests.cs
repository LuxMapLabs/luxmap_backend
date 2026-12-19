using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Statistics;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class ReportEmailTests(AssetImportFixture fixture)
{
    private const string Path = "/api/v1/statistics/report-email";
    private static readonly byte[] Pdf = "%PDF-1.4\n%%EOF\n"u8.ToArray();

    [Fact]
    public async Task Superiors_are_scoped_and_one_failed_recipient_does_not_stop_delivery()
    {
        var mail = new MailRecorder();
        var tag = Guid.NewGuid().ToString("N");
        var contacts = await fixture.QueryAsync(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var entries = new[]
            {
                (Name: "A Failed", Home: true, Locked: false, Invited: false),
                (Name: "B Accepted", Home: true, Locked: false, Invited: false),
                (Name: "Other commune", Home: false, Locked: false, Invited: false),
                (Name: "Locked", Home: true, Locked: true, Invited: false),
                (Name: "Invited", Home: true, Locked: false, Invited: true),
            };
            var users = entries.Select((entry, i) => new AppUser
            {
                Username = $"report{tag}{i}", Email = $"report{tag}{i}@example.test",
                FullName = entry.Name, Role = UserRole.Superior, IsLocked = entry.Locked,
                PasswordSetAt = entry.Invited ? null : DateTime.UtcNow,
                PasswordHash = entry.Invited ? null : "smtp-test",
                PasswordAlgorithm = "pbkdf2-aspnetcore-v3",
            }).ToArray();
            db.AddRange(users);
            await db.SaveChangesAsync();
            db.AddRange(users.Select((user, i) => new AppUserCommune
            {
                UserId = user.UserId,
                CommuneId = entries[i].Home ? fixture.CommuneId : fixture.ForeignCommuneId,
            }));
            await db.SaveChangesAsync();
            return users;
        });
        try
        {
            mail.Fail = m => m.ToAddress == contacts[0].Email;
            using var factory = new LuxMapApiFactory();
            using var host = factory.WithWebHostBuilder(builder => Configure(builder, mail));
            using var signedIn = await fixture.ManagerClientAsync();
            using var client = CopyAuth(host.CreateClient(), signedIn);
            var manager = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
            var segment = await new LightingTestRig(fixture).NewSegmentAsync();
            using var form = Form("superiors", Pdf);
            form.Add(new StringContent(segment), "segment_id");
            form.Add(new StringContent("<b>Private note</b>"), "note");
            form.Add(new StringContent("2026-09-01"), "from");
            form.Add(new StringContent("2026-09-30"), "to");
            using var response = await client.PostAsync(Path, form);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(response.IsSuccessStatusCode, json.ToString());
            Assert.Equal(1, json.GetProperty("sent_count").GetInt32());
            Assert.Equal(1, json.GetProperty("failed_count").GetInt32());
            var output = json.GetProperty("recipients").EnumerateArray().ToArray();
            Assert.Equal(new[] { "A Failed", "B Accepted" }, output.Select(r => r.GetProperty("display_name").GetString()));
            Assert.Equal(new[] { "failed", "sent" }, output.Select(r => r.GetProperty("status").GetString()));
            Assert.All(mail.Messages, m => Assert.Contains("đêm 01/09/2026 đến đêm 30/09/2026", m.Body));
            Assert.DoesNotContain("@example.test", json.ToString());
            Assert.Equal(contacts.Take(2).Select(c => c.Email), mail.Messages.Select(m => m.ToAddress));
            var fileName = json.GetProperty("file_name").GetString();
            Assert.Matches($"^bao-cao-dashboard-{fixture.CommuneId}-[0-9]{{8}}-[0-9]{{4}}\\.pdf$", fileName!);
            foreach (var message in mail.Messages)
            {
                Assert.Equal(manager.GetProperty("email").GetString(), message.ReplyToAddress);
                Assert.Contains("lighting rig road", message.Subject);
                Assert.Contains("&lt;b&gt;Private note&lt;/b&gt;", message.HtmlBody);
                Assert.Contains("<b>Private note</b>", message.Body);
                var mime = SmtpEmailSender.ToMime(message, host.Services.GetRequiredService<EmailOptions>());
                Assert.Single(mime.To);
                Assert.Single(mime.ReplyTo);
                var attachment = Assert.IsType<MimePart>(Assert.Single(mime.Attachments));
                Assert.Equal(fileName, attachment.FileName);
                Assert.Equal("application/pdf", attachment.ContentType.MimeType);
                using var decoded = new MemoryStream();
                await Assert.IsAssignableFrom<IMimeContent>(attachment.Content).DecodeToAsync(decoded);
                Assert.Equal(Pdf, decoded.ToArray());
            }

            var correlation = response.Headers.GetValues("X-Correlation-Id").Single();
            var audit = await fixture.QueryAsync(db => db.Set<AuditEvent>().IgnoreQueryFilters().SingleAsync(a =>
                a.CorrelationId == correlation && a.EntityType == AuditEntityType.DashboardReport));
            Assert.Equal(fixture.CommuneId, audit.CommuneId);
            Assert.Equal(manager.GetProperty("user_id").GetString(), audit.ActorUserId);
            Assert.DoesNotContain("Private note", audit.AfterState);
            Assert.DoesNotContain("@", audit.AfterState);
            using var state = JsonDocument.Parse(audit.AfterState!);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), state.RootElement.GetProperty("sha256").GetString());
            Assert.Equal(contacts.Take(2).Select(c => c.UserId), state.RootElement.GetProperty("superior_user_ids")
                .EnumerateArray().Select(id => id.GetString()));
        }
        finally
        {
            await fixture.QueryAsync(async db =>
            {
                var ids = contacts.Select(u => u.UserId).ToArray();
                return await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM app_user WHERE user_id = ANY({ids})");
            });
        }
    }

    [Fact]
    public async Task Self_uses_the_current_full_name_and_account_limit_exposes_retry_after()
    {
        var mail = new MailRecorder();
        using var factory = new LuxMapApiFactory();
        using var host = factory.WithWebHostBuilder(builder => Configure(builder, mail, 1));
        using var signedIn = await fixture.ManagerClientAsync();
        using var otherSignedIn = await fixture.ForeignCommuneClientAsync();
        using var client = CopyAuth(host.CreateClient(), signedIn);
        using var other = CopyAuth(host.CreateClient(), otherSignedIn);
        client.DefaultRequestHeaders.Add("Origin", TestHostSettings.WebOrigin);
        var manager = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        using var first = await client.PostAsync(Path, Form("self", Pdf));
        var result = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(first.IsSuccessStatusCode, result.ToString());
        Assert.Equal(manager.GetProperty("full_name").GetString(),
            result.GetProperty("recipients")[0].GetProperty("display_name").GetString());
        Assert.Null(Assert.Single(mail.Messages).ReplyToAddress);
        Assert.Equal(manager.GetProperty("email").GetString(), mail.Messages[0].ToAddress);

        using var refused = await client.PostAsync(Path, Form("self", Pdf));
        await ErrorAsync(refused, HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        Assert.NotNull(refused.Headers.RetryAfter?.Delta);
        Assert.Contains("Retry-After", string.Join(",", refused.Headers.GetValues("Access-Control-Expose-Headers")));
        using var separateAccount = await other.PostAsync(Path, Form("self", Pdf));
        Assert.Equal(HttpStatusCode.OK, separateAccount.StatusCode);
    }

    [Fact]
    public async Task Rejects_invalid_inputs_and_reports_an_empty_recipient_list_or_smtp_failure()
    {
        var mail = new MailRecorder { Fail = _ => true };
        using var factory = new LuxMapApiFactory();
        using var host = factory.WithWebHostBuilder(builder => Configure(builder, mail, 20));
        using var signedIn = await fixture.ManagerClientAsync();
        using var client = CopyAuth(host.CreateClient(), signedIn);

        await ErrorAsync(await client.PostAsync(Path, Form("superiors", Pdf)), HttpStatusCode.Conflict, ErrorCodes.NoReportRecipient);
        await ErrorAsync(await client.PostAsync(Path, Form("custom", Pdf)), HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed, "target");
        await ErrorAsync(await client.PostAsync(Path, Form("self", null)), HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed, "file");
        await ErrorAsync(await client.PostAsync(Path, Form("self", [])), HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed, "file");
        await ErrorAsync(await client.PostAsync(Path, Form("self", Pdf, "text/plain")), HttpStatusCode.UnsupportedMediaType, ErrorCodes.UnsupportedMediaType);
        await ErrorAsync(await client.PostAsync(Path, Form("self", "not PDF"u8.ToArray())), HttpStatusCode.UnsupportedMediaType, ErrorCodes.UnsupportedMediaType);
        await ErrorAsync(await client.PostAsync(Path, Form("self", new byte[ReportEmailService.MaxPdfBytes + 1])),
            HttpStatusCode.RequestEntityTooLarge, ErrorCodes.ReportFileTooLarge, "file");
        await ErrorAsync(await client.PostAsync(Path, Form("self", new byte[ReportEmailService.MaxRequestBytes + 1])),
            HttpStatusCode.RequestEntityTooLarge, ErrorCodes.ReportFileTooLarge);
        using var invalidNote = Form("self", Pdf);
        invalidNote.Add(new StringContent(new string('x', 1001)), "note");
        await ErrorAsync(await client.PostAsync(Path, invalidNote), HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed, "note");
        using var customRecipients = Form("self", Pdf);
        customRecipients.Add(new StringContent("someone@example.test"), "recipients");
        await ErrorAsync(await client.PostAsync(Path, customRecipients), HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed, "recipients");
        using var unknown = Form("self", Pdf);
        unknown.Add(new StringContent("SEG-000000000"), "segment_id");
        await ErrorAsync(await client.PostAsync(Path, unknown), HttpStatusCode.NotFound, ErrorCodes.SegmentNotFound, "segment_id");
        var homeSegment = await new LightingTestRig(fixture).NewSegmentAsync();
        using var otherSignedIn = await fixture.ForeignCommuneClientAsync();
        using var other = CopyAuth(host.CreateClient(), otherSignedIn);
        using var foreign = Form("self", Pdf);
        foreign.Add(new StringContent(homeSegment), "segment_id");
        await ErrorAsync(await other.PostAsync(Path, foreign), HttpStatusCode.Forbidden, ErrorCodes.SegmentNotAccessible, "segment_id");
        Assert.Empty(mail.Messages);

        using var failure = await client.PostAsync(Path, Form("self", Pdf));
        var correlation = failure.Headers.GetValues("X-Correlation-Id").Single();
        await ErrorAsync(failure, HttpStatusCode.BadGateway, ErrorCodes.MailSendFailed);
        var audit = await fixture.QueryAsync(db => db.Set<AuditEvent>().IgnoreQueryFilters().SingleAsync(a =>
            a.CorrelationId == correlation && a.EntityType == AuditEntityType.DashboardReport));
        using var state = JsonDocument.Parse(audit.AfterState!);
        Assert.Equal(1, state.RootElement.GetProperty("failed_count").GetInt32());
    }

    private static void Configure(IWebHostBuilder builder, MailRecorder sender, int limit = 10)
        => builder.UseSetting("RateLimits:ReportMail:PermitLimit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ConfigureServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);
            });

    private static HttpClient CopyAuth(HttpClient client, HttpClient authorized)
    {
        client.DefaultRequestHeaders.Authorization = authorized.DefaultRequestHeaders.Authorization;
        return client;
    }

    private static MultipartFormDataContent Form(string target, byte[]? bytes, string type = "application/pdf")
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(target), "target");
        if (bytes is not null)
        {
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new MediaTypeHeaderValue(type);
            form.Add(part, "file", "client-file.pdf");
        }
        return form;
    }

    private static async Task ErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code, string? field = null)
    {
        using (response)
        {
            Assert.True(response.StatusCode == status, await response.Content.ReadAsStringAsync());
            var error = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
            Assert.Equal(code, error.GetProperty("code").GetString());
            if (field is not null)
                Assert.Equal(field, error.GetProperty("details").GetProperty("field").GetString());
        }
    }

    private sealed class MailRecorder : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];
        public Func<EmailMessage, bool> Fail { get; set; } = _ => false;

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Messages.Add(message);
            return Fail(message) ? Task.FromException(new InvalidOperationException("Mock SMTP failure")) : Task.CompletedTask;
        }
    }
}
