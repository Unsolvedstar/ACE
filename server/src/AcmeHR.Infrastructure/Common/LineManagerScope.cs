using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Common;

/// <summary>
/// Whose leave, shift and timesheet requests a line manager decides about, and may look into: those of
/// their direct reports and of everyone else at their own site.
/// </summary>
internal static class LineManagerScope
{
    /// <summary>
    /// Someone who wouldn't have a line manager that way, such as the only one at a site, is looked after
    /// by all of them. Otherwise their requests would stay pending for ever.
    /// </summary>
    public static IQueryable<Guid> EmployeesLookedAfterBy(this ApplicationDbContext dbContext, Employee lineManager)
    {
        var lineManagers = dbContext.Employees.Where(m => m.IsActive && m.Role == EmployeeRole.LineManager);

        return dbContext.Employees
            .Where(e => e.Id != lineManager.Id
                && (e.ManagerId == lineManager.Id
                    || e.SiteId == lineManager.SiteId
                    || !lineManagers.Any(m => m.Id != e.Id && (m.Id == e.ManagerId || m.SiteId == e.SiteId))))
            .Select(e => e.Id);
    }

    public static async Task<bool> LooksAfterAsync(
        this ApplicationDbContext dbContext, Employee requester, Guid employeeId, CancellationToken cancellationToken) =>
        requester.Role == EmployeeRole.LineManager
        && await dbContext.EmployeesLookedAfterBy(requester).ContainsAsync(employeeId, cancellationToken);
}
