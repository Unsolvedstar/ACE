using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Dashboard;
using AcmeHR.Infrastructure.Persistence;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Dashboard;

public class DashboardServiceTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static void AddMedical(
        ApplicationDbContext dbContext, Employee employee, DateOnly examDate, DateOnly expiryDate,
        FitnessStatus status = FitnessStatus.Fit)
    {
        dbContext.MedicalExaminations.Add(new MedicalExamination
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            ExamDate = examDate,
            ExpiryDate = expiryDate,
            Status = status,
            ExaminedByEmployeeId = employee.Id,
        });
        dbContext.SaveChanges();
    }

    private static void AddCertificate(
        ApplicationDbContext dbContext, Employee employee, string title, DateOnly issuedDate, DateOnly expiryDate)
    {
        dbContext.Certificates.Add(new Certificate
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            Title = title,
            IssuedDate = issuedDate,
            ExpiryDate = expiryDate,
            IssuedByEmployeeId = employee.Id,
        });
        dbContext.SaveChanges();
    }

    private static async Task<double?> MedicalPercentAsync(ApplicationDbContext dbContext, Employee viewer) =>
        (await new DashboardService(dbContext).GetSummaryAsync(viewer.Id)).MedicalCompliancePercent;

    private static async Task<double?> TrainingPercentAsync(ApplicationDbContext dbContext, Employee viewer) =>
        (await new DashboardService(dbContext).GetSummaryAsync(viewer.Id)).TrainingCompliancePercent;

    [Fact]
    public async Task MedicalCompliance_ExpiredMedical_IsNotCompliant()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        AddMedical(dbContext, employee, new DateOnly(2024, 1, 15), new DateOnly(2025, 1, 15));

        Assert.Equal(0, await MedicalPercentAsync(dbContext, employee));
    }

    [Fact]
    public async Task MedicalCompliance_GoesByTheLatestExam()
    {
        using var dbContext = TestDbContextFactory.Create();
        var renewed = dbContext.AddEmployee(EmployeeRole.Employee);
        AddMedical(dbContext, renewed, Today.AddYears(-2), Today.AddYears(-1));
        AddMedical(dbContext, renewed, Today.AddDays(-7), Today.AddYears(1), FitnessStatus.FitWithRestrictions);

        // An older certificate that hasn't run out yet doesn't outweigh a newer "unfit".
        var nowUnfit = dbContext.AddEmployee(EmployeeRole.Employee);
        AddMedical(dbContext, nowUnfit, Today.AddMonths(-6), Today.AddMonths(6));
        AddMedical(dbContext, nowUnfit, Today.AddDays(-1), Today.AddYears(1), FitnessStatus.Unfit);

        Assert.Equal(50, await MedicalPercentAsync(dbContext, renewed));
    }

    [Fact]
    public async Task MedicalCompliance_CountsEveryActiveEmployeeAndNobodyWhoHasLeft()
    {
        using var dbContext = TestDbContextFactory.Create();
        var examined = dbContext.AddEmployee(EmployeeRole.Employee);
        AddMedical(dbContext, examined, Today.AddMonths(-1), Today.AddMonths(11));
        dbContext.AddEmployee(EmployeeRole.Employee); // never examined
        var hasLeft = dbContext.AddEmployee(EmployeeRole.Employee);
        AddMedical(dbContext, hasLeft, Today.AddYears(-3), Today.AddYears(-2));
        hasLeft.IsActive = false;
        dbContext.SaveChanges();

        Assert.Equal(50, await MedicalPercentAsync(dbContext, examined));
    }

    [Fact]
    public async Task MedicalCompliance_NoExamsRecordedAtAll_IsBlankRatherThanZero()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);

        Assert.Null(await MedicalPercentAsync(dbContext, employee));
    }

    [Fact]
    public async Task TrainingCompliance_RenewedCertificate_ReplacesTheOldOne()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        AddCertificate(dbContext, employee, "First Aid Level 1", Today.AddYears(-3), Today.AddYears(-1));
        AddCertificate(dbContext, employee, " first aid level 1 ", Today.AddMonths(-1), Today.AddYears(2));

        Assert.Equal(100, await TrainingPercentAsync(dbContext, employee));
    }

    [Fact]
    public async Task TrainingCompliance_CountsExpiredCertificatesOfCurrentStaffOnly()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        AddCertificate(dbContext, employee, "First Aid", Today.AddYears(-1), Today.AddYears(1));
        AddCertificate(dbContext, employee, "Working at Heights", Today.AddYears(-3), Today.AddDays(-1));
        var hasLeft = dbContext.AddEmployee(EmployeeRole.Employee);
        AddCertificate(dbContext, hasLeft, "First Aid", Today.AddYears(-4), Today.AddYears(-2));
        hasLeft.IsActive = false;
        dbContext.SaveChanges();

        Assert.Equal(50, await TrainingPercentAsync(dbContext, employee));
    }
}
