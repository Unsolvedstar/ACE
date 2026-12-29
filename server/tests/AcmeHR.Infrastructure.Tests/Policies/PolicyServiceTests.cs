using AcmeHR.Application.Attachments;
using AcmeHR.Application.Policies;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Documents;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Persistence;
using AcmeHR.Infrastructure.Policies;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Policies;

public class PolicyServiceTests
{
    // 1x1 transparent PNG, used wherever a test needs a stand-in signature image.
    private const string SamplePngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    private static PolicyService CreateService(ApplicationDbContext dbContext, IFileStorage? files = null) => new(
        dbContext,
        new NotificationService(dbContext),
        TestServices.Attachments(dbContext, files),
        new DocumentSigningService());

    [Fact]
    public async Task Acknowledge_FirstAcknowledgment_ReportsCountOfOne()
    {
        // Regression test: EF Core navigation fixup previously caused the freshly-added
        // acknowledgment to double-count itself in policy.Acknowledgments.Count.
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);

        var created = await service.CreateAsync(hr.Id, new CreatePolicyRequest("Site Safety Rules", "Wear PPE at all times."));
        Assert.True(created.Succeeded);

        var result = await service.AcknowledgeAsync(created.Value!.Id, employee.Id, new AcknowledgePolicyRequest(SamplePngBase64));

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Value!.AcknowledgmentCount);
        Assert.True(result.Value.AcknowledgedByMe);
    }

    [Fact]
    public async Task Acknowledge_SecondEmployee_ReportsCountOfTwo()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee1 = dbContext.AddEmployee(EmployeeRole.Employee);
        var employee2 = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);

        var created = await service.CreateAsync(hr.Id, new CreatePolicyRequest("Site Safety Rules", "Wear PPE at all times."));
        await service.AcknowledgeAsync(created.Value!.Id, employee1.Id, new AcknowledgePolicyRequest(SamplePngBase64));
        var result = await service.AcknowledgeAsync(created.Value.Id, employee2.Id, new AcknowledgePolicyRequest(SamplePngBase64));

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Value!.AcknowledgmentCount);
    }

    [Fact]
    public async Task Acknowledge_AlreadyAcknowledged_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);

        var created = await service.CreateAsync(hr.Id, new CreatePolicyRequest("Site Safety Rules", "Wear PPE at all times."));
        await service.AcknowledgeAsync(created.Value!.Id, employee.Id, new AcknowledgePolicyRequest(SamplePngBase64));
        var result = await service.AcknowledgeAsync(created.Value.Id, employee.Id, new AcknowledgePolicyRequest(SamplePngBase64));

        Assert.False(result.Succeeded);
        Assert.Equal("You have already acknowledged this policy.", result.Error);
    }

    [Fact]
    public async Task Acknowledge_NoSignatureProvidedAndNoneOnFile_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = CreateService(dbContext);

        var created = await service.CreateAsync(hr.Id, new CreatePolicyRequest("Site Safety Rules", "Wear PPE at all times."));
        var result = await service.AcknowledgeAsync(created.Value!.Id, employee.Id, new AcknowledgePolicyRequest(null));

        Assert.False(result.Succeeded);
        Assert.Equal("Please sign to acknowledge this policy.", result.Error);
    }

    [Fact]
    public async Task DownloadSigned_OfAFileThatCannotBeSigned_SaysSoAndPointsToTheFileItself()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var storage = new InMemoryFileStorage();
        var service = CreateService(dbContext, storage);
        var policy = (await service.CreateAsync(hr.Id, new CreatePolicyRequest("Site Safety Rules", "Wear PPE at all times."))).Value!;
        var file = (await TestServices.Attachments(dbContext, storage).UploadAsync(
            AttachmentEntityType.Policy, policy.Id, hr.Id, new UploadAttachmentRequest("rules.pdf", "application/pdf", [1, 2, 3]))).Value!;
        await service.AcknowledgeAsync(policy.Id, employee.Id, new AcknowledgePolicyRequest(SamplePngBase64));

        var result = await service.DownloadSignedAttachmentAsync(policy.Id, employee.Id, file.Id, employee.Id);

        Assert.StartsWith("The signature can't be added to this file", result.Error);
    }

    [Fact]
    public async Task DownloadSigned_NamesTheCopyAfterTheFileAndWhoSignedIt()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var storage = new InMemoryFileStorage();
        var service = CreateService(dbContext, storage);
        var policy = (await service.CreateAsync(hr.Id, new CreatePolicyRequest("Site Safety Rules", "Wear PPE at all times."))).Value!;
        var file = (await TestServices.Attachments(dbContext, storage).UploadAsync(
            AttachmentEntityType.Policy, policy.Id, hr.Id,
            new UploadAttachmentRequest("rules.png", "image/png", Convert.FromBase64String(SamplePngBase64)))).Value!;
        await service.AcknowledgeAsync(policy.Id, employee.Id, new AcknowledgePolicyRequest(SamplePngBase64));

        var signed = (await service.DownloadSignedAttachmentAsync(policy.Id, employee.Id, file.Id, employee.Id)).Value!;

        Assert.Equal("rules-signed-Test Employee.pdf", signed.FileName);
        Assert.Equal("application/pdf", signed.ContentType);
    }
}
