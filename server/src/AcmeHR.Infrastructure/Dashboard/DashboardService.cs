using AcmeHR.Application.Dashboard;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Certificates;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Dashboard;

public class DashboardService(ApplicationDbContext dbContext) : IDashboardService
{
    public async Task<DashboardSummaryDto> GetSummaryAsync(Guid employeeId, CancellationToken cancellationToken = default)
    {
        var employee = await dbContext.Employees.FindAsync([employeeId], cancellationToken)
            ?? throw new InvalidOperationException("Employee profile not found.");

        var pendingLeaveCount = await GetPendingLeaveCountAsync(employee, cancellationToken);
        var incidentsThisMonth = await GetIncidentsThisMonthAsync(cancellationToken);
        var medicalCompliancePercent = await GetMedicalCompliancePercentAsync(cancellationToken);
        var trainingCompliancePercent = await GetTrainingCompliancePercentAsync(cancellationToken);
        var myKpiOverallScorePercent = await GetMyKpiOverallScorePercentAsync(employeeId, cancellationToken);
        var recentShiftRequests = await GetRecentShiftRequestsAsync(employee, cancellationToken);

        return new DashboardSummaryDto(
            pendingLeaveCount,
            incidentsThisMonth,
            medicalCompliancePercent,
            trainingCompliancePercent,
            myKpiOverallScorePercent,
            recentShiftRequests);
    }

    // For those who approve leave: how many requests are waiting for them. For everybody else: how many of
    // their own are still waiting for someone.
    private async Task<int> GetPendingLeaveCountAsync(Employee employee, CancellationToken cancellationToken)
    {
        var requests = dbContext.LeaveRequests;
        switch (employee.Role)
        {
            case EmployeeRole.LineManager:
                var lookedAfter = dbContext.EmployeesLookedAfterBy(employee);
                return await requests.CountAsync(
                    r => r.Status == LeaveRequestStatus.PendingLineManagerApproval && lookedAfter.Contains(r.EmployeeId),
                    cancellationToken);

            case EmployeeRole.HR:
                return await requests.CountAsync(
                    r => r.Status == LeaveRequestStatus.PendingHRApproval && r.EmployeeId != employee.Id, cancellationToken);

            default:
                return await requests.CountAsync(
                    r => r.EmployeeId == employee.Id
                        && (r.Status == LeaveRequestStatus.PendingLineManagerApproval || r.Status == LeaveRequestStatus.PendingHRApproval),
                    cancellationToken);
        }
    }

    private async Task<int> GetIncidentsThisMonthAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var startOfMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        return await dbContext.IncidentReports
            .CountAsync(i => i.CreatedAtUtc >= startOfMonth, cancellationToken);
    }

    // The share of active employees whose latest medical found them fit and hasn't run out. Someone
    // with no medical at all counts as not compliant, the same as someone whose medical has expired.
    private async Task<double?> GetMedicalCompliancePercentAsync(CancellationToken cancellationToken)
    {
        // Nothing recorded at all means the module isn't in use yet, which isn't the same as 0%.
        if (!await dbContext.MedicalExaminations.AnyAsync(cancellationToken))
        {
            return null;
        }

        var activeEmployeeCount = await dbContext.Employees.CountAsync(e => e.IsActive, cancellationToken);
        if (activeEmployeeCount == 0)
        {
            return null;
        }

        var examinations = await dbContext.MedicalExaminations
            .Where(m => m.Employee!.IsActive)
            .ToListAsync(cancellationToken);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var compliantCount = examinations
            .GroupBy(m => m.EmployeeId)
            .Select(g => g.OrderByDescending(m => m.ExamDate).ThenByDescending(m => m.CreatedAtUtc).First())
            .Count(m => m.Status is FitnessStatus.Fit or FitnessStatus.FitWithRestrictions && !m.IsExpiredOn(today));

        return Math.Round(compliantCount * 100.0 / activeEmployeeCount, 1);
    }

    private async Task<double?> GetTrainingCompliancePercentAsync(CancellationToken cancellationToken)
    {
        var certificates = await CurrentCertificates.LoadAsync(dbContext, cancellationToken);
        if (certificates.Count == 0)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var compliantCount = certificates.Count(c => c.ExpiryDate >= today);
        return Math.Round(compliantCount * 100.0 / certificates.Count, 1);
    }

    private async Task<double?> GetMyKpiOverallScorePercentAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        // Latest appraisal only, latest-non-null-checkpoint per item — same "current standing"
        // rollup rule used by KpiService, kept as a small duplicate rather than a cross-service call.
        var latestAppraisalScores = await dbContext.KpiAppraisals
            .Where(a => a.EmployeeId == employeeId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Select(a => a.Items.Select(i => i.Checkpoint4Score ?? i.Checkpoint3Score ?? i.Checkpoint2Score ?? i.Checkpoint1Score))
            .FirstOrDefaultAsync(cancellationToken);

        if (latestAppraisalScores is null)
        {
            return null;
        }

        var percents = latestAppraisalScores.Where(s => s.HasValue).Select(s => (s!.Value - 1) / 2.0 * 100.0).ToList();
        return percents.Count == 0 ? null : Math.Round(percents.Average(), 1);
    }

    private async Task<IReadOnlyList<RecentShiftRequestDto>> GetRecentShiftRequestsAsync(
        Employee employee, CancellationToken cancellationToken)
    {
        var lookedAfter = dbContext.EmployeesLookedAfterBy(employee);
        var query = employee.Role switch
        {
            EmployeeRole.HR or EmployeeRole.Executive => dbContext.ShiftChangeRequests,
            EmployeeRole.LineManager => dbContext.ShiftChangeRequests
                .Where(r => r.EmployeeId == employee.Id || lookedAfter.Contains(r.EmployeeId)),
            _ => dbContext.ShiftChangeRequests.Where(r => r.EmployeeId == employee.Id),
        };

        var requests = await query
            .Include(r => r.Employee)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(5)
            .ToListAsync(cancellationToken);

        return requests
            .Select(r => new RecentShiftRequestDto(
                r.Id, r.Employee!.FullName, r.RequestedShiftDate, r.RequestedShiftType, r.Status, r.CreatedAtUtc))
            .ToList();
    }
}
