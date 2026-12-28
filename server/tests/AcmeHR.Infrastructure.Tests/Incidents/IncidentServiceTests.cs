using AcmeHR.Application.Incidents;
using AcmeHR.Application.Notifications;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Incidents;
using AcmeHR.Infrastructure.Notifications;
using Moq;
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

    [Fact]
    public async Task Submit_AlertsAreNotTiedToTheReportersConnection()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var notifications = new Mock<INotificationService>();
        var service = new IncidentService(dbContext, notifications.Object);
        using var request = new CancellationTokenSource();

        await service.SubmitAsync(reporter.Id, ValidRequest(IncidentSeverity.Critical), request.Token);

        notifications.Verify(n => n.CreateForManyAsync(
            It.IsAny<IEnumerable<Guid>>(), It.IsAny<string>(), It.IsAny<string?>(),
            It.Is<CancellationToken>(token => !token.CanBeCanceled)), Times.Once);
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
