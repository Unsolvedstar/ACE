using AcmeHR.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Common;

internal static class EmployeeLookup
{
    /// <summary>
    /// Finds someone by employee number, however its letters were typed: "lm-1024" is LM-1024. Should
    /// both exist, the one spelled exactly like this is taken.
    /// </summary>
    public static Task<Employee?> FindByNumberAsync(
        this IQueryable<Employee> employees, string employeeNumber, CancellationToken cancellationToken)
    {
        var number = employeeNumber.Trim();
        var upperCase = number.ToUpperInvariant();

        return employees
            .Where(e => e.EmployeeNumber.ToUpper() == upperCase)
            .OrderByDescending(e => e.EmployeeNumber == number)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
