using AcmeHR.Application.Medical;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Medical;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Medical;

public class MedicalServiceTests
{
    [Fact]
    public async Task Record_FitWithRestrictions_WithoutRestrictionsText_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var nurse = dbContext.AddEmployee(EmployeeRole.Medical);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new MedicalService(dbContext);

        var result = await service.RecordAsync(nurse.Id, new RecordMedicalExaminationRequest(
            "EMP-1", new DateOnly(2026, 8, 1), new DateOnly(2027, 8, 1), FitnessStatus.FitWithRestrictions, null, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Record_FitWithRestrictions_WithRestrictionsText_Succeeds()
    {
        using var dbContext = TestDbContextFactory.Create();
        var nurse = dbContext.AddEmployee(EmployeeRole.Medical);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new MedicalService(dbContext);

        var result = await service.RecordAsync(nurse.Id, new RecordMedicalExaminationRequest(
            "EMP-1", new DateOnly(2026, 8, 1), new DateOnly(2027, 8, 1), FitnessStatus.FitWithRestrictions,
            "No heavy lifting", null));

        Assert.True(result.Succeeded);
        Assert.Equal("No heavy lifting", result.Value!.Restrictions);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)] // still valid on the expiry date itself
    [InlineData(1, false)]
    public async Task GetMyExaminations_SaysWhetherTheMedicalHasExpired(int expiresInDays, bool expectedExpired)
    {
        using var dbContext = TestDbContextFactory.Create();
        var nurse = dbContext.AddEmployee(EmployeeRole.Medical);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new MedicalService(dbContext);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await service.RecordAsync(nurse.Id, new RecordMedicalExaminationRequest(
            "EMP-1", today.AddYears(-1), today.AddDays(expiresInDays), FitnessStatus.Fit, null, null));

        var exam = Assert.Single(await service.GetMyExaminationsAsync(employee.Id));

        Assert.Equal(expectedExpired, exam.IsExpired);
        Assert.Equal(FitnessStatus.Fit, exam.Status);
    }

    [Fact]
    public async Task Record_ExpiryBeforeExamDate_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var nurse = dbContext.AddEmployee(EmployeeRole.Medical);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new MedicalService(dbContext);

        var result = await service.RecordAsync(nurse.Id, new RecordMedicalExaminationRequest(
            "EMP-1", new DateOnly(2026, 8, 1), new DateOnly(2026, 7, 1), FitnessStatus.Fit, null, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Record_EmployeeNumberInAnotherCase_FindsTheSamePerson()
    {
        using var dbContext = TestDbContextFactory.Create();
        var nurse = dbContext.AddEmployee(EmployeeRole.Medical);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new MedicalService(dbContext);

        var result = await service.RecordAsync(nurse.Id, new RecordMedicalExaminationRequest(
            "emp-1", new DateOnly(2026, 8, 1), new DateOnly(2027, 8, 1), FitnessStatus.Fit, null, null));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(employee.Id, result.Value!.EmployeeId);
    }
}
