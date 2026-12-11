using LuxMap.Modules.Assets;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Identity;
using LuxMap.Modules.IOT;
using LuxMap.Modules.Notifications;
using LuxMap.Modules.Survey;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Update;

namespace LuxMap.Persistence.Tests;

public sealed class FixtureReplacementBatchTests
{
    private sealed class NoScope : ICommuneScopeAccessor { public CommuneScope Scope => CommuneScope.Empty; }

    [Fact]
    public void A_single_save_retires_the_old_fixture_before_inserting_its_replacement_and_linking_the_report()
    {
        using var db = new LuxMapDbContext(new DbContextOptionsBuilder<LuxMapDbContext>()
            .UseNpgsql("Host=localhost;Port=1;Database=unused", x => x.UseNetTopologySuite())
            .UseSnakeCaseNamingConvention().Options,
            new ModuleAssemblyCatalog([typeof(SurveyModule).Assembly, typeof(AssetsModule).Assembly,
                typeof(IdentityModule).Assembly, typeof(WorkOrdersModule).Assembly, typeof(FaultsModule).Assembly,
                typeof(IotModule).Assembly, typeof(NotificationsModule).Assembly]), new NoScope());
        var old = new Fixture { FixtureId = "FIX-10000", PoleId = "POLE-10000", CommuneId = "COM-001",
            LampWatt = 90, InstallDate = new DateOnly(2025, 1, 1) };
        db.Attach(old);
        var report = new WorkOrderFixtureChange { WorkOrderId = "WO-10000", PoleId = old.PoleId,
            CommuneId = old.CommuneId, OldFixtureId = old.FixtureId, Action = FixtureChangeAction.Replaced };
        db.Attach(report);
        old.RemovedDate = new DateOnly(2026, 12, 11);
        var fresh = new Fixture { FixtureId = "FIX-10001", PoleId = old.PoleId, CommuneId = old.CommuneId,
            LampWatt = 120, InstallDate = old.RemovedDate.Value };
        db.Add(fresh); report.NewFixtureId = fresh.FixtureId;
        db.ChangeTracker.DetectChanges();
        var adapter = db.GetService<IUpdateAdapterFactory>().Create();
        var commands = db.GetService<ICommandBatchPreparer>().BatchCommands(adapter.GetEntriesToSave(), adapter)
            .SelectMany(b => b.ModificationCommands).ToArray();
        // The partial unique index is immediate. INSERT before retirement would reject a valid replacement.
        var retire = Array.FindIndex(commands, c => c.TableName == "fixture" && c.EntityState == EntityState.Modified);
        var insert = Array.FindIndex(commands, c => c.TableName == "fixture" && c.EntityState == EntityState.Added);
        var link = Array.FindIndex(commands, c => c.TableName == "work_order_fixture_change");
        Assert.True(retire >= 0 && retire < insert && insert < link,
            string.Join(", ", commands.Select(c => c.TableName + ":" + c.EntityState)));
    }
}
