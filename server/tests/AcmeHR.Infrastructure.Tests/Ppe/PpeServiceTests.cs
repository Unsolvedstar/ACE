using AcmeHR.Application.Ppe;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Ppe;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Ppe;

public class PpeServiceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public async Task Submit_QuantityOutOfRange_Fails(int quantity)
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new PpeService(dbContext, new NotificationService(dbContext));

        var result = await service.SubmitAsync(employee.Id, new SubmitPpeRequest(PpeItemType.Helmet, null, quantity, "New starter"));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Review_OwnRequest_IsRefusedAndLeftForAnotherSafetyOfficer()
    {
        using var dbContext = TestDbContextFactory.Create();
        var requester = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var otherOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new PpeService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(requester.Id, new SubmitPpeRequest(PpeItemType.Gloves, "L", 1, "Torn"));

        var own = await service.ReviewAsync(submitted.Value!.Id, requester.Id, new ReviewPpeRequest(true, null));

        Assert.False(own.Succeeded);
        Assert.Equal("You cannot review your own PPE request.", own.Error);

        var other = await service.ReviewAsync(submitted.Value.Id, otherOfficer.Id, new ReviewPpeRequest(true, null));
        Assert.Equal(PpeRequestStatus.Approved, other.Value!.Status);
    }

    [Fact]
    public async Task FullWorkflow_SubmitApproveIssue_MovesThroughStatusesCorrectly()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new PpeService(dbContext, new NotificationService(dbContext));

        var submitted = await service.SubmitAsync(employee.Id, new SubmitPpeRequest(PpeItemType.SafetyBoots, "9", 1, "Worn out"));
        Assert.Equal(PpeRequestStatus.Pending, submitted.Value!.Status);

        var pending = await service.GetPendingApprovalsAsync();
        Assert.Single(pending);

        var approved = await service.ReviewAsync(submitted.Value.Id, safetyOfficer.Id, new ReviewPpeRequest(true, null));
        Assert.True(approved.Succeeded);
        Assert.Equal(PpeRequestStatus.Approved, approved.Value!.Status);

        var awaitingIssue = await service.GetAwaitingIssueAsync();
        Assert.Single(awaitingIssue);

        var issued = await service.MarkIssuedAsync(submitted.Value.Id, safetyOfficer.Id);
        Assert.True(issued.Succeeded);
        Assert.Equal(PpeRequestStatus.Issued, issued.Value!.Status);
        Assert.NotNull(issued.Value.IssuedAtUtc);

        Assert.Empty(await service.GetAwaitingIssueAsync());
    }

    [Fact]
    public async Task Review_AlreadyReviewed_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new PpeService(dbContext, new NotificationService(dbContext));

        var submitted = await service.SubmitAsync(employee.Id, new SubmitPpeRequest(PpeItemType.Gloves, null, 2, "Replacement"));
        await service.ReviewAsync(submitted.Value!.Id, safetyOfficer.Id, new ReviewPpeRequest(false, "Not due"));

        var result = await service.ReviewAsync(submitted.Value.Id, safetyOfficer.Id, new ReviewPpeRequest(true, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task MarkIssued_NotApproved_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new PpeService(dbContext, new NotificationService(dbContext));

        var submitted = await service.SubmitAsync(employee.Id, new SubmitPpeRequest(PpeItemType.Helmet, null, 1, "New starter"));

        var result = await service.MarkIssuedAsync(submitted.Value!.Id, safetyOfficer.Id);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Notifications_NameTheItemInWords()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var service = new PpeService(dbContext, new NotificationService(dbContext));
        var submitted = await service.SubmitAsync(employee.Id, new SubmitPpeRequest(PpeItemType.SafetyBoots, "9", 1, "Worn out"));

        await service.ReviewAsync(submitted.Value!.Id, safetyOfficer.Id, new ReviewPpeRequest(true, null));
        await service.MarkIssuedAsync(submitted.Value.Id, safetyOfficer.Id);

        Assert.Equal(
            [
                "Your PPE request (Safety Boots x1) was approved and is awaiting issue.",
                "Your PPE request (Safety Boots x1) has been issued.",
            ],
            dbContext.Notifications.OrderBy(n => n.CreatedAtUtc).Select(n => n.Message));
    }
}
