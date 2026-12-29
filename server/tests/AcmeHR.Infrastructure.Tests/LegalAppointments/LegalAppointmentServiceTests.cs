using AcmeHR.Application.LegalAppointments;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.LegalAppointments;
using AcmeHR.Infrastructure.Notifications;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.LegalAppointments;

public class LegalAppointmentServiceTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static SubmitLegalAppointmentRequest Appointment(
        DateOnly validTo,
        LegalAppointmentType type = LegalAppointmentType.CompetentPerson,
        string scope = "Competent person for excavation") =>
        new(type, "J. Smith, Mine Manager", scope, validTo.AddYears(-1), validTo);

    [Fact]
    public async Task Submit_ValidToBeforeValidFrom_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));

        var result = await service.SubmitAsync(employee.Id, new SubmitLegalAppointmentRequest(
            LegalAppointmentType.SiteManager, "J. Smith, CEO", "Overall control of the mine",
            new DateOnly(2026, 8, 10), new DateOnly(2026, 8, 5)));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task FullWorkflow_SubmitApproveRevoke_MovesThroughStatusesCorrectly()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));

        var submitted = await service.SubmitAsync(employee.Id, new SubmitLegalAppointmentRequest(
            LegalAppointmentType.ResponsibleEngineer, "J. Smith, Mine Manager", "Engineering oversight",
            Today, Today.AddYears(1)));
        Assert.Equal(LegalAppointmentStatus.Pending, submitted.Value!.Status);

        var approved = await service.ReviewAsync(submitted.Value.Id, safetyOfficer.Id, new ReviewLegalAppointmentRequest(true, null));
        Assert.Equal(LegalAppointmentStatus.Active, approved.Value!.Status);

        var active = await service.GetActiveAppointmentsAsync();
        Assert.Single(active);

        var revoked = await service.RevokeAsync(submitted.Value.Id, new RevokeLegalAppointmentRequest("No longer required"));
        Assert.True(revoked.Succeeded);
        Assert.Equal(LegalAppointmentStatus.Revoked, revoked.Value!.Status);
        Assert.NotNull(revoked.Value.RevokedAtUtc);

        Assert.Empty(await service.GetActiveAppointmentsAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Review_OwnAppointment_IsRefusedAndLeftForAnotherSafetyOfficer(bool approve)
    {
        using var dbContext = TestDbContextFactory.Create();
        var requester = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var otherOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(
            requester.Id, Appointment(Today.AddYears(1), LegalAppointmentType.SiteManager));

        var own = await service.ReviewAsync(submitted.Value!.Id, requester.Id, new ReviewLegalAppointmentRequest(approve, null));

        Assert.False(own.Succeeded);
        Assert.Equal("You cannot review your own legal appointment.", own.Error);
        Assert.Single(await service.GetPendingApprovalsAsync());

        var other = await service.ReviewAsync(submitted.Value.Id, otherOfficer.Id, new ReviewLegalAppointmentRequest(true, null));
        Assert.Equal(LegalAppointmentStatus.Active, other.Value!.Status);
    }

    [Theory]
    [InlineData(-1, LegalAppointmentStatus.Expired)]
    [InlineData(0, LegalAppointmentStatus.Active)] // still in force on its last day
    [InlineData(1, LegalAppointmentStatus.Active)]
    public async Task ApprovedAppointment_StopsBeingActiveAfterItsEndDate(int endsInDays, LegalAppointmentStatus expected)
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(employee.Id, Appointment(Today.AddDays(endsInDays)));
        await service.ReviewAsync(submitted.Value!.Id, safetyOfficer.Id, new ReviewLegalAppointmentRequest(true, null));

        Assert.Equal(expected, Assert.Single(await service.GetMyAppointmentsAsync(employee.Id)).Status);
        Assert.Equal(expected, Assert.Single(await service.GetActiveAppointmentsAsync()).Status);
    }

    [Fact]
    public async Task GetActive_ShowsLapsedAppointmentsFirst_UntilTheyAreRenewedOrRevoked()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));

        async Task<Guid> ApproveAsync(DateOnly validTo, string scope)
        {
            var submitted = await service.SubmitAsync(employee.Id, Appointment(validTo, scope: scope));
            await service.ReviewAsync(submitted.Value!.Id, safetyOfficer.Id, new ReviewLegalAppointmentRequest(true, null));
            return submitted.Value.Id;
        }

        var explosives = await ApproveAsync(Today.AddMonths(6), "Competent person for explosives");
        var lapsedExcavation = await ApproveAsync(Today.AddDays(-10), "Competent person for excavation");

        // Being current for explosives must not hide that the excavation appointment has run out.
        Assert.Equal([lapsedExcavation, explosives], (await service.GetActiveAppointmentsAsync()).Select(a => a.Id));

        var renewed = await ApproveAsync(Today.AddYears(1), "competent person for excavation ");
        Assert.Equal(
            new[] { explosives, renewed }.Order(),
            (await service.GetActiveAppointmentsAsync()).Select(a => a.Id).Order());

        var lapsedScaffolding = await ApproveAsync(Today.AddDays(-3), "Competent person for scaffolding");
        Assert.Equal(lapsedScaffolding, (await service.GetActiveAppointmentsAsync())[0].Id);
        Assert.True((await service.RevokeAsync(lapsedScaffolding, new RevokeLegalAppointmentRequest("No longer needed"))).Succeeded);
        Assert.DoesNotContain(await service.GetActiveAppointmentsAsync(), a => a.Id == lapsedScaffolding);
    }

    [Fact]
    public async Task Revoke_RejectedAppointment_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));

        var submitted = await service.SubmitAsync(employee.Id, new SubmitLegalAppointmentRequest(
            LegalAppointmentType.CompetentPerson, "J. Smith, Mine Manager", "Competent person for excavation",
            new DateOnly(2026, 8, 10), new DateOnly(2026, 8, 11)));
        await service.ReviewAsync(submitted.Value!.Id, safetyOfficer.Id, new ReviewLegalAppointmentRequest(false, "Missing competency assessment"));

        var result = await service.RevokeAsync(submitted.Value.Id, new RevokeLegalAppointmentRequest(null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Revoke_AlreadyRevoked_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));

        var submitted = await service.SubmitAsync(employee.Id, new SubmitLegalAppointmentRequest(
            LegalAppointmentType.ShiftSupervisor, "J. Smith, Mine Manager", "Shift supervision",
            new DateOnly(2026, 8, 10), new DateOnly(2026, 8, 11)));
        await service.ReviewAsync(submitted.Value!.Id, safetyOfficer.Id, new ReviewLegalAppointmentRequest(true, null));
        await service.RevokeAsync(submitted.Value.Id, new RevokeLegalAppointmentRequest(null));

        var result = await service.RevokeAsync(submitted.Value.Id, new RevokeLegalAppointmentRequest(null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Notifications_NameTheAppointmentInWords()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new LegalAppointmentService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(employee.Id, Appointment(Today.AddYears(1)));

        await service.ReviewAsync(submitted.Value!.Id, safetyOfficer.Id, new ReviewLegalAppointmentRequest(true, null));
        await service.RevokeAsync(submitted.Value.Id, new RevokeLegalAppointmentRequest("No longer required"));

        Assert.Equal(
            ["Your Competent Person appointment was approved.", "Your Competent Person appointment has been revoked."],
            dbContext.Notifications.OrderBy(n => n.CreatedAtUtc).Select(n => n.Message));
    }
}
