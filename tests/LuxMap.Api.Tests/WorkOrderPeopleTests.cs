using System.Text.Json;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.AspNetCore.Identity;

namespace LuxMap.Api.Tests;

/// <summary>Drift WO-PEOPLE: the people on a work order — creator, assignee and the manager who verified it — carry their names.</summary>
public partial class WorkOrderTests
{
    /// <summary>A second manager of <c>home</c>; teardown removes it with the other accounts.</summary>
    private async Task AddManager(string key, string fullName)
    {
        var user = new AppUser
        {
            Username = "wo" + Guid.NewGuid().ToString("N"), Email = Guid.NewGuid() + "@example.invalid", FullName = fullName,
            PasswordHash = "", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow, Role = UserRole.Manager,
        };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, factory.AccountPassword);
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            db.Add(user);
            await db.SaveChangesAsync();
            users[key] = user;
            db.Add(new AppUserCommune { UserId = user.UserId, CommuneId = home });
            return await db.SaveChangesAsync();
        });
        var client = factory.CreateClient();
        var token = await (await client.PostLoginAsync(user.Username, factory.AccountPassword)).ReadTokensAsync();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        clients[key] = client;
    }

    private async Task<JsonElement> ListedOrder(string who, string id)
        => (await Send(who, "GET", $"?commune_id={home}&page_size=200", null, 200)).GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("work_order_id").GetString() == id);

    private static void AssertPerson(JsonElement order, string field, string? userId, string? fullName)
    {
        // GetProperty, not TryGetProperty: a null value is still a key the client can read.
        Assert.Equal(userId, order.GetProperty(field).GetString());
        Assert.Equal(fullName, order.GetProperty(field + "_name").GetString());
    }

    [Fact]
    public async Task The_verifier_is_the_manager_who_verified_not_the_one_who_created_the_order()
    {
        await AddManager("verifier", "Quản lý thẩm duyệt");
        var id = await Create(assigned: users["a"].UserId);
        await Send("a", "POST", "/" + id + "/start", new { }, 200);
        await Send("a", "POST", "/" + id + "/complete", new { report_note = "The road was inspected" }, 200);

        foreach (var order in new[] { await ListedOrder("superior", id), await Send("superior", "GET", "/" + id, null, 200) })
        {
            AssertPerson(order, "assigned_to", users["a"].UserId, "a");
            AssertPerson(order, "created_by", users["manager"].UserId, "manager");
            AssertPerson(order, "verified_by", null, null); // done, waiting for a decision
        }

        // The response of the verify itself already names the verifier.
        AssertPerson(await Send("verifier", "POST", "/" + id + "/verify", new { }, 200),
            "verified_by", users["verifier"].UserId, "Quản lý thẩm duyệt");
        // Another manager can still act on the order afterwards (a pole photo decision is audited on it): that is not the verification.
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            db.Add(new AuditEvent
            {
                OccurredAt = DateTime.UtcNow, ActorKind = AuditActorKind.User, ActorUserId = users["manager"].UserId, ActorRole = UserRole.Manager,
                CommuneId = home, EntityType = AuditEntityType.WorkOrder, EntityId = id, Action = AuditAction.Applied,
                AfterState = "{}", CorrelationId = Guid.NewGuid().ToString(),
            });
            return await db.SaveChangesAsync();
        });
        foreach (var who in new[] { "superior", "manager", "a" })
        foreach (var order in new[] { await ListedOrder(who, id), await Send(who, "GET", "/" + id, null, 200) })
        {
            AssertPerson(order, "assigned_to", users["a"].UserId, "a");
            AssertPerson(order, "created_by", users["manager"].UserId, "manager");
            AssertPerson(order, "verified_by", users["verifier"].UserId, "Quản lý thẩm duyệt");
        }
    }

    [Fact]
    public async Task Each_listed_order_names_its_own_people_and_nobody_stands_in_for_a_missing_one()
    {
        await AddManager("verifier", "Quản lý thẩm duyệt");
        var open = await Create();
        var verified = new Dictionary<string, string>();
        foreach (var (manager, engineer) in new[] { ("verifier", "a"), ("manager", "b") })
        {
            var id = await Create(assigned: users[engineer].UserId);
            await Send(engineer, "POST", "/" + id + "/start", new { }, 200);
            await Send(engineer, "POST", "/" + id + "/complete", new { report_note = "The road was inspected" }, 200);
            await Send(manager, "POST", "/" + id + "/verify", new { }, 200);
            verified[id] = manager;
        }
        // Planted as verified, as the mock set does: no verified event, so nobody is known to have verified it.
        var planted = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var now = DateTime.UtcNow.Date;
            var order = new WorkOrder
            {
                CommuneId = home, Title = "Planted", CreatedBy = users["manager"].UserId, TaskKind = TaskKind.Inspection, SegmentId = segment,
                WoStatus = WorkOrderStatus.Verified, AssignedTo = users["a"].UserId, AssignedAt = now, StartedAt = now, CompletedAt = now,
                ClosedAt = now, ReportNote = "Planted report", CreatedAt = now, UpdatedAt = now,
            };
            db.Add(order);
            await db.SaveChangesAsync();
            return order.WorkOrderId;
        });

        foreach (var order in new[] { await ListedOrder("superior", open), await Send("superior", "GET", "/" + open, null, 200) })
        {
            AssertPerson(order, "assigned_to", null, null);
            AssertPerson(order, "verified_by", null, null);
        }
        foreach (var order in new[] { await ListedOrder("superior", planted), await Send("superior", "GET", "/" + planted, null, 200) })
        {
            AssertPerson(order, "created_by", users["manager"].UserId, "manager");
            AssertPerson(order, "verified_by", null, null);
        }
        foreach (var (id, manager) in verified)
            AssertPerson(await ListedOrder("superior", id), "verified_by", users[manager].UserId, users[manager].FullName);
    }

    [Fact]
    public async Task The_agenda_names_the_people_on_its_orders()
    {
        var id = await Create(assigned: users["a"].UserId);

        var order = Groups(await AgendaOf("a")).SelectMany(x => x.GetProperty("work_orders").EnumerateArray())
            .Single(x => x.GetProperty("work_order_id").GetString() == id);

        AssertPerson(order, "assigned_to", users["a"].UserId, "a");
        AssertPerson(order, "created_by", users["manager"].UserId, "manager");
        AssertPerson(order, "verified_by", null, null);
    }
}
