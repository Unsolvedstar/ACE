using AcmeHR.Application.Incidents;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Incidents;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Incidents;

public class IncidentServiceTests
{
    private static SubmitIncidentReportRequest ValidRequest(IncidentSeverity severity = IncidentSeverity.Medium) =>
        new("Conveyor jam", "Hand caught in the guard.", severity, "Shaft 3", DateTime.UtcNow.AddHours(-1));

    [Fact]
    public async Task Submit_Succeeds_AndStartsAsReported()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));

        var result = await service.SubmitAsync(employee.Id, ValidRequest());

        Assert.True(result.Succeeded);
        Assert.Equal(IncidentStatus.Reported, result.Value!.Status);
        Assert.Equal(employee.Id, result.Value.EmployeeId);
    }

    [Theory]
    [InlineData(IncidentSeverity.High)]
    [InlineData(IncidentSeverity.Critical)]
    public async Task Submit_SeriousIncident_AlertsSafetyOfficersHRAndTheReportersLineManager(IncidentSeverity severity)
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var lineManager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        reporter.ManagerId = lineManager.Id;

        var colleague = dbContext.AddEmployee(EmployeeRole.Employee);
        var anotherTeamsManager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var formerSafetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        formerSafetyOfficer.IsActive = false;
        dbContext.SaveChanges();

        var notifications = new NotificationService(dbContext);
        var service = new IncidentService(dbContext, notifications);

        await service.SubmitAsync(reporter.Id, ValidRequest(severity));

        foreach (var recipient in new[] { safetyOfficer, hr, lineManager })
        {
            var alert = Assert.Single(await notifications.GetMineAsync(recipient.Id));
            Assert.Contains(severity.ToString(), alert.Message);
            Assert.Contains("Conveyor jam", alert.Message);
            Assert.Contains("Shaft 3", alert.Message);
            Assert.Contains(reporter.FullName, alert.Message);
        }

        // The line manager can't open the review queue, so there is nothing to link them to.
        Assert.Equal("/incidents", (await notifications.GetMineAsync(safetyOfficer.Id))[0].Link);
        Assert.Null((await notifications.GetMineAsync(lineManager.Id))[0].Link);

        foreach (var bystander in new[] { reporter, colleague, anotherTeamsManager, formerSafetyOfficer })
        {
            Assert.Empty(await notifications.GetMineAsync(bystander.Id));
        }
    }

    [Theory]
    [InlineData(IncidentSeverity.Low)]
    [InlineData(IncidentSeverity.Medium)]
    public async Task Submit_LessSeriousIncident_AlertsOnlySafetyOfficers(IncidentSeverity severity)
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var lineManager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        reporter.ManagerId = lineManager.Id;
        dbContext.SaveChanges();
        var notifications = new NotificationService(dbContext);
        var service = new IncidentService(dbContext, notifications);

        await service.SubmitAsync(reporter.Id, ValidRequest(severity));

        Assert.Single(await notifications.GetMineAsync(safetyOfficer.Id));
        Assert.Empty(await notifications.GetMineAsync(hr.Id));
        Assert.Empty(await notifications.GetMineAsync(lineManager.Id));
    }

    [Fact]
    public async Task Submit_NobodyIsAlertedTwiceOrAboutTheirOwnReport()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var managerWhoIsAlsoHR = dbContext.AddEmployee(EmployeeRole.HR);
        reporter.ManagerId = managerWhoIsAlsoHR.Id;
        dbContext.SaveChanges();
        var notifications = new NotificationService(dbContext);
        var service = new IncidentService(dbContext, notifications);

        await service.SubmitAsync(reporter.Id, ValidRequest(IncidentSeverity.Critical));

        Assert.Empty(await notifications.GetMineAsync(reporter.Id));
        Assert.Single(await notifications.GetMineAsync(managerWhoIsAlsoHR.Id));
    }

    [Fact]
    public async Task Submit_LongestAllowedText_AlertStillFitsTheNotificationColumn()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        reporter.FirstName = new string('F', 100);
        reporter.LastName = new string('L', 100);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        dbContext.SaveChanges();
        var notifications = new NotificationService(dbContext);
        var service = new IncidentService(dbContext, notifications);

        // Emoji take two characters each, so somewhere in here a plain cut would split one in half.
        foreach (var padding in new[] { "", "x" })
        {
            await service.SubmitAsync(reporter.Id, new SubmitIncidentReportRequest(
                new string('T', 200), "Details", IncidentSeverity.Critical,
                padding + string.Concat(Enumerable.Repeat("⚠️🔥", 40)), DateTime.UtcNow));
        }

        var strictUtf8 = new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true);
        var alerts = await notifications.GetMineAsync(safetyOfficer.Id);
        Assert.Equal(2, alerts.Count);
        Assert.All(alerts, alert =>
        {
            Assert.InRange(alert.Message.Length, 1, 500);
            strictUtf8.GetBytes(alert.Message); // throws on half a character, as PostgreSQL's driver would
        });
    }

    // Runs something at the moment that changes are about to be saved.
    private sealed class WhenSaving(Func<Task> action) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await action();
            return result;
        }
    }

    // A reporter and the three people who hear about a serious incident, in a database that can be
    // opened more than once, as it is by separate requests.
    private sealed class IncidentScene
    {
        private readonly string _databaseName = Guid.NewGuid().ToString();

        public Guid ReporterId { get; }
        public IReadOnlyList<Guid> RecipientIds { get; }

        public IncidentScene()
        {
            using var dbContext = Open();
            var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
            var recipients = new[] { EmployeeRole.SafetyOfficer, EmployeeRole.HR, EmployeeRole.LineManager }
                .Select(role => dbContext.AddEmployee(role)).ToList();
            reporter.ManagerId = recipients[2].Id;
            dbContext.SaveChanges();

            ReporterId = reporter.Id;
            RecipientIds = recipients.Select(e => e.Id).ToList();
        }

        public ApplicationDbContext Open(params IInterceptor[] interceptors) =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_databaseName)
                .AddInterceptors(interceptors)
                .Options);

        public async Task AssertReportedAndAlertedOnceAsync()
        {
            using var dbContext = Open();
            Assert.Single(dbContext.IncidentReports);
            foreach (var recipientId in RecipientIds)
            {
                Assert.Single(await new NotificationService(dbContext).GetMineAsync(recipientId));
            }
        }
    }

    private static IncidentService ServiceFor(ApplicationDbContext dbContext) =>
        new(dbContext, new NotificationService(dbContext));

    [Fact]
    public async Task Submit_TheSameReportAgain_ReturnsTheFirstOneAsItNowStands()
    {
        var scene = new IncidentScene();
        var request = ValidRequest(IncidentSeverity.Critical);
        using var dbContext = scene.Open();
        var service = ServiceFor(dbContext);

        var first = await service.SubmitAsync(scene.ReporterId, request);
        await scene.AssertReportedAndAlertedOnceAsync();
        await service.UpdateStatusAsync(first.Value!.Id, scene.RecipientIds[0],
            new UpdateIncidentStatusRequest(IncidentStatus.UnderInvestigation, "On my way."));

        var again = await service.SubmitAsync(scene.ReporterId, request);

        Assert.True(again.Succeeded);
        Assert.Equal(first.Value.Id, again.Value!.Id);
        Assert.Equal(IncidentStatus.UnderInvestigation, again.Value.Status);
        Assert.Equal("On my way.", Assert.Single(again.Value.ReviewHistory).Notes);
        await scene.AssertReportedAndAlertedOnceAsync();
    }

    [Fact]
    public async Task Submit_ReportsThatDifferInAnyWay_AreAllKept()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var colleague = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = ServiceFor(dbContext);
        var report = ValidRequest();

        await service.SubmitAsync(reporter.Id, report);
        await service.SubmitAsync(colleague.Id, report);
        await service.SubmitAsync(reporter.Id, report with { Title = "Conveyor jam again" });
        await service.SubmitAsync(reporter.Id, report with { Description = "Hand caught in the guard!" });
        await service.SubmitAsync(reporter.Id, report with { Severity = IncidentSeverity.High });
        await service.SubmitAsync(reporter.Id, report with { Location = "Shaft 4" });
        await service.SubmitAsync(reporter.Id, report with { OccurredAtUtc = report.OccurredAtUtc.AddMinutes(1) });

        Assert.Equal(7, dbContext.IncidentReports.Count());
    }

    // There is only one save now. The second and third are here in case it's ever split up again.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Submit_IfTheServerStopsPartWay_SendingItAgainStillAlertsEveryone(int failingSave)
    {
        var scene = new IncidentScene();
        var request = ValidRequest(IncidentSeverity.Critical);
        var saves = 0;
        var serverStops = new WhenSaving(() =>
            ++saves == failingSave ? throw new DbUpdateException("The server stopped.") : Task.CompletedTask);

        using (var dbContext = scene.Open(serverStops))
        {
            var failure = await Record.ExceptionAsync(() => ServiceFor(dbContext).SubmitAsync(scene.ReporterId, request));

            // The phone deletes its copy as soon as it hears that the report was saved.
            Assert.Equal(saves >= failingSave, failure is not null);
        }

        using (var dbContext = scene.Open())
        {
            Assert.True((await ServiceFor(dbContext).SubmitAsync(scene.ReporterId, request)).Succeeded);
        }

        await scene.AssertReportedAndAlertedOnceAsync();
    }

    [Fact]
    public async Task Submit_TheSameReportTwiceAtTheSameMoment_KeepsOne()
    {
        var scene = new IncidentScene();
        var request = ValidRequest(IncidentSeverity.Critical);
        IncidentReportDto? saved = null;
        // Both find no earlier report. The other one is then saved first, so the database refuses this one.
        var otherIsFirst = new WhenSaving(async () =>
        {
            using var other = scene.Open();
            saved = (await ServiceFor(other).SubmitAsync(scene.ReporterId, request)).Value;
            throw new DbUpdateException("duplicate key value violates unique constraint \"PK_IncidentReports\"");
        });

        using var dbContext = scene.Open(otherIsFirst);
        var result = await ServiceFor(dbContext).SubmitAsync(scene.ReporterId, request);

        Assert.True(result.Succeeded);
        Assert.Equal((saved!.Id, saved.CreatedAtUtc), (result.Value!.Id, result.Value.CreatedAtUtc));
        await scene.AssertReportedAndAlertedOnceAsync();
    }

    [Fact]
    public async Task Submit_WhenTheReporterLosesSignal_StillSavesTheReportAndItsAlerts()
    {
        var scene = new IncidentScene();
        using var connection = new CancellationTokenSource();
        using var dbContext = scene.Open(new WhenSaving(connection.CancelAsync));

        await ServiceFor(dbContext).SubmitAsync(scene.ReporterId, ValidRequest(IncidentSeverity.Critical), connection.Token);

        await scene.AssertReportedAndAlertedOnceAsync();
    }

    [Fact]
    public async Task GetMyIncidents_OnlyReturnsTheCallersOwnReports()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var otherEmployee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));

        await service.SubmitAsync(reporter.Id, ValidRequest());
        await service.SubmitAsync(otherEmployee.Id, ValidRequest());

        var mine = await service.GetMyIncidentsAsync(reporter.Id);

        var incident = Assert.Single(mine);
        Assert.Equal(reporter.Id, incident.EmployeeId);
    }

    [Fact]
    public async Task GetAllIncidents_OrdersOpenIncidentsBeforeClosedOnes()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var reviewer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));

        var closedOne = await service.SubmitAsync(reporter.Id, ValidRequest());
        await service.UpdateStatusAsync(closedOne.Value!.Id, reviewer.Id, new UpdateIncidentStatusRequest(IncidentStatus.Closed, "Resolved"));
        await service.SubmitAsync(reporter.Id, ValidRequest());

        var all = await service.GetAllIncidentsAsync();

        Assert.Equal(2, all.Count);
        Assert.Equal(IncidentStatus.Reported, all[0].Status);
        Assert.Equal(IncidentStatus.Closed, all[1].Status);
    }

    [Theory]
    [InlineData(IncidentStatus.UnderInvestigation)]
    [InlineData(IncidentStatus.Closed)]
    public async Task UpdateStatus_MovingForward_Succeeds(IncidentStatus newStatus)
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var reviewer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(reporter.Id, ValidRequest());

        var result = await service.UpdateStatusAsync(submitted.Value!.Id, reviewer.Id, new UpdateIncidentStatusRequest(newStatus, "Looking into it"));

        Assert.True(result.Succeeded);
        Assert.Equal(newStatus, result.Value!.Status);
        Assert.NotNull(result.Value.ReviewedAtUtc);
        Assert.Equal("Looking into it", result.Value.ReviewNotes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UpdateStatus_ClosedWithoutNotes_KeepsWhatTheInvestigationFound(string? closingNotes)
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var reviewer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(reporter.Id, ValidRequest());
        await service.UpdateStatusAsync(submitted.Value!.Id, reviewer.Id,
            new UpdateIncidentStatusRequest(IncidentStatus.UnderInvestigation, "Guard bolts had sheared."));

        var closed = await service.UpdateStatusAsync(submitted.Value.Id, reviewer.Id,
            new UpdateIncidentStatusRequest(IncidentStatus.Closed, closingNotes));

        Assert.True(closed.Succeeded);
        Assert.Equal("Guard bolts had sheared.", closed.Value!.ReviewNotes);
        Assert.Equal("Guard bolts had sheared.", closed.Value.ReviewHistory[0].Notes);
        Assert.Null(closed.Value.ReviewHistory[1].Notes);
    }

    [Fact]
    public async Task UpdateStatus_KeepsEveryStepWithWhoDidItAndWhatTheyWrote()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var investigator = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var closer = dbContext.AddEmployee(EmployeeRole.HR);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(reporter.Id, ValidRequest());
        Assert.Empty(submitted.Value!.ReviewHistory);

        await service.UpdateStatusAsync(submitted.Value.Id, investigator.Id,
            new UpdateIncidentStatusRequest(IncidentStatus.UnderInvestigation, "Guard bolts had sheared."));
        var closed = await service.UpdateStatusAsync(submitted.Value.Id, closer.Id,
            new UpdateIncidentStatusRequest(IncidentStatus.Closed, "New bolts fitted."));

        // The reviewer's response, the queue and the reporter's own list must all tell the same story.
        var inQueue = Assert.Single(await service.GetAllIncidentsAsync());
        var inMyReports = Assert.Single(await service.GetMyIncidentsAsync(reporter.Id));
        foreach (var incident in new[] { closed.Value!, inQueue, inMyReports })
        {
            Assert.Collection(incident.ReviewHistory,
                first =>
                {
                    Assert.Equal(IncidentStatus.UnderInvestigation, first.Status);
                    Assert.Equal(investigator.FullName, first.ReviewerName);
                    Assert.Equal("Guard bolts had sheared.", first.Notes);
                },
                second =>
                {
                    Assert.Equal(IncidentStatus.Closed, second.Status);
                    Assert.Equal(closer.FullName, second.ReviewerName);
                    Assert.Equal("New bolts fitted.", second.Notes);
                });
            Assert.Equal("New bolts fitted.", incident.ReviewNotes);
        }
    }

    [Fact]
    public async Task UpdateStatus_RepeatingCurrentStatus_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var reviewer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(reporter.Id, ValidRequest());

        var result = await service.UpdateStatusAsync(submitted.Value!.Id, reviewer.Id, new UpdateIncidentStatusRequest(IncidentStatus.Reported, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task UpdateStatus_MovingBackward_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var reviewer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new IncidentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(reporter.Id, ValidRequest());
        await service.UpdateStatusAsync(submitted.Value!.Id, reviewer.Id, new UpdateIncidentStatusRequest(IncidentStatus.Closed, null));

        var result = await service.UpdateStatusAsync(submitted.Value.Id, reviewer.Id, new UpdateIncidentStatusRequest(IncidentStatus.UnderInvestigation, null));

        Assert.False(result.Succeeded);
    }
}
