using AcmeHR.Application.WorkShift;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Persistence;
using AcmeHR.Infrastructure.WorkShift;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.WorkShift;

public class WorkShiftServiceTests
{
    private static WorkShiftService CreateService(ApplicationDbContext dbContext) =>
        new(dbContext, new NotificationService(dbContext));

    private static SubmitShiftChangeRequest Request() =>
        new(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7), ShiftType.Night, "Family commitment", null);

    [Fact]
    public async Task LineManagerReview_OwnRequest_IsRefusedAndLeftForAnotherManager()
    {
        using var dbContext = TestDbContextFactory.Create();
        var requester = dbContext.AddEmployee(EmployeeRole.LineManager);
        var otherManager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var submitted = await service.SubmitAsync(requester.Id, Request());

        var own = await service.LineManagerReviewAsync(submitted.Value!.Id, requester.Id, new ReviewShiftChangeRequest(true, null));

        Assert.False(own.Succeeded);
        Assert.Equal("You cannot review your own shift change request.", own.Error);

        var other = await service.LineManagerReviewAsync(submitted.Value.Id, otherManager.Id, new ReviewShiftChangeRequest(true, null));
        Assert.Equal(ShiftRequestStatus.PendingHRApproval, other.Value!.Status);
    }

    [Fact]
    public async Task HRReview_OwnRequest_IsRefusedAndLeftForAnotherHRColleague()
    {
        using var dbContext = TestDbContextFactory.Create();
        var requester = dbContext.AddEmployee(EmployeeRole.HR);
        var otherHR = dbContext.AddEmployee(EmployeeRole.HR);
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = CreateService(dbContext);
        var submitted = await service.SubmitAsync(requester.Id, Request());
        await service.LineManagerReviewAsync(submitted.Value!.Id, manager.Id, new ReviewShiftChangeRequest(true, null));

        var own = await service.HRReviewAsync(submitted.Value.Id, requester.Id, new ReviewShiftChangeRequest(true, null));

        Assert.False(own.Succeeded);
        Assert.Equal("You cannot review your own shift change request.", own.Error);

        var other = await service.HRReviewAsync(submitted.Value.Id, otherHR.Id, new ReviewShiftChangeRequest(true, null));
        Assert.Equal(ShiftRequestStatus.Approved, other.Value!.Status);
    }
}
