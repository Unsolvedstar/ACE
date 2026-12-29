using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Certificates;

/// <summary>
/// The certificates that count towards compliance figures: for each active employee, the most
/// recently issued certificate of each title. Counting every row instead means a ticket that was
/// renewed on time still counts as an expired one, and so do the certificates of people who left.
/// </summary>
internal static class CurrentCertificates
{
    public record Entry(Guid SiteId, DateOnly ExpiryDate);

    public static async Task<IReadOnlyList<Entry>> LoadAsync(
        ApplicationDbContext dbContext, CancellationToken cancellationToken)
    {
        var certificates = await dbContext.Certificates
            .Where(c => c.Employee!.IsActive)
            .Select(c => new { c.EmployeeId, c.Employee!.SiteId, c.Title, c.IssuedDate, c.CreatedAtUtc, c.ExpiryDate })
            .ToListAsync(cancellationToken);

        return certificates
            .GroupBy(c => (c.EmployeeId, Title: c.Title.Trim().ToUpperInvariant()))
            .Select(g => g.OrderByDescending(c => c.IssuedDate).ThenByDescending(c => c.CreatedAtUtc).First())
            .Select(c => new Entry(c.SiteId, c.ExpiryDate))
            .ToList();
    }
}
