using AcmeHR.Application.Leave;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Leave;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Tests.Requests;

// Two people often have the same request open. If both decide at the same moment, only the first decision counts, and
// the other person hears that they were too late.
public class DecisionsAtTheSameTimeTests
{
    [Fact]
    public async Task SecondDecision_DoesNotReplaceTheFirst()
    {
        var database = Guid.NewGuid().ToString();
        ApplicationDbContext Open(params WhenSaving[] interceptors) => new(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(database).AddInterceptors(interceptors).Options);

        using var setUp = Open();
        var employee = setUp.AddEmployee(EmployeeRole.Employee);
        var quickest = setUp.AddEmployee(EmployeeRole.LineManager);
        var second = setUp.AddEmployee(EmployeeRole.LineManager);
        var leave = (await new LeaveService(setUp, new NotificationService(setUp)).SubmitAsync(employee.Id, new SubmitLeaveRequest(
            LeaveType.Annual, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 3), "Trip", "0820000000"))).Value!;

        // The other manager's decision is saved while this one's is on its way.
        using var dbContext = Open(new WhenSaving(async () =>
        {
            using var other = Open();
            var rejected = await new LeaveService(other, new NotificationService(other)).LineManagerReviewAsync(
                leave.Id, quickest.Id, new ReviewLeaveRequest(false, "Too short notice", null));
            Assert.True(rejected.Succeeded, rejected.Error);
        }));
        var approval = new ReviewLeaveRequest(
            true, null, "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new LeaveService(dbContext, new NotificationService(dbContext)).LineManagerReviewAsync(leave.Id, second.Id, approval));

        using var afterwards = Open();
        var saved = await afterwards.LeaveRequests.SingleAsync();
        Assert.Equal(LeaveRequestStatus.Rejected, saved.Status);
        Assert.Equal(quickest.Id, saved.LineManagerReviewerId);
        Assert.Equal("Too short notice", saved.RejectionReason);
        Assert.Single(afterwards.Notifications); // Only about the rejection.
    }

    [Theory]
    [InlineData(typeof(LeaveRequest))]
    [InlineData(typeof(ShiftChangeRequest))]
    [InlineData(typeof(PpeRequest))]
    [InlineData(typeof(LegalAppointment))]
    [InlineData(typeof(TimesheetCorrectionRequest))]
    [InlineData(typeof(KpiAppraisal))]
    [InlineData(typeof(IncidentReport))]
    [InlineData(typeof(AgentActionAudit))]
    public void EverythingThatIsDecidedAbout_ChecksThatItIsStillUndecided(Type entity)
    {
        using var dbContext = TestDbContextFactory.Create();

        Assert.True(dbContext.Model.FindEntityType(entity)!.FindProperty("Status")!.IsConcurrencyToken);
    }
}
