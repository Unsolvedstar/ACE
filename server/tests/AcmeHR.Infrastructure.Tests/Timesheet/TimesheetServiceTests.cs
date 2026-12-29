using AcmeHR.Application.Timesheet;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Persistence;
using AcmeHR.Infrastructure.Timesheet;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Timesheet;

public class TimesheetServiceTests
{
    private static TimesheetService CreateService(ApplicationDbContext dbContext) =>
        new(dbContext, new NotificationService(dbContext));

    [Fact]
    public async Task ClockIn_ThenClockOut_ProducesCorrectDuration()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);

        var clockIn = await service.ClockInAsync(employee.Id);
        Assert.True(clockIn.Succeeded);
        Assert.Null(clockIn.Value!.ClockOutUtc);

        var clockOut = await service.ClockOutAsync(employee.Id);
        Assert.True(clockOut.Succeeded);
        Assert.NotNull(clockOut.Value!.DurationHours);
    }

    [Fact]
    public async Task SubmitCorrection_NoTimesProvided_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;

        var result = await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, null, null, "Forgot to note actual time"));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SubmitCorrection_ForSomeoneElsesEntry_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var otherEmployee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;

        var result = await service.SubmitCorrectionAsync(
            otherEmployee.Id,
            new SubmitTimesheetCorrectionRequest(entry.Id, entry.ClockInUtc.AddHours(-1), null, "Not my entry"));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SubmitCorrection_DuplicatePending_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;

        await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, entry.ClockInUtc.AddHours(-1), null, "Started earlier"));
        var result = await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, entry.ClockInUtc.AddHours(-2), null, "Actually even earlier"));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task ReviewCorrection_Approved_UpdatesTheUnderlyingEntry()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;
        await service.ClockOutAsync(employee.Id);

        var correctedClockIn = entry.ClockInUtc.AddHours(-1);
        var submitted = await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, correctedClockIn, null, "Forgot to clock in on time"));
        Assert.True(submitted.Succeeded);

        var reviewed = await service.ReviewCorrectionAsync(
            submitted.Value!.Id, manager.Id, new ReviewTimesheetCorrectionRequest(true, null));

        Assert.True(reviewed.Succeeded);
        Assert.Equal(TimesheetCorrectionStatus.Approved, reviewed.Value!.Status);

        var history = await service.GetHistoryAsync(employee.Id);
        Assert.Equal(correctedClockIn, history[0].ClockInUtc);
    }

    [Fact]
    public async Task ReviewCorrection_Rejected_LeavesEntryUnchanged()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;
        var originalClockIn = entry.ClockInUtc;

        var submitted = await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, entry.ClockInUtc.AddHours(-1), null, "Reason"));
        await service.ReviewCorrectionAsync(
            submitted.Value!.Id, manager.Id, new ReviewTimesheetCorrectionRequest(false, "Not credible"));

        var history = await service.GetHistoryAsync(employee.Id);
        Assert.Equal(originalClockIn, history[0].ClockInUtc);
    }

    [Fact]
    public async Task ReviewCorrection_OwnCorrection_IsRefusedAndLeavesTheEntryUnchanged()
    {
        using var dbContext = TestDbContextFactory.Create();
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(manager.Id)).Value!;
        var submitted = await service.SubmitCorrectionAsync(
            manager.Id, new SubmitTimesheetCorrectionRequest(entry.Id, entry.ClockInUtc.AddHours(-3), null, "Started earlier"));

        var own = await service.ReviewCorrectionAsync(
            submitted.Value!.Id, manager.Id, new ReviewTimesheetCorrectionRequest(true, null));

        Assert.False(own.Succeeded);
        Assert.Equal("You cannot review your own timesheet correction.", own.Error);
        Assert.Equal(entry.ClockInUtc, (await service.GetHistoryAsync(manager.Id))[0].ClockInUtc);
    }

    [Fact]
    public async Task ReviewCorrection_AlreadyReviewed_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;

        var submitted = await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, entry.ClockInUtc.AddHours(-1), null, "Reason"));
        await service.ReviewCorrectionAsync(submitted.Value!.Id, manager.Id, new ReviewTimesheetCorrectionRequest(true, null));

        var result = await service.ReviewCorrectionAsync(submitted.Value.Id, manager.Id, new ReviewTimesheetCorrectionRequest(true, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SubmitCorrection_InTheFuture_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;
        async Task<string?> RefusalAsync(DateTime? clockIn, DateTime? clockOut) => (await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, clockIn, clockOut, "Reason"))).Error;

        Assert.Equal("A corrected time can't be in the future.", await RefusalAsync(null, DateTime.UtcNow.AddHours(3)));
        Assert.Equal("A corrected time can't be in the future.", await RefusalAsync(DateTime.UtcNow.AddHours(3), null));
        // The clock of their phone may run a little ahead of the server's.
        Assert.Null(await RefusalAsync(null, DateTime.UtcNow.AddMinutes(2)));
    }

    // The employee can clock out while their correction is still waiting for a decision.
    [Fact]
    public async Task ReviewCorrection_ThatNoLongerFitsTheEntry_IsRefused()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;
        var stored = (await dbContext.TimesheetEntries.FindAsync(entry.Id))!;
        stored.ClockInUtc = DateTime.UtcNow.AddHours(-8);
        await dbContext.SaveChangesAsync();
        var submitted = await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, DateTime.UtcNow.AddHours(-2), null, "Started later"));
        stored.ClockOutUtc = DateTime.UtcNow.AddHours(-3);
        await dbContext.SaveChangesAsync();

        var approved = await service.ReviewCorrectionAsync(
            submitted.Value!.Id, manager.Id, new ReviewTimesheetCorrectionRequest(true, null));
        Assert.StartsWith("The timesheet entry has changed since", approved.Error);

        var rejected = await service.ReviewCorrectionAsync(
            submitted.Value.Id, manager.Id, new ReviewTimesheetCorrectionRequest(false, "Please send it again"));
        Assert.Equal(TimesheetCorrectionStatus.Rejected, rejected.Value!.Status);
    }

    // There is no page for timesheets, so a link would lead to "page not found".
    [Fact]
    public async Task ReviewCorrection_TellsTheEmployeeWithoutSendingThemAnywhere()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var entry = (await service.ClockInAsync(employee.Id)).Value!;
        var submitted = await service.SubmitCorrectionAsync(
            employee.Id, new SubmitTimesheetCorrectionRequest(entry.Id, entry.ClockInUtc.AddHours(-1), null, "Reason"));

        await service.ReviewCorrectionAsync(submitted.Value!.Id, manager.Id, new ReviewTimesheetCorrectionRequest(true, null));

        var notification = Assert.Single(dbContext.Notifications);
        Assert.Equal("Your timesheet correction request was approved.", notification.Message);
        Assert.Null(notification.Link);
    }
}
