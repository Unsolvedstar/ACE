using AcmeHR.Application.Certificates;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Certificates;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Certificates;

public class CertificateServiceTests
{
    [Fact]
    public async Task Issue_ExpiryFarInFuture_IsValid()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new CertificateService(dbContext);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await service.IssueAsync(hr.Id, new IssueCertificateRequest(
            "EMP-1", "First Aid", today, today.AddDays(200), null));

        Assert.True(result.Succeeded);
        Assert.Equal(CertificateStatus.Valid, result.Value!.Status);
    }

    [Fact]
    public async Task Issue_ExpiryWithinThirtyDays_IsDueSoon()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new CertificateService(dbContext);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await service.IssueAsync(hr.Id, new IssueCertificateRequest(
            "EMP-1", "Forklift License", today.AddDays(-300), today.AddDays(10), null));

        Assert.True(result.Succeeded);
        Assert.Equal(CertificateStatus.DueSoon, result.Value!.Status);
    }

    [Fact]
    public async Task Issue_ExpiryInPast_IsExpired()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new CertificateService(dbContext);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await service.IssueAsync(hr.Id, new IssueCertificateRequest(
            "EMP-1", "Confined Space Entry", today.AddDays(-400), today.AddDays(-10), null));

        Assert.True(result.Succeeded);
        Assert.Equal(CertificateStatus.Expired, result.Value!.Status);
    }

    [Fact]
    public async Task Issue_ExpiryBeforeIssuedDate_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new CertificateService(dbContext);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await service.IssueAsync(hr.Id, new IssueCertificateRequest(
            "EMP-1", "First Aid", today, today.AddDays(-5), null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Issue_EmployeeNumberInAnotherCase_FindsTheSamePerson()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new CertificateService(dbContext);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await service.IssueAsync(hr.Id, new IssueCertificateRequest(" emp-1", "First Aid", today, today.AddDays(200), null));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(employee.Id, result.Value!.EmployeeId);
    }

    // Both can exist in a database from before the case stopped mattering.
    [Fact]
    public async Task Issue_TwoNumbersThatDifferOnlyInCase_TakesTheOneSpelledTheSame()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var upper = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var lower = dbContext.AddEmployee(EmployeeRole.Employee, "emp-1");
        var service = new CertificateService(dbContext);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        foreach (var employee in new[] { upper, lower })
        {
            var result = await service.IssueAsync(
                hr.Id, new IssueCertificateRequest(employee.EmployeeNumber, "First Aid", today, today.AddDays(200), null));
            Assert.Equal(employee.Id, result.Value!.EmployeeId);
        }
    }
}
